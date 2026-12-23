using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Omni.Developer;

/// <summary>隔離した算術試験の記録だけを集計する。ソフトウェア描画時も GPU 時間は算出しない。</summary>
internal static class RelativeWorkerReport
{
    private const string Header = "count,requested,workers,kind,batch,layout,round,order,camera,submitMs,completeMs,totalMs,mainGC,burst,checked";
    private record Row(int N, string Requested, int Workers, string Kind, int Batch, int Layout, int Round,
        int Order, int Camera, double Submit, double Finish, double Total, long GC, bool Burst, int Sample);

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    private static double Number(string value)
    {
        double x = double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
        Require(double.IsFinite(x) && x >= 0, "Invalid time " + value);
        return x;
    }

    private static Row Read(string line)
    {
        var f = line.Split(',');
        Require(f.Length == 15, "Expected 15 worker fields");
        int I(int i) => int.Parse(f[i], NumberStyles.None, CultureInfo.InvariantCulture);
        return new Row(I(0), f[1], I(2), f[3], I(4), I(5), I(6), I(7), I(8), Number(f[9]),
            Number(f[10]), Number(f[11]), I(12), bool.Parse(f[13]), I(14));
    }

    private static double Q(IEnumerable<double> samples, double quantile)
    {
        var values = samples.Order().ToArray();
        double at = quantile * (values.Length - 1);
        int i = (int)at;
        return values[i] + (values[(int)Math.Ceiling(at)] - values[i]) * (at - i);
    }

    // The same numeric rows feed the downloadable tables and the offline view.
    private static void WriteChart(string folder,List<string> totals,List<string> pairs,List<string> measurements)
    {
        var data = JsonSerializer.Serialize(new {totals,pairs,measurements});
        string html = """
<!doctype html><html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Omni 相対座標計算の比較</title>
<style>
*{box-sizing:border-box}body{max-width:1120px;margin:auto;padding:20px;font:15px/1.55 system-ui,sans-serif;color:#163047;background:#f5f7fa}
h1{font-size:1.5rem;margin:0}h2{font-size:1.12rem;margin:0 0 .5rem}p{margin:8px 0}section{background:white;margin:16px 0;border:1px solid #d8e2ed;border-radius:12px;padding:16px}
a{color:#135e9f}nav,header{display:flex;align-items:end;gap:10px;flex-wrap:wrap}label{display:grid;font-size:.88rem;gap:3px}
select{font:inherit;font-size:1rem;padding:6px;background:white;color:inherit;border:1px solid #aabbd0;border-radius:5px}
.scroll{overflow-x:auto}table{font-variant-numeric:tabular-nums;border-collapse:collapse;width:100%;white-space:nowrap;font-size:.91rem}
th,td{padding:6px 8px;border-bottom:1px solid #deebf2;text-align:right}th:first-child,td:first-child{text-align:left}th{background:#f1f6fa}
small,.note{color:#435e75;font-size:.87rem}.bars{width:37%;min-width:125px}i{display:block;height:12px;background:#2c69a5;border-radius:2px}i.alt{background:#b5531a}
.key{display:inline-block;width:1em;height:.7em;margin-left:10px}b{color:#12675d}
</style>
<h1>Omni　相対座標計算の比較</h1>
<p>CPU のみ / Unity Editor / 高精度の相対位置・指数・物体座標系の視点の高位と低位</p>
<p>物体は事前に配列へ格納。変更検出、親子階層、転送、描画は含みません。ワーカー数は Unity の設定値です。</p>
<header><label>測定を選択<select id="trial"></select></label><label>物体数<select id="count"></select></label>
<label>上段のバッチ件数<select id="batch"></select></label><label>上段の時間<select id="quantile">
<option value="totalMedianMs">中央値</option><option value="p95Ms">p95</option><option value="p99Ms">p99</option></select></label></header>
<p id="meta" class="note"></p>
<section><h2>Job＋Burst　ワーカー数ごとの経過時間</h2>
<p class="note">短いほど高速。単位は ms。「差の中央値」は同じ回の「別配列 − 一体型」を集計した値です。負なら別配列、正なら一体型のほうが速い傾向です。</p>
<p><i class="key"></i> 位置と基底を別配列（SoA） <i class="key alt"></i> 物体ごとに一体型（AoS）</p>
<div class="scroll"><table><thead><tr><th>ワーカー設定</th><th>SoA</th><th>AoS</th><th>時間の比較</th><th>差の中央値</th><th>一体型が速い回数</th></tr></thead><tbody id="times"></tbody></table></div>
<p id="order" class="note"></p></section>
<section><h2>バッチ件数と逐次処理の比較</h2><header><label>ワーカー設定<select id="workers"></select></label><label>入力配置<select id="layout"><option>SoA</option><option>AoS</option></select></label></header>
<p class="note">配列逐次と Burst 逐次は標準設定の測定を共通の対照として表示します。Job 単独は標準・1・8 ワーカーのみ測定。時間の単位は ms。</p>
<div class="scroll"><table><thead><tr><th>計算方式</th><th>件 / バッチ</th><th>反復</th><th>発行 中央値</th><th>完了 中央値</th><th>合計 中央値</th><th>p95</th><th>p99</th><th>主スレッド GC 合計 (B)</th></tr></thead><tbody id="modes"></tbody></table></div>
<p class="note">発行は Schedule 呼び出し、完了は直後の Complete 呼び出しです。完了時間にはその間の実行が含まれます。逐次処理は合計で比較してください。各分位点は個別に計算したため、発行と完了の中央値の和は合計の中央値と異なることがあります。</p></section>
<nav><a href="runs.csv">各起動の検証件数</a><a href="timings.csv">時間・GC</a><a href="paired.csv">順序別の対応比較</a></nav>
<script>
const data=__WORKER_DATA__, $=id=>document.getElementById(id);
function parse([head,...rows]){const h=head.split(',');return rows.map(s=>Object.fromEntries(s.split(',').map((v,i)=>[h[i],v])))}
const runs=parse(data.measurements),rows=parse(data.totals),pairs=parse(data.pairs);
const fmt=value=>Number(value).toLocaleString('ja-JP',{maximumSignificantDigits:5});
function choices(id,items,preferred){
 const list=[...new Set(items)], selected=$(id).value||String(preferred);
 $(id).replaceChildren(...list.map(x=>new Option(x,x)));
 $(id).value=list.includes(selected)?selected:list.at(-1);
}
choices('trial',runs.map(t=>t.trial),runs[0].trial);
function label(k){return k==='default'?'標準 ('+runs.find(x=>x.trial===$('trial').value).defaultWorkers+')':k}
function row(id,values){const tr=$(id).insertRow();for(const v of values)tr.insertCell().textContent=v;return tr}
function draw(){
 const trial=$('trial').value, config=runs.find(x=>x.trial===trial), list=rows.filter(x=>x.trial===trial);
 choices('count',list.map(x=>x.count),config.maxObjects);
 const current=list.filter(x=>x.count===$('count').value), jobs=current.filter(x=>x.kind==='BurstJob');
 choices('batch',jobs.map(x=>x.batch).sort((a,b)=>a-b),64);
 const settings=[...new Set(jobs.map(x=>x.requested))].sort((a,b)=>(a==='default'?Infinity:+a)-(b==='default'?Infinity:+b));
 choices('workers',settings,'8');
 const field=$('quantile').value, group=jobs.filter(x=>x.batch===$('batch').value), max=Math.max(...group.map(x=>+x[field]),1e-9);
 $('meta').textContent='Unity '+config.unity+' / '+(config.reverse==='True'?'逆順':'正順')+' / 各 '+config.rounds+' 回 / 入力 SoA '+config.soaBytesPerObject+' B・AoS '+config.aosBytesPerObject+' B / 出力 '+config.outputBytesPerObject+' B / 全件照合の延べ件数 '+Number(config.checks).toLocaleString('ja-JP');
 $('times').replaceChildren();$('modes').replaceChildren();
 let flips=[];
 for (const k of settings){
   const time=layout=>+group.find(x=>x.requested===k&&x.layout===layout)[field];
   const a=time('SoA'),b=time('AoS');
   const p=pairs.find(x=>x.trial===trial&&x.count===$('count').value&&x.requested===k&&x.kind==='BurstJob'&&x.batch===$('batch').value);
   const cells=row('times',[label(k),fmt(a),fmt(b),'',fmt(p.soaMinusAosMedianMs),p.aosFaster+' / '+p.rounds]).cells;
   const bar=cells[3];bar.className='bars';
   for(const [v,c] of [[a,''],[b,'alt']]){const el=document.createElement('i');el.className=c;el.style.width=100*v/max+'%';bar.append(el)}
   if(p.soaFirstMedianMs*p.aosFirstMedianMs<0)flips.push(label(k));
 }
 $('order').textContent=flips.length?'先に実行する配列を替えると差の中央値の符号が反転したワーカー設定　'+flips.join('、'):'この選択では比較順による中央値の符号の反転はありません。';
 const kinds={Array:'配列逐次',BurstRun:'Burst 逐次',ManagedJob:'Job 単独',BurstJob:'Job＋Burst'};
 const entries=current.filter(x=>x.layout===$('layout').value&&(x.batch==='0'||x.requested===$('workers').value));
 for(const x of entries.sort((a,b)=>Object.keys(kinds).indexOf(a.kind)-Object.keys(kinds).indexOf(b.kind)||a.batch-b.batch)){
   row('modes',[kinds[x.kind],x.batch==='0'?'—':x.batch,x.samples,x.batch==='0'?'—':fmt(x.submitMedianMs),x.batch==='0'?'—':fmt(x.completeMedianMs),fmt(x.totalMedianMs),fmt(x.p95Ms),fmt(x.p99Ms),x.mainGC]);
 }
}
document.querySelectorAll('select').forEach(s=>s.addEventListener('change',draw));draw();
</script></html>
""";
        File.WriteAllText(Path.Combine(folder,"index.html"), html.Replace("__WORKER_DATA__",data));
    }


    private static void ValidateOutput(string folder, string[] trials)
    {
        Require(trials.Length > 0, "Specify one or more worker studies");
        if (Directory.Exists(folder) || File.Exists(folder)) throw new IOException("Output exists: " + folder);
        Require(trials.Length == trials.Distinct(StringComparer.OrdinalIgnoreCase).Count(), "Duplicate worker study");
    }

    private static (string Path, int Max, int Rounds, bool Reverse, string Log, string Version)
        LoadTrial(string root, string trial, string test)
    {
        Require(Regex.IsMatch(trial,@"^[A-Za-z0-9_-]+$"), "Bad trial name");
        string path = Path.Combine(root,trial);
        using var spec = JsonDocument.Parse(File.ReadAllText(path+".json"));
        using var result = JsonDocument.Parse(File.ReadAllText(path+".result.json"));
        var run = result.RootElement;
        var task = run.GetProperty("task");
        Require(run.GetProperty("ok").GetBoolean() && run.GetProperty("outcome").GetString()=="Passed" &&
            task.GetProperty("status").GetString()=="Succeeded" && task.GetProperty("exitCode").GetInt32()==0, "Unfinished worker test: " + trial);
        string[] args = spec.RootElement.GetProperty("arguments").EnumerateArray().Select(x=>x.GetString()??"").ToArray();
        string Arg(string key) => args[Array.IndexOf(args,key)+1];
        Require(args.Contains("-force-d3d12") && !args.Contains("-force-d3d11") &&
            Arg("-testFilter")==test && Path.GetFileName(Arg("-worldOutput"))==trial+".csv" &&
            Path.GetFileName(Arg("-logFile"))==trial+".log" && Path.GetFileName(Arg("-testResults"))==trial+".xml", "Wrong worker test inputs");
        int max = int.Parse(Arg("-worldCount"), CultureInfo.InvariantCulture);
        int rounds = int.Parse(Arg("-relativeRounds"), CultureInfo.InvariantCulture);
        bool reverse = args.Contains("-reverseStudy");
        Require(rounds>0 && rounds%4==0, "Bad study dimensions");
        var xml = XDocument.Load(path+".xml");
        var tests = xml.Descendants("test-case").ToArray();
        Require(tests.Length==1 && (string?)tests[0].Attribute("fullname")==test &&
            (string?)tests[0].Attribute("result")=="Passed" && (string?)xml.Root?.Attribute("result")=="Passed", "Worker test did not pass");
        string log = File.ReadAllText(path+".log").Replace("\r","");
        var unity = Regex.Match(log,@"(?m)^Initialize engine version: ([\w.]+) ");
        Require(unity.Success,"Missing Unity version");
        Require(log.Contains("Version:         Direct3D 12") &&
            !Regex.IsMatch(log,@"(?i)error (BC|CS)\d+|leak detected|Unhandled Exception|InvalidOperationException:"), "Worker log error");
        return (path, max, rounds, reverse, log, unity.Groups[1].Value);
    }

    public static void WriteResidentOrder(string root, string folder, string[] trials)
    {
        ValidateOutput(folder, trials);
        const string header = "capacity,workers,permille,selected,order,parallel,round,camera,submitMs,completeMs,flagsMs,changed,mainBytes";
        var rows = new List<string>
        {
            "trial,unity,reverse,capacity,workers,permille,selected,order,parallel,rounds,exponentsOnMove,submitMedianMs,completeMedianMs,flagsMedianMs,medianMs,p95Ms,p99Ms,mainBytes"
        };
        foreach (string trial in trials)
        {
            var (path, count, rounds, reverse, log, unityVersion) =
                LoadTrial(root, trial, "Omni.Logical.RelativeWorkerCost.ResidentOrder");
            Require(count is >= 1000 and <= 100000, "Bad resident capacity");
            int[] rates = [0,1,10,50,100,250,500,750,1000];
            string[] orders = ["prefix","spread","shuffled"];
            if (reverse) { Array.Reverse(rates); Array.Reverse(orders); }
            long checkedCount = rates.Sum(r => count * r / 1000L) * 4 * orders.Length * 2;
            long untouched = 2L * (count + 1) * 4 * rates.Length * orders.Length * 2 - checkedCount;
            string audit = $"ResidentOrder count={count} verified={checkedCount} untouched={untouched} reverse={reverse}";
            Require(log.Split('\n').Where(s=>s.StartsWith("ResidentOrder count=")).SequenceEqual([audit]),
                "Resident audit mismatch " + trial);
            using var csv = File.OpenText(path + ".csv");
            Require(csv.ReadLine() == header, "Resident CSV header");
            int? workers = null;
            var changes = new Dictionary<(int, string),int>();
            foreach (int rate in rates)
            foreach (string order in orders)
            foreach (bool parallel in new[] { reverse, !reverse })
            {
                int selected = count * rate / 1000;
                var group = new List<(double Submit, double Complete, double Flags, double Total, int Bytes)>();
                var key = (rate, order == "shuffled" || rate == 1000 ? "spread" : order);
                for (int k = 0; k < rounds; ++k)
                {
                    string[] f = (csv.ReadLine() ?? "").Split(',');
                    Require(f.Length == 13, "Missing or incomplete resident row");
                    int I(int i) => int.Parse(f[i], NumberStyles.None, CultureInfo.InvariantCulture);
                    workers ??= I(1);
                    Require(I(0)==count && I(1)>0 && I(1)==workers && I(2)==rate && I(3)==selected &&
                        f[4]==order && f[5]==parallel.ToString() && I(6)==k && I(7)==k/2%2,
                        $"Unexpected resident row {trial} {rate} {order} {parallel} {k}");
                    int changed = I(11);
                    if (k == 0) changes.TryAdd(key, changed);
                    Require(changed <= selected && changed == (k%2==0 ? changes[key] : 0),
                        "Inconsistent exponent changes");
                    double submit = Number(f[8]), complete = Number(f[9]), flags = Number(f[10]);
                    double total = submit + complete + flags;
                    Require(double.IsFinite(total), "Invalid resident total");
                    group.Add((submit, complete, flags, total, I(12)));
                }
                double Median(Func<(double Submit,double Complete,double Flags,double Total,int Bytes),double> get)
                    => Q(group.Select(get), .5);
                double Time(double p) => Q(group.Select(x => x.Total),p);
                rows.Add(FormattableString.Invariant(
                    $"{trial},{unityVersion},{reverse},{count},{workers},{rate},{selected},{order},{parallel},{rounds},{changes[key]},{Median(x=>x.Submit):R},{Median(x=>x.Complete):R},{Median(x=>x.Flags):R},{Time(.5):R},{Time(.95):R},{Time(.99):R},{group.Sum(x=>(long)x.Bytes)}"));
            }
            Require(csv.ReadLine() is null, "Extra resident rows");
        }
        Directory.CreateDirectory(folder);
        File.WriteAllLines(Path.Combine(folder,"resident-order.csv"),rows);
        Console.WriteLine($"Verified {trials.Length} CPU resident studies, {rows.Count-1} groups.");
    }

    public static void Write(string root,string folder,string[] trials)
    {
        ValidateOutput(folder, trials);
        var totals = new List<string> { "trial,reverse,count,requested,workers,kind,batch,layout,samples,submitMedianMs,completeMedianMs,totalMedianMs,p95Ms,p99Ms,minMs,maxMs,mainGC" };
        var pairs = new List<string> { "trial,count,requested,workers,kind,batch,rounds,soaMinusAosMedianMs,soaFirstMedianMs,aosFirstMedianMs,aosFaster,soaFaster" };
        var measurements = new List<string> { "trial,maxObjects,rounds,reverse,defaultWorkers,maximumWorkers,setupMs,soaBytesPerObject,aosBytesPerObject,outputBytesPerObject,checks,timings,unity" };
        foreach(string trial in trials)
        {
            var (path, max, rounds, reverse, log, unityVersion) =
                LoadTrial(root, trial, "Omni.Logical.RelativeWorkerCost.Compare");
            Require(max is 1 or 95 or 1000 or 10000 or 100000, "Bad worker dimensions");
            var info = Regex.Matches(log,@"(?m)^WorkerStudy count=(\d+) default=(\d+) maxWorkers=(\d+) setupMs=(\S+) soa=(\d+) aos=(\d+) result=(\d+)$");
            Require(info.Count==1,"Missing/duplicate configuration");
            var values = info[0].Groups;
            int Field(int n) => int.Parse(values[n].Value, CultureInfo.InvariantCulture);
            int initial = Field(2), limit = Field(3);
            Require(Field(1)==max && initial>=1 && initial<=limit && Field(5)>0 && Field(6)>0 && Field(7)>0, "Bad worker configuration");
            var counts = new[]{1,95,1000,10000,100000}.Where(x=>x<=max).ToArray();
            var settings = new[]{"default","1","2","4","8","16"}.Where(k=>k=="default" || int.Parse(k)<=limit).ToArray();
            var kinds = new (string kind,int batch)[] {("Array",0),("ManagedJob",64),("BurstRun",0),
                ("BurstJob",1),("BurstJob",16),("BurstJob",64),("BurstJob",256),("BurstJob",1024)};
            if (reverse) { Array.Reverse(settings); Array.Reverse(kinds); }
            var trace = log.Split('\n').Where(line=>line.StartsWith("WorkerStudy setting=") || line.StartsWith("WorkerStudy complete ")).ToArray();
            Require(trace.Length==settings.Length+1,"Incomplete worker progress");
            string[] lines = File.ReadAllLines(path+".csv");
            Require(lines.Length>1 && lines[0]==Header,"Worker CSV header");
            int next = 1, checkpoint = 0;
            long checks = 0;
            foreach(string request in settings)
            {
                int workers = request=="default" ? initial : int.Parse(request);
                foreach(int count in counts)
                foreach(var (kind,batch) in kinds)
                {
                    if (request!="default" && (kind is "Array" or "BurstRun" || kind=="ManagedJob" && workers is not (1 or 8))) continue;
                    var sample = new List<Row>();
                    for(int round=0;round<rounds;++round)
                    for(int order=0;order<2;++order)
                    {
                        Require(next<lines.Length,"Missing worker row in " + trial);
                        Row row = Read(lines[next++]);
                        Require(row.N==count && row.Requested==request && row.Workers==workers && row.Kind==kind &&
                            row.Batch==batch && row.Round==round && row.Order==order &&
                            row.Layout==(((round+order)&1)^(reverse?1:0)) && row.Camera==((round>>1)&1) &&
                            row.Burst==(kind is "BurstRun" or "BurstJob") && row.Sample==(long)round*7919%count &&
                            Math.Abs(row.Total-row.Submit-row.Finish)<=1e-9, $"Invalid worker measurement {trial}:{next}");
                        sample.Add(row);
                    }
                    checks += 4L*count;
                    string prefix = $"{trial},{count},{request},{workers},{kind},{batch}";
                    foreach (var group in sample.GroupBy(t=>t.Layout).OrderBy(g=>g.Key))
                    {
                        double[] time = group.Select(t=>t.Total).ToArray();
                        string layout = group.Key==0 ? "SoA" : "AoS";
                        totals.Add(FormattableString.Invariant(
                            $"{trial},{reverse},{count},{request},{workers},{kind},{batch},{layout},{time.Length},{Q(group.Select(t=>t.Submit),.5):R},{Q(group.Select(t=>t.Finish),.5):R},{Q(time,.5):R},{Q(time,.95):R},{Q(time,.99):R},{time.Min():R},{time.Max():R},{group.Sum(t=>t.GC)}"));
                    }
                    var delta = sample.Chunk(2).Select(p=>(first:p[0].Layout,ms:(p[0].Total-p[1].Total)*(p[0].Layout==0?1:-1))).ToArray();
                    double Median(int first) => Q(delta.Where(p=>p.first==first).Select(p=>p.ms),.5);
                    pairs.Add(FormattableString.Invariant(
                        $"{prefix},{rounds},{Q(delta.Select(p=>p.ms),.5):R},{Median(0):R},{Median(1):R},{delta.Count(p=>p.ms>0)},{delta.Count(p=>p.ms<0)}"));
                }
                Require(trace[checkpoint++]==$"WorkerStudy setting={request} actual={workers} rows={next-1} checks={checks}", "Wrong worker checkpoint");
            }
            Require(next==lines.Length && trace[^1]==$"WorkerStudy complete rows={next-1} checks={checks} restored={initial}",
                "Incomplete worker sweep or settings not restored");
            measurements.Add(FormattableString.Invariant(
                $"{trial},{max},{rounds},{reverse},{initial},{limit},{Number(values[4].Value):R},{Field(5)},{Field(6)},{Field(7)},{checks},{next-1},{unityVersion}"));
        }
        Directory.CreateDirectory(folder);
        File.WriteAllLines(Path.Combine(folder,"timings.csv"),totals);
        File.WriteAllLines(Path.Combine(folder,"paired.csv"),pairs);
        File.WriteAllLines(Path.Combine(folder,"runs.csv"),measurements);
        WriteChart(folder,totals,pairs,measurements);
        Console.WriteLine($"Verified {trials.Length} CPU-only runs, {totals.Count-1} groups, {pairs.Count-1} layout pairs.");
    }
}
