using System;
using System.Collections.Generic;
using BigInteger = System.Numerics.BigInteger;
using Omni.Core;
using Omni.Editor.Diagnostics;
using Omni.Editor.Overlay;
using Omni.Editor.State;
using Omni.Editor.SceneViewRadial;
using Omni;
using Omni.Localization;
using UnityEditor;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.SceneViewLogical
{
    /// <summary>
    /// Unity標準編集空間の±10000m境界、ギズモロック、境界グリッドを一元管理します。
    /// Inspectorの数値編集とシリアライズ値には制限を加えません。
    /// </summary>
    [InitializeOnLoad]
    internal static class OmniEditorSpatialBoundary
    {
        internal static float FloatLimit=>LogicalPhysicalSafety.Limit;
        /// <summary>論理座標として表現可能な配置範囲の正側上限です。</summary>
        internal static readonly LogicalScalar LogicalLimit = LogicalScalar.MaxValue;
        /// <summary>
        /// 10進LOD指数の上限。索引計算のオーバーフロー防止だけが目的です。
        /// <c>10^48</c> と <see cref="MaximumGridLinesPerAxis"/> 本の積は
        /// <c>float</c> の表示域と <see cref="LogicalScalar"/> の表現範囲の双方を考慮します。
        /// </summary>
        internal const int MaximumGridLodExponent = 48;
        private const int MaximumGridLinesPerAxis = 201;
        /// <summary>
        /// 距離LODが使う、カメラから格子平面までの距離の下限（基準格子の刻み単位）です。
        /// 0だと平面が完全にedge-onになり距離モデルが発散するため、そこだけを防ぎます。
        /// </summary>
        private static readonly LogicalScalar GridTen = LogicalScalarField.FromString("10");
        private static readonly LogicalScalar GridTenth = LogicalScalarField.FromString("0.1");
        private static readonly LogicalScalar GridHalf = LogicalScalarField.FromString("0.5");
        private static readonly LogicalScalar MinimumGridPlaneDistanceInSteps = GridHalf;
        private const float AxisLineWidth = 2.0f;
        private const float BoundaryLineWidth = 1.0f;
        private const float AxisEndpointRadiusPixels = 5.0f;
        private const int AxisEndpointSegments = 16;
        private const float OccludedOverlayAlpha = 0.5f;
        /// <summary>境界キューブの面の不透明度。グリッド線の強さ設定とは独立した固定値です。</summary>
        private const float BoundaryFaceOpacity = 0.25f;
        /// <summary>
        /// ワープ無しを示す恒等センチネルです。<c>RadialWarp.hlsl</c>は <c>mode &lt; -0.5</c> の
        /// ときワールド座標を素通しするため、標準モードでもシェーダー側の分岐を増やさずに
        /// 「素の実距離の深度」を得られます。
        /// </summary>
        private const float IdentityWarpMode = -1.0f;

        private static readonly List<Renderer> HiddenRenderers = new();
        /// <summary>
        /// 境界キューブの6面を、8隅（bit0=X, bit1=Y, bit2=Zで正側=1）の頂点indexで表します。
        /// 5列目は面の法線軸（0=X, 1=Y, 2=Z）で、<see cref="GetGridPlaneColor"/>の色選びに使います。
        /// </summary>
        /// <summary>
        /// 境界キューブの隣接する面同士が辺でわずかに重なるよう、面内2軸だけを外側へ広げる
        /// マージンです（<see cref="ExpandBoundaryFaceVertex"/>参照）。
        /// </summary>
        /// <remarks>
        /// 面ごとに独立した4頂点クアッドを別々の<c>Graphics.DrawMeshNow</c>で描いており、
        /// 隣接する面の辺はどちらも同じ<see cref="FloatLimit"/>の頂点座標を参照するため
        /// 理論上は隙間なく接するはずですが、実機ではグレージング角度（辺をほぼ真正面から
        /// 見る角度）でカメラ距離に関係なく辺沿いに背景が透ける隙間（クラック）が確認されました
        /// （立方体の内側からでも外側からでも発生）。複数の描画コールにまたがる、ちょうど
        /// 幅ゼロで接する境界は、グレージング角度でのラスタライズ精度に対して頑健ではないため、
        /// 面を辺のわずか外側まで重ねて隙間の余地を無くします。10000mの立方体に対して数m程度
        /// なので見た目には影響しません。
        /// </remarks>
        private const float BoundaryFaceOverlapMargin = 5.0f;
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
        /// がその軸番号（<c>i/4</c>）から辺の色（残り2軸の面色を加算した色）を決めます。
        /// </summary>
        private static readonly int[,] BoundaryEdges =
        {
            { 0, 1 }, { 2, 3 }, { 4, 5 }, { 6, 7 }, // X方向に伸びる辺 → Y面+Z面 → シアン
            { 0, 2 }, { 1, 3 }, { 4, 6 }, { 5, 7 }, // Y方向に伸びる辺 → X面+Z面 → マゼンタ
            { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 }, // Z方向に伸びる辺 → X面+Y面 → 黄
        };
        private static readonly Vector3[] GuiLineBuffer = new Vector3[2];
        private static readonly Vector3[] CircleBuffer = new Vector3[AxisEndpointSegments + 1];

        // 境界キューブの面を3D immediate描画するための資源です（DrawBoundaryCubeFaces参照）。
        private static Mesh s_BoundaryFaceMesh;
        private static float s_BoundaryFaceMeshLimit;
        private static Material s_BoundaryFaceMaterial;
        private static bool s_BoundaryFaceShaderMissingLogged;
        private static readonly int BoundaryColorId = Shader.PropertyToID("_Color");
        private static readonly int BoundaryWarpCamPosId = Shader.PropertyToID("_WarpCamPos");
        private static readonly int BoundaryWarpSId = Shader.PropertyToID("_WarpS");
        private static readonly int BoundaryWarpModeId = Shader.PropertyToID("_WarpMode");
        private static readonly int BoundaryWarpLinearRId = Shader.PropertyToID("_WarpLinearR");
        private static readonly int BoundaryWarpLog2ViewScaleId =
            Shader.PropertyToID("_WarpLog2ViewScale");
        private static readonly int BoundaryDepthVPId = Shader.PropertyToID("_DepthVP");
        private static readonly int BoundaryClipVPId = Shader.PropertyToID("_ClipVP");
        private static readonly Vector3[] BoundaryCornerBuffer = new Vector3[8];
        private static readonly List<ScreenOccluder> ScreenOccluders = new();
        private static readonly List<LineInterval> LineIntervals = new();
        private static readonly List<LineInterval> LineIntervalScratch = new();
        private static readonly List<LineInterval> OccludedLineIntervals = new();
        private static readonly List<Rect> LabelRects = new();
        private static GUIContent LockContent =>
            EditorGUIUtility.IconContent(
                "LockIcon-On", OmniL10n.Tr("Outside the ±10000m edit boundary. Editable in the Inspector."));
        private static GUIStyle s_MeterLabelStyle;
        private static readonly Vector2[] LabelOutlineOffsets =
        {
            new Vector2(-1.0f, -1.0f), new Vector2(0.0f, -1.0f), new Vector2(1.0f, -1.0f),
            new Vector2(-1.0f, 0.0f),                               new Vector2(1.0f, 0.0f),
            new Vector2(-1.0f, 1.0f),  new Vector2(0.0f, 1.0f),  new Vector2(1.0f, 1.0f),
        };
        internal static int BoundaryFaceCount => BoundaryFaces.GetLength(0);
        internal static int BoundaryEdgeCount => BoundaryEdges.GetLength(0);
        /// <summary>正負3軸に描く中空円マーカーの合計数です。</summary>
        internal static int AxisEndpointCount => 6;
        /// <summary>対数線を曲線分割せず両端だけで2D化することを示します。</summary>
        internal static int ProjectedRadialLinePointCount => 2;

        private readonly struct ScreenOccluder
        {
            internal readonly Rect Rect;
            internal readonly float CenterDepth;

            internal ScreenOccluder(Rect rect, float centerDepth)
            {
                Rect = rect;
                CenterDepth = centerDepth;
            }
        }

        private readonly struct LineInterval
        {
            internal readonly float Start;
            internal readonly float End;

            internal LineInterval(float start, float end)
            {
                Start = start;
                End = end;
            }
        }

        static OmniEditorSpatialBoundary()
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
            Camera.onPreCull += OnCameraPreCull;
            Camera.onPostRender += OnCameraPostRender;
            EditorApplication.hierarchyWindowItemByEntityIdOnGUI += OnHierarchyItemGui;
            SceneView.duringSceneGui += OnSceneGui;
            AssemblyReloadEvents.beforeAssemblyReload += RestoreHiddenRenderers;
            EditorApplication.quitting += RestoreHiddenRenderers;
        }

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

            if (mode == SceneViewWarpMode.Radial && HasLogicalOwner(target.transform))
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
                target.TryGetComponent(out LogicalTransform logical) &&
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
                target.TryGetComponent(out LogicalTransform logical) &&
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
            ScriptableRenderContext _, Camera camera) => ApplyCameraBoundary(camera);

        private static void OnEndCameraRendering(
            ScriptableRenderContext _, Camera camera) => RestoreHiddenRenderers();

        private static void OnCameraPreCull(Camera camera) => ApplyCameraBoundary(camera);

        private static void OnCameraPostRender(Camera camera) => RestoreHiddenRenderers();

        private static void ApplyCameraBoundary(Camera camera)
        {
            RestoreHiddenRenderers();

            // 復元を先に済ませてから抜けます。全表示モードをONにした瞬間から、
            // この層が隠していたRendererが戻ります。
            if (OmniCullingDebug.DisableCulling)
            {
                return;
            }

            if (!TryResolveSceneView(camera, out SceneView sceneView))
            {
                return;
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            SceneViewWarpMode mode = state != null
                ? state.SceneViewMode
                : SceneViewWarpMode.Unity;
            Renderer[] renderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null)
                {
                    continue;
                }

                // 安全域外のRendererはカリング用Boundsをカメラ周りへ上書きして描いています。
                // ここで隠すと安全域外のコンテンツが丸ごと描かれなくなる（この経路は隠す仕組みでは
                // なく描く仕組み）ので除外します。
                if (LogicalRenderProxyRegistry.IsCullingBoundsOverridden(renderer))
                {
                    // 「描く」経路のはずなのに非表示が残っているなら、それは以前この層が
                    // 復元し損ねて焼き付いたものです（RestoreHiddenRenderersのdoc参照）。
                    // 毎フレームここで拾って直すので、一度嵌まっても自然に復帰します。
                    // 未対応隔離（IsSourceSuppressed）だけは意図的な非表示なので触りません。
                    if (renderer.forceRenderingOff &&
                        !LogicalRenderProxyRegistry.IsSourceSuppressed(renderer))
                    {
                        renderer.forceRenderingOff = false;
                    }

                    continue;
                }

                if (renderer.forceRenderingOff ||
                    !ShouldHideInSceneView(renderer.transform, mode))
                {
                    continue;
                }

                renderer.forceRenderingOff = true;
                OmniCullingDebug.NoteHidden(renderer, OmniHideLayer.EditorBoundary);
                HiddenRenderers.Add(renderer);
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
        /// または「安全域(<see cref="LogicalPhysicalSafety.Limit"/>)は超えるが精度を落とした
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
            if (target == null || (mode == SceneViewWarpMode.Radial && HasLogicalOwner(target)))
            {
                return false;
            }

            if (target.TryGetComponent<LogicalTransform>(out _))
            {
                return IsTransformPlaceholder(target);
            }

            return IsPositionOutside(target) || IsScaleOutside(target);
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
            for (int i = 0; i < HiddenRenderers.Count; i++)
            {
                Renderer renderer = HiddenRenderers[i];
                if (renderer != null)
                {
                    renderer.forceRenderingOff = false;
                }
            }

            HiddenRenderers.Clear();
        }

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
            SceneViewWarpMode mode = state != null
                ? state.SceneViewMode
                : SceneViewWarpMode.Unity;

            // 比較表示側のギズモ（LogicalLinearReferenceMeshRenderer.DrawRadialTransformGizmos）が
            // Standard側のクリック判定より先に処理されるのと同じ理由で、他の描画より先に呼びます。
            // ハンドルを先に登録しておくことで、HandleUtilityの最近傍コントロール調停でハンドル上の
            // クリックが優先されます。
            LogicalLinearReferenceMeshRenderer.DrawSelfCenteredRadialGizmos(sceneView, state);

            DrawBoundaryGrid(sceneView, state, mode);

            // グリッドの後に呼びます。どちらもGUI座標へ落として描くのでZテストが効かず、
            // 描いた順がそのまま前後関係になります。選択輪郭は常に上でなければ意味がありません。
            OmniSelectionOutline.Draw(sceneView, state);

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
            if (Event.current.type != EventType.Repaint)
            {
                return;
            }

            bool radial = mode == SceneViewWarpMode.Radial && state != null;
            RadialSettings curve = radial
                ? LogicalWarpCameraSelection.ResolveEffectiveRadialCurve(state)
                : RadialSettings.Default;
            SceneViewLogicalRenderContext context = radial
                ? SceneViewLogicalViewportController.GetLastRenderedContext(sceneView.camera)
                : SceneViewLogicalRenderContext.None;
            // sceneView.position はツールバー込みのウィンドウ全体矩形。Handles.BeginGUI()配下の
            // GUI空間・Event.mousePosition・HandleUtility.WorldToGUIPointはツールバー抜きの
            // 3Dビューポートだけを指すため、そちらに合わせてcamera.pixelWidth/pixelHeightを使う
            // （OrthoLogGridRenderer.cs・OrthoIdentityRegionHandle.csの既存挙動と同じ空間）。
            Rect guiRect = new Rect(0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight);
            LogicalPosition3 radialCameraPosition = LogicalPosition3.Zero;
            if (radial && !TryResolveRadialCameraPosition(
                    sceneView,state,context,out radialCameraPosition))
            {
                return;
            }

            BuildScreenOccluders(sceneView, guiRect, radial, radialCameraPosition, curve);
            LabelRects.Clear();

            // 境界キューブの「面」だけは、GUI座標ではなく実ワールド座標の3D immediate描画です。
            // フラグメントでワープ後深度をSV_Depthへ出し、GPUの深度テストにper-pixelで
            // 前後関係を解かせます（DrawBoundaryCubeFacesのdoc参照）。Handles.BeginGUI()配下は
            // 2D画面座標を前提とする特別な解釈なので、その外側で呼ぶ必要があります。
            DrawBoundaryCubeFaces(sceneView, state, radial, curve, in radialCameraPosition);

            Handles.BeginGUI();
            try
            {
                DrawFixedGrid(sceneView, state, radial, in radialCameraPosition);

                // 格子の後・境界キューブの辺（末尾でDrawCoordinateAxesを呼ぶ）の前に置きます。
                // GUI座標へ落として描くのでZテストが効かず、描いた順がそのまま前後関係に
                // なるため、原点3軸が最上位に残る並びにします。
                DrawGridVanishingLines(sceneView, state);
                DrawBoundaryCubeEdges(sceneView, state, radial, curve, in radialCameraPosition);
            }
            finally
            {
                Handles.EndGUI();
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
        /// YZ=X軸色 になります。カメラ基準は<see cref="ResolveTrueGridCameraPosition"/>参照
        /// （境界キューブの面と同じ「正本優先」ルール）。
        /// </remarks>
        private static void DrawFixedGrid(
            SceneView sceneView, OmniViewState state, bool radial, in LogicalPosition3 radialCameraPosition)
        {
            if (!ResolveTrueGridCameraPosition(sceneView, radial, in radialCameraPosition, out LogicalPosition3 cameraPosition) ||
                !TryGetGridBaseScale(state?.GridScaleExponent ?? 0, out LogicalScalar baseScale) ||
                !TryGetGridLimit(out LogicalScalar limit, out LogicalScalar negativeLimit))
            {
                return;
            }

            var style = new GridStyle(OmniEditorSettings.instance);
            bool followCamera = state != null && state.GridFollowsCamera;

            // (固定軸, その平面上を走る2方向) の3組。固定軸＝平面の法線＝色。
            DrawGridPlane(sceneView, cameraPosition, negativeLimit, limit, baseScale,
                fixedAxis: 0, firstDirection: 1, secondDirection: 2, state, in style, followCamera);
            DrawGridPlane(sceneView, cameraPosition, negativeLimit, limit, baseScale,
                fixedAxis: 1, firstDirection: 0, secondDirection: 2, state, in style, followCamera);
            DrawGridPlane(sceneView, cameraPosition, negativeLimit, limit, baseScale,
                fixedAxis: 2, firstDirection: 0, secondDirection: 1, state, in style, followCamera);
        }

        /// <summary>1つの基準平面に属する2方向の線族を描きます。</summary>
        private static void DrawGridPlane(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in LogicalScalar negativeLimit,
            in LogicalScalar limit,
            in LogicalScalar step,
            int fixedAxis,
            int firstDirection,
            int secondDirection,
            OmniViewState state,
            in GridStyle style,
            bool followCamera)
        {
            if (!IsGridPlaneVisible(state, fixedAxis))
            {
                return;
            }

            Color color = GetGridPlaneColor(state, fixedAxis);

            // 線が「どの方向へ伸びるか」と「どの軸で位置が決まるか」は直交します。
            // 平面上の2方向それぞれについて、残りの軸が座標軸になります。
            DrawGridFamily(sceneView, cameraPosition, negativeLimit, limit, step,
                firstDirection, secondDirection, fixedAxis, color, in style, followCamera);
            DrawGridFamily(sceneView, cameraPosition, negativeLimit, limit, step,
                secondDirection, firstDirection, fixedAxis, color, in style, followCamera);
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
        /// すべて同じ消失線を共有するので、<c>GridFollowsCamera</c>で格子平面をカメラ側へ
        /// 寄せても消失線は動きません（動かないのが正しい挙動です）。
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
                        camera.projectionMatrix, cameraNormal, out Vector3 clipLine) ||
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
            int exponent = -4;
            while (TryGetPowerOfTen(exponent + 1, out LogicalScalar candidate) &&
                   TryMultiplyByTen(candidate, out LogicalScalar level2) &&
                   TryMultiplyByTen(level2, out LogicalScalar level3) &&
                   TryMultiplyByTen(level3, out _))
            {
                exponent++;
            }

            return exponent;
        }

        internal static bool TryGetGridBaseScale(int exponent, out LogicalScalar scale)
        {
            exponent = Mathf.Clamp(exponent, -4, GetMaximumGridScaleExponent());
            return TryGetPowerOfTen(exponent, out scale);
        }

        private static bool TryGetGridLimit(out LogicalScalar limit, out LogicalScalar negativeLimit)
        {
            limit = LogicalLimit;
            return LogicalScalar.TryNegate(limit, out negativeLimit);
        }

        /// <summary>10進スケールをLogicalの10倍・0.1倍反復だけで生成します。</summary>
        private static bool TryGetPowerOfTen(int exponent, out LogicalScalar result)
        {
            result = LogicalScalar.One;
            LogicalScalar factor = exponent >= 0 ? GridTen : GridTenth;
            int count = Mathf.Abs(exponent);
            for (int i = 0; i < count; i++)
            {
                if (!LogicalScalar.TryMultiply(result, factor, out result))
                {
                    return false;
                }
            }

            return !result.IsZero;
        }

        private static bool TryMultiplyByTen(in LogicalScalar value, out LogicalScalar result)
        {
            return LogicalScalar.TryMultiply(value, GridTen, out result);
        }

        /// <summary>指定方向に平行な格子線を一族として描きます。</summary>
        private static void DrawGridFamily(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in LogicalScalar negativeLimit,
            in LogicalScalar limit,
            in LogicalScalar step,
            int directionAxis,
            int coordinateAxis,
            int fixedAxis,
            Color color,
            in GridStyle style,
            bool followCamera)
        {
            if (!TryGetCameraCoordinate(cameraPosition, coordinateAxis, out LogicalScalar cameraCoordinate) ||
                !TryGetGridIndex(cameraCoordinate, step, out LogicalScalar centerIndex) ||
                !TryGetGridPlaneCoordinate(cameraPosition, fixedAxis, step, followCamera, out LogicalScalar planeCoordinate))
            {
                return;
            }

            LogicalScalar planeDistance = LogicalScalar.Zero;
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
                        spacingRatio, planeDistance, nextLevel, out LogicalScalar nextSpan) ||
                    !TryGetGridLineStride(nextLevel, out LogicalScalar nextStride) ||
                    !LogicalScalar.TryMultiply(nextStride, GridHalf, out LogicalScalar halfStride) ||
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
                        spacingRatio, planeDistance, level, out LogicalScalar levelIndexSpan))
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
            in LogicalPosition3 cameraPosition,
            in LogicalScalar negativeLimit,
            in LogicalScalar limit,
            in LogicalScalar step,
            int directionAxis,
            int coordinateAxis,
            int fixedAxis,
            in LogicalScalar planeCoordinate,
            in LogicalScalar centerIndex,
            Color color,
            in GridStyle style)
        {
            DrawGridLevel(sceneView, cameraPosition, negativeLimit, limit, step,
                directionAxis, coordinateAxis, fixedAxis, planeCoordinate,
                centerIndex, LogicalScalar.Zero, false, 0, true,
                color, in style, MaximumGridLinesPerAxis);
        }

        /// <summary>1つのLOD階層に属する格子線を、中心から外側へ対称に描きます。</summary>
        private static int DrawGridLevel(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in LogicalScalar negativeLimit,
            in LogicalScalar limit,
            in LogicalScalar step,
            int directionAxis,
            int coordinateAxis,
            int fixedAxis,
            in LogicalScalar planeCoordinate,
            in LogicalScalar centerIndex,
            in LogicalScalar indexSpan,
            bool useBoundedLine,
            int lodExponent,
            bool isTopLevel,
            Color color,
            in GridStyle style,
            int lineBudget)
        {
            const int halfCount = (MaximumGridLinesPerAxis - 1) / 2;
            if (lineBudget <= 0 || (useBoundedLine && (indexSpan.IsNegative || indexSpan.IsZero)) ||
                !TryGetGridLineStride(lodExponent, out LogicalScalar lineStride) ||
                !TryGetGridAnchorIndex(centerIndex, lineStride, out LogicalScalar anchorIndex) ||
                !LogicalScalar.TryMultiply(lineStride, GridTen, out LogicalScalar coarseStride))
            {
                return 0;
            }

            int maxOrdinal = halfCount;
            if (useBoundedLine &&
                LogicalScalar.TryDivide(indexSpan, lineStride, out LogicalScalar ordinalLimit) &&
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
                    if (!TryGetGridLineIndex(anchorIndex, ordinal, lineStride, out LogicalScalar index))
                    {
                        continue;
                    }

                    LogicalScalar offset = LogicalScalar.Zero;
                    if (useBoundedLine &&
                        (!LogicalScalar.TrySubtract(index, centerIndex, out LogicalScalar signedOffset) ||
                         !TryAbsolute(signedOffset, out offset) ||
                         offset > indexSpan))
                    {
                        continue;
                    }

                    if (!isTopLevel && IsGridDecadeMultiple(index, coarseStride))
                    {
                        continue;
                    }

                    if (!TryCreateGridCoordinate(index, step, out LogicalScalar coordinate) ||
                        coordinate < negativeLimit || coordinate > limit)
                    {
                        continue;
                    }

                    LogicalPosition3 start;
                    LogicalPosition3 end;
                    if (useBoundedLine)
                    {
                        if (!TryGetGridLineHalfLengthIndex(indexSpan, offset, out LogicalScalar halfLength) ||
                            halfLength.IsZero ||
                            !TryCreateBoundedCameraLocalLogicalLine(
                                cameraPosition, directionAxis, coordinateAxis, coordinate,
                                fixedAxis, planeCoordinate, halfLength, out start, out end))
                        {
                            continue;
                        }
                    }
                    else if (!TryCreateCameraLocalLogicalLine(
                                 cameraPosition, directionAxis, coordinateAxis, coordinate,
                                 fixedAxis, planeCoordinate, out start, out end))
                    {
                        continue;
                    }

                    float width = style.MinorThickness;
                    if (useBoundedLine)
                    {
                        DrawProjectedLogicalBoundedLine(
                            sceneView, cameraPosition, start, end, minorColor, width, true);
                    }
                    else
                    {
                        DrawProjectedLogicalInfiniteLine(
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
            in LogicalScalar planeDistanceInSteps,
            int lodExponent,
            out LogicalScalar span)
        {
            span = LogicalScalar.Zero;
            if (!float.IsFinite(spacingRatio) || spacingRatio <= 0.0f ||
                planeDistanceInSteps.IsNegative || planeDistanceInSteps.IsZero ||
                !LogicalScalar.TryFromFloat(spacingRatio, out LogicalScalar logicalRatio) ||
                !TryGetGridLineStride(lodExponent, out LogicalScalar stride) ||
                !LogicalScalar.TryDivide(stride, logicalRatio, out LogicalScalar quotient) ||
                !LogicalScalar.TrySubtract(quotient, LogicalScalar.One, out LogicalScalar excess) ||
                excess.IsNegative || excess.IsZero ||
                !LogicalScalar.TrySqrt(excess, out LogicalScalar root) ||
                !LogicalScalar.TryMultiply(planeDistanceInSteps, root, out LogicalScalar candidate) ||
                candidate.IsNegative || candidate.IsZero)
            {
                return false;
            }

            span = candidate;
            return true;
        }

        /// <summary>格子の有限表示半径から、各線のLogicalな半長を求めます。</summary>
        internal static bool TryGetGridLineHalfLengthIndex(
            in LogicalScalar indexSpan,
            in LogicalScalar offset,
            out LogicalScalar halfLength)
        {
            halfLength = LogicalScalar.Zero;
            if (indexSpan.IsNegative || indexSpan.IsZero ||
                !TryAbsolute(offset, out LogicalScalar absoluteOffset) ||
                absoluteOffset > indexSpan ||
                !LogicalScalar.TryMultiply(indexSpan, indexSpan, out LogicalScalar spanSquared) ||
                !LogicalScalar.TryMultiply(absoluteOffset, absoluteOffset, out LogicalScalar offsetSquared) ||
                !LogicalScalar.TrySubtract(spanSquared, offsetSquared, out LogicalScalar remaining) ||
                remaining.IsNegative)
            {
                return false;
            }

            if (remaining.IsZero || absoluteOffset == indexSpan)
            {
                // 円周上は半長ゼロです。掛け算・引き算の丸めへ渡さず、Logicalの等値で確定します。
                return true;
            }

            if (!LogicalScalar.TrySqrt(remaining, out halfLength))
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
            in LogicalScalar index,
            in LogicalScalar coarseStride)
        {
            if (coarseStride.IsNegative || coarseStride.IsZero ||
                !TryRoundQuotientToInteger(index, coarseStride, out BigInteger multiplier) ||
                !TryCreateLogicalInteger(multiplier, out LogicalScalar multiplierScalar) ||
                !LogicalScalar.TryMultiply(coarseStride, multiplierScalar, out LogicalScalar reconstructed))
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
            in LogicalPosition3 cameraPosition,
            int fixedAxis,
            in LogicalScalar planeCoordinate,
            in LogicalScalar step,
            out LogicalScalar distanceInSteps)
        {
            distanceInSteps = LogicalScalar.Zero;
            if (step.IsNegative || step.IsZero ||
                !TryGetCameraCoordinate(cameraPosition, fixedAxis, out LogicalScalar cameraCoordinate) ||
                !LogicalScalar.TrySubtract(planeCoordinate, cameraCoordinate, out LogicalScalar offset) ||
                !TryAbsolute(offset, out LogicalScalar absoluteOffset) ||
                !LogicalScalar.TryDivide(absoluteOffset, step, out LogicalScalar candidate))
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
            in LogicalScalar planeDistanceInSteps,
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
        internal static bool TryGetGridLineStride(int lodExponent, out LogicalScalar stride)
        {
            return TryGetPowerOfTen(
                Mathf.Clamp(lodExponent, 0, MaximumGridLodExponent), out stride);
        }

        /// <summary>中心索引を原点固定の格子へ最近接偶数丸めでスナップします。</summary>
        internal static bool TryGetGridAnchorIndex(
            in LogicalScalar centerIndex,
            in LogicalScalar lineStride,
            out LogicalScalar anchor)
        {
            anchor = LogicalScalar.Zero;
            if (lineStride.IsNegative || lineStride.IsZero ||
                !TryRoundQuotientToInteger(centerIndex, lineStride, out BigInteger multiplier) ||
                !TryCreateLogicalInteger(multiplier, out LogicalScalar multiplierScalar))
            {
                return false;
            }

            return LogicalScalar.TryMultiply(multiplierScalar, lineStride, out anchor);
        }

        /// <summary>中心から指定ordinalだけ離れた格子索引をLogicalで返します。</summary>
        internal static bool TryGetGridLineIndex(
            in LogicalScalar centerIndex,
            int ordinal,
            in LogicalScalar lineStride,
            out LogicalScalar index)
        {
            index = LogicalScalar.Zero;
            if (!LogicalScalar.TryFromFloat(ordinal, out LogicalScalar logicalOrdinal) ||
                !LogicalScalar.TryMultiply(logicalOrdinal, lineStride, out LogicalScalar offset))
            {
                return false;
            }

            return LogicalScalar.TryAdd(centerIndex, offset, out index);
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
            in LogicalScalar planeDistanceInSteps,
            out float basePixelSpacing)
        {
            basePixelSpacing = 0.0f;
            if (camera == null || planeDistanceInSteps.IsNegative || planeDistanceInSteps.IsZero)
            {
                return false;
            }

            float pixelHeight = camera.pixelHeight;
            float verticalScale = camera.projectionMatrix.m11;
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
            in LogicalPosition3 position,
            int axis,
            out LogicalScalar coordinate)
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
            in LogicalScalar value,
            in LogicalScalar step,
            out LogicalScalar index)
        {
            index = LogicalScalar.Zero;
            return !step.IsNegative && !step.IsZero &&
                TryRoundQuotientToInteger(value, step, out BigInteger rounded) &&
                TryCreateLogicalInteger(rounded, out index);
        }

        private static bool TryCreateGridCoordinate(
            in LogicalScalar index,
            in LogicalScalar step,
            out LogicalScalar coordinate)
        {
            return LogicalScalar.TryMultiply(index, step, out coordinate);
        }

        private static bool TryAbsolute(in LogicalScalar value, out LogicalScalar absolute)
        {
            if (!value.IsNegative)
            {
                absolute = value;
                return true;
            }

            return LogicalScalar.TryNegate(value, out absolute);
        }

        /// <summary>非負Logical値の切り捨て結果を表示本数上限までで返します。</summary>
        private static bool TryGetNonNegativeFloorClamped(
            in LogicalScalar value,
            int maximum,
            out int result)
        {
            result = 0;
            if (value.IsNegative || maximum < 0)
            {
                return false;
            }

            BigInteger raw = RawToBigInteger(value.Raw);
            BigInteger scale = BigInteger.One << LogicalScalar.FractionalBits;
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
            in LogicalScalar numerator,
            in LogicalScalar denominator,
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

        private static bool TryCreateLogicalInteger(
            BigInteger integer,
            out LogicalScalar result)
        {
            return TryCreateLogicalRaw(integer << LogicalScalar.FractionalBits, out result);
        }

        /// <summary>LogicalIntRawの2の補数limb列を符号付き任意精度整数へ変換します。</summary>
        private static BigInteger RawToBigInteger(in LogicalIntRaw raw)
        {
            ulong[] limbs = raw.ToLimbArray();
            BigInteger value = BigInteger.Zero;
            for (int i = limbs.Length - 1; i >= 0; i--)
            {
                value = (value << 64) | limbs[i];
            }

            if (raw.IsNegative)
            {
                value -= BigInteger.One << LogicalPrecision.TotalBits;
            }

            return value;
        }

        /// <summary>任意精度のraw値をLogicalScalarの表現幅へ安全に戻します。</summary>
        private static bool TryCreateLogicalRaw(
            BigInteger rawValue,
            out LogicalScalar result)
        {
            result = LogicalScalar.Zero;
            BigInteger positiveLimit = BigInteger.One << (LogicalPrecision.TotalBits - 1);
            if (rawValue < -positiveLimit || rawValue >= positiveLimit)
            {
                return false;
            }

            BigInteger modulus = BigInteger.One << LogicalPrecision.TotalBits;
            BigInteger normalized = ((rawValue % modulus) + modulus) % modulus;
            var limbs = new ulong[LogicalPrecision.LimbCount];
            BigInteger mask = ulong.MaxValue;
            for (int i = 0; i < limbs.Length; i++)
            {
                limbs[i] = (ulong)(normalized & mask);
                normalized >>= 64;
            }

            result = new LogicalScalar(LogicalIntRaw.FromLimbArray(limbs));
            return true;
        }
        /// <summary>
        /// 無限線の代表2点をカメラ近傍に作り、巨大なLogicalLimit端点による桁落ちを避けます。
        /// </summary>
        internal static bool TryCreateCameraLocalLogicalLine(
            in LogicalPosition3 cameraPosition,
            int directionAxis,
            int coordinateAxis,
            in LogicalScalar coordinateValue,
            int fixedAxis,
            out LogicalPosition3 start,
            out LogicalPosition3 end)
        {
            return TryCreateCameraLocalLogicalLine(
                cameraPosition, directionAxis, coordinateAxis, coordinateValue, fixedAxis,
                LogicalScalar.Zero, out start, out end);
        }

        internal static bool TryCreateCameraLocalLogicalLine(
            in LogicalPosition3 cameraPosition,
            int directionAxis,
            int coordinateAxis,
            in LogicalScalar coordinateValue,
            int fixedAxis,
            in LogicalScalar fixedValue,
            out LogicalPosition3 start,
            out LogicalPosition3 end)
        {
            start = LogicalPosition3.Zero;
            end = LogicalPosition3.Zero;
            if (!TryGetCameraCoordinate(cameraPosition, directionAxis, out LogicalScalar directionValue))
            {
                return false;
            }

            if (!LogicalScalar.TryAdd(directionValue, LogicalScalar.One, out LogicalScalar nextDirection) &&
                !LogicalScalar.TrySubtract(directionValue, LogicalScalar.One, out nextDirection))
            {
                return false;
            }

            start = CreateLogicalPoint(
                directionAxis, directionValue,
                coordinateAxis, coordinateValue,
                fixedAxis, fixedValue);
            end = CreateLogicalPoint(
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
        internal static bool TryCreateBoundedCameraLocalLogicalLine(
            in LogicalPosition3 cameraPosition,
            int directionAxis,
            int coordinateAxis,
            in LogicalScalar coordinateValue,
            int fixedAxis,
            in LogicalScalar fixedValue,
            in LogicalScalar halfLength,
            out LogicalPosition3 start,
            out LogicalPosition3 end)
        {
            start = LogicalPosition3.Zero;
            end = LogicalPosition3.Zero;
            if (!TryGetCameraCoordinate(cameraPosition, directionAxis, out LogicalScalar directionValue) ||
                !LogicalScalar.TrySubtract(directionValue, halfLength, out LogicalScalar lower) ||
                !LogicalScalar.TryAdd(directionValue, halfLength, out LogicalScalar upper))
            {
                return false;
            }

            start = CreateLogicalPoint(
                directionAxis, lower,
                coordinateAxis, coordinateValue,
                fixedAxis, fixedValue);
            end = CreateLogicalPoint(
                directionAxis, upper,
                coordinateAxis, coordinateValue,
                fixedAxis, fixedValue);
            return true;
        }

        /// <summary>
        /// 格子平面を置く固定軸座標を返します。
        /// カメラ追従時は格子刻みへスナップし、平面がカメラ周辺から離れないようにします。
        /// </summary>
        internal static bool TryGetGridPlaneCoordinate(
            in LogicalPosition3 cameraPosition,
            int fixedAxis,
            in LogicalScalar step,
            bool followCamera,
            out LogicalScalar planeCoordinate)
        {
            planeCoordinate = LogicalScalar.Zero;
            if (!followCamera)
            {
                return true;
            }

            return TryGetCameraCoordinate(cameraPosition, fixedAxis, out LogicalScalar cameraCoordinate) &&
                TryGetGridIndex(cameraCoordinate, step, out LogicalScalar planeIndex) &&
                TryCreateGridCoordinate(planeIndex, step, out planeCoordinate);
        }

        private static LogicalPosition3 CreateLogicalPoint(
            int firstAxis,
            in LogicalScalar firstValue,
            int secondAxis,
            in LogicalScalar secondValue,
            int thirdAxis,
            in LogicalScalar thirdValue)
        {
            LogicalScalar x = LogicalScalar.Zero;
            LogicalScalar y = LogicalScalar.Zero;
            LogicalScalar z = LogicalScalar.Zero;
            SetLogicalAxis(ref x, ref y, ref z, firstAxis, firstValue);
            SetLogicalAxis(ref x, ref y, ref z, secondAxis, secondValue);
            SetLogicalAxis(ref x, ref y, ref z, thirdAxis, thirdValue);
            return new LogicalPosition3(new LogicalVector3(x, y, z));
        }

        private static void SetLogicalAxis(
            ref LogicalScalar x, ref LogicalScalar y, ref LogicalScalar z, int axis, in LogicalScalar value)
        {
            if (axis == 0) x = value;
            else if (axis == 1) y = value;
            else z = value;
        }
        /// <summary>8隅（bit0=X, bit1=Y, bit2=Zで正側=1）を素のワールド座標で埋めます。</summary>
        /// <remarks>
        /// 8隅は常に<see cref="FloatLimit"/>の素のワールド座標です。Radialモードのワープ
        /// （<see cref="TryMapLogicalPoint"/>）を通しません。ワープは頂点ごとにカメラからの
        /// 距離で非線形に圧縮するため、8隅がそれぞれ違う距離にある立方体へ適用すると、
        /// 直線だった辺が曲がり平面だった面が歪みます（平行投影で「風車状」に見える不具合の
        /// 原因でした）。境界キューブは固定グリッドと同じ「固定された参照物」なので、
        /// 固定グリッド（<see cref="TryResolveGridCameraPosition"/>のdoc参照）と同じ方針で
        /// 標準・対数の両モードで同じ素の投影基準を使います。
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
        /// 安全域を示す境界キューブの6面を、実ワールド座標の3D immediate描画で描きます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 面だけはGUI座標へ落とさず<c>Hidden/Omni/RadialBoundaryFace</c>で描きます。対数モード
        /// では、シーン側のRadialマテリアルが深度バッファへ「ワープ後（圧縮後）距離」を書くのに
        /// 対し、境界キューブは<see cref="FillBoundaryCorners"/>のとおり素の実距離のままなので、
        /// そのまま深度比較すると単位が違って前後関係が壊れます（カメラが外なら面が消え、内なら
        /// 球が面の色で着色される）。このシェーダーは頂点をワープせず形をまっすぐな立方体のまま
        /// 保ちつつ、フラグメントでワープ後深度を<c>SV_Depth</c>へ出すので、深度だけがシーンと
        /// 同じ単位に揃い、GPUの深度テストがper-pixelで正しく効きます。
        /// </para>
        /// <para>
        /// CPU側のスクリーン空間オクルージョン（<see cref="ScreenOccluders"/>）は矩形＋単一深度の
        /// 近似で、「球の部分だけ面を描かない」というper-pixelの処理ができません。面をそちらで
        /// 扱ってはいけない理由がこれです。1pxの辺（<see cref="DrawBoundaryEdge"/>）は対象を
        /// 着色しないので、従来どおりCPU側の減光で十分です。
        /// </para>
        /// </remarks>
        private static void DrawBoundaryCubeFaces(
            SceneView sceneView, OmniViewState state, bool radial, in RadialSettings curve,
            in LogicalPosition3 radialCameraPosition)
        {
            Material material = GetBoundaryFaceMaterial();
            Mesh mesh = GetBoundaryFaceMesh();
            if (material == null || mesh == null)
            {
                return;
            }

            // ワープ中心は描画中のScene Viewカメラ自身です（「シーンビュー(対数)」は
            // RadialGlobalEditorAnchorをカメラ位置へ置くSelfCentered経路のため）。
            // 標準モードは恒等センチネルを渡してワープ無し＝素の実距離の深度にします。
            Camera camera = sceneView.camera;

            // ピン留め中も正しい位置に描けるようにする理由はResolveTrueBoundaryCameraPositionの
            // doc参照。Matrix4x4.TRS(...).inverseで真の位置基準のworldToCameraを組み直す形は
            // RadialObserverCulling.BuildBoxCullingMatrixと同じ（前方=-Zへの反転が必要な理由も
            // 同メソッドのコメント参照）。
            Vector3 truePosition = ResolveTrueBoundaryCameraPosition(camera, radial, in radialCameraPosition);
            Matrix4x4 worldToCamera = BuildTrueWorldToCameraMatrix(truePosition, camera.transform.rotation);

            material.SetVector(BoundaryWarpCamPosId, truePosition);
            material.SetFloat(BoundaryWarpSId, (float)curve.RadialScale);
            material.SetFloat(BoundaryWarpModeId, radial ? (float)(int)curve.Mode : IdentityWarpMode);
            material.SetFloat(BoundaryWarpLinearRId, (float)curve.LinearRadius);
            material.SetFloat(BoundaryWarpLog2ViewScaleId, (float)curve.Log2ViewScale);

            // 深度はシーンが既に書き込んだものと同じ符号化でなければ比較が成立しないので、
            // far平面を広げる「前」の行列をシェーダーへ渡します。GL.GetGPUProjectionMatrixを
            // 通すのは、reversed-Z等のプラットフォーム規約をTransformWorldToHClipと揃えるためです。
            //
            // 第2引数(renderIntoTexture)は固定falseにせずSystemInfo.graphicsUVStartsAtTopを渡します。
            // URP自身はこれをCameraData.IsCameraProjectionMatrixFlipped()相当の
            // 「graphicsUVStartsAtTop && オフスクリーンRTへ描画しているか」で決めており、
            // Scene ViewはEditor内部で常にRT裏付けのGUIViewへ合成されるため後者は実質true固定、
            // 残るプラットフォーム依存要素はgraphicsUVStartsAtTopだけです。ここは深度のz/wにしか
            // 使わずY反転の影響を受けないため実害はありませんが、_ClipVP側と条件を揃えておきます。
            material.SetMatrix(
                BoundaryDepthVPId,
                GL.GetGPUProjectionMatrix(camera.projectionMatrix, SystemInfo.graphicsUVStartsAtTop) *
                worldToCamera);

            // 立方体の隅はカメラから最大 √3×10000m ≈ 17.3km 離れるため、標準Scene Viewの
            // far clip（10000m）のままでは角から順に頂点段のクリップで欠け、立方体の外へ出ると
            // 面が丸ごと消えます（辺はGUI座標＋クリップ面無視の投影なので残り、「線だけ見える」
            // 状態になっていました）。頂点段のクリップだけを外すため、far平面を伸ばした投影から
            // 作ったview-projectionを_ClipVPとして渡します。x/w・y/wはfar平面に依存しないので、
            // 画面上の形は変わりません。
            //
            // GL.PushMatrix/GL.LoadProjectionMatrixでは効きません。URPのTransformWorldToHClipは
            // unity_MatrixVPというSRPがカメラごとに設定するグローバル変数を参照しますが、
            // GL.LoadProjectionMatrixが書き換えるのはglstate_matrix_projection（別変数）だけで、
            // unity_MatrixVPには一切反映されないためです。
            //
            // 第2引数(renderIntoTexture)は_DepthVPと同じ理由でSystemInfo.graphicsUVStartsAtTopを
            // 渡します。ここはXY成分がそのまま画面上の位置になるため、固定falseのままだと
            // graphicsUVStartsAtTop=trueな環境（Windows/D3D等）でY行が反転せず、面だけが辺に対して
            // 縦方向にズレて見える不具合になっていました（実機で確認済み）。
            material.SetMatrix(
                BoundaryClipVPId,
                GL.GetGPUProjectionMatrix(
                    CreateBoundaryFaceProjection(camera, truePosition, radial, in curve),
                    SystemInfo.graphicsUVStartsAtTop) *
                worldToCamera);

            for (int i = 0; i < BoundaryFaces.GetLength(0); i++)
            {
                Color faceColor = GetGridPlaneColor(state, BoundaryFaces[i, 4]);
                faceColor.a = BoundaryFaceOpacity;
                if (faceColor.a <= 0.0f)
                {
                    continue;
                }

                material.SetColor(BoundaryColorId, faceColor);
                material.SetPass(0);
                Graphics.DrawMeshNow(mesh, Matrix4x4.identity, i);
            }
        }

        /// <summary>
        /// 境界キューブ描画で使う「真の」カメラ位置を求めます。
        /// </summary>
        /// <remarks>
        /// 物理ピボットが原点付近へピン留めされている間、<c>camera.transform.position</c>は
        /// 実際の論理位置と無関係な仮の値になります。境界キューブは絶対原点±安全域に固定された
        /// 頂点で描くため、これをそのまま使うと「安全域の外にいるのに、境界キューブは常に
        /// カメラのすぐ近くにある」ように描かれます（安全域の外にいるのに安全域の内側が
        /// 表示される不具合。実機で確認済み）。グリッド・ラベル描画
        /// (<see cref="TryTransformCameraRelativePoint"/>)が既にそうしているのと同じく、
        /// 固定小数点の正本(<paramref name="radialCameraPosition"/>、呼び出し元で解決済み)から
        /// 導出した値を優先する。標準モード、または値がfloatで表現できない場合は
        /// <c>camera.transform.position</c>へフォールバックする（後者は安全側の妥協であり、
        /// 表現できないほど遠い位置では境界キューブの正確さより例外を出さないことを優先する）。
        /// </remarks>
        internal static Vector3 ResolveTrueBoundaryCameraPosition(
            Camera camera, bool radial, in LogicalPosition3 radialCameraPosition)
        {
            Vector3 truePosition = camera.transform.position;
            if (!radial)
            {
                return truePosition;
            }

            if (radialCameraPosition.TryToFloat3(out float3 renderRelative))
            {
                var candidate = new Vector3(
                    renderRelative.x, renderRelative.y, renderRelative.z);

                if (IsFinite(candidate))
                {
                    truePosition = candidate;
                }
            }

            return truePosition;
        }

        /// <summary>
        /// 真のカメラ位置(<paramref name="truePosition"/>)を原点とするworldToCamera行列を
        /// 組みます（境界キューブの面・辺で共通、<see cref="RadialObserverCulling.BuildBoxCullingMatrix"/>
        /// と同じ式。前方=-Zへの反転が必要な理由も同メソッドのコメント参照）。
        /// </summary>
        private static Matrix4x4 BuildTrueWorldToCameraMatrix(Vector3 truePosition, Quaternion rotation)
        {
            return Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) *
                Matrix4x4.TRS(truePosition, rotation, Vector3.one).inverse;
        }

        /// <summary>
        /// 境界キューブの隅を、面（シェーダー頂点段）と同じ規則でワープします。実際に
        /// ワープされるオブジェクトと同じ見かけの位置になるようにするためです。
        /// </summary>
        /// <remarks>
        /// ワープに失敗した場合は元の位置のまま返します（隠しすぎない側に倒す方針。
        /// かつての<c>TryGetOcclusionDepth</c>と同じフォールバック方針）。
        /// </remarks>
        internal static Vector3 WarpBoundaryCorner(Vector3 corner, Vector3 truePosition, in RadialSettings curve)
        {
            Vector3 relative = corner - truePosition;
            if (LogicalVector3.TryFromFloat3(
                    new float3(relative.x, relative.y, relative.z), out LogicalVector3 logicalRelative) &&
                curve.TryMap(logicalRelative, out float3 mapped))
            {
                return truePosition + new Vector3(mapped.x, mapped.y, mapped.z);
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
        private static Matrix4x4 CreateBoundaryFaceProjection(
            Camera camera, Vector3 truePosition, bool radial, in RadialSettings curve)
        {
            Matrix4x4 projection = camera.projectionMatrix;
            float near = camera.nearClipPlane;
            float far = GetRequiredBoundaryFarClip(camera, truePosition, radial, in curve);
            if (!float.IsFinite(far) || far <= camera.farClipPlane || far <= near)
            {
                return projection;
            }

            if (camera.orthographic)
            {
                projection.m22 = -2.0f / (far - near);
                projection.m23 = -(far + near) / (far - near);
            }
            else
            {
                projection.m22 = -(far + near) / (far - near);
                projection.m23 = -(2.0f * far * near) / (far - near);
            }

            return projection;
        }

        /// <summary>
        /// 真のカメラ位置(<paramref name="truePosition"/>、ピン留めの影響を受けない)から
        /// 境界キューブの最も遠い隅までの距離に余裕を足して返します。
        /// </summary>
        /// <remarks>
        /// 対数モードでは頂点シェーダーが8隅をワープしてから<c>_ClipVP</c>を適用するため、
        /// ここでも<see cref="WarpBoundaryCorner"/>でワープした後の隅で距離を測ります
        /// （ワープ後は通常大幅に近くなりますが、退化ケースでも安全側を保つため実測します）。
        /// 標準モードは無変換のまま（<see cref="ResolveTrueBoundaryCameraPosition"/>と同じ分岐）。
        /// </remarks>
        private static float GetRequiredBoundaryFarClip(
            Camera camera, Vector3 truePosition, bool radial, in RadialSettings curve)
        {
            FillBoundaryCorners(BoundaryCornerBuffer);
            float maximumDistance = 0.0f;
            for (int i = 0; i < BoundaryCornerBuffer.Length; i++)
            {
                Vector3 corner = radial
                    ? WarpBoundaryCorner(BoundaryCornerBuffer[i], truePosition, in curve)
                    : BoundaryCornerBuffer[i];
                maximumDistance = Mathf.Max(maximumDistance, Vector3.Distance(truePosition, corner));
            }

            return (maximumDistance * 1.01f) + camera.nearClipPlane;
        }

        /// <summary>
        /// 面の法線軸以外の2軸だけを<see cref="BoundaryFaceOverlapMargin"/>分だけ中心から
        /// さらに外側へ押し出します。法線軸はそのまま（面は自分の平面上にとどまる）なので、
        /// 面自体が反対側へ突き出ることはなく、隣接面との境界だけがわずかに重なります。
        /// </summary>
        private static Vector3 ExpandBoundaryFaceVertex(Vector3 corner, int normalAxis)
        {
            for (int axis = 0; axis < 3; axis++)
            {
                if (axis == normalAxis)
                {
                    continue;
                }

                corner[axis] += Mathf.Sign(corner[axis]) * BoundaryFaceOverlapMargin;
            }

            return corner;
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

            var corners = new Vector3[8];
            FillBoundaryCorners(corners);

            int faceCount = BoundaryFaces.GetLength(0);
            var vertices = new Vector3[faceCount * 4];
            for (int i = 0; i < faceCount; i++)
            {
                int normalAxis = BoundaryFaces[i, 4];
                for (int corner = 0; corner < 4; corner++)
                {
                    vertices[(i * 4) + corner] =
                        ExpandBoundaryFaceVertex(corners[BoundaryFaces[i, corner]], normalAxis);
                }
            }

            s_BoundaryFaceMesh.Clear();
            s_BoundaryFaceMesh.subMeshCount = faceCount;
            s_BoundaryFaceMesh.vertices = vertices;
            for (int i = 0; i < faceCount; i++)
            {
                int b = i * 4;
                s_BoundaryFaceMesh.SetTriangles(
                    new[] { b, b + 1, b + 2, b, b + 2, b + 3 }, i);
            }

            // Cull Offの単色描画なので法線・UVは不要です。バウンズだけは実サイズ+重なりマージン分へ
            // 広げて、カメラが立方体の内側にいるときにカリングで消えないようにします。
            s_BoundaryFaceMesh.bounds = new Bounds(
                Vector3.zero, Vector3.one * ((FloatLimit + BoundaryFaceOverlapMargin) * 2.0f));
            s_BoundaryFaceMeshLimit = FloatLimit;
            return s_BoundaryFaceMesh;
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
        /// 境界キューブの12辺と原点3軸を描きます。辺は1pxのヘアラインで対象を着色しないため、
        /// 面と違いGUI座標＋CPU側スクリーン空間オクルージョン（遮蔽されたら50%アルファ）の
        /// ままで十分です。これは固定グリッド線と同じ慣習です。カメラ基準・ワープは面と
        /// 同じ規則（<see cref="ResolveTrueBoundaryCameraPosition"/>/<see cref="WarpBoundaryCorner"/>参照）。
        /// </summary>
        private static void DrawBoundaryCubeEdges(
            SceneView sceneView, OmniViewState state, bool radial, in RadialSettings curve,
            in LogicalPosition3 radialCameraPosition)
        {
            Camera camera = sceneView.camera;
            Vector3 truePosition = ResolveTrueBoundaryCameraPosition(camera, radial, in radialCameraPosition);
            Matrix4x4 worldToCamera = BuildTrueWorldToCameraMatrix(truePosition, camera.transform.rotation);

            var corners = new Vector3[8];
            FillBoundaryCorners(corners);

            for (int i = 0; i < BoundaryEdges.GetLength(0); i++)
            {
                int varyingAxis = i / 4;
                DrawBoundaryEdge(
                    sceneView,
                    corners[BoundaryEdges[i, 0]],
                    corners[BoundaryEdges[i, 1]],
                    GetBoundaryEdgeColor(state, varyingAxis),
                    BoundaryLineWidth,
                    radial,
                    in curve,
                    truePosition,
                    worldToCamera);
            }

            DrawCoordinateAxes(sceneView, state, radial, in radialCameraPosition);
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
            Vector3 worldA,
            Vector3 worldB,
            Color color,
            float width,
            bool radial,
            in RadialSettings curve,
            Vector3 truePosition,
            Matrix4x4 worldToCamera)
        {
            Camera camera = sceneView.camera;
            Rect guiRect = new Rect(0.0f, 0.0f, camera.pixelWidth, camera.pixelHeight);

            if (radial)
            {
                worldA = WarpBoundaryCorner(worldA, truePosition, in curve);
                worldB = WarpBoundaryCorner(worldB, truePosition, in curve);
            }

            if (!TryClipSegmentToFrontHemisphere(worldToCamera, worldA, worldB, out worldA, out worldB))
            {
                return;
            }

            float depthA = -worldToCamera.MultiplyPoint3x4(worldA).z;
            float depthB = -worldToCamera.MultiplyPoint3x4(worldB).z;
            if (!float.IsFinite(depthA) || !float.IsFinite(depthB) ||
                depthA <= 0.0001f || depthB <= 0.0001f)
            {
                return;
            }

            if (!TryProjectPointIgnoringClipPlanes(
                    worldToCamera, camera.projectionMatrix, guiRect, worldA, out Vector2 guiA) ||
                !TryProjectPointIgnoringClipPlanes(
                    worldToCamera, camera.projectionMatrix, guiRect, worldB, out Vector2 guiB))
            {
                return;
            }

            DrawGuiSegment(guiRect, guiA, guiB, depthA, depthB, color, width, true);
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
        /// カメラ基準は<see cref="ResolveTrueGridCameraPosition"/>参照。
        /// </summary>
        private static void DrawCoordinateAxes(
            SceneView sceneView, OmniViewState state, bool radial, in LogicalPosition3 radialCameraPosition)
        {
            if (!ResolveTrueGridCameraPosition(sceneView, radial, in radialCameraPosition, out LogicalPosition3 cameraPosition) ||
                !TryGetGridLimit(out LogicalScalar limit, out LogicalScalar negativeLimit) ||
                !TryGetGridBaseScale(state?.GridScaleExponent ?? 0, out LogicalScalar baseScale))
            {
                return;
            }
            for (int axis = 0; axis < 3; axis++)
            {
                int coordinateAxis = axis == 0 ? 1 : 0;
                int fixedAxis = 3 - axis - coordinateAxis;
                Color color = GetAxisColor(axis);
                if (TryCreateCameraLocalLogicalLine(
                        cameraPosition,
                        axis,
                        coordinateAxis,
                        LogicalScalar.Zero,
                        fixedAxis,
                        out LogicalPosition3 lineStart,
                        out LogicalPosition3 lineEnd))
                {
                    DrawProjectedLogicalInfiniteLine(
                        sceneView, cameraPosition, lineStart, lineEnd, color, AxisLineWidth, true);
                }

                DrawLogicalAxisEndpoint(
                    sceneView, cameraPosition, CreateLogicalAxisPoint(axis, negativeLimit), color);
                DrawLogicalAxisEndpoint(
                    sceneView, cameraPosition, CreateLogicalAxisPoint(axis, limit), color);
            }
            LogicalScalar labelStep = baseScale;
            for (int i = 0; i < 3 && TryMultiplyByTen(labelStep, out LogicalScalar next); i++) labelStep = next;
            DrawFixedAxisLabels(sceneView, cameraPosition, negativeLimit, limit, labelStep);
        }

        private static void DrawFixedAxisLabels(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in LogicalScalar negativeLimit,
            in LogicalScalar limit,
            in LogicalScalar step)
        {
            const int halfCount = (MaximumGridLinesPerAxis - 1) / 2;
            Rect guiRect = new Rect(
                0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight);
            for (int axis = 0; axis < 3; axis++)
            {
                if (!TryGetCameraCoordinate(cameraPosition, axis, out LogicalScalar cameraCoordinate) ||
                    !TryGetGridIndex(cameraCoordinate, step, out LogicalScalar centerIndex))
                {
                    continue;
                }

                for (int offset = -halfCount; offset <= halfCount; offset++)
                {
                    if (!TryGetGridLineIndex(
                            centerIndex, offset, LogicalScalar.One, out LogicalScalar index) ||
                        !TryCreateGridCoordinate(index, step, out LogicalScalar value) ||
                        value < negativeLimit || value > limit)
                    {
                        continue;
                    }

                    LogicalPosition3 point = CreateLogicalAxisPoint(axis, value);
                    if (TryProjectLogicalPoint(
                            sceneView, cameraPosition, point, out Vector2 gui, out float depth))
                    {
                        DrawGuiLabel(
                            guiRect, gui, depth, FormatAxisLabel(value), GetAxisColor(axis));
                    }
                }
            }
        }
        private static void DrawLogicalAxisEndpoint(SceneView sceneView, in LogicalPosition3 cameraPosition, in LogicalPosition3 logical, Color color)
        {
            if (TryProjectLogicalPoint(sceneView, cameraPosition, logical, out Vector2 gui, out float depth)) DrawHollowCircle(gui, depth, color);
        }

        /// <summary>グリッド線の既定色を、線が平行な軸ごとに返します。</summary>
        /// <remarks>
        /// R(255,127,127)/G(95,191,95)/B(127,127,255)という彩度を落とした配色は、
        /// <see cref="DefaultGridStrength"/>が1.0（主線が完全不透明）でも主張しすぎないための
        /// 組み合わせです。<see cref="OmniViewState"/>側の既定値もここを唯一の正本として参照します。
        /// </remarks>
        internal static Color GetDefaultGridAxisColor(int axis) => axis switch
        {
            0 => new Color(255.0f / 255.0f, 127.0f / 255.0f, 127.0f / 255.0f, 1.0f),
            1 => new Color(95.0f / 255.0f, 191.0f / 255.0f, 95.0f / 255.0f, 1.0f),
            _ => new Color(127.0f / 255.0f, 127.0f / 255.0f, 255.0f / 255.0f, 1.0f),
        };

        /// <summary>グリッド線の既定の不透明度です。</summary>
        internal const float DefaultGridStrength = 1.0f;

        /// <summary>状態から、指定方向のグリッド描画色（アルファ反映済み）を作ります。</summary>
        internal static Color GetGridAxisColor(OmniViewState state, int axis)
        {
            Color color = state == null
                ? GetDefaultGridAxisColor(axis)
                : axis switch
                {
                    0 => state.GridXAxisColor,
                    1 => state.GridYAxisColor,
                    _ => state.GridZAxisColor,
                };

            float strength = state == null
                ? DefaultGridStrength
                : axis switch
                {
                    0 => state.GridXAxisStrength,
                    1 => state.GridYAxisStrength,
                    _ => state.GridZAxisStrength,
                };
            color.a = Mathf.Clamp01(strength);
            return color;
        }

        /// <summary>
        /// グリッド・軸・数値専用の論理カメラ位置をScene Viewの物理Transformから作ります。
        /// Radial RenderContextを参照しないため、標準・対数で同じ投影基準になります。
        /// </summary>
        internal static bool TryResolveGridCameraPosition(
            SceneView sceneView, out LogicalPosition3 cameraPosition)
        {
            cameraPosition = LogicalPosition3.Zero;
            return sceneView != null && sceneView.camera != null &&
                TryCreateGridCameraPosition(sceneView.camera.transform.position, out cameraPosition);
        }

        /// <summary>
        /// グリッド・座標軸専用の「真の」カメラ位置を求めます。
        /// </summary>
        /// <remarks>
        /// <see cref="ResolveTrueBoundaryCameraPosition"/>のLogicalPosition3版・同じ規則です。
        /// 物理ピボットが原点付近へピン留めされている間、<see cref="TryResolveGridCameraPosition"/>
        /// （物理Transform基準）は実際の論理位置と無関係な値になります。境界キューブの面は
        /// 既に<paramref name="radialCameraPosition"/>（固定小数点の正本から導出済み）を基準に
        /// 描かれているため、グリッド・座標軸だけ物理基準のままだと、同じ画面に「面はここ、
        /// グリッド・軸は別の場所」という分裂した表示になります（実機で確認済みの不具合）。
        /// 対数(Radial)モードでは正本を優先し、標準モードまたは対数が使えない場合だけ
        /// 物理Transform基準へフォールバックします。
        /// </remarks>
        internal static bool ResolveTrueGridCameraPosition(
            SceneView sceneView, bool radial, in LogicalPosition3 radialCameraPosition,
            out LogicalPosition3 cameraPosition)
        {
            if (radial)
            {
                cameraPosition = radialCameraPosition;
                return true;
            }

            return TryResolveGridCameraPosition(sceneView, out cameraPosition);
        }

        /// <summary>
        /// Unity座標を、グリッド・軸・選択輪郭が共通で使う論理位置へ変換します。
        /// </summary>

        internal static bool TryCreateGridCameraPosition(
            Vector3 unityPosition, out LogicalPosition3 cameraPosition)
        {
            return LogicalPosition3.TryFromFloat3(
                new float3(unityPosition.x, unityPosition.y, unityPosition.z),
                out cameraPosition);

        }
        internal static bool TryResolveRadialCameraPosition(
            SceneView sceneView,
            OmniViewState state,
            in SceneViewLogicalRenderContext context,
            out LogicalPosition3 cameraPosition)
        {
            return LogicalWarpCameraSelection.TryResolveEffectiveRadialCenter(
                state,sceneView,in context,out cameraPosition);
        }

        /// <summary>論理固定小数点を、カメラ相対のfloat描画境界で投影します。</summary>
        private static bool TryProjectLogicalPoint(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in LogicalPosition3 logical,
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
                    sceneView.camera.projectionMatrix,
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
        private static void DrawProjectedLogicalBoundedLine(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in LogicalPosition3 start,
            in LogicalPosition3 end,
            Color color,
            float width,
            bool applyOcclusion)
        {
            if (!TryProjectLogicalBoundedLine(
                    sceneView, cameraPosition, start, end,
                    out Vector2 guiA, out Vector2 guiB, out float depthA, out float depthB))
            {
                return;
            }

            DrawGuiSegment(
                new Rect(0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight),
                guiA, guiB, depthA, depthB, color, width, applyOcclusion);
        }

        private static bool TryProjectLogicalBoundedLine(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in LogicalPosition3 start,
            in LogicalPosition3 end,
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
            Matrix4x4 projection = sceneView.camera.projectionMatrix;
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

        private static void DrawProjectedLogicalInfiniteLine(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in LogicalPosition3 start,
            in LogicalPosition3 end,
            Color color,
            float width,
            bool applyOcclusion)
        {
            if (!TryProjectLogicalInfiniteLine(
                    sceneView, cameraPosition, start, end,
                    out Vector2 guiA, out Vector2 guiB, out float depthA, out float depthB))
            {
                return;
            }

            DrawGuiSegment(
                new Rect(0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight),
                guiA, guiB, depthA, depthB, color, width, applyOcclusion);
        }

        private static bool TryProjectLogicalInfiniteLine(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in LogicalPosition3 start,
            in LogicalPosition3 end,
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
                sceneView.camera.projectionMatrix,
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
            in LogicalPosition3 logical,
            in LogicalPosition3 cameraPosition,
            out float3 delta,
            out bool saturated)
        {
            saturated = false;
            if (LogicalPosition3.TryDifference(logical, cameraPosition, out LogicalVector3 difference))
            {
                return TryConvertLogicalVectorForGui(difference, out delta, out saturated);
            }

            // 差分自体がLogical幅を超える場合も、絶対floatへ戻さずraw差分から方向だけを作ります。
            BigInteger x = RawToBigInteger(logical.Value.X.Raw) - RawToBigInteger(cameraPosition.Value.X.Raw);
            BigInteger y = RawToBigInteger(logical.Value.Y.Raw) - RawToBigInteger(cameraPosition.Value.Y.Raw);
            BigInteger z = RawToBigInteger(logical.Value.Z.Raw) - RawToBigInteger(cameraPosition.Value.Z.Raw);
            saturated = true;
            return TryCreateSaturatedGuiDirection(x, y, z, out delta);
        }

        private static bool TryConvertLogicalVectorForGui(
            in LogicalVector3 logical,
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
                !TryProjectCameraSpacePoint(camera.projectionMatrix, guiRect, cameraPoint, out gui))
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
        /// <see cref="DrawGuiLineIntervals"/> の1区間ぶんと同じ処理です。オクルージョン分割を
        /// 伴わない描画（選択輪郭など）はこちらを使います。呼び出し側が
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
        /// 境界キューブの辺の色を返します。辺が伸びる軸（<paramref name="varyingAxis"/>）
        /// 以外の2軸の面色を加算し、不透明（アルファ1.0）にします。既定の軸色（赤/緑/青）
        /// なら、X方向の辺=緑+青=シアン、Y方向の辺=赤+青=マゼンタ、Z方向の辺=赤+緑=黄、
        /// になります。
        /// </summary>
        internal static Color GetBoundaryEdgeColor(OmniViewState state, int varyingAxis)
        {
            int axisA = (varyingAxis + 1) % 3;
            int axisB = (varyingAxis + 2) % 3;
            Color colorA = GetGridPlaneColor(state, axisA);
            Color colorB = GetGridPlaneColor(state, axisB);
            return new Color(
                Mathf.Clamp01(colorA.r + colorB.r),
                Mathf.Clamp01(colorA.g + colorB.g),
                Mathf.Clamp01(colorA.b + colorB.b),
                1.0f);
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
            LineIntervals.Clear();
            LineIntervals.Add(new LineInterval(0.0f, 1.0f));
            OccludedLineIntervals.Clear();
            if (applyOcclusion)
            {
                for (int i = 0; i < ScreenOccluders.Count; i++)
                {
                    ScreenOccluder occluder = ScreenOccluders[i];
                    if (!TryGetSegmentRectInterval(occluder.Rect, guiA, guiB, out float enter, out float exit))
                    {
                        continue;
                    }

                    float midpointDepth = Mathf.Lerp(depthA, depthB, (enter + exit) * 0.5f);
                    if (IsOccluderInFront(occluder.CenterDepth, midpointDepth))
                    {
                        AddOccludedLineInterval(enter, exit);
                    }
                }
            }

            for (int i = 0; i < OccludedLineIntervals.Count; i++)
            {
                LineInterval interval = OccludedLineIntervals[i];
                SubtractLineInterval(interval.Start, interval.End);
            }

            DrawGuiLineIntervals(guiRect, guiA, guiB, color, width, LineIntervals);
            DrawGuiLineIntervals(
                guiRect,
                guiA,
                guiB,
                GetOverlayColor(color, true),
                width,
                OccludedLineIntervals);
        }

        /// <summary>
        /// Boundsと重なり、手前にある線分区間を重複なしで記録します。
        /// 複数Rendererに覆われても半透明度が累積しないよう、重複区間は一つに統合します。
        /// </summary>
        private static void AddOccludedLineInterval(float start, float end)
        {
            start = Mathf.Clamp01(start);
            end = Mathf.Clamp01(end);
            if (end <= start)
            {
                return;
            }

            for (int i = 0; i < OccludedLineIntervals.Count; i++)
            {
                LineInterval current = OccludedLineIntervals[i];
                if (end < current.Start)
                {
                    OccludedLineIntervals.Insert(i, new LineInterval(start, end));
                    return;
                }

                if (start > current.End)
                {
                    continue;
                }

                start = Mathf.Min(start, current.Start);
                end = Mathf.Max(end, current.End);
                OccludedLineIntervals.RemoveAt(i);
                i--;
            }

            OccludedLineIntervals.Add(new LineInterval(start, end));
        }

        private static void DrawGuiLineIntervals(
            Rect guiRect,
            Vector2 guiA,
            Vector2 guiB,
            Color color,
            float width,
            List<LineInterval> intervals)
        {
            Color previous = Handles.color;
            Handles.color = color;
            for (int i = 0; i < intervals.Count; i++)
            {
                LineInterval interval = intervals[i];
                Vector2 a = Vector2.Lerp(guiA, guiB, interval.Start);
                Vector2 b = Vector2.Lerp(guiA, guiB, interval.End);
                if (!TryClipGuiSegmentToRect(guiRect, ref a, ref b))
                {
                    continue;
                }

                GuiLineBuffer[0] = a;
                GuiLineBuffer[1] = b;
                Handles.DrawAAPolyLine(width, GuiLineBuffer);
            }

            Handles.color = previous;
        }

        /// <summary>Boundsの前後関係を示すときだけ、オーバーレイを固定の半透明度にします。</summary>
        internal static Color GetOverlayColor(Color color, bool occluded)
        {
            color.a *= occluded ? OccludedOverlayAlpha : 1.0f;
            return color;
        }

        private static void SubtractLineInterval(float start, float end)
        {
            LineIntervalScratch.Clear();
            for (int i = 0; i < LineIntervals.Count; i++)
            {
                LineInterval current = LineIntervals[i];
                if (end <= current.Start || start >= current.End)
                {
                    LineIntervalScratch.Add(current);
                    continue;
                }

                if (start > current.Start)
                {
                    LineIntervalScratch.Add(new LineInterval(current.Start, Mathf.Min(start, current.End)));
                }

                if (end < current.End)
                {
                    LineIntervalScratch.Add(new LineInterval(Mathf.Max(end, current.Start), current.End));
                }
            }

            LineIntervals.Clear();
            LineIntervals.AddRange(LineIntervalScratch);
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

        private static bool TryProjectWorldPoint(
            Camera camera, Rect guiRect, Vector3 world, out Vector2 gui, out float depth)
        {
            gui = Vector2.zero;
            depth = 0.0f;
            if (camera == null)
            {
                return false;
            }

            depth = -camera.worldToCameraMatrix.MultiplyPoint3x4(world).z;
            return depth > 0.0001f && float.IsFinite(depth) &&
                TryProjectPointIgnoringClipPlanes(
                    camera.worldToCameraMatrix, camera.projectionMatrix, guiRect, world, out gui);
        }

        private static void DrawGuiLabel(Rect guiRect, Vector2 position, float depth, string text, Color color)
        {
            s_MeterLabelStyle ??= new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleLeft,
            };
            Vector2 size = s_MeterLabelStyle.CalcSize(new GUIContent(text));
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

            Color previous = s_MeterLabelStyle.normal.textColor;
            Color visibleColor = GetOverlayColor(color, IsOccluded(labelRect.center, depth));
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
                    text,
                    s_MeterLabelStyle);
            }

            s_MeterLabelStyle.normal.textColor = visibleColor;
            GUI.Label(labelRect, text, s_MeterLabelStyle);
            s_MeterLabelStyle.normal.textColor = previous;
            LabelRects.Add(labelRect);
        }

        private static bool IsOccluded(Vector2 point, float depth)
        {
            for (int i = 0; i < ScreenOccluders.Count; i++)
            {
                ScreenOccluder occluder = ScreenOccluders[i];
                if (IsOccluderInFront(occluder.CenterDepth, depth) && occluder.Rect.Contains(point))
                {
                    return true;
                }
            }

            return false;
        }

        private static void DrawHollowCircle(Vector2 center, float depth, Color color)
        {
            Color previous = Handles.color;
            Handles.color = GetOverlayColor(color, IsOccluded(center, depth));
            for (int i = 0; i <= AxisEndpointSegments; i++)
            {
                float angle = (Mathf.PI * 2.0f * i) / AxisEndpointSegments;
                CircleBuffer[i] = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * AxisEndpointRadiusPixels;
            }

            Handles.DrawAAPolyLine(AxisLineWidth, CircleBuffer);
            Handles.color = previous;
        }

        private static LogicalPosition3 CreateLogicalAxisPoint(int axis, in LogicalScalar value) => axis switch
        {
            0 => new LogicalPosition3(new LogicalVector3(value, LogicalScalar.Zero, LogicalScalar.Zero)),
            1 => new LogicalPosition3(new LogicalVector3(LogicalScalar.Zero, value, LogicalScalar.Zero)),
            _ => new LogicalPosition3(new LogicalVector3(LogicalScalar.Zero, LogicalScalar.Zero, value)),
        };

        private static Color GetAxisColor(int axis) => axis switch
        {
            0 => Color.red,
            1 => Color.green,
            _ => Color.blue,
        };

        private static string FormatAxisLabel(in LogicalScalar value)
        {
            return value.ToString();
        }
        private static void BuildScreenOccluders(
            SceneView sceneView,
            Rect guiRect,
            bool radial,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve)
        {
            ScreenOccluders.Clear();
            Renderer[] renderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if(renderer==null||!renderer.enabled||
                    RadialGlobalRenderSystem.IsWarpExcluded(renderer))
                {
                    continue;
                }

                bool hiddenByProxy=LogicalRenderProxyRegistry.TryGetLastResult(
                    renderer,out LogicalPhysicalSafetyResult lastSafety)&&!lastSafety.IsSafe;
                if(renderer.forceRenderingOff&&!hiddenByProxy)
                {
                    continue;
                }

                if(!LogicalRenderProxyRegistry.TryGetLocalBounds(
                        renderer,out Bounds localBounds)||
                    !LogicalRenderPose.TryResolve(renderer.transform,out LogicalRenderPose pose))
                {
                    continue;
                }

                if(radial&&TryBuildLogicalOccluder(
                    sceneView,guiRect,in pose,in localBounds,cameraPosition,curve,
                    out ScreenOccluder logicalOccluder))
                {
                    ScreenOccluders.Add(logicalOccluder);
                    continue;
                }

                LogicalPhysicalSafetyResult safety=LogicalPhysicalSafety.Evaluate(
                    in pose,in localBounds);
                if(safety.IsSafe&&TryCreateUnityBounds(
                        in safety,out Bounds unityBounds)&&
                    TryBuildUnityOccluder(
                        sceneView,guiRect,unityBounds,out ScreenOccluder unityOccluder))
                {
                    ScreenOccluders.Add(unityOccluder);
                }
            }
        }

        private static bool TryCreateUnityBounds(
            in LogicalPhysicalSafetyResult safety,
            out Bounds bounds)
        {
            float3 center = (safety.Minimum + safety.Maximum) * 0.5f;
            float3 size = safety.Maximum - safety.Minimum;
            bounds = new Bounds(
                new Vector3(center.x, center.y, center.z),
                new Vector3(size.x, size.y, size.z));
            return IsFinite(bounds.center) && IsFinite(bounds.extents);
        }
        private static bool TryBuildUnityOccluder(
            SceneView sceneView, Rect guiRect, Bounds bounds, out ScreenOccluder occluder)
        {
            occluder = default;
            if (!TryProjectWorldPoint(sceneView.camera, guiRect, bounds.center, out _, out float centerDepth))
            {
                return false;
            }

            bool hasPoint = false;
            Vector2 min = new(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 max = new(float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < 8; i++)
            {
                Vector3 point = bounds.center + Vector3.Scale(bounds.extents, new Vector3(
                    (i & 1) == 0 ? -1.0f : 1.0f,
                    (i & 2) == 0 ? -1.0f : 1.0f,
                    (i & 4) == 0 ? -1.0f : 1.0f));
                AddOccluderPoint(sceneView.camera, guiRect, point, ref hasPoint, ref min, ref max);
            }

            return TryCreateOccluder(guiRect, hasPoint, min, max, centerDepth, out occluder);
        }

        private static bool TryBuildLogicalOccluder(
            SceneView sceneView,
            Rect guiRect,
            in LogicalRenderPose pose,
            in Bounds bounds,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            out ScreenOccluder occluder)
        {
            occluder = default;
            if (!TryMapLogicalRendererPoint(
                    bounds.center,
                    in pose,
                    cameraPosition,
                    sceneView.camera.transform.position,
                    curve,
                    out Vector3 centerWorld) ||
                !TryProjectWorldPoint(sceneView.camera, guiRect, centerWorld, out _, out float centerDepth))
            {
                return false;
            }

            bool hasPoint = false;
            Vector2 min = new(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 max = new(float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < 8; i++)
            {
                Vector3 rendererPoint = bounds.center + Vector3.Scale(bounds.extents, new Vector3(
                    (i & 1) == 0 ? -1.0f : 1.0f,
                    (i & 2) == 0 ? -1.0f : 1.0f,
                    (i & 4) == 0 ? -1.0f : 1.0f));
                if (!TryMapLogicalRendererPoint(
                        rendererPoint,
                        in pose,
                        cameraPosition,
                        sceneView.camera.transform.position,
                        curve,
                        out Vector3 worldPoint))
                {
                    continue;
                }

                AddOccluderPoint(sceneView.camera, guiRect, worldPoint, ref hasPoint, ref min, ref max);
            }

            return TryCreateOccluder(guiRect, hasPoint, min, max, centerDepth, out occluder);
        }

        /// <summary>
        /// LogicalTransform配下のRenderer局所点を、対数Scene Viewで使う表示ワールド座標へ写像します。
        /// </summary>
        private static bool TryMapLogicalRendererPoint(
            Vector3 rendererPoint,
            in LogicalRenderPose pose,
            in LogicalPosition3 cameraPosition,
            Vector3 physicalCameraPosition,
            in RadialSettings curve,
            out Vector3 worldPoint)
        {
            worldPoint = Vector3.zero;
            if (!pose.TryGetRelative(cameraPosition, out LogicalVector3 center) ||
                !LogicalVector3.TryFromFloat3(
                    new float3(rendererPoint.x, rendererPoint.y, rendererPoint.z),
                    out LogicalVector3 local) ||
                !LogicalMatrix3x3.TryMultiplyVector(pose.Basis, local, out LogicalVector3 localOffset) ||
                !LogicalVector3.TryAdd(center, localOffset, out LogicalVector3 relative) ||
                !curve.TryMap(relative, out float3 mapped))
            {
                return false;
            }

            worldPoint = physicalCameraPosition + new Vector3(mapped.x, mapped.y, mapped.z);
            return IsFinite(worldPoint);
        }
        private static void AddOccluderPoint(
            Camera camera,
            Rect guiRect,
            Vector3 world,
            ref bool hasPoint,
            ref Vector2 min,
            ref Vector2 max)
        {
            if (!TryProjectWorldPoint(camera, guiRect, world, out Vector2 gui, out _))
            {
                return;
            }

            hasPoint = true;
            min = Vector2.Min(min, gui);
            max = Vector2.Max(max, gui);
        }

        private static bool TryCreateOccluder(
            Rect guiRect,
            bool hasPoint,
            Vector2 min,
            Vector2 max,
            float centerDepth,
            out ScreenOccluder occluder)
        {
            occluder = default;
            if (!hasPoint || !float.IsFinite(centerDepth))
            {
                return false;
            }

            Rect rect = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            if (!rect.Overlaps(guiRect))
            {
                return false;
            }

            rect.xMin -= 1.0f;
            rect.xMax += 1.0f;
            rect.yMin -= 1.0f;
            rect.yMax += 1.0f;
            occluder = new ScreenOccluder(rect, centerDepth);
            return true;
        }

        /// <summary>
        /// 論理座標を、Logical差分からRadialのfloat描画座標へ一方向に写像します。
        /// </summary>
        internal static bool TryMapLogicalPoint(
            in LogicalPosition3 logicalPoint,
            in LogicalPosition3 cameraPosition,
            Vector3 physicalCameraPosition,
            in RadialSettings curve,
            out Vector3 mapped)
        {
            mapped = Vector3.zero;
            if (!LogicalPosition3.TryDifference(
                    logicalPoint, cameraPosition, out LogicalVector3 relative) ||
                !curve.TryMap(relative, out float3 radial))
            {
                return false;
            }

            mapped = physicalCameraPosition + new Vector3(radial.x, radial.y, radial.z);
            return IsFinite(mapped);
        }
        private static SceneViewWarpMode ResolveActiveMode()
        {
            SceneView sceneView = SceneView.lastActiveSceneView;
            OmniViewState state = sceneView != null
                ? OmniViewStateRegistry.GetOrCreate(sceneView)
                : null;
            return state != null ? state.SceneViewMode : SceneViewWarpMode.Unity;
        }

        private static bool HasLogicalOwner(Transform transform) =>
            transform != null && transform.GetComponentInParent<LogicalTransform>(true) != null;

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
