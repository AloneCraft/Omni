using System;
using System.Collections.Generic;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using ScaleSpace;
using ScaleSpace.Render;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// Standard/Radial 比較表示レンダラー（System A: GPU頂点ワープ専用）。
    /// <para>
    /// Standard = ワープ前の本来の位置（Unity Transform そのまま）。
    /// Radial   = ワープ後の位置（GPUと同じカーブを CPU で頂点ごとに適用）。
    /// Radial 側が GPU の描く実物と重なること自体が、CPU/GPU の式が一致している検証になります。
    /// </para>
    /// <para>
    /// <b>描画対象は「選択中のオブジェクト」ではなく、GPU が実際にワープしている全対象</b>
    /// （<see cref="RadialGlobalRenderSystem.Targets"/> / <see cref="RadialGlobalRenderSystem.TerrainTargets"/>）です。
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

            /// <summary>
            /// 元メッシュの UV。<b>null 許容</b>です（Terrain の格子は持ちません）。
            /// UV が無くても比較表示自体は成立するため <see cref="IsValid"/> の条件に含めません。
            /// </summary>
            public readonly Vector2[] Uvs;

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
                int[] triangles, Vector2[] uvs, Matrix4x4 localToWorld, Mesh originalMesh)
            {
                Owner = owner;
                SourceMaterials = sourceMaterials;
                LocalVertices = localVertices;
                Triangles = triangles;
                Uvs = uvs;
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
        private static readonly Color ConnectorColorLow = new(1.0f, 1.0f, 1.0f, 0.15f);
        private static readonly Color ConnectorColorHigh = new(1.0f, 1.0f, 0.4f, 0.95f);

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

        // Terrain の格子は毎 SceneGUI で作り直すと重いので Terrain ごとに使い回します。
        // ハイトマップを編集しても Terrain 側の参照は変わらないため取り直せませんが、
        // これはデバッグ表示なので「地形を編集したらシーンを開き直す」で足ります。
        // Mesh は Wireframe/Standard=Shading が Graphics.DrawMeshNow / sharedMesh へそのまま
        // 渡すために必要で、格子構築時（キャッシュミス時のみ）に一度だけ組み立てます。
        private static readonly Dictionary<Terrain, (Vector3[] Vertices, int[] Triangles, Mesh Mesh)>
            s_TerrainLatticeCache = new();

        // UV も一緒に覚えます。Shading プロキシは元マテリアルの _BaseMap をコピーして使うため、
        // UV が無いと全頂点が (0,0) を参照し、テクスチャの1テクセルで塗り潰された
        // 「のっぺりした単色の板」になります。
        private static readonly Dictionary<Mesh, (Vector3[] Vertices, int[] Triangles, Vector2[] Uvs)>
            s_MeshCache = new();

        // Connection Wire 用。メッシュごとのオブジェクト空間頂点座標を保持するGPUバッファです。
        // 同じメッシュを使う複数インスタンス間で共有され、複製しません（GPU側で偶奇により
        // standard/radialを切替。DrawConnectionWiresGpu参照）。GraphicsBufferはネイティブ
        // リソースのため、DestroyProxiesAndCachesで確実にReleaseします。
        private static readonly Dictionary<Mesh, GraphicsBuffer> s_ConnectionPositionBuffers = new();

        private static readonly List<bool> s_ValidBuffer = new();
        private static readonly List<Vector3> s_StandardWorldBuffer = new();
        private static readonly List<Vector3> s_RadialWorldBuffer = new();
        private static readonly HashSet<GameObject> s_SelectedObjects = new();
        private static readonly HashSet<GameObject> s_VertexLimitWarned = new();

        // Shading 表示用の一時プロキシです。(対象GameObject, Standard/Radial) をキーに、
        // モード変更・対象消失・アセンブリリロード前に必ず破棄します。
        // Standard=Shading専用（Radial側は作りません）で、元Meshをそのまま参照するだけなので
        // 内容ハッシュによる変更検知は不要です（UpdateProxy参照）。
        private static readonly Dictionary<(GameObject Object, MeshSide Side), GameObject> s_Proxies = new();
        private static readonly HashSet<(GameObject Object, MeshSide Side)> s_TouchedThisFrame = new();
        private static readonly List<(GameObject Object, MeshSide Side)> s_StaleKeyBuffer = new();

        // Handles.DrawLines へ渡す線分ペアの使い回しバッファです。
        private static Vector3[] s_LineSegmentBuffer = new Vector3[64];

        // プロキシの MeshRenderer。非 Scene View カメラで隠すために追跡します。
        private static readonly HashSet<Renderer> s_ProxyRenderers = new();
        private static readonly List<Renderer> s_CameraHiddenProxies = new();

        // プロキシ用の Radial 非依存な代替マテリアル（元マテリアルごとに1回だけ生成）。
        private static readonly Dictionary<Material, Material> s_ProxyMaterialCache = new();
        // Radial側の即時Shading用。元のRadialシェーダーを複製し、Scene Viewの描画値を直接設定します。
        private static readonly Dictionary<Material, Material> s_RadialPreviewMaterialCache = new();
        private static Shader s_ProxyShader;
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
        private static readonly int RadialGlobalCameraPosId = Shader.PropertyToID("_RadialGlobal_CameraPos");
        private static readonly int RadialGlobalCameraPosLoId = Shader.PropertyToID("_RadialGlobal_CameraPosLo");
        private static readonly int RadialGlobalScaleId = Shader.PropertyToID("_RadialGlobal_RadialScale");
        private static readonly int RadialGlobalModeId = Shader.PropertyToID("_RadialGlobal_Mode");
        private static readonly int RadialGlobalLinearRadiusId = Shader.PropertyToID("_RadialGlobal_LinearRadius");
        private static readonly int RadialGlobalLog2ViewScaleId = Shader.PropertyToID("_RadialGlobal_Log2ViewScale");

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

        // ── 打ち切りの集計（オーバーレイの「なぜ描かれないか」表示用）────────
        private static int s_DrawnCount;
        private static int s_CandidateCount;
        private static int s_SkippedCount;
        private static bool s_StatsValid;

        /// <summary>直近の SceneGUI で描いた対象数です。</summary>
        internal static int DrawnCount => s_DrawnCount;

        /// <summary>直近の SceneGUI で画面内にあった対象数です。</summary>
        internal static int CandidateCount => s_CandidateCount;

        /// <summary>直近の SceneGUI で負荷上限により描けなかった対象数です。</summary>
        internal static int SkippedCount => s_SkippedCount;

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
            EditorApplication.quitting += RemoveAllProxiesAndRestoreRenderers;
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
                RemoveAllProxiesAndRestoreRenderers();
            }
        }

        private static void OnSceneOpenedForCleanup(
            UnityEngine.SceneManagement.Scene _,
            UnityEditor.SceneManagement.OpenSceneMode __) =>
            RemoveAllProxiesAndRestoreRenderers();

        private static void OnSceneUnloadedForCleanup(UnityEngine.SceneManagement.Scene _) =>
            RemoveAllProxiesAndRestoreRenderers();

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
                return;
            }

            // 基準カメラが「シーンビュー」のときは比較表示そのものを止めます。
            // ワープ中心が Scene View カメラ自身だと、全頂点は視線上を滑るだけで
            // 透視投影後の位置が変わらず、Standard と Radial は同一ピクセルに落ちるため
            // 比較の意味がありません。
            if (!state.UseGameCameraAsWarpCenter)
            {
                s_StatsValid = false;
                RemoveAllProxiesAndRestoreRenderers();
                return;
            }

            if (!TryResolveCurve(state, out Camera warpCamera, out RadialSettings curve))
            {
                s_StatsValid = false;
                RemoveAllProxiesAndRestoreRenderers();
                return;
            }

            // 実物を隠すかどうかの判定は、描画を打ち切る経路でも必ず通す必要があるため
            // ここへ集約します。System A では<b>実物の GPU 描画そのものが Radial 表示</b>
            // なので、Radial = Shading のときだけ実物を見せます。Wireframe / None のときは
            // 隠し、オーバーレイの線だけ（あるいは何も）出します。そうしないと
            // 「None にしても Radial が消えない」「Wireframe にすると線とシェーディングが
            // 重なる」という状態になります。
            // 比較表示はすべて即時描画で完結させます。実物のRendererをScene Viewへ残すと、
            // URPのカメラ描画順に依存して比較用Shadingと重なったり、前フレームの状態で消えたりするため、
            // 表示モードを問わずScene View内では隠します（Game Viewには影響しません）。
            SyncSceneViewHiding(hide: true);

            bool standardActive = state.StandardDisplayMode != OmniMeshDisplayMode.None;
            bool radialActive = state.RadialDisplayMode != OmniMeshDisplayMode.None;
            if (!standardActive && !radialActive && !state.ConnectionWireEnabled)
            {
                // 隠蔽は戻しません。Radial = None は「実物を隠す」という表示指定そのものなので、
                // 描画を打ち切るからといって隠蔽まで戻すと指定を無視して実物が出てきます。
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

            DrawComparisons(state, warpCamera, sceneView, curve, ref linesDrawn);

            PruneStaleProxies();

            if (linesDrawn > 0)
            {
                // 接続線の明滅演出のための再描画を1秒間隔に間引きます。
                double now = EditorApplication.timeSinceStartup;
                if (now - s_LastRepaintTime >= 1.0)
                {
                    s_LastRepaintTime = now;
                    SceneView.RepaintAll();
                }
            }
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

            // 実際に GPU がワープしている Renderer だけを対象にします。ワープ対象でないものを
            // 描くと「GPUの実物と重なるはず」という比較の前提そのものが崩れるためです。
            s_RadialTargetLookup.Clear();
            IReadOnlyList<Renderer> radialTargets = RadialGlobalRenderSystem.Targets;
            for (int i = 0; i < radialTargets.Count; i++)
            {
                if (radialTargets[i] != null)
                {
                    s_RadialTargetLookup.Add(radialTargets[i]);
                }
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

                if (!IsVisibleEitherWay(
                        renderer.bounds, warpCenter, curve, viewPosition, out float sqrDistance))
                {
                    continue;
                }

                s_Candidates.Add((sqrDistance, renderer, null));
            }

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

            int drawnTargets = 0;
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
                        ref linesDrawn, ref drawnTargets, ref drawnVertices))
                {
                    s_SkippedCount += s_Candidates.Count - i;
                    break;
                }
            }

            s_DrawnCount = drawnTargets;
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
            var relative = new double3(
                source.center.x - warpCenter.x,
                source.center.y - warpCenter.y,
                source.center.z - warpCenter.z);

            if (!curve.TryProject(relative, out double3 mapped, out double scaleFactor))
            {
                warped = default;
                return false;
            }

            Vector3 center = warpCenter + new Vector3(
                (float)mapped.x, (float)mapped.y, (float)mapped.z);

            float diameter = source.extents.magnitude * (float)scaleFactor * 2.0f;
            if (float.IsNaN(diameter) || float.IsInfinity(diameter) || diameter <= 0.0f)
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
            ref int drawnTargets,
            ref int drawnVertices)
        {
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

            // CPU側の頂点ワープ（FillVertexPairs、倍精度のcurve.TryMap）が必要なのは、選択中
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

            drawnTargets++;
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

            (Vector3[] vertices, int[] triangles, Vector2[] uvs) =
                GetOrCacheMeshData(meshFilter.sharedMesh);
            target = new ComparisonTarget(
                candidate.gameObject, candidate.sharedMaterials, vertices, triangles, uvs,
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
            // UV は null です。TerrainLit のスプラットマップはこのプロキシ経路
            // （URP/Lit + _BaseMap）では再現できないため、Terrain プロキシは単色で描きます。
            target = new ComparisonTarget(
                candidate.gameObject,
                new[] { candidate.materialTemplate },
                cached.Vertices,
                cached.Triangles,
                null,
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
                $"[Omni] '{owner.name}' は頂点数 {vertexCount} が上限 {MaxVerticesPerObject} を" +
                "超えるため、Standard/Radial 比較表示の対象から除外しました" +
                "（毎フレームCPUワープするとエディタが固まるため）。",
                owner);
        }

        /// <summary>
        /// 頂点ペアを共有バッファへ詰めます。
        /// </summary>
        /// <remarks>
        /// <b>Unity Transform の位置がそのまま「ワープ前」の真の座標</b>です。
        /// 「ワープ後」は GPU が使うのと同じカーブ（<see cref="RadialSettings.TryMap"/>）を
        /// CPU で頂点ごとに適用して求めます。したがって Radial 側は GPU が描く実物と
        /// 重なるはずで、重なること自体が CPU/GPU の式が一致している検証になります。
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

                bool valid = curve.TryMap(
                    new double3(relative.x, relative.y, relative.z), out double3 mapped);

                s_ValidBuffer.Add(valid);
                s_StandardWorldBuffer.Add(valid ? world : Vector3.zero);
                s_RadialWorldBuffer.Add(valid
                    ? warpCenter + new Vector3((float)mapped.x, (float)mapped.y, (float)mapped.z)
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
                    }

                    DrawWireframeGpu(target, side, wireDrawColor, warpCenter, curve);
                    break;

                case OmniMeshDisplayMode.Shading:
                    // Scene Viewの通常Renderer経路は、カメラごとのRadial値・可視性・カリングの
                    // いずれかに左右されて比較表示が欠けることがあります。Wireframeと同じ即時描画で
                    // Standard/Radialの両方を描き、Scene Viewの比較結果をURPの通常描画から分離します。
                    DrawShadingImmediate(target, side, warpCenter, curve);

                    // 選択中オブジェクトの輪郭線だけはCPU計算済みの頂点（Radialは倍精度ワープ
                    // 込み）を使います。Shading本体は元メッシュをGPUで描くため、頂点バッファは
                    // この補助輪郭線にだけ必要です。
                    if (isSelected && hasVertexData)
                    {
                        List<Vector3> worldVertices =
                            side == MeshSide.Standard ? s_StandardWorldBuffer : s_RadialWorldBuffer;
                        DrawWireframe(worldVertices, s_ValidBuffer, target.Triangles, wireColor);
                    }

                    break;
            }
        }

        // ── Wireframe 描画 ────────────────────────────────────────────────

        /// <summary>
        /// ワイヤーフレームを一括で描きます。
        /// </summary>
        /// <remarks>
        /// <see cref="Handles.DrawLines(Vector3[])"/> の一括版を使うのが要点です。
        /// 三角形ごとに <c>Handles.DrawLine</c> を3回呼ぶ実装だと、数万三角形のシーンで
        /// 数十万回の呼び出しになり、それだけでエディタが固まります。
        /// </remarks>
        private static void DrawWireframe(
            List<Vector3> points, List<bool> valid, int[] triangles, Color color)
        {
            int count = FillLineSegments(points, valid, triangles);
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
        /// 有効な三角形の辺を線分ペアの配列へ詰め、詰めた要素数を返します。
        /// </summary>
        /// <remarks>
        /// <see cref="Handles.DrawLines(Vector3[])"/> は配列全体を描くため、余った末尾を
        /// そのままにすると前回の残骸が線として現れます。かといって毎回ぴったりの長さへ
        /// 作り直すと、対象が数百あるシーンでオブジェクトごとに確保が走ります。
        /// そこで<b>余りを同じ点の繰り返しで埋め</b>、長さゼロ＝不可視の線分にしています。
        /// </remarks>
        private static int FillLineSegments(
            List<Vector3> points, List<bool> valid, int[] triangles)
        {
            // 三角形1つにつき3辺、1辺につき2点。
            int required = triangles.Length / 3 * 6;
            if (s_LineSegmentBuffer.Length < required)
            {
                s_LineSegmentBuffer = new Vector3[Mathf.NextPowerOfTwo(Mathf.Max(required, 64))];
            }

            int write = 0;
            for (int t = 0; t < triangles.Length; t += 3)
            {
                int a = triangles[t];
                int b = triangles[t + 1];
                int c = triangles[t + 2];
                if (!valid[a] || !valid[b] || !valid[c])
                {
                    continue;
                }

                Vector3 pa = points[a];
                Vector3 pb = points[b];
                Vector3 pc = points[c];

                s_LineSegmentBuffer[write++] = pa;
                s_LineSegmentBuffer[write++] = pb;
                s_LineSegmentBuffer[write++] = pb;
                s_LineSegmentBuffer[write++] = pc;
                s_LineSegmentBuffer[write++] = pc;
                s_LineSegmentBuffer[write++] = pa;
            }

            if (write == 0)
            {
                return 0;
            }

            // 余りを直前の点で埋めて長さゼロの線分にします（描画されません）。
            Vector3 filler = s_LineSegmentBuffer[write - 1];
            for (int i = write; i < s_LineSegmentBuffer.Length; i++)
            {
                s_LineSegmentBuffer[i] = filler;
            }

            return write;
        }

        /// <summary>
        /// Wireframe 表示を、<b>元のメッシュ・元の Transform をそのまま</b>
        /// <see cref="Graphics.DrawMeshNow(Mesh, Matrix4x4)"/> ＋ <c>GL.wireframe</c> で描きます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 以前は CPU で頂点ごとに倍精度のワープを計算し、その結果でプロキシメッシュを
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
                material.SetFloat(WarpSId, (float)curve.RadialScale);
                material.SetFloat(WarpModeId, (float)(int)curve.Mode);
                material.SetFloat(WarpLinearRId, (float)curve.LinearRadius);
                material.SetFloat(WarpLog2ViewScaleId, (float)curve.Log2ViewScale);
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
        /// Scene View比較用のShadingを即時描画します。
        /// </summary>
        /// <remarks>
        /// Standard側はRadial非依存のURP/Lit複製、Radial側は元のRadialシェーダー複製を使います。
        /// GameObject/Rendererを生成しないため、Scene Viewの通常カリング・可視性状態に影響されません。
        /// </remarks>
        private static void DrawShadingImmediate(
            in ComparisonTarget target,
            MeshSide side,
            Vector3 warpCenter,
            in RadialSettings curve)
        {
            Mesh mesh = target.OriginalMesh;
            Material[] sourceMaterials = target.SourceMaterials;
            if (mesh == null || mesh.vertexCount == 0 || sourceMaterials == null)
            {
                return;
            }

            int subMeshCount = Mathf.Min(mesh.subMeshCount, sourceMaterials.Length);
            for (int subMeshIndex = 0; subMeshIndex < subMeshCount; subMeshIndex++)
            {
                Material source = sourceMaterials[subMeshIndex];
                Material preview = side == MeshSide.Radial
                    ? GetOrCreateRadialPreviewMaterial(source)
                    : GetOrCreateProxyMaterial(source);
                if (preview == null)
                {
                    continue;
                }

                if (side == MeshSide.Radial)
                {
                    preview.SetVector(RadialGlobalCameraPosId, warpCenter);
                    preview.SetVector(RadialGlobalCameraPosLoId, Vector4.zero);
                    preview.SetFloat(RadialGlobalScaleId, (float)curve.RadialScale);
                    preview.SetFloat(RadialGlobalModeId, (float)(int)curve.Mode);
                    preview.SetFloat(RadialGlobalLinearRadiusId, (float)curve.LinearRadius);
                    preview.SetFloat(RadialGlobalLog2ViewScaleId, (float)curve.Log2ViewScale);
                }

                if (preview.SetPass(0))
                {
                    Graphics.DrawMeshNow(mesh, target.LocalToWorld, subMeshIndex);
                }
            }
        }

        /// <summary>
        /// Radial側の即時Shading用に、元のマテリアルを複製します。
        /// </summary>
        private static Material GetOrCreateRadialPreviewMaterial(Material source)
        {
            if (source == null)
            {
                return null;
            }

            if (s_RadialPreviewMaterialCache.TryGetValue(source, out Material cached) && cached != null)
            {
                return cached;
            }

            var preview = new Material(source)
            {
                name = source.name + " (Omni Radial Scene View Preview)",
                hideFlags = HideFlags.HideAndDontSave
            };
            s_RadialPreviewMaterialCache[source] = preview;
            return preview;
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
                Debug.LogWarning(
                    "[Omni] Hidden/Omni/RadialWireDebug シェーダーが見つかりません。" +
                    "Radial側のWireframe表示はスキップされます。");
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
                Debug.LogWarning(
                    "[Omni] Hidden/Omni/RadialConnectionWireDebug シェーダーが見つかりません。" +
                    "Connection Wire はスキップされます。");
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
            material.SetFloat(WarpSId, (float)curve.RadialScale);
            material.SetFloat(WarpModeId, (float)(int)curve.Mode);
            material.SetFloat(WarpLinearRId, (float)curve.LinearRadius);
            material.SetFloat(WarpLog2ViewScaleId, (float)curve.Log2ViewScale);

            material.SetPass(0);
            // 頂点バッファは複製しない。頂点数を2倍にするだけで、シェーダー側が偶奇で
            // standard/radialを切り替える（GPU側の負担はほぼゼロ）。
            Graphics.DrawProceduralNow(MeshTopology.Lines, mesh.vertexCount * 2);
        }

        // ── Shading プロキシ ──────────────────────────────────────────────

        /// <summary>
        /// Standard=Shading 用のプロキシを更新します（Radial側は呼ばれません。
        /// GPUが描く実物そのものがRadial表示のためプロキシを作らない設計です）。
        /// </summary>
        /// <remarks>
        /// Standard側は「ワープ前の本来の位置」＝元の Transform そのままなので、
        /// <b>元の Mesh をそのまま参照するだけ</b>で構築できます。頂点コピー・
        /// <c>RecalculateNormals</c>・内容ハッシュによる変更検知は一切不要です
        /// （元メッシュは既に正しい法線を持っており、参照するだけなら毎回同じ結果になるため、
        /// 「変わっていないか」を検出するコスト自体が要りません）。
        /// </remarks>
        private static void UpdateProxy(in ComparisonTarget target, MeshSide side)
        {
            var key = (target.Owner, side);

            Mesh mesh = target.OriginalMesh;
            if (mesh == null)
            {
                RemoveProxy(key);
                return;
            }

            if (!s_Proxies.TryGetValue(key, out GameObject proxy) || proxy == null)
            {
                proxy = new GameObject($"Omni Linear Reference {side} Proxy")
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                proxy.AddComponent<MeshFilter>();
                var proxyRenderer = proxy.AddComponent<MeshRenderer>();

                // このプロキシは比較表示専用で、実シーンの見た目（影・GI・反射）に一切
                // 寄与してはいけません。Game View での非表示は forceRenderingOff の
                // 毎フレームトグルに頼っていますが、それはカメラごとにスコープされない
                // 共有フラグで、影の計算には効きません。既定値のままだと MeshRenderer は
                // shadowCastingMode=On で生成されるため、このプロキシ自身が実オブジェクトの
                // 影と重なる影を落とします。恒久的に無効化して依存を断ちます。
                proxyRenderer.shadowCastingMode = ShadowCastingMode.Off;
                proxyRenderer.receiveShadows = false;
                proxyRenderer.lightProbeUsage = LightProbeUsage.Off;
                proxyRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

                s_ProxyRenderers.Add(proxyRenderer);
                s_Proxies[key] = proxy;
            }

            var meshFilter = proxy.GetComponent<MeshFilter>();
            if (meshFilter.sharedMesh != mesh)
            {
                meshFilter.sharedMesh = mesh;
            }

            if (proxy.TryGetComponent(out MeshRenderer existingRenderer))
            {
                existingRenderer.enabled = true;
            }

            // Standard側なのでワープ前＝元の Transform をそのまま使います。
            Matrix4x4 localToWorld = target.LocalToWorld;
            proxy.transform.SetPositionAndRotation(localToWorld.GetPosition(), localToWorld.rotation);
            proxy.transform.localScale = localToWorld.lossyScale;

            Material[] sourceMaterials = target.SourceMaterials;
            var proxyMaterials = new Material[sourceMaterials.Length];
            for (int i = 0; i < sourceMaterials.Length; i++)
            {
                proxyMaterials[i] = GetOrCreateProxyMaterial(sourceMaterials[i]);
            }

            proxy.GetComponent<MeshRenderer>().sharedMaterials = proxyMaterials;
        }

        /// <summary>
        /// プロキシ用の代替マテリアルを返します（元マテリアルごとに1回だけ生成）。
        /// </summary>
        /// <remarks>
        /// Radial シェーダーは登録済み Renderer 向けの GPU ワープを常に行うため、
        /// プロキシへそのまま使うと<b>すでに CPU でワープした頂点をもう一度ワープ</b>します。
        /// 代わりにプレーンな URP/Lit へ見た目に関わるプロパティだけをコピーします。
        /// </remarks>
        private static Material GetOrCreateProxyMaterial(Material source)
        {
            if (source == null)
            {
                return null;
            }

            if (s_ProxyMaterialCache.TryGetValue(source, out Material cached) && cached != null)
            {
                return cached;
            }

            s_ProxyShader ??= Shader.Find("Universal Render Pipeline/Lit");
            if (s_ProxyShader == null)
            {
                // URPプロジェクトである以上通常到達しませんが、防御的フォールバックとして
                // 元マテリアルをそのまま返します（見た目は壊れますが例外にはなりません）。
                return source;
            }

            var proxyMaterial = new Material(s_ProxyShader)
            {
                name = source.name + " (Omni Linear Reference Proxy)",
                hideFlags = HideFlags.HideAndDontSave
            };

            if (source.HasProperty("_BaseColor"))
            {
                proxyMaterial.SetColor("_BaseColor", source.GetColor("_BaseColor"));
            }

            // _BaseMap 本体だけでなく _BaseMap_ST（タイリング/オフセット）もコピーしないと、
            // チェック柄のようなテクスチャがタイリングされたマテリアルで比率が崩れます。
            if (source.HasProperty("_BaseMap"))
            {
                proxyMaterial.SetTexture("_BaseMap", source.GetTexture("_BaseMap"));
                proxyMaterial.SetTextureScale("_BaseMap", source.GetTextureScale("_BaseMap"));
                proxyMaterial.SetTextureOffset("_BaseMap", source.GetTextureOffset("_BaseMap"));
            }

            if (source.HasProperty("_Metallic"))
            {
                proxyMaterial.SetFloat("_Metallic", source.GetFloat("_Metallic"));
            }

            if (source.HasProperty("_Smoothness"))
            {
                proxyMaterial.SetFloat("_Smoothness", source.GetFloat("_Smoothness"));
            }

            s_ProxyMaterialCache[source] = proxyMaterial;
            return proxyMaterial;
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
                if (proxy != null)
                {
                    if (proxy.TryGetComponent<Renderer>(out var r))
                    {
                        s_ProxyRenderers.Remove(r);
                    }

                    UnityEngine.Object.DestroyImmediate(proxy);
                }
            }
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
                if (pair.Value != null)
                {
                    UnityEngine.Object.DestroyImmediate(pair.Value);
                }
            }

            s_Proxies.Clear();
            s_ProxyRenderers.Clear();
            s_CameraHiddenProxies.Clear();

            // これらはプロキシ描画中だけ必要な一時データです。放置するとシーン切り替えや
            // 多数オブジェクト表示で無制限に増加します。
            s_MeshCache.Clear();
            DestroyPreviewMaterials(s_ProxyMaterialCache);
            DestroyPreviewMaterials(s_RadialPreviewMaterialCache);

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

        /// <summary>
        /// 即時Shading用に生成した非永続マテリアルを破棄します。
        /// </summary>
        private static void DestroyPreviewMaterials(Dictionary<Material, Material> cache)
        {
            foreach (Material material in cache.Values)
            {
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }
            }

            cache.Clear();
        }

        // ── Scene View 専用の隠蔽 ─────────────────────────────────────────

        /// <summary>
        /// 実物を Scene View から隠すか戻すかを、いまの表示設定に合わせます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>実物の GPU 描画そのものが Radial 表示</b>なので、<c>Radial = Shading</c> の
        /// ときは実物をそのまま見せます。<c>Wireframe</c> / <c>None</c> のときは実物を隠し、
        /// オーバーレイの線だけ（あるいは何も）出します。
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

            IReadOnlyList<Renderer> targets = RadialGlobalRenderSystem.Targets;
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
        [MenuItem("Tools/Omni/Scene View の隠蔽を全て解除")]
        private static void ForceShowAllHiddenTargets()
        {
            int shown = 0;

            IReadOnlyList<Renderer> targets = RadialGlobalRenderSystem.Targets;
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

            Debug.Log(
                $"[Omni] Scene View の隠蔽を解除しました（対象 {shown} 件）。" +
                "これでも表示されない場合は、Scene View 可視性ツールバーの Show All を試してください。");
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
                    s_CameraHiddenProxies[i].forceRenderingOff = false;
                }
            }

            s_CameraHiddenProxies.Clear();
        }

        // ── メッシュキャッシュ ────────────────────────────────────────────

        private static (Vector3[] Vertices, int[] Triangles, Vector2[] Uvs) GetOrCacheMeshData(Mesh mesh)
        {
            if (!s_MeshCache.TryGetValue(mesh, out var cached))
            {
                // uv は未設定のメッシュでは長さ0の配列が返ります。プロキシ側で頂点数と
                // 一致するときだけ使うので、ここでは素通しで構いません。
                cached = (mesh.vertices, mesh.triangles, mesh.uv);
                s_MeshCache[mesh] = cached;
            }

            return cached;
        }
    }
}
