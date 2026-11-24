using Omni.Localization;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// カメラが物の内側にあって何も写らないとき、Scene Viewの左上に知らせを出します（<see cref="OmniCameraInsideDetector"/>）。
    /// </summary>
    /// <remarks>
    /// 何も写らない原因がカメラの置き場所だと、利用者は気づけません（2026-11-24、Moonの保存されたカメラが月の中心にあった）。
    /// 判定は1秒に1回だけ行い、Edit Modeの間だけ出します。知らせが出たときに、Consoleにも1回だけ警告を出します。
    /// 「閉じる」を押すと、同じカメラと物の組では、読み込むSceneの組が変わるまで出しません。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniCameraInsideGuidance
    {
        private const double CheckIntervalSeconds = 1.0;
        private static double s_NextCheck;
        private static string s_Message = string.Empty;
        private static string s_Key = string.Empty;
        private static string s_DismissedKey = string.Empty;
        private static string s_LoggedKey = string.Empty;
        private static Camera s_Camera;
        private static string s_ShowMessage = string.Empty;

        static OmniCameraInsideGuidance()
        {
            EditorApplication.update -= Update;
            EditorApplication.update += Update;
            SceneView.duringSceneGui -= OnSceneGui;
            SceneView.duringSceneGui += OnSceneGui;
        }

        /// <summary>今出している知らせの文面です。出していなければ空です（診断と試験用）。</summary>
        internal static string CurrentMessage => s_Message;

        /// <summary>すぐに判定し直します（試験と自動操作用）。</summary>
        internal static void CheckNow()
        {
            s_Message = string.Empty;
            s_Key = string.Empty;
            s_Camera = null;
            if (Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            if (!OmniCameraInsideDetector.TryFind(out OmniCameraInsideDetector.Finding finding))
            {
                return;
            }

            s_Camera = finding.Camera;
            s_Key = LoadedSceneKey() + "|" + finding.Camera.GetEntityId() + "|" + finding.Enclosing.GetEntityId();
            s_Message = string.Format(
                OmniL10n.Tr("Camera \"{0}\" is inside \"{1}\". All of its faces point away from the camera, so nothing is drawn in the Game View or the Scene View. Move the camera outside the object."),
                finding.Camera.name, finding.Enclosing.name);
            if (s_Key != s_LoggedKey)
            {
                s_LoggedKey = s_Key;
                Debug.LogWarning("[Omni] " + s_Message + " (" + finding.Detail + ")", finding.Camera);
            }
        }

        private static void Update()
        {
            if (EditorApplication.timeSinceStartup < s_NextCheck)
            {
                return;
            }

            s_NextCheck = EditorApplication.timeSinceStartup + CheckIntervalSeconds;
            string previous = s_Message;
            CheckNow();
            if (previous != s_Message)
            {
                SceneView.RepaintAll();
            }
        }

        private static void OnSceneGui(SceneView view)
        {
            // 出すかどうかはLayoutで決め、同じフレームの他のイベントは決めた結果を使います（OmniRadialSwitchGuidanceと同じ理由）。
            if (Event.current.type == EventType.Layout)
            {
                s_ShowMessage = !string.IsNullOrEmpty(s_Message) && s_Key != s_DismissedKey ? s_Message : string.Empty;
            }

            if (string.IsNullOrEmpty(s_ShowMessage))
            {
                return;
            }

            string key = s_Key;
            Handles.BeginGUI();
            float width = Mathf.Min(380f, view.position.width - 20f);
            var style = new GUIStyle(EditorStyles.wordWrappedLabel);
            float height = style.CalcHeight(new GUIContent(s_ShowMessage), width - 16f) + 52f;
            GUILayout.BeginArea(new Rect(10f, 10f, width, height), EditorStyles.helpBox);
            GUILayout.Label(s_ShowMessage, style);
            using (new GUILayout.HorizontalScope())
            {
                if (GUILayout.Button(OmniL10n.Tr("Select Camera")) && s_Camera != null)
                {
                    Selection.activeGameObject = s_Camera.gameObject;
                }

                if (GUILayout.Button(OmniL10n.Tr("Dismiss"), GUILayout.Width(80f)))
                {
                    s_DismissedKey = key;
                }
            }

            GUILayout.EndArea();
            Handles.EndGUI();
        }

        private static string LoadedSceneKey()
        {
            var key = new System.Text.StringBuilder();
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                key.Append(SceneManager.GetSceneAt(index).path).Append('|');
            }

            return key.ToString();
        }
    }
}
