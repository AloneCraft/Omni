using System.Globalization;
using System.Net;
using System.Text;
using static Omni.Verification.DepthDistribution;

namespace Omni.Developer;

// The six-mode fixture writes fixed, unquoted, invariant CSV. Use the existing readers
// first so incomplete runs and stale frame/format records cannot become comparisons.
internal static class DepthKnotComparison
{
    // Join the already validated pair reports. Keep common-input and uniformly
    // sampled boundaries separate, including when both use the same encoder.
    public static void Summary(string root,string? legacyRenderer=null,string? legacyBrg=null)
    {
        Check((legacyRenderer==null)==(legacyBrg==null),"Both legacy routes required");
        var rows=new List<string>{"route,mode,variant,objects,motion,baseRun,candidateRun,uniformRun,baseUpperM,commonUpperM,uniformLowerM,uniformUpperM,uniformChangePct,cpuA,cpuB,cpuSavedPct,gpuA,gpuB,gpuSavedPct,cpuRanges,gpuRanges,missingGpuA,missingGpuB,legacyRun,legacyCpuMs,legacyGpuMs,legacyCpuSavedPct,legacyGpuSavedPct,legacyMissingGpu,legacyCpuRanges,legacyGpuRanges"};
        var page=new StringBuilder("""
            <!doctype html><html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>LargeWorld ｜ 50 km の精度と描画時間</title>
            <style>body{font:16px/1.6 system-ui;margin:4vw;color:#192f42;background:#f6f9fb}main{max-width:1280px;margin:auto}
            table{border-collapse:collapse;background:white;width:100%;font-variant-numeric:tabular-nums;white-space:nowrap}
            th,td{padding:.65rem;text-align:right;border-bottom:1px solid #d4e0e6}th{background:#173854;color:white}
            select{font:inherit;padding:.4rem;margin:.4rem;border:1px solid #758f9d;border-radius:.4rem}section{overflow:auto}
            small{display:block;color:#4b6470}a{color:#006761}td[data-state="増加"]{color:#a3370a}td[data-state="短縮"]{color:#006047}
            h1{font-size:1.65rem}nav{margin:1rem 0}</style><main>
            <h1>LargeWorld ｜ 50 km の精度と描画時間</h1>
            <p>現行 H2 を基準に、同じカメラ位置での比較と、配分ごとに位相を均等にした128地点での比較を分けています。
            E25 は両描画順の平均誤表示率が25%以下になる板間隔。小さいほど近い板を識別できます。</p>
            <nav><select aria-label="経路"><option>Renderer</option><option>BRG</option></select>
            <select aria-label="形式"><option>D32</option><option>D24</option><option>D16</option></select>
            <select aria-label="物体数"><option value="2">二枚板</option><option value="95">95物体</option></select>
            <select aria-label="カメラ"><option value="still">静止</option><option value="translate">平行移動</option><option value="rotate">回転</option></select></nav>
            <p id="notice"></p><section><table><thead><tr><th>候補<th>現行 E25 上端<th>同位置の上端<th>均等位相の区間<th>上端変化<th>CPU 中央値 ms<th>GPU 中央値 ms<th>GPU 欠測<th>従来対数からの短縮率</tr></thead><tbody>
            """);
        foreach(string route in new[]{"R","Brg"})
        {
            string label=route=="R"?"Renderer":"BRG";
            string? baseline=null;
            string? oldRoot=route=="R"?legacyRenderer:legacyBrg;
            string oldName="legacy"+route;
            string[][] legacy=[];
            string[][] legacyRounds=[];
            if(oldRoot!=null)
            {
                Check(Lines(oldRoot,"device.txt")[0].EndsWith($" H2=False BRG={route=="Brg"} timing=True metric=E25-v2-matched-legacy",StringComparison.Ordinal),
                    "Expected matched legacy route: "+label);
                DepthTiming.Write(Path.Combine(root,oldName+".csv"),[Path.Combine(oldRoot,"timing.csv")]);
                legacy=Rows(root,oldName+".csv");
                legacyRounds=Rows(root,oldName+".rounds.csv");
                Check(legacy.Length==18 && legacy.All(r=>r[4]=="False" && r[7]=="240" && r[8]=="0"),
                    "Expected complete legacy timing");
            }
            foreach(var (tag,bins,title) in new[]{("Trial",0,"形式別 mixed"),("Left",0,"左端3次・逆数"),("Lin8",8,"8分割"),("Lin16",16,"16分割")})
            {
                string pair=tag+route, dir=Path.Combine(root,pair);
                string phase=bins==0?pair+"/phase":"kGrid"+bins+"Phase"+route;
                string[][] data=Rows(Path.Combine(root,phase),"phase-comparison.csv");
                var common=Rows(dir,"gaps.csv");
                var times=Rows(dir,"times.csv").Where(t=>t[0].StartsWith('d')).ToArray();
                var trialRounds=Rows(dir,"b.rounds.csv").ToLookup(TimeKey);
                string baseRun=Rows(dir,"a.csv").Select(t=>t[6]).Distinct().Single();
                string trial=Rows(dir,"b.csv").Select(t=>t[6]).Distinct().Single();
                baseline??=baseRun;
                Check(baseRun==baseline && trial!=baseRun && times.Length==18,"Inconsistent timing runs");
                if(oldRoot!=null)
                {
                    var parent=Directory.GetParent(Path.GetFullPath(Path.TrimEndingDirectorySeparator(oldRoot)))!.FullName;
                    string reference=Lines(oldRoot,"device.txt")[0];
                    string suffix=$" H2=False BRG={route=="Brg"} timing=True metric=E25-v2-matched-legacy";
                    string current=reference[..^suffix.Length]+$" H2=True BRG={route=="Brg"} timing=True metric=E25-v2-six";
                    foreach(string id in new[]{baseRun,trial})
                    {
                        Check(id.Length==19 && id.All(c=>char.IsAsciiDigit(c)||c=='-'),"Invalid timing ID");
                        Check(Lines(Path.Combine(parent,id),"device.txt")[0]==current,"Device or route differs");
                    }
                }
                foreach(string mode in new[]{"d16","d24","d32"})
                {
                    string brg=(route=="Brg").ToString();
                    var gap=common.Single(g=>g[0]==mode);
                    var endpoints=data.Where(r=>r[2]==mode && r[21]=="Bracketed").ToArray();
                    Check(endpoints.Length==(bins==0?2:1) && gap[1]=="Bracketed" && gap[2]=="Bracketed","Missing boundary");
                    var e=endpoints[^1];
                    Check(e[1]=="True" && e[3]==brg && e[7]=="128" && e[22]=="50000" && e[23]=="1" &&
                        e[25]=="E25" && e[26]==bins.ToString() && (bins!=0 || Number(e[20])==Number(gap[6])),
                        "Mismatched phase sample: "+phase+" "+mode);
                    double change=100*(Number(e[20])/Number(gap[4])-1);
                    string Display(string x)=>Val(Number(x)*(mode=="d16"?1:mode=="d24"?100:1000))+
                        (mode=="d16"?" m":mode=="d24"?" cm":" mm");
                    foreach(string count in new[]{"2","95"})
                    foreach(string motion in new[]{"still","translate","rotate"})
                    {
                        var t=times.Single(t=>t[0]==mode && t[1]==brg && t[2]==count && t[3]==motion);
                        Check(t.Length==16 && t[4]=="True" &&
                            t.Skip(6).Take(6).Concat(t.Skip(14)).All(x=>x=="" || double.IsFinite(Number(x))) &&
                            t.Skip(12).Take(2).All(s=>s is "重複" or "増加" or "短縮" or "欠測"),
                            "Invalid timing row in "+pair);
                        string legacyFields=",,,,,,,", legacyCell=mode=="d16"?"該当なし":"未指定";
                        if(oldRoot!=null && mode!="d16")
                        {
                            var old=legacy.Single(r=>r[0]==mode && r[1]==brg && r[2]==count && r[3]==motion && r[5]==t[5]);
                            string Saving(int index,int column)=>old[index]!="" && t[column]!="" && Number(old[index])>0 && Number(t[column])>0
                                ?Val(100*(1-Number(t[column])/Number(old[index]))):"";
                            string cpu=Saving(11,7),gpu=Saving(13,10);
                            var oldRounds=legacyRounds.Where(r=>TimeKey(r)==TimeKey(old));
                            string Compare(int col)=>CompareRounds(oldRounds,trialRounds[TimeKey(t)],col);
                            string cpuState=Compare(12),gpuState=Compare(14);
                            legacyFields=$"{old[6]},{old[11]},{old[13]},{cpu},{gpu},{old[10]},{cpuState},{gpuState}";
                            legacyCell=$"<a href='{oldName}.html'>CPU {(cpu==""?"欠測":cpu+"% "+cpuState)} ・ GPU {(gpu==""?"欠測":gpu+"% "+gpuState)}</a><small>従来 GPU 欠測 {old[10]}</small>";
                        }
                        rows.Add($"{label},{mode},{tag},{count},{motion},{baseRun},{trial},{e[0]},{gap[4]},{gap[6]},{e[19]},{e[20]},{Val(change)},"+string.Join(",",t.Skip(6))+","+legacyFields);
                        string Cost(int column,int state)
                        {
                            string value=t[column+2]==""?"欠測":$"{t[column]} → {t[column+1]}<small>短縮率 {t[column+2]}% ・ {t[state]}</small>";
                            return $"<td data-state='{t[state]}'>{value}";
                        }
                        page.Append($"<tr data-key='{label}-{mode.ToUpperInvariant()}-{count}-{motion}'><td><a href='{pair}/index.html'>{title}</a><td>{Display(gap[4])}<td>{Display(gap[6])}<td><a href='{phase}/index.html'>{Display(e[19])} ～ {Display(e[20])}</a><td>{Val(change)}%{Cost(6,12)}{Cost(9,13)}<td>{t[14]} → {t[15]}<td>{legacyCell}</tr>");
                    }
                }
            }
        }
        page.Append("""
            </tbody></table></section><p>時間は現行 → 候補。各条件3巡×80フレーム。短縮率が正なら候補が高速です。
            「重複」は3巡の中央値の範囲が重なったことを示し、有意差検定は行っていません。
            板間隔は二枚板の測定値で、物体数とカメラの選択は時間だけに適用します。</p>
            <p>従来対数は現在の共通描画経路で旧配分を使った対照です。D16には対応する旧方式がありません。旧版当時との比較には使えません。</p>
            <p><a href="summary.csv">全144条件のCSV</a>　候補名から比較の詳細、区間から位相別の測定記録を開けます。</p>
            </main><script>
            const menus=[...document.querySelectorAll('select')];
            function update(){
              const key=menus.map(m=>m.value).join('-');
              for(const row of document.querySelectorAll('tbody tr'))row.hidden=row.dataset.key!==key;
              document.getElementById('notice').textContent=menus[0].value==='Renderer'&&menus[2].value==='95'?
                '通常 Renderer の95物体で座標判定の警告があります。性能値は暫定です。':'';
            }
            for(const menu of menus)menu.onchange=update;update();</script></html>
            """);
        File.WriteAllLines(Path.Combine(root,"summary.csv"),rows);
        File.WriteAllText(Path.Combine(root,"summary.html"),page.ToString());
    }

    static string[] Lines(string root,string name)=>File.ReadAllLines(Path.Combine(root,name));
    static string[][] Rows(string dir,string name)=>Lines(dir,name).Skip(1).Select(l=>l.Split(',')).ToArray();
    static double Number(string v)=>double.Parse(v,CultureInfo.InvariantCulture);
    static string Val(double n)=>n.ToString("G8",CultureInfo.InvariantCulture);
    static string TimeKey(string[] row)=>string.Join(",",row.Take(6));
    public static void Repeat(string output,string a1,string b1,string b2,string a2)
    {
        string[] inputs=[a1,b1,b2,a2];
        var ids=inputs.Select(p=>new DirectoryInfo(p).Name).ToArray();
        Check(ids.Distinct().Count()==4 && ids.SequenceEqual(ids.Order(StringComparer.Ordinal)) &&
            ids.All(s=>DateTime.TryParseExact(s,"yyyyMMdd-HHmmss-fff",CultureInfo.InvariantCulture,DateTimeStyles.None,out _)),
            "Expected four independent runs in A B B A order");
        var device=Lines(a1,"device.txt");
        Check(device[0].Contains(" H2=True ") && device[0].EndsWith(" timing=True metric=E25-v2-six",StringComparison.Ordinal)
            && device.Contains("visibility=instances-v1"),"Expected six-way H2 timing with visibility records");
        var formats=Lines(a1,"formats.csv");
        foreach(var p in inputs)
            Check(Lines(p,"device.txt").SequenceEqual(device) && Lines(p,"formats.csv").SequenceEqual(formats),
                "Device, route, shader, projection or attachment changed: "+p);
        Directory.CreateDirectory(output);
        var report=new List<string>{"mode,brg,objects,motion,h2,attachment,cpuMedianA,cpuMedianB,cpuFirst,cpuSecond,cpuBoth,gpuMedianA,gpuMedianB,gpuFirst,gpuSecond,gpuBoth,missingGpuA,missingGpuB"};
        var data=new List<Dictionary<string,string[]>>();
        var rounds=new List<ILookup<string,string[]>>();
        foreach(string variant in new[]{"a","b"})
        {
            var pair=variant=="a"?new[]{a1,a2}:new[]{b1,b2};
            DepthTiming.Write(Path.Combine(output,variant+".csv"),pair.Select(p=>Path.Combine(p,"timing.csv")));
            var summary=Rows(output,variant+".csv").ToDictionary(TimeKey);
            Check(summary.Count==36 && summary.Values.All(r=>r[7]=="480" && r[8]=="0"),"Missing timing frames");
            data.Add(summary);
            rounds.Add(Rows(output,variant+".rounds.csv").ToLookup(TimeKey));
        }
        foreach(var (key,a) in data[0])
        {
            var b=data[1][key];
            string Metric(int col)
            {
                string Trial(int i,int j)=>CompareRounds(rounds[0][key].Where(r=>r[6]==ids[i]),
                    rounds[1][key].Where(r=>r[6]==ids[j]),col+1);
                string first=Trial(0,1),second=Trial(3,2);
                string both=first=="欠測" || second=="欠測"?"欠測":
                    first==second?first:"方向未確定";
                return $"{a[col]},{b[col]},{first},{second},{both}";
            }
            report.Add($"{key},{Metric(11)},{Metric(13)},{a[10]},{b[10]}");
        }
        File.WriteAllLines(Path.Combine(output,"repeat.csv"),report);
        File.WriteAllLines(Path.Combine(output,"order.txt"),new[]{device[0]}.Concat(ids.Select((id,i)=>$"{"ABBA"[i]} {id}")));
    }
    static string CompareRounds(IEnumerable<string[]> a,IEnumerable<string[]> b,int column)
    {
        var x=a.Select(r=>r[column]).ToArray();
        var y=b.Select(r=>r[column]).ToArray();
        if(x.Length!=3 || y.Length!=3 || x.Concat(y).Any(s=>!double.TryParse(s,CultureInfo.InvariantCulture,out var n) || !double.IsFinite(n) || n<=0))
            return "欠測";
        return x.Max(Number)<y.Min(Number)?"増加":y.Max(Number)<x.Min(Number)?"短縮":"重複";
    }
    // Skip iteration and receipt as the two searches can take different paths.
    static string PointKey(string[] row)=>string.Join(",",row.Take(2).Concat(row[3..12]));
    static void Check(bool condition,string reason)
    {
        if (!condition) throw new InvalidDataException(reason);
    }

    public static void Write(string output,string phaseA,string phaseB,string timeA,string timeB)
    {
        var roots=new[]{phaseA,phaseB,timeA,timeB};
        string[] ids=roots.Select(p=>new DirectoryInfo(p).Name).ToArray();
        Check(ids.Distinct().Count()==4,"Four independent runs required");
        string device=Lines(phaseA,"device.txt")[0];
        Check(device.EndsWith(" timing=False metric=E25-v2-six",StringComparison.Ordinal)
            && device.Contains(" H2=True "),"Expected H2 E25 six-way phase run");
        foreach (string root in roots)
        {
            bool timing=root==timeA || root==timeB;
            Check(Lines(root,"device.txt")[0]==(timing?device.Replace("timing=False","timing=True"):device),
                "Device or rendering route changed: "+root);
            Check(Lines(root,"formats.csv").SequenceEqual(Lines(phaseA,"formats.csv")) &&
                Rows(root,"formats.csv").All(f=>f[^1]=="Matched"),"Attachment mismatch: "+root);
        }
        Check(Lines(phaseA,"phase-grid.csv").SequenceEqual(Lines(phaseB,"phase-grid.csv")),"Different phase grids");
        Directory.CreateDirectory(output);
        DepthPhaseReport.Write(Path.Combine(output,"phase"),[Path.Combine(phaseA,"phase-scan.csv"),Path.Combine(phaseB,"phase-scan.csv")]);
        DepthTiming.Write(Path.Combine(output,"a.csv"),[Path.Combine(timeA,"timing.csv")]);
        DepthTiming.Write(Path.Combine(output,"b.csv"),[Path.Combine(timeB,"timing.csv")]);
        var html=new StringBuilder("""
            <!doctype html><html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>LargeWorld 符号化比較</title><style>
            body{font:15px system-ui;margin:3vw;color:#183345}table{border-collapse:collapse;font-variant-numeric:tabular-nums}
            td,th{padding:.45em .7em;border-bottom:1px solid #ccdce1;text-align:right;white-space:nowrap}
            th{background:#15475c;color:white;position:sticky;top:0}tr:nth-child(even){background:#eff7f7}
            a{color:#016669}small{display:block}section{overflow:auto;max-height:75vh}</style>
            <h1>LargeWorld 符号化比較</h1>
            """);
        html.Append($"<p>{WebUtility.HtmlEncode(device)}</p><p>基準 A → 候補 B。位相 A・B、計時 A・B の順で {WebUtility.HtmlEncode(string.Join(" / ",ids))}</p>");
        html.Append("<h2>両描画順の E25</h2><p>範囲は25%超の下端と25%以下の上端（m）。差は同じ入力の地点数。逆転は全試料の延べ画素数。</p><section><table><tr><th>形式<th>A<th>B<th>上端変化<th>共通地点<th>深度番号差<th>誤表示差<th>逆転 A → B</tr>");
        var pointsA=Rows(phaseA,"phase-points.csv");
        var pointsB=Rows(phaseB,"phase-points.csv");
        var hist=new List<string>{"mode,bins,near,far,stepM,minCount,maxCount,maxGapFraction,state,histogram"};
        var summary=new List<string>{"mode,stateA,stateB,failA,passA,failB,passB,upperChangePct,common,depthDifferences,orderDifferences,reversedPixelsA,reversedPixelsB"};
        foreach (string mode in new[]{"d16","d24","d32","standard16","standard24","standard"})
        {
            var a=Rows(phaseA,"phase-scan.csv").LastOrDefault(r=>r[0]==mode);
            var b=Rows(phaseB,"phase-scan.csv").LastOrDefault(r=>r[0]==mode);
            string State(string dir,string[]? row)=>row?[^1]??Rows(dir,"phase-grid.csv").Single(r=>r[0]==mode)[^1];
            string Range(string dir,string[]? row)=>row?[^1]=="Bracketed"?Val(Number(row[^3]))+" ～ "+Val(Number(row[^2])):State(dir,row);
            var x=pointsA.Where(r=>r[0]==mode).ToDictionary(PointKey);
            var y=pointsB.Where(r=>r[0]==mode).ToDictionary(PointKey);
            var common=x.Keys.Intersect(y.Keys).ToArray();
            if (mode.StartsWith('d')) Check(common.Length>=128 && common.Length%128==0,"Missing shared phases: "+mode);
            Check(common.All(k=>x[k][13]==y[k][13]),"Different overlap: "+mode);
            int depths=common.Count(k=>x[k][12]!=y[k][12]);
            int orders=common.Count(k=>x[k][14]!=y[k][14] || x[k][15]!=y[k][15]);
            if (mode.StartsWith('d'))
            {
                var grid=Rows(phaseB,"phase-grid.csv").Single(r=>r[0]==mode);
                double distance=Number(grid[1]),near=Number(grid[2]),far=Number(grid[3]);
                int count=mode=="d16"?65534:mode=="d24"?Intervals24:Codes;
                var controls=pointsB.Where(p=>p[0]==mode && p[2]=="0").Select(p=>Number(p[7])).ToArray();
                Check(controls.Length==128,"Missing controls");
                foreach (int bins in new[]{0,8,16})
                {
                    double origin=Piece(near,bins),span=Piece(far,bins)-origin;
                    double Phase(double d)
                    {
                        double code=(Piece(d,bins)-origin)*count/span;
                        return code-Math.Floor(code);
                    }
                    var fractions=controls.Select(Phase).OrderBy(t=>t).ToArray();
                    int[] h=new int[16];
                    foreach (double f in fractions) h[(int)(f*h.Length)]++;
                    double gap=fractions.Append(1+fractions[0]).Skip(1).Zip(fractions,(a,b)=>a-b).Max();
                    double target=Piece(distance,bins)+span/count;
                    double step=DepthLinearStudy.Decode(target,bins)-distance;
                    string state=h.All(n=>Math.Abs(n-8)<=1)?"Ready":"PhaseImbalance";
                    hist.Add($"{mode},{bins},{Val(near)},{Val(far)},{Val(step)},{h.Min()},{h.Max()},{Val(gap)},{state},{string.Join('|',h)}");
                }
            }
            long rx=x.Values.Sum(r=>long.Parse(r[18])),ry=y.Values.Sum(r=>long.Parse(r[18]));
            var change=a?[^1]=="Bracketed" && b?[^1]=="Bracketed"?Val(100*(Number(b[^2])/Number(a[^2])-1)):"";
            summary.Add($"{mode},{State(phaseA,a)},{State(phaseB,b)},{a?[^3]},{a?[^2]},{b?[^3]},{b?[^2]},{change},{common.Length},{depths},{orders},{rx},{ry}");
            html.Append($"<tr><td>{mode}<td>{Range(phaseA,a)}<td>{Range(phaseB,b)}<td>{(change==""?"—":change+"%")}<td>{common.Length}<td>{depths}<td>{orders}<td>{rx} → {ry}</tr>");
        }
        html.Append("</table></section><p><a href='phase/index.html'>位相統計</a>　<a href='gaps.csv'>境界 CSV</a>　<a href='sampling.csv'>同じ128地点の配分別位相</a></p>");
        html.Append("<p>位相統計の理論値は現行 H2 基準。折れ線の候補では sampling.csv の bins 8 または16を参照してください。PhaseImbalance は16区間のいずれかが7～9地点を外れた状態で、同じ地点での比較に限ります。bins 0 は現行 H2 です。</p>");
        var timesA=Rows(output,"a.csv").ToDictionary(TimeKey);
        var timesB=Rows(output,"b.csv").ToDictionary(TimeKey);
        var roundsA=Rows(output,"a.rounds.csv").ToLookup(TimeKey);
        var roundsB=Rows(output,"b.rounds.csv").ToLookup(TimeKey);
        Check(timesA.Count==36 && timesA.Keys.ToHashSet().SetEquals(timesB.Keys),"Different timing populations");
        var times=new List<string>{"mode,brg,objects,motion,h2,attachment,cpuA,cpuB,cpuSavedPct,gpuA,gpuB,gpuSavedPct,cpuRanges,gpuRanges,missingGpuA,missingGpuB"};
        html.Append("<h2>描画時間の中央値（ms）</h2><p>短縮率が正なら候補が短時間。各3巡の中央値の範囲が重なるときは重複と表示。統計的有意性は判定していません。standard は標準D32です。</p><section><table><tr><th>形式<th>物体数<th>動き<th>CPU A → B<th>短縮率<th>3巡<th>GPU A → B<th>短縮率<th>3巡<th>GPU欠測 A → B</tr>");
        foreach (var (key,a) in timesA)
        {
            var b=timesB[key];
            Check(a[6]==ids[2] && b[6]==ids[3],"Timing run mismatch");
            string Fields(int column)
            {
                bool Valid(string s)=>double.TryParse(s,CultureInfo.InvariantCulture,out double v) && v>0 && double.IsFinite(v);
                string status="欠測",pct="";
                if (Valid(a[column]) && Valid(b[column]))
                {
                    pct=Val(100*(1-Number(b[column])/Number(a[column])));
                    status=CompareRounds(roundsA[key],roundsB[key],column+1);
                }
                html.Append($"<td>{a[column]} → {b[column]}<td>{(pct==""?"—":pct+"%")}<td>{status}");
                return $"{a[column]},{b[column]},{pct},{status}";
            }
            html.Append($"<tr><td>{a[0]}<td>{a[2]}<td>{a[3]}");
            var cpu=Fields(11).Split(',');
            var gpu=Fields(13).Split(',');
            html.Append($"<td>{a[10]} → {b[10]}</tr>");
            times.Add($"{key},{cpu[0]},{cpu[1]},{cpu[2]},{gpu[0]},{gpu[1]},{gpu[2]},{cpu[3]},{gpu[3]},{a[10]},{b[10]}");
        }
        html.Append("</table></section><p><a href='times.csv'>比較 CSV</a>　<a href='a.html'>基準の詳細</a>　<a href='b.html'>候補の詳細</a></p></html>");
        File.WriteAllLines(Path.Combine(output,"gaps.csv"),summary);
        File.WriteAllLines(Path.Combine(output,"sampling.csv"),hist);
        File.WriteAllLines(Path.Combine(output,"times.csv"),times);
        File.WriteAllText(Path.Combine(output,"index.html"),html.ToString());
    }
}
