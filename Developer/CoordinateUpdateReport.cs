using System.Globalization;
using System.Xml.Linq;

namespace Omni.Developer;

// ProcessPendingChanges only. Camera.Render and GPU frame times belong to depth-timing.
internal static class CoordinateUpdateReport
{
    const string Test = "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests.UpdateResidentData_StaticChildrenTrackParentAndSparseWrites";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static void Write(string output, IEnumerable<string> inputs)
    {
        var rows = new List<string>
        {
            "run,objects,source,movedChildren,samples,medianMs,p95Ms,p99Ms,minMs,maxMs,meanMs,sdMs,mainGcBytes,uploadResidents,matrixChecks,flagChecks,radialChecks,residentBytes,setDataCalls,jobCompleteMeanMs"
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in inputs)
        {
            var run = Path.GetFileNameWithoutExtension(path);
            void Check(bool valid, string reason)
            {
                if (!valid) throw new InvalidDataException($"{run}: {reason}");
            }
            Check(seen.Add(run) && run.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'), "run id");
            var log = File.ReadAllLines(Path.ChangeExtension(path, ".log"));
            int index = Array.IndexOf(log, "-brgDirtyCount");
            int results = Array.IndexOf(log, "-testResults");
            Check(index >= 0 && index+1 < log.Length, "missing -brgDirtyCount");
            Check(log.Contains("-force-d3d12") &&
                  log.Any(s => s.TrimStart().StartsWith("Version:") && s.Contains("Direct3D 12")) &&
                  results >= 0 && results+1 < log.Length &&
                  log[results+1].Replace('\\','/').EndsWith("/"+run+".xml",StringComparison.OrdinalIgnoreCase),
                  "D3D12 log");
            int count = int.Parse(log[index+1], Inv);
            Check(count >= 4 && count <= 100000, "object count");
            var xml = XDocument.Load(path);
            Check((string?)xml.Root?.Attribute("result") == "Passed", "Unity test run did not pass");
            string testName = count == 100000
                ? "Omni.BatchRendering.Tests.RadialSceneBatchRendererServiceTests.MeasureLargeStaticChildren" : Test;
            var tests = xml.Descendants("test-case").Where(t => (string?)t.Attribute("fullname") == testName).ToArray();
            Check(tests.Length == 1 && (string?)tests[0].Attribute("result") == "Passed", "missing, failed or duplicate test");
            var test = tests[0];
            string[] lines = test.Element("output")!.Value.Split('\n', StringSplitOptions.TrimEntries);
            Dictionary<int,Dictionary<string,string>> Blocks(string prefix) =>
                lines.Where(s => s.StartsWith(prefix+" ", StringComparison.Ordinal))
                     .Select(s => s.Split(' ',StringSplitOptions.RemoveEmptyEntries).Skip(1)
                         .Select(token => token.Split('=',2)).ToDictionary(a => a[0],a => a[1]))
                     .ToDictionary(block => int.Parse(block["moved"],Inv));
            var times = Blocks("DirtyStudy");
            var work = Blocks("DirtyWork");
            Check(times.Count == 5 && work.Count is 0 or 5, "incomplete conditions");
            foreach (int moved in new[]{0,1,count/4,count,-1})
            {
                var timing = times[moved];
                long hz = long.Parse(timing["hz"],Inv);
                var ticks = timing["ticks"].Split(',').Select(t => long.Parse(t,Inv)).ToArray();
                int n = ticks.Length;
                Check(n == 64 && hz>0 && ticks.All(t => t > 0) && int.Parse(timing["n"],Inv) == count, "samples");
                var ms = ticks.Select(t => t*1000.0/hz).Order().ToArray();
                double mean = ms.Average();
                double Q(double p)
                {
                    double k = p*(n-1);
                    int i = (int)k;
                    return ms[i]+(ms[i+1]-ms[i])*(k-i);
                }
                double Avg(Dictionary<string,string> block,string field)
                {
                    long value = long.Parse(block[field],Inv);
                    Check(value >= 0, field);
                    return (double)value/n;
                }
                string source = moved < 0 ? "parent" : moved == 0 ? "still" : "children";
                double uploads = Avg(timing,"uploads");
                Check(uploads == (moved < 0 ? count : moved), "GPU update count");
                var values = new List<double> { Q(.5), Q(.95), Q(.99), ms[0], ms[^1], mean,
                    Math.Sqrt(ms.Average(x => (x-mean)*(x-mean))), Avg(timing,"gc"), uploads };
                if (work.Count != 0)
                {
                    var w = work[moved];
                    Check(int.Parse(w["n"],Inv) == count && int.Parse(w["rounds"],Inv) == n,"counter mismatch");
                    foreach (string key in new[]{"matrices","flags","radial","bytes","calls"})
                        values.Add(Avg(w,key));
                    values.Add(Avg(w,"complete")*1000/hz);
                }
                string line = $"{run},{count},{source},{Math.Max(0,moved)},{n}," +
                    string.Join(",", values.Select(v => v.ToString("G12",Inv)));
                rows.Add(work.Count == 0 ? line+",,,,,," : line);
            }
        }
        CheckDestination(output);
        File.WriteAllLines(output,rows);
        Console.WriteLine($"{seen.Count} runs, {rows.Count-1} conditions: {output}");
    }

    static void CheckDestination(string path)
    {
        if (!string.Equals(Path.GetExtension(path),".csv",StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("CSV output required");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
    }
}
