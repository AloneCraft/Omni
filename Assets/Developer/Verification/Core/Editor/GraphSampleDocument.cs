using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Shader Graph の見本の文書。正本は Markdown（<see cref="GraphSamplePaths.DocumentMarkdown"/>）で、読みやすい1枚の HTML
    /// （<see cref="GraphSamplePaths.DocumentHtml"/>）を <see cref="OmniMarkdownHtml"/> で生成します。HTML はコミットし、
    /// 見本の Scene の操作「文書を開く」から既定のブラウザで開きます（Markdown の方が新しければ開く前に作り直す）。
    /// 製品のコードは Window/Omni などのメニューを登録しないので、メニューはありません（OmniEditorPolicyTests）。
    /// HTML だけを作り直すときは、自動化コマンド build-shader-graph-samples-document を使います。
    /// </summary>
    public static class GraphSampleDocument
    {
        [OmniVerificationSceneAction(GraphSamplePaths.SceneFolderRelative + "/", "文書を開く", Order = -10,
            Tooltip = "Shader Graph の見本の文書（深度の制限、作り方、変換の確かめ方）をブラウザで開きます。")]
        private static string OpenAction(string scenePath) => Open();

        /// <summary>文書を（必要なら作り直してから）既定のブラウザで開きます。</summary>
        public static string Open()
        {
            string html = Path.GetFullPath(GraphSamplePaths.DocumentHtml);
            if (!File.Exists(html) || File.GetLastWriteTimeUtc(GraphSamplePaths.DocumentMarkdown) > File.GetLastWriteTimeUtc(html)) Build();
            Application.OpenURL(new Uri(html).AbsoluteUri);
            return "文書を開きました: " + GraphSamplePaths.DocumentHtml;
        }

        /// <summary>Markdown から HTML を作り直します（内容が同じなら書きません）。</summary>
        public static string Build()
        {
            string html = Render();
            string path = GraphSamplePaths.DocumentHtml;
            if (File.Exists(path) && File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n") == html) return "文書は最新です: " + path;
            File.WriteAllText(path, html, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(path);
            return "文書を作り直しました: " + path;
        }

        /// <summary>Markdown の正本から生成した HTML（テストが、コミットした HTML と一致するかを確かめます）。</summary>
        public static string Render()
        {
            string markdown = File.ReadAllText(GraphSamplePaths.DocumentMarkdown, Encoding.UTF8);
            return OmniMarkdownHtml.Convert(markdown, "Shader Graph の見本");
        }
    }
}
