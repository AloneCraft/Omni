using System;
using System.Collections.Generic;
using Omni.Localization;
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
                Debug.Log(OmniL10n.Tr(
                    "[OmniShaderErrorChecker] No compile errors in generated shaders."));
                return;
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(OmniL10n.Tr(
                "[OmniShaderErrorChecker] {0} shader compile error(s)", errors.Count));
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

            HashSet<string> referencedShaderGraphs = CollectReferencedShaderGraphs();
            string[] guids = AssetDatabase.FindAssets("t:Shader", new[] { GeneratedRoot });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (OmniSrpShaderBatchGenerator.IsUnreferencedGeneratedCopyOfExcludedHelper(path))
                    continue;

                // ShaderGraph は生成物のうち実際に材質が参照するものだけを検査する。
                // 古いテンプレートや過去の生成物が残っていても、現在の描画経路の
                // エラーとして誤検出しないためです。
                if (path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase) &&
                    !referencedShaderGraphs.Contains(path))
                {
                    continue;
                }
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
                if (shader == null)
                {
                    errors.Add(new ShaderError(
                        path, OmniL10n.Tr("Could not load as a shader (import failed)"), 0));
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
                    errors.Add(new ShaderError(
                        path, OmniL10n.Tr("Has a compile error (no detailed message)"), 0));
                }
            }

            return errors;
        }

        /// <summary>
        /// プロジェクト内の材質が実際に参照している生成 ShaderGraph のパスを集めます。
        /// </summary>
        private static HashSet<string> CollectReferencedShaderGraphs()
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] materialGuids = AssetDatabase.FindAssets("t:Material", new[] { "Assets" });
            for (int i = 0; i < materialGuids.Length; i++)
            {
                string materialPath = AssetDatabase.GUIDToAssetPath(materialGuids[i]);
                // ShaderGraph 内部のPreview Materialも t:Material で列挙されるが、
                // それはグラフ自身が保持する編集用subassetであり、シーンが使う材質ではない。
                // これを含めると、古いテンプレートGraphが自分自身を「参照済み」と誤判定する。
                if (materialPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                    continue;
                Material material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
                if (material == null || material.shader == null)
                    continue;

                string shaderPath = AssetDatabase.GetAssetPath(material.shader);
                if (!string.IsNullOrEmpty(shaderPath) &&
                    shaderPath.StartsWith(GeneratedRoot + "/", StringComparison.OrdinalIgnoreCase) &&
                    shaderPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                {
                    paths.Add(shaderPath);
                }
            }

            return paths;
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
                    Description = OmniL10n.Tr("Compile error in generated shader: {0}", error),
                    RecommendedFix = OmniL10n.Tr(
                        "Regenerate it in Omni Manager's \"Shaders\" tab. If that doesn't resolve it, " +
                        "the source shader's structure may differ from what is expected."),
                    TargetAssetPath = error.AssetPath,
                    IsFixable = false,
                });
            }
        }
    }
}
