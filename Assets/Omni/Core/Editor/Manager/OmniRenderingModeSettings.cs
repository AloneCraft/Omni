using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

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
    /// <para>
    /// 付けるのはMaterialが対数のSceneだけです（<see cref="OmniCameraScanner.IsSceneMaterialsRadial"/>）。
    /// 標準のMaterialのSceneは標準のまま表示します。
    /// 自動で付けた分はSceneファイルへ保存しません。新しく付けたComponentは
    /// <see cref="HideFlags.DontSaveInEditor"/> にし、保存済みの無効なRadialCameraを有効にした分は
    /// 保存の直前に無効へ戻して保存後に有効へ戻します。Omni自身がScene参照を書き換えて保存するとき
    /// （Project範囲の切替）に、自動付与まで書き込まれて標準へ戻しても残る不具合がありました。
    /// 記録が対数でなくなったら、自動で付けた分を外します。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    public static class OmniRenderingModeAutoApply
    {
        private const string EnabledKey = "Omni.RenderingModeAutoApply.Enabled";

        static OmniRenderingModeAutoApply()
        {
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneSaving += OnSceneSaving;
            EditorSceneManager.sceneSaved += OnSceneSaved;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            SceneManager.sceneLoaded += OnSceneLoadedInPlay;
            // Domain Reload直後のロード済みSceneにも付けます（AssetDatabaseが使える次の更新で）。
            EditorApplication.delayCall += ApplyToLoadedScenes;
            // Player Buildの前の準備(Omni.Editor)は、Managerを参照できないため、対数が記録されているかをここから教えます。
            Omni.Editor.Build.OmniRadialBuildPreparation.RegisterRadialModeProbe(
                () => OmniRenderingModeSettings.AutoApplyActive);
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
            else if (change == PlayModeStateChange.EnteredPlayMode)
            {
                // Editモードで自動で付けた分はDontSaveInEditorのためPlay用のSceneへ引き継がれません。
                // Play開始時の処理（OmniRenderingModeSceneProcessor）より後で消えるので、ここで付け直します。
                for (int index = 0; index < SceneManager.sceneCount; index++)
                {
                    ApplyInPlay(SceneManager.GetSceneAt(index));
                }

                // AwakeでDontDestroyOnLoadへ移されたCamera（URP 3DサンプルのTerminal等）も対象にします。
                var probe = new GameObject("OmniRenderingModeDontDestroyOnLoadProbe");
                Object.DontDestroyOnLoad(probe);
                Scene persistent = probe.scene;
                Object.DestroyImmediate(probe);
                ApplyInPlay(persistent);
            }
        }

        private static void OnSceneLoadedInPlay(Scene scene, LoadSceneMode mode)
        {
            if (Application.isPlaying)
            {
                ApplyInPlay(scene);
            }
        }

        private static void ApplyInPlay(Scene scene)
        {
            if (OmniRenderingModeSettings.AutoApplyActive && scene.IsValid() && scene.isLoaded &&
                OmniCameraScanner.IsSceneMaterialsRadial(scene))
            {
                OmniCameraScanner.EnsureRadialCameras(scene);
            }
        }

        /// <summary>
        /// ロード済みの全Sceneへ反映します。対数でなければ自動で付けた分を外します。
        /// Play中は何もしません（Playは別経路で付けます）。
        /// </summary>
        public static void ApplyToLoadedScenes()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                if (OmniRenderingModeSettings.AutoApplyActive)
                {
                    Apply(scene);
                }
                else
                {
                    Withdraw(scene, forSave: false);
                }
            }
        }

        private static void Apply(Scene scene)
        {
            if (!OmniRenderingModeSettings.AutoApplyActive || Application.isPlaying ||
                !scene.IsValid() || !scene.isLoaded || EditorSceneManager.IsPreviewScene(scene))
            {
                return;
            }

            // 標準のMaterialのSceneへ付けると、標準Materialが非表示になり見られなくなります。
            // 以前に自動で付けた分も、Materialが標準になったSceneからは外します。
            if (!OmniCameraScanner.IsSceneMaterialsRadial(scene))
            {
                Withdraw(scene, forSave: false);
                return;
            }

            OmniCameraScanner.EnsureRadialCameras(scene, (radial, added) =>
            {
                if (added)
                {
                    radial.hideFlags |= HideFlags.DontSaveInEditor;
                }
                else
                {
                    RememberEnabled(radial);
                }
            });
        }

        private static void OnSceneSaving(Scene scene, string path)
        {
            Withdraw(scene, forSave: true);
        }

        private static void OnSceneSaved(Scene scene)
        {
            if (Application.isPlaying)
            {
                return;
            }

            foreach (RadialCamera radial in TrackedEnabled(scene))
            {
                radial.enabled = true;
            }
        }

        /// <summary>
        /// 自動で有効にした分を無効へ戻します。保存のためでなければ、自動で付けたComponentも外し、記録も消します。
        /// </summary>
        private static void Withdraw(Scene scene, bool forSave)
        {
            if (!scene.IsValid() || !scene.isLoaded || Application.isPlaying)
            {
                return;
            }

            foreach (RadialCamera radial in TrackedEnabled(scene))
            {
                radial.enabled = false;
            }

            if (forSave)
            {
                return;
            }

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (RadialCamera radial in root.GetComponentsInChildren<RadialCamera>(true))
                {
                    // 自動付与はコンポーネントだけを保存対象外にします。比較シーンなどが所有する
                    // 一時 GameObject のドライバにも、このフラグが継承されるため区別します。
                    if ((radial.hideFlags & HideFlags.DontSaveInEditor) != 0 &&
                        (radial.gameObject.hideFlags & HideFlags.DontSaveInEditor) == 0)
                    {
                        Object.DestroyImmediate(radial);
                    }
                }
            }

            ForgetScene(scene);
        }

        private static void RememberEnabled(RadialCamera radial)
        {
            string id = GlobalObjectId.GetGlobalObjectIdSlow(radial).ToString();
            var ids = new List<string>(SessionState.GetString(EnabledKey, string.Empty)
                .Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
            if (!ids.Contains(id))
            {
                ids.Add(id);
                SessionState.SetString(EnabledKey, string.Join("|", ids));
            }
        }

        private static List<RadialCamera> TrackedEnabled(Scene scene)
        {
            var result = new List<RadialCamera>();
            foreach (string id in SessionState.GetString(EnabledKey, string.Empty)
                .Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (GlobalObjectId.TryParse(id, out GlobalObjectId globalId) &&
                    GlobalObjectId.GlobalObjectIdentifierToObjectSlow(globalId) is RadialCamera radial &&
                    radial != null && radial.gameObject.scene == scene)
                {
                    result.Add(radial);
                }
            }

            return result;
        }

        private static void ForgetScene(Scene scene)
        {
            var keep = new List<string>();
            foreach (string id in SessionState.GetString(EnabledKey, string.Empty)
                .Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!(GlobalObjectId.TryParse(id, out GlobalObjectId globalId) &&
                      GlobalObjectId.GlobalObjectIdentifierToObjectSlow(globalId) is RadialCamera radial &&
                      radial != null && radial.gameObject.scene == scene))
                {
                    keep.Add(id);
                }
            }

            SessionState.SetString(EnabledKey, string.Join("|", keep));
        }
    }
}
