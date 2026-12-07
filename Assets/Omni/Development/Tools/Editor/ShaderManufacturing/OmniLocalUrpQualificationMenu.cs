#if UNITY_EDITOR_WIN && OMNI_DEVELOPMENT
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Omni.Editor.Manager;
using Omni.VersionedConversion;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Omni.Development.ShaderManufacturing
{
    /// <summary>現在の Editor と解決済みパッケージを指定し、隔離コピーで描画確認を実行します。</summary>
    [InitializeOnLoad]
    internal static class OmniLocalUrpQualificationMenu
    {
        private const string Menu = OmniManagerWindow.LocalQualificationMenu;
        private const string RunKey = "Omni.LocalUrpQualification.Run";
        private const string ProcessKey = RunKey + ".Pid";
        private static double nextPoll;

        static OmniLocalUrpQualificationMenu() => EditorApplication.update += ReportCompletion;

        [MenuItem(Menu)]
        private static void Run()
        {
            try
            {
                string current = SessionState.GetString(RunKey, "");
                if (!string.IsNullOrEmpty(current))
                {
                    EditorUtility.RevealInFinder(current);
                    return;
                }

                string compatibility = Path.Combine(OmniUrpProfiles.CandidateRoot, "Compatibility");
                var catalogue = Directory.Exists(compatibility)
                    ? Directory.GetFiles(compatibility, "*.json").Select(path => new UrpProfileManifest.Override
                    {
                        path = Path.GetFileName(path),
                        hash = UrpProfileManifestResolver.FileHash(File.ReadAllBytes(path)),
                    }).ToArray()
                    : Array.Empty<UrpProfileManifest.Override>();
                var candidate = OmniUrpProfiles.ReadSwitchCandidate(fresh: true);
                if (candidate.MatchCount == 1)
                {
                    EditorUtility.DisplayDialog("対数レンダリングの描画確認",
                        "この環境の描画確認記録は登録済みです。\n" + candidate.Profile.profileId, "閉じる");
                    return;
                }
                if (candidate.MatchCount != 0 || candidate.Environment == null)
                {
                    throw new InvalidOperationException(candidate.Problem);
                }

                // 同じ環境に適合する未検証の候補を再利用する。曖昧な候補は選ばない。
                var exact = UrpProfileSelection.Rank(candidate.Store.ReadCandidates(), candidate.Environment)
                    .Where(row => row.Selectable && row.VersionsMatch &&
                        row.SourceMatch == UrpProfileSelection.Match.Matching &&
                        row.Candidate.Profile.unityVersion == candidate.Environment.UnityVersion)
                    .Select(row => row.Candidate.Profile).Take(2).ToArray();
                if (exact.Length > 1)
                {
                    throw new InvalidOperationException("同じ環境に適合する未検証の候補が複数あります。");
                }

                var existing = exact.SingleOrDefault();
                string[] required = { UrpProfileCompatibility.Urp, UrpProfileCompatibility.CoreRp,
                    UrpProfileCompatibility.UrpConfig, "com.unity.shadergraph" };
                var names = required.Concat(existing?.dependencies.Select(item => item.name) ??
                    Array.Empty<string>()).Distinct(StringComparer.Ordinal);
                if (!UnityPackageObservation.TryObserveCached(names, out string version, out string revision,
                    out var packages, out string error))
                {
                    throw new InvalidOperationException(error);
                }

                string root = Path.GetDirectoryName(Application.dataPath);
                string run = Path.Combine(root, "TestResults", "LocalUrpQualification",
                    version + "-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]);
                string script = Path.Combine(root, "Tools", "SampleProjectAcceptance", "local_urp_qualification.py");
                string python = Environment.GetEnvironmentVariable("OMNI_URP_PYTHON");
                if (string.IsNullOrEmpty(python))
                {
                    python = File.Exists(@"C:\Python314\python.exe") ? @"C:\Python314\python.exe" : "python.exe";
                }
                if (!File.Exists(script))
                {
                    throw new FileNotFoundException("描画確認スクリプトが見つかりません。", script);
                }

                Directory.CreateDirectory(run);
                File.WriteAllText(Path.Combine(run, "request.json"), JsonUtility.ToJson(new Request
                {
                    editor = EditorApplication.applicationPath,
                    unityVersion = version,
                    unityRevision = revision,
                    runtimeContract = candidate.Environment.RuntimeContract,
                    controllerInterfaceVersion = candidate.Environment.ControllerInterfaceVersion,
                    injectionSha256 = candidate.Environment.InjectionSha256,
                    existingProfile = existing?.profileId,
                    catalogue = catalogue,
                    dependencies = packages.Select(package => new UrpProfileCompatibility.Dependency
                    {
                        name = package.Identity.Name,
                        version = package.Identity.Version,
                        contentSha256 = package.Identity.ContentSha256,
                    }).ToArray(),
                }, true));

                using var process = Process.Start(new ProcessStartInfo
                {
                    FileName = python,
                    Arguments = $"-B \"{script}\" --run \"{run}\"",
                    WorkingDirectory = root,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                SessionState.SetString(RunKey, run);
                SessionState.SetInt(ProcessKey, process.Id);
                Debug.Log("[Omni] 対数レンダリングの描画確認を開始しました。結果の保存先 " + run);
            }
            catch (Exception error)
            {
                Debug.LogError("[Omni] 描画確認を起動できませんでした。\n" + error.Message);
            }
        }

        [MenuItem(Menu, true)]
        private static bool CanRun() => !Application.isBatchMode && !EditorApplication.isCompiling &&
            !EditorApplication.isUpdating && !EditorApplication.isPlayingOrWillChangePlaymode &&
            !OmniProductPaths.IsPackage;

        private static void ReportCompletion()
        {
            if (EditorApplication.timeSinceStartup < nextPoll) return;
            nextPoll = EditorApplication.timeSinceStartup + 1;
            string run = SessionState.GetString(RunKey, "");
            if (string.IsNullOrEmpty(run)) return;
            try
            {
                using var process = Process.GetProcessById(SessionState.GetInt(ProcessKey, 0));
                if (!process.HasExited) return;
            }
            catch (ArgumentException)
            {
                // 起動プロセスが終了済みなら、Run に残った最終結果を表示する。
            }
            SessionState.EraseString(RunKey);
            SessionState.EraseInt(ProcessKey);
            string path = Path.Combine(run, "result.json");
            var result = File.Exists(path) ? JsonUtility.FromJson<Result>(File.ReadAllText(path)) : null;
            if (result?.status == "Passed")
            {
                Debug.Log("[Omni] 描画確認の記録を保存しました。Omni Manager で「もう一度調べる」を押してください。\n" + run);
                return;
            }
            Debug.LogError("[Omni] 描画確認の記録を保存できませんでした。\n" +
                (result?.reason ?? "実行結果が見つかりません。") + "\n" + run);
        }

        [Serializable]
        private sealed class Request
        {
            public string editor, unityVersion, unityRevision, runtimeContract, injectionSha256, existingProfile;
            public int controllerInterfaceVersion;
            public UrpProfileCompatibility.Dependency[] dependencies;
            public UrpProfileManifest.Override[] catalogue;
        }

        [Serializable]
        private sealed class Result
        {
            public string status, reason;
        }
    }
}
#endif
