using Omni.Localization;
using Omni.Editor.Overlay;
using Omni.Converter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Omni プロジェクト全体を管理する統合 Editor ウィンドウです。
    /// <para>
    /// マテリアルの Radial 変換・シーン適用・復元・検証を一箇所で行えます。
    /// 従来の <c>Converter</c> メニュー群を統合した UI です。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    public sealed class OmniManagerWindow : EditorWindow
    {
        private IOmniManagerTab[] m_Tabs;
        private int m_SelectedTabIndex;
        private RadialSwitchStateCache m_RadialSwitchStateCache;

        /// <summary>遅延実行へ回した切替が未完了かどうかです（<see cref="RequestSwitch"/> 参照）。</summary>
        private bool m_SwitchPending;

        /// <summary>シーン変更後のタブ再走査を予約済みかどうかです（<see cref="ScheduleSceneDependentTabRefresh"/> 参照）。</summary>
        private bool m_SceneTabRefreshScheduled;

        static OmniManagerWindow()
        {
            OmniManagerOverlayBridge.RegisterOpenHandler(Open);
        }

        /// <summary>Omni Overlayから統合管理ウィンドウを開きます。</summary>
        public static void Open()
        {
            OmniManagerWindow window = GetWindow<OmniManagerWindow>(OmniL10n.Tr("Omni Manager"));
            window.minSize = new Vector2(600f, 400f);
            window.Show();
        }

        private void OnEnable()
        {
            OmniManagerOverlayBridge.Register(this);
            m_Tabs = new IOmniManagerTab[]
            {
                new MaterialsTab(),
                new ShadersTab(),
                new BakeTab(),
            };

            // 全タブを初期化
            for (int i = 0; i < m_Tabs.Length; i++)
            {
                m_Tabs[i].SetHostWindow(this);
                m_Tabs[i].OnEnable();
            }

            m_RadialSwitchStateCache = new RadialSwitchStateCache(
                RadialRenderingSwitch.Scan,
                ScheduleDelayCall,
                Repaint);
            SubscribeRadialStateEvents();
            RefreshRadialSwitchState(reuseMaterialsSnapshot: true);
        }

        private void OnDisable()
        {
            UnsubscribeRadialStateEvents();
            m_RadialSwitchStateCache?.Dispose();
            m_RadialSwitchStateCache = null;
            OmniManagerOverlayBridge.Unregister(this);
            if (m_Tabs == null)
            {
                return;
            }

            for (int i = 0; i < m_Tabs.Length; i++)
            {
                m_Tabs[i].OnDisable();
            }
        }

        private void OnGUI()
        {
            DrawRadialSwitchBar();
            DrawTabBar();

            if (m_SelectedTabIndex >= 0 && m_SelectedTabIndex < m_Tabs.Length)
            {
                m_Tabs[m_SelectedTabIndex].OnGUI();
            }
        }

        /// <summary>
        /// ラジオボタンの実測幅です。固定pxだと言語によって文字幅が大きく変わり、
        /// 日本語基準の値では英語表示（"Logarithmic Rendering"等）で切れます。
        /// </summary>
        private static float RadioButtonWidth(string label)
        {
            return EditorStyles.radioButton.CalcSize(new GUIContent(label)).x + 4f;
        }

        /// <summary>
        /// 「標準レンダリング / 対数レンダリング」の統合スイッチです。マテリアル・シェーダー・
        /// ベイク・カメラへの RadialCamera 付与は、どのタブを見ているかに関わらず常に切り替え可能で
        /// あるべき横断的な操作のため、タブの外（常時表示）に置いています。
        /// <para>
        /// 状態は明示再スキャン時にシーンから再構築し、GUI描画中はSnapshotを参照します。
        /// 部分適用中は両方のラジオが非選択（混在）になります —— どちらかが
        /// 常に「正しい」という前提を持たせると、以前 Materials タブで実際に踏んだ詰みを
        /// 再現することになるためです。
        /// </para>
        /// </summary>
        private void DrawRadialSwitchBar()
        {
            RadialRenderingSwitch.State state =
                m_RadialSwitchStateCache?.State ?? default;

            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Space(4f);

                using (new EditorGUI.DisabledScope(
                    Application.isPlaying || EditorApplication.isCompiling || EditorApplication.isUpdating))
                {
                    string standardLabel = OmniL10n.Tr("Standard Rendering");
                    bool newUnity = GUILayout.Toggle(
                        state.IsFullyUnity, standardLabel, EditorStyles.radioButton,
                        GUILayout.Width(RadioButtonWidth(standardLabel)));
                    if (newUnity && !state.IsFullyUnity)
                    {
                        RequestSwitch(RadialRenderingSwitch.RenderingMode.Standard);
                    }

                    string radialLabel = OmniL10n.Tr("Logarithmic Rendering");
                    bool newRadial = GUILayout.Toggle(
                        state.IsFullyRadial, radialLabel, EditorStyles.radioButton,
                        GUILayout.Width(RadioButtonWidth(radialLabel)));
                    if (newRadial && !state.IsFullyRadial)
                    {
                        RequestSwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);
                    }
                }

                GUILayout.Space(8f);
                EditorGUILayout.LabelField(DescribeState(in state), EditorStyles.miniLabel);

                DrawPlayModeNotice();
                RadialRenderingSwitch.State warningState =
                    m_RadialSwitchStateCache != null &&
                    m_RadialSwitchStateCache.HasUnreliableWarning
                        ? m_RadialSwitchStateCache.UnreliableState
                        : state;
                DrawUnresolvedWarning(in warningState);
                DrawVfxBackendWarning(in state);

                GUILayout.FlexibleSpace();
            }
        }

        /// <summary>
        /// Play モード中はラジオボタンを無効化していることと、その理由を説明します。
        /// </summary>
        /// <remarks>
        /// Play中は <see cref="Omni.RadialGlobalRenderSystem"/> の
        /// EnsureRuntimeMaterialInstances がRadial対象のマテリアルをランタイムクローン
        /// （アセットではない）へ差し替えるため、<c>RadialSceneMaterialState.Scan</c> の
        /// 走査結果が実態を反映しません（Materials.Unreliable）。この状態のまま
        /// SwitchToUnity/SwitchToRadial を実行しても、Play中の変更はPlay終了時に破棄されるため
        /// 無意味な上、SwitchToUnity は先頭で無条件に RadialCamera を無効化するため、
        /// 誤クリックだけでPlay中のRadial描画が止まる事故になります。無効化してこの説明を
        /// 出すことで、両方を防ぎます。
        /// </remarks>
        private void DrawPlayModeNotice()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            GUILayout.Space(8f);

            var content = OmniL10n.TrContent(
                "Cannot switch during Play Mode",
                "During Play Mode, Radial-target materials are temporarily replaced with runtime " +
                "clones, so the material scan results cannot be trusted. The switch controls are also " +
                "disabled because any change would be discarded when Play Mode ends. You can check the " +
                "correct selection state after exiting Play Mode.");
            var style = new GUIStyle(EditorStyles.miniLabel)
            {
                normal = { textColor = new Color(0.6f, 0.6f, 0.6f) },
            };
            GUILayout.Label(content, style);
        }

        /// <summary>
        /// 元マテリアルを解決できないスロットがある場合に警告を出します。
        /// <para>
        /// 以前はこれがコンソールの <c>Debug.LogWarning</c> にしか出ておらず、
        /// 「なぜ 標準レンダリングが選べないのか」がコンソールを見ない限り分からない
        /// 詰みの原因になりました（sourceGuid 追跡導入前に生成されたマテリアルが
        /// 永久に解決できなかった実例）。同じ理由で今後また詰まっても、
        /// ここを見れば原因がすぐ分かるようにしておきます。
        /// </para>
        /// </summary>
        private void DrawUnresolvedWarning(in RadialRenderingSwitch.State state)
        {
            System.Collections.Generic.List<string> unresolved = state.Materials.Unresolved;
            if (unresolved == null || unresolved.Count == 0) return;

            GUILayout.Space(8f);

            int shown = Mathf.Min(10, unresolved.Count);
            var detail = new System.Text.StringBuilder();
            detail.AppendLine(OmniL10n.Tr("Some slots could not resolve their source material."));
            detail.AppendLine(OmniL10n.Tr(
                "Backfill Source Ids (entries with an empty reverse lookup) or"));
            detail.AppendLine(OmniL10n.Tr(
                "Restore Orphaned Sources (generated assets whose source was deleted)"));
            detail.AppendLine(OmniL10n.Tr(
                "may resolve this. The reason below tells you which one applies."));
            detail.AppendLine();
            for (int i = 0; i < shown; i++) detail.AppendLine(unresolved[i]);
            if (unresolved.Count > shown)
            {
                detail.AppendLine(OmniL10n.Tr("… {0} more", unresolved.Count - shown));
            }

            var content = new GUIContent(
                OmniL10n.Tr("⚠ {0} unresolved", unresolved.Count), detail.ToString());
            var style = new GUIStyle(EditorStyles.miniLabel)
            {
                normal = { textColor = new Color(0.85f, 0.55f, 0.1f) },
            };
            GUILayout.Label(content, style);
        }

        private static void DrawVfxBackendWarning(in RadialRenderingSwitch.State state)
        {
            RadialVfxSceneState vfx = state.Materials.Vfx;
            if (vfx.RequiredAssets == 0 || vfx.IsReady) return;

            GUILayout.Space(8f);
            string detail = string.IsNullOrWhiteSpace(vfx.LastError)
                ? OmniL10n.Tr(
                    "The VFX backend will be generated when Logarithmic Rendering is selected.")
                : vfx.LastError;
            var content = new GUIContent(
                OmniL10n.Tr(
                    "⚠ VFX {0}: ready {1}/{2}",
                    vfx.Backend,
                    vfx.ReadyAssets,
                    vfx.RequiredAssets),
                detail);
            var style = new GUIStyle(EditorStyles.miniLabel)
            {
                normal = { textColor = new Color(0.85f, 0.55f, 0.1f) },
            };
            GUILayout.Label(content, style);
        }

        private static string DescribeState(in RadialRenderingSwitch.State state)
        {
            int camerasWithRadial = state.CamerasWithRadialEnabled + state.CamerasWithRadialDisabled;
            string text = OmniL10n.Tr(
                "Cameras {0}/{1} ・ Materials {2}/{3}",
                state.CamerasWithRadialEnabled, state.CamerasTotal,
                state.Materials.AppliedSlots,
                state.Materials.AppliedSlots + state.Materials.ApplicableSlots +
                    state.Materials.UnwarpedSlots);

            // AppliedSlotsは「生成物を指し、かつ実際にワープするシェーダーを参照している」
            // スロットだけを数える。ここで未ワープを分子へ含めず分母にだけ足すことで、
            // 見た目のマテリアル数は変えずに壊れているスロットの存在を隠さない。
            if (state.Materials.UnwarpedSlots > 0)
            {
                text += OmniL10n.Tr(" ({0} unwarped)", state.Materials.UnwarpedSlots);
            }

            return text +
                OmniL10n.Tr(
                    " ・ VFX {0} {1}/{2}",
                    state.Materials.Vfx.Backend,
                    state.Materials.Vfx.ReadyAssets,
                    state.Materials.Vfx.RequiredAssets) +
                (camerasWithRadial != state.CamerasWithRadialEnabled
                    ? OmniL10n.Tr(" ({0} camera(s) disabled)", state.CamerasWithRadialDisabled)
                    : "");
        }

        /// <summary>
        /// ラジオボタンのクリックを受け取り、実際の切替は次の Editor 更新へ回します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <see cref="RadialRenderingSwitch.TrySwitch"/> は
        /// <c>AssetDatabase.StartAssetEditing/StopAssetEditing</c>、
        /// <c>AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate)</c>、
        /// <c>EditorUtility.DisplayDialog</c>、シーン全体のベイクまでを同期実行します。
        /// これを <c>OnGUI</c> のイベントスタック上で走らせると、IMGUI が積まれたまま
        /// アセットパイプラインを回すことになり、Unity が
        /// 「Hold on / Waiting for Unity's code in UnityEditor.CoreModule.dll to finish executing」
        /// の待機モーダルを出してエディタ操作ができなくなります
        /// （Editor.log 実測で Refresh 単発 22 秒）。
        /// </para>
        /// <para>
        /// <see cref="ScheduleDelayCall"/>（<c>EditorApplication.delayCall</c>）で GUI の外へ出します。
        /// 実行までの1フレームはラジオの選択表示が古いままですが、切替完了時に
        /// <see cref="RefreshAllTabs"/> が状態を取り直して Repaint するため見た目は収束します。
        /// 保留中の再入は <see cref="m_SwitchPending"/> で弾きます。連打でベイクや
        /// マテリアル生成が多重に走ると、片方の Undo グループがもう片方を巻き込むためです。
        /// </para>
        /// </remarks>
        private void RequestSwitch(RadialRenderingSwitch.RenderingMode mode)
        {
            if (m_SwitchPending)
            {
                return;
            }

            m_SwitchPending = true;
            ScheduleDelayCall(() =>
            {
                m_SwitchPending = false;
                if (this == null)
                {
                    return;
                }

                if (mode == RadialRenderingSwitch.RenderingMode.Standard)
                {
                    SwitchToUnityIfReliable();
                }
                else
                {
                    SwitchToRadialIfReliable();
                }

                Repaint();
            });
        }

        private void SwitchToUnityIfReliable()
        {
            if (m_RadialSwitchStateCache == null ||
                !m_RadialSwitchStateCache.TryRefreshImmediately(out RadialRenderingSwitch.State state) ||
                state.IsFullyUnity)
            {
                return;
            }

            RadialRenderingSwitch.SwitchToUnity();
            RefreshAllTabs();
        }

        private void SwitchToRadialIfReliable()
        {
            if (m_RadialSwitchStateCache == null ||
                !m_RadialSwitchStateCache.TryRefreshImmediately(out RadialRenderingSwitch.State state) ||
                state.IsFullyRadial)
            {
                return;
            }

            RadialRenderingSwitch.SwitchToRadial();
            RefreshAllTabs();
        }

        private void RefreshAllTabs()
        {
            for (int i = 0; i < m_Tabs.Length; i++)
                m_Tabs[i].Refresh();
            RefreshRadialSwitchState(reuseMaterialsSnapshot: true);
        }

        private void RefreshRadialSwitchState(bool reuseMaterialsSnapshot)
        {
            if (m_RadialSwitchStateCache == null)
            {
                return;
            }

            if (reuseMaterialsSnapshot && m_Tabs != null && m_Tabs.Length > 0 &&
                m_Tabs[0] is MaterialsTab materials)
            {
                RadialSceneState materialState = materials.RadialSceneStateSnapshot;
                RadialRenderingSwitch.State candidate =
                    RadialRenderingSwitch.ScanCameras(in materialState);
                m_RadialSwitchStateCache.TrySetImmediately(in candidate, out _);
                return;
            }

            m_RadialSwitchStateCache.TryRefreshImmediately(out _);
        }

        /// <summary>Materialsタブが適用・復元後に取得した実測値を再利用します。</summary>
        internal void NotifyRadialMaterialStateChanged(in RadialSceneState materialState)
        {
            if (m_RadialSwitchStateCache == null)
            {
                return;
            }

            RadialRenderingSwitch.State candidate =
                RadialRenderingSwitch.ScanCameras(in materialState);
            m_RadialSwitchStateCache.TrySetImmediately(in candidate, out _);
        }

        private static void ScheduleDelayCall(System.Action callback)
        {
            EditorApplication.delayCall += () => callback();
        }

        private void SubscribeRadialStateEvents()
        {
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosed += OnSceneClosed;
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
            Undo.undoRedoPerformed += OnUndoRedoPerformed;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        private void UnsubscribeRadialStateEvents()
        {
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneClosed -= OnSceneClosed;
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            Undo.undoRedoPerformed -= OnUndoRedoPerformed;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        }

        private void OnHierarchyChange()
        {
            InvalidateRadialSwitchState();
        }

        private void OnProjectChange()
        {
            InvalidateRadialSwitchState();
        }

        private void OnSceneOpened(Scene scene, OpenSceneMode mode)
        {
            InvalidateRadialSwitchState();
            ScheduleSceneDependentTabRefresh();
        }

        private void OnSceneClosed(Scene scene)
        {
            InvalidateRadialSwitchState();
            ScheduleSceneDependentTabRefresh();
        }

        private void OnActiveSceneChanged(Scene previous, Scene next)
        {
            InvalidateRadialSwitchState();
            ScheduleSceneDependentTabRefresh();
        }

        /// <summary>
        /// シーン構成が変わったとき、アクティブシーンを走査するタブ（マテリアル・シェーダー）を
        /// GUI描画の外で1回だけ再走査します。
        /// </summary>
        /// <remarks>
        /// タブはGUI描画中に再走査しない契約です（<c>OmniManagerHotPathTests</c>）。そのため
        /// シーンを切り替えても前のシーンの概要・一覧が残り、上部スイッチだけが新シーンへ
        /// 更新されて同じウィンドウに2シーンの情報が混在していました。Scene切替では
        /// closed→opened→activeSceneChangedが続けて届くため、delayCallで1回へまとめます。
        /// Play中はランタイムインスタンスを掴んで走査が信用できないため再走査しません。
        /// </remarks>
        private void ScheduleSceneDependentTabRefresh()
        {
            if (m_SceneTabRefreshScheduled)
            {
                return;
            }

            m_SceneTabRefreshScheduled = true;
            ScheduleDelayCall(RefreshSceneDependentTabs);
        }

        private void RefreshSceneDependentTabs()
        {
            m_SceneTabRefreshScheduled = false;
            if (this == null || m_Tabs == null || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            for (int i = 0; i < m_Tabs.Length; i++)
            {
                if (m_Tabs[i] is MaterialsTab || m_Tabs[i] is ShadersTab)
                {
                    m_Tabs[i].Refresh();
                }
            }

            RefreshRadialSwitchState(reuseMaterialsSnapshot: true);
            Repaint();
        }

        private void OnUndoRedoPerformed()
        {
            InvalidateRadialSwitchState();
        }

        private void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            InvalidateRadialSwitchState();
        }

        private void InvalidateRadialSwitchState()
        {
            m_RadialSwitchStateCache?.Invalidate();
        }

        private void DrawTabBar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                string[] tabNames = new string[m_Tabs.Length];
                for (int i = 0; i < m_Tabs.Length; i++)
                    tabNames[i] = m_Tabs[i].DisplayName;

                int newIndex = GUILayout.Toolbar(m_SelectedTabIndex, tabNames, EditorStyles.toolbarButton);
                if (newIndex != m_SelectedTabIndex)
                {
                    m_Tabs[m_SelectedTabIndex].OnDisable();
                    m_SelectedTabIndex = newIndex;
                    m_Tabs[m_SelectedTabIndex].OnEnable();
                }

                GUILayout.FlexibleSpace();

                if (GUILayout.Button("⟳", EditorStyles.toolbarButton, GUILayout.Width(28f)))
                {
                    m_Tabs[m_SelectedTabIndex].Refresh();
                    RefreshRadialSwitchState(
                        reuseMaterialsSnapshot: m_SelectedTabIndex == 0);
                }
            }
        }
    }
}
