using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Omni.Converter;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Omni が Project で変えている資産を一覧にします。
    /// </summary>
    /// <remarks>
    /// その場でシェーダーを替えた Material は、記録ではなく、今のシェーダーから見つけます。複製へ置き換えたものは、
    /// 台帳（<see cref="OmniMaterialShaderMappingStore"/>）から読みます。読むだけで、資産も台帳も書き換えません。
    /// </remarks>
    internal static class OmniSwitchRecordAudit
    {
        internal enum RecordKind
        {
            /// <summary>Material 自身のシェーダーの欄を対数用に替えた行です。</summary>
            RewrittenMaterial,
            /// <summary>同梱の Material を Omni の複製へ置き換えた行です。元の Material は書き換えません。</summary>
            BuiltInCopy,
            /// <summary>変換できない Material を診断表示の複製へ置き換えた行です。元の Material は書き換えません。</summary>
            DiagnosticCopy,
        }

        internal enum RecordState
        {
            /// <summary>今も対数版のシェーダーです。</summary>
            StillLogarithmic,
            /// <summary>Omni の複製を使う置き換えです。</summary>
            UsesCopy,
            /// <summary>記録が指す資産が見つかりません。</summary>
            Missing,
        }

        internal enum GitState
        {
            NotChecked,
            Modified,
            Clean,
            Untracked,
            Ignored,
            Unavailable,
        }

        internal sealed class Record
        {
            internal RecordKind Kind;
            internal RecordState State;
            internal UnityEngine.Object Asset;
            internal string AssetPath;
            internal string OriginalShader;
            internal string OmniShader;
            internal GitState Git = GitState.NotChecked;
        }

        internal readonly struct Summary
        {
            internal Summary(int total, int stillLogarithmic, int usesCopy, int other)
            {
                Total = total;
                StillLogarithmic = stillLogarithmic;
                UsesCopy = usesCopy;
                Other = other;
            }

            internal int Total { get; }
            internal int StillLogarithmic { get; }
            internal int UsesCopy { get; }
            /// <summary>資産が見つからない行です。</summary>
            internal int Other { get; }
        }

        /// <summary>複製を使う行の今の状態を決めます。複製が無ければ「見つからない」です。</summary>
        internal static RecordState ClassifyCopy(object managedMaterial) =>
            managedMaterial == null ? RecordState.Missing : RecordState.UsesCopy;

        internal static Summary Summarize(IEnumerable<RecordState> states)
        {
            int total = 0, logarithmic = 0, copy = 0, other = 0;
            foreach (RecordState state in states)
            {
                total++;
                switch (state)
                {
                    case RecordState.StillLogarithmic: logarithmic++; break;
                    case RecordState.UsesCopy: copy++; break;
                    default: other++; break;
                }
            }
            return new Summary(total, logarithmic, copy, other);
        }

        /// <summary>対数用シェーダーを使っている Material と、台帳にある複製を集めます。</summary>
        internal static List<Record> Read()
        {
            var records = new List<Record>();
            foreach (Material material in OmniMaterialShaderField.FindCandidates())
            {
                if (!OmniMaterialShaderSwitchService.TryGetAppliedShaderMapping(material, out Shader original, out Shader omni)) continue;
                records.Add(new Record
                {
                    Kind = RecordKind.RewrittenMaterial,
                    State = RecordState.StillLogarithmic,
                    Asset = material,
                    AssetPath = AssetDatabase.GetAssetPath(material),
                    OriginalShader = ShaderName(original),
                    OmniShader = ShaderName(omni),
                });
            }

            OmniMaterialShaderMappingStore store =
                AssetDatabase.LoadAssetAtPath<OmniMaterialShaderMappingStore>(OmniGeneratedAssetPaths.MaterialMappingPath);
            if (store == null) return records;

            foreach (OmniMaterialShaderMappingStore.BuiltInReplacement entry in store.BuiltInReplacements)
                records.Add(CopyRecord(RecordKind.BuiltInCopy, entry.OriginalMaterial, entry.ManagedMaterial, entry.OriginalShader, entry.OmniShader));
            foreach (OmniMaterialShaderMappingStore.DiagnosticReplacement entry in store.DiagnosticReplacements)
                records.Add(CopyRecord(RecordKind.DiagnosticCopy, entry.OriginalMaterial, entry.ManagedMaterial, entry.OriginalShader, entry.DiagnosticShader));
            return records;
        }

        private static Record CopyRecord(RecordKind kind, Material original, Material managed, Shader originalShader, Shader omniShader) => new Record
        {
            Kind = kind,
            State = ClassifyCopy(managed != null ? managed : null),
            Asset = (UnityEngine.Object)original ?? managed,
            // Git で確かめるのは、Omni が作った複製です。元の Material は書き換えません。
            AssetPath = managed != null ? AssetDatabase.GetAssetPath(managed) : string.Empty,
            OriginalShader = ShaderName(originalShader),
            OmniShader = ShaderName(omniShader),
        };

        private static string ShaderName(Shader shader) => shader != null ? shader.name : "—";

        /// <summary>
        /// 行の資産を Git で照合します。利用者が一覧を開いたときだけ呼びます。
        /// Git が無い、またはリポジトリの外なら、すべて「調べられない」にします。
        /// </summary>
        internal static void CheckGit(IReadOnlyList<Record> records)
        {
            string root = Directory.GetParent(Application.dataPath).FullName;
            var paths = records.Where(r => !string.IsNullOrEmpty(r.AssetPath)).Select(r => r.AssetPath)
                .Distinct(StringComparer.Ordinal).ToArray();
            foreach (Record record in records)
                record.Git = string.IsNullOrEmpty(record.AssetPath) ? GitState.Unavailable : GitState.Clean;
            if (paths.Length == 0) return;

            if (!TryRunGit(root, "rev-parse --is-inside-work-tree", out _) ||
                !TryRunGit(root, "status --porcelain=v1 --ignored --untracked-files=all -- " +
                    string.Join(" ", paths.Select(Quote)), out string status))
            {
                foreach (Record record in records) record.Git = GitState.Unavailable;
                return;
            }

            Dictionary<string, GitState> states = ParsePorcelain(status);
            foreach (Record record in records)
            {
                if (string.IsNullOrEmpty(record.AssetPath)) continue;
                record.Git = states.TryGetValue(record.AssetPath, out GitState state) ? state : GitState.Clean;
            }
        }

        /// <summary><c>git status --porcelain=v1 --ignored</c> の出力を、パスごとの状態にします。</summary>
        internal static Dictionary<string, GitState> ParsePorcelain(string output)
        {
            var result = new Dictionary<string, GitState>(StringComparer.Ordinal);
            foreach (string raw in (output ?? string.Empty).Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length < 4) continue;
                string code = line.Substring(0, 2);
                string path = line.Substring(3);
                int arrow = path.IndexOf(" -> ", StringComparison.Ordinal);
                if (arrow >= 0) path = path.Substring(arrow + 4);
                path = path.Trim('"');
                result[path] = code == "!!" ? GitState.Ignored
                    : code == "??" ? GitState.Untracked
                    : GitState.Modified;
            }
            return result;
        }

        private static string Quote(string path) => "\"" + path.Replace("\"", "\\\"") + "\"";

        private static bool TryRunGit(string root, string arguments, out string output)
        {
            output = null;
            try
            {
                var start = new ProcessStartInfo("git", "-c core.quotepath=false " + arguments)
                {
                    WorkingDirectory = root,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                };
                using (Process process = Process.Start(start))
                {
                    if (process == null) return false;
                    var read = process.StandardOutput.ReadToEndAsync();
                    process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(10000))
                    {
                        try { process.Kill(); } catch (InvalidOperationException) { }
                        return false;
                    }
                    output = read.Result;
                    return process.ExitCode == 0;
                }
            }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception || error is InvalidOperationException ||
                error is IOException)
            {
                return false;
            }
        }

        internal static string KindLabel(RecordKind kind)
        {
            switch (kind)
            {
                case RecordKind.RewrittenMaterial: return OmniL10n.Tr("Material rewritten");
                case RecordKind.BuiltInCopy: return OmniL10n.Tr("Replaced with an Omni copy");
                default: return OmniL10n.Tr("Replaced with a diagnostic copy");
            }
        }

        internal static string StateLabel(RecordState state)
        {
            switch (state)
            {
                case RecordState.StillLogarithmic: return OmniL10n.Tr("Still logarithmic");
                case RecordState.UsesCopy: return OmniL10n.Tr("Uses the Omni copy");
                default: return OmniL10n.Tr("Asset not found");
            }
        }

        internal static string GitLabel(GitState state)
        {
            switch (state)
            {
                case GitState.Modified: return OmniL10n.Tr("Uncommitted changes");
                case GitState.Clean: return OmniL10n.Tr("No changes");
                case GitState.Untracked: return OmniL10n.Tr("Not added to Git");
                case GitState.Ignored: return OmniL10n.Tr("Ignored by Git");
                case GitState.Unavailable: return OmniL10n.Tr("Cannot check");
                default: return OmniL10n.Tr("Not checked");
            }
        }
    }
}
