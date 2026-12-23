using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Omni.Verification;

namespace Omni.Developer;

/// <summary>LargeWorld の固定板間隔ごとに、観測した E25 区間と測定限界を比較する。</summary>
internal static class DepthReachReport
{
    private const string Header = "mode,brg,requestedGapM,actualGapM,distanceM,overlap,frontFirstWrong,backFirstWrong,ordered,ties,reversed,average,passM,failM,state";
    private static readonly double[] Gaps = [1e-6,1e-5,1e-4,.001,.01,.05,.1,1,10,100];
    private static readonly string[] Labels = ["1 μm","10 μm","100 μm","1 mm","1 cm","5 cm","10 cm","1 m","10 m","100 m"];
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private sealed record Sample(string Mode, bool Brg, double Gap, double Actual, double Distance,
        int Pixels, int Front, int Back, double Pass, double Fail, string State, string Source)
    {
        public double Error => Pixels == 0 ? double.NaN : DepthErrorMetric.Average(Pixels, Front, Back);
        public bool Valid => Pixels >= 100 && Actual > 0 && State is not ("ClearCodeLimit" or "TheoreticalClearLimit");
        public bool Passed => Valid && Error <= DepthErrorMetric.Primary;
    }

    private sealed record Result(string Run, bool H2, bool BrgRequested, Sample Last,
        Sample? Pass, Sample? Fail, int Valid, int LaterPasses, int MinPixels, int MaxPixels);
    private sealed record Unmeasured(string Run, string Mode, string Reason);
    private static readonly string[] OriginalModes = ["standard", "d24", "d32"];
    private static readonly string[] SixModes = ["standard16", "standard24", "standard", "d16", "d24", "d32"];
    private static bool Standard(string mode) => mode.StartsWith("standard", StringComparison.Ordinal);

    public static void Write(string output, IEnumerable<string> files)
    {
        var (results, device, unavailable, count) = ReadRuns(files);
        Save(output,results,device,unavailable,count);
    }

    private static (List<Result> Results, string Device, List<Unmeasured> Unavailable, int Count)
        ReadRuns(IEnumerable<string> files)
    {
        var results = new List<Result>();
        var unavailable = new List<Unmeasured>();
        var runs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? device = null;
        foreach (string file in files)
        {
            string path = Path.GetFullPath(file);
            string root = Path.GetDirectoryName(path)!;
            string run = Path.GetFileName(root);
            if (!Path.GetFileName(path).Equals("distance.csv",StringComparison.OrdinalIgnoreCase) ||
                !Regex.IsMatch(run,@"^[a-zA-Z0-9_][a-zA-Z0-9_.-]*$") || !runs.Add(run))
                throw new InvalidDataException("Invalid or duplicate reach run: "+path);
            if (!DateTime.TryParseExact(File.ReadAllText(Path.Combine(root,"completed.txt")).Trim(),
                "O",Inv,DateTimeStyles.RoundtripKind,out var end) || end.Kind!=DateTimeKind.Utc)
                throw new InvalidDataException("Incomplete reach run: "+root);
            string[] config = File.ReadAllLines(Path.Combine(root,"device.txt"));
            bool six = config.First().EndsWith(" metric=E25-v2-six", StringComparison.Ordinal);
            var m = Regex.Match(config.First(),@"^(.+) H2=(True|False) BRG=(True|False) timing=False metric=E25-v2(-six)?$");
            if (!m.Success) throw new InvalidDataException("Invalid reach device: "+root);
            device ??= m.Groups[1].Value;
            if (device!=m.Groups[1].Value) throw new InvalidDataException("Different Unity or GPU: "+root);
            bool h2 = bool.Parse(m.Groups[2].Value), brg = bool.Parse(m.Groups[3].Value);
            if (six && !h2) throw new InvalidDataException("Six-format reach requires H2: "+root);
            var formats = six ? ReadFormats(root,brg) : null;
            if (formats != null)
                foreach (var f in formats.Where(f=>f.Value!="Matched"))
                    unavailable.Add(new Unmeasured(run,f.Key,f.Value));
            using var input = File.OpenText(path);
            if (input.ReadLine()!=Header) throw new InvalidDataException("Unexpected distance header: "+path);
            var rows = new List<Sample>();
            while (input.ReadLine() is string line)
                rows.Add(Parse(line,$"{path}:{rows.Count+2}",brg,six));
            if (formats != null && rows.Any(r=>formats[r.Mode]!="Matched"))
                throw new InvalidDataException("Unmatched reach data: "+path);
            // The historical fourfold search did not sample secondary crossings.
            if (rows.Any(r=>r.State=="Bracketed"))
                throw new InvalidDataException("Legacy Bracketed run cannot be combined: "+path);
            var gaps = rows.Select(r=>r.Gap).Distinct().Order().ToArray();
            if (!gaps.SequenceEqual(Gaps) && !(gaps.Length==1 && gaps[0]==.05))
                throw new InvalidDataException("Expected all ten gaps or a 5 cm quick run: "+path);
            if (six) VerifyFrames(root, rows.GroupBy(s => s.Mode).ToDictionary(g => g.Key, g => g.Count()), brg);
            foreach (string mode in six ? SixModes : OriginalModes)
            {
                if (formats != null && formats[mode]!="Matched") continue;
                string info = config.Single(x=>x.StartsWith(mode+" ",StringComparison.Ordinal));
                var far = double.Parse(info.Split(" far=",2)[1],Inv);
                if (!double.IsFinite(far) || far<=0) throw new InvalidDataException(info);
                foreach (double gap in gaps)
                {
                    var group = rows.Where(s=>s.Mode==mode && s.Gap==gap).ToArray();
                    if (group.Length==0) throw new InvalidDataException($"Missing {mode} {gap} in {path}");
                    results.Add(Verify(run,h2,brg,far,group));
                }
            }
        }
        if (runs.Count==0 || results.Count==0 && unavailable.Count==0)
            throw new InvalidDataException("No reach data.");
        return (results,device!,unavailable,runs.Count);
    }

    internal static int VerifyPageReach(string root, string[] runs, JsonElement table)
    {
        if (runs.Length!=2 || runs.Any(id=>!Regex.IsMatch(id,@"\A[0-9]{8}-[0-9]{6}-[0-9]{3}\z")))
            throw new InvalidDataException("Invalid Renderer/BRG reach run IDs");
        var (rows, device, missing, _) = ReadRuns(runs.Select(id=>Path.Combine(root,id,"distance.csv")));
        if (device!="6000.6.12f1 Direct3D12 NVIDIA GeForce RTX 4060 Ti" || missing.Count>0 ||
            table.GetArrayLength()!=Gaps.Length || rows.Count!=Gaps.Length*SixModes.Length*2)
            throw new InvalidDataException("Incomplete or incompatible reach data");
        foreach (var row in rows)
        {
            int mode = Array.IndexOf(SixModes,row.Last.Mode);
            int slot = row.BrgRequested ? 1 : 0;
            // Standard measurements use Renderer in both runs. Check both against the one displayed value.
            int column = mode<3 ? 7+mode : 1+2*(mode-3)+slot;
            var gaps = table[Array.IndexOf(Gaps,row.Last.Gap)];
            if (mode<0 || !row.H2 || runs[slot]!=row.Run || gaps.GetArrayLength()!=10 ||
                gaps[0].GetDouble()!=row.Last.Gap)
                throw new InvalidDataException("Unexpected reach setup in "+row.Last.Source);
            var cell = gaps[column];
            bool valid = row.Last.State switch
            {
                "LocalBracket" or "NonMonotonic" => cell.ValueKind==JsonValueKind.Array && cell.GetArrayLength()==3 &&
                    cell[0].GetDouble()==row.Pass!.Distance && cell[1].GetDouble()==row.Fail!.Distance &&
                    cell[2].GetInt32()==row.LaterPasses,
                "FarClipMargin" or "FarClip" => cell.ValueKind==JsonValueKind.Array && cell.GetArrayLength()==1 &&
                    cell[0].GetDouble()==row.Last.Distance,
                "NoMeasuredPass" or "FloatInputLimit" => cell.ValueKind==JsonValueKind.String && cell.GetString()==row.Last.State,
                _ => false
            };
            if (!valid) throw new InvalidDataException("Wrong reach endpoint, later passes or limit in "+row.Last.Source);
        }
        return rows.Count;
    }

    internal static void WriteWeb(string output,string standard,string h2,string? brgPath=null)
    {
        var results=new List<Result>();
        string? device=null;
        var inputs=new List<(string group,string path,bool brg)>{("standard",standard,false),("h2",h2,false)};
        if (brgPath!=null) inputs.Add(("h2",brgPath,true));
        foreach (var (group,path,brg) in inputs)
        {
            string log=File.ReadAllText(path);
            if (brg!=log.Contains("H2_WEB_BRG_") || brg && !H2WebBrowser.VerifyBrg(log) ||
                !H2WebBrowser.Verify(log) || !H2WebBrowser.VerifyLargeWorld(log) ||
                !H2WebBrowser.VerifyReach(log,group,false)) throw new InvalidDataException("Invalid WebGPU reach log: "+path);
            var lines=log.Split('\n');
            const string marker="H2_WEB_DEVICE ";
            var line=lines.Single(l=>l.Contains(marker));
            string api=line[(line.IndexOf(marker,StringComparison.Ordinal)+marker.Length)..].Trim();
            device??=api;
            if (device!=api) throw new InvalidDataException("Different WebGPU devices");
            const string point="H2_WEB_REACH_POINT ";
            var samples=lines.Where(l=>l.Contains(point)).Select(l=>
            {
                var p=l[(l.IndexOf(point,StringComparison.Ordinal)+point.Length)..].Trim().Split(',');
                double D(int i)=>double.Parse(p[i],Inv);
                return new Sample(p[0],brg,D(1),D(2),D(3),int.Parse(p[4],Inv),int.Parse(p[5],Inv),
                    int.Parse(p[6],Inv),D(8),D(9),p[10],path);
            });
            foreach (var batch in samples.GroupBy(s=>(s.Mode,s.Gap)))
                results.Add(Verify(brg ? "WebGPU-BRG" : "WebGPU",true,brg,100000,batch.ToArray()));
        }
        if (results.Count!=30*inputs.Count) throw new InvalidDataException("Incomplete WebGPU reach series");
        Save(output,results,device+" ｜ 固定位置の色を測定。標準 Far 100 km、H2 Far 約3.96×10²⁸ m。TheoreticalClearLimit は理論上の除外で、保存深度の実測なし。",[],inputs.Count);
    }

    private static void Save(string output,List<Result> results,string device,List<Unmeasured> unavailable,int runCount)
    {
        var ordered = results.OrderBy(r=>r.Last.Gap).ThenBy(r=>r.Last.Mode)
            .ThenBy(r=>r.BrgRequested).ThenBy(r=>r.H2).ThenBy(r=>r.Run).ToArray();
        Directory.CreateDirectory(output);
        string csv = Path.Combine(output,"reach-comparison.csv");
        const string columns = "run,h2Enabled,brgRequested,mode,brg,requestedGapM,state,validDistances,minOverlap,maxOverlap,laterPassingDistances,passM,passActualGapM,passOverlap,passFrontFirstRate,passBackFirstRate,passAverage,failM,failActualGapM,failOverlap,failFrontFirstRate,failBackFirstRate,failAverage,lastM,lastActualGapM,lastOverlap,lastAverage";
        File.WriteAllLines(csv,ordered.Select(Csv).Prepend(columns));
        File.WriteAllText(Path.Combine(output,"index.html"),Render(ordered,device!,unavailable),new UTF8Encoding(false));
        Console.WriteLine($"{runCount} reach runs, {results.Count} verified series: {csv}");
    }

    // Each batch renders a warm-up pair, then the plates separately and both draw orders.
    internal static void VerifyFrames(string root, Dictionary<string,int> counts, bool requestedBrg,
        Dictionary<string,int[]>? receipts = null) =>
        VerifyBatches(root,counts.ToDictionary(p=>p.Key,p=>new[]{p.Value}),requestedBrg,receipts);

    internal static void VerifyBatches(string root, Dictionary<string,int[]> batches, bool requestedBrg,
        Dictionary<string,int[]>? receipts = null)
    {
        if (batches.Count == 0) return;
        var seen = batches.Keys.ToDictionary(m => m, _ => 0);
        var batch = batches.Keys.ToDictionary(m => m, _ => 0);
        int line = 0;
        foreach (string json in File.ReadLines(Path.Combine(root, "frames.jsonl")))
        {
            line++;
            using var doc = JsonDocument.Parse(json);
            var frame = doc.RootElement;
            string mode = frame.GetProperty("mode").GetString()!;
            if (!seen.ContainsKey(mode)) throw new InvalidDataException($"Unexpected plate mode {mode} at {root}:{line}");
            if (batch[mode] >= batches[mode].Length)
                throw new InvalidDataException($"Unexpected extra plate frame at {root}:{line}");
            int index = seen[mode]++;
            int stage = index == 0 ? 2 : (index - 1) % 4;
            bool brg = requestedBrg && !Standard(mode);
            var sample = frame.GetProperty("sample");
            if (frame.GetProperty("frame").GetInt32() != line ||
                receipts != null && stage == 3 && receipts[mode][index / 4 - 1] != line ||
                frame.GetProperty("front").GetInt32() != (stage == 1 ? 0 : 1) ||
                frame.GetProperty("back").GetInt32() != (stage == 0 ? 0 : 1) ||
                frame.GetProperty("reverse").GetInt32() != (stage == 3 ? 1 : 0) ||
                !sample.GetProperty("packet").GetBoolean() || sample.GetProperty("brg").GetBoolean() != brg ||
                sample.GetProperty("depthMode").GetDouble() != EncodingTag(mode) ||
                brg && (sample.GetProperty("owned").GetInt32() <= 0 || sample.GetProperty("commands").GetInt32() <= 0 ||
                        sample.GetProperty("visible").GetInt32() <= 0))
                throw new InvalidDataException($"Invalid plate frame or draw path at {root}:{line}");
            if (index == 4 * batches[mode][batch[mode]])
            {
                batch[mode]++;
                seen[mode] = 0;
            }
        }
        foreach (var (mode, counts) in batches)
            if (batch[mode] != counts.Length)
                throw new InvalidDataException($"Incomplete plate frames for {mode} in {root}");
    }

    private static int EncodingTag(string mode) => mode switch { "d16" => -3, "d24" => -1, "d32" => -2, _ => 0 };

    internal static Dictionary<string,string> ReadFormats(string root,bool requestedBrg,bool matchedLegacy = false,
        Dictionary<string,string>? timingFormats = null,bool pair32 = false,bool stageD32 = false)
    {
        string path = Path.Combine(root,"formats.csv");
        using var input = File.OpenText(path);
        if (input.ReadLine()!="mode,brg,requested,selected,texture,target,active,rangeTag,rangeStep,state")
            throw new InvalidDataException("Invalid formats header: "+path);
        var formats = new Dictionary<string,string>();
        string? timingD32 = null;
        while (input.ReadLine() is string line)
        {
            string[] v = line.Split(',');
            if (v.Length!=10 || !SixModes.Contains(v[0]) || !bool.TryParse(v[1],out bool brg) ||
                brg!=(requestedBrg && !Standard(v[0])) || !formats.TryAdd(v[0],v[9]))
                throw new InvalidDataException("Invalid format record: "+line);
            if (timingFormats != null && !matchedLegacy && v[0] is "standard" or "d32")
                timingD32 ??= v[2] == "D32_SFloat" ? "D32_SFloat" : "D32_SFloat_S8_UInt";
            string expected = v[0] switch
            {
                "standard16" or "d16" => "D16_UNorm",
                "standard24" or "d24" => "D24_UNorm_S8_UInt",
                _ => timingD32 ?? "D32_SFloat_S8_UInt"
            };
            if (v[2]!=expected || v[9] is not ("Matched" or "UnsupportedRenderFormat" or "RendererSubstitution" or
                "TargetSubstitution" or "TargetCreationFailed" or "MissingDepthPass" or "AttachmentSubstitution" or "UnexpectedEncoding"))
                throw new InvalidDataException("Unexpected format or state: "+line);
            if (v[9]!="Matched") continue;
            timingFormats?.Add(v[0],expected);
            double tag = double.Parse(v[7],Inv), step = double.Parse(v[8],Inv);
            int encoding = EncodingTag(v[0]);
            bool correctEncoding = matchedLegacy
                ? v[0] == "d24" ? tag > 0 && step > 0 : tag == 0 && step == 0
                : encoding == 0 ? tag >= 0 : tag == encoding && step > 0;
            if (v[3]!=expected || v[4]!=expected || v[5]!=expected || v[6]!=expected ||
                !double.IsFinite(tag) || !double.IsFinite(step) ||
                !correctEncoding)
                throw new InvalidDataException("Unverified matched format: "+line);
        }
        if (stageD32 ? formats.Count!=1 || formats.GetValueOrDefault("d32")!="Matched" :
            pair32 ? formats.Count != 2 || !formats.ContainsKey("standard") || !formats.ContainsKey("d32") :
            matchedLegacy ? formats.Count != 3 || new[]{"standard","d24","d32"}.Any(m =>
                !formats.TryGetValue(m,out string? state) || state != "Matched") : formats.Count!=SixModes.Length)
            throw new InvalidDataException("Incomplete formats: "+path);
        return formats;
    }

    private static Sample Parse(string line,string source,bool requested,bool six)
    {
        string[] v = line.Split(',');
        if (v.Length!=15 || !(six ? SixModes : OriginalModes).Contains(v[0]) ||
            !bool.TryParse(v[1],out bool brg) || brg!=(requested && !Standard(v[0])))
            throw new InvalidDataException("Invalid reach row or BRG mode: "+source);
        int Count(int i) => int.TryParse(v[i],NumberStyles.None,Inv,out int n) && n<=1280*720
            ? n : throw new InvalidDataException($"Invalid pixel count in {source}");
        double Number(int i) => double.Parse(v[i],NumberStyles.Float,Inv);
        var row = new Sample(v[0],brg,Number(2),Number(3),Number(4),Count(5),Count(6),Count(7),
            Number(12),Number(13),v[14],source);
        if (row.State == "ClearCodeLimit" && (!six || row.Mode != "standard16") ||
            !double.IsFinite(row.Distance) || row.Distance<=0 || !double.IsFinite(row.Actual) ||
            row.Front>row.Pixels || row.Back>row.Pixels || Count(8)+Count(9)+Count(10)!=row.Pixels ||
            (row.Pixels==0 ? !double.IsNaN(Number(11)) :
                !double.IsFinite(Number(11)) || Math.Abs(Number(11)-row.Error)>1e-12))
            throw new InvalidDataException("Invalid reach counts or two-order average: "+source);
        return row;
    }

    private static Result Verify(string run,bool h2,bool brg,double far,Sample[] rows)
    {
        var observed = new SortedDictionary<double,Sample>();
        Sample? pass=null, fail=null;
        var last = rows[^1];
        foreach (var row in rows)
        {
            if ((row.State is "LocalScan" or "Searching") == ReferenceEquals(row,last) ||
                (!row.Valid && !ReferenceEquals(row,last)))
                throw new InvalidDataException("Missing or misplaced terminal state: "+row.Source);
            // Coverage and position precision are checked before the sample is inserted in Reach().
            if (row.Valid) observed[row.Distance]=row;
            pass=fail=null;
            foreach (var sample in observed.Values)
            {
                if (!sample.Passed) { fail=sample; break; }
                pass=sample;
            }
            if (!row.Pass.Equals(pass?.Distance ?? double.NaN) || !row.Fail.Equals(fail?.Distance ?? double.NaN))
                throw new InvalidDataException("Unverified E25 endpoint: "+row.Source);
        }
        int later = fail==null ? 0 : observed.Values.Count(s=>s.Distance>fail.Distance && s.Passed);
        bool narrow = pass!=null && fail!=null && fail.Distance-pass.Distance<=fail.Distance/256;
        bool consistent = last.State switch
        {
            "InsufficientCoverage" => last.Pixels<100,
            "FloatInputLimit" => last.Pixels>=100 && last.Actual<=0,
            "ClearCodeLimit" => Standard(last.Mode) && last.Pixels>=100 && last.Actual>0,
            "TheoreticalClearLimit" => run=="WebGPU" && last.Mode=="standard16" && last.Pixels>=100 && last.Actual>0,
            "NoMeasuredPass" => last.Valid && pass==null && fail!=null,
            "LocalBracket" => last.Valid && narrow && later==0,
            "NonMonotonic" => last.Valid && narrow && later>0,
            "FarClipMargin" or "FarClip" => Standard(last.Mode) && last.Passed && fail==null &&
                last.Distance==(double)(float)(far*.95-last.Gap),
            "RangeLimit" => !Standard(last.Mode) && last.Passed && fail==null && last.Distance==1e27,
            "IterationLimit" => last.Valid && !narrow,
            _ => false
        };
        if (!consistent) throw new InvalidDataException($"Unexpected {last.State} in {last.Source}");
        int[] counts = observed.Values.Select(r=>r.Pixels).DefaultIfEmpty().ToArray();
        return new Result(run,h2,brg,last,pass,fail,observed.Count,later,counts.Min(),counts.Max());
    }

    private static string Csv(Result r)
    {
        static string Endpoint(Sample? p) => p==null ? ",,,,," : FormattableString.Invariant(
            $"{p.Distance:R},{p.Actual:R},{p.Pixels},{(double)p.Front/p.Pixels:R},{(double)p.Back/p.Pixels:R},{p.Error:R}");
        var s = r.Last;
        return FormattableString.Invariant($"{r.Run},{r.H2},{r.BrgRequested},{s.Mode},{s.Brg},{s.Gap:R},{s.State},{r.Valid},{r.MinPixels},{r.MaxPixels},{r.LaterPasses},{Endpoint(r.Pass)},{Endpoint(r.Fail)},{s.Distance:R},{s.Actual:R},{s.Pixels},{(s.Pixels==0 ? "" : s.Error.ToString("R",Inv))}");
    }

    private static void Plot(StringBuilder page, Result[] rows)
    {
        var bounds = rows.Where(r => r.Last.State is "LocalBracket" or "NonMonotonic").ToArray();
        if (bounds.Length == 0) return;
        int bottom = (int)Math.Floor(Math.Log10(bounds.Min(r => r.Pass!.Distance)));
        int top = (int)Math.Ceiling(Math.Log10(bounds.Max(r => r.Fail!.Distance)));
        int Y(double d) => 40 + (int)Math.Round(390 * (top - Math.Log10(d)) / (top - bottom));
        string[] colors = ["#935112","#95406f","#5b5866","#00796c","#065ec0","#6426b2"];
        page.Append("<p>縦軸は到達距離（対数目盛）、横軸は指定すき間（等間隔の分類）。丸は局所境界、ひし形は非単調。点は25%以下の端点を示し、クリックで両端の実測値に移動します。入力限界などで区間が確定しない条件は描いていません。</p>");
        foreach (var run in rows.GroupBy(r => r.Run))
        {
            var first = run.First();
            page.Append($"<h2>{(first.H2 ? "H2" : "従来")}・{(first.BrgRequested ? "BRG" : "Renderer")} ｜ {run.Key}</h2>");
            page.Append("<div><svg viewBox='0 0 1080 500' style='display:block;background:white;min-width:850px;max-width:1200px' aria-label='板間隔ごとの平均誤表示率25%到達距離'>");
            for (int power = bottom; power <= top; power++)
            {
                int y = Y(Math.Pow(10,power));
                page.Append($"<path stroke='#dce5ed' d='M90 {y}H1060'/><text text-anchor='end' x='80' y='{y+5}'>10<tspan baseline-shift='super' font-size='11'>{power}</tspan> m</text>");
            }
            for (int i = 0; i < Gaps.Length; i++)
                page.Append($"<text text-anchor='middle' x='{136+i*97}' y='464'>{Labels[i]}</text>");
            for (int m = 0; m < SixModes.Length; m++)
            {
                string mode = SixModes[m];
                if (!run.Any(r => r.Last.Mode == mode)) continue;
                string label = (Standard(mode) ? "標準" : first.H2 ? "H2" : "従来") + " D" + (mode == "standard" ? "32" : mode[^2..]);
                page.Append($"<text x='{98+m*155}' y='22' font-weight='bold' fill='{colors[m]}'>{label}</text>");
                foreach (var r in run.Where(r => r.Last.Mode == mode && r.Last.State is "LocalBracket" or "NonMonotonic"))
                {
                    int i = Array.IndexOf(Gaps,r.Last.Gap);
                    int x = 136+i*97 + (2*m-5)*6;
                    int y = Y(r.Pass!.Distance);
                    string mark = r.LaterPasses > 0 ? "<path d='M0 -6L5 0L0 6L-5 0Z'/>" : "<circle r='5'/>";
                    page.Append($"<a href='#g{i}' transform='translate({x} {y})' fill='{colors[m]}'><title>{label}　{Labels[i]}　{r.Pass.Distance.ToString("G9",Inv)}–{r.Fail!.Distance.ToString("G9",Inv)} m　{r.Last.State}</title>{mark}</a>");
                }
            }
            page.Append("</svg></div>");
        }
    }

    private static string Render(Result[] rows,string device,List<Unmeasured> unavailable)
    {
        static string M(double n) => n.ToString("G9",Inv)+" m";
        static string Endpoint(Sample? s) => s==null ? "—" :
            $"{M(s.Distance)}<small>誤表示 {(s.Error*100).ToString("0.###",Inv)}% ｜ 実間隔 {M(s.Actual)}</small>";
        var page = new StringBuilder("""
            <!doctype html><html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>LargeWorld ｜ 平均誤表示率25%到達距離</title>
            <style>
            body{margin:3vw;background:#f5f8fa;color:#163049;font:15px/1.6 system-ui,sans-serif}
            a{color:#005d86}h2{border-left:5px solid #007d75;padding-left:.6em;margin-top:1.6em}
            div{overflow:auto}table{width:100%;background:white;border-collapse:collapse;font-variant-numeric:tabular-nums}
            td,th{text-align:right;white-space:nowrap;padding:.7em;border-bottom:1px solid #dae2ec}
            td:first-child,th:first-child{text-align:left}th{background:#18354e;color:white}
            small{display:block;color:#566779}b{color:#a03510}strong{color:#006859}nav a{margin-right:1em}
            </style><main><h1>LargeWorld ｜ 平均誤表示率25%到達距離</h1>
            <p>両描画順で奥の板が見えた画素数の合計を、重複画素数の 2 倍で割った。距離順に並べた有効標本のうち最初の 25% 超と、直前の 25% 以下を表示する。未測定区間にある交差や最遠の合格距離は保証しない。</p>
            <p>標準系列は常に通常 Renderer。括弧内は試行の起動設定。端点がない場合は「—」。CSV には各端点の描画順別の誤表示率と実際の板間隔を記録した。</p>
            <p>LocalBracket は局所区間。NonMonotonic は超過後に再び基準を満たす標本がある。FloatInputLimit は位置の丸めで板間隔が消失。InsufficientCoverage は重複 100 画素未満。ClearCodeLimit は標準深度が背景のクリア値に達する制限。これらの制限点は端点に数えない。</p>
            <p>FarClipMargin（旧表記 FarClip）は遠クリップの 95% まで、RangeLimit は探索距離の上限まで。NoMeasuredPass は合格標本なし、IterationLimit は細分化未完了。測定限界を深度の境界として外挿しない。</p>
            """);
        page.Append($"<p>{WebUtility.HtmlEncode(device)}　<a href='reach-comparison.csv'>検算済み CSV</a></p>");
        if (unavailable.Count>0)
        {
            page.Append("<h2>未測定形式</h2><ul>");
            foreach (var f in unavailable)
                page.Append($"<li>{WebUtility.HtmlEncode(f.Run)} ｜ {WebUtility.HtmlEncode(f.Mode)} ｜ {WebUtility.HtmlEncode(f.Reason)}</li>");
            page.Append("</ul>");
        }
        Plot(page,rows);
        page.Append("<nav>");
        for (int i=0;i<Gaps.Length;i++) page.Append($"<a href='#g{i}'>{Labels[i]}</a>");
        page.Append("</nav>");
        for (int i=0;i<Gaps.Length;i++)
        {
            page.Append($"<h2 id='g{i}'>板間隔 {Labels[i]}</h2>");
            var group = rows.Where(r=>r.Last.Gap==Gaps[i]).ToArray();
            if (group.Length==0) { page.Append("<p>未測定</p>"); continue; }
            page.Append("<div><table><thead><tr><th>方式・試行</th><th>描画経路</th><th>25% 以下</th><th>25% 超</th><th>終了状態・最終観測距離</th><th>有効距離数<br>重複画素数の範囲</th></tr></thead><tbody>");
            foreach (var r in group)
            {
                var s=r.Last;
                string variant = r.H2 ? "H2" : "従来";
                string title = Standard(s.Mode) ? "標準 "+(s.Mode=="standard16" ? "D16" :
                    s.Mode=="standard24" ? "D24" : "D32") : s.Mode.ToUpperInvariant()+" "+variant;
                string state = r.LaterPasses==0 ? s.State : $"<b>{s.State} ｜ 再合格 {r.LaterPasses} 地点</b>";
                page.Append($"<tr><td>{title}<small>{r.Run}（{variant}・{(r.BrgRequested?"BRG":"Renderer")}）</small></td><td>{(s.Brg?"BRG":"Renderer")}</td>");
                page.Append($"<td><strong>{Endpoint(r.Pass)}</strong></td><td>{Endpoint(r.Fail)}</td><td>{state}<small>{M(s.Distance)} ｜ {s.Pixels} 画素</small></td><td>{r.Valid}<small>{r.MinPixels}–{r.MaxPixels}</small></td></tr>");
            }
            page.Append("</tbody></table></div>");
        }
        return page.Append("</main></html>").ToString();
    }
}
