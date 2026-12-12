using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;

namespace Omni.Developer;

/// <summary>シーンを変更せず、確認用のEditorコードと測定条件を追加する。</summary>
internal static class SampleInspection
{
    private static readonly JsonSerializerOptions ReadableJson = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    private sealed record Entry(string sample, string scene, string originalSha256, string inspectionSha256, string[] guide);

    public static int Prepare(string project, string corpus, string ledger, string output)
    {
        corpus = Path.GetFullPath(corpus);
        output = Path.GetFullPath(output);
        RequireNewOutput(corpus, output);

        var evidence = new List<Entry>();
        foreach (var sample in ReadLedger(ledger).GroupBy(entry => entry.Key.Sample))
        {
            string inputProject = Path.Combine(corpus, sample.Key);
            string outputProject = Path.Combine(output, sample.Key);
            var entries = Describe(inputProject, sample).ToArray();
            foreach (string directory in new[] { "Assets", "Packages", "ProjectSettings" })
                CopyTree(Path.Combine(inputProject, directory), Path.Combine(outputProject, directory));
            foreach (var entry in entries)
                if (Hash(Path.Combine(outputProject, entry.scene)) != entry.originalSha256)
                    throw new InvalidDataException("シーンがコピー中に変更されました。" + entry.scene);
            Install(project, outputProject, entries);
            evidence.AddRange(entries);
            Console.WriteLine($"{sample.Key} {entries.Length} シーン");
        }
        WriteJson(Path.Combine(output, "inspection-scenes.json"), new { source = corpus, scenes = evidence });
        Console.WriteLine($"{evidence.Count} シーンの測定ガイドを追加しました。{output}");
        return 0;
    }

    public static int Export(string project, string corpus, string ledger, string output)
    {
        corpus = Path.GetFullPath(corpus);
        output = Path.GetFullPath(output);
        RequireNewOutput(corpus, output);
        var samples = ReadLedger(ledger).GroupBy(entry => entry.Key.Sample)
            .ToDictionary(sample => sample.Key, sample => Describe(Path.Combine(corpus, sample.Key), sample).ToArray());
        foreach (var (name, entries) in samples)
            WriteKit(project, Path.Combine(output, name, "Assets", "Editor", "OmniInspection"), entries);
        File.WriteAllText(Path.Combine(output, "使い方.md"), """
            # Omni サンプル検証の追加ファイル

            ダウンロードした同じ版のサンプルを展開し、この配布物の対応するサンプルフォルダーから
            Assets/Editor/OmniInspection を、そのUnityプロジェクトの同じ相対パスにコピーします。
            UnityのSceneビューで測定対象の位置に説明が表示されます。各シーンの元のSHA-256を
            同梱の OmniInspectionCatalog.json で確認できます。

            rsuv の Agora では、描画モードを切り替える前に Tools > Omni > Agoraの検証状態を適用 を実行します。
            元のランダム生成処理を個体IDごとのシードで再現し、時刻1秒の姿勢を確認できます。
            この操作は読み込んだシーンの一時状態に適用され、シーンを保存する必要はありません。
            """, new UTF8Encoding(false));
        Console.WriteLine($"{samples.Count} サンプル、{samples.Values.Sum(entries => entries.Length)} シーンの追加ファイルを出力しました。{output}");
        return 0;
    }

    private static void RequireNewOutput(string corpus, string output)
    {
        string relativeOutput = Path.GetRelativePath(corpus, output);
        if (Path.Exists(output) || relativeOutput == "." ||
            (!Path.IsPathRooted(relativeOutput) && !relativeOutput.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            throw new ArgumentException("確認用の出力には、サンプル原本の外にある新規フォルダーを指定してください。");
    }

    public static int Inject(string project, string sample, string ledger, string destination)
    {
        destination = Path.GetFullPath(destination);
        var entries = Describe(destination, ReadLedger(ledger).Where(entry => entry.Key.Sample == sample)).ToArray();
        if (entries.Length == 0) throw new InvalidDataException("指定サンプルのシーンが台帳にありません。" + sample);
        string kit = Install(project, destination, entries);
        Console.WriteLine($"{sample} {entries.Length} シーンの検証ファイルを追加しました。{kit}");
        return 0;
    }

    private static Dictionary<(string Sample, string Scene), string> ReadLedger(string ledger)
    {
        using var csv = new TextFieldParser(ledger);
        csv.SetDelimiters(",");
        string[] headers = csv.ReadFields() ?? throw new InvalidDataException("シーン台帳が空です。");
        int sampleField = Array.IndexOf(headers, "サンプル");
        int sceneField = Array.IndexOf(headers, "シーンパス");
        int scopeField = Array.IndexOf(headers, "新候補の対象外理由");
        int statusField = Array.IndexOf(headers, "計測判定");
        int reasonField = Array.IndexOf(headers, "画像リンク・理由");
        if (sampleField < 0 || sceneField < 0)
            throw new InvalidDataException("シーン台帳にサンプルとシーンパスの列が必要です。");

        var entries = new Dictionary<(string Sample, string Scene), string>();
        while (csv.ReadFields() is { } row)
        {
            string sample = row[sampleField];
            string scene = row[sceneField];
            if (!Regex.IsMatch(sample, "^[a-z0-9]+$") || !scene.StartsWith("Assets/", StringComparison.Ordinal) ||
                !scene.EndsWith(".unity", StringComparison.Ordinal) ||
                scene.Split('/').Any(part => part is "" or ".." or "." || part.Contains('\\') || part.Contains(':')))
                throw new InvalidDataException($"台帳のシーンパスが無効です。{sample}/{scene}");
            string exclusion = scopeField >= 0 ? row[scopeField] :
                statusField >= 0 && reasonField >= 0 && row[statusField] == "対象外" ? row[reasonField] : "";
            entries.Add((sample, scene), exclusion);
        }
        if (entries.Count == 0) throw new InvalidDataException("台帳にシーンがありません。");
        return entries;
    }

    private static IEnumerable<Entry> Describe(string destination, IEnumerable<KeyValuePair<(string Sample, string Scene), string>> rows)
    {
        foreach (var row in rows)
        {
            var (sample, scene) = row.Key;
            string path = Path.Combine(destination, scene);
            string hash = Hash(path);
            yield return new Entry(sample, scene, hash, hash, Guide(sample, Path.GetFileNameWithoutExtension(scene), row.Value));
        }
    }

    private static string Install(string project, string destination, Entry[] entries)
    {
        if (!File.Exists(Path.Combine(destination, "ProjectSettings/ProjectVersion.txt")))
            throw new InvalidDataException("Unityプロジェクトが見つかりません。" + destination);
        string editor = Path.Combine(destination, "Assets", "Editor");
        string kit = Path.Combine(editor, "OmniInspection");
        if (Path.Exists(kit) || File.Exists(Path.Combine(editor, "SampleInspectionOverlay.cs")))
            throw new InvalidOperationException("既存の検証ファイルと重複するため、新規のプロジェクトに追加してください。");
        Directory.CreateDirectory(editor);
        string staging = Path.Combine(editor, ".omni-inspection-" + Guid.NewGuid().ToString("N"));
        WriteKit(project, staging, entries);
        Directory.Move(staging, kit);
        return kit;
    }

    private static void WriteKit(string project, string output, Entry[] entries)
    {
        Directory.CreateDirectory(output);
        File.Copy(Path.Combine(project, "Assets/Developer/Editor/ProjectAutomation/SampleInspectionOverlay.cs"),
            Path.Combine(output, "SampleInspectionOverlay.cs"));
        File.Copy(Path.Combine(project, "Tools/SampleProjectAcceptance/SampleRsuvInput.cs"),
            Path.Combine(output, "SampleRsuvInput.cs"));
        WriteJson(Path.Combine(output, "OmniInspectionCatalog.json"), new { scenes = entries });
    }

    private static void CopyTree(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.EnumerateFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        foreach (string directory in Directory.EnumerateDirectories(source))
            CopyTree(directory, Path.Combine(destination, Path.GetFileName(directory)));
    }

    private static string Hash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static void WriteJson(string path, object value) =>
        File.WriteAllText(path, JsonSerializer.Serialize(value, ReadableJson) + "\n", new UTF8Encoding(false));

    private static string[] Guide(string sample, string scene, string outOfScope)
    {
        const string modes = "切替　標準 → 対数 → 再変換 → 標準へ復元 → 対数を再適用";
        string title = $"{sample} / {scene}";
        if (!string.IsNullOrWhiteSpace(outOfScope)) return [title, "正式画像判定の対象外　" + outOfScope];
        if (scene == "LargeWorld")
        {
            string[] rows = ["上から 10 m・100 m・1 km・10 km・50 km",
                "赤い測定窓の左列　板間隔は距離の1/10,000（1 mm・1 cm・10 cm・1 m・5 m）",
                "赤い測定窓の右列　板間隔は左列の1/100（10 µm・0.1 mm・1 mm・1 cm・5 cm）",
                "赤が手前、青が奥。左列最上段の下辺で板の重なり方を確認。",
                "オレンジは一辺1 mの立方体。すべて前方20 m。横・縦とも3 m間隔。",
                "オレンジの中心までの直線距離 [m]　画像の左から右へ各行を読む"];
            string[] distances = new[] { 6, 3, 0, -3, -6 }.Select((y, i) => $"上から{i + 1}行　" +
                string.Join("　", new[] { 16, 13, 10, 7, 4 }.Select(z => Math.Sqrt(20 * 20 + y * y + z * z)
                    .ToString("F2", CultureInfo.InvariantCulture)))).ToArray();
            return [title, modes, .. rows, .. distances];
        }

        string condition = (sample, scene) switch
        {
            (_, "SSAO") => "建物の陰影と輪郭を比較。建物の縁の差は位置と色を確認。",
            (_, "TrailEffect") => "Trailを表示・非表示・再表示し、固定時刻の軌跡と背景の遮蔽を比較。",
            (_, "KeepFrame") => "画面保持の発動前後と解除後を比較。保持された画面と更新された画面を確認。",
            (_, "GlitchEffect") => "Glitchを発動した画像とエフェクトを切った画像を比較。効果の範囲と深度比較を確認。",
            (_, "DistortTunnel") => "通常距離と近距離で各2時点を比較。歪みと噴射の軌跡が描画されるか確認。",
            (_, "OasisScene") => "固定した2時点で水面反射、遠景の霧、ヤシの影の位置と色を比較。",
            (_, "TerminalScene") => "同じ視点で遠景の境界、照明、標準復元と再適用時の安定性を比較。",
            ("grass", _) => "通常視点と近景。草の密度、葉の重なり、影ありの画像を比較。影なしは切り分け用。",
            ("outline", _) => "輪郭を表示・非表示・再表示し、線の太さ、物体内部の漏れ、遮蔽、復元を比較。",
            ("shadingrate", "MDI-Demo") => "草とトラクターの間接描画を確認。距離を変えた対照では草のLOD0とLOD1の件数を比較。",
            ("shadingrate", "LOD") => "草のLOD1メッシュの形と色を比較。対象の表示・非表示で実際に描画されたことを確認。",
            ("toon", "KageBall") => "球の下側の輪郭と床に落ちる影を比較。それぞれの形と位置を確認。",
            ("toon", "MirrorTest") => "ミラー内の像、変換結果、標準へ戻したときの素材参照を確認。",
            ("urpfog", "TransparentScene") => "透明物の手前と奥の霧を比較。ベース・オーバーレイカメラの撮影を確認。",
            ("urpfog", _) => "地平線と遠景の霧を比較。遠端を揃えた画像で境界差を切り分ける。",
            ("volumetric", _) => "画角と時刻を固定して、霧の手前と奥の濃さを比較。透視と正投影を確認。",
            ("water", _) => "水面と遮蔽物を表示・非表示・復帰し、反射と遮蔽の寄与を確認。",
            ("vfx", _) => "VFXが発生する固定時刻を比較。背景から効果が区別できることを確認。",
            ("shadergraph", _) => "対応パイプラインと実際の描画、変換後の素材、標準への復元を確認。",
            ("rsuv", "Agora") => "固定視点・時刻で髪の自己影と周囲の光を比較し、標準撮影も反復。",
            ("rsuv", "LookDev") => "固定視点・時刻の表示を比較。標準撮影を反復して安定性を確認。",
            ("fantasy", "Demo") => "標準撮影の安定性を確認してから水面・地形・影を比較。",
            ("fantasy", "Loader") => "Playerで追加シーンのロード先と描画開始を確認。",
            _ => "同じシーン・カメラ・撮影条件で描画方式を切り替え、色・境界と標準へ戻ることを確認。",
        };
        return [title, modes, condition];
    }
}
