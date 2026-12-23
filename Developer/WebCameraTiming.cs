using System.Globalization;
using System.Text;

namespace Omni.Developer;

internal static class WebCameraTiming
{
    sealed record Frame(string Mode,string Motion,int Round,int Index,int Issued,double Cpu,
        double Gpu,int Submits,int Buffers,int Writes,int Bytes,int Passes);
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    static int Int(string s)=>int.Parse(s,Inv);
    static double Number(string s)=>double.Parse(s,NumberStyles.Float,Inv);

    static void Chart(string output,List<Frame> frames,string caps,bool timestamp,string table,bool brg)
    {
        var html=new StringBuilder("""
            <!doctype html><html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>LargeWorld ｜ WebGPU 描画時間</title>
            <style>
            body{margin:4vw;background:#f5f8fa;color:#163049;font:15px/1.6 system-ui,sans-serif}
            h2{border-left:5px solid #007d75;padding-left:.6em}div{overflow:auto}
            table{width:100%;min-width:800px;background:white;border-collapse:collapse;font-variant-numeric:tabular-nums}
            th,td{text-align:right;padding:.65em;border-bottom:1px solid #d8e1eb}
            th:first-child,td:first-child{text-align:left}th{background:#18354e;color:white}td:nth-child(2),td:nth-child(3){width:24%}
            small{display:block;color:#566779}b{display:block;height:6px;background:#006fa5}td:nth-child(3) b{background:#00796c}
            </style><main><h1>LargeWorld ｜ WebGPU 描画時間</h1>
            <p>50 km の二枚板、1280×720。各条件で12フレームを除外し80フレームを3回測定。棒は中央値、下段は各回の中央値の範囲。CPU と GPU は同じ目盛で、両者の区間は重なる。</p>
            <p>CPU はカメラ描画コールバック間。GPU は対象寸法の深度付きパスを含むキュー送信単位の時間。補助パスを含み得る。0と未取得は欠測。転送量は GPUQueue.writeBuffer の要求バイト数で、GPU バス全体の転送量とは異なる。GC は未取得。</p>
            """);
        html.Append(brg ? "<p>標準は通常 Renderer、H2 は製品 Scene BRG。<a href='brg.csv'>常駐・転送カウンター</a></p>" : "<p>全方式とも通常 Renderer。</p>");
        html.Append($"<p>{System.Net.WebUtility.HtmlEncode(caps)} ・ timestamp-query={timestamp} ・ 計時中のH2表更新 {table} ｜ <a href='timing.csv'>全統計 CSV</a></p>");
        static double Median(IEnumerable<double> numbers)
        {
            var v=numbers.Where(double.IsFinite).Order().ToArray();
            return v.Length==0 ? double.NaN : (v[(v.Length-1)/2]+v[v.Length/2])/2;
        }
        var groups=frames.GroupBy(f=>(f.Mode,f.Motion)).ToArray();
        double max=groups.SelectMany(g=>new[]{Median(g.Select(f=>f.Cpu)),Median(g.Select(f=>f.Gpu))})
            .Where(double.IsFinite).DefaultIfEmpty(1).Max();
        foreach (var (motion,title) in new[]{("still","静止"),("translate","平行移動"),("rotate","回転")})
        {
            html.Append($"<h2>{title}</h2><div><table><tr><th>深度方式</th><th>CPU ms</th><th>GPU ms</th><th>GPU 有効数</th><th>転送 B/フレーム</th><th>深度パス数</th></tr>");
            foreach (string mode in new[]{"standard16","standard24","standard","d16","d24","d32"})
            {
                var g=groups.Single(g=>g.Key==(mode,motion));
                string Bar(Func<Frame,double> get)
                {
                    double value=Median(g.Select(get));
                    if (!double.IsFinite(value)) return "欠測";
                    var rounds=g.GroupBy(f=>f.Round).Select(r=>Median(r.Select(get))).Where(double.IsFinite).ToArray();
                    return FormattableString.Invariant($"{value:F4}<b style='width:{100*value/max:F2}%'></b><small>{rounds.Min():F4}～{rounds.Max():F4}</small>");
                }
                string label=mode.StartsWith("standard") ? "標準 D"+(mode=="standard" ? "32" : mode[^2..]) : "H2 "+mode.ToUpperInvariant();
                html.Append($"<tr><td>{label}</td><td>{Bar(f=>f.Cpu)}</td><td>{Bar(f=>f.Gpu)}</td><td>{g.Count(f=>double.IsFinite(f.Gpu))}/240</td><td>{Median(g.Select(f=>(double)f.Bytes))}</td><td>{Median(g.Select(f=>(double)f.Passes))}</td></tr>");
            }
            html.Append("</table></div>");
        }
        File.WriteAllText(Path.Combine(output,"index.html"),html.Append("</main></html>").ToString());
    }

    public static void Write(string path,string output,bool requireSpans=false)
    {
        string log=File.ReadAllText(path);
        if (!H2WebBrowser.Verify(log) || !H2WebBrowser.VerifyLargeWorld(log))
            throw new InvalidDataException("Missing WebGPU controls");
        var lines=log.Split('\n');
        string[] Rows(string tag)
        {
            string marker="H2_WEB_TIME_"+tag+" ";
            return lines.Where(l=>l.Contains(marker)).Select(l=>l[(l.IndexOf(marker,StringComparison.Ordinal)+marker.Length)..].Trim()).ToArray();
        }
        bool timestamp=Rows("DEVICE").Single().StartsWith("timestamp=true",StringComparison.Ordinal);
        var caps=Rows("CAPS").Single();
        var batches=Rows("BATCH");
        bool brg=log.Contains("H2_WEB_BRG_");
        var receipts=lines.Where(l=>l.Contains("H2_WEB_BRG_TIME ")).Select(l=>l.Split("H2_WEB_BRG_TIME ")[1].Trim()).ToArray();
        if (brg && (!H2WebBrowser.VerifyBrg(log) || receipts.Length!=27))
            throw new InvalidDataException("Incomplete BRG measurements");
        var uploads=Rows("UPLOAD");
        var cpu=Rows("CPU");
        var gpu=Rows("GPU");
        var details=Rows("PASSES");
        var spans=Rows("SPANS");
        var ops=Rows("OPS");
        var render=Rows("RENDER");
        if ((requireSpans || render.Length>0) && (render.Length!=gpu.Length || ops.Length==0))
            throw new InvalidDataException("Incomplete render timings");
        var renders=new StringBuilder("mode,motion,round,index,unityFrame,interval,operation,gpuMs,sceneSubmitGpuMs\n");
        if ((requireSpans || ops.Length>0) && (ops.Length!=gpu.Length || spans.Length==0))
            throw new InvalidDataException("Incomplete command trace");
        var trace=new StringBuilder("mode,motion,round,index,unityFrame,segment,commands\n");
        if ((requireSpans || spans.Length!=0) && (spans.Length!=gpu.Length || details.Length==0))
            throw new InvalidDataException("Incomplete pass boundaries");
        var spanCsv=new StringBuilder("mode,motion,round,index,unityFrame,segment,kind,gpuMs,sceneSubmitGpuMs\n");
        if (details.Length!=0 && (details.Length!=gpu.Length || !timestamp))
            throw new InvalidDataException("Incomplete or unsupported WebGPU pass timing");
        var passCsv=new StringBuilder("mode,motion,round,index,unityFrame,passIndex,passGpuMs,sceneSubmitGpuMs\n");
        if (batches.Length!=54 || cpu.Length!=4320 || gpu.Length!=cpu.Length)
            throw new InvalidDataException("Expected 54 complete timing batches");
        const string issueMarker=" END issueUnixMs=";
        bool hasClock=gpu.Any(row=>row.Contains(issueMarker,StringComparison.Ordinal));
        long previousIssue=0;
        var timeline=new StringBuilder("mode,motion,round,index,unityFrame,issueUnixMs,cameraCpuMs,sceneSubmitGpuMs\n");
        int k=0, last=-1;
        string? camera=null;
        var frames=new List<Frame>();
        bool reverse=batches[0].StartsWith("standard16,");
        if (uploads.Length!=54 && (reverse || uploads.Length!=0)) throw new InvalidDataException("Incomplete upload counters");
        long uploaded=0;
        foreach (var mode in reverse ? new[]{"standard16","standard24","standard","d16","d24","d32"}
                                     : new[]{"standard","standard24","standard16","d32","d24","d16"})
        for (int round=0;round<3;round++)
        foreach (var motion in new[]{"still","translate","rotate"})
        {
            string key=$"{mode},{motion},{round},";
            if (uploads.Length!=0)
            {
                string u=uploads[k/80];
                if (!u.StartsWith(key) || !long.TryParse(u[key.Length..],out long bytes) || bytes<0 || bytes%8192!=0)
                    throw new InvalidDataException("Invalid H2 upload counter");
                uploaded=checked(uploaded+bytes);
            }
            var header=batches[k/80].Split(',');
            if (brg && !mode.StartsWith("standard") && !receipts[k/80-27].StartsWith(key+header[4]+","))
                throw new InvalidDataException("BRG camera, motion or round mismatch");
            string expected=mode.EndsWith("16") ? "D16_UNorm" : mode.EndsWith("24") ? "D24_UNorm_S8_UInt" : "D32_SFloat_S8_UInt";
            string webFormat=mode.EndsWith("16") ? "depth16unorm" : mode.EndsWith("24") ? "depth24plus-stencil8" : "depth32float-stencil8";
            if (!batches[k/80].StartsWith(key) || header.Length!=6 || Int(header[3]) is <100 or >921600 ||
                string.IsNullOrWhiteSpace(header[4]) || (camera??=header[4])!=header[4] || header[5]!=expected)
                throw new InvalidDataException("Camera, visibility or attachment mismatch: "+key);
            for (int i=0;i<80;i++,k++)
            {
                string label=key+i+",";
                var c=cpu[k].Split(',');
                var g=gpu[k].Split(" END")[0].Split(',');
                if (!cpu[k].StartsWith(label) || !gpu[k].StartsWith(label) || c.Length!=7 || c[6]!="NA" ||
                    g.Length!=13 || !gpu[k].Contains(" END") || Int(c[4])<=last || i>0 && Int(c[4])!=last+1)
                    throw new InvalidDataException("Unpaired or duplicate issue: "+label);
                last=Int(c[4]);
                double ms=Number(c[5]);
                int submits=Int(g[4]),buffers=Int(g[5]),writes=Int(g[6]),bytes=Int(g[7]),issued=Int(g[8]),valid=Int(g[9]),passes=Int(g[11]);
                if (!double.IsFinite(ms) || ms<0 || submits<=0 || buffers<=0 || writes<0 || bytes<0 ||
                    issued<0 || issued>submits || valid<0 || valid>issued || !timestamp && issued!=0 ||
                    passes<1 || g[12]!=webFormat || timestamp && issued==0 ||
                    (g[10]!="NA")!=(issued>0 && valid==issued))
                    throw new InvalidDataException("Invalid timestamp or command counts: "+gpu[k]);
                double ns=g[10]=="NA" ? double.NaN : Number(g[10]);
                if (g[10]!="NA" && !(ns>0 && double.IsFinite(ns))) throw new InvalidDataException("Invalid GPU duration");
                frames.Add(new Frame(mode,motion,round,i,last,ms>0 ? ms : double.NaN,ns/1e6,submits,buffers,writes,bytes,passes));
                string issue="NA";
                if (hasClock)
                {
                    int marker=gpu[k].IndexOf(issueMarker,StringComparison.Ordinal);
                    if (marker<0 || !long.TryParse(gpu[k][(marker+issueMarker.Length)..].Split('"')[0],
                        NumberStyles.None,Inv,out long time) || time<=0 || time<previousIssue)
                        throw new InvalidDataException("Missing or unordered frame issue time: "+label);
                    previousIssue=time;
                    issue=time.ToString(Inv);
                }
                static string Duration(double value)=>double.IsFinite(value) ? value.ToString("R",Inv) : "NA";
                timeline.AppendLine($"{label}{last},{issue},{Duration(frames[^1].Cpu)},{Duration(frames[^1].Gpu)}");
                if (details.Length!=0)
                {
                    var fields=details[k].Split(" END")[0].Split(',');
                    if (!details[k].StartsWith(label,StringComparison.Ordinal) || !details[k].Contains(" END") ||
                        fields.Length!=4+passes)
                        throw new InvalidDataException("Unpaired render passes: "+label);
                    for (int p=0;p<passes;p++)
                    {
                        string raw=fields[4+p];
                        double duration=raw=="NA" ? double.NaN : Number(raw)/1e6;
                        if (raw!="NA" && !(double.IsFinite(duration) && duration>0))
                            throw new InvalidDataException("Invalid render pass duration: "+label);
                        passCsv.AppendLine($"{label}{last},{p},{Duration(duration)},{Duration(frames[^1].Gpu)}");
                    }
                    if (spans.Length!=0)
                    {
                        var segments=spans[k].Split(" END")[0].Split(',');
                        if (issued!=1 || !spans[k].StartsWith(label,StringComparison.Ordinal) ||
                            !spans[k].Contains(" END") || segments.Length!=5+2*passes)
                            throw new InvalidDataException("Invalid pass boundaries: "+label);
                        long sum=0;
                        if (ops.Length!=0)
                        {
                            string row=ops[k];
                            int end=row.IndexOf(" END",StringComparison.Ordinal);
                            if (!row.StartsWith(label,StringComparison.Ordinal) || end<=label.Length)
                                throw new InvalidDataException("Unpaired command trace: "+label);
                            var groups=new List<string>();
                            var gap=new List<string>();
                            foreach (string op in row[label.Length..end].Split('|'))
                            {
                                if (op.Contains(',') || op.Contains('"'))
                                    throw new InvalidDataException("Invalid command trace: "+label);
                                if (op.StartsWith("scene:",StringComparison.Ordinal))
                                {
                                    groups.Add(string.Join("|",gap));
                                    gap.Clear();
                                    groups.Add(op);
                                }
                                else gap.Add(op);
                            }
                            groups.Add(string.Join("|",gap));
                            if (groups.Count!=passes*2+1)
                                throw new InvalidDataException("Command and depth pass count mismatch: "+label);
                            for (int j=0;j<groups.Count;j++) trace.AppendLine($"{label}{last},{j},{groups[j]}");
                            if (render.Length>0)
                            {
                                var passesInOrder=row[label.Length..end].Split('|').Where(op=>
                                    op.StartsWith("scene:",StringComparison.Ordinal) ||
                                    op.StartsWith("render:",StringComparison.Ordinal)).ToArray();
                                var slices=render[k].Split(" END")[0].Split(',');
                                if (!render[k].StartsWith(label,StringComparison.Ordinal) || !render[k].Contains(" END") ||
                                    slices.Length!=5+2*passesInOrder.Length)
                                    throw new InvalidDataException("Unpaired render intervals: "+label);
                                long[] totals=new long[groups.Count];
                                int segment=0;
                                for (int j=0;j<slices.Length-4;j++)
                                {
                                    string op=j%2==0 ? "gap" : passesInOrder[j/2];
                                    bool depth=op.StartsWith("scene:",StringComparison.Ordinal);
                                    if (depth) segment++;
                                    string raw=slices[j+4];
                                    long elapsed=raw=="NA" ? 0 : long.Parse(raw,NumberStyles.None,Inv);
                                    if (elapsed==0 && raw!="NA") throw new InvalidDataException("Expected NA: "+label);
                                    totals[segment]=checked(totals[segment]+elapsed);
                                    if (depth) segment++;
                                    string value=elapsed==0 ? "NA" : Duration(elapsed/1e6);
                                    renders.AppendLine($"{label}{last},{j},{op},{value},{Duration(frames[^1].Gpu)}");
                                }
                                for (int j=0;j<totals.Length;j++)
                                    if (segments[j+4]!=(totals[j]==0 ? "NA" : totals[j].ToString(Inv)))
                                        throw new InvalidDataException("Render interval sum mismatch: "+label);
                            }
                        }
                        for (int j=0;j<=2*passes;j++)
                        {
                            string raw=segments[4+j];
                            bool pass=j%2==1;
                            if (pass && raw!=fields[4+j/2])
                                throw new InvalidDataException("Inconsistent pass timing: "+label);
                            long elapsed=raw=="NA" ? 0 : long.Parse(raw,NumberStyles.None,Inv);
                            if (elapsed==0 && raw!="NA") throw new InvalidDataException("Expected NA: "+label);
                            sum=checked(sum+elapsed);
                            string kind=pass ? "pass" : j==0 ? "before" : j==2*passes ? "after" : "between";
                            string value=elapsed==0 ? "NA" : Duration(elapsed/1e6);
                            spanCsv.AppendLine($"{label}{last},{j},{kind},{value},{Duration(frames[^1].Gpu)}");
                        }
                        if (sum!=ns && !(sum==0 && double.IsNaN(ns)))
                            throw new InvalidDataException("Segment sum differs from submission: "+label);
                    }
                }
            }
        }
        Directory.CreateDirectory(output);
        var csv=new StringBuilder("mode,motion,round,metric,valid,missing,missingRate,min,median,mean,p90,p95,p99,max\n");
        foreach (var set in frames.GroupBy(f=>(f.Mode,f.Motion)))
        foreach (int round in new[]{-1,0,1,2})
        {
            var items=set.Where(f=>round==-1 || f.Round==round).ToArray();
            void Add(string metric,Func<Frame,double> get)
            {
                var values=items.Select(get).Where(double.IsFinite).Order().ToArray();
                int n=values.Length, missing=items.Length-n;
                double Q(double p)
                {
                    double x=p*(n-1);
                    int a=(int)x;
                    return values[a]+(values[(int)Math.Ceiling(x)]-values[a])*(x-a);
                }
                string stats=n==0 ? "NA,NA,NA,NA,NA,NA,NA" :
                    string.Join(",",new[]{values[0],Q(.5),values.Average(),Q(.9),Q(.95),Q(.99),values[^1]}.Select(v=>v.ToString("R",Inv)));
                csv.AppendLine(FormattableString.Invariant($"{set.Key.Mode},{set.Key.Motion},{round},{metric},{n},{missing},{(double)missing/items.Length:R},{stats}"));
            }
            Add("cameraCpuMs",f=>f.Cpu);
            Add("sceneSubmitGpuMs",f=>f.Gpu);
            Add("queueWriteBytes",f=>f.Bytes);
            Add("queueWrites",f=>f.Writes);
            Add("queueSubmits",f=>f.Submits);
            Add("commandBuffers",f=>f.Buffers);
            Add("depthPasses",f=>f.Passes);
        }
        File.WriteAllText(Path.Combine(output,"timing.csv"),csv.ToString());
        File.WriteAllText(Path.Combine(output,"frames.csv"),timeline.ToString());
        if (details.Length!=0) File.WriteAllText(Path.Combine(output,"passes.csv"),passCsv.ToString());
        if (spans.Length!=0) File.WriteAllText(Path.Combine(output,"segments.csv"),spanCsv.ToString());
        if (ops.Length!=0) File.WriteAllText(Path.Combine(output,"commands.csv"),trace.ToString());
        if (render.Length!=0) File.WriteAllText(Path.Combine(output,"render.csv"),renders.ToString());
        if (brg) File.WriteAllLines(Path.Combine(output,"brg.csv"),receipts.Prepend(
            "mode,motion,round,camera,generation,firstSequence,lastSequence,relativeBytes,poseResolutions,residentUpdates,fullUploads,rendererScans"));
        Chart(output,frames,caps,timestamp,uploads.Length==0 ? "未取得" : uploaded+" B",brg);
        Console.WriteLine($"{caps}, timestamp={timestamp}, CPU={frames.Count(f=>double.IsFinite(f.Cpu))}/{k}, GPU={frames.Count(f=>double.IsFinite(f.Gpu))}/{k}");
    }
}
