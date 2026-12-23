using System.Globalization;
using System.Xml.Linq;

namespace Omni.Developer;

internal static class WorldCacheTiming
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private record Row(int Round,string Kernel,int Frame,int Age,int Blocks,long Ns,long Cpu,long Gc)
    {
        public bool Valid => Blocks==1 && Ns>0 && Age>0;
    }

    public static void Write(string output,IEnumerable<string> files)
    {
        var summary=new List<string>{"run,objects,kernel,round,samples,valid,missingPct,gpuMedianMs,gpuP95Ms,gpuP99Ms,gpuSdMs,issueMedianMs,issueP95Ms,issueP99Ms,issueGcBytes,fence"};
        var audit=new List<string>{"run,objects,kernel,round,issuedFrame,age,blocks,ns,valid,issueTicks,hz,issueGcBytes,frameWaitTicks"};
        var sync=new List<string>{"run,objects,round,frames,readbackMedianMs,readbackP95Ms,readbackP99Ms"};
        var runs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? device=null;
        foreach (string path in files)
        {
            string run=Path.GetFileNameWithoutExtension(path);
            void Check(bool ok,string why)
            {
                if (!ok) throw new InvalidDataException(run+" "+why);
            }
            Check(runs.Add(run) && !run.Contains(','),"duplicate or invalid name");
            var log=File.ReadAllLines(Path.ChangeExtension(path,".log"));
            string Argument(string key)
            {
                int i=Array.IndexOf(log,key);
                Check(i>=0 && i+1<log.Length,key);
                return log[i+1];
            }
            string current=log.Single(x=>x.StartsWith("Initialize engine version:"))+
                log.Single(x=>x.TrimStart().StartsWith("Renderer:"));
            device??=current;
            Check(current==device && log.Contains("-force-d3d12") &&
                log.Any(x=>x.TrimStart().StartsWith("Version:") && x.Contains("Direct3D 12")) &&
                Argument("-testResults").Replace('\\','/').EndsWith("/"+run+".xml",StringComparison.OrdinalIgnoreCase),"device or log");
            var root=XDocument.Load(path).Root!;
            var test=root.Descendants("test-case").Single(x=>(string?)x.Attribute("fullname")==
                "Omni.Logical.LogicalHierarchyLifetimeTests.MeasureWorldCache");
            Check((string?)root.Attribute("result")=="Passed" && (string?)test.Attribute("result")=="Passed","test failed");
            var lines=test.Element("output")!.Value.Split('\n',StringSplitOptions.TrimEntries);
            bool fence=log.Contains("-cacheWait");
            var ready=lines.Single(x=>x.StartsWith("WorldReady ")).Split(' ').Skip(1)
                .Select(x=>x.Split('=')).ToDictionary(x=>x[0],x=>x[1]);
            Check(int.Parse(ready["frames"],Inv)>=216 && int.Parse(ready["consecutive"],Inv)>=12 &&
                (ready.ContainsKey("fence") ? bool.Parse(ready["fence"]) : false)==fence,"warmup or fence mismatch");
            var waits=lines.Where(x=>x.StartsWith("WorldWait ")).Select(x=>x.Split(' '))
                .ToDictionary(x=>int.Parse(x[1],Inv),x=>x[2].Split(',').Select(v=>long.Parse(v,Inv)).ToArray());
            Check(waits.Count==(fence ? 3 : 0) && waits.All(p=>p.Key is >=0 and <=2 && p.Value.Length==48 &&
                p.Value.All(v=>v>=0)),"frame wait data");
            var header=lines.Single(x=>x.StartsWith("WorldTiming ")).Split(' ').Skip(1)
                .Select(x=>x.Split('=')).ToDictionary(x=>x[0],x=>long.Parse(x[1],Inv));
            long count=header["count"],hz=header["hz"];
            Check(count==long.Parse(Argument("-brgDirtyCount"),Inv) && count is >=95 and <=100000 && hz>0 &&
                header["rounds"]==3 && header["samples"]==48,"conditions");
            bool eye=log.Contains("-eyeTiming");
            var verified=lines.Where(x=>x.StartsWith("WorldEye ")).ToArray();
            Check(verified.SequenceEqual(Enumerable.Range(0,eye ? 3 : 0).Select(i=>$"WorldEye {i} {count}")),"eye verification");
            bool identity=log.Contains("-eyeIdentity");
            bool paired=log.Contains("-eyePair");
            Check(!(identity && paired) && (!(identity || paired) || eye),"eye mode");
            Check(lines.Where(x=>x.StartsWith("WorldPair ")).SequenceEqual(
                Enumerable.Range(0,paired ? 3 : 0).Select(i=>$"WorldPair {i} {count}")),"paired verification");
            bool sparse=log.Contains("-eyeLayout");
            string layout=sparse ? Argument("-eyeLayout") : "";
            Check(!sparse || (paired && layout is "diagonal" or "dense" or "mixed" or "grouped"),"layout mode");
            Check(lines.Where(x=>x.StartsWith("WorldLayout ")).SequenceEqual(
                sparse ? new[]{"WorldLayout "+layout} : Array.Empty<string>()),"layout mismatch");
            bool eight=log.Contains("-eyeEight");
            Check(!eight || sparse,"coefficient mode");
            Check(lines.Where(x=>x.StartsWith("WorldCoefficients ")).SequenceEqual(
                sparse ? new[]{eight ? "WorldCoefficients 3 8" : "WorldCoefficients 3 9"} : Array.Empty<string>()),
                "inverse coefficient count");
            string[] names=sparse ? new[]{"RelativeAndEye","RelativeAndSparse","RelativeFromWorld"}
                               : paired ? new[]{"RelativeAndEye","RelativeAndIdentity","RelativeFromWorld"}
                               : identity ? new[]{"EyeIdentity","RelativeAndIdentity","RelativeFromWorld"}
                               : eye ? new[]{"EyeFromRelative","RelativeAndEye","RelativeFromWorld"}
                               : new[]{"ComposeHierarchy","StoreWorld","RelativeFromWorld"};
            var rows=new List<Row>();
            foreach (var line in lines.Where(x=>x.StartsWith("WorldSample ")))
            {
                var f=line.Split(' ');
                Check(f.Length==9,"sample size");
                var r=new Row(int.Parse(f[1],Inv),f[2],int.Parse(f[3],Inv),int.Parse(f[4],Inv),int.Parse(f[5],Inv),
                    long.Parse(f[6],Inv),long.Parse(f[7],Inv),long.Parse(f[8],Inv));
                int i=rows.Count;
                Check(r.Kernel==names[i%3] && r.Round==i/144 && r.Frame>0 &&
                    (i==0 || (i%3==0 ? r.Frame>rows[^1].Frame : r.Frame==rows[^1].Frame)) &&
                    r.Gc>=0 && r.Cpu>=0 && r.Blocks>=0 &&
                    (r.Blocks==0 ? r.Age==0 && r.Ns==0 : r.Age>0 && (r.Blocks==1 ? r.Ns>=0 : r.Ns==-1)),"frame order or counters");
                rows.Add(r);
                string wait=fence && i%3==0 ? waits[r.Round][(i/3)%48].ToString(Inv) : "";
                audit.Add($"{run},{count},{r.Kernel},{r.Round},{r.Frame},{r.Age},{r.Blocks},{r.Ns},{r.Valid},{r.Cpu},{hz},{r.Gc},{wait}");
            }
            Check(rows.Count==432,"incomplete frames");
            static double Q(double[] a,double p)
            {
                if (a.Length==0) return double.NaN;
                double k=p*(a.Length-1);
                int i=(int)k;
                return a[i]+(a[(int)Math.Ceiling(k)]-a[i])*(k-i);
            }
            if (fence)
            {
                foreach (int round in new[]{-1,0,1,2})
                {
                    var ms=waits.Where(x=>round<0 || x.Key==round).SelectMany(x=>x.Value)
                        .Select(t=>t*1e3/hz).Order().ToArray();
                    string name=round<0 ? "all" : round.ToString(Inv);
                    sync.Add(FormattableString.Invariant($"{run},{count},{name},{ms.Length},{Q(ms,.5):G10},{Q(ms,.95):G10},{Q(ms,.99):G10}"));
                }
            }
            foreach (string kernel in names)
            foreach (int round in new[]{-1,0,1,2})
            {
                var group=rows.Where(x=>x.Kernel==kernel && (round<0 || x.Round==round)).ToArray();
                var gpu=group.Where(x=>x.Valid).Select(x=>x.Ns/1e6).Order().ToArray();
                var cpu=group.Select(x=>x.Cpu*1e3/hz).Order().ToArray();
                double mean=gpu.Length==0 ? double.NaN : gpu.Average();
                double sd=gpu.Length==0 ? double.NaN : Math.Sqrt(gpu.Average(x=>(x-mean)*(x-mean)));
                double[] stats={100.0*(group.Length-gpu.Length)/group.Length,Q(gpu,.5),Q(gpu,.95),Q(gpu,.99),sd,
                    Q(cpu,.5),Q(cpu,.95),Q(cpu,.99),group.Sum(x=>x.Gc)};
                summary.Add($"{run},{count},{kernel},{(round<0?"all":round.ToString(Inv))},{group.Length},{gpu.Length},"+
                    string.Join(",",stats.Select(x=>double.IsNaN(x)?"":x.ToString("G10",Inv)))+$",{fence}");
            }
        }
        string detail=Path.ChangeExtension(output,"frames.csv");
        string waitFile=Path.ChangeExtension(output,"wait.csv");
        if (!output.EndsWith(".csv",StringComparison.OrdinalIgnoreCase) || File.Exists(output) || File.Exists(detail) || File.Exists(waitFile))
            throw new IOException("New CSV path required");
        File.WriteAllLines(output,summary);
        File.WriteAllLines(detail,audit);
        File.WriteAllLines(waitFile,sync);
        Console.WriteLine($"{runs.Count} runs, {audit.Count-1} samples. {device}");
    }
}
