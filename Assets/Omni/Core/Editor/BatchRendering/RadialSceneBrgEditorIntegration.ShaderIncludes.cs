using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Omni.Editor.BatchRendering
{
    public static partial class RadialSceneBrgEditorIntegration
    {
        /// <summary>
        /// entryの入力structがprogram本文に無い場合、HLSLINCLUDEとinclude先から宣言を探し、
        /// instance IDを既に持つことを要求します。include先の宣言は他Shaderと共有されるため、
        /// BRG sidecarのために書き換えません。
        /// </summary>
        private static void RequireIncludedInstanceId(
            BrgShaderIncludeScope includeScope,
            string program,
            string stageName,
            string entry,
            string inputType)
        {
            if (includeScope == null ||
                !includeScope.TryFindStruct(
                    program,
                    inputType,
                    out string body,
                    out string origin))
            {
                int searched = includeScope?.SearchedFileCount ?? 0;
                throw new BuildFailedException(
                    $"BRG {stageName} input struct was not found: {entry}({inputType}). " +
                    $"Searched the program, HLSLINCLUDE blocks and {searched} include file(s).");
            }

            if (body.IndexOf("UNITY_VERTEX_INPUT_INSTANCE_ID", StringComparison.Ordinal) < 0)
            {
                throw new BuildFailedException(
                    $"BRG {stageName} input struct {inputType} for {entry} is declared in " +
                    $"{origin} without UNITY_VERTEX_INPUT_INSTANCE_ID. The shared declaration " +
                    "cannot be rewritten for the BRG sidecar.");
            }
        }

        /// <summary>
        /// BRG Shader変換で、program本文の外にあるstruct宣言を探す範囲です。
        /// HLSLのincludeと同じく、HLSLINCLUDEとprogramの <c>#include</c> を幅優先で辿ります。
        /// </summary>
        /// <remarks>
        /// Radial TerrainLitBasemapGenの <c>Vert(Attributes)</c> は、HLSLINCLUDEから読む
        /// TerrainLitPasses.hlsl の <c>Attributes</c> を使います。以前はprogram本文だけを
        /// 探したため、正しいShaderでも「struct was not found」で変換が止まりました。
        /// HLSLINCLUDEはSubShader単位ではなくShader全体から集めるため、探索範囲は実際の
        /// 可視範囲以上になり得ます。見つけた宣言は書き換えず、instance IDの有無だけを見ます。
        /// </remarks>
        internal sealed class BrgShaderIncludeScope
        {
            private const int MaxIncludeFiles = 64;
            private static readonly Regex s_IncludeBlockPattern = new Regex(
                @"(?s)\bHLSLINCLUDE\b(?<body>.*?)\bENDHLSL\b");
            private static readonly Regex s_IncludePattern = new Regex(
                @"(?m)^\s*#\s*include(?:_with_pragmas)?\s+""(?<path>[^""]+)""");

            private readonly string m_SharedIncludeText;
            private readonly string m_SourceDirectory;
            private readonly Func<string, string> m_ReadFile;

            /// <param name="shaderText">元ShaderLab本文。</param>
            /// <param name="sourcePath">元Shaderのasset path。nullなら相対includeを辿りません。</param>
            /// <param name="readFile">
            /// project基準pathの本文を返す関数。nullならAssets/とPackages/を実ファイルから読みます。
            /// 読めないpathにはnullを返します。
            /// </param>
            internal BrgShaderIncludeScope(
                string shaderText,
                string sourcePath,
                Func<string, string> readFile = null)
            {
                var shared = new System.Text.StringBuilder();
                if (!string.IsNullOrEmpty(shaderText))
                {
                    foreach (Match block in s_IncludeBlockPattern.Matches(shaderText))
                    {
                        shared.AppendLine(block.Groups["body"].Value);
                    }
                }

                m_SharedIncludeText = shared.ToString();
                m_SourceDirectory = GetDirectory(sourcePath);
                m_ReadFile = readFile ?? ReadProjectFile;
            }

            /// <summary>programが直接includeするfileの本文を返します。読めなければnullです。</summary>
            internal string ReadInclude(string includePath)
            {
                string resolved = ResolveIncludePath(includePath, m_SourceDirectory);
                if (string.IsNullOrEmpty(resolved))
                {
                    return null;
                }

                return m_ReadFile(resolved);
            }

            /// <summary>直近の探索で読んだinclude fileの数です。</summary>
            internal int SearchedFileCount { get; private set; }

            /// <summary>structの本文と、見つけた場所を返します。</summary>
            internal bool TryFindStruct(
                string program,
                string typeName,
                out string body,
                out string origin)
            {
                SearchedFileCount = 0;
                string pattern =
                    @"(?s)\bstruct\s+" + Regex.Escape(typeName) + @"\s*\{(?<body>.*?)\};";
                Match shared = Regex.Match(m_SharedIncludeText, pattern);
                if (shared.Success)
                {
                    body = shared.Groups["body"].Value;
                    origin = "HLSLINCLUDE";
                    return true;
                }

                var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var pending = new Queue<string>();
                EnqueueIncludes(m_SharedIncludeText, m_SourceDirectory, visited, pending);
                EnqueueIncludes(program, m_SourceDirectory, visited, pending);
                while (pending.Count > 0 && SearchedFileCount < MaxIncludeFiles)
                {
                    string path = pending.Dequeue();
                    string text = m_ReadFile(path);
                    SearchedFileCount++;
                    if (string.IsNullOrEmpty(text))
                    {
                        continue;
                    }

                    Match declaration = Regex.Match(text, pattern);
                    if (declaration.Success)
                    {
                        body = declaration.Groups["body"].Value;
                        origin = path;
                        return true;
                    }

                    EnqueueIncludes(text, GetDirectory(path), visited, pending);
                }

                body = string.Empty;
                origin = string.Empty;
                return false;
            }

            private static void EnqueueIncludes(
                string text,
                string includingDirectory,
                HashSet<string> visited,
                Queue<string> pending)
            {
                if (string.IsNullOrEmpty(text))
                {
                    return;
                }

                foreach (Match include in s_IncludePattern.Matches(text))
                {
                    string resolved = ResolveIncludePath(
                        include.Groups["path"].Value, includingDirectory);
                    if (!string.IsNullOrEmpty(resolved) && visited.Add(resolved))
                    {
                        pending.Enqueue(resolved);
                    }
                }
            }

            private static string ResolveIncludePath(string includePath, string includingDirectory)
            {
                string normalized = includePath.Replace('\\', '/');
                if (normalized.StartsWith("Assets/", StringComparison.Ordinal) ||
                    normalized.StartsWith("Packages/", StringComparison.Ordinal))
                {
                    return normalized;
                }

                if (string.IsNullOrEmpty(includingDirectory))
                {
                    return null;
                }

                var parts = new List<string>(
                    (includingDirectory + "/" + normalized).Split('/'));
                var resolved = new List<string>(parts.Count);
                foreach (string part in parts)
                {
                    if (part.Length == 0 || part == ".")
                    {
                        continue;
                    }

                    if (part == "..")
                    {
                        if (resolved.Count == 0)
                        {
                            return null;
                        }

                        resolved.RemoveAt(resolved.Count - 1);
                        continue;
                    }

                    resolved.Add(part);
                }

                return string.Join("/", resolved);
            }

            private static string GetDirectory(string path)
            {
                if (string.IsNullOrEmpty(path))
                {
                    return null;
                }

                int separator = path.Replace('\\', '/').LastIndexOf('/');
                if (separator <= 0)
                {
                    return null;
                }

                return path.Substring(0, separator);
            }

            private static string ReadProjectFile(string logicalPath)
            {
                string physicalPath = logicalPath;
                if (logicalPath.StartsWith("Packages/", StringComparison.Ordinal))
                {
                    physicalPath = FileUtil.GetPhysicalPath(logicalPath);
                }

                if (string.IsNullOrEmpty(physicalPath) || !File.Exists(physicalPath))
                {
                    return null;
                }

                return File.ReadAllText(physicalPath);
            }
        }

        /// <summary>1つのRadial Shaderに対するBRG Shaderの生成計画です。</summary>
        private sealed class BrgShaderPlan
        {
            internal BrgShaderPlan(Shader baseShader, string destinationPath, string text)
            {
                BaseShader = baseShader;
                DestinationPath = destinationPath;
                Text = text;
            }

            /// <summary>変換元のRadial Shaderです。</summary>
            internal Shader BaseShader { get; }

            /// <summary>生成先のasset pathです。</summary>
            internal string DestinationPath { get; }

            /// <summary>生成するShaderLab本文です。Shader Graphではnullです。</summary>
            internal string Text { get; }

            /// <summary>Shader Graphなら元Graphをそのままsidecarから参照します。</summary>
            internal bool IsShaderGraph => Text == null;

            /// <summary>この計画を最初に必要とした元Materialです。失敗の帰属に使います。</summary>
            internal Material FirstSource { get; set; }

            /// <summary>書込み・Import後にsidecarが参照するShaderです。</summary>
            internal Shader Result { get; set; }

            /// <summary>このShader用のTerrainLitInput複製のpathです。不要ならnullです。</summary>
            internal string TerrainInputPath { get; set; }

            /// <summary>このShader用のTerrainLitInput複製の本文です。不要ならnullです。</summary>
            internal string TerrainInputText { get; set; }

            /// <summary>BRG用TerrainLitInput複製をincludeする場合trueです。</summary>
            internal bool UsesTerrainInput => TerrainInputPath != null;

            /// <summary>UsePassの参照先としてBRG版を先に生成するRadial Shaderです。</summary>
            internal List<Shader> UsePassTargets { get; } = new List<Shader>();

            /// <summary>UsePassの参照先の計画です。この計画より先に書き込みます。</summary>
            internal List<BrgShaderPlan> Dependencies { get; } = new List<BrgShaderPlan>();

            /// <summary>今回の準備でファイルを書き換えた場合trueです。</summary>
            internal bool Written { get; set; }
        }

        private static readonly Regex s_UsePassPattern = new Regex(
            @"(?m)^(?<prefix>[ \t]*UsePass[ \t]+)""(?<shader>[^""]+)/(?<pass>[^""/]+)""");

        /// <summary>
        /// BRG Shader本文の <c>UsePass "Shader/Pass"</c> を、参照先Radial ShaderのBRG版へ差し替えます。
        /// 元のままでは非DOTS版のPassをBRGが描き、SRP Batcher・instance IDの契約を満たしません。
        /// </summary>
        /// <param name="shaderText">BRG Shaderとして生成中の本文。</param>
        /// <param name="resolveBrgGuid">
        /// Shader名から、BRG版を生成できるRadial ShaderLabのGUIDを返します。変換できない場合は
        /// guidをnullにし、理由を返します。
        /// </param>
        /// <param name="rewritten">差し替え後の本文。</param>
        /// <param name="targetShaderNames">差し替えた参照先Shader名（重複なし）。</param>
        /// <param name="reason">失敗理由。</param>
        internal static bool TryRewriteUsePassTargets(
            string shaderText,
            Func<string, (string guid, string reason)> resolveBrgGuid,
            out string rewritten,
            out List<string> targetShaderNames,
            out string reason)
        {
            rewritten = shaderText;
            targetShaderNames = new List<string>();
            reason = string.Empty;
            if (string.IsNullOrEmpty(shaderText))
            {
                return true;
            }

            var names = new List<string>();
            string failure = null;
            string result = s_UsePassPattern.Replace(shaderText, match =>
            {
                if (failure != null)
                {
                    return match.Value;
                }

                string shaderName = match.Groups["shader"].Value;
                (string guid, string resolveReason) = resolveBrgGuid(shaderName);
                if (string.IsNullOrEmpty(guid))
                {
                    failure = resolveReason;
                    return match.Value;
                }

                if (!names.Contains(shaderName))
                {
                    names.Add(shaderName);
                }

                return match.Groups["prefix"].Value + "\"Omni/Generated/BRG/" + guid + "/" +
                    match.Groups["pass"].Value + "\"";
            });
            if (failure != null)
            {
                reason = failure;
                return false;
            }

            rewritten = result;
            targetShaderNames = names;
            return true;
        }

        /// <summary>UsePassの参照先が、BRG版を生成できるRadial ShaderLabかを判定します。</summary>
        private static (string guid, string reason) ResolveUsePassTarget(string shaderName)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
            {
                return (null, "UsePass target shader was not found: " + shaderName);
            }

            string path = AssetDatabase.GetAssetPath(shader);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return (null,
                    "UsePass target has no ShaderLab source for Scene BRG: " + shaderName);
            }

            if (IsShaderGraphSource(path, File.ReadAllText(path)) ||
                shader.FindPropertyIndex("_RadialGlobal_UseRadialTransform") < 0)
            {
                return (null,
                    "UsePass target is not an Omni Radial ShaderLab shader and cannot be " +
                    "converted for Scene BRG: " + shaderName + " (" + path + ")");
            }

            return (AssetDatabase.AssetPathToGUID(path), null);
        }

        /// <summary>sidecarを作成・更新する1件です。</summary>
        private readonly struct SidecarWorkItem
        {
            internal SidecarWorkItem(
                Material source,
                Shader baseShader,
                string guid,
                BrgShaderPlan plan)
            {
                Source = source;
                BaseShader = baseShader;
                Guid = guid;
                Plan = plan;
            }

            internal Material Source { get; }
            internal Shader BaseShader { get; }
            internal string Guid { get; }
            internal BrgShaderPlan Plan { get; }
        }
    }
}
