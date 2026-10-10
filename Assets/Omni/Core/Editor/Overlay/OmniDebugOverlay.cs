using System;
using Omni.Editor.Diagnostics;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using Omni;
using Omni.Core;
using Omni.Localization;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// 有限描画プロキシの状態をScene View単位で確認・上書きする、セッション限定の診断パネルです。
    /// </summary>
    [InitializeOnLoad]
    public sealed class OmniDebugOverlay : UnityEditor.Overlays.Overlay
    {
        private const string UseCullingKey="Omni.Debug.UseCulling";
        private const string LegacyDisableCullingKey="Omni.Debug.DisableCulling";

        /// <summary>カリング使用トグルのUI要素名です。テストとOmni Navigatorから引くために公開しています。</summary>
        internal const string UseCullingToggleName="omni-debug-use-culling";

        /// <summary>カリングを無効化した診断状態の警告要素名です。</summary>
        internal const string CullingDisabledWarningName="omni-debug-culling-disabled-warning";

        /// <summary>不変条件クリアボタンのUI要素名です。テストから引くために公開しています。</summary>
        internal const string InvariantClearButtonName="omni-debug-invariant-clear";

        /// <summary>テスト用の選択Renderer子孫走査回数です。通常機能の判定には使いません。</summary>
        internal static int SelectedRendererEnumerationCountForTests { get; private set; }

        internal static void ResetSelectedRendererEnumerationCountForTests()
        {
            SelectedRendererEnumerationCountForTests=0;
        }

        static OmniDebugOverlay()
        {
            RestoreUseCullingFromSession();
        }

        /// <summary>
        /// セッションに保存した肯定形のカリング設定を復元します。
        /// <para>新キーが未保存の場合だけ、旧否定形キーを読み取って移行します。</para>
        /// </summary>
        internal static void RestoreUseCullingFromSession()
        {
            bool legacyDefault=!SessionState.GetBool(LegacyDisableCullingKey,false);
            bool useCulling=SessionState.GetBool(UseCullingKey,legacyDefault);
            SessionState.SetBool(UseCullingKey,useCulling);
            Omni.Logical.OmniCullingDebug.UseCulling=useCulling;
        }

        /// <summary>
        /// Omni Debugからカリング診断状態を切り替え、描画側へ再評価を要求します。
        /// </summary>
        internal static void ApplyUseCulling(bool useCulling)
        {
            Omni.Logical.OmniCullingDebug.UseCulling=useCulling;
            SessionState.SetBool(UseCullingKey,useCulling);
            RadialGlobalRenderSystem.MarkDirty();
            SceneView.RepaintAll();
        }

        private static readonly Plane[] s_FrustumPlanes=new Plane[6];

        public override VisualElement CreatePanelContent()
        {
            SceneView sceneView=containerWindow as SceneView;
            return CreateContent(sceneView,sceneView!=null ? sceneView.Repaint : null,null);
        }

        /// <summary>
        /// 既存の呼び出し元を壊さない互換オーバーロードです。
        /// </summary>
        internal static VisualElement CreateContent()
        {
            return CreateContent(null,null,null);
        }

        /// <summary>
        /// 指定Scene Viewにだけ結び付けた診断コンテンツを生成します。
        /// <para>親Foldoutは<paramref name="isContentVisible"/>へ実表示状態を渡し、閉じた間の
        /// 選択Renderer走査を確実に抑止します。</para>
        /// </summary>
        internal static VisualElement CreateContent(
            UnityEngine.Object owner,Action repaint,Func<bool> isContentVisible)
        {
            _=repaint;
            SceneView targetSceneView=owner as SceneView;
            var root=new VisualElement();
            root.style.minWidth=260.0f;
            root.style.maxWidth=340.0f;
            root.style.paddingTop=4.0f;
            root.style.paddingRight=4.0f;
            root.style.paddingBottom=4.0f;
            root.style.paddingLeft=4.0f;

            // 以前はここに専用のScrollView(maxHeight=420)を持っていたが、Settings側には
            // 高さ制限が無く非対称だったため、OmniSceneOverlay.CreateContentが追加した
            // Overlay全体の共通ScrollViewへ一本化した。ここではその共通スクロール領域の中に
            // 直接子要素を積む（選択対象の詳細=BuildSelectedReasonが最大7行まで伸びても、
            // 高さは共通ScrollView側で頭打ちになる）。
            var useCullingToggle=new Toggle(OmniL10n.Tr("Use Culling"))
            {
                name=UseCullingToggleName,
                value=Omni.Logical.OmniCullingDebug.UseCulling,
                tooltip=OmniL10n.Tr(
                    "When OFF, all Omni-originated culling and hiding fail open so missing objects can be diagnosed. " +
                    "The bounded-render proxy stays active because it is a drawing safety mechanism. " +
                    "This is a session-only diagnostic state, not the normal appearance."),
            };
            var cullingDisabledWarning=new SelectableLabel(
                OmniL10n.Tr(
                    "Culling is disabled — Omni-originated culling and hiding are fail-open. " +
                    "Use this only to diagnose missing objects; it is not the normal appearance."))
            {
                name=CullingDisabledWarningName,
            };
            cullingDisabledWarning.style.color=new Color(1.0f,0.55f,0.2f);
            cullingDisabledWarning.style.whiteSpace=WhiteSpace.Normal;

            var selectedLabel=new SelectableLabel();
            var countLabel=new SelectableLabel();
            var rangeLabel=new SelectableLabel();
            var nearClipLabel=new SelectableLabel();
            var warpModeLabel=new SelectableLabel();
            var eyeOverrideLabel=new SelectableLabel();
            var trackballLabel=new SelectableLabel();
            var invariantLabel=new SelectableLabel();
            var invariantClearButton=new Button
            {
                name=InvariantClearButtonName,
                text=OmniL10n.Tr("Clear Invariant Records"),
                tooltip=OmniL10n.Tr(
                    "Clears the latched violation records and the first-log suppression state."),
            };
            var breakdownLabel=new SelectableLabel();
            var unsupportedLabel=new SelectableLabel();
            var materialLabel=new SelectableLabel(
                OmniL10n.Tr(
                    "Materials are not auto-generated. Use Omni Manager's Materials/Shaders tabs."));
            materialLabel.tooltip=OmniL10n.Tr(
                "Materials are not generated automatically. Generate and apply them explicitly in " +
                "Omni Manager's \"Materials\"/\"Shaders\" tabs.\n\"Bake\" is the existing Near/Mid/Far " +
                "optimization.");
            materialLabel.style.whiteSpace=WhiteSpace.Normal;
            breakdownLabel.style.whiteSpace=WhiteSpace.Normal;
            warpModeLabel.style.whiteSpace=WhiteSpace.Normal;
            eyeOverrideLabel.style.whiteSpace=WhiteSpace.Normal;
            trackballLabel.style.whiteSpace=WhiteSpace.Normal;
            selectedLabel.style.whiteSpace=WhiteSpace.Normal;
            rangeLabel.style.whiteSpace=WhiteSpace.Normal;
            nearClipLabel.style.whiteSpace=WhiteSpace.Normal;
            unsupportedLabel.style.whiteSpace=WhiteSpace.Normal;
            invariantLabel.style.whiteSpace=WhiteSpace.Normal;

            root.Add(useCullingToggle);
            root.Add(cullingDisabledWarning);
            root.Add(selectedLabel);
            root.Add(countLabel);
            root.Add(rangeLabel);
            root.Add(nearClipLabel);
            root.Add(warpModeLabel);
            root.Add(eyeOverrideLabel);
            root.Add(trackballLabel);
            root.Add(invariantLabel);
            root.Add(invariantClearButton);
            root.Add(breakdownLabel);
            root.Add(unsupportedLabel);
            root.Add(materialLabel);

            string selectedReason=Selection.activeGameObject==null
                ?OmniL10n.Tr("Selected: none")
                :OmniL10n.Tr("Selected: waiting for selection update");

            // 選択Rendererの子孫走査は大規模Sceneで最も高価な表示処理の一つです。
            // Selection/Undo/展開直後だけに限定し、通常のScene GUI Repaintでは前回値を再利用します。
            void Refresh(bool includeSelectedReason)
            {
                useCullingToggle.SetValueWithoutNotify(Omni.Logical.OmniCullingDebug.UseCulling);
                cullingDisabledWarning.style.display=Omni.Logical.OmniCullingDebug.UseCulling
                    ?DisplayStyle.None
                    :DisplayStyle.Flex;
                countLabel.text=OmniL10n.Tr(
                    "Bounds overrides: {0}  Unsupported: {1}",
                    Omni.Logical.RenderProxyRegistry.ProxyCount,Omni.Logical.RenderProxyRegistry.UnsupportedCount);
                rangeLabel.text=BuildCullingRange(targetSceneView);
                nearClipLabel.text=BuildNearClip(targetSceneView);
                warpModeLabel.text=BuildWarpMode(targetSceneView);
                eyeOverrideLabel.text=BuildEyeOverride(targetSceneView);
                trackballLabel.text=BuildTrackballOrbit(targetSceneView);
                invariantLabel.text=BuildInvariants();
                breakdownLabel.text=BuildHiddenBreakdown();
                if(includeSelectedReason)
                {
                    selectedReason=BuildSelectedReason(targetSceneView);
                }

                selectedLabel.text=selectedReason;
                unsupportedLabel.text=BuildUnsupportedDescription();
            }

            var refreshGate=new OmniOverlayRefreshGate(isContentVisible);
            var refreshBinding=new OmniOverlayRefreshBinding(refreshGate,()=>Refresh(true));
            root.userData=refreshBinding;
            bool eventsSubscribed=false;

            void RefreshWhenVisible(bool includeSelectedReason)
            {
                refreshGate.TryRefresh(()=>Refresh(includeSelectedReason));
            }

            void OnSelectionChanged()
            {
                RefreshWhenVisible(true);
            }

            void OnUndoRedoPerformed()
            {
                RefreshWhenVisible(true);
            }

            void OnSceneGui(SceneView sceneView)
            {
                if(sceneView!=targetSceneView||Event.current==null||Event.current.type!=EventType.Repaint)
                {
                    return;
                }

                RefreshWhenVisible(false);
            }

            void SubscribeEvents()
            {
                if(eventsSubscribed)
                {
                    return;
                }

                Selection.selectionChanged+=OnSelectionChanged;
                Undo.undoRedoPerformed+=OnUndoRedoPerformed;
                if(targetSceneView!=null)
                {
                    SceneView.duringSceneGui+=OnSceneGui;
                }

                eventsSubscribed=true;
            }

            void UnsubscribeEvents()
            {
                if(!eventsSubscribed)
                {
                    return;
                }

                Selection.selectionChanged-=OnSelectionChanged;
                Undo.undoRedoPerformed-=OnUndoRedoPerformed;
                if(targetSceneView!=null)
                {
                    SceneView.duringSceneGui-=OnSceneGui;
                }

                eventsSubscribed=false;
            }

            useCullingToggle.RegisterValueChangedCallback(change =>
            {
                ApplyUseCulling(change.newValue);
                Refresh(true);
            });

            invariantClearButton.clicked += () =>
            {
                OmniInvariantMonitor.Clear();
                Refresh(true);
            };

            // 未attach時の初期化は軽量なラベル同期だけに留めます。
            // 親Foldoutが閉じている間は、ここから重い選択Renderer走査へ入ることはありません。
            Refresh(false);
            root.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                refreshGate.Attach();
                SubscribeEvents();
                RefreshWhenVisible(true);
            });
            root.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                refreshGate.Detach();
                UnsubscribeEvents();
            });
            return root;
        }

        /// <summary>
        /// 親Foldoutの開閉通知を受け、閉状態から開状態になった時だけ内容を同期します。
        /// </summary>
        internal static void NotifyContentVisibilityChanged(VisualElement content)
        {
            if(content?.userData is OmniOverlayRefreshBinding binding)
            {
                binding.NotifyVisibilityChanged();
            }
        }

        /// <summary>
        /// 直近フレームに実際へ適用されたワープ経路と、恒等（ワープなし）を選んだ理由です。
        /// <para>
        /// 「互換性非表示」が跳ね上がる原因はほぼ恒等分岐なので、非表示内訳のすぐ上に置き、
        /// 原因と結果を並べて読めるようにしています。恒等分岐は
        /// <c>RadialGlobalRenderSystem.ApplyLogicalMaterialCompatibility</c> が
        /// LogicalTransform配下のRadial対応マテリアルを丸ごと隠すため、
        /// 「大小を問わず全部消えた」という見え方になります。
        /// </para>
        /// </summary>
        private static string BuildWarpMode(SceneView sceneView)
        {
            if(sceneView==null||sceneView.camera==null)
            {
                return OmniL10n.Tr("Warp path: no Scene View");
            }

            if(!Omni.Logical.OmniCullingDebug.TryGetLastFrameWarpMode(
                sceneView.camera,out Omni.Logical.OmniWarpMode mode))
            {
                return OmniL10n.Tr("Warp path: no record (this camera has not rendered yet)");
            }

            if(!mode.Identity)
            {
                return OmniL10n.Tr("Warp path: logarithmic (Radial)");
            }

            string reason;
            if(!mode.WarpEnabled)
            {
                reason=OmniL10n.Tr("Warp temporarily paused (WarpEnabled=false, restored on domain reload)");
            }
            else if(!mode.HasDriver)
            {
                reason=OmniL10n.Tr(
                    "Warp source driver unresolved (no reference camera set, or no RadialCamera)");
            }
            else if(mode.Orthographic)
            {
                reason=OmniL10n.Tr("Orthographic projection");
            }
            else
            {
                reason=OmniL10n.Tr("Unknown (none of the 3 conditions hold)");
            }

            return OmniL10n.Tr("Warp path: identity (no warp)\n  Cause: {0}", reason);
        }

        /// <summary>
        /// 直近フレームに目（<c>camera.worldToCameraMatrix</c>）をワープ中心基準へ上書きしたかどうかと、
        /// 上書き後の目とワープ中心の距離です。
        /// <para>
        /// 自己中心（シーンビュー(対数)）・自身がドライバのときは常に「なし」になるはずです。
        /// もし変形が残っているのにこの行が0mを示していれば、原因は目の上書きではなく
        /// 別の既知問題（per-vertexワープの異方性によるfolding）です。
        /// </para>
        /// </summary>
        private static string BuildEyeOverride(SceneView sceneView)
        {
            if(sceneView==null||sceneView.camera==null)
            {
                return OmniL10n.Tr("Eye override: no Scene View");
            }

            if(!Omni.Logical.OmniCullingDebug.TryGetLastFrameEyeOverride(
                sceneView.camera,out Omni.Logical.OmniEyeOverride eyeOverride))
            {
                return OmniL10n.Tr("Eye override: no record (this camera has not rendered yet)");
            }

            if(!eyeOverride.Applied)
            {
                return OmniL10n.Tr("Eye override: none (eye = warp center)");
            }

            float distance=eyeOverride.Distance;
            string warning=distance>0.001f
                ?OmniL10n.Tr("  ⚠ The silhouette is deformed by this distance")
                :string.Empty;
            return OmniL10n.Tr("Eye override: active / eye-center = {0}", OmniLengthFormat.FormatOverlay(distance))+warning;
        }

        /// <summary>直近のTrackball Orbit入力と、Orbit中に固定した論理ピボットを返します。</summary>
        private static string BuildTrackballOrbit(SceneView sceneView)
        {
            if (!OmniTrackballOrbitDriver.TryGetDiagnostics(
                    sceneView, out TrackballOrbitDiagnostics diagnostics))
            {
                return OmniL10n.Tr("Trackball Orbit: not observed");
            }

            Vector3 start = diagnostics.StartVector;
            Vector3 current = diagnostics.CurrentVector;
            Vector3 axis = diagnostics.Axis;
            Omni.Logical.Position3 pivot = diagnostics.Pivot;
            Omni.Logical.Position3 target = diagnostics.TargetPosition;
            Vector2 center = diagnostics.ScreenCenter;
            Vector2 targetGui = diagnostics.TargetGuiPosition;
            Vector2 currentGui = diagnostics.CurrentTargetGuiPosition;
            string pivotDisplay = $"({OmniLengthFormat.FormatOverlay(pivot.Value.X)}, {OmniLengthFormat.FormatOverlay(pivot.Value.Y)}, {OmniLengthFormat.FormatOverlay(pivot.Value.Z)})";
            string targetDisplay = $"({OmniLengthFormat.FormatOverlay(target.Value.X)}, {OmniLengthFormat.FormatOverlay(target.Value.Y)}, {OmniLengthFormat.FormatOverlay(target.Value.Z)})";
            return OmniL10n.Tr(
                "Trackball Orbit: {0} / target={1}" +
                "\n  start ({2:G4}, {3:G4}, {4:G4})" +
                "\n  current ({5:G4}, {6:G4}, {7:G4})" +
                "\n  axis ({8:G4}, {9:G4}, {10:G4}) / angle {11:G4}°" +
                "\n  Logical Pivot {12}" +
                "\n  Target {13}" +
                "\n  GUI center ({14:G4}, {15:G4}) target ({16:G4}, {17:G4}) current ({18:G4}, {19:G4}) error {20:G4}px" +
                "\n  Pivot Distance {21}",
                diagnostics.Phase, diagnostics.TargetMode,
                start.x, start.y, start.z,
                current.x, current.y, current.z,
                axis.x, axis.y, axis.z, diagnostics.AngleDegrees,
                pivotDisplay, targetDisplay,
                center.x, center.y, targetGui.x, targetGui.y, currentGui.x, currentGui.y,
                diagnostics.TargetScreenErrorPixels,
                OmniLengthFormat.FormatOverlay(diagnostics.PivotDistance));
        }
        /// <summary>
        /// <see cref="OmniInvariantMonitor"/>が検出した不変条件の破れです。
        /// </summary>
        /// <remarks>
        /// <b>破れは初回のスナップショットごとラッチされるため、ここは「今このフレームの値」
        /// ではありません。</b>「RMBドラッグ中だけ症状が出て、離すと消えて二度と再現しない」
        /// 種類の不具合を捕まえるのがこの欄の存在理由です（実機で確認済み）。
        /// </remarks>
        private static string BuildInvariants()
        {
            var builder=new System.Text.StringBuilder();
            int kinds=OmniInvariantMonitor.ViolationKindCount;
            if(kinds<=0)
            {
                builder.Append(OmniL10n.Tr("Invariants: no violations"));
            }
            else
            {
                builder.Append(OmniL10n.Tr("Invariants: ⚠ {0} kind(s) violated", kinds));
            }

            foreach(OmniInvariantId id in Enum.GetValues(typeof(OmniInvariantId)))
            {
                string name=OmniInvariantMonitor.GetDisplayName(id);
                if(OmniInvariantMonitor.TryGetViolation(id,out OmniInvariantViolation violation))
                {
                    builder.Append(OmniL10n.Tr("\n  ⚠ {0}: {1}x", name, violation.Count));
                    builder.Append(OmniL10n.Tr(
                        "\n     first frame={0} / {1}", violation.FirstFrame, violation.FirstDetail));
                    builder.Append($"\n     {violation.FirstContext}");
                    continue;
                }

                if(!OmniInvariantMonitor.TryGetLastResult(id,out OmniInvariantResult result))
                {
                    builder.Append(OmniL10n.Tr("\n  ・{0}: not evaluated", name));
                    continue;
                }

                if(result.Skipped)
                {
                    builder.Append(OmniL10n.Tr("\n  ・{0}: OK ({1})", name, result.Detail));
                }
                else
                {
                    builder.Append(OmniL10n.Tr("\n  ・{0}: OK", name));
                }
            }

            return builder.ToString();
        }

        /// <summary>直近フレームに各層が非表示にした件数です。</summary>
        private static string BuildHiddenBreakdown()
        {
            var builder=new System.Text.StringBuilder(OmniL10n.Tr("Hidden this frame:"));
            int total=0;
            for(int i=0;i<Omni.Logical.OmniCullingDebug.LayerCount;i++)
            {
                var layer=(Omni.Logical.OmniHideLayer)i;
                int count=Omni.Logical.OmniCullingDebug.GetLastFrameCount(layer);
                total+=count;
                builder.Append($"\n  {(Omni.Logical.OmniCullingDebug.GetLayerDisplayName(layer))}: {count}");
            }

            if(total==0)
            {
                return OmniL10n.Tr("Hidden this frame: none");
            }

            return builder.ToString();
        }

        private static string BuildSelectedReason(SceneView sceneView)
        {
            GameObject selected=Selection.activeGameObject;
            if(selected==null)
            {
                return OmniL10n.Tr("Selected: none");
            }

            SelectedRendererEnumerationCountForTests++;
            Renderer[] renderers=selected.GetComponentsInChildren<Renderer>(true);
            Renderer target=null;
            string route=OmniL10n.Tr("pending");
            string reason=string.Empty;
            for(int i=0;i<renderers.Length;i++)
            {
                if(renderers[i]==null)
                {
                    continue;
                }

                target??=renderers[i];
                if(Omni.Logical.RenderProxyRegistry.TryGetLastResult(
                    renderers[i],out Omni.Logical.PhysicalSafetyResult result))
                {
                    target=renderers[i];
                    if(result.IsSafe)
                    {
                        route=OmniL10n.Tr("Original Renderer");
                    }
                    else
                    {
                        route=OmniL10n.Tr("Original Renderer (culling bounds overridden)");
                    }

                    reason=result.Reason;
                    break;
                }
            }

            if(target==null)
            {
                return OmniL10n.Tr("Selected: {0}\nNo Renderer", selected.name);
            }

            var builder=new System.Text.StringBuilder(
                OmniL10n.Tr("Selected: {0}\nPath: {1}", target.name, route));
            if(!string.IsNullOrEmpty(reason))
            {
                builder.Append(OmniL10n.Tr("\nReason: {0}", reason));
            }

            if(Omni.Logical.OmniCullingDebug.TryGetLastFrameLayer(target,out Omni.Logical.OmniHideLayer layer))
            {
                builder.Append(OmniL10n.Tr("\nHidden layer: {0}", Omni.Logical.OmniCullingDebug.GetLayerDisplayName(layer)));
            }
            else
            {
                builder.Append(OmniL10n.Tr("\nHidden layer: none"));
            }

            builder.Append(OmniL10n.Tr("\nFrustum test: {0}", DescribeCullingVolumeTest(target,sceneView)));
            builder.Append($"\n{DescribeSelectedDistance(target,sceneView)}");
            if(Omni.Logical.RenderProxyRegistry.TryGetProxyDiagnostics(
                target,out Omni.Logical.RenderProxyDiagnostics proxy))
            {
                builder.Append($"\n{DescribeProxy(in proxy,sceneView)}");
            }

            return builder.ToString();
        }

        /// <summary>
        /// プロキシ経路の対象について、プロキシが実際に描かれ得る状態かを返します。
        /// プロキシは常に描画カメラの至近にいることだけが存在意義なので、位置と同期フレームが要点です。
        /// </summary>
        private static string DescribeProxy(in Omni.Logical.RenderProxyDiagnostics proxy,SceneView sceneView)
        {
            if(proxy.Unsupported)
            {
                return OmniL10n.Tr("Culling Bounds: quarantined as unsupported (not rendered)");
            }

            if(!proxy.BoundsOverridden)
            {
                return OmniL10n.Tr(
                    "Culling Bounds: not overridden (within real-space extent (object), so left as " +
                    "Unity standard)");
            }

            int currentFrame=Time.renderedFrameCount;
            string sync;
            if(proxy.LastSynchronizedFrame>=currentFrame-1)
            {
                sync=OmniL10n.Tr("Sync: this frame");
            }
            else
            {
                sync=OmniL10n.Tr(
                    "Sync: {0} frame(s) ago (stalled)", currentFrame-proxy.LastSynchronizedFrame);
            }

            string position=OmniL10n.Tr("position unknown");
            if(sceneView!=null&&sceneView.camera!=null)
            {
                float distance=Vector3.Distance(
                    proxy.CullingBoundsCenter,sceneView.camera.transform.position);
                position=OmniL10n.Tr("{0} from the camera", OmniLengthFormat.FormatOverlay(distance));
            }

            return OmniL10n.Tr("Culling Bounds: overridden\n  {0} / center is {1}", sync, position);
        }

        /// <summary>
        /// 選択対象のScene Viewカメラからの実距離と、対数カーブで写した描画深度を返します。
        /// カリング範囲（実距離）と並べて読むことで、「実距離がカリング範囲の外」なのか
        /// 「描画深度がnear/farの外」なのかが一目で決まります。
        /// </summary>
        private static string DescribeSelectedDistance(Renderer renderer,SceneView sceneView)
        {
            if(sceneView==null||sceneView.camera==null)
            {
                return OmniL10n.Tr("Real distance: no Scene View");
            }

            // 有限プロキシ判定で既に計算済みのLogical AABBを再利用します。
            // Renderer.boundsは安全域外のLogicalTransformでは意味を持たないため使えません。
            if(!Omni.Logical.RenderProxyRegistry.TryGetLastResult(
                renderer,out Omni.Logical.PhysicalSafetyResult result))
            {
                return OmniL10n.Tr("Real distance: pending");
            }

            if(!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                   sceneView,out Omni.Logical.Position3 cameraPosition)||
               !Omni.Logical.Position3.TryDifference(
                   result.Bounds.Center,cameraPosition,out Omni.Logical.Vector3 relative)||
               !Omni.Logical.Vector3.TryLength(relative,out Omni.Logical.Scalar distance))
            {
                return OmniL10n.Tr("Real distance: cannot determine (non-finite)");
            }

            string distanceText=OmniLengthFormat.FormatOverlay(distance);

            OmniViewState state=OmniViewStateRegistry.GetOrCreate(sceneView);
            if(state==null)
            {
                return OmniL10n.Tr("Real distance: {0} (render depth unknown)",distanceText);
            }

            RadialSettings settings=Omni.Logical.WarpCameraSelection.ResolveSceneViewCurve(state);
            if(!settings.TryMapDistance(distance,out float depth))
            {
                return OmniL10n.Tr(
                    "Real distance: {0} (cannot map to render depth)",distanceText);
            }

            return OmniL10n.Tr(
                "Real distance: {0} (render depth {1:G6})",distanceText,depth);
        }

        /// <summary>
        /// 直近フレームに実際へ適用された論理 Near Clip を数値で返します。
        /// <para>
        /// 論理 Near（設定値）と、実際に投影行列へ入った描画空間 near は<b>別次元の値</b>です。
        /// 片方をもう片方だと思い込むと「設定した距離で切れない」という原因不明の症状になります。
            /// ここでは両方に加えて「ハードウェア平面がLogical境界と一致するか」、
            /// 「除外がカリング由来かクリップ由来か」を並べ、
        /// 推測ではなく実値で切り分けられるようにします。
        /// </para>
        /// </summary>
        private static string BuildNearClip(SceneView sceneView)
        {
            if(sceneView==null||sceneView.camera==null)
            {
                return OmniL10n.Tr("Logical Near Clip: no Scene View");
            }

            Camera camera=sceneView.camera;
            if(!Omni.Logical.OmniCullingDebug.TryGetLastFrameNearClip(
                camera,out Omni.Logical.OmniNearClip nearClip)||!nearClip.Resolved)
            {
                return OmniL10n.Tr(
                    "Logical Near Clip: not applied (camera id {0})",camera.GetEntityId());
            }

            string projection=nearClip.Orthographic
                ? OmniL10n.Tr("orthographic")
                : OmniL10n.Tr("perspective");
            string regime=nearClip.HardwarePlaneMatches
                ? OmniL10n.Tr("hardware plane matches Logical")
                : OmniL10n.Tr("conservative (never over-clips)");

            string logicalNearText=OmniLengthFormat.FormatOverlay(nearClip.Near);
            string text=OmniL10n.Tr(
                "Logical Near Clip: {0} ({1}, {2})\n"+
                "  camera id {3}  render near {4} (Camera Near {5})  corner cos {6:G4}",
                logicalNearText,projection,regime,camera.GetEntityId(),
                OmniLengthFormat.FormatOverlay(nearClip.RenderNear),
                OmniLengthFormat.FormatOverlay(nearClip.CameraNear),nearClip.CosMinAngle);

            if(!nearClip.HardwarePlaneMatches&&nearClip.CenterUnderClipRatio>0.0f)
            {
                text+=OmniL10n.Tr(
                    "\n  center under-clip {0:G4}% (geometry slightly nearer than Near stays " +
                    "visible at the screen center)",
                    nearClip.CenterUnderClipRatio*100.0f);
            }

            // 「消えた原因」の切り分け用。Near 手前は CPU カリング（Renderer 単位）と
            // ハードウェア Near 平面（ピクセル単位の部分クリップ）の 2 経路で落ちます。
            text+=OmniL10n.Tr(
                "\n  removal path: fully-in-front Renderers -> CPU culling / crossing meshes -> " +
                "hardware near plane (partial)");
            return text;
        }

        /// <summary>
        /// 直近フレームに実際へ適用されたカリング範囲を数値で返します。
        /// <para>
        /// Scene Viewは<c>cameraDistance</c>に応じて描画near/farを自動で変えます。
        /// 第1層はそのnear/farを実距離へ逆写像するため、カメラを遠ざけただけで実距離側の
        /// 下限が跳ね上がり、手前を丸ごと刈り尽くすことが起こり得ます。この行はそれを直接読むためのものです。
        /// </para>
        /// </summary>
        private static string BuildCullingRange(SceneView sceneView)
        {
            if(sceneView==null||sceneView.camera==null)
            {
                return OmniL10n.Tr("Culling range: no Scene View");
            }

            if(!Omni.Logical.OmniCullingDebug.TryGetLastFrameCullingRange(
                sceneView.camera,out Omni.Logical.OmniCullingRange range))
            {
                return OmniL10n.Tr("Culling range: layer 1 is unused");
            }

            string text=OmniL10n.Tr(
                "Culling range: render near {0} / far {1}\n  → real distance {2} to {3}",
                OmniLengthFormat.FormatOverlay(range.RenderNear), OmniLengthFormat.FormatOverlay(range.RenderFar),
                OmniLengthFormat.FormatOverlay(range.CullNear), OmniLengthFormat.FormatOverlay(range.CullFar));
            if(range.UnmapFailed)
            {
                text+=OmniL10n.Tr(
                    "\n  Inverse mapping failed; effectively falling back to no culling");
            }

            return text;
        }

        /// <summary>
        /// 直近フレームに実際へ適用されたカリング行列（<see cref="Omni.Logical.OmniCullingDebug"/> の記録）に対して、
        /// 選択Rendererの実空間Boundsが内外どちらだったかを判定します。第1層は「何が落ちたか」を
        /// 列挙できませんが、対象が1つなら確定的に答えられます。
        /// <para>
        /// <see cref="Camera.cullingMatrix"/> を直接読んではいけません。Scene Viewカメラの上書きは
        /// endCameraRenderingで毎フレーム解除されるため、ポーリング時に読めるのは標準の錐台だけで、
        /// 遠方の対象が常に「外」と出ます。
        /// </para>
        /// </summary>
        private static string DescribeCullingVolumeTest(Renderer renderer,SceneView sceneView)
        {
            if(sceneView==null||sceneView.camera==null)
            {
                return OmniL10n.Tr("no Scene View");
            }

            if(renderer.forceRenderingOff)
            {
                return OmniL10n.Tr("not applicable (already hidden via forceRenderingOff)");
            }

            if(!Omni.Logical.OmniCullingDebug.TryGetLastFrameCullingMatrix(
                sceneView.camera,out Matrix4x4 cullingMatrix,out string source))
            {
                return OmniL10n.Tr("no record (this camera has not rendered yet)");
            }

            Bounds bounds=renderer.bounds;
            if(!IsFinite(bounds.center)||!IsFinite(bounds.extents))
            {
                return OmniL10n.Tr("cannot determine (Bounds is non-finite) / source: {0}", source);
            }

            GeometryUtility.CalculateFrustumPlanes(cullingMatrix,s_FrustumPlanes);
            if(GeometryUtility.TestPlanesAABB(s_FrustumPlanes,bounds))
            {
                return OmniL10n.Tr("inside (not culled by this culling matrix) / source: {0}", source);
            }

            return OmniL10n.Tr("outside (outside this culling matrix) / source: {0}", source);
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x)&&float.IsFinite(value.y)&&float.IsFinite(value.z);
        }

        private static string BuildUnsupportedDescription()
        {
            if(Omni.Logical.RenderProxyRegistry.UnsupportedDescriptions.Count==0)
            {
                return OmniL10n.Tr("Unsupported Renderer/Material: none");
            }

            return OmniL10n.Tr("Unsupported Renderer/Material:")+"\n"+
                string.Join("\n",Omni.Logical.RenderProxyRegistry.UnsupportedDescriptions);
        }
    }

    /// <summary>
    /// Overlay子コンテンツを、attach済みかつ親が実表示中のときだけ更新する小さな境界です。
    /// タイマー、再描画要求、グローバルなScene View状態を持ちません。
    /// </summary>
    internal sealed class OmniOverlayRefreshGate
    {
        private readonly Func<bool> m_IsContentVisible;
        private bool m_IsAttached;
        private bool m_WasVisible;

        /// <summary>テスト診断用の、実際にコールバックを実行した回数です。</summary>
        internal int RefreshCount { get; private set; }

        internal OmniOverlayRefreshGate(Func<bool> isContentVisible)
        {
            m_IsContentVisible=isContentVisible ?? (()=>true);
        }

        internal void Attach()
        {
            m_IsAttached=true;
            m_WasVisible=false;
        }

        internal void Detach()
        {
            m_IsAttached=false;
            m_WasVisible=false;
        }

        /// <summary>通常のイベント起点で、実表示中なら一回だけ更新します。</summary>
        internal bool TryRefresh(Action refresh)
        {
            if(!TryGetVisible())
            {
                m_WasVisible=false;
                return false;
            }

            m_WasVisible=true;
            return Invoke(refresh);
        }

        /// <summary>親Foldoutの閉→開遷移時だけ更新します。</summary>
        internal bool RefreshOnVisibilityTransition(Action refresh)
        {
            if(!TryGetVisible())
            {
                m_WasVisible=false;
                return false;
            }

            if(m_WasVisible)
            {
                return false;
            }

            m_WasVisible=true;
            return Invoke(refresh);
        }

        private bool TryGetVisible()
        {
            if(!m_IsAttached)
            {
                return false;
            }

            try
            {
                return m_IsContentVisible();
            }
            catch(Exception)
            {
                // 親Overlayの破棄中など、可視性を読めない場合は安全側（更新しない側）へ倒します。
                return false;
            }
        }

        private bool Invoke(Action refresh)
        {
            if(refresh==null)
            {
                return false;
            }

            refresh();
            RefreshCount++;
            return true;
        }
    }

    /// <summary>親Foldoutから可視性遷移を通知するための、コンテンツ固有のバインディングです。</summary>
    internal sealed class OmniOverlayRefreshBinding
    {
        private readonly OmniOverlayRefreshGate m_Gate;
        private readonly Action m_Refresh;

        internal OmniOverlayRefreshBinding(OmniOverlayRefreshGate gate,Action refresh)
        {
            m_Gate=gate;
            m_Refresh=refresh;
        }

        internal void NotifyVisibilityChanged()
        {
            m_Gate?.RefreshOnVisibilityTransition(m_Refresh);
        }
    }
}
