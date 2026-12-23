using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Omni.Verification;
using System.Text;

namespace Omni.Developer;

/// <summary>ネットワークに接続せず、専用プロファイルの Edge で単一の WebProbe を検証する。</summary>
internal static class H2WebBrowser
{
    internal static int Run(string build, string evidence, bool timing=false, bool brg=false, bool passes=false)
    {
        build = Path.GetFullPath(build);
        evidence = Path.GetFullPath(evidence);
        string edge = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Microsoft", "Edge", "Application", "msedge.exe");
        if (!File.Exists(edge)) throw new FileNotFoundException("Microsoft Edge", edge);
        if (Directory.Exists(evidence)) throw new IOException("Use a new evidence folder.");
        Directory.CreateDirectory(evidence);
        var page = Path.Combine(evidence, "probe.html");
        var startup = Path.Combine(evidence, "startup.log");
        bool large = File.Exists(Path.Combine(build, "Build", "WebLarge.loader.js"));
        PreparePage(Path.Combine(build, "Build"), page, large ? "WebLarge" : "WebGPU", timing, passes);
        var start = new ProcessStartInfo(edge)
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardError = true
        };
        foreach (var arg in new[] { "--headless", "--no-first-run", "--no-default-browser-check", "--disable-background-mode",
                     "--enable-logging", "--log-file=" + startup,
                     "--disable-extensions", "--disable-background-networking", "--disable-sync", "--disable-component-update",
                     "--user-data-dir=" + Path.Combine(evidence, "edge-profile"), new Uri(page).AbsoluteUri })
            start.ArgumentList.Add(arg);
        using var browser = Process.Start(start) ?? throw new InvalidOperationException("Edge did not start.");
        var errors = browser.StandardError.ReadToEndAsync();
        var elapsed = Stopwatch.StartNew();
        string log = "";
        try
        {
            while (elapsed.Elapsed < TimeSpan.FromMinutes(4))
            {
                // The Edge launcher can return success before the browser starts rendering.
                Thread.Sleep(250);
                if (File.Exists(startup))
                {
                    using var input = new StreamReader(new FileStream(startup, FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete));
                    log = string.Join('\n', input.ReadToEnd().Split('\n')
                        .Where(line => line.Contains("H2_WEB_") || line.Contains("H2_ADAPTER") ||
                                       line.Contains("H2_FATAL") || line.Contains("H2_PAGE")));
                }
                if (log.Contains("H2_WEB_COMPLETE") || log.Contains("H2_FATAL") || log.Contains("H2_WEB_LW_INVALID") ||
                    (browser.HasExited && browser.ExitCode != 0)) break;
            }
        }
        finally
        {
            File.WriteAllText(Path.Combine(evidence, "probe.log"), log);
            // The page closes its own window after publishing. Never target an existing Edge session.
            if (!browser.WaitForExit(10000))
            {
                browser.Kill(entireProcessTree: true);
                browser.WaitForExit();
            }
            File.WriteAllText(Path.Combine(evidence, "edge.log"), errors.GetAwaiter().GetResult());
        }
        if (!timing && !brg) Console.WriteLine(log);
        else Console.WriteLine($"WebGPU evidence: {evidence}");
        if (!Verify(log) || large && !VerifyLargeWorld(log)) return 1;
        if (brg && (!large || !VerifyBrg(log))) return 1;
        if (timing) WebCameraTiming.Write(Path.Combine(evidence,"probe.log"),evidence,passes);
        return 0;
    }

    internal static bool VerifyBrg(string log)
    {
        const string marker="H2_WEB_BRG_DRAW ";
        int view=0, draws=0, pending=0, generation=-1, sequence=-1;
        int ready=0, timed=0;
        string? camera=null, format=null;
        foreach (string line in log.Split('\n'))
        {
            int at=line.IndexOf(marker,StringComparison.Ordinal);
            if (at>=0)
            {
                var f=line[(at+marker.Length)..].Trim().Split(',');
                if (f.Length!=10 || f[0]!=(format??=f[0]) || f[1]!=view.ToString(CultureInfo.InvariantCulture) ||
                    string.IsNullOrWhiteSpace(f[2]) || f[2]!=(camera??=f[2]) || f[9]!="True") return false;
                int I(int i)=>int.Parse(f[i],CultureInfo.InvariantCulture);
                int gen=I(3), before=I(4), after=I(5);
                if (gen<1 || gen<generation || before<0 || after<=before || gen==generation && before<sequence ||
                    I(6)!=(view<2 ? 2 : 4) || I(7)!=(view<2 ? 1 : 2) || I(8)!=2) return false;
                generation=gen;
                sequence=after;
                view=(view+1)%4;
                draws++;
                pending++;
            }
            if (line.Contains("H2_WEB_BRG_READY "))
            {
                if (view!=0 || pending!=4 || format==null || !line.TrimEnd().EndsWith("READY "+format,StringComparison.Ordinal))
                    return false;
                ready++;
                pending=0;
                format=null;
            }
            if (line.Contains("H2_WEB_BRG_TIME "))
            {
                var t=line.Split("H2_WEB_BRG_TIME ")[1].Trim().Split(',');
                if (t.Length!=12 || ready!=timed/9+1 || t[3]!=camera || int.Parse(t[4])!=generation ||
                    int.Parse(t[5])<sequence || int.Parse(t[6])-int.Parse(t[5])!=80 ||
                    t.Skip(7).Any(v=>!long.TryParse(v,out long count) || count<0)) return false;
                sequence=int.Parse(t[6]);
                timed++;
            }
            if (line.Contains("H2_WEB_PHASE_POINT d") || line.Contains("H2_WEB_REACH_POINT d"))
            {
                string expected=format switch
                {
                    "D16_UNorm"=>"d16",
                    "D24_UNorm_S8_UInt"=>"d24",
                    "D32_SFloat_S8_UInt"=>"d32",
                    _=>throw new InvalidDataException("Missing BRG format for point")
                };
                if (view!=0 || pending!=4 || !line.Contains("_POINT "+expected+",")) return false;
                format=null;
                pending=0;
            }
            if (line.Contains("H2_WEB_LW_CONTROL radial=True") || line.Contains("H2_WEB_LW_SAMPLE radial=True"))
            {
                if (view!=0 || pending!=4 || format==null || !line.Contains("requested="+format+" ")) return false;
                format=null;
                pending=0;
            }
        }
        if (view!=0 || draws==0 || format!=null || (log.Contains("H2_WEB_TIME_BATCH ") ?
            ready!=3 || timed!=27 : ready!=0 || timed!=0)) return false;
        if (log.Contains("H2_WEB_PHASE_GRID "))
        {
            var grid=log.Split('\n').Single(l=>l.Contains("H2_WEB_PHASE_GRID "));
            var mode=grid.Split("H2_WEB_PHASE_GRID ")[1].Split(',')[0];
            if (!mode.StartsWith("d") || !VerifyPhase(log,mode)) return false;
        }
        if (log.Contains("H2_WEB_REACH_CONFIG ") && !VerifyReach(log,"h2",false)) return false;
        Console.WriteLine($"Verified {draws} BRG draws for camera {camera}, last generation {generation}.");
        return true;
    }

    internal static bool VerifyReach(string log, string group, bool print=true)
    {
        if (group is not ("standard" or "h2")) return false;
        const string prefix="H2_WEB_REACH_";
        var rows=log.Split('\n').Where(l=>l.Contains(prefix))
            .Select(l=>l[(l.IndexOf(prefix,StringComparison.Ordinal)+prefix.Length)..].Trim().Split(',')).ToArray();
        int cursor=0;
        static double Number(string s) => double.Parse(s,NumberStyles.Float,CultureInfo.InvariantCulture);
        static int Integer(string s) => int.Parse(s,CultureInfo.InvariantCulture);
        static bool Same(double a,double b) => double.IsNaN(a) ? double.IsNaN(b) :
            double.IsFinite(b) && Math.Abs(a-b)<=1e-12*Math.Abs(a);
        var report=new StringBuilder("mode,gapM,passM,failM,state,samples,laterPasses,minOverlap,maxOverlap,passActualGapM,failActualGapM,passError,failError\n");
        bool standard=group=="standard";
        foreach (string mode in standard ? new[]{"standard","standard24","standard16"} : new[]{"d32","d24","d16"})
        {
            if (cursor>=rows.Length) return false;
            var config=rows[cursor++];
            if (config.Length!=5 || config[0]!="CONFIG "+mode) return false;
            double near=Number(config[1]), far=Number(config[2]), logStep=Number(config[3]), offset=Number(config[4]);
            if (near!=(double).1f || far!=(standard ? 100000d : 3.961408125713217E28) ||
                (float)offset!=Math.Abs(-26585.47f/5240.778f)) return false;
            if (!standard)
            {
                double intervals=mode=="d32" ? 1056964608 : mode=="d24" ? 16777214 : 65534;
                if (!(Math.Abs(logStep/Math.Log2(far/near)*intervals-1)<1e-6)) return false;
            }
            foreach (double gap in WebReachSearch.Gaps)
            {
                var search=new WebReachSearch(mode,gap,near,far,logStep,offset);
                var measurements=new Dictionary<double,(double actual,double error)>();
                int first=cursor, min=int.MaxValue, max=0;
                while (!search.Finished)
                {
                    if (cursor>=rows.Length) return false;
                    var p=rows[cursor++];
                    if (p.Length!=11 || p[0]!="POINT "+mode || Number(p[1])!=gap ||
                        !Same(search.Distance,Number(p[3]))) return false;
                    int n=Integer(p[4]), a=Integer(p[5]), b=Integer(p[6]);
                    double actual=Number(p[2]), distance=search.Distance;
                    search.Observe(actual,n,a,b,Integer(p[7]));
                    if (!Same(search.Pass,Number(p[8])) || !Same(search.Fail,Number(p[9])) ||
                        p[10]!=search.State || search.State=="IterationLimit") return false;
                    min=Math.Min(min,n);
                    max=Math.Max(max,n);
                    if (n>=100 && actual>0 && search.State!="TheoreticalClearLimit")
                        measurements[distance]=(actual,DepthErrorMetric.Average(n,a,b));
                }
                int later=measurements.Count(m=>m.Key>search.Fail && m.Value.error<=DepthErrorMetric.Primary);
                var pass=measurements.GetValueOrDefault(search.Pass,(double.NaN,double.NaN));
                var fail=measurements.GetValueOrDefault(search.Fail,(double.NaN,double.NaN));
                if (double.IsFinite(search.Pass) && !(pass.Item2<=DepthErrorMetric.Primary) ||
                    double.IsFinite(search.Fail) && !(fail.Item2>DepthErrorMetric.Primary) ||
                    search.State=="LocalBracket" && later>0 || search.State=="NonMonotonic" && later==0) return false;
                report.AppendLine(FormattableString.Invariant($"{mode},{gap:R},{search.Pass:R},{search.Fail:R},{search.State},{cursor-first},{later},{min},{max},{pass.Item1:R},{fail.Item1:R},{pass.Item2:R},{fail.Item2:R}"));
            }
        }
        if (cursor!=rows.Length) return false;
        if (print) Console.Write(report);
        return true;
    }

    internal static bool VerifyPhase(string log, string expected)
    {
        // H2_WEB_PHASE_D16 belongs to the independent depth-code probe.
        var rows=log.Split('\n').Where(l=>l.Contains("H2_WEB_PHASE_") && !l.Contains("H2_WEB_PHASE_D16 "))
            .Select(l=>l[(l.IndexOf("H2_WEB_PHASE_",StringComparison.Ordinal)+13)..].Trim()).ToArray();
        if (rows.Length==0 || !rows[0].StartsWith("GRID ")) return false;
        var grid=DepthPhaseGrid.Parse(rows[0][5..]);
        if (grid.Mode!=expected || grid.Distance!=50000) return false;
        if (grid.State!="Ready")
        {
            if (grid.Mode!="standard16" || grid.State!="ClearCodeLimit" || rows.Length!=1) return false;
            Console.WriteLine(grid.Record());
            return true;
        }

        var replay=new DepthPhaseReplay();
        const int count=DepthPhaseGrid.Count;
        var errors=new double[count];
        var weights=new int[count];
        var reference=new (double,double,double,double)[count];
        var report=new StringBuilder("mode,step,gapM,mean,weighted,median,best,worst,p90,p95,p99,variance,lowM,highM,state,ordered,orderDependent,reversed,uniformColorChange\n");
        int cursor=1;
        static double Number(string s) => double.Parse(s,CultureInfo.InvariantCulture);
        static int Integer(string s) => int.Parse(s,CultureInfo.InvariantCulture);
        for (int step=0;step<32 && !replay.Finished;step++)
        {
            var inputs=new HashSet<(double,double,double,double)>();
            double ordered=0, dependent=0, reversed=0;
            bool solid=true;
            int changes=0;
            (bool a,bool b) previous=default;
            for (int i=0;i<count;i++)
            {
                if (cursor>=rows.Length) return false;
                var p=rows[cursor++].Split(',');
                if (p.Length!=12 || p[0]!="POINT "+expected || Integer(p[1])!=step || Integer(p[2])!=i ||
                    (float)Number(p[3])!=grid.Offset[i] || !p.Skip(4).Take(4).All(v=>double.IsFinite(Number(v)))) return false;
                var input=(Number(p[4]),Number(p[5]),Number(p[6]),Number(p[7]));
                if (!inputs.Add(input) || step!=0 && reference[i]!=input) return false;
                if (step==0) reference[i]=input;
                int n=Integer(p[8]), a=Integer(p[9]), b=Integer(p[10]), reverse=Integer(p[11]);
                if (n<100 || n>1280*720 || a<0 || a>n || b<0 || b>n ||
                    reverse<Math.Max(0,a+b-n) || reverse>Math.Min(a,b) ||
                    step==0 && (a!=n || b!=0)) return false;
                errors[i]=DepthErrorMetric.Average(n,a,b);
                weights[i]=n;
                ordered+=(double)(n-a-b+reverse)/n;
                dependent+=(double)(a+b-2*reverse)/n;
                reversed+=(double)reverse/n;
                // Counts alone cannot reconstruct per-pixel changes in mixed images.
                solid &= (a==0 || a==n) && (b==0 || b==n);
                if (i>0) changes+=(previous.a!=(a==n) ? 1 : 0)+(previous.b!=(b==n) ? 1 : 0);
                previous=(a==n,b==n);
            }
            if (cursor>=rows.Length) return false;
            var f=rows[cursor++].Split(',');
            if (f.Length!=15 || f[0]!="SCAN "+expected || Integer(f[1])!=step) return false;
            var s=DepthPhaseSummary.Calculate(errors,weights);
            var values=new[]{s.Mean,s.Weighted,s.Median,s.Best,s.Worst,s.P90,s.P95,s.P99,s.Variance};
            for (int v=0;v<values.Length;v++)
                if (!(Math.Abs(values[v]-Number(f[v+3]))<=1e-12)) return false;
            replay.Verify(step,Number(f[2]),s.Mean,Number(f[12]),Number(f[13]),f[14],
                expected.StartsWith("standard"),50000);
            var change=solid ? ((double)changes/(2*(count-1))).ToString("R",CultureInfo.InvariantCulture) : "NA";
            report.AppendLine(FormattableString.Invariant($"{string.Join(",",f)[5..]},{ordered/count:R},{dependent/count:R},{reversed/count:R},{change}"));
        }
        if (!replay.Finished || cursor!=rows.Length) return false;
        Console.Write(report);
        return true;
    }

    internal static bool VerifyLargeWorld(string log)
    {
        var lines = log.Split('\n');
        if (lines.Count(l => l.Contains("H2_WEB_LW_COMPLETE modes=6 passed=True")) != 1 ||
            log.Contains("H2_WEB_LW_INVALID") || log.Contains("H2_WEB_LW_UNAVAILABLE")) return false;
        var rows = lines.Where(l => l.Contains("H2_WEB_LW_RESULT ")).ToArray();
        var controls = lines.Where(l => l.Contains("H2_WEB_LW_CONTROL ")).ToArray();
        if (rows.Length != 6 || controls.Length != 6 || lines.Count(l=>l.Contains("H2_WEB_LW_E25 ")) != 6) return false;
        var sources = lines.Where(l => l.Contains("H2_WEB_LW_SOURCE ")).ToArray();
        if (sources.Length != 2 ||
            !sources[0].Contains("radial=False shader=Universal Render Pipeline/Lit passes=") ||
            !sources[1].Contains("radial=True shader=Omni/Radial/com.unity.render-pipelines.universal/Shaders/Lit passes=") ||
            sources.Any(s => !System.Text.RegularExpressions.Regex.IsMatch(s,
                @"passes=[1-9]\d* face=False gap=0\.05078125\b"))) return false;
        foreach (var radial in new[] { false, true })
        foreach (var (format, selected, tag) in new[] {
            ("D16_UNorm", "Depth_16", -3), ("D24_UNorm_S8_UInt", "Depth_24_Stencil_8", -1),
            ("D32_SFloat_S8_UInt", "Depth_32_Stencil_8", -2) })
        {
            string key = $"H2_WEB_LW_RESULT radial={radial} requested={format} selected={selected} target={format} active={format} tag={(radial ? tag : 0)} ";
            var matches = rows.Where(l => l.Contains(key)).ToArray();
            if (matches.Length != 1) return false;
            var m = System.Text.RegularExpressions.Regex.Match(matches[0],
                @"overlap=(\d+) wrongA=(\d+) wrongB=(\d+) passed=True\b");
            if (!m.Success || !int.TryParse(m.Groups[1].Value,out int area) || area < 100 || area > 1280*720 ||
                !int.TryParse(m.Groups[2].Value,out int a) || a > area ||
                !int.TryParse(m.Groups[3].Value,out int b) || b > area) return false;
            string control = $"H2_WEB_LW_CONTROL radial={radial} requested={format} overlap={area} wrongA={area} wrongB=0 order=True";
            if (controls.Count(line => line.Contains(control)) != 1) return false;
            if (!ReplayBoundary(lines, radial, format, area, a, b)) return false;
        }
        return true;
    }

    private static bool ReplayBoundary(string[] lines, bool radial, string format, int area, int firstA, int firstB)
    {
        string id = $"radial={radial} requested={format} ";
        string sample = "H2_WEB_LW_SAMPLE " + id, result = "H2_WEB_LW_E25 " + id;
        double low=0, high=double.NaN, lowRate=.5, highRate=0;
        int step=0;
        bool finished=false;
        static bool Number(string value,out double d) =>
            double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out d);
        foreach (string line in lines)
        {
            if (line.Contains(sample))
            {
                var m=Regex.Match(line,@"step=(\d+) gap=(\S+) overlap=(\d+) wrongA=(\d+) wrongB=(\d+) error=(\S+)");
                if (finished || !m.Success || !int.TryParse(m.Groups[1].Value,out int index) || index!=++step ||
                    step>31 || !Number(m.Groups[2].Value,out double gap) || !double.IsFinite(gap) ||
                    gap<=low || gap>=high || !int.TryParse(m.Groups[3].Value,out int n) || n<100 || n>1280*720 ||
                    !int.TryParse(m.Groups[4].Value,out int a) || a>n ||
                    !int.TryParse(m.Groups[5].Value,out int b) || b>n ||
                    !Number(m.Groups[6].Value,out double rate) || rate!=DepthErrorMetric.Average(n,a,b) ||
                    rate<highRate || rate>lowRate ||
                    (step==1 && (gap!=.05078125 || n!=area || a!=firstA || b!=firstB))) return false;
                if (rate<=DepthErrorMetric.Primary) { high=gap; highRate=rate; }
                else { low=gap; lowRate=rate; }
            }
            if (!line.Contains(result)) continue;
            var r=Regex.Match(line,@"low=(\S+) high=(\S+) state=(\w+)");
            if (finished || step==0 || !r.Success || !Number(r.Groups[1].Value,out double lo) || lo!=low ||
                !Number(r.Groups[2].Value,out double hi) || !hi.Equals(high)) return false;
            finished=r.Groups[3].Value switch
            {
                "FloatInputLimit" => !radial && high-low<=MathF.BitIncrement(50000f)-50000d,
                "Bracketed" => low>0 && high-low<=high/256,
                "NoCrossing" => !radial && format=="D16_UNorm" && double.IsNaN(high) && low>=2500,
                _ => false
            };
            if (!finished) return false;
        }
        return finished;
    }

    private static bool VerifyD16Sweep(string[] lines)
    {
        // PhaseD16 stores every 32nd row and the first crossing of each threshold.
        // Recompute the reference grid only. Unsaved GPU rows cannot be replayed.
        const int phases = 128;
        const float near = .1f;
        double density = 65534 / Math.Log(Math.Pow(2, 95) / near);
        float step = (float)(50000 * (Math.Exp(1 / density) - 1));
        var records = lines.Where(l => l.Contains("H2_WEB_GAP") || l.Contains("H2_WEB_PHASE_D16"))
            .Select(l => l[l.IndexOf("H2_WEB_", StringComparison.Ordinal)..].Trim()).ToArray();
        if (records.Length == 0) return false;
        var summary = Regex.Match(records[^1],
            @"^H2_WEB_PHASE_D16 step=(\S+) E25=(\d+) E05=(\d+) E01=(\d+) invalid=0 inversions=0 mismatch=(\d+) worst=([01]) passed=True$");
        if (!summary.Success || !float.TryParse(summary.Groups[1].Value, NumberStyles.Float,
                CultureInfo.InvariantCulture, out float savedStep) || savedStep != step ||
            !int.TryParse(summary.Groups[2].Value, out int e25) || !int.TryParse(summary.Groups[3].Value, out int e05) ||
            !int.TryParse(summary.Groups[4].Value, out int e01) || !(0 < e25 && e25 < e05 && e05 < e01 && e01 <= 256) ||
            !int.TryParse(summary.Groups[5].Value, out int mismatch) || mismatch > phases * 257) return false;
        int worst = summary.Groups[6].Value == "1" ? 1 : 0;
        int index = 0;
        // Bit n means n mismatched phases are possible, separated by worst tie-count deviation.
        System.Numerics.BigInteger[] totals = [1, 0];
        for (int row = 0; row <= 256; row++)
        {
            float gap = row * (step / phases);
            int expected = 0;
            for (int x = 0; x < phases; x++)
            {
                double d = 50000 + ((x + .5) / phases - .5) * step;
                if (Math.Round(Math.Log(d / near) * density) == Math.Round(Math.Log((d + gap) / near) * density))
                    expected++;
            }
            int low = Math.Max(0, expected - worst), high = Math.Min(phases, expected + worst);
            if (row % 32 == 0 || row == e25 || row == e05 || row == e01)
            {
                if (index >= records.Length - 1) return false;
                var match = Regex.Match(records[index++],
                    @"^H2_WEB_GAP row=(\d+) gap=(\S+) ties=(\d+) expected=(\d+) error=(\S+)$");
                if (!match.Success || !int.TryParse(match.Groups[1].Value, out int savedRow) || savedRow != row ||
                    !float.TryParse(match.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float savedGap) ||
                    savedGap != gap || !int.TryParse(match.Groups[3].Value, out int ties) || ties < low || ties > high ||
                    !int.TryParse(match.Groups[4].Value, out int reference) || reference != expected ||
                    !double.TryParse(match.Groups[5].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double error) ||
                    error != DepthErrorMetric.Average(phases, ties, 0)) return false;
                low = high = ties;
            }
            System.Numerics.BigInteger[] next = [0, 0];
            for (int count = low; count <= high; count++)
            {
                double rate = DepthErrorMetric.Average(phases, count, 0);
                bool Possible(int crossing, double threshold) =>
                    row > crossing || (row == crossing ? rate <= threshold : rate > threshold);
                if (!Possible(e25, DepthErrorMetric.Primary) || !Possible(e05, DepthErrorMetric.Practical) ||
                    !Possible(e01, DepthErrorMetric.HighQuality)) continue;

                // The symmetric difference of two tie sets grows by two for each lost intersection.
                int delta = Math.Abs(count - expected);
                int max = Math.Min(mismatch, Math.Min(count + expected, 2 * phases - count - expected));
                for (int previous = 0; previous <= worst; previous++)
                for (int diff = delta; diff <= max; diff += 2)
                    next[Math.Max(previous, delta)] |= totals[previous] << diff;
            }
            totals = next;
        }
        return index == records.Length - 1 && !((totals[worst] >> mismatch) & 1).IsZero;
    }

    internal static bool Verify(string log)
    {
        if (!log.Contains("H2_WEB_DEVICE api=WebGPU") || !log.Contains("H2_ADAPTER hardware=true") ||
            log.Contains("H2_FATAL") || log.Contains("H2_WEB_READ_FAILED") ||
            !log.Contains("H2_WEB_EXHAUSTIVE_D16 pixels=65536 wrong=0 background=1 passed=True")) return false;
        var lines = log.Split('\n');
        if (!VerifyD16Sweep(lines) ||
            !log.Contains("H2_WEB_D16_IDS wrongPosition=0 mismatchedId=0 duplicates=0")) return false;
        int passed = 0;
        foreach (var format in new[] { "D16_UNorm", "D24_UNorm_S8_UInt", "D32_SFloat",
            "D16_UNorm_S8_UInt", "D24_UNorm", "D32_SFloat_S8_UInt" })
        {
            var results = lines.Where(line => line.Contains($"H2_WEB_RESULT format={format} ")).ToArray();
            int skipped = lines.Count(line => line.Contains($"H2_WEB_UNAVAILABLE format={format} ") ||
                line.Contains($"H2_WEB_UNAVAILABLE requested={format} "));
            if (results.Length + skipped != 1) return false;
            var masks = lines.Where(line => line.Contains($"H2_WEB_STENCIL format={format} ")).ToArray();
            bool stencil = format.EndsWith("_S8_UInt", StringComparison.Ordinal) && skipped == 0;
            if (masks.Length != (stencil ? 2 : 0)) return false;
            for (int side = 0; side < masks.Length; side++)
                if (!masks[side].TrimEnd().EndsWith($"side={side} marked=16 wrong=0", StringComparison.Ordinal)) return false;
            if (skipped != 0)
            {
                if (format is "D16_UNorm" or "D24_UNorm_S8_UInt" or "D32_SFloat") return false;
                continue;
            }
            if (!results[0].Contains("pixels=32 wrong=0 ") || !results[0].Contains("passed=True") ||
                !(results[0].Contains("maxCodeError=0 ") || results[0].Contains("maxCodeError=1 "))) return false;
            passed++;
        }
        return log.Contains($"H2_WEB_COMPLETE passed={passed} failed=0 unavailable={6-passed} required=True exhaustiveD16=True");
    }

    // Fetch the generated build via local Blob URLs. No file-access exemptions or listening socket.
    // Injected only into the local timing page. Only submissions with a 1280x720
    // depth attachment are timed. Resolve only after all 80 measured frames.
    private const string TimingScript = """
        <script>
        function attachTiming(device) {
          const gpu = device.features.has("timestamp-query");
          const queue = device.queue;
          const submit = queue.submit.bind(queue), write = queue.writeBuffer.bind(queue);
          let key, rows, current, queries, used, read, resolve, pending, done;
          console.info("H2_WEB_TIME_DEVICE timestamp=" + gpu);
          function stamp(i) {
            const encoder=device.createCommandEncoder();
            const pass=encoder.beginComputePass({timestampWrites:{
              querySet: queries, beginningOfPassWriteIndex:i, endOfPassWriteIndex:i+1}});
            pass.end();
            return encoder.finish();
          }
          const views=new WeakMap(), scene=new WeakSet();
          const commands=new WeakMap(), targets=new WeakMap();
          function record(encoder,name) {
            if (!commands.has(encoder)) commands.set(encoder,[]);
            commands.get(encoder).push(name);
          }
          if (globalThis.h2PassTimes) {
            for (const name of ["copyTextureToTexture","copyTextureToBuffer","copyBufferToTexture",
                                "copyBufferToBuffer","clearBuffer","resolveQuerySet","beginComputePass"]) {
              const original=GPUCommandEncoder.prototype[name];
              GPUCommandEncoder.prototype[name]=function(...args) {
                let tag=name;
                if (name.includes("Texture")) {
                  const size=args[2];
                  tag+=":"+(args[0].texture?.format||"buffer")+">"+(args[1].texture?.format||"buffer")
                    +":"+(size.width??size[0])+"x"+(size.height??size[1]??1);
                }
                if (name==="copyBufferToBuffer") tag+=":"+(args[4]??"all");
                record(this,tag);
                return original.apply(this,args);
              };
            }
          }
          const view=GPUTexture.prototype.createView;
          GPUTexture.prototype.createView=function(...args) {
            const result=view.apply(this,args);
            if (globalThis.h2PassTimes) targets.set(result,this.format+"@"+this.width+"x"+this.height);
            if (this.width===1280 && this.height===720) views.set(result,this.format);
            return result;
          };
          const begin=GPUCommandEncoder.prototype.beginRenderPass, finish=GPUCommandEncoder.prototype.finish;
          GPUCommandEncoder.prototype.beginRenderPass=function(desc) {
            const format=views.get(desc.depthStencilAttachment?.view);
            if (globalThis.h2PassTimes) {
              const colors=desc.colorAttachments.map(a=>targets.get(a?.view)||"none").join("+");
              const depth=targets.get(desc.depthStencilAttachment?.view)||"none";
              record(this,(format?"scene:":"render:")+colors+":"+depth);
            }
            if (current && format) {
              scene.add(this);
              current.passes++;
              current.depths.add(format);
            }
            if (current && globalThis.h2PassTimes && gpu) {
              if (desc.timestampWrites || used+2>4096) throw Error("pass timestamp conflict or capacity");
              if (format) (current.passQueries??=[]).push(used);
              record(this,"query:"+used);
              desc={...desc,timestampWrites:{querySet:queries,beginningOfPassWriteIndex:used,endOfPassWriteIndex:used+1}};
              used+=2;
            }
            return begin.call(this,desc);
          };
          GPUCommandEncoder.prototype.finish=function(...args) {
            const result=finish.apply(this,args);
            if (scene.has(this)) scene.add(result);
            if (commands.has(this)) commands.set(result,commands.get(this));
            return result;
          };
          queue.writeBuffer = (buffer, offset, data, start, size) => {
            if (current) {
              const unit = data.BYTES_PER_ELEMENT || 1;
              current.bytes += size===undefined ? data.byteLength-(start||0)*unit : size*unit;
              current.writes++;
            }
            return write(buffer,offset,data,start,size);
          };
          queue.submit = buffers => {
            if (!current) return submit(buffers);
            const work=Array.from(buffers);
            current.submits++;
            current.buffers+=work.length;
            if (gpu && work.some(b=>scene.has(b))) {
              if (globalThis.h2PassTimes) {
                const ops=work.map(b=>(commands.get(b)||[]).join("|")).join("|buffer|").split("|");
                current.renderQueries=ops.filter(op=>op.startsWith("query:")).map(op=>Number(op.slice(6)));
                current.ops=ops.filter(op=>!op.startsWith("query:")).join("|");
              }
              if (used+4>4096) throw Error("timestamp capacity");
              current.indices.push(used);
              work.unshift(stamp(used));
              work.push(stamp(used+2));
              used+=4;
            }
            return submit(work);
          };
          function publish(values) {
            rows.forEach((r,i)=>{
              let ns=0, valid=0;
              for (const j of r.indices) {
                const elapsed=Number(values[j+2]-values[j+1]);
                if (elapsed>0) { ns+=elapsed; valid++; }
              }
              // Keep zero-duration and absent measurements out of GPU statistics.
              const value=valid && valid===r.indices.length ? ns : "NA";
              if (globalThis.h2PassTimes) {
                console.info("H2_WEB_TIME_OPS "+[key,i,r.ops].join(",")+" END");
                const times=(r.passQueries||[]).map(j=>values[j+1]>values[j] ? String(values[j+1]-values[j]) : "NA");
                console.info("H2_WEB_TIME_PASSES "+[key,i,...times].join(",")+" END");
                // Attribute gaps only when the passes are enclosed by one measured submission.
                if (r.indices.length===1 && r.passQueries?.length) {
                  const start=r.indices[0];
                  const all=[start+1,...r.renderQueries.flatMap(j=>[j,j+1]),start+2];
                  const durations=all.slice(1).map((j,k)=>values[j]-values[all[k]]);
                  if (durations.some(v=>v<0n)) throw Error("unordered render timestamps");
                  console.info("H2_WEB_TIME_RENDER "+[key,i,...durations.map(v=>v===0n?"NA":String(v))].join(",")+" END");
                  const edges=[start+1,...r.passQueries.flatMap(j=>[j,j+1]),start+2];
                  const spans=edges.slice(1).map((j,k)=>values[j]-values[edges[k]]);
                  if (spans.some(v=>v<0n)) throw Error("unordered WebGPU pass timestamps");
                  console.info("H2_WEB_TIME_SPANS "+[key,i,...spans.map(v=>v===0n?"NA":String(v))].join(",")+" END");
                }
              }
              console.info("H2_WEB_TIME_GPU "+[key,i,r.submits,r.buffers,r.writes,r.bytes,r.indices.length,valid,value,r.passes,Array.from(r.depths).join("|") || "NA"].join(",")+" END issueUnixMs="+r.issueUnixMs);
            });
            if (queries) queries.destroy();
            if (read) read.destroy();
            if (resolve) resolve.destroy();
            done=true;
          }
          globalThis.h2Time={
            batch(name) {
              key=name; used=0; done=pending=false;
              rows=Array.from({length:80},()=>({submits:0,buffers:0,writes:0,bytes:0,indices:[],passes:0,depths:new Set()}));
              if (gpu) queries=device.createQuerySet({type:"timestamp",count:4096});
            },
            frame(index) {
              if (index===-1) { current=undefined; return; }
              current=rows[index];
              // Console output is delayed until the entire batch has resolved.
              current.issueUnixMs=Date.now();
            },
            flush() {
              if (done) return 1;
              if (pending) return 0;
              pending=true;
              if (!used) { publish([]); return 1; }
              const size=used*8;
              resolve=device.createBuffer({size,usage:GPUBufferUsage.QUERY_RESOLVE|GPUBufferUsage.COPY_SRC});
              read=device.createBuffer({size,usage:GPUBufferUsage.COPY_DST|GPUBufferUsage.MAP_READ});
              const cmd=device.createCommandEncoder();
              cmd.resolveQuerySet(queries,0,used,resolve,0);
              cmd.copyBufferToBuffer(resolve,0,read,0,size);
              submit([cmd.finish()]);
              read.mapAsync(GPUMapMode.READ).then(()=>{
                const values=new BigUint64Array(read.getMappedRange().slice(0));
                read.unmap();
                publish(values);
              }).catch(fail);
              return 0;
            }
          };
        }
        const getAdapter=navigator.gpu.requestAdapter.bind(navigator.gpu);
        navigator.gpu.requestAdapter=async (...args)=>{
          const adapter=await getAdapter(...args);
          if (!adapter) return adapter;
          const getDevice=adapter.requestDevice.bind(adapter);
          adapter.requestDevice=async (options={})=>{
            const features=new Set(options.requiredFeatures || []);
            if (adapter.features.has("timestamp-query")) features.add("timestamp-query");
            const device=await getDevice({...options,requiredFeatures:Array.from(features)});
            attachTiming(device);
            return device;
          };
          return adapter;
        };
        </script>
        """;

    private static void PreparePage(string build, string page, string playerName, bool timing, bool passes)
    {
        using var writer = new StreamWriter(page, false, new UTF8Encoding(false));
        writer.WriteLine("""
            <!doctype html><meta charset="utf-8">
            <canvas width="960" height="600" id="view"></canvas>
            <script>
            console.info("H2_PAGE secure=" + window.isSecureContext);
            const closeProbe = () => setTimeout(() => window.close(), 100);
            for (const level of ["log", "info", "warn", "error"]) {
              const write = console[level].bind(console);
              console[level] = (...args) => {
                write(...args);
                const msg = args.join(" ");
                if (/H2_WEB_COMPLETE|H2_FATAL|H2_WEB_LW_INVALID/.test(msg)) closeProbe();
                if (msg.includes("H2_WEB_UNAVAILABLE") && !/format=|requested=/.test(msg))
                  fail("unsupported device");
              };
            }
            const fail = x => console.error("H2_FATAL " + x);
            setTimeout(() => fail("probe deadline exceeded"), 210000);
            addEventListener("error", e => fail(e.message));
            addEventListener("unhandledrejection", e => fail(e.reason));
            window.alert = fail;
            if (!navigator.gpu) fail("navigator.gpu unavailable");
            else {
              const request = navigator.gpu.requestAdapter.bind(navigator.gpu);
              navigator.gpu.requestAdapter = async (...args) => {
                const adapter = await request(...args);
                if (!adapter) { fail("no adapter"); return adapter; }
                const info = adapter.info || {};
                const details = [info.vendor, info.architecture, info.device, info.description].join(" ");
                const fallback = info.isFallbackAdapter ?? adapter.isFallbackAdapter;
                const hardware = fallback === false && !!info.vendor && !/swiftshader|software|llvmpipe|warp/i.test(details);
                console.info("H2_ADAPTER hardware=" + hardware + " fallback=" + fallback + " " + details);
                return adapter;
              };
            }
            function blob(type, chunks) {
              return URL.createObjectURL(new Blob(chunks.map(s => Uint8Array.fromBase64(s)), { type }));
            }
            const config = {
              companyName:"DefaultCompany", productName:"WebProbe", productVersion:"1.0",
              print: x => console.info(x), printErr: x => console.error(x),
              showBanner: (msg,type) => type === "error" ? fail(msg) : console.warn(msg)
            };
            </script>
            """);
        if (passes) writer.WriteLine("<script>globalThis.h2PassTimes=true;</script>");
        if (timing) writer.WriteLine(TimingScript);
        Embed("loader", "loader.js", "text/javascript");
        Embed("dataUrl", "data", "application/octet-stream");
        Embed("frameworkUrl", "framework.js", "text/javascript");
        Embed("codeUrl", "wasm", "application/wasm");
        writer.WriteLine("""
            <script>
            const loader = document.createElement("script");
            loader.src = config.loader;
            loader.onerror = () => fail("loader");
            loader.onload = () => createUnityInstance(document.getElementById("view"), config).catch(fail);
            document.body.appendChild(loader);
            </script>
            """);

        void Embed(string name, string extension, string type)
        {
            using var file = File.OpenRead(Path.Combine(build, playerName + "." + extension));
            writer.WriteLine($"<script>config.{name}=blob('{type}',[");
            var buffer = new byte[192 * 1024];
            for (int n; (n = file.Read(buffer)) != 0;)
                writer.WriteLine("'" + Convert.ToBase64String(buffer, 0, n) + "',");
            writer.WriteLine("]);</script>");
        }
    }
}
