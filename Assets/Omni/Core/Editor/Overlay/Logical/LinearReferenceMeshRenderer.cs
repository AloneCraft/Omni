using Omni.Editor.Viewport;
using Omni.Editor.Overlay;
using System;
using System.Collections.Generic;
using System.Reflection;
using Omni.Core;
using Omni.Editor.Diagnostics;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using Omni;
using Omni.Localization;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Logical
{
    /// <summary>
    /// Standard/Radial 比較表示レンダラー（System A: GPU頂点ワープ専用）。
    /// <para>
    /// Standardはワープ前のLogical姿勢をScene View自身中心のRadial表示へ正規化した位置、
    /// Radialは選択したRadialCameraを中心にワープした後の位置です。
    /// Radial=Shadingは実物のURP GPU Litパス、両側のWireframe/Connection Wireは
    /// 同じLogical camera-relative packetによるGPU頂点ワープ、
    /// Standard=Shadingは元マテリアルのままScene View中心でワープするプロキシを
    /// URPの通常描画へ載せます。巨大・超遠方でも絶対float座標を参照表示の正本にしません。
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
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Overlay", sourceAssembly: null, sourceClassName: "LogicalLinearReferenceMeshRenderer")]
    internal static class LinearReferenceMeshRenderer
    {
        private enum MeshSide { Standard, Radial }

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
            public global::UnityEngine.Vector3 Position;
            public global::UnityEngine.Quaternion Rotation;
            public global::UnityEngine.Vector3 UnityLocalScale;
            public Omni.Logical.Transform Logical;
            public Omni.Logical.Vector3 StartLocalPosition;
            public Omni.Logical.Quaternion StartLocalRotation;
            public Omni.Logical.Vector3 StartLocalScale;
            public Omni.Logical.Position3 WorldPosition;
            public Omni.Logical.Quaternion WorldRotation;
            public Omni.Logical.Vector3 WorldScale;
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

            internal bool GizmoBecameNearest =>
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
            public readonly Omni.Logical.Vector3 Top;
            public readonly Omni.Logical.Vector3 Right;
            public readonly Omni.Logical.Vector3 Bottom;
            public readonly Omni.Logical.Vector3 Left;

            public SelfCenteredSelectionFrustum(
                in Omni.Logical.Vector3 top, in Omni.Logical.Vector3 right,
                in Omni.Logical.Vector3 bottom, in Omni.Logical.Vector3 left)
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
            /// Standard Shading proxyへ照明・Probe・MaterialPropertyBlock状態を引き継ぐ元Renderer。
            /// TerrainはRendererを持たないためnullです。
            /// </summary>
            public readonly Renderer SourceRenderer;

            /// <summary>
            /// Shading プロキシのマテリアル源。<see cref="Renderer"/> ではなくマテリアル自体を
            /// 持つのは、Terrain が Renderer ではなく <see cref="Terrain.materialTemplate"/> で
            /// マテリアルを持つためです。
            /// </summary>
            public readonly Material[] SourceMaterials;

            public readonly global::UnityEngine.Vector3[] LocalVertices;
            public readonly int[] Triangles;

            public readonly Matrix4x4 LocalToWorld;

            /// <summary>
            /// 元の Mesh（Terrain は格子を一度だけ構築してキャッシュした Mesh）そのもの。
            /// Wireframe はこのMeshをidentity行列で即時描画し、Logical姿勢は有限packetから
            /// GPUで再構築します。Standard=ShadingのMeshFilterだけは元Transformを表示proxyへ
            /// 設定しますが、表示位置の正本はMPBへ書くLogical packetです。
            /// </summary>
            public readonly Mesh OriginalMesh;

            public ComparisonTarget(
                GameObject owner, Renderer sourceRenderer, Material[] sourceMaterials,
                global::UnityEngine.Vector3[] localVertices,
                int[] triangles, Matrix4x4 localToWorld, Mesh originalMesh)
            {
                Owner = owner;
                SourceRenderer = sourceRenderer;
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

        /// <summary>
        /// 比較用即時描画へ渡す、1カメラ・1対象の有限GPU packetです。
        /// Shading本体と同じ生成APIを使い、巨大な絶対float座標を含みません。
        /// </summary>
        private readonly struct ComparisonDrawPacket
        {
            public readonly RadialGlobalRenderSystem.WarpParameters Frame;
            public readonly Omni.Rendering.Radial.DrawTransform Transform;

            public ComparisonDrawPacket(
                in RadialGlobalRenderSystem.WarpParameters frame,
                in Omni.Rendering.Radial.DrawTransform transform)
            {
                Frame = frame;
                Transform = transform;
            }
        }

        /// <summary>比較用ShaderのpacketプロパティID一式です。</summary>
        private readonly struct ComparisonPacketPropertyIds
        {
            public readonly int Curve;
            public readonly int EyeRelative;
            public readonly int EyeRelativeExponent;
            public readonly int ViewRow0;
            public readonly int ViewRow1;
            public readonly int ViewRow2;
            public readonly int TransformRelative;
            public readonly int TransformExponents;
            public readonly int TransformBasisRow0;
            public readonly int TransformBasisRow1;
            public readonly int TransformBasisRow2;

            public ComparisonPacketPropertyIds(string prefix)
            {
                Curve = Shader.PropertyToID(prefix + "Curve");
                EyeRelative = Shader.PropertyToID(prefix + "EyeRelative");
                EyeRelativeExponent = Shader.PropertyToID(prefix + "EyeRelativeExponent");
                ViewRow0 = Shader.PropertyToID(prefix + "ViewRow0");
                ViewRow1 = Shader.PropertyToID(prefix + "ViewRow1");
                ViewRow2 = Shader.PropertyToID(prefix + "ViewRow2");
                TransformRelative = Shader.PropertyToID(prefix + "TransformRelative");
                TransformExponents = Shader.PropertyToID(prefix + "TransformExponents");
                TransformBasisRow0 = Shader.PropertyToID(prefix + "TransformBasisRow0");
                TransformBasisRow1 = Shader.PropertyToID(prefix + "TransformBasisRow1");
                TransformBasisRow2 = Shader.PropertyToID(prefix + "TransformBasisRow2");
            }
        }

        // ── 色 ────────────────────────────────────────────────────────────
        private static readonly Color StandardColor = new(0.3f, 0.6f, 1.0f, 0.8f);
        private static readonly Color RadialColor = new(1.0f, 0.6f, 0.2f, 0.9f);
        // 色の意味: 変形前は青、変形後は橙(ワイヤーフレーム・輪郭とも、選択中でも同じ系統の色のまま)。
        // 選択中のワイヤーフレームの合図は、色を変えず、同じ色の明るさの点滅だけです(2026-11-24、利用者の指摘:
        // 選択中の変形前が水色になり、青と水色のどちらが変形前か分からなかった)。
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

        // 比較表示のRepaint費用を段階別に測るProfiler markerです（診断専用）。
        /// <summary>Rendererの姿勢から導出する、安全な物理Boundsと論理姿勢です。</summary>
        private struct SafeBoundsValue
        {
            internal bool BoundsOk;
            internal Bounds Bounds;
            internal bool PoseValid;
            internal Omni.Logical.RenderPose Pose;
        }

        // 鍵の比較・破棄は共有キャッシュに任せ、ここは計算（姿勢→安全Bounds）だけを持ちます。
        // 計算はRendererのtransform・局所Bounds・物理安全域設定だけに依存する純関数です。
        private static readonly OmniRendererDerivedCache<SafeBoundsValue> s_SafeBoundsCache = new(
            ComputeSafeBoundsValue,
            static (a, b) => a.BoundsOk == b.BoundsOk && a.Bounds.Equals(b.Bounds) && a.PoseValid == b.PoseValid);

        // DrawComparisons 1回の間だけ有効な、比較用packetのフレーム共通部分です。
        // Camera・描画context・Radial中心・WarpParametersは対象ごとに変わらないのに、
        // 対象ごとに作り直すと対象数に比例して費用が掛かっていました。
        private struct PacketFrame
        {
            internal bool Valid;
            internal bool Ok;
            internal Omni.Logical.SceneViewRenderContext Context;
            internal RadialWarpSource Source;
            internal RadialGlobalRenderSystem.WarpParameters Frame;

            // 自己中心のRadial中心がcontext上のカメラ位置として解決できるときだけ有効です。
            internal bool HasCenter;
            internal Omni.Logical.Position3 Center;
        }

        /// <summary>
        /// 対象のDrawTransformを作ります。同じRepaintで解決済みの論理姿勢とRadial中心があれば、
        /// 姿勢の再解決・中心の再解決・basisの再符号化を省きます（結果は同じ入力から同じ値）。
        /// </summary>
        private static bool TryCreateTargetDrawTransform(
            in PacketFrame frameState,
            Camera camera,
            Renderer sourceRenderer,
            UnityEngine.Transform fallbackTransform,
            out Omni.Rendering.Radial.DrawTransform drawTransform)
        {
            if (s_InDrawComparisons && frameState.HasCenter && sourceRenderer != null &&
                TryGetCachedPose(sourceRenderer, out Omni.Logical.RenderPose cachedPose) &&
                RadialGlobalRenderSystem.TryGetRadialBasisResident(
                    sourceRenderer, in cachedPose,
                    out Omni.Rendering.Radial.BasisPacket basisPacket) &&
                Omni.Rendering.Radial.DrawTransform.TryCreate(
                    frameState.Center, in cachedPose, in basisPacket, out drawTransform))
            {
                return true;
            }

            return RadialGlobalRenderSystem.TryCreateCameraScopedRadialTransform(
                camera,
                in frameState.Source,
                in frameState.Context,
                fallbackTransform,
                out drawTransform);
        }

        private static readonly PacketFrame[] s_PacketFrames = new PacketFrame[3];
        private static bool s_InDrawComparisons;

        // 候補の可視判定で、どちらの側の位置を見るかです。描かない側の位置が視錐台に
        // 入っているかは表示に関係しないので、その側の判定（ワープ後の境界計算を含む）は省きます。
        private static bool s_CheckStandardSide = true;
        private static bool s_CheckRadialSide = true;
        private static int s_BudgetSkippedCount;
        private static int s_StandardProxiesThisFrame;

        // 1フレームに出すStandard Shadingプロキシの上限です。
        private const int MaxStandardProxies = 256;

        // Standard プロキシの描画範囲の半径（m）。Transform が Scene View から何百万 m 離れていても、視錐台カリングで落とさない大きさです。
        private const float ProxyCullingExtent = 1.0e9f;

        // 視錐台から外れたプロキシを破棄せず、この回数のRepaintだけ無効化して残します。
        // 視点を動かすたびに生成と破棄を繰り返すと、生成のたびにRadial対象の再収集が走り
        // 秒単位の停止になります（実測）。
        private const int ProxyGraceFrames = 600;
        private static int s_ProxyFrame;
        private static readonly Dictionary<(GameObject Object, MeshSide Side), int> s_ProxyLastTouched = new();
        private static readonly Dictionary<MeshRenderer, int> s_ProxySyncHash = new();

        internal static class ComparisonMarkers
        {
            internal static readonly Unity.Profiling.ProfilerMarker Draw = new("Omni.Comparison.Draw");
            internal static readonly Unity.Profiling.ProfilerMarker Targets = new("Omni.Comparison.Targets");
            internal static readonly Unity.Profiling.ProfilerMarker Candidates = new("Omni.Comparison.Candidates");
            internal static readonly Unity.Profiling.ProfilerMarker Loop = new("Omni.Comparison.Loop");
            internal static readonly Unity.Profiling.ProfilerMarker Resolve = new("Omni.Comparison.Resolve");
            internal static readonly Unity.Profiling.ProfilerMarker Proxy = new("Omni.Comparison.Proxy");
            internal static readonly Unity.Profiling.ProfilerMarker Buffers = new("Omni.Comparison.Buffers");
            internal static readonly Unity.Profiling.ProfilerMarker Wire = new("Omni.Comparison.Wire");
            internal static readonly Unity.Profiling.ProfilerMarker Prune = new("Omni.Comparison.Prune");
            internal static int ProxyCreated;
            internal static int ProxyDestroyed;
        }

        // ── 負荷の予算 ────────────────────────────────────────────────────
        // CPU で頂点をワープする処理（選択中の Shading 輪郭）の、1オブジェクトあたりの頂点数上限。
        // 超えるメッシュは一度だけ警告して、その輪郭だけを飛ばします（GPU で描く Wireframe・接続線は描きます）。
        private const int MaxVerticesPerObject = 20000;

        // 同じく CPU ワープの、1フレームの合計頂点数の上限。近い順に処理するので、打ち切られるのは
        // 遠くて小さく見える物の輪郭になります。
        private const int MaxVerticesPerFrame = 150000;

        // Connection Wire を描く対象数のソフトな上限です（GPU描画自体はほぼコスト0ですが、
        // 極端な対象数で半透明線が重なりすぎて画面が白飛びするのを避けます）。1本描くたびに
        // カウントしてWireframe/Shadingごと打ち切っていた旧CPU版と異なり、これは
        // Connection Wire単体のスキップ判定にのみ使います（DrawComparisonBuffers参照）。
        private const int MaxLines = 4096;

        // 接続線の意味は、変形前と変形後の対応を見つけることです。線が多すぎると対応が読めなくなるので
        // (CosmicScale では 1 フレームに 600 万本以上だった。2026-11-24、利用者の指摘)、
        // 1 つの物から引く線を少数に絞り、選択中の物には多めに、1 フレーム全体にも上限を掛けます。
        // 線は頂点番号を散らして選ぶので、物の全体に散らばります(ResolveConnectionSampleStride)。
        internal const int ConnectionLinesPerObject = 12;
        internal const int ConnectionLinesPerSelectedObject = 96;
        internal const int ConnectionLinesPerFrame = 1500;
        private static int s_ConnectionLinesThisFrame;
        private static readonly int ConnectionSampleId = Shader.PropertyToID("_ConnectionSample");

        /// <summary>
        /// 頂点が<paramref name="vertexCount"/>個の物から<paramref name="lineCount"/>本の線を引くとき、頂点番号を散らす歩幅を返します。
        /// 線 i は元の頂点 (i × 歩幅) % 頂点数 から引きます。歩幅は頂点数と互いに素な、頂点数の黄金比の近くの数なので、
        /// 同じ頂点を二度選ばず、番号の並び(輪・列)に偏らずに散らばります。線が頂点数以上なら全頂点を使うので 0 です。
        /// </summary>
        internal static int ResolveConnectionSampleStride(int vertexCount, int lineCount)
        {
            if (vertexCount <= lineCount || vertexCount < 2)
            {
                return 0;
            }

            int stride = Mathf.Max(1, Mathf.RoundToInt(vertexCount * 0.6180339887f));
            while (GreatestCommonDivisor(stride, vertexCount) != 1)
            {
                stride++;
            }

            return stride;
        }

        /// <summary>画面で半径この画素数ごとに、線を 1 本増やします(小さい物は 1 本で足ります)。</summary>
        internal const float ConnectionPixelsPerLine = 48.0f;

        /// <summary>
        /// 1 つの物から引く線の本数を、画面での大きさ(半径の画素数)から決めます。
        /// 遠い物は画面で点のように小さく、何本引いても同じ向きに重なるだけなので 1 本です。
        /// 画面で大きい物ほど、対応を見つける手がかりが要るので増やし、<paramref name="cap"/>までです。
        /// </summary>
        internal static int ResolveConnectionLineCount(float projectedRadiusPixels, int cap)
        {
            if (!(projectedRadiusPixels > 0.0f) || float.IsNaN(projectedRadiusPixels))
            {
                return 1;
            }

            float lines = 1.0f + (projectedRadiusPixels / ConnectionPixelsPerLine);
            return Mathf.Clamp(float.IsFinite(lines) ? (int)lines : cap, 1, Mathf.Max(1, cap));
        }

        /// <summary>
        /// 対象を Scene View の目から見たとき、外接球が画面で占める半径(画素数)の見積もりを返します。
        /// 目が球の内側のときは、画面の高さの半分です。求められないときは 0 です(本数は 1 本になります)。
        /// </summary>
        private static float EstimateProjectedRadiusPixels(in ComparisonTarget target, SceneView sceneView)
        {
            Camera view = sceneView != null ? sceneView.camera : null;
            if (view == null || view.orthographic || target.SourceRenderer == null ||
                !Omni.Logical.SceneViewViewportController.TryGetCameraPosition(sceneView, out Omni.Logical.Position3 eye) ||
                !TryGetRelativeSphere(target.SourceRenderer, in eye, out float3 relative, out float radius) ||
                !(radius > 0.0f))
            {
                return 0.0f;
            }

            float halfHeight = view.pixelHeight * 0.5f;
            float distance = SafeLength(relative);
            if (distance <= radius)
            {
                return halfHeight;
            }

            float tanHalfFov = Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float tanAngular = radius / Mathf.Sqrt((distance * distance) - (radius * radius));
            float pixels = tanAngular / Mathf.Max(tanHalfFov, 1.0e-6f) * halfHeight;
            return float.IsFinite(pixels) ? Mathf.Min(pixels, halfHeight) : halfHeight;
        }

        private static int GreatestCommonDivisor(int a, int b)
        {
            while (b != 0)
            {
                int rest = a % b;
                a = b;
                b = rest;
            }

            return a;
        }
        private static int s_ConnectionTargetsThisFrame;

        // Terrain 格子の1辺の分割数。頂点数は (N+1)^2 で、48 なら 2401 頂点。
        private const int TerrainSegments = 48;

        // ── キャッシュ ────────────────────────────────────────────────────
        private static readonly Plane[] s_FrustumPlanes = new Plane[6];

        private static readonly List<(float SqrDistance, Renderer Renderer, Terrain Terrain)>
            s_Candidates = new();

        // Legacy、BRG所有中のAuthoring正本、Terrainを一つの操作スナップショットへ統合し、
        // 描画・Picking・camera-scoped suppressionが同じ対象集合を使うようにします。
        private static readonly OmniComparisonTargetCatalog s_ComparisonTargets = new();

        // Terrain の格子は毎 SceneGUI で作り直すと重いので Terrain ごとに使い回します。
        // ハイトマップを編集しても Terrain 側の参照は変わらないため取り直せませんが、
        // これはデバッグ表示なので「地形を編集したらシーンを開き直す」で足ります。
        // Mesh はWireframeのidentity即時描画とStandard=Shadingのproxy/sharedMeshに共有し、
        // Logical姿勢は別途camera-relative packetから与えます。格子構築時（キャッシュミス時のみ）
        // に一度だけ組み立てます。
        private static readonly Dictionary<Terrain, (global::UnityEngine.Vector3[] Vertices, int[] Triangles, Mesh Mesh)>
            s_TerrainLatticeCache = new();

        // 覚えるのは頂点座標と三角形だけです。UV・法線・接線は一切要りません。Shading は
        // 元 Mesh をそのままプロキシの MeshFilter へ差すので Mesh 側の属性を使いますし、
        // ここの配列は選択中オブジェクトの補助輪郭、Wireframeのメッシュ参照、接続線の
        // StructuredBufferへ使われるためです。
        private static readonly Dictionary<Mesh, (global::UnityEngine.Vector3[] Vertices, int[] Triangles)>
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
        private static readonly List<global::UnityEngine.Vector3> s_StandardWorldBuffer = new();
        private static readonly List<global::UnityEngine.Vector3> s_RadialWorldBuffer = new();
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
        private static global::UnityEngine.Vector3[] s_LineSegmentBuffer = new global::UnityEngine.Vector3[64];

        // シルエット判定用。三角形ごとの「カメラ側を向いているか」と、その判定が可能だったか
        // （頂点が欠けていると判定不能）を、1フレーム・1対象ぶんだけ保持します。
        // 辺のループから引くので、三角形1つにつき1回で済みます。
        private static bool[] s_TriangleFacing = new bool[64];
        private static bool[] s_TriangleFacingValid = new bool[64];

        // プロキシの MeshRenderer。非 Scene View カメラで隠すために追跡します。
        private static readonly HashSet<Renderer> s_ProxyRenderers = new();
        private static readonly List<Renderer> s_CameraHiddenProxies = new();

        // Standard側プロキシへScene View自己中心の表示packetを書くためのMPBです。
        // SetPropertyBlockが値をRenderer側へコピーするため、対象間で1つを使い回せます。
        private static MaterialPropertyBlock s_StandardBlock;

        // Standard/Radial両側のWireframe用。Shadingと同じLogical camera-relative packetを
        // GPU頂点シェーダーへ渡すため、巨大な絶対float座標を経由しません。
        private static Material s_ComparisonWireMaterial;
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly ComparisonPacketPropertyIds s_ComparisonPacketIds =
            new("_Comparison");

        // Connection Wire用。RadialWireDebug.shaderと独立したシェーダー
        // （RadialConnectionWireDebug.shader）を使うため、マテリアルとバッファ束縛用の
        // プロパティIDを別に持ちます（GetConnectionWireMaterial/DrawConnectionWiresGpu参照）。
        private static Material s_ConnectionWireMaterial;
        private static readonly int PositionsId = Shader.PropertyToID("_Positions");
        private static readonly ComparisonPacketPropertyIds s_StandardPacketIds =
            new("_Standard");
        private static readonly ComparisonPacketPropertyIds s_RadialPacketIds =
            new("_Radial");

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
        internal const float MarqueeMinDragDistance = 5f;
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
        private static global::UnityEngine.Transform[] s_DragSnapshotTargets;
        private static global::UnityEngine.Vector3 s_DragStartPivot;
        private static Omni.Logical.Vector3 s_DragStartPivotRelative;

        // ドラッグ開始時のワープ後ピボット。移動ハンドルへはドラッグ中この凍結値を渡します
        // （DrawRadialMoveHandle の remarks 参照）。
        private static global::UnityEngine.Vector3 s_DragStartWarpedPivot;
        private static Omni.Logical.Position3 s_DragStartPosePivot;
        private static bool s_HasDragStartPivot;
        private static global::UnityEngine.Vector3 s_DragStartReferenceScale;
        private static int s_DragSnapshotControl = -1;

        // ── 実ギズモLayout診断 ───────────────────────────────────────────
        // 外部SendInputで見えているハンドルを掴むため、Layoutで確定した投影点だけを
        // 固定長structへ保存します。毎フレームのList、Renderer探索、Repaint要求は行いません。
        private static bool s_CurrentGizmoGeometryValid;
        private static EntityId s_CurrentGizmoSceneViewId;
        private static Tool s_CurrentGizmoTool;
        private static EntityId s_CurrentGizmoTargetEntityId;
        private static global::UnityEngine.Vector3 s_CurrentGizmoWarpedPivot;
        private static global::UnityEngine.Quaternion s_CurrentGizmoHandleRotation;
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

        /// <summary>頂点数の上限で比較表示から外した対象です（診断用）。</summary>
        internal static IReadOnlyCollection<GameObject> VertexLimitExcluded => s_VertexLimitWarned;

        // 診断用: 接続線を渡した対象（名前と頂点数）。既存の Scene View の撮影は重ね描き（比較表示・接続線）を
        // 写さないため、線を描いたことを数で確かめます。
        private static bool s_RecordConnectionDiagnostics;
        private static readonly List<string> s_ConnectionDiagnostics = new();

        /// <summary>接続線の診断の記録を始め、前の記録を消します（次の SceneGUI から記録されます）。</summary>
        internal static void BeginConnectionDiagnostics()
        {
            s_RecordConnectionDiagnostics = true;
            s_ConnectionDiagnostics.Clear();
        }

        /// <summary>記録した接続線の診断（対象名と頂点数）を返し、記録を止めます。</summary>
        internal static IReadOnlyList<string> EndConnectionDiagnostics()
        {
            s_RecordConnectionDiagnostics = false;
            return s_ConnectionDiagnostics.ToArray();
        }

        private static void RecordConnectionDiagnostic(in ComparisonTarget target)
        {
            if (s_ConnectionDiagnostics.Count >= 64)
            {
                return;
            }

            s_ConnectionDiagnostics.Add(string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "{0}(v={1})",
                target.Owner != null ? target.Owner.name : "?",
                target.LocalVertices.Length));
        }

        /// <summary>現在存在するStandard Shadingプロキシ数です。</summary>
        internal static int StandardProxyCount => s_Proxies.Count;

        /// <summary>Standard Shading プロキシの状態（診断用）: 有効・無効・Unity が描いた数（isVisible）と、名前に <paramref name="contains"/> を含む 1 つの状態。</summary>
        internal static string StandardProxyState(string contains)
        {
            int enabled = 0, disabled = 0, visible = 0;
            string firstDisabled = "-", foundation = "none";
            foreach (KeyValuePair<(GameObject Object, MeshSide Side), GameObject> entry in s_Proxies)
            {
                if (entry.Key.Object == null || entry.Value == null || !entry.Value.TryGetComponent(out MeshRenderer r))
                {
                    continue;
                }

                if (r.isVisible) { visible++; }
                if (r.enabled) { enabled++; } else { disabled++; if (firstDisabled == "-") { firstDisabled = entry.Key.Object.name; } }
                if (entry.Key.Object.name.Contains(contains))
                {
                    foundation = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}:enabled={1},active={2},bounds={3},mats={4},position={5},shader={6},layer={7},visible={8},queue={9}",
                        entry.Key.Object.name, r.enabled, entry.Value.activeInHierarchy, r.bounds.size.x.ToString("G3"), r.sharedMaterials.Length,
                        entry.Value.transform.position, r.sharedMaterial != null && r.sharedMaterial.shader != null ? r.sharedMaterial.shader.name : "none", entry.Value.layer,
                        r.isVisible, r.sharedMaterial != null ? r.sharedMaterial.renderQueue : -1);
                }
            }

            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "enabled={0},disabled={1},visible={4},firstDisabled={2},{3}", enabled, disabled, firstDisabled, foundation, visible);
        }

        /// <summary>描画が有効な、Standard Proxy向けDecal重ね描きRendererの数です（検証用）。</summary>
        internal static int StandardDecalOverlayCount
        {
            get
            {
                int count = 0;
                foreach (List<MeshRenderer> overlays in s_DecalOverlays.Values)
                {
                    for (int i = 0; i < overlays.Count; i++)
                    {
                        if (overlays[i] != null && overlays[i].enabled)
                        {
                            count++;
                        }
                    }
                }

                return count;
            }
        }

        /// <summary>重ね描きのDecalの内部状態です（検証用）。この描画で集めたDecal数と、Shaderごとに記憶した判定を返します。</summary>
        internal static string DescribeStandardDecalOverlayState()
        {
            var text = new System.Text.StringBuilder();
            text.Append("frameDecals=").Append(s_FrameDecals.Count)
                .Append(" frame=").Append(s_FrameDecalsFrame).Append('/').Append(s_ProxyFrame);
            foreach (KeyValuePair<Shader, bool> entry in s_RadialDecalShaderCache)
            {
                string path = entry.Key != null ? AssetDatabase.GetAssetPath(entry.Key) : "(destroyed)";
                bool live = entry.Key != null &&
                    Omni.Converter.RadialMaterialPreparationService.IsGeneratedRadialDecal(entry.Key, out _);
                text.Append(" cache[").Append(path).Append("]=").Append(entry.Value).Append(" live=").Append(live);
            }

            foreach (KeyValuePair<(GameObject Object, MeshSide Side), GameObject> entry in s_Proxies)
            {
                GameObject proxy = entry.Value;
                if (proxy == null || entry.Key.Object == null) continue;
                bool proxyEnabled = proxy.TryGetComponent(out MeshRenderer proxyRenderer) && proxyRenderer.enabled;
                bool intersects = false;
                if (proxy.TryGetComponent(out MeshFilter proxyFilter) && proxyFilter.sharedMesh != null)
                {
                    Bounds physical = RadialPhysicalBounds.Transform(entry.Key.Object.transform.localToWorldMatrix, proxyFilter.sharedMesh.bounds);
                    for (int i = 0; i < s_FrameDecals.Count; i++) intersects |= s_FrameDecals[i].Bounds.Intersects(physical);
                }
                int overlaysEnabled = 0;
                if (s_DecalOverlays.TryGetValue(proxy, out List<MeshRenderer> overlays))
                {
                    for (int i = 0; i < overlays.Count; i++) if (overlays[i] != null && overlays[i].enabled) overlaysEnabled++;
                }
                bool touched = s_ProxyLastTouched.TryGetValue(entry.Key, out int lastTouched);
                text.Append(" proxy[").Append(entry.Key.Object.name).Append(" enabled=").Append(proxyEnabled)
                    .Append(" intersects=").Append(intersects).Append(" overlays=").Append(overlaysEnabled)
                    .Append(" touched=").Append(touched ? lastTouched.ToString() : "-").Append(']');
            }

            return text.ToString();
        }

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

        static LinearReferenceMeshRenderer()
        {
            SceneView.duringSceneGui += OnSceneGui;

            // プロキシの後始末は、どの経路で抜けても必ず通します。比較対象の通常抑止は
            // RadialGlobalRenderSystemのbegin/end camera renderingに閉じており、
            // SceneVisibilityManagerへ永続状態を書きません。
            AssemblyReloadEvents.beforeAssemblyReload += RemoveAllProxiesAndRestoreRenderers;
            AssemblyReloadEvents.beforeAssemblyReload += DisposePanelPointerRouters;
            EditorApplication.quitting += RemoveAllProxiesAndRestoreRenderers;
            EditorApplication.quitting += DisposePanelPointerRouters;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosing +=
                OnSceneClosingForCleanup;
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

        private static void OnSceneClosingForCleanup(
            UnityEngine.SceneManagement.Scene _, bool __)
        {
            // sceneUnloadedではGameObjectが既に破棄され、SceneVisibilityの永続状態を
            // Showへ戻せません。所有対象が生存しているclosing時点で必ず復元します。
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

            // 探索モード、設定元未選択、Overlay非表示では比較表示そのものを止めます。
            // 探索時はワープ中心がScene Viewカメラ自身なので、
            // 全頂点は視線上を滑るだけで透視投影後の位置が変わらず、Standard と Radial は
            // 同一ピクセルに落ちるため比較の意味がありません。後者はオーバーレイ非表示＝
            // Unity標準描画という仕様（RadialGlobalEditorDriver.ResolveDriver参照）に、
            // 比較表示（実物の隠蔽・プロキシ描画）も揃えるためです。
            if (!state.IsRadialSceneViewActive || state.ExploreFromSceneView)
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

            if (state.PendingFitBothSides)
            {
                // 描く物の有無に関わらず、依頼は1回だけ処理します（表示が両方 None でも位置は動かせます）。
                state.PendingFitBothSides = false;
                s_LastFitReport = FitBothSides(sceneView, warpCamera, curve);
                sceneView.Repaint();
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
            if (!standardActive && !radialActive && !state.ConnectionWireEnabled)
            {
                // 描くものが1つも無いので走査を打ち切ります。隠蔽は上で決めた指定
                // （Radial=Noneなら隠したまま）を必ず維持するため、プロキシだけを破棄します。
                s_StatsValid = false;
                RemoveAllProxiesOnly();
                return;
            }

            RefreshSelectedHighlightOwners();

            // 対数側の Transform ギズモは、Standard 側のクリック判定より**先**に処理します。
            // ハンドルを先に登録しておくことで、HandleUtility の最近傍コントロール調停
            // （HandlePicking が AddDefaultControl で参加しているもの）において、
            // ハンドル上のクリックがレイキャストより優先されます。
            int nearestBeforeGizmos = HandleUtility.nearestControl;
            if (radialActive)
            {
                DrawRadialTransformGizmos(
                    state, sceneView, warpCamera.transform.position, curve);
            }
            int nearestAfterGizmos = HandleUtility.nearestControl;

            // クリック選択・矩形選択・選択解除は Repaint より前に処理します
            // （マウスイベントは Repaint とは別のイベントとして来るため、下のゲートより後ろに
            // 置くと一度も走りません）。
            if (HandlePicking(
                    state, sceneView, warpCamera, curve,
                    nearestBeforeGizmos, nearestAfterGizmos))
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
            s_ConnectionTargetsThisFrame = 0;
            s_ConnectionLinesThisFrame = 0;
            s_WireEnclosingSkipped = 0;
            s_TouchedThisFrame.Clear();
            s_ProxySetChanged = false;
            s_SelectedHighlightDrawn = false;

            ComparisonMarkers.Draw.Begin();
            s_ProxyFrame++;
            s_PacketFrames[0].Valid = false;
            s_PacketFrames[1].Valid = false;
            s_PacketFrames[2].Valid = false;
            s_InDrawComparisons = true;
            try
            {
                DrawComparisons(state, warpCamera, sceneView, curve, ref linesDrawn);
                if (state.ConnectionWireEnabled)
                {
                    DrawExternalConnections(warpCamera, sceneView, ref linesDrawn);
                }

                DrawSelectionRings(state, sceneView, warpCamera, curve);
            }
            finally
            {
                s_InDrawComparisons = false;
                ComparisonMarkers.Draw.End();
            }
            s_ConnectionVertexCount = linesDrawn;

            ComparisonMarkers.Prune.Begin();
            PruneStaleProxies();
            ComparisonMarkers.Prune.End();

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
        /// 呼ばれるため、<see cref="Camera"/>ではなく解決済みの<see cref="global::UnityEngine.Vector3"/>を受け取ります。
        /// <see cref="OmniMeshDisplayMode.None"/>のガードは呼び出し側の責務です
        /// （自己中心呼び出しには対応する表示モードの概念が無いため）。
        /// </para>
        /// </remarks>
        private static void DrawRadialTransformGizmos(
            OmniViewState state, SceneView sceneView, global::UnityEngine.Vector3 warpCenter, in RadialSettings curve)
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
            global::UnityEngine.Transform[] targets = Selection.GetTransforms(
                SelectionMode.TopLevel | SelectionMode.Editable | SelectionMode.ExcludePrefab);
            if (targets == null || targets.Length == 0)
            {
                return;
            }

            // ピボットは Unity が pivotMode（Pivot／Center）を反映して返す実座標をそのまま使います。
            // 自前で重心を計算すると標準側ギズモと位置がズレます。
            global::UnityEngine.Vector3 pivot = Tools.handlePosition;
            Omni.Logical.Vector3 logicalPivotRelative;
            if (TryResolveGizmoPivot(
                    state,sceneView,targets,warpCenter,curve,out global::UnityEngine.Vector3 logicalWarpedPivot,
                    out Omni.Logical.Vector3 resolvedPivotRelative))
            {
                logicalPivotRelative = resolvedPivotRelative;
            }
            else if (!Omni.Logical.Vector3.TryFromFloat3(
                         ToFloat3(pivot - warpCenter), out logicalPivotRelative) ||
                     !curve.TryMap(logicalPivotRelative, out float3 mappedPivot))
            {
                return;
            }
            else
            {
                logicalWarpedPivot = warpCenter + ToVector3(mappedPivot);
            }

            global::UnityEngine.Vector3 warpedPivot = logicalWarpedPivot;

            // 向きは Tools.handleRotation を使います。Unity が Global／Local のピボットモードを
            // 反映して返すものなので、標準側のギズモと同じ向きで並びます。
            global::UnityEngine.Quaternion handleRotation = Tools.handleRotation;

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
                !state.IsSelfCenteredRadialSceneViewActive ||
                !SelectionHasOwner())
            {
                return;
            }

            RadialCamera anchor = RadialGlobalEditorAnchor.Get(sceneView.camera);
            if (anchor == null)
            {
                return;
            }

            RadialSettings curve = Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(state);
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
            s_CurrentGizmoHandleRotation = global::UnityEngine.Quaternion.identity;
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
                global::UnityEngine.Vector3 x = s_CurrentGizmoHandleRotation * global::UnityEngine.Vector3.right;
                global::UnityEngine.Vector3 y = s_CurrentGizmoHandleRotation * global::UnityEngine.Vector3.up;
                global::UnityEngine.Vector3 z = s_CurrentGizmoHandleRotation * global::UnityEngine.Vector3.forward;
                global::UnityEngine.Vector3 centre = s_CurrentGizmoWarpedPivot;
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
                        (global::UnityEngine.Quaternion.AngleAxis(rotationProbeDegrees, global::UnityEngine.Vector3.right) *
                         global::UnityEngine.Vector3.up) * handleSize));
                rotateYStart = HandleUtility.WorldToGUIPoint(centre + (z * handleSize));
                rotateYEnd = HandleUtility.WorldToGUIPoint(
                    centre + (s_CurrentGizmoHandleRotation *
                        (global::UnityEngine.Quaternion.AngleAxis(rotationProbeDegrees, global::UnityEngine.Vector3.up) *
                         global::UnityEngine.Vector3.forward) * handleSize));
                rotateZStart = HandleUtility.WorldToGUIPoint(centre + (x * handleSize));
                rotateZEnd = HandleUtility.WorldToGUIPoint(
                    centre + (s_CurrentGizmoHandleRotation *
                        (global::UnityEngine.Quaternion.AngleAxis(rotationProbeDegrees, global::UnityEngine.Vector3.forward) *
                         global::UnityEngine.Vector3.right) * handleSize));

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

        private static bool SelectionHasOwner()
        {
            GameObject[] selected = Selection.gameObjects;
            for (int i = 0; i < selected.Length; i++)
            {
                if (selected[i] != null &&
                    selected[i].GetComponentInParent<Omni.Logical.Transform>(true) != null)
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
                if (OmniSceneViewNativePickingPriorityRegistry.HasPriority(sceneView))
                {
                    ClearSelfCenteredLayoutControl(sceneView);
                }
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
                    out Omni.Logical.Position3 cameraPosition,
                    out RadialSettings curve,
                    out Omni.Logical.SceneViewRenderContext context))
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

        /// <summary>パネル段階の所有権評価を診断スナップショットへ記録します。</summary>
        internal static void RecordPanelPointerEvaluationDiagnostic(
            string targetDiagnostic,
            bool targetIsSceneCanvas,
            bool radialModeActive,
            bool layoutMatches,
            bool alreadyOwned,
            int hotControl,
            int pickingControl,
            int nearestControl,
            bool shouldCapture,
            PanelPickingRoute route)
        {
            s_PanelPointerDownSeenCount++;
            s_PanelPointerTargetDiagnostic = targetDiagnostic;
            s_PanelPointerTargetIsSceneCanvas = targetIsSceneCanvas;
            s_PanelPointerRadialModeActive = radialModeActive;
            s_PanelPointerLayoutMatches = layoutMatches;
            s_PanelPointerAlreadyOwned = alreadyOwned;
            s_PanelPointerHotControl = hotControl;
            s_PanelPointerSelfControl = pickingControl;
            s_PanelPointerNearestControl = nearestControl;
            s_PanelPointerShouldCapture = shouldCapture;
            s_PickingDiagnosticRoute = route;
        }

        /// <summary>所有したPointerDownを診断スナップショットへ記録します。</summary>
        internal static void RecordPanelPointerDownDiagnostic(Vector2 start)
        {
            s_PickingDiagnosticMouseDownSeen = true;
            s_PickingDiagnosticMouseDownMode = true;
            s_PickingDiagnosticMouseDownState = true;
            s_PickingDiagnosticMouseDownCaptured = true;
            s_PickingDiagnosticMouseDownPosition = start;
            s_PickingDiagnosticMouseDragPosition = start;
            s_PickingDiagnosticMouseDragDistance = 0.0f;
            s_PickingDiagnosticMouseUpMarquee = false;
        }

        /// <summary>所有中PointerMoveを診断スナップショットへ記録します。</summary>
        internal static void RecordPanelPointerDragDiagnostic(
            Vector2 current,
            float distance)
        {
            s_PickingDiagnosticMouseDragSeen = true;
            s_PickingDiagnosticMouseDragPosition = current;
            s_PickingDiagnosticMouseDragDistance = distance;
        }

        /// <summary>確定したPointerUpを診断スナップショットへ記録します。</summary>
        internal static void RecordPanelPointerUpDiagnostic(bool marquee)
        {
            s_PickingDiagnosticMouseUpSeen = true;
            s_PickingDiagnosticMouseUpMode = true;
            s_PickingDiagnosticMouseUpState = true;
            s_PickingDiagnosticMouseUpMarquee = marquee;
        }

        /// <summary>
        /// 現在のScene Viewで、Omniがパネル段階から左クリックを所有する表示経路を返します。
        /// LogicalOriginalTransformの基準カメラ比較表示と、自己中心Radial表示の双方で使います。
        /// </summary>
        internal static PanelPickingRoute ResolvePanelPickingRoute(
            SceneView sceneView, OmniViewState state)
        {
            if (sceneView == null || sceneView.camera == null ||
                EditorApplication.isPlaying || state == null || state.OverlayHidden)
            {
                return PanelPickingRoute.None;
            }

            // このScene Viewへ実EntityのPicking/Outlineを提出している拡張には
            // Unity標準の選択入力を渡します。Omni側がPointerDownを消費すると
            // native BRGのPicking view自体が発生しません。
            if (OmniSceneViewNativePickingPriorityRegistry.HasPriority(sceneView))
            {
                return PanelPickingRoute.None;
            }

            if (state.IsRadialSceneViewActive && !state.ExploreFromSceneView &&
                IsComparisonPanelPickingModeForTesting(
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
                state.IsSelfCenteredRadialSceneViewActive)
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
                useGameCameraAsWarpCenter;
        }

        /// <summary>
        /// UI ToolkitのPointerDown時に使う、直前LayoutのScene View固有Control情報を解決します。
        /// </summary>
        internal static void ResolvePanelPickingLayout(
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

        internal static bool IsPickingControlOwned(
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
            OmniSceneViewSelectionInput.Ensure(sceneView, state);
        }

        /// <summary>
        /// パネルで確定した操作を、GPU Pickerを呼べるSceneGUI Repaintへ一度だけ渡します。
        /// </summary>
        private static bool TryObservePanelOwnedImguiEvent(
            SceneView sceneView, PanelPickingRoute route, Event e)
        {
            return OmniSceneViewSelectionInput.ObserveOwnedImguiEvent(
                sceneView,
                route,
                e);
        }

        internal static bool ProcessPanelPointerInput(
            SceneView sceneView, OmniViewState state)
        {
            if (sceneView == null || Event.current == null)
            {
                return false;
            }

            if (Event.current.type == EventType.Repaint &&
                OmniSceneViewSelectionInput.TryGetActiveMarquee(
                    sceneView,
                    out Rect activeRect))
            {
                DrawMarquee(activeRect);
            }

            if (Event.current.type != EventType.Repaint ||
                !OmniSceneViewSelectionInput.TryTakePending(
                    sceneView,
                    out PendingPanelPointerSelection pending))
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
                        out Omni.Logical.Position3 cameraPosition,
                        out RadialSettings curve,
                        out Omni.Logical.SceneViewRenderContext context))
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
            OmniSceneViewSelectionInput.DisposeAll();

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
                    out Omni.Logical.Position3 _, out RadialSettings _,
                    out Omni.Logical.SceneViewRenderContext _))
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
            bool selectionHasOwner,
            int selfControlId,
            int nearestBeforeGizmos,
            int nearestAfterGizmos)
        {
            if (eventType != EventType.Layout || !layoutMatches ||
                alreadyOwned || selfControlId == 0 ||
                (hasSelection && !selectionHasOwner))
            {
                return false;
            }

            bool logicalGizmoBecameNearest =
                nearestAfterGizmos != 0 &&
                nearestAfterGizmos != selfControlId &&
                nearestAfterGizmos != nearestBeforeGizmos;
            return !logicalGizmoBecameNearest;
        }

        /// <summary>
        /// Unity標準Renderer pickingが巨大なワープ後Rendererを近傍Controlとして取得しても、
        /// 自己中心RadialのMouseDownを公開Scene GUIへ配送させます。
        /// Logicalギズモが実際に最近傍となったLayoutではギズモを優先します。
        /// </summary>
        internal static void PromoteSelfCenteredPickingControlAfterGizmos(
            SceneView sceneView,
            int nearestBeforeGizmos,
            int nearestAfterGizmos)
        {
            Event e = Event.current;
            s_PickingPromotionCallCount++;
            if (OmniSceneViewNativePickingPriorityRegistry.HasPriority(sceneView))
            {
                // 優先権の切替前に記録したLayout IDを再登録してはならない。
                ClearSelfCenteredLayoutControl(sceneView);
                s_PickingPromotionLayoutMatches = false;
                s_PickingPromotionShouldApply = false;
                s_PickingPromotionSelfControl = 0;
                return;
            }

            bool layoutMatches = sceneView != null &&
                s_SelfCenteredLayoutControlId != 0 &&
                s_SelfCenteredLayoutSceneViewId == sceneView.GetEntityId();
            bool hasSelection = Selection.activeGameObject != null;
            bool shouldApply = ShouldPromoteSelfCenteredPickingControlForTesting(
                    e?.type ?? EventType.Ignore,
                    layoutMatches,
                    s_SelfCenteredPickingControlId != 0,
                    hasSelection,
                    SelectionHasOwner(),
                    s_SelfCenteredLayoutControlId,
                    nearestBeforeGizmos,
                    nearestAfterGizmos);
            s_PickingPromotionLayoutMatches = layoutMatches;
            s_PickingPromotionShouldApply = shouldApply;
            s_PickingPromotionSelfControl = s_SelfCenteredLayoutControlId;
            s_PickingPromotionNearestBeforeGizmos = nearestBeforeGizmos;
            s_PickingPromotionNearestAfterGizmos = nearestAfterGizmos;
            s_SelfCenteredPanelLayoutSceneViewId = sceneView != null
                ? sceneView.GetEntityId()
                : EntityId.None;
            s_SelfCenteredPanelLayoutNearestControl = nearestAfterGizmos;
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
            // Native Entity Picking が有効な展示Sceneでは、この既定Controlを登録すると
            // UnityのRectSelectionより先にMouseDownを所有してしまう。
            return e != null && !e.alt && !EditorApplication.isPlaying &&
                   sceneView != null && sceneView.camera != null &&
                   !sceneView.camera.orthographic && state != null &&
                   state.IsSelfCenteredRadialSceneViewActive &&
                   !OmniSceneViewNativePickingPriorityRegistry.HasPriority(sceneView);
        }

        private static void ClearSelfCenteredLayoutControl(SceneView sceneView)
        {
            if (sceneView == null ||
                s_SelfCenteredLayoutSceneViewId != sceneView.GetEntityId())
            {
                return;
            }

            s_SelfCenteredLayoutControlId = 0;
            s_SelfCenteredLayoutSceneViewId = EntityId.None;
            s_SelfCenteredPanelLayoutNearestControl = 0;
            s_SelfCenteredPanelLayoutSceneViewId = EntityId.None;
            s_SelfCenteredPanelLayoutCaptureEligible = false;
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
            out Omni.Logical.Position3 cameraPosition,
            out RadialSettings curve,
            out Omni.Logical.SceneViewRenderContext context)
        {
            cameraPosition = Omni.Logical.Position3.Zero;
            curve = default;
            context = Omni.Logical.SceneViewRenderContext.None;

            // Play Mode、比較表示、Unity表示、オーバーレイ非表示、平行投影は既存のUnity選択
            // 経路を一切変えません。平行投影はレイの原点が画面座標ごとに異なるため、
            // 原点ゼロの透視用経路を流用しません。
            if (e == null || e.alt || EditorApplication.isPlaying ||
                sceneView == null || sceneView.camera == null || sceneView.camera.orthographic ||
                state == null || !state.IsSelfCenteredRadialSceneViewActive)
            {
                return false;
            }

            context = Omni.Logical.SceneViewViewportController.GetLastRenderedContext(sceneView.camera);
            curve = Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(state);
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
            global::UnityEngine.Vector3 direction = worldRay.direction;
            if (!float.IsFinite(direction.x) || !float.IsFinite(direction.y) ||
                !float.IsFinite(direction.z) || direction.sqrMagnitude <= 1e-12f)
            {
                return false;
            }

            ray = new Ray(global::UnityEngine.Vector3.zero, direction.normalized);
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
                    out Omni.Logical.Vector3 top) ||
                !TryCreateSelfCenteredSelectionFrustumPlane(
                    topRight.direction, bottomRight.direction, center.direction,
                    out Omni.Logical.Vector3 right) ||
                !TryCreateSelfCenteredSelectionFrustumPlane(
                    bottomRight.direction, bottomLeft.direction, center.direction,
                    out Omni.Logical.Vector3 bottom) ||
                !TryCreateSelfCenteredSelectionFrustumPlane(
                    bottomLeft.direction, topLeft.direction, center.direction,
                    out Omni.Logical.Vector3 left))
            {
                return false;
            }

            frustum = new SelfCenteredSelectionFrustum(
                in top, in right, in bottom, in left);
            return true;
        }

        private static bool TryCreateSelfCenteredSelectionFrustumPlane(
            global::UnityEngine.Vector3 from, global::UnityEngine.Vector3 to, global::UnityEngine.Vector3 center, out Omni.Logical.Vector3 plane)
        {
            plane = Omni.Logical.Vector3.Zero;
            if (!TryNormalizeSelfCenteredDirection(from, out global::UnityEngine.Vector3 fromDirection) ||
                !TryNormalizeSelfCenteredDirection(to, out global::UnityEngine.Vector3 toDirection) ||
                !TryNormalizeSelfCenteredDirection(center, out global::UnityEngine.Vector3 centerDirection))
            {
                return false;
            }

            global::UnityEngine.Vector3 normal = global::UnityEngine.Vector3.Cross(fromDirection, toDirection);
            if (!TryNormalizeSelfCenteredDirection(normal, out normal))
            {
                return false;
            }

            if (global::UnityEngine.Vector3.Dot(normal, centerDirection) < 0.0f)
            {
                normal = -normal;
            }

            return Omni.Logical.Vector3.TryFromFloat3(ToFloat3(normal), out plane);
        }

        private static bool TryNormalizeSelfCenteredDirection(
            global::UnityEngine.Vector3 source, out global::UnityEngine.Vector3 direction)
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
            global::UnityEngine.Transform[] targets, global::UnityEngine.Vector3 pivot, in Omni.Logical.Vector3 pivotRelative,
            global::UnityEngine.Vector3 warpedPivot,
            global::UnityEngine.Quaternion handleRotation, in RadialSettings curve)
        {
            bool isDragging = GUIUtility.hotControl != 0 &&
                s_DragSnapshotControl == GUIUtility.hotControl &&
                s_DragStartPoses != null && s_DragSnapshotTargets != null &&
                SameTargets(s_DragSnapshotTargets, targets);
            global::UnityEngine.Vector3 handlePivot = isDragging ? s_DragStartWarpedPivot : warpedPivot;

            EditorGUI.BeginChangeCheck();
            global::UnityEngine.Vector3 moved = Handles.PositionHandle(handlePivot, handleRotation);
            if (!EditorGUI.EndChangeCheck())
            {
                return;
            }

            if (!EnsureDragSnapshot(targets, pivot, pivotRelative, warpedPivot))
            {
                return;
            }

            global::UnityEngine.Vector3 warpedDelta = moved - s_DragStartWarpedPivot;
            if (warpedDelta == global::UnityEngine.Vector3.zero)
            {
                return;
            }

            if (!TryResolveDelta(
                    curve, s_DragStartPivotRelative, warpedDelta,
                    out Omni.Logical.Vector3 logicalDelta))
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
                    start.Logical.TranslateWorld(logicalDelta);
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
        /// 得られた論理距離を直接<see cref="Omni.Logical.Scalar"/>へ構築します。
        /// </remarks>
        internal static bool TryResolveDelta(
            in RadialSettings curve,
            in Omni.Logical.Vector3 radialRelative,
            global::UnityEngine.Vector3 mappedDelta,
            out Omni.Logical.Vector3 logicalDelta)
        {
            logicalDelta = Omni.Logical.Vector3.Zero;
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
            if (!math.all(math.isfinite(axis)))
            {
                return false;
            }

            if (!curve.TryMap(radialRelative, out float3 mappedStart))
            {
                return false;
            }

            if (!Omni.Logical.Vector3.TryFromFloat3(axis, out Omni.Logical.Vector3 logicalAxis))
            {
                return false;
            }

            if (!Omni.Logical.Vector3.TryLength(radialRelative, out Omni.Logical.Scalar distance))
            {
                return false;
            }

            float cosineSquared = 0.0f;
            if (!distance.IsZero)
            {
                if (!Omni.Logical.Vector3.TryNormalize(
                        radialRelative, out Omni.Logical.Vector3 logicalDirection) ||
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
            if (!TryCreatePositiveFromLog2(
                    logicalLengthLog2, out Omni.Logical.Scalar initialLength))
            {
                return false;
            }

            if (!TryResolveExactAxisDistance(
                    in curve,
                    in radialRelative,
                    in logicalAxis,
                    mappedStart,
                    axis,
                    mappedLength,
                    in initialLength,
                    out Omni.Logical.Scalar logicalLength))
            {
                return false;
            }

            if (!Omni.Logical.Vector3.TryScale(logicalAxis, logicalLength, out logicalDelta))
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// 論理軸上の距離を、Radial写像後の同軸投影距離がtargetMappedLengthになるよう解きます。
        /// 放射距離写像は単調増加で、そのJacobianは正定値なので、この1次元投影も単調です。
        /// 局所微分は初期上限の推定だけに使い、最終値は固定容量の二分探索で決めます。
        /// </summary>
        private static bool TryResolveExactAxisDistance(
            in RadialSettings curve,
            in Omni.Logical.Vector3 radialRelative,
            in Omni.Logical.Vector3 logicalAxis,
            float3 mappedStart,
            float3 mappedAxis,
            float targetMappedLength,
            in Omni.Logical.Scalar initialLength,
            out Omni.Logical.Scalar logicalLength)
        {
            const int maximumBracketIterations = 64;
            const int bisectionIterations = 30;

            logicalLength = Omni.Logical.Scalar.Zero;
            if (initialLength.IsZero || initialLength.IsNegative ||
                !(targetMappedLength > 0.0f) || !float.IsFinite(targetMappedLength))
            {
                return false;
            }

            Omni.Logical.Scalar lower = Omni.Logical.Scalar.Zero;
            float lowerProjection = 0.0f;
            Omni.Logical.Scalar upper = initialLength;
            bool upperEvaluated = TryEvaluateAxisProjection(
                in curve,
                in radialRelative,
                in logicalAxis,
                mappedStart,
                mappedAxis,
                in upper,
                out float upperProjection);

            // 反対向きのドラッグでは局所微分による初期値が原点を越え、放射写像の
            // 投影が負側へ折り返すことがあります。また深い対数域では局所逆倍率から求めた
            // 初期値自体がScalar範囲を越える候補を作る場合があります。評価不能または非正の間は
            // 半減し、最初に評価できる正の区間へ戻してから原点に最も近い解を括弧化します。
            int shrinkIteration = 0;
            while ((!upperEvaluated || upperProjection <= 0.0f) &&
                   shrinkIteration < maximumBracketIterations)
            {
                if (!Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                        upper, -1, out Omni.Logical.Scalar halved) || halved.IsZero)
                {
                    return false;
                }

                upper = halved;
                upperEvaluated = TryEvaluateAxisProjection(
                    in curve,
                    in radialRelative,
                    in logicalAxis,
                    mappedStart,
                    mappedAxis,
                    in upper,
                    out upperProjection);
                shrinkIteration++;
            }

            if (!upperEvaluated || upperProjection <= 0.0f)
            {
                return false;
            }

            int bracketIteration = 0;
            while (upperProjection < targetMappedLength &&
                   bracketIteration < maximumBracketIterations)
            {
                lower = upper;
                lowerProjection = upperProjection;
                if (!Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                        upper, 1, out Omni.Logical.Scalar doubled) || doubled <= upper ||
                    !TryEvaluateAxisProjection(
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
                if (!TryGetMidpoint(in lower, in upper, out Omni.Logical.Scalar midpoint))
                {
                    break;
                }

                if (!TryEvaluateAxisProjection(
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

        private static bool TryEvaluateAxisProjection(
            in RadialSettings curve,
            in Omni.Logical.Vector3 radialRelative,
            in Omni.Logical.Vector3 logicalAxis,
            float3 mappedStart,
            float3 mappedAxis,
            in Omni.Logical.Scalar logicalDistance,
            out float projection)
        {
            projection = 0.0f;
            if (logicalDistance.IsZero)
            {
                return true;
            }

            if (!Omni.Logical.Vector3.TryScale(
                    logicalAxis, logicalDistance, out Omni.Logical.Vector3 offset) ||
                !Omni.Logical.Vector3.TryAdd(
                    radialRelative, offset, out Omni.Logical.Vector3 candidate) ||
                !curve.TryMap(candidate, out float3 mappedCandidate))
            {
                return false;
            }

            projection = math.dot(mappedCandidate - mappedStart, mappedAxis);
            return float.IsFinite(projection);
        }

        private static bool TryGetMidpoint(
            in Omni.Logical.Scalar lower,
            in Omni.Logical.Scalar upper,
            out Omni.Logical.Scalar midpoint)
        {
            midpoint = Omni.Logical.Scalar.Zero;
            return lower < upper &&
                   Omni.Logical.Scalar.TrySubtract(upper, lower, out Omni.Logical.Scalar span) &&
                   Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                       span, -1, out Omni.Logical.Scalar halfSpan) &&
                   !halfSpan.IsZero &&
                   Omni.Logical.Scalar.TryAdd(lower, halfSpan, out midpoint) &&
                   midpoint > lower && midpoint < upper;
        }

        /// <summary>指定方向の局所倍率をlog2で返します。</summary>
        private static bool TryResolveLocalLog2Scale(
            in RadialSettings curve,
            in Omni.Logical.Scalar distance,
            float cosineSquared,
            out float localLog2Scale)
        {
            const float log2NaturalLogOfTwo = -0.5287664f;

            localLog2Scale = 0.0f;
            if (distance.IsZero)
            {
                // 原点の極限 F'(0) = M / ln2。
                localLog2Scale = curve.Log2ViewScale - log2NaturalLogOfTwo;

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
            // Smooth Log（S = 1）: dF/dd = M / (ln2 · (1 + d·M))。
            float log2CurveInput = logicalLog2Distance + curve.Log2ViewScale;
            float radialLog2Scale = curve.Log2ViewScale - log2NaturalLogOfTwo -
                Log2OnePlusPowerOfTwo(log2CurveInput);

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

        private static bool TryCreatePositiveFromLog2(
            float log2Value, out Omni.Logical.Scalar value)
        {
            value = Omni.Logical.Scalar.Zero;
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
            return Omni.Logical.Scalar.TryFromFloat(mantissa, out Omni.Logical.Scalar logicalMantissa) &&
                Omni.Logical.Scalar.TryScaleByPowerOfTwo(logicalMantissa, exponent, out value) &&
                !value.IsZero;
        }

        private static bool TryResolveGizmoPivot(
            OmniViewState state,
            SceneView sceneView,
            global::UnityEngine.Transform[] targets,
            global::UnityEngine.Vector3 warpCenter,
            in RadialSettings curve,
            out global::UnityEngine.Vector3 warpedPivot,
            out Omni.Logical.Vector3 relative)
        {
            warpedPivot = global::UnityEngine.Vector3.zero;
            relative = Omni.Logical.Vector3.Zero;
            global::UnityEngine.Transform active = Selection.activeTransform != null
                ? Selection.activeTransform
                : targets[0];
            if (sceneView == null || active == null ||
                !active.TryGetComponent(out Omni.Logical.Transform logical) ||
                !logical.TryGetWorld(
                    out Omni.Logical.Position3 objectPosition,
                    out Omni.Logical.Quaternion _,
                    out Omni.Logical.Scalar _))
            {
                return false;
            }

            Omni.Logical.SceneViewRenderContext context =
                Omni.Logical.SceneViewViewportController.GetLastRenderedContext(sceneView.camera);
            if (!Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                    state,sceneView,in context,out Omni.Logical.Position3 cameraPosition) ||
                !Omni.Logical.Position3.TryDifference(
                    objectPosition, cameraPosition, out Omni.Logical.Vector3 difference))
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

        private static UnityEngine.Object[] GetUndoTargets(global::UnityEngine.Transform[] targets)
        {
            var undoTargets = new UnityEngine.Object[targets.Length];
            for (int i = 0; i < targets.Length; i++)
            {
                global::UnityEngine.Transform target = targets[i];
                undoTargets[i] = target != null &&
                    target.TryGetComponent(out Omni.Logical.Transform logical)
                    ? logical
                    : target;
            }

            return undoTargets;
        }

        private static bool TryCreateVector(
            in float3 value, out Omni.Logical.Vector3 logical)
        {
            return Omni.Logical.Vector3.TryFromFloat3(value, out logical);
        }

        private static void DrawRadialRotateHandle(
            global::UnityEngine.Transform[] targets, global::UnityEngine.Vector3 pivot, global::UnityEngine.Vector3 warpedPivot, global::UnityEngine.Quaternion handleRotation)
        {
            EditorGUI.BeginChangeCheck();
            global::UnityEngine.Quaternion rotated = Handles.RotationHandle(handleRotation, warpedPivot);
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
            global::UnityEngine.Quaternion delta = rotated * global::UnityEngine.Quaternion.Inverse(handleRotation);

            Undo.RecordObjects(GetUndoTargets(targets), OmniL10n.Tr("Omni: Rotate via Logarithmic-Side Gizmo"));
            bool hasDelta =
                TryCreateQuaternion(delta, out Omni.Logical.Quaternion logicalDelta);
            for (int i = 0; i < targets.Length; i++)
            {
                if (targets[i] == null)
                {
                    continue;
                }

                DragPose start = s_DragStartPoses[i];
                if (start.Logical != null && hasDelta &&
                    s_HasDragStartPivot &&
                    Omni.Logical.Position3.TryDifference(
                        start.WorldPosition,
                        s_DragStartPosePivot,
                        out Omni.Logical.Vector3 offset) &&
                    Omni.Logical.Quaternion.TryRotate(
                        logicalDelta, offset, out Omni.Logical.Vector3 rotatedOffset) &&
                    Omni.Logical.Position3.TryAdd(
                        s_DragStartPosePivot,
                        rotatedOffset,
                        out Omni.Logical.Position3 rotatedPosition) &&
                    Omni.Logical.Quaternion.TryMultiply(
                        logicalDelta,
                        start.WorldRotation,
                        out Omni.Logical.Quaternion rotatedValue) &&
                    start.Logical.SetWorld(
                        rotatedPosition,
                        rotatedValue,
                        start.WorldScale))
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
            global::UnityEngine.Transform[] targets, global::UnityEngine.Vector3 pivot, global::UnityEngine.Vector3 warpedPivot, global::UnityEngine.Quaternion handleRotation)
        {
            global::UnityEngine.Transform active = Selection.activeTransform;
            global::UnityEngine.Vector3 reference = active != null ? active.localScale : targets[0].localScale;

            EditorGUI.BeginChangeCheck();
            global::UnityEngine.Vector3 scaled = Handles.ScaleHandle(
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

            global::UnityEngine.Vector3 ratio = ComputeScaleRatio(s_DragStartReferenceScale, scaled);

            Undo.RecordObjects(GetUndoTargets(targets), OmniL10n.Tr("Omni: Scale via Logarithmic-Side Gizmo"));
            bool hasRatio =
                TryCreateVector(ToFloat3(ratio), out Omni.Logical.Vector3 logicalRatio);
            for (int i = 0; i < targets.Length; i++)
            {
                if (targets[i] == null)
                {
                    continue;
                }

                DragPose start = s_DragStartPoses[i];
                if (start.Logical != null && hasRatio &&
                    s_HasDragStartPivot &&
                    TryScalePose(
                        in start, in logicalRatio, out Omni.Logical.Position3 scaledPosition,
                        out Omni.Logical.Vector3 scaledWorldScale) &&
                    start.Logical.SetWorld(
                        scaledPosition,
                        start.WorldRotation,
                        scaledWorldScale))
                {
                    start.Logical.SyncUnityTransform();
                    continue;
                }

                targets[i].localScale = global::UnityEngine.Vector3.Scale(start.UnityLocalScale, ratio);

                global::UnityEngine.Vector3 offset = start.Position - s_DragStartPivot;
                targets[i].position = s_DragStartPivot + global::UnityEngine.Vector3.Scale(offset, ratio);
            }
        }

        /// <summary>
        /// 開始スケールに対する比率を返します。成分が 0 の軸は 1 に固定します。
        /// </summary>
        /// <remarks>
        /// 0 除算で NaN を作って Transform へ入れると、その対象は画面から消えたまま
        /// 数値で直すしか復帰手段が無くなります。
        /// </remarks>
        private static global::UnityEngine.Vector3 ComputeScaleRatio(global::UnityEngine.Vector3 startScale, global::UnityEngine.Vector3 newScale)
        {
            return new global::UnityEngine.Vector3(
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
            global::UnityEngine.Transform[] targets, global::UnityEngine.Vector3 pivot, Omni.Logical.Vector3? pivotRelative = null,
            global::UnityEngine.Vector3? warpedPivot = null)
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
            else if (!Omni.Logical.Vector3.TryFromFloat3(
                         ToFloat3(pivot), out s_DragStartPivotRelative))
            {
                return false;
            }

            s_DragStartWarpedPivot = warpedPivot ?? pivot;
            s_HasDragStartPivot = false;
            global::UnityEngine.Transform active = Selection.activeTransform;
            if (active != null &&
                active.TryGetComponent(out Omni.Logical.Transform activePose) &&
                activePose.TryGetWorldTrs(
                    out s_DragStartPosePivot,
                    out Omni.Logical.Quaternion _,
                    out Omni.Logical.Vector3 _))
            {
                s_HasDragStartPivot = true;
            }
            s_DragStartPoses = new DragPose[targets.Length];

            for (int i = 0; i < targets.Length; i++)
            {
                global::UnityEngine.Transform t = targets[i];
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
                if (t.TryGetComponent(out Omni.Logical.Transform logical))
                {
                    s_DragStartPoses[i].Logical = logical;
                    s_DragStartPoses[i].StartLocalPosition = logical.LocalPosition;
                    s_DragStartPoses[i].StartLocalRotation = logical.LocalRotation;
                    s_DragStartPoses[i].StartLocalScale = logical.LocalScale;
                    logical.TryGetWorldTrs(
                        out s_DragStartPoses[i].WorldPosition,
                        out s_DragStartPoses[i].WorldRotation,
                        out s_DragStartPoses[i].WorldScale);
                }
            }

            s_DragStartReferenceScale = active != null ? active.localScale : targets[0].localScale;
            return true;
        }

        private static bool TryScalePose(
            in DragPose start,
            in Omni.Logical.Vector3 ratio,
            out Omni.Logical.Position3 position,
            out Omni.Logical.Vector3 worldScale)
        {
            position = start.WorldPosition;
            worldScale = start.WorldScale;
            if (!Omni.Logical.Position3.TryDifference(
                    start.WorldPosition,
                    s_DragStartPosePivot,
                    out Omni.Logical.Vector3 offset) ||
                !Omni.Logical.Scalar.TryMultiply(offset.X, ratio.X, out Omni.Logical.Scalar ox) ||
                !Omni.Logical.Scalar.TryMultiply(offset.Y, ratio.Y, out Omni.Logical.Scalar oy) ||
                !Omni.Logical.Scalar.TryMultiply(offset.Z, ratio.Z, out Omni.Logical.Scalar oz) ||
                !Omni.Logical.Position3.TryAdd(
                    s_DragStartPosePivot,
                    new Omni.Logical.Vector3(ox, oy, oz),
                    out position) ||
                !Omni.Logical.Scalar.TryMultiply(
                    start.WorldScale.X, ratio.X, out Omni.Logical.Scalar sx) ||
                !Omni.Logical.Scalar.TryMultiply(
                    start.WorldScale.Y, ratio.Y, out Omni.Logical.Scalar sy) ||
                !Omni.Logical.Scalar.TryMultiply(
                    start.WorldScale.Z, ratio.Z, out Omni.Logical.Scalar sz))
            {
                return false;
            }

            worldScale = new Omni.Logical.Vector3(sx, sy, sz);
            return true;
        }

        private static bool TryCreateQuaternion(
            global::UnityEngine.Quaternion value, out Omni.Logical.Quaternion logical)
        {
            logical = Omni.Logical.Quaternion.Identity;
            if (!Omni.Logical.RotationScalar.TryFromFloat(
                    value.x, out Omni.Logical.RotationScalar x) ||
                !Omni.Logical.RotationScalar.TryFromFloat(
                    value.y, out Omni.Logical.RotationScalar y) ||
                !Omni.Logical.RotationScalar.TryFromFloat(
                    value.z, out Omni.Logical.RotationScalar z) ||
                !Omni.Logical.RotationScalar.TryFromFloat(
                    value.w, out Omni.Logical.RotationScalar w))
            {
                return false;
            }

            return Omni.Logical.Quaternion.TryNormalize(
                new Omni.Logical.Quaternion(x, y, z, w), out logical);
        }

        private static bool SameTargets(global::UnityEngine.Transform[] a, global::UnityEngine.Transform[] b)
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

        private static float3 ToFloat3(global::UnityEngine.Vector3 value) => new(value.x, value.y, value.z);

        private static global::UnityEngine.Vector3 ToVector3(float3 value) =>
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

        private static void ClearComparisonLayoutControl(SceneView sceneView)
        {
            if (sceneView == null ||
                s_ComparisonLayoutSceneViewId != sceneView.GetEntityId())
            {
                return;
            }

            s_ComparisonLayoutControlId = 0;
            s_ComparisonLayoutSceneViewId = EntityId.None;
            s_ComparisonPanelLayoutNearestControl = 0;
            s_ComparisonPanelLayoutSceneViewId = EntityId.None;
            s_ComparisonPanelLayoutCaptureEligible = false;
        }

        /// <summary>
        /// 実Entityを標準Pickingへ提出しているScene Viewでは、Comparisonの
        /// IMGUI Controlも解放してUnityの選択入力へ渡します。
        /// </summary>
        internal static bool YieldComparisonPickingToNative(SceneView sceneView)
        {
            if (!OmniSceneViewNativePickingPriorityRegistry.HasPriority(sceneView))
            {
                return false;
            }

            ReleaseComparisonPickingControl(sceneView);
            ClearComparisonLayoutControl(sceneView);
            return true;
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
            int nearestBeforeGizmos,
            int nearestAfterGizmos)
        {
            // GetControlIDは毎イベント同じ順で呼びます。実際に使うIDは、開始済み操作または
            // 直前LayoutのScene View固有IDを優先し、Unity 6.5のイベント間ID変動を避けます。
            int generatedControlId =
                GUIUtility.GetControlID(ComparisonPickingControlHint, FocusType.Passive);
            // UI Toolkit経路だけでなく、このIMGUI経路にも同じ優先権を適用する。
            // GetControlIDのイベント間順序を保ち、default control登録前に譲る。
            if (YieldComparisonPickingToNative(sceneView))
            {
                return false;
            }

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
                            selectionHasOwner: SelectionHasOwner(),
                            selfControlId: generatedControlId,
                            nearestBeforeGizmos,
                            nearestAfterGizmos);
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
            RefreshRadialTargetLookups();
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

            Omni.Logical.SceneViewRenderContext context = sceneView != null && sceneView.camera != null
                ? Omni.Logical.SceneViewViewportController.GetLastRenderedContext(sceneView.camera)
                : Omni.Logical.SceneViewRenderContext.None;
            // OverlayHiddenを最優先で見ます。RadialGlobalEditorDriver.ResolveDriverと同じ
            // ゲートで、非表示中は画面がUnity標準描画のためGPU Radialピッキングを試みません。
            bool radialVisible = state != null && state.IsRadialSceneViewActive &&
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
            in Omni.Logical.Position3 cameraPosition,
            in RadialSettings curve,
            in Omni.Logical.SceneViewRenderContext context)
        {
            RefreshRadialTargetLookups();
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
            in Omni.Logical.Position3 cameraPosition,
            in RadialSettings curve,
            in Omni.Logical.SceneViewRenderContext context,
            Event e)
        {
            RefreshRadialTargetLookups();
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

            Renderer renderer = candidate.GetComponent<Renderer>();
            if (renderer != null && s_ComparisonTargets.Contains(renderer) &&
                TryGetSelfCenteredRadialTarget(renderer, out _))
            {
                return true;
            }

            Terrain terrain = candidate.GetComponent<Terrain>();
            return terrain != null && s_ComparisonTargets.Contains(terrain) &&
                TryGetSelfCenteredRadialTerrainTarget(terrain, out _);
        }

        /// <summary>
        /// Radial対象のうち、GPUと同じ各頂点ワープをCPUで再現できるMeshRendererを取り出します。
        /// </summary>
        private static bool TryGetSelfCenteredRadialTarget(
            Renderer renderer, out ComparisonTarget target)
        {
            return TryGetTarget(renderer, out target);
        }

        /// <summary>
        /// Radial Terrainの既存格子を、自己中心選択に使える形で取り出します。
        /// </summary>
        private static bool TryGetSelfCenteredRadialTerrainTarget(
            Terrain terrain, out ComparisonTarget target)
        {
            return TryGetTerrainTarget(terrain, out target);
        }

        /// <summary>
        /// Unity標準のScene Viewと同じく、無効・非アクティブの対象を比較表示とPickingから外します。
        /// </summary>
        /// <remarks>
        /// 比較対象の一覧（<see cref="OmniComparisonTargetCatalog"/>）は、enabledやactiveで絞らない
        /// 契約です。Scene BRGは非アクティブのRendererもresidentとして保持し（描画はしない）、
        /// その恒久抑止leaseから一覧へ戻るため、ここで見ないと変形前Shading・Wireframe・
        /// Standard側Pickingだけが、実物（変形後Shading）に無い物を描いて拾います。
        /// </remarks>
        private static bool IsComparisonVisible(Renderer renderer) =>
            renderer.enabled && renderer.gameObject.activeInHierarchy;

        private static bool IsComparisonVisible(Terrain terrain) =>
            terrain.enabled && terrain.gameObject.activeInHierarchy;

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
            IReadOnlyList<Renderer> comparisonTargets = RefreshRadialTargetLookups();
            s_MarqueeHits.Clear();
            string gpuSummary = "skipped";
            int standardHitCount = 0;

            // OverlayHiddenを最優先で見ます。RadialGlobalEditorDriver.ResolveDriverと同じ
            // ゲートで、非表示中は画面がUnity標準描画のためGPU Radialピッキングを試みません。
            bool radialVisible = state != null && state.IsRadialSceneViewActive &&
                state.RadialDisplayMode != OmniMeshDisplayMode.None;
            if (radialVisible && sceneView != null && sceneView.camera != null)
            {
                Omni.Logical.SceneViewRenderContext context =
                    Omni.Logical.SceneViewViewportController.GetLastRenderedContext(sceneView.camera);
                OmniSelfCenteredRadialGpuPicker.PickStatus gpuStatus = OmniSelfCenteredRadialGpuPicker.TryPickRect(
                    sceneView, in context, rect, s_MarqueeHits);
                gpuSummary = gpuStatus + "(hits=" + s_MarqueeHits.Count + ")";
            }

            Camera viewCamera = ResolveViewCamera(sceneView);
            if (viewCamera != null)
            {
                global::UnityEngine.Vector3 warpCenter = warpCamera.transform.position;

                for (int i = 0; i < comparisonTargets.Count; i++)
                {
                    Renderer renderer = comparisonTargets[i];
                    if (renderer == null || !IsComparisonVisible(renderer))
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
                        standardHitCount++;
                    }
                }
            }

            // 比較レンダラーの対象外はUnity契約（未ワープ実Transform）のGPU矩形Pickingへ
            // 委譲します（HandleUtility.PickRectObjectsはScene BRGのPicking cullingを
            // 起動し得るため撤廃済み）。ただしRadial対象は未ワープTransformで判定される
            // ため、GPU ID Pickingの結果以外は採用しません。
            // 客観の GPU の ID 描画は、画面全体を囲んでも当たりが 0 件になり(2026-11-24、CosmicHierarchy)、変形前の物理の箱は
            // 宇宙の大きさの物の多くで取れない(89 個中 55 個)。そこで、両側とも「両方を収める」と同じ Logical の相対位置から
            // 画面の円を求め、矩形と重なる物も選びます(float の絶対座標に頼らない)。
            int logicalHitCount = AddLogicalMarqueeHits(rect, sceneView, warpCamera, in curve, state, comparisonTargets);

            s_UnityMarqueeHits.Clear();
            OmniSelfCenteredRadialGpuPicker.TryPickUnityRectDetailed(
                sceneView, rect, s_UnityMarqueeHits);
            int unityAccepted = 0;
            for (int i = 0; i < s_UnityMarqueeHits.Count; i++)
            {
                GameObject unityHit = s_UnityMarqueeHits[i];
                if (!IsSelfCenteredRadialCpuTarget(unityHit))
                {
                    AddMarqueeHit(unityHit);
                    unityAccepted++;
                }
            }

            // 目が内側にある背景(宇宙全体・銀河の球など)は、矩形を引くたびに選ばれると邪魔なので除きます(2026-11-24、利用者の判断)。
            // 変形後は距離を圧縮して全部の物を 1 点へ集めるので、変形前の側だけで外すと、その点を囲むたびに背景が選ばれていました。
            RemoveEnclosingBackgrounds(s_MarqueeHits, sceneView, out int backgroundRemoved);
            ApplySelectionSet(s_MarqueeHits, e);
            // 診断: 矩形選択を実際に行ったときの、経路ごとの当たりと、適用した直後の選択の数(picking-diagnostic で読む)。
            s_LastMarqueeSummary =
                "rect=" + rect.ToString("F0") + " gpuRadial=" + gpuSummary + " standardBox=" + standardHitCount +
                " logical=" + logicalHitCount + " backgroundRemoved=" + backgroundRemoved +
                " unityRaw=" + s_UnityMarqueeHits.Count + " unityAccepted=" + unityAccepted +
                " applied=" + s_MarqueeHits.Count + " selectionAfter=" + Selection.objects.Length +
                " shift=" + e.shift + " control=" + (e.control || e.command);
        }

        private static string s_LastMarqueeSummary = "none";

        /// <summary>診断用: 直近の実際の矩形選択の、経路ごとの当たりの数と、適用した直後の選択の数。</summary>
        internal static string LastMarqueeSummary => s_LastMarqueeSummary;

        /// <summary>
        /// 診断用: 矩形選択（<see cref="ApplyMarqueeSelection"/>）と同じ 3 つの経路の判定を、選択を変えずに行い、
        /// 経路ごとの当たりと失敗の段階を返します（2026-11-24、CosmicHierarchy で矩形選択しても何も選ばれず、理由も出なかった）。
        /// <paramref name="rect"/>は Scene View の画面の座標（点。左上が原点）です。
        /// </summary>
        internal static string DiagnoseMarquee(SceneView sceneView, Rect rect)
        {
            var text = new System.Text.StringBuilder("marquee-diagnose: rect=");
            text.Append(rect.ToString("F0"));
            OmniViewState state = sceneView != null ? OmniViewStateRegistry.GetOrCreate(sceneView) : null;
            if (state == null || sceneView.camera == null ||
                !TryResolveCurve(state, out Camera warpCamera, out RadialSettings curve))
            {
                return text.Append(" outcome=Unavailable reason=no-curve-or-camera").ToString();
            }

            IReadOnlyList<Renderer> targets = RefreshRadialTargetLookups();
            text.Append(" targets=").Append(targets.Count);

            // 1. 変形後（Radial 側）: GPU の ID 描画。
            bool radialVisible = state.IsRadialSceneViewActive && state.RadialDisplayMode != OmniMeshDisplayMode.None;
            text.Append(" radialVisible=").Append(radialVisible);
            var gpuHits = new List<GameObject>();
            if (radialVisible)
            {
                Omni.Logical.SceneViewRenderContext context =
                    Omni.Logical.SceneViewViewportController.GetLastRenderedContext(sceneView.camera);
                OmniSelfCenteredRadialGpuPicker.PickResult gpu =
                    OmniSelfCenteredRadialGpuPicker.TryPickRectDetailed(sceneView, in context, rect, gpuHits);
                text.Append(" gpuRadial=").Append(gpu.Status).Append('/').Append(gpu.FailureStage)
                    .Append("(candidates=").Append(gpu.CandidateCount).Append(",draws=").Append(gpu.DrawCount)
                    .Append(",hits=").Append(gpuHits.Count).Append(')');
                AppendNames(text, " gpuHits", gpuHits);
            }

            // 2. 変形前（Standard 側）: 物理の箱を画面へ投影して矩形と重なるか。箱が取れない物（float に収まらない物）の数も出す。
            Camera view = sceneView.camera;
            float pointsPerPixel = 1.0f / Mathf.Max(EditorGUIUtility.pixelsPerPoint, 1.0e-6f);
            int noBounds = 0, boundsOk = 0, behind = 0;
            var aabbHits = new List<GameObject>();
            for (int i = 0; i < targets.Count; i++)
            {
                Renderer renderer = targets[i];
                if (renderer == null || !IsComparisonVisible(renderer))
                {
                    continue;
                }

                if (!TryGetSafePhysicalBounds(renderer, out Bounds bounds))
                {
                    noBounds++;
                    continue;
                }

                boundsOk++;
                float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
                float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
                bool any = false;
                for (int corner = 0; corner < 8; corner++)
                {
                    var world = new global::UnityEngine.Vector3(
                        (corner & 1) == 0 ? bounds.min.x : bounds.max.x,
                        (corner & 2) == 0 ? bounds.min.y : bounds.max.y,
                        (corner & 4) == 0 ? bounds.min.z : bounds.max.z);
                    global::UnityEngine.Vector3 vp = view.WorldToViewportPoint(world);
                    if (vp.z <= 0f)
                    {
                        continue;
                    }

                    float x = vp.x * view.pixelWidth * pointsPerPixel;
                    float y = (1.0f - vp.y) * view.pixelHeight * pointsPerPixel;
                    minX = Mathf.Min(minX, x);
                    maxX = Mathf.Max(maxX, x);
                    minY = Mathf.Min(minY, y);
                    maxY = Mathf.Max(maxY, y);
                    any = true;
                }

                if (!any)
                {
                    behind++;
                    continue;
                }

                if (maxX >= rect.xMin && minX <= rect.xMax && maxY >= rect.yMin && minY <= rect.yMax)
                {
                    aabbHits.Add(renderer.gameObject);
                }
            }

            text.Append(" standardBox=(boundsOk=").Append(boundsOk).Append(",noBounds=").Append(noBounds)
                .Append(",behind=").Append(behind).Append(",hits=").Append(aabbHits.Count).Append(')');
            AppendNames(text, " standardHits", aabbHits);

            // 2b. Logical の相対位置から求めた画面の円（実際の矩形選択が足す判定）。
            s_MarqueeHits.Clear();
            int logical = AddLogicalMarqueeHits(rect, sceneView, warpCamera, in curve, state, targets);
            var logicalHits = new List<GameObject>(s_MarqueeHits);
            s_MarqueeHits.Clear();
            text.Append(" logical=").Append(logical);
            AppendNames(text, " logicalHits", logicalHits);

            // 2c. 全対象の、両側の画面の円(中心・半径)。矩形に入らない物が、なぜ入らないかを見る(Body と Glow など名前で絞れる)。
            AppendCircles(text, sceneView, warpCamera, in curve, state, targets, rect);

            // 3. Unity 標準の GPU 矩形ピッキング（比較の対象外の物）。
            var unityHits = new List<GameObject>();
            OmniSelfCenteredRadialGpuPicker.PickResult unity =
                OmniSelfCenteredRadialGpuPicker.TryPickUnityRectDetailed(sceneView, rect, unityHits);
            text.Append(" unity=").Append(unity.Status).Append('/').Append(unity.FailureStage)
                .Append("(candidates=").Append(unity.CandidateCount).Append(",hits=").Append(unityHits.Count).Append(')');
            AppendNames(text, " unityHits", unityHits);
            return text.ToString();
        }

        private static void AppendCircles(
            System.Text.StringBuilder text, SceneView sceneView, Camera warpCamera, in RadialSettings curve, OmniViewState state,
            IReadOnlyList<Renderer> targets, Rect rect)
        {
            Camera view = sceneView.camera;
            if (view == null || !Omni.Logical.RenderPose.TryResolve(warpCamera.transform, out Omni.Logical.RenderPose centerPose) ||
                !Omni.Logical.SceneViewViewportController.TryGetCameraPosition(sceneView, out Omni.Logical.Position3 eye) ||
                !Omni.Logical.Position3.TryDifference(centerPose.Position, eye, out Omni.Logical.Vector3 centerFromEye) ||
                !centerFromEye.TryToFloat3(out float3 centerFromEyeFloat))
            {
                return;
            }

            float pointsPerPixel = 1.0f / Mathf.Max(EditorGUIUtility.pixelsPerPoint, 1.0e-6f);
            var viewSize = new Vector2(view.pixelWidth * pointsPerPixel, view.pixelHeight * pointsPerPixel);
            text.Append(" circles=[");
            int shown = 0;
            for (int i = 0; i < targets.Count && shown < 400; i++)
            {
                Renderer renderer = targets[i];
                if (renderer == null || !IsComparisonVisible(renderer))
                {
                    continue;
                }

                string standard = "-";
                if (TryGetRelativeSphere(renderer, in eye, out float3 fromEye, out float radius))
                {
                    standard = TryProjectSphereToGui(fromEye, radius, view.transform.rotation, view.fieldOfView, viewSize, out Vector2 c, out float r, out ProjectionFailure why)
                        ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "({0:F0},{1:F0},r{2:F0}{3})", c.x, c.y, r, CircleIntersectsRect(c, r, rect) ? "*" : string.Empty)
                        : why.ToString();
                }

                string radial = "-";
                if (TryGetRelativeSphere(renderer, in centerPose.Position, out float3 fromCenter, out float centerRadius))
                {
                    float length = SafeLength(fromCenter);
                    if (length > 0.0f && curve.TryMapLog2Distance(math.log2(length), out float mapped) && mapped > 0.0f)
                    {
                        float scale = mapped / length;
                        radial = TryProjectSphereToGui((fromCenter * scale) + centerFromEyeFloat, centerRadius * scale, view.transform.rotation, view.fieldOfView, viewSize, out Vector2 c, out float r, out ProjectionFailure why)
                            ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "({0:F0},{1:F0},r{2:F0}{3})", c.x, c.y, r, CircleIntersectsRect(c, r, rect) ? "*" : string.Empty)
                            : why.ToString();
                    }
                }

                bool background = IsEyeInsideEnclosingShape(renderer, in eye);
                text.Append(shown > 0 ? ";" : string.Empty).Append(renderer.name).Append(" std=").Append(standard).Append(" rad=").Append(radial)
                    .Append(background ? " bg" : string.Empty);
                shown++;
            }

            text.Append(']');
        }

        private static void AppendNames(System.Text.StringBuilder text, string label, List<GameObject> objects)
        {
            if (objects.Count == 0)
            {
                return;
            }

            text.Append(label).Append("=[");
            for (int i = 0; i < objects.Count && i < 120; i++)
            {
                text.Append(i > 0 ? "," : string.Empty).Append(objects[i] != null ? objects[i].name : "null");
            }

            text.Append(objects.Count > 120 ? ",...]" : "]");
        }

        /// <summary>
        /// 目から見た相対位置<paramref name="relative"/>と半径<paramref name="radius"/>の球を、Scene View の画面（点。左上が原点）の円へ写します。
        /// 目が球の内側、または球が背後にあるときは false です（背景の物は矩形で選びません）。
        /// 半径と距離の比から求めるので、10²³ m でも float が溢れません。
        /// </summary>
        internal static bool TryProjectSphereToGui(
            float3 relative, float radius, global::UnityEngine.Quaternion cameraRotation, float verticalFovDegrees,
            Vector2 viewSizePoints, out Vector2 center, out float radiusPoints)
        {
            return TryProjectSphereToGui(
                relative, radius, cameraRotation, verticalFovDegrees, viewSizePoints, out center, out radiusPoints, out _);
        }

        /// <summary>診断用の理由: None、Behind(背後)、Inside(目が球の内側)、Invalid(値が不正)。</summary>
        internal enum ProjectionFailure
        {
            None,
            Behind,
            Inside,
            Invalid,
        }

        internal static bool TryProjectSphereToGui(
            float3 relative, float radius, global::UnityEngine.Quaternion cameraRotation, float verticalFovDegrees,
            Vector2 viewSizePoints, out Vector2 center, out float radiusPoints, out ProjectionFailure failure)
        {
            center = default;
            radiusPoints = 0.0f;
            failure = ProjectionFailure.Invalid;
            if (!math.all(math.isfinite(relative)) || !(radius >= 0.0f) || !float.IsFinite(radius) ||
                !(viewSizePoints.x > 0.0f) || !(viewSizePoints.y > 0.0f))
            {
                return false;
            }

            global::UnityEngine.Vector3 local = global::UnityEngine.Quaternion.Inverse(cameraRotation) * ToVector3(relative);
            // 目が球の内側（目から球の中心までの距離が半径以下）か、球の全体が背後か。
            float distanceToCenter = SafeLength(relative);
            if (distanceToCenter <= radius)
            {
                failure = ProjectionFailure.Inside;
                return false;
            }

            if (!(local.z > 0.0f) || local.z <= radius)
            {
                failure = local.z <= 0.0f ? ProjectionFailure.Behind : ProjectionFailure.Inside;
                return false;
            }

            float tanHalf = Mathf.Tan(verticalFovDegrees * 0.5f * Mathf.Deg2Rad);
            float aspect = viewSizePoints.x / viewSizePoints.y;
            float ndcX = local.x / (local.z * tanHalf * aspect);
            float ndcY = local.y / (local.z * tanHalf);
            center = new Vector2(
                ((ndcX * 0.5f) + 0.5f) * viewSizePoints.x,
                (0.5f - (ndcY * 0.5f)) * viewSizePoints.y);
            float ratio = radius / local.z;
            float angular = ratio / Mathf.Sqrt(Mathf.Max(1.0f - (ratio * ratio), 1.0e-12f));
            radiusPoints = angular / tanHalf * 0.5f * viewSizePoints.y;
            failure = ProjectionFailure.None;
            return float.IsFinite(center.x) && float.IsFinite(center.y) && float.IsFinite(radiusPoints);
        }

        /// <summary>円が矩形と重なるかを返します。</summary>
        internal static bool CircleIntersectsRect(Vector2 center, float radius, Rect rect)
        {
            float nearestX = Mathf.Clamp(center.x, rect.xMin, rect.xMax);
            float nearestY = Mathf.Clamp(center.y, rect.yMin, rect.yMax);
            float dx = center.x - nearestX;
            float dy = center.y - nearestY;
            return (dx * dx) + (dy * dy) <= radius * radius;
        }

        /// <summary>
        /// 客観の矩形選択で、変形前（実際の位置）と変形後（圧縮した位置）の画面の円が矩形と重なる物を選びます。
        /// 変形前は<c>P−E</c>、変形後は<c>F(P−C) − (E−C)</c>（C は設定元カメラ、E は Scene View の目）で、「両方を収める」と同じ式です。
        /// 表示していない側（None）は使いません。返り値は、この処理で足した当たりの数です。
        /// </summary>
        private static int AddLogicalMarqueeHits(
            Rect rect, SceneView sceneView, Camera warpCamera, in RadialSettings curve, OmniViewState state,
            IReadOnlyList<Renderer> targets)
        {
            Camera view = sceneView != null ? sceneView.camera : null;
            if (view == null || view.orthographic || state == null ||
                !Omni.Logical.RenderPose.TryResolve(warpCamera.transform, out Omni.Logical.RenderPose centerPose) ||
                !Omni.Logical.SceneViewViewportController.TryGetCameraPosition(sceneView, out Omni.Logical.Position3 eye) ||
                !Omni.Logical.Position3.TryDifference(centerPose.Position, eye, out Omni.Logical.Vector3 centerFromEye) ||
                !centerFromEye.TryToFloat3(out float3 centerFromEyeFloat))
            {
                return 0;
            }

            float pointsPerPixel = 1.0f / Mathf.Max(EditorGUIUtility.pixelsPerPoint, 1.0e-6f);
            var viewSize = new Vector2(view.pixelWidth * pointsPerPixel, view.pixelHeight * pointsPerPixel);
            global::UnityEngine.Quaternion rotation = view.transform.rotation;
            bool standardVisible = state.StandardDisplayMode != OmniMeshDisplayMode.None;
            bool radialVisible = state.RadialDisplayMode != OmniMeshDisplayMode.None;
            int added = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                Renderer renderer = targets[i];
                if (renderer == null || !IsComparisonVisible(renderer))
                {
                    continue;
                }

                bool hit = false;
                if (standardVisible &&
                    TryGetRelativeSphere(renderer, in eye, out float3 fromEye, out float radius) &&
                    TryProjectSphereToGui(fromEye, radius, rotation, view.fieldOfView, viewSize, out Vector2 standardCenter, out float standardRadius) &&
                    CircleIntersectsRect(standardCenter, standardRadius, rect))
                {
                    hit = true;
                }

                if (!hit && radialVisible &&
                    TryGetRelativeSphere(renderer, in centerPose.Position, out float3 fromCenter, out float centerRadius))
                {
                    float length = SafeLength(fromCenter);
                    if (length > 0.0f && float.IsFinite(length) &&
                        curve.TryMapLog2Distance(math.log2(length), out float mapped) && mapped > 0.0f)
                    {
                        float scale = mapped / length;
                        // F(P−C) − (E−C) = F(P−C) + (C−E)
                        float3 mappedFromEye = (fromCenter * scale) + centerFromEyeFloat;
                        if (TryProjectSphereToGui(mappedFromEye, centerRadius * scale, rotation, view.fieldOfView, viewSize, out Vector2 radialCenter, out float radialRadius) &&
                            CircleIntersectsRect(radialCenter, radialRadius, rect))
                        {
                            hit = true;
                        }
                    }
                }

                if (hit && !s_MarqueeHits.Contains(renderer.gameObject))
                {
                    s_MarqueeHits.Add(renderer.gameObject);
                    added++;
                }
            }

            return added;
        }

        /// <summary>選択中の物の輪郭の円を、いちどに描く数の上限(重なって読めなくなるのを避けます)。</summary>
        internal const int SelectionRingMaxCount = 60;

        /// <summary>輪郭の円のうち、名前を添える数の上限。</summary>
        internal const int SelectionRingLabelMaxCount = 12;

        internal const float SelectionRingMinRadiusPoints = 8.0f;
        internal const float SelectionRingMaxRadiusPoints = 20000.0f;

        /// <summary>
        /// 輪郭の円の半径(画面の点)を、見える範囲へ収めます。小さすぎる物は点として消えないよう最小の大きさにし、
        /// 近すぎる物は円の頂点が溢れないよう上限で止めます。
        /// </summary>
        internal static float ClampSelectionRingRadius(float radiusPoints)
        {
            return float.IsFinite(radiusPoints)
                ? Mathf.Clamp(radiusPoints, SelectionRingMinRadiusPoints, SelectionRingMaxRadiusPoints)
                : SelectionRingMinRadiusPoints;
        }

        private const int SelectionRingSegments = 48;
        private static readonly global::UnityEngine.Vector3[] s_SelectionRingPoints =
            new global::UnityEngine.Vector3[SelectionRingSegments + 1];
        private static GUIStyle s_SelectionRingLabelStyle;

        /// <summary>
        /// 選択中の物の外接球を、画面の円と名前で示します。
        /// 頂点が多い物(宇宙の球は 13 万個)は、CPU で毎フレーム変形する選択の輪郭を省くため、何を選んでいるか分からなくなります。
        /// そこで、矩形選択と同じ Logical の相対位置から求めた円を、変形前は青、変形後は橙で描きます(明るさだけ点滅)。
        /// 目が内側にある背景の物と、背後・画面外の物は描きません。
        /// </summary>
        private static void DrawSelectionRings(OmniViewState state, SceneView sceneView, Camera warpCamera, in RadialSettings curve)
        {
            GameObject[] selected = Selection.gameObjects;
            Camera view = sceneView != null ? sceneView.camera : null;
            if (selected == null || selected.Length == 0 || view == null || view.orthographic || state == null ||
                !Omni.Logical.RenderPose.TryResolve(warpCamera.transform, out Omni.Logical.RenderPose centerPose) ||
                !Omni.Logical.SceneViewViewportController.TryGetCameraPosition(sceneView, out Omni.Logical.Position3 eye) ||
                !Omni.Logical.Position3.TryDifference(centerPose.Position, eye, out Omni.Logical.Vector3 centerFromEye) ||
                !centerFromEye.TryToFloat3(out float3 centerFromEyeFloat))
            {
                return;
            }

            bool standardVisible = state.StandardDisplayMode != OmniMeshDisplayMode.None;
            bool radialVisible = state.RadialDisplayMode != OmniMeshDisplayMode.None;
            if (!standardVisible && !radialVisible)
            {
                return;
            }

            float pointsPerPixel = 1.0f / Mathf.Max(EditorGUIUtility.pixelsPerPoint, 1.0e-6f);
            var viewSize = new Vector2(view.pixelWidth * pointsPerPixel, view.pixelHeight * pointsPerPixel);
            var viewRect = new Rect(0.0f, 0.0f, viewSize.x, viewSize.y);
            global::UnityEngine.Quaternion rotation = view.transform.rotation;
            float pulse = (Mathf.Sin((float)EditorApplication.timeSinceStartup * 6.0f) + 1.0f) * 0.5f;

            s_SelectionRingLabelStyle ??= new GUIStyle(EditorStyles.boldLabel) { fontSize = 11, clipping = TextClipping.Overflow };
            Matrix4x4 savedMatrix = Handles.matrix;
            Color savedColor = Handles.color;
            Handles.BeginGUI();
            Handles.matrix = Matrix4x4.identity;
            try
            {
                int rings = 0;
                int labels = 0;
                for (int i = 0; i < selected.Length && rings < SelectionRingMaxCount; i++)
                {
                    Renderer renderer = selected[i] != null ? selected[i].GetComponent<Renderer>() : null;
                    if (renderer == null || !s_ComparisonTargets.Contains(renderer) || !IsComparisonVisible(renderer) ||
                        IsEyeInsideEnclosingShape(renderer, in eye))
                    {
                        continue;
                    }

                    if (standardVisible &&
                        TryGetRelativeSphere(renderer, in eye, out float3 fromEye, out float radius) &&
                        TryProjectSphereToGui(fromEye, radius, rotation, view.fieldOfView, viewSize, out Vector2 standardCenter, out float standardRadius))
                    {
                        rings += DrawSelectionRing(
                            standardCenter, standardRadius, viewRect, StandardColor, pulse, renderer.name, "変形前", ref labels);
                    }

                    if (radialVisible &&
                        TryGetRelativeSphere(renderer, in centerPose.Position, out float3 fromCenter, out float centerRadius))
                    {
                        float length = SafeLength(fromCenter);
                        if (length > 0.0f && float.IsFinite(length) &&
                            curve.TryMapLog2Distance(math.log2(length), out float mapped) && mapped > 0.0f)
                        {
                            float scale = mapped / length;
                            if (TryProjectSphereToGui(
                                    (fromCenter * scale) + centerFromEyeFloat, centerRadius * scale, rotation, view.fieldOfView, viewSize,
                                    out Vector2 radialCenter, out float radialRadius))
                            {
                                rings += DrawSelectionRing(
                                    radialCenter, radialRadius, viewRect, RadialColor, pulse, renderer.name, "変形後", ref labels);
                            }
                        }
                    }
                }
            }
            finally
            {
                Handles.EndGUI();
                Handles.matrix = savedMatrix;
                Handles.color = savedColor;
            }
        }

        /// <summary>円を 1 つ描き、名前の上限内なら名前も添えます。描いたら 1、画面外で描かなかったら 0 を返します。</summary>
        private static int DrawSelectionRing(
            Vector2 center, float radiusPoints, Rect viewRect, Color baseColor, float pulse, string objectName, string sideName,
            ref int labels)
        {
            float radius = ClampSelectionRingRadius(radiusPoints);
            if (!CircleIntersectsRect(center, radius, viewRect))
            {
                return 0;
            }

            Color color = ResolveSelectedWireColor(new Color(baseColor.r, baseColor.g, baseColor.b, 1.0f), pulse);
            for (int i = 0; i <= SelectionRingSegments; i++)
            {
                float angle = (i % SelectionRingSegments) * (Mathf.PI * 2.0f / SelectionRingSegments);
                s_SelectionRingPoints[i] = new global::UnityEngine.Vector3(
                    center.x + (Mathf.Cos(angle) * radius), center.y + (Mathf.Sin(angle) * radius), 0.0f);
            }

            Handles.color = color;
            Handles.DrawAAPolyLine(3.0f, s_SelectionRingPoints);
            if (labels < SelectionRingLabelMaxCount)
            {
                labels++;
                // 名前は、円の右上に置きます。円が画面の右端なら、はみ出さないよう画面の中へ寄せます。
                float x = Mathf.Clamp(center.x + (radius * 0.7071f) + 4.0f, 2.0f, Mathf.Max(viewRect.width - 160.0f, 2.0f));
                float y = Mathf.Clamp(center.y - (radius * 0.7071f) - 18.0f, 2.0f, Mathf.Max(viewRect.height - 20.0f, 2.0f));
                var rect = new Rect(x, y, 200.0f, 18.0f);
                string text = objectName + "(" + sideName + ")";
                Color savedContent = GUI.contentColor;
                GUI.contentColor = Color.black;
                GUI.Label(new Rect(rect.x + 1.0f, rect.y + 1.0f, rect.width, rect.height), text, s_SelectionRingLabelStyle);
                GUI.contentColor = color;
                GUI.Label(rect, text, s_SelectionRingLabelStyle);
                GUI.contentColor = savedContent;
            }

            return 1;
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
            Rect rect, Bounds bounds, Camera viewCamera, global::UnityEngine.Vector3 warpCenter,
            in RadialSettings curve, bool warped)
        {
            global::UnityEngine.Vector3 min = bounds.min;
            global::UnityEngine.Vector3 max = bounds.max;

            float minX = float.PositiveInfinity;
            float minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;
            float maxY = float.NegativeInfinity;
            bool any = false;

            for (int corner = 0; corner < 8; corner++)
            {
                var world = new global::UnityEngine.Vector3(
                    (corner & 1) == 0 ? min.x : max.x,
                    (corner & 2) == 0 ? min.y : max.y,
                    (corner & 4) == 0 ? min.z : max.z);

                if (warped)
                {
                    if (!Omni.Logical.Vector3.TryFromFloat3(
                            ToFloat3(world - warpCenter), out Omni.Logical.Vector3 relative) ||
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
            s_ComparisonTargets.Refresh();
            return s_ComparisonTargets.Renderers;
        }

        /// <summary>
        /// Standard/Radial比較表示に使えるMesh/Terrainの正本が現在1件以上あるかを返します。
        /// オーバーレイの「Radial対象なし」警告も描画側と同じBRG対応一覧で判定します。
        /// </summary>
        internal static bool HasEffectiveComparisonTargets()
        {
            RefreshRadialTargetLookups();
            return s_ComparisonTargets.HasTargets;
        }

        /// <summary>BRG所有Rendererが比較対象へ統合されることを固定するテスト入口です。</summary>
        internal static bool IsEffectiveRadialTargetForTesting(Renderer renderer)
        {
            RefreshRadialTargetLookups();
            return s_ComparisonTargets.Contains(renderer);
        }

        /// <summary>比較表示の描画とPickingがRendererを対象として扱うかを返すテスト入口です。</summary>
        internal static bool IsDrawnComparisonTargetForTesting(Renderer renderer)
        {
            RefreshRadialTargetLookups();
            return TryGetTarget(renderer, out _);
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

            IReadOnlyList<Terrain> terrains = s_ComparisonTargets.Terrains;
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
            in Omni.Logical.RenderPose pose,
            in Omni.Logical.Position3 cameraPosition,
            in Bounds localBounds,
            in SelfCenteredSelectionFrustum frustum)
        {
            if (!frustum.IsValid ||
                !pose.TryGetWorldAabb(localBounds, out Omni.Logical.Aabb bounds) ||
                !Omni.Logical.Position3.TryDifference(
                    bounds.Center, cameraPosition, out Omni.Logical.Vector3 center) ||
                !TryExpandSelfCenteredSelectionExtents(
                    bounds.Extents, out Omni.Logical.Vector3 extents))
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
            in Omni.Logical.Vector3 source, out Omni.Logical.Vector3 expanded)
        {
            expanded = Omni.Logical.Vector3.Zero;
            if (!Omni.Logical.Scalar.TryFromFloat(
                    SelfCenteredSelectionFrustumRelativeExtentPadding,
                    out Omni.Logical.Scalar relativePadding) ||
                !TryExpandSelfCenteredSelectionExtent(
                    source.X, relativePadding, out Omni.Logical.Scalar x) ||
                !TryExpandSelfCenteredSelectionExtent(
                    source.Y, relativePadding, out Omni.Logical.Scalar y) ||
                !TryExpandSelfCenteredSelectionExtent(
                    source.Z, relativePadding, out Omni.Logical.Scalar z))
            {
                return false;
            }

            expanded = new Omni.Logical.Vector3(x, y, z);
            return true;
        }

        private static bool TryExpandSelfCenteredSelectionExtent(
            in Omni.Logical.Scalar source,
            in Omni.Logical.Scalar relativePadding,
            out Omni.Logical.Scalar expanded)
        {
            expanded = Omni.Logical.Scalar.Zero;
            if (source.IsNegative ||
                !Omni.Logical.Scalar.TryMultiply(source, relativePadding, out Omni.Logical.Scalar padding))
            {
                return false;
            }

            if (padding < Omni.Logical.Scalar.One)
            {
                padding = Omni.Logical.Scalar.One;
            }

            return Omni.Logical.Scalar.TryAdd(source, padding, out expanded);
        }

        private static bool TryIsSelfCenteredAabbOutsidePlane(
            in Omni.Logical.Vector3 center,
            in Omni.Logical.Vector3 extents,
            in Omni.Logical.Vector3 inwardPlane,
            out bool outside)
        {
            outside = false;
            if (!TryGetAbsoluteSelfCenteredVector(
                    inwardPlane, out Omni.Logical.Vector3 absolutePlane) ||
                !Omni.Logical.Vector3.TryDot(inwardPlane, center, out Omni.Logical.Scalar signedCenter) ||
                !Omni.Logical.Vector3.TryDot(absolutePlane, extents, out Omni.Logical.Scalar support) ||
                !Omni.Logical.Scalar.TryAdd(signedCenter, support, out Omni.Logical.Scalar maximum))
            {
                return false;
            }

            outside = maximum < Omni.Logical.Scalar.Zero;
            return true;
        }

        private static bool TryGetAbsoluteSelfCenteredVector(
            in Omni.Logical.Vector3 source, out Omni.Logical.Vector3 absolute)
        {
            absolute = Omni.Logical.Vector3.Zero;
            if (!TryGetAbsoluteSelfCenteredScalar(source.X, out Omni.Logical.Scalar x) ||
                !TryGetAbsoluteSelfCenteredScalar(source.Y, out Omni.Logical.Scalar y) ||
                !TryGetAbsoluteSelfCenteredScalar(source.Z, out Omni.Logical.Scalar z))
            {
                return false;
            }

            absolute = new Omni.Logical.Vector3(x, y, z);
            return true;
        }

        private static bool TryGetAbsoluteSelfCenteredScalar(
            in Omni.Logical.Scalar source, out Omni.Logical.Scalar absolute)
        {
            if (!source.IsNegative)
            {
                absolute = source;
                return true;
            }

            return Omni.Logical.Scalar.TryNegate(source, out absolute);
        }

        private static bool TryRaycastSelfCenteredRadialTargets(
            Ray cameraRelativeRay,
            Camera viewCamera,
            in Omni.Logical.SceneViewRenderContext context,
            in Omni.Logical.Position3 cameraPosition,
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
                    !RadialGlobalRenderSystem.TryResolveRenderPose(
                        renderer, viewCamera, in context, out Omni.Logical.RenderPose pose))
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

            IReadOnlyList<Terrain> terrains = s_ComparisonTargets.Terrains;
            for (int i = 0; i < terrains.Count; i++)
            {
                Terrain terrain = terrains[i];
                if (!TryGetSelfCenteredRadialTerrainTarget(terrain, out ComparisonTarget target) ||
                    !Omni.Logical.RenderPose.TryResolve(terrain.transform, out Omni.Logical.RenderPose pose))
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
        /// 実際のScene View経路はカメラ固有の<see cref="RadialGlobalRenderSystem.TryResolveRenderPose"/>
        /// を使います。この入口はカメラを持たないEditModeテスト用なので、通常の
        /// <see cref="Omni.Logical.RenderPose.TryResolve(global::UnityEngine.Transform, out Omni.Logical.RenderPose)"/>で姿勢を解決します。
        /// 公開ランタイムAPIではありません。
        /// </remarks>
        internal static bool TryRaycastSelfCenteredRadialTargetsForTesting(
            Ray cameraRelativeRay,
            in Omni.Logical.Position3 logicalCameraPosition,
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
                        renderer, out global::UnityEngine.Vector3[] vertices, out int[] triangles) ||
                    !Omni.Logical.RenderPose.TryResolve(renderer.transform, out Omni.Logical.RenderPose pose))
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
            in Omni.Logical.RenderPose pose,
            in Omni.Logical.Position3 cameraPosition,
            in RadialSettings curve,
            global::UnityEngine.Vector3[] localVertices,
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
            int vertexCount = global::System.Math.Min(
                s_SelfCenteredMappedVertices.Count, s_SelfCenteredMappedValidity.Count);
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                if (!TryGetSelfCenteredMappedVertex(
                        triangles[t], vertexCount, out global::UnityEngine.Vector3 a) ||
                    !TryGetSelfCenteredMappedVertex(
                        triangles[t + 1], vertexCount, out global::UnityEngine.Vector3 b) ||
                    !TryGetSelfCenteredMappedVertex(
                        triangles[t + 2], vertexCount, out global::UnityEngine.Vector3 c))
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
            in Omni.Logical.RenderPose pose,
            in Omni.Logical.Position3 cameraPosition,
            in RadialSettings curve,
            global::UnityEngine.Vector3[] localVertices)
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
            int vertexCount = global::System.Math.Min(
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
            int index, int vertexCount, out global::UnityEngine.Vector3 vertex)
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
            Renderer renderer, out global::UnityEngine.Vector3[] vertices, out int[] triangles)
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
            global::UnityEngine.Vector3 origin = source.origin;
            global::UnityEngine.Vector3 direction = source.direction;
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

            global::UnityEngine.Vector3[] vertices = target.LocalVertices;
            int[] triangles = target.Triangles;
            if (vertices == null || triangles == null)
            {
                return false;
            }

            Matrix4x4 localToWorld = target.LocalToWorld;
            bool found = false;

            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                global::UnityEngine.Vector3 a = localToWorld.MultiplyPoint3x4(vertices[triangles[t]]);
                global::UnityEngine.Vector3 b = localToWorld.MultiplyPoint3x4(vertices[triangles[t + 1]]);
                global::UnityEngine.Vector3 c = localToWorld.MultiplyPoint3x4(vertices[triangles[t + 2]]);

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
        internal static bool TryIntersectTriangle(
            Ray ray, global::UnityEngine.Vector3 a, global::UnityEngine.Vector3 b, global::UnityEngine.Vector3 c, out float distance)
        {
            distance = 0f;

            global::UnityEngine.Vector3 edge1 = b - a;
            global::UnityEngine.Vector3 edge2 = c - a;
            global::UnityEngine.Vector3 pv = global::UnityEngine.Vector3.Cross(ray.direction, edge2);
            float determinant = global::UnityEngine.Vector3.Dot(edge1, pv);

            // レイと三角形が平行。スケールに依存しない閾値にするため相対量で見ます。
            if (Mathf.Abs(determinant) < 1e-12f)
            {
                return false;
            }

            float inverse = 1f / determinant;
            global::UnityEngine.Vector3 tv = ray.origin - a;
            float u = global::UnityEngine.Vector3.Dot(tv, pv) * inverse;
            if (u < 0f || u > 1f)
            {
                return false;
            }

            global::UnityEngine.Vector3 qv = global::UnityEngine.Vector3.Cross(tv, edge1);
            float v = global::UnityEngine.Vector3.Dot(ray.direction, qv) * inverse;
            if (v < 0f || u + v > 1f)
            {
                return false;
            }

            distance = global::UnityEngine.Vector3.Dot(edge2, qv) * inverse;
            return distance > 0f;
        }

        /// <summary>
        /// この Scene View が実際に使っているワープ中心カメラとカーブを解決します。
        /// </summary>
        /// <remarks>
        /// 実効カメラを求める経路は <see cref="Omni.Logical.WarpCameraSelection.Resolve"/> だけに
        /// 限定します。ここがズレると Radial 側が GPU の実物と重ならず、比較の意味が
        /// 失われます。
        /// </remarks>
        private static bool TryResolveCurve(
            OmniViewState state, out Camera warpCamera, out RadialSettings curve)
        {
            curve = default;
            warpCamera = Omni.Logical.WarpCameraSelection.Resolve(state);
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
            global::UnityEngine.Vector3 warpCenter = warpCamera.transform.position;

            // Connection Wire のパルス色は時刻だけに依存するため、対象ごとに再計算せず
            // フレームに1回だけ求めます（旧CPU版は接続線を描くたびに同じ式を再計算していました）。
            Color connectorColor = default;
            if (state.ConnectionWireEnabled)
            {
                float pulse = (Mathf.Sin((float)EditorApplication.timeSinceStartup * 3.0f) + 1.0f) * 0.5f;
                connectorColor = Color.Lerp(ConnectorColorLow, ConnectorColorHigh, pulse);
            }

            ComparisonMarkers.Targets.Begin();
            IReadOnlyList<Renderer> radialTargets = RefreshRadialTargetLookups();
            ComparisonMarkers.Targets.End();
            s_SafeBoundsCache.TrimTo(radialTargets.Count);

            // 画面外は描く意味が無いので落とします。実シーンでは対象の大半が画面外なので
            // これが最も効きます。判定はワープ前とワープ後の**両方**の境界で行い、
            // どちらかが視錐台に入っていれば候補にします。Standard 側はワープ前の位置に、
            // Radial 側はワープ後の位置に描かれるため、片方だけで切ると
            // **もう片方が見えているのに落ちます**（候補リストは両側で共有しているため、
            // ここで落ちると2つ同時に消えます）。
            GeometryUtility.CalculateFrustumPlanes(sceneView.camera, s_FrustumPlanes);
            global::UnityEngine.Vector3 viewPosition = sceneView.camera.transform.position;

            s_Candidates.Clear();
            ComparisonMarkers.Candidates.Begin();
            s_CheckStandardSide = state.StandardDisplayMode != OmniMeshDisplayMode.None ||
                state.ConnectionWireEnabled;
            s_CheckRadialSide = state.RadialDisplayMode != OmniMeshDisplayMode.None ||
                state.ConnectionWireEnabled;
            if (!s_CheckStandardSide && !s_CheckRadialSide)
            {
                // 両方None: 描く物が無いので、選択の輪郭（候補が選択のみ）用に両側を見ます。
                s_CheckStandardSide = true;
                s_CheckRadialSide = true;
            }

            // 選択外の対象にも描く物があるのはStandard表示・Radial Wireframe・接続線だけです。
            // 既定のStandard=None／Radial=Shadingでは選択中の輪郭しか描かないため、全対象の
            // 論理姿勢を毎Repaint解決せず、選択中の対象だけを候補にします（GardenSceneの
            // 約4,200 Rendererでは全走査がRepaintごとに約100msかかり、操作が重くなっていた）。
            bool selectionOnly = !DrawsUnselectedTargets(
                state.StandardDisplayMode, state.RadialDisplayMode, state.ConnectionWireEnabled);
            if (selectionOnly)
            {
                foreach (GameObject selected in s_SelectedObjects)
                {
                    if (selected == null)
                    {
                        continue;
                    }

                    if (selected.TryGetComponent(out Renderer renderer) &&
                        s_ComparisonTargets.Contains(renderer))
                    {
                        AddRendererCandidate(renderer, warpCenter, curve, viewPosition);
                    }

                    if (selected.TryGetComponent(out Terrain terrain) &&
                        s_ComparisonTargets.Contains(terrain))
                    {
                        AddTerrainCandidate(terrain, warpCenter, curve, viewPosition);
                    }
                }
            }
            else
            {
                for (int i = 0; i < radialTargets.Count; i++)
                {
                    AddRendererCandidate(radialTargets[i], warpCenter, curve, viewPosition);
                }

                IReadOnlyList<Terrain> radialTerrains = s_ComparisonTargets.Terrains;
                for (int i = 0; i < radialTerrains.Count; i++)
                {
                    AddTerrainCandidate(radialTerrains[i], warpCenter, curve, viewPosition);
                }
            }

            ComparisonMarkers.Candidates.End();

            // 近い順に描きます。予算で打ち切られるのが常に「遠くて小さく見える物」に
            // なるようにするためです。
            ComparisonMarkers.Loop.Begin();
            // Standard Shading のプロキシは MaxStandardProxies 個までなので、それを超えるときは、画面で大きく見える物
            // （目からの距離 ÷ 大きさが小さい物）から選びます。以前は距離だけで並べていましたが、原点から遠い Scene
            // （EarthToMoon）では安全な境界が求まらず距離が全部 0 になり、小さな物が先に選ばれて、大きな発射台の
            // 円盤にプロキシが付かず、変形前が何も見えませんでした（2026-11-23）。
            if (state.StandardDisplayMode == OmniMeshDisplayMode.Shading && s_Candidates.Count > MaxStandardProxies)
            {
                RankCandidatesByApparentSize(sceneView);
            }

            s_Candidates.Sort(static (a, b) => a.SqrDistance.CompareTo(b.SqrDistance));

            int drawnVertices = 0;
            s_SkippedCount = 0;
            s_BudgetSkippedCount = 0;
            s_StandardProxiesThisFrame = 0;

            for (int i = 0; i < s_Candidates.Count; i++)
            {
                (_, Renderer renderer, Terrain terrain) = s_Candidates[i];

                ComparisonMarkers.Resolve.Begin();
                bool resolved = renderer != null
                    ? TryGetTarget(renderer, out ComparisonTarget target)
                    : TryGetTerrainTarget(terrain, out target);
                ComparisonMarkers.Resolve.End();
                if (!resolved)
                {
                    continue;
                }

                if (!TryDrawTarget(
                        target, warpCamera, sceneView, warpCenter, curve, state, connectorColor,
                        ref linesDrawn, ref drawnVertices))
                {
                    s_SkippedCount += s_Candidates.Count - i;
                    break;
                }
            }

            ComparisonMarkers.Loop.End();
            s_SkippedCount += s_BudgetSkippedCount;
            s_CandidateCount = s_Candidates.Count;
            // 選択だけを走査した回の件数は「画面内の比較対象数」ではないため、
            // Overlayが「画面内に対象がありません」と断定しないよう無効として公開します。
            s_StatsValid = !selectionOnly;
            s_Candidates.Clear();
        }

        /// <summary>
        /// 選択されていない比較対象にも何かを描く表示設定かを返します。
        /// </summary>
        /// <remarks>
        /// Standard側はWireframe・Shadingプロキシとも全対象に描き、Radial側はWireframeだけが
        /// 全対象に描きます。Radial=Shadingは実物のGPU描画をそのまま使い、選択中の輪郭だけを
        /// 足します。接続線は全対象に描きます。
        /// </remarks>
        internal static bool DrawsUnselectedTargets(
            OmniMeshDisplayMode standardDisplayMode,
            OmniMeshDisplayMode radialDisplayMode,
            bool connectionWireEnabled)
        {
            return standardDisplayMode != OmniMeshDisplayMode.None ||
                radialDisplayMode == OmniMeshDisplayMode.Wireframe ||
                connectionWireEnabled;
        }

        /// <summary>
        /// 候補の並べ替えの値を「目からの距離 ÷ 外接球の半径」の二乗（小さいほど画面で大きい）へ置き換えます。
        /// 位置は Logical の差で求めるので、原点から遠くても求まります。求まらない物は最後へ回します。
        /// </summary>
        private static void RankCandidatesByApparentSize(SceneView sceneView)
        {
            if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(sceneView, out Omni.Logical.Position3 eye))
            {
                return;
            }

            for (int i = 0; i < s_Candidates.Count; i++)
            {
                (float sqrDistance, Renderer renderer, Terrain terrain) = s_Candidates[i];
                float key = float.MaxValue;
                if (renderer != null &&
                    TryGetRelativeSphere(renderer, in eye, out float3 relative, out float radius) && radius > 0.0f)
                {
                    // 距離と半径の比を先に求めてから 2 乗する(それぞれを 2 乗すると、宇宙の大きさで float が溢れる)。
                    float ratio = SafeLength(relative) / radius;
                    key = ratio * ratio;
                }

                s_Candidates[i] = (key, renderer, terrain);
            }
        }

        /// <summary>Rendererが視錐台に入っていれば比較候補へ加えます。</summary>
        private static void AddRendererCandidate(
            Renderer renderer,
            global::UnityEngine.Vector3 warpCenter,
            in RadialSettings curve,
            global::UnityEngine.Vector3 viewPosition)
        {
            if (renderer == null)
            {
                return;
            }

            float sqrDistance=0.0f;
            if(TryGetSafePhysicalBounds(renderer,out Bounds bounds)&&
                !IsVisibleEitherWay(
                    bounds,warpCenter,curve,viewPosition,out sqrDistance))
            {
                return;
            }

            s_Candidates.Add((sqrDistance, renderer, null));
        }

        /// <summary>Terrainが視錐台に入っていれば比較候補へ加えます。</summary>
        private static void AddTerrainCandidate(
            Terrain terrain,
            global::UnityEngine.Vector3 warpCenter,
            in RadialSettings curve,
            global::UnityEngine.Vector3 viewPosition)
        {
            if (terrain == null)
            {
                return;
            }

            // Terrain は Renderer 派生ではないため bounds を自前で組みます。
            TerrainData data = terrain.terrainData;
            if (data == null)
            {
                return;
            }

            global::UnityEngine.Vector3 size = data.size;
            var bounds = new Bounds(terrain.transform.position + (size * 0.5f), size);
            if (!IsVisibleEitherWay(
                    bounds, warpCenter, curve, viewPosition, out float sqrDistance))
            {
                return;
            }

            s_Candidates.Add((sqrDistance, null, terrain));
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
            global::UnityEngine.Vector3 warpCenter,
            in RadialSettings curve,
            global::UnityEngine.Vector3 viewPosition,
            out float sqrDistance)
        {
            bool unwarpedVisible = TestFrustum(source);
            float unwarpedSqr = (source.center - viewPosition).sqrMagnitude;

            if (!s_CheckRadialSide)
            {
                sqrDistance = unwarpedSqr;
                return unwarpedVisible;
            }

            if (!TryGetWarpedBounds(source, warpCenter, curve, out Bounds warped))
            {
                // ワープ後が求まらないときはワープ前の判定だけで通します
                // （安全側＝描く方へ倒す。落とすと理由の分からない消失になります）。
                sqrDistance = unwarpedSqr;
                return unwarpedVisible;
            }

            bool warpedVisible = TestFrustum(warped);
            if (!s_CheckStandardSide)
            {
                // Standardを描かないとき、ワープ前の位置が視錐台に入っているかは関係しません。
                sqrDistance = warpedVisible ? (warped.center - viewPosition).sqrMagnitude : 0.0f;
                return warpedVisible;
            }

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
        /// 視錐台とAABBの交差判定です（<see cref="GeometryUtility.TestPlanesAABB"/>と同じ判定を
        /// ネイティブ呼び出しなしで行います。対象数ぶん毎Repaint呼ぶため）。
        /// </summary>
        private static bool TestFrustum(in Bounds bounds)
        {
            global::UnityEngine.Vector3 center = bounds.center;
            global::UnityEngine.Vector3 extents = bounds.extents;
            for (int i = 0; i < s_FrustumPlanes.Length; i++)
            {
                global::UnityEngine.Vector3 normal = s_FrustumPlanes[i].normal;
                float distance = s_FrustumPlanes[i].distance;
                float radius =
                    (extents.x * Mathf.Abs(normal.x)) +
                    (extents.y * Mathf.Abs(normal.y)) +
                    (extents.z * Mathf.Abs(normal.z));
                float signedDistance =
                    (normal.x * center.x) + (normal.y * center.y) + (normal.z * center.z) + distance;
                if (signedDistance + radius < 0.0f)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// UnityのRenderer.boundsを生成せず、論理姿勢とMeshアセットBoundsだけから安全な
        /// 物理Boundsを組み立てます。安全域外は呼び出し側で論理経路へ回します。
        /// </summary>
        private static bool TryGetSafePhysicalBounds(Renderer renderer,out Bounds bounds)
        {
            bounds=default;
            if(!Omni.Logical.RenderProxyRegistry.TryGetLocalBounds(renderer,out Bounds localBounds)||
                !s_SafeBoundsCache.TryGet(renderer,in localBounds,out SafeBoundsValue value))
            {
                return false;
            }

            bounds=value.Bounds;
            return value.BoundsOk;
        }

        /// <summary>
        /// 比較packetが使う論理姿勢を返します。鍵を毎回検証するので、候補収集の後に姿勢が変わっても
        /// 古い値は返りません（収集済みという前提には頼りません）。
        /// </summary>
        private static bool TryGetCachedPose(Renderer renderer,out Omni.Logical.RenderPose pose)
        {
            pose=default;
            if(!Omni.Logical.RenderProxyRegistry.TryGetLocalBounds(renderer,out Bounds localBounds)||
                !s_SafeBoundsCache.TryGet(renderer,in localBounds,out SafeBoundsValue value)||
                !value.PoseValid)
            {
                return false;
            }

            pose=value.Pose;
            return true;
        }

        private static bool ComputeSafeBoundsValue(
            Renderer renderer,in Bounds localBounds,out SafeBoundsValue value)
        {
            value=default;
            value.PoseValid=Omni.Logical.RenderPose.TryResolve(renderer.transform,out value.Pose);
            if(!value.PoseValid)
            {
                return true;
            }

            Omni.Logical.PhysicalSafetyResult safety=
                Omni.Logical.PhysicalSafety.Evaluate(in value.Pose,in localBounds);
            if(!safety.IsSafe)
            {
                return true;
            }

            float3 center=(safety.Minimum+safety.Maximum)*0.5f;
            float3 extents=(safety.Maximum-safety.Minimum)*0.5f;
            if(!math.all(math.isfinite(center))||!math.all(math.isfinite(extents)))
            {
                return true;
            }

            value.Bounds=new Bounds(
                ToVector3(center),ToVector3(extents*2.0f));
            value.BoundsOk=true;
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
            global::UnityEngine.Vector3 warpCenter,
            in RadialSettings curve,
            out Bounds warped)
        {
            var relative = new float3(
                source.center.x - warpCenter.x,
                source.center.y - warpCenter.y,
                source.center.z - warpCenter.z);

            // 境界の近似にはfloatの物理差分で足ります。Logical固定小数への変換とTryProjectは
            // 対象数ぶん毎Repaint呼ぶと重い（約4µs/個）ため、同じ写像（方向を保存して距離だけ
            // 再写像）をfloatで求め、求まらないときだけ従来のLogical経路へ戻します。
            float3 mapped;
            float log2Scale;
            float relativeLength = math.length(relative);
            float log2Length = math.log2(relativeLength);
            if (relativeLength > 0.0f && float.IsFinite(relativeLength) &&
                curve.TryMapLog2Distance(log2Length, out float mappedDistance) &&
                mappedDistance > 0.0f)
            {
                mapped = relative * (mappedDistance / relativeLength);
                log2Scale = math.log2(mappedDistance) - log2Length;
            }
            else if (!Omni.Logical.Vector3.TryFromFloat3(relative, out Omni.Logical.Vector3 logicalRelative) ||
                !curve.TryProject(logicalRelative, out mapped, out log2Scale))
            {
                warped = default;
                return false;
            }

            global::UnityEngine.Vector3 center = warpCenter + ToVector3(mapped);

            float sourceDiameter = source.extents.magnitude * 2.0f;
            if (!(sourceDiameter > 0.0f))
            {
                warped = default;
                return false;
            }

            float diameter = sourceDiameter * Mathf.Pow(2.0f, log2Scale);
            if (!float.IsFinite(diameter) || diameter <= 0.0f)
            {
                warped = default;
                return false;
            }

            warped = new Bounds(center, new global::UnityEngine.Vector3(diameter, diameter, diameter));
            return true;
        }

        /// <summary>
        /// 予算内なら1件描き、予算を使い切ったら false を返します（呼び出し側は打ち切る）。
        /// </summary>
        private static bool TryDrawTarget(
            in ComparisonTarget target,
            Camera warpCamera,
            SceneView sceneView,
            global::UnityEngine.Vector3 warpCenter,
            in RadialSettings curve,
            OmniViewState state,
            Color connectorColor,
            ref int linesDrawn,
            ref int drawnVertices)
        {
            // MaxVerticesPerObject / MaxVerticesPerFrame は**CPU頂点処理の予算**です。
            // Standard=Shading のプロキシは Mesh とマテリアルの参照を差すだけでCPU頂点処理が
            // 無いので、頂点予算の判定より前に通します。ただしプロキシは対象ごとに固有の
            // MaterialPropertyBlockを持つ通常のRendererとして描かれるため、数千個を同時に出すと
            // GPUへ渡す描画ごとの定数がGraphics Ring Bufferを使い切り、GPUが数秒止まって
            // D3D12デバイスが失われます（実測。Editorがクラッシュした）。そのため、近い順に
            // MaxStandardProxies個までで打ち切ります（打ち切った分は「描画していません」に数えます）。
            bool standardShading = state.StandardDisplayMode == OmniMeshDisplayMode.Shading;
            if (standardShading)
            {
                // 上限を超えた対象は、プロキシだけを作らず（「描画していません」に数える）、GPU で描く
                // Wireframe と接続線は続けて描きます。以前はここで打ち切り、遠い物（変形が大きく、接続線が
                // 見えるはずの物）の線まで描かれませんでした（2026-11-23、EarthToMoon）。
                if (s_StandardProxiesThisFrame >= MaxStandardProxies)
                {
                    s_BudgetSkippedCount++;
                }
                else
                {
                    s_StandardProxiesThisFrame++;
                    ComparisonMarkers.Proxy.Begin();
                    EnsureStandardProxy(target, warpCamera, sceneView);
                    ComparisonMarkers.Proxy.End();
                }
            }

            bool isSelected = s_SelectedObjects.Contains(target.Owner);

            // 予算が掛かるのは、CPUで頂点を処理する・対象ごとに即時描画する処理だけです。
            // Standard Shadingのプロキシ（上で作成済み）とRadial Shadingの実物描画は
            // 対象数に関係なく予算の外なので、Shadingだけの表示では何も打ち切りません。
            bool budgeted =
                state.StandardDisplayMode == OmniMeshDisplayMode.Wireframe ||
                state.RadialDisplayMode == OmniMeshDisplayMode.Wireframe ||
                state.ConnectionWireEnabled ||
                (isSelected &&
                 (standardShading || state.RadialDisplayMode == OmniMeshDisplayMode.Shading));
            if (!budgeted)
            {
                return true;
            }

            // CPU側の頂点ワープ（FillVertexPairs、Logical入力のcurve.TryMap）が必要なのは、選択中
            // オブジェクトのShading輪郭表示だけです。Wireframe表示（DrawWireframeGpu）と
            // Connection Wire（DrawConnectionWiresGpu）は元メッシュ・GPU頂点シェーダー側で
            // ワープするため、CPU側の頂点処理は不要です。
            // MaxVerticesPerObject / MaxVerticesPerFrame はCPU頂点処理の予算なので、この輪郭だけに掛けます。
            // 以前は GPU で描く Wireframe と接続線にも掛けていたため、頂点の多い物（EarthToMoon の発射台など）と、
            // 近い順で予算を使い切った後の遠い物（変形が大きく、線が見えるはずの物）が、何も描かれませんでした（2026-11-23）。
            bool needsVertexData = isSelected &&
                (state.StandardDisplayMode == OmniMeshDisplayMode.Shading ||
                 state.RadialDisplayMode == OmniMeshDisplayMode.Shading);
            global::UnityEngine.Vector3[] localVertices = target.LocalVertices;
            if (needsVertexData && localVertices.Length > MaxVerticesPerObject)
            {
                WarnOnceAboutVertexLimit(target.Owner, localVertices.Length);
                needsVertexData = false;
            }
            else if (needsVertexData && drawnVertices >= MaxVerticesPerFrame)
            {
                s_BudgetSkippedCount++;
                needsVertexData = false;
            }

            if (needsVertexData)
            {
                s_ValidBuffer.Clear();
                s_StandardWorldBuffer.Clear();
                s_RadialWorldBuffer.Clear();
                FillVertexPairs(target, warpCenter, curve);
            }

            // 接続線の上限（MaxLines）は線を描く対象の数で数えるので、写像の中心の近く（線が点になる）対象が
            // 上限を使い切って遠い対象に届かない、ということは対象数が上限以下なら起きません。CPU で線の長さを見積もって
            // 絞る方法は、客観で視点が写像の中心から離れると GPU の描く位置と合わず、見えている線まで消したため使いません（2026-11-23）。
            bool connectionVisible = state.ConnectionWireEnabled;

            ComparisonMarkers.Buffers.Begin();
            int linesBefore = linesDrawn;
            DrawComparisonBuffers(
                target, warpCamera, sceneView, state, isSelected, needsVertexData,
                connectionVisible, connectorColor,
                ref linesDrawn);
            ComparisonMarkers.Buffers.End();
            if (s_RecordConnectionDiagnostics && linesDrawn != linesBefore)
            {
                RecordConnectionDiagnostic(target);
            }

            if (needsVertexData)
            {
                drawnVertices += localVertices.Length;
            }

            return true;
        }

        /// <summary>
        /// 比較表示の対象として使える形かを判定して取り出します。
        /// </summary>
        private static bool TryGetTarget(Renderer candidate, out ComparisonTarget target)
        {
            target = default;

            if (candidate == null || !s_ComparisonTargets.Contains(candidate) ||
                !IsComparisonVisible(candidate))
            {
                return false;
            }

            // SkinnedMeshRenderer は MeshFilter を持たず、頂点も毎フレームGPUで変形するため
            // sharedMesh をそのまま使っても実物と一致しません。対象外にします。
            // カメラ単位抑止はRadialGlobalRenderSystemの正規対象集合を使います。
            // ここでは比較プロキシを構築できるMeshだけを描画候補にします。
            if (!candidate.TryGetComponent(out MeshFilter meshFilter) ||
                meshFilter.sharedMesh == null)
            {
                return false;
            }

            (global::UnityEngine.Vector3[] vertices, int[] triangles) = GetOrCacheMeshData(meshFilter.sharedMesh);
            target = new ComparisonTarget(
                candidate.gameObject, candidate, candidate.sharedMaterials, vertices, triangles,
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

            if (candidate == null || !s_ComparisonTargets.Contains(candidate) ||
                !IsComparisonVisible(candidate))
            {
                return false;
            }

            if (!s_TerrainLatticeCache.TryGetValue(candidate, out var cached) ||
                cached.Vertices == null || cached.Mesh == null)
            {
                if (!TryBuildTerrainLattice(
                        candidate, TerrainSegments,
                        out global::UnityEngine.Vector3[] vertices, out int[] triangles, out Mesh mesh))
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
                null,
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
            Terrain terrain, int segments, out global::UnityEngine.Vector3[] localVertices, out int[] triangles, out Mesh mesh)
        {
            localVertices = null;
            triangles = null;
            mesh = null;

            TerrainData data = terrain == null ? null : terrain.terrainData;
            if (data == null)
            {
                return false;
            }

            global::UnityEngine.Vector3 size = data.size;
            if (!IsPositiveFinite(size.x) || !IsPositiveFinite(size.z) ||
                float.IsNaN(size.y) || float.IsInfinity(size.y))
            {
                return false;
            }

            int n = Mathf.Max(2, segments);
            int side = n + 1;
            var vertices = new global::UnityEngine.Vector3[side * side];

            for (int z = 0; z < side; z++)
            {
                float tz = z / (float)n;
                for (int x = 0; x < side; x++)
                {
                    float tx = x / (float)n;
                    float height = data.GetInterpolatedHeight(tx, tz);
                    vertices[(z * side) + x] = new global::UnityEngine.Vector3(tx * size.x, height, tz * size.z);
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
                    "[Omni] '{0}' has {1} vertices, exceeding the limit of {2}, so its selected outline was " +
                    "omitted from the Standard/Radial comparison display (CPU-warping it every frame would " +
                    "freeze the Editor). Its wireframe and connection wires are still drawn on the GPU.",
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
            in ComparisonTarget target, global::UnityEngine.Vector3 warpCenter, in RadialSettings curve)
        {
            global::UnityEngine.Vector3[] localVertices = target.LocalVertices;
            Matrix4x4 localToWorld = target.LocalToWorld;

            for (int i = 0; i < localVertices.Length; i++)
            {
                global::UnityEngine.Vector3 world = localToWorld.MultiplyPoint3x4(localVertices[i]);
                global::UnityEngine.Vector3 relative = world - warpCenter;

                float3 mapped=float3.zero;
                bool valid = Omni.Logical.Vector3.TryFromFloat3(
                        ToFloat3(relative), out Omni.Logical.Vector3 logicalRelative) &&
                    curve.TryMap(logicalRelative, out mapped);

                s_ValidBuffer.Add(valid);
                s_StandardWorldBuffer.Add(valid ? world : global::UnityEngine.Vector3.zero);
                s_RadialWorldBuffer.Add(valid
                    ? warpCenter + ToVector3(mapped)
                    : global::UnityEngine.Vector3.zero);
            }
        }

        private static void DrawComparisonBuffers(
            in ComparisonTarget target,
            Camera warpCamera,
            SceneView sceneView,
            OmniViewState state,
            bool isSelected,
            bool hasVertexData,
            bool connectionVisible,
            Color connectorColor,
            ref int linesDrawn)
        {
            DrawSide(
                target, MeshSide.Standard, state.StandardDisplayMode,
                StandardColor, isSelected, hasVertexData, warpCamera, sceneView);
            DrawSide(
                target, MeshSide.Radial, state.RadialDisplayMode,
                RadialColor, isSelected, hasVertexData, warpCamera, sceneView);

            // MaxLinesは接続線だけのソフトな上限です。超えたオブジェクトは接続線の描画だけを
            // 諦め、Wireframe/Shadingは通常どおり描き続けます。
            // 上限は線を描く対象の数で数えます（頂点の数で数えると、頂点の多い 1 つで使い切り、他の物に線が出なかった）。
            // 目が外接球の内側にある物(銀河・宇宙全体など)は、線が画面の全体へ広がって対応が読めないので引きません。
            if (connectionVisible && s_ConnectionTargetsThisFrame < MaxLines &&
                s_ConnectionLinesThisFrame < ConnectionLinesPerFrame &&
                !IsEyeInsideTarget(in target, sceneView))
            {
                s_ConnectionTargetsThisFrame++;
                int drawn = DrawConnectionWiresGpu(target, warpCamera, sceneView, connectorColor, isSelected);
                linesDrawn += drawn;
                s_ConnectionLinesThisFrame += drawn;
            }
        }

        /// <summary>選択中のワイヤーフレームの色の暗さ(点滅の底)。色の系統は変えず、この倍率まで暗くなります。</summary>
        internal const float SelectedWireDimFactor = 0.5f;

        /// <summary>
        /// 選択中のワイヤーフレームの色を返します。色の系統(青・橙)を変えず、明るさだけを<paramref name="pulse"/>(0〜1)で点滅させます。
        /// 選択していないときの色は<paramref name="wireColor"/>そのままです(明るさの上限)。
        /// </summary>
        internal static Color ResolveSelectedWireColor(Color wireColor, float pulse)
        {
            float factor = Mathf.Lerp(SelectedWireDimFactor, 1.0f, Mathf.Clamp01(pulse));
            return new Color(wireColor.r * factor, wireColor.g * factor, wireColor.b * factor, wireColor.a);
        }

        private static void DrawSide(
            in ComparisonTarget target,
            MeshSide side,
            OmniMeshDisplayMode mode,
            Color wireColor,
            bool isSelected,
            bool hasVertexData,
            Camera warpCamera,
            SceneView sceneView)
        {
            if (mode == OmniMeshDisplayMode.None)
            {
                return;
            }

            switch (mode)
            {
                case OmniMeshDisplayMode.Wireframe:
                    // 元Meshをidentity行列でGraphics.DrawMeshNowへ渡し、Logical姿勢は
                    // Standard/Radial共通のcamera-relative packetをGPU頂点シェーダーで復元します。
                    // CPU側の頂点ワープは発生しません（DrawWireframeGpu参照）。
                    Color wireDrawColor = wireColor;
                    if (isSelected)
                    {
                        float pulse =
                            (Mathf.Sin((float)EditorApplication.timeSinceStartup * 6f) + 1f) * 0.5f;
                        wireDrawColor = ResolveSelectedWireColor(wireColor, pulse);
                        s_SelectedHighlightDrawn = true;
                    }

                    ComparisonMarkers.Wire.Begin();
                    DrawWireframeGpu(target, side, wireDrawColor, warpCamera, sceneView);
                    ComparisonMarkers.Wire.End();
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
                        List<global::UnityEngine.Vector3> worldVertices =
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
            in ComparisonTarget target, List<global::UnityEngine.Vector3> points, List<bool> valid, Color color)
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
        /// 不可視）にします。<see cref="Handles.DrawLines(global::UnityEngine.Vector3[])"/> は配列全体を描くため、
        /// 前回の残骸をそのままにすると無関係な線が現れます。
        /// </remarks>
        private static int FillSilhouetteSegments(
            SilhouetteEdge[] edges, int[] triangles, List<global::UnityEngine.Vector3> points, List<bool> valid)
        {
            int required = edges.Length * 2;
            if (s_LineSegmentBuffer.Length < required)
            {
                s_LineSegmentBuffer = new global::UnityEngine.Vector3[Mathf.NextPowerOfTwo(Mathf.Max(required, 64))];
            }

            // 表裏の判定は「今このシーンビューを描いているカメラ」から見て行います。
            global::UnityEngine.Vector3 viewPosition;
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
                viewPosition = global::UnityEngine.Vector3.zero;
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

            global::UnityEngine.Vector3 filler = s_LineSegmentBuffer[write - 1];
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
            int triangle, int[] triangles, List<global::UnityEngine.Vector3> points, List<bool> valid,
            global::UnityEngine.Vector3 viewPosition, out bool facing)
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

            global::UnityEngine.Vector3 a = points[ia];
            global::UnityEngine.Vector3 normal = global::UnityEngine.Vector3.Cross(points[ib] - a, points[ic] - a);
            facing = global::UnityEngine.Vector3.Dot(normal, viewPosition - a) > 0f;
            return true;
        }

        // ── Wireframe 描画 ────────────────────────────────────────────────

        private static int s_WireEnclosingSkipped;

        /// <summary>診断用: 直近の描画で、目が内側にあるため変形前のワイヤーフレームを省いた物の数(comparison-status の wireEnclosing)。</summary>
        internal static int WireEnclosingSkipped => s_WireEnclosingSkipped;

        /// <summary>診断用: <see cref="WireEnclosingSkipped"/>を 0 へ戻します。</summary>
        internal static void ResetWireEnclosingSkipped() => s_WireEnclosingSkipped = 0;

        /// <summary>
        /// Scene View の目が、対象を「内側から見ている」背景かを返します(求められないときは false)。
        /// 外接球ではなく、<b>箱に内接する楕円体</b>の内側かで見ます。外接球だと、目が球の中にあっても物の外にある
        /// 大きく平たい物(床・地形)まで背景になり、ワイヤーフレームも矩形選択も外れてしまうためです。
        /// 平たい物(箱のどれかの辺が 0)は、内側を持たないので背景ではありません。
        /// </summary>
        private static bool IsEyeInsideTarget(in ComparisonTarget target, SceneView sceneView)
        {
            return target.SourceRenderer != null && sceneView != null &&
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(sceneView, out Omni.Logical.Position3 eye) &&
                IsEyeInsideEnclosingShape(target.SourceRenderer, in eye);
        }

        /// <summary>目が、<paramref name="renderer"/>の箱に内接する楕円体の内側にあるかを返します。宇宙の大きさでも溢れません。</summary>
        internal static bool IsEyeInsideEnclosingShape(Renderer renderer, in Omni.Logical.Position3 eye)
        {
            if (renderer == null ||
                !Omni.Logical.RenderProxyRegistry.TryGetLocalBounds(renderer, out Bounds localBounds) ||
                !Omni.Logical.RenderPose.TryResolve(renderer.transform, out Omni.Logical.RenderPose pose) ||
                !Omni.Logical.Position3.TryDifference(eye, pose.Position, out Omni.Logical.Vector3 difference) ||
                !difference.TryToFloat3(out float3 offset) ||
                !TryBasisToFloat(in pose.Basis, out float3x3 basis))
            {
                return false;
            }

            float3 extents = localBounds.extents;
            if (!(math.cmin(extents) > 0.0f))
            {
                return false;
            }

            // basis × local = offset を、一番大きい成分で割ってから解く(10²³ m でも 2 乗が溢れない)。
            float largest = math.max(
                math.cmax(math.abs(basis.c0)), math.max(math.cmax(math.abs(basis.c1)), math.cmax(math.abs(basis.c2))));
            if (!(largest > 0.0f) || !float.IsFinite(largest))
            {
                return false;
            }

            float3x3 normalized = basis * (1.0f / largest);
            if (!(math.abs(math.determinant(normalized)) > 1.0e-12f))
            {
                return false;
            }

            float3 local = math.mul(math.inverse(normalized), offset / largest);
            if (!math.all(math.isfinite(local)))
            {
                return false;
            }

            float3 scaled = (local - (float3)localBounds.center) / extents;
            return math.lengthsq(scaled) < 1.0f;
        }

        /// <summary>診断用: 目が背景として内側にある物の名前(直近の矩形選択で除いた物)。</summary>
        private static void RemoveEnclosingBackgrounds(List<GameObject> hits, SceneView sceneView, out int removed)
        {
            removed = 0;
            if (hits.Count == 0 || sceneView == null ||
                !Omni.Logical.SceneViewViewportController.TryGetCameraPosition(sceneView, out Omni.Logical.Position3 eye))
            {
                return;
            }

            for (int i = hits.Count - 1; i >= 0; i--)
            {
                Renderer renderer = hits[i] != null ? hits[i].GetComponent<Renderer>() : null;
                if (renderer != null && s_ComparisonTargets.Contains(renderer) && IsEyeInsideEnclosingShape(renderer, in eye))
                {
                    hits.RemoveAt(i);
                    removed++;
                }
            }
        }

        /// <summary>
        /// Wireframe表示を元Mesh＋有限Logical packet＋<c>GL.wireframe</c>で描きます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 以前は CPU で頂点ごとにワープを計算し、その結果でプロキシメッシュを
        /// 構築してから描いていました。これは対象数が多いシーンで、通常の GPU ワープ描画
        /// （オブジェクトごとに軽量な MaterialPropertyBlock 書き込みだけで済む）と比べて
        /// 桁違いに重く、フレームレート低下の直接の原因でした。
        /// </para>
        /// <para>
        /// Standard/Radial両側とも <see cref="GetComparisonWireMaterial"/> の頂点シェーダーで
        /// Shadingと同じcamera-relative写像を行います。CPU側の頂点ループはありません。
        /// 元Transformを <c>DrawMeshNow</c> へ直接渡さないため、TerminalSceneのような巨大な
        /// Logical座標でもfloat安全域を越えて膨張しません。
        /// </para>
        /// </remarks>
        private static void DrawWireframeGpu(
            in ComparisonTarget target,
            MeshSide side,
            Color color,
            Camera warpCamera,
            SceneView sceneView)
        {
            Mesh mesh = target.OriginalMesh;
            if (mesh == null || mesh.vertexCount == 0)
            {
                return;
            }

            // 目が物の外接球の内側にある物(CosmicHierarchy の銀河・超銀河団・宇宙全体など)は、変形前のワイヤーフレームを描きません。
            // 内側からは辺が画面全体に広がり、頂点が 10 万個を超える球が何重にも重なって全体が青くなり、位置関係が読めなくなります
            // (2026-11-24、利用者の報告)。Shading は内側からは裏向きで見えないので、描かない方が Shading と同じ見え方になります。
            if (side == MeshSide.Standard && IsEyeInsideTarget(in target, sceneView))
            {
                s_WireEnclosingSkipped++;
                return;
            }

            if (!TryCreateComparisonDrawPacket(
                    target, side, warpCamera, sceneView, out ComparisonDrawPacket packet))
            {
                return;
            }

            Material material = GetComparisonWireMaterial();
            if (material == null)
            {
                return;
            }

            material.SetColor(ColorId, color);
            WriteComparisonDrawPacket(
                material, in s_ComparisonPacketIds, in packet);

            bool previousWireframe = GL.wireframe;
            GL.wireframe = true;
            try
            {
                material.SetPass(0);
                // Object TRSはpacket内のLogical basis/relativeで再構築するため、Unityの
                // 絶対float localToWorldを二重適用しない。
                Graphics.DrawMeshNow(mesh, Matrix4x4.identity);
            }
            finally
            {
                GL.wireframe = previousWireframe;
            }
        }

        /// <summary>
        /// 比較表示で選択ハイライトを描くGameObject集合を、現在の輪郭所有権に従って更新します。
        /// </summary>
        /// <remarks>
        /// Entity Proxyや混合選択ではUnity標準Selection Passが選択全体を描くため、比較表示も
        /// 自前ハイライトを棄権します。純粋なGameObject／Component選択では従来どおりです。
        /// </remarks>
        private static void RefreshSelectedHighlightOwners()
        {
            s_SelectedObjects.Clear();
            if (!OmniSelectionOutlineOwnership.ShouldDrawCustomOutline)
            {
                return;
            }

            GameObject[] selectedObjects = Selection.gameObjects;
            for (int i = 0; i < selectedObjects.Length; i++)
            {
                GameObject selected = selectedObjects[i];
                if (selected != null)
                {
                    s_SelectedObjects.Add(selected);
                }
            }
        }

        /// <summary>視錐台とAABBの交差判定が<see cref="GeometryUtility.TestPlanesAABB"/>と一致することを固定します。</summary>
        internal static bool TestFrustumForTesting(Camera camera, in Bounds bounds)
        {
            GeometryUtility.CalculateFrustumPlanes(camera, s_FrustumPlanes);
            return TestFrustum(in bounds);
        }

        /// <summary>ワープ後境界の近似が従来のLogical経路と一致することを固定します。</summary>
        internal static bool TryGetWarpedBoundsForTesting(
            in Bounds source,
            global::UnityEngine.Vector3 warpCenter,
            in RadialSettings curve,
            out Bounds warped) =>
            TryGetWarpedBounds(in source, warpCenter, in curve, out warped);

        /// <summary>「両方を収める」の、球 1 つが画面に入る最小の後退距離の計算を、テストへ返します。</summary>
        internal static float FitNeedForSphereForTesting(
            global::UnityEngine.Vector3 relative, float radius, global::UnityEngine.Quaternion rotation,
            float tanX, float tanY, float need)
        {
            NeedForSphere(new float3(relative.x, relative.y, relative.z), radius,
                global::UnityEngine.Quaternion.Inverse(rotation), tanX, tanY, ref need);
            return need;
        }

        /// <summary>安全な物理Boundsのキャッシュが、姿勢の変更で更新されることを固定します。</summary>
        internal static bool TryGetSafePhysicalBoundsForTesting(Renderer renderer, out Bounds bounds) =>
            TryGetSafePhysicalBounds(renderer, out bounds);

        /// <summary>比較表示の選択ハイライト集合を更新し、対象数をテストへ返します。</summary>
        internal static int RefreshSelectedHighlightOwnersForTesting()
        {
            RefreshSelectedHighlightOwners();
            return s_SelectedObjects.Count;
        }

        /// <summary>
        /// Standard/Radial Wireframe共通のLogical camera-relativeマテリアルを返します。
        /// </summary>
        /// <remarks>
        /// 両側で同じShaderを使い、違いはpacketのwarp中心だけにします。Standardだけ
        /// Hidden/Internal-Coloredへ戻すと、巨大なLogical座標がUnityの絶対float行列へ落ち、
        /// Shadingと異なるサイズへ膨張します。
        /// </remarks>
        private static Material GetComparisonWireMaterial()
        {
            if (s_ComparisonWireMaterial != null)
            {
                return s_ComparisonWireMaterial;
            }

            Shader shader = Shader.Find("Hidden/Omni/RadialWireDebug");
            if (shader == null)
            {
                Debug.LogWarning(OmniL10n.Tr(
                    "[Omni] Shader Hidden/Omni/RadialWireDebug was not found. The comparison " +
                    "Wireframe display will be skipped."));
                return null;
            }

            s_ComparisonWireMaterial = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            return s_ComparisonWireMaterial;
        }

        /// <summary>
        /// Shadingと同じLogical poseから、比較用即時描画packetを構築します。
        /// </summary>
        private static bool TryCreateComparisonDrawPacket(
            in ComparisonTarget target,
            MeshSide side,
            Camera warpCamera,
            SceneView sceneView,
            out ComparisonDrawPacket packet)
        {
            packet = default;
            if (target.Owner == null || warpCamera == null || sceneView == null ||
                sceneView.camera == null)
            {
                return false;
            }

            ref PacketFrame frameState = ref EnsurePacketFrame(side, warpCamera, sceneView);
            if (!frameState.Ok)
            {
                return false;
            }

            if (!TryCreateTargetDrawTransform(
                    in frameState,
                    sceneView.camera,
                    target.SourceRenderer,
                    target.Owner.transform,
                    out Omni.Rendering.Radial.DrawTransform drawTransform))
            {
                return false;
            }

            packet = new ComparisonDrawPacket(in frameState.Frame, in drawTransform);
            return true;
        }

        /// <summary>packetのうち対象に依存しない部分（側ごと）を、Repaint中は1回だけ作って返します。</summary>
        private static ref PacketFrame EnsurePacketFrame(
            MeshSide side,
            Camera warpCamera,
            SceneView sceneView)
        {
            ref PacketFrame frameState = ref s_PacketFrames[side == MeshSide.Standard ? 0 : 1];
            if (!s_InDrawComparisons || !frameState.Valid)
            {
                frameState.Ok = TryCreatePacketFrame(
                    side, warpCamera, sceneView,
                    out frameState.Context, out frameState.Source, out frameState.Frame);
                frameState.HasCenter = frameState.Ok && TryResolveSelfCenteredCenter(
                    in frameState, sceneView.camera, out frameState.Center);
                frameState.Valid = s_InDrawComparisons;
            }

            return ref frameState;
        }

        /// <summary>
        /// 自己中心のRadial中心を、描画contextのカメラ位置として解決します。
        /// <c>RadialGlobalRenderSystem</c>が中心を解決する最初の分岐と同じ条件のときだけ成功します。
        /// </summary>
        private static bool TryResolveSelfCenteredCenter(
            in PacketFrame frameState,
            Camera camera,
            out Omni.Logical.Position3 center)
        {
            center = Omni.Logical.Position3.Zero;
            return camera != null &&
                frameState.Source.IsSelfCentered &&
                frameState.Context.IsActive &&
                !frameState.Context.IsComparisonMode &&
                frameState.Context.TryGetCameraPosition(camera.transform, out center);
        }

        /// <summary>packetのうち、対象に依存しないフレーム共通部分を作ります。</summary>
        private static bool TryCreatePacketFrame(
            MeshSide side,
            Camera warpCamera,
            SceneView sceneView,
            out Omni.Logical.SceneViewRenderContext packetContext,
            out RadialWarpSource source,
            out RadialGlobalRenderSystem.WarpParameters frame)
        {
            packetContext = default;
            source = default;
            frame = default;
            if (!warpCamera.TryGetComponent(out RadialCamera driver) || !driver.enabled)
            {
                return false;
            }

            Omni.Logical.SceneViewRenderContext renderedContext =
                SceneViewViewportController.GetLastRenderedContext(sceneView.camera);
            if (!renderedContext.IsActive)
            {
                return false;
            }

            if (side == MeshSide.Standard)
            {
                if (!renderedContext.TryGetCameraPosition(
                        sceneView.camera.transform,
                        out Omni.Logical.Position3 logicalEye))
                {
                    return false;
                }

                packetContext = new Omni.Logical.SceneViewRenderContext(
                    logicalEye,
                    sceneView.camera.transform.position,
                    false,
                    logicalEye);
                source = RadialWarpSource.SelfCentered(
                    driver,
                    applyShellCulling: false);
            }
            else
            {
                packetContext = renderedContext;
                source = RadialWarpSource.Observer(
                    driver,
                    includeUnwarpedCullingVolume: true);
            }

            return RadialGlobalRenderSystem.TryCreateCameraRelativeWarpParameters(
                sceneView.camera,
                in source,
                in packetContext,
                identity: side == MeshSide.Standard,
                out frame);
        }

        /// <summary>有限packetを比較用Shaderの独立uniformへ書きます。</summary>
        private static void WriteComparisonDrawPacket(
            Material material,
            in ComparisonPacketPropertyIds ids,
            in ComparisonDrawPacket packet)
        {
            RadialGlobalRenderSystem.WarpParameters frame = packet.Frame;
            Omni.Rendering.Radial.DrawTransform transform = packet.Transform;
            global::UnityEngine.Vector3 relative = transform.RelativePositionMantissa;

            material.SetVector(ids.Curve, new Vector4(
                frame.RadialScale,
                frame.Mode,
                frame.LinearRadius,
                frame.Log2ViewScale));
            material.SetVector(ids.EyeRelative, frame.EyeRelative);
            material.SetFloat(ids.EyeRelativeExponent, frame.EyeRelativeExponent);
            material.SetVector(ids.ViewRow0, frame.ViewRow0);
            material.SetVector(ids.ViewRow1, frame.ViewRow1);
            material.SetVector(ids.ViewRow2, frame.ViewRow2);
            material.SetVector(ids.TransformRelative, new Vector4(
                relative.x, relative.y, relative.z, 0.0f));
            material.SetVector(ids.TransformExponents, new Vector4(
                transform.RelativePositionExponent,
                transform.BasisExponent,
                0.0f,
                0.0f));
            material.SetVector(ids.TransformBasisRow0, transform.BasisRow0);
            material.SetVector(ids.TransformBasisRow1, transform.BasisRow1);
            material.SetVector(ids.TransformBasisRow2, transform.BasisRow2);
        }

        // ── 接続線 ────────────────────────────────────────────────────────

        /// <summary>
        /// Connection Wire 用の、GPU側でワープするマテリアルを返します。
        /// </summary>
        /// <remarks>
        /// シェーダー本体は <c>Assets/Omni/Core/Editor/Sharders/RadialConnectionWireDebug.shader</c>。
        /// <see cref="GetComparisonWireMaterial"/> と同じ有限packetをStandard/Radialの2組へ
        /// 書くため、既存のRadial描画パイプラインとは混線しません。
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

            global::UnityEngine.Vector3[] vertices = GetOrCacheMeshData(mesh).Vertices;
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
        private static int DrawConnectionWiresGpu(
            in ComparisonTarget target,
            Camera warpCamera,
            SceneView sceneView,
            Color connectorColor,
            bool isSelected)
        {
            Mesh mesh = target.OriginalMesh;
            if (mesh == null || mesh.vertexCount == 0)
            {
                return 0;
            }

            if (!TryCreateComparisonDrawPacket(
                    target, MeshSide.Standard, warpCamera, sceneView,
                    out ComparisonDrawPacket standardPacket) ||
                !TryCreateComparisonDrawPacket(
                    target, MeshSide.Radial, warpCamera, sceneView,
                    out ComparisonDrawPacket radialPacket))
            {
                return 0;
            }

            GraphicsBuffer positions = GetOrCreateConnectionPositionBuffer(mesh);
            if (positions == null)
            {
                return 0;
            }

            Material material = GetConnectionWireMaterial();
            if (material == null)
            {
                return 0;
            }

            int lineCap = isSelected ? ConnectionLinesPerSelectedObject : ConnectionLinesPerObject;
            int lines = Mathf.Min(
                mesh.vertexCount,
                ResolveConnectionLineCount(EstimateProjectedRadiusPixels(in target, sceneView), lineCap));
            material.SetVector(
                ConnectionSampleId,
                new Vector4(ResolveConnectionSampleStride(mesh.vertexCount, lines), mesh.vertexCount, 0.0f, 0.0f));
            material.SetBuffer(PositionsId, positions);
            material.SetColor(ColorId, connectorColor);
            WriteComparisonDrawPacket(
                material, in s_StandardPacketIds, in standardPacket);
            WriteComparisonDrawPacket(
                material, in s_RadialPacketIds, in radialPacket);

            material.SetPass(0);
            // 頂点バッファは複製しない。頂点数を2倍にするだけで、シェーダー側が偶奇で
            // standard/radialを切り替える（GPU側の負担はほぼゼロ）。
            Graphics.DrawProceduralNow(MeshTopology.Lines, lines * 2);
            return lines;
        }

        // ── 両方を収める ──────────────────────────────────────────────────

        private const int FitMaxSubjects = 8;
        private const float FitFillFraction = 0.8f;
        private const float FitBackgroundRatio = 20.0f;
        private static readonly List<float> s_FitRadii = new();
        private static string s_LastFitReport = "none";
        private static readonly List<(float Distance, float3 Center, float Radius)> s_FitSubjects = new();

        /// <summary>直近の「両方を収める」の結果（診断用。<c>comparison-status</c> の <c>fit</c>）。</summary>
        internal static string LastFitReport => s_LastFitReport;

        /// <summary>
        /// 向きを保ったまま、変形前と変形後の両方が画面に入る位置へ、Scene View の目を動かします。
        /// </summary>
        /// <remarks>
        /// 客観では、変形後は <c>F(P−C) − (E−C)</c>、変形前は <c>P − E</c> で描かれます（C は設定元カメラの位置）。
        /// 目を C の真後ろ（視線の逆向き）へ距離 d だけ下げると、どちらも C からの相対位置に同じ <c>d × 前方向</c> が足されるだけです。
        /// そのため、画面に入れたい球の相対位置から、入る d が画角から式で求まります
        /// （カメラ座標の奥行き z に d が足されるので、<c>|x| ≤ (z+d)·tan、|y| ≤ (z+d)·tan</c> を満たす最小の d）。
        /// 入れる物は、変形後は全部の球（<c>F(P−C)</c>）、変形前は C に最も近い物の中心だけ（<c>P−C</c>）です。
        /// 位置は Logical の差で求めるので、地球の表面のように原点から遠い Scene でも float の安全な境界に頼りません。
        /// 対象は、選択中の物があればそれ、無ければ C に近い順に最大 8 個です。変形前の物は C から遠くて大きく、
        /// 変形後は C のそばに縮むので、変形前も全体を入れると変形後が点のように小さくなります。そのため変形前は
        /// 中心だけを入れます（変形前は画面のどこかが大きく写り、変形後は全体が写ります）。
        /// </remarks>
        private static string FitBothSides(SceneView sceneView, Camera warpCamera, in RadialSettings curve)
        {
            Camera view = sceneView.camera;
            IReadOnlyList<Renderer> targets = RefreshRadialTargetLookups();
            RefreshSelectedHighlightOwners();
            if (!Omni.Logical.RenderPose.TryResolve(warpCamera.transform, out Omni.Logical.RenderPose centerPose) ||
                !Omni.Logical.SceneViewViewportController.TryGetCameraPosition(sceneView, out Omni.Logical.Position3 eye))
            {
                return "Unavailable(no-pose)";
            }

            s_FitSubjects.Clear();
            // 診断: 選択中の物が対象の一覧にいくつあり、そのうち球を求められなかった物の数と最初の理由。
            int selectedInTargets = 0;
            string selectedFailure = "-";
            for (int pass = 0; pass < 2 && s_FitSubjects.Count == 0; pass++)
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    Renderer renderer = targets[i];
                    if (renderer == null || (pass == 0 && !s_SelectedObjects.Contains(renderer.gameObject)))
                    {
                        continue;
                    }

                    if (pass == 0)
                    {
                        selectedInTargets++;
                    }

                    if (TryGetRelativeSphere(renderer, in centerPose.Position, out float3 relative, out float radius))
                    {
                        s_FitSubjects.Add((SafeLength(relative), relative, radius));
                    }
                    else if (pass == 0 && selectedFailure == "-")
                    {
                        selectedFailure = DescribeSphereFailure(renderer, in centerPose.Position);
                    }
                }
            }

            if (s_FitSubjects.Count == 0)
            {
                // Omni の Renderer 収集の外で描く物（Earth2 の地表など）は、対応点の線の点を収める対象にします。
                AddExternalFitSubjects(sceneView, in centerPose);
            }

            if (s_FitSubjects.Count == 0)
            {
                int sphereFailed = 0;
                string firstFailure = "none";
                for (int i = 0; i < targets.Count; i++)
                {
                    if (targets[i] != null && !TryGetRelativeSphere(targets[i], in centerPose.Position, out _, out _))
                    {
                        if (sphereFailed == 0)
                        {
                            bool hasBounds = Omni.Logical.RenderProxyRegistry.TryGetLocalBounds(targets[i], out _);
                            bool hasPose = Omni.Logical.RenderPose.TryResolve(targets[i].transform, out _);
                            firstFailure = $"{targets[i].name}:bounds={hasBounds},pose={hasPose}";
                        }

                        sphereFailed++;
                    }
                }

                int terrainCandidates = 0;
                for (int i = 0; i < s_Candidates.Count; i++)
                {
                    if (s_Candidates[i].Terrain != null)
                    {
                        terrainCandidates++;
                    }
                }

                return string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "Unavailable(no-targets,renderers={0},sphereFailed={1},candidates={2},terrains={3},first={4})",
                    targets.Count, sphereFailed, s_Candidates.Count, terrainCandidates, firstFailure);
            }

            s_FitSubjects.Sort((x, y) => x.Distance.CompareTo(y.Distance));
            int used = Mathf.Min(s_FitSubjects.Count, FitMaxSubjects);
            // 地面や空のような背景（近い物の大きさの中央値の 20 倍を超える物）は収める対象から外します。
            // これを入れないと、地面の上に立つと地球そのものが入って、目が何千 km も下がってしまいます。
            // 全部が大きい Scene では中央値も大きいので、外れる物はありません。
            s_FitRadii.Clear();
            for (int i = 0; i < used; i++)
            {
                s_FitRadii.Add(s_FitSubjects[i].Radius);
            }

            s_FitRadii.Sort();
            float background = s_FitRadii[s_FitRadii.Count / 2] * FitBackgroundRatio;
            int excluded = 0;

            global::UnityEngine.Quaternion rotation = view.transform.rotation;
            global::UnityEngine.Vector3 forward = rotation * global::UnityEngine.Vector3.forward;
            global::UnityEngine.Quaternion inverse = global::UnityEngine.Quaternion.Inverse(rotation);
            float tanY = Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad) * FitFillFraction;
            float tanX = tanY * view.aspect;
            float need = view.nearClipPlane * 2.0f;
            bool anyRadial = false;
            for (int i = 0; i < used; i++)
            {
                (float _, float3 relative, float radius) = s_FitSubjects[i];
                if (radius > background)
                {
                    excluded++;
                    continue;
                }

                // 変形前は、C に最も近い物の中心だけを入れます（変形前の物は C から遠く大きいので、全体を入れると
                // 変形後が点になります。中心が入っていれば、変形前は画面のどこかに大きく写ります）。
                if (i == 0)
                {
                    NeedForSphere(relative, 0.0f, inverse, tanX, tanY, ref need);
                }

                float length = SafeLength(relative);
                if (length > 0.0f && float.IsFinite(length) &&
                    curve.TryMapLog2Distance(math.log2(length), out float mapped) && mapped > 0.0f)
                {
                    anyRadial = true;
                    float scale = mapped / length;
                    NeedForSphere(relative * scale, radius * scale, inverse, tanX, tanY, ref need);
                }
            }

            if (!float.IsFinite(need))
            {
                return "Unavailable(not-finite)";
            }

            // 目の移動量は Logical の差で求める: 新しい目 = C − 前方向 × need、今の目 = eye。
            if (!Omni.Logical.Position3.TryDifference(centerPose.Position, eye, out Omni.Logical.Vector3 centerFromEye) ||
                !centerFromEye.TryToFloat3(out float3 offset))
            {
                return "Unavailable(difference)";
            }

            global::UnityEngine.Vector3 delta = ToVector3(offset) - (forward * need);
            if (!Omni.Logical.SceneViewViewportController.TryAddUnityDelta(eye, delta, out Omni.Logical.Position3 moved) ||
                !Omni.Logical.SceneViewViewportController.TryMoveCamera(sceneView, moved, rotation))
            {
                return "Unavailable(move-failed)";
            }

            // 利用者が押したボタンによる、意図した一度きりの移動です。不変条件の監視に「入力なしの移動」と
            // 誤って数えさせない(銀河の大きさでは 1 フレームで 10²¹ m 動くので「Move within bound」の警告が出ていた)。
            Omni.Editor.Diagnostics.OmniInvariantMonitor.NotifyCameraDiscontinuity(sceneView, "fit both sides");

            return string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "Fitted(distance={0:G4},subjects={1},background={2},radial={3},selected={4}/{5},selectedFailure={6})",
                need, used - excluded, excluded, anyRadial, selectedInTargets, s_SelectedObjects.Count, selectedFailure);
        }

        // 外部描画経路が渡した対応点を、設定元カメラからの相対位置（半径 0 の球）として収める対象へ足します。
        // 点は経路が決めた姿勢（anchor）の局所の位置なので、anchor との Logical の差に基底を掛けた点を足します。
        private static void AddExternalFitSubjects(SceneView sceneView, in Omni.Logical.RenderPose centerPose)
        {
            ExternalDrawPaths.CopyComparisonPointSources(s_ExternalPointSources);
            for (int i = 0; i < s_ExternalPointSources.Count; i++)
            {
                s_ExternalPoints.Clear();
                Omni.Logical.RenderPose anchor;
                bool ok;
                try
                {
                    ok = s_ExternalPointSources[i](sceneView.camera, s_ExternalPoints, out anchor);
                }
                catch (Exception error)
                {
                    Debug.LogException(error);
                    continue;
                }

                if (!ok || s_ExternalPoints.Count == 0 ||
                    !Omni.Logical.Position3.TryDifference(anchor.Position, centerPose.Position, out Omni.Logical.Vector3 difference) ||
                    !difference.TryToFloat3(out float3 origin) ||
                    !TryBasisToFloat(in anchor.Basis, out float3x3 basis))
                {
                    continue;
                }

                int count = Mathf.Min(s_ExternalPoints.Count, MaxExternalPointsPerSource);
                for (int p = 0; p < count; p++)
                {
                    float3 relative = origin + math.mul(basis, (float3)s_ExternalPoints[p]);
                    if (math.all(math.isfinite(relative)))
                    {
                        s_FitSubjects.Add((SafeLength(relative), relative, 0.0f));
                    }
                }
            }

            s_ExternalPointSources.Clear();
            s_ExternalPoints.Clear();
        }

        // Renderer の、設定元カメラからの相対位置（中心）と外接球の半径。Logical の差で求めるので原点から遠くても精度が落ちません。
        /// <summary>
        /// 2 乗が float の上限を超える大きさ(約 1.8E+19 より長い。CosmicScale の銀河など)でも、無限大にならない長さ。
        /// 一番大きい成分で割ってから長さを求め、掛け戻す。<c>math.length</c> は 2 乗して足すので、10²³ m の物で無限大になり、
        /// 「両方を収める」が選んだ物を対象から外していた(2026-11-24)。
        /// </summary>
        internal static float SafeLength(float3 value)
        {
            float largest = math.cmax(math.abs(value));
            if (!(largest > 0.0f) || !float.IsFinite(largest))
            {
                return largest > 0.0f ? largest : 0.0f;
            }

            return largest * math.length(value / largest);
        }

        // 診断: 球を求められなかった理由(どの段で外れたか)。
        private static string DescribeSphereFailure(Renderer renderer, in Omni.Logical.Position3 reference)
        {
            if (!Omni.Logical.RenderProxyRegistry.TryGetLocalBounds(renderer, out _)) return renderer.name + ":no-bounds";
            if (!Omni.Logical.RenderPose.TryResolve(renderer.transform, out Omni.Logical.RenderPose pose)) return renderer.name + ":no-pose";
            if (!Omni.Logical.Position3.TryDifference(pose.Position, reference, out Omni.Logical.Vector3 difference)) return renderer.name + ":no-difference";
            if (!difference.TryToFloat3(out _)) return renderer.name + ":difference-not-float";
            if (!TryBasisToFloat(in pose.Basis, out _)) return renderer.name + ":basis-not-float";
            TryGetRelativeSphere(renderer, in reference, out float3 relative, out float radius);
            Omni.Logical.RenderProxyRegistry.TryGetLocalBounds(renderer, out Bounds local);
            return renderer.name + ":not-finite(relative=" + relative + ",radius=" + radius + ",local=" + local + ")";
        }

        private static bool TryGetRelativeSphere(
            Renderer renderer,
            in Omni.Logical.Position3 reference,
            out float3 relative,
            out float radius)
        {
            relative = default;
            radius = 0.0f;
            if (!Omni.Logical.RenderProxyRegistry.TryGetLocalBounds(renderer, out Bounds local) ||
                !Omni.Logical.RenderPose.TryResolve(renderer.transform, out Omni.Logical.RenderPose pose) ||
                !Omni.Logical.Position3.TryDifference(pose.Position, reference, out Omni.Logical.Vector3 difference) ||
                !difference.TryToFloat3(out float3 origin) ||
                !TryBasisToFloat(in pose.Basis, out float3x3 basis))
            {
                return false;
            }

            float scale = math.max(SafeLength(basis.c0), math.max(SafeLength(basis.c1), SafeLength(basis.c2)));
            relative = origin + math.mul(basis, (float3)local.center);
            radius = local.extents.magnitude * scale;
            return math.all(math.isfinite(relative)) && float.IsFinite(radius);
        }

        private static bool TryBasisToFloat(in Omni.Logical.Matrix3x3 value, out float3x3 result)
        {
            result = default;
            if (!value.M00.TryToFloat(out float m00) || !value.M01.TryToFloat(out float m01) || !value.M02.TryToFloat(out float m02) ||
                !value.M10.TryToFloat(out float m10) || !value.M11.TryToFloat(out float m11) || !value.M12.TryToFloat(out float m12) ||
                !value.M20.TryToFloat(out float m20) || !value.M21.TryToFloat(out float m21) || !value.M22.TryToFloat(out float m22))
            {
                return false;
            }

            // 行列の第 (行, 列) 成分。列ベクトルの形で持つ。
            result = new float3x3(
                new float3(m00, m10, m20),
                new float3(m01, m11, m21),
                new float3(m02, m12, m22));
            return true;
        }

        // 球（中心 relative、半径 radius。設定元カメラからの相対）を、目を設定元カメラの後ろへ d 下げたとき画面に入れる最小の d を need に取り込みます。
        private static void NeedForSphere(
            float3 relative,
            float radius,
            global::UnityEngine.Quaternion inverseRotation,
            float tanX,
            float tanY,
            ref float need)
        {
            global::UnityEngine.Vector3 q = inverseRotation * ToVector3(relative);
            // 球は、各軸へ ±radius の箱で包む（z は手前側へ radius 引いて、足りない側へ倒す）。
            float z = q.z - radius;
            float d = Mathf.Max(((Mathf.Abs(q.x) + radius) / tanX) - z, ((Mathf.Abs(q.y) + radius) / tanY) - z);
            need = float.IsFinite(d) ? Mathf.Max(need, d) : float.PositiveInfinity;
        }

        // ── 外部描画経路の接続線 ──────────────────────────────────────────

        // 外部描画経路（Earth2 の地表など。ExternalDrawPaths.RegisterComparisonPoints）が渡す点の上限（1 経路あたり）。
        private const int MaxExternalPointsPerSource = 8192;
        private static readonly List<ExternalDrawPaths.ComparisonPointSource> s_ExternalPointSources = new();
        private static readonly List<global::UnityEngine.Vector3> s_ExternalPoints = new();
        private static readonly List<GraphicsBuffer> s_ExternalPointBuffers = new();

        /// <summary>
        /// 外部描画経路が渡した点から、対応点の線を描きます。Omni の Renderer 収集の外で描く物は、
        /// 線を引く頂点を Omni が知らないため、経路が自分の面の上の点を渡します（2026-11-23、Earth2 の地表に線が無かった）。
        /// 点は経路が決めた姿勢（anchor）の局所の位置で、Omni の対象と同じ packet（変形前・変形後）で GPU が両端を求めます。
        /// 上限（MaxLines）は経路 1 つを対象 1 つとして数えます。
        /// </summary>
        private static void DrawExternalConnections(
            Camera warpCamera,
            SceneView sceneView,
            ref int linesDrawn)
        {
            ExternalDrawPaths.CopyComparisonPointSources(s_ExternalPointSources);
            if (s_ExternalPointSources.Count == 0)
            {
                return;
            }

            Material material = GetConnectionWireMaterial();
            if (material == null)
            {
                s_ExternalPointSources.Clear();
                return;
            }

            float pulse = (Mathf.Sin((float)EditorApplication.timeSinceStartup * 3.0f) + 1.0f) * 0.5f;
            Color connectorColor = Color.Lerp(ConnectorColorLow, ConnectorColorHigh, pulse);
            for (int i = 0; i < s_ExternalPointSources.Count && s_ConnectionTargetsThisFrame < MaxLines; i++)
            {
                ExternalDrawPaths.ComparisonPointSource source = s_ExternalPointSources[i];
                s_ExternalPoints.Clear();
                Omni.Logical.RenderPose anchor;
                bool ok;
                try
                {
                    ok = source(sceneView.camera, s_ExternalPoints, out anchor);
                }
                catch (Exception error)
                {
                    Debug.LogException(error);
                    continue;
                }

                int available = Mathf.Min(s_ExternalPoints.Count, MaxExternalPointsPerSource);
                int count = Mathf.Min(available, ConnectionLinesPerSelectedObject);
                if (!ok || count == 0 ||
                    !TryCreatePoseDrawPacket(
                        in anchor, MeshSide.Standard, warpCamera, sceneView,
                        out ComparisonDrawPacket standardPacket) ||
                    !TryCreatePoseDrawPacket(
                        in anchor, MeshSide.Radial, warpCamera, sceneView,
                        out ComparisonDrawPacket radialPacket))
                {
                    continue;
                }

                GraphicsBuffer positions = GetOrCreateExternalPointBuffer(i, available);
                positions.SetData(s_ExternalPoints, 0, 0, available);
                material.SetVector(
                    ConnectionSampleId,
                    new Vector4(ResolveConnectionSampleStride(available, count), available, 0.0f, 0.0f));
                material.SetBuffer(PositionsId, positions);
                material.SetColor(ColorId, connectorColor);
                WriteComparisonDrawPacket(material, in s_StandardPacketIds, in standardPacket);
                WriteComparisonDrawPacket(material, in s_RadialPacketIds, in radialPacket);
                material.SetPass(0);
                Graphics.DrawProceduralNow(MeshTopology.Lines, count * 2);
                s_ConnectionTargetsThisFrame++;
                linesDrawn += count;
                if (s_RecordConnectionDiagnostics && s_ConnectionDiagnostics.Count < 64)
                {
                    string name = source.Target is UnityEngine.Object owner && owner != null ? owner.name : "external";
                    s_ConnectionDiagnostics.Add(string.Format(
                        System.Globalization.CultureInfo.InvariantCulture,
                        "{0}(external,p={1})", name, count));
                }
            }

            s_ExternalPointSources.Clear();
        }

        /// <summary>Logical の姿勢 1 つから、比較用の有限 packet を作ります（外部描画経路の点用）。</summary>
        private static bool TryCreatePoseDrawPacket(
            in Omni.Logical.RenderPose pose,
            MeshSide side,
            Camera warpCamera,
            SceneView sceneView,
            out ComparisonDrawPacket packet)
        {
            packet = default;
            ref PacketFrame frameState = ref EnsurePacketFrame(side, warpCamera, sceneView);
            if (!frameState.Ok ||
                !RadialGlobalRenderSystem.TryCreateCameraScopedRadialTransform(
                    sceneView.camera,
                    in frameState.Source,
                    in frameState.Context,
                    in pose,
                    out Omni.Rendering.Radial.DrawTransform drawTransform))
            {
                return false;
            }

            packet = new ComparisonDrawPacket(in frameState.Frame, in drawTransform);
            return true;
        }

        private static GraphicsBuffer GetOrCreateExternalPointBuffer(int index, int count)
        {
            while (s_ExternalPointBuffers.Count <= index)
            {
                s_ExternalPointBuffers.Add(null);
            }

            GraphicsBuffer buffer = s_ExternalPointBuffers[index];
            if (buffer == null || !buffer.IsValid() || buffer.count < count)
            {
                buffer?.Release();
                // stride 12 = sizeof(float3)。
                buffer = new GraphicsBuffer(
                    GraphicsBuffer.Target.Structured, Mathf.NextPowerOfTwo(count), 12)
                {
                    name = "Omni Connection Wire External Points"
                };
                s_ExternalPointBuffers[index] = buffer;
            }

            return buffer;
        }

        // ── Shading プロキシ ──────────────────────────────────────────────

        /// <summary>
        /// Standard=Shading用のプロキシを、ワープ前のLogical姿勢から
        /// Scene View Eye基準の恒等camera-relative表示として用意します。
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
        /// 使います。<c>_RadialGlobal_*</c> は <c>RadialInject.hlsl</c> の専用CBUFFERにあり、
        /// MaterialPropertyBlockでRendererごとに上書きできます。選択したRadialCameraの曲線を
        /// 借りつつ中心だけScene ViewのLogical Eyeへ置くことで、変形前を安全域へ圧縮します。
        /// URP/Litへ色とテクスチャだけ移し替えた代替材と違い、ShaderGraphでも手書きでも
        /// 元の見た目がそのまま出ます。
        /// </para>
        /// <para>
        /// 自己中心MPBと <see cref="RadialGlobalRenderSystem.SetWarpExcluded"/> は必ず対で使います。
        /// 除外しないと <c>RefreshTargets</c> の全走査でプロキシが対象に入り、
        /// <c>beginCameraRendering</c> がワープ値を上書きしてプロキシが実物へ重なります。
        /// </para>
        /// <para>
        /// Radial 側のプロキシは<b>作りません</b>。実物の URP 描画そのものが Radial の絵なので、
        /// 作ると同じ絵を2枚重ねることになります。
        /// </para>
        /// </remarks>
        private static void EnsureStandardProxy(
            in ComparisonTarget target,
            Camera warpCamera,
            SceneView sceneView)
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
            s_ProxyLastTouched[key] = s_ProxyFrame;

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

            // 元Rendererの照明入力も、Material/Transformと同じく比較の正本です。
            // これを省くと形と位置は一致してもLightmap、Light Probe、Reflection Probe、
            // Rendering Layer、MPBが既定値になり、Standardだけが暗い偽の比較になります。
            s_StandardBlock ??= new MaterialPropertyBlock();
            SynchronizeStandardProxyRendererStateIfChanged(
                target.SourceRenderer,
                renderer,
                s_StandardBlock);

            // Matrix4x4.rotation は反転scaleや特異行列でUnity Assertを発生させます。
            // Transformの正規化済みworld rotationを直接使い、位置とlossyScaleだけを合わせます。
            // 比較proxyはrootに置くため、sourceのlocal値ではなくworld値を使います。
            proxy.transform.SetPositionAndRotation(
                target.Owner.transform.position,
                target.Owner.transform.rotation);
            proxy.transform.localScale = target.Owner.transform.lossyScale;
            // 画面のどこに描かれるかは下の packet（Logical の差）が決め、Unity の Transform は照明と並べ替えだけに使います。
            // 原点から遠い Scene（EarthToMoon の地球の表面など）では、Transform の位置が Scene View カメラから何百万 m も
            // 離れ、Unity の視錐台カリングが全部のプロキシを落として、変形前の Shading が何も出ませんでした
            // （2026-11-23。isVisible が 256 個中 0）。描画範囲を十分大きくして、カリングで落とされないようにします。
            if (renderer.localBounds.extents.x < ProxyCullingExtent)
            {
                renderer.localBounds = new Bounds(global::UnityEngine.Vector3.zero, global::UnityEngine.Vector3.one * (2.0f * ProxyCullingExtent));
            }

            // Scene View Eye基準の恒等packetは毎フレーム書き直します。Play中は元Materialが元Materialごとの共有
            // ランタイムインスタンスへ差し替えられ、そちらへワープ値が直接書かれるため
            // （RadialGlobalRenderSystem.EnsureRuntimeMaterialInstances）、生成時に1回書く
            // だけではマテリアル側の値に負けます。
            renderer.enabled = TryWriteSceneViewCenteredStandardPacket(
                target.Owner.transform,
                target.SourceRenderer,
                warpCamera,
                sceneView,
                s_StandardBlock);
            if (renderer.enabled)
            {
                renderer.SetPropertyBlock(s_StandardBlock);
            }

            SynchronizeStandardDecalOverlays(target, proxy, mesh, renderer.enabled, s_StandardBlock);
        }

        private readonly struct DecalOverlaySource
        {
            internal DecalOverlaySource(Material material, Matrix4x4 worldToDecal, global::UnityEngine.Vector4 uvScaleBias, Bounds bounds)
            {
                Material = material;
                WorldToDecal = worldToDecal;
                UvScaleBias = uvScaleBias;
                Bounds = bounds;
            }

            internal Material Material { get; }
            internal Matrix4x4 WorldToDecal { get; }
            internal global::UnityEngine.Vector4 UvScaleBias { get; }
            internal Bounds Bounds { get; }
        }

        private static readonly List<DecalOverlaySource> s_FrameDecals = new();
        // Radial版Decal Graphか（IsGeneratedRadialDecalはGraphの中身をファイルから読むので記憶する）。
        // キーはMaterialではなくShaderです。Managerの切替は同じMaterialのShaderを標準↔Radialで入れ替えるので、
        // Materialで記憶すると、標準状態で「対象外」と記憶した結果が切替後も残り、変形前にDecalが出なくなります。
        private static readonly Dictionary<Shader, bool> s_RadialDecalShaderCache = new();
        private static readonly Dictionary<GameObject, List<MeshRenderer>> s_DecalOverlays = new();
        private static readonly int s_DecalWorldToDecalId = Shader.PropertyToID("_OmniDecalMeshWorldToDecal");
        private static readonly int s_DecalUvScaleBiasId = Shader.PropertyToID("_OmniDecalMeshUvScaleBias");
        private static readonly int s_DecalProjectionId = Shader.PropertyToID("_OmniDecalMeshProjection");
        private static readonly int s_DecalLayerMaskId = Shader.PropertyToID("_DecalLayerMaskFromDecal");

        // URPはProjectorにしか_DecalLayerMaskFromDecalを設定せず、Mesh Decalでは0のまま_DECAL_LAYERSのclipで
        // 全画素が落ちます。Shader側はasuintで読むため、全Layerを許可するビット列をfloatへ載せます。
        private static readonly float s_DecalAllLayers = System.BitConverter.Int32BitsToSingle(0x00FFFFFF);
        private static int s_FrameDecalsFrame = int.MinValue;

        /// <summary>
        /// DecalProjectorはRendererではなく、実物のProjector PassはRadial側の写像で深度を復元するため、
        /// Standard Proxyには届きません。Proxyと同じMeshを同じpacketで、Radial版Decal GraphのMesh Passとして
        /// 重ね描きします（投影UVは頂点位置から計算。Shader側は<c>RadialWarpNode.hlsl</c>）。
        /// Standard Shadingを表示するScene Viewの間だけ走り、Game/Playerには影響しません。
        /// </summary>
        private static void SynchronizeStandardDecalOverlays(
            in ComparisonTarget target,
            GameObject proxy,
            Mesh mesh,
            bool proxyEnabled,
            MaterialPropertyBlock block)
        {
            if (s_FrameDecalsFrame != s_ProxyFrame)
            {
                s_FrameDecalsFrame = s_ProxyFrame;
                CollectFrameDecals();
            }

            s_DecalOverlays.TryGetValue(proxy, out List<MeshRenderer> overlays);
            int used = 0;
            if (proxyEnabled && s_FrameDecals.Count > 0 && target.SourceRenderer != null)
            {
                // Decalの範囲は物理座標です。受け手も物理のBoundsで比べます。Renderer.boundsは、Radialが描画するカメラごとに
                // 保守Boundsへ書き換えます（RadialRendererBoundsRegistry）。そのため直前に描いたカメラ次第で物理と食い違い、
                // 重ね描きが出たり出なかったりしました。
                Bounds receiver = RadialPhysicalBounds.Transform(target.Owner.transform.localToWorldMatrix, mesh.bounds);
                for (int i = 0; i < s_FrameDecals.Count; i++)
                {
                    DecalOverlaySource decal = s_FrameDecals[i];
                    if (!decal.Bounds.Intersects(receiver))
                    {
                        continue;
                    }

                    if (overlays == null)
                    {
                        overlays = new List<MeshRenderer>();
                        s_DecalOverlays[proxy] = overlays;
                    }

                    if (used >= overlays.Count)
                    {
                        overlays.Add(CreateDecalOverlay(proxy));
                    }

                    MeshRenderer overlay = overlays[used++];
                    overlay.GetComponent<MeshFilter>().sharedMesh = mesh;
                    int submeshes = Mathf.Max(1, mesh.subMeshCount);
                    Material[] materials = new Material[submeshes];
                    for (int m = 0; m < submeshes; m++)
                    {
                        materials[m] = decal.Material;
                    }

                    overlay.sharedMaterials = materials;
                    block.SetMatrix(s_DecalWorldToDecalId, decal.WorldToDecal);
                    block.SetVector(s_DecalUvScaleBiasId, decal.UvScaleBias);
                    block.SetFloat(s_DecalProjectionId, 1f);
                    block.SetFloat(s_DecalLayerMaskId, s_DecalAllLayers);
                    overlay.SetPropertyBlock(block);
                    overlay.enabled = true;
                }
            }

            if (overlays != null)
            {
                for (int i = used; i < overlays.Count; i++)
                {
                    if (overlays[i] != null && overlays[i].enabled)
                    {
                        overlays[i].enabled = false;
                    }
                }
            }
        }

        private static void CollectFrameDecals()
        {
            s_FrameDecals.Clear();
            foreach (UnityEngine.Rendering.Universal.DecalProjector projector in
                Omni.Converter.RadialSceneMaterialState.EnumerateDecalProjectors())
            {
                Material material = projector != null ? projector.material : null;
                if (material == null || !projector.isActiveAndEnabled)
                {
                    continue;
                }

                Shader decalShader = material.shader;
                if (decalShader == null)
                {
                    continue;
                }

                if (!s_RadialDecalShaderCache.TryGetValue(decalShader, out bool isRadialDecal))
                {
                    isRadialDecal = Omni.Converter.RadialMaterialPreparationService
                        .IsGeneratedRadialDecal(decalShader, out _);
                    s_RadialDecalShaderCache[decalShader] = isRadialDecal;
                }

                if (!isRadialDecal)
                {
                    continue;
                }

                // DecalEntityManagerのsizeOffsetと同じ、投影ボリューム（単位cube）からworldへの行列です。
                global::UnityEngine.Vector3 size = projector.size;
                global::UnityEngine.Vector3 offset = projector.pivot;
                Matrix4x4 projectorToWorld = projector.scaleMode == UnityEngine.Rendering.Universal.DecalScaleMode.InheritFromHierarchy
                    ? projector.transform.localToWorldMatrix
                    : Matrix4x4.TRS(
                        projector.transform.position,
                        projector.transform.rotation,
                        global::UnityEngine.Vector3.one);
                // URP の decal volume は Projector の local Y を法線軸にするため、localToWorld の後へ -Y→Z 回転を入れます。
                Matrix4x4 decalToWorld =
                    projectorToWorld *
                    Matrix4x4.Rotate(global::UnityEngine.Quaternion.Euler(-90f, 0f, 0f)) *
                    Matrix4x4.Translate(new global::UnityEngine.Vector3(offset.x, -offset.z, offset.y)) *
                    Matrix4x4.Scale(new global::UnityEngine.Vector3(size.x, size.z, size.y));
                Bounds bounds = new Bounds(decalToWorld.MultiplyPoint3x4(global::UnityEngine.Vector3.zero), global::UnityEngine.Vector3.zero);
                for (int corner = 0; corner < 8; corner++)
                {
                    bounds.Encapsulate(decalToWorld.MultiplyPoint3x4(new global::UnityEngine.Vector3(
                        (corner & 1) != 0 ? 0.5f : -0.5f,
                        (corner & 2) != 0 ? 0.5f : -0.5f,
                        (corner & 4) != 0 ? 0.5f : -0.5f)));
                }

                s_FrameDecals.Add(new DecalOverlaySource(
                    material,
                    decalToWorld.inverse,
                    new global::UnityEngine.Vector4(projector.uvScale.x, projector.uvScale.y, projector.uvBias.x, projector.uvBias.y),
                    bounds));
            }
        }

        private static MeshRenderer CreateDecalOverlay(GameObject proxy)
        {
            var overlay = new GameObject("Omni Standard Decal Overlay")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            overlay.transform.SetParent(proxy.transform, false);
            overlay.AddComponent<MeshFilter>();
            MeshRenderer renderer = overlay.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            RadialGlobalRenderSystem.SetWarpExcluded(renderer, true);
            s_ProxyRenderers.Add(renderer);
            s_ProxySetChanged = true;
            return renderer;
        }

        /// <summary>
        /// Standard Shading proxyへ、元Rendererのカメラ非依存な照明入力を同期します。
        /// 比較proxyは他カメラへ影を落としてはいけないためshadowCastingModeだけはコピーしません。
        /// </summary>
        private static void SynchronizeStandardProxyRendererState(
            Renderer source,
            MeshRenderer proxy,
            MaterialPropertyBlock destinationBlock)
        {
            destinationBlock?.Clear();
            if (source == null || proxy == null || destinationBlock == null)
            {
                return;
            }

            // 生成経路に依存させず、比較proxyが実シーンへ影を落とさない不変条件をここでも固定します。
            proxy.shadowCastingMode = ShadowCastingMode.Off;
            proxy.gameObject.layer = source.gameObject.layer;
            proxy.receiveShadows = source.receiveShadows;
            proxy.lightmapIndex = source.lightmapIndex;
            proxy.lightmapScaleOffset = source.lightmapScaleOffset;
            proxy.realtimeLightmapIndex = source.realtimeLightmapIndex;
            proxy.realtimeLightmapScaleOffset = source.realtimeLightmapScaleOffset;
            proxy.lightProbeUsage = source.lightProbeUsage;
            proxy.reflectionProbeUsage = source.reflectionProbeUsage;
            proxy.probeAnchor = source.probeAnchor;
            proxy.lightProbeProxyVolumeOverride = source.lightProbeProxyVolumeOverride;
            proxy.renderingLayerMask = source.renderingLayerMask;
            proxy.sortingLayerID = source.sortingLayerID;
            proxy.sortingOrder = source.sortingOrder;
            proxy.rendererPriority = source.rendererPriority;

            // 元のMPBへcomparison packetを追記してからproxyへ設定します。Clearせずにpacketだけを
            // 書くと前フレーム・別対象の値が混ざり、逆に新規blockへpacketだけを書くと元Rendererの
            // 色・Probe補助値などを落とすため、必ずこの順序にします。
            source.GetPropertyBlock(destinationBlock);
        }

        /// <summary>
        /// 元Rendererの照明入力が前回の同期から変わったときだけ、proxyのRenderer設定を書き直します。
        /// Rendererのsetterは値が同じでもdirtyを立てるため、対象数ぶん毎Repaint書くと重くなります。
        /// MPBは毎回元Rendererから読み直します（packetを毎フレーム載せるため）。
        /// </summary>
        private static void SynchronizeStandardProxyRendererStateIfChanged(
            Renderer source,
            MeshRenderer proxy,
            MaterialPropertyBlock destinationBlock)
        {
            if (source == null || proxy == null || destinationBlock == null)
            {
                SynchronizeStandardProxyRendererState(source, proxy, destinationBlock);
                return;
            }

            var hash = new HashCode();
            hash.Add(source.gameObject.layer);
            hash.Add(source.receiveShadows);
            hash.Add(source.lightmapIndex);
            hash.Add(source.lightmapScaleOffset);
            hash.Add(source.realtimeLightmapIndex);
            hash.Add(source.realtimeLightmapScaleOffset);
            hash.Add((int)source.lightProbeUsage);
            hash.Add((int)source.reflectionProbeUsage);
            hash.Add(source.probeAnchor);
            hash.Add(source.lightProbeProxyVolumeOverride);
            hash.Add(source.renderingLayerMask);
            hash.Add(source.sortingLayerID);
            hash.Add(source.sortingOrder);
            hash.Add(source.rendererPriority);
            int current = hash.ToHashCode();
            if (s_ProxySyncHash.TryGetValue(proxy, out int previous) && previous == current &&
                proxy.shadowCastingMode == ShadowCastingMode.Off)
            {
                destinationBlock.Clear();
                source.GetPropertyBlock(destinationBlock);
                return;
            }

            SynchronizeStandardProxyRendererState(source, proxy, destinationBlock);
            s_ProxySyncHash[proxy] = current;
        }

        /// <summary>Standard proxy照明同期の回帰テスト境界です。</summary>
        internal static void SynchronizeStandardProxyRendererStateForTesting(
            Renderer source,
            MeshRenderer proxy,
            MaterialPropertyBlock destinationBlock) =>
            SynchronizeStandardProxyRendererState(source, proxy, destinationBlock);

        /// <summary>
        /// 変形前のLogical姿勢を、観測中のScene View Eyeからの物理差分P-Eで表示します。
        /// 選択CameraのRadial曲線を適用せず、絶対floatも経由しません。
        /// </summary>
        private static bool TryWriteSceneViewCenteredStandardPacket(
            global::UnityEngine.Transform target,
            Renderer sourceRenderer,
            Camera warpCamera,
            SceneView sceneView,
            MaterialPropertyBlock block)
        {
            if (target == null || warpCamera == null || sceneView == null ||
                sceneView.camera == null || block == null)
            {
                return false;
            }

            // Scene View Eye基準のframe共通部分は対象に依存しないので、Repaint中は1回だけ作ります。
            ref PacketFrame frameState = ref s_PacketFrames[2];
            if (!s_InDrawComparisons || !frameState.Valid)
            {
                frameState.Ok = TryCreateStandardProxyPacketFrame(
                    warpCamera, sceneView,
                    out frameState.Context, out frameState.Source, out frameState.Frame);
                frameState.HasCenter = frameState.Ok && TryResolveSelfCenteredCenter(
                    in frameState, sceneView.camera, out frameState.Center);
                frameState.Valid = s_InDrawComparisons;
            }

            if (!frameState.Ok)
            {
                return false;
            }

            if (!TryCreateTargetDrawTransform(
                    in frameState,
                    sceneView.camera,
                    sourceRenderer,
                    target,
                    out Omni.Rendering.Radial.DrawTransform drawTransform))
            {
                return false;
            }

            RadialGlobalRenderSystem.WriteWarpParameters(block, in frameState.Frame);
            RadialGlobalRenderSystem.WriteRadialTransformParameters(
                block,
                in drawTransform);
            return true;
        }

        private static bool TryCreateStandardProxyPacketFrame(
            Camera warpCamera,
            SceneView sceneView,
            out Omni.Logical.SceneViewRenderContext selfCenteredContext,
            out RadialWarpSource source,
            out RadialGlobalRenderSystem.WarpParameters parameters)
        {
            selfCenteredContext = default;
            source = default;
            parameters = default;
            if (!warpCamera.TryGetComponent(out RadialCamera driver) || !driver.enabled)
            {
                return false;
            }

            Omni.Logical.SceneViewRenderContext renderedContext =
                SceneViewViewportController.GetLastRenderedContext(sceneView.camera);
            if (!renderedContext.TryGetCameraPosition(
                    sceneView.camera.transform,
                    out Omni.Logical.Position3 logicalEye))
            {
                return false;
            }

            selfCenteredContext = new Omni.Logical.SceneViewRenderContext(
                logicalEye,
                sceneView.camera.transform.position,
                false,
                logicalEye);
            source = RadialWarpSource.SelfCentered(
                driver,
                applyShellCulling: false);
            return RadialGlobalRenderSystem.TryCreateCameraRelativeWarpParameters(
                sceneView.camera,
                in source,
                in selfCenteredContext,
                // 目を中心に、距離だけを対数で縮める(恒等にしない)。目から出る向きは変えないので、画面上の形・大きさ・位置は
                // 縮めない場合と同じ。恒等だと、描画の間の遠い側(遠い側 ÷ 近い側 ≤ 2²⁰ で抑えられ、実測 3.8E+05 m)より
                // 遠い変形前が切り取られ、CosmicScale では変形前がほぼ写らなかった(2026-11-24)。
                // 代わりに、遠い変形前と変形後の前後は、正確な距離ではなく縮めた奥行きで決まる。
                identity: false,
                out parameters);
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
            // receiveShadows / Lightmap / Probe / Rendering Layer / MPBは毎Repaint元Rendererから
            // 同期します。これらはproxy自身の見え方にしか効かず、実物と揃えないと
            // 「Standardだけ環境光や反射が無くて暗い」という別の比較の嘘になります。
            renderer.shadowCastingMode = ShadowCastingMode.Off;

            RadialGlobalRenderSystem.SetWarpExcluded(renderer, true);

            s_ProxyRenderers.Add(renderer);
            s_ProxySetChanged = true;
            ComparisonMarkers.ProxyCreated++;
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
                if (s_TouchedThisFrame.Contains(pair.Key))
                {
                    continue;
                }

                // 今フレーム使われなかったproxyは、まず描画だけ止めて残します。視点を戻したときに
                // 作り直さず再利用でき、GameObjectの生成・破棄による再収集を避けられます。
                if (s_ProxyLastTouched.TryGetValue(pair.Key, out int lastTouched) &&
                    s_ProxyFrame - lastTouched <= ProxyGraceFrames &&
                    pair.Value != null)
                {
                    if (pair.Value.TryGetComponent(out MeshRenderer idle) && idle.enabled)
                    {
                        idle.enabled = false;
                    }

                    if (s_DecalOverlays.TryGetValue(pair.Value, out List<MeshRenderer> idleOverlays))
                    {
                        for (int o = 0; o < idleOverlays.Count; o++)
                        {
                            if (idleOverlays[o] != null)
                            {
                                idleOverlays[o].enabled = false;
                            }
                        }
                    }

                    continue;
                }

                s_StaleKeyBuffer.Add(pair.Key);
            }

            for (int i = 0; i < s_StaleKeyBuffer.Count; i++)
            {
                RemoveProxy(s_StaleKeyBuffer[i]);
            }
        }

        private static void RemoveProxy((GameObject Object, MeshSide Side) key)
        {
            s_ProxyLastTouched.Remove(key);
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
                if (r is MeshRenderer meshRenderer)
                {
                    s_ProxySyncHash.Remove(meshRenderer);
                }

                s_ProxyRenderers.Remove(r);
                s_CameraHiddenProxies.Remove(r);
                RadialGlobalRenderSystem.SetWarpExcluded(r, false);
            }

            if (s_DecalOverlays.TryGetValue(proxy, out List<MeshRenderer> overlays))
            {
                for (int i = 0; i < overlays.Count; i++)
                {
                    if (overlays[i] != null)
                    {
                        s_ProxyRenderers.Remove(overlays[i]);
                        s_CameraHiddenProxies.Remove(overlays[i]);
                        RadialGlobalRenderSystem.SetWarpExcluded(overlays[i], false);
                    }
                }

                s_DecalOverlays.Remove(proxy);
            }

            UnityEngine.Object.DestroyImmediate(proxy);
            s_ProxySetChanged = true;
            ComparisonMarkers.ProxyDestroyed++;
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
            DestroyProxiesAndCaches();
        }

        internal static void RestoreOwnedSceneViewHidingForTesting()
        {
            RemoveAllProxiesAndRestoreRenderers();
        }

        private static void DestroyProxiesAndCaches()
        {
            foreach (KeyValuePair<(GameObject Object, MeshSide Side), GameObject> pair in s_Proxies)
            {
                DestroyProxy(pair.Value);
            }

            s_Proxies.Clear();
            s_DecalOverlays.Clear();
            s_RadialDecalShaderCache.Clear();
            s_FrameDecals.Clear();
            s_FrameDecalsFrame = int.MinValue;
            s_ProxyRenderers.Clear();
            s_CameraHiddenProxies.Clear();
            s_ProxyLastTouched.Clear();
            s_ProxySyncHash.Clear();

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
            for (int i = 0; i < s_ExternalPointBuffers.Count; i++)
            {
                s_ExternalPointBuffers[i]?.Release();
            }

            s_ExternalPointBuffers.Clear();

            // Terrain格子のMeshは new Mesh() で確保した実体です（GameObjectに紐付いていないため
            // s_Proxiesの破棄では回収されません）。参照を破棄する前に明示的にDestroyします。
            foreach (KeyValuePair<Terrain, (global::UnityEngine.Vector3[] Vertices, int[] Triangles, Mesh Mesh)> pair in s_TerrainLatticeCache)
            {
                if (pair.Value.Mesh != null)
                {
                    UnityEngine.Object.DestroyImmediate(pair.Value.Mesh);
                }
            }

            s_TerrainLatticeCache.Clear();
        }

        // ── 旧SceneVisibility状態の明示的な救済 ──────────────────────────

        /// <summary>
        /// 旧バージョンまたは異常終了でSceneVisibilityに残った比較対象の非表示状態を、
        /// 明示的な回復操作として表示へ戻します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 現在の通常描画はSceneVisibilityManagerを変更せず、カメラ単位の抑止だけを使います。
        /// この処理は通常フレーム、モード切替、cleanupからは呼びません。
        /// </para>
        /// <para>
        /// Unity 標準のShow Allと違い、RadialGlobalRenderSystemの対象だけを戻します。
        /// 利用者が目アイコンで自分で隠した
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

            IReadOnlyList<Terrain> terrains = s_ComparisonTargets.Terrains;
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

            SceneView.RepaintAll();

            Debug.Log(OmniL10n.Tr(
                "[Omni] Cleared Scene View hiding ({0} target(s)). " +
                "If this still doesn't show them, try Show All in the Scene View visibility toolbar.",
                shown));
        }

        internal static void RecoverStaleSceneViewHidingForTesting()
        {
            ForceShowAllHiddenTargets();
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

        internal static (global::UnityEngine.Vector3[] Vertices, int[] Triangles) GetOrCacheMeshData(Mesh mesh)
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
