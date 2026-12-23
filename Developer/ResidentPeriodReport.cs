using System.Globalization;

namespace Omni.Developer;

internal static class ResidentPeriodReport
{
    private const string Header = "motion,round,frame,issuedFrame,nextFrame,hz,start,poseStart,poseEnd,probeStart,probeEnd,end,poseGC,mainGC";
    private const int Frames = 80;
    private const int Rounds = 3;
    private static readonly string[] Parts =
        ["prepare","assign","localFloat","localSafety","world","worldSafety","proxy","notify","native","children"];
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private sealed record Sample(double Period, double Pose, double Probe, double Render, double Outside,
        long PoseGc, long RenderGc, long MainGc, long Skipped, double[]? PartsMs, string Key);

    internal static void Write(string input, string output, Dictionary<string,Dictionary<string,string>> stages,
        string? detail, int moved, string? pairs, Dictionary<string,Dictionary<string,string>> transfers)
    {
        using var file = File.OpenText(input);
        void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidDataException(input + " " + reason);
        }
        Require(file.ReadLine() == Header, "motion timing header");
        using var parts = detail == null ? null : File.OpenText(detail);
        if (parts != null)
            Require(parts.ReadLine() == "motion,round,frame,issuedFrame,hz,objects," + string.Join(",", Parts) + ",pose",
                "pose breakdown header");
        var motions = new Dictionary<string,List<Sample>>();
        var seen = new HashSet<string>();
        long frequency = 0, previousEnd = -1, previousNext = -1;
        while (file.ReadLine() is string line)
        {
            string[] fields = line.Split(',');
            Require(fields.Length == 14, "motion timing column count");
            string motion = fields[0], key = string.Join("/", fields.Take(4));
            long N(int index) => long.Parse(fields[index], NumberStyles.None, Inv);
            Require(seen.Add(key) && stages.ContainsKey(key), "duplicate or unmatched frame " + key);
            long round = N(1), frame = N(2), issued = N(3), next = N(4), hz = N(5);
            long start = N(6), poseStart = N(7), poseEnd = N(8), probeStart = N(9), probeEnd = N(10), end = N(11);
            long poseGc = N(12), mainGc = N(13);
            if (!motions.TryGetValue(motion, out var samples))
                motions.Add(motion, samples = new List<Sample>());
            Require(round == samples.Count / Frames && frame == samples.Count % Frames && round < Rounds,
                "round or sample order " + key);
            Require(start >= previousEnd && issued >= previousNext && next > issued &&
                (frame == 0 || (start == previousEnd && issued == previousNext)), "frame continuity " + key);
            Require(hz > 0 && (frequency == 0 || hz == frequency) && start <= poseStart && poseStart <= poseEnd &&
                poseEnd <= probeStart && probeStart <= probeEnd && probeEnd <= end && start < end, "tick order " + key);
            frequency = hz;
            previousEnd = end;
            previousNext = next;
            double Ms(long ticks) => ticks * 1000d / hz;
            double probe = Ms(probeEnd - probeStart);
            var stage = stages[key];
            double render = double.Parse(stage["cpuMs"], Inv);
            long renderGc = long.Parse(stage["gcBytes"], NumberStyles.None, Inv);
            // Stage CSV durations are rounded to twelve significant digits.
            Require(double.IsFinite(render) && render >= 0 && render <= probe + probe * 5e-12,
                "Camera.Render exceeds probe interval " + key);
            Require(poseGc <= mainGc && renderGc <= mainGc - poseGc, "main thread allocation ranges " + key);
            double[]? partsMs = null;
            if (parts != null)
            {
                string[] row = parts.ReadLine()?.Split(',') ?? [];
                Require(row.Length == Parts.Length + 7 && row.Take(4).SequenceEqual(fields.Take(4)),
                    "missing or unmatched pose breakdown " + key);
                long Tick(int column) => long.Parse(row[column], NumberStyles.None, Inv);
                Require(Tick(4) == hz && Tick(5) == moved && Tick(row.Length - 1) == poseEnd - poseStart,
                    "pose breakdown population or interval " + key);
                long remaining = poseEnd - poseStart;
                partsMs = new double[Parts.Length + 1];
                for (int i = 0; i < Parts.Length; ++i)
                {
                    long ticks = Tick(i + 6);
                    Require(ticks <= remaining, "pose subintervals exceed pose " + key);
                    remaining -= ticks;
                    partsMs[i] = Ms(ticks);
                }
                partsMs[^1] = Ms(remaining);
            }
            samples.Add(new Sample(Ms(end - start), Ms(poseEnd - poseStart), probe, render,
                Ms((poseStart - start) + (probeStart - poseEnd) + (end - probeEnd)),
                poseGc, renderGc, mainGc, next - issued - 1, partsMs, key));
        }
        Require(parts?.ReadLine() == null, "extra pose breakdown rows");
        Require(seen.Count > 0 && seen.SetEquals(stages.Keys), "motion timing and stage frame sets differ");
        var rows = new List<string> {
            "motion,frames,periodMedianMs,periodP95Ms,periodP99Ms,poseMedianMs,poseP95Ms,poseP99Ms," +
            "probeMedianMs,probeP95Ms,probeP99Ms,renderMedianMs,renderP95Ms,renderP99Ms," +
            "outsidePoseProbeMedianMs,outsidePoseProbeP95Ms,outsidePoseProbeP99Ms,poseGcBytesTotal," +
            "renderGcBytesTotal,mainGcBytesTotal,skippedFrames"
        };
        var detailRows = new List<string> { "motion,frames,objects,part,medianMs,p95Ms,p99Ms" };
        foreach (var (motion, samples) in motions)
        {
            Require(samples.Count == Frames * Rounds, "incomplete motion " + motion);
            string Stats(Func<Sample,double> select) => Quantiles(samples.Select(select));
            if (pairs != null)
                WritePairs(pairs, Path.ChangeExtension(output, "pairs.csv"), samples, moved, stages, transfers);
            rows.Add(FormattableString.Invariant($"{motion},{samples.Count},{Stats(x => x.Period)},{Stats(x => x.Pose)},{Stats(x => x.Probe)},{Stats(x => x.Render)},{Stats(x => x.Outside)},{samples.Sum(x => x.PoseGc)},{samples.Sum(x => x.RenderGc)},{samples.Sum(x => x.MainGc)},{samples.Sum(x => x.Skipped)}"));
            if (parts != null)
                for (int i = 0; i <= Parts.Length; ++i)
                {
                    string part = i < Parts.Length ? Parts[i] : "remainder";
                    detailRows.Add(FormattableString.Invariant($"{motion},{samples.Count},{moved},{part},{Stats(x => x.PartsMs![i])}"));
                }
        }
        File.WriteAllLines(output, rows);
        if (parts != null)
            File.WriteAllLines(Path.ChangeExtension(output, "pose.csv"), detailRows);
    }

    private static string Quantiles(IEnumerable<double> numbers)
    {
        var values = numbers.Order().ToArray();
        if (values.Length == 0) return ",,";
        string At(double p)
        {
            double position = (values.Length - 1) * p;
            int i = (int)position;
            return (values[i] + (values[(int)Math.Ceiling(position)] - values[i]) * (position - i)).ToString("G12", Inv);
        }
        return string.Join(",", At(.5), At(.95), At(.99));
    }

    private static void WritePairs(string input, string output, List<Sample> samples, int moved,
        Dictionary<string,Dictionary<string,string>> stages, Dictionary<string,Dictionary<string,string>> transfers)
    {
        using var stream = File.OpenText(input);
        if (stream.ReadLine() != "motion,round,frame,issuedFrame,reused,objects,hits")
            throw new InvalidDataException(input + " pair header");
        var reuse = new bool[samples.Count];
        for (int i = 0; i < samples.Count; ++i)
        {
            string[] row = stream.ReadLine()?.Split(',') ?? [];
            int round = i / Frames;
            reuse[i] = ("ABBABAAB"[i % 8] == 'B') ^ (round == 1);
            if (row.Length != 7 || string.Join("/", row.Take(4)) != samples[i].Key ||
                row[4] != (reuse[i] ? "1" : "0") || row[5] != moved.ToString(Inv) ||
                row[6] != (reuse[i] ? moved : 0).ToString(Inv))
                throw new InvalidDataException(input + " wrong pose variant or hit count " + samples[i].Key);
        }
        if (stream.ReadLine() != null) throw new InvalidDataException(input + " extra pair rows");
        double? Gpu(Sample s)
        {
            string value = stages[s.Key]["gpuMs"];
            if (value.Length == 0) return null;
            double ms = double.Parse(value, Inv);
            if (!double.IsFinite(ms) || ms < 0) throw new InvalidDataException(input + " invalid GPU timing");
            return ms;
        }
        long Total(Sample s, string unit) => checked(long.Parse(transfers[s.Key]["direct" + unit], Inv) +
            long.Parse(transfers[s.Key]["bulk" + unit], Inv));
        var measures = new (string Name, Func<Sample,double?> Read)[] {
            ("poseMs", x => x.Pose), ("periodMs", x => x.Period), ("renderMs", x => x.Render),
            ("gpuMs", Gpu), ("transferBytes", x => Total(x, "Bytes")), ("calls", x => Total(x, "Calls")),
            ("mainGcBytes", x => x.MainGc), ("skippedFrames", x => x.Skipped)
        };
        var rows = new List<string>{
            "round,metric,baseCount,baseMedian,baseP95,baseP99,reuseCount,reuseMedian,reuseP95,reuseP99,pairs,reuseLower,ties,baseMinusReuseMedian,baseMinusReuseP95,baseMinusReuseP99"
        };
        var byOrder = new List<string>{
            "round,block,order,metric,attemptedPairs,validPairs,reuseLower,ties,baseMinusReuseMedian,baseMinusReuseP95,baseMinusReuseP99"
        };
        for (int round = -1; round < Rounds; round++)
        foreach (var (metric, read) in measures)
        {
            var baseline = new List<double>();
            var alternate = new List<double>();
            var delta = new List<double>();
            var ordered = new List<(int Block, string Order, double? Delta)>();
            // Two frames apart have the same destination and direction of motion.
            for (int i = 0; i < samples.Count; i++)
            {
                if ((i & 2) != 0 || (round >= 0 && i / Frames != round)) continue;
                int j = i + 2;
                if (reuse[i] == reuse[j]) throw new InvalidDataException(input + " unbalanced pair");
                double? a = read(samples[reuse[i] ? j : i]), b = read(samples[reuse[i] ? i : j]);
                if (a.HasValue) baseline.Add(a.Value);
                if (b.HasValue) alternate.Add(b.Value);
                if (a.HasValue && b.HasValue) delta.Add(a.Value - b.Value);
                ordered.Add((i % Frames / 8, reuse[i] ? "BA" : "AB", a - b));
            }
            string scope = round < 0 ? "all" : round.ToString(Inv);
            rows.Add(FormattableString.Invariant($"{scope},{metric},{baseline.Count},{Quantiles(baseline)},{alternate.Count},{Quantiles(alternate)},{delta.Count},{delta.Count(v => v > 0)},{delta.Count(v => v == 0)},{Quantiles(delta)}"));
            // Group by issue order and by contiguous 8-frame blocks. Keep missing GPU pairs visible.
            void Append(string block, string order, IEnumerable<double?> pairs, int expected)
            {
                var attempted = pairs.ToArray();
                if (attempted.Length != expected) throw new InvalidDataException(input + " unbalanced order");
                var valid = attempted.OfType<double>().ToArray();
                byOrder.Add(FormattableString.Invariant($"{scope},{block},{order},{metric},{expected},{valid.Length},{valid.Count(v => v > 0)},{valid.Count(v => v == 0)},{Quantiles(valid)}"));
            }
            foreach (string order in new[] { "AB", "BA" })
                Append("all", order, ordered.Where(x => x.Order == order).Select(x => x.Delta),
                    (round < 0 ? Rounds : 1) * Frames / 4);
            if (round >= 0)
                foreach (var block in ordered.GroupBy(x => x.Block))
                    Append(block.Key.ToString(Inv), "both", block.Select(x => x.Delta), 4);
        }
        File.WriteAllLines(output, rows);
        File.WriteAllLines(Path.ChangeExtension(output, "order.csv"), byOrder);
    }
}
