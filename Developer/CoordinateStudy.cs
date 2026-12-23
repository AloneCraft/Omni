using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Omni.Developer;

// Rebuild each table from the original evidence. Do not package unrelated files from D32Lab.
internal static class CoordinateStudy
{
    record Run(string Kind, string Name, string Label, string Id);
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string Esc(string value) => WebUtility.HtmlEncode(value);

    public static void Write(string manifest, string lab, string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (Directory.Exists(folder) || File.Exists(folder+".zip"))
            throw new IOException("Use a new output directory");
        var lines = File.ReadAllLines(manifest);
        if (lines.FirstOrDefault()!="kind,name,label,run") throw new InvalidDataException("Run list header");
        var runs = lines.Skip(1).Select(line =>
        {
            string[] f = line.Split(',');
            if (f.Length != 4 || !Regex.IsMatch(f[1], "^[a-zA-Z0-9_-]+$") ||
                string.IsNullOrWhiteSpace(f[2]) || f[0] is not ("update" or "timing" or "phase" or "stages") ||
                (f[0]=="update" ? f[3].Length!=0 : !Regex.IsMatch(f[3], @"^\d{8}-\d{6}-\d{3}$")))
                throw new InvalidDataException(line);
            return new Run(f[0],f[1],f[2],f[3]);
        }).ToDictionary(x=>x.Name,StringComparer.OrdinalIgnoreCase);
        var draws = runs.Values.Where(x=>x.Kind!="update").ToArray();
        var updates = runs.Values.Where(x=>x.Kind=="update").ToArray();
        if (updates.Length==0 || !draws.Any(x=>x.Kind=="phase") || !draws.Any(x=>x.Kind=="timing") ||
            draws.Select(x=>x.Id).Distinct().Count()!=draws.Length)
            throw new InvalidDataException("Expected distinct drawing runs, timing, E25 and coordinate samples");
        string FileFor(string name) => Path.Combine(folder,name);
        string Root(Run run) => Path.Combine(lab,"LW","TestResults","LargeWorldProduct",run.Id);
        string Log(Run run) => Path.Combine(lab,run.Name+".log");
        var device = File.ReadLines(Path.Combine(Root(draws[0]),"device.txt")).First().Split(" H2=")[0];
        foreach (var run in runs.Values)
        {
            string[] log = File.ReadAllLines(Log(run));
            string engine = log.Single(x=>x.StartsWith("Initialize engine version: ")).Split(' ')[3];
            string gpu = log.Single(x=>x.TrimStart().StartsWith("Renderer:")).Split(':',2)[1].Trim().Split(" (ID=")[0];
            if (device != $"{engine} Direct3D12 {gpu}") throw new InvalidDataException(run.Name+": device mismatch");
            if (run.Kind=="update") continue;
            string info = File.ReadLines(Path.Combine(Root(run),"device.txt")).First();
            string metric = run.Kind=="stages" ? "stages-d32" : "six";
            if (!info.StartsWith(device+" H2=True ",StringComparison.Ordinal) ||
                !info.EndsWith($" timing={run.Kind!="phase"} metric=E25-v2-{metric}",StringComparison.Ordinal) ||
                (run.Kind=="stages" && !info.Contains(" BRG=True ")) ||
                !log.Contains("-force-d3d12") || !log.Any(x=>x.TrimStart().StartsWith("Version:") && x.Contains("Direct3D 12")) ||
                !log.Contains("LargeWorld product saved TestResults/LargeWorldProduct/"+run.Id))
                throw new InvalidDataException(run.Name+": condition or log mismatch");
        }
        string coordinates = FileFor("coordinates.csv");
        CoordinateUpdateReport.Write(coordinates, updates.Select(x=>Path.Combine(lab,x.Name+".xml")));
        var page = new StringBuilder(Header);
        page.Append($"<p>{Esc(device)}　<a href='coordinates.csv'>座標更新 CSV</a>　<a href='runs.json'>試行一覧 JSON</a></p>");
        page.Append("<nav><a href='#updates'>座標更新</a>　<a href='#phase'>二枚板の E25</a>　<a href='#timing'>描画時間と転送</a></nav>");
        page.Append("<h2 id='updates'>座標変更から常駐データの更新まで</h2><p>各条件64回。カメラ描画と物体を動かす操作は時間外。転送量は SetData に渡した長さの平均。横棒は同じ表の列ごとに最大値を100%とする線形目盛です。未計測は「—」で示します。</p>");
        var values = Read(coordinates).ToArray();
        page.Append("<p>子1個の表は静止時と小さな更新を同じ目盛で比較します。行列比較の後に調べた変更フラグと論理対象の件数を分けて表示します。変更番号の一覧を処理する費用は CPU 時間に含みます。ジョブ完了は平均値で、CPU 中央値から差し引くことはできません。</p>");
        foreach (var group in values.GroupBy(v=>v["objects"]).OrderByDescending(g=>int.Parse(g.Key,Inv)))
        {
            page.Append($"<h3>子 {int.Parse(group.Key,Inv):N0} 個</h3>");
            var ordered = group.OrderBy(v=>v["source"] switch {"still"=>0,"parent"=>2,_=>1})
                .ThenBy(v=>int.Parse(v["movedChildren"],Inv)).ToArray();
            var sparse = ordered.Where(v=>v["source"]=="still" ||
                (v["source"]=="children" && v["movedChildren"]=="1")).ToArray();
            page.Append("<h4>静止と子1個の移動</h4>");
            Table(page,sparse,v=>v["source"]=="still"?"静止":"子1個",
                v=>runs[v["run"]].Label+" · "+v["run"],
                [("CPU 中央 ms","medianMs"),("p95 ms","p95Ms"),("p99 ms","p99Ms"),
                 ("ジョブ完了 ms","jobCompleteMeanMs"),("行列比較","matrixChecks"),
                 ("フラグ比較","flagChecks"),("論理対象の走査","radialChecks"),("転送 B","residentBytes")]);
            page.Append("<h4>親の移動を含む全条件</h4>");
            Table(page,ordered,v=>v["source"] switch
                {"still"=>"静止","parent"=>"親のみ",_=>$"子 {int.Parse(v["movedChildren"],Inv):N0} 個"},
                v=>runs[v["run"]].Label+" · "+v["run"],
                [("中央値 ms","medianMs"),("p95 ms","p95Ms"),("p99 ms","p99Ms"),
                 ("行列比較","matrixChecks"),("更新対象","uploadResidents"),("転送 B","residentBytes"),("発行回数","setDataCalls")]);
        }
        page.Append("<h2 id='phase'>LargeWorld　二枚板の E25</h2><p>両方の描画順を平均した誤表示率が25%を超えるすき間と、25%以下になるすき間を記録。詳細には測定限界も含みます。</p>");
        var timing = new List<Dictionary<string,string>>();
        foreach (var run in draws.OrderBy(x=>x.Kind switch {"phase"=>0,"timing"=>1,_=>2}))
        {
            var dir = Root(run);
            var relative = "draw-"+run.Name+".csv";
            string path = FileFor(relative);
            bool brg = File.ReadLines(Path.Combine(dir,"device.txt")).First().Contains(" BRG=True ");
            string title = Esc(run.Label+" · "+(brg?"BRG":"Renderer")+" · "+run.Name);
            if (run.Kind=="phase")
            {
                DepthPhaseReport.Write(path,[Path.Combine(dir,"phase-scan.csv")]);
                page.Append($"<p><a href='draw-{run.Name}.html'>{title}</a></p>");
                foreach (var v in Read(path).Where(v=>v["state"]=="Bracketed" && v["mode"].StartsWith('d')))
                {
                    var (scale,unit) = v["mode"] switch {"d32"=>(1000,"mm"),"d24"=>(100,"cm"),_=>(1,"m")};
                    string Gap(string key) => (double.Parse(v[key],Inv)*scale).ToString("G7",Inv);
                    page.Append($"<span>{Esc(v["mode"].ToUpperInvariant())}　距離 {Esc(v["distanceM"])} m　{Gap("failM")} ～ {Gap("passM")} {unit}</span> ");
                }
            }
            else
            {
                if (timing.Count==0)
                    page.Append("<h2 id='timing'>LargeWorld　描画時間と転送</h2><p>各リンクに全条件の巡別集計を収録。標準深度は常に通常 Renderer。GPU 欠測を0 msで補っていません。相対転送は BRG の物体別データのみを計上しています。</p>");
                DepthTiming.Write(path,[Path.Combine(dir,"timing.csv")],Log(run));
                page.Append($"<a class='link' href='draw-{run.Name}.html'>{title}</a> ");
                if (run.Kind=="stages")
                    page.Append($"<a href='draw-{run.Name}.stages.csv'>処理別 CSV</a>　<a href='draw-{run.Name}.segments.csv'>区間別 CSV</a> ");
                foreach (var v in Read(path))
                {
                    if (run.Kind=="stages" && (v["mode"]!="d32" || v["brg"]!="True" || v["h2"]!="True"))
                        throw new InvalidDataException(run.Name+": expected H2 D32 BRG");
                    v["name"]=run.Name;
                    if (v["runs"]!=run.Id) throw new InvalidDataException(run.Name);
                    v["relative"] = v["brg"]=="True" ? Average(v,"relativeBytesTotal") : "";
                    v["constants"] = Average(v,"h2BytesTotal");
                    timing.Add(v);
                }
            }
        }
        foreach (var g in timing.GroupBy(v=>(v["objects"],v["motion"])))
        {
            var motion = g.Key.Item2 switch {"still"=>"静止","translate"=>"平行移動","rotate"=>"回転",var m=>Esc(m)};
            var open = g.Key.Item2=="translate" ? " open" : "";
            page.Append($"<details{open}><summary>{Esc(g.Key.Item1)} 物体　{motion}</summary>");
            Table(page,g.OrderBy(v=>v["mode"]).ThenBy(v=>v["brg"]).ToArray(),
                v=>v["mode"].ToUpperInvariant()+" · "+(v["brg"]=="True"?"BRG":"Renderer"),
                v=>runs[v["name"]].Label+" · "+v["name"],
                [("CPU 中央 ms","cpuMedianMs"),("GPU 中央 ms","gpuMedianMs"),("GPU 欠測 %","gpuMissingPct"),
                 ("相対 B/フレーム","relative"),("H2 表 B/フレーム","constants")]);
            page.Append("</details>");
        }
        File.WriteAllText(FileFor("index.html"),page.Append("</main>").ToString());
        File.WriteAllText(FileFor("runs.json"),JsonSerializer.Serialize(new {device, runs=runs.Values},new JsonSerializerOptions{WriteIndented=true}));
        ZipFile.CreateFromDirectory(folder,folder+".zip");
        Console.WriteLine(folder+".zip");
    }

    static string Average(Dictionary<string,string> v,string key) =>
        (double.Parse(v[key],Inv)/int.Parse(v["samples"],Inv)).ToString("R",Inv);

    // Only simple, numeric CLI summaries generated above are consumed here.
    static IEnumerable<Dictionary<string,string>> Read(string path)
    {
        using var reader=File.OpenText(path);
        var header=reader.ReadLine()!.Split(',');
        while (reader.ReadLine() is string line)
        {
            var parts=line.Split(',');
            if (parts.Length!=header.Length) throw new InvalidDataException(path);
            yield return header.Zip(parts).ToDictionary(p=>p.First,p=>p.Second);
        }
    }

    static void Table(StringBuilder page,Dictionary<string,string>[] rows,
        Func<Dictionary<string,string>,string> label,Func<Dictionary<string,string>,string> trial,
        (string Label,string Key)[] columns)
    {
        double? Value(Dictionary<string,string> row,string key) =>
            row[key] is "" or "NaN" ? null : double.Parse(row[key],Inv);
        var max=columns.ToDictionary(c=>c.Key,c=>rows.Max(r=>Value(r,c.Key)) ?? 0);
        page.Append("<section><table><thead><tr><th>条件</th>");
        foreach (var col in columns) page.Append($"<th>{col.Label}</th>");
        page.Append("</tr></thead><tbody>");
        foreach (var row in rows)
        {
            page.Append($"<tr><th>{Esc(label(row))}<small>{Esc(trial(row))}</small></th>");
            foreach (var col in columns)
            {
                if (Value(row,col.Key) is not double v) {page.Append("<td>—</td>");continue;}
                double percent=max[col.Key]==0 ? 0 : v/max[col.Key]*100;
                page.Append(FormattableString.Invariant($"<td title='{v:R}'>{v:#,0.#####}<i style='width:{percent:0.######}%'></i></td>"));
            }
            page.Append("</tr>");
        }
        page.Append("</tbody></table></section>");
    }

    const string Header = """
        <!doctype html><html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
        <title>Omni | 座標更新と描画の比較</title><style>
        body{margin:0;background:#f3f6f8;color:#172f45;font:15px/1.55 system-ui,sans-serif}
        main{max-width:1350px;margin:auto;padding:3vw}h1{font-size:clamp(25px,4vw,42px);margin:0}h2{margin-top:2em}
        section{overflow:auto;max-height:75vh}table{border-spacing:0;width:100%;background:white;text-align:right;font-variant-numeric:tabular-nums}
        th,td{padding:10px 14px;white-space:nowrap;border-bottom:1px solid #dde6ec}th:first-child{text-align:left}
        thead th{position:sticky;top:0;background:#193953;color:white}small{display:block;color:#496276;font-weight:400}
        td{min-width:85px}i{display:block;background:#147e89;height:5px;margin-top:4px;border-radius:2px}
        td:nth-last-child(2) i{background:#b9501c}tr:hover{background:#eef9fa}a{color:#05697a}
        summary{cursor:pointer;font-weight:700;padding:13px;background:#dfebef;margin-top:14px}
        span,.link{display:inline-block;background:white;padding:8px 12px;margin:4px 0}
        </style><main><h1>Omni　座標更新と描画の比較</h1>
        """;
}
