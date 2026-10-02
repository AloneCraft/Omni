using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 統合切替で選んだ描画方式（対数／標準）をプロジェクトに記録します。
    /// <para>
    /// Cameraへの <see cref="RadialCamera"/> 付与はSceneの変更なので、保存しないまま開き直す、
    /// 別のSceneを開く、Player Buildする、のいずれでも失われます。対数を選んだ記録を残し、
    /// Sceneを開いたとき、Playを始めたとき、Player Buildのときに付け直します
    /// （<see cref="OmniRenderingModeAutoApply"/>、<see cref="OmniRenderingModeSceneProcessor"/>）。
    /// </para>
    /// <para>
    /// 標準は自動で外しません。RadialCameraを有効にして保存したデモSceneを壊さないためです。
    /// 記録が無いとき（未設定）も何もしません。
    /// </para>
    /// </summary>
    public static class OmniRenderingModeSettings
    {
        public enum RenderingMode
        {
            Unset,
            Standard,
            Logarithmic,
        }

        [Serializable]
        private sealed class Data
        {
            public string mode;
        }

        internal const string DefaultPath = "ProjectSettings/Omni/RenderingMode.json";

        private static string s_PathOverrideForTests;
        private static RenderingMode? s_Cached;
        private static int s_SuspendCount;

        private static string FilePath => s_PathOverrideForTests ?? DefaultPath;

        /// <summary>記録されている描画方式です。</summary>
        public static RenderingMode Mode
        {
            get
            {
                s_Cached ??= Load();
                return s_Cached.Value;
            }
        }

        /// <summary>
        /// 自動付与が働くか。対数が記録され、テストなどで止められていないときだけtrueです。
        /// </summary>
        public static bool AutoApplyActive => s_SuspendCount == 0 && Mode == RenderingMode.Logarithmic;

        /// <summary>
        /// 描画方式を記録します。対数にしたときは、ロード済みSceneへすぐ反映します。
        /// </summary>
        public static void SetMode(RenderingMode mode)
        {
            // テスト実行中の切替（往復の検証など）で、利用者が選んだ記録を書き換えません。
            if (Mode == mode || (s_SuspendCount > 0 && s_PathOverrideForTests == null))
            {
                return;
            }

            string fullPath = Path.GetFullPath(FilePath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
            File.WriteAllText(fullPath, JsonUtility.ToJson(new Data { mode = mode.ToString() }, true));
            s_Cached = mode;
            OmniRenderingModeAutoApply.ApplyToLoadedScenes();
        }

        /// <summary>
        /// 自動付与を一時的に止めます（テスト実行中など）。<see cref="Resume"/> と対で呼びます。
        /// </summary>
        public static void Suspend()
        {
            s_SuspendCount++;
        }

        public static void Resume()
        {
            if (s_SuspendCount > 0)
            {
                s_SuspendCount--;
            }
        }

        internal static void SetPathForTests(string path)
        {
            s_PathOverrideForTests = path;
            s_Cached = null;
        }

        internal static int SuspendCountForTests => s_SuspendCount;

        private static RenderingMode Load()
        {
            try
            {
                string fullPath = Path.GetFullPath(FilePath);
                if (!File.Exists(fullPath))
                {
                    return RenderingMode.Unset;
                }

                Data data = JsonUtility.FromJson<Data>(File.ReadAllText(fullPath));
                return data != null && Enum.TryParse(data.mode, out RenderingMode mode)
                    ? mode
                    : RenderingMode.Unset;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Omni] Could not read " + FilePath + ": " + exception.Message);
                return RenderingMode.Unset;
            }
        }
    }

    /// <summary>
    /// 対数が記録されている間、Editorで開いたSceneのCameraへ <see cref="RadialCamera"/> を付けて有効にします。
    /// <para>
    /// Undoへ記録せず、Sceneを未保存（dirty）にもしません。開くたびに保存を求めないためと、
    /// 未保存のSceneがあるとテストが始まらないためです。PlayとPlayer Buildでは
    /// <see cref="OmniRenderingModeSceneProcessor"/> が毎回付け直すので、保存されなくても困りません。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    public static class OmniRenderingModeAutoApply
    {
        static OmniRenderingModeAutoApply()
        {
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            // Domain Reload直後のロード済みSceneにも付けます（AssetDatabaseが使える次の更新で）。
            EditorApplication.delayCall += ApplyToLoadedScenes;
        }

        private static void OnSceneOpened(Scene scene, OpenSceneMode mode)
        {
            Apply(scene);
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredEditMode)
            {
                ApplyToLoadedScenes();
            }
        }

        /// <summary>ロード済みの全Sceneへ反映します。Play中は何もしません（Playは別経路で付けます）。</summary>
        public static void ApplyToLoadedScenes()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Apply(SceneManager.GetSceneAt(index));
            }
        }

        private static void Apply(Scene scene)
        {
            if (!OmniRenderingModeSettings.AutoApplyActive || Application.isPlaying ||
                !scene.IsValid() || !scene.isLoaded || EditorSceneManager.IsPreviewScene(scene))
            {
                return;
            }

            OmniCameraScanner.EnsureRadialCameras(scene);
        }
    }
}
