using System.Text.Json;
using System.Text.RegularExpressions;
using Omni.Verification;
using static Omni.Verification.DepthDistribution;

namespace Omni.Developer;

internal static partial class DepthTheoryChart
{
    // Read only the literal data tables. The check never runs the page's JavaScript.
    public static void VerifyPlatePage(string evidenceRoot, string reachRoot, string htmlPath, string? exportFile=null)
    {
        string html = File.ReadAllText(htmlPath);
        static void Require(bool ok, string description)
        {
            if (!ok) throw new InvalidDataException(description);
        }

        JsonDocument Table(string name)
        {
            string prefix = "const " + name + " = ";
            int pos = html.IndexOf(prefix, StringComparison.Ordinal);
            Require(pos >= 0 && pos == html.LastIndexOf(prefix, StringComparison.Ordinal), $"Missing/duplicate table: {name}");
            pos += prefix.Length;
            int end = html.IndexOf(';',pos);
            Require(end > pos, "Unterminated " + name);
            return JsonDocument.Parse(html[pos..end], new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true
            });
        }

        using var bounds = Table("observations");
        using var errors = Table("errorSamples");
        using var extra = Table("thresholdStudies");
        using var standard = Table("standardAt50km");
        using var reach = Table("reachRuns");
        using var reachIds = Table("reachIds");
        int reaches = DepthReachReport.VerifyPageReach(reachRoot,
            reachIds.RootElement.EnumerateArray().Select(x=>x.GetString()??"").ToArray(),reach.RootElement);
        Require(standard.RootElement.GetArrayLength()==2, "Wrong standard measurement selection");
        using var intervals = Table("intervals");
        Require(intervals.RootElement.EnumerateArray().Select(x=>x.GetInt32()).SequenceEqual(new[]{Intervals16,Intervals24,Codes}),
            "Wrong H2 interval counts");
        double[] distances = { 50000d, 149597870700d, Ly, .8 * Limit };
        Require(bounds.RootElement.GetArrayLength()==distances.Length && errors.RootElement.GetArrayLength()==distances.Length
            && extra.RootElement.GetArrayLength()==3, "Wrong number of measurement selections");
        int[] methods = {7,4,5}; // D16, D24, D32 in the page's column order.
        string root = Path.GetFullPath(evidenceRoot);
        var verified = new Dictionary<string,(List<Observation> Measured,List<Scan> Scans)>();
        var grids = new HashSet<string>();
        Scan Resolve(string? id, double distance, bool phase, bool brg, int bit, int level,
            double lower, double upper)
        {
            if (id is null || !Regex.IsMatch(id,@"\A[0-9]{8}-[0-9]{6}-[0-9]{3}\z"))
                throw new InvalidDataException("Invalid Run ID");
            // At the largest distance, earlier E25 runs and the all-format diagnostic
            // have identical device headers. Only this pair anchors the D32 ray fix.
            if (phase && distance==distances[3] && level==0)
                Require(id==(brg?"20261221-102010-606":"20261221-101033-936"),
                    "Wrong upper-range ray study: "+id);
            string folder = Path.Combine(root,id);
            string metric = DepthErrorMetric.Name(Levels[level]);
            if (!phase && distance != distances[0])
            {
                var grid = Path.Combine(folder,"grid");
                if (grids.Add(grid)) VerifyGridFrames(grid);
                folder = Directory.GetDirectories(grid).Single(d=>double.Parse(Path.GetFileName(d), Inv)==distance);
            }
            else if (!phase && level!=0) folder = Path.Combine(folder,metric);
            string path = Path.Combine(folder,phase ? "phase-scan.csv" : "scan.csv");
            if (!verified.TryGetValue(path,out var run))
            {
                var header = File.ReadLines(Path.Combine(folder,"device.txt")).First();
                Require(header == $"6000.6.12f1 Direct3D12 NVIDIA GeForce RTX 4060 Ti H2=True BRG={brg} timing=False metric={metric}-v2-six",
                    "Device, path or criterion differs from the published study: " + folder);
                run = (new(),new());
                if (phase) ReadPhase(path,run.Measured,run.Scans);
                else Read(path,run.Measured,run.Scans);
                verified.Add(path,run);
            }
            string context = $"{id} {distance:R} {metric} {Methods[methods[bit]]}";
            var row = run.Measured.SingleOrDefault(v=>v.Method==methods[bit] && v.Brg==brg && v.Phase==phase &&
                v.Metric==metric && v.Distance==distance);
            Require(row is { State:"Bracketed", Shader:"Lit", ViewScale:1 } && row.NearM==CameraNear &&
                row.FarM==Limit && row.Low==lower && row.High==upper, "Mismatched measurement or interval: " + context);
            if (bit==0 && level==0 && !brg && distance==50000)
            {
                var cells = standard.RootElement[phase ? 0 : 1];
                Require(cells.GetArrayLength()==3, "Incomplete standard formats");
                foreach (var (mode,index) in new[]{("standard16",0),("standard24",1),("standard",2)})
                {
                    var reference = run.Measured.Single(v=>!v.Brg && v.Mode==mode && v.Phase==phase &&
                        v.Distance==distance && v.Metric==metric);
                    var cell = cells[index];
                    bool valid = reference.State switch {
                        "Bracketed" => cell.ValueKind==JsonValueKind.Array && cell.GetArrayLength()==2 &&
                            cell[0].GetDouble()==reference.Low && cell[1].GetDouble()==reference.High,
                        "FloatInputLimit" or "ClearCodeLimit" => cell.ValueKind==JsonValueKind.String && cell.GetString()==reference.State,
                        _ => false
                    };
                    Require(valid,"Wrong standard gap or limit: "+mode+" "+id);
                }
            }
            var scan = run.Scans.Single(s=>s.Method==methods[bit] && s.Brg==brg && s.Phase==phase &&
                s.Metric==metric && s.Distance==distance);
            Require(scan.Points.Any(p=>p.Gap==lower && p.Error>Levels[level]) &&
                scan.Points.Any(p=>p.Gap==upper && p.Error<=Levels[level]), "Unobserved boundary: " + context);
            return scan;
        }

        var readings=new List<Dictionary<string,List<double[][]>>>();
        int points = 0, series = 0, comparisons = 0;
        for (int i=0;i<distances.Length;i++)
        {
            var point = bounds.RootElement[i];
            readings.Add(new());
            Require(point.GetProperty("d").GetDouble()==distances[i],"Wrong distance order");
            foreach (bool phase in new[]{true,false})
            foreach (bool brg in new[]{false,true})
            {
                string field = (phase ? "phase" : "fixed") + (brg ? "Brg" : "Renderer");
                var rows = point.GetProperty(field);
                var samples = errors.RootElement[i].GetProperty(field);
                var byBit = readings[i][field]=new();
                Require(rows.GetArrayLength()==4 && samples.GetArrayLength()==3,"Incomplete method list");
                for (int bit=0;bit<methods.Length;bit++)
                {
                    var pair = rows[bit+1];
                    Require(pair.GetArrayLength()==2,"Bad E25 pair");
                    var scan = Resolve(rows[0].GetString(),distances[i],phase,brg,bit,0,pair[0].GetDouble(),pair[1].GetDouble());
                    var recorded = samples[bit];
                    var observed=new double[scan.Points.Length][];
                    byBit.Add(observed);
                    if (exportFile==null)
                        Require(recorded.GetArrayLength()==scan.Points.Length, "Missing/extra point in " + scan.Source);
                    for (int j=0;j<scan.Points.Length;j++)
                    {
                        var actual = scan.Points[j];
                        // The colour outcomes are measured separately from the depth comparison.
                        double[] row = [actual.Gap,actual.Error,actual.Front,actual.Back,actual.Ordered,actual.Ties,actual.Reversed];
                        observed[j]=row;
                        Require(Math.Abs((actual.Front+actual.Back)/2-actual.Error)<1e-12 &&
                            Math.Abs(actual.Ordered+actual.Ties+actual.Reversed-1)<1e-12,"Inconsistent sample "+scan.Source);
                        if (exportFile==null)
                            Require(recorded[j].EnumerateArray().Select(v=>v.GetDouble()).SequenceEqual(row),
                                $"Sample mismatch {scan.Source} {field} {bit} #{j}");
                        points++;
                    }
                    series++;
                }
            }
        }
        for (int i=0;i<3;i++)
        {
            var block = extra.RootElement[i];
            bool phase = i==0, brg = i!=1;
            double d = distances[phase?1:0];
            var runs = block.GetProperty("runs");
            var observations = block.GetProperty("points");
            Require(block.GetProperty("d").GetDouble()==d && runs.GetArrayLength()==(phase?3:1)
                && observations.GetArrayLength()==methods.Length, "Wrong threshold selection");
            string source = phase ? "phaseBrg" : brg ? "fixedBrg" : "fixedRenderer";
            Require(runs[0].GetString()==bounds.RootElement[phase?1:0].GetProperty(source)[0].GetString(),
                "E25 Run ID differs between tables");
            for (int bit=0;bit<methods.Length;bit++)
            {
                Require(observations[bit].GetArrayLength()==Levels.Length,"Missing/extra threshold");
                for (int level=0;level<Levels.Length;level++)
                {
                    var r = observations[bit][level];
                    Require(r.GetArrayLength()==4,"Expected two gap/error pairs");
                    var scan = Resolve(runs[phase?level:0].GetString(),d,phase,brg,bit,level,r[0].GetDouble(),r[2].GetDouble());
                    foreach (int index in new[]{0,2})
                        Require(scan.Points.Any(p=>p.Gap==r[index].GetDouble() && p.Error==r[index+1].GetDouble()),
                            $"Threshold rate mismatch {scan.Source} {bit} {level}");
                    comparisons++;
                }
            }
        }
        if (exportFile!=null)
        {
            using var output=new FileStream(exportFile,FileMode.CreateNew,FileAccess.Write);
            JsonSerializer.Serialize(output,readings);
        }
        Console.WriteLine($"{(exportFile==null?"Verified":"Exported from")} {verified.Count} scans, {series} H2 E25 series, {points} points, {comparisons} threshold intervals, 6 standard cells and {reaches} reach series.");
    }
}
