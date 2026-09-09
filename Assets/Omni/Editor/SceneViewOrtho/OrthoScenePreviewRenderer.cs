using System.Collections.Generic;
using Omni.Editor.State;
using Omni.Core;
using Omni;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.SceneViewOrtho
{
    /// <summary>
    /// Orthographic Scene View専用の、対数ワープ後シーンプレビューです。
    /// <para>
    /// Radialシェーダーか否かに関係なく、シーン内の全<see cref="MeshRenderer"/>を、元のMesh・
    /// 元のTransformのまま、GPU頂点シェーダーでワープした位置に再描画します
    /// （ScaleView_Plan E-2節）。既存<c>LogicalLinearReferenceMeshRenderer.DrawWireframeGpu</c>
    /// と同じ構造（<c>Material.SetPass(0)</c> → <c>Graphics.DrawMeshNow</c>）で、CPU側の
    /// 頂点ループは一切発生しません。
    /// </para>
    /// <para>
    /// 元オブジェクトは<see cref="OnBeginCameraRendering"/>が対象Scene Viewカメラの
    /// <c>cullingMask</c>を0にすることで非表示にします（E-1、実機検証済み）。
    /// <c>cullingMask</c>はカメラ単位・非シリアライズのランタイム状態なので、他のScene View・
    /// Game Viewには影響せず、シーンにも保存されません。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    internal static class OrthoScenePreviewRenderer
    {
        private static readonly int CamPosId = Shader.PropertyToID("_OrthoWarp_CamPos");
        private static readonly int CamRightId = Shader.PropertyToID("_OrthoWarp_CamRight");
        private static readonly int CamUpId = Shader.PropertyToID("_OrthoWarp_CamUp");
        private static readonly int CamForwardId = Shader.PropertyToID("_OrthoWarp_CamForward");
        private static readonly int HwId = Shader.PropertyToID("_OrthoWarp_Hw");
        private static readonly int HhId = Shader.PropertyToID("_OrthoWarp_Hh");
        private static readonly int DzId = Shader.PropertyToID("_OrthoWarp_Dz");
        private static readonly int SmaxXId = Shader.PropertyToID("_OrthoWarp_SmaxX");
        private static readonly int SmaxYId = Shader.PropertyToID("_OrthoWarp_SmaxY");
        private static readonly int SmaxZId = Shader.PropertyToID("_OrthoWarp_SmaxZ");
        private static readonly int NearId = Shader.PropertyToID("_OrthoWarp_LogicalNear");
        private static readonly int DepthOffsetId = Shader.PropertyToID("_OrthoWarp_DepthOffset");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private static readonly int ObjectRelativeId=Shader.PropertyToID("_OrthoWarp_ObjectRelative");
        private static readonly int ObjectExponentsId=Shader.PropertyToID("_OrthoWarp_ObjectExponents");
        private static readonly int ObjectBasisRow0Id=Shader.PropertyToID("_OrthoWarp_ObjectBasisRow0");
        private static readonly int ObjectBasisRow1Id=Shader.PropertyToID("_OrthoWarp_ObjectBasisRow1");
        private static readonly int ObjectBasisRow2Id=Shader.PropertyToID("_OrthoWarp_ObjectBasisRow2");
        // 元マテリアルからの色・テクスチャ解決（ResolveDisplayTextureAndColor）専用。
        // Base側はMaterial.mainTexture/colorがBaseMap/BaseColor（URP）とMainTex/Color
        // （レガシー）のどちらも自動解決するため、Emission側だけ明示的にIDが必要。
        private static readonly int SourceEmissionMapId = Shader.PropertyToID("_EmissionMap");
        private static readonly int SourceEmissionColorId = Shader.PropertyToID("_EmissionColor");

        private static readonly List<MeshRenderer> s_Targets = new();
        private static bool s_TargetsDirty = true;

        private static Camera s_ModifiedCamera;
        private static int s_OriginalCullingMask;

        static OrthoScenePreviewRenderer()
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;

            // シーン内のRenderer構成が変わりうるタイミングでのみ、対象一覧を作り直す
            // （毎フレーム全走査を避ける。RadialGlobalRenderSystem.RefreshTargetsと同じ考え方）。
            EditorApplication.hierarchyChanged += MarkTargetsDirty;
            EditorSceneManager.sceneOpened += (_, _) => MarkTargetsDirty();
            EditorSceneManager.sceneClosed += _ => MarkTargetsDirty();
        }

        private static void MarkTargetsDirty()
        {
            s_TargetsDirty = true;
        }

        private static void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (!IsTargetSceneViewCamera(camera))
            {
                return;
            }

            s_ModifiedCamera = camera;
            s_OriginalCullingMask = camera.cullingMask;
            camera.cullingMask = 0;
        }

        private static void OnEndCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (s_ModifiedCamera != camera)
            {
                return;
            }

            camera.cullingMask = s_OriginalCullingMask;
            s_ModifiedCamera = null;
        }

        /// <summary>
        /// このScene Viewへ、ワープ後のシーンオブジェクトコピーを描画します。
        /// 呼び出し側（<see cref="OrthoSceneViewDriver"/>）が既にRepaintイベント・
        /// Orthographic判定を済ませている前提です。
        /// </summary>
        internal static void Draw(SceneView sceneView)
        {
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            if (!state.OrthoLogGridEnabled)
            {
                return;
            }

            Material material = OrthoPreviewShaderProvider.GetOrCreateMaterial();
            if (material == null)
            {
                return;
            }

            if (s_TargetsDirty)
            {
                RefreshTargets();
            }

            if (s_Targets.Count == 0)
            {
                return;
            }

            Camera camera = sceneView.camera;
            Transform camT = camera.transform;
            OrthographicViewSettings settings = OrthoWarpCameraSelection.ResolveSceneViewSettings(camera, state);
            if (!settings.TryGetRenderExtents(out Vector3 renderExtents))
            {
                return;
            }

            Vector3 physicalWarpOrigin=OrthoWarpCameraSelection.ResolveWarpOrigin(camera,state);
            if(!OrthoWarpCameraSelection.TryResolveWarpOrigin(
                    sceneView,state,out Omni.Logical.Position3 logicalWarpOrigin))
            {
                return;
            }

            // ワープ原点（ScaleView_Plan P節）。camPos + forward*offsetとして構成されるため、
            // Right/Up成分は常にカメラの現在位置と一致する（視点回転でも画面中央からズレない）。
            // 深度オフセット自体はcameraDistance（=orthographicSize*2）経由のズームジャンプを
            // 含まない蓄積値のため、Ctrl+ホイールの拡大縮小ではZ窓の中心がズレず、かつ奥行き
            // 移動で実際に通り過ぎた対象は正しく背後に消える（J-3-a/c/d節）。
            material.SetVector(CamPosId,physicalWarpOrigin);
            material.SetFloat(DepthOffsetId, state.OrthoWarpDepthOffset);
            material.SetVector(CamRightId, camT.right);
            material.SetVector(CamUpId, camT.up);
            material.SetVector(CamForwardId, camT.forward);
            material.SetFloat(HwId, renderExtents.x);
            material.SetFloat(HhId, renderExtents.y);
            material.SetFloat(DzId, renderExtents.z);

            // シェーダーのOrthoBoundedへ渡す_OrthoWarp_SmaxX/Y/Zは、画面上の到達点（SmaxX/Y/Z）
            // ではなく、選択データ型のq_maxでちょうどそこへ到達するよう再チューニングした
            // 内部パラメータ（Smax_curve、ScaleView_Plan Q-4節）。CPU側のOrthographicViewSettings.
            // TryMapと同じ値を渡すことで、グリッド・オブジェクト双方の到達点を一致させる。
            material.SetFloat(SmaxXId, settings.SmaxCurveX);
            material.SetFloat(SmaxYId, settings.SmaxCurveY);
            material.SetFloat(SmaxZId, settings.SmaxCurveZ);

            // 論理 Near Clip。平行投影では放射ワープを通さないため、シェーダー側は
            // 圧縮前のカメラ相対論理ベクトルの前方成分をそのまま使って平面クリップできます
            // （四隅の過剰クリップ補正が要らない唯一の経路）。float の表現域を下回る極小値は
            // 0 へ潰れますが、その場合の意味は「カメラ位置そのものより手前だけを切る」で
            // 正しい側です。
            Omni.Logical.Scalar logicalNear = state.NearClip;
            material.SetFloat(
                NearId,
                logicalNear.TryToFloat(out float shaderNear)
                    ? shaderNear
                    : 0f);

            for (int i = s_Targets.Count - 1; i >= 0; i--)
            {
                MeshRenderer renderer = s_Targets[i];
                if (renderer == null)
                {
                    s_Targets.RemoveAt(i);
                    continue;
                }

                if (!renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                    SceneVisibilityManager.instance.IsHidden(renderer.gameObject))
                {
                    continue;
                }

                if (!renderer.TryGetComponent(out MeshFilter meshFilter) || meshFilter.sharedMesh == null)
                {
                    continue;
                }

                if(RadialGlobalRenderSystem.IsWarpExcluded(renderer)||
                    !Omni.Logical.RenderPose.TryResolve(renderer.transform,out Omni.Logical.RenderPose pose)||
                    !Omni.Rendering.Radial.DrawTransform.TryCreate(
                        logicalWarpOrigin,in pose,out Omni.Rendering.Radial.DrawTransform radialTransform))
                {
                    continue;
                }

                // 元マテリアルの色・テクスチャだけを流用する簡易表示です。PBR・影・GIは
                // 再現しません（合意済みの「編集確認用の簡易表示」、ScaleView_Plan E-3節）。
                // 発光オブジェクト（今回の太陽等）はBaseMap/BaseColorが空でEmissionMap/
                // EmissionColorだけが設定されていることが多く、Emissionを見ないと
                // 見た目の主役を取りこぼして真っ白になる。EmissionColorの輝度が非ゼロなら
                // Emission側を優先し、なければBase側（レガシーMainTex/Colorも含む）を使う。
                Material sourceMaterial = renderer.sharedMaterial;
                ResolveDisplayTextureAndColor(sourceMaterial, out Texture texture, out Color color);
                material.mainTexture = texture;
                material.SetColor(ColorId, color);
                WritePose(material,in radialTransform);

                material.SetPass(0);
                Graphics.DrawMeshNow(meshFilter.sharedMesh,Matrix4x4.identity);
            }
        }

        /// <summary>
        /// 現在のMeshの論理姿勢を、即時描画専用の共有Materialへ設定します。
        /// <see cref="Graphics.DrawMeshNow"/>はMaterialPropertyBlockを受け取れないため、
        /// SetPass直前に対象ごとの値を設定してから、有限な単位行列で描画します。
        /// </summary>
        /// <param name="material">非保存のOrthographicプレビュー用Material。</param>
        /// <param name="radialTransform">ワープ原点から見た相対中心とobject-to-logical基底。</param>
        private static void WritePose(Material material,in Omni.Rendering.Radial.DrawTransform radialTransform)
        {
            if(material==null)
            {
                return;
            }

            Vector3 relative=radialTransform.RelativePositionMantissa;
            material.SetVector(
                ObjectRelativeId,new Vector4(relative.x,relative.y,relative.z,0.0f));
            material.SetVector(
                ObjectExponentsId,new Vector4(
                    radialTransform.RelativePositionExponent,
                    radialTransform.BasisExponent,
                    0.0f,
                    0.0f));
            material.SetVector(ObjectBasisRow0Id,radialTransform.BasisRow0);
            material.SetVector(ObjectBasisRow1Id,radialTransform.BasisRow1);
            material.SetVector(ObjectBasisRow2Id,radialTransform.BasisRow2);
        }

        /// <summary>
        /// 元マテリアルから、簡易表示に使うテクスチャと色を1組だけ選びます。
        /// 太陽のような発光オブジェクトはBaseMap/BaseColorが白紙（テクスチャなし・白色）で
        /// EmissionMap/EmissionColorだけに実際の見た目が入っていることが多いため、
        /// EmissionColorの輝度が非ゼロならEmission側を優先します。
        /// </summary>
        private static void ResolveDisplayTextureAndColor(
            Material sourceMaterial, out Texture texture, out Color color)
        {
            texture = null;
            color = Color.white;

            if (sourceMaterial == null)
            {
                return;
            }

            if (sourceMaterial.HasProperty(SourceEmissionColorId))
            {
                Color emissionColor = sourceMaterial.GetColor(SourceEmissionColorId);
                if (emissionColor.maxColorComponent > 0.01f)
                {
                    texture = sourceMaterial.HasProperty(SourceEmissionMapId)
                        ? sourceMaterial.GetTexture(SourceEmissionMapId)
                        : null;
                    color = emissionColor;
                    return;
                }
            }

            // Material.mainTexture/colorは、該当プロパティを持たないマテリアルに対しても
            // 例外を投げず既定値（null/白）を返す仕様（BaseMap/BaseColor・レガシー
            // MainTex/Colorのどちらも自動解決する）。
            texture = sourceMaterial.mainTexture;
            color = sourceMaterial.color;
        }

        private static void RefreshTargets()
        {
            s_Targets.Clear();

            var renderers = Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude);
            foreach (MeshRenderer renderer in renderers)
            {
                if (renderer == null)
                {
                    continue;
                }

                s_Targets.Add(renderer);
            }

            s_TargetsDirty = false;
        }

        /// <summary>
        /// このカメラが「対数グリッドが有効なOrthographic Scene View」の、まさに今描画中の
        /// カメラかどうかを判定します。既存<c>RadialGlobalEditorDriver.ResolveDriver</c>と
        /// 同じ、<see cref="SceneView.currentDrawingSceneView"/>による判定パターンです。
        /// </summary>
        private static bool IsTargetSceneViewCamera(Camera camera)
        {
            if (camera == null || camera.cameraType != CameraType.SceneView || !camera.orthographic)
            {
                return false;
            }

            SceneView sceneView = SceneView.currentDrawingSceneView;
            if (sceneView == null || sceneView.camera != camera)
            {
                return false;
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            return state.OrthoLogGridEnabled;
        }
    }
}
