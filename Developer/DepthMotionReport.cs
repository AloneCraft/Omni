using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Omni.Verification;

namespace Omni.Developer;

/// <summary>LargeWorld の完成済みの移動試行を照合し、撮影順と試行を分離したまま比較する。</summary>
internal static class DepthMotionReport
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const string Summary = DepthRecordColumns.MotionSummary;
    private const string Samples = DepthRecordColumns.MotionSamples;

    private sealed record Row(string Source, string Raw, Dictionary<string,string> Fields)
    {
        public string this[string name] => Fields[name];
        public double Number(string name) =>
            double.TryParse(this[name], NumberStyles.Float, Inv, out double n) && double.IsFinite(n)
                ? n : throw new InvalidDataException($"{Source} invalid {name}");
        public int Count(string name) =>
            int.TryParse(this[name], NumberStyles.None, Inv, out int n)
                ? n : throw new InvalidDataException($"{Source} invalid {name}");
        public void Verify(string name, double value)
        {
            if (Math.Abs(Number(name) - value) > 1e-10)
                throw new InvalidDataException($"{Source} {name}={this[name]}, expected {value.ToString("R",Inv)}");
        }
        public (float,float,float,float) Packet =>
            ((float)Number("packetX"), (float)Number("packetY"), (float)Number("packetZ"), (float)Number("packetW"));
    }

    private sealed record Result(string Run, bool H2, bool BrgRun, Row Data, double Front, double Back,
        double[] Errors, double[] Flips, double Mean, string Maps = "", double StepM = 0);

    private static Row[] Read(string path, string header)
    {
        using var reader = File.OpenText(path);
        if (reader.ReadLine()!=header) throw new InvalidDataException("Unexpected header: "+path);
        var names = header.Split(',');
        var rows = new List<Row>();
        while (reader.ReadLine() is string line)
        {
            var values = line.Split(',');
            var source = $"{path}:{rows.Count+2}";
            if (names.Length != values.Length) throw new InvalidDataException("Invalid row: "+source);
            rows.Add(new Row(source, line, names.Zip(values).ToDictionary(p=>p.First,p=>p.Second)));
        }
        return rows.ToArray();
    }

    public static void Write(string output, IEnumerable<string> files)
    {
        var paths = files.Select(Path.GetFullPath).ToArray();
        if (paths.Length == 0) throw new ArgumentException("No motion-summary.csv inputs.");
        var destination = Path.GetFullPath(output);
        bool named = Path.GetExtension(destination).ToLowerInvariant() is ".csv" or ".html";
        string csv = named ? Path.ChangeExtension(destination,".csv") : Path.Combine(destination,"motion-comparison.csv");
        string html = named ? Path.ChangeExtension(destination,".html") : Path.Combine(destination,"index.html");
        var runs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<Result>();
        var notes = new List<string>();
        string? device = null;
        foreach (string path in paths)
        {
            string root = Path.GetDirectoryName(path)!;
            string run = Path.GetFileName(root);
            if (!Path.GetFileName(path).Equals("motion-summary.csv",StringComparison.OrdinalIgnoreCase) ||
                !Regex.IsMatch(run, @"^[a-zA-Z0-9_][a-zA-Z0-9_.-]*$") || !runs.Add(run))
                throw new InvalidDataException("Invalid or duplicate motion run: "+path);
            if (Path.GetDirectoryName(csv)!.Equals(root,StringComparison.OrdinalIgnoreCase) &&
                (Path.GetFileName(csv).Equals("motion.csv",StringComparison.OrdinalIgnoreCase) ||
                 csv.Equals(path,StringComparison.OrdinalIgnoreCase) ||
                 csv.EndsWith("-motion-spatial.csv",StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Output overlaps motion evidence.");
            var completed = File.ReadAllText(Path.Combine(root,"completed.txt")).Trim();
            if (!DateTime.TryParseExact(completed,"O",Inv,DateTimeStyles.RoundtripKind,out var end) ||
                end.Kind != DateTimeKind.Utc) throw new InvalidDataException("Incomplete run: "+root);
            var info = File.ReadLines(Path.Combine(root,"device.txt")).First();
            bool six = info.EndsWith(" metric=E25-v2-six",StringComparison.Ordinal);
            var m = Regex.Match(info,@"^(.+) H2=(True|False) BRG=(True|False) timing=False metric=E25-v2(-six)?$");
            if (!m.Success) throw new InvalidDataException("Unexpected motion configuration: "+info);
            device ??= m.Groups[1].Value;
            if (device != m.Groups[1].Value) throw new InvalidDataException("Different Unity version or GPU: "+info);
            bool h2 = bool.Parse(m.Groups[2].Value), brg = bool.Parse(m.Groups[3].Value);
            if (six && !h2) throw new InvalidDataException("Six-format motion requires H2: "+root);
            var formats = six ? DepthReachReport.ReadFormats(root,brg) : null;
            var steps = six ? File.ReadLines(Path.Combine(root,"formats.csv")).Skip(1)
                .Select(line=>line.Split(',')).Where(v=>v[9]=="Matched" && v[0].StartsWith("d",StringComparison.Ordinal))
                .ToDictionary(v=>v[0],v=>Math.Pow(2,double.Parse(v[8],Inv))-1) : null;
            string[] modes = formats == null ? ["standard","d24","d32"] :
                formats.Where(p=>p.Value=="Matched").Select(p=>p.Key).ToArray();
            if (formats != null)
                foreach (var pair in formats.Where(p=>p.Value!="Matched"))
                    notes.Add($"{run} ｜ {pair.Key} ｜ 未測定 {pair.Value}");
            string limitPath = Path.Combine(root,"motion-limit.csv");
            if (six && modes.Contains("standard16"))
            {
                var limits = File.ReadAllLines(limitPath);
                if (limits.Length!=2 || limits[0]!="mode,state,samples" ||
                    limits[1]!="standard16,ClearCodeLimit,144")
                    throw new InvalidDataException("Invalid standard D16 motion limit: "+limitPath);
                notes.Add($"{run} ｜ 標準 D16 は 50 km で背景のクリア値と衝突。144 地点の実測を表示します。");
            }
            string gapsPath = Path.Combine(root,"motion-gaps.csv");
            var gaps = modes.ToDictionary(mode=>mode,mode=>.05078125);
            if (File.Exists(gapsPath))
            {
                var gapLines = File.ReadAllLines(gapsPath);
                if (gapLines.Length!=modes.Length) throw new InvalidDataException("Incomplete motion gaps: "+gapsPath);
                var seen = new HashSet<string>();
                foreach (string line in gapLines)
                {
                    var pair = line.Split(',');
                    if (pair.Length!=2 || !gaps.ContainsKey(pair[0]) || !seen.Add(pair[0]) ||
                        !double.TryParse(pair[1],NumberStyles.Float,Inv,out double gap) || !(gap>0 && gap<50000))
                        throw new InvalidDataException("Invalid motion gap: "+line);
                    gaps[pair[0]] = gap;
                }
            }
            var summaries = Read(path,Summary);
            bool rotate = summaries.Any(row => row["phase"] == "rotate");
            bool replay = File.ReadLines(Path.Combine(root,"device.txt")).Contains("residentReplay=True");
            if (replay && (!six || !brg || rotate)) throw new InvalidDataException("Invalid resident replay: "+root);
            string[] phases = rotate ? new[] {"rotate","rotateStop"} : new[] {"move","stop"};
            var frames = Read(Path.Combine(root,"motion.csv"),Samples);
            if (summaries.Length != modes.Length*2 || frames.Length != modes.Length*(128+16))
                throw new InvalidDataException("Incomplete motion data: "+root);
            if (six) DepthReachReport.VerifyFrames(root, modes.ToDictionary(m => m, _ => 144), brg,
                modes.ToDictionary(m => m, m => frames.Where(f => f["mode"] == m).Select(f => f.Count("lastReceipt")).ToArray()));
            foreach (string mode in modes)
            {
                string replayPath = Path.Combine(root,mode+"-resident.csv");
                if (replay && mode.StartsWith("d",StringComparison.Ordinal))
                    notes.Add($"{run} ｜ {mode} ｜ " + VerifyResident(replayPath));
                else if (File.Exists(replayPath))
                    throw new InvalidDataException("Unexpected resident replay: "+replayPath);
                Row? previous = null;
                string mapPath = Path.Combine(root,mode+"-motion-spatial.csv");
                var spatial = six || File.Exists(mapPath) ? Read(mapPath,
                    "phase,x,y,overlap,common,fbWrong,bfWrong,fbRedToBlue,fbBlueToRed,bfRedToBlue,bfBlueToRed,fbLongestWrong,bfLongestWrong") : null;
                if (spatial != null && spatial.Any(p => !phases.Contains(p["phase"])))
                    throw new InvalidDataException("Unknown phase: "+mapPath);
                foreach (string phase in phases)
                {
                    bool Matches(Row row) => row["mode"] == mode && row["phase"] == phase;
                    var s = summaries.Single(Matches);
                    var samples = frames.Where(Matches).ToArray();
                    bool standard = mode.StartsWith("standard",StringComparison.Ordinal);
                    if (s["brg"] != (brg && !standard).ToString())
                        throw new InvalidDataException("BRG disagreement: "+s.Source);
                    s.Verify("distanceM",50000);
                    double requested = gaps[mode];
                    double actual = standard ? (double)(float)(50000d+requested)-50000d : requested;
                    if (actual<=0) throw new InvalidDataException("Unrepresentable gap: "+s.Source);
                    s.Verify("requestedGapM",requested);
                    s.Verify("actualGapM",actual);
                    var result = Verify(run,h2,brg,s,samples,ref previous) with {
                        StepM = (steps?.GetValueOrDefault(mode) ?? 0)*s.Number("distanceM") };
                    results.Add(spatial == null ? result : result with {
                        Maps = Map(spatial.Where(p => p["phase"] == phase).ToArray(),s,samples) });
                }
            }
        }
        var sorted = results.OrderBy(x=>x.Data["phase"]).ThenBy(x=>x.Data["mode"])
            .ThenBy(x=>x.BrgRun).ThenBy(x=>x.H2).ThenBy(x=>x.Run).ToArray();
        Directory.CreateDirectory(Path.GetDirectoryName(csv)!);
        var lines = sorted.Select(r=>FormattableString.Invariant(
            $"{r.Run},{r.H2},{r.BrgRun},{r.Front:R},{r.Back:R},{r.Data.Raw}"));
        File.WriteAllLines(csv,lines.Prepend("run,h2Enabled,brgRequested,frontFirstErrorMean,backFirstErrorMean,"+Summary));
        File.WriteAllText(html,Render(sorted,device!,Path.GetFileName(csv),notes),new UTF8Encoding(false));
        Console.WriteLine($"{runs.Count} motion runs verified: {html} {csv}");
    }

    private static string VerifyResident(string path)
    {
        var rows = Read(path,"order,sample,xM,owned,visible,commands,relativeBytes,generation,sequence,reference,observed");
        if (rows.Length != 256) throw new InvalidDataException("Incomplete resident replay: "+path);
        int[] reused = [0,0];
        for (int i=0; i<rows.Length; i++)
        {
            var r = rows[i];
            int order = i/128, sample = i%128;
            if (r.Count("order")!=order || r.Count("sample")!=sample || (float)r.Number("xM")!=sample*.021173f ||
                r.Count("owned")!=2 || r.Count("visible")<2 || r.Count("commands")<1 ||
                !Regex.IsMatch(r["reference"],"^[a-fA-F0-9]{32}$") || r["reference"]!=r["observed"] ||
                r.Count("generation")==0 || r.Count("sequence")==0 || sample>0 &&
                (r["generation"]!=rows[i-1]["generation"] || r.Count("sequence")<=rows[i-1].Count("sequence") ||
                 r.Count("relativeBytes") is not (96 or 128)))
                throw new InvalidDataException("Invalid resident replay: "+r.Source);
            if (sample>0 && r.Count("relativeBytes")==96) reused[order]++;
        }
        if (reused.Min()==0) throw new InvalidDataException("No exponent reuse in both orders: "+path);
        return $"両順の全画面の色が各128地点で一致。指数再利用は手前先 {reused[0]}/127、奥先 {reused[1]}/127。";
    }

    private static Result Verify(string run, bool h2, bool brg, Row s, Row[] frames, ref Row? previous)
    {
        bool moving = s["phase"] is "move" or "rotate";
        bool rotate = s["phase"] is "rotate" or "rotateStop";
        int n = moving ? 128 : 16;
        if (frames.Length!=n) throw new InvalidDataException("Missing frames: "+s.Source);
        s.Verify("validSamples",n);
        s.Verify("distinctInputs",moving ? n : 1);
        if (frames.Select(f=>f.Packet).Distinct().Count()!=s.Count("distinctInputs"))
            throw new InvalidDataException("Unexpected camera packet count: "+s.Source);
        var errors = new double[n];
        var areas = new int[n];
        var flips = new double[n];
        double front = 0, back = 0;
        long pixels = 0, wrong = 0, shared = 0, fb = 0, bf = 0, redBlue = 0, blueRed = 0;
        int changed = 0, last = -1, coverage = 0;
        for (int i=0; i<n; i++)
        {
            Row f = frames[i];
            if (f.Count("sample")!=i || f["brg"]!=s["brg"] ||
                (float)f.Number("cameraXM")!=(rotate ? 0 : (moving ? i : 127)*.021173f) ||
                (!moving && f.Packet != previous!.Packet))
                throw new InvalidDataException("Unexpected position: "+f.Source);
            if (rotate && moving)
            {
                var (x,y,z,_) = f.Packet;
                var (x0,_,z0,_) = frames[0].Packet;
                double angle = Math.Atan2(x*z0-z*x0, x*x0+z*z0);
                if (Math.Abs(x*x+y*y+z*z-1)>1e-5 || Math.Abs(y)>1e-5 ||
                    Math.Abs(angle-i*.0008*Math.PI/180)>1e-6)
                    throw new InvalidDataException("Unexpected view direction: "+f.Source);
            }
            foreach (var key in new[]{"distanceM","requestedGapM","actualGapM"}) f.Verify(key,s.Number(key));
            int area=f.Count("overlap"), a=f.Count("frontFirstWrong"), b=f.Count("backFirstWrong");
            int common=f.Count("common"), entered=f.Count("entered"), left=f.Count("left");
            int ar=f.Count("fbRedToBlue"), ab=f.Count("fbBlueToRed"), br=f.Count("bfRedToBlue"), bb=f.Count("bfBlueToRed");
            if (area is <100 or >1280*720 || a>area || b>area ||
                f.Count("ordered")+f.Count("ties")+f.Count("reversed")!=area ||
                f.Count("orderDependent")>area || ar+ab>common || br+bb>common ||
                (previous==null ? common+entered+left!=0 :
                    common==0 || common+entered!=area || common+left!=previous.Count("overlap")))
                throw new InvalidDataException("Invalid motion counts: "+f.Source);
            areas[i]=area;
            f.Verify("orderedRate",(double)f.Count("ordered")/area);
            f.Verify("tieRate",(double)f.Count("ties")/area);
            f.Verify("reversedRate",(double)f.Count("reversed")/area);
            f.Verify("orderDependentRate",(double)f.Count("orderDependent")/area);
            errors[i]=(a+b)/(2.0*area);
            f.Verify("errorRate",errors[i]);
            front+=(double)a/area;
            back+=(double)b/area;
            pixels+=area;
            wrong+=a+b;
            if (common>0)
            {
                f.Verify("fbFlipRate",(ar+ab)/(double)common);
                f.Verify("bfFlipRate",(br+bb)/(double)common);
                f.Verify("redToBlueRate",(ar+br)/(2.0*common));
                f.Verify("blueToRedRate",(ab+bb)/(2.0*common));
                flips[i]=(ar+ab+br+bb)/(2.0*common);
                f.Verify("flipRate",flips[i]);
                if (flips[i]>0) { changed++; last=i; }
            }
            else if (new[]{"fbFlipRate","bfFlipRate","redToBlueRate","blueToRedRate","flipRate"}.Any(k=>f[k].Length>0))
                throw new InvalidDataException("Unexpected rate with no common pixels: "+f.Source);
            if (entered+left>0) coverage++;
            shared+=common;
            fb+=ar+ab;
            bf+=br+bb;
            redBlue+=ar+br;
            blueRed+=ab+bb;
            previous=f;
        }
        s.Verify("overlap",pixels);
        s.Verify("common",shared);
        s.Verify("errorWeighted",wrong/(2.0*pixels));
        var sorted = errors.Order().ToArray();
        double mean = Omni.Verification.DepthPhaseSummary.Calculate(errors,areas).Mean;
        s.Verify("errorMean",mean);
        s.Verify("errorBest",sorted[0]);
        s.Verify("errorWorst",sorted[^1]);
        s.Verify("errorVariance",errors.Average(e=>(e-mean)*(e-mean)));
        foreach (var (name,p) in new[]{("errorMedian",.5),("errorP90",.9),("errorP95",.95),("errorP99",.99)})
        {
            double position = (n-1)*p;
            int lo = (int)position;
            s.Verify(name,sorted[lo]+(sorted[(int)Math.Ceiling(position)]-sorted[lo])*(position-lo));
        }
        s.Verify("fbFlipRate",(double)fb/shared);
        s.Verify("bfFlipRate",(double)bf/shared);
        s.Verify("redToBlueRate",redBlue/(2.0*shared));
        s.Verify("blueToRedRate",blueRed/(2.0*shared));
        s.Verify("flipRate",(fb+bf)/(2.0*shared));
        s.Verify("changedSteps",changed);
        s.Verify("lastChangeStep",last);
        s.Verify("coverageChangedSteps",coverage);
        s.Verify("fbLongestWrong",frames.Max(f=>f.Count("fbLongestWrongSoFar")));
        s.Verify("bfLongestWrong",frames.Max(f=>f.Count("bfLongestWrongSoFar")));
        foreach (var (count,rate) in new[]{("ordered","orderedRate"),("ties","tieRate"),
                     ("reversed","reversedRate"),("orderDependent","orderDependentRate")})
            s.Verify(rate,(double)frames.Sum(f=>(long)f.Count(count))/pixels);
        return new Result(run,h2,brg,s,front/n,back/n,errors,flips,mean);
    }

    private static string Map(Row[] points, Row summary, Row[] frames)
    {
        var seen = new HashSet<(int,int)>();
        foreach (var p in points)
        {
            int x=p.Count("x"), y=p.Count("y"), n=p.Count("overlap"), c=p.Count("common");
            if (x>=1280 || y>=720 || !seen.Add((x,y)) || n==0 || n>frames.Length || c>n ||
                p.Count("fbWrong")>n || p.Count("bfWrong")>n ||
                p.Count("fbLongestWrong")>p.Count("fbWrong") || p.Count("bfLongestWrong")>p.Count("bfWrong") ||
                (long)p.Count("fbRedToBlue")+p.Count("fbBlueToRed")>c ||
                (long)p.Count("bfRedToBlue")+p.Count("bfBlueToRed")>c)
                throw new InvalidDataException("Invalid spatial sample: "+p.Source);
        }
        foreach (string field in new[]{"overlap","common","fbWrong","bfWrong","fbRedToBlue","fbBlueToRed","bfRedToBlue","bfBlueToRed"})
        {
            string source = field switch { "fbWrong"=>"frontFirstWrong", "bfWrong"=>"backFirstWrong", _=>field };
            if (points.Sum(p=>(long)p.Count(field))!=frames.Sum(f=>(long)f.Count(source)))
                throw new InvalidDataException("Spatial total mismatch for "+field+" at "+summary.Source);
        }
        foreach (string field in new[]{"fbLongestWrong","bfLongestWrong"})
            summary.Verify(field,points.Max(p=>p.Count(field)));
        int left=points.Min(p=>p.Count("x")), top=points.Max(p=>p.Count("y"));
        int w=points.Max(p=>p.Count("x"))-left+1, h=top-points.Min(p=>p.Count("y"))+1;
        string Heat(bool changes)
        {
            var paths = new Dictionary<int,StringBuilder>();
            foreach (var line in points.GroupBy(p=>p.Count("y")))
            {
                int end = -1, start = -1, level = -2;
                void Flush()
                {
                    if (start<0) return;
                    if (!paths.TryGetValue(level,out var path)) paths[level]=path=new StringBuilder();
                    path.Append($"M{start-left} {top-line.Key}h{end-start}v1H{start-left}Z");
                }
                foreach (var p in line.OrderBy(p=>p.Count("x")))
                {
                    int x=p.Count("x"), denom=2*p.Count(changes?"common":"overlap");
                    int num=changes ? p.Count("fbRedToBlue")+p.Count("fbBlueToRed")+p.Count("bfRedToBlue")+p.Count("bfBlueToRed")
                        : p.Count("fbWrong")+p.Count("bfWrong");
                    int next=denom==0 ? -1 : (int)Math.Round(100.0*num/denom);
                    if (x!=end || next!=level) { Flush(); start=x; level=next; }
                    end=x+1;
                }
                Flush();
            }
            var svg=new StringBuilder($"<svg width='88' height='88' viewBox='0 0 {w} {h}' shape-rendering='crispEdges'><title>{(changes?"色切替":"誤表示")}　x={left}…{left+w-1}　y={top-h+1}…{top}</title>");
            foreach (var (level,path) in paths)
            {
                string color=level<0 ? "#bcc6d0" : $"hsl({(changes?202:18)},85%,{97-65*level/100}%)";
                svg.Append($"<path fill='{color}' d='{path}'><title>{(level<0?"比較不能":level+"%")}</title></path>");
            }
            return svg.Append("</svg>").ToString();
        }
        return $"<div style='display:flex;gap:4px'>{Heat(false)}{Heat(true)}</div>";
    }

    private static string Render(Result[] results,string device,string csv,List<string> notes)
    {
        static string P(double value) => (value*100).ToString("0.###",Inv)+"%";
        static string Plot(double[] values, int first, string color)
        {
            var points = values.Select((v,i)=>FormattableString.Invariant($"{120.0*i/(values.Length-1):0.##},{32-30*v:0.##}")).Skip(first);
            return $"<svg width='124' height='34' viewBox='-2 0 124 34' aria-hidden='true'><path d='M0 32h120 M0 17h120 M0 2h120' stroke='#dce4ea'/><polyline fill='none' stroke='{color}' stroke-width='1.5' points='{string.Join(" ",points)}'/></svg>";
        }
        var page = new StringBuilder("""
            <!doctype html><html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>LargeWorld ｜ カメラ移動と停止後の深度比較</title>
            <style>
            body{font:15px/1.65 system-ui,sans-serif;color:#142e44;background:#f6f8fb;margin:3vw}
            h1,h2{line-height:1.3}h2{margin-top:2em}a{color:#155d9a}div{overflow:auto}
            table{border-collapse:collapse;background:white;width:100%;font-variant-numeric:tabular-nums}
            th,td{padding:.6em .8em;white-space:nowrap;text-align:right;border-bottom:1px solid #dde5ed}
            th:first-child,td:first-child{text-align:left}thead{background:#15354c;color:white}
            small{display:block;color:#586c7b}svg{display:block;margin-left:auto}strong{color:#006453}
            </style><main><h1>LargeWorld ｜ 50 km 先の二枚板</h1>
            <p>各行に実際の板間隔を示す。異なる間隔の誤表示率は直接比較できない。手前先・奥先の順で描いたときの奥板の表示率を各地点で平均し、地点を等重みで集計した。25% 以下はこの間隔で E25 基準内。境界の探索値ではない。</p>
            <p>分布図は重なり部分を拡大した。左の橙は誤表示率、右の青は色切替率。両描画順の平均を画素ごとに集計し、0～100%で濃くなる。灰色は比較不能。図にポインターを置くと整数に丸めた割合を表示する。</p>
            <p>色切替率は連続する両観測の重複領域に共通する画素だけで、両描画順の赤・青の切り替わりを集計した。折れ線は各観測の率で、下から 0%、50%、100%。連続誤表示は同一画素の最長観測回数。</p>
            <p>色変化区間の下段は色変化のあった区間だけの平均切替率。6方式試行の H2 には開始距離での理論1刻みを併記した。1刻みより短い移動では量子化区間の全位相を通らない。</p>
            """);
        page.Append($"<p>{WebUtility.HtmlEncode(device)}　<a href='{Uri.EscapeDataString(csv)}'>集計 CSV</a></p>");
        page.Append("<p>標準は常に Renderer。試行名の括弧内は起動設定。記録がある試行のみを表示する。</p>");
        if (notes.Count>0)
        {
            page.Append("<ul>");
            foreach (string note in notes) page.Append($"<li>{WebUtility.HtmlEncode(note)}</li>");
            page.Append("</ul>");
        }
        foreach (string phase in new[]{"move","stop","rotate","rotateStop"})
        {
            if (!results.Any(r => r.Data["phase"] == phase)) continue;
            bool moving = phase is "move" or "rotate";
            page.Append(phase switch {
                "move" => "<h2>平行移動中 ｜ 128 地点</h2><p>X 軸に沿って 0 から 2.688971 m まで平行移動。色の比較は 127 区間。</p>",
                "rotate" => "<h2>回転中 ｜ 128 姿勢</h2><p>位置を固定し、Y 軸まわりに 0.0008° ずつ 0.1016° まで回転。距離は開始時の値。色の比較は 127 区間。</p>",
                _ => $"<h2>{(phase=="stop"?"平行移動":"回転")}の停止後 ｜ 16 回</h2><p>最後の姿勢との比較を含む 16 区間。誤表示の連続回数は停止時に数え直す。</p>"
            });
            page.Append("<div><table><thead><tr><th>方式・試行</th><th>描画経路</th><th>実間隔 (mm)</th><th>平均誤表示</th><th>画素加重</th><th>誤表示<br>手前先 / 奥先</th><th>色切替</th><th>色切替<br>手前先 / 奥先</th><th>連続誤表示<br>手前先 / 奥先</th><th>色変化区間</th><th>誤表示 ／ 色切替</th></tr></thead><tbody>");
            foreach (var r in results.Where(r=>r.Data["phase"]==phase))
            {
                var s=r.Data;
                string path = s["brg"]=="True" ? "BRG" : "Renderer";
                string variant = r.H2 ? "H2" : "従来";
                string title = s["mode"].StartsWith("standard",StringComparison.Ordinal) ?
                    "標準 "+(s["mode"]=="standard16" ? "D16" : s["mode"]=="standard24" ? "D24" : "D32") :
                    s["mode"].ToUpperInvariant()+" "+variant;
                if (s["mode"]=="standard16") title += " ｜ 背景クリア値と衝突";
                string verdict = s["mode"]=="standard16" ? "背景値" : r.Mean<=Omni.Verification.DepthErrorMetric.Primary ? "<strong>基準内</strong>" : "基準超過";
                string step = r.StepM>0 ? $"<small>理論1刻み {(1000*r.StepM).ToString("0.###",Inv)} mm</small>" : "";
                page.Append($"<tr><td>{title}<small>{r.Run}（{variant}・{(r.BrgRun?"BRG":"Renderer")}）</small></td><td>{path}</td><td>{(1000*s.Number("actualGapM")).ToString("0.########", Inv)}{step}</td>");
                page.Append($"<td>{P(r.Mean)} {verdict}{Plot(r.Errors,0,"#ad410e")}</td><td>{P(s.Number("errorWeighted"))}</td><td>{P(r.Front)} / {P(r.Back)}</td>");
                page.Append($"<td>{P(s.Number("flipRate"))}{Plot(r.Flips,moving?1:0,"#006c9d")}</td><td>{P(s.Number("fbFlipRate"))} / {P(s.Number("bfFlipRate"))}</td>");
                string conditional = s.Count("changedSteps")==0 ? "—" : P(r.Flips.Where(v=>v>0).Average());
                page.Append($"<td>{s.Count("fbLongestWrong")} / {s.Count("bfLongestWrong")}</td><td>{s.Count("changedSteps")} / {(moving?127:16)}<small>{conditional}</small></td><td>{(r.Maps.Length==0?"未記録":r.Maps)}</td></tr>");
            }
            page.Append("</tbody></table></div>");
        }
        return page.Append("</main></html>").ToString();
    }
}
