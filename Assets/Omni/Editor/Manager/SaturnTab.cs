using System;
using Omni.Localization;
using Omni.Saturn.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Saturn Standard デモの生成・構造検証・release 資産検証を Omni Manager 内で実行するタブです。
    /// <para>
    /// 使用箇所: <c>Window/Omni/Omni Manager</c>。専用の <c>Tools</c> メニューを増やさず、
    /// <see cref="SaturnSceneBuilder"/> と <see cref="SaturnSceneValidator"/> の公開入口を直接呼びます。
    /// </para>
    /// </summary>
    public sealed class SaturnTab : IOmniManagerTab
    {
        private EditorWindow m_HostWindow;
        private Vector2 m_ResultScrollPosition;
        private SaturnSceneState m_SceneState;
        private string m_LastResult = string.Empty;
        private MessageType m_LastResultType = MessageType.None;

        /// <summary>Omni Manager 上に表示するタブ名です。</summary>
        public string DisplayName => OmniL10n.Tr("Saturn");

        /// <summary>タブを有効化し、保存済み Saturn Scene の状態を更新します。</summary>
        public void OnEnable()
        {
            Refresh();
        }

        /// <summary>タブを無効化します。非同期処理や一時資源を持たないため解放処理は不要です。</summary>
        public void OnDisable()
        {
        }

        /// <summary>ホストの Omni Manager ウィンドウを設定します。</summary>
        /// <param name="window">再描画を要求する対象の Editor ウィンドウ。null は許容します。</param>
        public void SetHostWindow(EditorWindow window)
        {
            m_HostWindow = window;
        }

        /// <summary>Saturn Scene の生成状態を再読込し、ホストを再描画します。</summary>
        public void Refresh()
        {
            m_SceneState = InspectSceneState();
            m_HostWindow?.Repaint();
        }

        /// <summary>Saturn デモの状態、実行操作、直近の結果を描画します。</summary>
        public void OnGUI()
        {
            DrawSceneStatus();
            EditorGUILayout.Space();
            DrawActions();
            DrawLastResult();
        }

        /// <summary>
        /// Asset の有無とロード状態から Manager 表示用の Scene 状態を決定します。
        /// <para>保存 Asset が存在しない場合は、誤ってロード済みと判定しないよう常に Missing を返します。</para>
        /// </summary>
        /// <param name="sceneAssetExists">Saturn.unity の Asset が存在する場合は true。</param>
        /// <param name="sceneIsLoaded">Saturn.unity が現在ロード済みの場合は true。</param>
        /// <returns>Manager で表示する Saturn Scene の状態。</returns>
        internal static SaturnSceneState ResolveSceneState(bool sceneAssetExists, bool sceneIsLoaded)
        {
            if (!sceneAssetExists)
            {
                return SaturnSceneState.Missing;
            }

            return sceneIsLoaded ? SaturnSceneState.Loaded : SaturnSceneState.Saved;
        }

        private static SaturnSceneState InspectSceneState()
        {
            bool sceneAssetExists = AssetDatabase.LoadAssetAtPath<SceneAsset>(SaturnSceneBuilder.ScenePath) != null;
            Scene scene = SceneManager.GetSceneByPath(SaturnSceneBuilder.ScenePath);
            return ResolveSceneState(sceneAssetExists, scene.IsValid() && scene.isLoaded);
        }

        private void DrawSceneStatus()
        {
            EditorGUILayout.LabelField(OmniL10n.Tr("Saturn Standard Demo"), EditorStyles.boldLabel);
            EditorGUILayout.LabelField(OmniL10n.Tr("Scene Path"), SaturnSceneBuilder.ScenePath);

            switch (m_SceneState)
            {
                case SaturnSceneState.Missing:
                    EditorGUILayout.HelpBox(
                        OmniL10n.Tr(
                            "The Saturn Scene has not been generated yet. Running Build Saturn Scene " +
                            "generates the required Definition, Macro Mesh, Material, and Scene."),
                        MessageType.Warning);
                    break;

                case SaturnSceneState.Loaded:
                    EditorGUILayout.HelpBox(
                        OmniL10n.Tr(
                            "The Saturn Scene is currently loaded. Build fails to protect unsaved " +
                            "changes. Close the Scene before running Build."),
                        MessageType.Info);
                    break;

                default:
                    EditorGUILayout.HelpBox(
                        OmniL10n.Tr(
                            "Found a saved Saturn Scene. You can run structure validation or " +
                            "release asset validation."),
                        MessageType.Info);
                    break;
            }
        }

        private void DrawActions()
        {
            bool isPlayModeTransition = EditorApplication.isPlayingOrWillChangePlaymode;
            if (isPlayModeTransition)
            {
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr(
                        "Saturn operations are unavailable during Play Mode to protect the Scene and Assets."),
                    MessageType.Warning);
            }

            using (new EditorGUI.DisabledScope(isPlayModeTransition))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(OmniL10n.Tr("Build Saturn Scene")))
                {
                    ExecuteOperation(
                        OmniL10n.Tr("Saturn Scene generation"), SaturnSceneBuilder.ExecuteBuildSaturnScene);
                }

                if (GUILayout.Button(OmniL10n.Tr("Validate Structure")))
                {
                    ExecuteOperation(
                        OmniL10n.Tr("Saturn Scene structure validation"),
                        SaturnSceneValidator.ExecuteValidateSaturnScene);
                }

                if (GUILayout.Button(OmniL10n.Tr("Validate Release Assets")))
                {
                    ExecuteOperation(
                        OmniL10n.Tr("Saturn release asset validation"),
                        SaturnSceneValidator.ExecuteValidateSaturnRelease);
                }

                GUILayout.FlexibleSpace();

                if (GUILayout.Button(OmniL10n.Tr("Refresh"), GUILayout.Width(70f)))
                {
                    Refresh();
                }
            }
        }

        private void ExecuteOperation(string operationName, Action operation)
        {
            try
            {
                operation();
                m_LastResultType = MessageType.Info;
                m_LastResult = OmniL10n.Tr(
                    "[{0}] {1} completed.", DateTime.Now.ToString("HH:mm:ss"), operationName);
            }
            catch (Exception exception)
            {
                m_LastResultType = MessageType.Error;
                m_LastResult = OmniL10n.Tr(
                    "[{0}] {1} failed.\n{2}", DateTime.Now.ToString("HH:mm:ss"), operationName, exception);
                Debug.LogException(exception);
            }
            finally
            {
                Refresh();
            }
        }

        private void DrawLastResult()
        {
            if (string.IsNullOrEmpty(m_LastResult))
            {
                return;
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField(OmniL10n.Tr("Latest Result"), EditorStyles.boldLabel);
            using (new EditorGUILayout.VerticalScope(GUI.skin.box))
            {
                m_ResultScrollPosition = EditorGUILayout.BeginScrollView(
                    m_ResultScrollPosition, GUILayout.MinHeight(96f), GUILayout.MaxHeight(180f));
                EditorGUILayout.SelectableLabel(m_LastResult, EditorStyles.wordWrappedLabel,
                    GUILayout.ExpandHeight(true));
                EditorGUILayout.EndScrollView();
            }

            if (m_LastResultType == MessageType.Error)
            {
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr("See the result panel above and the Console for details."),
                    MessageType.Error);
            }
        }
    }

    /// <summary>Omni Manager が表示する Saturn Scene の保存・ロード状態です。</summary>
    internal enum SaturnSceneState
    {
        /// <summary>Saturn.unity がまだ生成されていません。</summary>
        Missing,

        /// <summary>Saturn.unity は保存済みですが現在は未ロードです。</summary>
        Saved,

        /// <summary>Saturn.unity が現在ロードされています。</summary>
        Loaded,
    }
}
