using System.Globalization;
using System.Text.Json;
using Omni.Verification;

namespace Omni.Developer;

internal static class DepthRescore
{
    const string Header = "mode,brg,distanceM,requestedGapM,actualGapM,overlap,ordered,ties,reversed,frontFirstWrong,backFirstWrong,orderedRate,loM,hiM,state";
    static readonly double[] Thresholds = { DepthErrorMetric.Primary, DepthErrorMetric.Practical, DepthErrorMetric.HighQuality };
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    sealed record Key(string Source, string Mode, bool Brg, double DistanceM);
    sealed record Point(Key Key, int Line, double RequestedGapM, double ActualGapM, int Overlap,
        int Ordered, int Ties, int Reversed, int FrontFirstWrong, int BackFirstWrong, double RecordedOrderedRate,
        string OldState, double OrderedRate, double TieRate, double ReversalRate, double FrontError, double BackError,
        double AverageError, bool E25, bool E05, bool E01, bool OrderedHalfDiffersFromE25, string Inconsistency);
    sealed record Bounds(Key Key, string Metric, double Threshold, int Samples, int DistinctGaps,
        double? LowerFailM, double? UpperPassM, string Status, bool InsufficientSearch,
        bool NonMonotonic, bool OrderedNonMonotonic, bool ConflictingRepeats, bool Inconsistent,
        bool HasControl, bool LegacySearchComplete, bool FloatInputLimit);

    public static void Write(string output, IEnumerable<string> files)
    {
        var paths = files.Select(Path.GetFullPath).ToArray();
        string[] destinations = { "points.csv", "bounds.csv", "rescore.json" };
        var comparer = StringComparer.OrdinalIgnoreCase;
        if (paths.Length == 0 || paths.Distinct(comparer).Count() != paths.Length ||
            destinations.Any(name => paths.Contains(Path.GetFullPath(Path.Combine(output, name)), comparer)))
            throw new InvalidDataException("Expected distinct scan files outside the output files.");
        var points = paths.SelectMany(Read).ToArray();
        var bounds = points.GroupBy(p => p.Key).SelectMany(Score).ToArray();
        Directory.CreateDirectory(output);
        using (var rows = new StreamWriter(Path.Combine(output, "points.csv")))
        {
            rows.WriteLine("source,mode,brg,distanceM,line,requestedGapM,actualGapM,overlap,ordered,ties,reversed,frontFirstWrong,backFirstWrong,recordedOrderedRate,oldState,orderedRate,tieRate,reversalRate,frontError,backError,averageError,E25,E05,E01,orderedHalfDiffersFromE25,inconsistency");
            foreach (var p in points)
                rows.WriteLine(Csv(p.Key, p.Line, p.RequestedGapM, p.ActualGapM, p.Overlap, p.Ordered, p.Ties,
                    p.Reversed, p.FrontFirstWrong, p.BackFirstWrong, p.RecordedOrderedRate, p.OldState,
                    p.OrderedRate, p.TieRate, p.ReversalRate, p.FrontError, p.BackError, p.AverageError,
                    p.E25, p.E05, p.E01, p.OrderedHalfDiffersFromE25, p.Inconsistency));
        }
        using (var rows = new StreamWriter(Path.Combine(output, "bounds.csv")))
        {
            rows.WriteLine("source,mode,brg,distanceM,metric,threshold,samples,distinctGaps,lowerFailM,upperPassM,status,insufficientSearch,nonMonotonic,orderedNonMonotonic,conflictingRepeats,inconsistent,hasControl,legacySearchComplete,floatInputLimit");
            foreach (var b in bounds)
                rows.WriteLine(Csv(b.Key, b.Metric, b.Threshold, b.Samples, b.DistinctGaps, b.LowerFailM,
                    b.UpperPassM, b.Status, b.InsufficientSearch, b.NonMonotonic, b.OrderedNonMonotonic,
                    b.ConflictingRepeats, b.Inconsistent, b.HasControl, b.LegacySearchComplete, b.FloatInputLimit));
        }
        using var json = File.Create(Path.Combine(output, "rescore.json"));
        JsonSerializer.Serialize(json, new
        {
            definition = "描画順ごとの誤率を等重みで平均し、閾値以下を合格とする。正順率50%以上との相違は逆転画素でも起こる。",
            thresholds = Thresholds.ToDictionary(DepthErrorMetric.Name, t => t),
            limits = "同一ファイル・方式・BRG・距離の実測間隔だけを使用。下限は最大不合格点、上限は最小合格点。未観測はnull。矛盾・非単調時は境界を確定しない。旧探索と同じ相対幅1/256に達しない区間は探索不足。FloatInputLimitは入力精度による制限。",
            points, bounds
        }, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
    }

    static IEnumerable<Point> Read(string path)
    {
        using var input = File.OpenText(path);
        if (input.ReadLine() != Header) throw new InvalidDataException($"Expected legacy scan header: {path}");
        int line = 1;
        while (input.ReadLine() is { } text)
        {
            line++;
            var c = text.Split(',');
            InvalidDataException Invalid() => new($"Invalid scan row: {path} line {line}");
            int Count(int i) => int.TryParse(c[i], NumberStyles.None, Invariant, out var n) ? n : throw Invalid();
            double Number(int i) => double.TryParse(c[i], NumberStyles.Float, Invariant, out var n) &&
                double.IsFinite(n) && n >= 0 ? n : throw Invalid();
            if (c.Length != 15 || string.IsNullOrWhiteSpace(c[0]) || !bool.TryParse(c[1], out bool brg) ||
                Number(2) <= 0 || string.IsNullOrWhiteSpace(c[14])) throw Invalid();
            var key = new Key(path, c[0], brg, Number(2));
            int n = Count(5), ordered = Count(6), ties = Count(7), reversed = Count(8);
            int front = Count(9), back = Count(10);
            if (n == 0 || front > n || back > n) throw Invalid();
            double error = DepthErrorMetric.Average(n, front, back);
            double recorded = Number(11), rate = (double)ordered / n, actual = Number(4);
            var issues = new List<string>();
            if ((long)ordered + ties + reversed != n) issues.Add("DepthCounts");
            if (Math.Abs(recorded - rate) > 1e-12) issues.Add("OrderedRate");
            if (front != (long)ties + reversed || back != reversed) issues.Add("DrawOrderCounts");
            if (Math.Abs(error - (1 - recorded + (double)reversed / n) / 2) > 1e-12) issues.Add("DepthColorMismatch");
            if (c[14].StartsWith("Control", StringComparison.Ordinal) &&
                (actual != 0 || ties != n || front != n || back != 0)) issues.Add("Control");
            bool e25 = error <= DepthErrorMetric.Primary;
            yield return new Point(key, line, Number(3), actual, n, ordered, ties, reversed, front, back,
                recorded, c[14], rate, (double)ties / n, (double)reversed / n, (double)front / n,
                (double)back / n, error, e25, error <= DepthErrorMetric.Practical,
                error <= DepthErrorMetric.HighQuality, (rate >= .5) != e25, string.Join('|', issues));
        }
        if (line == 1) throw new InvalidDataException("No scan points: " + path);
    }

    static IEnumerable<Bounds> Score(IGrouping<Key, Point> group)
    {
        // 探索の時系列は二分探索で前後するため、量子化後の実測間隔の順で比較する。
        var sorted = group.OrderBy(p => p.ActualGapM).ToArray();
        var gaps = sorted.GroupBy(p => p.ActualGapM).ToArray();
        bool conflict = gaps.Any(g => g.Any(p => p.AverageError != g.First().AverageError ||
            p.OrderedRate != g.First().OrderedRate));
        bool nonMonotonic = false, orderedNonMonotonic = false;
        for (int i = 1; i < gaps.Length; i++)
        {
            nonMonotonic |= gaps[i].Max(p => p.AverageError) > gaps[i - 1].Min(p => p.AverageError);
            orderedNonMonotonic |= gaps[i].Min(p => p.OrderedRate) < gaps[i - 1].Max(p => p.OrderedRate);
        }
        bool inconsistent = sorted.Any(p => p.Inconsistency.Length != 0);
        bool control = sorted.Any(p => p.ActualGapM == 0 && p.OldState.StartsWith("Control", StringComparison.Ordinal));
        string last = group.Last().OldState;
        bool limited = last.StartsWith("FloatInputLimit", StringComparison.Ordinal);
        bool complete = limited || last.StartsWith("Bracketed", StringComparison.Ordinal);
        foreach (double threshold in Thresholds)
        {
            double? lower = sorted.LastOrDefault(p => p.AverageError > threshold)?.ActualGapM;
            double? upper = sorted.FirstOrDefault(p => p.AverageError <= threshold)?.ActualGapM;
            bool invalid = inconsistent || conflict || nonMonotonic;
            bool narrow = lower is > 0 && upper.HasValue && upper > lower && upper - lower <= upper / 256;
            bool insufficient = !control || !complete || !narrow;
            string status = inconsistent ? "Inconsistent" : conflict ? "ConflictingRepeats" :
                nonMonotonic ? "NonMonotonic" : !control ? "MissingControl" :
                !upper.HasValue ? "NoMeasuredPass" : !lower.HasValue ? "NoMeasuredFail" :
                !complete ? "IncompleteScan" : limited && !narrow ? "FloatInputLimit" :
                !narrow ? "InsufficientSearch" : "Bracketed";
            yield return new Bounds(group.Key, DepthErrorMetric.Name(threshold), threshold, sorted.Length,
                gaps.Length, invalid ? null : lower, invalid ? null : upper, status, insufficient,
                nonMonotonic, orderedNonMonotonic, conflict, inconsistent, control, complete, limited);
        }
    }

    static string Csv(Key key, params object?[] values)
    {
        static string Cell(object? value) => value switch
        {
            null => "",
            double n => n.ToString("R", Invariant),
            string s => "\"" + s.Replace("\"", "\"\"") + "\"",
            _ => Convert.ToString(value, Invariant)!
        };
        return string.Join(',', new object?[] { key.Source, key.Mode, key.Brg, key.DistanceM }.Concat(values).Select(Cell));
    }
}
