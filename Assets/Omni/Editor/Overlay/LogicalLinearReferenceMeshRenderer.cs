using System;
using System.Collections.Generic;
using System.Reflection;
using Omni.Core;
using Omni.Editor.Diagnostics;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using Omni;
using Omni.Localization;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// Standard/Radial 比較表示レンダラー（System A: GPU頂点ワープ専用）。
    /// <para>
    /// Standard = ワープ前の本来の位置（Unity Transform そのまま）。
    /// Radial   = ワープ後の位置（GPU頂点シェーダーで適用）。
    /// Radial=Shadingは実物のURP GPU Litパス、Radial=Wireframe/Connection WireはGPU頂点ワープ、
    /// Standard=Shadingは元マテリアルのまま恒等ワープしたプロキシをURPの通常描画へ載せます。
    /// </para>
    /// <para>
    /// <b>描画対象は「選択中のオブジェクト」ではなく、GPU が実際にワープしている全対象</b>
    /// （Legacy対象、BRG所有のAuthoring Renderer、<see cref="RadialGlobalRenderSystem.TerrainTargets"/>）です。
    /// ワープ対象でないものを描くと「GPUの実物と重なるはず」という比較の前提が崩れます。
    /// 選択は「選択中の輪郭を光らせる」表示にのみ使います。Connection Wire は選択と無関係に全対象へGPUで描かれます。
    /// </para>
    /// <para>
    /// System B（ScaleCamera / ScaleTransform を使う CPU 精度パス）はこのプロジェクトに
    /// 移植されていないため、常に System A の経路だけを通ります。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    internal static class LogicalLinearReferenceMeshRenderer
    {
        private enum MeshSide { Standard, Radial }

        /// <summary>Scene Viewの左クリックをOmniが引き受ける表示経路です。</summary>
        private enum PanelPickingRoute
        {
            None,
            SelfCentered,
            Comparison,
        }

        /// <summary>
        /// ドラッグ開始時に保存する 1 対象ぶんの姿勢です。
        /// </summary>
        /// <remarks>
        /// ドラッグ中の書き込みを「開始姿勢＋総変化量」で表現するために使います。毎フレームの
        /// 差分を現在値へ足す実装にすると、差分が累積して対象が飛んでいきます
        /// （<see cref="EnsureDragSnapshot"/> の remarks 参照）。
        /// </remarks>
        private struct DragPose
        {
            public Vector3 Position;
            public Quaternion Rotation;
            public Vector3 UnityLocalScale;
            public LogicalTransform Logical;
            public LogicalVector3 StartLocalPosition;
            public LogicalQuaternion StartLocalRotation;
            public LogicalVector3 StartLocalScale;
            public LogicalPosition3 LogicalWorldPosition;
            public LogicalQuaternion LogicalWorldRotation;
            public LogicalVector3 LogicalWorldScale;
        }

        /// <summary>
        /// 直近の自己中心Radial Scene View Layoutで、Unity Handlesへ登録した実ギズモの
        /// 投影形状とControl調停結果です。実入力検証専用で、対象探索や配列確保は行いません。
        /// </summary>
        internal readonly struct RadialGizmoLayoutSnapshot
        {
            internal RadialGizmoLayoutSnapshot(
                int revision,
                EntityId sceneViewId,
                Tool tool,
                EntityId targetEntityId,
                bool geometryValid,
                float handleSize,
                Vector2 mousePosition,
                Vector2 pivot,
                Vector2 xTip,
                Vector2 yTip,
                Vector2 zTip,
                Vector2 rotateXStart,
                Vector2 rotateXEnd,
                Vector2 rotateYStart,
                Vector2 rotateYEnd,
                Vector2 rotateZStart,
                Vector2 rotateZEnd,
                int nearestBefore,
                int nearestAfter,
                int selfControl,
                int hotControl)
            {
                Revision = revision;
                SceneViewId = sceneViewId;
                Tool = tool;
                TargetEntityId = targetEntityId;
                GeometryValid = geometryValid;
                HandleSize = handleSize;
                MousePosition = mousePosition;
                Pivot = pivot;
                XTip = xTip;
                YTip = yTip;
                ZTip = zTip;
                RotateXStart = rotateXStart;
                RotateXEnd = rotateXEnd;
                RotateYStart = rotateYStart;
                RotateYEnd = rotateYEnd;
                RotateZStart = rotateZStart;
                RotateZEnd = rotateZEnd;
                NearestBefore = nearestBefore;
                NearestAfter = nearestAfter;
                SelfControl = selfControl;
                HotControl = hotControl;
            }

            internal int Revision { get; }
            internal EntityId SceneViewId { get; }
            internal Tool Tool { get; }
            internal EntityId TargetEntityId { get; }
            internal bool GeometryValid { get; }
            internal float HandleSize { get; }
            internal Vector2 MousePosition { get; }
            internal Vector2 Pivot { get; }
            internal Vector2 XTip { get; }
            internal Vector2 YTip { get; }
            internal Vector2 ZTip { get; }
            internal Vector2 RotateXStart { get; }
            internal Vector2 RotateXEnd { get; }
            internal Vector2 RotateYStart { get; }
            internal Vector2 RotateYEnd { get; }
            internal Vector2 RotateZStart { get; }
            internal Vector2 RotateZEnd { get; }
            internal int NearestBefore { get; }
            internal int NearestAfter { get; }
            internal int SelfControl { get; }
            internal int HotControl { get; }

            internal bool LogicalGizmoBecameNearest =>
                GeometryValid && NearestAfter != 0 &&
                NearestAfter != SelfControl && NearestAfter != NearestBefore;
        }

        /// <summary>
        /// シルエット輪郭の判定単位。1 本の辺と、それを共有する三角形（最大 2 つ）です。
        /// </summary>
        /// <remarks>
        /// <see cref="TriangleB"/> が負なら境界辺（隣接三角形が 1 つだけ）で、常に輪郭として
        /// 描きます。2 つ揃っている辺は、カメラに対する表裏が食い違うときだけ輪郭になります。
        /// </remarks>
        private struct SilhouetteEdge
        {
            public int VertexA;
            public int VertexB;
            public int TriangleA;
            public int TriangleB;
        }

        private readonly struct SelfCenteredSelectionFrustum
        {
            public readonly bool IsValid;
            public readonly LogicalVector3 Top;
            public readonly LogicalVector3 Right;
            public readonly LogicalVector3 Bottom;
            public readonly LogicalVector3 Left;

            public SelfCenteredSelectionFrustum(
                in LogicalVector3 top, in LogicalVector3 right,
                in LogicalVector3 bottom, in LogicalVector3 left)
            {
                IsValid = true;
                Top = top;
                Right = right;
                Bottom = bottom;
                Left = left;
            }
        }

        private readonly struct ComparisonTarget
        {
            /// <summary>プロキシ辞書のキー。選択判定の帰着先でもあります。</summary>
            public readonly GameObject Owner;

            /// <summary>
            /// Shading プロキシのマテリアル源。<see cref="Renderer"/> ではなくマテリアル自体を
            /// 持つのは、Terrain が Renderer ではなく <see cref="Terrain.materialTemplate"/> で
            /// マテリアルを持つためです。
            /// </summary>
            public readonly Material[] SourceMaterials;

            public readonly Vector3[] LocalVertices;
            public readonly int[] Triangles;

            public readonly Matrix4x4 LocalToWorld;

            /// <summary>
            /// 元の Mesh（Terrain は格子を一度だけ構築してキャッシュした Mesh）そのもの。
            /// Wireframe 表示と Standard=Shading は、この Mesh と <see cref="LocalToWorld"/> を
            /// そのまま <c>Graphics.DrawMeshNow</c> / <c>MeshFilter.sharedMesh</c> に渡すだけで、
            /// CPU側で頂点をワープ・コピーする必要がありません（ワープはGPUの頂点シェーダーが
            /// 行うか、Standard側はそもそもワープ不要なため）。
            /// </summary>
            public readonly Mesh OriginalMesh;

            public ComparisonTarget(
                GameObject owner, Material[] sourceMaterials, Vector3[] localVertices,
                int[] triangles, Matrix4x4 localToWorld, Mesh originalMesh)
            {
                Owner = owner;
                SourceMaterials = sourceMaterials;
                LocalVertices = localVertices;
                Triangles = triangles;
                LocalToWorld = localToWorld;
                OriginalMesh = originalMesh;
            }

            public bool IsValid =>
                Owner != null && LocalVertices != null && Triangles != null &&
                SourceMaterials != null && SourceMaterials.Length > 0;
        }

        // ── 色 ────────────────────────────────────────────────────────────
        private static readonly Color StandardColor = new(0.3f, 0.6f, 1.0f, 0.8f);
        private static readonly Color RadialColor = new(1.0f, 0.6f, 0.2f, 0.9f);
        private static readonly Color StandardHighlight = new(0.6f, 1.0f, 1.0f, 1.0f);
        private static readonly Color RadialHighlight = new(1.0f, 1.0f, 0.6f, 1.0f);
        // 接続線は対象1つにつき頂点数ぶん引かれるため、少し濃いだけで画面が白飛びし、
        // 奥のオブジェクトが見えなくなります。シェーダー側（RadialConnectionWireDebug）は
        // 既に SrcAlpha OneMinusSrcAlpha なので、アルファを下げるだけで奥が見えます。
        private static readonly Color ConnectorColorLow = new(1.0f, 1.0f, 1.0f, 0.06f);
        private static readonly Color ConnectorColorHigh = new(1.0f, 1.0f, 0.4f, 0.35f);

        // ── 選択中の輪郭 ──────────────────────────────────────────────────
        // Shading モードで選択中オブジェクトのシルエット輪郭に使う色です。
        // 「濃い」側を基準色にし、パルスで明るい側へ往復させます（接続線と同じ作法）。
        // 輪郭は接続線と違って本数が少なく、埋もれると選択が分からなくなるので不透明にします。
        private static readonly Color StandardOutlineLow = new(0.04f, 0.20f, 0.75f, 1.0f);
        private static readonly Color StandardOutlineHigh = new(0.35f, 0.65f, 1.0f, 1.0f);
        private static readonly Color RadialOutlineLow = new(0.80f, 0.28f, 0.02f, 1.0f);
        private static readonly Color RadialOutlineHigh = new(1.0f, 0.66f, 0.20f, 1.0f);

        // ── 負荷の予算 ────────────────────────────────────────────────────
        // 1オブジェクトあたりの頂点数上限。超えるメッシュは一度だけ警告して飛ばします。
        private const int MaxVerticesPerObject = 20000;

        // 比較表示は選択の有無によらず全 Radial 対象を描くため、1フレームで CPU ワープする
        // 合計頂点数を必ず区切ります。近い順に処理するので、打ち切られるのは常に
        // 遠くて小さく見える物になります。
        private const int MaxVerticesPerFrame = 150000;

        // Connection Wire を描く対象数のソフトな上限です（GPU描画自体はほぼコスト0ですが、
        // 極端な対象数で半透明線が重なりすぎて画面が白飛びするのを避けます）。1本描くたびに
        // カウントしてWireframe/Shadingごと打ち切っていた旧CPU版と異なり、これは
        // Connection Wire単体のスキップ判定にのみ使います（DrawComparisonBuffers参照）。
        private const int MaxLines = 4096;

        // Terrain 格子の1辺の分割数。頂点数は (N+1)^2 で、48 なら 2401 頂点。
        private const int TerrainSegments = 48;

        // ── キャッシュ ────────────────────────────────────────────────────
        private static readonly Plane[] s_FrustumPlanes = new Plane[6];

        private static readonly List<(float SqrDistance, Renderer Renderer, Terrain Terrain)>
            s_Candidates = new();

        private static readonly HashSet<Renderer> s_RadialTargetLookup = new();
        private static readonly HashSet<Terrain> s_RadialTerrainLookup = new();
        // BRGがScene Meshの描画所有権を取得すると、Authoring Rendererは二重描画防止のため
        // RadialGlobalRenderSystem.Targetsから除外されます。比較表示はその正本も必要なので、
        // Legacy対象と恒久抑止対象を毎回この再利用Listへ統合します。
        private static readonly List<Renderer> s_EffectiveRadialTargets = new();
        private static readonly List<Renderer> s_PersistentlySuppressedTargets = new();

        // Terrain の格子は毎 SceneGUI で作り直すと重いので Terrain ごとに使い回します。
        // ハイトマップを編集しても Terrain 側の参照は変わらないため取り直せませんが、
        // これはデバッグ表示なので「地形を編集したらシーンを開き直す」で足ります。
        // Mesh は Wireframe/Standard=Shading が Graphics.DrawMeshNow / sharedMesh へそのまま
        // 渡すために必要で、格子構築時（キャッシュミス時のみ）に一度だけ組み立てます。
        private static readonly Dictionary<Terrain, (Vector3[] Vertices, int[] Triangles, Mesh Mesh)>
            s_TerrainLatticeCache = new();

        // 覚えるのは頂点座標と三角形だけです。UV・法線・接線は一切要りません。Shading は
        // 元 Mesh をそのままプロキシの MeshFilter へ差すので Mesh 側の属性を使いますし、
        // ここの配列は選択中オブジェクトの補助輪郭と接続線（CPU 側のLogicalワープ）にしか
        // 使われないためです。
        private static readonly Dictionary<Mesh, (Vector3[] Vertices, int[] Triangles)>
            s_MeshCache = new();

        // シルエット輪郭用の辺リスト。隣接関係はメッシュの形だけで決まり、カメラにも変換にも
        // 依存しないため、メッシュ単位で一度作れば使い回せます（GetOrCacheSilhouetteEdges）。
        private static readonly Dictionary<Mesh, SilhouetteEdge[]> s_SilhouetteEdgeCache = new();

        // Connection Wire 用。メッシュごとのオブジェクト空間頂点座標を保持するGPUバッファです。
        // 同じメッシュを使う複数インスタンス間で共有され、複製しません（GPU側で偶奇により
        // standard/radialを切替。DrawConnectionWiresGpu参照）。GraphicsBufferはネイティブ
        // リソースのため、DestroyProxiesAndCachesで確実にReleaseします。
        private static readonly Dictionary<Mesh, GraphicsBuffer> s_ConnectionPositionBuffers = new();

        private static readonly List<bool> s_ValidBuffer = new();
        private static readonly List<Vector3> s_StandardWorldBuffer = new();
        private static readonly List<Vector3> s_RadialWorldBuffer = new();
        // 自己中心Radialのクリック・矩形選択で使う、カメラ相対のワープ済み頂点です。
        // Scene Viewの描画座標は絶対float worldでは表せないことがあるため、常に
        // Logical差分からRadial写像した値だけを保持します。
        private static readonly List<float3> s_SelfCenteredMappedVertices = new();
        private static readonly List<bool> s_SelfCenteredMappedValidity = new();

        private static readonly HashSet<GameObject> s_SelectedObjects = new();
        private static readonly HashSet<GameObject> s_VertexLimitWarned = new();

        // Standard=Shading のプロキシです。今フレーム触られなかったものはPruneStaleProxiesが
        // 破棄します（キーはMeshSideを含みますが、生成するのはStandard側だけです。Radial側は
        // 実物のURP描画がそのままRadialの絵なので、プロキシを作ると同じ絵を2枚重ねます）。
        private static readonly Dictionary<(GameObject Object, MeshSide Side), GameObject> s_Proxies = new();
        private static readonly HashSet<(GameObject Object, MeshSide Side)> s_TouchedThisFrame = new();
        private static readonly List<(GameObject Object, MeshSide Side)> s_StaleKeyBuffer = new();

        // プロキシの sharedMaterials 差分判定に使う非アロケーションバッファです。
        // Renderer.sharedMaterials の getter は呼ぶたびに配列を新規確保するため、
        // 毎フレームの比較に使うと GC を踏みます。GetSharedMaterials(List) を使います。
        private static readonly List<Material> s_ProxyMaterialBuffer = new();

        // Handles.DrawLines へ渡す線分ペアの使い回しバッファです。
        private static Vector3[] s_LineSegmentBuffer = new Vector3[64];

        // シルエット判定用。三角形ごとの「カメラ側を向いているか」と、その判定が可能だったか
        // （頂点が欠けていると判定不能）を、1フレーム・1対象ぶんだけ保持します。
        // 辺のループから引くので、三角形1つにつき1回で済みます。
        private static bool[] s_TriangleFacing = new bool[64];
        private static bool[] s_TriangleFacingValid = new bool[64];

        // プロキシの MeshRenderer。非 Scene View カメラで隠すために追跡します。
        private static readonly HashSet<Renderer> s_ProxyRenderers = new();
        private static readonly List<Renderer> s_CameraHiddenProxies = new();

        // Standard側プロキシへ恒等ワープを書くためのMPBです。値はフレーム・対象によらず
        // 完全に同一なので、1つを使い回します。
        private static MaterialPropertyBlock s_IdentityBlock;

        private static Material s_WireMaterial;

        // Radial側Wireframe用。RadialWarp.hlslと同じワープをGPU頂点シェーダーで行うため、
        // CPUでの頂点ワープ・プロキシメッシュ構築が不要になります（GetRadialWireMaterial参照）。
        private static Material s_RadialWireMaterial;
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int WarpCamPosId = Shader.PropertyToID("_WarpCamPos");
        private static readonly int WarpSId = Shader.PropertyToID("_WarpS");
        private static readonly int WarpModeId = Shader.PropertyToID("_WarpMode");
        private static readonly int WarpLinearRId = Shader.PropertyToID("_WarpLinearR");
        private static readonly int WarpLog2ViewScaleId = Shader.PropertyToID("_WarpLog2ViewScale");

        // Connection Wire用。RadialWireDebug.shaderと独立したシェーダー
        // （RadialConnectionWireDebug.shader）を使うため、マテリアルとバッファ束縛用の
        // プロパティIDを別に持ちます（GetConnectionWireMaterial/DrawConnectionWiresGpu参照）。
        private static Material s_ConnectionWireMaterial;
        private static readonly int PositionsId = Shader.PropertyToID("_Positions");
        private static readonly int ObjectToWorldId = Shader.PropertyToID("_ObjectToWorld");

        /// <summary>
        /// <see cref="SceneVisibilityManager"/> でこちらが Scene View から隠した GameObject です。
        /// <para>
        /// 「自分が隠したもの」だけを覚えて、それだけを戻します。全件 Show すると、
        /// 利用者が目アイコンで自分で隠したものまで勝手に表示してしまうためです。
        /// </para>
        /// <para>
        /// <see cref="Renderer.forceRenderingOff"/> ではなく <see cref="SceneVisibilityManager"/> を
        /// 使うのは、前者が<b>カメラごとにスコープされない共有フラグ</b>で、Scene View 用に
        /// 立てた隠蔽が影の計算等を通じて Game View へ漏れるためです。
        /// SceneVisibilityManager は Scene View 専用なので原理的に漏れません。
        /// </para>
        /// </summary>
        private static readonly HashSet<GameObject> s_SceneViewHidden = new();

        private static double s_LastRepaintTime;

        // 今フレームでプロキシが増えた／減ったか。増減した Repaint はもう1回描き直させます
        // （理由は OnSceneGui の該当箇所のコメント）。
        private static bool s_ProxySetChanged;

        // 今フレームで選択中オブジェクトのハイライトを描いたか。描いたフレームだけ
        // 再描画の間引きを緩めて点滅を滑らかにします（OnSceneGui の該当箇所のコメント）。
        private static bool s_SelectedHighlightDrawn;

        // ── 矩形選択（クリックと矩形ドラッグの判別に使う状態）──────────────
        //
        // これらは MouseDown → MouseDrag → MouseUp と**イベントを跨いで保持**する必要があるため、
        // Repaint のリセット対象（s_TouchedThisFrame 等）に混ぜてはいけません。混ぜると
        // ドラッグ中に開始点が消えて矩形が作れなくなります。
        private static Vector2 s_DragStartMouse;
        private static bool s_IsMarqueeDragging;
        private static readonly List<GameObject> s_MarqueeHits = new();
        // Unity投影契約（未ワープ実Transform）のGPU矩形Pickingが返す生の結果です。
        // s_MarqueeHitsへ統合する前の一時バッファで、Repaintでは触りません。
        private static readonly List<GameObject> s_UnityMarqueeHits = new();
        private static readonly MethodInfo s_SetSelectionWithActiveObject =
            typeof(Selection).GetMethod(
                "SetSelectionWithActiveObject",
                BindingFlags.Static | BindingFlags.NonPublic,
                binder: null,
                types: new[] { typeof(UnityEngine.Object[]), typeof(UnityEngine.Object) },
                modifiers: null);

        // 自己中心Radial選択がMouseDownで取得した制御IDです。モード切替やAlt操作で
        // MouseUpが届かなくてもhotControlを必ず返すため、イベントを跨いで保持します。
        private static Vector2 s_SelfCenteredDragStartMouse;
        private static bool s_IsSelfCenteredMarqueeDragging;

        private const int ComparisonPickingControlHint = 0x4F4D4E49;
        private const int SelfCenteredPickingControlHint = 0x52414450;

        private static int s_ComparisonPickingControlId;
        private static EntityId s_ComparisonPickingSceneViewId;
        // 基準カメラ比較表示も、自己中心表示と同じく直前LayoutのControl IDを使います。
        // Unity 6.5はPointerDownをduringSceneGuiより前に処理するため、イベントごとに生成した
        // IDだけを見るとクリック開始を取りこぼします。
        private static int s_ComparisonLayoutControlId;
        private static EntityId s_ComparisonLayoutSceneViewId;
        private static int s_ComparisonPanelLayoutNearestControl;
        private static EntityId s_ComparisonPanelLayoutSceneViewId;
        private static bool s_ComparisonPanelLayoutCaptureEligible;

        private static int s_SelfCenteredPickingControlId;
        private static EntityId s_SelfCenteredPickingSceneViewId;
        // HandleUtility.nearestControl は直前の Layout で登録された ID を返します。
        // MouseDown で GetControlID を再生成した値をそのまま使うと、他のScene GUI callbackの
        // 分岐数がイベント間で変わっただけでIDがずれ、見えている物をクリックしても選択経路へ
        // 入れません。Scene Viewごとの最後のLayout IDをMouseDownで再利用します。
        private static int s_SelfCenteredLayoutControlId;
        private static EntityId s_SelfCenteredLayoutSceneViewId;
        // UI Toolkit PointerDown時にはHandleUtility.nearestControlが0へ戻されるため、
        // Logicalギズモ処理後に確定したLayout所有者をScene View単位で保持します。
        private static int s_SelfCenteredPanelLayoutNearestControl;
        private static EntityId s_SelfCenteredPanelLayoutSceneViewId;
        private static bool s_SelfCenteredPanelLayoutCaptureEligible;
        private static bool s_PickingDiagnosticMouseDownSeen;
        private static bool s_PickingDiagnosticMouseDownMode;
        private static bool s_PickingDiagnosticMouseDownState;
        private static bool s_PickingDiagnosticMouseDownCaptured;
        private static int s_PickingDiagnosticMouseDownGenerated;
        private static int s_PickingDiagnosticMouseDownResolved;
        private static int s_PickingDiagnosticMouseDownNearest;
        private static bool s_PickingDiagnosticMouseUpSeen;
        private static bool s_PickingDiagnosticMouseUpMode;
        private static bool s_PickingDiagnosticMouseUpState;
        private static bool s_PickingDiagnosticMouseUpApplied;
        private static int s_PickingDiagnosticMouseUpResolved;
        private static int s_PickingDiagnosticMouseUpHot;
        private static bool s_PickingDiagnosticMouseDragSeen;
        private static Vector2 s_PickingDiagnosticMouseDownPosition;
        private static Vector2 s_PickingDiagnosticMouseDragPosition;
        private static float s_PickingDiagnosticMouseDragDistance;
        private static bool s_PickingDiagnosticMouseUpMarquee;
        private static int s_PickingPromotionCallCount;
        private static int s_PickingPromotionAppliedCount;
        private static bool s_PickingPromotionLayoutMatches;
        private static bool s_PickingPromotionShouldApply;
        private static int s_PickingPromotionSelfControl;
        private static int s_PickingPromotionNearestBeforeGizmos;
        private static int s_PickingPromotionNearestAfterGizmos;
        private static int s_PickingPromotionNearestBeforeAdd;
        private static int s_PickingPromotionNearestAfterAdd;
        private static int s_PickingInputCallCount;
        private static EventType s_PickingInputLastType;
        private static EventType s_PickingInputLastRawType;
        private static int s_PickingInputLastButton;
        private static Vector2 s_PickingInputLastPosition;
        private static EventType s_PickingInputLastNonPassiveType;
        private static EventType s_PickingInputLastNonPassiveRawType;
        private static int s_PickingInputUsedCount;
        private static int s_PanelPointerDownSeenCount;
        private static string s_PanelPointerTargetDiagnostic = "<none>";
        private static bool s_PanelPointerTargetIsSceneCanvas;
        private static bool s_PanelPointerRadialModeActive;
        private static bool s_PanelPointerLayoutMatches;
        private static bool s_PanelPointerAlreadyOwned;
        private static int s_PanelPointerHotControl;
        private static int s_PanelPointerSelfControl;
        private static int s_PanelPointerNearestControl;
        private static bool s_PanelPointerShouldCapture;
        private static PanelPickingRoute s_PickingDiagnosticRoute;

        /// <summary>
        /// UI Toolkit のパネルで先取りした自己中心／基準カメラ比較表示のポインター操作です。
        /// GPU Picking は Camera.current / HandleUtility の文脈が揃う次の SceneGUI でだけ実行します。
        /// </summary>
        private readonly struct PendingPanelPointerSelection
        {
            internal PendingPanelPointerSelection(
                Vector2 start,
                Vector2 end,
                EventModifiers modifiers,
                bool marquee,
                PanelPickingRoute route)
            {
                Start = start;
                End = end;
                Modifiers = modifiers;
                Marquee = marquee;
                Route = route;
            }

            internal Vector2 Start { get; }
            internal Vector2 End { get; }
            internal EventModifiers Modifiers { get; }
            internal bool Marquee { get; }
            internal PanelPickingRoute Route { get; }
        }

        /// <summary>
        /// Unity 6.5 では巨大な未ワープ Renderer の native picking が SceneView.beforeSceneGui
        /// より前で MouseDown を処理する場合があります。公開 UI Toolkit パネルの TrickleDown
        /// だけで入力を所有し、選択処理そのものは次の SceneGUI へ遅延します。
        /// </summary>
        private sealed class SceneViewPanelPointerRouter : IDisposable
        {
            private readonly SceneView m_SceneView;
            private VisualElement m_PanelRoot;
            private IMGUIContainer m_CaptureTarget;
            private int m_PointerId = -1;
            private Vector2 m_Start;
            private Vector2 m_Current;
            private EventModifiers m_Modifiers;
            private bool m_OwnsPointer;
            private bool m_Marquee;
            private PanelPickingRoute m_Route;
            private bool m_HasPending;
            private PendingPanelPointerSelection m_Pending;

            internal SceneViewPanelPointerRouter(SceneView sceneView)
            {
                m_SceneView = sceneView;
            }

            internal bool OwnsPointer => m_OwnsPointer;

            /// <summary>
            /// UI ToolkitがPointerUpを再送しないUnity 6.5経路では、同じ実入力のraw IMGUI
            /// MouseUpを使って保留選択を確定します。既にPointerUpで確定済みなら何もしません。
            /// </summary>
            internal bool ObserveOwnedImguiEvent(Event e, PanelPickingRoute route)
            {
                if (m_HasPending && m_Pending.Route == route)
                {
                    return true;
                }
                if (!m_OwnsPointer || m_Route != route || e == null)
                {
                    return false;
                }

                EventType type = e.type == EventType.Used ? e.rawType : e.type;
                if (type == EventType.MouseDrag)
                {
                    m_Current = e.mousePosition;
                    m_Modifiers = e.modifiers;
                    float distance = Vector2.Distance(m_Start, m_Current);
                    m_Marquee |= distance > MarqueeMinDragDistance;
                    s_PickingDiagnosticMouseDragSeen = true;
                    s_PickingDiagnosticMouseDragPosition = m_Current;
                    s_PickingDiagnosticMouseDragDistance = distance;
                    return true;
                }
                if (type == EventType.MouseUp && e.button == 0)
                {
                    m_Current = e.mousePosition;
                    m_Modifiers = e.modifiers;
                    bool marquee = ResolveSelfCenteredMarqueeForTesting(
                        m_Marquee, m_Start, m_Current);
                    m_Pending = new PendingPanelPointerSelection(
                        m_Start, m_Current, m_Modifiers, marquee, m_Route);
                    m_HasPending = true;
                    s_PickingDiagnosticMouseUpSeen = true;
                    s_PickingDiagnosticMouseUpMode = true;
                    s_PickingDiagnosticMouseUpState = true;
                    s_PickingDiagnosticMouseUpMarquee = marquee;
                    ReleasePointerCapture();
                    m_SceneView.Repaint();
                    return true;
                }
                if (type == EventType.Ignore)
                {
                    CancelActivePointer(clearPending: true);
                }
                return true;
            }

            internal bool TryGetActiveMarquee(out Rect rect)
            {
                rect = default;
                if (!m_OwnsPointer || !m_Marquee)
                {
                    return false;
                }

                rect = BuildRect(m_Start, m_Current);
                return true;
            }

            internal bool TryTakePending(out PendingPanelPointerSelection pending)
            {
                pending = m_Pending;
                if (!m_HasPending)
                {
                    return false;
                }

                m_HasPending = false;
                m_Pending = default;
                return true;
            }

            internal void EnsureRegistered()
            {
                VisualElement panelRoot = m_SceneView != null
                    ? m_SceneView.rootVisualElement.panel?.visualTree
                    : null;
                if (ReferenceEquals(panelRoot, m_PanelRoot))
                {
                    return;
                }

                Unregister();
                m_PanelRoot = panelRoot;
                if (m_PanelRoot == null)
                {
                    return;
                }

                m_PanelRoot.RegisterCallback<PointerDownEvent>(
                    OnPointerDown, TrickleDown.TrickleDown);
                m_PanelRoot.RegisterCallback<PointerMoveEvent>(
                    OnPointerMove, TrickleDown.TrickleDown);
                m_PanelRoot.RegisterCallback<PointerUpEvent>(
                    OnPointerUp, TrickleDown.TrickleDown);
                m_PanelRoot.RegisterCallback<PointerCancelEvent>(
                    OnPointerCancel, TrickleDown.TrickleDown);
                m_PanelRoot.RegisterCallback<PointerCaptureOutEvent>(
                    OnPointerCaptureOut, TrickleDown.TrickleDown);
                m_PanelRoot.RegisterCallback<DetachFromPanelEvent>(OnDetachFromPanel);
            }

            internal void CancelIfModeUnavailable(OmniViewState state)
            {
                PanelPickingRoute currentRoute = ResolvePanelPickingRoute(m_SceneView, state);
                bool activeRouteMatches = !m_OwnsPointer || currentRoute == m_Route;
                bool pendingRouteMatches = !m_HasPending || currentRoute == m_Pending.Route;
                if (currentRoute == PanelPickingRoute.None ||
                    !activeRouteMatches || !pendingRouteMatches)
                {
                    CancelActivePointer(clearPending: true);
                }
            }

            public void Dispose()
            {
                Unregister();
                m_HasPending = false;
                m_Pending = default;
            }

            private void OnPointerDown(PointerDownEvent pointerEvent)
            {
                IMGUIContainer canvas = pointerEvent?.target as IMGUIContainer;
                bool targetIsSceneCanvas = canvas != null &&
                    IsDescendantOf(canvas, m_SceneView?.rootVisualElement);
                OmniViewState state = m_SceneView != null
                    ? OmniViewStateRegistry.GetOrCreate(m_SceneView)
                    : null;
                PanelPickingRoute route = ResolvePanelPickingRoute(m_SceneView, state);
                ResolvePanelPickingLayout(
                    m_SceneView,
                    route,
                    out int pickingControl,
                    out bool layoutMatches,
                    out bool cachedLayoutMatches,
                    out bool cachedCaptureEligible,
                    out int cachedNearestControl);
                bool alreadyOwned = m_OwnsPointer ||
                    IsPickingControlOwned(route, m_SceneView);
                int hotControl = GUIUtility.hotControl;
                int nearestControl = ResolvePanelPointerNearestForTesting(
                    cachedLayoutMatches,
                    cachedCaptureEligible,
                    cachedNearestControl,
                    HandleUtility.nearestControl);
                bool shouldCapture = ShouldCapturePanelPointerForTesting(
                    pointerEvent?.button ?? -1,
                    pointerEvent?.altKey ?? false,
                    targetIsSceneCanvas,
                    route != PanelPickingRoute.None,
                    layoutMatches,
                    alreadyOwned,
                    hotControl,
                    pickingControl,
                    nearestControl);
                s_PanelPointerDownSeenCount++;
                s_PanelPointerTargetDiagnostic = DescribeTarget(
                    pointerEvent?.target as VisualElement,
                    m_SceneView?.rootVisualElement);
                s_PanelPointerTargetIsSceneCanvas = targetIsSceneCanvas;
                s_PanelPointerRadialModeActive = route != PanelPickingRoute.None;
                s_PanelPointerLayoutMatches = layoutMatches;
                s_PanelPointerAlreadyOwned = alreadyOwned;
                s_PanelPointerHotControl = hotControl;
                s_PanelPointerSelfControl = pickingControl;
                s_PanelPointerNearestControl = nearestControl;
                s_PanelPointerShouldCapture = shouldCapture;
                s_PickingDiagnosticRoute = route;

                if (!shouldCapture)
                {
                    return;
                }

                m_CaptureTarget = canvas;
                m_PointerId = pointerEvent.pointerId;
                m_Start = ToCanvasPosition(canvas, pointerEvent.position);
                m_Current = m_Start;
                m_Modifiers = BuildModifiers(pointerEvent);
                m_Marquee = false;
                m_Route = route;
                m_OwnsPointer = true;
                m_HasPending = false;
                m_Pending = default;
                m_CaptureTarget.CapturePointer(m_PointerId);

                s_PickingDiagnosticMouseDownSeen = true;
                s_PickingDiagnosticMouseDownMode = true;
                s_PickingDiagnosticMouseDownState = true;
                s_PickingDiagnosticMouseDownCaptured = true;
                s_PickingDiagnosticMouseDownPosition = m_Start;
                s_PickingDiagnosticMouseDragPosition = m_Start;
                s_PickingDiagnosticMouseDragDistance = 0.0f;
                s_PickingDiagnosticMouseUpMarquee = false;

                Consume(pointerEvent);
            }

            private void OnPointerMove(PointerMoveEvent pointerEvent)
            {
                if (!IsOwnedPointer(pointerEvent?.pointerId ?? -1))
                {
                    return;
                }

                m_Current = ToCanvasPosition(m_CaptureTarget, pointerEvent.position);
                m_Modifiers = BuildModifiers(pointerEvent);
                float distance = Vector2.Distance(m_Start, m_Current);
                m_Marquee |= distance > MarqueeMinDragDistance;
                s_PickingDiagnosticMouseDragSeen = true;
                s_PickingDiagnosticMouseDragPosition = m_Current;
                s_PickingDiagnosticMouseDragDistance = distance;
                m_SceneView.Repaint();
                Consume(pointerEvent);
            }

            private void OnPointerUp(PointerUpEvent pointerEvent)
            {
                if (!IsOwnedPointer(pointerEvent?.pointerId ?? -1) || pointerEvent.button != 0)
                {
                    return;
                }

                m_Current = ToCanvasPosition(m_CaptureTarget, pointerEvent.position);
                m_Modifiers = BuildModifiers(pointerEvent);
                bool marquee = ResolveSelfCenteredMarqueeForTesting(
                    m_Marquee, m_Start, m_Current);
                m_Pending = new PendingPanelPointerSelection(
                    m_Start, m_Current, m_Modifiers, marquee, m_Route);
                m_HasPending = true;
                s_PickingDiagnosticMouseUpSeen = true;
                s_PickingDiagnosticMouseUpMode = true;
                s_PickingDiagnosticMouseUpState = true;
                s_PickingDiagnosticMouseUpMarquee = marquee;

                ReleasePointerCapture();
                m_SceneView.Repaint();
                Consume(pointerEvent);
            }

            private void OnPointerCancel(PointerCancelEvent pointerEvent)
            {
                if (!IsOwnedPointer(pointerEvent?.pointerId ?? -1))
                {
                    return;
                }

                CancelActivePointer(clearPending: true);
                Consume(pointerEvent);
            }

            private void OnPointerCaptureOut(PointerCaptureOutEvent pointerEvent)
            {
                if (m_OwnsPointer && pointerEvent != null &&
                    pointerEvent.pointerId == m_PointerId)
                {
                    CancelActivePointer(clearPending: true);
                }
            }

            private void OnDetachFromPanel(DetachFromPanelEvent evt)
            {
                // 子のラベル更新はパネル破棄ではありません。確定待ちのクリックを保持します。
                if (!ReferenceEquals(evt.target, m_PanelRoot)) return;
                CancelActivePointer(clearPending: true);
                m_PanelRoot = null;
            }

            private void CancelActivePointer(bool clearPending)
            {
                ReleasePointerCapture();
                if (clearPending)
                {
                    m_HasPending = false;
                    m_Pending = default;
                }
            }

            private void ReleasePointerCapture()
            {
                IMGUIContainer target = m_CaptureTarget;
                int pointerId = m_PointerId;
                m_CaptureTarget = null;
                m_PointerId = -1;
                m_OwnsPointer = false;
                m_Marquee = false;
                m_Route = PanelPickingRoute.None;
                if (target != null && pointerId >= 0 && target.HasPointerCapture(pointerId))
                {
                    target.ReleasePointer(pointerId);
                }
            }

            private bool IsOwnedPointer(int pointerId) =>
                m_OwnsPointer && pointerId >= 0 && pointerId == m_PointerId;

            private void Unregister()
            {
                CancelActivePointer(clearPending: true);
                if (m_PanelRoot == null)
                {
                    return;
                }

                m_PanelRoot.UnregisterCallback<PointerDownEvent>(
                    OnPointerDown, TrickleDown.TrickleDown);
                m_PanelRoot.UnregisterCallback<PointerMoveEvent>(
                    OnPointerMove, TrickleDown.TrickleDown);
                m_PanelRoot.UnregisterCallback<PointerUpEvent>(
                    OnPointerUp, TrickleDown.TrickleDown);
                m_PanelRoot.UnregisterCallback<PointerCancelEvent>(
                    OnPointerCancel, TrickleDown.TrickleDown);
                m_PanelRoot.UnregisterCallback<PointerCaptureOutEvent>(
                    OnPointerCaptureOut, TrickleDown.TrickleDown);
                m_PanelRoot.UnregisterCallback<DetachFromPanelEvent>(OnDetachFromPanel);
                m_PanelRoot = null;
            }

            private static bool IsDescendantOf(
                VisualElement element, VisualElement expectedAncestor)
            {
                for (VisualElement current = element;
                     current != null;
                     current = current.parent)
                {
                    if (ReferenceEquals(current, expectedAncestor))
                    {
                        return true;
                    }
                }

                return false;
            }

            private static string DescribeTarget(
                VisualElement element, VisualElement sceneViewRoot)
            {
                if (element == null)
                {
                    return "<null>";
                }

                var parts = new List<string>(6);
                for (VisualElement current = element;
                     current != null && parts.Count < 6;
                     current = current.parent)
                {
                    parts.Add(
                        $"{current.GetType().Name}#{current.name ?? string.Empty}" +
                        (ReferenceEquals(current, sceneViewRoot) ? "[SceneRoot]" : string.Empty));
                }

                return string.Join(" <- ", parts);
            }

            private static Vector2 ToCanvasPosition(
                VisualElement canvas, Vector3 panelPosition)
            {
                return canvas != null
                    ? canvas.WorldToLocal(new Vector2(panelPosition.x, panelPosition.y))
                    : new Vector2(panelPosition.x, panelPosition.y);
            }

            private static EventModifiers BuildModifiers(IPointerEvent pointerEvent)
            {
                EventModifiers modifiers = EventModifiers.None;
                if (pointerEvent.shiftKey) modifiers |= EventModifiers.Shift;
                if (pointerEvent.ctrlKey) modifiers |= EventModifiers.Control;
                if (pointerEvent.commandKey) modifiers |= EventModifiers.Command;
                if (pointerEvent.altKey) modifiers |= EventModifiers.Alt;
                return modifiers;
            }

            private static Rect BuildRect(Vector2 start, Vector2 end)
            {
                return new Rect(
                    Mathf.Min(start.x, end.x),
                    Mathf.Min(start.y, end.y),
                    Mathf.Abs(end.x - start.x),
                    Mathf.Abs(end.y - start.y));
            }

            private static void Consume(EventBase pointerEvent)
            {
                // StopPropagation は同じ panel root に登録された検証observerを残しつつ、
                // Scene View本体のnative pickingへ入力が降りることだけを防ぎます。
                // PreventDefault は Unity 6.5 で非推奨になったため、同じ「既定動作を行わせない」
                // 意味を FocusController.IgnoreEvent で表します。
                pointerEvent.StopPropagation();
                (pointerEvent.target as VisualElement)?.focusController?.IgnoreEvent(pointerEvent);
            }
        }

        private static readonly Dictionary<SceneView, SceneViewPanelPointerRouter>
            s_PanelPointerRouters = new();

        internal static string SelfCenteredPickingDiagnostic =>
            $"route={s_PickingDiagnosticRoute}; " +
            $"down(seen={s_PickingDiagnosticMouseDownSeen}, " +
            $"mode={s_PickingDiagnosticMouseDownMode}, state={s_PickingDiagnosticMouseDownState}, " +
            $"captured={s_PickingDiagnosticMouseDownCaptured}, " +
            $"generated={s_PickingDiagnosticMouseDownGenerated}, " +
            $"resolved={s_PickingDiagnosticMouseDownResolved}, " +
            $"nearest={s_PickingDiagnosticMouseDownNearest}); " +
            $"drag(seen={s_PickingDiagnosticMouseDragSeen}, " +
            $"start={s_PickingDiagnosticMouseDownPosition}, " +
            $"last={s_PickingDiagnosticMouseDragPosition}, " +
            $"distance={s_PickingDiagnosticMouseDragDistance:G9}); " +
            $"up(seen={s_PickingDiagnosticMouseUpSeen}, mode={s_PickingDiagnosticMouseUpMode}, " +
            $"state={s_PickingDiagnosticMouseUpState}, applied={s_PickingDiagnosticMouseUpApplied}, " +
            $"resolved={s_PickingDiagnosticMouseUpResolved}, hot={s_PickingDiagnosticMouseUpHot}, " +
            $"marquee={s_PickingDiagnosticMouseUpMarquee}); " +
            $"promotion(calls={s_PickingPromotionCallCount}, applied={s_PickingPromotionAppliedCount}, " +
            $"layout={s_PickingPromotionLayoutMatches}, should={s_PickingPromotionShouldApply}, " +
            $"self={s_PickingPromotionSelfControl}, before/afterGizmo=" +
            $"{s_PickingPromotionNearestBeforeGizmos}/{s_PickingPromotionNearestAfterGizmos}, " +
            $"before/afterAdd={s_PickingPromotionNearestBeforeAdd}/" +
            $"{s_PickingPromotionNearestAfterAdd}); " +
            $"input(calls={s_PickingInputCallCount}, type/raw=" +
            $"{s_PickingInputLastType}/{s_PickingInputLastRawType}, " +
            $"button={s_PickingInputLastButton}, pos={s_PickingInputLastPosition}, " +
            $"nonPassive={s_PickingInputLastNonPassiveType}/" +
            $"{s_PickingInputLastNonPassiveRawType}, used={s_PickingInputUsedCount}); " +
            $"panel(seen={s_PanelPointerDownSeenCount}, target=" +
            $"{s_PanelPointerTargetDiagnostic}, canvas={s_PanelPointerTargetIsSceneCanvas}, " +
            $"radial={s_PanelPointerRadialModeActive}, layout={s_PanelPointerLayoutMatches}, " +
            $"owned={s_PanelPointerAlreadyOwned}, hot={s_PanelPointerHotControl}, " +
            $"self/nearest={s_PanelPointerSelfControl}/{s_PanelPointerNearestControl}, " +
            $"capture={s_PanelPointerShouldCapture})";

        // クリックと矩形ドラッグの判別しきい値（ピクセル）。
        private const float MarqueeMinDragDistance = 5f;
        private const float SelfCenteredSelectionFrustumPixelPadding = 2f;
        private const float SelfCenteredSelectionFrustumRelativeExtentPadding = 1.0e-6f;
        // Unity Renderer pickingは画面上の実ヒットを距離0で登録します。同じ0では
        // 登録順に依存して後段のnative controlへMouseDownを奪われるため、Logical
        // ギズモの非ヒットを確認した後だけ厳密に手前へ昇格します。
        internal const float SelfCenteredPickingPromotionDistanceForTesting = -1.0f;

        // ── 対数側ギズモのドラッグ開始スナップショット ──────────────────────
        //
        // ハンドルを掴んでいる間、書き込みは常に「ここに保存した開始姿勢＋総変化量」で行います。
        // これも矩形選択の状態と同じくイベントを跨いで保持するので、Repaint のリセット対象に
        // 混ぜてはいけません。
        private static DragPose[] s_DragStartPoses;
        private static Transform[] s_DragSnapshotTargets;
        private static Vector3 s_DragStartPivot;
        private static LogicalVector3 s_DragStartPivotRelative;

        // ドラッグ開始時のワープ後ピボット。移動ハンドルへはドラッグ中この凍結値を渡します
        // （DrawRadialMoveHandle の remarks 参照）。
        private static Vector3 s_DragStartWarpedPivot;
        private static LogicalPosition3 s_DragStartLogicalPivot;
        private static bool s_HasDragStartLogicalPivot;
        private static Vector3 s_DragStartReferenceScale;
        private static int s_DragSnapshotControl = -1;

        // ── 実ギズモLayout診断 ───────────────────────────────────────────
        // 外部SendInputで見えているハンドルを掴むため、Layoutで確定した投影点だけを
        // 固定長structへ保存します。毎フレームのList、Renderer探索、Repaint要求は行いません。
        private static bool s_CurrentGizmoGeometryValid;
        private static EntityId s_CurrentGizmoSceneViewId;
        private static Tool s_CurrentGizmoTool;
        private static EntityId s_CurrentGizmoTargetEntityId;
        private static Vector3 s_CurrentGizmoWarpedPivot;
        private static Quaternion s_CurrentGizmoHandleRotation;
        private static int s_GizmoLayoutRevision;
        private static RadialGizmoLayoutSnapshot s_LastGizmoLayoutSnapshot;

        // ── 打ち切りの集計（オーバーレイの「なぜ描かれないか」表示用）────────
        private static int s_CandidateCount;
        private static int s_SkippedCount;
        private static int s_ConnectionVertexCount;
        private static bool s_StatsValid;

        /// <summary>直近の SceneGUI で画面内にあった対象数です。</summary>
        internal static int CandidateCount => s_CandidateCount;

        /// <summary>直近の SceneGUI で負荷上限により描けなかった対象数です。</summary>
        internal static int SkippedCount => s_SkippedCount;

        /// <summary>直近のSceneGUIでGPU接続線へ投入した頂点対の数です。</summary>
        internal static int ConnectionVertexCount => s_ConnectionVertexCount;

        /// <summary>現在存在するStandard Shadingプロキシ数です。</summary>
        internal static int StandardProxyCount => s_Proxies.Count;

        /// <summary>
        /// 上の集計が<b>直近の SceneGUI で実際に取られたもの</b>かどうかです。
        /// </summary>
        /// <remarks>
        /// 集計は <see cref="DrawComparisons"/> の中でしか代入されません。早期return では
        /// そこを通らないため、放っておくと<b>前回の値が取り残されます</b>。
        /// 「集計が無い」と「0件だった」を混ぜると、オーバーレイが
        /// 「比較対象が見つかりません」と嘘をつきます。読む側は必ずこれを見てから件数を
        /// 解釈してください。
        /// </remarks>
        internal static bool StatsValid => s_StatsValid;

        static LogicalLinearReferenceMeshRenderer()
        {
            SceneView.duringSceneGui += OnSceneGui;

            // 隠蔽とプロキシの後始末は、どの経路で抜けても必ず通す必要があります。
            // SceneVisibilityManager の隠蔽は Unity 側で永続する一方、何を隠したかの記録
            // （s_SceneViewHidden）はメモリ上にしか無いため、隠したまま Editor を閉じると
            // 次回起動時に記録が空になり、二度と復元されません。
            AssemblyReloadEvents.beforeAssemblyReload += RemoveAllProxiesAndRestoreRenderers;
            AssemblyReloadEvents.beforeAssemblyReload += DisposePanelPointerRouters;
            EditorApplication.quitting += RemoveAllProxiesAndRestoreRenderers;
            EditorApplication.quitting += DisposePanelPointerRouters;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened += OnSceneOpenedForCleanup;
            UnityEditor.SceneManagement.EditorSceneManager.sceneUnloaded += OnSceneUnloadedForCleanup;

            RenderPipelineManager.beginCameraRendering += OnBeginCameraRenderingProxy;
            RenderPipelineManager.endCameraRendering += OnEndCameraRenderingProxy;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            // Enter Play Mode Options でドメインリロードを無効化していると
            // beforeAssemblyReload が発火しないため、ここでも明示的に復元します。
            if (change == PlayModeStateChange.ExitingEditMode ||
                change == PlayModeStateChange.EnteredEditMode)
            {
                DisposePanelPointerRouters();
                RemoveAllProxiesAndRestoreRenderers();
            }
        }

        private static void OnSceneOpenedForCleanup(
            UnityEngine.SceneManagement.Scene _,
            UnityEditor.SceneManagement.OpenSceneMode __)
        {
            DisposePanelPointerRouters();
            RemoveAllProxiesAndRestoreRenderers();
        }

        private static void OnSceneUnloadedForCleanup(UnityEngine.SceneManagement.Scene _)
        {
            DisposePanelPointerRouters();
            RemoveAllProxiesAndRestoreRenderers();
        }

        // ── 毎フレームの入口 ──────────────────────────────────────────────

        private static void OnSceneGui(SceneView sceneView)
        {
            if (sceneView == null || sceneView.camera == null)
            {
                return;
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            if (state == null)
            {
                ReleaseComparisonPickingControl(sceneView);
                return;
            }

            // 基準カメラが「シーンビュー」のとき、およびOmniオーバーレイを非表示にした間は
            // 比較表示そのものを止めます。前者はワープ中心が Scene View カメラ自身だと、
            // 全頂点は視線上を滑るだけで透視投影後の位置が変わらず、Standard と Radial は
            // 同一ピクセルに落ちるため比較の意味がありません。後者はオーバーレイ非表示＝
            // Unity標準描画という仕様（RadialGlobalEditorDriver.ResolveDriver参照）に、
            // 比較表示（実物の隠蔽・プロキシ描画）も揃えるためです。
            if (!state.UseGameCameraAsWarpCenter || state.OverlayHidden)
            {
                // 自己中心のRadial表示では比較用ハイライトを一切描きません。比較表示から
                // 切り替えた直後に選択集合だけが残ると、選択解除後にも輪郭が残ったように
                // 見えるため、ここで明示的に空へ戻します。
                ReleaseComparisonPickingControl(sceneView);
                s_SelectedObjects.Clear();
                s_SelectedHighlightDrawn = false;
                s_StatsValid = false;
                RemoveAllProxiesAndRestoreRenderers();
                return;
            }

            if (!TryResolveCurve(state, out Camera warpCamera, out RadialSettings curve))
            {
                ReleaseComparisonPickingControl(sceneView);
                s_SelectedObjects.Clear();
                s_SelectedHighlightDrawn = false;
                s_StatsValid = false;
                RemoveAllProxiesAndRestoreRenderers();
                return;
            }

            bool standardActive = state.StandardDisplayMode != OmniMeshDisplayMode.None;
            bool radialActive = state.RadialDisplayMode != OmniMeshDisplayMode.None;
            // 実物を隠すかどうかは**Radial側の表示モードだけ**で決まります。
            // Radial=Shading は Scene View の通常 URP 描画（GPU の実物）そのものを「Radial側の絵」
            // として使うので隠しません。Radial=Wireframe/None はどちらも「実物を出すな」という
            // 表示指定なので隠します。
            //
            // 両方Noneは「Standardも Radialも描かない」という指定であり、対象が1つも映らないのが
            // 正しい状態です（背景・グリッド・ギズモは残ります）。ここに
            // 「(standardActive || radialActive) &&」を足すと両方Noneで実物が復活し、
            // Radial=Shadingと見分けが付かなくなります。
            bool hideSceneViewRenderers = state.RadialDisplayMode != OmniMeshDisplayMode.Shading;
            SyncSceneViewHiding(hideSceneViewRenderers);
            if (!standardActive && !radialActive && !state.ConnectionWireEnabled)
            {
                // 描くものが1つも無いので走査を打ち切ります。隠蔽は上で決めた指定
                // （Radial=Noneなら隠したまま）を必ず維持するため、プロキシだけを破棄します。
                s_StatsValid = false;
                RemoveAllProxiesOnly();
                return;
            }

            s_SelectedObjects.Clear();
            GameObject[] selectedObjects = Selection.gameObjects;
            for (int i = 0; i < selectedObjects.Length; i++)
            {
                s_SelectedObjects.Add(selectedObjects[i]);
            }

            // 対数側の Transform ギズモは、Standard 側のクリック判定より**先**に処理します。
            // ハンドルを先に登録しておくことで、HandleUtility の最近傍コントロール調停
            // （HandlePicking が AddDefaultControl で参加しているもの）において、
            // ハンドル上のクリックがレイキャストより優先されます。
            int nearestBeforeLogicalGizmos = HandleUtility.nearestControl;
            if (radialActive)
            {
                DrawRadialTransformGizmos(
                    state, sceneView, warpCamera.transform.position, curve);
            }
            int nearestAfterLogicalGizmos = HandleUtility.nearestControl;

            // クリック選択・矩形選択・選択解除は Repaint より前に処理します
            // （マウスイベントは Repaint とは別のイベントとして来るため、下のゲートより後ろに
            // 置くと一度も走りません）。
            if (HandlePicking(
                    state, sceneView, warpCamera, curve,
                    nearestBeforeLogicalGizmos, nearestAfterLogicalGizmos))
            {
                return;
            }

            // 頂点投影とプロキシ更新は Repaint のときだけ行います。
            // duringSceneGui は1フレームに Layout / Repaint / MouseMove / MouseDrag と
            // 何度も来るため、ここをゲートしないと**まったく同じ計算を1フレームに
            // 3〜5回**繰り返します（Layout では画面に1ピクセルも出ないのに走ります）。
            // PruneStaleProxies は「今フレーム触られなかったプロキシ」を消すので、
            // 描画パスを通らないこの経路で呼んではいけません。
            if (Event.current == null || Event.current.type != EventType.Repaint)
            {
                return;
            }

            int linesDrawn = 0;
            s_TouchedThisFrame.Clear();
            s_ProxySetChanged = false;
            s_SelectedHighlightDrawn = false;

            DrawComparisons(state, warpCamera, sceneView, curve, ref linesDrawn);
            s_ConnectionVertexCount = linesDrawn;

            PruneStaleProxies();

            // プロキシの増減は、この Repaint の**カメラ描画が終わった後**に起きています
            // （duringSceneGui は SceneView.OnGUI の中で DoDrawSceneView の後に呼ばれます）。
            // つまり生成したプロキシは今回の絵には映らず、破棄したプロキシは今回の絵に
            // まだ映っています。もう一度だけ描き直させないと、標準をShadingにした直後に
            // 「マウスを動かすまで何も出ない」状態になります。
            // 増減が無いフレームでは要求しないので、無限に再描画し続けることはありません。
            if (s_ProxySetChanged)
            {
                sceneView.Repaint();
            }

            // 明滅演出のための再描画。間引き間隔は用途で変えます。
            //
            // 選択中の輪郭は「選択されていることが分かる」ための表示なので、点滅が認識できる
            // 速さが要ります。パルスの周期は約2秒なので、1秒間隔では周期あたり2サンプルしか
            // 取れず段階的にしか変化しません（ナイキスト境界そのもの）。そこで選択中の輪郭を
            // 描いたフレームだけ0.1秒間隔へ上げます。
            //
            // 逆に接続線だけのときは1秒のままにします。接続線は常時出ている背景的な演出で、
            // 対象数に比例したGPU描画を伴うため、頻度を上げる価値がありません。
            // どちらも無いフレームでは再描画を要求しないので、何も選択していない間の
            // コストは増えません。
            bool wantsRepaint = linesDrawn > 0 || s_SelectedHighlightDrawn;
            if (wantsRepaint)
            {
                double interval = s_SelectedHighlightDrawn ? 0.1 : 1.0;
                double now = EditorApplication.timeSinceStartup;
                if (now - s_LastRepaintTime >= interval)
                {
                    s_LastRepaintTime = now;
                    SceneView.RepaintAll();
                }
            }
        }

        /// <summary>
        /// 対数側（ワープ後の位置）へ Transform ギズモを出し、操作を実プロパティへ書き戻します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// Unity 標準の Transform ギズモは <c>transform.position</c>（＝ワープ前の実座標）に出るため、
        /// 比較表示では Standard 側の絵にだけ付きます。対数側の絵を見ながら操作できるように、
        /// ワープ後の位置にもう1組出します。
        /// </para>
        /// <para>
        /// <b>ワープが掛かるのは位置だけです。</b>移動はドラッグ結果を
        /// <see cref="RadialSettings.TryUnmap"/> で実座標へ戻す必要がありますが、回転とスケールは
        /// <c>rotation</c>／<c>localScale</c> という実プロパティをそのまま編集するだけで正しく、
        /// 逆写像を通しません。
        /// </para>
        /// <para>
        /// <see cref="RadialSettings.TryMap"/> と <see cref="RadialSettings.TryUnmap"/> は
        /// モード分岐も View Scale の扱いも対称で、CPU側はLogical入力から描画用floatへ写像します。
        /// 写像域外で <c>TryUnmap</c> が false のときは
        /// <b>何も書きません</b>。壊れた座標を Transform へ入れると、そのオブジェクトが二度と
        /// 画面へ戻らなくなります。
        /// </para>
        /// <para>
        /// <b>ハンドルの形は画面上の見た目と重なりません。</b>対数ワープは距離に応じて圧縮率が
        /// 変わる非剛体変換なので、回転リングの円やスケールの箱は歪んだシルエットと一致しません。
        /// これは仕様です。ハンドルは「どの軸をどちら向きに動かすか」を示す操作具で、編集される
        /// 値（<c>rotation</c>／<c>localScale</c>）は歪みと無関係に厳密です。
        /// </para>
        /// <para>
        /// 操作対象は Unity 標準ツールと同じ集合（<see cref="SelectionMode.TopLevel"/> で絞った
        /// 選択中の全 Transform）で、ピボットも <see cref="Tools.handlePosition"/> をそのまま使います。
        /// </para>
        /// <para>
        /// <b>ドラッグ中は「開始時のスナップショット＋総変化量」で書きます。</b>毎フレームの差分を
        /// 現在値へ足す実装にすると、非アクティブ側の対象で差分が累積して暴走します（前身の
        /// ScaleSpace 実装が実際にこのバグを持っており、同ファイルの別所に「毎フレーム再計算される
        /// 位置を基準にすると総移動量が微小増分になりテレポートする」という記録が残っています）。
        /// </para>
        /// <para>
        /// <paramref name="warpCenter"/>はワープ中心のワールド座標だけを必要とします。比較表示
        /// （基準カメラを持つ）と自己中心Radial（基準カメラ＝Scene Viewカメラ自身）の両方から
        /// 呼ばれるため、<see cref="Camera"/>ではなく解決済みの<see cref="Vector3"/>を受け取ります。
        /// <see cref="OmniMeshDisplayMode.None"/>のガードは呼び出し側の責務です
        /// （自己中心呼び出しには対応する表示モードの概念が無いため）。
        /// </para>
        /// </remarks>
        private static void DrawRadialTransformGizmos(
            OmniViewState state, SceneView sceneView, Vector3 warpCenter, in RadialSettings curve)
        {
            // ハンドルを離したらスナップショットを捨てます。掴んでいない間も残しておくと、
            // 同じハンドルを再び掴んだときに（hotControl の ID と対象の並びが前回と一致するため）
            // 前回の開始姿勢を使い回してしまい、対象が前回のドラッグ開始位置へ飛びます。
            if (GUIUtility.hotControl == 0)
            {
                s_DragStartPoses = null;
                s_DragSnapshotTargets = null;
                s_DragSnapshotControl = -1;
            }

            Tool tool = Tools.current;
            if (tool != Tool.Move && tool != Tool.Rotate &&
                tool != Tool.Scale && tool != Tool.Transform)
            {
                return;
            }

            // Unity 標準ツールが動かすのと同じ集合です。TopLevel で絞らないと、親も選ばれている
            // 子へ二重に変換が掛かります。
            Transform[] targets = Selection.GetTransforms(
                SelectionMode.TopLevel | SelectionMode.Editable | SelectionMode.ExcludePrefab);
            if (targets == null || targets.Length == 0)
            {
                return;
            }

            // ピボットは Unity が pivotMode（Pivot／Center）を反映して返す実座標をそのまま使います。
            // 自前で重心を計算すると標準側ギズモと位置がズレます。
            Vector3 pivot = Tools.handlePosition;
            LogicalVector3 logicalPivotRelative;
            if (TryResolveLogicalGizmoPivot(
                    state,sceneView,targets,warpCenter,curve,out Vector3 logicalWarpedPivot,
                    out LogicalVector3 resolvedPivotRelative))
            {
                logicalPivotRelative = resolvedPivotRelative;
            }
            else if (!LogicalVector3.TryFromFloat3(
                         ToFloat3(pivot - warpCenter), out logicalPivotRelative) ||
                     !curve.TryMap(logicalPivotRelative, out float3 mappedPivot))
            {
                return;
            }
            else
            {
                logicalWarpedPivot = warpCenter + ToVector3(mappedPivot);
            }

            Vector3 warpedPivot = logicalWarpedPivot;

            // 向きは Tools.handleRotation を使います。Unity が Global／Local のピボットモードを
            // 反映して返すものなので、標準側のギズモと同じ向きで並びます。
            Quaternion handleRotation = Tools.handleRotation;

            // 実入力検証は、製品ハンドルと別の推測座標を持ってはいけません。同じLayoutで
            // 解決したpivot／rotationを固定長診断へ渡し、外部入力はその投影点だけを使います。
            if (Event.current != null && Event.current.type == EventType.Layout &&
                s_CurrentGizmoSceneViewId == sceneView.GetEntityId())
            {
                s_CurrentGizmoGeometryValid = true;
                s_CurrentGizmoTool = tool;
                s_CurrentGizmoTargetEntityId =
                    Selection.activeGameObject != null
                        ? Selection.activeGameObject.GetEntityId()
                        : EntityId.None;
                s_CurrentGizmoWarpedPivot = warpedPivot;
                s_CurrentGizmoHandleRotation = handleRotation;
            }

            if (tool == Tool.Move || tool == Tool.Transform)
            {
                DrawRadialMoveHandle(
                    targets, pivot, logicalPivotRelative,
                    warpedPivot, handleRotation, curve);
            }

            if (tool == Tool.Rotate || tool == Tool.Transform)
            {
                DrawRadialRotateHandle(targets, pivot, warpedPivot, handleRotation);
            }

            if (tool == Tool.Scale || tool == Tool.Transform)
            {
                DrawRadialScaleHandle(targets, pivot, warpedPivot, handleRotation);
            }
        }

        /// <summary>
        /// 比較表示ではない、自己中心Radial（基準カメラ＝Scene Viewカメラ自身）向けの入口です。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <see cref="ShouldSuppressStandardTransformTools"/>相当のロジックがRadialモードでは
        /// Unity標準ギズモを常に抑制する一方、<see cref="DrawRadialTransformGizmos"/>本体は
        /// 比較表示（<c>UseGameCameraAsWarpCenter</c>）専用の呼び出し元からしか到達できず、
        /// 通常のRadial Scene Viewではギズモが一切出ない隙間があった。ここはその隙間を埋める
        /// 専用の入口で、比較表示側の副作用（プロキシ生成・ハイライト・ピッキング横取り等）は
        /// 一切呼ばない。
        /// </para>
        /// <para>
        /// <b>warpCenterには<see cref="RadialGlobalEditorAnchor.Current"/>の位置を使います。</b>
        /// <c>sceneView.camera.transform.position</c>を直接使ってはいけません——
        /// <c>SceneViewLogicalViewportController</c>の仮想ビューポート機構が、Repaint以外の
        /// あらゆるイベント（MouseDown/MouseDrag等）でも<c>sceneView.pivot</c>を固定小数点の
        /// 正本から再計算し直すため、1回のドラッグ操作の最中でもカメラ位置が微妙にズレ得ます。
        /// GPUが実際に描画で使うcamera frameは直近のRepaintでだけ更新されるこのアンカー
        /// GameObjectの位置を基準にするため、ここを基準にすればドラッグ全体を通じて
        /// 不変な値になり、表示位置とドラッグ結果の逆変換が食い違いません。
        /// </para>
        /// <para>
        /// 選択にLogicalTransform祖先を持つ対象が1つも無ければ何もしません。そうした選択は
        /// <see cref="ShouldSuppressStandardTransformTools"/>がUnity標準ギズモを抑制しないため、
        /// ここでも描くと二重にギズモが出てしまいます。
        /// </para>
        /// </remarks>
        internal static void DrawSelfCenteredRadialGizmos(SceneView sceneView, OmniViewState state)
        {
            if (EditorApplication.isPlaying ||
                sceneView == null || sceneView.camera == null || state == null ||
                state.UseGameCameraAsWarpCenter ||
                state.SceneViewMode != SceneViewWarpMode.Radial ||
                !SelectionHasLogicalOwner())
            {
                return;
            }

            RadialCamera anchor = RadialGlobalEditorAnchor.Current;
            if (anchor == null)
            {
                return;
            }

            RadialSettings curve = LogicalWarpCameraSelection.ResolveEffectiveRadialCurve(state);
            DrawRadialTransformGizmos(state, sceneView, anchor.transform.position, curve);
        }

        /// <summary>
        /// 自己中心RadialギズモのLayout取得を開始します。呼び出しごとに前回geometryを無効化し、
        /// 選択なし・モード不一致で早期returnしても古い端点を再利用させません。
        /// </summary>
        internal static void BeginSelfCenteredRadialGizmoLayoutCapture(SceneView sceneView)
        {
            if (Event.current == null || Event.current.type != EventType.Layout)
            {
                return;
            }

            s_CurrentGizmoGeometryValid = false;
            s_CurrentGizmoSceneViewId = sceneView != null
                ? sceneView.GetEntityId()
                : EntityId.None;
            s_CurrentGizmoTool = Tool.None;
            s_CurrentGizmoTargetEntityId = EntityId.None;
            s_CurrentGizmoWarpedPivot = default;
            s_CurrentGizmoHandleRotation = Quaternion.identity;
        }

        /// <summary>
        /// Handles登録直後の投影形状とControl調停を、割り当てなしで1件保存します。
        /// </summary>
        internal static void RecordSelfCenteredRadialGizmoLayout(
            SceneView sceneView,
            int nearestBefore,
            int nearestAfter)
        {
            if (Event.current == null || Event.current.type != EventType.Layout ||
                sceneView == null)
            {
                return;
            }

            EntityId sceneViewId = sceneView.GetEntityId();
            bool valid = s_CurrentGizmoGeometryValid &&
                s_CurrentGizmoSceneViewId == sceneViewId;
            float handleSize = valid
                ? HandleUtility.GetHandleSize(s_CurrentGizmoWarpedPivot)
                : 0.0f;
            valid &= float.IsFinite(handleSize) && handleSize > 0.0f;

            Vector2 pivot = default;
            Vector2 xTip = default;
            Vector2 yTip = default;
            Vector2 zTip = default;
            Vector2 rotateXStart = default;
            Vector2 rotateXEnd = default;
            Vector2 rotateYStart = default;
            Vector2 rotateYEnd = default;
            Vector2 rotateZStart = default;
            Vector2 rotateZEnd = default;
            if (valid)
            {
                Vector3 x = s_CurrentGizmoHandleRotation * Vector3.right;
                Vector3 y = s_CurrentGizmoHandleRotation * Vector3.up;
                Vector3 z = s_CurrentGizmoHandleRotation * Vector3.forward;
                Vector3 centre = s_CurrentGizmoWarpedPivot;
                float axisTipExtent = handleSize *
                    GetAxisVisualExtentFactorForTesting(s_CurrentGizmoTool);
                pivot = HandleUtility.WorldToGUIPoint(centre);
                xTip = HandleUtility.WorldToGUIPoint(centre + (x * axisTipExtent));
                yTip = HandleUtility.WorldToGUIPoint(centre + (y * axisTipExtent));
                zTip = HandleUtility.WorldToGUIPoint(centre + (z * axisTipExtent));

                const float rotationProbeDegrees = 18.0f;
                rotateXStart = HandleUtility.WorldToGUIPoint(centre + (y * handleSize));
                rotateXEnd = HandleUtility.WorldToGUIPoint(
                    centre + (s_CurrentGizmoHandleRotation *
                        (Quaternion.AngleAxis(rotationProbeDegrees, Vector3.right) *
                         Vector3.up) * handleSize));
                rotateYStart = HandleUtility.WorldToGUIPoint(centre + (z * handleSize));
                rotateYEnd = HandleUtility.WorldToGUIPoint(
                    centre + (s_CurrentGizmoHandleRotation *
                        (Quaternion.AngleAxis(rotationProbeDegrees, Vector3.up) *
                         Vector3.forward) * handleSize));
                rotateZStart = HandleUtility.WorldToGUIPoint(centre + (x * handleSize));
                rotateZEnd = HandleUtility.WorldToGUIPoint(
                    centre + (s_CurrentGizmoHandleRotation *
                        (Quaternion.AngleAxis(rotationProbeDegrees, Vector3.forward) *
                         Vector3.right) * handleSize));

                valid = IsFinite(pivot) && IsFinite(xTip) && IsFinite(yTip) &&
                    IsFinite(zTip) && IsFinite(rotateXStart) &&
                    IsFinite(rotateXEnd) && IsFinite(rotateYStart) &&
                    IsFinite(rotateYEnd) && IsFinite(rotateZStart) &&
                    IsFinite(rotateZEnd);
            }

            s_GizmoLayoutRevision++;
            s_LastGizmoLayoutSnapshot = new RadialGizmoLayoutSnapshot(
                s_GizmoLayoutRevision,
                sceneViewId,
                s_CurrentGizmoTool,
                s_CurrentGizmoTargetEntityId,
                valid,
                handleSize,
                Event.current.mousePosition,
                pivot,
                xTip,
                yTip,
                zTip,
                rotateXStart,
                rotateXEnd,
                rotateYStart,
                rotateYEnd,
                rotateZStart,
                rotateZEnd,
                nearestBefore,
                nearestAfter,
                s_SelfCenteredLayoutControlId,
                GUIUtility.hotControl);
        }

        /// <summary>
        /// Unity 6.5 の PositionHandle は軸長1.0の位置へsize 0.2のConeを置くため、
        /// GPU上の矢印先端はHandleSizeの1.15倍まで描画されます。Layoutの線分終端
        /// （0.9倍）やCone中心（1.0倍）を表示終端として扱うと、全軸が同率で長い正常な
        /// ギズモを「縦伸び」と誤判定するため、Move/Transformだけ実描画終端を正本にします。
        /// Scale/Rotateは別のCap規約なので、この補正を共有しません。
        /// </summary>
        internal static float GetAxisVisualExtentFactorForTesting(Tool tool)
        {
            const float positionHandleArrowVisualExtent = 1.15f;
            return tool == Tool.Move || tool == Tool.Transform
                ? positionHandleArrowVisualExtent
                : 1.0f;
        }

        internal static bool TryGetLastRadialGizmoLayoutSnapshot(
            SceneView sceneView,
            out RadialGizmoLayoutSnapshot snapshot)
        {
            snapshot = s_LastGizmoLayoutSnapshot;
            return sceneView != null && snapshot.Revision > 0 &&
                snapshot.SceneViewId == sceneView.GetEntityId();
        }

        private static bool IsFinite(Vector2 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y);

        private static bool SelectionHasLogicalOwner()
        {
            GameObject[] selected = Selection.gameObjects;
            for (int i = 0; i < selected.Length; i++)
            {
                if (selected[i] != null &&
                    selected[i].GetComponentInParent<LogicalTransform>(true) != null)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 自己中心Radial表示のクリック選択・矩形選択・選択解除を引き受けます。
        /// </summary>
        /// <remarks>
        /// 比較表示ではない自己中心Radialでは、Unity標準Pickingが巨大な
        /// LogicalTransform配下の絶対float座標で判定すると表示位置から外れます。
        /// ここでは表示と同じScenePickingPassを小さなIDバッファへ同期描画し、
        /// 非Radialの通常オブジェクトだけをUnity標準Pickingへフォールバックします。
        /// </remarks>
        internal static bool HandleSelfCenteredRadialPicking(SceneView sceneView, OmniViewState state)
        {
            Event e = Event.current;
            s_PickingInputCallCount++;
            s_PickingInputLastType = e?.type ?? EventType.Ignore;
            s_PickingInputLastRawType = e?.rawType ?? EventType.Ignore;
            s_PickingInputLastButton = e?.button ?? -1;
            s_PickingInputLastPosition = e?.mousePosition ?? default;
            if (e != null && e.type == EventType.Used)
            {
                s_PickingInputUsedCount++;
            }
            if (e != null && e.type != EventType.Layout &&
                e.type != EventType.Repaint && e.type != EventType.MouseMove)
            {
                s_PickingInputLastNonPassiveType = e.type;
                s_PickingInputLastNonPassiveRawType = e.rawType;
            }
            // Unity 6.5のScene View内部選択は公開callbackより前にtypeをUsedへ変えますが、
            // rawTypeには実入力が残ります。Fショートカットと同じくrawTypeを入力事実として扱います。
            bool isMouseDown = e != null &&
                (e.type == EventType.MouseDown || e.rawType == EventType.MouseDown);
            bool isMouseUp = e != null &&
                (e.type == EventType.MouseUp || e.rawType == EventType.MouseUp);
            if (isMouseDown)
            {
                s_PickingDiagnosticMouseDownSeen = true;
                s_PickingDiagnosticMouseDownMode = false;
                s_PickingDiagnosticMouseDownState = false;
                s_PickingDiagnosticMouseDownCaptured = false;
                s_PickingDiagnosticMouseDragSeen = false;
                s_PickingDiagnosticMouseDownPosition = e.mousePosition;
                s_PickingDiagnosticMouseDragPosition = e.mousePosition;
                s_PickingDiagnosticMouseDragDistance = 0.0f;
                s_PickingDiagnosticMouseUpMarquee = false;
            }
            else if (isMouseUp)
            {
                s_PickingDiagnosticMouseUpSeen = true;
                s_PickingDiagnosticMouseUpMode = false;
                s_PickingDiagnosticMouseUpState = false;
                s_PickingDiagnosticMouseUpApplied = false;
            }

            // 比較表示・Unity表示・Play Modeでは制御IDすら取得せず、既存経路を完全に維持します。
            if (!IsSelfCenteredRadialPickingMode(sceneView, state, e))
            {
                ReleaseSelfCenteredRadialPickingControl(sceneView);
                return false;
            }
            if (isMouseDown) s_PickingDiagnosticMouseDownMode = true;
            if (isMouseUp) s_PickingDiagnosticMouseUpMode = true;


            // 自己中心Radialで動作するイベントでは、IDは条件分岐より前で毎回取得します。
            // これを後ろへ移すとLayoutとMouseDownでID列がずれ、hotControlの調停が壊れます。
            int generatedControlId = GUIUtility.GetControlID(SelfCenteredPickingControlHint, FocusType.Passive);
            int controlId = ResolveSelfCenteredPickingControlId(
                sceneView, e, generatedControlId);
            if (TryObservePanelOwnedImguiEvent(
                    sceneView, PanelPickingRoute.SelfCentered, e))
            {
                return false;
            }
            if (isMouseDown)
            {
                s_PickingDiagnosticMouseDownGenerated = generatedControlId;
                s_PickingDiagnosticMouseDownResolved = controlId;
                s_PickingDiagnosticMouseDownNearest = HandleUtility.nearestControl;
            }
            else if (isMouseUp)
            {
                s_PickingDiagnosticMouseUpResolved = controlId;
                s_PickingDiagnosticMouseUpHot = GUIUtility.hotControl;
            }
            if (s_SelfCenteredPickingControlId != 0 &&
                !IsSelfCenteredRadialPickingOwner(
                    sceneView, s_SelfCenteredPickingControlId))
            {
                return false;
            }
            if (!TryResolveSelfCenteredRadialPickingState(
                    sceneView, state, e,
                    out LogicalPosition3 cameraPosition,
                    out RadialSettings curve,
                    out SceneViewLogicalRenderContext context))
            {
                ReleaseSelfCenteredRadialPickingControl(sceneView);
                return false;
            }
            if (isMouseDown) s_PickingDiagnosticMouseDownState = true;
            if (isMouseUp) s_PickingDiagnosticMouseUpState = true;

            // Transformギズモなど、すでに掴まれている実体コントロールの操作は絶対に横取りしません。
            if (GUIUtility.hotControl != 0 && GUIUtility.hotControl != controlId)
            {
                if (IsSelfCenteredRadialPickingOwner(sceneView, controlId))
                {
                    ReleaseSelfCenteredRadialPickingControl(sceneView);
                }

                return false;
            }

            EventType controlEventType = e.GetTypeForControl(controlId);
            if (controlEventType == EventType.Used &&
                (e.rawType == EventType.MouseDown ||
                 e.rawType == EventType.MouseDrag ||
                 e.rawType == EventType.MouseUp))
            {
                controlEventType = e.rawType;
            }

            switch (controlEventType)
            {
                case EventType.Layout:
                    // DrawSelfCenteredRadialGizmosが先に登録した実体ハンドルには負ける既定
                    // コントロールです。Scene View標準選択を抑止するので、以下で全操作を完結します。
                    s_SelfCenteredLayoutControlId = generatedControlId;
                    s_SelfCenteredLayoutSceneViewId = sceneView.GetEntityId();
                    HandleUtility.AddDefaultControl(controlId);
                    return false;

                case EventType.MouseDown:
                    if (e.button != 0 || HandleUtility.nearestControl != controlId)
                    {
                        return false;
                    }

                    ReleaseSelfCenteredRadialPickingControl(sceneView);
                    s_SelfCenteredDragStartMouse = e.mousePosition;
                    s_IsSelfCenteredMarqueeDragging = false;
                    GUIUtility.hotControl = controlId;
                    s_SelfCenteredPickingControlId = controlId;
                    s_SelfCenteredPickingSceneViewId = sceneView.GetEntityId();
                    s_PickingDiagnosticMouseDownCaptured = true;
                    if (e.type != EventType.Used) e.Use();
                    return true;

                case EventType.MouseDrag:
                    s_PickingDiagnosticMouseDragSeen = true;
                    s_PickingDiagnosticMouseDragPosition = e.mousePosition;
                    s_PickingDiagnosticMouseDragDistance = Vector2.Distance(
                        e.mousePosition, s_SelfCenteredDragStartMouse);
                    if (!CanContinueSelfCenteredPickingForTesting(
                            IsSelfCenteredRadialPickingOwner(sceneView, controlId),
                            GUIUtility.hotControl,
                            controlId))
                    {
                        if (s_SelfCenteredPickingControlId == controlId)
                        {
                            ReleaseSelfCenteredRadialPickingControl(sceneView);
                        }

                        return false;
                    }

                    if (!s_IsSelfCenteredMarqueeDragging &&
                        Vector2.Distance(e.mousePosition, s_SelfCenteredDragStartMouse) > MarqueeMinDragDistance)
                    {
                        s_IsSelfCenteredMarqueeDragging = true;
                    }

                    if (s_IsSelfCenteredMarqueeDragging)
                    {
                        sceneView.Repaint();
                    }

                    if (e.type != EventType.Used) e.Use();
                    return true;

                case EventType.Repaint:
                    if (!CanContinueSelfCenteredPickingForTesting(
                            IsSelfCenteredRadialPickingOwner(sceneView, controlId),
                            GUIUtility.hotControl,
                            controlId))
                    {
                        if (s_SelfCenteredPickingControlId == controlId)
                        {
                            ReleaseSelfCenteredRadialPickingControl(sceneView);
                        }

                        return false;
                    }

                    if (!s_IsSelfCenteredMarqueeDragging)
                    {
                        return false;
                    }

                    DrawMarquee(BuildSelfCenteredMarqueeRect(e.mousePosition));

                    // Repaintを消費すると境界グリッドと選択輪郭まで早期returnしてしまうため、
                    // 矩形だけ描いた後も呼び出し元の描画を続けます。
                    return false;

                case EventType.MouseUp:
                    if (!CanContinueSelfCenteredPickingForTesting(
                            IsSelfCenteredRadialPickingOwner(sceneView, controlId),
                            GUIUtility.hotControl,
                            controlId))
                    {
                        if (s_SelfCenteredPickingControlId == controlId)
                        {
                            ReleaseSelfCenteredRadialPickingControl(sceneView);
                        }

                        return false;
                    }

                    bool marquee = ResolveSelfCenteredMarqueeForTesting(
                        s_IsSelfCenteredMarqueeDragging,
                        s_SelfCenteredDragStartMouse,
                        e.mousePosition);
                    s_PickingDiagnosticMouseUpMarquee = marquee;
                    Rect marqueeRect = marquee ? BuildSelfCenteredMarqueeRect(e.mousePosition) : default;
                    ReleaseSelfCenteredRadialPickingControl(sceneView);
                    if (marquee)
                    {
                        ApplySelfCenteredRadialMarqueeSelection(
                            marqueeRect, sceneView,
                            in cameraPosition, in curve, in context, e);
                    }
                    else
                    {
                        ApplySelfCenteredRadialClickSelection(
                            e, sceneView, in cameraPosition, in curve, in context);
                    }

                    s_PickingDiagnosticMouseUpApplied = true;
                    if (e.type != EventType.Used) e.Use();
                    return true;

                case EventType.Ignore:
                    ReleaseSelfCenteredRadialPickingControl(sceneView);
                    return false;
            }

            return false;
        }

        /// <summary>
        /// 自己中心Radialの実クリックをScene Viewの公開UI Toolkitパネルで所有してよいか判定します。
        /// Scene canvas以外、Altナビゲーション、既存hotControl、論理ギズモの最近傍は横取りしません。
        /// </summary>
        internal static bool ShouldCapturePanelPointerForTesting(
            int button,
            bool alt,
            bool targetIsImguiContainer,
            bool radialModeActive,
            bool layoutMatches,
            bool pointerAlreadyOwned,
            int hotControl,
            int selfControlId,
            int nearestControl)
        {
            return button == 0 && !alt && targetIsImguiContainer &&
                radialModeActive && layoutMatches && !pointerAlreadyOwned &&
                hotControl == 0 && selfControlId != 0 &&
                nearestControl == selfControlId;
        }

        /// <summary>
        /// UI Toolkitイベントの時点でUnityがnearestControlを消しても、直前Layoutで確定した
        /// Scene View固有の所有者だけを復元します。ギズモ等が勝ったLayoutでは復元しません。
        /// </summary>
        internal static int ResolvePanelPointerNearestForTesting(
            bool cachedLayoutMatches,
            bool cachedCaptureEligible,
            int cachedNearestControl,
            int currentNearestControl)
        {
            return cachedLayoutMatches && cachedCaptureEligible &&
                cachedNearestControl != 0
                    ? cachedNearestControl
                    : currentNearestControl;
        }

        /// <summary>
        /// 現在のScene Viewで、Omniがパネル段階から左クリックを所有する表示経路を返します。
        /// LogicalOriginalTransformの基準カメラ比較表示と、自己中心Radial表示の双方で使います。
        /// </summary>
        private static PanelPickingRoute ResolvePanelPickingRoute(
            SceneView sceneView, OmniViewState state)
        {
            if (sceneView == null || sceneView.camera == null ||
                EditorApplication.isPlaying || state == null || state.OverlayHidden)
            {
                return PanelPickingRoute.None;
            }

            if (IsComparisonPanelPickingModeForTesting(
                    hasSceneCamera: true,
                    isPlaying: EditorApplication.isPlaying,
                    overlayHidden: state.OverlayHidden,
                    useGameCameraAsWarpCenter: state.UseGameCameraAsWarpCenter,
                    standardDisplayMode: state.StandardDisplayMode,
                    radialDisplayMode: state.RadialDisplayMode))
            {
                return PanelPickingRoute.Comparison;
            }

            if (!sceneView.camera.orthographic &&
                !state.UseGameCameraAsWarpCenter &&
                state.SceneViewMode == SceneViewWarpMode.Radial)
            {
                return PanelPickingRoute.SelfCentered;
            }

            return PanelPickingRoute.None;
        }

        /// <summary>基準カメラ比較表示が独自クリックを所有する条件を固定するテスト入口です。</summary>
        internal static bool IsComparisonPanelPickingModeForTesting(
            bool hasSceneCamera,
            bool isPlaying,
            bool overlayHidden,
            bool useGameCameraAsWarpCenter,
            OmniMeshDisplayMode standardDisplayMode,
            OmniMeshDisplayMode radialDisplayMode)
        {
            return hasSceneCamera && !isPlaying && !overlayHidden &&
                useGameCameraAsWarpCenter &&
                (standardDisplayMode != OmniMeshDisplayMode.None ||
                 radialDisplayMode != OmniMeshDisplayMode.None);
        }

        /// <summary>
        /// UI ToolkitのPointerDown時に使う、直前LayoutのScene View固有Control情報を解決します。
        /// </summary>
        private static void ResolvePanelPickingLayout(
            SceneView sceneView,
            PanelPickingRoute route,
            out int controlId,
            out bool layoutMatches,
            out bool cachedLayoutMatches,
            out bool cachedCaptureEligible,
            out int cachedNearestControl)
        {
            EntityId sceneViewId = sceneView != null
                ? sceneView.GetEntityId()
                : EntityId.None;
            if (route == PanelPickingRoute.Comparison)
            {
                controlId = s_ComparisonLayoutControlId;
                layoutMatches = controlId != 0 &&
                    s_ComparisonLayoutSceneViewId == sceneViewId;
                cachedLayoutMatches = layoutMatches &&
                    s_ComparisonPanelLayoutSceneViewId == sceneViewId;
                cachedCaptureEligible = s_ComparisonPanelLayoutCaptureEligible;
                cachedNearestControl = s_ComparisonPanelLayoutNearestControl;
                return;
            }

            controlId = s_SelfCenteredLayoutControlId;
            layoutMatches = route == PanelPickingRoute.SelfCentered &&
                controlId != 0 && s_SelfCenteredLayoutSceneViewId == sceneViewId;
            cachedLayoutMatches = layoutMatches &&
                s_SelfCenteredPanelLayoutSceneViewId == sceneViewId;
            cachedCaptureEligible = s_SelfCenteredPanelLayoutCaptureEligible;
            cachedNearestControl = s_SelfCenteredPanelLayoutNearestControl;
        }

        private static bool IsPickingControlOwned(
            PanelPickingRoute route, SceneView sceneView)
        {
            if (sceneView == null)
            {
                return false;
            }

            EntityId sceneViewId = sceneView.GetEntityId();
            return route == PanelPickingRoute.Comparison
                ? s_ComparisonPickingControlId != 0 &&
                  s_ComparisonPickingSceneViewId == sceneViewId
                : route == PanelPickingRoute.SelfCentered &&
                  s_SelfCenteredPickingControlId != 0 &&
                  s_SelfCenteredPickingSceneViewId == sceneViewId;
        }

        /// <summary>
        /// Scene Viewが属するUI Toolkitパネルへ、割り当てなしで再利用できる入力ルーターを登録します。
        /// Scene/Renderer探索や周期Repaintは行いません。
        /// </summary>
        internal static void EnsurePanelPointerInput(
            SceneView sceneView, OmniViewState state)
        {
            if (sceneView == null)
            {
                return;
            }

            if (!s_PanelPointerRouters.TryGetValue(
                    sceneView, out SceneViewPanelPointerRouter router))
            {
                router = new SceneViewPanelPointerRouter(sceneView);
                s_PanelPointerRouters.Add(sceneView, router);
            }

            router.EnsureRegistered();
            router.CancelIfModeUnavailable(state);
        }

        /// <summary>
        /// パネルで確定した操作を、GPU Pickerを呼べるSceneGUI Repaintへ一度だけ渡します。
        /// </summary>
        private static bool TryObservePanelOwnedImguiEvent(
            SceneView sceneView, PanelPickingRoute route, Event e)
        {
            return sceneView != null &&
                s_PanelPointerRouters.TryGetValue(
                    sceneView, out SceneViewPanelPointerRouter router) &&
                router.ObserveOwnedImguiEvent(e, route);
        }

        internal static bool ProcessPanelPointerInput(
            SceneView sceneView, OmniViewState state)
        {
            if (sceneView == null || Event.current == null ||
                !s_PanelPointerRouters.TryGetValue(
                    sceneView, out SceneViewPanelPointerRouter router))
            {
                return false;
            }

            if (Event.current.type == EventType.Repaint &&
                router.TryGetActiveMarquee(out Rect activeRect))
            {
                DrawMarquee(activeRect);
            }

            if (Event.current.type != EventType.Repaint ||
                !router.TryTakePending(out PendingPanelPointerSelection pending))
            {
                return false;
            }

            var selectionEvent = new Event
            {
                type = EventType.MouseUp,
                button = 0,
                mousePosition = pending.End,
                modifiers = pending.Modifiers,
            };
            Rect rect = pending.Marquee
                ? new Rect(
                    Mathf.Min(pending.Start.x, pending.End.x),
                    Mathf.Min(pending.Start.y, pending.End.y),
                    Mathf.Abs(pending.End.x - pending.Start.x),
                    Mathf.Abs(pending.End.y - pending.Start.y))
                : default;

            if (pending.Route == PanelPickingRoute.Comparison)
            {
                if (ResolvePanelPickingRoute(sceneView, state) !=
                        PanelPickingRoute.Comparison ||
                    !TryResolveCurve(state, out Camera warpCamera, out RadialSettings curve))
                {
                    NotifyPanelRouteUnavailable("ComparisonPanelState");
                    return false;
                }

                s_PickingDiagnosticRoute = PanelPickingRoute.Comparison;
                if (pending.Marquee)
                {
                    ApplyMarqueeSelection(
                        rect, sceneView, warpCamera, in curve, state, selectionEvent);
                }
                else
                {
                    ApplyClickSelection(selectionEvent, sceneView, state);
                }
            }
            else if (pending.Route == PanelPickingRoute.SelfCentered)
            {
                if (!TryResolveSelfCenteredRadialPickingState(
                        sceneView, state, selectionEvent,
                        out LogicalPosition3 cameraPosition,
                        out RadialSettings curve,
                        out SceneViewLogicalRenderContext context))
                {
                    NotifyPanelRouteUnavailable("SelfCenteredPanelState");
                    return false;
                }

                s_PickingDiagnosticRoute = PanelPickingRoute.SelfCentered;
                if (pending.Marquee)
                {
                    ApplySelfCenteredRadialMarqueeSelection(
                        rect, sceneView,
                        in cameraPosition, in curve, in context, selectionEvent);
                }
                else
                {
                    ApplySelfCenteredRadialClickSelection(
                        selectionEvent, sceneView,
                        in cameraPosition, in curve, in context);
                }
            }
            else
            {
                NotifyPanelRouteUnavailable("PanelRouteNone");
                return false;
            }

            s_PickingDiagnosticMouseUpApplied = true;
            return true;
        }

        private static void NotifyPanelRouteUnavailable(string stage)
        {
            OmniInvariantMonitor.NotifySelectionClickApplied(
                SelfCenteredClickOutcome.Unavailable.ToString(),
                string.Empty,
                stage);
        }

        private static void DisposePanelPointerRouters()
        {
            foreach (KeyValuePair<SceneView, SceneViewPanelPointerRouter> pair in
                     s_PanelPointerRouters)
            {
                pair.Value?.Dispose();
            }

            s_PanelPointerRouters.Clear();


            s_ComparisonPickingControlId = 0;
            s_ComparisonPickingSceneViewId = EntityId.None;
            s_ComparisonLayoutControlId = 0;
            s_ComparisonLayoutSceneViewId = EntityId.None;
            s_ComparisonPanelLayoutNearestControl = 0;
            s_ComparisonPanelLayoutSceneViewId = EntityId.None;
            s_ComparisonPanelLayoutCaptureEligible = false;
            s_IsMarqueeDragging = false;
            s_DragStartMouse = default;

            s_SelfCenteredPickingControlId = 0;
            s_SelfCenteredPickingSceneViewId = EntityId.None;
            s_SelfCenteredLayoutControlId = 0;
            s_SelfCenteredLayoutSceneViewId = EntityId.None;
            s_SelfCenteredPanelLayoutNearestControl = 0;
            s_SelfCenteredPanelLayoutSceneViewId = EntityId.None;
            s_SelfCenteredPanelLayoutCaptureEligible = false;
            s_IsSelfCenteredMarqueeDragging = false;
            s_SelfCenteredDragStartMouse = default;
            s_PickingDiagnosticRoute = PanelPickingRoute.None;
        }

        /// <summary>
        /// Unity標準選択が先にMouseDownをUsedへ変えたものの、実体ハンドルがhotControlを
        /// 取得しなかった場合だけ、Radial選択へ所有権を引き継ぎます。
        /// </summary>
        /// <remarks>
        /// LayoutではUnity標準の選択ControlがOmniのdefault controlより近傍になることがあり、
        /// BRG所有Meshは標準Pickingに存在しないため、そのままでは双方とも選択しません。
        /// duringSceneGuiで論理ギズモを先に処理した後なら、ギズモが実際に掴まれたかを
        /// hotControlで確定できます。未取得時だけLayoutで確定済みのIDを再利用するため、
        /// GetControlIDを増やさず、ギズモ操作も横取りしません。
        /// </remarks>
        internal static bool CaptureUnclaimedSelfCenteredMouseDown(
            SceneView sceneView, OmniViewState state)
        {
            Event e = Event.current;
            bool layoutMatches = sceneView != null &&
                s_SelfCenteredLayoutControlId != 0 &&
                s_SelfCenteredLayoutSceneViewId == sceneView.GetEntityId();
            if (!ShouldCaptureUnclaimedMouseDownForTesting(
                    e, GUIUtility.hotControl, layoutMatches,
                    s_SelfCenteredPickingControlId != 0) ||
                !IsSelfCenteredRadialPickingMode(sceneView, state, e) ||
                !TryResolveSelfCenteredRadialPickingState(
                    sceneView, state, e,
                    out LogicalPosition3 _, out RadialSettings _,
                    out SceneViewLogicalRenderContext _))
            {
                return false;
            }

            int controlId = s_SelfCenteredLayoutControlId;
            s_SelfCenteredDragStartMouse = e.mousePosition;
            s_IsSelfCenteredMarqueeDragging = false;
            GUIUtility.hotControl = controlId;
            s_SelfCenteredPickingControlId = controlId;
            s_SelfCenteredPickingSceneViewId = sceneView.GetEntityId();
            s_PickingDiagnosticMouseDownCaptured = true;
            if (e.type != EventType.Used)
            {
                e.Use();
            }

            return true;
        }

        internal static bool ShouldCaptureUnclaimedMouseDownForTesting(
            Event e, int hotControl, bool layoutMatches, bool alreadyOwned)
        {
            return e != null && ShouldCaptureUnclaimedMouseDownForTesting(
                e.type, e.rawType, e.button, e.alt,
                hotControl, layoutMatches, alreadyOwned);
        }

        internal static bool ShouldCaptureUnclaimedMouseDownForTesting(
            EventType type,
            EventType rawType,
            int button,
            bool alt,
            int hotControl,
            bool layoutMatches,
            bool alreadyOwned)
        {
            return (type == EventType.MouseDown || rawType == EventType.MouseDown) &&
                button == 0 && !alt && hotControl == 0 &&
                layoutMatches && !alreadyOwned;
        }

        /// <summary>
        /// 直前LayoutでUnity Rendererの選択Controlだけが近傍を占有した場合に、
        /// Radial選択ControlをMouseDownの配送先へ昇格させるか判定します。
        /// Logicalギズモが新たに最近傍になった場合と通常選択のUnity対象は横取りしません。
        /// </summary>
        internal static bool ShouldPromoteSelfCenteredPickingControlForTesting(
            EventType eventType,
            bool layoutMatches,
            bool alreadyOwned,
            bool hasSelection,
            bool selectionHasLogicalOwner,
            int selfControlId,
            int nearestBeforeLogicalGizmos,
            int nearestAfterLogicalGizmos)
        {
            if (eventType != EventType.Layout || !layoutMatches ||
                alreadyOwned || selfControlId == 0 ||
                (hasSelection && !selectionHasLogicalOwner))
            {
                return false;
            }

            bool logicalGizmoBecameNearest =
                nearestAfterLogicalGizmos != 0 &&
                nearestAfterLogicalGizmos != selfControlId &&
                nearestAfterLogicalGizmos != nearestBeforeLogicalGizmos;
            return !logicalGizmoBecameNearest;
        }

        /// <summary>
        /// Unity標準Renderer pickingが巨大なワープ後Rendererを近傍Controlとして取得しても、
        /// 自己中心RadialのMouseDownを公開Scene GUIへ配送させます。
        /// Logicalギズモが実際に最近傍となったLayoutではギズモを優先します。
        /// </summary>
        internal static void PromoteSelfCenteredPickingControlAfterGizmos(
            SceneView sceneView,
            int nearestBeforeLogicalGizmos,
            int nearestAfterLogicalGizmos)
        {
            Event e = Event.current;
            s_PickingPromotionCallCount++;
            bool layoutMatches = sceneView != null &&
                s_SelfCenteredLayoutControlId != 0 &&
                s_SelfCenteredLayoutSceneViewId == sceneView.GetEntityId();
            bool hasSelection = Selection.activeGameObject != null;
            bool shouldApply = ShouldPromoteSelfCenteredPickingControlForTesting(
                    e?.type ?? EventType.Ignore,
                    layoutMatches,
                    s_SelfCenteredPickingControlId != 0,
                    hasSelection,
                    SelectionHasLogicalOwner(),
                    s_SelfCenteredLayoutControlId,
                    nearestBeforeLogicalGizmos,
                    nearestAfterLogicalGizmos);
            s_PickingPromotionLayoutMatches = layoutMatches;
            s_PickingPromotionShouldApply = shouldApply;
            s_PickingPromotionSelfControl = s_SelfCenteredLayoutControlId;
            s_PickingPromotionNearestBeforeGizmos = nearestBeforeLogicalGizmos;
            s_PickingPromotionNearestAfterGizmos = nearestAfterLogicalGizmos;
            s_SelfCenteredPanelLayoutSceneViewId = sceneView != null
                ? sceneView.GetEntityId()
                : EntityId.None;
            s_SelfCenteredPanelLayoutNearestControl = nearestAfterLogicalGizmos;
            s_SelfCenteredPanelLayoutCaptureEligible = false;
            if (!shouldApply)
            {
                return;
            }

            // Unity Renderer controlの0距離と同率にすると、後段native pickingの
            // 登録順でMouseDownを失います。Logicalギズモを上で除外済みなので、
            // Radial選択だけを厳密に手前へ置きます。
            // この呼び出しはLayoutだけで、Renderer走査やGPU readbackは行いません。
            s_PickingPromotionNearestBeforeAdd = HandleUtility.nearestControl;
            HandleUtility.AddControl(
                s_SelfCenteredLayoutControlId,
                SelfCenteredPickingPromotionDistanceForTesting);
            s_PickingPromotionNearestAfterAdd = HandleUtility.nearestControl;
            s_SelfCenteredPanelLayoutNearestControl = HandleUtility.nearestControl;
            s_SelfCenteredPanelLayoutCaptureEligible =
                HandleUtility.nearestControl == s_SelfCenteredLayoutControlId;
            s_PickingPromotionAppliedCount++;
        }

        /// <summary>
        /// 現在のイベントを、自己中心Radial専用選択が引き受ける表示状態かを返します。
        /// </summary>
        private static bool IsSelfCenteredRadialPickingMode(
            SceneView sceneView, OmniViewState state, Event e)
        {
            // IsSelfCenteredRadialSceneViewActiveがOverlayHiddenを最優先で見ます。
            // RadialGlobalEditorDriver.ResolveDriverの自己中心分岐と同じ判定を共有することで、
            // オーバーレイ非表示中（画面はUnity標準描画）にクリックだけRadial GPUピッカー経路の
            // ままという食い違いを防ぎます。
            return e != null && !e.alt && !EditorApplication.isPlaying &&
                   sceneView != null && sceneView.camera != null &&
                   !sceneView.camera.orthographic && state != null &&
                   state.IsSelfCenteredRadialSceneViewActive;
        }

        /// <summary>
        /// 自己中心Radial選択が取得したhotControlだけを返却し、他のギズモには触れません。
        /// </summary>
        private static int ResolveSelfCenteredPickingControlId(
            SceneView sceneView, Event e, int generatedControlId)
        {
            if (IsSelfCenteredRadialPickingOwner(
                    sceneView, s_SelfCenteredPickingControlId))
            {
                return s_SelfCenteredPickingControlId;
            }

            // Layout自身は今回生成したIDを登録します。それ以外のイベントはnearestControlを
            // 決めた直前のLayout IDへ揃えます。Scene Viewを跨いだIDは絶対に流用しません。
            if (e != null && e.type != EventType.Layout && sceneView != null &&
                s_SelfCenteredLayoutControlId != 0 &&
                s_SelfCenteredLayoutSceneViewId == sceneView.GetEntityId())
            {
                return s_SelfCenteredLayoutControlId;
            }

            return generatedControlId;
        }

        private static bool IsSelfCenteredRadialPickingOwner(
            SceneView sceneView, int controlId)
        {
            return sceneView != null && s_SelfCenteredPickingControlId != 0 &&
                   s_SelfCenteredPickingSceneViewId == sceneView.GetEntityId() &&
                   s_SelfCenteredPickingControlId == controlId;
        }

        /// <summary>
        /// UnityがMouseDown後のRepaintでGUIUtility.hotControlを0へ戻しても、このScene Viewが
        /// 自前で保持する所有権はMouseUpまで有効です。別controlの非0 IDだけを競合とします。
        /// </summary>
        internal static bool CanContinueSelfCenteredPickingForTesting(
            bool isOwner, int hotControl, int ownedControlId)
        {
            return isOwner && ownedControlId != 0 &&
                   (hotControl == 0 || hotControl == ownedControlId);
        }

        /// <summary>
        /// Unity内部で途中のMouseDragが誤って大きな座標を報告しても、同一座標のDown/Upを
        /// 矩形選択へ固定しません。矩形はMouseUp時にも実際の距離が閾値を超えた場合だけ確定します。
        /// </summary>
        internal static bool ResolveSelfCenteredMarqueeForTesting(
            bool dragThresholdWasExceeded, Vector2 start, Vector2 end)
        {
            return dragThresholdWasExceeded &&
                   Vector2.Distance(start, end) > MarqueeMinDragDistance;
        }

        private static void ReleaseSelfCenteredRadialPickingControl(SceneView sceneView)
        {
            if (!IsSelfCenteredRadialPickingOwner(sceneView, s_SelfCenteredPickingControlId))
            {
                return;
            }

            if (GUIUtility.hotControl == s_SelfCenteredPickingControlId)
            {
                GUIUtility.hotControl = 0;
            }

            s_SelfCenteredPickingControlId = 0;
            s_SelfCenteredPickingSceneViewId = EntityId.None;
            s_IsSelfCenteredMarqueeDragging = false;
            s_SelfCenteredDragStartMouse = default;
        }

        /// <summary>
        /// 自己中心Radialの入力処理に必要な、GPU描画と同じ論理カメラ状態を解決します。
        /// </summary>
        private static bool TryResolveSelfCenteredRadialPickingState(
            SceneView sceneView,
            OmniViewState state,
            Event e,
            out LogicalPosition3 cameraPosition,
            out RadialSettings curve,
            out SceneViewLogicalRenderContext context)
        {
            cameraPosition = LogicalPosition3.Zero;
            curve = default;
            context = SceneViewLogicalRenderContext.None;

            // Play Mode、比較表示、Unity表示、オーバーレイ非表示、平行投影は既存のUnity選択
            // 経路を一切変えません。平行投影はレイの原点が画面座標ごとに異なるため、
            // 原点ゼロの透視用経路を流用しません。
            if (e == null || e.alt || EditorApplication.isPlaying ||
                sceneView == null || sceneView.camera == null || sceneView.camera.orthographic ||
                state == null || !state.IsSelfCenteredRadialSceneViewActive)
            {
                return false;
            }

            context = SceneViewLogicalViewportController.GetLastRenderedContext(sceneView.camera);
            curve = LogicalWarpCameraSelection.ResolveEffectiveRadialCurve(state);
            return OmniEditorSpatialBoundary.TryResolveRadialCameraPosition(
                sceneView, state, in context, out cameraPosition);
        }

        /// <summary>
        /// Scene ViewのGUIレイを、カメラ原点を除いたカメラ相対Radial空間のレイへ変換します。
        /// </summary>
        private static bool TryCreateCameraRelativePickingRay(Vector2 guiPosition, out Ray ray)
        {
            ray = default;
            Ray worldRay = HandleUtility.GUIPointToWorldRay(guiPosition);
            Vector3 direction = worldRay.direction;
            if (!float.IsFinite(direction.x) || !float.IsFinite(direction.y) ||
                !float.IsFinite(direction.z) || direction.sqrMagnitude <= 1e-12f)
            {
                return false;
            }

            ray = new Ray(Vector3.zero, direction.normalized);
            return true;
        }
        /// <summary>
        /// 対数側の移動ハンドルを出し、ドラッグ結果を論理座標へ書き戻します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>ハンドルの表示位置は、ドラッグ中は凍結します。</b>ライブな<paramref name="warpedPivot"/>を
        /// 毎フレーム渡すと、「オブジェクトが動く→ワープ後ピボットも動く→
        /// <see cref="Handles.PositionHandle"/>内部のドラッグ基準が動く」というフィードバックになり、
        /// 蓄積されたマウス移動量の解釈が破綻して無関係な位置へ飛びます。ドラッグ開始時の
        /// <c>s_DragStartWarpedPivot</c>を最後まで使うことで、Unity内部のドラッグ状態と整合させます。
        /// </para>
        /// <para>
        /// <b>ワープ後の移動をそのまま逆写像してはいけません。</b>対数ワープは
        /// <c>mapped = û・f(d)</c>という放射方向の非線形変換なので、ワープ後空間である軸に沿って
        /// 動かした点を素朴に逆写像すると、方向が回転したうえ距離が指数的に増幅され、
        /// ドラッグした軸と無関係な方向へオブジェクトが飛びます（実機で確認済みの不具合）。
        /// ハンドルが返した移動量の<b>向き</b>を論理空間の移動軸として固定し、その軸上で
        /// Radial写像後の投影距離がマウス移動量と一致する点を単調二分探索します。開始点の
        /// 局所倍率だけを使う一次近似と異なり、同じ描画距離の逆ドラッグが元の論理位置へ戻ります。
        /// </para>
        /// </remarks>
        private static bool TryCreateSelfCenteredSelectionFrustum(
            Rect rect, out SelfCenteredSelectionFrustum frustum)
        {
            frustum = default;
            float padding = SelfCenteredSelectionFrustumPixelPadding;
            var expanded = new Rect(
                rect.xMin - padding, rect.yMin - padding,
                rect.width + (padding * 2.0f), rect.height + (padding * 2.0f));
            Ray topLeft = HandleUtility.GUIPointToWorldRay(
                new Vector2(expanded.xMin, expanded.yMin));
            Ray topRight = HandleUtility.GUIPointToWorldRay(
                new Vector2(expanded.xMax, expanded.yMin));
            Ray bottomRight = HandleUtility.GUIPointToWorldRay(
                new Vector2(expanded.xMax, expanded.yMax));
            Ray bottomLeft = HandleUtility.GUIPointToWorldRay(
                new Vector2(expanded.xMin, expanded.yMax));
            Ray center = HandleUtility.GUIPointToWorldRay(expanded.center);
            if (!TryCreateSelfCenteredSelectionFrustumPlane(
                    topLeft.direction, topRight.direction, center.direction,
                    out LogicalVector3 top) ||
                !TryCreateSelfCenteredSelectionFrustumPlane(
                    topRight.direction, bottomRight.direction, center.direction,
                    out LogicalVector3 right) ||
                !TryCreateSelfCenteredSelectionFrustumPlane(
                    bottomRight.direction, bottomLeft.direction, center.direction,
                    out LogicalVector3 bottom) ||
                !TryCreateSelfCenteredSelectionFrustumPlane(
                    bottomLeft.direction, topLeft.direction, center.direction,
                    out LogicalVector3 left))
            {
                return false;
            }

            frustum = new SelfCenteredSelectionFrustum(
                in top, in right, in bottom, in left);
            return true;
        }

        private static bool TryCreateSelfCenteredSelectionFrustumPlane(
            Vector3 from, Vector3 to, Vector3 center, out LogicalVector3 plane)
        {
            plane = LogicalVector3.Zero;
            if (!TryNormalizeSelfCenteredDirection(from, out Vector3 fromDirection) ||
                !TryNormalizeSelfCenteredDirection(to, out Vector3 toDirection) ||
                !TryNormalizeSelfCenteredDirection(center, out Vector3 centerDirection))
            {
                return false;
            }

            Vector3 normal = Vector3.Cross(fromDirection, toDirection);
            if (!TryNormalizeSelfCenteredDirection(normal, out normal))
            {
                return false;
            }

            if (Vector3.Dot(normal, centerDirection) < 0.0f)
            {
                normal = -normal;
            }

            return LogicalVector3.TryFromFloat3(ToFloat3(normal), out plane);
        }

        private static bool TryNormalizeSelfCenteredDirection(
            Vector3 source, out Vector3 direction)
        {
            direction = default;
            if (!float.IsFinite(source.x) || !float.IsFinite(source.y) ||
                !float.IsFinite(source.z) || source.sqrMagnitude <= 1e-12f)
            {
                return false;
            }

            direction = source.normalized;
            return true;
        }

        private static void DrawRadialMoveHandle(
            Transform[] targets, Vector3 pivot, in LogicalVector3 pivotRelative,
            Vector3 warpedPivot,
            Quaternion handleRotation, in RadialSettings curve)
        {
            bool isDragging = GUIUtility.hotControl != 0 &&
                s_DragSnapshotControl == GUIUtility.hotControl &&
                s_DragStartPoses != null && s_DragSnapshotTargets != null &&
                SameTargets(s_DragSnapshotTargets, targets);
            Vector3 handlePivot = isDragging ? s_DragStartWarpedPivot : warpedPivot;

            EditorGUI.BeginChangeCheck();
            Vector3 moved = Handles.PositionHandle(handlePivot, handleRotation);
            if (!EditorGUI.EndChangeCheck())
            {
                return;
            }

            if (!EnsureDragSnapshot(targets, pivot, pivotRelative, warpedPivot))
            {
                return;
            }

            Vector3 warpedDelta = moved - s_DragStartWarpedPivot;
            if (warpedDelta == Vector3.zero)
            {
                return;
            }

            if (!TryResolveLogicalDelta(
                    curve, s_DragStartPivotRelative, warpedDelta,
                    out LogicalVector3 logicalDelta))
            {
                return;
            }

            Undo.RecordObjects(GetUndoTargets(targets), OmniL10n.Tr("Omni: Move via Logarithmic-Side Gizmo"));
            for (int i = 0; i < targets.Length; i++)
            {
                if (targets[i] == null)
                {
                    continue;
                }

                DragPose start = s_DragStartPoses[i];
                if (start.Logical != null)
                {
                    start.Logical.LocalPosition = start.StartLocalPosition;
                    start.Logical.LocalRotation = start.StartLocalRotation;
                    start.Logical.LocalScale = start.StartLocalScale;
                    start.Logical.TranslateWorldLogical(logicalDelta);
                    start.Logical.SyncUnityTransform();
                }
                else if (logicalDelta.TryToFloat3(out float3 unityDelta))
                {
                    targets[i].position = start.Position + ToVector3(unityDelta);
                }
            }
        }

        /// <summary>
        /// 描画空間の移動量を、現在位置での局所倍率によりLogical差分へ戻します。
        /// </summary>
        /// <remarks>
        /// 局所倍率はlog2で保持します。宇宙距離では実倍率がfloatの最小値より小さくなるため、
        /// 実倍率を作って除算すると0除算になります。描画差分のlog2から倍率のlog2を引き、
        /// 得られた論理距離を直接<see cref="LogicalScalar"/>へ構築します。
        /// </remarks>
        internal static bool TryResolveLogicalDelta(
            in RadialSettings curve,
            in LogicalVector3 radialRelative,
            Vector3 mappedDelta,
            out LogicalVector3 logicalDelta)
        {
            logicalDelta = LogicalVector3.Zero;
            if (!math.all(math.isfinite(ToFloat3(mappedDelta))))
            {
                return false;
            }

            float mappedLength = mappedDelta.magnitude;
            if (mappedLength <= 0.0f)
            {
                return true;
            }

            float3 axis = ToFloat3(mappedDelta / mappedLength);
            if (!math.all(math.isfinite(axis)) ||
                !curve.TryMap(radialRelative, out float3 mappedStart) ||
                !LogicalVector3.TryFromFloat3(axis, out LogicalVector3 logicalAxis) ||
                !LogicalVector3.TryLength(radialRelative, out LogicalScalar distance))
            {
                return false;
            }

            float cosineSquared = 0.0f;
            if (!distance.IsZero)
            {
                if (!LogicalVector3.TryNormalize(
                        radialRelative, out LogicalVector3 logicalDirection) ||
                    !logicalDirection.TryToFloat3(out float3 radialDirection))
                {
                    return false;
                }

                float cosine = math.dot(axis, radialDirection);
                cosineSquared = math.saturate(cosine * cosine);
            }

            if (!TryResolveLocalLog2Scale(
                    curve, distance, cosineSquared, out float localLog2Scale))
            {
                return false;
            }

            float logicalLengthLog2 = Mathf.Log(mappedLength, 2.0f) - localLog2Scale;
            return TryCreatePositiveLogicalFromLog2(
                       logicalLengthLog2, out LogicalScalar initialLength) &&
                   TryResolveExactLogicalAxisDistance(
                       in curve,
                       in radialRelative,
                       in logicalAxis,
                       mappedStart,
                       axis,
                       mappedLength,
                       in initialLength,
                       out LogicalScalar logicalLength) &&
                   LogicalVector3.TryScale(logicalAxis, logicalLength, out logicalDelta);
        }

        /// <summary>
        /// 論理軸上の距離を、Radial写像後の同軸投影距離がtargetMappedLengthになるよう解きます。
        /// 放射距離写像は単調増加で、そのJacobianは正定値なので、この1次元投影も単調です。
        /// 局所微分は初期上限の推定だけに使い、最終値は固定容量の二分探索で決めます。
        /// </summary>
        private static bool TryResolveExactLogicalAxisDistance(
            in RadialSettings curve,
            in LogicalVector3 radialRelative,
            in LogicalVector3 logicalAxis,
            float3 mappedStart,
            float3 mappedAxis,
            float targetMappedLength,
            in LogicalScalar initialLength,
            out LogicalScalar logicalLength)
        {
            const int maximumBracketIterations = 64;
            const int bisectionIterations = 30;

            logicalLength = LogicalScalar.Zero;
            if (initialLength.IsZero || initialLength.IsNegative ||
                !(targetMappedLength > 0.0f) || !float.IsFinite(targetMappedLength))
            {
                return false;
            }

            LogicalScalar lower = LogicalScalar.Zero;
            float lowerProjection = 0.0f;
            LogicalScalar upper = initialLength;
            if (!TryEvaluateLogicalAxisProjection(
                    in curve,
                    in radialRelative,
                    in logicalAxis,
                    mappedStart,
                    mappedAxis,
                    in upper,
                    out float upperProjection))
            {
                return false;
            }

            int bracketIteration = 0;
            while (upperProjection < targetMappedLength &&
                   bracketIteration < maximumBracketIterations)
            {
                lower = upper;
                lowerProjection = upperProjection;
                if (!LogicalScalar.TryScaleByPowerOfTwo(
                        upper, 1, out LogicalScalar doubled) || doubled <= upper ||
                    !TryEvaluateLogicalAxisProjection(
                        in curve,
                        in radialRelative,
                        in logicalAxis,
                        mappedStart,
                        mappedAxis,
                        in doubled,
                        out upperProjection))
                {
                    return false;
                }

                upper = doubled;
                bracketIteration++;
            }

            if (upperProjection < targetMappedLength)
            {
                return false;
            }

            for (int iteration = 0; iteration < bisectionIterations; iteration++)
            {
                if (!TryGetLogicalMidpoint(in lower, in upper, out LogicalScalar midpoint))
                {
                    break;
                }

                if (!TryEvaluateLogicalAxisProjection(
                        in curve,
                        in radialRelative,
                        in logicalAxis,
                        mappedStart,
                        mappedAxis,
                        in midpoint,
                        out float projection))
                {
                    return false;
                }

                if (projection < targetMappedLength)
                {
                    lower = midpoint;
                    lowerProjection = projection;
                }
                else
                {
                    upper = midpoint;
                    upperProjection = projection;
                }
            }

            logicalLength = Mathf.Abs(targetMappedLength - lowerProjection) <=
                            Mathf.Abs(upperProjection - targetMappedLength)
                ? lower
                : upper;
            return !logicalLength.IsZero;
        }

        private static bool TryEvaluateLogicalAxisProjection(
            in RadialSettings curve,
            in LogicalVector3 radialRelative,
            in LogicalVector3 logicalAxis,
            float3 mappedStart,
            float3 mappedAxis,
            in LogicalScalar logicalDistance,
            out float projection)
        {
            projection = 0.0f;
            if (logicalDistance.IsZero)
            {
                return true;
            }

            if (!LogicalVector3.TryScale(
                    logicalAxis, logicalDistance, out LogicalVector3 offset) ||
                !LogicalVector3.TryAdd(
                    radialRelative, offset, out LogicalVector3 candidate) ||
                !curve.TryMap(candidate, out float3 mappedCandidate))
            {
                return false;
            }

            projection = math.dot(mappedCandidate - mappedStart, mappedAxis);
            return float.IsFinite(projection);
        }

        private static bool TryGetLogicalMidpoint(
            in LogicalScalar lower,
            in LogicalScalar upper,
            out LogicalScalar midpoint)
        {
            midpoint = LogicalScalar.Zero;
            return lower < upper &&
                   LogicalScalar.TrySubtract(upper, lower, out LogicalScalar span) &&
                   LogicalScalar.TryScaleByPowerOfTwo(
                       span, -1, out LogicalScalar halfSpan) &&
                   !halfSpan.IsZero &&
                   LogicalScalar.TryAdd(lower, halfSpan, out midpoint) &&
                   midpoint > lower && midpoint < upper;
        }

        /// <summary>指定方向の局所倍率をlog2で返します。</summary>
        private static bool TryResolveLocalLog2Scale(
            in RadialSettings curve,
            in LogicalScalar distance,
            float cosineSquared,
            out float localLog2Scale)
        {
            const float log2NaturalLogOfTwo = -0.5287664f;

            localLog2Scale = 0.0f;
            if (distance.IsZero)
            {
                localLog2Scale = curve.Log2ViewScale;
                if (curve.Mode == RadialMode.SmoothLinearLog)
                {
                    localLog2Scale -= log2NaturalLogOfTwo;
                }

                return float.IsFinite(localLog2Scale);
            }

            if (!curve.TryGetLog2Scale(distance, out float tangentialLog2Scale) ||
                !curve.TryMapDistance(distance, out float mappedDistance) ||
                !(mappedDistance > 0.0f))
            {
                return false;
            }

            float logicalLog2Distance =
                Mathf.Log(mappedDistance, 2.0f) - tangentialLog2Scale;
            float radialLog2Scale;
            if (curve.Mode == RadialMode.ThresholdLinearLog)
            {
                if (!curve.TryUnmapDistance(
                        curve.LinearRadius, out LogicalScalar logicalLinearBoundary))
                {
                    return false;
                }

                radialLog2Scale = distance <= logicalLinearBoundary
                    ? curve.Log2ViewScale
                    : Mathf.Log(curve.RadialScale, 2.0f) -
                      logicalLog2Distance - log2NaturalLogOfTwo;
            }
            else
            {
                float log2CurveInput = logicalLog2Distance + curve.Log2ViewScale -
                    Mathf.Log(curve.RadialScale, 2.0f);
                radialLog2Scale = curve.Log2ViewScale - log2NaturalLogOfTwo -
                    Log2OnePlusPowerOfTwo(log2CurveInput);
            }

            cosineSquared = math.saturate(cosineSquared);
            if (cosineSquared <= 0.0f)
            {
                localLog2Scale = tangentialLog2Scale;
            }
            else if (cosineSquared >= 1.0f)
            {
                localLog2Scale = radialLog2Scale;
            }
            else
            {
                float radialTerm = radialLog2Scale + Mathf.Log(cosineSquared, 2.0f);
                float tangentialTerm = tangentialLog2Scale +
                    Mathf.Log(1.0f - cosineSquared, 2.0f);
                float larger = Mathf.Max(radialTerm, tangentialTerm);
                float smaller = Mathf.Min(radialTerm, tangentialTerm);
                localLog2Scale = larger + Log2OnePlusPowerOfTwo(smaller - larger);
            }

            return float.IsFinite(localLog2Scale);
        }

        private static float Log2OnePlusPowerOfTwo(float exponent)
        {
            if (exponent >= 0.0f)
            {
                return exponent + Mathf.Log(1.0f + Mathf.Pow(2.0f, -exponent), 2.0f);
            }

            return Mathf.Log(1.0f + Mathf.Pow(2.0f, exponent), 2.0f);
        }

        private static bool TryCreatePositiveLogicalFromLog2(
            float log2Value, out LogicalScalar value)
        {
            value = LogicalScalar.Zero;
            if (!float.IsFinite(log2Value))
            {
                return false;
            }

            float exponentFloor = Mathf.Floor(log2Value);
            if (exponentFloor < int.MinValue || exponentFloor > int.MaxValue)
            {
                return false;
            }

            int exponent = (int)exponentFloor;
            float mantissa = Mathf.Pow(2.0f, log2Value - exponentFloor);
            return LogicalScalar.TryFromFloat(mantissa, out LogicalScalar logicalMantissa) &&
                LogicalScalar.TryScaleByPowerOfTwo(logicalMantissa, exponent, out value) &&
                !value.IsZero;
        }

        private static bool TryResolveLogicalGizmoPivot(
            OmniViewState state,
            SceneView sceneView,
            Transform[] targets,
            Vector3 warpCenter,
            in RadialSettings curve,
            out Vector3 warpedPivot,
            out LogicalVector3 relative)
        {
            warpedPivot = Vector3.zero;
            relative = LogicalVector3.Zero;
            Transform active = Selection.activeTransform != null
                ? Selection.activeTransform
                : targets[0];
            if (sceneView == null || active == null ||
                !active.TryGetComponent(out LogicalTransform logical) ||
                !logical.TryGetWorldLogical(
                    out LogicalPosition3 objectPosition,
                    out LogicalQuaternion _,
                    out LogicalScalar _))
            {
                return false;
            }

            SceneViewLogicalRenderContext context =
                SceneViewLogicalViewportController.GetLastRenderedContext(sceneView.camera);
            if (!LogicalWarpCameraSelection.TryResolveEffectiveRadialCenter(
                    state,sceneView,in context,out LogicalPosition3 cameraPosition) ||
                !LogicalPosition3.TryDifference(
                    objectPosition, cameraPosition, out LogicalVector3 difference))
            {
                return false;
            }

            relative = difference;
            if (!curve.TryMap(relative, out float3 mapped))
            {
                return false;
            }

            // ここは呼び出し元から渡された warpCenter を使います（sceneView.camera.transform.position
            // を直接読んではいけません）。DrawSelfCenteredRadialGizmos参照——自己中心Radialでは
            // ライブなカメラ位置がイベントごとに微妙に動き得るため、GPUの描画基準（直近Repaintで
            // 凍結されたRadialGlobalEditorAnchorの位置）と食い違うと、ドラッグ量の逆変換が壊れます。
            warpedPivot = warpCenter + ToVector3(mapped);
            return true;
        }

        private static UnityEngine.Object[] GetUndoTargets(Transform[] targets)
        {
            var undoTargets = new UnityEngine.Object[targets.Length];
            for (int i = 0; i < targets.Length; i++)
            {
                Transform target = targets[i];
                undoTargets[i] = target != null &&
                    target.TryGetComponent(out LogicalTransform logical)
                    ? logical
                    : target;
            }

            return undoTargets;
        }

        private static bool TryCreateLogicalVector(
            in float3 value, out LogicalVector3 logical)
        {
            return LogicalVector3.TryFromFloat3(value, out logical);
        }

        private static void DrawRadialRotateHandle(
            Transform[] targets, Vector3 pivot, Vector3 warpedPivot, Quaternion handleRotation)
        {
            EditorGUI.BeginChangeCheck();
            Quaternion rotated = Handles.RotationHandle(handleRotation, warpedPivot);
            if (!EditorGUI.EndChangeCheck())
            {
                return;
            }

            if (!EnsureDragSnapshot(targets, pivot))
            {
                return;
            }

            // 戻り値をそのまま rotation へ代入してはいけません。Tools.handleRotation は
            // Global ピボットモードでは（オブジェクトの姿勢と無関係な）ワールド軸の回転を返すため、
            // 代入すると姿勢が飛びます。ハンドルが生んだ回転の差分だけを適用します。
            Quaternion delta = rotated * Quaternion.Inverse(handleRotation);

            Undo.RecordObjects(GetUndoTargets(targets), OmniL10n.Tr("Omni: Rotate via Logarithmic-Side Gizmo"));
            bool hasLogicalDelta =
                TryCreateLogicalQuaternion(delta, out LogicalQuaternion logicalDelta);
            for (int i = 0; i < targets.Length; i++)
            {
                if (targets[i] == null)
                {
                    continue;
                }

                DragPose start = s_DragStartPoses[i];
                if (start.Logical != null && hasLogicalDelta &&
                    s_HasDragStartLogicalPivot &&
                    LogicalPosition3.TryDifference(
                        start.LogicalWorldPosition,
                        s_DragStartLogicalPivot,
                        out LogicalVector3 offset) &&
                    LogicalQuaternion.TryRotate(
                        logicalDelta, offset, out LogicalVector3 rotatedOffset) &&
                    LogicalPosition3.TryAdd(
                        s_DragStartLogicalPivot,
                        rotatedOffset,
                        out LogicalPosition3 rotatedPosition) &&
                    LogicalQuaternion.TryMultiply(
                        logicalDelta,
                        start.LogicalWorldRotation,
                        out LogicalQuaternion rotatedLogical) &&
                    start.Logical.SetWorldLogical(
                        rotatedPosition,
                        rotatedLogical,
                        start.LogicalWorldScale))
                {
                    start.Logical.SyncUnityTransform();
                    continue;
                }

                targets[i].rotation = delta * start.Rotation;

                // Unity 標準ツールと同じく、ピボット周りに公転もさせます。
                targets[i].position =
                    s_DragStartPivot + (delta * (start.Position - s_DragStartPivot));
            }
        }

        private static void DrawRadialScaleHandle(
            Transform[] targets, Vector3 pivot, Vector3 warpedPivot, Quaternion handleRotation)
        {
            Transform active = Selection.activeTransform;
            Vector3 reference = active != null ? active.localScale : targets[0].localScale;

            EditorGUI.BeginChangeCheck();
            Vector3 scaled = Handles.ScaleHandle(
                reference, warpedPivot, handleRotation,
                HandleUtility.GetHandleSize(warpedPivot));
            if (!EditorGUI.EndChangeCheck())
            {
                return;
            }

            if (!EnsureDragSnapshot(targets, pivot))
            {
                return;
            }

            Vector3 ratio = ComputeScaleRatio(s_DragStartReferenceScale, scaled);

            Undo.RecordObjects(GetUndoTargets(targets), OmniL10n.Tr("Omni: Scale via Logarithmic-Side Gizmo"));
            bool hasLogicalRatio =
                TryCreateLogicalVector(ToFloat3(ratio), out LogicalVector3 logicalRatio);
            for (int i = 0; i < targets.Length; i++)
            {
                if (targets[i] == null)
                {
                    continue;
                }

                DragPose start = s_DragStartPoses[i];
                if (start.Logical != null && hasLogicalRatio &&
                    s_HasDragStartLogicalPivot &&
                    TryScaleLogicalPose(
                        in start, in logicalRatio, out LogicalPosition3 scaledPosition,
                        out LogicalVector3 scaledWorldScale) &&
                    start.Logical.SetWorldLogical(
                        scaledPosition,
                        start.LogicalWorldRotation,
                        scaledWorldScale))
                {
                    start.Logical.SyncUnityTransform();
                    continue;
                }

                targets[i].localScale = Vector3.Scale(start.UnityLocalScale, ratio);

                Vector3 offset = start.Position - s_DragStartPivot;
                targets[i].position = s_DragStartPivot + Vector3.Scale(offset, ratio);
            }
        }

        /// <summary>
        /// 開始スケールに対する比率を返します。成分が 0 の軸は 1 に固定します。
        /// </summary>
        /// <remarks>
        /// 0 除算で NaN を作って Transform へ入れると、その対象は画面から消えたまま
        /// 数値で直すしか復帰手段が無くなります。
        /// </remarks>
        private static Vector3 ComputeScaleRatio(Vector3 startScale, Vector3 newScale)
        {
            return new Vector3(
                Mathf.Approximately(startScale.x, 0f) ? 1f : newScale.x / startScale.x,
                Mathf.Approximately(startScale.y, 0f) ? 1f : newScale.y / startScale.y,
                Mathf.Approximately(startScale.z, 0f) ? 1f : newScale.z / startScale.z);
        }

        /// <summary>
        /// ドラッグ開始時のスナップショットを必要なら取り、使える状態なら true を返します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// ハンドルを離した（<see cref="GUIUtility.hotControl"/> が 0 に戻った）ら破棄し、次の
        /// ドラッグで作り直します。これがあるおかげで、書き込みを毎フレーム
        /// 「スナップショット＋総変化量」で表現でき、差分の累積が起きません。
        /// </para>
        /// <para>
        /// 対象の並びが変わった（選択が変わった）場合も作り直します。並びがズレたまま
        /// インデックスで引くと、別のオブジェクトの姿勢を書いてしまいます。
        /// </para>
        /// </remarks>
        private static bool EnsureDragSnapshot(
            Transform[] targets, Vector3 pivot, LogicalVector3? pivotRelative = null,
            Vector3? warpedPivot = null)
        {
            if (s_DragStartPoses != null &&
                s_DragSnapshotControl == GUIUtility.hotControl &&
                s_DragSnapshotTargets != null &&
                SameTargets(s_DragSnapshotTargets, targets))
            {
                return true;
            }

            s_DragSnapshotControl = GUIUtility.hotControl;
            s_DragSnapshotTargets = targets;
            s_DragStartPivot = pivot;
            if (pivotRelative.HasValue)
            {
                s_DragStartPivotRelative = pivotRelative.Value;
            }
            else if (!LogicalVector3.TryFromFloat3(
                         ToFloat3(pivot), out s_DragStartPivotRelative))
            {
                return false;
            }

            s_DragStartWarpedPivot = warpedPivot ?? pivot;
            s_HasDragStartLogicalPivot = false;
            Transform active = Selection.activeTransform;
            if (active != null &&
                active.TryGetComponent(out LogicalTransform activeLogical) &&
                activeLogical.TryGetWorldLogicalTrs(
                    out s_DragStartLogicalPivot,
                    out LogicalQuaternion _,
                    out LogicalVector3 _))
            {
                s_HasDragStartLogicalPivot = true;
            }
            s_DragStartPoses = new DragPose[targets.Length];

            for (int i = 0; i < targets.Length; i++)
            {
                Transform t = targets[i];
                if (t == null)
                {
                    continue;
                }

                s_DragStartPoses[i] = new DragPose
                {
                    Position = t.position,
                    Rotation = t.rotation,
                    UnityLocalScale = t.localScale,
                };
                if (t.TryGetComponent(out LogicalTransform logical))
                {
                    s_DragStartPoses[i].Logical = logical;
                    s_DragStartPoses[i].StartLocalPosition = logical.LocalPosition;
                    s_DragStartPoses[i].StartLocalRotation = logical.LocalRotation;
                    s_DragStartPoses[i].StartLocalScale = logical.LocalScale;
                    logical.TryGetWorldLogicalTrs(
                        out s_DragStartPoses[i].LogicalWorldPosition,
                        out s_DragStartPoses[i].LogicalWorldRotation,
                        out s_DragStartPoses[i].LogicalWorldScale);
                }
            }

            s_DragStartReferenceScale = active != null ? active.localScale : targets[0].localScale;
            return true;
        }

        private static bool TryScaleLogicalPose(
            in DragPose start,
            in LogicalVector3 ratio,
            out LogicalPosition3 position,
            out LogicalVector3 worldScale)
        {
            position = start.LogicalWorldPosition;
            worldScale = start.LogicalWorldScale;
            if (!LogicalPosition3.TryDifference(
                    start.LogicalWorldPosition,
                    s_DragStartLogicalPivot,
                    out LogicalVector3 offset) ||
                !LogicalScalar.TryMultiply(offset.X, ratio.X, out LogicalScalar ox) ||
                !LogicalScalar.TryMultiply(offset.Y, ratio.Y, out LogicalScalar oy) ||
                !LogicalScalar.TryMultiply(offset.Z, ratio.Z, out LogicalScalar oz) ||
                !LogicalPosition3.TryAdd(
                    s_DragStartLogicalPivot,
                    new LogicalVector3(ox, oy, oz),
                    out position) ||
                !LogicalScalar.TryMultiply(
                    start.LogicalWorldScale.X, ratio.X, out LogicalScalar sx) ||
                !LogicalScalar.TryMultiply(
                    start.LogicalWorldScale.Y, ratio.Y, out LogicalScalar sy) ||
                !LogicalScalar.TryMultiply(
                    start.LogicalWorldScale.Z, ratio.Z, out LogicalScalar sz))
            {
                return false;
            }

            worldScale = new LogicalVector3(sx, sy, sz);
            return true;
        }

        private static bool TryCreateLogicalQuaternion(
            Quaternion value, out LogicalQuaternion logical)
        {
            logical = LogicalQuaternion.Identity;
            if (!LogicalRotationScalar.TryFromFloat(
                    value.x, out LogicalRotationScalar x) ||
                !LogicalRotationScalar.TryFromFloat(
                    value.y, out LogicalRotationScalar y) ||
                !LogicalRotationScalar.TryFromFloat(
                    value.z, out LogicalRotationScalar z) ||
                !LogicalRotationScalar.TryFromFloat(
                    value.w, out LogicalRotationScalar w))
            {
                return false;
            }

            return LogicalQuaternion.TryNormalize(
                new LogicalQuaternion(x, y, z, w), out logical);
        }

        private static bool SameTargets(Transform[] a, Transform[] b)
        {
            if (a.Length != b.Length)
            {
                return false;
            }

            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static float3 ToFloat3(Vector3 value) => new(value.x, value.y, value.z);

        private static Vector3 ToVector3(float3 value) =>
            new(value.x, value.y, value.z);

        /// <summary>
        /// 比較表示中のクリック選択・矩形ドラッグ選択・選択解除をまとめて引き受けます。
        /// イベントを消費したら true。
        /// </summary>
        /// <remarks>
        /// <para>
        /// Standard 側の絵は<b>プロキシ</b>が描いており、そのプロキシは
        /// <see cref="HideFlags.HideAndDontSave"/> のため Unity のピッキング候補に入りません
        /// （hideFlags を緩めて <see cref="HideFlags.NotEditable"/> を落としても候補に入らないことを
        /// 実機で確認済み）。そのため Standard 側は自前でレイを飛ばす必要があります。
        /// レイを飛ばす先は<b>ワープ前の</b><see cref="Renderer.localToWorldMatrix"/> と
        /// <see cref="ComparisonTarget.LocalVertices"/> で、これは Standard プロキシが置かれている
        /// 位置（<see cref="EnsureStandardProxy"/> が <see cref="ComparisonTarget.LocalToWorld"/> を
        /// そのまま複製している）と同一なので、見えている絵と当たり判定が必ず一致します。
        /// </para>
        /// <para>
        /// <b>なぜ選択の責務ごと引き取るのか。</b><see cref="HandleUtility.AddDefaultControl"/> で
        /// 既定コントロールを登録すると <see cref="HandleUtility.nearestControl"/> が自分になり、
        /// Unity 自身のクリック選択は「どのコントロールもクリックを主張していない」ことを前提に
        /// 走るため<b>丸ごと抑止されます</b>。以前は登録だけして代わりを用意しておらず、
        /// 空クリックでの選択解除も、対数側オブジェクトのクリック選択も動かない状態でした。
        /// 抑止するなら、クリック・矩形・解除のすべてをここで完結させる必要があります。
        /// </para>
        /// <para>
        /// 既定コントロールは<b>実体のあるハンドルには必ず負けます</b>。そのため Unity 標準の
        /// Transform ギズモと <see cref="DrawRadialTransformGizmos"/> の対数側ハンドルは、
        /// この登録があっても従来どおり掴めます（掴めなくなるのは
        /// <c>MouseDown</c> を無条件に <c>Use()</c> していた頃の症状です）。
        /// </para>
        /// <para>
        /// Standard 側と Radial 側が画面上で重なった場合は Standard 側が優先されます。
        /// 比較表示は両者が別の位置に出るのが前提なので、通常は起きません。
        /// </para>
        /// </remarks>
        private static void ReleaseComparisonPickingControl(SceneView sceneView)
        {
            if (sceneView == null || s_ComparisonPickingControlId == 0 ||
                s_ComparisonPickingSceneViewId != sceneView.GetEntityId())
            {
                return;
            }

            if (GUIUtility.hotControl == s_ComparisonPickingControlId)
            {
                GUIUtility.hotControl = 0;
            }

            s_ComparisonPickingControlId = 0;
            s_ComparisonPickingSceneViewId = EntityId.None;
            s_IsMarqueeDragging = false;
            s_DragStartMouse = default;
        }

        private static bool IsComparisonPickingOwner(SceneView sceneView, int controlId)
        {
            return sceneView != null && controlId != 0 &&
                s_ComparisonPickingControlId == controlId &&
                s_ComparisonPickingSceneViewId == sceneView.GetEntityId();
        }

        private static int ResolveComparisonPickingControlId(
            SceneView sceneView, Event e, int generatedControlId)
        {
            if (sceneView == null)
            {
                return generatedControlId;
            }

            EntityId sceneViewId = sceneView.GetEntityId();
            if (s_ComparisonPickingControlId != 0 &&
                s_ComparisonPickingSceneViewId == sceneViewId)
            {
                return s_ComparisonPickingControlId;
            }

            bool mouseDown = e != null &&
                (e.type == EventType.MouseDown || e.rawType == EventType.MouseDown);
            return mouseDown && s_ComparisonLayoutControlId != 0 &&
                   s_ComparisonLayoutSceneViewId == sceneViewId
                ? s_ComparisonLayoutControlId
                : generatedControlId;
        }

        private static bool HandlePicking(
            OmniViewState state,
            SceneView sceneView,
            Camera warpCamera,
            in RadialSettings curve,
            int nearestBeforeLogicalGizmos,
            int nearestAfterLogicalGizmos)
        {
            // GetControlIDは毎イベント同じ順で呼びます。実際に使うIDは、開始済み操作または
            // 直前LayoutのScene View固有IDを優先し、Unity 6.5のイベント間ID変動を避けます。
            int generatedControlId =
                GUIUtility.GetControlID(ComparisonPickingControlHint, FocusType.Passive);
            Event e = Event.current;
            int controlId = ResolveComparisonPickingControlId(
                sceneView, e, generatedControlId);

            if (TryObservePanelOwnedImguiEvent(
                    sceneView, PanelPickingRoute.Comparison, e))
            {
                return false;
            }

            // AltはScene Viewの視点操作です。両側とも非表示ならUnity標準選択へ戻します。
            if (e == null || e.alt ||
                (state.StandardDisplayMode == OmniMeshDisplayMode.None &&
                 state.RadialDisplayMode == OmniMeshDisplayMode.None))
            {
                ReleaseComparisonPickingControl(sceneView);
                return false;
            }

            EventType controlEventType = e.GetTypeForControl(controlId);
            if (controlEventType == EventType.Used &&
                (e.rawType == EventType.MouseDown ||
                 e.rawType == EventType.MouseDrag ||
                 e.rawType == EventType.MouseUp))
            {
                controlEventType = e.rawType;
            }

            switch (controlEventType)
            {
                case EventType.Layout:
                {
                    EntityId sceneViewId = sceneView.GetEntityId();
                    s_ComparisonLayoutControlId = generatedControlId;
                    s_ComparisonLayoutSceneViewId = sceneViewId;
                    HandleUtility.AddDefaultControl(generatedControlId);

                    bool shouldPromote =
                        ShouldPromoteSelfCenteredPickingControlForTesting(
                            EventType.Layout,
                            layoutMatches: true,
                            alreadyOwned: s_ComparisonPickingControlId != 0,
                            hasSelection: Selection.activeGameObject != null,
                            selectionHasLogicalOwner: SelectionHasLogicalOwner(),
                            selfControlId: generatedControlId,
                            nearestBeforeLogicalGizmos,
                            nearestAfterLogicalGizmos);
                    if (shouldPromote)
                    {
                        HandleUtility.AddControl(
                            generatedControlId,
                            SelfCenteredPickingPromotionDistanceForTesting);
                    }

                    s_ComparisonPanelLayoutSceneViewId = sceneViewId;
                    s_ComparisonPanelLayoutNearestControl =
                        HandleUtility.nearestControl;
                    s_ComparisonPanelLayoutCaptureEligible =
                        HandleUtility.nearestControl == generatedControlId;
                    return false;
                }

                case EventType.MouseDown:
                {
                    bool cachedLayoutMatches =
                        s_ComparisonPanelLayoutSceneViewId ==
                        sceneView.GetEntityId();
                    int nearestControl = ResolvePanelPointerNearestForTesting(
                        cachedLayoutMatches,
                        s_ComparisonPanelLayoutCaptureEligible,
                        s_ComparisonPanelLayoutNearestControl,
                        HandleUtility.nearestControl);
                    if (e.button != 0 || nearestControl != controlId)
                    {
                        return false;
                    }

                    ReleaseComparisonPickingControl(sceneView);
                    s_DragStartMouse = e.mousePosition;
                    s_IsMarqueeDragging = false;
                    GUIUtility.hotControl = controlId;
                    s_ComparisonPickingControlId = controlId;
                    s_ComparisonPickingSceneViewId = sceneView.GetEntityId();
                    s_PickingDiagnosticRoute = PanelPickingRoute.Comparison;
                    s_PickingDiagnosticMouseDownCaptured = true;
                    if (e.type != EventType.Used)
                    {
                        e.Use();
                    }
                    return true;
                }

                case EventType.MouseDrag:
                    if (!CanContinueSelfCenteredPickingForTesting(
                            IsComparisonPickingOwner(sceneView, controlId),
                            GUIUtility.hotControl,
                            controlId))
                    {
                        if (s_ComparisonPickingControlId == controlId)
                        {
                            ReleaseComparisonPickingControl(sceneView);
                        }
                        return false;
                    }

                    if (!s_IsMarqueeDragging &&
                        Vector2.Distance(e.mousePosition, s_DragStartMouse) >
                        MarqueeMinDragDistance)
                    {
                        s_IsMarqueeDragging = true;
                    }

                    if (s_IsMarqueeDragging)
                    {
                        sceneView.Repaint();
                    }

                    if (e.type != EventType.Used)
                    {
                        e.Use();
                    }
                    return true;

                case EventType.Repaint:
                    if (!CanContinueSelfCenteredPickingForTesting(
                            IsComparisonPickingOwner(sceneView, controlId),
                            GUIUtility.hotControl,
                            controlId))
                    {
                        if (s_ComparisonPickingControlId == controlId)
                        {
                            ReleaseComparisonPickingControl(sceneView);
                        }
                        return false;
                    }

                    // 単純クリックでもMouseDownとMouseUpの間のRepaintでControlを解放しません。
                    // 旧処理はmarquee=falseを失敗扱いにしたため、実クリックが断続的に消えていました。
                    if (!s_IsMarqueeDragging)
                    {
                        return false;
                    }

                    DrawMarquee(BuildMarqueeRect(e.mousePosition));
                    return false;

                case EventType.MouseUp:
                    if (!CanContinueSelfCenteredPickingForTesting(
                            IsComparisonPickingOwner(sceneView, controlId),
                            GUIUtility.hotControl,
                            controlId))
                    {
                        if (s_ComparisonPickingControlId == controlId)
                        {
                            ReleaseComparisonPickingControl(sceneView);
                        }
                        return false;
                    }

                    bool marquee = ResolveSelfCenteredMarqueeForTesting(
                        s_IsMarqueeDragging,
                        s_DragStartMouse,
                        e.mousePosition);
                    Rect marqueeRect = marquee
                        ? BuildMarqueeRect(e.mousePosition)
                        : default;
                    ReleaseComparisonPickingControl(sceneView);
                    if (marquee)
                    {
                        ApplyMarqueeSelection(
                            marqueeRect, sceneView, warpCamera, curve, state, e);
                    }
                    else
                    {
                        ApplyClickSelection(e, sceneView, state);
                    }

                    s_PickingDiagnosticMouseUpApplied = true;
                    if (e.type != EventType.Used)
                    {
                        e.Use();
                    }
                    return true;

                case EventType.Ignore:
                    ReleaseComparisonPickingControl(sceneView);
                    return false;
            }

            return false;
        }
        private static Rect BuildSelfCenteredMarqueeRect(Vector2 current)
        {
            return new Rect(
                Mathf.Min(s_SelfCenteredDragStartMouse.x, current.x),
                Mathf.Min(s_SelfCenteredDragStartMouse.y, current.y),
                Mathf.Abs(current.x - s_SelfCenteredDragStartMouse.x),
                Mathf.Abs(current.y - s_SelfCenteredDragStartMouse.y));
        }

        private static Rect BuildMarqueeRect(Vector2 current)
        {
            return new Rect(
                Mathf.Min(s_DragStartMouse.x, current.x),
                Mathf.Min(s_DragStartMouse.y, current.y),
                Mathf.Abs(current.x - s_DragStartMouse.x),
                Mathf.Abs(current.y - s_DragStartMouse.y));
        }

        private static void DrawMarquee(Rect rect)
        {
            Handles.BeginGUI();
            GUI.Box(rect, GUIContent.none);
            Handles.EndGUI();
        }

        /// <summary>
        /// 1点クリックでの選択を確定します。
        /// </summary>
        /// <remarks>
        /// 解決順は「Standard 側の自前レイキャスト → 自前 GPU ID ピッキング（Unity 契約） →
        /// 選択解除」です。2段目は <see cref="OmniSelfCenteredRadialGpuPicker.TryPickUnityDetailed"/>
        /// で、以前は <see cref="HandleUtility.PickGameObject(Vector2, bool)"/> でしたが、それは
        /// Unity 標準 Picking で Scene BRG の Picking culling を起動し得るため撤廃しました
        /// （不正な Frustum を渡されるとバックエンドが恒久停止する既知の連鎖不具合があったため）。
        /// GPU Picker は自前の <c>ScenePickingPass</c> 解決を使うため、比較表示外の通常オブジェクト
        /// もここで拾え、選択を引き取っても Unity の挙動を損ないません。
        /// </remarks>
        private static void ApplyClickSelection(Event e, SceneView sceneView, OmniViewState state)
        {
            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            if (state != null &&
                state.StandardDisplayMode != OmniMeshDisplayMode.None &&
                TryRaycastStandardSide(ray, out GameObject hit))
            {
                ApplySelfCenteredClickResult(hit, e);
                OmniInvariantMonitor.NotifySelectionClickApplied(
                    SelfCenteredClickOutcome.Hit.ToString(),
                    hit != null ? hit.name : string.Empty,
                    "ComparisonStandard");
                return;
            }

            SceneViewLogicalRenderContext context = sceneView != null && sceneView.camera != null
                ? SceneViewLogicalViewportController.GetLastRenderedContext(sceneView.camera)
                : SceneViewLogicalRenderContext.None;
            // OverlayHiddenを最優先で見ます。RadialGlobalEditorDriver.ResolveDriverと同じ
            // ゲートで、非表示中は画面がUnity標準描画のためGPU Radialピッキングを試みません。
            bool radialVisible = state != null && !state.OverlayHidden &&
                (state.UseGameCameraAsWarpCenter ||
                 state.SceneViewMode == SceneViewWarpMode.Radial) &&
                state.RadialDisplayMode != OmniMeshDisplayMode.None;
            GameObject gpuHit = null;
            OmniSelfCenteredRadialGpuPicker.PickStatus status =
                OmniSelfCenteredRadialGpuPicker.PickStatus.Miss;
            if (radialVisible)
            {
                var pick = OmniPickCycle.Pick(sceneView, in context, e.mousePosition, e);
                status = pick.Status;
                gpuHit = pick.Hit;
            }

            // 未ワープのTransformに対するUnity契約PickingでRadial対象を採用すると、表示と
            // 異なる位置の対象を選んでしまいます。非Radial対象だけをフォールバックします。
            GameObject unityHit = PickNonRadialGameObject(sceneView, e.mousePosition);
            SelfCenteredClickResolution resolved = ResolveSelfCenteredRadialClick(
                status, gpuHit, unityHit, IsSelfCenteredRadialCpuTarget(unityHit));
            ApplySelfCenteredClickResolution(resolved, e);
            OmniInvariantMonitor.NotifySelectionClickApplied(
                resolved.Outcome.ToString(),
                resolved.Hit != null ? resolved.Hit.name : string.Empty,
                "Comparison" + status);
        }

        /// <summary>
        /// 自己中心Radialの1点クリックをGPUのScenePickingPassへ渡して確定します。
        /// </summary>
        private static void ApplySelfCenteredRadialClickSelection(
            Event e,
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            in SceneViewLogicalRenderContext context)
        {
            OmniSelfCenteredRadialGpuPicker.PickResult pick =
                OmniPickCycle.Pick(
                    sceneView, in context, e.mousePosition, e);

            GameObject unityHit = null;
            bool unityHitIsRadialTarget = false;
            if (pick.Status != OmniSelfCenteredRadialGpuPicker.PickStatus.Hit)
            {
                // Unity契約Pickingは非Radial対象を残すためだけに使います。GPU Pickerの
                // 準備失敗時にも未ワープのRadial座標を選ぶと、空クリックが選択解除になりません。
                unityHit = PickNonRadialGameObject(sceneView, e.mousePosition);
                unityHitIsRadialTarget = IsSelfCenteredRadialCpuTarget(unityHit);
            }

            SelfCenteredClickResolution resolution = ResolveSelfCenteredRadialClick(
                pick.Status, pick.Hit, unityHit, unityHitIsRadialTarget);
            ApplySelfCenteredClickResolution(resolution, e);
            OmniInvariantMonitor.NotifySelectionClickApplied(
                resolution.Outcome.ToString(),
                resolution.Hit != null ? resolution.Hit.name : string.Empty,
                pick.FailureStage.ToString());
        }

        /// <summary>自己中心Radialクリックを適用できる確度を表します。</summary>
        internal enum SelfCenteredClickOutcome
        {
            Hit,
            Miss,
            Unavailable,
        }

        /// <summary>ヒット対象と、空振り・一時利用不能を区別したクリック結果です。</summary>
        internal readonly struct SelfCenteredClickResolution
        {
            internal SelfCenteredClickResolution(SelfCenteredClickOutcome outcome, GameObject hit)
            {
                Outcome = outcome;
                Hit = hit;
            }

            internal SelfCenteredClickOutcome Outcome { get; }
            internal GameObject Hit { get; }
        }

        /// <summary>
        /// GPU ID PickingとUnity標準Pickingから、選択へ適用できる確定結果を解決します。
        /// GPUの実Missと、描画準備中・RenderErrorを同じnullへ潰してはいけません。
        /// </summary>
        internal static SelfCenteredClickResolution ResolveSelfCenteredRadialClick(
            OmniSelfCenteredRadialGpuPicker.PickStatus status,
            GameObject gpuHit,
            GameObject unityHit,
            bool unityHitIsRadialTarget)
        {
            if (status == OmniSelfCenteredRadialGpuPicker.PickStatus.Hit && gpuHit != null)
            {
                return new SelfCenteredClickResolution(SelfCenteredClickOutcome.Hit, gpuHit);
            }

            if (!unityHitIsRadialTarget && unityHit != null)
            {
                return new SelfCenteredClickResolution(SelfCenteredClickOutcome.Hit, unityHit);
            }

            if (status == OmniSelfCenteredRadialGpuPicker.PickStatus.Miss)
            {
                return new SelfCenteredClickResolution(SelfCenteredClickOutcome.Miss, null);
            }

            return new SelfCenteredClickResolution(SelfCenteredClickOutcome.Unavailable, null);
        }

        /// <summary>
        /// 実GPU PickingとUnity Pickingの双方に描画対象が無い地点だけを、検証用の確定空点とします。
        /// </summary>
        internal static bool IsJointPickingEmptyForTesting(
            OmniSelfCenteredRadialGpuPicker.PickStatus gpuStatus,
            GameObject unityHit)
        {
            return gpuStatus == OmniSelfCenteredRadialGpuPicker.PickStatus.Miss &&
                unityHit == null;
        }

        /// <summary>
        /// Unity契約（未ワープ実Transform）でクリック位置の最前面GameObjectを解決します。
        /// </summary>
        /// <remarks>
        /// 以前は<see cref="HandleUtility.PickGameObject(Vector2, bool)"/>で、Radial Authoring
        /// Rendererをignore配列に積んで非Radial対象だけを拾っていました。しかし
        /// <c>HandleUtility.PickGameObject</c>はUnity標準PickingでScene BRGのPicking cullingを
        /// 起動します。Radial表示中にBRGへ不正な（NaN/Infinityを含む）Frustumが渡ると、
        /// バックエンド全体が恒久的に描画停止する既知の連鎖不具合があったため撤廃しました
        /// （フォールバックはバグをごまかすため使わない、というこのリポジトリの一般ルールにも
        /// 合致します）。代わりに<see cref="OmniSelfCenteredRadialGpuPicker"/>をUnity契約で
        /// 使います。GPU PickerはScene BRGの<c>OnPerformCulling</c>を一切経由しないため、
        /// ignore配列を組む必要すらありません（Radial管理下の対象はGPU Picker自身の
        /// contract判定で除外されます）。
        /// </remarks>
        internal static GameObject PickNonRadialGameObject(SceneView sceneView, Vector2 position)
        {
            return OmniSelfCenteredRadialGpuPicker.TryPickUnityDetailed(sceneView, position).Hit;
        }

        /// <summary>
        /// GPU ID PickingとUnity標準Pickingから、自己中心Radialで採用するクリック対象を決定します。
        /// </summary>
        /// <remarks>
        /// GPUのIDバッファが空振りまたは一時失敗した場合でも、Unityの絶対Transform基準で
        /// Radial対象を選び直してはいけません。非Radial対象だけを標準Pickingへ委譲します。
        /// </remarks>
        internal static GameObject ResolveSelfCenteredRadialClickHit(
            OmniSelfCenteredRadialGpuPicker.PickStatus status,
            GameObject gpuHit,
            GameObject unityHit,
            bool unityHitIsRadialTarget)
        {
            return ResolveSelfCenteredRadialClick(
                status, gpuHit, unityHit, unityHitIsRadialTarget).Hit;
        }

        /// <summary>確定したクリック結果へScene View標準の修飾キー規約を適用します。</summary>
        internal static void ApplySelfCenteredClickResolution(
            in SelfCenteredClickResolution resolution, Event e)
        {
            if (resolution.Outcome == SelfCenteredClickOutcome.Unavailable)
            {
                // 一時的にPickerを使えないだけで、実Missではありません。選択を維持し、
                // 次のユーザー入力まで自動再試行や周期Repaintを発生させません。
                return;
            }

            if (resolution.Outcome == SelfCenteredClickOutcome.Miss)
            {
                if (!e.shift && !e.control && !e.command)
                {
                    Selection.activeGameObject = null;
                }

                SceneView.RepaintAll();
                return;
            }

            ApplySelfCenteredClickResult(resolution.Hit, e);
        }

        /// <summary>
        /// 自己中心Radialクリックのヒット結果へ、Scene View標準の修飾キー規約を適用します。
        /// </summary>
        private static void ApplySelfCenteredClickResult(GameObject hit, Event e)
        {
            if (hit == null)
            {
                if (!e.shift && !e.control && !e.command)
                {
                    Selection.activeGameObject = null;
                }

                SceneView.RepaintAll();

                return;
            }

            if (e.shift)
            {
                AddToSelection(hit);
            }
            else if (e.control || e.command)
            {
                ToggleSelection(hit);
            }
            else
            {
                Selection.activeGameObject = hit;
            }

            SceneView.RepaintAll();
        }

        private static void ApplySelfCenteredRadialMarqueeSelection(
            Rect rect,
            SceneView sceneView,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            in SceneViewLogicalRenderContext context,
            Event e)
        {
            s_MarqueeHits.Clear();
            OmniSelfCenteredRadialGpuPicker.PickStatus radialStatus =
                OmniSelfCenteredRadialGpuPicker.TryPickRect(
                    sceneView, in context, rect, s_MarqueeHits);

            // 非Radial対象はUnity契約（未ワープ実Transform）のGPU矩形Pickingへ委譲します
            // （HandleUtility.PickRectObjectsはScene BRGのPicking cullingを起動し得るため
            // 撤廃済み）。Radial側のスナップショット未準備・描画失敗時は、Unity契約だけの
            // 結果へ縮退します。
            bool acceptAllUnityHits =
                radialStatus != OmniSelfCenteredRadialGpuPicker.PickStatus.Miss &&
                radialStatus != OmniSelfCenteredRadialGpuPicker.PickStatus.Hit;
            s_UnityMarqueeHits.Clear();
            OmniSelfCenteredRadialGpuPicker.TryPickUnityRectDetailed(
                sceneView, rect, s_UnityMarqueeHits);
            for (int i = 0; i < s_UnityMarqueeHits.Count; i++)
            {
                GameObject unityHit = s_UnityMarqueeHits[i];
                if (acceptAllUnityHits || !IsSelfCenteredRadialCpuTarget(unityHit))
                {
                    AddMarqueeHit(unityHit);
                }
            }

            ApplySelectionSet(s_MarqueeHits, e);
        }

        private static bool IsSelfCenteredRadialCpuTarget(GameObject candidate)
        {
            if (candidate == null)
            {
                return false;
            }

            // BRG移行後のAuthoring RendererはLegacyのTargets列から外れますが、
            // 恒久抑止leaseがBRG所有権の正本です。ここを見ないとGPU PickerがMissした地点で
            // 未ワープの巨大RendererをUnity Pickingが拾い、画面に無いSun/Earth等を選択します。
            // Dictionary lookupだけなので、Scene/Renderer全走査や毎フレーム処理は増えません。
            Renderer ownedRenderer = candidate.GetComponent<Renderer>();
            if (ownedRenderer != null &&
                RadialRendererSuppressionRegistry.IsPersistentlySuppressed(ownedRenderer))
            {
                return true;
            }

            IReadOnlyList<Renderer> targets = RadialGlobalRenderSystem.Targets;
            for (int i = 0; i < targets.Count; i++)
            {
                Renderer renderer = targets[i];
                if (renderer != null && renderer.gameObject == candidate &&
                    TryGetSelfCenteredRadialTarget(renderer, out _))
                {
                    return true;
                }
            }

            IReadOnlyList<Terrain> terrains = RadialGlobalRenderSystem.TerrainTargets;
            for (int i = 0; i < terrains.Count; i++)
            {
                Terrain terrain = terrains[i];
                if (terrain != null && terrain.gameObject == candidate &&
                    TryGetSelfCenteredRadialTerrainTarget(terrain, out _))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Radial対象のうち、GPUと同じ各頂点ワープをCPUで再現できるMeshRendererを取り出します。
        /// </summary>
        private static bool TryGetSelfCenteredRadialTarget(
            Renderer renderer, out ComparisonTarget target)
        {
            target = default;
            return renderer != null && renderer.enabled && renderer.gameObject.activeInHierarchy &&
                   TryGetTarget(renderer, out target);
        }

        /// <summary>
        /// Radial Terrainの既存格子を、自己中心選択に使える形で取り出します。
        /// </summary>
        private static bool TryGetSelfCenteredRadialTerrainTarget(
            Terrain terrain, out ComparisonTarget target)
        {
            target = default;
            return terrain != null && terrain.enabled && terrain.gameObject.activeInHierarchy &&
                   TryGetTerrainTarget(terrain, out target);
        }

        private static void AddMarqueeHit(GameObject candidate)
        {
            if (candidate != null && !s_MarqueeHits.Contains(candidate))
            {
                s_MarqueeHits.Add(candidate);
            }
        }
        /// <summary>
        /// 矩形内の対象を、Standard 側（ワープ前）と Radial 側（ワープ後）の両方で拾います。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 判定は各対象の実 AABB の8頂点を投影して作る<b>画面 AABB と選択矩形の交差</b>です。
        /// Radial 側はその8頂点を <see cref="RadialSettings.TryMap"/> でワープしてから投影します。
        /// 1対象あたり <c>TryMap</c> 8回で済むので、頂点単位の CPU ワープ（Omni が GPU へ
        /// 移した処理）を復活させずに両側を判定できます。
        /// </para>
        /// <para>
        /// 画面 AABB による判定は Unity のピクセル単位判定とは違う近似です。斜めに細長い形は
        /// 矩形の外でも拾われることがあります。矩形選択の用途では実用上問題になりません。
        /// </para>
        /// </remarks>
        private static void ApplyMarqueeSelection(
            Rect rect,
            SceneView sceneView,
            Camera warpCamera,
            in RadialSettings curve,
            OmniViewState state,
            Event e)
        {
            s_MarqueeHits.Clear();

            // OverlayHiddenを最優先で見ます。RadialGlobalEditorDriver.ResolveDriverと同じ
            // ゲートで、非表示中は画面がUnity標準描画のためGPU Radialピッキングを試みません。
            bool radialVisible = state != null && !state.OverlayHidden &&
                (state.UseGameCameraAsWarpCenter ||
                 state.SceneViewMode == SceneViewWarpMode.Radial) &&
                state.RadialDisplayMode != OmniMeshDisplayMode.None;
            if (radialVisible && sceneView != null && sceneView.camera != null)
            {
                SceneViewLogicalRenderContext context =
                    SceneViewLogicalViewportController.GetLastRenderedContext(sceneView.camera);
                OmniSelfCenteredRadialGpuPicker.TryPickRect(
                    sceneView, in context, rect, s_MarqueeHits);
            }

            Camera viewCamera = ResolveViewCamera(sceneView);
            if (viewCamera != null)
            {
                IReadOnlyList<Renderer> targets = RefreshRadialTargetLookups();
                Vector3 warpCenter = warpCamera.transform.position;

                for (int i = 0; i < targets.Count; i++)
                {
                    Renderer renderer = targets[i];
                    if (renderer == null)
                    {
                        continue;
                    }

                    if(!TryGetSafePhysicalBounds(renderer,out Bounds bounds))
                    {
                        continue;
                    }

                    // Standard側は従来の実座標AABB判定を維持します。圧縮Radial側は上の
                    // ScenePickingPassでピクセル単位に解決済みであり、近似AABBを混ぜません。
                    if (IntersectsMarquee(rect, bounds, viewCamera, warpCenter, curve, warped: false))
                    {
                        AddMarqueeHit(renderer.gameObject);
                    }
                }
            }

            // 比較レンダラーの対象外はUnity契約（未ワープ実Transform）のGPU矩形Pickingへ
            // 委譲します（HandleUtility.PickRectObjectsはScene BRGのPicking cullingを
            // 起動し得るため撤廃済み）。ただしRadial対象は未ワープTransformで判定される
            // ため、GPU ID Pickingの結果以外は採用しません。
            s_UnityMarqueeHits.Clear();
            OmniSelfCenteredRadialGpuPicker.TryPickUnityRectDetailed(
                sceneView, rect, s_UnityMarqueeHits);
            for (int i = 0; i < s_UnityMarqueeHits.Count; i++)
            {
                GameObject unityHit = s_UnityMarqueeHits[i];
                if (!IsSelfCenteredRadialCpuTarget(unityHit))
                {
                    AddMarqueeHit(unityHit);
                }
            }

            ApplySelectionSet(s_MarqueeHits, e);
        }

        private static Camera ResolveViewCamera(SceneView sceneView)
        {
            if (Camera.current != null)
            {
                return Camera.current;
            }

            if (sceneView != null)
            {
                return sceneView.camera;
            }

            return null;
        }

        /// <summary>
        /// AABB の8頂点を（必要ならワープしてから）投影し、画面 AABB が選択矩形と重なるかを返します。
        /// </summary>
        private static bool IntersectsMarquee(
            Rect rect, Bounds bounds, Camera viewCamera, Vector3 warpCenter,
            in RadialSettings curve, bool warped)
        {
            Vector3 min = bounds.min;
            Vector3 max = bounds.max;

            float minX = float.PositiveInfinity;
            float minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;
            float maxY = float.NegativeInfinity;
            bool any = false;

            for (int corner = 0; corner < 8; corner++)
            {
                var world = new Vector3(
                    (corner & 1) == 0 ? min.x : max.x,
                    (corner & 2) == 0 ? min.y : max.y,
                    (corner & 4) == 0 ? min.z : max.z);

                if (warped)
                {
                    if (!LogicalVector3.TryFromFloat3(
                            ToFloat3(world - warpCenter), out LogicalVector3 relative) ||
                        !curve.TryMap(relative, out float3 mapped))
                    {
                        continue;
                    }

                    world = warpCenter + ToVector3(mapped);
                }

                // カメラ背面の点は WorldToGUIPoint が破綻するので落とします。
                // これを省くと、背後に回った対象が画面のどこかへ折り返して選択されます。
                if (viewCamera.WorldToViewportPoint(world).z <= 0f)
                {
                    continue;
                }

                Vector2 gui = HandleUtility.WorldToGUIPoint(world);
                minX = Mathf.Min(minX, gui.x);
                minY = Mathf.Min(minY, gui.y);
                maxX = Mathf.Max(maxX, gui.x);
                maxY = Mathf.Max(maxY, gui.y);
                any = true;
            }

            if (!any)
            {
                return false;
            }

            return maxX >= rect.xMin && minX <= rect.xMax &&
                   maxY >= rect.yMin && minY <= rect.yMax;
        }

        // ── 選択集合の操作 ────────────────────────────────────────────────

        private static void AddToSelection(GameObject gameObject)
        {
            GameObject[] current = Selection.gameObjects;
            for (int i = 0; i < current.Length; i++)
            {
                if (current[i] == gameObject)
                {
                    SetSelectionWithActiveObject(current, gameObject);
                    return;
                }
            }

            var added = new List<GameObject>(current.Length + 1);
            added.AddRange(current);
            added.Add(gameObject);
            SetSelectionWithActiveObject(added, gameObject);
        }

        private static void ToggleSelection(GameObject gameObject)
        {
            var current = new List<GameObject>(Selection.gameObjects);
            if (current.Remove(gameObject))
            {
                SetSelectionWithActiveObject(current, ResolveActiveObjectForSelection(current));
                return;
            }

            current.Add(gameObject);
            SetSelectionWithActiveObject(current, gameObject);
        }

        private static void SetSelectionWithActiveObject(
            IReadOnlyList<GameObject> selection, GameObject activeObject)
        {
            int count = selection == null ? 0 : selection.Count;
            var objects = new UnityEngine.Object[count];
            for (int i = 0; i < count; i++)
            {
                objects[i] = selection[i];
            }

            if (s_SetSelectionWithActiveObject != null)
            {
                try
                {
                    s_SetSelectionWithActiveObject.Invoke(null, new object[] { objects, activeObject });
                    return;
                }
                catch (TargetInvocationException)
                {
                }
            }

            Selection.objects = objects;
        }

        private static GameObject ResolveActiveObjectForSelection(
            IReadOnlyList<GameObject> selection)
        {
            GameObject active = Selection.activeGameObject;
            if (active != null && selection != null)
            {
                for (int i = 0; i < selection.Count; i++)
                {
                    if (selection[i] == active)
                    {
                        return active;
                    }
                }
            }

            return selection != null && selection.Count > 0 ? selection[0] : null;
        }

        /// <summary>
        /// 矩形選択の結果を適用します。Shift=追加 / Ctrl(Cmd)=トグル / 修飾なし=置き換えです。
        /// </summary>
        /// <remarks>
        /// <b>空の矩形でも修飾キーが無ければ選択を解除します。</b>「1件も無ければ何もしない」に
        /// すると、空振りの矩形ドラッグで選択が残り続けて Unity の挙動と食い違います。
        /// </remarks>
        private static void ApplySelectionSet(List<GameObject> hits, Event e)
        {
            if (e.shift)
            {
                var union = new List<GameObject>(Selection.gameObjects);
                foreach (GameObject hit in hits)
                {
                    if (!union.Contains(hit))
                    {
                        union.Add(hit);
                    }
                }

                Selection.objects = union.ToArray();
                SceneView.RepaintAll();
                return;
            }

            if (e.control || e.command)
            {
                var toggled = new List<GameObject>(Selection.gameObjects);
                foreach (GameObject hit in hits)
                {
                    if (!toggled.Remove(hit))
                    {
                        toggled.Add(hit);
                    }
                }

                Selection.objects = toggled.ToArray();
                SceneView.RepaintAll();
                return;
            }

            Selection.objects = hits.ToArray();
            SceneView.RepaintAll();
        }

        /// <summary>
        /// 「実際に GPU がワープしている対象」の参照集合を作り直します。
        /// <see cref="TryGetTarget"/> / <see cref="TryGetTerrainTarget"/> の受け入れ判定に使います。
        /// </summary>
        /// <remarks>
        /// 描画（Repaint）とクリック判定（MouseDown）は別イベントで来るため、描画側でだけ
        /// 作り直していると、クリック時には前回 Repaint 時点の集合を見ることになります。
        /// どちらの入口からも先頭で呼んで、常にその瞬間の対象集合で判定します。
        /// </remarks>
        private static IReadOnlyList<Renderer> RefreshRadialTargetLookups()
        {
            // Legacy描画の対象と、BRGが所有しているAuthoring正本を統合します。BRG所有中の
            // RendererはSetWarpExcludedによりLegacy Targetsから外れるため、旧一覧だけを見ると
            // 実物が描画中でも比較対象が0件になります。恒久抑止leaseはBRG所有権の正本であり、
            // 比較表示自身の一時Rendererは含まれません。
            s_EffectiveRadialTargets.Clear();
            s_RadialTargetLookup.Clear();
            IReadOnlyList<Renderer> radialTargets = RadialGlobalRenderSystem.Targets;
            for (int i = 0; i < radialTargets.Count; i++)
            {
                AddEffectiveRadialTarget(radialTargets[i]);
            }

            s_PersistentlySuppressedTargets.Clear();
            RadialRendererSuppressionRegistry.AppendPersistentlySuppressed(
                s_PersistentlySuppressedTargets);
            for (int i = 0; i < s_PersistentlySuppressedTargets.Count; i++)
            {
                AddEffectiveRadialTarget(s_PersistentlySuppressedTargets[i]);
            }

            s_RadialTerrainLookup.Clear();
            IReadOnlyList<Terrain> radialTerrains = RadialGlobalRenderSystem.TerrainTargets;
            for (int i = 0; i < radialTerrains.Count; i++)
            {
                if (radialTerrains[i] != null)
                {
                    s_RadialTerrainLookup.Add(radialTerrains[i]);
                }
            }

            return s_EffectiveRadialTargets;
        }

        /// <summary>
        /// LegacyとBRGにまたがる比較対象へ、破棄済み参照と重複を除いて追加します。
        /// </summary>
        private static void AddEffectiveRadialTarget(Renderer candidate)
        {
            if (candidate != null && s_RadialTargetLookup.Add(candidate))
            {
                s_EffectiveRadialTargets.Add(candidate);
            }
        }

        /// <summary>
        /// Standard/Radial比較表示に使えるMesh/Terrainの正本が現在1件以上あるかを返します。
        /// オーバーレイの「Radial対象なし」警告も描画側と同じBRG対応一覧で判定します。
        /// </summary>
        internal static bool HasEffectiveComparisonTargets()
        {
            RefreshRadialTargetLookups();
            return s_EffectiveRadialTargets.Count > 0 || s_RadialTerrainLookup.Count > 0;
        }

        /// <summary>BRG所有Rendererが比較対象へ統合されることを固定するテスト入口です。</summary>
        internal static bool IsEffectiveRadialTargetForTesting(Renderer renderer)
        {
            RefreshRadialTargetLookups();
            return renderer != null && s_RadialTargetLookup.Contains(renderer);
        }

        /// <summary>
        /// Standard 側（実座標）のメッシュ群へレイを飛ばし、最も近い当たりの実物を返します。
        /// </summary>
        private static bool TryRaycastStandardSide(Ray ray, out GameObject hit)
        {
            hit = null;
            float nearest = float.PositiveInfinity;

            IReadOnlyList<Renderer> radialTargets = RefreshRadialTargetLookups();
            for (int i = 0; i < radialTargets.Count; i++)
            {
                Renderer renderer = radialTargets[i];
                if (renderer == null)
                {
                    continue;
                }

                // 巨大論理対象はUnityのworldAABBを生成せず、粗い棄却を省略して後段の
                // 論理姿勢レイキャストへ進めます。
                if(TryGetSafePhysicalBounds(renderer,out Bounds bounds)&&!bounds.IntersectRay(ray))
                {
                    continue;
                }

                if (!TryGetTarget(renderer, out ComparisonTarget target))
                {
                    continue;
                }

                if (TryRaycastTarget(ray, in target, out float distance) && distance < nearest)
                {
                    nearest = distance;
                    hit = target.Owner;
                }
            }

            IReadOnlyList<Terrain> terrains = RadialGlobalRenderSystem.TerrainTargets;
            for (int i = 0; i < terrains.Count; i++)
            {
                if (terrains[i] == null)
                {
                    continue;
                }

                if (!TryGetTerrainTarget(terrains[i], out ComparisonTarget target))
                {
                    continue;
                }

                if (TryRaycastTarget(ray, in target, out float distance) && distance < nearest)
                {
                    nearest = distance;
                    hit = target.Owner;
                }
            }

            return hit != null;
        }

        /// <summary>
        /// 自己中心RadialでGPUと同じ論理姿勢を使い、最前面のワープ後メッシュを解決します。
        /// </summary>
        /// <summary>
        /// Returns true only when the logical AABB is entirely outside the selection frustum.
        /// Precision failures intentionally return false so the exact test remains the authority.
        /// </summary>
        private static bool IsDefinitelyOutsideSelfCenteredSelectionFrustum(
            in LogicalRenderPose pose,
            in LogicalPosition3 cameraPosition,
            in Bounds localBounds,
            in SelfCenteredSelectionFrustum frustum)
        {
            if (!frustum.IsValid ||
                !pose.TryGetWorldAabb(localBounds, out LogicalAabb bounds) ||
                !LogicalPosition3.TryDifference(
                    bounds.Center, cameraPosition, out LogicalVector3 center) ||
                !TryExpandSelfCenteredSelectionExtents(
                    bounds.Extents, out LogicalVector3 extents))
            {
                return false;
            }

            if (!TryIsSelfCenteredAabbOutsidePlane(
                    center, extents, frustum.Top, out bool topOutside) ||
                !TryIsSelfCenteredAabbOutsidePlane(
                    center, extents, frustum.Right, out bool rightOutside) ||
                !TryIsSelfCenteredAabbOutsidePlane(
                    center, extents, frustum.Bottom, out bool bottomOutside) ||
                !TryIsSelfCenteredAabbOutsidePlane(
                    center, extents, frustum.Left, out bool leftOutside))
            {
                return false;
            }

            return topOutside || rightOutside || bottomOutside || leftOutside;
        }

        private static bool TryExpandSelfCenteredSelectionExtents(
            in LogicalVector3 source, out LogicalVector3 expanded)
        {
            expanded = LogicalVector3.Zero;
            if (!LogicalScalar.TryFromFloat(
                    SelfCenteredSelectionFrustumRelativeExtentPadding,
                    out LogicalScalar relativePadding) ||
                !TryExpandSelfCenteredSelectionExtent(
                    source.X, relativePadding, out LogicalScalar x) ||
                !TryExpandSelfCenteredSelectionExtent(
                    source.Y, relativePadding, out LogicalScalar y) ||
                !TryExpandSelfCenteredSelectionExtent(
                    source.Z, relativePadding, out LogicalScalar z))
            {
                return false;
            }

            expanded = new LogicalVector3(x, y, z);
            return true;
        }

        private static bool TryExpandSelfCenteredSelectionExtent(
            in LogicalScalar source,
            in LogicalScalar relativePadding,
            out LogicalScalar expanded)
        {
            expanded = LogicalScalar.Zero;
            if (source.IsNegative ||
                !LogicalScalar.TryMultiply(source, relativePadding, out LogicalScalar padding))
            {
                return false;
            }

            if (padding < LogicalScalar.One)
            {
                padding = LogicalScalar.One;
            }

            return LogicalScalar.TryAdd(source, padding, out expanded);
        }

        private static bool TryIsSelfCenteredAabbOutsidePlane(
            in LogicalVector3 center,
            in LogicalVector3 extents,
            in LogicalVector3 inwardPlane,
            out bool outside)
        {
            outside = false;
            if (!TryGetAbsoluteSelfCenteredLogicalVector(
                    inwardPlane, out LogicalVector3 absolutePlane) ||
                !LogicalVector3.TryDot(inwardPlane, center, out LogicalScalar signedCenter) ||
                !LogicalVector3.TryDot(absolutePlane, extents, out LogicalScalar support) ||
                !LogicalScalar.TryAdd(signedCenter, support, out LogicalScalar maximum))
            {
                return false;
            }

            outside = maximum < LogicalScalar.Zero;
            return true;
        }

        private static bool TryGetAbsoluteSelfCenteredLogicalVector(
            in LogicalVector3 source, out LogicalVector3 absolute)
        {
            absolute = LogicalVector3.Zero;
            if (!TryGetAbsoluteSelfCenteredLogicalScalar(source.X, out LogicalScalar x) ||
                !TryGetAbsoluteSelfCenteredLogicalScalar(source.Y, out LogicalScalar y) ||
                !TryGetAbsoluteSelfCenteredLogicalScalar(source.Z, out LogicalScalar z))
            {
                return false;
            }

            absolute = new LogicalVector3(x, y, z);
            return true;
        }

        private static bool TryGetAbsoluteSelfCenteredLogicalScalar(
            in LogicalScalar source, out LogicalScalar absolute)
        {
            if (!source.IsNegative)
            {
                absolute = source;
                return true;
            }

            return LogicalScalar.TryNegate(source, out absolute);
        }

        private static bool TryRaycastSelfCenteredRadialTargets(
            Ray cameraRelativeRay,
            Camera viewCamera,
            in SceneViewLogicalRenderContext context,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            in SelfCenteredSelectionFrustum selectionFrustum,
            out GameObject hit)
        {
            hit = null;
            if (viewCamera == null ||
                !TryNormalizeCameraRelativeRay(cameraRelativeRay, out Ray ray))
            {
                return false;
            }

            float nearest = float.PositiveInfinity;
            IReadOnlyList<Renderer> targets = RefreshRadialTargetLookups();
            for (int i = 0; i < targets.Count; i++)
            {
                Renderer renderer = targets[i];
                if (!TryGetSelfCenteredRadialTarget(renderer, out ComparisonTarget target) ||
                    !RadialGlobalRenderSystem.TryResolveLogicalRenderPose(
                        renderer, viewCamera, in context, out LogicalRenderPose pose))
                {
                    continue;
                }

                if (target.OriginalMesh != null &&
                    IsDefinitelyOutsideSelfCenteredSelectionFrustum(
                        in pose, in cameraPosition, target.OriginalMesh.bounds, in selectionFrustum))
                {
                    continue;
                }

                if (TryRaycastSelfCenteredRadialMesh(
                        ray, in pose, in cameraPosition, in curve,
                        target.LocalVertices, target.Triangles, out float distance) &&
                    distance < nearest)
                {
                    nearest = distance;
                    hit = target.Owner;
                }
            }

            IReadOnlyList<Terrain> terrains = RadialGlobalRenderSystem.TerrainTargets;
            for (int i = 0; i < terrains.Count; i++)
            {
                Terrain terrain = terrains[i];
                if (!TryGetSelfCenteredRadialTerrainTarget(terrain, out ComparisonTarget target) ||
                    !LogicalRenderPose.TryResolve(terrain.transform, out LogicalRenderPose pose))
                {
                    continue;
                }

                if (target.OriginalMesh != null &&
                    IsDefinitelyOutsideSelfCenteredSelectionFrustum(
                        in pose, in cameraPosition, target.OriginalMesh.bounds, in selectionFrustum))
                {
                    continue;
                }

                if (TryRaycastSelfCenteredRadialMesh(
                        ray, in pose, in cameraPosition, in curve,
                        target.LocalVertices, target.Triangles, out float distance) &&
                    distance < nearest)
                {
                    nearest = distance;
                    hit = target.Owner;
                }
            }

            return hit != null;
        }

        /// <summary>
        /// 巨大論理座標のMeshRendererに対する、自己中心Radialレイキャストのテスト入口です。
        /// </summary>
        /// <remarks>
        /// 実際のScene View経路はカメラ固有の<see cref="RadialGlobalRenderSystem.TryResolveLogicalRenderPose"/>
        /// を使います。この入口はカメラを持たないEditModeテスト用なので、通常の
        /// <see cref="LogicalRenderPose.TryResolve(Transform, out LogicalRenderPose)"/>で姿勢を解決します。
        /// 公開ランタイムAPIではありません。
        /// </remarks>
        internal static bool TryRaycastSelfCenteredRadialTargetsForTesting(
            Ray cameraRelativeRay,
            in LogicalPosition3 logicalCameraPosition,
            in RadialSettings curve,
            IReadOnlyList<Renderer> targets,
            out GameObject hit,
            out float hitDistance)
        {
            hit = null;
            hitDistance = float.PositiveInfinity;
            if (targets == null ||
                !TryNormalizeCameraRelativeRay(cameraRelativeRay, out Ray ray))
            {
                return false;
            }

            for (int i = 0; i < targets.Count; i++)
            {
                Renderer renderer = targets[i];
                if (!TryGetSelfCenteredRadialMeshData(
                        renderer, out Vector3[] vertices, out int[] triangles) ||
                    !LogicalRenderPose.TryResolve(renderer.transform, out LogicalRenderPose pose))
                {
                    continue;
                }

                if (TryRaycastSelfCenteredRadialMesh(
                        ray, in pose, in logicalCameraPosition, in curve,
                        vertices, triangles, out float distance) &&
                    distance < hitDistance)
                {
                    hitDistance = distance;
                    hit = renderer.gameObject;
                }
            }

            return hit != null;
        }

        /// <summary>
        /// 自己中心Radialの頂点写像後三角形に、カメラ相対レイを当てます。
        /// </summary>
        private static bool TryRaycastSelfCenteredRadialMesh(
            Ray cameraRelativeRay,
            in LogicalRenderPose pose,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            Vector3[] localVertices,
            int[] triangles,
            out float distance)
        {
            distance = float.PositiveInfinity;
            if (localVertices == null || triangles == null ||
                !OmniSelectionOutline.TryFillCameraRelativeVertices(
                    in pose, in cameraPosition, in curve, radial: true, localVertices,
                    s_SelfCenteredMappedVertices, s_SelfCenteredMappedValidity))
            {
                return false;
            }

            bool found = false;
            int vertexCount = Math.Min(
                s_SelfCenteredMappedVertices.Count, s_SelfCenteredMappedValidity.Count);
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                if (!TryGetSelfCenteredMappedVertex(
                        triangles[t], vertexCount, out Vector3 a) ||
                    !TryGetSelfCenteredMappedVertex(
                        triangles[t + 1], vertexCount, out Vector3 b) ||
                    !TryGetSelfCenteredMappedVertex(
                        triangles[t + 2], vertexCount, out Vector3 c))
                {
                    continue;
                }

                if (TryIntersectTriangle(cameraRelativeRay, a, b, c, out float hitDistance) &&
                    hitDistance < distance)
                {
                    distance = hitDistance;
                    found = true;
                }
            }

            return found;
        }

        /// <summary>
        /// ワープ後のMesh全頂点をGUIへ投影し、選択矩形と画面AABBが重なるかを返します。
        /// </summary>
        private static bool IntersectsSelfCenteredRadialMarquee(
            Rect rect,
            Camera viewCamera,
            in LogicalRenderPose pose,
            in LogicalPosition3 cameraPosition,
            in RadialSettings curve,
            Vector3[] localVertices)
        {
            if (viewCamera == null || localVertices == null ||
                !OmniSelectionOutline.TryFillCameraRelativeVertices(
                    in pose, in cameraPosition, in curve, radial: true, localVertices,
                    s_SelfCenteredMappedVertices, s_SelfCenteredMappedValidity))
            {
                return false;
            }

            Rect guiRect = new Rect(
                0.0f, 0.0f, viewCamera.pixelWidth, viewCamera.pixelHeight);
            float minX = float.PositiveInfinity;
            float minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;
            float maxY = float.NegativeInfinity;
            bool any = false;
            int vertexCount = Math.Min(
                s_SelfCenteredMappedVertices.Count, s_SelfCenteredMappedValidity.Count);
            for (int i = 0; i < vertexCount; i++)
            {
                if (!s_SelfCenteredMappedValidity[i] ||
                    !OmniEditorSpatialBoundary.TryProjectCameraRelativePoint(
                        viewCamera, guiRect, s_SelfCenteredMappedVertices[i],
                        out Vector2 gui, out float _))
                {
                    continue;
                }

                minX = Mathf.Min(minX, gui.x);
                minY = Mathf.Min(minY, gui.y);
                maxX = Mathf.Max(maxX, gui.x);
                maxY = Mathf.Max(maxY, gui.y);
                any = true;
            }

            return any && maxX >= rect.xMin && minX <= rect.xMax &&
                   maxY >= rect.yMin && minY <= rect.yMax;
        }

        /// <summary>
        /// 指定インデックスの有効なカメラ相対ワープ後頂点を取り出します。
        /// </summary>
        private static bool TryGetSelfCenteredMappedVertex(
            int index, int vertexCount, out Vector3 vertex)
        {
            vertex = default;
            if (index < 0 || index >= vertexCount || !s_SelfCenteredMappedValidity[index])
            {
                return false;
            }

            float3 mapped = s_SelfCenteredMappedVertices[index];
            if (!float.IsFinite(mapped.x) || !float.IsFinite(mapped.y) || !float.IsFinite(mapped.z))
            {
                return false;
            }

            vertex = ToVector3(mapped);
            return true;
        }

        /// <summary>
        /// テスト入口が使うMeshFilterの頂点・三角形を安全に取り出します。
        /// </summary>
        private static bool TryGetSelfCenteredRadialMeshData(
            Renderer renderer, out Vector3[] vertices, out int[] triangles)
        {
            vertices = null;
            triangles = null;
            if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                !renderer.TryGetComponent(out MeshFilter meshFilter) || meshFilter.sharedMesh == null)
            {
                return false;
            }

            (vertices, triangles) = GetOrCacheMeshData(meshFilter.sharedMesh);
            return vertices != null && triangles != null;
        }

        /// <summary>
        /// カメラ相対レイの原点と方向を検証し、距離比較に使える正規化レイへそろえます。
        /// </summary>
        private static bool TryNormalizeCameraRelativeRay(Ray source, out Ray normalized)
        {
            normalized = default;
            Vector3 origin = source.origin;
            Vector3 direction = source.direction;
            if (!float.IsFinite(origin.x) || !float.IsFinite(origin.y) || !float.IsFinite(origin.z) ||
                !float.IsFinite(direction.x) || !float.IsFinite(direction.y) ||
                !float.IsFinite(direction.z) || direction.sqrMagnitude <= 1e-12f)
            {
                return false;
            }

            normalized = new Ray(origin, direction.normalized);
            return true;
        }
        /// <summary>
        /// 1 対象ぶんのレイとメッシュ三角形の交差を、ワープ前の実座標で判定します。
        /// </summary>
        private static bool TryRaycastTarget(Ray ray, in ComparisonTarget target, out float distance)
        {
            distance = float.PositiveInfinity;

            Vector3[] vertices = target.LocalVertices;
            int[] triangles = target.Triangles;
            if (vertices == null || triangles == null)
            {
                return false;
            }

            Matrix4x4 localToWorld = target.LocalToWorld;
            bool found = false;

            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                Vector3 a = localToWorld.MultiplyPoint3x4(vertices[triangles[t]]);
                Vector3 b = localToWorld.MultiplyPoint3x4(vertices[triangles[t + 1]]);
                Vector3 c = localToWorld.MultiplyPoint3x4(vertices[triangles[t + 2]]);

                if (TryIntersectTriangle(ray, a, b, c, out float hitDistance) &&
                    hitDistance < distance)
                {
                    distance = hitDistance;
                    found = true;
                }
            }

            return found;
        }

        /// <summary>
        /// Möller–Trumbore 法によるレイと三角形の交差判定です。
        /// 裏面も当てます（比較表示では片面だけ見えている状況が普通にあるため）。
        /// </summary>
        private static bool TryIntersectTriangle(
            Ray ray, Vector3 a, Vector3 b, Vector3 c, out float distance)
        {
            distance = 0f;

            Vector3 edge1 = b - a;
            Vector3 edge2 = c - a;
            Vector3 pv = Vector3.Cross(ray.direction, edge2);
            float determinant = Vector3.Dot(edge1, pv);

            // レイと三角形が平行。スケールに依存しない閾値にするため相対量で見ます。
            if (Mathf.Abs(determinant) < 1e-12f)
            {
                return false;
            }

            float inverse = 1f / determinant;
            Vector3 tv = ray.origin - a;
            float u = Vector3.Dot(tv, pv) * inverse;
            if (u < 0f || u > 1f)
            {
                return false;
            }

            Vector3 qv = Vector3.Cross(tv, edge1);
            float v = Vector3.Dot(ray.direction, qv) * inverse;
            if (v < 0f || u + v > 1f)
            {
                return false;
            }

            distance = Vector3.Dot(edge2, qv) * inverse;
            return distance > 0f;
        }

        /// <summary>
        /// この Scene View が実際に使っているワープ中心カメラとカーブを解決します。
        /// </summary>
        /// <remarks>
        /// 実効カメラを求める経路は <see cref="LogicalWarpCameraSelection.Resolve"/> だけに
        /// 限定します。ここがズレると Radial 側が GPU の実物と重ならず、比較の意味が
        /// 失われます。
        /// </remarks>
        private static bool TryResolveCurve(
            OmniViewState state, out Camera warpCamera, out RadialSettings curve)
        {
            curve = default;
            warpCamera = LogicalWarpCameraSelection.Resolve(state);
            if (warpCamera == null)
            {
                return false;
            }

            if (!warpCamera.TryGetComponent(out RadialCamera driver) || !driver.enabled)
            {
                return false;
            }

            curve = RadialSettings.FromDriver(driver);
            return true;
        }

        // ── 走査と描画 ────────────────────────────────────────────────────

        private static void DrawComparisons(
            OmniViewState state,
            Camera warpCamera,
            SceneView sceneView,
            in RadialSettings curve,
            ref int linesDrawn)
        {
            Vector3 warpCenter = warpCamera.transform.position;

            // Connection Wire のパルス色は時刻だけに依存するため、対象ごとに再計算せず
            // フレームに1回だけ求めます（旧CPU版は接続線を描くたびに同じ式を再計算していました）。
            Color connectorColor = default;
            if (state.ConnectionWireEnabled)
            {
                float pulse = (Mathf.Sin((float)EditorApplication.timeSinceStartup * 3.0f) + 1.0f) * 0.5f;
                connectorColor = Color.Lerp(ConnectorColorLow, ConnectorColorHigh, pulse);
            }

            IReadOnlyList<Renderer> radialTargets = RefreshRadialTargetLookups();

            // 画面外は描く意味が無いので落とします。実シーンでは対象の大半が画面外なので
            // これが最も効きます。判定はワープ前とワープ後の**両方**の境界で行い、
            // どちらかが視錐台に入っていれば候補にします。Standard 側はワープ前の位置に、
            // Radial 側はワープ後の位置に描かれるため、片方だけで切ると
            // **もう片方が見えているのに落ちます**（候補リストは両側で共有しているため、
            // ここで落ちると2つ同時に消えます）。
            GeometryUtility.CalculateFrustumPlanes(sceneView.camera, s_FrustumPlanes);
            Vector3 viewPosition = sceneView.camera.transform.position;

            s_Candidates.Clear();

            for (int i = 0; i < radialTargets.Count; i++)
            {
                Renderer renderer = radialTargets[i];
                if (renderer == null)
                {
                    continue;
                }

                float sqrDistance=0.0f;
                if(TryGetSafePhysicalBounds(renderer,out Bounds bounds)&&
                    !IsVisibleEitherWay(
                        bounds,warpCenter,curve,viewPosition,out sqrDistance))
                {
                    continue;
                }

                s_Candidates.Add((sqrDistance, renderer, null));
            }

            IReadOnlyList<Terrain> radialTerrains = RadialGlobalRenderSystem.TerrainTargets;
            for (int i = 0; i < radialTerrains.Count; i++)
            {
                Terrain terrain = radialTerrains[i];
                if (terrain == null)
                {
                    continue;
                }

                // Terrain は Renderer 派生ではないため bounds を自前で組みます。
                TerrainData data = terrain.terrainData;
                if (data == null)
                {
                    continue;
                }

                Vector3 size = data.size;
                var bounds = new Bounds(terrain.transform.position + (size * 0.5f), size);
                if (!IsVisibleEitherWay(
                        bounds, warpCenter, curve, viewPosition, out float sqrDistance))
                {
                    continue;
                }

                s_Candidates.Add((sqrDistance, null, terrain));
            }

            // 近い順に描きます。予算で打ち切られるのが常に「遠くて小さく見える物」に
            // なるようにするためです。
            s_Candidates.Sort(static (a, b) => a.SqrDistance.CompareTo(b.SqrDistance));

            int drawnVertices = 0;
            s_SkippedCount = 0;

            for (int i = 0; i < s_Candidates.Count; i++)
            {
                (_, Renderer renderer, Terrain terrain) = s_Candidates[i];

                bool resolved = renderer != null
                    ? TryGetTarget(renderer, out ComparisonTarget target)
                    : TryGetTerrainTarget(terrain, out target);
                if (!resolved)
                {
                    continue;
                }

                if (!TryDrawTarget(
                        target, warpCenter, curve, state, connectorColor,
                        ref linesDrawn, ref drawnVertices))
                {
                    s_SkippedCount += s_Candidates.Count - i;
                    break;
                }
            }

            s_CandidateCount = s_Candidates.Count;
            s_StatsValid = true;
            s_Candidates.Clear();
        }

        /// <summary>
        /// ワープ前・ワープ後のどちらかが視錐台に入っていれば true を返し、
        /// 近い方の視点までの二乗距離を <paramref name="sqrDistance"/> に返します。
        /// </summary>
        /// <remarks>
        /// 距離を「近い方」にするのは、予算で打ち切られる対象が常に
        /// <b>画面上で遠く小さく見える物</b>になるようにするためです。
        /// </remarks>
        private static bool IsVisibleEitherWay(
            in Bounds source,
            Vector3 warpCenter,
            in RadialSettings curve,
            Vector3 viewPosition,
            out float sqrDistance)
        {
            bool unwarpedVisible = GeometryUtility.TestPlanesAABB(s_FrustumPlanes, source);
            float unwarpedSqr = (source.center - viewPosition).sqrMagnitude;

            if (!TryGetWarpedBounds(source, warpCenter, curve, out Bounds warped))
            {
                // ワープ後が求まらないときはワープ前の判定だけで通します
                // （安全側＝描く方へ倒す。落とすと理由の分からない消失になります）。
                sqrDistance = unwarpedSqr;
                return unwarpedVisible;
            }

            bool warpedVisible = GeometryUtility.TestPlanesAABB(s_FrustumPlanes, warped);
            if (!unwarpedVisible && !warpedVisible)
            {
                sqrDistance = 0.0f;
                return false;
            }

            float warpedSqr = (warped.center - viewPosition).sqrMagnitude;
            sqrDistance = Mathf.Min(unwarpedSqr, warpedSqr);
            return true;
        }

        /// <summary>
        /// UnityのRenderer.boundsを生成せず、論理姿勢とMeshアセットBoundsだけから安全な
        /// 物理Boundsを組み立てます。安全域外は呼び出し側で論理経路へ回します。
        /// </summary>
        private static bool TryGetSafePhysicalBounds(Renderer renderer,out Bounds bounds)
        {
            bounds=default;
            if(!LogicalRenderProxyRegistry.TryGetLocalBounds(renderer,out Bounds localBounds)||
                !LogicalRenderPose.TryResolve(renderer.transform,out LogicalRenderPose pose))
            {
                return false;
            }

            LogicalPhysicalSafetyResult safety=LogicalPhysicalSafety.Evaluate(in pose,in localBounds);
            if(!safety.IsSafe)
            {
                return false;
            }

            float3 center=(safety.Minimum+safety.Maximum)*0.5f;
            float3 extents=(safety.Maximum-safety.Minimum)*0.5f;
            if(!math.all(math.isfinite(center))||!math.all(math.isfinite(extents)))
            {
                return false;
            }

            bounds=new Bounds(
                ToVector3(center),ToVector3(extents*2.0f));
            return true;
        }

        /// <summary>
        /// ワープ前の境界を、ワープ後の位置・大きさへ写した近似境界へ変換します。
        /// </summary>
        /// <remarks>
        /// Radial ワープは中心からの方向を保存して距離だけ再写像するため、中心点を写して
        /// スケール倍率で大きさを縮めれば十分な近似になります。外接球の直径を辺長にした
        /// 立方体で近似し、対象を必ず包む側（＝落とし過ぎない側）へ倒します。
        /// </remarks>
        private static bool TryGetWarpedBounds(
            in Bounds source,
            Vector3 warpCenter,
            in RadialSettings curve,
            out Bounds warped)
        {
            var relative = new float3(
                source.center.x - warpCenter.x,
                source.center.y - warpCenter.y,
                source.center.z - warpCenter.z);

            if (!LogicalVector3.TryFromFloat3(relative, out LogicalVector3 logicalRelative) ||
                !curve.TryProject(logicalRelative, out float3 mapped, out float log2Scale))
            {
                warped = default;
                return false;
            }

            Vector3 center = warpCenter + ToVector3(mapped);

            float sourceDiameter = source.extents.magnitude * 2.0f;
            if (!(sourceDiameter > 0.0f))
            {
                warped = default;
                return false;
            }

            float diameter = Mathf.Pow(
                2.0f, Mathf.Log(sourceDiameter, 2.0f) + log2Scale);
            if (!float.IsFinite(diameter) || diameter <= 0.0f)
            {
                warped = default;
                return false;
            }

            warped = new Bounds(center, new Vector3(diameter, diameter, diameter));
            return true;
        }

        /// <summary>
        /// 予算内なら1件描き、予算を使い切ったら false を返します（呼び出し側は打ち切る）。
        /// </summary>
        private static bool TryDrawTarget(
            in ComparisonTarget target,
            Vector3 warpCenter,
            in RadialSettings curve,
            OmniViewState state,
            Color connectorColor,
            ref int linesDrawn,
            ref int drawnVertices)
        {
            // MaxVerticesPerObject / MaxVerticesPerFrame は**CPU頂点処理の予算**です。
            // Standard=Shading のプロキシは Mesh とマテリアルの参照を差すだけでCPU頂点処理が
            // 無いので、予算判定より前に通します。予算で切ると、視点を動かすたびに切り口が
            // ずれてプロキシのGameObjectが毎フレーム破棄・再生成され、かえって重くなります。
            if (state.StandardDisplayMode == OmniMeshDisplayMode.Shading)
            {
                EnsureStandardProxy(target);
            }

            if (drawnVertices >= MaxVerticesPerFrame)
            {
                return false;
            }

            Vector3[] localVertices = target.LocalVertices;
            if (localVertices.Length > MaxVerticesPerObject)
            {
                WarnOnceAboutVertexLimit(target.Owner, localVertices.Length);
                return true;
            }

            bool isSelected = s_SelectedObjects.Contains(target.Owner);

            // CPU側の頂点ワープ（FillVertexPairs、Logical入力のcurve.TryMap）が必要なのは、選択中
            // オブジェクトのShading輪郭表示だけです。Wireframe表示（DrawWireframeGpu）と
            // Connection Wire（DrawConnectionWiresGpu）は元メッシュ・GPU頂点シェーダー側で
            // ワープするため、CPU側の頂点処理は不要です。
            bool needsVertexData = isSelected &&
                (state.StandardDisplayMode == OmniMeshDisplayMode.Shading ||
                 state.RadialDisplayMode == OmniMeshDisplayMode.Shading);

            if (needsVertexData)
            {
                s_ValidBuffer.Clear();
                s_StandardWorldBuffer.Clear();
                s_RadialWorldBuffer.Clear();
                FillVertexPairs(target, warpCenter, curve);
            }

            DrawComparisonBuffers(
                target, state, isSelected, needsVertexData, warpCenter, curve, connectorColor,
                ref linesDrawn);

            drawnVertices += localVertices.Length;
            return true;
        }

        /// <summary>
        /// 比較表示の対象として使える形かを判定して取り出します。
        /// </summary>
        private static bool TryGetTarget(Renderer candidate, out ComparisonTarget target)
        {
            target = default;

            if (candidate == null || !s_RadialTargetLookup.Contains(candidate))
            {
                return false;
            }

            // SkinnedMeshRenderer は MeshFilter を持たず、頂点も毎フレームGPUで変形するため
            // sharedMesh をそのまま使っても実物と一致しません。対象外にします。
            // ここの条件は SyncSceneViewHiding と必ず揃えること。食い違うと
            // 「実物が消えたまま何も代わりに描かれない」バグになります。
            if (!candidate.TryGetComponent(out MeshFilter meshFilter) ||
                meshFilter.sharedMesh == null)
            {
                return false;
            }

            (Vector3[] vertices, int[] triangles) = GetOrCacheMeshData(meshFilter.sharedMesh);
            target = new ComparisonTarget(
                candidate.gameObject, candidate.sharedMaterials, vertices, triangles,
                candidate.localToWorldMatrix, meshFilter.sharedMesh);
            return target.IsValid;
        }

        /// <summary>
        /// <see cref="Terrain"/> を比較表示の対象として取り出します。
        /// </summary>
        /// <remarks>
        /// Terrain は Mesh を持たないため、ハイトマップを間引いた三角形グリッドを作って
        /// メッシュとまったく同じ形で供給します。「Mesh が無いから境界ボックスで代用」は
        /// しません（表面を見ているつもりで箱を見る、という誤解を生むため）。
        /// </remarks>
        private static bool TryGetTerrainTarget(Terrain candidate, out ComparisonTarget target)
        {
            target = default;

            if (candidate == null || !s_RadialTerrainLookup.Contains(candidate))
            {
                return false;
            }

            if (!s_TerrainLatticeCache.TryGetValue(candidate, out var cached) ||
                cached.Vertices == null || cached.Mesh == null)
            {
                if (!TryBuildTerrainLattice(
                        candidate, TerrainSegments,
                        out Vector3[] vertices, out int[] triangles, out Mesh mesh))
                {
                    return false;
                }

                cached = (vertices, triangles, mesh);
                s_TerrainLatticeCache[candidate] = cached;
            }

            // Terrain のマテリアルは materialTemplate 1枚です（収集判定もこれを見ています）。
            // Standard=Shading のプロキシはこれをそのまま使いますが、TerrainLit は
            // Terrain 本体が SetSplatMaterialPropertyBlock で供給するハイトマップ／スプラット
            // 情報に依存するため、MeshRenderer へ載せ替えた格子では実物どおりには出ません。
            target = new ComparisonTarget(
                candidate.gameObject,
                new[] { candidate.materialTemplate },
                cached.Vertices,
                cached.Triangles,
                candidate.transform.localToWorldMatrix,
                cached.Mesh);
            return target.IsValid;
        }

        /// <summary>
        /// <see cref="Terrain"/> のハイトマップから粗い三角形グリッドを作り、
        /// 実際に描画へ使う <see cref="Mesh"/> も一度だけ組み立てます。
        /// </summary>
        /// <remarks>
        /// 実解像度（513×513 で約26万頂点）をそのままメッシュ化すると毎 SceneGUI の
        /// CPU ワープに耐えません。<c>GetInterpolatedHeight</c> は正規化座標[0,1]を取り
        /// ワールド単位の高さを返すため、ハイトマップ解像度に依存せず間引き率を選べます。
        /// 線ではなく三角形で作るのは意図的です。線にすると Wireframe 表示しか使えず、
        /// Shading プロキシと接続線が Terrain だけ動かないという歪んだ状態になります。
        /// <c>Mesh</c> の構築（頂点転送・<c>RecalculateNormals</c>）はここ（キャッシュミス時）
        /// でしか行わないため、毎フレームのコストにはなりません。
        /// </remarks>
        private static bool TryBuildTerrainLattice(
            Terrain terrain, int segments, out Vector3[] localVertices, out int[] triangles, out Mesh mesh)
        {
            localVertices = null;
            triangles = null;
            mesh = null;

            TerrainData data = terrain == null ? null : terrain.terrainData;
            if (data == null)
            {
                return false;
            }

            Vector3 size = data.size;
            if (!IsPositiveFinite(size.x) || !IsPositiveFinite(size.z) ||
                float.IsNaN(size.y) || float.IsInfinity(size.y))
            {
                return false;
            }

            int n = Mathf.Max(2, segments);
            int side = n + 1;
            var vertices = new Vector3[side * side];

            for (int z = 0; z < side; z++)
            {
                float tz = z / (float)n;
                for (int x = 0; x < side; x++)
                {
                    float tx = x / (float)n;
                    float height = data.GetInterpolatedHeight(tx, tz);
                    vertices[(z * side) + x] = new Vector3(tx * size.x, height, tz * size.z);
                }
            }

            var indices = new int[n * n * 6];
            int write = 0;
            for (int z = 0; z < n; z++)
            {
                for (int x = 0; x < n; x++)
                {
                    int bottomLeft = (z * side) + x;
                    int bottomRight = bottomLeft + 1;
                    int topLeft = bottomLeft + side;
                    int topRight = topLeft + 1;

                    indices[write++] = bottomLeft;
                    indices[write++] = topLeft;
                    indices[write++] = topRight;

                    indices[write++] = bottomLeft;
                    indices[write++] = topRight;
                    indices[write++] = bottomRight;
                }
            }

            localVertices = vertices;
            triangles = indices;

            mesh = new Mesh
            {
                name = $"Omni Terrain Lattice ({terrain.name})",
                hideFlags = HideFlags.HideAndDontSave,
                indexFormat = vertices.Length > 65535
                    ? UnityEngine.Rendering.IndexFormat.UInt32
                    : UnityEngine.Rendering.IndexFormat.UInt16,
            };
            mesh.vertices = vertices;
            mesh.triangles = indices;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            return true;
        }

        private static bool IsPositiveFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value) && value > 0.0f;
        }

        private static void WarnOnceAboutVertexLimit(GameObject owner, int vertexCount)
        {
            if (!s_VertexLimitWarned.Add(owner))
            {
                return;
            }

            Debug.LogWarning(
                OmniL10n.Tr(
                    "[Omni] '{0}' has {1} vertices, exceeding the limit of {2}, so it was excluded from " +
                    "the Standard/Radial comparison display (CPU-warping it every frame would freeze the " +
                    "Editor).",
                    owner.name, vertexCount, MaxVerticesPerObject),
                owner);
        }

        /// <summary>
        /// 頂点ペアを共有バッファへ詰めます。
        /// </summary>
        /// <remarks>
        /// <b>Unity Transform の位置がそのまま「ワープ前」の真の座標</b>です。
        /// 選択中の補助輪郭とConnection Wireの対応点だけは、GPUワープと一致する検証用に
        /// 同じカーブ（<see cref="RadialSettings.TryMap"/>）をCPUで頂点ごとに適用します。
        /// Wireframe本体はGPU即時描画、Shading本体はURPの通常描画が担当するため、
        /// どちらもこの経路を通りません。
        /// </remarks>
        private static void FillVertexPairs(
            in ComparisonTarget target, Vector3 warpCenter, in RadialSettings curve)
        {
            Vector3[] localVertices = target.LocalVertices;
            Matrix4x4 localToWorld = target.LocalToWorld;

            for (int i = 0; i < localVertices.Length; i++)
            {
                Vector3 world = localToWorld.MultiplyPoint3x4(localVertices[i]);
                Vector3 relative = world - warpCenter;

                float3 mapped=float3.zero;
                bool valid = LogicalVector3.TryFromFloat3(
                        ToFloat3(relative), out LogicalVector3 logicalRelative) &&
                    curve.TryMap(logicalRelative, out mapped);

                s_ValidBuffer.Add(valid);
                s_StandardWorldBuffer.Add(valid ? world : Vector3.zero);
                s_RadialWorldBuffer.Add(valid
                    ? warpCenter + ToVector3(mapped)
                    : Vector3.zero);
            }
        }

        private static void DrawComparisonBuffers(
            in ComparisonTarget target,
            OmniViewState state,
            bool isSelected,
            bool hasVertexData,
            Vector3 warpCenter,
            in RadialSettings curve,
            Color connectorColor,
            ref int linesDrawn)
        {
            DrawSide(
                target, MeshSide.Standard, state.StandardDisplayMode,
                StandardColor, isSelected, hasVertexData, warpCenter, curve);
            DrawSide(
                target, MeshSide.Radial, state.RadialDisplayMode,
                RadialColor, isSelected, hasVertexData, warpCenter, curve);

            // MaxLinesは接続線だけのソフトな上限です。超えたオブジェクトは接続線の描画だけを
            // 諦め、Wireframe/Shadingは通常どおり描き続けます。
            if (state.ConnectionWireEnabled && linesDrawn < MaxLines)
            {
                DrawConnectionWiresGpu(target, warpCenter, curve, connectorColor);
                linesDrawn += target.OriginalMesh != null ? target.OriginalMesh.vertexCount : 0;
            }
        }

        private static void DrawSide(
            in ComparisonTarget target,
            MeshSide side,
            OmniMeshDisplayMode mode,
            Color wireColor,
            bool isSelected,
            bool hasVertexData,
            Vector3 warpCenter,
            in RadialSettings curve)
        {
            if (mode == OmniMeshDisplayMode.None)
            {
                return;
            }

            Color highlightColor = side == MeshSide.Standard ? StandardHighlight : RadialHighlight;

            switch (mode)
            {
                case OmniMeshDisplayMode.Wireframe:
                    // 元のメッシュ・元のTransformをそのまま Graphics.DrawMeshNow へ渡し、
                    // GL.wireframe で線描画します。Radial側はGPU頂点シェーダーが同じワープを
                    // 行うため、CPU側の頂点処理は一切発生しません（DrawWireframeGpu参照）。
                    Color wireDrawColor = wireColor;
                    if (isSelected)
                    {
                        float pulse =
                            (Mathf.Sin((float)EditorApplication.timeSinceStartup * 6f) + 1f) * 0.5f;
                        wireDrawColor = Color.Lerp(wireColor, highlightColor, 0.5f + (0.5f * pulse));
                        s_SelectedHighlightDrawn = true;
                    }

                    DrawWireframeGpu(target, side, wireDrawColor, warpCenter, curve);
                    break;

                case OmniMeshDisplayMode.Shading:
                    // Shading本体はここでは1ピクセルも描きません。どちらの側もURPの通常描画に
                    // 任せます。Radial側は実物のGPU Litパスそのもの、Standard側は
                    // TryDrawTargetがCPU頂点予算より前に用意したプロキシ（EnsureStandardProxy）
                    // です。ここでGraphics.DrawMeshNowを足すとURPのライト定数が束縛されないまま
                    // Litパスを走らせることになり、必ず真っ黒になります。
                    //
                    // 選択中オブジェクトの輪郭線だけはCPU計算済みの頂点（RadialはLogicalワープ
                    // 込み）を使います。Shading本体はGPUで描くため、頂点バッファは
                    // この補助輪郭線にだけ必要です。
                    //
                    // 描くのは全三角形の辺ではなく**シルエット（外形）だけ**です。以前は
                    // 三角形1個あたり3辺すべてを引いていたため、意図
                    // （コメントは「輪郭線」）に反して密なワイヤーフレームになっていました。
                    if (isSelected && hasVertexData)
                    {
                        List<Vector3> worldVertices =
                            side == MeshSide.Standard ? s_StandardWorldBuffer : s_RadialWorldBuffer;
                        DrawSilhouette(target, worldVertices, s_ValidBuffer, ResolveOutlineColor(side));
                        s_SelectedHighlightDrawn = true;
                    }

                    break;
            }
        }

        // ── 選択中のシルエット輪郭 ────────────────────────────────────────

        /// <summary>
        /// 選択中の輪郭色を返します。基準の「濃い」色と明るい色をパルスで往復させます。
        /// </summary>
        /// <remarks>
        /// パルスの作法は接続線（<see cref="DrawComparisons"/> 内の
        /// <see cref="ConnectorColorLow"/>／<see cref="ConnectorColorHigh"/> の Lerp）と同じで、
        /// 角速度も揃えています。輪郭は本数が少なく埋もれると選択が分からなくなるため、
        /// 接続線と違ってアルファは下げません（色定数側で 1.0 固定）。
        /// </remarks>
        private static Color ResolveOutlineColor(MeshSide side)
        {
            float pulse = (Mathf.Sin((float)EditorApplication.timeSinceStartup * 3.0f) + 1.0f) * 0.5f;
            if (side == MeshSide.Standard)
            {
                return Color.Lerp(StandardOutlineLow, StandardOutlineHigh, pulse);
            }

            return Color.Lerp(RadialOutlineLow, RadialOutlineHigh, pulse);
        }

        /// <summary>
        /// シルエット（外形）の辺だけを描きます。
        /// </summary>
        /// <remarks>
        /// 表裏の判定は、渡された<b>その側のワールド座標</b>で行います。Radial 側にはLogical
        /// ワープ済みの座標が入っているため、画面に出ている形の輪郭がそのまま得られます
        /// （ワープ前の形で判定すると、圧縮された見た目と輪郭が食い違います）。
        /// </remarks>
        private static void DrawSilhouette(
            in ComparisonTarget target, List<Vector3> points, List<bool> valid, Color color)
        {
            if (target.OriginalMesh == null || target.Triangles == null)
            {
                return;
            }

            SilhouetteEdge[] edges = GetOrCacheSilhouetteEdges(target.OriginalMesh, target.Triangles);
            int count = FillSilhouetteSegments(edges, target.Triangles, points, valid);
            if (count == 0)
            {
                return;
            }

            using (new Handles.DrawingScope(color))
            {
                Handles.DrawLines(s_LineSegmentBuffer);
            }
        }

        /// <summary>
        /// シルエット辺を線分ペアの配列へ詰め、詰めた要素数を返します。
        /// </summary>
        /// <remarks>
        /// 余りは同じ点の繰り返し（長さゼロ＝
        /// 不可視）にします。<see cref="Handles.DrawLines(Vector3[])"/> は配列全体を描くため、
        /// 前回の残骸をそのままにすると無関係な線が現れます。
        /// </remarks>
        private static int FillSilhouetteSegments(
            SilhouetteEdge[] edges, int[] triangles, List<Vector3> points, List<bool> valid)
        {
            int required = edges.Length * 2;
            if (s_LineSegmentBuffer.Length < required)
            {
                s_LineSegmentBuffer = new Vector3[Mathf.NextPowerOfTwo(Mathf.Max(required, 64))];
            }

            // 表裏の判定は「今このシーンビューを描いているカメラ」から見て行います。
            Vector3 viewPosition;
            if (Camera.current != null)
            {
                viewPosition = Camera.current.transform.position;
            }
            else if (SceneView.lastActiveSceneView != null)
            {
                viewPosition = SceneView.lastActiveSceneView.camera.transform.position;
            }
            else
            {
                viewPosition = Vector3.zero;
            }

            // 表裏は三角形ごとに1回だけ求めます。1つの三角形は平均3本の辺に共有されるため、
            // 辺のループの中で都度計算すると同じ外積・内積を3回引くことになります。
            int triangleCount = triangles.Length / 3;
            EnsureFacingBuffer(triangleCount);
            for (int t = 0; t < triangleCount; t++)
            {
                s_TriangleFacingValid[t] = TryIsTriangleFacingViewer(
                    t, triangles, points, valid, viewPosition, out bool facing);
                s_TriangleFacing[t] = facing;
            }

            int write = 0;
            for (int i = 0; i < edges.Length; i++)
            {
                SilhouetteEdge edge = edges[i];
                if (!valid[edge.VertexA] || !valid[edge.VertexB])
                {
                    continue;
                }

                bool isSilhouette;
                if (edge.TriangleB < 0)
                {
                    // 境界辺（隣接三角形が1つだけ）。開いたメッシュの縁は常に外形です。
                    isSilhouette = true;
                }
                else
                {
                    if (!s_TriangleFacingValid[edge.TriangleA] ||
                        !s_TriangleFacingValid[edge.TriangleB])
                    {
                        continue;
                    }

                    isSilhouette =
                        s_TriangleFacing[edge.TriangleA] != s_TriangleFacing[edge.TriangleB];
                }

                if (!isSilhouette)
                {
                    continue;
                }

                s_LineSegmentBuffer[write++] = points[edge.VertexA];
                s_LineSegmentBuffer[write++] = points[edge.VertexB];
            }

            if (write == 0)
            {
                return 0;
            }

            Vector3 filler = s_LineSegmentBuffer[write - 1];
            for (int i = write; i < s_LineSegmentBuffer.Length; i++)
            {
                s_LineSegmentBuffer[i] = filler;
            }

            return write;
        }

        /// <summary>
        /// 三角形ごとの表裏バッファを必要な長さまで広げます（縮めません）。
        /// </summary>
        /// <remarks>
        /// 対象を切り替えるたびに確保し直すと、比較表示は毎フレーム全対象を走査するため
        /// そのままGCの圧力になります。<see cref="s_LineSegmentBuffer"/> と同じ作法で、
        /// 一番大きかったメッシュに合わせて伸ばしたまま使い回します。
        /// </remarks>
        private static void EnsureFacingBuffer(int triangleCount)
        {
            if (s_TriangleFacing.Length >= triangleCount)
            {
                return;
            }

            int size = Mathf.NextPowerOfTwo(Mathf.Max(triangleCount, 64));
            s_TriangleFacing = new bool[size];
            s_TriangleFacingValid = new bool[size];
        }

        /// <summary>
        /// 三角形がカメラ側を向いているかを返します。頂点が無効なら false を返します
        /// （＝判定不能。呼び出し側はその辺を捨てます）。
        /// </summary>
        private static bool TryIsTriangleFacingViewer(
            int triangle, int[] triangles, List<Vector3> points, List<bool> valid,
            Vector3 viewPosition, out bool facing)
        {
            facing = false;

            int t = triangle * 3;
            if (t + 2 >= triangles.Length)
            {
                return false;
            }

            int ia = triangles[t];
            int ib = triangles[t + 1];
            int ic = triangles[t + 2];
            if (!valid[ia] || !valid[ib] || !valid[ic])
            {
                return false;
            }

            Vector3 a = points[ia];
            Vector3 normal = Vector3.Cross(points[ib] - a, points[ic] - a);
            facing = Vector3.Dot(normal, viewPosition - a) > 0f;
            return true;
        }

        // ── Wireframe 描画 ────────────────────────────────────────────────

        /// <summary>
        /// Wireframe 表示を、<b>元のメッシュ・元の Transform をそのまま</b>
        /// <see cref="Graphics.DrawMeshNow(Mesh, Matrix4x4)"/> ＋ <c>GL.wireframe</c> で描きます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 以前は CPU で頂点ごとにワープを計算し、その結果でプロキシメッシュを
        /// 構築してから描いていました。これは対象数が多いシーンで、通常の GPU ワープ描画
        /// （オブジェクトごとに軽量な MaterialPropertyBlock 書き込みだけで済む）と比べて
        /// 桁違いに重く、フレームレート低下の直接の原因でした。
        /// </para>
        /// <para>
        /// Radial 側は <see cref="GetRadialWireMaterial"/> が返す専用シェーダーの頂点シェーダーで
        /// 同じワープ（<c>RadialWarp.hlsl</c>）を GPU 側に肩代わりさせます。CPU 側はワープ
        /// パラメータ6個を <c>Material.SetVector</c>/<c>SetFloat</c> するだけで、頂点ループは
        /// 一切発生しません。Standard 側はそもそもワープ不要なので、既存の単色マテリアルを
        /// そのまま使います。
        /// </para>
        /// </remarks>
        private static void DrawWireframeGpu(
            in ComparisonTarget target,
            MeshSide side,
            Color color,
            Vector3 warpCenter,
            in RadialSettings curve)
        {
            Mesh mesh = target.OriginalMesh;
            if (mesh == null || mesh.vertexCount == 0)
            {
                return;
            }

            Material material = side == MeshSide.Radial ? GetRadialWireMaterial() : GetWireMaterial();
            if (material == null)
            {
                return;
            }

            material.SetColor(ColorId, color);
            if (side == MeshSide.Radial)
            {
                material.SetVector(WarpCamPosId, warpCenter);
                material.SetFloat(WarpSId, curve.RadialScale);
                material.SetFloat(WarpModeId, (float)(int)curve.Mode);
                material.SetFloat(WarpLinearRId, curve.LinearRadius);
                material.SetFloat(WarpLog2ViewScaleId, curve.Log2ViewScale);
            }

            bool previousWireframe = GL.wireframe;
            GL.wireframe = true;
            try
            {
                material.SetPass(0);
                Graphics.DrawMeshNow(mesh, target.LocalToWorld);
            }
            finally
            {
                GL.wireframe = previousWireframe;
            }
        }

        /// <summary>
        /// Wireframe 表示専用の、使い回し可能な単色・非リットマテリアルを返します（Standard側）。
        /// </summary>
        /// <remarks>
        /// <c>GL.wireframe</c> はラスタライザの塗りつぶしモードを切り替えるだけなので、
        /// シェーダー自体に特別な対応は不要です。裏面もすべて見えたほうが比較用途として
        /// 有用なため <c>Cull Off</c> にします。
        /// </remarks>
        private static Material GetWireMaterial()
        {
            if (s_WireMaterial != null)
            {
                return s_WireMaterial;
            }

            Shader shader = Shader.Find("Hidden/Internal-Colored");
            if (shader == null)
            {
                return null;
            }

            s_WireMaterial = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            s_WireMaterial.SetInt("_Cull", (int)CullMode.Off);
            s_WireMaterial.SetInt("_ZWrite", 1);
            return s_WireMaterial;
        }

        /// <summary>
        /// Radial側Wireframe用の、GPU側でワープするマテリアルを返します。
        /// </summary>
        /// <remarks>
        /// シェーダー本体は <c>Assets/Omni/Editor/Sharders/RadialWireDebug.shader</c>。
        /// <c>RadialGlobalRenderSystem</c> が配布する <c>_RadialGlobal_*</c> グローバルとは
        /// 独立したuniform名（<c>_Warp*</c>）を使うため、既存のRadial描画パイプラインと
        /// 混線しません。
        /// </remarks>
        private static Material GetRadialWireMaterial()
        {
            if (s_RadialWireMaterial != null)
            {
                return s_RadialWireMaterial;
            }

            Shader shader = Shader.Find("Hidden/Omni/RadialWireDebug");
            if (shader == null)
            {
                Debug.LogWarning(OmniL10n.Tr(
                    "[Omni] Shader Hidden/Omni/RadialWireDebug was not found. The Radial-side " +
                    "Wireframe display will be skipped."));
                return null;
            }

            s_RadialWireMaterial = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            return s_RadialWireMaterial;
        }

        // ── 接続線 ────────────────────────────────────────────────────────

        /// <summary>
        /// Connection Wire 用の、GPU側でワープするマテリアルを返します。
        /// </summary>
        /// <remarks>
        /// シェーダー本体は <c>Assets/Omni/Editor/Sharders/RadialConnectionWireDebug.shader</c>。
        /// <see cref="GetRadialWireMaterial"/> と同じパターンで、独立したuniform名（<c>_Warp*</c>）を
        /// 使うため既存のRadial描画パイプラインと混線しません。
        /// </remarks>
        private static Material GetConnectionWireMaterial()
        {
            if (s_ConnectionWireMaterial != null)
            {
                return s_ConnectionWireMaterial;
            }

            Shader shader = Shader.Find("Hidden/Omni/RadialConnectionWireDebug");
            if (shader == null)
            {
                Debug.LogWarning(OmniL10n.Tr(
                    "[Omni] Shader Hidden/Omni/RadialConnectionWireDebug was not found. Connection " +
                    "Wire will be skipped."));
                return null;
            }

            s_ConnectionWireMaterial = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            return s_ConnectionWireMaterial;
        }

        /// <summary>
        /// メッシュ単位でキャッシュされたオブジェクト空間頂点座標のGraphicsBufferを返します。
        /// </summary>
        /// <remarks>
        /// <see cref="GetOrCacheMeshData"/> が保持するCPU側の頂点配列をそのままアップロードします。
        /// キャッシュヒット時はGPU転送を再度行いません。破棄は <see cref="DestroyProxiesAndCaches"/>
        /// に一元化しています（GraphicsBufferはネイティブリソースのため明示的なReleaseが必須です）。
        /// </remarks>
        private static GraphicsBuffer GetOrCreateConnectionPositionBuffer(Mesh mesh)
        {
            if (s_ConnectionPositionBuffers.TryGetValue(mesh, out GraphicsBuffer buffer) &&
                buffer != null && buffer.IsValid())
            {
                return buffer;
            }

            Vector3[] vertices = GetOrCacheMeshData(mesh).Vertices;
            if (vertices == null || vertices.Length == 0)
            {
                return null;
            }

            // stride 12 = sizeof(float3)。Vector3は3個のfloatが連続するだけの構造体なので、
            // HLSL側のfloat3と1対1でバイト対応します。
            buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, vertices.Length, 12)
            {
                name = $"Omni Connection Wire Positions ({mesh.name})"
            };
            buffer.SetData(vertices);
            s_ConnectionPositionBuffers[mesh] = buffer;
            return buffer;
        }

        /// <summary>
        /// 1オブジェクト分のConnection WireをGPUで描きます。StandardとRadialの端点は両方とも
        /// GPU頂点シェーダーが計算するため、CPU側の頂点ループは一切発生しません。
        /// </summary>
        private static void DrawConnectionWiresGpu(
            in ComparisonTarget target,
            Vector3 warpCenter,
            in RadialSettings curve,
            Color connectorColor)
        {
            Mesh mesh = target.OriginalMesh;
            if (mesh == null || mesh.vertexCount == 0)
            {
                return;
            }

            GraphicsBuffer positions = GetOrCreateConnectionPositionBuffer(mesh);
            if (positions == null)
            {
                return;
            }

            Material material = GetConnectionWireMaterial();
            if (material == null)
            {
                return;
            }

            material.SetBuffer(PositionsId, positions);
            material.SetMatrix(ObjectToWorldId, target.LocalToWorld);
            material.SetColor(ColorId, connectorColor);
            material.SetVector(WarpCamPosId, warpCenter);
            material.SetFloat(WarpSId, curve.RadialScale);
            material.SetFloat(WarpModeId, (float)(int)curve.Mode);
            material.SetFloat(WarpLinearRId, curve.LinearRadius);
            material.SetFloat(WarpLog2ViewScaleId, curve.Log2ViewScale);

            material.SetPass(0);
            // 頂点バッファは複製しない。頂点数を2倍にするだけで、シェーダー側が偶奇で
            // standard/radialを切り替える（GPU側の負担はほぼゼロ）。
            Graphics.DrawProceduralNow(MeshTopology.Lines, mesh.vertexCount * 2);
        }

        // ── Shading プロキシ ──────────────────────────────────────────────

        /// <summary>
        /// Standard=Shading 用のプロキシ GameObject を、ワープ前の位置へ用意します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>即時描画（<c>SetPass</c>＋<c>Graphics.DrawMeshNow</c>）では色が付きません。</b>
        /// あの経路には URP のライト定数が一切束縛されないためです。
        /// <c>_MainLightPosition</c>/<c>_MainLightColor</c> は誰も設定していませんし、
        /// 環境光SH（<c>unity_SHAr</c>〜）は <c>UnityPerDraw</c> CBUFFER なので
        /// <c>Shader.SetGlobal*</c> では届かず、Forward+ のクラスタバッファも未バインド、
        /// ライト関連キーワードも全てOFFです。だからシーンのライトを増やしても真っ黒のままで、
        /// これは光源側ではなく描画経路側の問題です。
        /// </para>
        /// <para>
        /// そこで実物と同じく URP の通常描画に載せます。マテリアルは<b>元のものをそのまま</b>
        /// 使います。<c>_RadialGlobal_*</c> は <c>RadialInject.hlsl</c> の専用CBUFFERにあり
        /// MaterialPropertyBlock で Renderer ごとに上書きできるので、恒等ワープ（Mode=-1）を
        /// 書けば「ワープしない実物」になります。URP/Lit へ色とテクスチャだけ移し替えた
        /// 代替材と違い、ShaderGraph でも手書きでも元の見た目がそのまま出ます。
        /// </para>
        /// <para>
        /// 恒等MPBと <see cref="RadialGlobalRenderSystem.SetWarpExcluded"/> は必ず対で使います。
        /// 除外しないと <c>RefreshTargets</c> の全走査でプロキシが対象に入り、
        /// <c>beginCameraRendering</c> がワープ値を上書きしてプロキシが実物へ重なります。
        /// </para>
        /// <para>
        /// Radial 側のプロキシは<b>作りません</b>。実物の URP 描画そのものが Radial の絵なので、
        /// 作ると同じ絵を2枚重ねることになります。
        /// </para>
        /// </remarks>
        private static void EnsureStandardProxy(in ComparisonTarget target)
        {
            Mesh mesh = target.OriginalMesh;
            Material[] sourceMaterials = target.SourceMaterials;
            if (mesh == null || mesh.vertexCount == 0 || sourceMaterials == null ||
                target.Owner == null)
            {
                return;
            }

            (GameObject Object, MeshSide Side) key = (target.Owner, MeshSide.Standard);
            s_TouchedThisFrame.Add(key);

            if (!s_Proxies.TryGetValue(key, out GameObject proxy) || proxy == null)
            {
                proxy = CreateStandardProxy(target.Owner);
                s_Proxies[key] = proxy;
            }

            if (!proxy.TryGetComponent(out MeshFilter filter) ||
                !proxy.TryGetComponent(out MeshRenderer renderer))
            {
                return;
            }

            if (filter.sharedMesh != mesh)
            {
                filter.sharedMesh = mesh;
            }

            // 内容が同じときは代入しません。Renderer.sharedMaterials の setter は内容に関わらず
            // 対象を dirty にし、ObjectChangeKind.ChangeGameObjectOrComponentProperties を発行します。
            // このプロキシは毎 Repaint 更新されるため、無条件に代入すると Scene BRG 側の
            // membership patch 要求が毎フレーム積まれ、再描画とBRG再構築が互いを起こし続ける
            // 自己持続ループになります（実測でエディタが「Hold on」待機モーダルから戻らなくなる）。
            // 直前の filter.sharedMesh と同じく、差分があるときだけ書きます。
            if (!ProxyMaterialsEqual(renderer, sourceMaterials))
            {
                renderer.sharedMaterials = sourceMaterials;
            }

            // 元の localToWorld をそのまま再現します。MeshRenderer の変換はもともと TRS なので、
            // 分解して失われる情報はありません。
            proxy.transform.SetPositionAndRotation(
                target.LocalToWorld.GetPosition(), target.LocalToWorld.rotation);
            proxy.transform.localScale = target.LocalToWorld.lossyScale;

            // 恒等ワープは毎フレーム書き直します。Play中は元Materialが元Materialごとの共有
            // ランタイムインスタンスへ差し替えられ、そちらへワープ値が直接書かれるため
            // （RadialGlobalRenderSystem.EnsureRuntimeMaterialInstances）、生成時に1回書く
            // だけではマテリアル側の値に負けます。
            s_IdentityBlock ??= new MaterialPropertyBlock();
            RadialGlobalRenderSystem.WriteIdentityWarpParameters(s_IdentityBlock);
            renderer.SetPropertyBlock(s_IdentityBlock);
        }

        /// <summary>
        /// プロキシへ既に載っている sharedMaterials が、渡された配列と同じ並び・同じ参照かを
        /// アロケーション無しで判定します。
        /// </summary>
        /// <remarks>
        /// Play 中は <see cref="RadialGlobalRenderSystem"/> の EnsureRuntimeMaterialInstances が
        /// 元 Renderer のマテリアルを共有ランタイムクローンへ差し替えます。比較元の
        /// <c>ComparisonTarget.SourceMaterials</c> は毎フレーム元 Renderer から読み直しているので、
        /// 差し替えが起きたフレームではここが false を返し、正しく載せ替わります。
        /// </remarks>
        private static bool ProxyMaterialsEqual(MeshRenderer renderer, Material[] sourceMaterials)
        {
            s_ProxyMaterialBuffer.Clear();
            renderer.GetSharedMaterials(s_ProxyMaterialBuffer);
            if (s_ProxyMaterialBuffer.Count != sourceMaterials.Length)
            {
                return false;
            }

            for (int i = 0; i < sourceMaterials.Length; i++)
            {
                if (!ReferenceEquals(s_ProxyMaterialBuffer[i], sourceMaterials[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static GameObject CreateStandardProxy(GameObject owner)
        {
            // このプロキシは純粋な書き割りで、選択操作の対象にはしません。
            // Unity のクリックピッキングは HideInHierarchy のオブジェクトを候補に入れないため、
            // hideFlags を緩めてもプロキシ自体を選択させることはできませんでした。
            // Standard 側の選択は Unity のピッキングに頼らず、
            // HandlePicking が実座標のメッシュへ自前でレイを飛ばして実物へ帰着させます。
            var proxy = new GameObject($"Omni Standard Reference Proxy ({owner.name})")
            {
                hideFlags = HideFlags.HideAndDontSave
            };

            proxy.AddComponent<MeshFilter>();
            MeshRenderer renderer = proxy.AddComponent<MeshRenderer>();

            // このプロキシは比較表示専用で、実シーンの見た目に寄与してはいけません。
            // Renderer が他へ影響しうる唯一の経路は影を落とすことで、Game View 側の非表示に
            // 使っている forceRenderingOff はカメラごとにスコープされない上、影の計算には
            // 効きません。既定は shadowCastingMode=On なので、生成時に必ず切ります。
            //
            // 逆に receiveShadows / lightProbeUsage / reflectionProbeUsage は既定のままにします。
            // これらはプロキシ自身の見え方にしか効かず、実物と揃えないと
            // 「Standardだけ環境光や反射が無くて暗い」という別の比較の嘘になります。
            renderer.shadowCastingMode = ShadowCastingMode.Off;

            RadialGlobalRenderSystem.SetWarpExcluded(renderer, true);

            s_ProxyRenderers.Add(renderer);
            s_ProxySetChanged = true;
            return proxy;
        }

        private static void PruneStaleProxies()
        {
            if (s_Proxies.Count == 0)
            {
                return;
            }

            s_StaleKeyBuffer.Clear();
            foreach (KeyValuePair<(GameObject Object, MeshSide Side), GameObject> pair in s_Proxies)
            {
                if (!s_TouchedThisFrame.Contains(pair.Key))
                {
                    s_StaleKeyBuffer.Add(pair.Key);
                }
            }

            for (int i = 0; i < s_StaleKeyBuffer.Count; i++)
            {
                RemoveProxy(s_StaleKeyBuffer[i]);
            }
        }

        private static void RemoveProxy((GameObject Object, MeshSide Side) key)
        {
            if (s_Proxies.TryGetValue(key, out GameObject proxy))
            {
                s_Proxies.Remove(key);
                DestroyProxy(proxy);
            }
        }

        /// <summary>
        /// プロキシ 1 つ分を、収集除外の解除まで含めて破棄します。
        /// </summary>
        /// <remarks>
        /// <see cref="RadialGlobalRenderSystem.SetWarpExcluded"/> の解除をここに集約します。
        /// 破棄経路が2系統（<see cref="RemoveProxy"/> と <see cref="DestroyProxiesAndCaches"/>）
        /// あるため、片方で解除し忘れると破棄済み Renderer が除外集合に残り続けます。
        /// </remarks>
        private static void DestroyProxy(GameObject proxy)
        {
            if (proxy == null)
            {
                return;
            }

            if (proxy.TryGetComponent(out Renderer r))
            {
                s_ProxyRenderers.Remove(r);
                s_CameraHiddenProxies.Remove(r);
                RadialGlobalRenderSystem.SetWarpExcluded(r, false);
            }

            UnityEngine.Object.DestroyImmediate(proxy);
            s_ProxySetChanged = true;
        }

        // ── 後始末（2系統。新しい出口を作らないこと）──────────────────────

        /// <summary>
        /// プロキシだけを片付け、<b>Scene View 専用の隠蔽はそのまま残します</b>。
        /// </summary>
        /// <remarks>
        /// 「描くものが無いので打ち切る」経路のためのものです。<c>Radial = None</c> は
        /// 「実物を隠す」という<b>表示指定そのもの</b>なので、描画を打ち切るからといって
        /// 隠蔽まで戻すと、指定を無視して実物が出てきます。モードから抜けるとき
        /// （基準カメラがシーンビュー・解決不能・シーンアンロード・アセンブリリロード）は
        /// <see cref="RemoveAllProxiesAndRestoreRenderers"/> のほうを使います。
        /// </remarks>
        private static void RemoveAllProxiesOnly()
        {
            DestroyProxiesAndCaches();
        }

        private static void RemoveAllProxiesAndRestoreRenderers()
        {
            ShowAllSceneViewHidden();
            DestroyProxiesAndCaches();
        }

        private static void DestroyProxiesAndCaches()
        {
            foreach (KeyValuePair<(GameObject Object, MeshSide Side), GameObject> pair in s_Proxies)
            {
                DestroyProxy(pair.Value);
            }

            s_Proxies.Clear();
            s_ProxyRenderers.Clear();
            s_CameraHiddenProxies.Clear();

            // これらはプロキシ描画中だけ必要な一時データです。放置するとシーン切り替えや
            // 多数オブジェクト表示で無制限に増加します。
            s_MeshCache.Clear();
            s_SilhouetteEdgeCache.Clear();

            // GraphicsBufferはネイティブリソースなので、Dictionaryをクリアするだけでは
            // 解放されません。ここで確実にReleaseしないと、ドメインリロードやPlayモード遷移の
            // たびにGPUメモリがリークします（Unity側が "leaked" 警告を出します）。
            foreach (KeyValuePair<Mesh, GraphicsBuffer> pair in s_ConnectionPositionBuffers)
            {
                pair.Value?.Release();
            }

            s_ConnectionPositionBuffers.Clear();

            // Terrain格子のMeshは new Mesh() で確保した実体です（GameObjectに紐付いていないため
            // s_Proxiesの破棄では回収されません）。参照を破棄する前に明示的にDestroyします。
            foreach (KeyValuePair<Terrain, (Vector3[] Vertices, int[] Triangles, Mesh Mesh)> pair in s_TerrainLatticeCache)
            {
                if (pair.Value.Mesh != null)
                {
                    UnityEngine.Object.DestroyImmediate(pair.Value.Mesh);
                }
            }

            s_TerrainLatticeCache.Clear();
        }

        // ── Scene View 専用の隠蔽 ─────────────────────────────────────────

        /// <summary>
        /// Radialの表示モードに応じてScene Viewの実物を隠すか復元します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 判断材料は Radial の表示モードだけです。Radial=Shading では URP の通常 Renderer が
        /// そのまま Radial 側の絵なので隠しません。Radial=Wireframe/None はどちらも
        /// 「実物を出すな」という指定なので隠します（Standard 側が None でも同じです。
        /// 両方 None は「何も描かない」指定であり、対象が1つも映らないのが正しい状態です）。
        /// </para>
        /// <para>
        /// 隠す対象は画面内の候補だけでなく<b>全対象</b>です。候補だけにすると、視点を
        /// 動かすたびに画面端で実物が出たり消えたりします。
        /// </para>
        /// </remarks>
        private static void SyncSceneViewHiding(bool hide)
        {
            if (!hide)
            {
                ShowAllSceneViewHidden();
                return;
            }

            IReadOnlyList<Renderer> targets = RefreshRadialTargetLookups();
            for (int i = 0; i < targets.Count; i++)
            {
                Renderer candidate = targets[i];
                if (candidate == null)
                {
                    continue;
                }

                // SkinnedMeshRenderer など MeshFilter を持たない対象は、描画側
                // （TryGetTarget）が最初から比較対象外にしている＝プロキシもワイヤーフレームも
                // 一切描かれません。にもかかわらずここで無条件に隠すと、実物が消えたまま
                // 何も代わりに描かれない「表示モードに関わらず消える」バグになります。
                // 描画側と同じ条件で隠す対象を絞ります。
                if (!candidate.TryGetComponent(out MeshFilter meshFilter) ||
                    meshFilter.sharedMesh == null)
                {
                    continue;
                }

                HideInSceneView(candidate.gameObject);
            }

            IReadOnlyList<Terrain> terrains = RadialGlobalRenderSystem.TerrainTargets;
            for (int i = 0; i < terrains.Count; i++)
            {
                if (terrains[i] != null)
                {
                    HideInSceneView(terrains[i].gameObject);
                }
            }
        }

        private static void HideInSceneView(GameObject target)
        {
            // 既に自分で隠しているなら API を叩き直しません。毎フレーム全対象へ呼ぶと、
            // 対象が数百あるシーンでそれ自体が負荷になります。
            if (!s_SceneViewHidden.Add(target))
            {
                return;
            }

            SceneVisibilityManager.instance.Hide(target, includeDescendants: false);
        }

        /// <summary>
        /// こちらが隠したものを漏れなく元へ戻します。
        /// </summary>
        /// <remarks>
        /// <see cref="SceneVisibilityManager"/> の状態は永続なので、戻し損ねると
        /// <b>Scene View からオブジェクトが消えたまま</b>になります。そのため
        /// <see cref="RemoveAllProxiesAndRestoreRenderers"/> から呼び、早期return・
        /// シーンアンロード・アセンブリリロードのどの経路で抜けても必ず通るようにしています。
        /// </remarks>
        private static void ShowAllSceneViewHidden()
        {
            if (s_SceneViewHidden.Count == 0)
            {
                return;
            }

            foreach (GameObject hidden in s_SceneViewHidden)
            {
                if (hidden != null)
                {
                    SceneVisibilityManager.instance.Show(hidden, includeDescendants: false);
                }
            }

            s_SceneViewHidden.Clear();
        }

        /// <summary>
        /// このシステムが Scene View から隠しうる対象を、記録の有無に関わらず全て表示へ戻します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 通常の復元（<see cref="ShowAllSceneViewHidden"/>）は「自分が隠したもの」の記録を
        /// 頼りにしますが、これはメモリ上にしかありません。Editor がクラッシュした場合や、
        /// 復元の購読が入る前のバージョンで隠したまま終了した場合、記録だけが失われて
        /// <see cref="SceneVisibilityManager"/> 側の隠蔽が残り、Scene View からオブジェクトが
        /// 消えたまま戻せなくなります。その救済手段です。
        /// </para>
        /// <para>
        /// Unity 標準の「Show All」と違い、<see cref="RadialGlobalRenderSystem"/> の対象、つまり
        /// <b>このシステムが隠しうるものだけ</b>を戻します。利用者が目アイコンで自分で隠した
        /// 無関係なオブジェクトを巻き添えにしないためです。
        /// </para>
        /// </remarks>
        private static void ForceShowAllHiddenTargets()
        {
            int shown = 0;

            IReadOnlyList<Renderer> targets = RefreshRadialTargetLookups();
            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i] != null)
                {
                    SceneVisibilityManager.instance.Show(
                        targets[i].gameObject, includeDescendants: false);
                    shown++;
                }
            }

            IReadOnlyList<Terrain> terrains = RadialGlobalRenderSystem.TerrainTargets;
            for (int i = 0; i < terrains.Count; i++)
            {
                if (terrains[i] != null)
                {
                    SceneVisibilityManager.instance.Show(
                        terrains[i].gameObject, includeDescendants: false);

                    // 旧実装は Terrain を drawHeightmap で隠していました。これは
                    // シリアライズされる値なので、取り残されていると「地形が消えたシーン」に
                    // なります。救済のここでだけ面倒を見ます。
                    terrains[i].drawHeightmap = true;
                    shown++;
                }
            }

            s_SceneViewHidden.Clear();
            SceneView.RepaintAll();

            Debug.Log(OmniL10n.Tr(
                "[Omni] Cleared Scene View hiding ({0} target(s)). " +
                "If this still doesn't show them, try Show All in the Scene View visibility toolbar.",
                shown));
        }

        // ── プロキシを Game View から隠す ─────────────────────────────────

        private static void OnBeginCameraRenderingProxy(ScriptableRenderContext _, Camera camera)
        {
            if (camera == null || camera.cameraType == CameraType.SceneView)
            {
                return;
            }

            if (s_ProxyRenderers.Count == 0)
            {
                return;
            }

            foreach (Renderer r in s_ProxyRenderers)
            {
                if (r != null)
                {
                    r.forceRenderingOff = true;
                    s_CameraHiddenProxies.Add(r);
                }
            }
        }

        private static void OnEndCameraRenderingProxy(ScriptableRenderContext _, Camera camera)
        {
            for (int i = 0; i < s_CameraHiddenProxies.Count; i++)
            {
                if (s_CameraHiddenProxies[i] != null)
                {
                    RadialRendererSuppressionRegistry.RestoreTransient(
                        s_CameraHiddenProxies[i],
                        false);
                }
            }

            s_CameraHiddenProxies.Clear();
        }

        // ── メッシュキャッシュ ────────────────────────────────────────────

        private static (Vector3[] Vertices, int[] Triangles) GetOrCacheMeshData(Mesh mesh)
        {
            if (!s_MeshCache.TryGetValue(mesh, out var cached))
            {
                cached = (mesh.vertices, mesh.triangles);
                s_MeshCache[mesh] = cached;
            }

            return cached;
        }

        /// <summary>
        /// シルエット輪郭の判定に使う辺リストを作って返します（メッシュ単位でキャッシュ）。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 各辺について「その辺を共有する三角形」を最大2つ持ちます。表裏が食い違う辺、および
        /// 隣接三角形が1つしかない境界辺がシルエット（＝輪郭）です。
        /// </para>
        /// <para>
        /// 隣接関係はメッシュの形だけで決まりカメラにも変換にも依存しないため、ここで一度作れば
        /// 使い回せます。毎フレーム辞書を組み直すと、三角形数に比例したハッシュ計算が
        /// そのまま毎フレームのコストになります。
        /// </para>
        /// <para>
        /// 3つ以上の三角形が同じ辺を共有する非多様体メッシュでは、3つ目以降を捨てて2つだけで
        /// 判定します。輪郭表示は目で見る補助なので、厳密さより「破綻しないこと」を優先します。
        /// </para>
        /// </remarks>
        private static SilhouetteEdge[] GetOrCacheSilhouetteEdges(Mesh mesh, int[] triangles)
        {
            if (s_SilhouetteEdgeCache.TryGetValue(mesh, out SilhouetteEdge[] cached))
            {
                return cached;
            }

            // 辺は「両端の頂点インデックスを昇順に並べた組」で同一視します。頂点位置ではなく
            // インデックスで見るので、同じ位置に別頂点がある（UV継ぎ目など）メッシュでは
            // そこが境界辺として扱われます。輪郭が少し多めに出る分には害がありません。
            var edges = new Dictionary<(int A, int B), int>();
            var list = new List<SilhouetteEdge>(triangles.Length);

            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                int triangle = t / 3;
                AddSilhouetteEdge(edges, list, triangles[t], triangles[t + 1], triangle);
                AddSilhouetteEdge(edges, list, triangles[t + 1], triangles[t + 2], triangle);
                AddSilhouetteEdge(edges, list, triangles[t + 2], triangles[t], triangle);
            }

            SilhouetteEdge[] result = list.ToArray();
            s_SilhouetteEdgeCache[mesh] = result;
            return result;
        }

        private static void AddSilhouetteEdge(
            Dictionary<(int A, int B), int> edges, List<SilhouetteEdge> list,
            int vertexA, int vertexB, int triangle)
        {
            (int A, int B) key = vertexA < vertexB ? (vertexA, vertexB) : (vertexB, vertexA);

            if (edges.TryGetValue(key, out int index))
            {
                SilhouetteEdge existing = list[index];
                if (existing.TriangleB < 0)
                {
                    existing.TriangleB = triangle;
                    list[index] = existing;
                }

                return;
            }

            edges[key] = list.Count;
            list.Add(new SilhouetteEdge
            {
                VertexA = key.A,
                VertexB = key.B,
                TriangleA = triangle,
                TriangleB = -1,
            });
        }
    }
}
