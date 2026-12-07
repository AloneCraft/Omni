using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Development.MenuInventory
{
    /// <summary>開発 CLI を起動し、同梱候補と正式受入のログを Editor から追います。</summary>
    internal static class OmniDeveloperCommands
    {
        private const string Key = "Omni.Developer.";
        private static string Root => Path.GetDirectoryName(Application.dataPath);
        private static Task<string> s_LaunchErrors;
        private static string s_CompletedLog;
        private static string s_CompletedStatus;

        [Serializable]
        private sealed class UrpPlan
        {
            public string planToken = "";
            public string[] added = Array.Empty<string>();
            public string[] changed = Array.Empty<string>();
            public string[] removed = Array.Empty<string>();
        }

        internal static VisualElement CreateUrpPanel()
        {
            var panel = new VisualElement();
            Heading(panel, "① どの Unity 用に作りますか？");
            Note(panel, "URP は Unity の描画の仕組みです。ここでは物体の描き方を決めるシェーダーと、その変換器を作ります。");
            var locations = new Foldout { text = "Unity やパッケージの検索場所を変更", value = false };
            var hub = AddPath(locations, "Unity Hub の Editor フォルダー", "Hub",
                @"C:\Program Files\Unity\Hub\Editor", folder: true);
            Note(locations, "必要なパッケージを別の場所からも探す（任意）。通常は空欄で進めます。選んだフォルダーは検索にのみ使用します。");
            var packages = AddPath(locations, "追加で探すフォルダー", "PackageRoot", "", folder: true);
            List<string> Versions() => Directory.Exists(hub.value)
                ? Directory.GetDirectories(hub.value).Where(d => File.Exists(Path.Combine(d, "Editor", "Unity.exe")))
                    .Select(d => Path.GetFileName(d)).OrderBy(v => v).ToList() : new List<string>();
            var versions = Versions();
            string selected = SessionState.GetString(Key + "Unity", Application.unityVersion);
            if (versions.Count == 0) versions.Add("Unity が見つかりません");
            var editor = new PopupField<string>("同梱用の Unity", versions, Math.Max(0, versions.IndexOf(selected)));
            panel.Add(editor);
            panel.Add(locations);
            editor.RegisterValueChangedCallback(e => SessionState.SetString(Key + "Unity", e.newValue));
            hub.RegisterValueChangedCallback(_ =>
            {
                var choices = Versions();
                if (choices.Count == 0) choices.Add("Unity が見つかりません");
                editor.choices = choices;
                if (!choices.Contains(editor.value)) editor.value = choices[0];
            });
            Heading(panel, "② 同梱用シェーダーを作る");
            Note(panel, "生成したファイルは作業フォルダーに保存します。Omni の配布物に追加するのは手順③です。");
            var status = new Label();
            panel.Add(new Button(() => Run(status, "urp-generate", AppendPath(
                new[] { "urp", "generate", "--unity", editor.value, "--editor-root", hub.value }, "--package-root", packages.value)))
                { text = "選んだ Unity 用のシェーダーを作る" });
            Heading(panel, "③ 変更を確認して Omni の配布物に反映する");
            var folder = Note(panel, "");
            var alternate = new Foldout { text = "以前作成したフォルダーを選ぶ", value = false };
            panel.Add(alternate);
            var candidate = AddPath(alternate, "生成済みの一式", "Candidate", "", folder: true);
            folder.text = "今回使用するフォルダー  " + candidate.value;
            panel.Add(new Button(() => Reveal(candidate.value, status)) { text = "生成したフォルダーを開く" });
            var replace = new Toggle("すでに同梱している同じバージョンを更新する");
            panel.Add(replace);
            var files = new Foldout { text = "追加・更新・削除するファイル", value = false };
            string reviewedLog = null;
            UrpPlan reviewed = null;
            var apply = new Button(() =>
            {
                if (reviewed == null) return;
                if (EditorUtility.DisplayDialog("配布するシェーダーを更新",
                    $"{candidate.value}\n追加 {reviewed.added.Length}、更新 {reviewed.changed.Length}、削除 {reviewed.removed.Length}",
                    "反映する", "キャンセル"))
                    Run(status, "urp-apply", UrpArguments("apply", candidate.value, hub.value, replace.value)
                        .Concat(new[] { "--require-plan", reviewed.planToken }).ToArray());
            }) { text = "この変更を Omni の配布物に反映する" };
            void ResetPreview()
            {
                reviewedLog = null;
                reviewed = null;
                apply.SetEnabled(false);
                files.Clear();
                files.text = "追加・更新・削除するファイル";
                folder.text = "今回使用するフォルダー  " + (string.IsNullOrEmpty(candidate.value) ? "未選択" : candidate.value);
            }
            candidate.RegisterValueChangedCallback(_ => ResetPreview());
            hub.RegisterValueChangedCallback(_ => ResetPreview());
            replace.RegisterValueChangedCallback(_ => ResetPreview());
            ResetPreview();
            panel.Add(new Button(() =>
            {
                ResetPreview();
                if (Run(status, "urp-plan", UrpArguments("plan", candidate.value, hub.value, replace.value)))
                    reviewedLog = SessionState.GetString(Key + "PlanLog", "");
            }) { text = "配布するファイルの変更を確認する" });
            panel.Add(files);
            panel.Add(apply);
            AddStatus(panel, status);
            ShowVerifiedUrp(panel, status);
            panel.schedule.Execute(() =>
            {
                if (IsRunning()) return;
                string gen = SessionState.GetString(Key + "GenerationLog", "");
                if (File.Exists(gen) && SessionState.GetString(Key + "ReadGeneration", "") != gen)
                {
                    var lines = ReadLog(gen);
                    SessionState.SetString(Key + "ReadGeneration", gen);
                    const string prefix = "Generated candidate: ";
                    var path = lines.FirstOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal));
                    if (lines.Contains("Exit code: 0") && path != null && Directory.Exists(path.Substring(prefix.Length)))
                        candidate.value = path.Substring(prefix.Length);
                }
                if (reviewedLog == null) return;
                bool matches = reviewedLog == SessionState.GetString(Key + "PlanLog", "");
                reviewedLog = null;
                if (!matches || !TryReadPlan(out reviewed)) return;
                files.text = $"追加 {reviewed.added.Length}、更新 {reviewed.changed.Length}、削除 {reviewed.removed.Length} ファイル";
                foreach (var group in new[] { ("追加", reviewed.added), ("更新", reviewed.changed), ("削除", reviewed.removed) })
                    if (group.Item2.Length > 0) Note(files, group.Item1 + "\n" + string.Join("\n", group.Item2));
                apply.SetEnabled(true);
            }).Every(500);
            return panel;
        }

        private static Label Note(VisualElement parent, string message)
        {
            var label = new Label(message);
            label.style.whiteSpace = WhiteSpace.Normal;
            parent.Add(label);
            return label;
        }

        private static void Heading(VisualElement parent, string message)
        {
            var label = Note(parent, message);
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
            label.style.marginTop = 8;
        }

        private static Newtonsoft.Json.Linq.JObject ReadObject(string path) =>
            Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(path, Encoding.UTF8));

        internal static string PickerDirectory(string path, bool folder, string fallback)
        {
            if (!string.IsNullOrWhiteSpace(path) && path.IndexOfAny(Path.GetInvalidPathChars()) < 0 &&
                Path.IsPathFullyQualified(path))
            {
                string directory = folder ? path : Path.GetDirectoryName(path);
                if (Directory.Exists(directory)) return directory;
            }
            return Directory.Exists(fallback) ? fallback : Root;
        }

        private static void SaveAcceptanceConfig(string path, Newtonsoft.Json.Linq.JObject config)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(pending, config.ToString() + "\n", Encoding.UTF8);
                if (File.Exists(path))
                    File.Replace(pending, path, null);
                else
                    File.Move(pending, path);
            }
            finally { File.Delete(pending); }
        }

        private static void ShowVerifiedUrp(VisualElement panel, Label status)
        {
            var list = new Foldout { text = "描画を検証済みの Unity・URP", value = true };
            var unverified = new Foldout { text = "描画確認の記録がない Unity・URP", value = false };
            panel.Add(list);
            const string sampleConfigHash = "54fef06be9ecbaf94e0e9f12d0f75bc25dc367003610fcf1966d0a1da7dd8db2";
            var folders = new[] { "Assets/Omni/Core/VersionedUrp~/Compatibility",
                "ProjectSettings/Omni/UrpProfileCandidates~/Compatibility",
                "Assets/Developer/Verification/UrpProfiles/Compatibility~" };
            foreach (string folder in folders.Select(path => Path.Combine(Root, path)).Where(Directory.Exists))
            {
                foreach (string file in Directory.GetFiles(folder, "*.json").OrderBy(path => path, StringComparer.Ordinal))
                {
                    try
                    {
                        var manifest = ReadObject(file);
                        var records = manifest["verification"]?.Where(record => (string)record["status"] == "rendered" &&
                            !string.IsNullOrEmpty((string)record["runId"]) &&
                            !string.IsNullOrEmpty((string)record["unityRevision"]) &&
                            (string)record["unityVersion"] == (string)manifest["unityVersion"]).ToArray();
                        string unity = (string)manifest["unityVersion"];
                        string profileId = (string)manifest["profileId"] ?? "";
                        var match = Regex.Match(profileId, @"-URP(?<urp>[^@]+)");
                        string urp = match.Groups["urp"].Value;
                        if (string.IsNullOrEmpty(unity) || string.IsNullOrEmpty(urp)) continue;
                        var config = manifest["dependencies"]?.FirstOrDefault(dependency =>
                            (string)dependency["name"] == "com.unity.render-pipelines.universal-config");
                        string configVersion = (string)config?["version"] ?? "記載なし";
                        string variant = !profileId.Contains("@") ? "基本構成" :
                            string.Equals((string)config?["contentSha256"], sampleConfigHash, StringComparison.OrdinalIgnoreCase)
                                ? "サンプル用" : "追加構成";
                        bool hasRecord = records != null && records.Length > 0;
                        bool matches = hasRecord && records.Any(record =>
                            new[] { "injectionSha256", "converterResolvedHash", "shadersResolvedHash" }.All(key =>
                                string.Equals((string)record[key], (string)manifest[key], StringComparison.OrdinalIgnoreCase)));
                        string source = folder.Contains("VersionedUrp~") ? "同梱" :
                            folder.EndsWith("Compatibility~", StringComparison.Ordinal)
                                ? "開発検証専用・32灯" : "このプロジェクト";
                        if (hasRecord && !matches) source += "・過去の記録";
                        var button = new Button(() => Reveal(file, status))
                        {
                            text = $"Unity {unity} ／ URP {urp}\nURP Config {configVersion} ／ {variant}（{source}）",
                            tooltip = file
                        };
                        button.style.whiteSpace = WhiteSpace.Normal;
                        (hasRecord ? list : unverified).Add(button);
                    }
                    catch (Newtonsoft.Json.JsonException error) { Note(list, $"記録を読み込めません  {file}\n{error.Message}"); }
                    catch (IOException error) { Note(list, error.Message); }
                }
            }
            if (list.childCount == 0) Note(list, "描画の検証記録はありません。");
            if (unverified.childCount > 0) panel.Add(unverified);
        }

        private static void ShowManagerEvidence(VisualElement parent, Label status, string evidence,
            string environment, string package, string corpus, string hash, string attempt)
        {
            string output = Path.GetDirectoryName(evidence);
            var panel = new Foldout { text = "Manager の操作確認記録を取得する", value = false };
            parent.Add(panel);
            Note(panel, "対象の Unity と配布パッケージを使った3つの隔離プロジェクトで、Manager の切り替えボタンを実際に押します。プロジェクトごとに操作前と操作後の資産を記録し、画面・OS入力の記録・Editorログを選んでください。");
            if (File.Exists(evidence))
                panel.Add(new Button(() => Reveal(evidence, status)) { text = "取得済みの Manager 操作確認記録を開く" });
            var cases = new Newtonsoft.Json.Linq.JObject();
            foreach (var item in new[] { ("zero", "適合する変換器がゼロ"), ("multiple", "適合する変換器が複数"),
                         ("unsupported", "URP の構成が未対応") })
            {
                var block = new Foldout { text = item.Item2, value = false };
                panel.Add(block);
                var observed = new Newtonsoft.Json.Linq.JObject();
                cases[item.Item1] = observed;
                string fieldKey = "ManagerEvidence." + output + "." + item.Item1 + ".";
                TextField Field(string key, string title) => AddField(block, title, fieldKey + key, "");
                var project = Field("project", "隔離プロジェクト");
                block.Add(new Button(() =>
                {
                    string path = EditorUtility.OpenFolderPanel("このケースの隔離プロジェクト", project.value, "");
                    if (!string.IsNullOrEmpty(path)) project.value = path;
                }) { text = "隔離プロジェクトを選ぶ…" });
                foreach (var step in new[] { ("assetSnapshotBefore", "操作前の資産を記録"), ("assetSnapshotAfter", "操作後の資産を記録") })
                {
                    string snapshot = Path.Combine(output, attempt, item.Item1 + "-" + step.Item1 + ".json");
                    observed[step.Item1] = snapshot;
                    block.Add(new Button(() =>
                    {
                        if (!Directory.Exists(project.value))
                        {
                            status.text = "隔離プロジェクトを選んでください。";
                            return;
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(snapshot));
                        if (File.Exists(snapshot))
                        {
                            status.text = "取得済みです。別の操作を記録する場合は、新規記録を開始してください。";
                            return;
                        }
                        Run(status, "manager-snapshot", new[] { "manager-evidence", "snapshot", project.value, snapshot });
                    }) { text = step.Item2 });
                }
                foreach (var artifact in new[] { ("nativeInput", "OS 入力の記録"), ("screen", "Manager の画面"), ("editorLog", "Editor のログ") })
                {
                    var field = Field(artifact.Item1, artifact.Item2);
                    observed[artifact.Item1] = field.value;
                    field.RegisterValueChangedCallback(e => observed[artifact.Item1] = e.newValue);
                    block.Add(new Button(() =>
                    {
                        string path = EditorUtility.OpenFilePanel(artifact.Item2, "", "");
                        if (!string.IsNullOrEmpty(path)) field.value = path;
                    }) { text = artifact.Item2 + "を選ぶ…" });
                }
                var count = Field("matchCount", "画面で確認した適合数");
                observed["matchCount"] = count.value;
                count.RegisterValueChangedCallback(e => observed["matchCount"] = e.newValue);
                var reason = Field("displayedReason", "画面に出た停止理由");
                observed["displayedReason"] = reason.value;
                reason.RegisterValueChangedCallback(e => observed["displayedReason"] = e.newValue);
            }
            panel.Add(new Button(() =>
            {
                if (IsRunning()) return;
                if (!EditorUtility.DisplayDialog("Manager の操作を確認",
                    "3ケースとも実際に操作し、Manager が資産を変更する前に停止したことを確認しましたか？", "確認した", "キャンセル")) return;
                string draft = Path.Combine(output, "observations.json");
                try
                {
                    SaveAcceptanceConfig(draft, new Newtonsoft.Json.Linq.JObject { ["environment"] = environment,
                        ["package"] = package, ["corpus"] = corpus, ["packageSha256"] = hash, ["cases"] = cases.DeepClone() });
                    Run(status, "manager-evidence", new[] { "manager-evidence", "assemble", draft, evidence });
                }
                catch (IOException error) { status.text = error.Message; }
            }) { text = "3ケースを照合して操作確認記録を保存する" });
        }

        private static void CompleteAcceptanceConfig(Newtonsoft.Json.Linq.JObject config, string environment, string urpVersion)
        {
            string host = Environment.GetEnvironmentVariable("OMNI_ACCEPTANCE_HOST") ?? @"F:\OmniAcceptanceHost";
            var registered = new List<Newtonsoft.Json.Linq.JObject>();
            void ReadRegistration(string path)
            {
                try { if (File.Exists(path)) registered.Add(ReadObject(path)); }
                catch (Newtonsoft.Json.JsonException) { }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            string qualification = Path.Combine(Root, "UserSettings", "OmniUrpQualification.json");
            ReadRegistration(qualification);
            if (Directory.Exists(host))
                foreach (string file in Directory.GetFiles(host, "*.json").OrderByDescending(path => path, StringComparer.Ordinal))
                    ReadRegistration(file);
            void FillPath(string key, Func<string, bool> exists, params string[] preferred)
            {
                bool Available(string path) => !string.IsNullOrEmpty(path) && Path.IsPathFullyQualified(path) && exists(path);
                if (Available((string)config[key])) return;
                string found = preferred.Concat(registered.Select(record => (string)record[key])).FirstOrDefault(Available);
                if (found != null) config[key] = found;
            }
            var broker = registered.FirstOrDefault(record => File.Exists((string)record["bgo"]) &&
                Directory.Exists((string)record["bgoState"]) && Directory.Exists((string)record["mailbox"]) &&
                ((string)record["transport"] == "file" || (string)record["transport"] == "pipe"));
            FillPath("bgo", File.Exists, Environment.GetEnvironmentVariable("OMNI_URP_BGO"),
                (string)broker?["bgo"], Path.Combine(host, "AcceptedBackgroundOps", "BackgroundOps.exe"));
            FillPath("bgoState", Directory.Exists, Environment.GetEnvironmentVariable("BGO_STATE"),
                (string)broker?["bgoState"], @"F:\CodexBackgroundOps");
            FillPath("mailbox", Directory.Exists, Environment.GetEnvironmentVariable("OMNI_URP_BGO_MAILBOX"));
            FillPath("memoryGuard", File.Exists, Environment.GetEnvironmentVariable("OMNI_URP_MEMORY_GUARD"),
                @"G:\AI\Skills\MachineMemoryGuard\MemoryGuard.py");
            FillPath("temp", Directory.Exists, Environment.GetEnvironmentVariable("OMNI_URP_TEMP"), @"D:\CodexTemp");
            FillPath("licenseEvidence", File.Exists, Path.Combine(host, "unity-license-ready.txt"));
            config["transport"] ??= (string)broker?["transport"] ?? "file";
            config["results"] ??= Path.Combine(Root, "TestResults", "OmniAcceptance");

            const string urpPackage = "com.unity.render-pipelines.universal";
            string editor = (string)config["editor"];
            string builtin = File.Exists(editor) ? Path.Combine(Path.GetDirectoryName(editor),
                "Data/Resources/PackageManager/BuiltInPackages", urpPackage) : "";
            string corpus = (string)config["corpus"];
            string cache = Directory.Exists(corpus) ? Path.Combine(corpus, "source", environment, "base", "Library", "PackageCache") : "";
            bool MatchesUrp(string path)
            {
                string manifest = Path.Combine(path, "package.json");
                if (!File.Exists(manifest)) return false;
                try { return (string)ReadObject(manifest)["version"] == urpVersion; }
                catch (Newtonsoft.Json.JsonException) { return false; }
                catch (IOException) { return false; }
            }
            var fromSamples = Directory.Exists(cache) ? Directory.GetDirectories(cache, urpPackage + "@*")
                .Where(MatchesUrp).ToArray() : Array.Empty<string>();
            if (fromSamples.Length == 1 && string.Equals((string)config["urpContents"], builtin, StringComparison.OrdinalIgnoreCase))
                config.Remove("urpContents");
            FillPath("urpContents", MatchesUrp, fromSamples.Concat(new[] { builtin }).ToArray());
        }

        internal static VisualElement CreateAcceptancePanel()
        {
            var panel = new VisualElement();
            var purposes = new List<string> { "更新した Omni をテストする", "新しい Unity で Omni をテストする" };
            var purpose = new PopupField<string>("テストの目的", purposes, SessionState.GetInt(Key + "Purpose", 0));
            panel.Add(purpose);
            string tools = Path.Combine(Root, "Tools", "SampleProjectAcceptance");
            string pref = Key + Root + ".Config";
            string configPath = Path.Combine(Root, "UserSettings", "OmniDeveloperAcceptance.json");
            string previousConfig = EditorPrefs.GetString(pref, SessionState.GetString(Key + "AcceptanceConfig", ""));
            var body = new VisualElement();
            var status = new Label();
            Note(panel, "起動する Unity、配布する Omni 本体、サンプル集を選ぶと、検証用の JSON が自動で保存されます。");
            panel.Add(body);
            AddStatus(panel, status);
            ShowVerifiedUrp(panel, status);
            purpose.RegisterValueChangedCallback(_ =>
            {
                SessionState.SetInt(Key + "Purpose", purpose.index);
                Rebuild();
            });

            void Rebuild()
            {
                body.Clear();
                string profile = purpose.index == 0 ? "OmniRelease" : "UnityUpgrade";
                try
                {
                    var catalog = ReadObject(Path.Combine(tools, "profiles.json"));
                    var targets = new List<Newtonsoft.Json.Linq.JToken> { catalog[profile] };
                    if (purpose.index == 1)
                        targets.AddRange(((Newtonsoft.Json.Linq.JObject)catalog["UnityUpgradeEnvironments"]).Properties().Select(p => p.Value));
                    var names = targets.Select(t => $"Unity {t["unity"]} ／ URP {t["urp"]}").ToList();
                    int index = names.IndexOf(SessionState.GetString(Key + profile + ".Unity", ""));
                    var unity = new PopupField<string>("テストする Unity", names, Math.Max(index, 0));
                    body.Add(unity);
                    unity.RegisterValueChangedCallback(e =>
                    {
                        SessionState.SetString(Key + profile + ".Unity", e.newValue);
                        Rebuild();
                    });
                    var target = targets[unity.index];
                    string env = (string)target["environment"];
                    bool canUseStandardUrp = ((string)target["converterProfile"])?.Contains("@54fef06b") == true;
                    bool useStandardUrp = canUseStandardUrp && SessionState.GetBool(Key + "StandardUrpConfig", false);
                    if (canUseStandardUrp)
                    {
                        var standard = new Toggle("256灯の基本構成で検証する") { value = useStandardUrp };
                        standard.RegisterValueChangedCallback(change =>
                        {
                            SessionState.SetBool(Key + "StandardUrpConfig", change.newValue);
                            Rebuild();
                        });
                        body.Add(standard);
                        Note(body, "基本構成を選ぶと、テスト用コピーが Unity 標準の URP Config を使います。");
                    }
                    var config = File.Exists(configPath) ? ReadObject(configPath) :
                        File.Exists(previousConfig) ? ReadObject(previousConfig) : new Newtonsoft.Json.Linq.JObject();
                    string urpVersion = (string)target["urp"];
                    string defaultResults = Path.Combine(Root, "TestResults", "OmniAcceptance");
                    var beforeDiscovery = config.DeepClone();
                    CompleteAcceptanceConfig(config, env, urpVersion);
                    if (File.Exists((string)config["editor"]) && File.Exists((string)config["package"]) &&
                        Directory.Exists((string)config["corpus"]))
                    {
                        if ((string)config["results"] == defaultResults)
                            Directory.CreateDirectory(defaultResults);
                        if (!File.Exists(configPath) || !Newtonsoft.Json.Linq.JToken.DeepEquals(beforeDiscovery, config))
                            SaveAcceptanceConfig(configPath, config);
                    }
                    void Save(Newtonsoft.Json.Linq.JObject updated)
                    {
                        try
                        {
                            CompleteAcceptanceConfig(updated, env, urpVersion);
                            if ((string)updated["results"] == defaultResults)
                                Directory.CreateDirectory(defaultResults);
                            SaveAcceptanceConfig(configPath, updated);
                            Rebuild();
                        }
                        catch (Exception error) { EditorUtility.DisplayDialog("検証用 JSON を保存できません", error.Message, "閉じる"); }
                    }
                    void Picker(VisualElement parent, string key, string title, string extension = null)
                    {
                        parent.Add(new Button(() =>
                        {
                            string current = (string)config[key] ?? "";
                            string fallback = key switch
                            {
                                "editor" => Path.GetDirectoryName(EditorApplication.applicationPath),
                                "package" => Path.Combine(Root, "TestResults", "Distribution"),
                                _ => Root
                            };
                            string directory = PickerDirectory(current, extension == null, fallback);
                            string path = extension == null ? EditorUtility.OpenFolderPanel(title, directory, "") :
                                EditorUtility.OpenFilePanel(title, directory, extension);
                            if (string.IsNullOrEmpty(path)) return;
                            var updated = (Newtonsoft.Json.Linq.JObject)config.DeepClone();
                            updated[key] = path;
                            if (key == "corpus" && !string.IsNullOrWhiteSpace(current) &&
                                ((string)updated["urpContents"] ?? "").StartsWith(Path.Combine(current, "source") +
                                    Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                                updated.Remove("urpContents");
                            if (key == "editor")
                            {
                                if (!string.Equals(current, path, StringComparison.OrdinalIgnoreCase) ||
                                    string.IsNullOrWhiteSpace((string)updated["urpContents"]))
                                    updated.Remove("urpContents");
                                string version = FileVersionInfo.GetVersionInfo(path).ProductVersion?.Split('_')[0];
                                int match = targets.FindIndex(t => (string)t["unity"] == version);
                                if (match >= 0)
                                {
                                    SessionState.SetString(Key + profile + ".Unity", names[match]);
                                    CompleteAcceptanceConfig(updated, (string)targets[match]["environment"], (string)targets[match]["urp"]);
                                }
                                else
                                {
                                    var alternatives = ((Newtonsoft.Json.Linq.JObject)catalog["UnityUpgradeEnvironments"])
                                        .Properties().Select(p => p.Value).Prepend(catalog["UnityUpgrade"]);
                                    var selected = alternatives.FirstOrDefault(t => (string)t["unity"] == version);
                                    int purposeIndex = 1;
                                    if ((string)catalog["OmniRelease"]["unity"] == version)
                                    {
                                        selected = catalog["OmniRelease"];
                                        purposeIndex = 0;
                                    }
                                    if (selected != null)
                                    {
                                        string selectedProfile = purposeIndex == 0 ? "OmniRelease" : "UnityUpgrade";
                                        SessionState.SetString(Key + selectedProfile + ".Unity", $"Unity {selected["unity"]} ／ URP {selected["urp"]}");
                                        CompleteAcceptanceConfig(updated, (string)selected["environment"], (string)selected["urp"]);
                                        purpose.SetValueWithoutNotify(purposes[purposeIndex]);
                                        SessionState.SetInt(Key + "Purpose", purposeIndex);
                                    }
                                }
                            }
                            Save(updated);
                        }) { text = title + "…" });
                    }
                    Picker(body, "editor", "起動する Unity Editor（Unity.exe）を選ぶ", "exe");
                    Picker(body, "package", "テストする Omni 本体（.tgz）を選ぶ", "tgz");
                    Picker(body, "corpus", "サンプル集のフォルダーを選ぶ");
                    var host = new Foldout { text = "検証に使う補助ファイルと保存先", value = false };
                    var hostPaths = new (string Key, string Title, string Extension)[]
                    {
                        ("results", "結果を保存するフォルダー", null),
                        ("urpContents", "照合用の URP パッケージのフォルダー", null),
                        ("licenseEvidence", "Unity ライセンスの準備を確認した記録", ""),
                        ("bgo", "隔離実行用の BackgroundOps.exe", "exe"),
                        ("bgoState", "BackgroundOps の共有フォルダー", null),
                        ("mailbox", "BackgroundOps の登録済み受付フォルダー", null),
                        ("memoryGuard", "メモリ監視のスクリプト", "py"),
                        ("temp", "検証中に使う作業フォルダー", null)
                    };
                    foreach (var path in hostPaths)
                        Picker(host, path.Key, path.Title + "を選ぶ", path.Extension);
                    bool needsCompatibilityEvidence = (bool?)target["compatibility"] == true;
                    if (needsCompatibilityEvidence)
                        Picker(host, "compatibilityUiEvidence", "互換性の画面確認結果を選ぶ", "json");
                    host.Add(new Button(() =>
                    {
                        var path = EditorUtility.OpenFilePanel("作成済みの検証用 JSON", tools, "json");
                        if (string.IsNullOrEmpty(path)) return;
                        try { Save(ReadObject(path)); }
                        catch (Exception error) { EditorUtility.DisplayDialog("読み込みに失敗しました", error.Message, "閉じる"); }
                    }) { text = "以前に作成した検証用 JSON を取り込む…" });
                    if (File.Exists(configPath))
                        host.Add(new Button(() => Reveal(configPath, status)) { text = "自動保存した JSON を開く" });
                    body.Add(host);
                    bool valid = true;
                    string ShowPath(string key, string title, bool directory)
                    {
                        string path = (string)config[key] ?? "";
                        Heading(body, title);
                        Note(body, path.Length == 0 ? "未記入" : path);
                        if (!Path.IsPathFullyQualified(path) || !(directory ? Directory.Exists(path) : File.Exists(path)))
                        {
                            valid = false;
                            Note(body, $"上の選択ボタンから、使用する{(directory ? "フォルダー" : "ファイル")}を選んでください。");
                        }
                        return path;
                    }
                    string package = ShowPath("package", "テストするもの ／ 配布する Omni 本体（.tgz）", false);
                    if (!package.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
                    {
                        valid = false;
                        Note(body, "配布タブで署名付きの .tgz を書き出して選んでください。");
                    }
                    string corpus = ShowPath("corpus", "動作を確かめる場所 ／ サンプル集", true);
                    if (Directory.Exists(corpus))
                    {
                        string samples = Path.Combine(corpus, "source", env);
                        Note(body, samples);
                        if (!Directory.Exists(samples))
                        {
                            valid = false;
                            Note(body, "この Unity 用のサンプルが見つかりません。サンプル集のフォルダーと選択した Unity を確認してください。");
                        }
                    }
                    string editorPath = ShowPath("editor", "起動する Unity Editor", false);
                    if (File.Exists(editorPath))
                    {
                        string actual = FileVersionInfo.GetVersionInfo(editorPath).ProductVersion ?? "";
                        Note(body, "このファイルのバージョン  " + actual);
                        if (actual.Split('_')[0] != (string)target["unity"])
                        {
                            valid = false;
                            Note(body, $"選択した Unity は {target["unity"]} です。Unity.exe または「テストする Unity」を選び直してください。");
                        }
                    }
                    string results = ShowPath("results", "テスト結果の保存先", true);
                    foreach (var item in hostPaths.Where(p => p.Key != "results"))
                    {
                        string path = (string)config[item.Key] ?? "";
                        bool file = item.Extension != null;
                        Note(host, item.Title + "  " + (path.Length == 0 ? "未選択" : path));
                        if (!Path.IsPathFullyQualified(path) || !(file ? File.Exists(path) : Directory.Exists(path)))
                        {
                            valid = false;
                            Note(body, $"「検証に使う補助ファイルと保存先」で {item.Title} を選んでください。");
                        }
                    }
                    string hash = "";
                    if (File.Exists(package))
                    {
                        using var input = File.OpenRead(package);
                        using var sha = System.Security.Cryptography.SHA256.Create();
                        hash = BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
                    }
                    string identity = string.Join("|", profile, env, configPath, config.ToString(), hash, useStandardUrp);
                    if (SessionState.GetString(Key + "Inputs", "") != identity)
                    {
                        SessionState.SetString(Key + "Inputs", identity);
                        SessionState.SetString(Key + "Run", "omni-" + Guid.NewGuid().ToString("N"));
                    }
                    string run = SessionState.GetString(Key + "Run", "");
                    string output = Path.Combine(results, run);
                    string evidence = Path.Combine(Root, "TestResults", "OmniDeveloper", "ManagerEvidence",
                        env + "-" + hash + "-" + Hash128.Compute(corpus), "manager-ui.json");
                    if (needsCompatibilityEvidence && hash.Length == 64 && Directory.Exists(corpus))
                        ShowManagerEvidence(body, status, evidence, env, package, corpus, hash, run);
                    var resultLocation = Note(body, "今回の結果フォルダー  " + output);
                    var details = new Foldout { text = "識別名とファイルの確認値", value = false };
                    body.Add(details);
                    Note(details, $"テストの種類  {profile}　登録名  {env}");
                    foreach (var item in new[] { ("SHA-256", hash), ("Run ID", run) })
                        details.Add(new TextField(item.Item1) { value = item.Item2, isReadOnly = true });
                    var actions = new VisualElement();
                    body.Add(actions);
                    void Start(string option)
                    {
                        if (option != "--preflight" && Directory.Exists(output))
                        {
                            run = "omni-" + Guid.NewGuid().ToString("N");
                            output = Path.Combine(results, run);
                            resultLocation.text = "今回の結果フォルダー  " + output;
                        }
                        if (option != "--preflight" && !EditorUtility.DisplayDialog(purpose.value,
                            $"Unity {target["unity"]}\n{package}\n結果  {output}", "実行する", "キャンセル")) return;
                        string snapshot = Path.Combine(Root, "TestResults", "OmniDeveloper", "acceptance-configs",
                            Guid.NewGuid().ToString("N") + ".json");
                        var execution = (Newtonsoft.Json.Linq.JObject)config.DeepClone();
                        if (needsCompatibilityEvidence && option != "--qualify-converter" && File.Exists(evidence))
                            execution["compatibilityUiEvidence"] = evidence;
                        try { SaveAcceptanceConfig(snapshot, execution); }
                        catch (Exception error) { EditorUtility.DisplayDialog("検証用 JSON を保存できません", error.Message, "閉じる"); return; }
                        if (Run(status, "acceptance", new[] { "acceptance", profile, "--config", snapshot,
                            "--environment", env, "--run-id", run, "--sha256", hash, option }
                            .Concat(option == "--preflight" ? new[] { "--full" } : Array.Empty<string>())
                            .Concat(useStandardUrp ? new[] { "--standard-urp-config" } : Array.Empty<string>()).ToArray()))
                        {
                            string receipt = SessionState.GetString(Key + "Log", "");
                            SessionState.SetString(Key + "Result", option == "--preflight" ? receipt : output);
                            SessionState.SetString(Key + "ResultLog", receipt);
                        }
                    }
                    var preflight = new Button(() => Start("--preflight")) { text = "必要なファイルがそろっているか確認する" };
                    var full = new Button(() => Start("--full")) { text = "配布前のテストをすべて実行する" };
                    actions.Add(preflight);
                    actions.Add(new Button(() => Start("--qualify-converter")) { text = "代表シェーダーの描画をテストする" });
                    actions.Add(full);
                    actions.SetEnabled(valid);
                    if (needsCompatibilityEvidence)
                    {
                        var missing = Note(body, "準備確認と正式テストの前に「Manager の操作確認記録を取得する」を完了してください。");
                        void UpdateEvidence()
                        {
                            bool ready = File.Exists(evidence) || File.Exists((string)config["compatibilityUiEvidence"]);
                            preflight.SetEnabled(ready);
                            full.SetEnabled(ready);
                            missing.style.display = ready ? DisplayStyle.None : DisplayStyle.Flex;
                        }
                        UpdateEvidence();
                        missing.schedule.Execute(UpdateEvidence).Every(500);
                    }
                    body.Add(new Button(() =>
                    {
                        SessionState.EraseString(Key + "Inputs");
                        Rebuild();
                    }) { text = "新しい結果フォルダーで始める" });
                }
                catch (Exception ex)
                {
                    Note(body, "ファイルを読み込めません。パス・JSON の内容を確認してください。\n" + ex.Message);
                }
            }
            Rebuild();
            string LastResult()
            {
                string path = SessionState.GetString(Key + "Result", "");
                return Directory.Exists(path) ? path : SessionState.GetString(Key + "ResultLog", "");
            }
            var open = new Button(() => Reveal(LastResult(), status)) { text = "今回の結果を開く" };
            panel.Add(open);
            open.schedule.Execute(() => open.SetEnabled(!IsRunning() &&
                (Directory.Exists(LastResult()) || File.Exists(LastResult())))).Every(500);
            return panel;
        }

        private static Label AddStatus(VisualElement panel, Label status = null)
        {
            status ??= new Label();
            status.style.whiteSpace = WhiteSpace.Normal;
            panel.Add(status);
            status.schedule.Execute(() => RefreshStatus(status)).Every(500);
            panel.Add(new Button(() => Reveal(SessionState.GetString(Key + "Log", ""), status)) { text = "直近のログを開く" });
            RefreshStatus(status);
            return status;
        }

        private static TextField AddField(VisualElement panel, string label, string id, string initial)
        {
            var field = new TextField(label) { value = SessionState.GetString(Key + id, initial) };
            field.RegisterValueChangedCallback(change => SessionState.SetString(Key + id, change.newValue));
            panel.Add(field);
            return field;
        }

        private static TextField AddPath(VisualElement panel, string label, string id, string initial, bool folder)
        {
            var field = AddField(panel, label, id, initial);
            panel.Add(new Button(() =>
            {
                string directory = PickerDirectory(field.value, folder, Root);
                string choice = folder ? EditorUtility.OpenFolderPanel(label, directory, "") :
                    EditorUtility.OpenFilePanel(label, directory, "json");
                if (!string.IsNullOrEmpty(choice))
                    field.value = choice;
            }) { text = label + "を選ぶ" });
            return field;
        }

        private static string[] UrpArguments(string action, string candidate, string hub, bool replace)
        {
            var values = new List<string> { "urp", action, "--candidate", candidate, "--editor-root", hub };
            if (replace)
                values.Add("--replace");
            return values.ToArray();
        }

        private static string[] AppendPath(string[] arguments, string option, string value) =>
            string.IsNullOrWhiteSpace(value) ? arguments : arguments.Concat(new[] { option, value.Trim() }).ToArray();

        private static bool TryReadPlan(out UrpPlan plan)
        {
            plan = null;
            string log = SessionState.GetString(Key + "PlanLog", "");
            if (!File.Exists(log))
                return false;
            string[] lines = ReadLog(log);
            if (!lines.Contains("Exit code: 0"))
                return false;
            string result = lines.FirstOrDefault(line => line.StartsWith("{", StringComparison.Ordinal) &&
                line.Contains("\"planToken\""));
            if (result == null)
                return false;
            plan = JsonUtility.FromJson<UrpPlan>(result);
            return !string.IsNullOrEmpty(plan?.planToken);
        }

        private static bool Run(Label status, string operation, string[] arguments)
        {
            if (IsRunning() || EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                status.text = "実行中の処理と Editor の更新を終えてから開始してください。";
                return false;
            }
            try
            {
                // ログとプロセスの識別を残し、ウィンドウを開き直しても同じ実行を照会できるようにする。
                string log = Path.Combine(Root, "TestResults", "OmniDeveloper", operation + "-" + Guid.NewGuid().ToString("N") + ".log");
                string project = Path.Combine(Root, "Developer", "Omni.Developer.Cli.csproj");
                var command = new[] { "run", "--no-launch-profile", "--project", project, "--", "--log", log }.Concat(arguments);
                var start = new ProcessStartInfo("dotnet", string.Join(" ", command.Select(Quote)))
                {
                    WorkingDirectory = Root,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                };
                var process = Process.Start(start) ?? throw new InvalidOperationException("開発 CLI を開始できませんでした。");
                SessionState.SetInt(Key + "Pid", process.Id);
                SessionState.SetString(Key + "Started", process.StartTime.ToFileTimeUtc().ToString());
                s_LaunchErrors = ReadLaunchOutput(process);
                SessionState.SetString(Key + "Log", log);
                SessionState.SetString(Key + "Operation", operation);
                if (operation == "urp-generate")
                    SessionState.SetString(Key + "GenerationLog", log);
                if (operation == "urp-plan")
                    SessionState.SetString(Key + "PlanLog", log);
                RefreshStatus(status);
                return true;
            }
            catch (Exception error)
            {
                status.text = error.Message;
                UnityEngine.Debug.LogException(error);
                return false;
            }
        }

        private static async Task<string> ReadLaunchOutput(Process process)
        {
            using (process)
            {
                var output = process.StandardOutput.ReadToEndAsync();
                var errors = process.StandardError.ReadToEndAsync();
                return (await output) + (await errors);
            }
        }

        // 引数をシェルへ渡さず、Windows のプロセス引数として引用符と末尾のバックスラッシュを保持する。
        private static string Quote(string value) =>
            "\"" + Regex.Replace(value, "(\\\\*)(\"|$)", "$1$1$2")
                .Replace("\"", "\\\"") + "\"";

        private static bool IsRunning()
        {
            int pid = SessionState.GetInt(Key + "Pid", 0);
            if (pid <= 0)
                return false;
            try
            {
                using var process = Process.GetProcessById(pid);
                return !process.HasExited && process.StartTime.ToFileTimeUtc().ToString() == SessionState.GetString(Key + "Started", "");
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        private static void RefreshStatus(Label label)
        {
            if (IsRunning())
            {
                label.text = SessionState.GetString(Key + "Operation", "") switch
                {
                    "urp-generate" => "同梱用シェーダーを作成中…",
                    "urp-plan" => "配布するファイルの差分を確認中…",
                    "urp-apply" => "Omni の配布物に反映中…",
                    "manager-snapshot" => "Manager 操作前後の資産を記録中…",
                    "manager-evidence" => "Manager の操作確認記録を照合中…",
                    _ => "配布前のテストを実行中…"
                };
                return;
            }
            string log = SessionState.GetString(Key + "Log", "");
            if (string.IsNullOrEmpty(log))
                return;
            if (!File.Exists(log))
            {
                if (s_LaunchErrors?.Status == TaskStatus.RanToCompletion)
                    label.text = s_LaunchErrors.Result.Trim();
                return;
            }
            if (log == s_CompletedLog)
            {
                label.text = s_CompletedStatus;
                return;
            }
            string final = ReadLog(log).LastOrDefault(line => line.StartsWith("Exit code: ", StringComparison.Ordinal));
            if (final == null)
            {
                label.text = "実行の終了記録を取得できません。ログを確認してください。";
                return;
            }
            if (log == SessionState.GetString(Key + "PlanLog", "") && final == "Exit code: 0" && TryReadPlan(out var plan))
                label.text = $"追加 {plan.added.Length}、変更 {plan.changed.Length}、削除 {plan.removed.Length}";
            else
                label.text = final == "Exit code: 0" ? "完了。詳細はログを確認してください。" : "失敗。詳細はログを確認してください。";
            s_CompletedLog = log;
            s_CompletedStatus = label.text;
        }

        private static string[] ReadLog(string log)
        {
            using var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static void Reveal(string path, Label status)
        {
            if (File.Exists(path))
                EditorUtility.OpenWithDefaultApp(path);
            else if (Directory.Exists(path))
                EditorUtility.RevealInFinder(path);
            else
                status.text = "出力はまだありません。";
        }
    }
}
