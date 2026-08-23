using System;
using System.Collections.Generic;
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
        /// <c>double</c> にも <see cref="LogicalScalar"/> の表現範囲にも収まります。
        /// </summary>
        internal const int MaximumGridLodExponent = 48;
        private const int MaximumGridLinesPerAxis = 201;
        /// <summary>
        /// 距離LODが使う、カメラから格子平面までの距離の下限（基準格子の刻み単位）です。
        /// 0だと平面が完全にedge-onになり距離モデルが発散するため、そこだけを防ぎます。
        /// </summary>
        private const double MinimumGridPlaneDistanceInSteps = 0.5;
        private const float CoarseGridStep = 1000.0f;
        internal const float AxisLabelStep = 1000.0f;
        private const float AxisLineWidth = 2.0f;
        private const float GridLineWidth = 1.0f;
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

        private static readonly float[] GridSteps = { 1.0f, 10.0f, 100.0f, 1000.0f };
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
        private static readonly List<double> RadialGraduationBuffer = new();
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
                if (!TryTransformCameraRelativePoint(
                        camera.worldToCameraMatrix, GetGridAxisDirection(fixedAxis),
                        out double3 cameraNormal) ||
                    !TryGetPlaneVanishingClipLine(
                        camera.projectionMatrix, cameraNormal, out double3 clipLine) ||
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

        /// <summary>座標軸番号に対応する単位方向ベクトルを返します。</summary>
        private static double3 GetGridAxisDirection(int axis)
        {
            if (axis == 0)
            {
                return new double3(1.0, 0.0, 0.0);
            }

            if (axis == 1)
            {
                return new double3(0.0, 1.0, 0.0);
            }

            return new double3(0.0, 0.0, 1.0);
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

        /// <summary>10進スケールを固定小数点の10倍・0.1倍反復だけで生成します。</summary>
        private static bool TryGetPowerOfTen(int exponent, out LogicalScalar result)
        {
            result = LogicalScalar.One;
            if (!LogicalScalar.TryFromDouble(10.0, out LogicalScalar ten) ||
                !LogicalScalar.TryFromDouble(0.1, out LogicalScalar tenth))
            {
                return false;
            }

            LogicalScalar factor = exponent >= 0 ? ten : tenth;
            int count = Math.Abs(exponent);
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
            result = LogicalScalar.Zero;
            return LogicalScalar.TryFromDouble(10.0, out LogicalScalar ten) &&
                LogicalScalar.TryMultiply(value, ten, out result);
        }

        /// <summary>
        /// 指定方向に平行な格子線を一族として描きます。
        /// <b>線1本ごとに距離でLODを決め、10の冪で間引きます。</b>
        /// </summary>
        /// <remarks>
        /// <para>
        /// 平行な2本の格子線の画面上の<b>最大</b>見かけ間隔は
        /// <c>spacing(b) = spacing(0) * a^2/(a^2+b^2)</c> になります
        /// （<c>a</c>＝カメラから格子平面までの距離、<c>b</c>＝カメラから線までの座標軸方向の
        /// ずれ）。距離の<b>2乗</b>で潰れるため、線族に単一のLODを当てる限り近傍か遠方の
        /// どちらかが必ず破綻します。そこで線ごとに必要LODを求め、10の冪の階層
        /// （<c>100の倍数 ⊂ 10の倍数 ⊂ 1の倍数</c>）から生き残る線を選びます。
        /// 階層が入れ子なので、LODが上がっても線は「消える」だけで「入れ替わり」ません。
        /// </para>
        /// <para>
        /// <c>spacing(0)</c> は <see cref="TryGetAnalyticBasePixelSpacing"/> が投影行列から
        /// 直接求める値そのものなので、線ごとに投影し直す必要はありません。レベル<c>k</c>の
        /// 線が許される索引範囲は <see cref="GetGridLevelIndexSpan"/> が閉じた式で返します。
        /// </para>
        /// <para>
        /// <b>格子線は水平線には到達しません。</b>必要レベルが <c>2*log10(距離)</c> で増えるのに
        /// 整数の10進位数は <c>log10(距離)</c> までしか増やせないためで、原点固定10進格子の
        /// 原理的な帰結です。この隙間は <see cref="DrawGridVanishingLines"/> が描く消失線が埋めます。
        /// </para>
        /// </remarks>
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
                !TryGetGridIndex(cameraCoordinate, step, out double centerIndex) ||
                !TryGetGridPlaneCoordinate(cameraPosition, fixedAxis, step, followCamera, out LogicalScalar planeCoordinate))
            {
                return;
            }

            double spacingRatio = 0.0;
            double planeDistance = 0.0;
            float basePixelSpacing = 0.0f;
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

            // 描ける最も細かい階層。10^k が見かけ間隔比 r を超えないと1本も許されません。
            int startLevel = CalculateGridLodExponent(basePixelSpacing, style.MinPixelSpacing);
            bool foundFinest = TryFindFinestGridLevel(
                spacingRatio, planeDistance, startLevel, out int finestLevel);
            if (!foundFinest)
            {
                // 代表ペア(centerIndex, centerIndex+1)1組だけを投影する近似モデル
                // （このメソッドの先頭コメント参照）は、視野角次第でbasePixelSpacingの測定自体は
                // 成功する(measured==true)のに、全階層でexcessが0以下となり実質的に破綻することが
                // あります。放置するとDrawGridLevel側で「1本も許されなければ0本」という結果になり、
                // major/minorの区別より手前でファミリー全体が無音で消えます（視点を右へ回すと
                // 太い主線も含めてグリッドが突然全消えする不具合の原因）。
                // 測定失敗(measured==false)とまったく同じ扱いにして、間引かず等間隔で描く
                // フォールバックへ合流させます。
                DrawUnthinnedGridLevel(sceneView, cameraPosition, negativeLimit, limit, step,
                    directionAxis, coordinateAxis, fixedAxis, planeCoordinate, centerIndex,
                    color, in style);
                return;
            }

            // 描ける最も粗い階層。スパンは 10^(k/2) でしか伸びないのに刻みは 10^k で伸びるため、
            // いずれ中心の1本すら範囲外になります。そこが打ち切り点です。
            int topLevel = finestLevel;
            while (topLevel < MaximumGridLodExponent)
            {
                int nextLevel = topLevel + 1;
                if (GetGridLevelIndexSpan(spacingRatio, planeDistance, nextLevel) <
                    GetGridLineStride(nextLevel) * 0.5)
                {
                    break;
                }

                topLevel = nextLevel;
            }

            // 粗い階層から降りていきます。1段上の倍数は既に描いてあるので飛ばします。
            // 太線・細線の区別はなくなった（DrawGridLevelは常にMinorThicknessで描く）ため、
            // ここでは階層の到達半径(indexSpan)を渡すだけです。
            int budget = MaximumGridLinesPerAxis;
            for (int level = topLevel; level >= finestLevel && budget > 0; level--)
            {
                double levelIndexSpan = GetGridLevelIndexSpan(spacingRatio, planeDistance, level);
                int levelDrawn = DrawGridLevel(sceneView, cameraPosition, negativeLimit, limit, step,
                    directionAxis, coordinateAxis, fixedAxis, planeCoordinate, centerIndex,
                    levelIndexSpan, level, level == topLevel, color, in style, budget);
                budget -= levelDrawn;
            }
        }

        /// <summary>
        /// 測定失敗、または測定できても数値的に破綻したときの共通フォールバックです。
        /// 間引かずに等間隔で描き、可視性を優先します。
        /// </summary>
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
            double centerIndex,
            Color color,
            in GridStyle style)
        {
            DrawGridLevel(sceneView, cameraPosition, negativeLimit, limit, step,
                directionAxis, coordinateAxis, fixedAxis, planeCoordinate,
                centerIndex, double.PositiveInfinity, 0, true,
                color, in style, MaximumGridLinesPerAxis);
        }

        /// <summary>
        /// 1つのLOD階層に属する格子線を、中心から外側へ対称に描きます。
        /// </summary>
        /// <param name="indexSpan">
        /// この階層の線が許される、中心索引からの索引距離。無限大なら制限しません。
        /// </param>
        /// <param name="isTopLevel">
        /// 最も粗い階層かどうか。falseなら1段上の階層が既に描いた索引（10倍刻みの倍数）を飛ばします。
        /// trueのときに飛ばすと、その索引を描く階層がどこにも無くなり線が消えます。
        /// </param>
        /// <param name="lineBudget">この呼び出しで描いてよい本数の上限。</param>
        /// <returns>実際に描いた本数。</returns>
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
            double centerIndex,
            double indexSpan,
            int lodExponent,
            bool isTopLevel,
            Color color,
            in GridStyle style,
            int lineBudget)
        {
            const int halfCount = (MaximumGridLinesPerAxis - 1) / 2;
            if (lineBudget <= 0 || !(indexSpan > 0.0))
            {
                return 0;
            }

            double lineStride = GetGridLineStride(lodExponent);
            double anchorIndex = GetGridAnchorIndex(centerIndex, lineStride);
            double coarseStride = lineStride * 10.0;

            // indexSpanが有限なら、線は無限直線ではなく半径indexSpanの円で打ち切った有限区間として
            // 描きます（DrawGridFamilyのdocコメント参照）。indexSpanが無限大なのは測定失敗時の
            // フォールバック経路（呼び出し元でdouble.PositiveInfinityを渡す）だけで、そこまで
            // 打ち切ると何も描けなくなるため、その経路だけ従来の無限直線描画を残します。
            bool useBoundedLine = double.IsFinite(indexSpan);

            // アンカーは中心から最大 stride/2 ずれるため、片側1本ぶん余裕を持たせて走査します。
            int maxOrdinal = halfCount;
            double ordinalLimit = indexSpan / lineStride;
            if (double.IsFinite(ordinalLimit))
            {
                double bounded = Math.Floor(ordinalLimit) + 1.0;
                if (bounded < halfCount)
                {
                    maxOrdinal = (int)bounded;
                }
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
                int candidateCount = 2;
                if (distance == 0)
                {
                    candidateCount = 1;
                }

                for (int candidate = 0; candidate < candidateCount && drawn < lineBudget; candidate++)
                {
                    int ordinal = distance;
                    if (candidate != 0)
                    {
                        ordinal = -distance;
                    }

                    double index = GetGridLineIndex(anchorIndex, ordinal, lineStride);
                    double offset = Math.Abs(index - centerIndex);
                    if (!double.IsFinite(index) || offset > indexSpan)
                    {
                        continue;
                    }

                    if (!isTopLevel && IsGridDecadeMultiple(index, coarseStride))
                    {
                        continue; // 1段上の階層が既に描いています。
                    }

                    if (!TryCreateGridCoordinate(index, step, out LogicalScalar coordinate) ||
                        coordinate.CompareTo(negativeLimit) < 0 || coordinate.CompareTo(limit) > 0)
                    {
                        continue;
                    }

                    LogicalPosition3 start;
                    LogicalPosition3 end;
                    if (useBoundedLine)
                    {
                        double halfLengthIndex = GetGridLineHalfLengthIndex(indexSpan, offset);
                        if (!(halfLengthIndex > 0.0) ||
                            !TryCreateGridCoordinate(halfLengthIndex, step, out LogicalScalar halfLength) ||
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

                    // 太線・細線の区別はやめ、すべて同じ太さ（MinorThickness）で描きます。
                    // 索引ベースの主線判定は、導入・調整のたびに不具合を作り込んでいた
                    // （距離依存で太さが変わる／topLevel以外で太線が出ない、など）ため、
                    // ユーザー判断で単純化しています。
                    float width = style.MinorThickness;
                    Color lineColor = minorColor;
                    if (lineColor.a <= 0.0f)
                    {
                        continue;
                    }

                    if (useBoundedLine)
                    {
                        DrawProjectedLogicalBoundedLine(
                            sceneView, cameraPosition, start, end, lineColor, width, true);
                    }
                    else
                    {
                        DrawProjectedLogicalInfiniteLine(
                            sceneView, cameraPosition, start, end, lineColor, width, true);
                    }

                    drawn++;
                }
            }

            return drawn;
        }

        /// <summary>
        /// LOD階層<paramref name="lodExponent"/>の線が許される、中心索引からの索引距離を返します。
        /// 1本も許されないなら0を返します。
        /// </summary>
        /// <param name="spacingRatio">
        /// <c>minPixelSpacing / basePixelSpacing</c>。基準格子1刻みを何倍に広げれば
        /// 許容間隔へ届くかです。
        /// </param>
        /// <param name="planeDistanceInSteps">カメラから格子平面までの距離（基準格子の刻み単位）。</param>
        /// <remarks>
        /// 見かけ間隔が <c>spacing(0) * a^2/(a^2+b^2)</c> で落ちることから、
        /// <c>10^k &gt;= r * (1 + (b/a)^2)</c> を <c>b</c> について解いた
        /// <c>|b/step| &lt;= q * sqrt(10^k/r - 1)</c> をそのまま返します。
        /// <c>k</c> について単調増加なので、粗い階層の線は必ず細かい階層のスパンより
        /// 外側まで届き、階層間で取りこぼしが生じません。
        /// </remarks>
        internal static double GetGridLevelIndexSpan(
            double spacingRatio, double planeDistanceInSteps, int lodExponent)
        {
            if (!double.IsFinite(spacingRatio) || spacingRatio <= 0.0 ||
                !double.IsFinite(planeDistanceInSteps) || planeDistanceInSteps <= 0.0)
            {
                return 0.0;
            }

            double excess = (GetGridLineStride(lodExponent) / spacingRatio) - 1.0;
            if (!double.IsFinite(excess) || excess <= 0.0)
            {
                return 0.0;
            }

            double span = planeDistanceInSteps * Math.Sqrt(excess);
            if (!double.IsFinite(span) || span <= 0.0)
            {
                return 0.0;
            }

            return span;
        }

        /// <summary>
        /// 索引オフセット<paramref name="offset"/>にある線が、半径<paramref name="indexSpan"/>の円の中で
        /// directionAxis方向へどこまで伸びてよいかを返します。
        /// </summary>
        /// <remarks>
        /// <c>fixedAxis</c>・<c>coordinateAxis</c>・<c>directionAxis</c>は互いに直交する世界座標軸なので、
        /// <see cref="GetGridLevelIndexSpan"/>が<c>b</c>方向だけに導出した「密度が
        /// <c>minPixelSpacing</c>を割り込む境界」は、<c>b²</c>を<c>b²+t²</c>へ置き換えても同じ式のまま
        /// 成り立ちます。つまり<paramref name="indexSpan"/>は(b,t)平面上の円の半径そのもので、
        /// この関数はピタゴラスの定理でその円の中に収まる半長を返すだけです。
        /// <paramref name="offset"/>が<paramref name="indexSpan"/>を超えるところ（呼び出し前提が
        /// 破られている）や非有限値は0を返し、描かない側へ倒します。
        /// </remarks>
        internal static double GetGridLineHalfLengthIndex(double indexSpan, double offset)
        {
            if (!double.IsFinite(indexSpan) || indexSpan <= 0.0 ||
                !double.IsFinite(offset) || Math.Abs(offset) > indexSpan)
            {
                return 0.0;
            }

            double halfLengthIndex = Math.Sqrt(
                Math.Max((indexSpan * indexSpan) - (offset * offset), 0.0));
            return double.IsFinite(halfLengthIndex) ? halfLengthIndex : 0.0;
        }

        /// <summary>この索引が、1段粗い階層の刻みの整数倍かどうかを返します。</summary>
        /// <remarks>
        /// 剰余の絶対値ではなく比で判定します。<c>10^k</c> は <c>k&gt;22</c> で
        /// <c>double</c> へ厳密収容できず、絶対許容だと大きな階層で判定が総崩れになるためです。
        /// </remarks>
        internal static bool IsGridDecadeMultiple(double index, double coarseStride)
        {
            if (!double.IsFinite(index) || !double.IsFinite(coarseStride) || coarseStride <= 0.0)
            {
                return false;
            }

            double ratio = index / coarseStride;
            if (!double.IsFinite(ratio))
            {
                return false;
            }

            return Math.Abs(ratio - Math.Round(ratio)) < 1.0e-6;
        }

        /// <summary>見かけ間隔比 <c>minPixelSpacing / basePixelSpacing</c> を求めます。</summary>
        private static bool TryGetGridSpacingRatio(
            float basePixelSpacing, float minPixelSpacing, out double ratio)
        {
            ratio = 0.0;
            if (!float.IsFinite(basePixelSpacing) || basePixelSpacing <= 0.0f ||
                !float.IsFinite(minPixelSpacing) || minPixelSpacing <= 0.0f)
            {
                return false;
            }

            ratio = minPixelSpacing / (double)basePixelSpacing;
            return double.IsFinite(ratio) && ratio > 0.0;
        }

        /// <summary>カメラから格子平面までの距離を、基準格子の刻み単位で返します。</summary>
        /// <remarks>
        /// カメラが格子平面上にあると平面が完全にedge-onになり、全線が画面上の1本へ潰れて
        /// 距離モデルが発散します。<see cref="MinimumGridPlaneDistanceInSteps"/>を下限にして
        /// 発散だけを防ぎます。「ほとんど描かない」という判定自体は正しいので潰しません。
        /// </remarks>
        private static bool TryGetGridPlaneDistanceInSteps(
            in LogicalPosition3 cameraPosition,
            int fixedAxis,
            in LogicalScalar planeCoordinate,
            in LogicalScalar step,
            out double distanceInSteps)
        {
            distanceInSteps = 0.0;
            if (!TryGetCameraCoordinate(cameraPosition, fixedAxis, out LogicalScalar cameraCoordinate) ||
                !LogicalScalar.TrySubtract(planeCoordinate, cameraCoordinate, out LogicalScalar offset))
            {
                return false;
            }

            double stepValue = step.ToDouble();
            double offsetValue = offset.ToDouble();
            if (!double.IsFinite(stepValue) || stepValue <= 0.0 || !double.IsFinite(offsetValue))
            {
                return false;
            }

            distanceInSteps = Math.Abs(offsetValue) / stepValue;
            if (!double.IsFinite(distanceInSteps))
            {
                return false;
            }

            if (distanceInSteps < MinimumGridPlaneDistanceInSteps)
            {
                distanceInSteps = MinimumGridPlaneDistanceInSteps;
            }

            return true;
        }

        /// <summary>
        /// 画面上の隣接線間隔から、10進LODの指数kを求めます。
        /// <c>k = max(0, ceil(log10(minPixelSpacing / pixelSpacing)))</c>
        /// </summary>
        /// <param name="pixelSpacing">最小格子の、画面上での隣接線間隔（ピクセル）。</param>
        /// <param name="minPixelSpacing">許容する最小の見かけ間隔（ピクセル）。</param>
        /// <returns>間引き段数。0なら間引き無し。</returns>
        /// <remarks>
        /// <para>
        /// <c>1 → 10 → 100 → 1000 …</c> と10倍ずつ粗くします。上位階層の線位置が
        /// 下位階層の部分集合になる性質は10進でも保たれるため、階層間の重複除去は
        /// 単純な「1段上の倍数を飛ばす」判定だけで済みます。
        /// </para>
        /// <para>
        /// <c>Math.Log(x,10.0)</c> を使わず10で割る反復で求めます。<c>Math.Log(100.0,10.0)</c> は
        /// <c>2.0000000000000004</c> を返すため、<c>Math.Ceiling</c> が3へ跳ねて
        /// <b>10の冪ちょうどの境界で1段余計に間引く</b>という目に見える不具合になります。
        /// 10の冪を掛け算の反復で作る<see cref="TryGetPowerOfTen"/>と同じ思想です。
        /// </para>
        /// <para>
        /// 判定不能（NaN・0以下）のときは0を返し、可視性を優先します。
        /// </para>
        /// </remarks>
        internal static int CalculateGridLodExponent(float pixelSpacing, float minPixelSpacing)
        {
            if (!float.IsFinite(pixelSpacing) || pixelSpacing <= 0.0f ||
                !float.IsFinite(minPixelSpacing) || minPixelSpacing <= 0.0f ||
                pixelSpacing >= minPixelSpacing)
            {
                return 0;
            }

            double ratio = minPixelSpacing / (double)pixelSpacing;
            if (!double.IsFinite(ratio))
            {
                return MaximumGridLodExponent;
            }

            int exponent = 0;
            while (ratio > 1.0 && exponent < MaximumGridLodExponent)
            {
                ratio /= 10.0;
                exponent++;
            }

            return exponent;
        }

        /// <summary>
        /// 実際に1本以上描ける最も細かいLOD階層を、<paramref name="startLevel"/>から
        /// <see cref="MaximumGridLodExponent"/>まで探します。見つからなければfalseを返します。
        /// </summary>
        /// <remarks>
        /// <see cref="DrawGridFamily"/>のdocコメントに明記された、代表ペア(centerIndex,
        /// centerIndex+1)1組だけを投影する近似モデルは、視野角次第でbasePixelSpacingの
        /// 測定自体は成功する(measured==true)のに、全階層でexcessが0以下となり実質的に
        /// 破綻することがあります。この関数はその破綻を検出するためのもので、falseが
        /// 返ったら測定失敗(measured==false)と同じフォールバックへ合流させてください。
        /// </remarks>
        internal static bool TryFindFinestGridLevel(
            double spacingRatio, double planeDistanceInSteps, int startLevel, out int finestLevel)
        {
            finestLevel = Mathf.Clamp(startLevel, 0, MaximumGridLodExponent);
            while (finestLevel < MaximumGridLodExponent &&
                !(GetGridLevelIndexSpan(spacingRatio, planeDistanceInSteps, finestLevel) > 0.0))
            {
                finestLevel++;
            }

            return GetGridLevelIndexSpan(spacingRatio, planeDistanceInSteps, finestLevel) > 0.0;
        }

        /// <summary>
        /// LOD指数から索引の刻み（10^k）を返します。
        /// kが大きいとintを溢れるためdoubleで返します。
        /// </summary>
        internal static double GetGridLineStride(int lodExponent)
        {
            return Math.Pow(10.0, Mathf.Clamp(lodExponent, 0, MaximumGridLodExponent));
        }

        /// <summary>
        /// 中心索引を、原点を必ず含む間引き格子（<paramref name="lineStride"/>の整数倍）へ寄せます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// カメラ位置が決めてよいのは「原点固定の格子のうちどの窓を描くか」だけで、
        /// <b>格子の位相は決して決めさせません</b>。カメラ相対の索引をそのまま中心に使うと、
        /// 間引き中の線が<c>cameraPosition + n*step</c>へ張り付き、カメラを動かすたびに
        /// 残る線が入れ替わって「世界に固定された格子」に見えなくなります。
        /// </para>
        /// <para>
        /// 戻り値は必ず<paramref name="lineStride"/>の整数倍なので、ordinalを足しても
        /// 索引0（＝原点）が常に格子へ含まれます。副作用として、カメラを動かすと
        /// グリッドは連続スライドせず<b>stride単位でジャンプ</b>します。これはちらつきではなく、
        /// 格子が世界へ溶接されていることの証拠です。
        /// </para>
        /// </remarks>
        internal static double GetGridAnchorIndex(double centerIndex, double lineStride)
        {
            if (!double.IsFinite(centerIndex) || !double.IsFinite(lineStride) || lineStride <= 0.0)
            {
                return 0.0;
            }

            double anchor = Math.Round(centerIndex / lineStride) * lineStride;
            if (!double.IsFinite(anchor))
            {
                return 0.0;
            }

            return anchor;
        }

        /// <summary>
        /// 中心から数えたordinal番目の格子線の索引を返します。
        /// 間引き幅を索引の刻みに掛けるため、間引くほど被覆範囲が広がり画面全体を保てます。
        /// </summary>
        /// <remarks>
        /// <paramref name="centerIndex"/>には<see cref="GetGridAnchorIndex"/>でスナップ済みの
        /// 索引を渡してください。カメラ相対の生索引を渡すと間引きの位相がカメラへ張り付きます。
        /// </remarks>
        internal static double GetGridLineIndex(double centerIndex, int ordinal, double lineStride)
        {
            return centerIndex + (ordinal * lineStride);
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
        /// 格子平面上の1刻み(<c>step</c>)が画面上で何ピクセルに見えるかを、投影行列と
        /// カメラから格子平面までの距離から直接求めます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 透視投影では<c>projection.m11 = 1/tan(垂直画角/2)</c>です。小角近似
        /// <c>tan(θ)≈θ</c>から、垂直方向1ラジアンあたりの画面ピクセル数は
        /// <c>pixelsPerRadian = pixelHeight * m11 / 2</c>になります。対称錐台では
        /// <c>pixelWidth * m00 / 2</c>も同じ値になるため、画面のどちら方向で測っても
        /// この値を使えます。
        /// </para>
        /// <para>
        /// 1刻み分の見かけ角度は<c>step / 距離</c>（ラジアン）で近似できるので、
        /// <c>basePixelSpacing = pixelsPerRadian / planeDistanceInSteps</c>です。
        /// <paramref name="planeDistanceInSteps"/>は<see cref="TryGetGridPlaneDistanceInSteps"/>が
        /// カメラ位置と格子平面の位置だけから返す値で、カメラの向き（回転）を一切
        /// 参照しません。そのためこの関数が返す<c>basePixelSpacing</c>もカメラの回転で
        /// 変化しません。
        /// </para>
        /// <para>
        /// 正射投影ではカメラからの距離によらず見かけ間隔が一定になるため
        /// （<c>m11 = 1/orthographicSize</c>）、距離で割らずに<c>pixelsPerRadian</c>を
        /// そのまま返します。
        /// </para>
        /// </remarks>
        internal static bool TryGetAnalyticBasePixelSpacing(
            Camera camera, double planeDistanceInSteps, out float basePixelSpacing)
        {
            basePixelSpacing = 0.0f;
            if (camera == null ||
                !double.IsFinite(planeDistanceInSteps) || planeDistanceInSteps <= 0.0)
            {
                return false;
            }

            double pixelHeight = camera.pixelHeight;
            double verticalScale = camera.projectionMatrix.m11;
            if (!double.IsFinite(pixelHeight) || pixelHeight <= 0.0 || !double.IsFinite(verticalScale))
            {
                return false;
            }

            double pixelsPerRadian = pixelHeight * verticalScale * 0.5;
            double spacing = camera.orthographic
                ? pixelsPerRadian
                : pixelsPerRadian / planeDistanceInSteps;
            if (!double.IsFinite(spacing) || spacing <= 0.0)
            {
                return false;
            }

            basePixelSpacing = (float)spacing;
            return float.IsFinite(basePixelSpacing) && basePixelSpacing > 0.0f;
        }

        private static bool TryGetCameraCoordinate(in LogicalPosition3 position, int axis, out LogicalScalar coordinate)
        {
            coordinate = axis switch
            {
                0 => position.Value.X,
                1 => position.Value.Y,
                _ => position.Value.Z,
            };
            return true;
        }

        private static bool TryGetGridIndex(in LogicalScalar value, in LogicalScalar step, out double index)
        {
            index = 0;
            double divisor = step.ToDouble();
            double dividend = value.ToDouble();
            if (!double.IsFinite(divisor) || !double.IsFinite(dividend) || divisor <= 0.0)
            {
                return false;
            }

            double rounded = Math.Round(dividend / divisor);
            if (!double.IsFinite(rounded) || rounded < -double.MaxValue || rounded > double.MaxValue)
            {
                return false;
            }

            index = rounded;
            return true;
        }

        private static bool TryCreateGridCoordinate(double index, in LogicalScalar step, out LogicalScalar coordinate)
        {
            coordinate = LogicalScalar.Zero;
            return LogicalScalar.TryFromDouble(index, out LogicalScalar multiplier) &&
                LogicalScalar.TryMultiply(step, multiplier, out coordinate);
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
                TryGetGridIndex(cameraCoordinate, step, out double planeIndex) &&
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

            double3 renderRelative = new double3(
                radialCameraPosition.Value.X.ToDouble(),
                radialCameraPosition.Value.Y.ToDouble(),
                radialCameraPosition.Value.Z.ToDouble()) -
                LogicalFloatOriginRebaseSystem.CurrentRenderOrigin;
            var candidate = new Vector3(
                (float)renderRelative.x, (float)renderRelative.y, (float)renderRelative.z);
            if (IsFinite(candidate))
            {
                truePosition = candidate;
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
            double3 relative = new double3(
                corner.x - truePosition.x, corner.y - truePosition.y, corner.z - truePosition.z);
            if (curve.TryMap(relative, out double3 mapped))
            {
                return truePosition + new Vector3((float)mapped.x, (float)mapped.y, (float)mapped.z);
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
        /// 3D線分をScene Viewの画面座標へ投影します。
        /// Near/Far Clip Planeによる判定は行わず、カメラ背面だけを安全に除外します。
        /// </summary>
        private static bool TryProjectSegmentIgnoringClipPlanes(
            Camera camera,
            Rect guiRect,
            Vector3 worldA,
            Vector3 worldB,
            out Vector2 guiA,
            out Vector2 guiB)
        {
            guiA = Vector2.zero;
            guiB = Vector2.zero;
            if (camera == null ||
                !TryClipSegmentToFrontHemisphere(
                    camera.worldToCameraMatrix, worldA, worldB, out worldA, out worldB))
            {
                return false;
            }

            return TryProjectPointIgnoringClipPlanes(
                       camera.worldToCameraMatrix,
                       camera.projectionMatrix,
                       guiRect,
                       worldA,
                       out guiA) &&
                   TryProjectPointIgnoringClipPlanes(
                       camera.worldToCameraMatrix,
                       camera.projectionMatrix,
                       guiRect,
                       worldB,
                       out guiB);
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
                new double3(cameraA.x, cameraA.y, cameraA.z),
                new double3(direction.x, direction.y, direction.z),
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

        private static void DrawMappedLine(
            SceneView sceneView,
            in SceneViewLogicalRenderContext context,
            in RadialSettings curve,
            bool radial,
            Vector3 logicalA,
            Vector3 logicalB,
            Color color,
            float width)
        {
            if (!radial)
            {
                DrawProjectedInfiniteLine(sceneView, logicalA, logicalB, color, width, true);
                return;
            }

            if (!TryResolveRadialCameraPosition(
                    sceneView,null,context,out LogicalPosition3 cameraPosition) ||
                !TryCreateLogicalPosition(logicalA, out LogicalPosition3 start) ||
                !TryCreateLogicalPosition(logicalB, out LogicalPosition3 end))
            {
                return;
            }

            DrawRadialLogicalLine(sceneView, cameraPosition, curve, start, end, color, width);
        }

        private static bool TryCreateLogicalPosition(Vector3 value, out LogicalPosition3 position)
        {
            return TryCreateLogicalPosition(new double3(value.x, value.y, value.z), out position);
        }

        private static bool TryCreateLogicalPosition(double3 value, out LogicalPosition3 position)
        {
            position = LogicalPosition3.Zero;
            if (!LogicalScalar.TryFromDouble(value.x, out LogicalScalar x) ||
                !LogicalScalar.TryFromDouble(value.y, out LogicalScalar y) ||
                !LogicalScalar.TryFromDouble(value.z, out LogicalScalar z))
            {
                return false;
            }

            position = new LogicalPosition3(new LogicalVector3(x, y, z));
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

        private static void DrawFixedAxisLabels(SceneView sceneView, in LogicalPosition3 cameraPosition, in LogicalScalar negativeLimit, in LogicalScalar limit, in LogicalScalar step)
        {
            const int halfCount = (MaximumGridLinesPerAxis - 1) / 2;
            // sceneView.position はツールバー込みのウィンドウ全体矩形。Handles.BeginGUI()配下の
            // GUI空間・Event.mousePosition・HandleUtility.WorldToGUIPointはツールバー抜きの
            // 3Dビューポートだけを指すため、そちらに合わせてcamera.pixelWidth/pixelHeightを使う
            // （OrthoLogGridRenderer.cs・OrthoIdentityRegionHandle.csの既存挙動と同じ空間）。
            Rect guiRect = new Rect(0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight);
            for (int axis = 0; axis < 3; axis++)
            {
                if (!TryGetCameraCoordinate(cameraPosition, axis, out LogicalScalar cameraCoordinate) || !TryGetGridIndex(cameraCoordinate, step, out double centerIndex)) continue;
                for (int offset = -halfCount; offset <= halfCount; offset++)
                {
                    double index = centerIndex + offset;
                    if (!TryCreateGridCoordinate(index, step, out LogicalScalar value) || value.CompareTo(negativeLimit) < 0 || value.CompareTo(limit) > 0) continue;
                    LogicalPosition3 point = CreateLogicalAxisPoint(axis, value);
                    if (TryProjectLogicalPoint(sceneView, cameraPosition, point, out Vector2 gui, out float depth)) DrawGuiLabel(guiRect, gui, depth, FormatAxisLabel(value.ToDouble()), GetAxisColor(axis));
                }
            }
        }

        private static void DrawLogicalAxisEndpoint(SceneView sceneView, in LogicalPosition3 cameraPosition, in LogicalPosition3 logical, Color color)
        {
            if (TryProjectLogicalPoint(sceneView, cameraPosition, logical, out Vector2 gui, out float depth)) DrawHollowCircle(gui, depth, color);
        }
        private static void DrawRadialLogicalLine(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            in LogicalPosition3 start,
            in LogicalPosition3 end,
            Color color,
            float width)
        {
            if (!TryMapLogicalPoint(start, cameraPosition, sceneView.camera.transform.position, curve, out Vector3 mappedStart) ||
                !TryMapLogicalPoint(end, cameraPosition, sceneView.camera.transform.position, curve, out Vector3 mappedEnd))
            {
                return;
            }

            DrawProjectedInfiniteLine(sceneView, mappedStart, mappedEnd, color, width, true);
        }

        private static void DrawRadialLabel(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            in LogicalPosition3 logicalPoint,
            string text,
            Color color)
        {
            DrawProjectedLogicalLabel(sceneView, cameraPosition, curve, logicalPoint, text, color);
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
        /// Unity座標を、グリッド・軸・選択輪郭が共通で使う論理位置へ変換します
        /// （Float Originのリベース量を含みます）。
        /// </summary>
        internal static bool TryCreateGridCameraPosition(
            Vector3 unityPosition, out LogicalPosition3 cameraPosition)
        {
            return TryCreateLogicalPosition(
                LogicalFloatOrigin.UnityToLogical(new double3(
                    unityPosition.x, unityPosition.y, unityPosition.z)),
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

        /// <summary>論理固定小数点をScene Viewカメラ相対のdouble精度で投影します。</summary>
        private static bool TryProjectLogicalPoint(SceneView sceneView, in LogicalPosition3 cameraPosition, in LogicalPosition3 logical, out Vector2 gui, out float depth)
        {
            gui = Vector2.zero; depth = 0.0f;
            if (sceneView == null || sceneView.camera == null || !TryGetLogicalCameraDelta(logical, cameraPosition, out double3 delta) || !TryTransformCameraRelativePoint(sceneView.camera.worldToCameraMatrix, delta, out double3 cameraPoint) || !TryProjectCameraSpacePointDouble(sceneView.camera.projectionMatrix, new Rect(0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight), cameraPoint, out gui)) return false;
            double logicalDepth = -cameraPoint.z;
            if (!double.IsFinite(logicalDepth) || logicalDepth <= 0.0001) return false;
            depth = logicalDepth >= float.MaxValue ? float.MaxValue : (float)logicalDepth; return true;
        }

        /// <summary>
        /// 有限長の論理線分（<see cref="TryCreateBoundedCameraLocalLogicalLine"/>で作った両端点）を描きます。
        /// </summary>
        /// <remarks>
        /// 格子線を距離LODの半径で打ち切るために使います。両端とも有限点なので、
        /// <see cref="DrawProjectedLogicalInfiniteLine"/>が使う消失点方向の半直線解法は不要かつ不適です。
        /// 素直に2点を透視投影し、カメラ背面をまたぐ場合だけ前面半空間へクリップします。
        /// </remarks>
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
                !TryGetLogicalCameraDelta(start, cameraPosition, out double3 startDelta) ||
                !TryGetLogicalCameraDelta(end, cameraPosition, out double3 endDelta) ||
                !TryTransformCameraRelativePoint(
                    sceneView.camera.worldToCameraMatrix, startDelta, out double3 cameraStart) ||
                !TryTransformCameraRelativePoint(
                    sceneView.camera.worldToCameraMatrix, endDelta, out double3 cameraEnd) ||
                !TryClipCameraSegmentToFrontHemisphere(
                    cameraStart, cameraEnd, out cameraStart, out cameraEnd))
            {
                return false;
            }

            var guiRect = new Rect(0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight);
            Matrix4x4 projection = sceneView.camera.projectionMatrix;
            if (!TryGetCameraSpaceGuiPoint(projection, guiRect, cameraStart, out double2 a) ||
                !TryGetCameraSpaceGuiPoint(projection, guiRect, cameraEnd, out double2 b))
            {
                return false;
            }

            guiA = ToGuiPoint(a);
            guiB = ToGuiPoint(b);
            depthA = ToBoundedDepth(-cameraStart.z);
            depthB = ToBoundedDepth(-cameraEnd.z);
            return IsFinite(guiA) && IsFinite(guiB) && (guiA - guiB).sqrMagnitude > 0.000001f;
        }

        private static float ToBoundedDepth(double depth)
        {
            if (!double.IsFinite(depth) || depth <= 0.0)
            {
                return float.MaxValue;
            }

            if (depth >= float.MaxValue)
            {
                return float.MaxValue;
            }

            return (float)depth;
        }

        /// <summary>
        /// カメラ空間の有限線分を、深度が正の前面半空間へクリップします。
        /// <see cref="TryClipSegmentToFrontHemisphere"/>のdouble精度版です。
        /// </summary>
        internal static bool TryClipCameraSegmentToFrontHemisphere(
            double3 cameraA, double3 cameraB, out double3 clippedA, out double3 clippedB)
        {
            clippedA = cameraA;
            clippedB = cameraB;
            const double minimumDepth = 0.0001;

            double depthA = -cameraA.z;
            double depthB = -cameraB.z;
            if (!double.IsFinite(depthA) || !double.IsFinite(depthB) ||
                (depthA <= minimumDepth && depthB <= minimumDepth))
            {
                return false;
            }

            if (depthA <= minimumDepth)
            {
                double t = (minimumDepth - depthA) / (depthB - depthA);
                clippedA = cameraA + ((cameraB - cameraA) * t);
            }

            if (depthB <= minimumDepth)
            {
                double t = (minimumDepth - depthB) / (depthA - depthB);
                clippedB = cameraB + ((cameraA - cameraB) * t);
            }

            return IsFiniteDouble3(clippedA) && IsFiniteDouble3(clippedB);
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
                !TryGetLogicalCameraDelta(start, cameraPosition, out double3 startDelta) ||
                !TryGetLogicalCameraDelta(end, cameraPosition, out double3 endDelta) ||
                !TryTransformCameraRelativePoint(
                    sceneView.camera.worldToCameraMatrix, startDelta, out double3 cameraStart) ||
                !TryTransformCameraRelativePoint(
                    sceneView.camera.worldToCameraMatrix, endDelta, out double3 cameraEnd))
            {
                return false;
            }

            return TryProjectInfiniteCameraLineDouble(
                sceneView.camera.projectionMatrix,
                new Rect(0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight),
                cameraStart,
                cameraEnd,
                out guiA,
                out guiB,
                out depthA,
                out depthB);
        }

        private static bool TryGetLogicalCameraDelta(in LogicalPosition3 logical, in LogicalPosition3 cameraPosition, out double3 delta)
        {
            delta = double3.zero;
            if (LogicalPosition3.TryDifference(logical, cameraPosition, out LogicalVector3 exact)) delta = new double3(exact.X.ToDouble(), exact.Y.ToDouble(), exact.Z.ToDouble());
            else delta = new double3(logical.Value.X.ToDouble() - cameraPosition.Value.X.ToDouble(), logical.Value.Y.ToDouble() - cameraPosition.Value.Y.ToDouble(), logical.Value.Z.ToDouble() - cameraPosition.Value.Z.ToDouble());
            return double.IsFinite(delta.x) && double.IsFinite(delta.y) && double.IsFinite(delta.z);
        }

        private static bool TryTransformCameraRelativePoint(Matrix4x4 worldToCamera, double3 delta, out double3 cameraPoint)
        {
            cameraPoint = new double3((worldToCamera.m00 * delta.x) + (worldToCamera.m01 * delta.y) + (worldToCamera.m02 * delta.z), (worldToCamera.m10 * delta.x) + (worldToCamera.m11 * delta.y) + (worldToCamera.m12 * delta.z), (worldToCamera.m20 * delta.x) + (worldToCamera.m21 * delta.y) + (worldToCamera.m22 * delta.z));
            return double.IsFinite(cameraPoint.x) && double.IsFinite(cameraPoint.y) && double.IsFinite(cameraPoint.z);
        }

        private static bool TryProjectInfiniteCameraLineDouble(Matrix4x4 projection, Rect guiRect, double3 cameraA, double3 cameraB, out Vector2 guiA, out Vector2 guiB, out float depthA, out float depthB)
        {
            return TryProjectInfiniteCameraLineToRect(
                projection, guiRect, cameraA, cameraB - cameraA, out guiA, out guiB, out depthA, out depthB);
        }

        /// <summary>
        /// カメラ空間の無限直線を、消失点から手前へ伸びる画面上の半直線として解き、画面矩形へクリップします。
        /// 遠方を有限距離で打ち切らないため、格子線を無限遠まで途切れず描けます。
        /// </summary>
        private static bool TryProjectInfiniteCameraLineToRect(
            Matrix4x4 projection,
            Rect guiRect,
            double3 cameraA,
            double3 direction,
            out Vector2 guiA,
            out Vector2 guiB,
            out float depthA,
            out float depthB)
        {
            guiA = Vector2.zero;
            guiB = Vector2.zero;
            depthA = 0.0f;
            depthB = 0.0f;
            if (!IsFiniteDouble3(cameraA) || !IsFiniteDouble3(direction) ||
                math.lengthsq(direction) <= double.Epsilon ||
                guiRect.width <= 0.0f || guiRect.height <= 0.0f)
            {
                return false;
            }

            const double minimumDepth = 0.001;
            double startDepth = -cameraA.z;
            double slope = -direction.z;
            if (Math.Abs(slope) <= 1.0e-12)
            {
                return TryProjectDepthConstantCameraLine(
                    projection, guiRect, cameraA, direction, startDepth, minimumDepth,
                    out guiA, out guiB, out depthA, out depthB);
            }

            if (slope < 0.0)
            {
                direction = -direction;
                slope = -slope;
            }

            if (!TryGetVanishingGuiPoint(projection, guiRect, direction, out double2 vanishing))
            {
                return false;
            }

            double sampleDepth;
            if (startDepth > minimumDepth)
            {
                sampleDepth = startDepth;
            }
            else
            {
                sampleDepth = minimumDepth;
            }

            double3 sample = cameraA + (direction * ((sampleDepth - startDepth) / slope));
            if (!TryGetCameraSpaceGuiPoint(projection, guiRect, sample, out double2 sampleGui))
            {
                return false;
            }

            double2 offset = sampleGui - vanishing;
            double offsetLength = math.length(offset);
            if (!double.IsFinite(offsetLength) || offsetLength <= 1.0e-9)
            {
                return false;
            }

            double2 rayDirection = offset / offsetLength;
            if (!TryClipParameterizedLineToRect(
                    guiRect, vanishing, rayDirection, 0.0, double.PositiveInfinity,
                    out double enter, out double exit))
            {
                return false;
            }

            double depthScale = sampleDepth * offsetLength;
            guiA = ToGuiPoint(vanishing + (rayDirection * enter));
            guiB = ToGuiPoint(vanishing + (rayDirection * exit));
            depthA = ToRayDepth(depthScale, enter);
            depthB = ToRayDepth(depthScale, exit);
            return IsFinite(guiA) && IsFinite(guiB) && (guiA - guiB).sqrMagnitude > 0.000001f;
        }

        /// <summary>
        /// 像平面と平行で消失点を持たない直線を、一定深度の画面直線として矩形へクリップします。
        /// </summary>
        private static bool TryProjectDepthConstantCameraLine(
            Matrix4x4 projection,
            Rect guiRect,
            double3 cameraA,
            double3 direction,
            double startDepth,
            double minimumDepth,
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
                !TryGetCameraSpaceGuiPoint(projection, guiRect, cameraA, out double2 first) ||
                !TryGetCameraSpaceGuiPoint(projection, guiRect, cameraA + direction, out double2 second))
            {
                return false;
            }

            double2 offset = second - first;
            double offsetLength = math.length(offset);
            if (!double.IsFinite(offsetLength) || offsetLength <= 1.0e-9)
            {
                return false;
            }

            double2 lineDirection = offset / offsetLength;
            if (!TryClipParameterizedLineToRect(
                    guiRect, first, lineDirection, double.NegativeInfinity, double.PositiveInfinity,
                    out double enter, out double exit))
            {
                return false;
            }

            guiA = ToGuiPoint(first + (lineDirection * enter));
            guiB = ToGuiPoint(first + (lineDirection * exit));
            if (startDepth >= float.MaxValue)
            {
                depthA = float.MaxValue;
            }
            else
            {
                depthA = (float)startDepth;
            }

            depthB = depthA;
            return IsFinite(guiA) && IsFinite(guiB) && (guiA - guiB).sqrMagnitude > 0.000001f;
        }

        /// <summary>方向ベクトルを無限遠点として投影し、画面上の消失点を求めます。</summary>
        private static bool TryGetVanishingGuiPoint(
            Matrix4x4 projection, Rect guiRect, double3 direction, out double2 gui)
        {
            double x = (projection.m00 * direction.x) + (projection.m01 * direction.y) + (projection.m02 * direction.z);
            double y = (projection.m10 * direction.x) + (projection.m11 * direction.y) + (projection.m12 * direction.z);
            double w = (projection.m30 * direction.x) + (projection.m31 * direction.y) + (projection.m32 * direction.z);
            return TryGetClipGuiPoint(guiRect, x, y, w, out gui);
        }

        /// <summary>平面の消失線を、クリップ空間の直線係数 <c>(x,y,w)</c> として返します。</summary>
        /// <remarks>
        /// <para>
        /// 方向<c>d</c>の像は<c>(x,y,w)=(r0·d, r1·d, r3·d)</c>（<c>r*</c>は投影行列の該当行の
        /// 3x3部分）です。平面上の方向は<c>cameraNormal·d=0</c>を満たすので、求める直線<c>L</c>は
        /// <c>L.x*r0 + L.y*r1 + L.z*r3 = cameraNormal</c> の解、すなわち基底<c>{r0,r1,r3}</c>で
        /// 法線を表した座標です。直線の式は定数倍が自由なので、行列式で割らずクラメルの分子だけ使います。
        /// </para>
        /// <para>
        /// <b>消失点を個別に求めてはいけません。</b><see cref="TryGetVanishingGuiPoint"/>は
        /// <c>w&lt;=1e-9</c>を弾くため、平面内の方向が像平面と平行（消失点が無限遠）になる
        /// たびにfalseを返します。カメラを少し回すだけで頻発するので、同次のまま解きます。
        /// </para>
        /// <para>
        /// 平行投影では<c>r3</c>が零ベクトルになり<c>(x,y)</c>成分が消えるため、
        /// <see cref="TryClipClipSpaceLineToRect"/>がfalseを返します
        /// （平行投影に消失線は存在しません）。
        /// </para>
        /// </remarks>
        internal static bool TryGetPlaneVanishingClipLine(
            Matrix4x4 projection, double3 cameraNormal, out double3 clipLine)
        {
            clipLine = double3.zero;
            if (!IsFiniteDouble3(cameraNormal) || math.lengthsq(cameraNormal) <= 1.0e-24)
            {
                return false;
            }

            var rowX = new double3(projection.m00, projection.m01, projection.m02);
            var rowY = new double3(projection.m10, projection.m11, projection.m12);
            var rowW = new double3(projection.m30, projection.m31, projection.m32);
            var candidate = new double3(
                math.dot(cameraNormal, math.cross(rowY, rowW)),
                math.dot(cameraNormal, math.cross(rowW, rowX)),
                math.dot(cameraNormal, math.cross(rowX, rowY)));
            if (!IsFiniteDouble3(candidate))
            {
                return false;
            }

            double scale = math.max(
                math.abs(candidate.x), math.max(math.abs(candidate.y), math.abs(candidate.z)));
            if (scale <= 1.0e-30)
            {
                return false;
            }

            clipLine = candidate / scale;
            return true;
        }

        /// <summary>
        /// クリップ空間の直線を画面矩形へクリップし、可視区間の両端をGUI座標で返します。
        /// </summary>
        /// <remarks>
        /// <see cref="TryGetClipGuiPoint"/>のNDC→GUI変換を直線の式へ代入した形です。
        /// <c>(a,b)</c>が零になるのは、平面が像平面と平行で消失線が無限遠にある場合
        /// （法線方向を真正面に見ている、または平行投影）で、このときは描きません。
        /// </remarks>
        internal static bool TryClipClipSpaceLineToRect(
            Rect guiRect, double3 clipLine, out Vector2 guiA, out Vector2 guiB)
        {
            guiA = Vector2.zero;
            guiB = Vector2.zero;
            if (!IsFiniteDouble3(clipLine) || guiRect.width <= 0.0f || guiRect.height <= 0.0f ||
                math.max(math.abs(clipLine.x), math.abs(clipLine.y)) <= 1.0e-9)
            {
                return false;
            }

            double a = 2.0 * clipLine.x / guiRect.width;
            double b = -2.0 * clipLine.y / guiRect.height;
            double c = clipLine.y + clipLine.z - clipLine.x - (a * guiRect.xMin) - (b * guiRect.yMin);
            double lengthSquared = (a * a) + (b * b);
            if (!double.IsFinite(lengthSquared) || lengthSquared <= 0.0 || !double.IsFinite(c))
            {
                return false;
            }

            var center = new double2(guiRect.center.x, guiRect.center.y);
            double signedDistance = ((a * center.x) + (b * center.y) + c) / lengthSquared;
            var origin = new double2(
                center.x - (a * signedDistance), center.y - (b * signedDistance));
            double length = Math.Sqrt(lengthSquared);
            var direction = new double2(b / length, -a / length);
            if (!TryClipParameterizedLineToRect(
                    guiRect, origin, direction, double.NegativeInfinity, double.PositiveInfinity,
                    out double enter, out double exit))
            {
                return false;
            }

            guiA = ToGuiPoint(origin + (direction * enter));
            guiB = ToGuiPoint(origin + (direction * exit));
            return IsFinite(guiA) && IsFinite(guiB) && (guiA - guiB).sqrMagnitude > 0.000001f;
        }

        private static bool TryGetCameraSpaceGuiPoint(
            Matrix4x4 projection, Rect guiRect, double3 cameraPoint, out double2 gui)
        {
            double x = (projection.m00 * cameraPoint.x) + (projection.m01 * cameraPoint.y) + (projection.m02 * cameraPoint.z) + projection.m03;
            double y = (projection.m10 * cameraPoint.x) + (projection.m11 * cameraPoint.y) + (projection.m12 * cameraPoint.z) + projection.m13;
            double w = (projection.m30 * cameraPoint.x) + (projection.m31 * cameraPoint.y) + (projection.m32 * cameraPoint.z) + projection.m33;
            return TryGetClipGuiPoint(guiRect, x, y, w, out gui);
        }

        private static bool TryGetClipGuiPoint(Rect guiRect, double x, double y, double w, out double2 gui)
        {
            gui = double2.zero;
            if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(w) || w <= 1.0e-9)
            {
                return false;
            }

            double screenX = guiRect.xMin + (((x / w) + 1.0) * 0.5 * guiRect.width);
            double screenY = guiRect.yMin + ((1.0 - (((y / w) + 1.0) * 0.5)) * guiRect.height);
            if (!double.IsFinite(screenX) || !double.IsFinite(screenY))
            {
                return false;
            }

            gui = new double2(screenX, screenY);
            return true;
        }

        /// <summary>
        /// 原点と方向で表した直線を画面矩形へクリップし、可視区間の媒介変数を返します。
        /// 端点を持たないため、消失点まで伸びる半直線でも打ち切らずに扱えます。
        /// </summary>
        internal static bool TryClipParameterizedLineToRect(
            Rect rect,
            double2 origin,
            double2 direction,
            double minimumParameter,
            double maximumParameter,
            out double enter,
            out double exit)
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

            return double.IsFinite(enter) && double.IsFinite(exit) && exit > enter;
        }

        private static bool TryClipParameterAgainstSlab(double p, double q, ref double enter, ref double exit)
        {
            if (Math.Abs(p) <= 1.0e-12)
            {
                return q >= 0.0;
            }

            double r = q / p;
            if (p < 0.0)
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

        private static Vector2 ToGuiPoint(double2 point)
        {
            return new Vector2((float)point.x, (float)point.y);
        }

        /// <summary>消失点からの画面距離に反比例するビュー深度を返します。</summary>
        private static float ToRayDepth(double depthScale, double rayParameter)
        {
            if (rayParameter <= 0.0)
            {
                return float.MaxValue;
            }

            double depth = depthScale / rayParameter;
            if (!double.IsFinite(depth) || depth >= float.MaxValue)
            {
                return float.MaxValue;
            }

            return (float)depth;
        }

        private static bool IsFiniteDouble3(double3 value)
        {
            return double.IsFinite(value.x) && double.IsFinite(value.y) && double.IsFinite(value.z);
        }

        private static bool TryProjectCameraSpacePointDouble(Matrix4x4 projection, Rect guiRect, double3 cameraPoint, out Vector2 gui)
        {
            gui = Vector2.zero; double x = (projection.m00 * cameraPoint.x) + (projection.m01 * cameraPoint.y) + (projection.m02 * cameraPoint.z) + projection.m03; double y = (projection.m10 * cameraPoint.x) + (projection.m11 * cameraPoint.y) + (projection.m12 * cameraPoint.z) + projection.m13; double w = (projection.m30 * cameraPoint.x) + (projection.m31 * cameraPoint.y) + (projection.m32 * cameraPoint.z) + projection.m33;
            if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(w) || w <= 0.0001 || guiRect.width <= 0.0f || guiRect.height <= 0.0f) return false;
            double screenX = guiRect.xMin + ((x / w) + 1.0) * 0.5 * guiRect.width; double screenY = guiRect.yMin + (1.0 - ((y / w) + 1.0) * 0.5) * guiRect.height;
            if (!double.IsFinite(screenX) || !double.IsFinite(screenY) || screenX < float.MinValue || screenX > float.MaxValue || screenY < float.MinValue || screenY > float.MaxValue) return false;
            gui = new Vector2((float)screenX, (float)screenY); return true;
        }

        /// <summary>
        /// カメラ相対のdouble座標を、Near/Far Clip Planeを一切参照せずにGUI座標へ投影します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <see cref="TryProjectLogicalPoint"/> と同じ2段（回転だけのdouble変換 → doubleの/w）を、
        /// 論理固定小数点ではなく既にカメラ相対になっているdoubleベクトルに対して行います。
        /// 自前の選択輪郭（<see cref="OmniSelectionOutline"/>）は頂点ごとにワープ後のカメラ相対
        /// 座標を持つため、論理位置へ戻さずここへ直接渡します。
        /// </para>
        /// <para>
        /// <paramref name="cameraRelative"/> はワールド軸のままのカメラ相対ベクトルです。
        /// <see cref="Camera.worldToCameraMatrix"/> の平行移動列を通さないので、カメラが
        /// 1e29 m の位置にいても絶対座標が式に入らず桁落ちしません。
        /// </para>
        /// </remarks>
        internal static bool TryProjectCameraRelativePoint(
            Camera camera, Rect guiRect, in double3 cameraRelative, out Vector2 gui, out float depth)
        {
            gui = Vector2.zero;
            depth = 0.0f;
            if (camera == null || !IsFiniteDouble3(cameraRelative) ||
                !TryTransformCameraRelativePoint(
                    camera.worldToCameraMatrix, cameraRelative, out double3 cameraPoint))
            {
                return false;
            }

            // カメラ背面（および像平面上）の点は投影できません。呼び出し側は「無効な頂点」として
            // 扱い、その頂点を含む辺・三角形を描画から外します。
            double viewDepth = -cameraPoint.z;
            if (!double.IsFinite(viewDepth) || viewDepth <= 0.0001)
            {
                return false;
            }

            if (!TryProjectCameraSpacePointDouble(
                    camera.projectionMatrix, guiRect, cameraPoint, out gui))
            {
                return false;
            }

            depth = viewDepth >= float.MaxValue ? float.MaxValue : (float)viewDepth;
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
        /// Scene Viewの軸・格子用に、ワールド直線を画面端まで伸ばして描画します。
        /// 有限端点は目盛りと○マーカーにだけ使い、線そのものの可視範囲には使いません。
        /// </summary>
        private static void DrawProjectedInfiniteLine(
            SceneView sceneView,
            Vector3 worldA,
            Vector3 worldB,
            Color color,
            float width,
            bool applyOcclusion)
        {
            // sceneView.position はツールバー込みのウィンドウ全体矩形。Handles.BeginGUI()配下の
            // GUI空間・Event.mousePosition・HandleUtility.WorldToGUIPointはツールバー抜きの
            // 3Dビューポートだけを指すため、そちらに合わせてcamera.pixelWidth/pixelHeightを使う
            // （OrthoLogGridRenderer.cs・OrthoIdentityRegionHandle.csの既存挙動と同じ空間）。
            Rect guiRect = new Rect(0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight);
            if (!TryProjectInfiniteLineIgnoringClipPlanes(
                    sceneView.camera.worldToCameraMatrix,
                    sceneView.camera.projectionMatrix,
                    guiRect,
                    worldA,
                    worldB,
                    out Vector2 guiA,
                    out Vector2 guiB,
                    out float depthA,
                    out float depthB))
            {
                return;
            }

            DrawGuiSegment(guiRect, guiA, guiB, depthA, depthB, color, width, applyOcclusion);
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

        /// <summary>
        /// 有限の境界キューブ辺をScene Viewの画面座標へ投影します。
        /// </summary>
        private static void DrawProjectedLine(
            SceneView sceneView,
            Vector3 worldA,
            Vector3 worldB,
            Color color,
            float width,
            bool applyOcclusion)
        {
            // sceneView.position はツールバー込みのウィンドウ全体矩形。Handles.BeginGUI()配下の
            // GUI空間・Event.mousePosition・HandleUtility.WorldToGUIPointはツールバー抜きの
            // 3Dビューポートだけを指すため、そちらに合わせてcamera.pixelWidth/pixelHeightを使う
            // （OrthoLogGridRenderer.cs・OrthoIdentityRegionHandle.csの既存挙動と同じ空間）。
            Rect guiRect = new Rect(0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight);
            if (!TryProjectWorldSegment(
                    sceneView.camera, guiRect, worldA, worldB,
                    out Vector2 guiA, out Vector2 guiB, out float depthA, out float depthB))
            {
                return;
            }

            DrawGuiSegment(guiRect, guiA, guiB, depthA, depthB, color, width, applyOcclusion);
        }

        /// <summary>
        /// 境界キューブの辺（有限線分）をカメラ前方半空間へクリップしてから投影します。
        /// 片方の頂点だけがカメラ背面でも、面のクリップと同様に正しく扱えます。
        /// </summary>
        private static bool TryProjectWorldSegment(
            Camera camera,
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
            if (camera == null || !TryClipSegmentToFrontHemisphere(
                    camera.worldToCameraMatrix, worldA, worldB, out worldA, out worldB))
            {
                return false;
            }

            return TryProjectWorldPoint(camera, guiRect, worldA, out guiA, out depthA) &&
                TryProjectWorldPoint(camera, guiRect, worldB, out guiB, out depthB);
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

        private static void DrawProjectedLabel(SceneView sceneView, Vector3 world, string text, Color color)
        {
            // sceneView.position はツールバー込みのウィンドウ全体矩形。Handles.BeginGUI()配下の
            // GUI空間・Event.mousePosition・HandleUtility.WorldToGUIPointはツールバー抜きの
            // 3Dビューポートだけを指すため、そちらに合わせてcamera.pixelWidth/pixelHeightを使う
            // （OrthoLogGridRenderer.cs・OrthoIdentityRegionHandle.csの既存挙動と同じ空間）。
            Rect guiRect = new Rect(0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight);
            if (TryProjectWorldPoint(sceneView.camera, guiRect, world, out Vector2 gui, out float depth))
            {
                DrawGuiLabel(guiRect, gui, depth, text, color);
            }
        }

        private static void DrawProjectedLogicalLabel(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            in LogicalPosition3 logicalPoint,
            string text,
            Color color)
        {
            if (!TryMapLogicalPoint(
                    logicalPoint, cameraPosition, sceneView.camera.transform.position, curve, out Vector3 world))
            {
                return;
            }

            DrawProjectedLabel(sceneView, world, text, color);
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

        private static void DrawAxis(SceneView sceneView, Vector3 start, Vector3 end, Color color)
        {
            DrawProjectedInfiniteLine(sceneView, start, end, color, AxisLineWidth, true);
            DrawAxisEndpoint(sceneView, start, color);
            DrawAxisEndpoint(sceneView, end, color);
        }

        private static void DrawRadialAxis(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            in LogicalPosition3 start,
            in LogicalPosition3 end,
            Color color)
        {
            DrawRadialLogicalLine(sceneView, cameraPosition, curve, start, end, color, AxisLineWidth);
            DrawRadialAxisEndpoint(sceneView, cameraPosition, curve, start, color);
            DrawRadialAxisEndpoint(sceneView, cameraPosition, curve, end, color);
        }

        private static void DrawAxisEndpoint(SceneView sceneView, Vector3 world, Color color)
        {
            // sceneView.position はツールバー込みのウィンドウ全体矩形。Handles.BeginGUI()配下の
            // GUI空間・Event.mousePosition・HandleUtility.WorldToGUIPointはツールバー抜きの
            // 3Dビューポートだけを指すため、そちらに合わせてcamera.pixelWidth/pixelHeightを使う
            // （OrthoLogGridRenderer.cs・OrthoIdentityRegionHandle.csの既存挙動と同じ空間）。
            Rect guiRect = new Rect(0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight);
            if (TryProjectWorldPoint(sceneView.camera, guiRect, world, out Vector2 gui, out float depth))
            {
                DrawHollowCircle(gui, depth, color);
            }
        }

        private static void DrawRadialAxisEndpoint(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            in LogicalPosition3 logical,
            Color color)
        {
            if (!TryMapLogicalPoint(logical, cameraPosition, sceneView.camera.transform.position, curve, out Vector3 world))
            {
                return;
            }

            DrawAxisEndpoint(sceneView, world, color);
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

        private static void DrawStandardAxisLabels(SceneView sceneView)
        {
            for (int axis = 0; axis < 3; axis++)
            {
                for (float value = -FloatLimit; value <= FloatLimit; value += AxisLabelStep)
                {
                    DrawStandardAxisLabel(sceneView, axis, value);
                }

                DrawStandardAxisLabel(sceneView, axis, -FloatLimit);
                DrawStandardAxisLabel(sceneView, axis, FloatLimit);
            }
        }

        private static void DrawStandardAxisLabel(SceneView sceneView, int axis, float value)
        {
            if (float.IsFinite(value) && Mathf.Abs(value) <= FloatLimit)
            {
                DrawProjectedLabel(sceneView, CreateAxisPoint(axis, value), FormatAxisLabel(value), GetAxisColor(axis));
            }
        }

        private static void DrawRadialAxisLabels(
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve)
        {
            double limit = LogicalLimit.ToDouble();
            for (int axis = 0; axis < 3; axis++)
            {
                for (double value = -FloatLimit; value <= FloatLimit; value += AxisLabelStep)
                {
                    if (Math.Abs(value) > limit || !LogicalScalar.TryFromDouble(value, out LogicalScalar scalar))
                    {
                        continue;
                    }

                    DrawProjectedLogicalLabel(
                        sceneView, cameraPosition, curve,
                        CreateLogicalAxisPoint(axis, scalar), FormatAxisLabel(value), GetAxisColor(axis));
                }
            }
        }

        private static Vector3 CreateAxisPoint(int axis, float value) => axis switch
        {
            0 => new Vector3(value, 0.0f, 0.0f),
            1 => new Vector3(0.0f, value, 0.0f),
            _ => new Vector3(0.0f, 0.0f, value),
        };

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

        private static string FormatAxisLabel(double value)
        {
            return Math.Abs(value) >= 1000000.0
                ? value.ToString("+0.###e+0;-0.###e+0;0")
                : value.ToString("+0.###;-0.###;0");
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
            in LogicalPhysicalSafetyResult safety,out Bounds bounds)
        {
            double3 center=(safety.Minimum+safety.Maximum)*0.5;
            double3 size=safety.Maximum-safety.Minimum;
            bounds=new Bounds(
                new Vector3((float)center.x,(float)center.y,(float)center.z),
                new Vector3((float)size.x,(float)size.y,(float)size.z));
            return IsFinite(bounds.center)&&IsFinite(bounds.extents);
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
            if(!pose.TryGetRelative(cameraPosition,out double3 center))
            {
                return false;
            }

            double3 local=new double3(rendererPoint.x,rendererPoint.y,rendererPoint.z);
            double3 relative=center+math.mul(pose.Basis,local);
            if(!curve.TryMap(relative,out double3 mapped)||!math.all(math.isfinite(mapped)))
            {
                return false;
            }

            double3 display=new double3(
                physicalCameraPosition.x,physicalCameraPosition.y,physicalCameraPosition.z)+mapped;
            worldPoint=new Vector3((float)display.x,(float)display.y,(float)display.z);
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

        private static bool TryMapPoint(
            Vector3 logicalPoint,
            in LogicalPosition3 cameraPosition,
            Vector3 physicalCameraPosition,
            in RadialSettings curve,
            out Vector3 mapped)
        {
            mapped = Vector3.zero;
            if (!LogicalScalar.TryFromDouble(logicalPoint.x, out LogicalScalar x) ||
                !LogicalScalar.TryFromDouble(logicalPoint.y, out LogicalScalar y) ||
                !LogicalScalar.TryFromDouble(logicalPoint.z, out LogicalScalar z))
            {
                return false;
            }

            return TryMapLogicalPoint(
                new LogicalPosition3(new LogicalVector3(x, y, z)),
                cameraPosition,
                physicalCameraPosition,
                curve,
                out mapped);
        }

        /// <summary>
        /// 論理座標をScene Viewの描画位置へ写像します。
        /// 通常は固定小数点差分で下位桁を維持し、差分だけが表現範囲を超える極端な境界では
        /// double差分へ退避して境界線の表示を優先します。
        /// </summary>
        internal static bool TryMapLogicalPoint(
            in LogicalPosition3 logicalPoint,
            in LogicalPosition3 cameraPosition,
            Vector3 physicalCameraPosition,
            in RadialSettings curve,
            out Vector3 mapped)
        {
            mapped = Vector3.zero;
            double3 relative;
            if (LogicalPosition3.TryDifference(logicalPoint, cameraPosition, out LogicalVector3 exact))
            {
                relative = new double3(exact.X.ToDouble(), exact.Y.ToDouble(), exact.Z.ToDouble());
            }
            else
            {
                relative = new double3(
                    logicalPoint.Value.X.ToDouble() - cameraPosition.Value.X.ToDouble(),
                    logicalPoint.Value.Y.ToDouble() - cameraPosition.Value.Y.ToDouble(),
                    logicalPoint.Value.Z.ToDouble() - cameraPosition.Value.Z.ToDouble());
            }

            if (!math.all(math.isfinite(relative)) ||
                !TryMapWithGpuViewScale(relative, curve, out double3 radial))
            {
                return false;
            }

            mapped = physicalCameraPosition + new Vector3(
                (float)radial.x,
                (float)radial.y,
                (float)radial.z);
            return IsFinite(mapped);
        }

        /// <summary>
        /// GPUのlog2ViewScale経路と同じ指数飽和で、論理相対座標をRadial描画座標へ写像します。
        /// </summary>
        private static bool TryMapWithGpuViewScale(
            double3 relative,
            in RadialSettings curve,
            out double3 mapped)
        {
            mapped = double3.zero;

            // GPU側（RadialWarp.hlsl）と同じく、View Scale (M) はカーブへ渡す<b>前</b>の
            // 距離へ「指数の加算」として合成します（M-inside）。log2で合成してから
            // ±126へ飽和させる手順もGPUと揃えてあり、ここがズレるとオーバーレイの
            // 表示位置だけがGPU描画とずれます。
            double distance = math.length(relative);
            if (!double.IsFinite(distance))
            {
                return false;
            }

            if (distance == 0.0)
            {
                return true;
            }

            double exponent = Math.Log(distance, 2.0) + curve.Log2ViewScale;
            double scaledDistance = Math.Pow(2.0, Math.Clamp(exponent, -126.0, 126.0));
            double3 scaled = (relative / distance) * scaledDistance;
            if (!math.all(math.isfinite(scaled)))
            {
                return false;
            }

            bool mappedOk;
            if (curve.Mode == RadialMode.ThresholdLinearLog)
            {
                mappedOk = ScaleProjectionMath.TryMapHybridLinearLog(
                    scaled, curve.LinearRadius, curve.RadialScale, out mapped);
            }
            else
            {
                mappedOk = ScaleProjectionMath.TryMapRadialLogarithmic(
                    scaled, curve.RadialScale, out mapped);
            }

            if (!mappedOk)
            {
                mapped = double3.zero;
                return false;
            }

            return math.all(math.isfinite(mapped));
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
