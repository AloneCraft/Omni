using System.IO;
using Omni.Core;
using Omni.Localization;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.Editor.State
{
    /// <summary>
    /// 選ばれた Scale 精度構成を生成コードへ書き出し、再コンパイルさせます。
    /// </summary>
    internal static class LogicalPrecisionApplier
    {
        /// <summary>
        /// 生成済みコードの構成が、現在編集中の設定と食い違っていればtrueです。
        /// </summary>
        internal static bool HasPendingChange(int totalBits, int fractionalBits)
        {
            return totalBits != LogicalPrecision.TotalBits || fractionalBits != LogicalPrecision.FractionalBits;
        }

        /// <summary>
        /// 構成の適用を予約します。妥当でない構成、未保存シーンの保存を断られた場合、
        /// 実際に書き換えるものが無い場合はfalseを返します。
        /// <para>
        /// trueは「予約した」という意味で、生成と再コンパイルは次のエディタ更新で走ります
        /// （IMGUIの描画中にインポートを走らせられないため）。
        /// </para>
        /// </summary>
        internal static bool Apply(int totalBits, int fractionalBits, bool interactive)
        {
            if (LogicalPrecisionValidation.Validate(totalBits, fractionalBits, out string message)
                == LogicalPrecisionSeverity.Error)
            {
                if (interactive)
                {
                EditorUtility.DisplayDialog("Omni", message, "OK");
                }

                return false;
            }

            if (!HasPendingChange(totalBits, fractionalBits))
            {
                return false;
            }

            // 適用すると再コンパイルが走りシーンがリロードされる。
            // 未保存の変更はそこで失われるので、先に保存させる。
            if (interactive && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return false;
            }

            // 書き込みと再インポートは IMGUI の描画中に行わない。
            // このメソッドは SettingsProvider の guiHandler から呼ばれるため、
            // その場で AssetDatabase.Refresh() を呼んでもインポートは走らず、
            // 「ファイルだけ書き換わって再コンパイルされない」状態になる
            // （実際に反映されるのは、後で Unity がフォーカス変化を機に
            // 通常のオートリフレッシュを回したとき＝ユーザーには無反応に見える）。
            EditorApplication.delayCall += () => ImportAndCompile(totalBits, fractionalBits);
            return true;
        }

        /// <summary>
        /// 生成コードを書き出し、確実に再インポート・再コンパイルさせます。
        /// IMGUI の描画が終わってから呼ばれる前提です。
        /// </summary>
        private static void ImportAndCompile(int totalBits, int fractionalBits)
        {
            WriteGeneratedFiles(totalBits, fractionalBits);

            // Refresh のタイムスタンプ走査任せにせず、対象を名指しで再インポートする。
            AssetDatabase.ImportAsset(
                LogicalPrecisionCodeGenerator.ConfigFilePath, ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(
                LogicalPrecisionCodeGenerator.LimbsFilePath, ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(
                LogicalPrecisionCodeGenerator.MathConstantsFilePath, ImportAssetOptions.ForceUpdate);
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);

            // Auto Refresh が切られている環境でも確実にコンパイルさせる。
            CompilationPipeline.RequestScriptCompilation();
        }

        /// <summary>
        /// 生成対象のファイルを書き出します（<see cref="AssetDatabase.Refresh"/>は呼びません）。
        /// </summary>
        internal static void WriteGeneratedFiles(int totalBits, int fractionalBits)
        {
            WriteIfChanged(
                LogicalPrecisionCodeGenerator.ConfigFilePath,
                LogicalPrecisionCodeGenerator.GenerateConfig(totalBits, fractionalBits));

            WriteIfChanged(
                LogicalPrecisionCodeGenerator.LimbsFilePath,
                LogicalPrecisionCodeGenerator.GenerateLimbs(totalBits));

            WriteIfChanged(
                LogicalPrecisionCodeGenerator.MathConstantsFilePath,
                LogicalPrecisionCodeGenerator.GenerateMathConstants(totalBits, fractionalBits));
        }

        /// <summary>
        /// 生成コードを現在コンパイルされている構成で作り直します。
        /// 生成器を直したときに、コミット済みの生成物を追随させるための入口です
        /// （<c>-executeMethod</c> からも呼べます）。
        /// </summary>
        internal static void RegenerateFromCompiledConfig()
        {
            ImportAndCompile(LogicalPrecision.TotalBits, LogicalPrecision.FractionalBits);
            Debug.Log(OmniL10n.Tr(
                "[Omni] Regenerated the Logical precision generated code ({0} bit / {1} bit fractional).",
                LogicalPrecision.TotalBits, LogicalPrecision.FractionalBits));
        }

        /// <summary>
        /// 生成コードを現在コンパイルされている構成で書き出します（Refreshはしません）。
        /// <c>-executeMethod</c> から呼ぶための入口です。バッチ中に
        /// <see cref="AssetDatabase.Refresh"/> を呼ぶと再コンパイルで処理が打ち切られるため、
        /// 書き出しだけを行います。
        /// </summary>
        public static void WriteGeneratedFilesFromCompiledConfig()
        {
            WriteGeneratedFiles(LogicalPrecision.TotalBits, LogicalPrecision.FractionalBits);
            Debug.Log(OmniL10n.Tr(
                "[Omni] Regenerated the Logical precision generated code ({0} bit / {1} bit fractional).",
                LogicalPrecision.TotalBits, LogicalPrecision.FractionalBits));
        }

        private static void WriteIfChanged(string assetPath, string content)
        {
            string fullPath = Path.GetFullPath(assetPath);
            if (File.Exists(fullPath) && File.ReadAllText(fullPath) == content)
            {
                return;
            }

            File.WriteAllText(fullPath, content);
        }
    }
}
