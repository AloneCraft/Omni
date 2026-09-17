using UnityEditor;

namespace Omni.Galaxy.Editor{
    /// <summary>
    /// Galaxyのビルダー群が共有する小さなアセット操作です。
    /// </summary>
    internal static class GalaxyAssetUtility{
        /// <summary>Galaxyデモの全生成物が入るルートフォルダ。</summary>
        internal const string RootFolder="Assets/Development/Tests/LegacyScenarios/Galaxy";

        /// <summary>
        /// フォルダが無ければ親をたどって再帰的に作成します。
        /// </summary>
        /// <param name="folderPath">"Assets/..." 形式のフォルダパス。</param>
        internal static void EnsureFolder(string folderPath){
            if(AssetDatabase.IsValidFolder(folderPath)){
                return;
            }

            int lastSeparator=folderPath.LastIndexOf('/');
            string parent=folderPath[..lastSeparator];
            string leaf=folderPath[(lastSeparator+1)..];
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent,leaf);
        }
    }
}
