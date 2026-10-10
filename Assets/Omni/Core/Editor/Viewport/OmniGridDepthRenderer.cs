using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Viewport
{
    /// <summary>
    /// Scene ViewのグリッドをGPU深度で描くための、画面座標プリミティブです。
    /// <para>
    /// 座標は既に投影済みのNDC（x/y は -1..1、z は現在のGPU深度）です。頂点シェーダーは
    /// 行列を掛けずにそのままclip座標として出力するため、論理座標・Radial写像の正本は
    /// 呼び出し側の投影Builderに残ります。
    /// </para>
    /// </summary>
    internal readonly struct OmniGridClipVertex
    {
        internal readonly Vector3 ClipPosition;
        internal readonly Color Color;

        /// <summary>
        /// 投影済みのグリッド頂点を作成します。
        /// </summary>
        /// <param name="clipPosition">NDCのx/yと現在のGPU深度z。非有限値の頂点は描画時に捨てます。</param>
        /// <param name="color">通常時のRGBA色。グリッド・端点・文字グリフで共通に使います。</param>
        internal OmniGridClipVertex(Vector3 clipPosition, Color color)
        {
            ClipPosition = clipPosition;
            Color = color;
        }
    }

    /// <summary>
    /// 画面上で一定太さに展開するグリッド線です。土星/銀河Scene Viewの論理グリッドBuilderが
    /// world座標を投影したあと、この型だけをGPU描画境界へ渡します。
    /// </summary>
    internal readonly struct OmniGridDepthLine
    {
        internal readonly OmniGridClipVertex Start;
        internal readonly OmniGridClipVertex End;
        internal readonly float WidthPixels;

        internal OmniGridDepthLine(
            OmniGridClipVertex start,
            OmniGridClipVertex end,
            float widthPixels)
        {
            Start = start;
            End = end;
            WidthPixels = widthPixels;
        }
    }

    /// <summary>
    /// ラベルの1 glyph、端点などを表すclip-space quadです。TextCore連携はこの型を生成する層で
    /// 完結させ、GPU深度Renderer自身はフォントAtlasや文字列を所有しません。
    /// </summary>
    internal readonly struct OmniGridDepthQuad
    {
        internal readonly OmniGridClipVertex BottomLeft;
        internal readonly OmniGridClipVertex TopLeft;
        internal readonly OmniGridClipVertex TopRight;
        internal readonly OmniGridClipVertex BottomRight;
        internal readonly Vector2 BottomLeftUv;
        internal readonly Vector2 TopLeftUv;
        internal readonly Vector2 TopRightUv;
        internal readonly Vector2 BottomRightUv;
        internal readonly bool UsesTexture;

        internal OmniGridDepthQuad(
            OmniGridClipVertex bottomLeft,
            OmniGridClipVertex topLeft,
            OmniGridClipVertex topRight,
            OmniGridClipVertex bottomRight)
            : this(
                bottomLeft, topLeft, topRight, bottomRight,
                Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero, false)
        {
        }

        internal OmniGridDepthQuad(
            OmniGridClipVertex bottomLeft,
            OmniGridClipVertex topLeft,
            OmniGridClipVertex topRight,
            OmniGridClipVertex bottomRight,
            Vector2 bottomLeftUv,
            Vector2 topLeftUv,
            Vector2 topRightUv,
            Vector2 bottomRightUv)
            : this(
                bottomLeft, topLeft, topRight, bottomRight,
                bottomLeftUv, topLeftUv, topRightUv, bottomRightUv, true)
        {
        }

        private OmniGridDepthQuad(
            OmniGridClipVertex bottomLeft,
            OmniGridClipVertex topLeft,
            OmniGridClipVertex topRight,
            OmniGridClipVertex bottomRight,
            Vector2 bottomLeftUv,
            Vector2 topLeftUv,
            Vector2 topRightUv,
            Vector2 bottomRightUv,
            bool usesTexture)
        {
            BottomLeft = bottomLeft;
            TopLeft = topLeft;
            TopRight = topRight;
            BottomRight = bottomRight;
            BottomLeftUv = bottomLeftUv;
            TopLeftUv = topLeftUv;
            TopRightUv = topRightUv;
            BottomRightUv = bottomRightUv;
            UsesTexture = usesTexture;
        }
    }

    /// <summary>
    /// 1回のScene View描画に渡すグリッドPrimitive群です。呼び出し側が所有し、
    /// <see cref="OmniGridDepthRenderer.Submit"/>は配列を保持しません。
    /// </summary>
    internal readonly struct OmniGridDepthFrame
    {
        internal readonly IReadOnlyList<OmniGridDepthLine> Lines;
        internal readonly IReadOnlyList<OmniGridDepthQuad> LabelGlyphs;
        internal readonly bool RequestDepthOcclusion;
        internal readonly Texture GlyphTexture;

        internal OmniGridDepthFrame(
            IReadOnlyList<OmniGridDepthLine> lines,
            IReadOnlyList<OmniGridDepthQuad> labelGlyphs,
            bool requestDepthOcclusion = true,
            Texture glyphTexture = null)
        {
            Lines = lines;
            LabelGlyphs = labelGlyphs;
            RequestDepthOcclusion = requestDepthOcclusion;
            GlyphTexture = glyphTexture;
        }
    }

    /// <summary>
    /// Scene Viewのdepth occlusion要求を、描画可能性とは独立して分類します。
    /// </summary>
    internal enum OmniGridDepthAvailability
    {
        /// <summary>呼び出し側がdepth occlusionを要求していません。</summary>
        NotRequested,
        /// <summary>現在のScene View render targetでdepth testを実行できます。</summary>
        Ready,
        /// <summary>Domain reload直後やゼロサイズviewportのため、次のRepaintで再評価します。</summary>
        Deferred,
        /// <summary>必要なGPU資源を解決できない永続的な障害です。</summary>
        Unavailable,
    }

    /// <summary>GPU深度グリッドの提出結果です。</summary>
    internal enum OmniGridDepthRenderStatus
    {
        /// <summary>深度手前/奥の2 passで描画できます。</summary>
        Ready,
        /// <summary>深度を使えないため、可視側へ倒した非遮蔽描画です。</summary>
        FallbackUnoccluded,
        /// <summary>ShaderまたはScene View Cameraを解決できず描画できません。</summary>
        Faulted,
    }

    /// <summary>
    /// <see cref="OmniGridDepthRenderer.RenderCached"/>が、前回提出したMeshを実際に描けたかです。
    /// <para>
    /// GPU側のMeshは<see cref="OmniGridDepthRenderer"/>が所有し、Scene開閉やShader資源の再解決で
    /// 破棄されます。呼び出し側のCPUキャッシュはそれとは別の寿命を持つため、「CPUキャッシュは
    /// 有効だがGPU Meshは空」という状態が起こり得ます。その場合に無言で欠落させないよう、
    /// 再生できなかったことを呼び出し側へ返します。
    /// </para>
    /// </summary>
    internal enum OmniGridDepthReplayStatus
    {
        /// <summary>1 passも描けませんでした。呼び出し側は手持ちのPrimitiveで再提出します。</summary>
        NotDrawn,
        /// <summary>キャッシュ済みMeshを描きました（遮蔽passだけが落ちた場合も含みます）。</summary>
        Drawn,
    }

    /// <summary>
    /// <see cref="OmniGridDepthRenderer.Submit"/>の診断結果です。障害時にCPUの全Renderer遮蔽へ
    /// 戻さず、呼び出し側が非遮蔽表示と検証不合格を記録するために使います。
    /// </summary>
    internal readonly struct OmniGridDepthSubmissionResult
    {
        internal readonly OmniGridDepthRenderStatus Status;
        internal readonly string Diagnostic;

        internal bool UsesDepthOcclusion => Status == OmniGridDepthRenderStatus.Ready;

        internal OmniGridDepthSubmissionResult(OmniGridDepthRenderStatus status, string diagnostic)
        {
            Status = status;
            Diagnostic = diagnostic;
        }
    }

    /// <summary>
    /// Scene View単位で動的Mesh/Material/CommandBufferを所有し、投影済みグリッドをGPU深度で
    /// 描画します。<b>このクラスはRepaintを要求しません。</b>静止中の再描画連鎖を復活させない
    /// ため、既存の<see cref="OmniEditorSpatialBoundary.DrawBoundaryGrid"/>からはRepaintごとに
    /// 1回だけ<see cref="Submit"/>を呼ぶ統合に限定してください。
    /// </summary>
    [InitializeOnLoad]
    internal static class OmniGridDepthRenderer
    {
        private const string ShaderName = "Hidden/Omni/EditorGridDepth";
        private const string DepthUnavailableWarning =
            "[Omni] Scene View depth is unavailable; grid occlusion is disabled and drawing remains fail-open.";
        private const float MinimumLineLengthPixels = 0.01f;
        private const float DefaultLineWidthPixels = 1.0f;

        private static readonly Dictionary<EntityId, PerSceneViewState> States = new();
        private static readonly List<EntityId> DeadStateIds = new();
        private static readonly List<Vector3> Vertices = new(1024);
        private static readonly List<Color32> Colors = new(1024);
        private static readonly List<Vector2> Uvs = new(1024);
        private static readonly List<int> Indices = new(1536);

        private static readonly int VisibleZTestId = Shader.PropertyToID("_VisibleZTest");
        private static readonly int OccludedZTestId = Shader.PropertyToID("_OccludedZTest");
        private static readonly int OccludedOpacityId = Shader.PropertyToID("_OccludedOpacity");
        private static readonly int UseTextureId = Shader.PropertyToID("_UseTexture");
        private static bool s_DepthUnavailableWarningPending;

        static OmniGridDepthRenderer()
        {
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
            Camera.onPostRender += OnCameraPostRender;
            // Scene Viewを閉じた場合は次のCamera callbackが来ないため、updateで資源だけを掃除する。
            // ここではRepaintを要求せず、辞書内のScene View参照だけを軽量にprobeする。
            EditorApplication.update += PruneDestroyedStates;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosed += OnSceneClosed;
            AssemblyReloadEvents.beforeAssemblyReload += DisposeAll;
            EditorApplication.quitting += DisposeAll;
        }

        /// <summary>
        /// Boundary統合前にGPUグリッドを利用できるか判定します。Scene View Camera、Shader、Materialを
        /// <see cref="Submit"/>と同じScene View単位で解決するため、trueの直後にSubmitした場合も
        /// 別の共有資源へ切り替わりません。
        /// </summary>
        /// <param name="sceneView">統合対象のScene View。nullまたはCamera無しはfalseです。</param>
        /// <returns>GPU深度グリッド用のMesh/Material/CommandBufferを確保できるときtrueです。</returns>
        internal static bool IsAvailable(SceneView sceneView)
        {
            PruneDestroyedStates();
            if (sceneView == null || sceneView.camera == null)
            {
                return false;
            }

            PerSceneViewState state = GetOrCreate(sceneView);
            return state.TryEnsureResources(out _);
        }
        /// <summary>
        /// グリッドの投影済みPrimitiveを提出します。Scene Viewごとに最後に提出された1フレームだけを
        /// 保持し、Camera終了時に描画します。
        /// </summary>
        /// <param name="sceneView">対象Scene View。nullまたはCamera無しではFaultedを返します。</param>
        /// <param name="frame">線とTextCore glyph quad。nullリストは空として扱います。</param>
        /// <returns>深度利用可否と、非遮蔽縮退の理由です。</returns>
        internal static OmniGridDepthSubmissionResult Submit(
            SceneView sceneView,
            in OmniGridDepthFrame frame)
        {
            PruneDestroyedStates();
            if (sceneView == null || sceneView.camera == null)
            {
                return new OmniGridDepthSubmissionResult(
                    OmniGridDepthRenderStatus.Faulted,
                    "Scene View camera is unavailable.");
            }

            PerSceneViewState state = GetOrCreate(sceneView);
            if (!state.TryEnsureResources(out string resourceDiagnostic))
            {
                ResolveSubmission(state, ResolveDepthAvailability(
                    frame.RequestDepthOcclusion, sceneView.camera, resourcesAvailable: false));
                return new OmniGridDepthSubmissionResult(
                    OmniGridDepthRenderStatus.Faulted,
                    resourceDiagnostic);
            }

            BuildMesh(state.Mesh, sceneView.camera, frame.Lines, null);
            BuildMesh(state.GlyphMesh, sceneView.camera, null, frame.LabelGlyphs);
            state.SetGlyphTexture(frame.GlyphTexture);
            state.HasPendingFrame = state.Mesh.vertexCount > 0 || state.GlyphMesh.vertexCount > 0;
            OmniGridDepthAvailability availability = ResolveDepthAvailability(
                frame.RequestDepthOcclusion, sceneView.camera, resourcesAvailable: true);
            return ResolveSubmission(state, availability);
        }

        /// <summary>
        /// Console警告を現在のScene GUI/Repaintから切り離し、次のEditor更新境界へ積みます。
        /// Repaint中の同期ログはConsole/UI Toolkitの再描画を呼び、DX12 frameを破壊するため禁止です。
        /// </summary>
        private static void QueueDepthUnavailableWarning()
        {
            if (s_DepthUnavailableWarningPending)
            {
                return;
            }

            s_DepthUnavailableWarningPending = true;
            EditorApplication.delayCall -= FlushDepthUnavailableWarning;
            EditorApplication.delayCall += FlushDepthUnavailableWarning;
        }

        private static void FlushDepthUnavailableWarning()
        {
            EditorApplication.delayCall -= FlushDepthUnavailableWarning;
            if (!s_DepthUnavailableWarningPending)
            {
                return;
            }

            s_DepthUnavailableWarningPending = false;
            Debug.LogWarning(DepthUnavailableWarning);
        }

        /// <summary>テストとDomain/Scene破棄時に保留中の警告を安全に解除します。</summary>
        internal static void CancelDeferredDepthUnavailableWarningForTesting()
        {
            s_DepthUnavailableWarningPending = false;
            EditorApplication.delayCall -= FlushDepthUnavailableWarning;
        }

        /// <summary>
        /// <see cref="Submit"/>済みのMeshを、現在のScene View Repaintで直ちに描画します。
        /// <para>
        /// <see cref="OmniEditorSpatialBoundary.DrawBoundaryGrid"/> のGPU移行統合点は、全線と
        /// glyphをまとめてSubmitした直後に、このメソッドを1回だけ呼びます。成功時はpendingを
        /// 消費するため、Camera終端のCommandBuffer経路は同じフレームを二重描画しません。
        /// </para>
        /// </summary>
        /// <param name="sceneView">現在RepaintしているScene View。提出時と同じCameraである必要があります。</param>
        /// <param name="submission">直前のSubmit結果。FaultedではGPU描画を試みません。</param>
        /// <returns>Visible passと必要なOccluded passを実行できたときtrueです。</returns>
        internal static bool RenderImmediate(
            SceneView sceneView,
            in OmniGridDepthSubmissionResult submission)
        {
            if (submission.Status == OmniGridDepthRenderStatus.Faulted ||
                sceneView == null || sceneView.camera == null ||
                !States.TryGetValue(sceneView.camera.GetEntityId(), out PerSceneViewState state) ||
                state.SceneView != sceneView || !state.HasPendingFrame ||
                state.Mesh == null || state.GlyphMesh == null || state.Material == null ||
                state.GlyphMaterial == null)
            {
                return false;
            }

            ConfigureDepthTests(state);
            bool visibleDrawn = DrawImmediateMesh(state.Mesh, state.Material, 0);
            // LastVisibleDrawnは「可視passを全て描けたか」なので、線Meshが空でglyphだけ描けた
            // フレームではfalseになります。キャッシュ再生の二重描画判定には使えないため、
            // 「1 passでも描けたか」を別に記録します。
            bool anyPassDrawn = visibleDrawn;
            if (state.GlyphMesh.vertexCount > 0)
            {
                bool glyphDrawn = DrawImmediateMesh(state.GlyphMesh, state.GlyphMaterial, 0);
                visibleDrawn &= glyphDrawn;
                anyPassDrawn |= glyphDrawn;
            }

            bool occludedDrawn = !state.UseDepthOcclusion;
            if (visibleDrawn && state.UseDepthOcclusion)
            {
                occludedDrawn = DrawImmediateMesh(state.Mesh, state.Material, 1);
                if (state.GlyphMesh.vertexCount > 0)
                {
                    occludedDrawn &= DrawImmediateMesh(state.GlyphMesh, state.GlyphMaterial, 1);
                }
            }

            // SetPass失敗もCamera終端で再試行すると二重表示になり得るため、提出は必ず消費します。
            state.HasPendingFrame = false;
            state.CommandBuffer.Clear();
            state.LastVisibleDrawn = visibleDrawn;
            state.LastOccludedDrawn = occludedDrawn;
            state.LastAnyPassDrawn = anyPassDrawn;
            state.LastImmediateResult = visibleDrawn && occludedDrawn;
            return state.LastImmediateResult;
        }

        /// <summary>
        /// 前回SubmitしたMeshを再利用して、現在のScene View Repaintだけを実行します。
        /// Primitive内容が変わらないアイドルフレームではMesh再構築とList走査を省略します。
        /// </summary>
        /// <remarks>
        /// GPU Meshの寿命は呼び出し側のCPUキャッシュと一致しません（Scene開閉の
        /// <see cref="DisposeAll"/>やShader資源の再解決でMeshだけが失われます）。1 passも描けな
        /// かったときは<see cref="OmniGridDepthReplayStatus.NotDrawn"/>を返すので、呼び出し側は
        /// <see cref="ShouldResubmitAfterReplay"/>で判定して<see cref="Submit"/>へ戻してください。
        /// </remarks>
        internal static OmniGridDepthReplayStatus RenderCached(
            SceneView sceneView, bool requestDepthOcclusion)
        {
            if (sceneView == null || sceneView.camera == null ||
                !States.TryGetValue(sceneView.camera.GetEntityId(), out PerSceneViewState state) ||
                state.SceneView != sceneView)
            {
                return OmniGridDepthReplayStatus.NotDrawn;
            }

            if (!state.TryEnsureResources(out _))
            {
                ResolveSubmission(state, ResolveDepthAvailability(
                    requestDepthOcclusion, sceneView.camera, resourcesAvailable: false));
                return OmniGridDepthReplayStatus.NotDrawn;
            }

            OmniGridDepthAvailability availability = ResolveDepthAvailability(
                requestDepthOcclusion, sceneView.camera, resourcesAvailable: true);
            OmniGridDepthSubmissionResult submission = ResolveSubmission(state, availability);
            state.HasPendingFrame = state.Mesh.vertexCount > 0 || state.GlyphMesh.vertexCount > 0;
            if (!state.HasPendingFrame)
            {
                // Mesh再生成直後は頂点が無く、RenderImmediateはLastVisibleDrawnを更新しません。
                // 前フレームの値を成功と読み違えないよう、ここで再生不能を確定させます。
                return OmniGridDepthReplayStatus.NotDrawn;
            }

            RenderImmediate(sceneView, in submission);
            return state.LastAnyPassDrawn
                ? OmniGridDepthReplayStatus.Drawn
                : OmniGridDepthReplayStatus.NotDrawn;
        }

        /// <summary>
        /// キャッシュ再生の結果と、呼び出し側が持っているPrimitive数から、同じRepaintで
        /// <see cref="Submit"/>へ戻すべきかを判定します。
        /// </summary>
        /// <remarks>
        /// 描くものが無いフレームまで再提出すると、空Meshの再構築を毎フレーム繰り返すため、
        /// 「描けなかった」かつ「描くものがある」ときだけ再提出します。部分的にでも描けた
        /// （<see cref="OmniGridDepthReplayStatus.Drawn"/>）場合は、二重描画になるので戻しません。
        /// </remarks>
        internal static bool ShouldResubmitAfterReplay(
            OmniGridDepthReplayStatus status, int lineCount, int quadCount)
        {
            return status != OmniGridDepthReplayStatus.Drawn && (lineCount > 0 || quadCount > 0);
        }

        internal static bool TryGetLastMeshDiagnosticsForTesting(
            SceneView sceneView,
            out int lineMeshVertexCount,
            out int glyphMeshVertexCount,
            out bool hasPendingFrame,
            out bool useDepthOcclusion,
            out bool lastVisibleDrawn,
            out bool lastOccludedDrawn,
            out bool lastImmediateResult)
        {
            lineMeshVertexCount = 0;
            glyphMeshVertexCount = 0;
            hasPendingFrame = false;
            useDepthOcclusion = false;
            lastVisibleDrawn = false;
            lastOccludedDrawn = false;
            lastImmediateResult = false;
            if (sceneView == null || sceneView.camera == null ||
                !States.TryGetValue(sceneView.camera.GetEntityId(), out PerSceneViewState state) ||
                state.SceneView != sceneView)
            {
                return false;
            }

            lineMeshVertexCount = state.Mesh != null ? state.Mesh.vertexCount : 0;
            glyphMeshVertexCount = state.GlyphMesh != null ? state.GlyphMesh.vertexCount : 0;
            hasPendingFrame = state.HasPendingFrame;
            useDepthOcclusion = state.UseDepthOcclusion;
            lastVisibleDrawn = state.LastVisibleDrawn;
            lastOccludedDrawn = state.LastOccludedDrawn;
            lastImmediateResult = state.LastImmediateResult;
            return true;
        }
        private static bool DrawImmediateMesh(Mesh mesh, Material material, int pass)
        {
            if (mesh == null || mesh.vertexCount == 0 || material == null || !material.SetPass(pass))
            {
                return false;
            }

            Graphics.DrawMeshNow(mesh, Matrix4x4.identity);
            return true;
        }

        /// <summary>
        /// 指定Scene ViewのGPU資源を即時解放します。Dock解除などでScene Viewを明示的に閉じる
        /// Editor拡張から呼べます。通常の破棄は次のCamera callbackで自動検出します。
        /// </summary>
        internal static void Dispose(SceneView sceneView)
        {
            if (sceneView == null)
            {
                return;
            }

            foreach (KeyValuePair<EntityId, PerSceneViewState> pair in States)
            {
                if (pair.Value.SceneView == sceneView)
                {
                    pair.Value.Dispose();
                    DeadStateIds.Add(pair.Key);
                }
            }

            for (int i = 0; i < DeadStateIds.Count; i++)
            {
                States.Remove(DeadStateIds[i]);
            }

            DeadStateIds.Clear();
        }

        /// <summary>
        /// NDC深度とプラットフォームのReversed-Z設定から、可視/遮蔽に使う比較関数を返します。
        /// EditModeテストではこの純粋ヘルパーだけを使い、GPUの有無に依存せず検証できます。
        /// </summary>
        internal static void ResolveDepthTests(
            bool usesReversedZ,
            out CompareFunction visible,
            out CompareFunction occluded)
        {
            visible = usesReversedZ ? CompareFunction.GreaterEqual : CompareFunction.LessEqual;
            occluded = usesReversedZ ? CompareFunction.Less : CompareFunction.Greater;
        }

        /// <summary>
        /// 2つの深度値の前後関係を判定します。どちらかが非有限なら、欠落を作らない可視側へ倒します。
        /// </summary>
        internal static bool IsGridInFrontOfSceneDepth(
            float gridDepth,
            float sceneDepth,
            bool usesReversedZ)
        {
            if (!float.IsFinite(gridDepth) || !float.IsFinite(sceneDepth))
            {
                return true;
            }

            return usesReversedZ ? gridDepth >= sceneDepth : gridDepth <= sceneDepth;
        }

        private static void OnEndCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (GraphicsSettings.currentRenderPipeline == null)
            {
                return;
            }

            ExecuteForCamera(camera, commandBuffer => context.ExecuteCommandBuffer(commandBuffer));
        }

        private static void OnCameraPostRender(Camera camera)
        {
            if (GraphicsSettings.currentRenderPipeline != null)
            {
                return;
            }

            ExecuteForCamera(camera, Graphics.ExecuteCommandBuffer);
        }

        private static void ExecuteForCamera(Camera camera, Action<CommandBuffer> execute)
        {
            if (camera == null || execute == null || !States.TryGetValue(camera.GetEntityId(), out PerSceneViewState state))
            {
                return;
            }

            if (state.SceneView == null || state.SceneView.camera != camera)
            {
                // 既に破棄済みのScene ViewではDispose(SceneView)へ戻せないため、Camera keyから
                // 直接外します。次のScene Viewへ古いGPU資源を持ち越しません。
                state.Dispose();
                States.Remove(camera.GetEntityId());
                return;
            }

            if (!state.HasPendingFrame || state.Mesh == null || state.GlyphMesh == null ||
                state.Material == null || state.GlyphMaterial == null)
            {
                return;
            }

            state.CommandBuffer.Clear();
            ConfigureDepthTests(state);
            if (state.Mesh.vertexCount > 0)
            {
                state.CommandBuffer.DrawMesh(state.Mesh, Matrix4x4.identity, state.Material, 0, 0);
            }
            if (state.GlyphMesh.vertexCount > 0)
            {
                state.CommandBuffer.DrawMesh(state.GlyphMesh, Matrix4x4.identity, state.GlyphMaterial, 0, 0);
            }
            if (state.UseDepthOcclusion)
            {
                if (state.Mesh.vertexCount > 0)
                {
                    state.CommandBuffer.DrawMesh(state.Mesh, Matrix4x4.identity, state.Material, 0, 1);
                }
                if (state.GlyphMesh.vertexCount > 0)
                {
                    state.CommandBuffer.DrawMesh(state.GlyphMesh, Matrix4x4.identity, state.GlyphMaterial, 0, 1);
                }
            }

            execute(state.CommandBuffer);
            state.CommandBuffer.Clear();
            state.HasPendingFrame = false;
        }

        private static void ConfigureDepthTests(PerSceneViewState state)
        {
            CompareFunction visible;
            CompareFunction occluded;
            if (!state.UseDepthOcclusion)
            {
                visible = CompareFunction.Always;
                occluded = CompareFunction.Always;
            }
            else
            {
                ResolveDepthTests(SystemInfo.usesReversedZBuffer, out visible, out occluded);
            }

            ConfigureMaterialDepthTests(state.Material, visible, occluded);
            ConfigureMaterialDepthTests(state.GlyphMaterial, visible, occluded);
        }

        private static void ConfigureMaterialDepthTests(
            Material material, CompareFunction visible, CompareFunction occluded)
        {
            if (material == null)
            {
                return;
            }

            material.SetInt(VisibleZTestId, (int)visible);
            material.SetInt(OccludedZTestId, (int)occluded);
            material.SetFloat(OccludedOpacityId, 0.5f);
        }

        private static PerSceneViewState GetOrCreate(SceneView sceneView)
        {
            EntityId id = sceneView.camera.GetEntityId();
            if (!States.TryGetValue(id, out PerSceneViewState state))
            {
                state = new PerSceneViewState(sceneView);
                States.Add(id, state);
            }

            return state;
        }

        /// <summary>
        /// Scene Viewカメラの一時状態とGPU資源障害を分離します。
        /// Camera.enabledはEditorによる明示描画の可否を表さないため判定に使用しません。
        /// </summary>
        private static OmniGridDepthAvailability ResolveDepthAvailability(
            bool requestDepthOcclusion,
            Camera camera,
            bool resourcesAvailable)
        {
            return ResolveDepthAvailabilityForTesting(
                requestDepthOcclusion,
                camera != null,
                camera != null && camera.enabled,
                camera != null ? camera.pixelWidth : 0,
                camera != null ? camera.pixelHeight : 0,
                resourcesAvailable);
        }

        /// <summary>
        /// Scene View render targetのdepth readinessを純粋値から判定します。
        /// </summary>
        internal static OmniGridDepthAvailability ResolveDepthAvailabilityForTesting(
            bool requestDepthOcclusion,
            bool hasCamera,
            bool cameraEnabled,
            int pixelWidth,
            int pixelHeight,
            bool resourcesAvailable)
        {
            // 引数は「enabledへ依存しない」契約をテストから明示するために保持します。
            _ = cameraEnabled;
            if (!requestDepthOcclusion)
            {
                return OmniGridDepthAvailability.NotRequested;
            }

            if (!resourcesAvailable)
            {
                return OmniGridDepthAvailability.Unavailable;
            }

            if (!hasCamera || pixelWidth <= 0 || pixelHeight <= 0)
            {
                return OmniGridDepthAvailability.Deferred;
            }

            return OmniGridDepthAvailability.Ready;
        }

        /// <summary>
        /// depth readinessを既存の描画結果へ変換し、真のUnavailableだけを警告します。
        /// </summary>
        private static OmniGridDepthSubmissionResult ResolveSubmission(
            PerSceneViewState state,
            OmniGridDepthAvailability availability)
        {
            state.UseDepthOcclusion = availability == OmniGridDepthAvailability.Ready;
            if (state.UseDepthOcclusion)
            {
                return new OmniGridDepthSubmissionResult(
                    OmniGridDepthRenderStatus.Ready, string.Empty);
            }

            if (availability == OmniGridDepthAvailability.Unavailable &&
                !state.DepthUnavailableLogged)
            {
                state.DepthUnavailableLogged = true;
                QueueDepthUnavailableWarning();
            }

            string diagnostic = availability switch
            {
                OmniGridDepthAvailability.NotRequested =>
                    "Depth occlusion was not requested; drawing the grid unoccluded.",
                OmniGridDepthAvailability.Deferred =>
                    "Scene View render target is not ready; drawing the grid unoccluded until the next repaint.",
                _ => "Scene View depth is unavailable; drawing the grid unoccluded.",
            };
            return new OmniGridDepthSubmissionResult(
                OmniGridDepthRenderStatus.FallbackUnoccluded,
                diagnostic);
        }

        private static void BuildMesh(
            Mesh mesh,
            Camera camera,
            IReadOnlyList<OmniGridDepthLine> lines,
            IReadOnlyList<OmniGridDepthQuad> quads)
        {
            Vertices.Clear();
            Colors.Clear();
            Uvs.Clear();
            Indices.Clear();

            if (lines != null)
            {
                for (int i = 0; i < lines.Count; i++)
                {
                    AppendLine(lines[i], camera.pixelWidth, camera.pixelHeight);
                }
            }

            if (quads != null)
            {
                for (int i = 0; i < quads.Count; i++)
                {
                    AppendQuad(quads[i]);
                }
            }

            mesh.Clear(false);
            if (Vertices.Count == 0)
            {
                return;
            }

            mesh.SetVertices(Vertices);
            mesh.SetColors(Colors);
            mesh.SetUVs(0, Uvs);
            mesh.SetTriangles(Indices, 0, true);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
        }

        private static void AppendLine(OmniGridDepthLine line, int pixelWidth, int pixelHeight)
        {
            Vector3 a = line.Start.ClipPosition;
            Vector3 b = line.End.ClipPosition;
            if (!IsFinite(a) || !IsFinite(b) || pixelWidth <= 0 || pixelHeight <= 0)
            {
                return;
            }

            Vector2 pixelDelta = new(
                (b.x - a.x) * pixelWidth * 0.5f,
                (b.y - a.y) * pixelHeight * 0.5f);
            float length = pixelDelta.magnitude;
            if (!float.IsFinite(length) || length < MinimumLineLengthPixels)
            {
                return;
            }

            float width = float.IsFinite(line.WidthPixels) && line.WidthPixels > 0f
                ? line.WidthPixels
                : DefaultLineWidthPixels;
            Vector2 normalDirection = new Vector2(-pixelDelta.y / length, pixelDelta.x / length);
            Vector2 normalPixels = normalDirection * (width * 0.5f);
            Vector3 offset = new(
                normalPixels.x * 2f / pixelWidth,
                normalPixels.y * 2f / pixelHeight,
                0f);

            AppendQuad(
                new OmniGridDepthQuad(
                    new OmniGridClipVertex(a - offset, line.Start.Color),
                    new OmniGridClipVertex(a + offset, line.Start.Color),
                    new OmniGridClipVertex(b + offset, line.End.Color),
                    new OmniGridClipVertex(b - offset, line.End.Color)));
        }

        private static void AppendQuad(OmniGridDepthQuad quad)
        {
            if (!IsFinite(quad.BottomLeft.ClipPosition) || !IsFinite(quad.TopLeft.ClipPosition) ||
                !IsFinite(quad.TopRight.ClipPosition) || !IsFinite(quad.BottomRight.ClipPosition))
            {
                return;
            }

            int first = Vertices.Count;
            AppendVertex(quad.BottomLeft, quad.BottomLeftUv);
            AppendVertex(quad.TopLeft, quad.TopLeftUv);
            AppendVertex(quad.TopRight, quad.TopRightUv);
            AppendVertex(quad.BottomRight, quad.BottomRightUv);
            Indices.Add(first);
            Indices.Add(first + 1);
            Indices.Add(first + 2);
            Indices.Add(first);
            Indices.Add(first + 2);
            Indices.Add(first + 3);
        }

        private static void AppendVertex(OmniGridClipVertex vertex, Vector2 uv)
        {
            Vertices.Add(vertex.ClipPosition);
            Colors.Add(vertex.Color);
            Uvs.Add(uv);
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        }

        private static void OnSceneOpened(Scene _, OpenSceneMode __)
        {
            // Scene切替時に古いScene ViewのMesh/Materialを残さず、次のSubmitで新しい状態を作り直します。
            DisposeAll();
        }

        private static void OnSceneClosed(Scene _)
        {
            DisposeAll();
        }

        private static void PruneDestroyedStates()
        {
            DeadStateIds.Clear();
            foreach (KeyValuePair<EntityId, PerSceneViewState> pair in States)
            {
                PerSceneViewState state = pair.Value;
                if (state.SceneView == null || state.SceneView.camera == null)
                {
                    state.Dispose();
                    DeadStateIds.Add(pair.Key);
                }
            }

            for (int i = 0; i < DeadStateIds.Count; i++)
            {
                States.Remove(DeadStateIds[i]);
            }
        }

        private static void DisposeAll()
        {
            CancelDeferredDepthUnavailableWarningForTesting();
            foreach (KeyValuePair<EntityId, PerSceneViewState> pair in States)
            {
                pair.Value.Dispose();
            }

            States.Clear();
            DeadStateIds.Clear();
        }

        /// <summary>個々のScene Viewに紐付くGPU資源です。複数Camera間でMaterial/CommandBufferを共有しません。</summary>
        private sealed class PerSceneViewState : IDisposable
        {
            internal readonly SceneView SceneView;
            internal Mesh Mesh;
            internal Mesh GlyphMesh;
            internal Material Material;
            internal Material GlyphMaterial;
            internal Texture GlyphTexture;
            internal CommandBuffer CommandBuffer;
            internal bool HasPendingFrame;
            internal bool UseDepthOcclusion;
            internal bool ShaderMissingLogged;
            internal bool DepthUnavailableLogged;
            internal bool LastVisibleDrawn;
            internal bool LastOccludedDrawn;
            internal bool LastAnyPassDrawn;
            internal bool LastImmediateResult;

            internal PerSceneViewState(SceneView sceneView)
            {
                SceneView = sceneView;
            }

            internal bool TryEnsureResources(out string diagnostic)
            {
                if (Mesh == null)
                {
                    Mesh = new Mesh { name = "Omni Grid Depth Mesh", hideFlags = HideFlags.HideAndDontSave };
                    Mesh.MarkDynamic();
                }

                if (GlyphMesh == null)
                {
                    GlyphMesh = new Mesh { name = "Omni Grid Glyph Mesh", hideFlags = HideFlags.HideAndDontSave };
                    GlyphMesh.MarkDynamic();
                }

                Shader shader = Material != null ? Material.shader : Shader.Find(ShaderName);
                if (shader == null || !shader.isSupported)
                {
                    if (!ShaderMissingLogged)
                    {
                        ShaderMissingLogged = true;
                        // 資源障害もRepaint中にConsoleを再入させないよう遅延通知します。
                        EditorApplication.delayCall += () =>
                            Debug.LogWarning("[Omni] EditorGridDepth shader is unavailable; GPU grid is faulted.");
                    }

                    diagnostic = "Hidden/Omni/EditorGridDepth shader is unavailable.";
                    return false;
                }

                if (Material == null)
                {
                    Material = new Material(shader)
                    {
                        name = "Omni Grid Depth Material",
                        hideFlags = HideFlags.HideAndDontSave,
                    };
                }

                if (GlyphMaterial == null)
                {
                    GlyphMaterial = new Material(shader)
                    {
                        name = "Omni Grid Glyph Depth Material",
                        hideFlags = HideFlags.HideAndDontSave,
                    };
                    GlyphMaterial.SetFloat(UseTextureId, 1.0f);
                }

                CommandBuffer ??= new CommandBuffer { name = "Omni Grid Depth" };
                diagnostic = string.Empty;
                return true;
            }

            internal void SetGlyphTexture(Texture texture)
            {
                GlyphTexture = texture;
                if (GlyphMaterial != null)
                {
                    GlyphMaterial.mainTexture = texture;
                    GlyphMaterial.SetFloat(UseTextureId, texture != null ? 1.0f : 0.0f);
                }
            }

            public void Dispose()
            {
                HasPendingFrame = false;
                if (CommandBuffer != null)
                {
                    CommandBuffer.Release();
                    CommandBuffer = null;
                }

                DestroyOwnedObject(Mesh);
                DestroyOwnedObject(GlyphMesh);
                DestroyOwnedObject(Material);
                DestroyOwnedObject(GlyphMaterial);
                Mesh = null;
                GlyphMesh = null;
                Material = null;
                GlyphMaterial = null;
                GlyphTexture = null;
            }

            private static void DestroyOwnedObject(UnityEngine.Object value)
            {
                if (value != null)
                {
                    UnityEngine.Object.DestroyImmediate(value);
                }
            }
        }
    }
}
