using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Omni Manager のプロジェクト共有設定です。
    /// <c>Assets/Omni/Editor/Manager/OmniManagerSettings.asset</c> に保存されます。
    /// </summary>
    public class OmniManagerSettings : ScriptableObject
    {
        internal const string AssetPath = "Assets/Omni/Editor/Manager/OmniManagerSettings.asset";

        // ── Material Paths ───────────────────────────────────

        [Header("マテリアルパス")]
        [Tooltip("現在は Converter の GetOmniOutputPath() ルールが使われます。")]
        public bool UseConverterRule = true;

        // ── Generation ───────────────────────────────────────

        [Header("生成")]
        [Tooltip("元フォルダ階層を維持する")]
        public bool PreserveFolderStructure = true;

        [Tooltip("元ファイル名を維持する")]
        public bool PreserveFileName = true;

        [Tooltip("生成時に既存ファイルを上書きしない")]
        public bool NeverOverwriteExisting = true;

        [Tooltip("ユーザー編集済みアセットを保護する")]
        public bool ProtectUserModifiedAssets = true;

        [Tooltip("生成後に対象を選択する")]
        public bool SelectAfterGenerate = true;

        // ── Scene Scan ───────────────────────────────────────

        [Header("シーンスキャン")]
        [Tooltip("非アクティブオブジェクトを含める")]
        public bool ScanInactiveObjects = true;

        [Tooltip("Prefab Instanceを含める")]
        public bool ScanPrefabInstances = true;

        [Tooltip("Editor Onlyオブジェクトを含める")]
        public bool ScanEditorOnlyObjects = false;

        [Tooltip("Packages内のアセットを含める")]
        public bool ScanPackagesAssets = false;

        [Tooltip("Built-in Resourcesを含める")]
        public bool ScanBuiltInResources = false;

        // ── Validation ───────────────────────────────────────

        [Header("検証")]
        [Tooltip("シーンを開いたときに自動検証する")]
        public bool AutoValidateOnSceneOpen = false;

        [Tooltip("Play Mode開始前に検証する")]
        public bool ValidateBeforePlayMode = false;

        [Tooltip("Build前に検証する")]
        public bool ValidateBeforeBuild = true;

        [Tooltip("警告をConsoleへ出力する")]
        public bool LogWarningsToConsole = true;

        [Tooltip("エラー時にPlay Modeを停止する")]
        public bool StopPlayModeOnError = false;

        // ── Singleton ────────────────────────────────────────

        private static OmniManagerSettings s_Instance;

        public static OmniManagerSettings GetOrCreate()
        {
            if (s_Instance != null) return s_Instance;

            s_Instance = AssetDatabase.LoadAssetAtPath<OmniManagerSettings>(AssetPath);
            if (s_Instance == null)
            {
                s_Instance = CreateInstance<OmniManagerSettings>();
                EnsureDirectoryExists();
                AssetDatabase.CreateAsset(s_Instance, AssetPath);
                AssetDatabase.SaveAssets();
            }

            return s_Instance;
        }

        private static void EnsureDirectoryExists()
        {
            string dir = System.IO.Path.GetDirectoryName(AssetPath);
            if (!System.IO.Directory.Exists(System.IO.Path.GetFullPath(dir)))
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetFullPath(dir));
            }
        }

        public void Save()
        {
            EditorUtility.SetDirty(this);
            AssetDatabase.SaveAssets();
        }
    }
}
