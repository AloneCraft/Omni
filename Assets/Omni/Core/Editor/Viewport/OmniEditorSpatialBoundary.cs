using System;
using System.Collections.Generic;
using BigInteger = System.Numerics.BigInteger;
using Omni.Core;
using Omni.Diagnostics;
using Omni.Editor.Diagnostics;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using Omni.Editor.SceneViewRadial;
using Omni;
using Omni.Localization;
using UnityEditor;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Viewport
{
    /// <summary>
    /// Unity標準編集空間の±<see cref="Omni.Logical.PhysicalSafety.Limit"/>（既定10,000m）境界、ギズモロック、境界グリッドを一元管理します。
    /// 境界の距離は<see cref="FloatLimit"/>の1つだけで、標準Scene Viewの「floatで表現できません」の警告のしきい値と同じ値です。
    /// Inspectorの数値編集とシリアライズ値には制限を加えません。
    /// </summary>
    [InitializeOnLoad]
    internal static class OmniEditorSpatialBoundary
    {
        internal static float FloatLimit=>Omni.Logical.PhysicalSafety.Limit;
        /// <summary>論理座標として表現可能な配置範囲の正側上限です。</summary>
        internal static readonly Omni.Logical.Scalar Limit = Omni.Logical.Scalar.MaxValue;

        private const int MaximumGridLinesPerAxis = 201;
        /// <summary>
        /// 距離LODが使う、カメラから格子平面までの距離の下限（基準格子の刻み単位）です。
        /// 0だと平面が完全にedge-onになり距離モデルが発散するため、そこだけを防ぎます。
        /// </summary>
        private static readonly Omni.Logical.Scalar GridTen = Omni.Logical.ScalarField.FromString("10");
        private static readonly Omni.Logical.Scalar GridTenth = Omni.Logical.ScalarField.FromString("0.1");
        private static readonly Omni.Logical.Scalar GridHalf = Omni.Logical.ScalarField.FromString("0.5");
        private static readonly Omni.Logical.Scalar MinimumGridPlaneDistanceInSteps = GridHalf;
        /// <summary>
        /// 10進LOD指数の上限。最大strideと1軸の線数を掛けても
        /// <see cref="Omni.Logical.Scalar"/>を溢れない最大値を起動時に求めます。
        /// </summary>
        internal static readonly int MaximumGridLodExponent = CalculateMaximumGridLodExponent();
        // LogicalScalarの表現上限は同一domain中に変化しません。カメラ移動で固定グリッドの
        // キャッシュが無効になるたび、10^nを先頭から再探索しないよう一度だけ求めます。
        private static readonly int MaximumGridScaleExponent = CalculateMaximumGridScaleExponent();
        // Logicalの固定小数点ではNewton法は十数回で収束します。壊れた入力でもSceneView.Repaintを
        // 占有し続けないよう、グリッド専用整数平方根には明示的な反復上限を設けます。
        private const float AxisLineWidth = 2.0f;
        private const float BoundaryLineWidth = 1.0f;
        private const float AxisEndpointRadiusPixels = 5.0f;
        private const int AxisEndpointSegments = 16;
        private const float OccludedOverlayAlpha = 0.5f;
        /// <summary>境界キューブの面の不透明度。グリッド線の強さ設定とは独立した固定値です。</summary>
        private const float BoundaryFaceOpacity = 0.25f;
        private static readonly List<RadialRendererTransientSuppressionLease> HiddenRenderers =
            new();
        /// <summary>
        /// 境界キューブの6面を、8隅（bit0=X, bit1=Y, bit2=Zで正側=1）の頂点indexで表します。
        /// 5列目は面の法線軸（0=X, 1=Y, 2=Z）で、<see cref="GetGridPlaneColor"/>の色選びに使います。
        /// </summary>
        // 面と辺は必ず同じ±FloatLimitの8隅を共有します。以前の5m面内膨張は遠景では
        // 小さくても、カメラが境界へ接近すると大きな画面差になり、面と線が分離しました。
        // ラスタライズ境界は後段の1px辺描画で覆い、幾何そのものはずらしません。
        private static readonly int ProjectionParamsId = Shader.PropertyToID("_ProjectionParams");
        /// <summary>
        /// 境界キューブの面がImmediate-mode描画で<see cref="GL.GetGPUProjectionMatrix"/>へ渡す
        /// renderIntoTextureを、<c>_ProjectionParams.x</c>（Unity/URP自身が現在の描画対象に対して
        /// 設定する、常に正しいY反転フラグ）から直接判定します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>_ProjectionParams.x</c>は、標準レンダラー（<see cref="RadialVertexHooks"/>相当の
        /// シェーダーフックが<c>positionNDC</c>で使うのと同じ値）がスクリーン座標の向きを合わせる
        /// ために使う、Unity自身が管理する規約です。実測（DX12のScene View、
        /// <c>RenderTexture.active</c>が実際に非nullの"SceneView RT"だった瞬間）で
        /// <c>_ProjectionParams=(-1.00, ...)</c>＝反転が必要、という値が確認できました。
        /// </para>
        /// <para>
        /// 却下済みの仮説（同じ不具合の再調査で繰り返さないこと）:
        /// </para>
        /// <list type="number">
        /// <item>「<c>SystemInfo.graphicsUVStartsAtTop</c>単独でよい」— 辺が
        /// <c>Handles</c>の2D GUI描画だった時代の前提で、辺が<see cref="OmniGridDepthRenderer"/>
        /// 経由のGPUクリップ空間描画へ移った現在は成立しません。</item>
        /// <item>「常に<c>false</c>固定でよい」— <c>Camera.WorldToScreenPoint</c>を地上真値とした
        /// 回帰テストがこれを支持していましたが、<c>WorldToScreenPoint</c>はCPU側の論理スクリーン
        /// 座標（常にY-up・下原点）を返すだけで、実際のレンダーターゲットのGPU側フリップ規約を
        /// 一切考慮しません。標準レンダラーが正しく表示されている（＝画面上で正しい向き）という
        /// 事実そのものが「<c>_ProjectionParams.x</c>を無視してよい」ことの証明にはならず、
        /// 実測すると面だけが辺・標準レンダラーに対して上下反転していました
        /// （画面上で固定物体との比較で確認済み）。</item>
        /// <item>「<see cref="RenderTexture.active"/>の実値で判定すればよい
        /// （<c>graphicsUVStartsAtTop &amp;&amp; RenderTexture.active != null</c>）」—
        /// これ自体は実測上たまたま正しい値（true）を返しますが、<c>_ProjectionParams.x</c>という
        /// Unity自身の直接の答えがある以上、周辺状況からの推測を経由する理由がありません。</item>
        /// </list>
        /// </remarks>
        internal static bool ShouldFlipImmediateModeProjection()
        {
            return Shader.GetGlobalVector(ProjectionParamsId).x < 0.0f;
        }
        private static readonly int[,] BoundaryFaces =
        {
            { 0, 2, 6, 4, 0 }, // X- (YZ平面、X軸色)
            { 1, 3, 7, 5, 0 }, // X+
            { 0, 1, 5, 4, 1 }, // Y- (XZ平面、Y軸色)
            { 2, 3, 7, 6, 1 }, // Y+
            { 0, 1, 3, 2, 2 }, // Z- (XY平面、Z軸色)
            { 4, 5, 7, 6, 2 }, // Z+
        };
        /// <summary>
        /// 境界キューブの12辺を、8隅を結ぶ頂点indexの組で表します。4本ずつ「どの軸方向に
        /// 伸びるか」でまとまっており（X方向/Y方向/Z方向）、<see cref="GetBoundaryEdgeColor"/>
        /// がその軸番号（<c>i/4</c>）から辺の色（辺が伸びる軸自身の軸色）を決めます。
        /// </summary>
        private static readonly int[,] BoundaryEdges =
        {
            { 0, 1 }, { 2, 3 }, { 4, 5 }, { 6, 7 }, // X方向に伸びる辺 → X軸色
            { 0, 2 }, { 1, 3 }, { 4, 6 }, { 5, 7 }, // Y方向に伸びる辺 → Y軸色
            { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 }, // Z方向に伸びる辺 → Z軸色
        };
        private static readonly Vector3[] GuiLineBuffer = new Vector3[2];
        private static readonly Vector3[] CircleBuffer = new Vector3[AxisEndpointSegments + 1];

        // 境界キューブの面を3D immediate描画するための資源です（DrawBoundaryCubeFaces参照）。
        private static Mesh s_BoundaryFaceMesh;
        private static float s_BoundaryFaceMeshLimit;
        private static readonly Vector3[] BoundaryMappedFaceVertexBuffer = new Vector3[24];
        private static readonly Vector4[] BoundaryFaceRawAndWeightBuffer = new Vector4[24];
        private static readonly float[] BoundaryFaceLog2WeightBuffer = new float[24];
        private static Material s_BoundaryFaceMaterial;
        private static bool s_BoundaryFaceShaderMissingLogged;

        // 実GPU検証は面と辺を別々に撮影し、同じ画面座標へ到達することを比較します。
        // 既定値は通常描画そのものであり、Verifier終了時に必ずResetします。
        internal static bool SuppressBoundaryFacesForTesting { get; set; }
        internal static bool SuppressBoundaryEdgesForTesting { get; set; }
        internal static int BoundaryFaceIndexForTesting { get; set; } = -1;
        internal static float BoundaryFaceOpacityForTesting { get; set; } = float.NaN;

        /// <summary>
        /// 安全境界の塗りつぶし面は通常編集ではシーンを覆うため、Viewごとの明示設定でのみ描きます。
        /// 診断用の抑止は、ユーザー設定より優先します。
        /// </summary>
        internal static bool ShouldDrawBoundaryFaces(OmniViewState state) =>
            !SuppressBoundaryFacesForTesting &&
            state != null &&
            state.ShowSafetyBoundaryFaces;
        private static readonly int BoundaryColorId = Shader.PropertyToID("_Color");
        private static readonly int BoundaryWarpCamPosId = Shader.PropertyToID("_WarpCamPos");
        private static readonly int BoundaryVPId = Shader.PropertyToID("_BoundaryVP");
        private static readonly int BoundaryClipVPId = Shader.PropertyToID("_BoundaryClipVP");
        private static readonly Vector3[] BoundaryCornerBuffer = new Vector3[8];
        // beginCameraRenderingで適用された投影はendCameraRendering内でCameraから復元されるため、
        // duringSceneGuiからCameraを読み直してもシーン深度と同じ条件を得られません。
        // Scene Viewごとの一回のRepaintだけに属する値をここで受け渡し、描画後に必ず破棄します。
        private static readonly Dictionary<EntityId, EffectiveProjectionFrame>
            EffectiveProjectionFrames = new();
        private static readonly List<EntityId> DeadEffectiveProjectionFrameIds = new();
        private static readonly Dictionary<EntityId, GridBuildClaim> GridBuildClaims = new();
        private static readonly List<EntityId> DeadGridBuildClaimIds = new();
        private static ulong s_EffectiveProjectionRepaintSequence;
        // GPU深度グリッドへ提出する派生Primitiveです。Scene Viewごとにフレームで再構築し、
        // Rendererや前フレームのスクリーン矩形を保持しません。
        private static readonly List<OmniGridDepthLine> GpuGridLines = new();
        private static readonly Dictionary<EntityId, FixedGridCache> FixedGridCaches = new();
        private static readonly List<EntityId> DeadFixedGridCacheIds = new();
        private static readonly List<OmniGridDepthQuad> GpuGridQuads = new();
        private static bool s_UseGpuGrid;
        private static int s_LastFrameGpuGridLineCount;
        private static int s_LastFrameGpuGridQuadCount;
        private static bool s_LastFrameFixedGridCacheHit;
        /// <summary>
        /// 直近のRepaintで確定した軸ラベルの矩形数です。GPU glyph化に失敗してIMGUIへ縮退した
        /// 場合でも増えるため、<c>s_LastFrameGpuGridQuadCount</c>と比べるとラベルが
        /// 「生成されているがGPU経路に乗っていない」状態を外から区別できます。
        /// </summary>
        private static int s_LastFrameLabelRectCount;
        /// <summary>
        /// このRepaintで、軸ラベルの少なくとも1つがIMGUI（<c>GUI.Label</c>）へ縮退したかです。
        /// IMGUIの描画は即時実行でPrimitiveとして残らないため、固定グリッドキャッシュでは
        /// 再生できません。再生できないフレームを「完全」と記録すると、次以降のキャッシュ再生で
        /// ラベルだけが消えます（UB-016）。
        /// </summary>
        private static bool s_GridLabelFellBackToImgui;
        /// <summary>
        /// キャッシュ再生が1 passも描けず、同じRepaintで完全提出へ戻した回数です。
        /// 復旧が1フレームで終わるため、外から観測できるようにここへ積算します。
        /// </summary>
        private static int s_GridReplayResubmitCount;
        private static Camera s_GpuGridCamera;
        private static Rect s_GpuGridRect;
        private static Matrix4x4 s_GpuGridCpuProjection;
        private static Matrix4x4 s_GpuGridProjection;
        private static float s_GpuGridNearClip;
        private static float s_GpuGridFarClip;
        private static EntityId s_GpuGridRenderTargetId;
        // 面(_BoundaryVP)と同じY反転規約をTryCreateGpuClipVertexへ渡すためのフレーム内
        // キャッシュです。Shader.GetGlobalVectorを頂点ごとに呼ばないよう、DrawBoundaryGridの
        // 先頭で1回だけ評価します（ShouldFlipImmediateModeProjectionのdoc参照）。
        private static bool s_GpuGridFlipY;
        private static readonly List<Rect> LabelRects = new();

        /// <summary>
        /// 1回のScene View Repaintでグリッド構築入口を一度だけ所有するための記録です。
        /// ViewとCameraの実体も保持し、破棄後にEntityIdが再利用されても別Viewを抑止しません。
        /// </summary>
        private sealed class GridBuildClaim
        {
            internal SceneView SceneView;
            internal Camera Camera;
            internal EntityId SceneViewId;
            internal EntityId CameraId;
            internal ulong RepaintSequence;
        }

        internal sealed class EffectiveProjectionFrame
        {
            internal SceneView SceneView;
            internal Camera Camera;
            internal EntityId SceneViewId;
            internal EntityId CameraId;
            internal ulong RepaintSequence;
            internal bool HasProjection;
            internal Matrix4x4 Projection;
            internal float NearClipPlane;
            internal float FarClipPlane;
            internal int PixelWidth;
            internal int PixelHeight;
            // 同じ描画でシーンが使ったcamera packetです。安全域の面・辺はこれだけを
            // Radialの正本にし、設定元RadialCameraから曲線や視点を組み直しません。
            internal bool HasCameraPacket;
            internal RadialGlobalRenderSystem.SharedCameraPacket CameraPacket;
        }

        internal readonly struct EffectiveProjectionSnapshot
        {
            internal readonly Matrix4x4 Projection;
            internal readonly float NearClipPlane;
            internal readonly float FarClipPlane;
            internal readonly int PixelWidth;
            internal readonly int PixelHeight;
            internal readonly ulong RepaintSequence;
            internal readonly bool HasCameraPacket;
            internal readonly RadialGlobalRenderSystem.SharedCameraPacket CameraPacket;

            internal EffectiveProjectionSnapshot(EffectiveProjectionFrame frame)
            {
                Projection = frame.Projection;
                NearClipPlane = frame.NearClipPlane;
                FarClipPlane = frame.FarClipPlane;
                PixelWidth = frame.PixelWidth;
                PixelHeight = frame.PixelHeight;
                RepaintSequence = frame.RepaintSequence;
                HasCameraPacket = frame.HasCameraPacket;
                CameraPacket = frame.CameraPacket;
            }
        }
        private static GUIContent LockContent =>
            EditorGUIUtility.IconContent(
                "LockIcon-On", OmniL10n.Tr("Outside the ±10000m edit boundary. Editable in the Inspector."));
        private static GUIStyle s_MeterLabelStyle;
        private static readonly GUIContent MeterLabelContent = new GUIContent();
        // 軸ラベルの文字と大きさは、同じ値なら毎フレーム作り直さない。降下中は格子の位置が毎フレーム動くが、ラベルの値は
        // 同じ刻みの中で同じ集合を繰り返す(作り直すと、1 フレームに文字列の組み立てと GUIStyle.CalcSize で数千回確保した)。
        private const int LabelCacheLimit = 512;
        private static readonly Dictionary<Omni.Logical.Scalar, string> AxisLabelTexts = new Dictionary<Omni.Logical.Scalar, string>();
        private static readonly Dictionary<string, Vector2> MeterLabelSizes = new Dictionary<string, Vector2>();
        private static Font s_GpuGridFont;
        private static int s_GpuGridFontSize = 12;
        private static Texture s_GpuGridFontTexture;
        private static readonly Vector2[] LabelOutlineOffsets =
        {
            new Vector2(-1.0f, -1.0f), new Vector2(0.0f, -1.0f), new Vector2(1.0f, -1.0f),
            new Vector2(-1.0f, 0.0f),                               new Vector2(1.0f, 0.0f),
            new Vector2(-1.0f, 1.0f),  new Vector2(0.0f, 1.0f),  new Vector2(1.0f, 1.0f),
        };
        internal static int BoundaryFaceCount => BoundaryFaces.GetLength(0);

        /// <summary>
        /// 境界面がシーン画素より手前だった場合のStraight Alpha合成期待値です。
        /// 実描画ではShaderの深度テストが「手前か」を決め、この式をBlend stateが適用します。
        /// </summary>
        internal static Color BlendBoundaryFaceForTesting(Color scene, Color face)
        {
            float inverseAlpha = 1.0f - face.a;
            return new Color(
                face.r * face.a + scene.r * inverseAlpha,
                face.g * face.a + scene.g * inverseAlpha,
                face.b * face.a + scene.b * inverseAlpha,
                face.a + scene.a * inverseAlpha);
        }
        internal static int BoundaryEdgeCount => BoundaryEdges.GetLength(0);
        /// <summary>正負3軸に描く中空円マーカーの合計数です。</summary>
        internal static int AxisEndpointCount => 6;
        /// <summary>対数線を曲線分割せず両端だけで2D化することを示します。</summary>
        internal static int ProjectedRadialLinePointCount => 2;


        static OmniEditorSpatialBoundary()
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
            Camera.onPreCull += OnCameraPreCull;
            Camera.onPostRender += OnCameraPostRender;
            EditorApplication.hierarchyWindowItemByEntityIdOnGUI += OnHierarchyItemGui;
            // Unity標準のScene View選択はduringSceneGuiより前にMouseDown/MouseUpを
            // Usedへ変えるため、Radial専用の入力所有権はbeforeSceneGuiで確定します。
            // 境界・輪郭・ギズモの描画順はOnSceneGuiに残します。
            SceneView.beforeSceneGui += OnBeforeSceneGui;
            SceneView.duringSceneGui += OnSceneGui;
            AssemblyReloadEvents.beforeAssemblyReload += RestoreHiddenRenderers;
            EditorApplication.quitting += RestoreHiddenRenderers;
            EditorApplication.quitting += ClearFixedGridCaches;
            AssemblyReloadEvents.beforeAssemblyReload += ClearFixedGridCaches;
            EditorApplication.quitting += ClearEffectiveProjectionFrames;
            AssemblyReloadEvents.beforeAssemblyReload += ClearEffectiveProjectionFrames;
            EditorApplication.quitting += ClearGridBuildClaims;
            AssemblyReloadEvents.beforeAssemblyReload += ClearGridBuildClaims;
            EditorApplication.update += PruneFixedGridCaches;
            EditorApplication.update += PruneEffectiveProjectionFrames;
            EditorApplication.update += PruneGridBuildClaims;
        }

        private static void OnBeforeSceneGui(SceneView sceneView)
        {
            if (sceneView == null || sceneView.camera == null)
            {
                return;
            }

            HideUnityStandardGrid(sceneView);
            if (Event.current != null && Event.current.type == EventType.Repaint)
            {
                BeginEffectiveProjectionFrame(sceneView);
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            Omni.Logical.LinearReferenceMeshRenderer.EnsurePanelPointerInput(
                sceneView, state);
            Omni.Logical.LinearReferenceMeshRenderer.HandleSelfCenteredRadialPicking(
                sceneView, state);
        }

        private static void BeginEffectiveProjectionFrame(SceneView sceneView)
        {
            Camera camera = sceneView != null ? sceneView.camera : null;
            if (camera == null)
            {
                return;
            }

            unchecked
            {
                s_EffectiveProjectionRepaintSequence++;
                if (s_EffectiveProjectionRepaintSequence == 0UL)
                {
                    s_EffectiveProjectionRepaintSequence = 1UL;
                }
            }

            EntityId cameraId = camera.GetEntityId();
            EffectiveProjectionFrames[cameraId] = new EffectiveProjectionFrame
            {
                SceneView = sceneView,
                Camera = camera,
                SceneViewId = sceneView.GetEntityId(),
                CameraId = cameraId,
                RepaintSequence = s_EffectiveProjectionRepaintSequence,
            };
        }

        /// <summary>
        /// <see cref="RadialGlobalRenderSystem"/>がScene Viewを描き終え、Cameraを復元する直前に
        /// 呼び出します。begin側で待機中の同じCameraだけを更新し、別Viewや前回値は採用しません。
        /// </summary>
        internal static void RecordEffectiveProjection(
            Camera camera, Matrix4x4 projection, float nearClipPlane, float farClipPlane)
        {
            if (camera == null || camera.cameraType != CameraType.SceneView ||
                !float.IsFinite(nearClipPlane) || nearClipPlane <= 0.0f ||
                !float.IsFinite(farClipPlane) || farClipPlane <= nearClipPlane ||
                !IsFiniteProjection(projection))
            {
                return;
            }

            EntityId cameraId = camera.GetEntityId();
            if (!EffectiveProjectionFrames.TryGetValue(
                    cameraId, out EffectiveProjectionFrame frame) ||
                frame.Camera != camera ||
                frame.SceneView == null ||
                frame.SceneView.camera != camera ||
                frame.SceneViewId != frame.SceneView.GetEntityId() ||
                frame.CameraId != cameraId)
            {
                return;
            }

            frame.Projection = projection;
            frame.NearClipPlane = nearClipPlane;
            frame.FarClipPlane = farClipPlane;
            frame.PixelWidth = camera.pixelWidth;
            frame.PixelHeight = camera.pixelHeight;
            // packetはこのCameraのbeginで公開され、endのこの時点まで同じ描画の値です。
            frame.HasCameraPacket = RadialGlobalRenderSystem.TryGetSharedCameraPacket(
                cameraId, out frame.CameraPacket);
            frame.HasProjection = true;
        }

        private static bool TryGetEffectiveProjection(
            SceneView sceneView, out EffectiveProjectionSnapshot snapshot)
        {
            snapshot = default;
            Camera camera = sceneView != null ? sceneView.camera : null;
            if (camera == null)
            {
                return false;
            }

            EntityId cameraId = camera.GetEntityId();
            if (!EffectiveProjectionFrames.TryGetValue(
                    cameraId, out EffectiveProjectionFrame frame) ||
                !frame.HasProjection ||
                frame.Camera != camera ||
                frame.SceneView != sceneView ||
                frame.SceneViewId != sceneView.GetEntityId() ||
                frame.CameraId != cameraId ||
                frame.PixelWidth != camera.pixelWidth ||
                frame.PixelHeight != camera.pixelHeight)
            {
                return false;
            }

            snapshot = new EffectiveProjectionSnapshot(frame);
            return true;
        }

        private static bool IsFiniteProjection(in Matrix4x4 projection)
        {
            for (int index = 0; index < 16; index++)
            {
                if (!float.IsFinite(projection[index]))
                {
                    return false;
                }
            }
            return true;
        }

        private static void ConsumeEffectiveProjectionFrame(SceneView sceneView)
        {
            Camera camera = sceneView != null ? sceneView.camera : null;
            if (camera == null)
            {
                return;
            }

            EntityId cameraId = camera.GetEntityId();
            if (EffectiveProjectionFrames.TryGetValue(
                    cameraId, out EffectiveProjectionFrame frame) &&
                frame.SceneView == sceneView &&
                frame.Camera == camera)
            {
                EffectiveProjectionFrames.Remove(cameraId);
            }
        }

        private static void PruneEffectiveProjectionFrames()
        {
            if (EffectiveProjectionFrames.Count == 0)
            {
                return;
            }

            DeadEffectiveProjectionFrameIds.Clear();
            foreach (KeyValuePair<EntityId, EffectiveProjectionFrame> pair
                     in EffectiveProjectionFrames)
            {
                EffectiveProjectionFrame frame = pair.Value;
                if (frame == null ||
                    frame.SceneView == null ||
                    frame.Camera == null ||
                    frame.SceneView.camera != frame.Camera ||
                    frame.SceneView.GetEntityId() != frame.SceneViewId ||
                    frame.Camera.GetEntityId() != frame.CameraId)
                {
                    DeadEffectiveProjectionFrameIds.Add(pair.Key);
                }
            }

            for (int i = 0; i < DeadEffectiveProjectionFrameIds.Count; i++)
            {
                EffectiveProjectionFrames.Remove(DeadEffectiveProjectionFrameIds[i]);
            }
            DeadEffectiveProjectionFrameIds.Clear();
        }

        internal static void ClearEffectiveProjectionFrames()
        {
            EffectiveProjectionFrames.Clear();
            DeadEffectiveProjectionFrameIds.Clear();
        }

        internal static void BeginEffectiveProjectionFrameForTesting(SceneView sceneView) =>
            BeginEffectiveProjectionFrame(sceneView);

        internal static bool TryGetEffectiveProjectionForTesting(
            SceneView sceneView, out EffectiveProjectionSnapshot snapshot) =>
            TryGetEffectiveProjection(sceneView, out snapshot);

        internal static void ConsumeEffectiveProjectionFrameForTesting(SceneView sceneView) =>
            ConsumeEffectiveProjectionFrame(sceneView);

        /// <summary>
        /// OmniがXYZ平面グリッドを所有するScene Viewでは、Unity標準Gridを非表示にします。
        /// </summary>
        private static void HideUnityStandardGrid(SceneView sceneView)
        {
            if (sceneView != null)
            {
                sceneView.showGrid = false;
            }
        }

        /// <summary>
        /// Layoutや入力イベントからグリッド構築入口へ入らないよう、Repaintだけを許可します。
        /// </summary>
        private static bool ShouldDispatchGridBuild(EventType eventType) =>
            eventType == EventType.Repaint;

        private static bool TryClaimGridBuild(SceneView sceneView, ulong repaintSequence)
        {
            Camera camera = sceneView != null ? sceneView.camera : null;
            if (camera == null || repaintSequence == 0UL)
            {
                return false;
            }

            EntityId sceneViewId = sceneView.GetEntityId();
            EntityId cameraId = camera.GetEntityId();
            if (GridBuildClaims.TryGetValue(cameraId, out GridBuildClaim claim) &&
                claim.SceneView == sceneView &&
                claim.Camera == camera &&
                claim.SceneViewId == sceneViewId &&
                claim.CameraId == cameraId &&
                claim.RepaintSequence == repaintSequence)
            {
                return false;
            }

            GridBuildClaims[cameraId] = new GridBuildClaim
            {
                SceneView = sceneView,
                Camera = camera,
                SceneViewId = sceneViewId,
                CameraId = cameraId,
                RepaintSequence = repaintSequence,
            };
            return true;
        }

        private static void PruneGridBuildClaims()
        {
            if (GridBuildClaims.Count == 0)
            {
                return;
            }

            DeadGridBuildClaimIds.Clear();
            foreach (KeyValuePair<EntityId, GridBuildClaim> pair in GridBuildClaims)
            {
                GridBuildClaim claim = pair.Value;
                if (claim == null ||
                    claim.SceneView == null ||
                    claim.Camera == null ||
                    claim.SceneView.camera != claim.Camera ||
                    claim.SceneView.GetEntityId() != claim.SceneViewId ||
                    claim.Camera.GetEntityId() != claim.CameraId)
                {
                    DeadGridBuildClaimIds.Add(pair.Key);
                }
            }

            for (int i = 0; i < DeadGridBuildClaimIds.Count; i++)
            {
                GridBuildClaims.Remove(DeadGridBuildClaimIds[i]);
            }
            DeadGridBuildClaimIds.Clear();
        }

        private static void ClearGridBuildClaims()
        {
            GridBuildClaims.Clear();
            DeadGridBuildClaimIds.Clear();
        }

        internal static void HideUnityStandardGridForTesting(SceneView sceneView) =>
            HideUnityStandardGrid(sceneView);

        internal static bool ShouldDispatchGridBuildForTesting(EventType eventType) =>
            ShouldDispatchGridBuild(eventType);

        internal static bool TryClaimGridBuildForTesting(
            SceneView sceneView, ulong repaintSequence) =>
            TryClaimGridBuild(sceneView, repaintSequence);

        internal static void ClearGridBuildClaimsForTesting() =>
            ClearGridBuildClaims();

        internal static bool ShouldLockGizmo(
            GameObject target, SceneViewWarpMode mode)
        {
            if (target == null)
            {
                return false;
            }

            // 中立化された対象は最優先でロックします。Unity Transformが 0 / 1 のプレースホルダに
            // なっているため、下の値ベース判定では「安全域内」に見えてしまい、最も守るべき対象が
            // 素通りします。ドラッグを許すとLogicalTransform.Updateが中立値を論理姿勢へ
            // 取り込もうとするため、ここで止めるのが正しい層です。
            if (IsPoseNeutralized(target.transform))
            {
                return true;
            }

            if (mode == SceneViewWarpMode.Radial && HasOwner(target.transform))
            {
                return false;
            }

            return IsPositionOutside(target.transform) || IsScaleOutside(target.transform);
        }

        /// <summary>
        /// 安全域外のためUnity Transformが論理姿勢の正本ではない（プレースホルダ、または
        /// 精度を落とした写しのいずれか）対象かを返します。
        /// </summary>
        internal static bool IsPoseNeutralized(Transform target)
        {
            return target != null &&
                target.TryGetComponent(out Omni.Logical.Transform logical) &&
                logical.IsPoseNeutralizedForFiniteProxy;
        }

        /// <summary>
        /// world姿勢が表現不能なため、Unity Transformが実際に中立値（0/1）の
        /// プレースホルダのままの対象かを返します。<see cref="IsPoseNeutralized"/>と異なり、
        /// 安全域は超えているが精度を落とした実値が書かれている対象はfalseになります。
        /// </summary>
        internal static bool IsTransformPlaceholder(Transform target)
        {
            return target != null &&
                target.TryGetComponent(out Omni.Logical.Transform logical) &&
                logical.IsUnityTransformPlaceholder;
        }

        internal static bool IsPositionOutside(Transform transform)
        {
            if (transform == null)
            {
                return false;
            }

            Vector3 position = transform.position;
            return !IsFinite(position) ||
                Mathf.Abs(position.x) > FloatLimit ||
                Mathf.Abs(position.y) > FloatLimit ||
                Mathf.Abs(position.z) > FloatLimit;
        }

        internal static bool IsScaleOutside(Transform transform)
        {
            if (transform == null)
            {
                return false;
            }

            Vector3 scale = transform.lossyScale;
            return !IsFinite(scale) ||
                Mathf.Abs(scale.x) > FloatLimit ||
                Mathf.Abs(scale.y) > FloatLimit ||
                Mathf.Abs(scale.z) > FloatLimit;
        }

        private static void OnBeginCameraRendering(
            ScriptableRenderContext _, Camera camera)
        {
            // SRPではbegin/endだけを所有し、Built-in callbackとの二重適用を防ぎます。
            if (GraphicsSettings.currentRenderPipeline != null)
            {
                ApplyCameraBoundary(camera);
            }
        }

        private static void OnEndCameraRendering(
            ScriptableRenderContext _, Camera camera)
        {
            if (GraphicsSettings.currentRenderPipeline != null)
            {
                RestoreHiddenRenderers();
            }
        }

        private static void OnCameraPreCull(Camera camera)
        {
            // Built-inではpreCull/postRenderだけを所有します。
            if (GraphicsSettings.currentRenderPipeline == null)
            {
                ApplyCameraBoundary(camera);
            }
        }

        private static void OnCameraPostRender(Camera camera)
        {
            if (GraphicsSettings.currentRenderPipeline == null)
            {
                RestoreHiddenRenderers();
            }
        }

        private static void ApplyCameraBoundary(Camera camera)
        {
            using var cameraBoundaryScope = OmniPerformanceMarkers.SceneViewCameraBoundary.Auto();
            RestoreHiddenRenderers();
            RadialRendererSuppressionRegistry.AdvanceTransientFrameScope();

            // 復元を先に済ませてから抜けます。全表示モードをONにした瞬間から、
            // この層が隠していたRendererが戻ります。
            if (Omni.Logical.OmniCullingDebug.DisableCulling)
            {
                return;
            }

            if (!TryResolveSceneView(camera, out SceneView sceneView))
            {
                return;
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            SceneViewWarpMode mode = ResolveEffectiveMode(state);
            // hide判定はcamera位置に依存しません。membership/state revisionごとに一度だけ
            // 構築したmode別候補を使い、通常のGarden（候補0）をO(1)にします。
            OmniSceneRendererSnapshot rendererSnapshot =
                OmniSceneRendererRegistry.GetBoundaryCandidates(mode);
            for (int i = 0; i < rendererSnapshot.Count; i++)
            {
                Renderer renderer = rendererSnapshot[i];
                if (renderer == null)
                {
                    // 破棄通知が遅延した場合だけ次のcallbackで一覧を再構築します。
                    // 通常フレームではnull probeを含めた全件走査を行いません。
                    OmniSceneRendererRegistry.MarkDirty();
                    continue;
                }

                // 所属一覧は保持したまま、enabled/active状態だけを描画時に再評価します。
                // 無効化されたRendererへforceRenderingOffを設定すると、再有効化後に
                // 意図せず非表示が焼き付くため、ここでは必ず表示判定を通しません。
                if (!renderer.enabled || !renderer.gameObject.activeInHierarchy)
                {
                    continue;
                }


                // 安全域外のRendererはカリング用Boundsをカメラ周りへ上書きして描いています。
                // ここで隠すと安全域外のコンテンツが丸ごと描かれなくなる（この経路は隠す仕組みでは
                // なく描く仕組み）ので除外します。
                if (Omni.Logical.RenderProxyRegistry.IsCullingBoundsOverridden(renderer))
                {
                    // 「描く」経路のはずなのに非表示が残っているなら、それは以前この層が
                    // 復元し損ねて焼き付いたものです（RestoreHiddenRenderersのdoc参照）。
                    // 毎フレームここで拾って直すので、一度嵌まっても自然に復帰します。
                    // 未対応隔離（IsSourceSuppressed）だけは意図的な非表示なので触りません。
                    if (renderer.forceRenderingOff &&
                        !Omni.Logical.RenderProxyRegistry.IsSourceSuppressed(renderer))
                    {
                        RadialRendererSuppressionRegistry.RestoreTransient(renderer, false);
                    }

                    continue;
                }

                if (renderer.forceRenderingOff ||
                    !TryEvaluateBoundaryCandidates(
                        renderer, out bool unityCandidate, out bool radialCandidate) ||
                    !(mode == SceneViewWarpMode.Radial ? radialCandidate : unityCandidate))
                {
                    continue;
                }

                RadialRendererTransientSuppressionLease lease =
                    RadialRendererSuppressionRegistry.AcquireTransient(
                        renderer,
                        RadialTransientSuppressionOwner.EditorBoundary);
                Omni.Logical.OmniCullingDebug.NoteHidden(renderer, Omni.Logical.OmniHideLayer.EditorBoundary);
                HiddenRenderers.Add(lease);
            }
        }

        /// <summary>
        /// Scene Viewのこのフレームで、Editor境界としてこのTransformを隠すべきかを返します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>このTransform自身がLogicalTransformの正本を持つ場合は、そのTransformの値ではなく
        /// プレースホルダか否かだけで判定します。</b><see cref="IsPositionOutside"/>／
        /// <see cref="IsScaleOutside"/>は<c>transform.position</c>／<c>lossyScale</c>の生値を
        /// 見ますが、安全域外のLogicalTransformが書く値は「表現不能なプレースホルダ(0/1)」
        /// または「安全域(<see cref="Omni.Logical.PhysicalSafety.Limit"/>)は超えるが精度を落とした
        /// 実値」のいずれかです。後者を生値のまま<see cref="IsPositionOutside"/>等へ通すと、
        /// 実値が入っているにもかかわらず「安全域外だから」という理由だけで隠されてしまい、
        /// 実値を書くようにした目的（標準Scene Viewでもおよそ正しい位置に描く）が
        /// 達成できません。プレースホルダのままの対象だけを隠します。
        /// </para>
        /// <para>
        /// このTransform自身にLogicalTransformが無い場合（素のTransform、または
        /// LogicalTransform配下の子孫Transform）は、従来どおり生値で判定します。
        /// 子孫のワールド値はUnity自身の階層合成で祖先の実値／プレースホルダを反映済みのため、
        /// 生値の判定で正しく動作します。
        /// </para>
        /// </remarks>
        internal static bool ShouldHideInSceneView(
            Transform target, SceneViewWarpMode mode)
        {
            if (target == null || (mode == SceneViewWarpMode.Radial && HasOwner(target)))
            {
                return false;
            }

            if (target.TryGetComponent<Omni.Logical.Transform>(out _))
            {
                return IsTransformPlaceholder(target);
            }

            return IsPositionOutside(target) || IsScaleOutside(target);
        }

        /// <summary>
        /// RendererをUnity/Radialの境界候補へ安全に分類します。破棄参照・非有限Transformは
        /// 非表示へ確定せず可視側へ倒します。
        /// </summary>
        internal static bool TryEvaluateBoundaryCandidates(
            Renderer renderer,
            out bool unityCandidate,
            out bool radialCandidate)
        {
            unityCandidate = false;
            radialCandidate = false;
            if (renderer == null)
            {
                return false;
            }

            Transform target = renderer.transform;
            if (target == null || !IsFinite(target.position) || !IsFinite(target.lossyScale))
            {
                return false;
            }

            unityCandidate = ShouldHideInSceneView(target, SceneViewWarpMode.Unity);
            radialCandidate = ShouldHideInSceneView(target, SceneViewWarpMode.Radial);
            return true;
        }

        /// <summary>
        /// <see cref="ApplyCameraBoundary"/> がこのフレームで隠したRendererを必ず元へ戻します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>ここに「安全域外なら隠したままにする」例外を足さないでください。</b>
        /// 以前は<c>LogicalRenderProxyRegistry.TryGetLastResult</c>が安全域外を返したRendererだけ
        /// 復元をスキップしていました。ところが直後に<see cref="HiddenRenderers"/>を無条件で
        /// 空にするため追跡が切れ、さらに<see cref="ApplyCameraBoundary"/>は
        /// <c>forceRenderingOff</c>が既に真のRendererを<c>continue</c>で飛ばすので、
        /// 二度と復元対象に戻りませんでした。この層に一度でも隠された安全域外の対象は、
        /// 以後<b>永久に消え、選択の輪郭も出ない</b>状態になり得ます（直径8192m以上の球の
        /// 不可視は別原因＝安全域判定自体が誤って「安全」をキャッシュしたまま更新されない
        /// ケースで再現したため、こちらが直接の原因だったとは断定できていません。ただし
        /// このRestoreHiddenRenderersの不変条件違反自体は独立した実バグです）。
        /// </para>
        /// <para>
        /// そもそも安全域外の対象は「プロキシへ差し替えて隠す」のではなく、
        /// カリング用Boundsをカメラ周りへ上書きして<b>元Rendererをそのまま描く</b>経路です
        /// （<c>LogicalRenderProxyRegistry.TryPrepare</c>のdoc参照。あちらも
        /// 「forceRenderingOffは立てない。立てるとピッキングパスからも消える」と明記）。
        /// この層が持っているのは<see cref="HiddenRenderers"/>の中身＝フレーム毎の一時的な
        /// 隠蔽だけなので、無条件に戻すのが正しい所有関係です。
        /// </para>
        /// </remarks>
        private static void RestoreHiddenRenderers()
        {
            bool hadOwnership = HiddenRenderers.Count > 0;
            for (int i = 0; i < HiddenRenderers.Count; i++)
            {
                RadialRendererSuppressionRegistry.ReleaseTransient(HiddenRenderers[i]);
            }

            HiddenRenderers.Clear();
            if (hadOwnership)
            {
                RadialRendererSuppressionRegistry.AdvanceTransientFrameScope();
            }
        }

        internal static void TrackHiddenRendererForTests(Renderer renderer)
        {
            if (renderer == null)
            {
                return;
            }

            // ApplyCameraBoundary が行う一時所有権取得をそのまま再現します。
            RadialRendererTransientSuppressionLease lease =
                RadialRendererSuppressionRegistry.AcquireTransient(
                    renderer,
                    RadialTransientSuppressionOwner.EditorBoundary);
            HiddenRenderers.Add(lease);
        }

        internal static void RestoreHiddenRenderersForTests() => RestoreHiddenRenderers();

        private static void OnHierarchyItemGui(EntityId entityId, Rect rowRect)
        {
            GameObject gameObject = EditorUtility.EntityIdToObject(entityId) as GameObject;
            if (gameObject == null ||
                !ShouldLockGizmo(gameObject, ResolveActiveMode()))
            {
                return;
            }

            var iconRect = new Rect(rowRect.xMax - 18.0f, rowRect.y, 18.0f, rowRect.height);
            GUI.Label(iconRect, LockContent);
        }

        private static void OnSceneGui(SceneView sceneView)
        {
            if (sceneView == null || sceneView.camera == null)
            {
                return;
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            SceneViewWarpMode mode = ResolveEffectiveMode(state);

            // 比較表示側のギズモ（LogicalLinearReferenceMeshRenderer.DrawRadialTransformGizmos）が
            // Standard側のクリック判定より先に処理されるのと同じ理由で、他の描画より先に呼びます。
            // ハンドルを先に登録しておくことで、HandleUtilityの最近傍コントロール調停でハンドル上の
            // クリックが優先されます。
            int nearestBeforeGizmos = HandleUtility.nearestControl;
            Omni.Logical.LinearReferenceMeshRenderer.BeginSelfCenteredRadialGizmoLayoutCapture(
                sceneView);
            Omni.Logical.LinearReferenceMeshRenderer.DrawSelfCenteredRadialGizmos(sceneView, state);
            int nearestAfterGizmos = HandleUtility.nearestControl;
            Omni.Logical.LinearReferenceMeshRenderer.RecordSelfCenteredRadialGizmoLayout(
                sceneView,
                nearestBeforeGizmos,
                nearestAfterGizmos);
            Omni.Logical.LinearReferenceMeshRenderer.PromoteSelfCenteredPickingControlAfterGizmos(
                sceneView,
                nearestBeforeGizmos,
                nearestAfterGizmos);

            // beforeSceneGuiでUnity標準Controlがnearestになった場合でも、ここまでに実体
            // ギズモがhotControlを取得しなければBRG MeshのクリックをRadial選択へ引き継ぎます。
            // 追加のGetControlIDやGPU走査は行わず、クリック完了時だけ既存Pickerを実行します。
            Omni.Logical.LinearReferenceMeshRenderer.CaptureUnclaimedSelfCenteredMouseDown(
                sceneView, state);

            // UI Toolkitパネルでnative pickingより先に所有した実クリックは、Camera.currentと
            // HandleUtilityの文脈が揃うこのSceneGUIで既存GPU Pickerへ一度だけ渡します。
            Omni.Logical.LinearReferenceMeshRenderer.ProcessPanelPointerInput(
                sceneView, state);

            // Radialメッシュ選択の入力所有権はbeforeSceneGuiで処理済みです。ここで再度
            // GetControlIDするとLayoutとMouseDownのID列を変えてしまうため呼び直しません。
            // 境界グリッドはGPU資源や一時的なSceneView状態に依存します。グリッド側の
            // 例外で選択輪郭まで描画されなくなると、Hierarchy選択でも何も見えないため、
            // 描画を分離して輪郭経路を必ず継続します。
            bool dispatchGridBuild = Event.current != null &&
                ShouldDispatchGridBuild(Event.current.type);
            try
            {
                if (dispatchGridBuild)
                {
                    DrawBoundaryGrid(sceneView, state, mode);
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
            finally
            {
                if (dispatchGridBuild)
                {
                    ConsumeEffectiveProjectionFrame(sceneView);
                }
            }

            // グリッドの後に呼びます。どちらもGUI座標へ落として描くのでZテストが効かず、
            // 描いた順がそのまま前後関係になります。選択輪郭は常に上でなければ意味がありません。
            OmniSceneHover.RefreshIfNeeded(sceneView, state);
            try
            {
                OmniSelectionOutline.Draw(sceneView, state);
            }
            catch (Exception exception)
            {
                // 選択輪郭は補助描画です。壊れたMeshデータが1件あっても、後段の
                // 高密度簡略化経路とInspector更新を止めないよう切り離します。
                Debug.LogException(exception);
            }

            // ホバー輪郭を選択輪郭の後へ描き、同じ対象が選択中でもシアンを優先します。
            try
            {
                if (OmniSceneHover.TryGetTarget(sceneView, out GameObject hoverTarget))
                {
                    OmniSelectionOutline.DrawHover(sceneView, state, hoverTarget);
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }

            GameObject[] selected = Selection.gameObjects;
            bool locked = false;
            for (int i = 0; i < selected.Length; i++)
            {
                locked |= ShouldLockGizmo(selected[i], mode);
            }

            if (locked && Event.current.type == EventType.Repaint)
            {
                Handles.BeginGUI();
                var rect = new Rect(8.0f, 46.0f, 34.0f, 34.0f);
                GUI.Box(rect, LockContent);
                Handles.EndGUI();
            }

            // 不変条件の監視は「描画結果の観測」なので、この Scene View の全描画が
            // 終わってから最後に呼びます。監視自身がduringSceneGuiを購読しないのは、
            // 静的コンストラクタの初期化順で呼び出し順が不定になるのを避けるためです
            // （OmniSelectionOutline・OrthoLogGridRendererと同じ判断）。
            OmniInvariantMonitor.Evaluate(sceneView);
        }

        private static void DrawBoundaryGrid(
            SceneView sceneView, OmniViewState state, SceneViewWarpMode mode)
        {
            if (!TryGetEffectiveProjection(
                    sceneView, out EffectiveProjectionSnapshot effectiveProjection))
            {
                // 前回の値や復元済みCameraから深度条件を推測すると、別Repaintのシーン深度と
                // 補助描画が混ざります。対応する描画結果がない回は安全域補助描画を見送ります。
                return;
            }

            // duringSceneGuiが同じRepaint世代へ再入しても、高コストなLogical格子生成と
            // GPU提出を二重実行しません。別Viewと次のRepaintは独立して許可します。
            if (!TryClaimGridBuild(sceneView, effectiveProjection.RepaintSequence))
            {
                return;
            }

            using var gridBuildScope = OmniPerformanceMarkers.SceneViewGridBuild.Auto();
            bool radial = mode == SceneViewWarpMode.Radial && state != null;
            Omni.Logical.SceneViewRenderContext context = radial
                ? Omni.Logical.SceneViewViewportController.GetLastRenderedContext(sceneView.camera)
                : Omni.Logical.SceneViewRenderContext.None;
            // sceneView.position はツールバー込みのウィンドウ全体矩形。Handles.BeginGUI()配下の
            // GUI空間・Event.mousePosition・HandleUtility.WorldToGUIPointはツールバー抜きの
            // 3Dビューポートだけを指すため、そちらに合わせてcamera.pixelWidth/pixelHeightを使う
            // （OrthoLogGridRenderer.cs・OrthoIdentityRegionHandle.csの既存挙動と同じ空間）。
            Rect guiRect = new Rect(0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight);
            Omni.Logical.Position3 radialCameraPosition = Omni.Logical.Position3.Zero;
            if (radial && !TryResolveRadialCameraPosition(
                    sceneView,state,context,out radialCameraPosition))
            {
                return;
            }
            Omni.Logical.Position3 gridCameraPosition = Omni.Logical.Position3.Zero;
            if (!TryResolveGridObservationPosition(
                    sceneView, radial, out gridCameraPosition))
            {
                return;
            }

            // 面・辺はシーンがこのRepaintで使ったcamera packetだけから座標系を作ります。
            // 解決できない回は、深度の単位が確定しないので面・辺を描きません（グリッドは描きます）。
            bool hasBoundaryFrame = TryResolveBoundaryFrame(
                sceneView, state, radial, in effectiveProjection,
                in radialCameraPosition, out BoundaryFrame boundaryFrame);

            // 通常経路は全Renderer走査を行わず、投影済みPrimitiveをGPU深度へ提出します。
            // Shader資源が壊れた場合だけ、CPU遮蔽を使わない可視側描画へ縮退します。
            try
            {
                GpuGridLines.Clear();
                GpuGridQuads.Clear();
                s_GridLabelFellBackToImgui = false;
                s_GpuGridCamera = sceneView.camera;
                s_GpuGridRect = guiRect;
                // TryCreateGpuClipVertexはこの行列をz/wにしか使わないため(x/yはGUI座標の
                // 往復で決まる)、第2引数のY反転設定はここでは無関係でfalse固定で構いません。
                s_GpuGridProjection = GL.GetGPUProjectionMatrix(
                    effectiveProjection.Projection, false);
                // TryCreateGpuClipVertexのx/yはGUI座標の往復で常に無反転になる式のため、
                // 面(_BoundaryVP)と同じ反転規約に揃えるにはここで明示的に掛け合わせる
                // 必要があります（ShouldFlipImmediateModeProjectionのdoc参照）。
                // Y反転はシーン描画時の中間RTではなく、これからimmediate描画する現在の
                // 出力先に属する規約です。Radialでは両者が異なることがあります。
                s_GpuGridFlipY = ShouldFlipImmediateModeProjection();
                s_GpuGridNearClip = effectiveProjection.NearClipPlane;
                s_GpuGridFarClip = effectiveProjection.FarClipPlane;
                RenderTexture renderTarget = RenderTexture.active;
                s_GpuGridRenderTargetId =
                    renderTarget != null ? renderTarget.GetEntityId() : default;
                s_GpuGridCpuProjection = effectiveProjection.Projection;
                s_UseGpuGrid = OmniGridDepthRenderer.IsAvailable(sceneView);
                if (s_UseGpuGrid)
                {
                    ResolveGpuGridFont();
                }
                LabelRects.Clear();

                // 境界キューブの「面」だけは、GUI座標ではなく実ワールド座標の3D immediate描画です。
                // フラグメントでワープ後深度をSV_Depthへ出し、GPUの深度テストにper-pixelで
                // 前後関係を解かせます（DrawBoundaryCubeFacesのdoc参照）。Handles.BeginGUI()配下は
                // 2D画面座標を前提とする特別な解釈なので、その外側で呼ぶ必要があります。
                if (ShouldDrawBoundaryFaces(state) && hasBoundaryFrame)
                {
                    DrawBoundaryCubeFaces(
                        sceneView, state, in boundaryFrame,
                        in effectiveProjection, s_GpuGridFlipY);
                }

                bool completeGridCached = false;
                Handles.BeginGUI();
                try
                {
                    bool fixedGridCached = false;
                    FixedGridCache fixedGridCache = null;
                    if (s_UseGpuGrid)
                    {
                        EntityId cacheId = sceneView.camera.GetEntityId();
                        if (!FixedGridCaches.TryGetValue(cacheId, out fixedGridCache))
                        {
                            fixedGridCache = new FixedGridCache();
                            FixedGridCaches.Add(cacheId, fixedGridCache);
                        }

                        fixedGridCached = fixedGridCache.Matches(
                            sceneView, state, mode, radial,
                            in radialCameraPosition, in gridCameraPosition,
                            s_GpuGridFontTexture);
                        completeGridCached = fixedGridCached && fixedGridCache.IsComplete;
                        if (fixedGridCached)
                        {
                            GpuGridLines.AddRange(fixedGridCache.Lines);
                            GpuGridQuads.AddRange(fixedGridCache.Quads);
                            LabelRects.AddRange(fixedGridCache.LabelRects);
                        }
                    }

                    if (!fixedGridCached)
                    {
                        int fixedLineStart = GpuGridLines.Count;
                        int fixedQuadStart = GpuGridQuads.Count;
                        int fixedLabelStart = LabelRects.Count;
                        DrawFixedGrid(sceneView, state, in gridCameraPosition);
                        if (s_UseGpuGrid && fixedGridCache != null)
                        {
                            fixedGridCache.Update(
                                sceneView, state, mode, radial,
                                in radialCameraPosition, in gridCameraPosition,
                                s_GpuGridFontTexture,
                                fixedLineStart, fixedQuadStart, fixedLabelStart);
                        }
                    }

                    // 格子の後に消失補助線・境界キューブの辺・原点3軸の順で置きます。
                    // GUI座標へ落として描くのでZテストが効かず、描いた順がそのまま前後関係に
                    // なるため、原点3軸が最上位に残る並びにします。
                    if (!completeGridCached)
                    {
                        DrawGridVanishingLines(sceneView, state);
                        if (!SuppressBoundaryEdgesForTesting)
                        {
                            if (hasBoundaryFrame)
                            {
                                DrawBoundaryCubeEdges(sceneView, state, in boundaryFrame);
                            }
                            DrawCoordinateAxes(
                                sceneView, state, in gridCameraPosition);
                        }
                        if (ShouldMarkGridCacheComplete(
                                s_UseGpuGrid, fixedGridCache != null, s_GridLabelFellBackToImgui))
                        {
                            fixedGridCache.MarkComplete(
                                sceneView, state, mode, radial,
                                in radialCameraPosition, in gridCameraPosition,
                                s_GpuGridFontTexture);
                        }
                    }
                }
                finally
                {
                    Handles.EndGUI();
                }

                if (s_UseGpuGrid)
                {
                    s_LastFrameGpuGridLineCount = GpuGridLines.Count;
                    s_LastFrameGpuGridQuadCount = GpuGridQuads.Count;
                    s_LastFrameLabelRectCount = LabelRects.Count;
                    s_LastFrameFixedGridCacheHit = completeGridCached;
                    using var gridGpuScope = OmniPerformanceMarkers.SceneViewGridGpu.Auto();
                    bool resubmit = !completeGridCached;
                    if (completeGridCached)
                    {
                        // GPU Meshの寿命はこのCPUキャッシュと一致しません。Scene開閉の
                        // OmniGridDepthRenderer.DisposeAllでMeshだけが破棄されると、キャッシュが
                        // 有効なまま1 passも描けないRepaintが生まれます（別Sceneを開いた直後に
                        // 実測、UB-015）。再生用のPrimitiveは既にGpuGridLines/GpuGridQuadsへ
                        // 展開済みなので、描けなかったときは同じRepaintで完全提出へ戻します。
                        OmniGridDepthReplayStatus replay =
                            OmniGridDepthRenderer.RenderCached(sceneView, true);
                        resubmit = OmniGridDepthRenderer.ShouldResubmitAfterReplay(
                            replay, GpuGridLines.Count, GpuGridQuads.Count);
                        s_LastFrameFixedGridCacheHit = !resubmit;
                        if (resubmit)
                        {
                            // 復旧が1フレームで終わるため、次のRepaintまでに外からの観測が
                            // 間に合いません。発生したこと自体を数えて診断から読めるようにします。
                            s_GridReplayResubmitCount++;
                        }
                    }

                    if (resubmit)
                    {
                        OmniGridDepthSubmissionResult submission = OmniGridDepthRenderer.Submit(
                            sceneView, new OmniGridDepthFrame(
                                GpuGridLines, GpuGridQuads, true, s_GpuGridFontTexture));
                        OmniGridDepthRenderer.RenderImmediate(sceneView, in submission);
                    }
                }

            }
            finally
            {
                s_GpuGridCamera = null;
                s_GpuGridRect = default;
                s_GpuGridProjection = default;
                s_GpuGridCpuProjection = default;
                s_GpuGridNearClip = 0.0f;
                s_GpuGridFarClip = 0.0f;
                s_GpuGridRenderTargetId = default;
                s_UseGpuGrid = false;
            }
        }

        /// <summary>
        /// 1回の描画で共有する、固定グリッドの見た目パラメータです。
        /// LOD判定と描画を分けるため、値の解決はここへ集約します。
        /// </summary>
        private readonly struct GridStyle
        {
            internal readonly float MinPixelSpacing;
            internal readonly float MinorThickness;
            internal readonly float MinorOpacity;

            internal GridStyle(OmniEditorSettings settings)
            {
                MinPixelSpacing = settings.GridMinPixelSpacing;
                MinorThickness = settings.GridMinorLineThickness;
                MinorOpacity = settings.GridMinorLineOpacity;
            }
        }

        /// <summary>
        /// 標準・対数Scene Viewで共通の、2進LODで間引く固定グリッドを描画します。
        /// 対数表示中も格子だけはワープせず、論理座標を直線として比較表示します。
        /// </summary>
        /// <remarks>
        /// 3平面それぞれに対し、その平面上を走る2方向の線族を描きます。色は
        /// <b>線の向きではなく平面（固定軸）</b>で決めるため、XZ=Y軸色 / XY=Z軸色 /
        /// YZ=X軸色 になります。<paramref name="cameraPosition"/>には呼び出し元が解決した
        /// Scene Viewの論理観察位置Sを渡します。
        /// </remarks>
        private static void DrawFixedGrid(
            SceneView sceneView, OmniViewState state, in Omni.Logical.Position3 cameraPosition)
        {
            if (!TryGetGridBaseScale(state?.GridScaleExponent ?? 0, out Omni.Logical.Scalar baseScale) ||
                !TryGetGridLimit(out Omni.Logical.Scalar limit, out Omni.Logical.Scalar negativeLimit))
            {
                return;
            }

            var style = new GridStyle(OmniEditorSettings.instance);

            // (固定軸, その平面上を走る2方向) の3組。固定軸＝平面の法線＝色。
            DrawGridPlane(sceneView, cameraPosition, negativeLimit, limit, baseScale,
                fixedAxis: 0, firstDirection: 1, secondDirection: 2, state, in style);
            DrawGridPlane(sceneView, cameraPosition, negativeLimit, limit, baseScale,
                fixedAxis: 1, firstDirection: 0, secondDirection: 2, state, in style);
            DrawGridPlane(sceneView, cameraPosition, negativeLimit, limit, baseScale,
                fixedAxis: 2, firstDirection: 0, secondDirection: 1, state, in style);
        }

        /// <summary>1つの基準平面に属する2方向の線族を描きます。</summary>
        private static void DrawGridPlane(
            SceneView sceneView,
            in Omni.Logical.Position3 cameraPosition,
            in Omni.Logical.Scalar negativeLimit,
            in Omni.Logical.Scalar limit,
            in Omni.Logical.Scalar step,
            int fixedAxis,
            int firstDirection,
            int secondDirection,
            OmniViewState state,
            in GridStyle style)
        {
            if (!IsGridPlaneVisible(state, fixedAxis))
            {
                return;
            }

            Color color = GetGridPlaneColor(state, fixedAxis);

            // 線が「どの方向へ伸びるか」と「どの軸で位置が決まるか」は直交します。
            // 平面上の2方向それぞれについて、残りの軸が座標軸になります。
            DrawGridFamily(sceneView, cameraPosition, negativeLimit, limit, step,
                firstDirection, secondDirection, fixedAxis, color, in style);
            DrawGridFamily(sceneView, cameraPosition, negativeLimit, limit, step,
                secondDirection, firstDirection, fixedAxis, color, in style);
        }

        /// <summary>3基準平面それぞれの消失線（地平線）を描きます。</summary>
        /// <remarks>
        /// <para>
        /// 消失線は「その平面に含まれる全方向の消失点が並ぶ直線」で、XZ平面のそれが地平線です。
        /// 格子線が最終的に収束する先であり、<see cref="DrawGridFamily"/>の間引きでは
        /// 原理的に到達できない位置にあるため、間引きの対象にせず1平面につき常に1本描きます。
        /// </para>
        /// <para>
        /// <b>平面の法線だけで決まり、法線方向のオフセットには依存しません。</b>平行な平面は
        /// すべて同じ消失線を共有します。
        /// </para>
        /// <para>
        /// 平面を非表示にしているときは消失線も描きません。地平線だけが残ると、どの平面の
        /// ものか分からなくなるためです。
        /// </para>
        /// </remarks>
        private static void DrawGridVanishingLines(SceneView sceneView, OmniViewState state)
        {
            if (sceneView == null || sceneView.camera == null)
            {
                return;
            }

            Camera camera = sceneView.camera;
            var guiRect = new Rect(0.0f, 0.0f, camera.pixelWidth, camera.pixelHeight);
            for (int fixedAxis = 0; fixedAxis < 3; fixedAxis++)
            {
                if (!IsGridPlaneVisible(state, fixedAxis))
                {
                    continue;
                }

                // worldToCameraの3x3部分は直交行列なので、法線も方向ベクトルと同じ行列で
                // 運べます（直交行列は逆転置が自分自身のため）。
                Vector3 axisDirection = GetGridAxisDirection(fixedAxis);
                if (!TryTransformCameraRelativePoint(
                        camera.worldToCameraMatrix,
                        new float3(axisDirection.x, axisDirection.y, axisDirection.z),
                        out Vector3 cameraNormal) ||
                    !TryGetPlaneVanishingClipLine(
                        GetBoundaryProjection(camera), cameraNormal, out Vector3 clipLine) ||
                    !TryClipClipSpaceLineToRect(
                        guiRect, clipLine, out Vector2 guiA, out Vector2 guiB))
                {
                    continue;
                }

                Color color = GetGridPlaneColor(state, fixedAxis);
                color.a = 1.0f;

                // 消失線は定義上いちばん奥にあるので、手前の遮蔽物には必ず負けます。
                // 格子線が消失点側で float.MaxValue の深度を返すのと同じ扱いです。
                DrawGuiSegment(
                    guiRect, guiA, guiB, float.MaxValue, float.MaxValue,
                    color, AxisLineWidth, true);
            }
        }

        /// <summary>座標軸番号に対応する単位方向を、GUI境界で使う単精度ベクトルとして返します。</summary>
        private static Vector3 GetGridAxisDirection(int axis)
        {
            return axis switch
            {
                0 => Vector3.right,
                1 => Vector3.up,
                _ => Vector3.forward,
            };
        }

        /// <summary>共通基準Sの安全な最大10進指数を返します。</summary>
        internal static int GetMaximumGridScaleExponent()
        {
            return MaximumGridScaleExponent;
        }

        private static int CalculateMaximumGridScaleExponent()
        {
            int exponent = -4;
            while (TryGetPowerOfTen(exponent + 1, out Omni.Logical.Scalar candidate) &&
                   TryMultiplyByTen(candidate, out Omni.Logical.Scalar level2) &&
                   TryMultiplyByTen(level2, out Omni.Logical.Scalar level3) &&
                   TryMultiplyByTen(level3, out _))
            {
                exponent++;
            }

            return exponent;
        }

        private static int CalculateMaximumGridLodExponent()
        {
            if (!Omni.Logical.Scalar.TryFromFloat(
                    MaximumGridLinesPerAxis, out Omni.Logical.Scalar lineCount))
            {
                return 0;
            }

            int exponent = 0;
            while (TryGetPowerOfTen(exponent + 1, out Omni.Logical.Scalar candidate) &&
                   Omni.Logical.Scalar.TryMultiply(candidate, lineCount, out _))
            {
                exponent++;
            }

            return exponent;
        }

        internal static bool TryGetGridBaseScale(int exponent, out Omni.Logical.Scalar scale)
        {
            exponent = Mathf.Clamp(exponent, -4, GetMaximumGridScaleExponent());
            return TryGetPowerOfTen(exponent, out scale);
        }

        private static bool TryGetGridLimit(out Omni.Logical.Scalar limit, out Omni.Logical.Scalar negativeLimit)
        {
            limit = Limit;
            return Omni.Logical.Scalar.TryNegate(limit, out negativeLimit);
        }

        /// <summary>10進スケールをLogicalの10倍・0.1倍反復だけで生成します。</summary>
        private static bool TryGetPowerOfTen(int exponent, out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.One;
            Omni.Logical.Scalar factor = exponent >= 0 ? GridTen : GridTenth;
            int count = Mathf.Abs(exponent);
            for (int i = 0; i < count; i++)
            {
                if (!Omni.Logical.Scalar.TryMultiply(result, factor, out result))
                {
                    return false;
                }
            }

            return !result.IsZero;
        }

        private static bool TryMultiplyByTen(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
        {
            return Omni.Logical.Scalar.TryMultiply(value, GridTen, out result);
        }

        /// <summary>指定方向に平行な格子線を一族として描きます。</summary>
        private static void DrawGridFamily(
            SceneView sceneView,
            in Omni.Logical.Position3 cameraPosition,
            in Omni.Logical.Scalar negativeLimit,
            in Omni.Logical.Scalar limit,
            in Omni.Logical.Scalar step,
            int directionAxis,
            int coordinateAxis,
            int fixedAxis,
            Color color,
            in GridStyle style)
        {
            if (!TryGetCameraCoordinate(cameraPosition, coordinateAxis, out Omni.Logical.Scalar cameraCoordinate) ||
                !TryGetGridIndex(cameraCoordinate, step, out Omni.Logical.Scalar centerIndex))
            {
                return;
            }

            // 格子平面は常に原点（固定軸座標=0）に置く。
            Omni.Logical.Scalar planeCoordinate = Omni.Logical.Scalar.Zero;
            Omni.Logical.Scalar planeDistance = Omni.Logical.Scalar.Zero;
            float basePixelSpacing = 0.0f;
            float spacingRatio = 0.0f;
            bool measured =
                TryGetGridPlaneDistanceInSteps(
                    cameraPosition, fixedAxis, planeCoordinate, step, out planeDistance) &&
                TryGetAnalyticBasePixelSpacing(sceneView.camera, planeDistance, out basePixelSpacing) &&
                TryGetGridSpacingRatio(basePixelSpacing, style.MinPixelSpacing, out spacingRatio);
            if (!measured)
            {
                DrawUnthinnedGridLevel(sceneView, cameraPosition, negativeLimit, limit, step,
                    directionAxis, coordinateAxis, fixedAxis, planeCoordinate, centerIndex,
                    color, in style);
                return;
            }

            int startLevel = CalculateGridLodExponent(basePixelSpacing, style.MinPixelSpacing);
            if (!TryFindFinestGridLevel(
                    spacingRatio, planeDistance, startLevel, out int finestLevel))
            {
                DrawUnthinnedGridLevel(sceneView, cameraPosition, negativeLimit, limit, step,
                    directionAxis, coordinateAxis, fixedAxis, planeCoordinate, centerIndex,
                    color, in style);
                return;
            }

            int topLevel = finestLevel;
            while (topLevel < MaximumGridLodExponent)
            {
                int nextLevel = topLevel + 1;
                if (!TryGetGridLevelIndexSpan(
                        spacingRatio, planeDistance, nextLevel, out Omni.Logical.Scalar nextSpan) ||
                    !TryGetGridLineStride(nextLevel, out Omni.Logical.Scalar nextStride) ||
                    !Omni.Logical.Scalar.TryMultiply(nextStride, GridHalf, out Omni.Logical.Scalar halfStride) ||
                    nextSpan < halfStride)
                {
                    break;
                }

                topLevel = nextLevel;
            }

            int budget = MaximumGridLinesPerAxis;
            for (int level = topLevel; level >= finestLevel && budget > 0; level--)
            {
                if (!TryGetGridLevelIndexSpan(
                        spacingRatio, planeDistance, level, out Omni.Logical.Scalar levelIndexSpan))
                {
                    continue;
                }

                int levelDrawn = DrawGridLevel(sceneView, cameraPosition, negativeLimit, limit, step,
                    directionAxis, coordinateAxis, fixedAxis, planeCoordinate, centerIndex,
                    levelIndexSpan, true, level, level == topLevel, color, in style, budget);
                budget -= levelDrawn;
            }
        }

        /// <summary>測定不能時は、可視性優先で格子を等間隔に描きます。</summary>
        private static void DrawUnthinnedGridLevel(
            SceneView sceneView,
            in Omni.Logical.Position3 cameraPosition,
            in Omni.Logical.Scalar negativeLimit,
            in Omni.Logical.Scalar limit,
            in Omni.Logical.Scalar step,
            int directionAxis,
            int coordinateAxis,
            int fixedAxis,
            in Omni.Logical.Scalar planeCoordinate,
            in Omni.Logical.Scalar centerIndex,
            Color color,
            in GridStyle style)
        {
            DrawGridLevel(sceneView, cameraPosition, negativeLimit, limit, step,
                directionAxis, coordinateAxis, fixedAxis, planeCoordinate,
                centerIndex, Omni.Logical.Scalar.Zero, false, 0, true,
                color, in style, MaximumGridLinesPerAxis);
        }

        /// <summary>1つのLOD階層に属する格子線を、中心から外側へ対称に描きます。</summary>
        private static int DrawGridLevel(
            SceneView sceneView,
            in Omni.Logical.Position3 cameraPosition,
            in Omni.Logical.Scalar negativeLimit,
            in Omni.Logical.Scalar limit,
            in Omni.Logical.Scalar step,
            int directionAxis,
            int coordinateAxis,
            int fixedAxis,
            in Omni.Logical.Scalar planeCoordinate,
            in Omni.Logical.Scalar centerIndex,
            in Omni.Logical.Scalar indexSpan,
            bool useBoundedLine,
            int lodExponent,
            bool isTopLevel,
            Color color,
            in GridStyle style,
            int lineBudget)
        {
            const int halfCount = (MaximumGridLinesPerAxis - 1) / 2;
            if (lineBudget <= 0 || (useBoundedLine && (indexSpan.IsNegative || indexSpan.IsZero)) ||
                !TryGetGridLineStride(lodExponent, out Omni.Logical.Scalar lineStride) ||
                !TryGetGridAnchorIndex(centerIndex, lineStride, out Omni.Logical.Scalar anchorIndex) ||
                !Omni.Logical.Scalar.TryMultiply(lineStride, GridTen, out Omni.Logical.Scalar coarseStride))
            {
                return 0;
            }

            int maxOrdinal = halfCount;
            if (useBoundedLine &&
                Omni.Logical.Scalar.TryDivide(indexSpan, lineStride, out Omni.Logical.Scalar ordinalLimit) &&
                TryGetNonNegativeFloorClamped(ordinalLimit, halfCount, out int bounded))
            {
                maxOrdinal = Mathf.Min(halfCount, bounded + 1);
            }

            Color minorColor = color;
            minorColor.a *= style.MinorOpacity;
            if (minorColor.a <= 0.0f)
            {
                return 0;
            }

            int drawn = 0;
            for (int distance = 0; distance <= maxOrdinal && drawn < lineBudget; distance++)
            {
                int candidateCount = distance == 0 ? 1 : 2;
                for (int candidate = 0; candidate < candidateCount && drawn < lineBudget; candidate++)
                {
                    int ordinal = candidate == 0 ? distance : -distance;
                    if (!TryGetGridLineIndex(anchorIndex, ordinal, lineStride, out Omni.Logical.Scalar index))
                    {
                        continue;
                    }

                    Omni.Logical.Scalar offset = Omni.Logical.Scalar.Zero;
                    if (useBoundedLine &&
                        (!Omni.Logical.Scalar.TrySubtract(index, centerIndex, out Omni.Logical.Scalar signedOffset) ||
                         !TryAbsolute(signedOffset, out offset) ||
                         offset > indexSpan))
                    {
                        continue;
                    }

                    if (!isTopLevel && IsGridDecadeMultiple(index, coarseStride))
                    {
                        continue;
                    }

                    if (!TryCreateGridCoordinate(index, step, out Omni.Logical.Scalar coordinate) ||
                        coordinate < negativeLimit || coordinate > limit)
                    {
                        continue;
                    }

                    Omni.Logical.Position3 start;
                    Omni.Logical.Position3 end;
                    if (useBoundedLine)
                    {
                        if (!TryGetGridLineHalfLengthIndex(indexSpan, offset, out Omni.Logical.Scalar halfLength) ||
                            halfLength.IsZero ||
                            !TryCreateBoundedCameraLocalLine(
                                cameraPosition, directionAxis, coordinateAxis, coordinate,
                                fixedAxis, planeCoordinate, halfLength, out start, out end))
                        {
                            continue;
                        }
                    }
                    else if (!TryCreateCameraLocalLine(
                                 cameraPosition, directionAxis, coordinateAxis, coordinate,
                                 fixedAxis, planeCoordinate, out start, out end))
                    {
                        continue;
                    }

                    float width = style.MinorThickness;
                    if (useBoundedLine)
                    {
                        DrawProjectedBoundedLine(
                            sceneView, cameraPosition, start, end, minorColor, width, true);
                    }
                    else
                    {
                        DrawProjectedInfiniteLine(
                            sceneView, cameraPosition, start, end, minorColor, width, true);
                    }

                    drawn++;
                }
            }

            return drawn;
        }

        /// <summary>指定LODで許容される格子索引半径をLogicalで求めます。</summary>
        internal static bool TryGetGridLevelIndexSpan(
            float spacingRatio,
            in Omni.Logical.Scalar planeDistanceInSteps,
            int lodExponent,
            out Omni.Logical.Scalar span)
        {
            span = Omni.Logical.Scalar.Zero;
            if (!float.IsFinite(spacingRatio) || spacingRatio <= 0.0f ||
                planeDistanceInSteps.IsNegative || planeDistanceInSteps.IsZero ||
                !Omni.Logical.Scalar.TryFromFloat(spacingRatio, out Omni.Logical.Scalar logicalRatio) ||
                !TryGetGridLineStride(lodExponent, out Omni.Logical.Scalar stride) ||
                !TryDivideGridScalar(stride, logicalRatio, out Omni.Logical.Scalar quotient) ||
                !Omni.Logical.Scalar.TrySubtract(quotient, Omni.Logical.Scalar.One, out Omni.Logical.Scalar excess) ||
                excess.IsNegative || excess.IsZero ||
                !TrySqrtGridScalar(excess, out Omni.Logical.Scalar root) ||
                !Omni.Logical.Scalar.TryMultiply(planeDistanceInSteps, root, out Omni.Logical.Scalar candidate) ||
                candidate.IsNegative || candidate.IsZero)
            {
                return false;
            }

            span = candidate;
            return true;
        }

        /// <summary>格子の有限表示半径から、各線のLogicalな半長を求めます。</summary>
        internal static bool TryGetGridLineHalfLengthIndex(
            in Omni.Logical.Scalar indexSpan,
            in Omni.Logical.Scalar offset,
            out Omni.Logical.Scalar halfLength)
        {
            halfLength = Omni.Logical.Scalar.Zero;
            if (indexSpan.IsNegative || indexSpan.IsZero ||
                !TryAbsolute(offset, out Omni.Logical.Scalar absoluteOffset) ||
                absoluteOffset > indexSpan ||
                !Omni.Logical.Scalar.TryMultiply(indexSpan, indexSpan, out Omni.Logical.Scalar spanSquared) ||
                !Omni.Logical.Scalar.TryMultiply(absoluteOffset, absoluteOffset, out Omni.Logical.Scalar offsetSquared) ||
                !Omni.Logical.Scalar.TrySubtract(spanSquared, offsetSquared, out Omni.Logical.Scalar remaining) ||
                remaining.IsNegative)
            {
                return false;
            }

            if (remaining.IsZero || absoluteOffset == indexSpan)
            {
                // 円周上は半長ゼロです。掛け算・引き算の丸めへ渡さず、Logicalの等値で確定します。
                return true;
            }

            if (!TrySqrtGridScalar(remaining, out halfLength))
            {
                return false;
            }

            // TrySqrtは最近接丸めなので、数学上span以下の根が1量子だけ外へ出ることがある。
            // 格子の有限表示半径は越えてはならないため、Logicalのまま上端を閉じる。
            if (halfLength > indexSpan)
            {
                halfLength = indexSpan;
            }

            return true;
        }

        /// <summary>この索引が1段粗い格子の整数倍かを、Logicalの整数丸めで判定します。</summary>
        internal static bool IsGridDecadeMultiple(
            in Omni.Logical.Scalar index,
            in Omni.Logical.Scalar coarseStride)
        {
            if (coarseStride.IsNegative || coarseStride.IsZero ||
                !TryRoundQuotientToInteger(index, coarseStride, out BigInteger multiplier) ||
                !TryCreateInteger(multiplier, out Omni.Logical.Scalar multiplierScalar) ||
                !Omni.Logical.Scalar.TryMultiply(coarseStride, multiplierScalar, out Omni.Logical.Scalar reconstructed))
            {
                return false;
            }

            return reconstructed == index;
        }

        /// <summary>見かけ間隔比をGUI境界のfloatで求めます。</summary>
        private static bool TryGetGridSpacingRatio(
            float basePixelSpacing, float minPixelSpacing, out float ratio)
        {
            ratio = 0.0f;
            if (!float.IsFinite(basePixelSpacing) || basePixelSpacing <= 0.0f ||
                !float.IsFinite(minPixelSpacing) || minPixelSpacing <= 0.0f)
            {
                return false;
            }

            ratio = minPixelSpacing / basePixelSpacing;
            return float.IsFinite(ratio) && ratio > 0.0f;
        }

        /// <summary>カメラから格子平面までの距離を、基準格子の刻み単位でLogicalに保ちます。</summary>
        private static bool TryGetGridPlaneDistanceInSteps(
            in Omni.Logical.Position3 cameraPosition,
            int fixedAxis,
            in Omni.Logical.Scalar planeCoordinate,
            in Omni.Logical.Scalar step,
            out Omni.Logical.Scalar distanceInSteps)
        {
            distanceInSteps = Omni.Logical.Scalar.Zero;
            if (step.IsNegative || step.IsZero ||
                !TryGetCameraCoordinate(cameraPosition, fixedAxis, out Omni.Logical.Scalar cameraCoordinate) ||
                !Omni.Logical.Scalar.TrySubtract(planeCoordinate, cameraCoordinate, out Omni.Logical.Scalar offset) ||
                !TryAbsolute(offset, out Omni.Logical.Scalar absoluteOffset) ||
                !Omni.Logical.Scalar.TryDivide(absoluteOffset, step, out Omni.Logical.Scalar candidate))
            {
                return false;
            }

            distanceInSteps = candidate < MinimumGridPlaneDistanceInSteps
                ? MinimumGridPlaneDistanceInSteps
                : candidate;
            return true;
        }

        /// <summary>画面上の隣接線間隔から10進LOD指数を求めます。</summary>
        internal static int CalculateGridLodExponent(float pixelSpacing, float minPixelSpacing)
        {
            if (!float.IsFinite(pixelSpacing) || pixelSpacing <= 0.0f ||
                !float.IsFinite(minPixelSpacing) || minPixelSpacing <= 0.0f ||
                pixelSpacing >= minPixelSpacing)
            {
                return 0;
            }

            float ratio = minPixelSpacing / pixelSpacing;
            if (!float.IsFinite(ratio))
            {
                return MaximumGridLodExponent;
            }

            int exponent = 0;
            while (ratio > 1.0f && exponent < MaximumGridLodExponent)
            {
                ratio /= 10.0f;
                exponent++;
            }

            return exponent;
        }

        /// <summary>表示できる最も細かいLOD階層をLogicalな距離判定で探します。</summary>
        internal static bool TryFindFinestGridLevel(
            float spacingRatio,
            in Omni.Logical.Scalar planeDistanceInSteps,
            int startLevel,
            out int finestLevel)
        {
            finestLevel = Mathf.Clamp(startLevel, 0, MaximumGridLodExponent);
            while (finestLevel < MaximumGridLodExponent &&
                   !TryGetGridLevelIndexSpan(
                       spacingRatio, planeDistanceInSteps, finestLevel, out _))
            {
                finestLevel++;
            }

            return TryGetGridLevelIndexSpan(
                spacingRatio, planeDistanceInSteps, finestLevel, out _);
        }

        /// <summary>LOD指数から格子索引の刻みをLogicalで返します。</summary>
        internal static bool TryGetGridLineStride(int lodExponent, out Omni.Logical.Scalar stride)
        {
            return TryGetPowerOfTen(
                Mathf.Clamp(lodExponent, 0, MaximumGridLodExponent), out stride);
        }

        /// <summary>中心索引を原点固定の格子へ最近接偶数丸めでスナップします。</summary>
        internal static bool TryGetGridAnchorIndex(
            in Omni.Logical.Scalar centerIndex,
            in Omni.Logical.Scalar lineStride,
            out Omni.Logical.Scalar anchor)
        {
            anchor = Omni.Logical.Scalar.Zero;
            if (lineStride.IsNegative || lineStride.IsZero ||
                !TryRoundQuotientToInteger(centerIndex, lineStride, out BigInteger multiplier) ||
                !TryCreateInteger(multiplier, out Omni.Logical.Scalar multiplierScalar))
            {
                return false;
            }

            return Omni.Logical.Scalar.TryMultiply(multiplierScalar, lineStride, out anchor);
        }

        /// <summary>中心から指定ordinalだけ離れた格子索引をLogicalで返します。</summary>
        internal static bool TryGetGridLineIndex(
            in Omni.Logical.Scalar centerIndex,
            int ordinal,
            in Omni.Logical.Scalar lineStride,
            out Omni.Logical.Scalar index)
        {
            index = Omni.Logical.Scalar.Zero;
            if (!Omni.Logical.Scalar.TryFromFloat(ordinal, out Omni.Logical.Scalar logicalOrdinal) ||
                !Omni.Logical.Scalar.TryMultiply(logicalOrdinal, lineStride, out Omni.Logical.Scalar offset))
            {
                return false;
            }

            return Omni.Logical.Scalar.TryAdd(centerIndex, offset, out index);
        }
        /// <summary>
        /// 固定軸（格子平面）に対応する軸色を返します。
        /// XZ平面→Y軸色、XY平面→Z軸色、YZ平面→X軸色、という平面と軸の対応です。
        /// </summary>
        /// <remarks>
        /// 旧実装は「線が平行な軸」で色を決めていたため、同じ平面の縦横が別色になり
        /// 平面の識別ができませんでした。固定軸＝その平面の法線なので、こちらの方が
        /// 「どの平面を見ているか」が一目で分かります。
        /// </remarks>
        internal static Color GetGridPlaneColor(OmniViewState state, int fixedAxis)
        {
            return GetGridAxisColor(state, fixedAxis);
        }

        /// <summary>固定軸で表した格子平面を描くかどうかを返します。</summary>
        internal static bool IsGridPlaneVisible(OmniViewState state, int fixedAxis)
        {
            if (state == null)
            {
                return true;
            }

            return fixedAxis switch
            {
                0 => state.GridShowPlaneYZ,
                1 => state.GridShowPlaneXZ,
                _ => state.GridShowPlaneXY,
            };
        }
        /// <summary>
        /// 格子平面上の1刻みが画面上で何ピクセルに見えるかを、Logical距離から求めます。
        /// </summary>
        internal static bool TryGetAnalyticBasePixelSpacing(
            Camera camera,
            in Omni.Logical.Scalar planeDistanceInSteps,
            out float basePixelSpacing)
        {
            basePixelSpacing = 0.0f;
            if (camera == null || planeDistanceInSteps.IsNegative || planeDistanceInSteps.IsZero)
            {
                return false;
            }

            float pixelHeight = camera.pixelHeight;
            float verticalScale = GetBoundaryProjection(camera).m11;
            if (!float.IsFinite(pixelHeight) || pixelHeight <= 0.0f ||
                !float.IsFinite(verticalScale))
            {
                return false;
            }

            float pixelsPerRadian = pixelHeight * verticalScale * 0.5f;
            if (!float.IsFinite(pixelsPerRadian) || pixelsPerRadian <= 0.0f)
            {
                return false;
            }

            if (camera.orthographic)
            {
                basePixelSpacing = pixelsPerRadian;
                return true;
            }

            // 最終的なピクセル測定だけがfloat境界です。Logical距離をここで表現できない場合は
            // 測定不能として可視性優先の等間隔グリッドへフォールバックします。
            if (!planeDistanceInSteps.TryToFloat(out float finiteDistance) ||
                !float.IsFinite(finiteDistance) || finiteDistance <= 0.0f)
            {
                return false;
            }

            basePixelSpacing = pixelsPerRadian / finiteDistance;
            return float.IsFinite(basePixelSpacing) && basePixelSpacing > 0.0f;
        }

        private static bool TryGetCameraCoordinate(
            in Omni.Logical.Position3 position,
            int axis,
            out Omni.Logical.Scalar coordinate)
        {
            coordinate = axis switch
            {
                0 => position.Value.X,
                1 => position.Value.Y,
                _ => position.Value.Z,
            };
            return true;
        }

        /// <summary>Logical値を格子刻みで割り、最近接偶数の整数索引へ丸めます。</summary>
        private static bool TryGetGridIndex(
            in Omni.Logical.Scalar value,
            in Omni.Logical.Scalar step,
            out Omni.Logical.Scalar index)
        {
            index = Omni.Logical.Scalar.Zero;
            return !step.IsNegative && !step.IsZero &&
                TryRoundQuotientToInteger(value, step, out BigInteger rounded) &&
                TryCreateInteger(rounded, out index);
        }

        private static bool TryCreateGridCoordinate(
            in Omni.Logical.Scalar index,
            in Omni.Logical.Scalar step,
            out Omni.Logical.Scalar coordinate)
        {
            return Omni.Logical.Scalar.TryMultiply(index, step, out coordinate);
        }

        private static bool TryAbsolute(in Omni.Logical.Scalar value, out Omni.Logical.Scalar absolute)
        {
            if (!value.IsNegative)
            {
                absolute = value;
                return true;
            }

            return Omni.Logical.Scalar.TryNegate(value, out absolute);
        }

        /// <summary>非負Logical値の切り捨て結果を表示本数上限までで返します。</summary>
        private static bool TryGetNonNegativeFloorClamped(
            in Omni.Logical.Scalar value,
            int maximum,
            out int result)
        {
            result = 0;
            if (value.IsNegative || maximum < 0)
            {
                return false;
            }

            BigInteger raw = RawToBigInteger(value.Raw);
            BigInteger scale = BigInteger.One << Omni.Logical.Scalar.FractionalBits;
            BigInteger floor = raw / scale;
            if (floor >= maximum)
            {
                result = maximum;
                return true;
            }

            if (floor < int.MinValue || floor > int.MaxValue)
            {
                return false;
            }

            result = (int)floor;
            return true;
        }

        /// <summary>二つのLogical raw値の比を最近接偶数へ丸めた整数として返します。</summary>
        private static bool TryRoundQuotientToInteger(
            in Omni.Logical.Scalar numerator,
            in Omni.Logical.Scalar denominator,
            out BigInteger result)
        {
            result = BigInteger.Zero;
            BigInteger rawDenominator = RawToBigInteger(denominator.Raw);
            if (rawDenominator <= BigInteger.Zero)
            {
                return false;
            }

            BigInteger rawNumerator = RawToBigInteger(numerator.Raw);
            bool negative = rawNumerator.Sign < 0;
            BigInteger magnitude = negative ? BigInteger.Negate(rawNumerator) : rawNumerator;
            BigInteger quotient = BigInteger.DivRem(magnitude, rawDenominator, out BigInteger remainder);
            int comparison = (remainder << 1).CompareTo(rawDenominator);
            if (comparison > 0 || (comparison == 0 && !quotient.IsEven))
            {
                quotient += BigInteger.One;
            }

            result = negative ? BigInteger.Negate(quotient) : quotient;
            return true;
        }

        private static bool TryCreateInteger(
            BigInteger integer,
            out Omni.Logical.Scalar result)
        {
            return TryCreateRaw(integer << Omni.Logical.Scalar.FractionalBits, out result);
        }

        /// <summary>LogicalIntRawの2の補数limb列を符号付き任意精度整数へ変換します。</summary>
        private static BigInteger RawToBigInteger(in Omni.Logical.IntRaw raw)
        {
            ulong[] limbs = raw.ToLimbArray();
            BigInteger value = BigInteger.Zero;
            for (int i = limbs.Length - 1; i >= 0; i--)
            {
                value = (value << 64) | limbs[i];
            }

            if (raw.IsNegative)
            {
                value -= BigInteger.One << Omni.Logical.Precision.TotalBits;
            }

            return value;
        }

        /// <summary>
        /// グリッド再構築専用の固定小数点除算です。汎用LogicalScalar.TryDivideは
        /// Newton-Raphsonを多数回反復するため、LOD探索のような同一Repaint内の反復用途には
        /// 適しません。raw整数を直接割り、最近接偶数へ丸めて同じQ形式へ戻します。
        /// </summary>
        private static bool TryDivideGridScalar(
            in Omni.Logical.Scalar numerator, in Omni.Logical.Scalar denominator, out Omni.Logical.Scalar result)
        {
            return Omni.Logical.Math.TryDivideRounded(numerator, denominator, out result);
        }

        /// <summary>
        /// グリッド再構築専用の固定小数点平方根です。Q(F)値のrawをF bit左へずらした
        /// 整数平方根が、そのまま結果のrawになります。Newton法は明示上限付きで、最後に
        /// 最近接偶数へ丸めます。
        /// </summary>
        private static bool TrySqrtGridScalar(in Omni.Logical.Scalar value, out Omni.Logical.Scalar result)
        {
            // グリッドの既存契約では0を退化ケースとして呼出側で処理します。
            result = Omni.Logical.Scalar.Zero;
            return value > Omni.Logical.Scalar.Zero && Omni.Logical.Math.TrySqrt(value, out result);
        }

        /// <summary>任意精度のraw値をLogicalScalarの表現幅へ安全に戻します。</summary>
        private static bool TryCreateRaw(
            BigInteger rawValue,
            out Omni.Logical.Scalar result)
        {
            result = Omni.Logical.Scalar.Zero;
            BigInteger positiveLimit = BigInteger.One << (Omni.Logical.Precision.TotalBits - 1);
            if (rawValue < -positiveLimit || rawValue >= positiveLimit)
            {
                return false;
            }

            BigInteger modulus = BigInteger.One << Omni.Logical.Precision.TotalBits;
            BigInteger normalized = ((rawValue % modulus) + modulus) % modulus;
            var limbs = new ulong[Omni.Logical.Precision.LimbCount];
            BigInteger mask = ulong.MaxValue;
            for (int i = 0; i < limbs.Length; i++)
            {
                limbs[i] = (ulong)(normalized & mask);
                normalized >>= 64;
            }

            result = new Omni.Logical.Scalar(Omni.Logical.IntRaw.FromLimbArray(limbs));
            return true;
        }
        /// <summary>
        /// 無限線の代表2点をカメラ近傍に作り、巨大なLogicalLimit端点による桁落ちを避けます。
        /// </summary>
        internal static bool TryCreateCameraLocalLine(
            in Omni.Logical.Position3 cameraPosition,
            int directionAxis,
            int coordinateAxis,
            in Omni.Logical.Scalar coordinateValue,
            int fixedAxis,
            out Omni.Logical.Position3 start,
            out Omni.Logical.Position3 end)
        {
            return TryCreateCameraLocalLine(
                cameraPosition, directionAxis, coordinateAxis, coordinateValue, fixedAxis,
                Omni.Logical.Scalar.Zero, out start, out end);
        }

        internal static bool TryCreateCameraLocalLine(
            in Omni.Logical.Position3 cameraPosition,
            int directionAxis,
            int coordinateAxis,
            in Omni.Logical.Scalar coordinateValue,
            int fixedAxis,
            in Omni.Logical.Scalar fixedValue,
            out Omni.Logical.Position3 start,
            out Omni.Logical.Position3 end)
        {
            start = Omni.Logical.Position3.Zero;
            end = Omni.Logical.Position3.Zero;
            if (!TryGetCameraCoordinate(cameraPosition, directionAxis, out Omni.Logical.Scalar directionValue))
            {
                return false;
            }

            if (!Omni.Logical.Scalar.TryAdd(directionValue, Omni.Logical.Scalar.One, out Omni.Logical.Scalar nextDirection) &&
                !Omni.Logical.Scalar.TrySubtract(directionValue, Omni.Logical.Scalar.One, out nextDirection))
            {
                return false;
            }

            start = CreatePoint(
                directionAxis, directionValue,
                coordinateAxis, coordinateValue,
                fixedAxis, fixedValue);
            end = CreatePoint(
                directionAxis, nextDirection,
                coordinateAxis, coordinateValue,
                fixedAxis, fixedValue);
            return true;
        }

        /// <summary>
        /// directionAxis方向へ<paramref name="halfLength"/>だけ前後に伸びる、有限長の代表2点を作ります。
        /// </summary>
        /// <remarks>
        /// 無限直線用の<c>TryCreateCameraLocalLogicalLine</c>が作る代表点（<c>directionValue±1</c>）は
        /// 方向を示すだけのヒントですが、こちらは呼び出し側が渡す実際の打ち切り半径で、
        /// 両端が本当の描画終端になります。
        /// </remarks>
        internal static bool TryCreateBoundedCameraLocalLine(
            in Omni.Logical.Position3 cameraPosition,
            int directionAxis,
            int coordinateAxis,
            in Omni.Logical.Scalar coordinateValue,
            int fixedAxis,
            in Omni.Logical.Scalar fixedValue,
            in Omni.Logical.Scalar halfLength,
            out Omni.Logical.Position3 start,
            out Omni.Logical.Position3 end)
        {
            start = Omni.Logical.Position3.Zero;
            end = Omni.Logical.Position3.Zero;
            if (!TryGetCameraCoordinate(cameraPosition, directionAxis, out Omni.Logical.Scalar directionValue) ||
                !Omni.Logical.Scalar.TrySubtract(directionValue, halfLength, out Omni.Logical.Scalar lower) ||
                !Omni.Logical.Scalar.TryAdd(directionValue, halfLength, out Omni.Logical.Scalar upper))
            {
                return false;
            }

            start = CreatePoint(
                directionAxis, lower,
                coordinateAxis, coordinateValue,
                fixedAxis, fixedValue);
            end = CreatePoint(
                directionAxis, upper,
                coordinateAxis, coordinateValue,
                fixedAxis, fixedValue);
            return true;
        }

        private static Omni.Logical.Position3 CreatePoint(
            int firstAxis,
            in Omni.Logical.Scalar firstValue,
            int secondAxis,
            in Omni.Logical.Scalar secondValue,
            int thirdAxis,
            in Omni.Logical.Scalar thirdValue)
        {
            Omni.Logical.Scalar x = Omni.Logical.Scalar.Zero;
            Omni.Logical.Scalar y = Omni.Logical.Scalar.Zero;
            Omni.Logical.Scalar z = Omni.Logical.Scalar.Zero;
            SetAxis(ref x, ref y, ref z, firstAxis, firstValue);
            SetAxis(ref x, ref y, ref z, secondAxis, secondValue);
            SetAxis(ref x, ref y, ref z, thirdAxis, thirdValue);
            return new Omni.Logical.Position3(new Omni.Logical.Vector3(x, y, z));
        }

        private static void SetAxis(
            ref Omni.Logical.Scalar x, ref Omni.Logical.Scalar y, ref Omni.Logical.Scalar z, int axis, in Omni.Logical.Scalar value)
        {
            if (axis == 0) x = value;
            else if (axis == 1) y = value;
            else z = value;
        }
        /// <summary>8隅（bit0=X, bit1=Y, bit2=Zで正側=1）を素のワールド座標で埋めます。</summary>
        /// <remarks>
        /// 8隅は常に<see cref="FloatLimit"/>の写像前の座標です。Radialでの写像は、面・辺とも
        /// 描画時に<see cref="BoundaryFrame"/>の中心と曲線で<see cref="WarpBoundaryCorner"/>を通して行い、
        /// シーンの対象と同じ見かけの位置へ置きます。
        /// </remarks>
        private static void FillBoundaryCorners(Vector3[] corners)
        {
            for (int i = 0; i < corners.Length; i++)
            {
                corners[i] = new Vector3(
                    (i & 1) == 0 ? -FloatLimit : FloatLimit,
                    (i & 2) == 0 ? -FloatLimit : FloatLimit,
                    (i & 4) == 0 ? -FloatLimit : FloatLimit);
            }
        }

        /// <summary>
        /// 観察位置が面の平面の外側にある面（視線が箱へ入る側の面）ならtrueです。診断表示で使います。
        /// </summary>
        /// <remarks>
        /// 描画では入る側の面も描きます（外側から見たとき境界の物体に色を乗せるため）。判定は写像前の位置で行います。
        /// </remarks>
        internal static bool IsBoundaryEntryFace(int face, Vector3 observerPreimage)
        {
            int axis = BoundaryFaces[face, 4];
            bool positiveSide = (BoundaryFaces[face, 0] & (1 << axis)) != 0;
            float coordinate = observerPreimage[axis];
            return positiveSide ? coordinate > FloatLimit : coordinate < -FloatLimit;
        }

        /// <summary>
        /// 安全域を示す境界キューブの6面を、実ワールド座標の3D immediate描画で描きます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 面だけはGUI座標へ落とさず<c>Hidden/Omni/RadialBoundaryFace</c>で描きます。POSITIONは
        /// <see cref="BoundaryFrame"/>で写像した8隅、TEXCOORD0は写像前の位置と深度補間weightです。
        /// fragmentで元の面上の点を復元し、シーンと同じ写像と投影で<c>SV_Depth</c>を出します。
        /// </para>
        /// <para>
        /// 座標系（写像中心・観察位置・曲線・weightの規約）は、同じRepaintのシーン描画が使った
        /// camera packetから<see cref="TryResolveBoundaryFrame"/>で作ります。設定元RadialCameraから
        /// 組み直すと、Scene Viewの論理Nearによる倍率Mや比較表示の物理eyeが食い違い、面がシーンの
        /// 物体より手前に来ます（2026-09-23に実測）。
        /// </para>
        /// <para>
        /// GPU深度グリッドは線・端点・ラベルをclip-spaceプリミティブへ変換し、Scene Viewの深度テストを
        /// per-pixelで適用します。境界面は専用ワールドメッシュで描き、線・端点・ラベルは
        /// <see cref="OmniGridDepthRenderer"/>へ提出します。CPU側の矩形＋単一深度近似へ戻してはいけません。
        /// </para>
        /// </remarks>
        private static void DrawBoundaryCubeFaces(
            SceneView sceneView, OmniViewState state, in BoundaryFrame frame,
            in EffectiveProjectionSnapshot effectiveProjection,
            bool flipY)
        {
            Material material = GetBoundaryFaceMaterial();
            Mesh mesh = GetBoundaryFaceMesh();
            if (material == null || mesh == null)
            {
                return;
            }

            // Matrix4x4.TRS(...).inverseで観察位置基準のworldToCameraを組み直す形は
            // RadialObserverCulling.BuildBoxCullingMatrixと同じ（前方=-Zへの反転が必要な理由も
            // 同メソッドのコメント参照）。
            Camera camera = sceneView.camera;
            Matrix4x4 worldToCamera = BuildTrueWorldToCameraMatrix(
                frame.ObserverPosition, camera.transform.rotation);
            UpdateBoundaryFaceMappedVertices(mesh, in frame);

            RadialSettings curve = frame.Curve;
            material.SetVector(BoundaryWarpCamPosId, frame.WarpCenter);
            material.SetFloat("_BoundaryRadial", frame.Radial ? 1f : 0f);
            // (S, 写像の種類 = 0 Smooth Log, 予約, log2M)。曲線は Smooth Log（S = 1）だけです。
            material.SetVector("_BoundaryCurve", new Vector4(
                RadialSettings.RadialScale, 0f, 0f, curve.Log2ViewScale));

            // シーン描画時にRenderSystemが実際に適用した投影を正本にします。Cameraは
            // duringSceneGuiより前に復元済みなので、ここで投影を読み直したり安全域要求だけから
            // farを再決定すると、比較対象のシーン深度と食い違います。
            Matrix4x4 boundaryViewProjection = BuildBoundaryViewProjection(
                effectiveProjection.Projection,
                worldToCamera,
                flipY);
            material.SetMatrix(
                BoundaryVPId,
                boundaryViewProjection);

            // ラスタ（頂点段のクリップ）だけは、隅を含むfarまで広げた投影を使います。深度は上の
            // シーンと同じ投影で出すため、広げたfarは深度の符号化に影響しません。シーンのfarや
            // far/near比の契約を経由させると、隅が三角形状に欠けます（2026-08-19の回帰）。
            float clipFar = GetRequiredBoundaryFarClip(camera, in frame);
            Matrix4x4 boundaryClipViewProjection = BuildBoundaryViewProjection(
                BuildBoundaryClipProjection(
                    effectiveProjection.Projection,
                    effectiveProjection.NearClipPlane,
                    effectiveProjection.FarClipPlane,
                    clipFar,
                    camera.orthographic),
                worldToCamera,
                flipY);
            material.SetMatrix(
                BoundaryClipVPId,
                boundaryClipViewProjection);

            RecordBoundaryFaceDiagnostics(
                in frame, in effectiveProjection, in boundaryViewProjection, clipFar, flipY);

            for (int i = 0; i < BoundaryFaces.GetLength(0); i++)
            {
                if (BoundaryFaceIndexForTesting >= 0 &&
                    i != BoundaryFaceIndexForTesting)
                {
                    continue;
                }

                // 入る側の面も描きます。外側から見たとき境界の物体に色を乗せるためです。
                Color faceColor = GetGridPlaneColor(state, BoundaryFaces[i, 4]);
                faceColor.a = float.IsFinite(BoundaryFaceOpacityForTesting)
                    ? Mathf.Clamp01(BoundaryFaceOpacityForTesting)
                    : BoundaryFaceOpacity;
                if (faceColor.a <= 0.0f)
                {
                    continue;
                }

                material.SetColor(BoundaryColorId, faceColor);
                material.SetPass(0);
                Graphics.DrawMeshNow(mesh, Matrix4x4.identity, i);
            }
        }

        private static readonly Vector4[] s_BoundaryFaceClipDiagnostic = new Vector4[24];
        private static BoundaryFrame s_BoundaryDiagnosticFrame;
        private static Vector2 s_BoundaryDiagnosticNearFar;
        private static bool s_BoundaryDiagnosticFlipY;
        private static float s_BoundaryDiagnosticClipFar;

        // 辺ごとの描画結果の診断です。Repaintごとに固定配列へ記録し、確保は行いません。
        private const int EdgeOutcomeDrawn = 0;
        private const int EdgeOutcomeFrontHemisphereRejected = 1;
        private const int EdgeOutcomeDepthNotPositive = 2;
        private const int EdgeOutcomeProjectionRejected = 3;
        private const int EdgeOutcomeGpuVertexRejected = 4;
        private const int EdgeOutcomeNotGpuPath = 5;
        private static readonly int[] s_BoundaryEdgeOutcomes = new int[12];
        private static readonly float[] s_BoundaryEdgeMaxAbsNdc = new float[12];
        private static readonly float[] s_BoundaryEdgeMinDepth = new float[12];
        private static int s_BoundaryEdgeCursor;
        private static int s_BoundaryEdgeRecordedCount;
        private static bool s_BoundaryDiagnosticRecorded;

        // 直近のRepaintで面を描いた条件と、各頂点のクリップ座標（w, z/w）を固定配列へ残します。
        // 画面では「面が欠けた原因」がfar不足・頂点の後方・Y反転のどれか区別できないためです。
        private static void RecordBoundaryFaceDiagnostics(
            in BoundaryFrame frame,
            in EffectiveProjectionSnapshot effectiveProjection,
            in Matrix4x4 boundaryViewProjection,
            float clipFar,
            bool flipY)
        {
            s_BoundaryDiagnosticClipFar = clipFar;
            Vector4 originClip = boundaryViewProjection *
                new Vector4(frame.WarpCenter.x, frame.WarpCenter.y, frame.WarpCenter.z, 1.0f);
            for (int i = 0; i < BoundaryMappedFaceVertexBuffer.Length; i++)
            {
                Vector3 relative = BoundaryMappedFaceVertexBuffer[i] - frame.WarpCenter;
                s_BoundaryFaceClipDiagnostic[i] = originClip + (boundaryViewProjection *
                    new Vector4(relative.x, relative.y, relative.z, 0.0f));
            }

            s_BoundaryDiagnosticFrame = frame;
            s_BoundaryDiagnosticNearFar = new Vector2(
                effectiveProjection.NearClipPlane, effectiveProjection.FarClipPlane);
            s_BoundaryDiagnosticFlipY = flipY;
            s_BoundaryDiagnosticRecorded = true;
        }

        /// <summary>
        /// 直近のRepaintの境界面の描画条件を報告します。面ごとに、入る側で省かれたか、
        /// 4頂点のうち視点の前(w&gt;0)にある数、near/far内(0&lt;=z/w&lt;=1)にある数を示します。
        /// </summary>
        internal static string DescribeBoundaryFaceDiagnostic(SceneView sceneView, OmniViewState state)
        {
            if (!s_BoundaryDiagnosticRecorded)
            {
                return "boundaryFaces=none (no Repaint has drawn the faces yet)";
            }

            System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
            BoundaryFrame f = s_BoundaryDiagnosticFrame;
            var text = new System.Text.StringBuilder(768);
            text.Append("radial=").Append(f.Radial ? 1 : 0)
                .Append(", selfCentered=").Append(f.UsesInterpolationWeight ? 1 : 0)
                .Append(", near=").Append(s_BoundaryDiagnosticNearFar.x.ToString("G6", inv))
                .Append(", far=").Append(s_BoundaryDiagnosticNearFar.y.ToString("G6", inv))
                .Append(", clipFar=").Append(s_BoundaryDiagnosticClipFar.ToString("G6", inv))
                .Append(", flipY=").Append(s_BoundaryDiagnosticFlipY ? 1 : 0)
                .Append(", observer=").Append(f.ObserverPosition.ToString("G6", inv))
                .Append(", preimage=").Append(f.ObserverPreimage.ToString("G6", inv))
                .Append(", warpCenter=").Append(f.WarpCenter.ToString("G6", inv))
                .Append(", log2M=").Append(f.Curve.Log2ViewScale.ToString("G6", inv))
                .Append(", showFaces=").Append(state != null && ShouldDrawBoundaryFaces(state) ? 1 : 0)
                // 要求farが十分(約1.7e4)なのに実farが足りなければ、要求が投影へ反映されていません。
                .Append(", requiredFar=").Append(
                    ResolveProjectionFarRequirement(sceneView.camera).ToString("G6", inv))
                .Append(", cameraFar=").Append(sceneView.camera.farClipPlane.ToString("G6", inv))
                .Append(", cameraNear=").Append(sceneView.camera.nearClipPlane.ToString("G6", inv));
            Vector3 preimage = f.ObserverPreimage;
            for (int face = 0; face < BoundaryFaces.GetLength(0); face++)
            {
                int front = 0;
                int inDepth = 0;
                var w = new System.Text.StringBuilder(64);
                for (int corner = 0; corner < 4; corner++)
                {
                    Vector4 clip = s_BoundaryFaceClipDiagnostic[(face * 4) + corner];
                    bool isFront = clip.w > 0.0f;
                    front += isFront ? 1 : 0;
                    float zOverW = isFront ? clip.z / clip.w : float.NaN;
                    inDepth += isFront && zOverW >= 0.0f && zOverW <= 1.0f ? 1 : 0;
                    w.Append(corner == 0 ? "" : "/").Append(
                        clip.w.ToString("G4", System.Globalization.CultureInfo.InvariantCulture));
                }

                text.Append(", f").Append(face)
                    .Append("[entry=").Append(IsBoundaryEntryFace(face, preimage) ? 1 : 0)
                    .Append(" front=").Append(front)
                    .Append(" inDepth=").Append(inDepth)
                    .Append(" w=").Append(w).Append(']');
            }

            return text.ToString();
        }

        /// <summary>
        /// Renderer集合に属さない安全域面・線が必要とするScene Viewの実farを返します。
        /// 面と線が共有する8隅・論理中心・Radial曲線だけから固定回数で計算し、Scene走査や
        /// 前フレームの描画キャッシュには依存しません。
        /// </summary>
        internal static float ResolveProjectionFarRequirement(Camera camera)
        {
            if(camera==null||camera.cameraType!=CameraType.SceneView||
               !RadialGlobalEditorDriver.TryResolveSceneView(camera,out SceneView sceneView))
            {
                return 0.0f;
            }

            OmniViewState state=OmniViewStateRegistry.GetOrCreate(sceneView);
            SceneViewWarpMode mode=ResolveEffectiveMode(state);
            bool radial=mode==SceneViewWarpMode.Radial&&state!=null;
            if(!TryResolveBoundaryFrameBeforeRender(
                   sceneView,state,camera,radial,out BoundaryFrame frame))
            {
                return 0.0f;
            }

            return GetRequiredBoundaryFarClip(camera,in frame);
        }

        /// <summary>
        /// 描画前（beginCameraRendering）に、これから描く面・辺の座標系を見積もります。
        /// </summary>
        /// <remarks>
        /// この時点ではcamera packetがまだ公開されていないため、RenderSystemと同じdriver
        /// （探索中はアンカー）の曲線を使います。描画後の面・辺は、公開されたpacketから
        /// <see cref="TryResolveBoundaryFrame"/>で同じ規約のframeを作ります。
        /// </remarks>
        private static bool TryResolveBoundaryFrameBeforeRender(
            SceneView sceneView,
            OmniViewState state,
            Camera camera,
            bool radial,
            out BoundaryFrame frame)
        {
            frame=BoundaryFrame.Identity(camera.transform.position);
            if(!radial||!RadialGlobalEditorDriver.TryResolveSceneCurve(camera,out RadialSettings curve))
            {
                return IsFinite(frame.ObserverPosition);
            }

            Omni.Logical.SceneViewRenderContext context=
                Omni.Logical.SceneViewViewportController.ResolveRenderContext(camera);
            if(!TryResolveRadialCameraPosition(
                   sceneView,state,in context,out Omni.Logical.Position3 center)||
               !TryResolveGridObservationPosition(
                   sceneView,true,out Omni.Logical.Position3 eye))
            {
                return false;
            }

            if(state.ExploreFromSceneView)
            {
                return TryCreateRadialBoundaryFrame(
                    in curve,0.0f,in center,Omni.Logical.Vector3.Zero,out frame);
            }

            if(state.StandardDisplayMode==OmniMeshDisplayMode.Shading)
            {
                if(!eye.TryToFloat3(out float3 eyePosition))
                {
                    return false;
                }

                frame=BoundaryFrame.Identity(ToVector3(eyePosition));
                return IsFinite(frame.ObserverPosition);
            }

            return Omni.Logical.Position3.TryDifference(
                    eye,center,out Omni.Logical.Vector3 eyeRelative)&&
                TryCreateRadialBoundaryFrame(
                    in curve,-1.0f,in center,in eyeRelative,out frame);
        }

        /// <summary>
        /// 境界キューブ描画で使うRadialの圧縮中心Rを物理座標で求めます。
        /// </summary>
        /// <remarks>
        /// 物理ピボットが原点付近へピン留めされている間、<c>camera.transform.position</c>は
        /// 実際の論理位置と無関係な仮の値になります。境界キューブは絶対原点±安全域に固定された
        /// 頂点で描くため、これをそのまま使うと「安全域の外にいるのに、境界キューブは常に
        /// カメラのすぐ近くにある」ように描かれます（安全域の外にいるのに安全域の内側が
        /// 表示される不具合。実機で確認済み）。グリッド・ラベル描画
        /// (<see cref="TryTransformCameraRelativePoint"/>)が既にそうしているのと同じく、
        /// 固定小数点の圧縮中心(<paramref name="radialCameraPosition"/>、呼び出し元で解決済み)から
        /// 導出した値を優先する。この値を観察位置Sとして流用してはいけない。標準モード、または変換に失敗した場合は
        /// <c>camera.transform.position</c>へフォールバックする。現行Q95.96の全域は有限な
        /// <c>float</c>へ変換可能だが、表現形式の変更や不正値に対する防御境界として維持する。
        /// </remarks>
        internal static Vector3 ResolveTrueBoundaryCameraPosition(
            Camera camera, bool radial, in Omni.Logical.Position3 radialCameraPosition)
        {
            Vector3 resolvedCenter = camera.transform.position;
            if (!radial)
            {
                return resolvedCenter;
            }

            if (radialCameraPosition.TryToFloat3(out float3 renderRelative))
            {
                var candidate = new Vector3(
                    renderRelative.x, renderRelative.y, renderRelative.z);

                if (IsFinite(candidate))
                {
                    resolvedCenter = candidate;
                }
            }

            return resolvedCenter;
        }

        /// <summary>
        /// 安全域の面・辺を描く座標系です。シーン描画がそのRepaintで実際に使ったcamera packetの
        /// 写像中心・eyeの扱い・曲線（Mを含む）と一致させます。
        /// </summary>
        internal readonly struct BoundaryFrame
        {
            /// <summary>中心からの距離で写像する場合はtrue。falseは物理（恒等）空間です。</summary>
            internal readonly bool Radial;
            internal readonly RadialSettings Curve;
            /// <summary>写像中心の物理位置です。恒等空間では観察位置と同じです。</summary>
            internal readonly Vector3 WarpCenter;
            /// <summary>写像後の空間で面・辺を見る観察位置です。</summary>
            internal readonly Vector3 ObserverPosition;
            /// <summary>観察位置の写像前の位置です。視線が箱へ入る側の面の判定に使います。</summary>
            internal readonly Vector3 ObserverPreimage;
            /// <summary>
            /// 自己中心の写像でだけtrueです。このときだけ写像が視線方向を保つため、
            /// 接線倍率weightで元の面上の点をピクセル単位で復元できます（シーンのLit経路と同じ規約）。
            /// </summary>
            internal readonly bool UsesInterpolationWeight;

            internal BoundaryFrame(
                bool radial,
                in RadialSettings curve,
                Vector3 warpCenter,
                Vector3 observerPosition,
                Vector3 observerPreimage,
                bool usesInterpolationWeight)
            {
                Radial = radial;
                Curve = curve;
                WarpCenter = warpCenter;
                ObserverPosition = observerPosition;
                ObserverPreimage = observerPreimage;
                UsesInterpolationWeight = usesInterpolationWeight;
            }

            /// <summary>物理（恒等）空間のframeです。</summary>
            internal static BoundaryFrame Identity(Vector3 observerPosition) =>
                new BoundaryFrame(
                    false, RadialSettings.Default,
                    observerPosition, observerPosition, observerPosition, false);
        }

        /// <summary>
        /// シーンのcamera packetと同じeyeの扱いで、安全域の面・辺の座標系を作ります。
        /// </summary>
        /// <param name="curve">シーンが使った曲線（Log2ViewScaleを含む）。</param>
        /// <param name="eyeMode">packetのeye marker。0は自己中心、+1はOrbit表示残差、-1は比較表示の物理eyeです。</param>
        /// <param name="warpCenter">写像中心の論理位置。</param>
        /// <param name="eyeRelative">packetのeye相対値（写像中心からの論理差分）。</param>
        /// <remarks>
        /// RadialInject.hlslのOmniRadialEyeSampleと同じ分岐です。比較表示（-1）は対象だけを
        /// C+F(P-C)へ圧縮し、視点Eは写像しません（RadialComparisonDisplay.md）。
        /// </remarks>
        internal static bool TryCreateRadialBoundaryFrame(
            in RadialSettings curve,
            float eyeMode,
            in Omni.Logical.Position3 warpCenter,
            in Omni.Logical.Vector3 eyeRelative,
            out BoundaryFrame frame)
        {
            frame = default;
            if (!warpCenter.TryToFloat3(out float3 center) ||
                !eyeRelative.TryToFloat3(out float3 eye) ||
                !math.all(math.isfinite(center)) || !math.all(math.isfinite(eye)))
            {
                return false;
            }

            if (eyeMode < -0.5f)
            {
                // 比較表示：Eは物理位置のまま。観察位置の写像前は F^-1(E-C) です。
                if (!curve.TryUnmap(eye, out Omni.Logical.Vector3 eyePreimage) ||
                    !eyePreimage.TryToFloat3(out float3 preimage))
                {
                    return false;
                }

                frame = new BoundaryFrame(
                    true, in curve,
                    ToVector3(center), ToVector3(center + eye), ToVector3(center + preimage),
                    false);
            }
            else if (eyeMode > 0.5f)
            {
                // Orbit表示残差rは写像前に差し引かれ、eyeの写像は0です。中心をC+rへ移した自己中心です。
                Vector3 presentationCenter = ToVector3(center + eye);
                frame = new BoundaryFrame(
                    true, in curve,
                    presentationCenter, presentationCenter, presentationCenter, true);
            }
            else
            {
                if (!curve.TryMap(eyeRelative, out float3 mappedEye) ||
                    !math.all(math.isfinite(mappedEye)))
                {
                    return false;
                }

                // eyeが中心にある場合だけ視線方向が保たれ、weightによる復元が成立します。
                bool selfCentered = math.lengthsq(mappedEye) <= 1.0e-12f;
                frame = new BoundaryFrame(
                    true, in curve,
                    ToVector3(center), ToVector3(center + mappedEye), ToVector3(center + eye),
                    selfCentered);
            }

            return IsFinite(frame.WarpCenter) &&
                IsFinite(frame.ObserverPosition) &&
                IsFinite(frame.ObserverPreimage);
        }

        /// <summary>
        /// 安全域の面・辺を描く座標系を、同じRepaintのシーン描画が使ったcamera packetから解決します。
        /// </summary>
        /// <remarks>
        /// 比較表示で「ワープ前」をShadingにしている間、Standard proxyはScene View視点基準の恒等packetで
        /// 物理深度を書きます。そこへ圧縮空間の面を重ねると、面が部屋の内側に入り込みます
        /// （2026-09-23のLightmaps.unityで実測）。このときは面・辺も物理空間で描き、
        /// 安全域内の物体表面に色が重ならないようにします。
        /// </remarks>
        private static bool TryResolveBoundaryFrame(
            SceneView sceneView,
            OmniViewState state,
            bool radial,
            in EffectiveProjectionSnapshot effectiveProjection,
            in Omni.Logical.Position3 fallbackCenter,
            out BoundaryFrame frame)
        {
            frame = default;
            Camera camera = sceneView != null ? sceneView.camera : null;
            if (camera == null)
            {
                return false;
            }

            if (!radial)
            {
                frame = BoundaryFrame.Identity(camera.transform.position);
                return IsFinite(frame.ObserverPosition);
            }

            // Radial表示なのにシーン側packetが無い回は、深度の単位を確定できないので描きません。
            if (!effectiveProjection.HasCameraPacket)
            {
                return false;
            }

            RadialGlobalRenderSystem.SharedCameraPacket packet = effectiveProjection.CameraPacket;
            return TryCreateBoundaryFrameFromPacket(
                in packet,
                state != null && state.StandardDisplayMode == OmniMeshDisplayMode.Shading,
                camera.transform.position,
                in fallbackCenter,
                out frame);
        }

        /// <summary>
        /// シーンのcamera packetから、安全域の面・辺の座標系を作ります。
        /// </summary>
        /// <param name="standardShading">比較表示の「ワープ前」がShadingならtrue。</param>
        /// <param name="identityObserver">packetが恒等のときの観察位置（Scene Viewの物理位置）。</param>
        /// <param name="fallbackCenter">packetが論理中心を持たない場合の写像中心。</param>
        internal static bool TryCreateBoundaryFrameFromPacket(
            in RadialGlobalRenderSystem.SharedCameraPacket packet,
            bool standardShading,
            Vector3 identityObserver,
            in Omni.Logical.Position3 fallbackCenter,
            out BoundaryFrame frame)
        {
            frame = default;
            if (!packet.Enabled || packet.Curve.y < -0.5f)
            {
                // シーン側が恒等（Radial不適用）で描いた回は、面・辺も物理空間で描きます。
                frame = BoundaryFrame.Identity(identityObserver);
                return IsFinite(frame.ObserverPosition);
            }

            RadialSettings curve = CreateCurveFromPacket(in packet);
            Omni.Logical.Position3 center = packet.HasLogicalCenter
                ? packet.LogicalCenter
                : fallbackCenter;
            if (!TryDecodePacketVector(packet.EyeRelative, out Omni.Logical.Vector3 eyeRelative))
            {
                return false;
            }

            float eyeMode = packet.State.z;
            if (eyeMode < -0.5f && standardShading)
            {
                // 比較表示のStandard proxyは物理深度なので、面・辺も物理空間（視点E）で描きます。
                if (!Omni.Logical.Position3.TryAdd(center, eyeRelative, out Omni.Logical.Position3 eye) ||
                    !eye.TryToFloat3(out float3 eyePosition))
                {
                    return false;
                }

                frame = BoundaryFrame.Identity(ToVector3(eyePosition));
                return IsFinite(frame.ObserverPosition);
            }

            return TryCreateRadialBoundaryFrame(
                in curve, eyeMode, in center, in eyeRelative, out frame);
        }

        /// <summary>packetのCurve（S, mode, 予約, log2M）をRadialSettingsへ戻します。曲線は Smooth Log（S = 1）だけなので log2M だけを読みます。</summary>
        internal static RadialSettings CreateCurveFromPacket(
            in RadialGlobalRenderSystem.SharedCameraPacket packet)
        {
            return new RadialSettings(packet.Curve.w);
        }

        /// <summary>packetの仮数xyz・指数wを論理ベクトルへ戻します。</summary>
        internal static bool TryDecodePacketVector(Vector4 encoded, out Omni.Logical.Vector3 value)
        {
            float scale = Mathf.Pow(2.0f, encoded.w);
            var decoded = new float3(encoded.x * scale, encoded.y * scale, encoded.z * scale);
            if (!math.all(math.isfinite(decoded)))
            {
                value = Omni.Logical.Vector3.Zero;
                return false;
            }

            return Omni.Logical.Vector3.TryFromFloat3(decoded, out value);
        }

        private static Vector3 ToVector3(float3 value) => new Vector3(value.x, value.y, value.z);

        /// <summary>
        /// 観察位置(<paramref name="observerPosition"/>)を原点とするworldToCamera行列を
        /// 組みます（境界キューブの面・辺で共通、<see cref="RadialObserverCulling.BuildBoxCullingMatrix"/>
        /// と同じ式。前方=-Zへの反転が必要な理由も同メソッドのコメント参照）。
        /// </summary>
        private static Matrix4x4 BuildTrueWorldToCameraMatrix(Vector3 observerPosition, Quaternion rotation)
        {
            return Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) *
                Matrix4x4.TRS(observerPosition, rotation, Vector3.one).inverse;
        }

        /// <summary>
        /// 境界キューブの面をGPUへ渡す単一のview-projectionを組みます。
        /// <paramref name="flipY"/>は呼び出し側が<see cref="ShouldFlipImmediateModeProjection"/>で
        /// 判定した値を渡します（純関数として保つため、ここではshader globalを読みません）。
        /// </summary>
        internal static Matrix4x4 BuildBoundaryViewProjection(
            Matrix4x4 projection, Matrix4x4 worldToCamera, bool flipY)
        {
            return GL.GetGPUProjectionMatrix(projection, flipY) * worldToCamera;
        }

        /// <summary>
        /// 境界キューブの面のラスタ用に、far平面だけを<paramref name="requiredFar"/>まで伸ばした投影を返します。
        /// 既に足りていれば<paramref name="projection"/>をそのまま返します。
        /// </summary>
        /// <remarks>
        /// 深度（SV_Depth）は別の行列で出すため、ここで広げたfarは深度の符号化を変えません。
        /// x/w・y/wはfar平面に依存しないので、面の画面上の形も変わりません。
        /// <c>Camera.projectionMatrix</c>を組み直さず、深度に関わる2要素（m22/m23）だけを書き換えるのは、
        /// 物理カメラのセンサーサイズ・Gate Fit・レンズシフトを落とさないためです。
        /// 透視は<c>m22=-(f+n)/(f-n)</c>・<c>m23=-2fn/(f-n)</c>、平行は<c>m22=-2/(f-n)</c>・
        /// <c>m23=-(f+n)/(f-n)</c>です（OpenGL規約）。
        /// </remarks>
        internal static Matrix4x4 BuildBoundaryClipProjection(
            Matrix4x4 projection, float near, float far, float requiredFar, bool orthographic)
        {
            if (!float.IsFinite(requiredFar) || !float.IsFinite(near) || !float.IsFinite(far) ||
                near <= 0.0f || far <= near || requiredFar <= far)
            {
                return projection;
            }

            Matrix4x4 clip = projection;
            if (orthographic)
            {
                clip.m22 = -2.0f / (requiredFar - near);
                clip.m23 = -(requiredFar + near) / (requiredFar - near);
            }
            else
            {
                clip.m22 = -(requiredFar + near) / (requiredFar - near);
                clip.m23 = -(2.0f * requiredFar * near) / (requiredFar - near);
            }

            return clip;
        }

        /// <summary>
        /// 境界キューブの隅を、面（シェーダー頂点段）と同じ規則でワープします。実際に
        /// ワープされるオブジェクトと同じ見かけの位置になるようにするためです。
        /// </summary>
        /// <remarks>
        /// ワープに失敗した場合は元の位置のまま返します（隠しすぎない側に倒す方針。
        /// かつての<c>TryGetOcclusionDepth</c>と同じフォールバック方針）。
        /// </remarks>
        internal static Vector3 WarpBoundaryCorner(Vector3 corner, Vector3 warpCenter, in RadialSettings curve)
        {
            Vector3 relative = corner - warpCenter;
            if (Omni.Logical.Vector3.TryFromFloat3(
                    new float3(relative.x, relative.y, relative.z), out Omni.Logical.Vector3 logicalRelative) &&
                curve.TryMap(logicalRelative, out float3 mapped))
            {
                return warpCenter + new Vector3(mapped.x, mapped.y, mapped.z);
            }

            return corner;
        }

        /// <summary>
        /// 境界キューブの面を欠けさせないよう、far平面だけを立方体の最遠隅より外へ伸ばした
        /// 投影行列を返します。既に足りていればカメラの投影行列をそのまま返します。
        /// </summary>
        /// <remarks>
        /// <see cref="Camera.projectionMatrix"/>を作り直さず深度に関わる2要素だけを書き換えるのは、
        /// 物理カメラのセンサーサイズ・Gate Fit・レンズシフトを落とさないためです。
        /// <c>Matrix4x4.Perspective(camera.fieldOfView, ...)</c>で組み直すとそれらが失われます。
        /// 行列はOpenGL規約（<c>Camera.projectionMatrix</c>と同じ）で、透視投影なら
        /// <c>m22=-(f+n)/(f-n)</c>・<c>m23=-2fn/(f-n)</c>、平行投影なら
        /// <c>m22=-2/(f-n)</c>・<c>m23=-(f+n)/(f-n)</c>がfar/nearを決めます。
        /// </remarks>
        /// <summary>
        /// 観察位置S(<paramref name="observerPosition"/>、ピン留めの影響を受けない)から、
        /// 圧縮中心R(<paramref name="warpCenter"/>)で写像した境界キューブの最も遠い隅までの距離に余裕を足して返します。
        /// </summary>
        /// <remarks>
        /// 対数モードでは頂点シェーダーが8隅をワープしてから<c>_BoundaryClipVP</c>を適用するため、
        /// ここでも<see cref="WarpBoundaryCorner"/>でワープした後の隅で距離を測ります
        /// （ワープ後は通常大幅に近くなりますが、退化ケースでも安全側を保つため実測します）。
        /// 標準モードは無変換のまま、Scene Viewの物理位置から距離を測ります。
        /// </remarks>
        private static float GetRequiredBoundaryFarClip(
            Camera camera,
            in BoundaryFrame frame)
        {
            FillBoundaryCorners(BoundaryCornerBuffer);
            float maximumDistance = 0.0f;
            for (int i = 0; i < BoundaryCornerBuffer.Length; i++)
            {
                Vector3 corner = frame.Radial
                    ? WarpBoundaryCorner(BoundaryCornerBuffer[i], frame.WarpCenter, frame.Curve)
                    : BoundaryCornerBuffer[i];
                maximumDistance = Mathf.Max(
                    maximumDistance, Vector3.Distance(frame.ObserverPosition, corner));
            }

            return (maximumDistance * 1.01f) + camera.nearClipPlane;
        }

        /// <summary>
        /// 境界キューブの6面を、面ごとのサブメッシュに分けた24頂点のメッシュとして返します。
        /// 色は面ごとに違うので、1回のDrawMeshNowでまとめず面単位で描き分けます。
        /// </summary>
        private static Mesh GetBoundaryFaceMesh()
        {
            if (s_BoundaryFaceMesh != null &&
                Mathf.Approximately(s_BoundaryFaceMeshLimit, FloatLimit))
            {
                return s_BoundaryFaceMesh;
            }

            if (s_BoundaryFaceMesh == null)
            {
                s_BoundaryFaceMesh = new Mesh
                {
                    name = "Omni Boundary Faces",
                    hideFlags = HideFlags.HideAndDontSave,
                };
            }

            Vector3[] vertices = CreateBoundaryFaceVertices();
            int faceCount = BoundaryFaces.GetLength(0);

            s_BoundaryFaceMesh.Clear();
            s_BoundaryFaceMesh.subMeshCount = faceCount;
            s_BoundaryFaceMesh.vertices = vertices;
            // TEXCOORD0は未写像の同じ24頂点（xyz）と深度補間weight（w）です。POSITIONと
            // weightは描画時にBoundaryFrameから更新し、TEXCOORD0はfragment深度の正本にします。
            var rawAndWeight = new Vector4[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                rawAndWeight[i] = new Vector4(vertices[i].x, vertices[i].y, vertices[i].z, 1.0f);
            }
            s_BoundaryFaceMesh.SetUVs(0, rawAndWeight);
            for (int i = 0; i < faceCount; i++)
            {
                int b = i * 4;
                s_BoundaryFaceMesh.SetTriangles(
                    new[] { b, b + 1, b + 2, b, b + 2, b + 3 }, i);
            }

            // Cull Offの単色描画なので法線・UVは不要です。バウンズだけは実サイズ+重なりマージン分へ
            // 広げて、カメラが立方体の内側にいるときにカリングで消えないようにします。
            s_BoundaryFaceMesh.bounds = new Bounds(
                Vector3.zero, Vector3.one * (FloatLimit * 2.0f));
            s_BoundaryFaceMeshLimit = FloatLimit;
            OmniInvariantMonitor.NotifyBoundaryFaceEdgeAlignment(vertices, FloatLimit);
            return s_BoundaryFaceMesh;
        }

        /// <summary>
        /// 面の画面輪郭を、辺と同じ<see cref="WarpBoundaryCorner"/>の8隅から更新し、
        /// TEXCOORD0へ写像前の位置と深度補間weightを書きます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 以前は面だけHLSL、辺だけC#で同じ数式を別評価していたため、Radial時だけ11pxの
        /// 実画面ずれが発生しました。固定24頂点配列を再利用し、毎Repaintのmanaged allocationを
        /// 発生させずに唯一のCPU写像結果へ統合します。
        /// </para>
        /// <para>
        /// weightはシーンのLit経路（RadialInject.hlslのOmniRadialDepthPosition）と同じ規約です。
        /// 自己中心では接線倍率F(d)/dを使い、視線zの符号に依存させません。以前は写像後wと
        /// 写像前wの比を使い、視点より後ろの頂点で1へ縮退させていたため、正しい値（約1e-3）と
        /// 桁違いになり、復元した面上の点と深度が手前へずれていました。自己中心以外は1です。
        /// </para>
        /// </remarks>
        private static void UpdateBoundaryFaceMappedVertices(
            Mesh mesh,
            in BoundaryFrame frame)
        {
            FillBoundaryCorners(BoundaryCornerBuffer);
            for (int face = 0; face < BoundaryFaces.GetLength(0); face++)
            {
                float maximumLog2Weight = float.NegativeInfinity;
                for (int corner = 0; corner < 4; corner++)
                {
                    int index = (face * 4) + corner;
                    Vector3 raw = BoundaryCornerBuffer[BoundaryFaces[face, corner]];
                    BoundaryMappedFaceVertexBuffer[index] = frame.Radial
                        ? WarpBoundaryCorner(raw, frame.WarpCenter, frame.Curve)
                        : raw;
                    float log2Weight = frame.UsesInterpolationWeight &&
                        TryGetBoundaryInterpolationLog2Weight(
                            raw - frame.WarpCenter, frame.Curve, out float value)
                        ? value
                        : 0.0f;
                    BoundaryFaceLog2WeightBuffer[index] = log2Weight;
                    maximumLog2Weight = Mathf.Max(maximumLog2Weight, log2Weight);
                }

                // 同じ三角形内の共通倍率は同次除算で消えます。面ごとに最大値で正規化し、
                // 巨大なMでもvaryingを有限の範囲へ収めます。
                for (int corner = 0; corner < 4; corner++)
                {
                    int index = (face * 4) + corner;
                    Vector3 raw = BoundaryCornerBuffer[BoundaryFaces[face, corner]];
                    float weight = Mathf.Pow(
                        2.0f, BoundaryFaceLog2WeightBuffer[index] - maximumLog2Weight);
                    BoundaryFaceRawAndWeightBuffer[index] =
                        new Vector4(raw.x, raw.y, raw.z, weight);
                }
            }

            const MeshUpdateFlags flags =
                MeshUpdateFlags.DontRecalculateBounds |
                MeshUpdateFlags.DontValidateIndices |
                MeshUpdateFlags.DontNotifyMeshUsers;
            mesh.SetVertices(
                BoundaryMappedFaceVertexBuffer,
                0,
                BoundaryMappedFaceVertexBuffer.Length,
                flags);
            mesh.SetUVs(
                0,
                BoundaryFaceRawAndWeightBuffer,
                0,
                BoundaryFaceRawAndWeightBuffer.Length,
                flags);
        }

        /// <summary>
        /// 自己中心の深度補間weight（接線倍率F(d)/d）のlog2を返します。
        /// </summary>
        /// <param name="rawRelative">写像中心からの写像前の差分。</param>
        internal static bool TryGetBoundaryInterpolationLog2Weight(
            Vector3 rawRelative, in RadialSettings curve, out float log2Weight)
        {
            log2Weight = 0.0f;
            float rawLength = rawRelative.magnitude;
            if (!(rawLength > 0.0f) || !float.IsFinite(rawLength) ||
                !Omni.Logical.Vector3.TryFromFloat3(
                    new float3(rawRelative.x, rawRelative.y, rawRelative.z),
                    out Omni.Logical.Vector3 logicalRelative) ||
                !curve.TryMap(logicalRelative, out float3 mapped))
            {
                return false;
            }

            float mappedLength = math.length(mapped);
            if (!(mappedLength > 0.0f) || !float.IsFinite(mappedLength))
            {
                return false;
            }

            log2Weight = math.log2(mappedLength) - math.log2(rawLength);
            return float.IsFinite(log2Weight);
        }

        /// <summary>面の24頂点について、写像後の位置とTEXCOORD0（写像前の位置・weight）を返します。</summary>
        internal static void GetBoundaryFaceVertexDataForTesting(
            in BoundaryFrame frame, out Vector3[] mapped, out Vector4[] rawAndWeight)
        {
            if (s_BoundaryFaceMesh == null)
            {
                GetBoundaryFaceMesh();
            }

            UpdateBoundaryFaceMappedVertices(s_BoundaryFaceMesh, in frame);
            mapped = (Vector3[])BoundaryMappedFaceVertexBuffer.Clone();
            rawAndWeight = (Vector4[])BoundaryFaceRawAndWeightBuffer.Clone();
        }

        internal static Vector3[] GetMappedBoundaryFaceVerticesForTesting(
            Vector3 warpCenter, bool radial, in RadialSettings curve)
        {
            FillBoundaryCorners(BoundaryCornerBuffer);
            var result = new Vector3[BoundaryMappedFaceVertexBuffer.Length];
            for (int face = 0; face < BoundaryFaces.GetLength(0); face++)
            {
                for (int corner = 0; corner < 4; corner++)
                {
                    Vector3 raw = BoundaryCornerBuffer[BoundaryFaces[face, corner]];
                    result[(face * 4) + corner] = radial
                        ? WarpBoundaryCorner(raw, warpCenter, in curve)
                        : raw;
                }
            }
            return result;
        }

        private static Vector3[] CreateBoundaryFaceVertices()
        {
            var corners = new Vector3[8];
            FillBoundaryCorners(corners);
            int faceCount = BoundaryFaces.GetLength(0);
            var vertices = new Vector3[faceCount * 4];
            for (int face = 0; face < faceCount; face++)
            {
                for (int corner = 0; corner < 4; corner++)
                {
                    vertices[(face * 4) + corner] = corners[BoundaryFaces[face, corner]];
                }
            }

            return vertices;
        }

        internal static Vector3[] GetBoundaryFaceVerticesForTesting()
        {
            return CreateBoundaryFaceVertices();
        }

        internal static void ResetBoundaryGpuVerificationOverridesForTesting()
        {
            SuppressBoundaryFacesForTesting = false;
            SuppressBoundaryEdgesForTesting = false;
            BoundaryFaceIndexForTesting = -1;
            BoundaryFaceOpacityForTesting = float.NaN;
            ClearFixedGridCaches();
        }

        internal static void InvalidateBoundaryGpuVerificationCacheForTesting()
        {
            ClearFixedGridCaches();
        }

        internal static void GetLastGridSubmissionDiagnosticsForTesting(
            out int lineCount,
            out int quadCount,
            out bool fixedGridCacheHit)
        {
            lineCount = s_LastFrameGpuGridLineCount;
            quadCount = s_LastFrameGpuGridQuadCount;
            fixedGridCacheHit = s_LastFrameFixedGridCacheHit;
        }

        /// <summary>直近のRepaintで確定した軸ラベルの矩形数です。</summary>
        internal static int LastFrameLabelRectCountForTesting => s_LastFrameLabelRectCount;

        /// <summary>
        /// GPU glyph化に使うフォントの解決状態です。ラベルがIMGUIへ縮退する原因を、
        /// 投影失敗と区別して外から読めるようにします。
        /// </summary>
        internal static void GetGridFontDiagnosticsForTesting(
            out string fontName, out bool hasTexture, out int fontSize, out string digitMetrics)
        {
            fontName = s_GpuGridFont != null ? s_GpuGridFont.name : "<null>";
            hasTexture = s_GpuGridFontTexture != null;
            fontSize = s_GpuGridFontSize;
            digitMetrics = "<none>";
            if (s_GpuGridFont != null &&
                s_GpuGridFont.GetCharacterInfo('0', out CharacterInfo zero, s_GpuGridFontSize, FontStyle.Normal) &&
                s_GpuGridFont.GetCharacterInfo('-', out CharacterInfo minus, s_GpuGridFontSize, FontStyle.Normal))
            {
                digitMetrics =
                    $"0[adv={zero.advance},gw={zero.glyphWidth},gh={zero.glyphHeight}," +
                    $"x={zero.minX}..{zero.maxX},y={zero.minY}..{zero.maxY}] " +
                    $"-[adv={minus.advance},gw={minus.glyphWidth},gh={minus.glyphHeight}," +
                    $"x={minus.minX}..{minus.maxX},y={minus.minY}..{minus.maxY}]";
            }
        }

        /// <summary>キャッシュ再生失敗からの復旧回数です。0なら一度も失敗していません。</summary>
        internal static int GridReplayResubmitCountForTesting => s_GridReplayResubmitCount;

        internal static void ResetGridReplayResubmitCountForTesting()
        {
            s_GridReplayResubmitCount = 0;
        }

        private static Material GetBoundaryFaceMaterial()
        {
            if (s_BoundaryFaceMaterial != null)
            {
                return s_BoundaryFaceMaterial;
            }

            Shader shader = Shader.Find("Hidden/Omni/RadialBoundaryFace");
            if (shader == null)
            {
                if (!s_BoundaryFaceShaderMissingLogged)
                {
                    // 毎フレーム出すとConsoleが埋まるので一度だけ知らせます。
                    s_BoundaryFaceShaderMissingLogged = true;
                    Debug.LogWarning(OmniL10n.Tr(
                        "[Omni] Shader Hidden/Omni/RadialBoundaryFace was not found. The boundary " +
                        "cube's face display will be skipped."));
                }

                return null;
            }

            s_BoundaryFaceMaterial = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            return s_BoundaryFaceMaterial;
        }

        /// <summary>
        /// 境界キューブの12辺と原点3軸を描きます。辺はclip-space線としてGPU深度テストへ提出し、
        /// 遮蔽時は専用passで50%アルファへ減光します。
        /// CPU側スクリーン矩形近似は使いません。写像中心・観察位置・曲線は面と同じ
        /// <see cref="BoundaryFrame"/>を使います（<see cref="WarpBoundaryCorner"/>参照）。
        /// </summary>
        private static void DrawBoundaryCubeEdges(
            SceneView sceneView, OmniViewState state, in BoundaryFrame frame)
        {
            Camera camera = sceneView.camera;
            Matrix4x4 worldToCamera = BuildTrueWorldToCameraMatrix(
                frame.ObserverPosition, camera.transform.rotation);

            FillBoundaryCorners(BoundaryCornerBuffer);
            Vector3[] corners = BoundaryCornerBuffer;
            s_BoundaryEdgeCursor = 0;
            s_BoundaryEdgeRecordedCount = 0;

            for (int i = 0; i < BoundaryEdges.GetLength(0); i++)
            {
                int varyingAxis = i / 4;
                DrawBoundaryEdge(
                    sceneView,
                    corners[BoundaryEdges[i, 0]],
                    corners[BoundaryEdges[i, 1]],
                    GetBoundaryEdgeColor(state, varyingAxis),
                    BoundaryLineWidth,
                    frame.Radial,
                    frame.Curve,
                    frame.WarpCenter,
                    frame.ObserverPosition,
                    worldToCamera);
            }

        }

        /// <summary>
        /// 有限の境界キューブ辺を、実シーンのオクルーダーを考慮してScene Viewの画面座標へ
        /// 投影します。対数モードでは<see cref="WarpBoundaryCorner"/>で隅そのものをワープしてから
        /// 投影するため、実際にワープされるオブジェクトと同じ見かけの位置・大きさになります
        /// （面と同じ規則）。描画点そのものが既にワープ済みなので、投影から得られる深度が
        /// そのまま正しいオクルージョン深度になります（かつての深度専用ワープは不要になった）。
        /// </summary>
        private static void DrawBoundaryEdge(
            SceneView sceneView,
            Vector3 cornerA,
            Vector3 cornerB,
            Color color,
            float width,
            bool radial,
            in RadialSettings curve,
            Vector3 warpCenter,
            Vector3 observerPosition,
            Matrix4x4 worldToCamera)
        {
            Camera camera = sceneView.camera;
            Rect guiRect = new Rect(0.0f, 0.0f, camera.pixelWidth, camera.pixelHeight);
            int edgeIndex = s_BoundaryEdgeCursor++;

            // 端点は観察位置からの相対位置で作り、camera座標へは線形部分だけを掛けます。
            // 絶対座標のままfloatで平行移動すると、観察位置の近くの深度が丸め誤差に埋もれます。
            Vector3 cameraA = worldToCamera.MultiplyVector(
                ResolveEdgeRelativeToObserver(cornerA, radial, in curve, warpCenter, observerPosition));
            Vector3 cameraB = worldToCamera.MultiplyVector(
                ResolveEdgeRelativeToObserver(cornerB, radial, in curve, warpCenter, observerPosition));

            if (!TryClipCameraSegmentToFront(cameraA, cameraB, out cameraA, out cameraB))
            {
                RecordBoundaryEdgeOutcome(edgeIndex, EdgeOutcomeFrontHemisphereRejected);
                return;
            }

            Matrix4x4 boundaryProjection = GetBoundaryProjection(camera);

            float depthA = -cameraA.z;
            float depthB = -cameraB.z;
            if (!float.IsFinite(depthA) || !float.IsFinite(depthB) ||
                depthA <= 0.0001f || depthB <= 0.0001f)
            {
                RecordBoundaryEdgeOutcome(edgeIndex, EdgeOutcomeDepthNotPositive,
                    0.0f, Mathf.Min(depthA, depthB));
                return;
            }

            if (!TryProjectCameraSpacePointIgnoringClipPlanes(
                    boundaryProjection, guiRect, cameraA, out Vector2 guiA) ||
                !TryProjectCameraSpacePointIgnoringClipPlanes(
                    boundaryProjection, guiRect, cameraB, out Vector2 guiB))
            {
                RecordBoundaryEdgeOutcome(edgeIndex, EdgeOutcomeProjectionRejected);
                return;
            }

            int gpuLinesBefore = GpuGridLines.Count;
            DrawGuiSegment(guiRect, guiA, guiB, depthA, depthB, color, width, true);
            int outcome = !s_UseGpuGrid
                ? EdgeOutcomeNotGpuPath
                : GpuGridLines.Count > gpuLinesBefore
                    ? EdgeOutcomeDrawn
                    : EdgeOutcomeGpuVertexRejected;
            RecordBoundaryEdgeOutcome(
                edgeIndex, outcome,
                Mathf.Max(ResolveMaxAbsNdc(guiA, guiRect), ResolveMaxAbsNdc(guiB, guiRect)),
                Mathf.Min(depthA, depthB));
        }

        /// <summary>
        /// 辺の端点を、観察位置からの相対位置として返します。対数時は隅を写像してから差分を取ります。
        /// </summary>
        /// <remarks>
        /// 写像と差分を倍精度で行い、最後にfloatへ変換します。隅は絶対座標（約1e4 m）なので、
        /// floatのまま観察位置を引くと、観察位置の近くの深度（約1e-4 m）が丸め誤差（約1e-3 m）に埋もれます。
        /// 写像できない場合は未写像の相対位置を返します（<see cref="WarpBoundaryCorner"/>と同じ戻し方）。
        /// </remarks>
        private static Vector3 ResolveEdgeRelativeToObserver(
            Vector3 corner, bool radial, in RadialSettings curve, Vector3 warpCenter, Vector3 observerPosition)
        {
            double observerX = observerPosition.x;
            double observerY = observerPosition.y;
            double observerZ = observerPosition.z;
            if (!radial)
            {
                return new Vector3(
                    (float)(corner.x - observerX),
                    (float)(corner.y - observerY),
                    (float)(corner.z - observerZ));
            }

            Vector3 offsetFromCenter = new Vector3(
                (float)(corner.x - (double)warpCenter.x),
                (float)(corner.y - (double)warpCenter.y),
                (float)(corner.z - (double)warpCenter.z));
            if (!Omni.Logical.Vector3.TryFromFloat3(
                    new float3(offsetFromCenter.x, offsetFromCenter.y, offsetFromCenter.z),
                    out Omni.Logical.Vector3 logicalOffset) ||
                !curve.TryMap(logicalOffset, out float3 mapped))
            {
                return new Vector3(
                    (float)(corner.x - observerX),
                    (float)(corner.y - observerY),
                    (float)(corner.z - observerZ));
            }

            // 写像後の点 = 写像中心 + mapped。観察位置からの差は (中心 - 観察位置) + mapped で、どちらも倍精度です。
            return new Vector3(
                (float)((warpCenter.x - observerX) + mapped.x),
                (float)((warpCenter.y - observerY) + mapped.y),
                (float)((warpCenter.z - observerZ) + mapped.z));
        }

        /// <summary>カメラ座標の線分を、前方の深度が最小値以上の部分へ切り詰めます（<see cref="TryClipSegmentToFrontHemisphere"/>のカメラ座標版）。</summary>
        private static bool TryClipCameraSegmentToFront(
            Vector3 cameraA, Vector3 cameraB, out Vector3 clippedA, out Vector3 clippedB)
        {
            clippedA = cameraA;
            clippedB = cameraB;
            const float minimumDepth = 0.0001f;

            float depthA = -cameraA.z;
            float depthB = -cameraB.z;
            if (!float.IsFinite(depthA) || !float.IsFinite(depthB) ||
                (depthA <= minimumDepth && depthB <= minimumDepth))
            {
                return false;
            }

            if (depthA <= minimumDepth)
            {
                clippedA = Vector3.Lerp(cameraA, cameraB, (minimumDepth - depthA) / (depthB - depthA));
            }

            if (depthB <= minimumDepth)
            {
                clippedB = Vector3.Lerp(cameraB, cameraA, (minimumDepth - depthB) / (depthA - depthB));
            }

            return IsFinite(clippedA) && IsFinite(clippedB);
        }

        private static void RecordBoundaryEdgeOutcome(
            int index, int outcome, float maxAbsNdc = 0.0f, float minDepth = 0.0f)
        {
            if (index < 0 || index >= s_BoundaryEdgeOutcomes.Length)
            {
                return;
            }

            s_BoundaryEdgeOutcomes[index] = outcome;
            s_BoundaryEdgeMaxAbsNdc[index] = maxAbsNdc;
            s_BoundaryEdgeMinDepth[index] = minDepth;
            s_BoundaryEdgeRecordedCount = Mathf.Max(s_BoundaryEdgeRecordedCount, index + 1);
        }

        /// <summary>GUI座標をNDCへ戻したとき、x/yの絶対値の大きい方を返します（画面外の端点の大きさの指標）。</summary>
        private static float ResolveMaxAbsNdc(Vector2 gui, Rect guiRect)
        {
            if (!(guiRect.width > 0.0f) || !(guiRect.height > 0.0f))
            {
                return float.NaN;
            }

            float x = Mathf.Abs((gui.x / guiRect.width) * 2.0f - 1.0f);
            float y = Mathf.Abs(1.0f - (gui.y / guiRect.height) * 2.0f);
            return Mathf.Max(x, y);
        }

        /// <summary>直近のRepaintで辺ごとに何が起きたかを、捨てた理由つきで報告します。</summary>
        internal static string DescribeBoundaryEdgeDiagnostic()
        {
            if (s_BoundaryEdgeRecordedCount == 0)
            {
                return "boundaryEdges=none (no Repaint has drawn the edges yet)";
            }

            System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
            var text = new System.Text.StringBuilder(512);
            text.Append("boundaryEdges=").Append(s_BoundaryEdgeRecordedCount);
            for (int i = 0; i < s_BoundaryEdgeRecordedCount; i++)
            {
                text.Append(", e").Append(i).Append('[')
                    .Append(OutcomeName(s_BoundaryEdgeOutcomes[i]))
                    .Append(" maxNdc=").Append(s_BoundaryEdgeMaxAbsNdc[i].ToString("G4", inv))
                    .Append(" minDepth=").Append(s_BoundaryEdgeMinDepth[i].ToString("G4", inv))
                    .Append(']');
            }

            return text.ToString();
        }

        private static string OutcomeName(int outcome)
        {
            switch (outcome)
            {
                case EdgeOutcomeDrawn: return "drawn";
                case EdgeOutcomeFrontHemisphereRejected: return "frontRejected";
                case EdgeOutcomeDepthNotPositive: return "depthNonPositive";
                case EdgeOutcomeProjectionRejected: return "projectionRejected";
                case EdgeOutcomeGpuVertexRejected: return "gpuVertexRejected";
                case EdgeOutcomeNotGpuPath: return "cpuPath";
                default: return "unknown";
            }
        }

        /// <summary>
        /// ワールド・ビュー行列と投影行列からGUI座標を求めます。
        /// 同次座標wだけを確認し、Near/Far Clip Planeのz範囲は確認しません。
        /// </summary>
        internal static bool TryProjectPointIgnoringClipPlanes(
            Matrix4x4 worldToCamera,
            Matrix4x4 projection,
            Rect guiRect,
            Vector3 world,
            out Vector2 gui)
        {
            return TryProjectCameraSpacePointIgnoringClipPlanes(
                projection,
                guiRect,
                worldToCamera.MultiplyPoint3x4(world),
                out gui);
        }

        /// <summary>
        /// カメラ空間上の点をGUI座標へ投影します。
        /// Near/Far Clip Planeの範囲ではなく、同次座標wだけを検査します。
        /// </summary>
        private static bool TryProjectCameraSpacePointIgnoringClipPlanes(
            Matrix4x4 projection,
            Rect guiRect,
            Vector3 cameraPoint,
            out Vector2 gui)
        {
            gui = Vector2.zero;
            Vector4 clip = projection * new Vector4(cameraPoint.x, cameraPoint.y, cameraPoint.z, 1.0f);
            if (!IsFinite(clip) || clip.w <= 0.0001f ||
                guiRect.width <= 0.0f || guiRect.height <= 0.0f)
            {
                return false;
            }

            float inverseW = 1.0f / clip.w;
            float normalizedX = clip.x * inverseW;
            float normalizedY = clip.y * inverseW;
            gui = new Vector2(
                guiRect.xMin + (normalizedX + 1.0f) * 0.5f * guiRect.width,
                guiRect.yMin + (1.0f - (normalizedY + 1.0f) * 0.5f) * guiRect.height);
            return IsFinite(gui);
        }

        /// <summary>
        /// 有限端点の位置に依存せず、ワールド直線を消失点まで含めて画面矩形へ投影します。
        /// 遠方を有限距離で打ち切らないため、線は無限遠まで連続して描かれます。
        /// 線がカメラを通る場合は投影が点へ退化するため、画面上の線分としては描画しません。
        /// </summary>
        internal static bool TryProjectInfiniteLineIgnoringClipPlanes(
            Matrix4x4 worldToCamera,
            Matrix4x4 projection,
            Rect guiRect,
            Vector3 worldA,
            Vector3 worldB,
            out Vector2 guiA,
            out Vector2 guiB,
            out float depthA,
            out float depthB)
        {
            guiA = Vector2.zero;
            guiB = Vector2.zero;
            depthA = 0.0f;
            depthB = 0.0f;

            Vector3 cameraA = worldToCamera.MultiplyPoint3x4(worldA);
            Vector3 cameraB = worldToCamera.MultiplyPoint3x4(worldB);
            Vector3 direction = cameraB - cameraA;
            if (!IsFinite(cameraA) || !IsFinite(cameraB) || direction.sqrMagnitude <= Mathf.Epsilon)
            {
                return false;
            }

            return TryProjectInfiniteCameraLineToRect(
                projection,
                guiRect,
                cameraA,
                direction,
                out guiA,
                out guiB,
                out depthA,
                out depthB);
        }

        /// <summary>
        /// カメラ背面を横切る線分を、正のビュー深度側へ切り詰めます。
        /// </summary>
        internal static bool TryClipSegmentToFrontHemisphere(
            Matrix4x4 worldToCamera,
            Vector3 worldA,
            Vector3 worldB,
            out Vector3 clippedA,
            out Vector3 clippedB)
        {
            clippedA = worldA;
            clippedB = worldB;
            const float minimumDepth = 0.0001f;

            float depthA = -worldToCamera.MultiplyPoint3x4(worldA).z;
            float depthB = -worldToCamera.MultiplyPoint3x4(worldB).z;
            if (!float.IsFinite(depthA) || !float.IsFinite(depthB) ||
                (depthA <= minimumDepth && depthB <= minimumDepth))
            {
                return false;
            }

            if (depthA <= minimumDepth)
            {
                float t = (minimumDepth - depthA) / (depthB - depthA);
                clippedA = Vector3.Lerp(worldA, worldB, t);
            }

            if (depthB <= minimumDepth)
            {
                float t = (minimumDepth - depthB) / (depthA - depthB);
                clippedB = Vector3.Lerp(worldB, worldA, t);
            }

            return IsFinite(clippedA) && IsFinite(clippedB);
        }

        /// <summary>
        /// 画面矩形に対して2D線分をクリップします。
        /// これはScene Viewウィンドウ外への描画を防ぐためだけに使い、3Dクリップ面は扱いません。
        /// </summary>
        internal static bool TryClipGuiSegmentToRect(
            Rect rect,
            ref Vector2 a,
            ref Vector2 b)
        {
            float dx = b.x - a.x;
            float dy = b.y - a.y;
            float t0 = 0.0f;
            float t1 = 1.0f;

            if (!ClipTest(-dx, a.x - rect.xMin, ref t0, ref t1) ||
                !ClipTest(dx, rect.xMax - a.x, ref t0, ref t1) ||
                !ClipTest(-dy, a.y - rect.yMin, ref t0, ref t1) ||
                !ClipTest(dy, rect.yMax - a.y, ref t0, ref t1))
            {
                return false;
            }

            Vector2 originalA = a;
            Vector2 originalB = b;
            a = Vector2.Lerp(originalA, originalB, t0);
            b = Vector2.Lerp(originalA, originalB, t1);
            return IsFinite(a) && IsFinite(b);
        }

        private static bool ClipTest(float p, float q, ref float t0, ref float t1)
        {
            if (Mathf.Abs(p) <= Mathf.Epsilon)
            {
                return q >= 0.0f;
            }

            float r = q / p;
            if (p < 0.0f)
            {
                if (r > t1)
                {
                    return false;
                }

                if (r > t0)
                {
                    t0 = r;
                }
            }
            else
            {
                if (r < t0)
                {
                    return false;
                }

                if (r < t1)
                {
                    t1 = r;
                }
            }

            return true;
        }

        /// <summary>
        /// 標準・対数の両方で同じ論理直線としてXYZ軸と主格子ラベルを描きます。
        /// <paramref name="cameraPosition"/>は圧縮中心Rではなく、Scene Viewの論理観察位置Sです。
        /// </summary>
        private static void DrawCoordinateAxes(
            SceneView sceneView, OmniViewState state, in Omni.Logical.Position3 cameraPosition)
        {
            if (!TryGetGridLimit(out Omni.Logical.Scalar limit, out Omni.Logical.Scalar negativeLimit) ||
                !TryGetGridBaseScale(state?.GridScaleExponent ?? 0, out Omni.Logical.Scalar baseScale))
            {
                return;
            }
            for (int axis = 0; axis < 3; axis++)
            {
                int coordinateAxis = axis == 0 ? 1 : 0;
                int fixedAxis = 3 - axis - coordinateAxis;
                Color color = GetAxisColor(axis);
                if (TryCreateCameraLocalLine(
                        cameraPosition,
                        axis,
                        coordinateAxis,
                        Omni.Logical.Scalar.Zero,
                        fixedAxis,
                        out Omni.Logical.Position3 lineStart,
                        out Omni.Logical.Position3 lineEnd))
                {
                    DrawProjectedInfiniteLine(
                        sceneView, cameraPosition, lineStart, lineEnd, color, AxisLineWidth, true);
                }

                DrawAxisEndpoint(
                    sceneView, cameraPosition, CreateAxisPoint(axis, negativeLimit), color);
                DrawAxisEndpoint(
                    sceneView, cameraPosition, CreateAxisPoint(axis, limit), color);
            }
            Omni.Logical.Scalar labelStep = baseScale;
            for (int i = 0; i < 3 && TryMultiplyByTen(labelStep, out Omni.Logical.Scalar next); i++) labelStep = next;
            DrawFixedAxisLabels(sceneView, cameraPosition, negativeLimit, limit, labelStep);
        }

        private static void DrawFixedAxisLabels(
            SceneView sceneView,
            in Omni.Logical.Position3 cameraPosition,
            in Omni.Logical.Scalar negativeLimit,
            in Omni.Logical.Scalar limit,
            in Omni.Logical.Scalar step)
        {
            const int halfCount = (MaximumGridLinesPerAxis - 1) / 2;
            Rect guiRect = new Rect(
                0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight);
            for (int axis = 0; axis < 3; axis++)
            {
                if (!TryGetCameraCoordinate(cameraPosition, axis, out Omni.Logical.Scalar cameraCoordinate) ||
                    !TryGetGridIndex(cameraCoordinate, step, out Omni.Logical.Scalar centerIndex))
                {
                    continue;
                }

                for (int offset = -halfCount; offset <= halfCount; offset++)
                {
                    if (!TryGetGridLineIndex(
                            centerIndex, offset, Omni.Logical.Scalar.One, out Omni.Logical.Scalar index) ||
                        !TryCreateGridCoordinate(index, step, out Omni.Logical.Scalar value) ||
                        value < negativeLimit || value > limit)
                    {
                        continue;
                    }

                    Omni.Logical.Position3 point = CreateAxisPoint(axis, value);
                    if (TryProjectPoint(
                            sceneView, cameraPosition, point, out Vector2 gui, out float depth))
                    {
                        DrawGuiLabel(
                            guiRect, gui, depth, FormatAxisLabel(value), GetAxisColor(axis));
                    }
                }
            }
        }
        private static void DrawAxisEndpoint(SceneView sceneView, in Omni.Logical.Position3 cameraPosition, in Omni.Logical.Position3 logical, Color color)
        {
            if (TryProjectPoint(sceneView, cameraPosition, logical, out Vector2 gui, out float depth)) DrawHollowCircle(gui, depth, color);
        }

        /// <summary>グリッド線の既定色を、線が平行な軸ごとに返します。アルファ(不透明度)は1.0です。</summary>
        /// <remarks>
        /// R(255,127,127)/G(95,191,95)/B(127,127,255)という彩度を落とした配色は、
        /// アルファ1.0（主線が完全不透明）でも主張しすぎないための組み合わせです。
        /// <see cref="OmniViewState"/>側の既定値もここを唯一の正本として参照します。
        /// </remarks>
        internal static Color GetDefaultGridAxisColor(int axis) => axis switch
        {
            0 => new Color(255.0f / 255.0f, 127.0f / 255.0f, 127.0f / 255.0f, 1.0f),
            1 => new Color(95.0f / 255.0f, 191.0f / 255.0f, 95.0f / 255.0f, 1.0f),
            _ => new Color(127.0f / 255.0f, 127.0f / 255.0f, 255.0f / 255.0f, 1.0f),
        };

        /// <summary>
        /// 状態から、指定方向のグリッド描画色を返します。不透明度は専用のSliderではなく
        /// Colorのアルファ成分そのものです（<see cref="OmniViewState.GridXAxisColor"/>のdoc参照）。
        /// </summary>
        internal static Color GetGridAxisColor(OmniViewState state, int axis)
        {
            return state == null
                ? GetDefaultGridAxisColor(axis)
                : axis switch
                {
                    0 => state.GridXAxisColor,
                    1 => state.GridYAxisColor,
                    _ => state.GridZAxisColor,
                };
        }

        /// <summary>
        /// 標準表示用の論理カメラ位置をScene Viewの物理Transformから作ります。
        /// Radial表示の観察位置にはこの物理値ではなく、SceneViewViewportControllerが保持する論理eyeを使います。
        /// </summary>
        internal static bool TryResolveGridCameraPosition(
            SceneView sceneView, out Omni.Logical.Position3 cameraPosition)
        {
            cameraPosition = Omni.Logical.Position3.Zero;
            return sceneView != null && sceneView.camera != null &&
                TryCreateGridCameraPosition(sceneView.camera.transform.position, out cameraPosition);
        }


        /// <summary>
        /// グリッドとXYZ軸を投影する観察位置を返します。Radialの圧縮中心Rと、最終的に
        /// 画像を見るScene View Sの位置は別の役割です。観察モードでもRをここへ流用せず、
        /// Sの論理eyeを使います。
        /// </summary>
        internal static bool TryResolveGridObservationPosition(
            SceneView sceneView,
            bool radial,
            out Omni.Logical.Position3 cameraPosition)
        {
            cameraPosition = Omni.Logical.Position3.Zero;
            return radial
                ? Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out cameraPosition)
                : TryResolveGridCameraPosition(sceneView, out cameraPosition);
        }

        /// <summary>
        /// Unity座標を、グリッド・軸・選択輪郭が共通で使う論理位置へ変換します。
        /// </summary>

        internal static bool TryCreateGridCameraPosition(
            Vector3 unityPosition, out Omni.Logical.Position3 cameraPosition)
        {
            return Omni.Logical.Position3.TryFromFloat3(
                new float3(unityPosition.x, unityPosition.y, unityPosition.z),
                out cameraPosition);

        }
        internal static bool TryResolveRadialCameraPosition(
            SceneView sceneView,
            OmniViewState state,
            in Omni.Logical.SceneViewRenderContext context,
            out Omni.Logical.Position3 cameraPosition)
        {
            return Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                state,sceneView,in context,out cameraPosition);
        }

        /// <summary>論理固定小数点を、カメラ相対のfloat描画境界で投影します。</summary>
        private static bool TryProjectPoint(
            SceneView sceneView,
            in Omni.Logical.Position3 cameraPosition,
            in Omni.Logical.Position3 logical,
            out Vector2 gui,
            out float depth)
        {
            gui = Vector2.zero;
            depth = 0.0f;
            if (sceneView == null || sceneView.camera == null ||
                !TryGetRenderableCameraDelta(logical, cameraPosition, out float3 delta, out bool saturated) ||
                !TryTransformCameraRelativePoint(
                    sceneView.camera.worldToCameraMatrix, delta, out Vector3 cameraPoint) ||
                !TryProjectCameraSpacePoint(
                    GetBoundaryProjection(sceneView.camera),
                    new Rect(0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight),
                    cameraPoint,
                    out gui))
            {
                return false;
            }

            float logicalDepth = -cameraPoint.z;
            if (!float.IsFinite(logicalDepth) || logicalDepth <= 0.0001f)
            {
                return false;
            }

            depth = saturated ? float.MaxValue : ToBoundedDepth(logicalDepth);
            return true;
        }

        /// <summary>有限長の論理線分をGUIへ描きます。</summary>
        private static void DrawProjectedBoundedLine(
            SceneView sceneView,
            in Omni.Logical.Position3 cameraPosition,
            in Omni.Logical.Position3 start,
            in Omni.Logical.Position3 end,
            Color color,
            float width,
            bool applyOcclusion)
        {
            if (!TryProjectBoundedLine(
                    sceneView, cameraPosition, start, end,
                    out Vector2 guiA, out Vector2 guiB, out float depthA, out float depthB))
            {
                return;
            }

            DrawGuiSegment(
                new Rect(0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight),
                guiA, guiB, depthA, depthB, color, width, applyOcclusion);
        }

        private static bool TryProjectBoundedLine(
            SceneView sceneView,
            in Omni.Logical.Position3 cameraPosition,
            in Omni.Logical.Position3 start,
            in Omni.Logical.Position3 end,
            out Vector2 guiA,
            out Vector2 guiB,
            out float depthA,
            out float depthB)
        {
            guiA = Vector2.zero;
            guiB = Vector2.zero;
            depthA = 0.0f;
            depthB = 0.0f;
            if (sceneView == null || sceneView.camera == null ||
                !TryGetRenderableCameraDelta(start, cameraPosition, out float3 startDelta, out bool startSaturated) ||
                !TryGetRenderableCameraDelta(end, cameraPosition, out float3 endDelta, out bool endSaturated) ||
                !TryTransformCameraRelativePoint(
                    sceneView.camera.worldToCameraMatrix, startDelta, out Vector3 cameraStart) ||
                !TryTransformCameraRelativePoint(
                    sceneView.camera.worldToCameraMatrix, endDelta, out Vector3 cameraEnd) ||
                !TryClipCameraSegmentToFrontHemisphere(
                    cameraStart, cameraEnd, out cameraStart, out cameraEnd))
            {
                return false;
            }

            Rect guiRect = new Rect(0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight);
            Matrix4x4 projection = GetBoundaryProjection(sceneView.camera);
            if (!TryGetCameraSpaceGuiPoint(projection, guiRect, cameraStart, out guiA) ||
                !TryGetCameraSpaceGuiPoint(projection, guiRect, cameraEnd, out guiB))
            {
                return false;
            }

            depthA = startSaturated ? float.MaxValue : ToBoundedDepth(-cameraStart.z);
            depthB = endSaturated ? float.MaxValue : ToBoundedDepth(-cameraEnd.z);
            return IsFinite(guiA) && IsFinite(guiB) && (guiA - guiB).sqrMagnitude > 0.000001f;
        }

        private static float ToBoundedDepth(float depth)
        {
            if (!float.IsFinite(depth) || depth <= 0.0f || depth >= float.MaxValue)
            {
                return float.MaxValue;
            }

            return depth;
        }

        /// <summary>カメラ空間の有限線分を、正のビュー深度側へクリップします。</summary>
        internal static bool TryClipCameraSegmentToFrontHemisphere(
            Vector3 cameraA,
            Vector3 cameraB,
            out Vector3 clippedA,
            out Vector3 clippedB)
        {
            clippedA = cameraA;
            clippedB = cameraB;
            const float minimumDepth = 0.0001f;

            float depthA = -cameraA.z;
            float depthB = -cameraB.z;
            if (!float.IsFinite(depthA) || !float.IsFinite(depthB) ||
                (depthA <= minimumDepth && depthB <= minimumDepth))
            {
                return false;
            }

            if (depthA <= minimumDepth)
            {
                float t = (minimumDepth - depthA) / (depthB - depthA);
                clippedA = Vector3.Lerp(cameraA, cameraB, t);
            }

            if (depthB <= minimumDepth)
            {
                float t = (minimumDepth - depthB) / (depthA - depthB);
                clippedB = Vector3.Lerp(cameraB, cameraA, t);
            }

            return IsFinite(clippedA) && IsFinite(clippedB);
        }

        private static void DrawProjectedInfiniteLine(
            SceneView sceneView,
            in Omni.Logical.Position3 cameraPosition,
            in Omni.Logical.Position3 start,
            in Omni.Logical.Position3 end,
            Color color,
            float width,
            bool applyOcclusion)
        {
            if (!TryProjectInfiniteLine(
                    sceneView, cameraPosition, start, end,
                    out Vector2 guiA, out Vector2 guiB, out float depthA, out float depthB))
            {
                return;
            }

            DrawGuiSegment(
                new Rect(0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight),
                guiA, guiB, depthA, depthB, color, width, applyOcclusion);
        }

        private static bool TryProjectInfiniteLine(
            SceneView sceneView,
            in Omni.Logical.Position3 cameraPosition,
            in Omni.Logical.Position3 start,
            in Omni.Logical.Position3 end,
            out Vector2 guiA,
            out Vector2 guiB,
            out float depthA,
            out float depthB)
        {
            guiA = Vector2.zero;
            guiB = Vector2.zero;
            depthA = 0.0f;
            depthB = 0.0f;
            if (sceneView == null || sceneView.camera == null ||
                !TryGetRenderableCameraDelta(start, cameraPosition, out float3 startDelta, out _) ||
                !TryGetRenderableCameraDelta(end, cameraPosition, out float3 endDelta, out _) ||
                !TryTransformCameraRelativePoint(
                    sceneView.camera.worldToCameraMatrix, startDelta, out Vector3 cameraStart) ||
                !TryTransformCameraRelativePoint(
                    sceneView.camera.worldToCameraMatrix, endDelta, out Vector3 cameraEnd))
            {
                return false;
            }

            return TryProjectInfiniteCameraLine(
                GetBoundaryProjection(sceneView.camera),
                new Rect(0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight),
                cameraStart,
                cameraEnd,
                out guiA,
                out guiB,
                out depthA,
                out depthB);
        }

        /// <summary>論理位置差を、投影用のカメラ相対floatへ一方向に変換します。</summary>
        private static bool TryGetRenderableCameraDelta(
            in Omni.Logical.Position3 logical,
            in Omni.Logical.Position3 cameraPosition,
            out float3 delta,
            out bool saturated)
        {
            saturated = false;
            if (Omni.Logical.Position3.TryDifference(logical, cameraPosition, out Omni.Logical.Vector3 difference))
            {
                return TryConvertVectorForGui(difference, out delta, out saturated);
            }

            // 差分自体がLogical幅を超える場合も、絶対floatへ戻さずraw差分から方向だけを作ります。
            BigInteger x = RawToBigInteger(logical.Value.X.Raw) - RawToBigInteger(cameraPosition.Value.X.Raw);
            BigInteger y = RawToBigInteger(logical.Value.Y.Raw) - RawToBigInteger(cameraPosition.Value.Y.Raw);
            BigInteger z = RawToBigInteger(logical.Value.Z.Raw) - RawToBigInteger(cameraPosition.Value.Z.Raw);
            saturated = true;
            return TryCreateSaturatedGuiDirection(x, y, z, out delta);
        }

        private static bool TryConvertVectorForGui(
            in Omni.Logical.Vector3 logical,
            out float3 result,
            out bool saturated)
        {
            saturated = false;
            if (logical.TryToFloat3(out result) &&
                float.IsFinite(result.x) && float.IsFinite(result.y) && float.IsFinite(result.z))
            {
                return true;
            }

            saturated = true;
            return TryCreateSaturatedGuiDirection(
                RawToBigInteger(logical.X.Raw),
                RawToBigInteger(logical.Y.Raw),
                RawToBigInteger(logical.Z.Raw),
                out result);
        }

        /// <summary>表現不能な巨大差分は、GUI投影に必要な方向だけをfloat範囲へ正規化します。</summary>
        private static bool TryCreateSaturatedGuiDirection(
            BigInteger x,
            BigInteger y,
            BigInteger z,
            out float3 result)
        {
            result = float3.zero;
            int maximumBits = Mathf.Max(
                GetMagnitudeBitLength(x),
                Mathf.Max(GetMagnitudeBitLength(y), GetMagnitudeBitLength(z)));
            if (maximumBits == 0)
            {
                return true;
            }

            int shift = Mathf.Max(0, maximumBits - 20);
            float scaledX = (float)(x >> shift);
            float scaledY = (float)(y >> shift);
            float scaledZ = (float)(z >> shift);
            float length = Mathf.Sqrt(
                (scaledX * scaledX) + (scaledY * scaledY) + (scaledZ * scaledZ));
            if (!float.IsFinite(length) || length <= Mathf.Epsilon)
            {
                return false;
            }

            float scale = Mathf.Max(FloatLimit, 1.0f) / length;
            result = new float3(scaledX * scale, scaledY * scale, scaledZ * scale);
            return float.IsFinite(result.x) && float.IsFinite(result.y) && float.IsFinite(result.z);
        }

        private static int GetMagnitudeBitLength(BigInteger value)
        {
            BigInteger magnitude = value.Sign < 0 ? BigInteger.Negate(value) : value;
            if (magnitude.IsZero)
            {
                return 0;
            }

            byte[] bytes = magnitude.ToByteArray();
            int index = bytes.Length - 1;
            while (index > 0 && bytes[index] == 0)
            {
                index--;
            }

            byte mostSignificant = bytes[index];
            int bits = index * 8;
            while (mostSignificant != 0)
            {
                bits++;
                mostSignificant >>= 1;
            }

            return bits;
        }

        private static bool TryTransformCameraRelativePoint(
            Matrix4x4 worldToCamera,
            in float3 delta,
            out Vector3 cameraPoint)
        {
            cameraPoint = new Vector3(
                (worldToCamera.m00 * delta.x) + (worldToCamera.m01 * delta.y) + (worldToCamera.m02 * delta.z),
                (worldToCamera.m10 * delta.x) + (worldToCamera.m11 * delta.y) + (worldToCamera.m12 * delta.z),
                (worldToCamera.m20 * delta.x) + (worldToCamera.m21 * delta.y) + (worldToCamera.m22 * delta.z));
            return IsFinite(cameraPoint);
        }

        private static bool TryProjectInfiniteCameraLine(
            Matrix4x4 projection,
            Rect guiRect,
            Vector3 cameraA,
            Vector3 cameraB,
            out Vector2 guiA,
            out Vector2 guiB,
            out float depthA,
            out float depthB)
        {
            return TryProjectInfiniteCameraLineToRect(
                projection, guiRect, cameraA, cameraB - cameraA,
                out guiA, out guiB, out depthA, out depthB);
        }

        /// <summary>カメラ空間の無限直線を、GUI矩形へクリップします。</summary>
        private static bool TryProjectInfiniteCameraLineToRect(
            Matrix4x4 projection,
            Rect guiRect,
            Vector3 cameraA,
            Vector3 direction,
            out Vector2 guiA,
            out Vector2 guiB,
            out float depthA,
            out float depthB)
        {
            guiA = Vector2.zero;
            guiB = Vector2.zero;
            depthA = 0.0f;
            depthB = 0.0f;
            if (!IsFinite(cameraA) || !IsFinite(direction) ||
                direction.sqrMagnitude <= Mathf.Epsilon ||
                guiRect.width <= 0.0f || guiRect.height <= 0.0f)
            {
                return false;
            }

            const float minimumDepth = 0.001f;
            float startDepth = -cameraA.z;
            float slope = -direction.z;
            if (Mathf.Abs(slope) <= 0.000001f)
            {
                return TryProjectDepthConstantCameraLine(
                    projection, guiRect, cameraA, direction, startDepth, minimumDepth,
                    out guiA, out guiB, out depthA, out depthB);
            }

            if (slope < 0.0f)
            {
                direction = -direction;
                slope = -slope;
            }

            if (!TryGetVanishingGuiPoint(projection, guiRect, direction, out Vector2 vanishing))
            {
                return false;
            }

            float sampleDepth = Mathf.Max(startDepth, minimumDepth);
            Vector3 sample = cameraA + (direction * ((sampleDepth - startDepth) / slope));
            if (!TryGetCameraSpaceGuiPoint(projection, guiRect, sample, out Vector2 sampleGui))
            {
                return false;
            }

            Vector2 offset = sampleGui - vanishing;
            float offsetLength = offset.magnitude;
            if (!float.IsFinite(offsetLength) || offsetLength <= 0.000001f)
            {
                return false;
            }

            Vector2 rayDirection = offset / offsetLength;
            if (!TryClipParameterizedLineToRect(
                    guiRect, vanishing, rayDirection, 0.0f, float.PositiveInfinity,
                    out float enter, out float exit))
            {
                return false;
            }

            float depthScale = sampleDepth * offsetLength;
            guiA = vanishing + (rayDirection * enter);
            guiB = vanishing + (rayDirection * exit);
            depthA = ToRayDepth(depthScale, enter);
            depthB = ToRayDepth(depthScale, exit);
            return IsFinite(guiA) && IsFinite(guiB) && (guiA - guiB).sqrMagnitude > 0.000001f;
        }

        /// <summary>像平面と平行な直線を、一定深度のGUI線分としてクリップします。</summary>
        private static bool TryProjectDepthConstantCameraLine(
            Matrix4x4 projection,
            Rect guiRect,
            Vector3 cameraA,
            Vector3 direction,
            float startDepth,
            float minimumDepth,
            out Vector2 guiA,
            out Vector2 guiB,
            out float depthA,
            out float depthB)
        {
            guiA = Vector2.zero;
            guiB = Vector2.zero;
            depthA = 0.0f;
            depthB = 0.0f;
            if (startDepth <= minimumDepth ||
                !TryGetCameraSpaceGuiPoint(projection, guiRect, cameraA, out Vector2 first) ||
                !TryGetCameraSpaceGuiPoint(projection, guiRect, cameraA + direction, out Vector2 second))
            {
                return false;
            }

            Vector2 offset = second - first;
            float offsetLength = offset.magnitude;
            if (!float.IsFinite(offsetLength) || offsetLength <= 0.000001f)
            {
                return false;
            }

            Vector2 lineDirection = offset / offsetLength;
            if (!TryClipParameterizedLineToRect(
                    guiRect, first, lineDirection, float.NegativeInfinity, float.PositiveInfinity,
                    out float enter, out float exit))
            {
                return false;
            }

            guiA = first + (lineDirection * enter);
            guiB = first + (lineDirection * exit);
            depthA = ToBoundedDepth(startDepth);
            depthB = depthA;
            return IsFinite(guiA) && IsFinite(guiB) && (guiA - guiB).sqrMagnitude > 0.000001f;
        }

        /// <summary>方向ベクトルを無限遠点としてGUIへ投影します。</summary>
        private static bool TryGetVanishingGuiPoint(
            Matrix4x4 projection,
            Rect guiRect,
            Vector3 direction,
            out Vector2 gui)
        {
            float x = (projection.m00 * direction.x) + (projection.m01 * direction.y) + (projection.m02 * direction.z);
            float y = (projection.m10 * direction.x) + (projection.m11 * direction.y) + (projection.m12 * direction.z);
            float w = (projection.m30 * direction.x) + (projection.m31 * direction.y) + (projection.m32 * direction.z);
            return TryGetClipGuiPoint(guiRect, x, y, w, out gui);
        }

        /// <summary>平面の消失線をクリップ空間の係数として返します。</summary>
        internal static bool TryGetPlaneVanishingClipLine(
            Matrix4x4 projection,
            Vector3 cameraNormal,
            out Vector3 clipLine)
        {
            clipLine = Vector3.zero;
            if (!IsFinite(cameraNormal) || cameraNormal.sqrMagnitude <= 0.000000000001f)
            {
                return false;
            }

            Vector3 rowX = new Vector3(projection.m00, projection.m01, projection.m02);
            Vector3 rowY = new Vector3(projection.m10, projection.m11, projection.m12);
            Vector3 rowW = new Vector3(projection.m30, projection.m31, projection.m32);
            Vector3 candidate = new Vector3(
                Vector3.Dot(cameraNormal, Vector3.Cross(rowY, rowW)),
                Vector3.Dot(cameraNormal, Vector3.Cross(rowW, rowX)),
                Vector3.Dot(cameraNormal, Vector3.Cross(rowX, rowY)));
            if (!IsFinite(candidate))
            {
                return false;
            }

            float scale = Mathf.Max(
                Mathf.Abs(candidate.x),
                Mathf.Max(Mathf.Abs(candidate.y), Mathf.Abs(candidate.z)));
            if (scale <= Mathf.Epsilon)
            {
                return false;
            }

            clipLine = candidate / scale;
            return true;
        }

        /// <summary>クリップ空間の直線を画面矩形へクリップします。</summary>
        internal static bool TryClipClipSpaceLineToRect(
            Rect guiRect,
            Vector3 clipLine,
            out Vector2 guiA,
            out Vector2 guiB)
        {
            guiA = Vector2.zero;
            guiB = Vector2.zero;
            if (!IsFinite(clipLine) || guiRect.width <= 0.0f || guiRect.height <= 0.0f ||
                Mathf.Max(Mathf.Abs(clipLine.x), Mathf.Abs(clipLine.y)) <= 0.000001f)
            {
                return false;
            }

            float a = 2.0f * clipLine.x / guiRect.width;
            float b = -2.0f * clipLine.y / guiRect.height;
            float c = clipLine.y + clipLine.z - clipLine.x - (a * guiRect.xMin) - (b * guiRect.yMin);
            float lengthSquared = (a * a) + (b * b);
            if (!float.IsFinite(lengthSquared) || lengthSquared <= 0.0f || !float.IsFinite(c))
            {
                return false;
            }

            Vector2 center = guiRect.center;
            float signedDistance = ((a * center.x) + (b * center.y) + c) / lengthSquared;
            Vector2 origin = new Vector2(
                center.x - (a * signedDistance),
                center.y - (b * signedDistance));
            float length = Mathf.Sqrt(lengthSquared);
            Vector2 direction = new Vector2(b / length, -a / length);
            if (!TryClipParameterizedLineToRect(
                    guiRect, origin, direction, float.NegativeInfinity, float.PositiveInfinity,
                    out float enter, out float exit))
            {
                return false;
            }

            guiA = origin + (direction * enter);
            guiB = origin + (direction * exit);
            return IsFinite(guiA) && IsFinite(guiB) && (guiA - guiB).sqrMagnitude > 0.000001f;
        }

        private static bool TryGetCameraSpaceGuiPoint(
            Matrix4x4 projection,
            Rect guiRect,
            Vector3 cameraPoint,
            out Vector2 gui)
        {
            Vector4 clip = projection * new Vector4(cameraPoint.x, cameraPoint.y, cameraPoint.z, 1.0f);
            return TryGetClipGuiPoint(guiRect, clip.x, clip.y, clip.w, out gui);
        }

        private static bool TryGetClipGuiPoint(
            Rect guiRect,
            float x,
            float y,
            float w,
            out Vector2 gui)
        {
            gui = Vector2.zero;
            if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(w) || w <= 0.000001f ||
                guiRect.width <= 0.0f || guiRect.height <= 0.0f)
            {
                return false;
            }

            gui = new Vector2(
                guiRect.xMin + (((x / w) + 1.0f) * 0.5f * guiRect.width),
                guiRect.yMin + ((1.0f - (((y / w) + 1.0f) * 0.5f)) * guiRect.height));
            return IsFinite(gui);
        }

        /// <summary>原点と方向で表したGUI直線を画面矩形へクリップします。</summary>
        internal static bool TryClipParameterizedLineToRect(
            Rect rect,
            Vector2 origin,
            Vector2 direction,
            float minimumParameter,
            float maximumParameter,
            out float enter,
            out float exit)
        {
            enter = minimumParameter;
            exit = maximumParameter;
            if (!TryClipParameterAgainstSlab(-direction.x, origin.x - rect.xMin, ref enter, ref exit) ||
                !TryClipParameterAgainstSlab(direction.x, rect.xMax - origin.x, ref enter, ref exit) ||
                !TryClipParameterAgainstSlab(-direction.y, origin.y - rect.yMin, ref enter, ref exit) ||
                !TryClipParameterAgainstSlab(direction.y, rect.yMax - origin.y, ref enter, ref exit))
            {
                return false;
            }

            return float.IsFinite(enter) && float.IsFinite(exit) && exit > enter;
        }

        private static bool TryClipParameterAgainstSlab(
            float p,
            float q,
            ref float enter,
            ref float exit)
        {
            if (Mathf.Abs(p) <= 0.000001f)
            {
                return q >= 0.0f;
            }

            float r = q / p;
            if (p < 0.0f)
            {
                if (r > exit)
                {
                    return false;
                }

                if (r > enter)
                {
                    enter = r;
                }
            }
            else
            {
                if (r < enter)
                {
                    return false;
                }

                if (r < exit)
                {
                    exit = r;
                }
            }

            return true;
        }

        /// <summary>消失点からのGUI距離に反比例するビュー深度を返します。</summary>
        private static float ToRayDepth(float depthScale, float rayParameter)
        {
            if (rayParameter <= 0.0f)
            {
                return float.MaxValue;
            }

            float depth = depthScale / rayParameter;
            return !float.IsFinite(depth) || depth >= float.MaxValue
                ? float.MaxValue
                : depth;
        }

        private static bool TryProjectCameraSpacePoint(
            Matrix4x4 projection,
            Rect guiRect,
            Vector3 cameraPoint,
            out Vector2 gui)
        {
            gui = Vector2.zero;
            if (!IsFinite(cameraPoint) || !TryGetCameraSpaceGuiPoint(projection, guiRect, cameraPoint, out gui))
            {
                return false;
            }

            return IsFinite(gui);
        }

        /// <summary>カメラ相対のfloat描画座標を、Clip Planeを参照せずGUIへ投影します。</summary>
        internal static bool TryProjectCameraRelativePoint(
            Camera camera,
            Rect guiRect,
            in float3 cameraRelative,
            out Vector2 gui,
            out float depth)
        {
            gui = Vector2.zero;
            depth = 0.0f;
            if (camera == null ||
                !float.IsFinite(cameraRelative.x) ||
                !float.IsFinite(cameraRelative.y) ||
                !float.IsFinite(cameraRelative.z) ||
                !TryTransformCameraRelativePoint(
                    camera.worldToCameraMatrix, cameraRelative, out Vector3 cameraPoint))
            {
                return false;
            }

            float viewDepth = -cameraPoint.z;
            if (!float.IsFinite(viewDepth) || viewDepth <= 0.0001f ||
                !TryProjectCameraSpacePoint(
                    GetBoundaryProjection(camera), guiRect, cameraPoint, out gui))
            {
                return false;
            }

            depth = ToBoundedDepth(viewDepth);
            return true;
        }
        /// <summary>
        /// GUI座標の線分を画面矩形へクリップして1本描きます。
        /// </summary>
        /// <remarks>
        /// GPU深度へ提出しない可視側GUI描画の1区間ぶんです。オクルージョン分割を
        /// 伴わない診断・資源縮退時の描画に使います。呼び出し側が
        /// <see cref="Handles.BeginGUI()"/> の内側にいることが前提です。
        /// </remarks>
        internal static void DrawGuiLineSegment(
            Rect guiRect, Vector2 a, Vector2 b, Color color, float width)
        {
            if (!TryClipGuiSegmentToRect(guiRect, ref a, ref b))
            {
                return;
            }

            Color previous = Handles.color;
            Handles.color = color;
            GuiLineBuffer[0] = a;
            GuiLineBuffer[1] = b;
            Handles.DrawAAPolyLine(width, GuiLineBuffer);
            Handles.color = previous;
        }

        /// <summary>
        /// 境界キューブの辺の色を返します。辺が伸びる軸（<paramref name="varyingAxis"/>）自身の
        /// 軸色をそのまま使います。X方向の辺（頂点のbit0=Xが0のX-隅と1のX+隅を結ぶ、すなわち
        /// X-面とX+面をつなぐ辺）はX軸色、Y方向の辺はY軸色、Z方向の辺はZ軸色になります。
        /// </summary>
        /// <remarks>
        /// 以前は辺が伸びる軸<b>以外</b>の2軸の面色を合成していました（X方向の辺なら
        /// Y軸色+Z軸色）。<see cref="GetDefaultGridAxisColor"/>の既定軸色はパステル調で
        /// 各チャンネルが最初から0.37〜1.0あるため、合成方法（加算・チャンネル最大値どちらでも）
        /// によらず辺の色が白っぽく飽和して見分けが付きにくくなっていました。辺が伸びる軸自身の
        /// 色をそのまま使えば、2色を合成する必要が無く、飽和も起きません。
        /// </remarks>
        internal static Color GetBoundaryEdgeColor(OmniViewState state, int varyingAxis)
        {
            return GetGridPlaneColor(state, varyingAxis);
        }

        /// <summary>
        /// GUI投影済み座標と線形ビュー深度をGPU深度比較用のNDCへ変換します。
        /// Radial投影の論理深度もカメラ投影のzだけへ変換し、near/far外は端点へ飽和させます。
        /// </summary>
        private static Matrix4x4 GetBoundaryProjection(Camera camera)
        {
            // DrawBoundaryGrid中だけ、そのRepaintのシーン描画で確定した投影を使います。
            // テスト用の独立した投影ヘルパー呼び出しでは、従来どおり引数Cameraを使います。
            return camera != null && s_GpuGridCamera == camera
                ? s_GpuGridCpuProjection
                : camera != null
                    ? camera.projectionMatrix
                    : Matrix4x4.identity;
        }

        private static bool TryCreateGpuClipVertex(
            Vector2 gui, float depth, Color color, out OmniGridClipVertex vertex)
        {
            vertex = default;
            Camera camera = s_GpuGridCamera;
            if (camera == null || s_GpuGridRect.width <= 0.0f || s_GpuGridRect.height <= 0.0f ||
                !IsFinite(gui) || !float.IsFinite(depth))
            {
                return false;
            }

            float x = (gui.x / s_GpuGridRect.width) * 2.0f - 1.0f;
            float y = 1.0f - (gui.y / s_GpuGridRect.height) * 2.0f;
            // GUI座標との往復は常に無反転のNDC-Yを作るため(TryProjectCameraSpacePoint
            // IgnoringClipPlanesとの相殺)、面(_BoundaryVP)と同じ規約へ揃えるには
            // ここで明示的に反転する必要があります。s_GpuGridFlipYはDrawBoundaryGridの
            // 先頭でShouldFlipImmediateModeProjectionから1回だけ評価済みです。
            if (s_GpuGridFlipY)
            {
                y = -y;
            }

            float viewDepth = depth;
            if (viewDepth >= float.MaxValue || viewDepth <= 0.0001f)
            {
                viewDepth = s_GpuGridFarClip;
            }

            if (!float.IsFinite(viewDepth) || viewDepth <= 0.0001f)
            {
                return false;
            }

            viewDepth = Mathf.Clamp(
                viewDepth,
                s_GpuGridNearClip,
                s_GpuGridFarClip);
            Matrix4x4 gpuProjection = s_GpuGridProjection;
            Vector4 projectedDepth = gpuProjection * new Vector4(0.0f, 0.0f, -viewDepth, 1.0f);
            if (!float.IsFinite(projectedDepth.w) || Mathf.Abs(projectedDepth.w) <= Mathf.Epsilon ||
                !float.IsFinite(projectedDepth.z))
            {
                return false;
            }

            float z = projectedDepth.z / projectedDepth.w;
            if (!float.IsFinite(z))
            {
                return false;
            }

            vertex = new OmniGridClipVertex(new Vector3(x, y, z), color);
            return true;
        }

        private static void DrawGuiSegment(
            Rect guiRect,
            Vector2 guiA,
            Vector2 guiB,
            float depthA,
            float depthB,
            Color color,
            float width,
            bool applyOcclusion)
        {
            if (s_UseGpuGrid)
            {
                if (TryCreateGpuClipVertex(guiA, depthA, color, out OmniGridClipVertex start) &&
                    TryCreateGpuClipVertex(guiB, depthB, color, out OmniGridClipVertex end))
                {
                    GpuGridLines.Add(new OmniGridDepthLine(start, end, width));
                }

                return;
            }

            // Shader資源が壊れた場合もCPUのRenderer矩形遮蔽へ戻さず、可視側へ倒します。
            DrawGuiLineSegment(guiRect, guiA, guiB, color, width);
        }

        /// <summary>Boundsの前後関係を示すときだけ、オーバーレイを固定の半透明度にします。</summary>
        internal static Color GetOverlayColor(Color color, bool occluded)
        {
            color.a *= occluded ? OccludedOverlayAlpha : 1.0f;
            return color;
        }

        internal static bool TryGetSegmentRectInterval(
            Rect rect, Vector2 a, Vector2 b, out float enter, out float exit)
        {
            enter = 0.0f;
            exit = 1.0f;
            float dx = b.x - a.x;
            float dy = b.y - a.y;
            return ClipTest(-dx, a.x - rect.xMin, ref enter, ref exit) &&
                ClipTest(dx, rect.xMax - a.x, ref enter, ref exit) &&
                ClipTest(-dy, a.y - rect.yMin, ref enter, ref exit) &&
                ClipTest(dy, rect.yMax - a.y, ref enter, ref exit);
        }

        /// <summary>オブジェクトBoundsが線分より手前ならtrueです。</summary>
        internal static bool IsOccluderInFront(float occluderDepth, float segmentDepth) =>
            float.IsFinite(occluderDepth) && float.IsFinite(segmentDepth) && occluderDepth < segmentDepth;

        private static void ResolveGpuGridFont()
        {
            GUIStyle style = EditorStyles.miniLabel;
            Font font = style != null ? style.font : null;
            int fontSize = style != null && style.fontSize > 0 ? style.fontSize : 12;
            // 組み込みGUIStyleのfontはnullで、実描画ではskinのフォントが使われます。ここで
            // GUI.skin.fontまで辿ればGPU glyph経路は動き出しますが、その経路は今まで一度も
            // 実行されておらず、字送りとアウトラインが破綻します（UB-016の調査記録参照）。
            // 完成するまでは解決しないままにし、ラベルはIMGUIで描きます。キャッシュ側は
            // IMGUIへ縮退したフレームを「完全」と記録しないので、欠落は生じません。
            if (font == null)
            {
                s_GpuGridFont = null;
                s_GpuGridFontTexture = null;
                s_GpuGridFontSize = fontSize;
                return;
            }

            // Font atlasが有効な間は毎RepaintのRequestCharactersInTextureを避けます。
            // Dynamic fontが再構築された場合だけtexture参照が変わるため、そのときに再取得します。
            if (font == s_GpuGridFont &&
                fontSize == s_GpuGridFontSize &&
                s_GpuGridFontTexture != null)
            {
                return;
            }

            s_GpuGridFont = font;
            s_GpuGridFontSize = fontSize;
            s_GpuGridFontTexture = null;
            font.RequestCharactersInTexture(
                "0123456789.-+eE", fontSize, FontStyle.Normal);
            Material fontMaterial = font.material;
            if (fontMaterial != null)
            {
                s_GpuGridFontTexture = fontMaterial.mainTexture;
            }
        }

        /// <summary>
        /// このRepaintの内容を固定グリッドキャッシュへ「完全」として記録してよいかを返します。
        /// </summary>
        /// <remarks>
        /// 軸ラベルがIMGUI（<c>GUI.Label</c>）へ縮退したフレームは、Primitiveとして残らない
        /// 描画を含みます。これを完全と記録すると、以後のキャッシュ再生でラベルだけが消えます
        /// （UB-016）。キャッシュが再生できる内容だけを完全と認めます。
        /// </remarks>
        internal static bool ShouldMarkGridCacheComplete(
            bool useGpuGrid, bool hasCache, bool labelFellBackToImgui)
        {
            return useGpuGrid && hasCache && !labelFellBackToImgui;
        }

        private static bool TryBuildGpuLabelGlyphs(
            Rect labelRect, string text, float depth, Color color)
        {
            Font font = s_GpuGridFont;
            Texture texture = s_GpuGridFontTexture;
            if (font == null || texture == null || string.IsNullOrEmpty(text) ||
                !float.IsFinite(depth) || labelRect.width <= 0.0f || labelRect.height <= 0.0f)
            {
                return false;
            }

            float cursor = labelRect.x;
            float glyphScale = labelRect.height / Mathf.Max(1.0f, s_GpuGridFontSize);
            bool added = false;
            for (int i = 0; i < text.Length; i++)
            {
                char character = text[i];
                if (!font.GetCharacterInfo(character, out CharacterInfo info, s_GpuGridFontSize, FontStyle.Normal))
                {
                    cursor += labelRect.height * 0.5f;
                    continue;
                }

                float width = Mathf.Max(0.0f, info.glyphWidth * glyphScale);
                float height = Mathf.Max(0.0f, info.glyphHeight * glyphScale);
                float advance = Mathf.Max(width, info.advance * glyphScale);
                if (width > 0.0f && height > 0.0f &&
                    TryCreateGpuClipVertex(
                        new Vector2(cursor, labelRect.y + labelRect.height), depth, color,
                        out OmniGridClipVertex bottomLeft) &&
                    TryCreateGpuClipVertex(
                        new Vector2(cursor, labelRect.y + labelRect.height - height), depth, color,
                        out OmniGridClipVertex topLeft) &&
                    TryCreateGpuClipVertex(
                        new Vector2(cursor + width, labelRect.y + labelRect.height - height), depth, color,
                        out OmniGridClipVertex topRight) &&
                    TryCreateGpuClipVertex(
                        new Vector2(cursor + width, labelRect.y + labelRect.height), depth, color,
                        out OmniGridClipVertex bottomRight))
                {
                    GpuGridQuads.Add(new OmniGridDepthQuad(
                        bottomLeft, topLeft, topRight, bottomRight,
                        info.uvBottomLeft, info.uvTopLeft, info.uvTopRight, info.uvBottomRight));
                    added = true;
                }

                cursor += advance;
                if (cursor > labelRect.xMax)
                {
                    break;
                }
            }

            return added;
        }
        private static bool TryBuildGpuLabelGlyphsWithOutline(
            Rect labelRect, string text, float depth, Color color)
        {
            int quadStart = GpuGridQuads.Count;
            Color outlineColor = Color.white;
            outlineColor.a = color.a;
            for (int i = 0; i < LabelOutlineOffsets.Length; i++)
            {
                Vector2 offset = LabelOutlineOffsets[i];
                Rect outlineRect = new Rect(
                    labelRect.x + offset.x, labelRect.y + offset.y,
                    labelRect.width, labelRect.height);
                if (!TryBuildGpuLabelGlyphs(outlineRect, text, depth, outlineColor))
                {
                    GpuGridQuads.RemoveRange(quadStart, GpuGridQuads.Count - quadStart);
                    return false;
                }
            }

            if (!TryBuildGpuLabelGlyphs(labelRect, text, depth, color))
            {
                GpuGridQuads.RemoveRange(quadStart, GpuGridQuads.Count - quadStart);
                return false;
            }

            return true;
        }

        private static void DrawGuiLabel(Rect guiRect, Vector2 position, float depth, string text, Color color)
        {
            s_MeterLabelStyle ??= new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleLeft,
            };
            if (!MeterLabelSizes.TryGetValue(text, out Vector2 size))
            {
                MeterLabelContent.text = text;
                size = s_MeterLabelStyle.CalcSize(MeterLabelContent);
                if (MeterLabelSizes.Count >= LabelCacheLimit)
                {
                    MeterLabelSizes.Clear();
                }

                MeterLabelSizes.Add(text, size);
            }

            Rect labelRect = new Rect(position.x + 4.0f, position.y - (size.y * 0.5f), size.x, size.y);
            if (!guiRect.Overlaps(labelRect))
            {
                return;
            }

            for (int i = 0; i < LabelRects.Count; i++)
            {
                if (LabelRects[i].Overlaps(labelRect))
                {
                    return;
                }
            }

            if (s_UseGpuGrid && TryBuildGpuLabelGlyphsWithOutline(labelRect, text, depth, color))
            {
                LabelRects.Add(labelRect);
                return;
            }

            // GPU glyph化に失敗したので、この行はIMGUIで描きます。キャッシュ再生では
            // 再実行されないため、このフレームを完全キャッシュとして記録させません。
            s_GridLabelFellBackToImgui = true;
            // 大きさをキャッシュから読んだ回は、内容がこの文字とは限らないので、ここで合わせる(同じ文字なら何もしない)。
            // GUI.Label(Rect, string, ...) は呼ぶたびに GUIContent を作って確保するので、使い回す内容を渡す。
            if (!string.Equals(MeterLabelContent.text, text, StringComparison.Ordinal))
            {
                MeterLabelContent.text = text;
            }

            Color previous = s_MeterLabelStyle.normal.textColor;
            // glyph生成に失敗した場合は欠落を作らず、GUIを可視側へ倒します。
            Color visibleColor = s_UseGpuGrid ? color : GetOverlayColor(color, IsOccluded(labelRect.center, depth));
            s_MeterLabelStyle.normal.textColor = new Color(
                1.0f, 1.0f, 1.0f, visibleColor.a);
            for (int i = 0; i < LabelOutlineOffsets.Length; i++)
            {
                GUI.Label(
                    new Rect(
                        labelRect.x + LabelOutlineOffsets[i].x,
                        labelRect.y + LabelOutlineOffsets[i].y,
                        labelRect.width,
                        labelRect.height),
                    MeterLabelContent,
                    s_MeterLabelStyle);
            }

            s_MeterLabelStyle.normal.textColor = visibleColor;
            GUI.Label(labelRect, MeterLabelContent, s_MeterLabelStyle);
            s_MeterLabelStyle.normal.textColor = previous;
            LabelRects.Add(labelRect);
        }

        private static bool IsOccluded(Vector2 point, float depth)
        {
            // CPUのRenderer矩形近似は削除済みです。GPU深度が利用できない場合も
            // false negativeを避けるため、ラベルは可視側へ倒します。
            return false;
        }

        private static void DrawHollowCircle(Vector2 center, float depth, Color color)
        {
            for (int i = 0; i <= AxisEndpointSegments; i++)
            {
                float angle = (Mathf.PI * 2.0f * i) / AxisEndpointSegments;
                CircleBuffer[i] = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * AxisEndpointRadiusPixels;
            }

            if (s_UseGpuGrid)
            {
                for (int i = 0; i < AxisEndpointSegments; i++)
                {
                    if (TryCreateGpuClipVertex(
                            CircleBuffer[i], depth, color, out OmniGridClipVertex start) &&
                        TryCreateGpuClipVertex(
                            CircleBuffer[i + 1], depth, color, out OmniGridClipVertex end))
                    {
                        GpuGridLines.Add(new OmniGridDepthLine(start, end, AxisLineWidth));
                    }
                }

                return;
            }

            Color previous = Handles.color;
            Handles.color = color;
            Handles.DrawAAPolyLine(AxisLineWidth, CircleBuffer);
            Handles.color = previous;
        }

        private static Omni.Logical.Position3 CreateAxisPoint(int axis, in Omni.Logical.Scalar value) => axis switch
        {
            0 => new Omni.Logical.Position3(new Omni.Logical.Vector3(value, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero)),
            1 => new Omni.Logical.Position3(new Omni.Logical.Vector3(Omni.Logical.Scalar.Zero, value, Omni.Logical.Scalar.Zero)),
            _ => new Omni.Logical.Position3(new Omni.Logical.Vector3(Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, value)),
        };

        private static Color GetAxisColor(int axis) => axis switch
        {
            0 => Color.red,
            1 => Color.green,
            _ => Color.blue,
        };

        private static string FormatAxisLabel(in Omni.Logical.Scalar value)
        {
            if (AxisLabelTexts.TryGetValue(value, out string text))
            {
                return text;
            }

            if (AxisLabelTexts.Count >= LabelCacheLimit)
            {
                AxisLabelTexts.Clear();
            }

            text = value.ToString();
            AxisLabelTexts.Add(value, text);
            return text;
        }
        /// <summary>
        /// 論理座標を、Logical差分からRadialのfloat描画座標へ一方向に写像します。
        /// </summary>
        internal static bool TryMapPoint(
            in Omni.Logical.Position3 logicalPoint,
            in Omni.Logical.Position3 cameraPosition,
            Vector3 physicalCameraPosition,
            in RadialSettings curve,
            out Vector3 mapped)
        {
            mapped = Vector3.zero;
            if (!Omni.Logical.Position3.TryDifference(
                    logicalPoint, cameraPosition, out Omni.Logical.Vector3 relative) ||
                !curve.TryMap(relative, out float3 radial))
            {
                return false;
            }

            mapped = physicalCameraPosition + new Vector3(radial.x, radial.y, radial.z);
            return IsFinite(mapped);
        }
        private static void PruneFixedGridCaches()
        {
            if (FixedGridCaches.Count == 0)
            {
                return;
            }

            DeadFixedGridCacheIds.Clear();
            foreach (KeyValuePair<EntityId, FixedGridCache> pair in FixedGridCaches)
            {
                bool alive = false;
                foreach (SceneView sceneView in SceneView.sceneViews)
                {
                    if (sceneView != null && sceneView.camera != null &&
                        sceneView.camera.GetEntityId() == pair.Key)
                    {
                        alive = true;
                        break;
                    }
                }

                if (!alive)
                {
                    DeadFixedGridCacheIds.Add(pair.Key);
                }
            }

            for (int i = 0; i < DeadFixedGridCacheIds.Count; i++)
            {
                if (FixedGridCaches.TryGetValue(DeadFixedGridCacheIds[i], out FixedGridCache cache))
                {
                    cache.Clear();
                }

                FixedGridCaches.Remove(DeadFixedGridCacheIds[i]);
            }

            DeadFixedGridCacheIds.Clear();
        }

        private static void ClearFixedGridCaches()
        {
            foreach (KeyValuePair<EntityId, FixedGridCache> pair in FixedGridCaches)
            {
                pair.Value.Clear();
            }

            FixedGridCaches.Clear();
        }

        /// <summary>
        /// 高コストなLogicalScalar格子生成の結果をScene View単位で保持します。
        /// カメラ行列・表示設定・論理カメラ位置が一致する間だけ再利用し、移動時は自動的に再構築します。
        /// </summary>
        private sealed class FixedGridCache
        {
            internal readonly List<OmniGridDepthLine> Lines = new();
            internal readonly List<OmniGridDepthQuad> Quads = new();
            internal readonly List<Rect> LabelRects = new();
            internal bool IsComplete => m_Complete;

            private bool m_HasKey;
            private bool m_Complete;
            private Matrix4x4 m_WorldToCamera;
            private Matrix4x4 m_Projection;
            private float m_NearClip;
            private float m_FarClip;
            private bool m_FlipY;
            private EntityId m_RenderTargetId;
            private Omni.Logical.Position3 m_RadialCenter;
            private Omni.Logical.Position3 m_CameraPosition;
            private SceneViewWarpMode m_Mode;
            private bool m_Radial;
            private int m_PixelWidth;
            private int m_PixelHeight;
            private int m_GridScaleExponent;
            private bool m_ShowPlaneXZ;
            private bool m_ShowPlaneXY;
            private bool m_ShowPlaneYZ;
            private Color m_GridXAxisColor;
            private Color m_GridYAxisColor;
            private Color m_GridZAxisColor;
            private float m_MinPixelSpacing;
            private float m_MinorThickness;
            private float m_MinorOpacity;
            private EntityId m_FontTextureId;
            private int m_FontSize;

            internal bool Matches(
                SceneView sceneView,
                OmniViewState state,
                SceneViewWarpMode mode,
                bool radial,
                in Omni.Logical.Position3 radialCenter,
                in Omni.Logical.Position3 cameraPosition,
                Texture fontTexture)
            {
                if (!m_HasKey || sceneView == null || sceneView.camera == null)
                {
                    return false;
                }

                Camera camera = sceneView.camera;
                OmniEditorSettings settings = OmniEditorSettings.instance;
                return m_Mode == mode &&
                    m_Radial == radial &&
                    m_RadialCenter == radialCenter &&
                    m_CameraPosition == cameraPosition &&
                    m_WorldToCamera.Equals(camera.worldToCameraMatrix) &&
                    m_Projection.Equals(GetBoundaryProjection(camera)) &&
                    m_NearClip.Equals(s_GpuGridNearClip) &&
                    m_FarClip.Equals(s_GpuGridFarClip) &&
                    m_FlipY == s_GpuGridFlipY &&
                    m_RenderTargetId == s_GpuGridRenderTargetId &&
                    m_PixelWidth == camera.pixelWidth &&
                    m_PixelHeight == camera.pixelHeight &&
                    m_GridScaleExponent == (state?.GridScaleExponent ?? 0) &&
                    m_ShowPlaneXZ == (state?.GridShowPlaneXZ ?? true) &&
                    m_ShowPlaneXY == (state?.GridShowPlaneXY ?? true) &&
                    m_ShowPlaneYZ == (state?.GridShowPlaneYZ ?? true) &&
                    m_GridXAxisColor.Equals(GetGridAxisColor(state, 0)) &&
                    m_GridYAxisColor.Equals(GetGridAxisColor(state, 1)) &&
                    m_GridZAxisColor.Equals(GetGridAxisColor(state, 2)) &&
                    m_MinPixelSpacing.Equals(settings.GridMinPixelSpacing) &&
                    m_MinorThickness.Equals(settings.GridMinorLineThickness) &&
                    m_MinorOpacity.Equals(settings.GridMinorLineOpacity) &&
                    m_FontTextureId == (fontTexture != null ? fontTexture.GetEntityId() : default) &&
                    m_FontSize == s_GpuGridFontSize;
            }

            internal void Update(
                SceneView sceneView,
                OmniViewState state,
                SceneViewWarpMode mode,
                bool radial,
                in Omni.Logical.Position3 radialCenter,
                in Omni.Logical.Position3 cameraPosition,
                Texture fontTexture,
                int lineStart,
                int quadStart,
                int labelStart)
            {
                m_Complete = false;
                Lines.Clear();
                Quads.Clear();
                LabelRects.Clear();
                for (int i = lineStart; i < GpuGridLines.Count; i++)
                {
                    Lines.Add(GpuGridLines[i]);
                }

                for (int i = quadStart; i < GpuGridQuads.Count; i++)
                {
                    Quads.Add(GpuGridQuads[i]);
                }

                // 引数のlabelStart/labelEndは、このクラスのキャッシュではなく
                // 現在フレームのPrimitiveリストを指します。先にソース長を退避します。
                int labelEnd = OmniEditorSpatialBoundary.LabelRects.Count;
                for (int i = labelStart; i < labelEnd; i++)
                {
                    LabelRects.Add(OmniEditorSpatialBoundary.LabelRects[i]);
                }

                Camera camera = sceneView.camera;
                OmniEditorSettings settings = OmniEditorSettings.instance;
                m_HasKey = true;
                m_WorldToCamera = camera.worldToCameraMatrix;
                m_Projection = GetBoundaryProjection(camera);
                m_NearClip = s_GpuGridNearClip;
                m_FarClip = s_GpuGridFarClip;
                m_FlipY = s_GpuGridFlipY;
                m_RenderTargetId = s_GpuGridRenderTargetId;
                m_RadialCenter = radialCenter;
                m_CameraPosition = cameraPosition;
                m_Mode = mode;
                m_Radial = radial;
                m_PixelWidth = camera.pixelWidth;
                m_PixelHeight = camera.pixelHeight;
                m_GridScaleExponent = state?.GridScaleExponent ?? 0;
                m_ShowPlaneXZ = state?.GridShowPlaneXZ ?? true;
                m_ShowPlaneXY = state?.GridShowPlaneXY ?? true;
                m_ShowPlaneYZ = state?.GridShowPlaneYZ ?? true;
                m_GridXAxisColor = GetGridAxisColor(state, 0);
                m_GridYAxisColor = GetGridAxisColor(state, 1);
                m_GridZAxisColor = GetGridAxisColor(state, 2);
                m_MinPixelSpacing = settings.GridMinPixelSpacing;
                m_MinorThickness = settings.GridMinorLineThickness;
                m_MinorOpacity = settings.GridMinorLineOpacity;
                m_FontTextureId = fontTexture != null ? fontTexture.GetEntityId() : default;
                m_FontSize = s_GpuGridFontSize;
            }

            internal void MarkComplete(
                SceneView sceneView,
                OmniViewState state,
                SceneViewWarpMode mode,
                bool radial,
                in Omni.Logical.Position3 radialCenter,
                in Omni.Logical.Position3 cameraPosition,
                Texture fontTexture)
            {
                Update(
                    sceneView, state, mode, radial,
                    in radialCenter, in cameraPosition, fontTexture,
                    0, 0, 0);
                m_Complete = true;
            }
            internal void Clear()
            {
                m_HasKey = false;
                m_Complete = false;
                Lines.Clear();
                Quads.Clear();
                LabelRects.Clear();
            }
        }
        private static SceneViewWarpMode ResolveActiveMode()
        {
            SceneView sceneView = SceneView.lastActiveSceneView;
            OmniViewState state = sceneView != null
                ? OmniViewStateRegistry.GetOrCreate(sceneView)
                : null;
            return ResolveEffectiveMode(state);
        }

        /// <summary>
        /// 境界面・線・グリッド・Renderer抑制が共有する実効描画モードを返します。
        /// 探索ON/OFFのどちらもシーン本体はRadial変形を維持します。Overlay非表示または
        /// 設定元未選択のときだけ、境界もUnity標準表示へ揃えます。
        /// </summary>
        private static SceneViewWarpMode ResolveEffectiveMode(OmniViewState state)
        {
            return state != null && state.IsRadialSceneViewActive
                ? SceneViewWarpMode.Radial
                : SceneViewWarpMode.Unity;
        }

        /// <summary>境界表示の実効モード解決をEditModeテストへ公開します。</summary>
        internal static SceneViewWarpMode ResolveEffectiveModeForTesting(OmniViewState state) =>
            ResolveEffectiveMode(state);

        private static bool HasOwner(Transform transform) =>
            transform != null && transform.GetComponentInParent<Omni.Logical.Transform>(true) != null;

        private static bool TryResolveSceneView(Camera camera, out SceneView sceneView)
        {
            foreach (SceneView candidate in SceneView.sceneViews)
            {
                if (candidate != null && candidate.camera == camera)
                {
                    sceneView = candidate;
                    return true;
                }
            }

            sceneView = null;
            return false;
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

        private static bool IsFinite(Vector2 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y);

        private static bool IsFinite(Vector4 value) =>
            float.IsFinite(value.x) &&
            float.IsFinite(value.y) &&
            float.IsFinite(value.z) &&
            float.IsFinite(value.w);

    }
}
