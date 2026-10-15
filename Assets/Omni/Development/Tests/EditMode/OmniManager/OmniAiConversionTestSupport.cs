using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Omni.Converter;
using Omni.Editor.Manager.AiConversion;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// AI 変換依頼のコーディネータ・見張りのテスト用の環境です。判定・生成・コンパイル・AssetDatabase を使わず、
    /// 一時フォルダ（テスト用のプロジェクトの根）のファイルと、差し替えた判定関数で動かします。
    /// </summary>
    internal sealed class FakeAiEnvironment : IOmniAiConversionEnvironment
    {
        public readonly string Root;
        public readonly HashSet<string> Owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> Outputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, (string Source, string Output)> Confirmed =
            new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Approved = new HashSet<string>(StringComparer.Ordinal);
        public readonly List<string> Imported = new List<string>();
        public readonly List<string> Trashed = new List<string>();
        public readonly List<Action> Updates = new List<Action>();

        public Func<string, OmniJudgeReport> PreJudgeFunc;
        public Func<string, OmniJudgeReport> JudgeFunc;
        public bool CancelJudge;

        /// <summary>判定の最初に呼ぶ（判定の途中でファイルが変わる状況を作る）。</summary>
        public Action OnJudge;
        public bool ThrowInPreJudge;
        public bool CanRun = true;
        public bool Active = true;
        public double Time;

        public int PreJudgeCalls;
        public int JudgeCalls;
        public int SourceFingerprintCalls;
        public int OwnedChecks;

        public FakeAiEnvironment(string root)
        {
            Root = root;
        }

        // ── ファイル ────────────────────────────────────────

        public string Full(string rel) => Path.Combine(Root, rel.Replace('/', Path.DirectorySeparatorChar));

        public void WriteFile(string rel, string text)
        {
            string full = Full(rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllText(full, text, new UTF8Encoding(false));
        }

        public void SetWriteTime(string rel, DateTime utc) => File.SetLastWriteTimeUtc(Full(rel), utc);

        // ── IOmniAiConversionEnvironment ────────────────────

        public bool IsUserOwnedCustom(string assetPath)
        {
            OwnedChecks++;
            return Owned.Contains(assetPath);
        }

        public string GuidOf(string assetPath)
        {
            using (MD5 md5 = MD5.Create())
            {
                byte[] hash = md5.ComputeHash(Encoding.UTF8.GetBytes(assetPath.ToLowerInvariant()));
                var builder = new StringBuilder(32);
                foreach (byte b in hash) builder.Append(b.ToString("x2"));
                return builder.ToString();
            }
        }

        public string PathOfGuid(string guid)
        {
            foreach (string path in Owned)
            {
                if (GuidOf(path) == guid) return path;
            }

            return string.Empty;
        }

        public bool TryComputeSourceFingerprint(string assetPath, out string fingerprint)
        {
            SourceFingerprintCalls++;
            string text = ReadText(assetPath);
            fingerprint = text == null ? null : OmniAiConversionStore.Sha256Hex(Encoding.UTF8.GetBytes(text));
            return fingerprint != null;
        }

        public bool TryComputeOutputFingerprint(string assetPath, out string fingerprint)
        {
            return Outputs.TryGetValue(assetPath, out fingerprint) && !string.IsNullOrEmpty(fingerprint);
        }

        public OmniJudgeReport PreJudge(string assetPath)
        {
            PreJudgeCalls++;
            if (ThrowInPreJudge) throw new InvalidOperationException("boom");
            OmniJudgeReport report = PreJudgeFunc != null ? PreJudgeFunc(assetPath) : PreFail(assetPath);
            return Stamp(assetPath, report, withOutput: false);
        }

        public OmniJudgeReport Judge(string assetPath, OmniAiJudgeRun run)
        {
            JudgeCalls++;
            OnJudge?.Invoke();
            if (CancelJudge || (run.IsCancelled != null && run.IsCancelled()))
            {
                run.Cancelled = true;
                return null;
            }

            OmniJudgeReport report = JudgeFunc != null ? JudgeFunc(assetPath) : FullPass(assetPath);
            return Stamp(assetPath, report, withOutput: true);
        }

        public OmniCustomShaderConversionConfirmations.State GetConfirmation(
            string assetPath, string currentSourceFingerprint, string currentOutputFingerprint)
        {
            if (!Confirmed.TryGetValue(assetPath, out (string Source, string Output) entry))
                return OmniCustomShaderConversionConfirmations.State.None;
            bool sourceOk = string.Equals(entry.Source, currentSourceFingerprint, StringComparison.OrdinalIgnoreCase);
            bool outputOk = string.IsNullOrEmpty(entry.Output) || string.IsNullOrEmpty(currentOutputFingerprint) ||
                string.Equals(entry.Output, currentOutputFingerprint, StringComparison.OrdinalIgnoreCase);
            return sourceOk && outputOk
                ? OmniCustomShaderConversionConfirmations.State.Confirmed
                : OmniCustomShaderConversionConfirmations.State.Changed;
        }

        public bool Confirm(string assetPath, string kind, string sourceFingerprint, string outputFingerprint)
        {
            Confirmed[assetPath] = (sourceFingerprint, outputFingerprint ?? string.Empty);
            return true;
        }

        public bool Unconfirm(string assetPath) => Confirmed.Remove(assetPath);

        public bool ApproveSilentHit(string assetPath, string kind, string hitFingerprint) => Approved.Add(hitFingerprint);

        public bool RevokeSilentHit(string assetPath, string hitFingerprint) => Approved.Remove(hitFingerprint);

        public string ReadText(string assetPath)
        {
            string full = Full(assetPath);
            return File.Exists(full) ? File.ReadAllText(full) : null;
        }

        public DateTime? LastWriteUtc(string assetPath)
        {
            string full = Full(assetPath);
            return File.Exists(full) ? File.GetLastWriteTimeUtc(full) : (DateTime?)null;
        }

        public readonly Dictionary<string, List<string>> ClosureFiles = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        public void CollectOwnedFiles(string assetPath, bool isGraph, List<string> files)
        {
            files.Add(assetPath);
            if (ClosureFiles.TryGetValue(assetPath, out List<string> extra)) files.AddRange(extra);
        }

        public string GetShaderName(string assetPath) => "Custom/" + Path.GetFileNameWithoutExtension(assetPath);

        public void DetectVersions(out string unityVersion, out string urpVersion)
        {
            unityVersion = "6000.6.4f1";
            urpVersion = "17.6.0";
        }

        public string BuildGraphSummary(string assetPath) => "- ノードの種類と数: ExampleNode ×1";

        public bool MoveToTrash(string assetPath)
        {
            Trashed.Add(assetPath);
            string full = Full(assetPath);
            if (File.Exists(full)) File.Delete(full);
            return true;
        }

        public void ImportAsset(string assetPath) => Imported.Add(assetPath);

        public bool CanRunHeavyWork => CanRun;

        public bool IsApplicationActive => Active;

        public void AddUpdate(Action callback)
        {
            if (!Updates.Contains(callback)) Updates.Add(callback);
        }

        public void RemoveUpdate(Action callback) => Updates.Remove(callback);

        public double Now => Time;

        // ── 判定結果の作り方 ────────────────────────────────

        private OmniJudgeReport Stamp(string assetPath, OmniJudgeReport report, bool withOutput)
        {
            if (report == null) return null;
            report.source = assetPath;
            if (string.IsNullOrEmpty(report.sourceFingerprint) && TryComputeSourceFingerprint(assetPath, out string source))
                report.sourceFingerprint = source;
            if (withOutput && string.IsNullOrEmpty(report.outputFingerprint) && Outputs.TryGetValue(assetPath, out string output))
                report.outputFingerprint = output;
            return report;
        }

        public static OmniJudgeReport PreFail(string assetPath)
        {
            var report = new OmniJudgeReport { kind = OmniJudgeReport.KindShaderLab, passed = false };
            report.stages.Add(new OmniJudgeStage { id = "J1", ok = true, detail = "ok" });
            report.stages.Add(new OmniJudgeStage { id = "J2", ok = false, detail = "Pass \"Forward\": Injection skipped\nmore detail" });
            report.firstFailure = "J2: Pass \"Forward\": Injection skipped";
            return report;
        }

        /// <summary>J1〜J6 がすべて成功した完全な合格。</summary>
        public static OmniJudgeReport FullPass(string assetPath)
        {
            var report = new OmniJudgeReport { kind = OmniJudgeReport.KindShaderLab, passed = true };
            for (int i = 1; i <= 6; i++) report.stages.Add(new OmniJudgeStage { id = "J" + i, ok = true, detail = "ok" });
            return report;
        }

        /// <summary>J1〜J3 だけの事前判定の合格（生成もコンパイルもしていない）。</summary>
        public static OmniJudgeReport PrePass(string assetPath)
        {
            var report = new OmniJudgeReport { kind = OmniJudgeReport.KindShaderLab, passed = true };
            for (int i = 1; i <= 3; i++) report.stages.Add(new OmniJudgeStage { id = "J" + i, ok = true, detail = "ok" });
            return report;
        }

        /// <summary>コンパイルを飛ばした合格（J6 が「未検査」）。</summary>
        public static OmniJudgeReport SkippedCompilePass(string assetPath)
        {
            OmniJudgeReport report = FullPass(assetPath);
            report.stages[5].detail = "未検査（SkipCompile）。この結果は『変換済み』として見せてはいけません。";
            return report;
        }

        public static OmniJudgeReport Fail(string stage, string detail)
        {
            var report = new OmniJudgeReport { kind = OmniJudgeReport.KindShaderLab, passed = false };
            report.stages.Add(new OmniJudgeStage { id = stage, ok = false, detail = detail });
            report.firstFailure = stage + ": " + detail;
            return report;
        }
    }

    /// <summary>テスト用の一時プロジェクト根と、結果 JSON の組み立てです。</summary>
    internal sealed class AiTestProject : IDisposable
    {
        public readonly string Root;
        public readonly FakeAiEnvironment Env;
        public readonly OmniAiConversionStore Store;
        public readonly OmniAiConversionCoordinator Coordinator;

        public const string ShaderPath = "Assets/Custom/Water.shader";
        public const string IncludePath = "Assets/Custom/Water.hlsl";

        public AiTestProject()
        {
            Root = Path.Combine(Path.GetTempPath(), "OmniAiTest_" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            Env = new FakeAiEnvironment(Root);
            Store = new OmniAiConversionStore(Root);
            Coordinator = new OmniAiConversionCoordinator(Store, Env);
            Env.WriteFile(ShaderPath, "Shader \"Custom/Water\" { /* v1 */ }");
            Env.WriteFile(IncludePath, "// include v1");
            Env.Owned.Add(ShaderPath);
            Env.ClosureFiles[ShaderPath] = new List<string> { IncludePath };
            Coordinator.PromptBuilder = FakePrompt;
        }

        public string Guid => Env.GuidOf(ShaderPath);

        public OmniAiShaderView View => Coordinator.TryGetView(ShaderPath);

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root)) Directory.Delete(Root, true);
            }
            catch (IOException)
            {
                // 後始末に失敗してもテストの結果には関係しない（一時フォルダ）。
            }
        }

        /// <summary>Refresh して、順番待ちの判定を全部消化する。</summary>
        public OmniAiShaderView RefreshAndSettle()
        {
            Coordinator.Refresh(new[] { ShaderPath });
            Coordinator.ProcessPending(100, 1e9);
            return View;
        }

        /// <summary>依頼を確定する（プロンプトは差し替えの偽物）。</summary>
        public OmniAiOperationResult Request(string mode, bool experimental = false)
        {
            OmniAiPreparedRequest prepared = Coordinator.PrepareRequest(ShaderPath, mode, experimental);
            Assert(prepared.Success, prepared.Error);
            return Coordinator.CommitRequest(prepared);
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("Prepare failed: " + message);
        }

        private static OmniAiPrompt FakePrompt(OmniAiPromptRequest request, bool chat)
        {
            var prompt = new OmniAiPrompt { Success = true, Text = (chat ? "chat:" : "agent:") + request.SourcePath + ":" + request.Attempt };
            foreach (OmniAiOwnedFile file in request.OwnedFiles) prompt.IncludedFiles.Add(file.Path);
            return prompt;
        }

        /// <summary>検査を通る結果 JSON（規則 1〜14 がすべて PASS）。</summary>
        public static OmniAiConversionResult MakeResult(string source, int attempt, string action, string route = "A", params string[] modified)
        {
            var result = new OmniAiConversionResult
            {
                schema = OmniAiConversionResult.SchemaId,
                source = source,
                attempt = attempt,
                route = route,
                routeReason = action == "none" ? "対応不可の理由" : "整えた",
                action = action,
            };
            result.modifiedFiles.AddRange(modified);
            for (int id = 1; id <= OmniAiConversionResult.RuleCount; id++)
                result.rules.Add(new OmniAiRuleResult { id = id, result = "PASS", reason = string.Empty });
            return result;
        }
    }
}
