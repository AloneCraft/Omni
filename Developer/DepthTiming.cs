using System.Globalization;

namespace Omni.Developer;

internal static class DepthTiming
{
    const string Header = "mode,brg,objects,motion,round,frame,cpuMs,gpuMs,gpuBlocks,gcBytes,rendererScans,relativeUploads,relativeBytes,h2Bytes,residentUpdates,fullUploads,poses,visible,commands,owned,residents,generation,sequence,cameraId";
    const int Frames = 80, Rounds = 3;
    const int ControlArea = 1280 * 720;
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    readonly record struct Key(string Mode, bool Brg, int Objects, string Motion, string H2, string Attachment);
    sealed record Frame(string Run, Key Key, int Round, int Index, double Cpu, double? Gpu, long[] Counts,
        int? Instances, int? ControlPixels);

    // D3D12 can succeed with the software adapter after a driver failure.
    internal static void CheckD3D12Adapter(string device, IEnumerable<string>? unityLog = null)
    {
        const string api = " Direct3D12 ";
        int index = device.IndexOf(api, StringComparison.Ordinal);
        if (index < 0) return;
        string name = device[(index + api.Length)..].Split(" H2=", 2)[0].Trim();
        if (name.Length == 0 || name.Contains("Microsoft Basic Render Driver", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("WARP", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Null Device", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("D3D12 hardware comparison unavailable for adapter: " + name);
        if (unityLog == null) return;
        const string label = "Renderer:";
        var renderers = unityLog.Select(x => x.TrimStart()).Where(x => x.StartsWith(label, StringComparison.Ordinal))
            .Select(x => x[label.Length..].Split(" (ID=", 2)[0].Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (renderers.Length != 1 || !name.Equals(renderers[0], StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"D3D12 adapter mismatch: device.txt={name}, Unity={string.Join(", ", renderers)}");
    }

    public static void Write(string output, IEnumerable<string> files, string? visibilityLog=null, string? singleMotion=null)
    {
        var paths = files.Select(Path.GetFullPath).ToArray();
        if(singleMotion!=null && (singleMotion is not ("still" or "translate" or "rotate") ||
            paths.Length!=1 || visibilityLog==null))
            throw new InvalidDataException("Single-motion timing needs one audited BRG run");
        int motionCount=singleMotion==null?3:1;
        var comparer = StringComparer.OrdinalIgnoreCase;
        string roundOutput = Path.ChangeExtension(Path.GetFullPath(output), ".rounds.csv");
        string panelOutput = Path.ChangeExtension(Path.GetFullPath(output), ".panel.csv");
        if (paths.Distinct(comparer).Count()!=paths.Length || paths.Contains(Path.GetFullPath(output),comparer)
            || paths.Contains(roundOutput,comparer) || paths.Contains(panelOutput,comparer) ||
            comparer.Equals(panelOutput,Path.GetFullPath(output)))
            throw new InvalidDataException("Duplicate input or output overlaps an input");
        var all = new List<Frame>();
        var costs=new List<(string Run,Key Key,int Round,double[] Values)>();
        string? device = null;
        bool? tracked = null;
        bool? matchedConfig = null;
        bool? pairConfig = null;
        var segments=new List<(string Motion,int Round,double[] Ms)>();
        var stamps=new List<string>{"run,mode,objects,motion,round,frame,cameraId,generation,sequence,issuedFrame,cpuMs,gpuMs,entryMs,contextSetupMs,cameraScopeMs,contextFinishMs,returnMs,dominant,calculateMs,gatherMs,uploadMs,setDataMs,transformCompleteMs,cullMs,relativeBytes,gcBytes"};
        foreach (string path in paths)
        {
            string root = Path.GetDirectoryName(path)!;
            string run = Path.GetFileName(root);
            string info = Path.Combine(root,"device.txt");
            string h2 = "unknown";
            bool requestedBrg = false;
            string[] modes = ["standard","d24","d32"];
            bool six = false;
            bool matchedLegacy = false;
            bool stageD32 = false;
            var attachments = new Dictionary<string,string>();
            if (File.Exists(info))
            {
                string line = File.ReadLines(info).First();
                CheckD3D12Adapter(line);
                string[] parts = line.Split(" H2=",2);
                if (parts.Length!=2 || !bool.TryParse(parts[1].Split(' ')[0],out bool active))
                    throw new InvalidDataException(info);
                device ??= parts[0];
                if (device!=parts[0]) throw new InvalidDataException("Different Unity or GPU: "+info);
                h2 = active.ToString();
                bool pair32 = line.EndsWith(" metric=E25-v2-pair32", StringComparison.Ordinal);
                pairConfig ??= pair32;
                if (pairConfig != pair32) throw new InvalidDataException("Do not pool isolated D32 pairs with full runs");
                stageD32 = line.EndsWith(" metric=E25-v2-stages-d32",StringComparison.Ordinal);
                if (stageD32 && (paths.Length!=1 || !line.Contains(" Direct3D12 ") || !line.Contains(" BRG=True ") ||
                    !File.ReadLines(info).Contains("visibility=instances-v1")))
                    throw new InvalidDataException("Expected a single D3D12 BRG stage run");
                six = stageD32 || pair32 || line.EndsWith(" metric=E25-v2-six", StringComparison.Ordinal);
                matchedLegacy = line.EndsWith(" metric=E25-v2-matched-legacy",StringComparison.Ordinal);
                matchedConfig ??= six || matchedLegacy;
                if (matchedConfig != (six || matchedLegacy))
                    throw new InvalidDataException("Do not pool matched and unverified depth textures");
                if (six || matchedLegacy)
                {
                    if (active != six || !line.Contains(" timing=True ") ||
                        !bool.TryParse(parts[1].Split(" BRG=").Last().Split(' ')[0],out requestedBrg))
                        throw new InvalidDataException("Invalid timing configuration: "+info);
                    var formats = DepthReachReport.ReadFormats(root,requestedBrg,matchedLegacy,attachments,pair32,stageD32);
                    modes = formats.Where(f=>f.Value=="Matched").Select(f=>f.Key).ToArray();
                    foreach (var pair in formats.Where(f=>f.Value!="Matched"))
                        Console.WriteLine($"{run} {pair.Key} unavailable: {pair.Value}");
                }
            }
            string auditPath = Path.Combine(root,"gpu-frames.csv");
            bool hasAudit = File.Exists(auditPath);
            if ((six || matchedLegacy) && !hasAudit) throw new InvalidDataException("Missing GPU frame audit: "+root);
            tracked ??= hasAudit;
            if (tracked != hasAudit)
                throw new InvalidDataException("Do not pool previous-frame and issue-tracked recordings");
            if (hasAudit && (!File.Exists(Path.Combine(root,"completed.txt")) || h2=="unknown"))
                throw new InvalidDataException("Incomplete GPU frame audit: "+root);
            using var audit = hasAudit ? File.OpenText(auditPath) : null;
            string costPath=Path.Combine(root,"brg-cost.csv");
            using var cost=File.Exists(costPath) ? File.OpenText(costPath) : null;
            using var stages=stageD32?File.OpenText(Path.Combine(root,"render-stages.csv")):null;
            string motionFile=Path.Combine(root,"single-motion.txt");
            if(singleMotion==null ? File.Exists(motionFile) :
                !stageD32 || !File.Exists(motionFile) || File.ReadAllText(motionFile)!=singleMotion)
                throw new InvalidDataException("Unexpected motion scope: "+root);
            if (stages!=null && (cost==null || stages.ReadLine()!="mode,objects,motion,round,frame,cameraId,generation,sequence,issuedFrame,frequency,start,contextBegin,cameraBegin,cameraEnd,contextEnd,end"))
                throw new InvalidDataException("Invalid stage header or missing BRG costs");
            long lastEnd=0,frequency=0;
            if (cost!=null && (!hasAudit || cost.ReadLine()!="mode,objects,motion,round,frame,cameraId,generation,sequence,residents,calculateMs,gatherMs,uploadMs,setDataMs,setDataCalls,transformCompleteMs,cullMs,cullCalls"))
                throw new InvalidDataException("Unexpected BRG cost header: "+costPath);
            string visibilityPath=Path.Combine(root,"visibility.csv");
            if (File.Exists(info) && File.ReadLines(info).Contains("visibility=instances-v1") && !File.Exists(visibilityPath))
                throw new InvalidDataException("Missing visibility audit: "+visibilityPath);
            using var visible=File.Exists(visibilityPath) ? File.OpenText(visibilityPath) : null;
            if (visible!=null && (!hasAudit || visible.ReadLine()!="mode,objects,motion,round,frame,cameraId,generation,sequence,slots,visibleInstances,controlPixels"))
                throw new InvalidDataException("Unexpected visibility audit: "+visibilityPath);
            var controls=new Dictionary<(string Mode,int Objects),int>();
            if (audit!=null && audit.ReadLine()!="mode,brg,objects,motion,round,frame,cameraId,issuedFrame,age,blocks,ns")
                throw new InvalidDataException("Unexpected frame audit header: "+auditPath);
            // Opening the next scene resets Time.frameCount. Compare issues within a camera.
            var lastFrames = new Dictionary<ulong,long>();
            var cameras = new Dictionary<(string Mode,int Objects),ulong>();
            var culling = new Dictionary<ulong,(long Generation,long Sequence)>();
            using var input = File.OpenText(path);
            if (input.ReadLine()!=Header) throw new InvalidDataException("Unexpected timing header: "+path);
            int start = all.Count;
            var issues = new HashSet<(Key,int,int)>();
            while (input.ReadLine() is string line)
            {
                string[] v = line.Split(',');
                if (v.Length!=24) throw new InvalidDataException("Incomplete timing row in "+path);
                int Number(int i) => int.Parse(v[i],Invariant);
                var key = new Key(v[0],bool.Parse(v[1]),Number(2),v[3],h2,attachments.GetValueOrDefault(v[0],"unknown"));
                if(singleMotion!=null && key.Motion!=singleMotion)
                    throw new InvalidDataException("Unexpected motion in "+path);
                int round = Number(4), index = Number(5);
                if (hasAudit && (!modes.Contains(key.Mode) || key.Motion is not ("still" or "rotate" or "translate") ||
                    !issues.Add((key,round,index)) || (six || matchedLegacy) && key.Brg != (requestedBrg && !key.Mode.StartsWith("standard",StringComparison.Ordinal))))
                    throw new InvalidDataException($"Invalid or duplicate timing issue {run} {key} {round}/{index}");
                double cpu = double.Parse(v[6],Invariant);
                if (round is <0 or >=Rounds || index is <0 or >=Frames || !double.IsFinite(cpu) || cpu<0)
                    throw new InvalidDataException($"Invalid frame {run} {key} {round}/{index}");
                // GPU observations are delayed. Never discard a CPU sample when its GPU time is missing.
                double? gpu = Number(8)==1 && double.TryParse(v[7],NumberStyles.Float,Invariant,out double ms)
                    && double.IsFinite(ms) && ms>0 ? ms : null;
                if (audit!=null)
                {
                    string[] a = (audit.ReadLine() ?? "").Split(',');
                    if (a.Length!=11 || !a.Take(6).SequenceEqual(v.Take(6)) || a[6]!=v[23] || a[9]!=v[8])
                        throw new InvalidDataException($"Frame/camera mismatch in {auditPath} {key} {round}/{index}");
                    ulong camera = ulong.Parse(a[6],Invariant);
                    long issued = long.Parse(a[7],Invariant), ns = long.Parse(a[10],Invariant);
                    int age = int.Parse(a[8],Invariant);
                    var scene = (key.Mode,key.Objects);
                    if (issued<0 || lastFrames.TryGetValue(camera,out long lastFrame) && issued<=lastFrame || camera==0 || !cameras.TryAdd(scene,camera) && cameras[scene]!=camera ||
                        Number(8)<0 || (Number(8)==0 ? age!=0 : age<=0) ||
                        gpu != (Number(8)==1 && ns>0 ? ns/1e6 : (double?)null))
                        throw new InvalidDataException($"Invalid GPU association in {auditPath} {key} {round}/{index}");
                    lastFrames[camera] = issued;
                    if (key.Brg && (six || matchedLegacy))
                    {
                        long generation = long.Parse(v[21],Invariant), sequence = long.Parse(v[22],Invariant);
                        if (Number(17)<=0 || Number(18)<=0 || Number(19)!=key.Objects || Number(20)<key.Objects ||
                            generation<=0 || sequence<=0 || culling.TryGetValue(camera,out var previous) &&
                            (previous.Generation!=generation || previous.Sequence>=sequence))
                            throw new InvalidDataException($"Missing or stale BRG draw in {path} {key} {round}/{index}");
                        culling[camera]=(generation,sequence);
                    }
                }
                long[] counts = v[9..21].Select(x=>long.Parse(x,Invariant)).ToArray();
                if (counts.Any(c=>c<0)) throw new InvalidDataException("Negative work counter: "+line);
                int? instances=null, pixels=null;
                if (visible!=null)
                {
                    var fields=visible.ReadLine()?.Split(',');
                    if (fields==null || fields.Length!=11 ||
                        !fields.Take(8).SequenceEqual(new[]{v[0],v[2],v[3],v[4],v[5],v[23],v[21],v[22]}) ||
                        !int.TryParse(fields[10],out int color) || color is <100 or >ControlArea ||
                        !controls.TryAdd((key.Mode,key.Objects),color) && controls[(key.Mode,key.Objects)]!=color)
                        throw new InvalidDataException("Visibility frame mismatch: "+line);
                    pixels=color;
                    if (key.Brg)
                    {
                        if (fields[8]!=v[17] || !int.TryParse(fields[9],out int n) || n<=0 ||
                            n>Number(17) || Number(17)-n>Number(18))
                            throw new InvalidDataException("Invalid visible instance count: "+line);
                        instances=n;
                    }
                    else if (fields[8]!="NA" || fields[9]!="NA")
                        throw new InvalidDataException("Renderer has BRG visibility: "+line);
                }
                all.Add(new Frame(run,key,round,index,cpu,gpu,counts,instances,pixels));
                if (key.Brg && cost!=null)
                {
                    var row=cost.ReadLine()?.Split(',');
                    if (row==null || row.Length!=17 ||
                        !row.Take(8).SequenceEqual(new[]{v[0],v[2],v[3],v[4],v[5],v[23],v[21],v[22]}))
                        throw new InvalidDataException("Unpaired BRG cost: "+line);
                    var values=row.Skip(8).Select(s=>double.Parse(s,Invariant)).ToArray();
                    if (values.Any(x=>!double.IsFinite(x)||x<0) || values[4]>values[3] ||
                        values[8]!=1 || values[0]!=Math.Truncate(values[0]) || values[5]!=Math.Truncate(values[5]) ||
                        (values[5]>0)!=(counts[3]>0))
                        throw new InvalidDataException("Invalid BRG cost: "+line);
                    costs.Add((run,key,round,[cpu,..values]));
                    if (stages!=null)
                    {
                        var parts=(stages.ReadLine()??"").Split(',');
                        if(parts.Length!=16 || !parts.Take(8).SequenceEqual(row.Take(8)) ||
                            long.Parse(parts[8],Invariant)!=lastFrames[ulong.Parse(v[23],Invariant)] ||
                            key.Objects is not (1000 or 10000 or 100000 or 1000000))
                            throw new InvalidDataException("Stage frame mismatch: "+line);
                        var ticks=parts.Skip(9).Select(x=>long.Parse(x,Invariant)).ToArray();
                        if(ticks[0]<=0 || frequency!=0 && ticks[0]!=frequency || ticks[1]<=lastEnd ||
                            ticks.Skip(1).Zip(ticks.Skip(2)).Any(t=>t.Second<t.First) ||
                            Math.Abs((ticks[6]-ticks[1])*1000d/ticks[0]-cpu)>1e-8)
                            throw new InvalidDataException("Stage clock or duration mismatch: "+line);
                        frequency=ticks[0];
                        lastEnd=ticks[6];
                        var msByStage=Enumerable.Range(1,5).Select(j=>(ticks[j+1]-ticks[j])*1000d/frequency).ToArray();
                        segments.Add((key.Motion,round,msByStage));
                        stamps.Add(string.Join(",",run,string.Join(",",parts.Take(9)),Format(cpu),gpu.HasValue?Format(gpu.Value):"",
                            string.Join(",",msByStage.Select(Format)),StageNames[Array.IndexOf(msByStage,msByStage.Max())],
                            row[9],row[10],row[11],row[12],row[14],row[15],v[12],v[9]));
                    }
                }
            }
            if (cost?.ReadLine()!=null) throw new InvalidDataException("Extra BRG cost samples: "+root);
            if (visible?.ReadLine()!=null) throw new InvalidDataException("Extra visibility frames: "+root);
            if(stages!=null && (stages.ReadLine()!=null || segments.Count!=motionCount*Rounds*Frames))
                throw new InvalidDataException("Incomplete or extra SRP stage records");
            int populations=stageD32?1:2;
            int expectedCameras = populations * modes.Length;
            if (audit!=null && (audit.ReadLine()!=null || cameras.Count!=expectedCameras || lastFrames.Count!=expectedCameras ||
                cameras.Keys.Select(k=>k.Objects).Distinct().Count()!=populations ||
                modes.Any(mode=>cameras.Keys.Count(k=>k.Mode==mode)!=populations) ||
                all.Count-start!=expectedCameras*motionCount*Rounds*Frames ||
                all.Skip(start).Select(f => f.Key).Distinct().Count()!=expectedCameras*motionCount))
                throw new InvalidDataException("Incomplete or extra GPU frame records: "+root);
            if (all.Count==start) throw new InvalidDataException("Empty timing file: "+path);
            Console.WriteLine($"{run} H2={h2} samples={all.Count-start}");
        }
        const string keyColumns = "mode,brg,objects,motion,h2,attachment";
        const string metrics = "samples,missingFrames,gpuValid,gpuMissing,cpuMedianMs,cpuP95Ms,gpuMedianMs,gpuP95Ms,gcMedianBytes,gcP95Bytes,gcBytesTotal,rendererScansTotal,relativeUploadsTotal,relativeBytesTotal,h2BytesTotal,residentUpdatesTotal,fullUploadsTotal,posesTotal"
            + ",cpuMinMs,cpuMeanMs,cpuP90Ms,cpuP99Ms,cpuMaxMs,cpuMissingPct,gpuMinMs,gpuMeanMs,gpuP90Ms,gpuP99Ms,gpuMaxMs,gpuMissingPct,brgVisibleMean,brgCommandsMean,brgOwnedMean,brgResidentsMean";
        var report = new List<string> { $"{keyColumns},runs,{metrics}" };
        var rounds = new List<string> { $"{keyColumns},run,round,{metrics}" };
        foreach (var group in all.GroupBy(x=>x.Key))
        {
            var k = group.Key;
            if (group.DistinctBy(x=>(x.Run,x.Round,x.Index)).Count()!=group.Count())
                throw new InvalidDataException("Duplicate frame: "+k);
            var runs = group.Select(x=>x.Run).Distinct().Order().ToArray();
            string key = $"{k.Mode},{k.Brg},{k.Objects},{k.Motion},{k.H2},{k.Attachment}";
            report.Add($"{key},{string.Join('|',runs)},{Summary(group.ToArray(),runs.Length*Rounds*Frames)}");
            var samples = group.ToLookup(x=>(x.Run,x.Round));
            foreach (string run in runs)
            for (int round=0; round<Rounds; round++)
                rounds.Add($"{key},{run},{round},{Summary(samples[(run,round)].ToArray(),Frames)}");
        }
        var visibility=new Dictionary<(string Mode,int Objects),int>();
        if (visibilityLog!=null)
        {
            if (paths.Length!=1 || matchedConfig!=true || !Path.GetExtension(output).Equals(".csv",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Visibility requires one matched timing run and CSV output");
            string run=all[0].Run;
            int saved=0;
            string? kernel=null;
            bool disableBurst=false;
            var kernels=new List<string>();
            foreach (string line in File.ReadLines(visibilityLog))
            {
                if(line.Contains("Burst error BC",StringComparison.Ordinal))
                    throw new InvalidDataException("Burst compilation failed in "+run);
                if(line is "-cpuArray" or "-cpuRun" or "-cpuJob" or "-cpuManagedJob")
                {
                    if(kernel!=null) throw new InvalidDataException("Multiple coordinate kernels");
                    kernel=line;
                }
                if(line=="--burst-disable-compilation") disableBurst=true;
                if(line.StartsWith("CpuKernel ",StringComparison.Ordinal)) kernels.Add(line);
                if (line.StartsWith("LargeWorld product saved ",StringComparison.Ordinal))
                {
                    if (line.Replace('\\','/')!="LargeWorld product saved TestResults/LargeWorldProduct/"+run)
                        throw new InvalidDataException("Visibility run mismatch: "+run);
                    saved++;
                }
                if (!line.StartsWith("Timing visibility ",StringComparison.Ordinal)) continue;
                var parts=line.Split(' ');
                if (parts.Length!=5 || !parts[3].StartsWith("objects=",StringComparison.Ordinal) ||
                    !parts[4].StartsWith("redOrBlue=",StringComparison.Ordinal) ||
                    !int.TryParse(parts[3].AsSpan(8),out int objects) ||
                    !int.TryParse(parts[4].AsSpan(10),out int pixels) || pixels is <100 or >ControlArea ||
                    !visibility.TryAdd((parts[2],objects),pixels))
                    throw new InvalidDataException("Invalid or duplicate visibility: "+line);
            }
            if (saved!=1 || !visibility.Keys.ToHashSet().SetEquals(all.Select(f=>(f.Key.Mode,f.Key.Objects))))
                throw new InvalidDataException("Incomplete or extra visibility controls: "+run);
            if (all.Any(f=>f.ControlPixels.HasValue && f.ControlPixels!=visibility[(f.Key.Mode,f.Key.Objects)]))
                throw new InvalidDataException("Visibility log disagrees with audit: "+run);
            if(kernel!=null || kernels.Count!=0)
            {
                if(kernel==null || kernels.Count!=1 || all.Select(f=>f.Key.Objects).Distinct().Count()!=1)
                    throw new InvalidDataException("Missing or ambiguous coordinate kernel evidence");
                var tokens=kernels.Single().Split(' ');
                bool burst=kernel is not ("-cpuArray" or "-cpuManagedJob") && !disableBurst;
                if(tokens.Length!=5 || tokens[1]!="mode="+kernel || tokens[2]!="burst="+burst ||
                    !tokens[3].StartsWith("workers=",StringComparison.Ordinal) ||
                    !int.TryParse(tokens[3].AsSpan(8),out int workers) || workers<0 ||
                    tokens[4]!="count="+all[0].Key.Objects)
                    throw new InvalidDataException("Coordinate kernel, Burst state or resident count mismatch: "+run);
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        File.WriteAllLines(output,report);
        File.WriteAllLines(roundOutput,rounds);
        if (costs.Count!=0)
        {
            string[] names=["cameraMs","residents","calculateMs","gatherMs","uploadMs","setDataMs","setDataCalls","transformCompleteMs","cullMs","cullCalls"];
            var rows=new List<string>{"run,mode,objects,motion,round,metric,samples,median,p95,min,mean,p90,p99,max"};
            foreach (var group in costs.GroupBy(c=>(c.Run,c.Key)))
            foreach (int round in new[]{-1,0,1,2})
            {
                var samples=group.Where(c=>round<0 || c.Round==round).ToArray();
                if (samples.Length!=(round<0?Rounds:1)*Frames)
                    throw new InvalidDataException("Incomplete BRG cost series");
                for (int j=0;j<names.Length;j++)
                {
                    var sorted=samples.Select(c=>c.Values[j]).Order().ToArray();
                    var k=group.Key.Key;
                    rows.Add($"{group.Key.Run},{k.Mode},{k.Objects},{k.Motion},{round},{names[j]},{sorted.Length},{Stats(sorted)},{Distribution(sorted)}");
                }
            }
            File.WriteAllLines(Path.ChangeExtension(output,".brg-cost.csv"),rows);
        }
        if (matchedConfig == true && Path.GetExtension(output).Equals(".csv",StringComparison.OrdinalIgnoreCase))
        {
            File.WriteAllText(Path.ChangeExtension(output,".html"), Chart(output, device!, all,visibility));
            if (segments.Count==0)
                File.WriteAllLines(panelOutput,report.Prepend("Omni.LargeWorld.Timing.v1 " + device));
            else
            {
                File.WriteAllLines(Path.ChangeExtension(output,".stages.csv"),stamps);
                var table=new List<string>{"motion,round,stage,samples,medianMs,p95Ms,minMs,meanMs,p90Ms,p99Ms,maxMs"};
                foreach(var group in segments.GroupBy(r=>r.Motion))
                for(int round=-1;round<Rounds;round++)
                for(int j=0;j<StageNames.Length;j++)
                {
                    var sorted=group.Where(r=>round<0||r.Round==round).Select(r=>r.Ms[j]).Order().ToArray();
                    table.Add($"{group.Key},{round},{StageNames[j]},{sorted.Length},{Stats(sorted)},{Distribution(sorted)}");
                }
                File.WriteAllLines(Path.ChangeExtension(output,".segments.csv"),table);
                var partsFile=Path.Combine(Path.GetDirectoryName(paths.Single())!,"cpu-parts.csv");
                if(File.Exists(partsFile)) WriteCpuParts(partsFile,stamps,output);
                var mixFile=Path.Combine(Path.GetDirectoryName(paths.Single())!,"order-mix.csv");
                if(File.Exists(mixFile)) WriteOrderMix(mixFile,stamps,output);
            }
        }
        Console.WriteLine($"{report.Count-1} groups, GPU {all.Count(x=>x.Gpu.HasValue)}/{all.Count}: {output}");
        Console.WriteLine($"{rounds.Count-1} rounds: {roundOutput}");
    }

    static readonly string[] StageNames=["entry","contextSetup","cameraScope","contextFinish","return"];
    static string Chart(string output, string device, List<Frame> all,Dictionary<(string Mode,int Objects),int> visibility)
    {
        static string Escape(string s) => System.Net.WebUtility.HtmlEncode(s);
        static string Link(string s) => Uri.EscapeDataString(Path.GetFileName(s));
        var page = new System.Text.StringBuilder("""
            <!doctype html><html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>LargeWorld ｜ 描画時間と転送量</title>
            <style>body{font:15px/1.6 system-ui,sans-serif;background:#f2f6fa;color:#142e43;margin:3vw}
            h1,h2{line-height:1.3}h2{margin-top:2em}a{color:#086982}section{overflow:auto}
            table{border-collapse:collapse;min-width:100%;background:white;font-variant-numeric:tabular-nums}
            th,td{padding:.55em .8em;text-align:right;white-space:nowrap;border-bottom:1px solid #d9e3eb}
            th{background:#16394d;color:white}th:first-child,td:first-child{text-align:left}
            small{display:block;color:#526979}b{display:block;height:5px;background:#157c95;border-radius:3px}
            .gpu{background:#974b34}.bytes{background:#608446}</style>
            <main><h1>LargeWorld ｜ 描画時間と転送量</h1>
            <p>BRG の登録数と可視スロット数は各フレームの平均。可視スロット（CSV の brgVisibleMean）には単独描画の予備枠が含まれる。可視インスタンスは予備枠を除いたカリング通過数の最小～最大。画面に見える物体数とは異なる。赤青画素は各方式・物体数で計時前に一度だけ数えた値を各動作に共通表示。重なりや移動中の描画画素数は表さない。未取得は —。</p>
            <p>開発用 Editor の Camera.Render を測定。CPU・GPU は ms の中央値、下段は各巡の中央値の最小～最大。GPU は発行フレームに対応した有効値だけを使用。棒の長さは各表の列ごとに正規化。</p>
            <p>転送は測定対象の BRG 相対座標と H2 表の平均 B/フレーム。GC は測定スレッドの平均 B/フレーム。コマンドは BRG の平均発行数。通常 Renderer の内部転送・コマンドは未計測。標準深度は常に Renderer で描画。</p>
            """);
        page.Append($"<p>{Escape(device)}　<a href='{Link(output)}'>集計 CSV</a>　<a href='{Link(Path.ChangeExtension(output,".rounds.csv"))}'>実行別・巡別 CSV</a></p>");
        static double? Median(Frame[] rows,bool gpu)
        {
            var values = rows.Select(f=>gpu ? f.Gpu : f.Cpu).OfType<double>().Order().ToArray();
            return values.Length==0 ? null : (values[(values.Length-1)/2]+values[values.Length/2])/2;
        }
        static string Bar(double? value,double max,string css,string fmt="F3") => value is not double n ? "—" :
            n.ToString(fmt,Invariant) + $"<b class='{css}' style='width:{Format(max>0 ? 100*n/max : 0)}%'></b>";
        static string Spread(Frame[] rows,bool gpu)
        {
            var v = rows.GroupBy(f=>(f.Run,f.Round)).Select(g=>Median(g.ToArray(),gpu)).OfType<double>().ToArray();
            return v.Length==0 ? "" : FormattableString.Invariant($"<small>{v.Min():F3}～{v.Max():F3}</small>");
        }
        static string Change(double? baseline, double? measured)
        {
            if (baseline is not > 0 || measured is not > 0) return "—";
            return (100 * (measured.Value / baseline.Value - 1)).ToString("+0.0;-0.0;0.0",Invariant) + "%";
        }
        foreach (var group in all.GroupBy(f=>(f.Key.Objects,f.Key.Motion)).OrderByDescending(g=>g.Key.Objects).ThenBy(g=>g.Key.Motion))
        {
            string motion = group.Key.Motion switch { "still"=>"静止", "translate"=>"平行移動", "rotate"=>"回転", _=>"その他" };
            page.Append($"<h2>{group.Key.Objects} 物体 ｜ {motion}</h2><section><table><thead><tr><th>方式</th><th>経路</th><th>CPU</th><th>GPU</th><th>GPU 有効 / 発行</th><th>相対座標</th><th>H2 表</th><th>GC</th><th>コマンド</th><th>BRG 登録</th><th>可視スロット</th><th>可視インスタンス</th><th>赤青画素</th></tr></thead><tbody>");
            var series = group.GroupBy(f=>f.Key).OrderBy(g=>g.Key.Brg).ThenBy(g=>g.Key.Mode).ThenBy(g=>g.Key.H2)
                .Select(g=>new { K=g.Key, Rows=g.ToArray(), Cpu=Median(g.ToArray(),false), Gpu=Median(g.ToArray(),true), Bytes=g.Average(f=>f.Counts[3]) }).ToArray();
            foreach (var r in series)
            {
                var k = r.K;
                bool standard = k.Mode.StartsWith("standard",StringComparison.Ordinal);
                string label = standard ? "標準 D"+(k.Mode=="standard" ? "32" : k.Mode[8..]) :
                    (k.H2=="True" ? "H2 " : "従来対数 ")+k.Mode.ToUpperInvariant();
                if (k.Attachment.EndsWith("_S8_UInt",StringComparison.Ordinal)) label += "＋S8";
                if (standard) label += k.H2=="True" ? "（H2 試行）" : "（従来試行）";
                var bytes = k.Brg ? Bar(r.Bytes,series.Max(x=>x.Bytes),"bytes","F0") : "—";
                var commands = k.Brg ? Format(r.Rows.Average(f=>f.Counts[9])) : "—";
                var owned=k.Brg ? Format(r.Rows.Average(f=>f.Counts[10])) : "—";
                var slots=k.Brg ? Format(r.Rows.Average(f=>f.Counts[8])) : "—";
                var pixels=visibility.TryGetValue((k.Mode,k.Objects),out int count) ? count.ToString(Invariant) : "—";
                var instances=r.Rows.All(f=>f.Instances.HasValue) ? $"{r.Rows.Min(f=>f.Instances)}～{r.Rows.Max(f=>f.Instances)}" : "—";
                if (r.Rows.All(f=>f.ControlPixels.HasValue))
                    pixels=$"{r.Rows.Min(f=>f.ControlPixels)}～{r.Rows.Max(f=>f.ControlPixels)}";
                page.Append($"<tr><td>{Escape(label)}</td><td>{(k.Brg?"BRG":"Renderer")}</td><td>{Bar(r.Cpu,series.Max(x=>x.Cpu)??0,"")}{Spread(r.Rows,false)}</td><td>{Bar(r.Gpu,series.Max(x=>x.Gpu)??0,"gpu")}{Spread(r.Rows,true)}</td><td>{r.Rows.Count(f=>f.Gpu!=null)} / {r.Rows.Length}</td><td>{bytes}</td><td>{Format(r.Rows.Average(f=>f.Counts[4]))}</td><td>{Format(r.Rows.Average(f=>f.Counts[0]))}</td><td>{commands}</td><td>{owned}</td><td>{slots}</td><td>{instances}</td><td>{pixels}</td></tr>");
            }
            page.Append("</tbody></table></section>");
            var comparisons = new System.Text.StringBuilder();
            foreach (var target in series.Where(r => r.K.H2 == "True" && r.K.Mode is "d24" or "d32"))
            {
                foreach (var baseline in series.Where(r => r.K.Brg == target.K.Brg &&
                    ((r.K.H2 == "False" && r.K.Mode == target.K.Mode && r.K.Attachment == target.K.Attachment) ||
                     (r.K.H2 == "True" && r.K.Mode == "d24" && target.K.Mode == "d32" &&
                      r.K.Attachment.EndsWith("_S8_UInt",StringComparison.Ordinal) &&
                      target.K.Attachment.EndsWith("_S8_UInt",StringComparison.Ordinal)))))
                {
                    string from = (baseline.K.H2 == "True" ? "H2 " : "従来対数 ") + baseline.K.Mode.ToUpperInvariant();
                    string stencil = target.K.Attachment.EndsWith("_S8_UInt",StringComparison.Ordinal) ? "あり" : "なし";
                    comparisons.Append($"<tr><td>{from} → H2 {target.K.Mode.ToUpperInvariant()}</td><td>{(target.K.Brg ? "BRG" : "Renderer")}</td><td>{stencil}</td><td>{Change(baseline.Cpu,target.Cpu)}</td><td>{Change(baseline.Gpu,target.Gpu)}</td></tr>");
                }
            }
            if (comparisons.Length > 0)
                page.Append($"<p>描画時間の中央値の変化率。負の値は時間の短縮を示します。上表の巡ごとのばらつきも確認してください。</p><section><table><thead><tr><th>基準 → 比較対象</th><th>経路</th><th>ステンシル</th><th>CPU 時間</th><th>GPU 時間</th></tr></thead><tbody>{comparisons}</tbody></table></section>");
        }
        return page.Append("</main></html>").ToString();
    }

    // Single-use outer samplers identify the issue frame even when GPU data is late.
    // Never assign an outer sample to an unrelated inner frame or to production timings.
    internal static void Latency(string path)
    {
        string root = Path.GetDirectoryName(Path.GetFullPath(path))!;
        if (!File.Exists(Path.Combine(root,"completed.txt")))
            throw new InvalidDataException("Incomplete GPU latency recording");
        var lines = File.ReadAllLines(path);
        if (lines.Length != 1 + 6 * 96 * 12 ||
            lines[0] != "mode,brg,objects,cameraId,issue,frame,poll,age,outerBlocks,outerNs,innerBlocksNext,innerMsNext")
            throw new InvalidDataException("Unexpected GPU latency schema or sample count");
        var rows = lines.Skip(1).Select(l =>
        {
            var v = l.Split(',');
            int N(int i) => int.Parse(v[i],Invariant);
            if (v.Length != 12) throw new InvalidDataException(l);
            return (Mode:v[0], Brg:bool.Parse(v[1]), Objects:N(2), Camera:ulong.Parse(v[3],Invariant),
                Issue:N(4), Frame:N(5), Poll:N(6), Age:N(7), Blocks:N(8), Ns:long.Parse(v[9],Invariant),
                NextBlocks:N(10), Next:double.Parse(v[11],Invariant));
        }).ToArray();
        var groups = rows.GroupBy(r => (r.Mode,r.Brg,r.Objects,r.Camera)).ToArray();
        if (groups.Length != 6 || groups.Select(g => (g.Key.Mode,g.Key.Objects)).Distinct().Count()!=6)
            throw new InvalidDataException("Missing series or camera changed");
        var summary = new List<string> { "mode,brg,objects,cameraId,issues,nextInnerValid,outerNoBlocks,outerBlocksButInvalidTime,outerMultiplePositivePolls,outerFirstValidAge1,outerFirstValidLater,innerMissingOuterValid,outerMaxFirstAge" };
        foreach (var g in groups)
        {
            int next = 0, none = 0, zero = 0, repeated = 0, first = 0, late = 0, recovered = 0, max = 0;
            int last = -1;
            var issues = g.GroupBy(r => r.Issue).OrderBy(x => x.Key).ToArray();
            if (issues.Length != 96) throw new InvalidDataException("Expected 96 issues");
            for (int i=0; i<issues.Length; i++)
            {
                var polls = issues[i].OrderBy(r => r.Poll).ToArray();
                var start = polls[0];
                if (polls.Length != 12 || start.Issue != i || start.Frame <= last ||
                    polls.Where((r,j) => r.Poll!=j+1 || r.Age<r.Poll || r.Frame!=start.Frame ||
                        (j>0 && r.Age<=polls[j-1].Age) || r.NextBlocks!=start.NextBlocks ||
                        r.Next!=start.Next || !double.IsFinite(r.Next)).Any())
                    throw new InvalidDataException($"Invalid poll sequence {g.Key} issue {i}");
                last = start.Frame;
                bool valid = start.NextBlocks==1 && start.Next>0;
                if (valid) next++;
                var positive = polls.Where(r => r.Blocks==1 && r.Ns>0).ToArray();
                if (positive.Length==0)
                {
                    if (polls.All(r => r.Blocks==0)) none++;
                    else zero++;
                    continue;
                }
                if (positive.Length>1) repeated++;
                if (positive[0].Age==1) first++; else late++;
                if (!valid) recovered++;
                max = Math.Max(max,positive[0].Age);
            }
            var k = g.Key;
            summary.Add($"{k.Mode},{k.Brg},{k.Objects},{k.Camera},96,{next},{none},{zero},{repeated},{first},{late},{recovered},{max}");
        }
        File.WriteAllLines(Path.Combine(root,"gpu-lag-summary.csv"),summary);
        foreach (var line in summary) Console.WriteLine(line);
    }

    static string Summary(Frame[] frames, int expected)
    {
        double[] cpu = frames.Select(x=>x.Cpu).Order().ToArray();
        double[] gpu = frames.Where(x=>x.Gpu.HasValue).Select(x=>x.Gpu!.Value).Order().ToArray();
        double[] gc = frames.Select(x=>(double)x.Counts[0]).Order().ToArray();
        string totals = string.Join(",",Enumerable.Range(0,8).Select(i=>frames.Sum(x=>x.Counts[i]).ToString(Invariant)));
        int missingFrames = expected-cpu.Length, gpuMissing = cpu.Length-gpu.Length;
        // Distinguish absent rows from GPU queries missing on recorded CPU frames.
        return $"{cpu.Length},{missingFrames},{gpu.Length},{gpuMissing},{Stats(cpu)},{Stats(gpu)},{Stats(gc)},{totals},"
            + $"{Distribution(cpu)},{Percent(missingFrames,expected)},{Distribution(gpu)},{Percent(gpuMissing,cpu.Length)},"
            + string.Join(",",Enumerable.Range(8,4).Select(i=>frames.Length>0 && frames[0].Key.Brg
                ? Format(frames.Average(x=>x.Counts[i])) : ""));
    }

    static void WriteOrderMix(string path,List<string> stamps,string output)
    {
        var rows=File.ReadAllLines(path);
        var frames=stamps.Skip(1).Select(x=>x.Split(',')).Where(r=>r[3]=="translate").ToArray();
        if(frames.Length!=Rounds*Frames || rows.Length!=frames.Length+1 ||
            rows[0]!="round,frame,issuedFrame,sequence,variant,ordered,residents,sortTicks,hz,calls")
            throw new InvalidDataException("Incomplete upload comparison");
        var groups=new Dictionary<(int Variant,string Name),List<double>>();
        var matched=new double[3,Frames];
        for(int i=0;i<frames.Length;i++)
        {
            var s=frames[i];
            var data=rows[i+1].Split(',').Select(x=>long.Parse(x,Invariant)).ToArray();
            int round=i/Frames,f=i%Frames,variant=(round+f)%3;
            if(data.Length!=10 || data[0]!=round || data[1]!=f || data[2]!=long.Parse(s[9],Invariant) ||
                data[3]!=long.Parse(s[8],Invariant) || data[4]!=variant || data[5]!=(variant==0?0:data[6]) ||
                data[6]!=long.Parse(s[2],Invariant) || data[7]<=0 || data[8]<=0 || data[9]!=3 ||
                long.Parse(s[24],Invariant)!=48*data[6] || long.Parse(s[25],Invariant)!=0)
                throw new InvalidDataException("Mismatched upload sample "+i);
            double Ms(int j)=>double.Parse(s[j],Invariant);
            double order=1000d*data[7]/data[8];
            if(order+Ms(21)>Ms(20)+1e-7) throw new InvalidDataException("Overlapping upload measurements");
            void Add(string key,double v)
            {
                if(!groups.TryGetValue((variant,key),out var values)) groups[(variant,key)]=values=new();
                values.Add(v);
            }
            Add("cpu",Ms(10));
            if(s[11]!="") Add("gpu",Ms(11));
            Add("calculate",Ms(18));
            Add("gather",Ms(19));
            Add("upload",Ms(20));
            Add("order",order);
            Add("rangeAndBookkeeping",Math.Max(0,Ms(20)-Ms(21)-order));
            Add("setData",Ms(21));
            matched[variant,f]=Ms(20);
        }
        var result=new List<string>{"variant,metric,samples,medianMs,p95Ms,minMs,meanMs,p90Ms,p99Ms,maxMs"};
        string[] labels=["sort","ordered","single"];
        for(int i=0;i<3;i++)
        {
            groups.TryAdd((i,"gpu"),new());
            groups[(i,"savedVsSort")]=Enumerable.Range(0,Frames).Select(f=>matched[0,f]-matched[i,f]).ToList();
        }
        foreach(var (key,values) in groups.OrderBy(x=>x.Key.Variant))
        {
            var sorted=values.Order().ToArray();
            result.Add($"{labels[key.Variant]},{key.Name},{sorted.Length},{Stats(sorted)},{Distribution(sorted)}");
        }
        File.WriteAllLines(Path.ChangeExtension(output,".order-mix.csv"),result);
        var html=new System.Text.StringBuilder("""
<!doctype html><html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>LargeWorld 転送準備の比較</title>
<style>body{font:16px/1.7 system-ui,sans-serif;background:#f5f8fa;color:#173047;max-width:960px;margin:3em auto;padding:0 1em}
section{overflow:auto}table{width:100%;border-collapse:collapse;background:white}th,td{padding:.6em;text-align:right;white-space:nowrap;border-bottom:1px solid #d7e3ea}th:first-child,td:first-child{text-align:left}td.bar{background:linear-gradient(90deg,#b7eade var(--width),transparent var(--width))}</style>
<h1>LargeWorld　転送準備の比較</h1>
<p>同じ起動中に 3 方式を交替し、カメラの平行移動 80 地点を各方式で 1 回ずつ描画しました。単位は ms です。各表の棒はその表の最大中央値を基準にしています。</p>
<p>転送区間には順序の確認、範囲の処理、SetData を含みます。短縮量は地点ごとに従来の転送時間との差を取ってから集計しています。GPU の欠測値は集計から外します。</p>
""");
        html.Append($"<p>試行 {System.Net.WebUtility.HtmlEncode(frames[0][0])}　{long.Parse(frames[0][2],Invariant):N0} 件　1 フレーム {long.Parse(frames[0][24],Invariant):N0} B・3 回</p>");
        string[] methods=["毎回並べ替え","昇順を確認","昇順と連続性を確認して一括転送"];
        foreach(var (metric,title) in new[]{("upload","転送区間"),("savedVsSort","従来からの転送時間短縮量"),
            ("order","並べ替え・順序の確認"),("rangeAndBookkeeping","範囲の処理など"),("setData","SetData"),
            ("calculate","座標計算と完了待ち"),("cpu","Camera.Render"),("gpu","GPU マーカー")})
        {
            html.Append($"<h2>{title}</h2><section><table><tr><th>方式</th><th>件数</th><th>中央値</th><th>p95</th><th>p99</th><th>最小</th><th>最大</th></tr>");
            var series=Enumerable.Range(0,3).Select(i=>groups[(i,metric)].Order().ToArray()).ToArray();
            double max=series.Max(a=>a.Length==0?0:double.Parse(Quantile(a,.5),Invariant));
            for(int i=0;i<3;i++)
            {
                var sorted=series[i];
                html.Append($"<tr><td>{methods[i]}</td><td>{sorted.Length}</td>");
                if(sorted.Length==0) html.Append("<td colspan='5'>欠測</td>");
                else
                {
                    double Q(double p)=>double.Parse(Quantile(sorted,p),Invariant);
                    double width=max>0?Math.Clamp(100*Q(.5)/max,0,100):0;
                    html.Append(FormattableString.Invariant($"<td class='bar' style='--width:{width:F2}%'>{Q(.5):F3}</td><td>{Q(.95):F3}</td><td>{Q(.99):F3}</td><td>{sorted[0]:F3}</td><td>{sorted[^1]:F3}</td>"));
                }
                html.Append("</tr>");
            }
            html.Append("</table></section>");
        }
        File.WriteAllText(Path.ChangeExtension(output,".order-mix.html"),html.Append("</html>").ToString());
    }

    // Per-worker timings are sampled, while sorting and upload times span a full frame.
    static void WriteCpuParts(string file,List<string> stamps,string output)
    {
        var lines=File.ReadAllLines(file);
        if(lines.Length!=stamps.Count || lines[0]!="motion,round,frame,sequence,residents,samples,subtract,encode,store,basis,eye,sort,hz")
            throw new InvalidDataException("Incomplete CPU samples");
        var values=new Dictionary<string,List<double>>();
        int frames=0;
        long count=0;
        for(int i=1;i<lines.Length;i++)
        {
            var p=lines[i].Split(',');
            var s=stamps[i].Split(',');
            if(p.Length!=13 || p[0]!=s[3] || p[1]!=s[4] || p[2]!=s[5] || p[3]!=s[8])
                throw new InvalidDataException($"CPU sample frame mismatch at {i}");
            var ticks=p.Skip(4).Select(x=>long.Parse(x,Invariant)).ToArray();
            if(ticks.Any(x=>x<0) || ticks[8]==0) throw new InvalidDataException("Invalid CPU ticks");
            if(p[0]!="translate")
            {
                if(ticks.Take(8).Any(x=>x!=0)) throw new InvalidDataException("Unexpected relative work "+p[0]);
                continue;
            }
            long n=ticks[1];
            if(p[4]!=s[2] || n==0 || n<ticks[0]/128 || n>(ticks[0]+127)/128)
                throw new InvalidDataException("Incorrect CPU sample count");
            double ms=1000d/ticks[8];
            void Add(string key,double v)
            {
                if(!values.TryGetValue(key,out var entries)) values[key]=entries=new();
                entries.Add(v);
            }
            string[] names=["subtract","encode","store","basis","eye"];
            for(int j=0;j<names.Length;j++) Add(names[j]+"NsPerSample",ticks[j+2]*ms*1e6/n);
            double prep=double.Parse(s[20],Invariant)-double.Parse(s[21],Invariant);
            double sort=ticks[7]*ms;
            if(sort>prep+1e-7) throw new InvalidDataException("Sort exceeds upload preparation");
            Add("sortMs",sort);
            Add("rangeAndBookkeepingMs",Math.Max(0,prep-sort));
            Add("parallelMs",double.Parse(s[18],Invariant));
            Add("gatherMs",double.Parse(s[19],Invariant));
            Add("setDataMs",double.Parse(s[21],Invariant));
            frames++;
            count+=n;
        }
        if(frames==0) throw new InvalidDataException("No translation frames");
        var rows=new List<string>{"motion,frames,sampledResidents,metric,median,p95,min,mean,p90,p99,max"};
        foreach(var (name,entries) in values)
        {
            var sorted=entries.Order().ToArray();
            rows.Add($"translate,{frames},{count},{name},{Stats(sorted)},{Distribution(sorted)}");
        }
        File.WriteAllLines(Path.ChangeExtension(output,".cpu-parts.csv"),rows);
    }

    static string Format(double n) => n.ToString("G12",Invariant);
    static string Percent(int n, int total) => total==0 ? "" : Format(100.0*n/total);
    static string Stats(double[] sorted) => Quantile(sorted,.5)+","+Quantile(sorted,.95);
    static string Distribution(double[] sorted) => sorted.Length==0 ? ",,,," :
        string.Join(",",Format(sorted[0]),Format(sorted.Average()),Quantile(sorted,.9),Quantile(sorted,.99),Format(sorted[^1]));

    // Linear interpolation matches the D10 plate statistics.
    static string Quantile(double[] sorted, double p)
    {
        if (sorted.Length==0) return "";
        double position=(sorted.Length-1)*p;
        int i=(int)position;
        return Format(sorted[i]+(sorted[(int)Math.Ceiling(position)]-sorted[i])*(position-i));
    }
}
