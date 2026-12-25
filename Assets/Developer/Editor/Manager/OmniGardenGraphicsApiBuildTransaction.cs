#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Performance
{
    /// <summary>
    /// Garden Buildを別Editor起動でDX12固定するため、元設定の退避と復元を管理します。
    /// </summary>
    internal static class OmniGardenGraphicsApiBuildTransaction
    {
        private const string StateFileName = "GardenGraphicsApis.json";
        private const string WindowsEntryPattern =
            @"(?m)^  - m_BuildTarget: WindowsStandaloneSupport\r?\n" +
            @"    m_APIs: [^\r\n]*\r?\n" +
            @"    m_Automatic: [^\r\n]*\r?\n";
        private const string GraphicsApiSectionEnd =
            "  m_DefaultShaderChunkSizeInMB:";
        private static readonly BuildTarget Target = BuildTarget.StandaloneWindows64;

        [Serializable]
        private sealed class State
        {
            public string windowsEntry;
        }

        private static string ProjectSettingsPath
        {
            get
            {
                string projectRoot =
                    Directory.GetParent(Application.dataPath)?.FullName ??
                    Application.dataPath;
                return Path.Combine(projectRoot, "ProjectSettings", "ProjectSettings.asset");
            }
        }

        internal static string StatePath
        {
            get
            {
                string projectRoot =
                    Directory.GetParent(Application.dataPath)?.FullName ??
                    Application.dataPath;
                return Path.Combine(
                    projectRoot,
                    "Temp",
                    "OmniPerformance",
                    StateFileName);
            }
        }

        internal static void Prepare()
        {
            if (!File.Exists(StatePath))
            {
                var state = new State
                {
                    windowsEntry = CaptureWindowsGraphicsApiEntry(
                        File.ReadAllText(ProjectSettingsPath))
                };
                Directory.CreateDirectory(Path.GetDirectoryName(StatePath));
                File.WriteAllText(StatePath, JsonUtility.ToJson(state));
            }

            PlayerSettings.SetUseDefaultGraphicsAPIs(Target, false);
            PlayerSettings.SetGraphicsAPIs(
                Target,
                new[] { GraphicsDeviceType.Direct3D12 });
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        internal static bool IsCurrentSettingDx12Only()
        {
            GraphicsDeviceType[] apis = PlayerSettings.GetGraphicsAPIs(Target);
            return !PlayerSettings.GetUseDefaultGraphicsAPIs(Target) &&
                   apis != null &&
                   apis.Length == 1 &&
                   apis[0] == GraphicsDeviceType.Direct3D12;
        }

        internal static void Restore()
        {
            if (!File.Exists(StatePath))
            {
                return;
            }

            State state = JsonUtility.FromJson<State>(File.ReadAllText(StatePath));
            if (state == null)
            {
                throw new InvalidOperationException(
                    "Garden Graphics API backup is invalid.");
            }

            string settingsText = RestoreWindowsGraphicsApiEntry(
                File.ReadAllText(ProjectSettingsPath),
                state.windowsEntry);

            File.WriteAllText(
                ProjectSettingsPath,
                settingsText,
                new UTF8Encoding(false));
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            File.Delete(StatePath);
        }

        /// <summary>ProjectSettings内のWindows専用Graphics API設定を取得します。</summary>
        internal static string CaptureWindowsGraphicsApiEntry(string settingsText)
        {
            if (settingsText == null)
            {
                throw new ArgumentNullException(nameof(settingsText));
            }

            return Regex.Match(settingsText, WindowsEntryPattern).Value;
        }

        /// <summary>一時設定を除去し、退避したWindows設定を正確に復元します。</summary>
        internal static string RestoreWindowsGraphicsApiEntry(
            string settingsText,
            string originalWindowsEntry)
        {
            if (settingsText == null)
            {
                throw new ArgumentNullException(nameof(settingsText));
            }

            string restored = Regex.Replace(
                settingsText,
                WindowsEntryPattern,
                string.Empty);
            if (string.IsNullOrEmpty(originalWindowsEntry))
            {
                return restored;
            }

            int insertIndex = restored.IndexOf(
                GraphicsApiSectionEnd,
                StringComparison.Ordinal);
            if (insertIndex < 0)
            {
                throw new InvalidOperationException(
                    "PlayerSettings Graphics API section was not found.");
            }

            return restored.Insert(insertIndex, originalWindowsEntry);
        }
    }
}
#endif
