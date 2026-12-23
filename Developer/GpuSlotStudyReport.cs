using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Omni.Developer;

// Compare original LargeWorld evidence. No measurements are inferred from the file name.
internal static class GpuSlotStudyReport
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private static void Require(bool ok,string reason)
    {
        if (!ok) throw new InvalidDataException(reason);
    }
    private static IEnumerable<Dictionary<string,string>> Read(string path)
    {
        using var file=File.OpenText(path);
        string[] keys=file.ReadLine()!.Split(',');
        while (file.ReadLine() is string line)
        {
            var fields=line.Split(',');
            Require(keys.Length==fields.Length,path+" column count");
            yield return keys.Zip(fields).ToDictionary(p=>p.First,p=>p.Second);
        }
    }
    public static void ResidentTransfers(string lab,string output,string[] names)
    {
        Require(!Directory.Exists(output) && names.Length>0 && names.All(n=>Regex.IsMatch(n,"^[A-Za-z0-9_-]+$")),
            "Use a new output folder and trial IDs");
        Directory.CreateDirectory(output);
        var rows=new List<string>{"trial,id,combine,range,audit,objects,moved,motion,frames,directBytes,bulkBytes,bulkCameraSubsetBytes,cameraBytes,totalBytes,totalCalls,cpuMedianMs,cpuP95Ms,cpuP99Ms,gpuMedianMs,gpuP95Ms,gpuP99Ms,gpuMissingPct,gcBytesTotal,reuseBasis,scaleProbe,basisAudit,pendingCost,spanBasis,originJob,skipOriginRepeat,originAudit,periodTime,poseParts,worldBasis,worldAudit,worldPairs"};
        var used=new HashSet<string>();
        string? device=null,kernel=null;
        foreach(string name in names)
        {
            string log=Path.Combine(lab,name+".log");
            var lines=File.ReadAllLines(log);
            using var result=JsonDocument.Parse(File.ReadAllText(Path.Combine(lab,name+".result.json")));
            Require(result.RootElement.GetProperty("outcome").GetString()=="Passed",name+" task status");
            string current=lines.Single(x=>x.StartsWith("CpuKernel "));
            kernel??=current;
            Require(current==kernel && current.StartsWith("CpuKernel mode=-cpuJob burst=True "),name+" job settings");
            const string prefix="LargeWorld product saved TestResults/LargeWorldProduct/";
            string id=lines.Single(x=>x.StartsWith(prefix))[prefix.Length..];
            Require(Regex.IsMatch(id,@"^\d{8}-\d{6}-\d{3}$") && used.Add(id),name+" duplicate or invalid id");
            string Input(string file)=>Path.Combine(lab,"LW","TestResults","LargeWorldProduct",id,file);
            string adapter=File.ReadLines(Input("device.txt")).First();
            DepthTiming.CheckD3D12Adapter(adapter,lines);
            device??=adapter;
            Require(device==adapter && device.Contains(" Direct3D12 ") &&
                device.EndsWith(" H2=True BRG=True timing=True metric=E25-v2-stages-d32") &&
                File.Exists(Input("completed.txt")) && lines.Any(x=>x.Contains("Version:         Direct3D 12")) &&
                !lines.Any(x=>x.Contains("Exception:") || x.Contains("error CS") || x.Contains("Shader error")) &&
                new[]{"-cpuJob","-cpuLateMotion","-cpuCommonStep","-force-d3d12","-productBrg"}.All(lines.Contains),
                name+" incomplete or incompatible trial");
            bool audit=lines.Contains("-cpuAuditResident");
            bool reuse=lines.Contains("-cpuReuseBasis"),scale=lines.Contains("-cpuScaleProbe"),
                basisAudit=lines.Contains("-cpuAuditBasis"),pending=lines.Contains("-cpuPendingCost");
            Require(!basisAudit || reuse,name+" basis audit requires reuse");
            int motionArg=Array.IndexOf(lines,"-cpuMotionOnly");
            Require(motionArg<0 || (motionArg+1<lines.Length && lines.Count(x=>x=="-cpuMotionOnly")==1),
                name+" motion scope");
            string? singleMotion=motionArg<0?null:lines[motionArg+1];
            int expectedFrames=singleMotion==null?720:240;
            bool origin=lines.Contains("-cpuOriginJob"),skip=lines.Contains("-cpuSkipOriginRepeat"),
                originAudit=lines.Contains("-cpuAuditOrigins"),periodTime=lines.Contains("-cpuPeriodTime");
            if(origin || skip || originAudit)
            {
                Require(reuse && (skip || origin) && !basisAudit,name+" origin settings");
                long jobs=0,skipped=0,changes=0,calls=0;
                var evidence=lines.Where(x=>x.StartsWith("OriginStudy step=")).ToArray();
                Require(evidence.Length==expectedFrames/80,name+" origin records");
                foreach(string entry in evidence)
                {
                    var c=entry.Split(' ').Skip(2).Select(x=>x.Split('=')).ToDictionary(p=>p[0],p=>long.Parse(p[1],Inv));
                    Require((origin ? c["inputs"]>jobs && c["calls"]>calls : c["inputs"]==0 && c["calls"]==0) &&
                        (skip ? c["skipped"]>skipped : c["skipped"]==0) && c["changed"]>=changes &&
                        c["changed"]-changes<=c["inputs"]-jobs && c["checked"]==(originAudit?c["inputs"]+c["skipped"]:0) &&
                        c["skipped"]<=c["nativeRepeat"]+c["otherRepeat"],name+" origin coverage");
                    jobs=c["inputs"];skipped=c["skipped"];changes=c["changed"];calls=c["calls"];
                }
            }
            if(reuse)
            {
                long lastHits=0,lastFallback=0;
                var records=lines.Where(x=>x.StartsWith("BasisReuse step=")).ToArray();
                Require(records.Length==expectedFrames/80,name+" basis counters");
                foreach(var row in records)
                {
                    var fields=row.Split(' ').Skip(2).Select(p=>p.Split('=')).ToDictionary(p=>p[0],p=>long.Parse(p[1],Inv));
                    Require((origin ? fields["hits"]>=lastHits : fields["hits"]>lastHits) && fields["fallback"]>=lastFallback &&
                        (!scale || fields["fallback"]>lastFallback) &&
                        fields["checked"]==(basisAudit?fields["hits"]:0),name+" reuse or fallback coverage");
                    lastHits=fields["hits"];
                    lastFallback=fields["fallback"];
                }
            }
            int index=Array.IndexOf(lines,"-gpuMotionCount");
            Require(index>=0 && index+1<lines.Length,name+" motion argument");
            int moved=int.Parse(lines[index+1],Inv);
            int countArg=Array.IndexOf(lines,"-productStaticCount");
            Require(countArg>=0 && countArg+1<lines.Length,name+" population argument");
            int objects=int.Parse(lines[countArg+1],Inv);
            Require(moved>0 && moved<=objects,name+" moving population");
            bool worldBasis=lines.Contains("-cpuWorldBasis"),worldAudit=lines.Contains("-cpuAuditWorld");
            bool paired=lines.Contains("-cpuWorldPairs");
            Require(paired==File.Exists(Input("world-pairs.csv")) &&
                (!paired || (worldBasis && !worldAudit && !scale && periodTime && singleMotion=="translate" &&
                !lines.Contains("-cpuPoseParts"))),name+" paired comparison settings");
            var worldRecords=lines.Where(x=>x.StartsWith("WorldBasis step=")).ToArray();
            Require((worldBasis || !worldAudit) && worldRecords.Length==(worldBasis?expectedFrames/80:0),
                name+" world basis settings");
            long hits=0,rebuilds=0;
            for(int i=0;i<worldRecords.Length;i++)
            {
                string[] row=worldRecords[i].Split(' ');
                string motion=singleMotion ?? new[]{"still","translate","rotate"}[i%3];
                int round=singleMotion==null ? i/3 : i;
                var values=row.Skip(2).Select(x=>x.Split('=')).ToDictionary(p=>p[0],p=>long.Parse(p[1],Inv));
                int scaled=scale ? moved/10 : 0;
                int reuseFrames=paired?40:80;
                Require(row[1]=="step="+motion+round && values["hits"]-hits>=reuseFrames*(long)(moved-scaled) &&
                    values["checked"]==(worldAudit?values["hits"]:0) &&
                    values["rebuilt"]-rebuilds>=(80-reuseFrames)*(long)moved+reuseFrames*(long)scaled &&
                    values["overflow"]==0,name+" world composition coverage "+row[1]);
                hits=values["hits"];
                rebuilds=values["rebuilt"];
            }
            string report=Path.Combine(output,name+".csv");
            DepthTiming.Write(report,[Input("timing.csv")],log,singleMotion);
            static string Key(Dictionary<string,string> v)=>string.Join("/",v["motion"],v["round"],v["frame"],v["issuedFrame"]);
            var stages=Read(Path.ChangeExtension(report,"stages.csv")).ToDictionary(Key);
            Require(periodTime==File.Exists(Input("motion-timing.csv")),name+" interval evidence");
            bool poseParts=lines.Contains("-cpuPoseParts");
            Require(poseParts==File.Exists(Input("pose-parts.csv")) && (!poseParts || periodTime),name+" pose breakdown evidence");
            var data=Read(Input("motion-transfers.csv")).ToDictionary(Key);
            var updates=Read(Input("motion-updates.csv")).ToDictionary(Key);
            var periods=Read(Input("motion-periods.csv")).ToDictionary(Key);
            Require(data.Count==expectedFrames && stages.Count==expectedFrames && periods.Count==expectedFrames && updates.Count==expectedFrames &&
                data.Keys.All(k=>stages.ContainsKey(k) && updates.ContainsKey(k) && periods.ContainsKey(k)),
                name+" issued frames");
            foreach(var summary in Read(report))
            {
                string motion=summary["motion"];
                Require(int.Parse(summary["objects"],Inv)==objects && summary["samples"]=="240",name+" population");
                for(int r=0;r<3;r++)
                {
                    string step="step="+motion+r+" ";
                    if(origin || skip) Require(lines.Count(x=>x.StartsWith("OriginStudy "+step))==1,name+" origin step");
                    var slot=lines.Single(x=>x.StartsWith("SlotAudit "+step));
                    Require(slot.Contains($" n={objects} ") && slot.Contains(" mismatches=0,0,0,0 ") &&
                        (!audit || Regex.IsMatch(lines.Single(x=>x.StartsWith("ResidentAudit "+step)),
                            @" arrays=21 bytes=[1-9]\d* mismatches=0$")),name+" readback "+step);
                }
                var samples=data.Values.Where(x=>x["motion"]==motion).ToArray();
                Require(samples.Length==240,name+" sample count");
                foreach(var x in samples)
                {
                    long N(string k)=>long.Parse(x[k],Inv);
                    var update=updates[Key(x)];
                    Require(int.Parse(update["objects"],Inv)==objects && int.Parse(update["moved"],Inv)==moved &&
                        update["ticks"]=="0" && update["slotBytes"]=="0" &&
                        N("directBytes")==long.Parse(periods[Key(x)]["bytes"],Inv) &&
                        N("directBytes")>=long.Parse(stages[Key(x)]["relativeBytes"],Inv) &&
                        N("bulkBytes")>=N("bulkCameraBytes") && N("bulkCalls")>=N("bulkCameraCalls") &&
                        new[]{"direct","bulk","bulkCamera"}.All(k=>N(k+"Bytes")>=0 && N(k+"Calls")>=0 &&
                            (N(k+"Bytes")==0)==(N(k+"Calls")==0)),name+" transfer accounting "+Key(x));
                }
                decimal Mean(string k)=>samples.Sum(x=>decimal.Parse(x[k],Inv))/samples.Length;
                decimal direct=Mean("directBytes"),bulk=Mean("bulkBytes"),camera=Mean("bulkCameraBytes");
                rows.Add(string.Join(",",new object[]{name,id,lines.Contains("-cpuCombine"),lines.Contains("-cpuBulkRange"),
                    audit,summary["objects"],moved,motion,samples.Length,direct,bulk,camera,direct+camera,direct+bulk,
                    Mean("directCalls")+Mean("bulkCalls"),summary["cpuMedianMs"],summary["cpuP95Ms"],summary["cpuP99Ms"],
                    summary["gpuMedianMs"],summary["gpuP95Ms"],summary["gpuP99Ms"],summary["gpuMissingPct"],summary["gcBytesTotal"],
                    reuse,scale,basisAudit,pending,lines.Contains("-cpuSpanBasis"),origin,skip,originAudit,periodTime,poseParts,worldBasis,worldAudit,paired}
                    .Select(x=>Convert.ToString(x,Inv))));
            }
            if(periodTime) ResidentPeriodReport.Write(Input("motion-timing.csv"),Path.ChangeExtension(report,"periods.csv"),stages,
                poseParts?Input("pose-parts.csv"):null,moved,paired?Input("world-pairs.csv"):null,data);
        }
        File.WriteAllLines(Path.Combine(output,"transfers.csv"),rows);
    }

    public static void CpuStudy(string lab,string output,string[] names)
    {
        Require(names.Length>0 && names.Distinct(StringComparer.OrdinalIgnoreCase).Count()==names.Length &&
            names.All(n=>Regex.IsMatch(n,"^[A-Za-z0-9_-]+$")),"Invalid CPU trials");
        output=Path.TrimEndingDirectorySeparator(Path.GetFullPath(output));
        Require(!Directory.Exists(output) && !File.Exists(output+".zip"),"Use a new CPU report folder");
        Directory.CreateDirectory(output);
        var ids=new HashSet<string>();
        string? device=null;
        var table=new List<string>{"name,run,mode,workers,objects,motion,cpuMedianMs,cpuP95Ms,cpuP99Ms,calculateMs,gatherMs,uploadMs,setDataMs,cullMs,gpuMedianMs,gpuP95Ms,gpuP99Ms,gpuMissingPct,relativeBytesPerFrame,gcTotal"};
        var html=new StringBuilder("""
<!doctype html><html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>LargeWorld 相対座標の CPU 計測</title>
<style>body{font:16px/1.7 system-ui,sans-serif;color:#182f46;background:#f7fafb;margin:2em auto;max-width:1240px}section{overflow:auto;background:white}td,th{padding:.42em;text-align:right;white-space:nowrap;border-bottom:1px solid #d7e3ea}table{width:100%;border-collapse:collapse}a{color:#165a91}td:first-child{text-align:left}td.bar{background:linear-gradient(90deg,#b2eadc var(--w),transparent var(--w))}</style>
<h1>LargeWorld　相対座標の CPU 計測</h1>
<p>製品 BRG・H2 D32＋S8。単位は ms。各行は 80 フレームを 3 巡。CPU は Camera.Render、GPU は描画前後のマーカー。各区間は中央値で、転送には SetData を含みます。ワーカー数は Unity の設定で、Parallel.For のスレッド数とは別です。</p>
<p>計算には発行と完了待ちを含みます。常駐 GPU 試作では計算・転送の CPU 計測箇所を通らないため空欄です。個別の試行名から分布を確認できます。<a href="summary.csv">集計 CSV</a></p>
""");
        foreach(string name in names)
        {
            using var result=JsonDocument.Parse(File.ReadAllText(Path.Combine(lab,name+".result.json")));
            Require(result.RootElement.GetProperty("outcome").GetString()=="Passed",name+" process");
            string log=Path.Combine(lab,name+".log");
            var lines=File.ReadAllLines(log);
            const string prefix="LargeWorld product saved TestResults/LargeWorldProduct/";
            string id=lines.Single(x=>x.StartsWith(prefix))[prefix.Length..];
            Require(Regex.IsMatch(id,@"^\d{8}-\d{6}-\d{3}$") && ids.Add(id),name+" run");
            string root=Path.Combine(lab,"LW","TestResults","LargeWorldProduct",id);
            string info=File.ReadLines(Path.Combine(root,"device.txt")).First();
            DepthTiming.CheckD3D12Adapter(info,lines);
            device??=info;
            Require(device==info && info.Contains(" Direct3D12 ") && info.EndsWith(" H2=True BRG=True timing=True metric=E25-v2-stages-d32") &&
                lines.Contains("-force-d3d12") && lines.Any(x=>x.Contains("Version:         Direct3D 12")) &&
                File.Exists(Path.Combine(root,"completed.txt")) && !lines.Any(x=>x.Contains("Exception:") ||
                    x.Contains("error CS") || x.Contains("Shader error")),name+" environment");
            int w=Array.IndexOf(lines,"-job-worker-count");
            string workers=w<0?"default":int.Parse(lines[w+1],Inv).ToString(Inv);
            var kernel=lines.SingleOrDefault(x=>x.StartsWith("CpuKernel "));
            if(kernel!=null && w>=0) Require(kernel.Contains(" workers="+workers+" "),name+" worker count");
            bool gpu=lines.Contains("-gpuSlotStudy");
            string label=gpu?"GPU":lines.Contains("-cpuJob") ?
                (lines.Contains("--burst-disable-compilation")?"Job":"Job + Burst"):
                lines.Contains("-cpuManagedJob")?"Managed Job":lines.Contains("-cpuRun")?"Burst Run":lines.Contains("-cpuArray")?"Array":
                lines.Contains("-cpuBreakdown")?"Parallel.For (sample)":"Parallel.For";
            bool ordered=lines.Contains("-cpuOrdered"),single=lines.Contains("-cpuSingleRange");
            var orderLog=lines.Where(x=>x.StartsWith("CpuOrdering ")).ToArray();
            Require((!single || ordered) && orderLog.Length==(ordered?1:0),name+" upload mode");
            if(ordered)
            {
                var match=Regex.Match(orderLog[0],@"^CpuOrdering single=(True|False) contiguous=(\d+) sparse=(\d+) fallback=(\d+)$");
                Require(!gpu && match.Success && bool.Parse(match.Groups[1].Value)==single &&
                    long.Parse(match.Groups[2].Value,Inv)>=240,name+" continuous uploads");
                label+=single?" + 一括転送":" + 昇順確認";
            }
            Require(!gpu || (kernel==null && lines.Contains("-gpuSlotBounds") &&
                lines.Count(x=>x.StartsWith("GpuSlotStudy ") && x.Contains(" errors=0 "))==1),name+" GPU control");
            string report=Path.Combine(output,name+".csv");
            DepthTiming.Write(report,[Path.Combine(root,"timing.csv")],log);
            var costs=Read(Path.ChangeExtension(report,".brg-cost.csv")).Where(row=>row["round"]=="-1")
                .ToDictionary(row=>(row["motion"],row["metric"]),row=>row["median"]);
            foreach(var row in Read(report))
            {
                Require(row["samples"]=="240" && row["brg"]=="True" && row["attachment"]=="D32_SFloat_S8_UInt",name+" format");
                string motion=row["motion"];
                string Cost(string metric)=>gpu && metric!="cullMs"?"":costs[(motion,metric)];
                table.Add(string.Join(",",name,id,label,workers,row["objects"],motion,row["cpuMedianMs"],row["cpuP95Ms"],
                    row["cpuP99Ms"],Cost("calculateMs"),Cost("gatherMs"),Cost("uploadMs"),Cost("setDataMs"),Cost("cullMs"),
                    row["gpuMedianMs"],row["gpuP95Ms"],row["gpuP99Ms"],row["gpuMissingPct"],
                    (long.Parse(row["relativeBytesTotal"],Inv)/240d).ToString(Inv),row["gcBytesTotal"]));
            }
        }
        html.Append($"<small>{WebUtility.HtmlEncode(device)}</small>");
        foreach(var (motion,title) in new[]{("translate","平行移動"),("still","静止"),("rotate","回転")})
        {
            html.Append($"<h2>カメラの{title}</h2><section><table><tr><th>試行</th><th>件数</th><th>ワーカー</th><th>CPU</th><th>p95</th><th>p99</th><th>計算</th><th>収集</th><th>転送</th><th>GPU</th><th>欠測 %</th></tr>");
            var group=table.Skip(1).Select(x=>x.Split(',')).Where(x=>x[5]==motion).ToArray();
            double max=group.Max(x=>double.Parse(x[6],Inv));
            foreach(var row in group)
            {
                string Value(int i)=>row[i]==""?"":double.Parse(row[i],Inv).ToString("F3",Inv);
                html.Append(FormattableString.Invariant($"<tr><td><a href='{row[0]}.html'>{row[0]}</a> · {row[2]}</td><td>{row[4]}</td><td>{row[3]}</td><td class='bar' style='--w:{100*double.Parse(row[6],Inv)/max:F2}%'>{Value(6)}</td>"));
                foreach(int i in new[]{7,8,9,10,11,14,17}) html.Append($"<td>{Value(i)}</td>");
                html.Append("</tr>");
            }
            html.Append("</table></section>");
        }
        File.WriteAllLines(Path.Combine(output,"summary.csv"),table);
        File.WriteAllText(Path.Combine(output,"index.html"),html.Append("</html>").ToString());
        ZipFile.CreateFromDirectory(output,output+".zip");
    }
    public static void GapReplay(string lab,string output,string cpu,string candidate,bool job=false)
    {
        const string prefix="LargeWorld product saved TestResults/LargeWorldProduct/";
        var ids=new HashSet<string>();
        var batches=new List<Dictionary<string,long>>();
        string? device=null;
        int jobStarts=0;
        string Locate(string name,bool test)
        {
            bool delta=test && !job;
            Require(Regex.IsMatch(name,"^[a-zA-Z0-9_-]+$"),"Invalid trial");
            using var result=JsonDocument.Parse(File.ReadAllText(Path.Combine(lab,name+".result.json")));
            Require(result.RootElement.GetProperty("outcome").GetString()=="Passed",name+" process");
            var lines=File.ReadLines(Path.Combine(lab,name+".log")).Where(x=>x.StartsWith('-') ||
                x.TrimStart().StartsWith("Renderer:",StringComparison.Ordinal) ||
                x.StartsWith(prefix) || x.StartsWith("GpuSlotStudy ") || x.Contains("Version:         Direct3D") ||
                x.Contains("error CS") || x.Contains("Shader error") || x.Contains("Exception:") ||
                x.Contains("Burst error") || x.StartsWith("CpuKernel ")).ToArray();
            var starts=lines.Where(x=>x.StartsWith("CpuKernel ")).ToArray();
            Require(!lines.Any(x=>x.Contains("Burst error")) && lines.Contains("-cpuJob")== (job && test) &&
                !lines.Any(x=>x is "-cpuArray" or "-cpuManagedJob" or "-cpuRun"),name+" CPU mode");
            if(job && test)
            {
                int wi=Array.IndexOf(lines,"-job-worker-count");
                Require(wi>=0 && starts.Length>0 && starts.Distinct().Count()==1 &&
                    Regex.IsMatch(starts[0],@"^CpuKernel mode=-cpuJob burst=True workers=[1-9]\d* count=2$"),name+" Burst evidence");
                jobStarts=starts.Length;
            }
            else Require(starts.Length==0,name+" unexpected kernel");
            Require(new[]{"-force-d3d12","-productBrg","-productPhase","-productLayers","-gpuGapReplay"}.All(lines.Contains) &&
                new[]{"-gpuSlotStudy","-gpuSlotBounds","-gpuSlotDelta"}.All(flag=>lines.Contains(flag)==delta) &&
                lines.Any(x=>x.Contains("Version:         Direct3D 12")) &&
                !lines.Any(x=>x.Contains("error CS") || x.Contains("Shader error") || x.Contains("Exception:")),name+" launch");
            string id=lines.Single(x=>x.StartsWith(prefix))[prefix.Length..];
            Require(Regex.IsMatch(id,@"^\d{8}-\d{6}-\d{3}$") && ids.Add(id),name+" run ID");
            string dir=Path.Combine(lab,"LW","TestResults","LargeWorldProduct",id);
            string info=File.ReadLines(Path.Combine(dir,"device.txt")).First();
            DepthTiming.CheckD3D12Adapter(info,lines);
            device??=info;
            Require(info==device && info.Contains(" Direct3D12 ") && info.EndsWith(" H2=True BRG=True timing=False metric=E25-v2-six") &&
                File.Exists(Path.Combine(dir,"completed.txt")),name+" device");
            foreach(string line in lines.Where(x=>x.StartsWith("GpuSlotStudy ")))
            {
                var s=line.Split(' ').Skip(1).Select(x=>x.Split('=')).ToDictionary(p=>p[0],p=>long.Parse(p[1],Inv));
                Require(delta && s["errors"]==0 && s["builds"]==1 && s["builtResidents"]==2 &&
                    s["calls"]==s["certified"] && s["cameraBytes"]==76*s["calls"] &&
                    s["bases"]==0 && s["patchBytes"]==72*s["patches"],name+" slot counters");
                if(s["calls"]>1 || s["patches"]>1) batches.Add(s);
            }
            return dir;
        }
        string a=Locate(cpu,false),b=Locate(candidate,true);
        Require(batches.Count==(job?0:6),"Unexpected continuous GPU batches");
        foreach(string f in new[]{"phase-scan.csv","phase-points.csv","phase-depth-pairs.csv","phase-grid.csv","phase-limits.csv","formats.csv"})
            Require(File.ReadAllBytes(Path.Combine(a,f)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(b,f))),"Different reference "+f);
        var points=Read(Path.Combine(a,"phase-points.csv")).Where(p=>p["brg"]=="True")
            .ToDictionary(p=>(p["mode"],p["iteration"],p["sample"]));
        var rows=new List<string>{"mode,order,gaps,positions,frames,builds,patches,patchBytes,cameraCalls,gapColourChanges,orderDifferences,cpuRun,candidateRun"};
        int total=0;
        foreach(string mode in new[]{"d16","d24","d32"})
        {
            string file=mode+"-gap-replay.csv";
            var control=Read(Path.Combine(a,file)).ToArray();
            var trial=Read(Path.Combine(b,file)).ToArray();
            int gaps=Read(Path.Combine(a,"phase-scan.csv")).Count(r=>r["mode"]==mode);
            Require(gaps>=2 && trial.Length==2*128*gaps && trial.Length==control.Length,mode+" count");
            int differences=Enumerable.Range(0,128*gaps).Count(k=>trial[k]["observed"]!=trial[k+128*gaps]["observed"]);
            Require(Enumerable.Range(0,128).All(i=>trial[i*gaps]["observed"]!=trial[(i+128)*gaps]["observed"]),
                mode+" missing coplanar order differences");
            for(int order=0;order<2;order++)
            {
                int start=order*128*gaps;
                foreach(var data in new[]{control,trial})
                {
                    int seq=-1;
                    for(int k=0;k<128*gaps;k++)
                    {
                        var r=data[start+k];
                        string i=(k/gaps).ToString(Inv),j=(k%gaps).ToString(Inv);
                        var point=points[(mode,j,i)];
                        int next=int.Parse(r["sequence"],Inv);
                        Require(r["order"]==order.ToString(Inv) && r["sample"]==i && r["step"]==j &&
                            r["gap"]==point["actualGapM"] && r["x"]==point["cameraXM"] &&
                            r["generation"]==data[start]["generation"] && next>seq && r["owned"]=="2" &&
                            int.Parse(r["visible"],Inv)>=2 && Regex.IsMatch(r["observed"],"^[0-9a-f]{32}$") &&
                            r["observed"]==r["reference"] && r["observed"]==control[start+k]["observed"],
                            $"Replay mismatch {mode}/{order}/{i}/{j}");
                        seq=next;
                    }
                }
                string counters=",,,";
                if(!job)
                {
                    var batch=batches[rows.Count-1];
                    Require(batch["calls"]==128 && batch["patches"]==128*gaps-1,mode+" continuous updates");
                    counters=string.Join(",",batch["builds"],batch["patches"],batch["patchBytes"],batch["calls"]);
                }
                int changes=Enumerable.Range(start,128*gaps).Count(k=>k%gaps!=0 &&
                    trial[k]["observed"]!=trial[k-1]["observed"]);
                if(order==0) Require(changes>0,mode+" no response to gap changes");
                total+=128*gaps;
                rows.Add(string.Join(",",mode,order,gaps,128,128*gaps,counters,
                    changes,differences,Path.GetFileName(a),Path.GetFileName(b)));
            }
        }
        Require(total==2*points.Count && !Directory.Exists(output),"Unexpected points or existing output");
        if(job) Require(jobStarts>=4*points.Count+6,"Missing two-plate Job initializations");
        Directory.CreateDirectory(output);
        string report=Path.Combine(output,"phase.csv");
        DepthPhaseReport.Write(report,[Path.Combine(a,"phase-scan.csv")]);
        Require(Read(report).Count(r=>r["brg"]=="True" && r["state"]=="Bracketed")==3,"Missing E25 bracket");
        File.WriteAllLines(Path.Combine(output,"replay.csv"),rows);
        Console.WriteLine($"Matched {total} resident colour frames per trial");
    }
    public static void Motion(string lab,string output,string[] names)
    {
        Require(names.Length>0 && names.All(n=>Regex.IsMatch(n,"^[a-zA-Z0-9_-]+$")) &&
            names.Distinct(StringComparer.OrdinalIgnoreCase).Count()==names.Length,"Invalid motion inputs");
        output=Path.TrimEndingDirectorySeparator(Path.GetFullPath(output));
        if(Directory.Exists(output)||File.Exists(output+".zip")) throw new IOException("Use a new directory");
        Directory.CreateDirectory(output);
        var used=new HashSet<string>();
        var result=new List<string>{"name,id,method,objects,moved,motion,samples,updateMedian,updateP95,updateP99,renderMedian,renderP95,renderP99,combinedMedian,combinedP95,combinedP99,gpuMedian,gpuP95,gpuP99,gpuValid,updateGcTotal,renderGcTotal,changeSlotBytesPerFrame,renderSlotBytesPerFrame,builds,patches,duplicates,buildBytes,patchBytes,cameraBytes"};
        string? device=null;
        var html=new StringBuilder("""
<!doctype html><html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>LargeWorld 動的物体の更新</title>
<style>body{font:16px/1.7 system-ui,sans-serif;color:#182f46;background:#f7fafb;margin:2em auto;max-width:1140px}section{overflow:auto;background:white;padding:1em}td,th{padding:.38em .55em;text-align:right;font-variant-numeric:tabular-nums;white-space:nowrap;border-bottom:1px solid #d7e3ea}table{width:100%;border-collapse:collapse}a{color:#165a91}td:first-child{text-align:left}td.bar{background:linear-gradient(90deg,#b2eadc var(--w),transparent var(--w))}</style>
<h1>LargeWorld　移動物体とカメラの更新</h1>
<p>H2 D32＋S8・製品 BRG・1,000 物体。毎フレーム同じ対象を X 方向に往復。各行は80フレームを3巡、時間は ms。CPU の合計は各フレームの変更処理と Camera.Render を足してから集計。座標の設定、Editor の別の更新、検査時間を含みません。GPU は描画マーカー区間だけです。</p>
<p>行のリンクから描画時間の詳細を開けます。<a href="motion.csv">全条件の集計 CSV</a> には各試行全体の常駐転送量も記載しています。同じ試行を重複加算しないでください。棒の目盛はカメラ条件ごとに共通です。</p>
""");
        var table=new List<(string name,string kind,int moved,string motion,double update,double draw,double combined,double tail,string gpu,string valid)>();
        var periods=new List<string>{"name,id,method,moved,motion,frames,slotBytesPerFrame,insideUpdate,insideRender,outsideBoth,computedChangesPerFrame,samePoseSkippedPerFrame,fullUpdates"};
        foreach(var name in names)
        {
            string log=Path.Combine(lab,name+".log");
            using var json=JsonDocument.Parse(File.ReadAllText(Path.Combine(lab,name+".result.json")));
            Require(json.RootElement.GetProperty("outcome").GetString()=="Passed",name+" process");
            var lines=File.ReadAllLines(log);
            int arg=Array.IndexOf(lines,"-gpuMotionCount");
            Require(arg>=0 && lines.Contains("-force-d3d12") && lines.Contains("-productBrg") &&
                lines.Any(x=>x.Contains("Version:         Direct3D 12")) &&
                !lines.Any(x=>x.Contains("Exception:")||x.Contains("Shader error")||x.Contains("error CS")),name+" log");
            int moved=int.Parse(lines[arg+1],Inv);
            const string prefix="LargeWorld product saved TestResults/LargeWorldProduct/";
            string id=lines.Single(x=>x.StartsWith(prefix))[prefix.Length..];
            Require(Regex.IsMatch(id,@"^\d{8}-\d{6}-\d{3}$") && used.Add(id),name+" id");
            string Input(string f)=>Path.Combine(lab,"LW","TestResults","LargeWorldProduct",id,f);
            var info=File.ReadLines(Input("device.txt")).First();
            DepthTiming.CheckD3D12Adapter(info,lines);
            device??=info;
            Require(device==info && info.Contains(" Direct3D12 ") && info.EndsWith(" H2=True BRG=True timing=True metric=E25-v2-stages-d32") &&
                File.Exists(Input("completed.txt")),name+" device or completion");
            bool gpu=lines.Contains("-gpuSlotStudy"),delta=lines.Contains("-gpuSlotDelta");
            var counters=lines.Where(x=>x.StartsWith("GpuSlotStudy ")).ToArray();
            Require((!delta || gpu) && gpu==lines.Contains("-gpuSlotBounds") && counters.Length==(gpu?1:0),name+" mode");
            var data=gpu ? counters[0].Split(' ').Skip(1).Select(p=>p.Split('=')).ToDictionary(p=>p[0],p=>long.Parse(p[1],Inv))
                : new Dictionary<string,long>();
            long Count(string k)=>data.GetValueOrDefault(k);
            if(gpu)
                Require(data["errors"]==0 && data["waitTicks"]==0 && data["calls"]==data["certified"] &&
                    data["cameraBytes"]==76*data["calls"] && data["initialBytes"]==572*data["builtResidents"] &&
                    data["patchBytes"]==72*data["patches"]+232*data["bases"],name+" counters");
            string kind=!gpu?"CPU":!delta?"全再構築":data.ContainsKey("duplicates")?"差分":"差分・重複あり";
            bool changedJob=lines.Contains("-cpuChangedJob"),skipSame=lines.Contains("-cpuSkipSame"),
                skipExponent=lines.Contains("-cpuSkipExponent");
            if(changedJob)
            {
                Require(!gpu && lines.Contains("-cpuJob") && lines.Contains("-cpuSingleRange") &&
                    lines.Contains("-cpuOrdered") && lines.Count(x=>x.StartsWith("CpuOrdering single=True "))==1,name+" change mode");
                kind="Job＋Burst"+(skipSame?"・同値除外":"")+(skipExponent?"・指数差分":"");
            }
            else Require(!skipSame && !skipExponent && !lines.Contains("-cpuJob"),name+" unsupported motion options");
            var audits=lines.Where(x=>x.StartsWith("SlotAudit ")).ToArray();
            Require(audits.Length==9 && audits.All(x=>x.EndsWith(" mismatches=0,0,0,0") && x.Contains(" n=1000 ")),name+" audit");
            string report=Path.Combine(output,name+".csv");
            DepthTiming.Write(report,[Input("timing.csv")],log);
            var stages=Read(Path.ChangeExtension(report,"stages.csv")).ToDictionary(v=>(v["motion"],v["round"],v["frame"]));
            var updates=Read(Input("motion-updates.csv")).ToDictionary(v=>(v["motion"],v["round"],v["frame"]));
            var intervals=File.Exists(Input("motion-periods.csv")) ?
                Read(Input("motion-periods.csv")).ToDictionary(v=>(v["motion"],v["round"],v["frame"])) : null;
            if(changedJob) Require(intervals!=null,name+" missing intervals");
            if(intervals!=null)
            {
                Require(intervals.Count==720 && !gpu,name+" interval conditions");
                File.Copy(Input("motion-periods.csv"),Path.Combine(output,name+".periods.csv"));
            }
            Require(updates.Count==720 && stages.Count==720,name+" sample count");
            File.Copy(Input("motion-updates.csv"),Path.Combine(output,name+".updates.csv"));
            var groups=Read(report).ToArray();
            Require(groups.Length==3 && groups.All(x=>x["brgOwnedMean"]=="1000" && x["attachment"]=="D32_SFloat_S8_UInt" && x["samples"]=="240"),name+" conditions");
            foreach(var motion in new[]{"still","translate","rotate"})
            {
                var row=groups.Single(x=>x["motion"]==motion);
                var update=new List<double>(); var total=new List<double>();
                long gc=0,slots=0;
                long periodBytes=0,drawBytes=0,computed=0,skipped=0,full=0;
                for(int r=0;r<3;r++)
                {
                    Require(audits.Count(x=>x.StartsWith($"SlotAudit step={motion}{r} "))==1,name+" audit round");
                    for(int f=0;f<80;f++)
                    {
                        var key=(motion,r.ToString(Inv),f.ToString(Inv));
                        var u=updates[key];var d=stages[key];
                        long N(string k)=>long.Parse(u[k],Inv);
                        Require(u["issuedFrame"]==d["issuedFrame"] && N("objects")==1000 && N("moved")==moved &&
                            N("updated")==moved && N("hz")>0 && N("ticks")>=0 && N("gc")>=0 && N("slotBytes")>=0,name+" issued frame or update");
                        double ms=N("ticks")*1000d/N("hz");
                        update.Add(ms);total.Add(ms+double.Parse(d["cpuMs"],Inv));
                        gc+=N("gc"); slots+=N("slotBytes");
                        if(intervals!=null)
                        {
                            var interval=intervals[key];
                            long I(string k)=>long.Parse(interval[k],Inv);
                            long rendered=long.Parse(d["relativeBytes"],Inv);
                            Require(interval["issuedFrame"]==d["issuedFrame"] && I("bytes")>=N("slotBytes")+rendered &&
                                I("computed")>=moved && I("repeated")>=0 && (skipSame || I("repeated")==0) &&
                                N("full")>=0,name+" incomplete update period");
                            periodBytes+=I("bytes");drawBytes+=rendered;computed+=I("computed");
                            skipped+=I("repeated");full+=N("full");
                        }
                    }
                }
                update.Sort();total.Sort();
                static double Q(List<double> v,double p)
                {
                    double k=p*(v.Count-1);int j=(int)k;
                    return v[j]+(v[(int)Math.Ceiling(k)]-v[j])*(k-j);
                }
                string Stats(List<double> v)=>string.Join(",",new[]{.5,.95,.99}.Select(p=>Q(v,p).ToString("G10",Inv)));
                string Metrics(string k)=>string.Join(",",new[]{"Median","P95","P99"}.Select(m=>row[k+m+"Ms"]));
                result.Add(string.Join(",",name,id,kind,1000,moved,motion,240,Stats(update),Metrics("cpu"),Stats(total),
                    Metrics("gpu"),row["gpuValid"],gc,row["gcBytesTotal"],(slots/240d).ToString(Inv),
                    (long.Parse(row["relativeBytesTotal"],Inv)/240d).ToString(Inv),Count("builds"),Count("patches"),Count("duplicates"),
                    Count("initialBytes"),Count("patchBytes"),Count("cameraBytes")));
                table.Add((name,kind,moved,motion,Q(update,.5),double.Parse(row["cpuMedianMs"],Inv),Q(total,.5),Q(total,.99),
                    string.IsNullOrEmpty(row["gpuMedianMs"])?"欠測":double.Parse(row["gpuMedianMs"],Inv).ToString("F3",Inv),row["gpuValid"]));
                if(intervals!=null)
                {
                    string Mean(long sum)=>(sum/240d).ToString(Inv);
                    Require(drawBytes==long.Parse(row["relativeBytesTotal"],Inv),name+" draw bytes");
                    periods.Add(string.Join(",",name,id,kind,moved,motion,240,Mean(periodBytes),Mean(slots),Mean(drawBytes),
                        Mean(periodBytes-slots-drawBytes),Mean(computed),Mean(skipped),full));
                }
            }
        }
        html.Append($"<small>{WebUtility.HtmlEncode(device)}</small>");
        foreach(var (motion,title) in new[]{("translate","平行移動"),("still","静止"),("rotate","回転")})
        {
            html.Append($"<h2>カメラの{title}</h2><section><table><tr><th>試行</th><th>移動数</th><th>更新</th><th>描画</th><th>CPU 合計中央値</th><th>合計 p99</th><th>GPU 中央値</th><th>GPU 有効数</th></tr>");
            var group=table.Where(v=>v.motion==motion).OrderBy(v=>v.moved).ToArray();
            double max=group.Max(x=>x.combined);
            foreach(var t in group)
                html.Append(FormattableString.Invariant($"<tr><td><a href='{t.name}.html'>{t.name}</a> · {t.kind}</td><td>{t.moved}</td><td>{t.update:F3}</td><td>{t.draw:F3}</td><td class='bar' style='--w:{100*t.combined/max:F2}%'>{t.combined:F3}</td><td>{t.tail:F3}</td><td>{t.gpu}</td><td>{t.valid} / 240</td></tr>"));
            html.Append("</table></section>");
        }
        File.WriteAllLines(Path.Combine(output,"motion.csv"),result);
        if(periods.Count>1)
        {
            File.WriteAllLines(Path.Combine(output,"periods.csv"),periods);
            html.Append("<h2>次の更新までの相対データ転送</h2><p>1フレーム平均のバイト数。物体の変更処理と描画の計時区間外に発生した転送も含みます。計算件数は変更物体に対する処理のみです。<a href='periods.csv'>区間別 CSV</a></p><section><table><tr><th>試行</th><th>移動数</th><th>カメラ</th><th>変更</th><th>描画</th><th>区間外</th><th>合計</th><th>計算件数</th><th>同値除外</th></tr>");
            foreach(var p in periods.Skip(1).Select(x=>x.Split(',')))
            {
                html.Append($"<tr><td>{p[0]}</td>");
                foreach(int j in new[]{3,4,7,8,9,6,10,11}) html.Append($"<td>{p[j]}</td>");
                html.Append("</tr>");
            }
            html.Append("</table></section>");
        }
        File.WriteAllText(Path.Combine(output,"index.html"),html.Append("</html>").ToString());
        ZipFile.CreateFromDirectory(output,output+".zip");
    }

    public static void Write(string lab,string output,string[] names)
    {
        Require(names.Length==8 && names.Distinct(StringComparer.OrdinalIgnoreCase).Count()==8 &&
            names.All(n=>Regex.IsMatch(n,"^[a-zA-Z0-9_-]+$")),"Expected 8 distinct study identifiers");
        string[] labels={"CPU","GPU 同期","GPU 範囲確認","CPU 1","GPU 同期","GPU 範囲確認 1","GPU 範囲確認 2","CPU 2"};
        string[] files={"phase-scan.csv","phase-points.csv","phase-depth-pairs.csv","phase-grid.csv","phase-limits.csv","formats.csv"};
        output=Path.TrimEndingDirectorySeparator(Path.GetFullPath(output));
        if (Directory.Exists(output) || File.Exists(output+".zip")) throw new IOException("Use a new directory");
        string PathFor(string file)=>Path.Combine(output,file);
        var rows=new List<(int index,Dictionary<string,string> data)>();
        var summary=new List<string>{"name,run,method,objects,motion,cpuMedianMs,cpuP95Ms,cpuP99Ms,gpuMedianMs,gpuP95Ms,gpuP99Ms,gpuValid,samples,relativeBytesPerFrame,mainGcBytesTotal,contextOver250ms"};
        var counters=new List<string>{"name,run,builds,builtResidents,initialBytes,calls,cameraBufferBytes,syncWaitTicks,frequency,certified"};
        var ids=new HashSet<string>();
        var links=new StringBuilder();
        var gaps=new StringBuilder();
        string? device=null, reference=null;
        string? attachment=null;
        Directory.CreateDirectory(output);
        for(int i=0;i<names.Length;i++)
        {
            string name=names[i];
            bool phase=i<3, gpu=i is 1 or 2 or 4 or 5 or 6, bounds=i is 2 or 5 or 6;
            string log=Path.Combine(lab,name+".log");
            using var outcome=JsonDocument.Parse(File.ReadAllText(Path.Combine(lab,name+".result.json")));
            Require(outcome.RootElement.GetProperty("outcome").GetString()=="Passed",name+" process result");
            var lines=File.ReadLines(log).Where(x=>x.StartsWith('-') || x.StartsWith("GpuSlotStudy ") ||
                x.TrimStart().StartsWith("Renderer:",StringComparison.Ordinal) ||
                x.StartsWith("LargeWorld product saved ") || x.Contains("Version:         Direct3D") ||
                x.Contains("error CS") || x.Contains("Shader error") || x.Contains("Exception:")).ToArray();
            Require(lines.Contains("-force-d3d12") && lines.Any(x=>x.Contains("Version:         Direct3D 12")) &&
                lines.Contains("-productBrg") && lines.Contains("-productPhase")==phase &&
                lines.Contains("-gpuSlotStudy")==gpu && lines.Contains("-gpuSlotBounds")==bounds &&
                !lines.Any(x=>x.Contains("error CS") || x.Contains("Shader error") || x.Contains("Exception:")),
                name+" launch or diagnostics");
            const string saved="LargeWorld product saved TestResults/LargeWorldProduct/";
            var id=lines.Single(x=>x.StartsWith(saved))[saved.Length..];
            Require(Regex.IsMatch(id,@"^\d{8}-\d{6}-\d{3}$") && ids.Add(id),name+" run ID");
            string root=Path.Combine(lab,"LW","TestResults","LargeWorldProduct",id);
            string Input(string file)=>Path.Combine(root,file);
            string info=File.ReadLines(Input("device.txt")).First();
            DepthTiming.CheckD3D12Adapter(info,lines);
            string platform=info.Split(" H2=")[0];
            device??=platform;
            Require(platform==device && platform.Contains(" Direct3D12 ") && info.Contains(" H2=True BRG=True ") &&
                info.EndsWith(phase ? " timing=False metric=E25-v2-six" : " timing=True metric=E25-v2-stages-d32") &&
                File.Exists(Input("completed.txt")),name+" device or completion");
            var stats=lines.Where(x=>x.StartsWith("GpuSlotStudy ")).Select(x=>x.Split(' ').Skip(1)
                .Select(p=>p.Split('=')).ToDictionary(p=>p[0],p=>long.Parse(p[1],Inv))).ToArray();
            Require(gpu ? (phase ? stats.Length>0 : stats.Length==1) : stats.Length==0,name+" diagnostics");
            long Sum(string key)=>stats.Sum(x=>x.GetValueOrDefault(key));
            if(gpu)
            {
                Require(stats.All(s=>s["errors"]==0 && s["calls"]>0 && s["hz"]==stats[0]["hz"] && s["hz"]>0 &&
                    s["initialBytes"]==s["builtResidents"]*572 && s["cameraBytes"]==s["calls"]*76 &&
                    (bounds ? s["certified"]==s["calls"] && s["waitTicks"]==0 : s["waitTicks"]>0)),name+" GPU counters");
                Require(phase ? Sum("calls")>=4L*Read(Input("phase-points.csv")).Count(x=>x["brg"]=="True") :
                    Sum("builds")==1 && Sum("builtResidents")==100000 && Sum("calls")>=240,name+" GPU activity");
                counters.Add(string.Join(",",name,id,Sum("builds"),Sum("builtResidents"),Sum("initialBytes"),
                    Sum("calls"),Sum("cameraBytes"),Sum("waitTicks"),stats[0]["hz"],Sum("certified")));
            }
            string report=PathFor(name+".csv");
            links.Append($"<li><a href='{name}.html'>{labels[i]} · {name}</a>　{id}</li>");
            if(phase)
            {
                reference??=root;
                foreach(string f in files)
                    Require(File.ReadAllBytes(Input(f)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(reference,f))),name+" differs "+f);
                DepthPhaseReport.Write(report,[Input("phase-scan.csv")]);
                if(i==0)
                {
                    var limits=Read(report).Where(x=>x["brg"]=="True" && x["state"]=="Bracketed").ToArray();
                    Require(limits.Length==3 && Read(Input("formats.csv")).Count(x=>x["state"]=="Matched")==6,
                        "Expected three H2 brackets and six matched formats");
                    foreach(var (mode,scale,unit) in new[]{("d16",1,"m"),("d24",100,"cm"),("d32",1000,"mm")})
                    {
                        var v=limits.Single(x=>x["mode"]==mode);
                        Require(v["distanceM"]=="50000" && v["viewScale"]=="1" && v["metric"]=="E25" &&
                            v["positions"]=="128",mode+" measurement conditions");
                        string Value(string key)=>(double.Parse(v[key],Inv)*scale).ToString("G7",Inv)+" "+unit;
                        gaps.Append($"<tr><td>H2 {mode.ToUpperInvariant()}</td><td>{Value("stepM")}</td><td>{Value("failM")}</td><td>{Value("passM")}</td></tr>");
                    }
                }
                continue;
            }
            DepthTiming.Write(report,[Input("timing.csv")],log);
            var stages=Read(Path.ChangeExtension(report,"stages.csv")).ToArray();
            var table=Read(report).ToArray();
            Require(table.Length==3 && table.Select(x=>x["motion"]).Order().SequenceEqual(new[]{"rotate","still","translate"}),name+" motions");
            foreach(var row in table)
            {
                string motion=row["motion"];
                attachment??=row["attachment"];
                Require(row["mode"]=="d32" && row["attachment"]==attachment && attachment=="D32_SFloat_S8_UInt" && row["objects"]=="100000" &&
                    row["samples"]=="240" && row["brg"]=="True" && row["h2"]=="True" &&
                    row["brgResidentsMean"]=="100000" && row["brgOwnedMean"]=="100000" &&
                    row["residentUpdatesTotal"]=="0" && row["fullUploadsTotal"]=="0", name+" conditions");
                long bytes=!gpu && motion=="translate" ? 4800000L : 0;
                var selected=stages.Where(x=>x["motion"]==motion).ToArray();
                Require(selected.Length==240 && selected.All(x=>long.Parse(x["relativeBytes"],Inv)==bytes),name+" transfers");
                int slow=selected.Count(x=>x["dominant"]=="contextSetup" && double.Parse(x["cpuMs"],Inv)>250);
                var metrics=new[]{"objects","motion","cpuMedianMs","cpuP95Ms","cpuP99Ms","gpuMedianMs","gpuP95Ms","gpuP99Ms","gpuValid","samples"};
                summary.Add($"{name},{id},{labels[i]},"+string.Join(",",metrics.Select(k=>row[k]))+$",{bytes},{row["gcBytesTotal"]},{slow}");
                rows.Add((i,row));
            }
        }
        File.WriteAllLines(PathFor("timing.csv"),summary);
        File.WriteAllLines(PathFor("buffers.csv"),counters);
        var html=new StringBuilder("""
<!doctype html><html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>LargeWorld のカメラ移動と GPU 座標計算</title>
<style>body{font:16px/1.7 system-ui,sans-serif;background:#f5f6f9;color:#172f41;max-width:1050px;margin:auto;padding:2rem}
h1,h2{line-height:1.4}a{color:#065d83}table{border-collapse:collapse;width:100%;font-variant-numeric:tabular-nums}
td,th{text-align:right;padding:.4em .6em;border-bottom:1px solid #cdd6de;white-space:nowrap}
th:first-child,td:first-child{text-align:left}section{overflow:auto;background:white;padding:1em;margin:1.25em 0}
.cpu{background:linear-gradient(90deg,#b0e2da var(--v),transparent var(--v))}.gpu{background:linear-gradient(90deg,#ffe2ac var(--v),transparent var(--v))}
small{color:#466074}</style>
<main><small>OMNI　/　LargeWorld　/　H2 D32　/　製品 BRG の隔離試作</small>
<h1>静止物体10万件とカメラ移動</h1>
""");
        html.Append($"<p>{WebUtility.HtmlEncode(device)}　{WebUtility.HtmlEncode(attachment)}</p>");
        html.Append("""
<p>各行は80フレームを3巡。時間は ms。CPU は Camera.Render の経過時間、GPU は発行フレームを追跡した描画区間。待ちが重なるため両者は加算できません。色の長さは全表共通の中央値の線形目盛です。</p>
<p>同期方式は各更新後に失敗数を読み戻します。範囲確認方式は初回に物体位置の軸ごとの上下限を保存し、カメラ移動時に差の範囲を確認します。両方式とも初回の転送は57.2 MB。移動時の物体別転送は0 Bで、カメラ座標と失敗数の初期化に76 Bを別途送ります。定数・ドライバー内部の転送は含みません。</p>
<p><a href="timing.csv">フレーム集計</a>　<a href="buffers.csv">転送・同期待ち</a></p>
""");
        double Metric(Dictionary<string,string> d,string key)=>double.Parse(d[key],Inv);
        double max=rows.SelectMany(x=>new[]{"cpuMedianMs","gpuMedianMs"}.Where(k=>x.data[k]!="")
            .Select(k=>Metric(x.data,k))).Max();
        foreach(var (key,title) in new[]{("translate","平行移動"),("still","静止"),("rotate","回転")})
        {
            html.Append($"<section><h2>{title}</h2><table><tr><th>方式</th><th>CPU 中央値</th><th>p95</th><th>p99</th><th>GPU 中央値</th><th>p95</th><th>p99</th><th>GPU 有効数</th></tr>");
            foreach(var (index,data) in rows.Where(r=>r.data["motion"]==key))
            {
                html.Append($"<tr><td>{labels[index]}</td>");
                foreach(string kind in new[]{"cpu","gpu"})
                foreach(string stat in new[]{"Median","P95","P99"})
                {
                    if (data[kind+stat+"Ms"]=="") { html.Append("<td>欠測</td>"); continue; }
                    var v=Metric(data,kind+stat+"Ms");
                    var attr=stat=="Median" ? FormattableString.Invariant($" class='{kind}' style='--v:{100*v/max:F2}%'") : "";
                    html.Append(FormattableString.Invariant($"<td{attr}>{v:F2}</td>"));
                }
                html.Append($"<td>{data["gpuValid"]} / 240</td></tr>");
            }
            html.Append("</table></section>");
        }
        html.Append("<h2>50 km の二枚板</h2><p>各すき間で128地点を調べ、両描画順の平均誤表示率が25%以下になる境界を探索しました。各地点の深度と誤表示を含む6ファイルは3方式で一致。静止物体の結果を動的な階層に一般化できません。</p>");
        html.Append("<section><table><tr><th>形式</th><th>理論1刻み</th><th>25%超の側</th><th>25%以下の側</th></tr>").Append(gaps).Append("</table></section>");
        html.Append("<h2>各試行の詳細</h2><p>先頭3件は精度、続く5件は描画時間です。GPU の有効数には発行と対応した正の時間だけを含めています。</p><ul>");
        html.Append(links).Append("</ul></main></html>");
        File.WriteAllText(PathFor("index.html"),html.ToString());
        ZipFile.CreateFromDirectory(output,output+".zip");
    }
}
