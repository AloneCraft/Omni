using System;
using System.Collections.Generic;
using Omni.Core;
using Omni.Editor.Diagnostics;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using Omni;
using Omni.Localization;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Viewport
{
    /// <summary>
    /// GameObject／Component選択のシルエット輪郭（Unity標準のオレンジ輪郭の置き換え）を、
    /// Near/Far Clip Planeと無関係な画面座標描画で出します。Entity Proxyなどの
    /// 非GameObject選択はUnity標準のSelection Passへ委ねます。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>なぜ自前で描くのか。</b>Unity標準の選択アウトラインはこのプロジェクトの描画経路の
    /// 外側（Editor内部機構）で動くため、実カメラのfar clip planeを超えた対象では消えます。
    /// かつては <c>camera.farClipPlane</c> を選択対象まで引き伸ばして延命していましたが、
    /// 深度バッファが破綻しない上限（1e6 m）で頭打ちになり、Omniの扱う 1e29 m には遠く
    /// 届きませんでした。対数表示では別の理由（Editor内部機構がワープを知らない懸念）で
    /// <c>AnnotationUtility.showSelectionOutline</c> ごと落としていたため、そもそも出ません。
    /// </para>
    /// <para>
    /// <b>なぜ無制限になるのか。</b>描画を3Dの <c>Handles</c> ではなくGUI座標へ落とすためです。
    /// <see cref="OmniEditorSpatialBoundary.TryProjectCameraRelativePoint"/> は同次座標wだけを
    /// 検査してz方向のclip範囲を見ないので、どれだけ遠い点でも画面内なら線が出ます。
    /// 無限グリッド線と同じ仕組みです。
    /// </para>
    /// <para>
    /// <b>なぜカメラ相対のLogical差分で組むのか。</b>「巨大な物体でも離れていれば形は計算できる」の
    /// 成立条件がそこだからです。1e29 m の位置をfloatの絶対ワールド座標で表すと量子化幅が
    /// 1e21 m になり、直径 5e11 m の球は全頂点が同一点へ潰れます。LogicalTransform対象は
    /// 論理固定小数点の厳密差（<see cref="Omni.Logical.Position3.TryDifference"/>）と論理基底を
    /// 使います。通常Transform対象はUnity Transformの位置をLogical化し、同じカメラ相対
    /// 経路へ載せます。どちらも<see cref="Renderer.bounds"/>は使いません。
    /// </para>
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniSelectionOutline
    {
        /// <summary>輪郭線の太さ（GUIピクセル）。</summary>
        private const float OutlineWidth = 2.0f;

        /// <summary>選択オレンジと識別できるホバー輪郭色です。</summary>
        internal static readonly Color HoverOutlineColor = new(0.0f, 1.0f, 1.0f, 1.0f);

        /// <summary>環境設定の色が使えないときの既定色（Unity標準の選択オレンジと同じ色相）。</summary>
        private static readonly Color DefaultOutlineColor = new(1.0f, 0.4f, 0.0f, 1.0f);
        private const int HighDensityVertexLimit = 20000;
        private const int MaxVerticesPerObject = 20000;


        /// <summary>
        /// CPU頂点処理の予算。<c>LogicalLinearReferenceMeshRenderer</c> の同名定数と同じ値・
        /// 同じ意味です（1フレームで論理差分から描画頂点を生成する上限）。
        /// </summary>
        private const int MaxVerticesPerFrame = 150000;

        private static readonly HashSet<GameObject> VertexLimitWarned = new();


        private static readonly List<float3> Mapped = new();
        private static readonly List<bool> Valid = new();
        private static readonly List<Vector2> Projected = new();
        private static readonly List<MeshFilter> SelectedMeshFilters = new();
        // GetComponentsInChildren(bool, List<T>)は呼び出しごとにリストをClearするため、複数選択
        // GameObjectを直接SelectedMeshFiltersへ順に流し込むと最後の1体分しか残りません
        // （RefreshSelectionCache参照）。1体分だけを受け取る使い捨てスクラッチです。
        private static readonly List<MeshFilter> SelectionScratchMeshFilters = new();
        private static readonly Dictionary<MeshFilter, bool> SelectionSkipCache = new();
        private static int s_SelectionCacheRevision;

        private static bool[] s_TriangleFacing = new bool[64];
        private static bool[] s_TriangleFacingValid = new bool[64];

        static OmniSelectionOutline()
        {
            Selection.selectionChanged += RefreshSelectionCache;
            EditorApplication.hierarchyChanged += RefreshSelectionCache;
            AssemblyReloadEvents.beforeAssemblyReload += ClearCaches;
            EditorApplication.playModeStateChanged += _ => RefreshSelectionCache();
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened +=
                (_, _) => RefreshSelectionCache();
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosed +=
                _ => RefreshSelectionCache();
            RefreshSelectionCache();
        }

        internal static IReadOnlyList<MeshFilter> SelectedMeshFiltersForDrawing =>
            SelectedMeshFilters;

        /// <summary>
        /// 選択輪郭対象を再収集した回数です。通常のRepaintがScene走査を再発させないことを
        /// EditModeテストで固定するためだけに公開します。
        /// </summary>
        internal static int SelectionCacheRevisionForTesting => s_SelectionCacheRevision;

        /// <summary>現在の選択に対するグローバルな輪郭描画経路です。</summary>
        internal static OmniSelectionOutlineRoute CurrentRoute =>
            OmniSelectionOutlineOwnership.CurrentRoute;

        /// <summary>最後に更新した選択経路がUnity標準輪郭の抑止を必要とするかを返します。</summary>
        internal static bool ShouldSuppressNativeOutline =>
            OmniSelectionOutlineOwnership.ShouldSuppressNativeOutline;

        /// <summary>
        /// 現在の選択から描画経路を更新し、Unity標準輪郭を抑止すべきかを返します。
        /// </summary>
        /// <remarks>
        /// <c>AnnotationUtility.showSelectionOutline</c>は全Scene Viewで共有されるため、
        /// Scene View列挙の前に一度だけ呼び、既存の退避・復元処理へ結果を渡します。
        /// </remarks>
        internal static bool RefreshOwnershipAndShouldSuppressNativeOutline()
        {
            return OmniSelectionOutlineOwnership.RefreshFromSelection() ==
                OmniSelectionOutlineRoute.OmniCustom;
        }

        internal static void RefreshSelectionCacheForTesting()
        {
            RefreshSelectionCache();
        }

        /// <summary>
        /// このScene Viewの選択輪郭を描きます。Repaint以外では何もしません。
        /// </summary>
        /// <remarks>
        /// <see cref="SceneView.duringSceneGui"/> を自前で購読せず
        /// <see cref="OmniEditorSpatialBoundary"/> から呼ばれるのは、静的コンストラクタの
        /// 初期化順に依存して描画順が不定になるのを避けるためです（
        /// <c>OrthoLogGridRenderer</c> が同じ理由で <c>OrthoSceneViewDriver</c> へ順序を
        /// 委ねているのと同じ判断）。グリッドの後に呼べば輪郭が必ず上に乗ります。
        /// </remarks>
        internal static void Draw(SceneView sceneView, OmniViewState state)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint ||
                sceneView == null || sceneView.camera == null)
            {
                return;
            }

            // Entity Proxyや混合選択ではUnity標準Selection Passが唯一の所有者です。
            // 自前輪郭を重ねるとGameObjectだけが二重線になるため、全体を描きません。
            if (!OmniSelectionOutlineOwnership.ShouldDrawCustomOutline)
            {
                return;
            }

            // 比較表示では LogicalLinearReferenceMeshRenderer が Standard/Radial 両方の
            // シルエット輪郭を既に描いています。ここで描くと二重になります。
            if (state != null && state.IsRadialSceneViewActive &&
                !state.ExploreFromSceneView)
            {
                HighDensitySelectionOutline.Draw(sceneView, state);
                return;
            }

            if (SelectedMeshFilters.Count == 0)
            {
                return;
            }

            // IsSelfCenteredRadialSceneViewActiveがOverlayHiddenを最優先で見ます。非表示中は
            // 画面がUnity標準描画のため、輪郭も未ワープ座標で描きます（RadialGlobalEditorDriver.
            // ResolveDriverの自己中心分岐と同じゲート）。
            bool radial = state != null && state.IsSelfCenteredRadialSceneViewActive;
            if (!TryResolveCameraPosition(
                    sceneView,state,radial,out Omni.Logical.Position3 cameraPosition))
            {
                return;
            }

            RadialSettings curve = radial ? ResolveCurve(state) : RadialSettings.Default;
            var guiRect = new Rect(
                0.0f, 0.0f, sceneView.camera.pixelWidth, sceneView.camera.pixelHeight);
            Color color = ResolveOutlineColor(SceneView.selectedOutlineColor);

            int budget = MaxVerticesPerFrame;
            int segmentCount = 0;
            bool projectable = false;
            OmniSceneHover.TryGetTarget(sceneView, out GameObject hoverTarget);
            s_LastMissingOutlineReason = string.Empty;
            Handles.BeginGUI();
            try
            {
                for (int i = 0; i < SelectedMeshFilters.Count; i++)
                {
                    MeshFilter filter = SelectedMeshFilters[i];
                    if (ShouldSkipTarget(filter) ||
                        (hoverTarget != null && filter != null &&
                         filter.gameObject == hoverTarget))
                    {
                        continue;
                    }

                    segmentCount += DrawTarget(
                        sceneView, guiRect, filter, cameraPosition, curve, radial, color,
                        ref budget, ref projectable);
                }
            }
            finally
            {
                Handles.EndGUI();
            }

            segmentCount += HighDensitySelectionOutline.Draw(sceneView, state, ref projectable);
            OmniInvariantMonitor.NotifySelectionOutlinePresented(
                Selection.activeGameObject, segmentCount, highDensity: false, projectable,
                s_LastMissingOutlineReason);
        }

        /// <summary>
        /// ポインター直下の単一Rendererへ、選択状態を変更せずシアン輪郭を描きます。
        /// </summary>
        internal static void DrawHover(
            SceneView sceneView,
            OmniViewState state,
            GameObject target)
        {
            OmniHoverOutlineRenderer.Draw(sceneView, state, target, HoverOutlineColor);
        }

        /// <summary>
        /// 直前の輪郭描画で、投影可能なのに線分が0本になった理由です（不変条件ログの診断用）。
        /// </summary>
        private static string s_LastMissingOutlineReason = string.Empty;

        /// <summary>
        /// 直前の頂点投影で、カメラ前方へ投影できた頂点が1つでもあるかを返します。
        /// </summary>
        /// <remarks>
        /// 全頂点がカメラ背後・投影範囲外なら輪郭が0本なのは正しい結果です。
        /// 選択輪郭の不変条件監視へ「描けるはずだったか」を伝えるために使います。
        /// </remarks>
        internal static bool AnyProjectedVertex(List<bool> valid)
        {
            for (int i = 0; i < valid.Count; i++)
            {
                if (valid[i])
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>選択した親自身と有効な子にある通常MeshFilterを列挙します。</summary>
        internal static MeshFilter[] GetSelectionMeshFilters(GameObject selected)
        {
            if (selected==null)
            {
                return Array.Empty<MeshFilter>();
            }

            return selected.GetComponentsInChildren<MeshFilter>();
        }

        /// <summary>
        /// この対象を選択輪郭の描画から除外すべきかを返します。
        /// </summary>
        /// <remarks>
        /// TextMeshProが生成するメッシュは文字ごとに独立した四角ポリゴンで、頂点を共有しません。
        /// 「隣接三角形が1つしかない辺は境界＝輪郭」という判定が文字の全辺に当たってしまい、
        /// 文字数ぶんのバラバラな四角として描かれます（実機確認で判明。ビルボードでカメラを
        /// 向くかどうかとは無関係）。<see cref="SphereLabelBillboard"/>はこのプロジェクトで
        /// カメラ追従ラベルを示す既存のマーカーコンポーネントなので、これを目印に除外します。
        /// </remarks>
        internal static bool ShouldSkipTarget(MeshFilter filter)
        {
            if (filter == null)
            {
                return false;
            }

            // 高密度MeshはHighDensitySelectionOutlineが簡略メッシュへ委譲します。
            // 通常経路で元の数十万頂点を走査すると、輪郭が二重に描かれるだけでなく
            // Scene ViewのRepaintを長時間占有して選択操作を阻害します。従来の頂点数超過
            // 警告は出さず、委譲先が同じSceneView論理コンテキストで描画します。
            if (filter.sharedMesh != null &&
                filter.sharedMesh.vertexCount > HighDensityVertexLimit)
            {
                return true;
            }

            // Omni.Editor は既定Assembly-CSharpを参照できないため、サンプル側の型へ
            // コンパイル時依存を作らず、既存マーカーの実型名だけを確認します。
            if (SelectionSkipCache.TryGetValue(filter, out bool cached))
            {
                return cached;
            }

            MonoBehaviour[] behaviours = filter.GetComponents<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour behaviour = behaviours[i];
                if (behaviour != null && behaviour.GetType().Name == "SphereLabelBillboard")
                {
                    SelectionSkipCache[filter] = true;
                    return true;
                }
            }

            SelectionSkipCache[filter] = false;
            return false;
        }

        /// <summary>
        /// 1オブジェクト分のシルエット輪郭を描きます。
        /// </summary>
        private static int DrawTarget(
            SceneView sceneView,
            Rect guiRect,
            MeshFilter filter,
            in Omni.Logical.Position3 cameraPosition,
            in RadialSettings curve,
            bool radial,
            Color color,
            ref int budget,
            ref bool projectable)
        {
            if (filter == null || budget <= 0 || !IsVisible(filter) ||
                !TryGetMeshData(filter, out Mesh mesh, out Vector3[] vertices, out int[] triangles))
            {
                return 0;
            }

            budget -= vertices.Length;
            Renderer renderer=filter.GetComponent<Renderer>();
            Omni.Logical.SceneViewRenderContext context=
                Omni.Logical.SceneViewViewportController.GetLastRenderedContext(sceneView.camera);
            if(renderer==null||
                (!Omni.Logical.RenderPose.TryResolve(filter.transform,out Omni.Logical.RenderPose pose)&&
                 !RadialGlobalRenderSystem.TryResolveRenderPose(
                     renderer,sceneView.camera,in context,out pose))||
                !TryFillCameraRelativeVertices(
                    in pose,cameraPosition,curve,radial,vertices,Mapped,Valid,context))
            {
                // 姿勢や頂点変換の失敗は、見えるはずの輪郭を失った本物の破れとして監視へ残します。
                projectable=true;
                s_LastMissingOutlineReason="pose-or-vertex-transform-failed";
                return 0;
            }

            ProjectVertices(sceneView.camera, guiRect);
            bool anyProjected=AnyProjectedVertex(Valid);
            if(anyProjected)
            {
                projectable=true;
            }

            SilhouetteEdge[] edges =
                MeshSilhouetteEdgeCache.GetOrCache(mesh, vertices, triangles);
            FillTriangleFacing(triangles);

            int segmentCount = 0;
            for (int i = 0; i < edges.Length; i++)
            {
                SilhouetteEdge edge = edges[i];
                if (!Valid[edge.VertexA] || !Valid[edge.VertexB])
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

                OmniEditorSpatialBoundary.DrawGuiLineSegment(
                    guiRect, Projected[edge.VertexA], Projected[edge.VertexB], color, OutlineWidth);
                segmentCount++;
            }

            if (segmentCount == 0 && anyProjected &&
                TryGetProjectedBounds(Projected, Valid, out Rect projectedBounds))
            {
                // カメラが閉メッシュ内にある場合や、投影後の隣接面がすべて同じ向きに
                // なる場合は厳密なシルエット辺が0本になります。投影可能な選択対象の
                // 輪郭を完全に失わないよう、高密度経路と同じく画面外接矩形へ落とします。
                DrawProjectedBounds(guiRect, projectedBounds, color);
                segmentCount = 4;
            }
            else if(segmentCount==0&&anyProjected)
            {
                s_LastMissingOutlineReason=
                    $"projected-but-no-silhouette-edge(vertices={vertices.Length}, edges={edges.Length})";
            }

            return segmentCount;
        }

        internal static bool TryGetProjectedBounds(
            IReadOnlyList<Vector2> projected,
            IReadOnlyList<bool> valid,
            out Rect bounds)
        {
            bounds = default;
            if (projected == null || valid == null)
            {
                return false;
            }

            float minX = float.PositiveInfinity;
            float minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;
            float maxY = float.NegativeInfinity;
            bool any = false;
            int count = Mathf.Min(projected.Count, valid.Count);
            for (int i = 0; i < count; i++)
            {
                if (!valid[i])
                {
                    continue;
                }

                Vector2 point = projected[i];
                if (!float.IsFinite(point.x) || !float.IsFinite(point.y))
                {
                    continue;
                }

                any = true;
                minX = Mathf.Min(minX, point.x);
                minY = Mathf.Min(minY, point.y);
                maxX = Mathf.Max(maxX, point.x);
                maxY = Mathf.Max(maxY, point.y);
            }

            if (!any || maxX <= minX || maxY <= minY)
            {
                return false;
            }

            bounds = Rect.MinMaxRect(minX, minY, maxX, maxY);
            return true;
        }

        private static void DrawProjectedBounds(Rect guiRect, Rect bounds, Color color)
        {
            Vector2 topLeft = new(bounds.xMin, bounds.yMin);
            Vector2 topRight = new(bounds.xMax, bounds.yMin);
            Vector2 bottomRight = new(bounds.xMax, bounds.yMax);
            Vector2 bottomLeft = new(bounds.xMin, bounds.yMax);
            OmniEditorSpatialBoundary.DrawGuiLineSegment(
                guiRect, topLeft, topRight, color, OutlineWidth);
            OmniEditorSpatialBoundary.DrawGuiLineSegment(
                guiRect, topRight, bottomRight, color, OutlineWidth);
            OmniEditorSpatialBoundary.DrawGuiLineSegment(
                guiRect, bottomRight, bottomLeft, color, OutlineWidth);
            OmniEditorSpatialBoundary.DrawGuiLineSegment(
                guiRect, bottomLeft, topLeft, color, OutlineWidth);
        }

        /// <summary>
        /// 環境設定の選択色を、線として実際に見える色へ整えます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>アルファをそのまま使ってはいけません。</b>
        /// <see cref="SceneView.selectedOutlineColor"/> のアルファは Unity 内部では
        /// 「輪郭の内側を塗る不透明度」として使われ、線そのものは不透明に描かれます。
        /// 既定値は <c>RGBA(1, 0.4, 0, 0)</c> ＝ <b>アルファ 0</b> なので、線色へ直接渡すと
        /// 完全に透明になり 1 ピクセルも見えません（実際にこれで「輪郭が出ない」状態になり、
        /// 287 本の線を正しい画面座標へ描いているのに何も表示されませんでした）。
        /// </para>
        /// <para>
        /// 色相は環境設定を尊重し、アルファだけ不透明へ引き上げます。色が実質無彩色（未設定）
        /// のときだけ Unity 既定のオレンジへ落とします。
        /// </para>
        /// </remarks>
        internal static Color ResolveOutlineColor(Color preference)
        {
            Color color = preference;
            if (!(color.a > 0.0f))
            {
                color.a = 1.0f;
            }

            if (!(color.r + color.g + color.b > 0.0f))
            {
                color = DefaultOutlineColor;
            }

            return color;
        }

        // ── 頂点 ──────────────────────────────────────────────────────────

        /// <summary>
        /// メッシュ頂点を「ワープ後のカメラ相対float」へ変換して
        /// <paramref name="mapped"/>／<paramref name="valid"/> へ詰めます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 位置は論理固定小数点の厳密差から、スケールと回転は
        /// <see cref="Omni.Logical.Transform"/> の論理Basisから作ります。GPU用の
        /// 仮数・指数packetへ変換してからfloatローカル頂点を掛けるため、表面頂点を
        /// Logicalの固定小数点へ再量子化しません。
        /// </para>
        /// <para>
        /// 論理値を持たない通常オブジェクトは、Unity Transformの位置を論理位置へ変換して
        /// 同じ差分経路に載せます。スケールだけは <c>lossyScale</c>（float）になりますが、
        /// 相対誤差は 1e-7 程度で輪郭の見た目には現れません。
        /// </para>
        /// </remarks>
        internal static bool TryFillCameraRelativeVertices(
            GameObject target,
            in Omni.Logical.Position3 cameraPosition,
            in RadialSettings curve,
            bool radial,
            Vector3[] localVertices,
            List<float3> mapped,
            List<bool> valid,
            Omni.Logical.SceneViewRenderContext context = default)
        {
            mapped.Clear();
            valid.Clear();
            if (target == null || localVertices == null)
            {
                return false;
            }

            if(!Omni.Logical.RenderPose.TryResolve(target.transform,out Omni.Logical.RenderPose pose))
            {
                return false;
            }

            return TryFillCameraRelativeVertices(
                in pose,cameraPosition,curve,radial,localVertices,mapped,valid,context);
        }

        internal static bool TryFillCameraRelativeVertices(
            in Omni.Logical.RenderPose pose,
            in Omni.Logical.Position3 cameraPosition,
            in RadialSettings curve,
            bool radial,
            Vector3[] localVertices,
            List<float3> mapped,
            List<bool> valid,
            Omni.Logical.SceneViewRenderContext context = default)
        {
            mapped.Clear();
            valid.Clear();
            if (localVertices == null ||
                !Omni.Rendering.Radial.DrawTransform.TryCreate(
                    cameraPosition, in pose,
                    out Omni.Rendering.Radial.DrawTransform drawTransform))
            {
                return false;
            }

            for (int i = 0; i < localVertices.Length; i++)
            {
                Vector3 local = localVertices[i];
                if (!drawTransform.TryComposeLocalPoint(
                        new float3(local.x, local.y, local.z),
                        out float3 relativeMantissa,
                        out float relativeExponent))
                {
                    mapped.Add(float3.zero);
                    valid.Add(false);
                    continue;
                }

                if (!radial)
                {
                    float3 displayRelative =
                        relativeMantissa * math.exp2(relativeExponent);
                    bool displayable = math.all(math.isfinite(displayRelative));
                    mapped.Add(displayable ? displayRelative : float3.zero);
                    valid.Add(displayable);
                    continue;
                }

                // GPU本体と同じ仮数・指数のままRadial写像し、Mesh表面をLogicalの
                // 最小量子へ丸めません。直径1量子でも半径0.5量子の頂点を保持します。
                // 描画時に凍結したEye残差を写像前に引き、本体と輪郭の量子境界を一致させます。
                float3 warped = float3.zero;
                bool mappedOk = context.TrySubtractEyePresentationResidual(ref relativeMantissa, ref relativeExponent) &&
                    curve.TryMapRelativeExponent(
                    relativeMantissa, relativeExponent, out warped);
                mapped.Add(mappedOk ? warped : float3.zero);
                valid.Add(mappedOk);
            }

            return true;
        }
        private static void ProjectVertices(Camera camera, Rect guiRect)
        {
            Projected.Clear();
            for (int i = 0; i < Mapped.Count; i++)
            {
                if (!Valid[i] ||
                    !OmniEditorSpatialBoundary.TryProjectCameraRelativePoint(
                        camera, guiRect, Mapped[i], out Vector2 gui, out float _))
                {
                    Valid[i] = false;
                    Projected.Add(Vector2.zero);
                    continue;
                }

                Projected.Add(gui);
            }
        }

        // ── 表裏判定 ──────────────────────────────────────────────────────

        /// <summary>
        /// 三角形ごとの表裏を1回だけ求めます。
        /// </summary>
        /// <remarks>
        /// 判定は<b>ワープ後のカメラ相対座標</b>で行います。ワープ前の形で判定すると、圧縮された
        /// 見た目と輪郭が食い違うためです。カメラ相対空間では視点が原点なので、面法線と
        /// 「頂点から視点へ向かうベクトル」の内積の符号がそのまま表裏になります。
        /// </remarks>
        private static void FillTriangleFacing(int[] triangles)
        {
            int triangleCount = triangles.Length / 3;
            EnsureFacingBuffer(triangleCount);
            for (int t = 0; t < triangleCount; t++)
            {
                s_TriangleFacingValid[t] = TryIsTriangleFacingViewer(t, triangles, out bool facing);
                s_TriangleFacing[t] = facing;
            }
        }

        private static bool TryIsTriangleFacingViewer(int triangle, int[] triangles, out bool facing)
        {
            facing = false;
            int index = triangle * 3;
            int a = triangles[index];
            int b = triangles[index + 1];
            int c = triangles[index + 2];
            if (!Valid[a] || !Valid[b] || !Valid[c])
            {
                return false;
            }

            float3 pa = Mapped[a];
            float3 normal = math.cross(Mapped[b] - pa, Mapped[c] - pa);
            float towardViewer = math.dot(normal, -pa);
            if (!float.IsFinite(towardViewer))
            {
                return false;
            }

            facing = towardViewer > 0f;
            return true;
        }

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

        // ── 解決 ──────────────────────────────────────────────────────────

        private static bool TryResolveCameraPosition(
            SceneView sceneView, OmniViewState state, bool radial,
            out Omni.Logical.Position3 cameraPosition)
        {
            if (!radial)
            {
                return OmniEditorSpatialBoundary.TryResolveGridCameraPosition(
                    sceneView, out cameraPosition);
            }

            Omni.Logical.SceneViewRenderContext context =
                Omni.Logical.SceneViewViewportController.GetLastRenderedContext(sceneView.camera);
            return OmniEditorSpatialBoundary.TryResolveRadialCameraPosition(
                sceneView,state,context,out cameraPosition);
        }

        /// <summary>
        /// 対数表示のカーブを、GPUが実際に使ったものと同じ値で解決します。
        /// </summary>
        /// <remarks>
        /// 隠しアンカー実体から読むのは、<see cref="RadialGlobalEditorAnchor.Update"/> が
        /// <c>ApplyTo</c> の後に <c>OmniEditorSettings</c> の論理Near/Farで上書きしており、
        /// それが <c>Log2ViewScale</c>（＝カーブの入力倍率M）に効いているためです。
        /// <c>LogicalWarpCameraSelection.ResolveSceneViewCurve</c> はその上書き前の値なので、
        /// そちらを使うと輪郭が実際の描画から系統的にずれます。
        /// アンカーは描画時に作られるため、最初の1フレームだけフォールバックします。
        /// </remarks>
        private static RadialSettings ResolveCurve(OmniViewState state)
        {
            return Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(state);
        }

        // ── メッシュ ──────────────────────────────────────────────────────

        /// <summary>
        /// 非表示のオブジェクトには輪郭を描きません（Unity標準の輪郭と同じ挙動）。
        /// </summary>
        /// <remarks>
        /// <c>Renderer.forceRenderingOff</c> も見ます。Omniのシェルカリングや比較表示は
        /// これで実物を隠すため、見えていない対象に輪郭だけが残るのを防ぎます。
        /// </remarks>
        private static bool IsVisible(MeshFilter filter)
        {
            if (!filter.gameObject.activeInHierarchy)
            {
                return false;
            }

            if(!filter.TryGetComponent(out Renderer renderer))
            {
                return true;
            }

            if(Omni.Logical.RenderProxyRegistry.TryGetLastResult(
                    renderer,out Omni.Logical.PhysicalSafetyResult safety)&&!safety.IsSafe)
            {
                return renderer.enabled;
            }

            return renderer.enabled &&
                (!renderer.forceRenderingOff ||
                 RadialRendererSuppressionRegistry.IsPersistentlySuppressed(renderer));
        }

        /// <summary>BRG所有を含む輪郭可視性契約をテストへ公開します。</summary>
        internal static bool IsVisibleForTesting(MeshFilter filter) => IsVisible(filter);

        private static bool TryGetMeshData(
            MeshFilter filter, out Mesh mesh, out Vector3[] vertices, out int[] triangles)
        {
            vertices = null;
            triangles = null;
            mesh = filter.sharedMesh;
            if (mesh == null || mesh.vertexCount == 0)
            {
                return false;
            }

            // 頂点配列のキャッシュは OmniMeshDataCache へ集約しています。
            return OmniMeshDataCache.TryGetData(mesh, out vertices, out triangles);
        }

        private static void WarnOnceAboutVertexLimit(GameObject owner, int vertexCount)
        {
            if (!VertexLimitWarned.Add(owner))
            {
                return;
            }

            Debug.LogWarning(
                OmniL10n.Tr(
                    "[Omni] '{0}' has {1} vertices, exceeding the limit of {2}, so it was excluded from " +
                    "the selection outline display (CPU-warping it every frame would freeze the Editor).",
                    owner.name, vertexCount, MaxVerticesPerObject),
                owner);
        }

        private static void ClearCaches()
        {
            // 辺トポロジーは MeshSilhouetteEdgeCache が、頂点配列は OmniMeshDataCache が、
            // それぞれ自分で同じ契機に捨てます。
            VertexLimitWarned.Clear();
            SelectionSkipCache.Clear();
            SelectedMeshFilters.Clear();
        }

        private static void RefreshSelectionCache()
        {
            s_SelectionCacheRevision++;
            SelectedMeshFilters.Clear();
            SelectionSkipCache.Clear();

            if (OmniSelectionOutlineOwnership.RefreshFromSelection() !=
                OmniSelectionOutlineRoute.OmniCustom)
            {
                SceneView.RepaintAll();
                return;
            }

            GameObject[] selected = Selection.gameObjects;
            for (int i = 0; i < selected.Length; i++)
            {
                GameObject gameObject = selected[i];
                if (gameObject != null)
                {
                    // 配列を返すoverloadは選択中の毎RepaintでGCを発生させます。List overloadは
                    // 呼び出しごとに渡したリストをClearするため、SelectedMeshFiltersへ直接
                    // 複数回流し込むと最後の1体分しか残りません。1体分をスクラッチで受け、
                    // ここでAddRangeして蓄積します。
                    gameObject.GetComponentsInChildren(false, SelectionScratchMeshFilters);
                    SelectedMeshFilters.AddRange(SelectionScratchMeshFilters);
                }
            }

            SceneView.RepaintAll();
        }

    }
}
