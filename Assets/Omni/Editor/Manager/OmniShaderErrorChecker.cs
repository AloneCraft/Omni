using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// <c>Assets/Omni/Generated/</c> 配下の生成シェーダーを走査し、コンパイルエラーを検出します。
    /// <para>
    /// 生成物が壊れたときの最も分かりやすい症状は「マテリアルがマゼンタになる」ことですが、
    /// 変換対象が SRP パッケージ全体（URP だけで 20 シェーダー）に広がると、
    /// 4 シーンを目視で確認する運用では取りこぼします。ここでコード側から確実に検出します。
    /// </para>
    /// <para>
    /// 逆に「コンパイルは通るがレンダーステートが欠落して静かに見た目が壊れる」類の破綻は
    /// 原理的にここでは検出できません。それは <see cref="OmniShaderGenerator"/> が
    /// 原文を複製する方式を採ることで、そもそも発生させない設計になっています。
    /// </para>
    /// </summary>
    public static class OmniShaderErrorChecker
    {
        private const string GeneratedRoot = "Assets/Omni/Generated";

        /// <summary>1 シェーダー分の検出結果です。</summary>
        public readonly struct ShaderError
        {
            public readonly string AssetPath;
            public readonly string Message;
            public readonly int Line;

            public ShaderError(string assetPath, string message, int line)
            {
                AssetPath = assetPath;
                Message = message;
                Line = line;
            }

            public override string ToString() =>
                Line > 0 ? $"{AssetPath}({Line}): {Message}" : $"{AssetPath}: {Message}";
        }

        [MenuItem("Tools/Omni/Check Generated Shader Errors")]
        public static void RunAndLog()
        {
            List<ShaderError> errors = CollectErrors();
            if (errors.Count == 0)
            {
                Debug.Log("[OmniShaderErrorChecker] 生成シェーダーにコンパイルエラーはありません。");
                return;
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"[OmniShaderErrorChecker] {errors.Count} 件のシェーダーコンパイルエラー");
            foreach (ShaderError e in errors)
            {
                sb.AppendLine("  " + e);
            }
            Debug.LogError(sb.ToString());
        }

        /// <summary>
        /// 生成済みシェーダーを全走査し、コンパイルエラーを持つものを返します。
        /// </summary>
        public static List<ShaderError> CollectErrors()
        {
            var errors = new List<ShaderError>();

            if (!AssetDatabase.IsValidFolder(GeneratedRoot))
                return errors;

            string[] guids = AssetDatabase.FindAssets("t:Shader", new[] { GeneratedRoot });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
                if (shader == null)
                {
                    errors.Add(new ShaderError(path, "シェーダーとして読み込めません（インポート失敗）", 0));
                    continue;
                }

                if (!ShaderUtil.ShaderHasError(shader))
                    continue;

                ShaderMessage[] messages = ShaderUtil.GetShaderMessages(shader);
                bool added = false;
                for (int j = 0; j < messages.Length; j++)
                {
                    if (messages[j].severity != ShaderCompilerMessageSeverity.Error)
                        continue;

                    errors.Add(new ShaderError(path, messages[j].message, messages[j].line));
                    added = true;
                }

                if (!added)
                {
                    errors.Add(new ShaderError(path, "コンパイルエラーあり（詳細メッセージなし）", 0));
                }
            }

            return errors;
        }

        /// <summary>
        /// 検出結果を <see cref="OmniIssue"/> へ変換して <paramref name="issues"/> へ足します。
        /// <see cref="OmniValidator"/> から呼ばれます。
        /// </summary>
        public static void AppendIssues(List<OmniIssue> issues)
        {
            foreach (ShaderError error in CollectErrors())
            {
                issues.Add(new OmniIssue
                {
                    Severity = IssueSeverity.Error,
                    Category = IssueCategory.Shader,
                    Description = $"生成シェーダーのコンパイルエラー: {error}",
                    RecommendedFix =
                        "Omni Manager「シェーダー」タブで再生成してください。" +
                        "解消しない場合は元シェーダーの構造が想定と異なる可能性があります。",
                    TargetAssetPath = error.AssetPath,
                    IsFixable = false,
                });
            }
        }
    }
}
