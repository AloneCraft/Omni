using System;

namespace Omni.Verification
{
    /// <summary>逆Zの透視投影とH2の理論番号を使い、区間内の位相を均等に標本化します。</summary>
    public sealed class DepthPhaseGrid
    {
        public const int Count = 128;
        public const string Header = "mode,distanceM,nearM,farM,log2Scale,stepM,minDistanceM,maxDistanceM,cycles,phaseBins,state";
        public const string PieceHeader = Header + ",pieceBins";
        public readonly int PieceBins;
        readonly double pieceNear, pieceStep;
        public static readonly string[] Modes = { "standard", "d24", "d32", "d16", "standard24", "standard16" };
        public readonly string Mode;
        public readonly double Distance, Near, Far, Log2Scale, Step;
        public readonly int Cycles;
        public readonly float[] Offset = new float[Count];
        public readonly int[] Histogram = new int[16];
        public readonly string State;
        readonly double logStep, factor, projection;
        readonly bool logarithmic, floating;

        public DepthPhaseGrid(string mode, double distance, double near, double far, double log2Scale)
            : this(mode,distance,near,far,log2Scale,0) {}

        // An isolated linear-encoding comparison uses its own grid. The nominal
        // H2 attachment tag and logStep still describe the original camera packet.
        public DepthPhaseGrid(string mode, double distance, double near, double far, double log2Scale,int pieceBins)
        {
            if (pieceBins is not (0 or 8 or 16)) throw new ArgumentOutOfRangeException(nameof(pieceBins));
            PieceBins=pieceBins;
            if (Array.IndexOf(Modes, mode) < 0 || !(near > 0 && distance > near && far > near) ||
                !double.IsFinite(distance) || (distance >= far && !mode.StartsWith("standard", StringComparison.Ordinal)) ||
                !double.IsFinite(far) || !double.IsFinite(log2Scale)) throw new ArgumentException("Invalid phase grid");
            Mode = mode;
            Distance = distance;
            Near = near;
            Far = far;
            Log2Scale = log2Scale;
            logarithmic = !mode.StartsWith("standard", StringComparison.Ordinal);
            floating = mode == "standard";
            if (distance >= far) { Step = double.NaN; State = "FarClip"; return; }
            // Scaling the near and eye distances equally cancels in their log ratio.
            logStep = Math.Log(far / near) / (mode == "d16" ? 65534 : mode == "d24" ? 16777214 : 1056964608);
            if (logarithmic && pieceBins!=0)
            {
                pieceNear=DepthDistribution.Piece(near,pieceBins);
                pieceStep=(DepthDistribution.Piece(far,pieceBins)-pieceNear) /
                    (mode=="d16"?65534:mode=="d24"?DepthDistribution.Intervals24:DepthDistribution.Codes);
            }
            factor = mode == "standard16" ? 65535 : 16777215;
            projection = near / (1 - near / far);
            double center = Code(distance);
            if (!logarithmic && center <= .5) { Step = double.NaN; State = "ClearCodeLimit"; return; }
            double next = Inverse(center + (logarithmic ? 1 : -1));
            if (!logarithmic && center < 1) next = 2 * distance - Inverse(center + 1);
            Step = next - distance;
            if (!(Step > 0 && double.IsFinite(Step))) { State = "InputLimit"; return; }
            // Odd stride over 128 samples covers every fractional bin once. Spread very
            // fine codes over multiple periods so a float position can also advance.
            float d = (float)distance;
            double ulp = (double)BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(d) + 1) - d;
            double count = Math.Ceiling(Count * ulp / Step);
            if (!(count >= 0 && count < int.MaxValue)) { State = "InputLimit"; return; }
            Cycles = (int)count | 1;
            State = "Ready";
            for (int i = 0; i < Count; i++)
            {
                double delta = (i + .5 - Count * .5) * Cycles / Count;
                float x = (float)(distance - Inverse(center + (logarithmic ? -delta : delta)));
                Offset[i] = x;
                if (!float.IsFinite(x) || !(distance - x > near && distance - x < far))
                { State = "ClipLimit"; return; }
                if (i > 0 && x <= Offset[i - 1]) { State = "InputLimit"; return; }
                double actual = Code(distance - x);
                Histogram[(int)((actual - Math.Floor(actual)) * Histogram.Length)]++;
            }
            foreach (int n in Histogram)
                if (Math.Abs(n - Count / Histogram.Length) > 1) State = "PhaseImbalance";
        }

        double Code(double d)
        {
            if (logarithmic && PieceBins!=0) return (DepthDistribution.Piece(d,PieceBins)-pieceNear)/pieceStep;
            if (logarithmic) return Math.Log(d / Near) / logStep;
            double raw = projection * (1 / d - 1 / Far);
            if (!floating) return raw * factor;
            int bits = BitConverter.SingleToInt32Bits((float)raw);
            if (BitConverter.Int32BitsToSingle(bits) > raw) bits--;
            double a = BitConverter.Int32BitsToSingle(bits);
            return bits + (raw - a) / (BitConverter.Int32BitsToSingle(bits + 1) - a);
        }

        public static double InversePiece(double y,int bins)
        {
            if (bins==0) return Math.Exp(y);
            int e=(int)Math.Floor(y/Math.Log(2));
            double local=y-e*Math.Log(2);
            int b=Math.Max(0,Math.Min(bins-1,(int)Math.Floor((Math.Exp(local)-1)*bins)));
            double x=1+(double)b/bins;
            double u=(local-Math.Log(x))/Math.Log(1+1d/(bins+b));
            return (x+u/bins)*Math.Pow(2,e);
        }

        double Inverse(double code)
        {
            if (logarithmic && PieceBins!=0) return InversePiece(pieceNear+code*pieceStep,PieceBins);
            if (logarithmic) return Near * Math.Exp(code * logStep);
            double raw = code / factor;
            if (floating)
            {
                int bits = (int)code;
                double lo = BitConverter.Int32BitsToSingle(bits);
                raw = lo + (code - bits) * (BitConverter.Int32BitsToSingle(bits + 1) - lo);
            }
            return 1 / (raw / projection + 1 / Far);
        }

        public static DepthPhaseGrid[] ReadRun(string root, bool brg)
        {
            var rows = System.IO.File.ReadAllLines(System.IO.Path.Combine(root, "phase-grid.csv"));
            var formats = System.IO.File.ReadAllLines(System.IO.Path.Combine(root, "formats.csv"));
            if (rows.Length < 2 || (rows[0] != Header && rows[0] != PieceHeader) || formats.Length != Modes.Length + 1 ||
                formats[0] != "mode,brg,requested,selected,texture,target,active,rangeTag,rangeStep,state")
                throw new FormatException("Missing phase configuration");
            var grids = new DepthPhaseGrid[Modes.Length];
            var reference = Parse(rows[1]);
            for (int i = 1; i < rows.Length; i++)
            {
                var grid = i == 1 ? reference : Parse(rows[i]);
                if (grid.PieceBins!=reference.PieceBins || (grid.PieceBins!=0)!=(rows[0]==PieceHeader))
                    throw new FormatException("Inconsistent phase law");
                // The standard camera takes a float translation while H2 keeps the logical center.
                if ((float)reference.Distance != (float)grid.Distance ||
                    Math.Abs(Math.Log(grid.Near / reference.Near, 2) + grid.Log2Scale - reference.Log2Scale) > 1e-4)
                    throw new FormatException("Phase camera distance or scaled near mismatch");
                int index = Array.IndexOf(Modes, grid.Mode);
                if (grids[index] != null) throw new FormatException("Duplicate phase grid");
                grids[index] = grid;
            }
            var seen = new bool[Modes.Length];
            for (int i = 1; i < formats.Length; i++)
            {
                var f = formats[i].Split(',');
                int index = Array.IndexOf(Modes, f[0]);
                if (f.Length != 10 || index < 0 || seen[index]) throw new FormatException("Invalid phase format");
                seen[index] = true;
                bool standard = f[0].StartsWith("standard", StringComparison.Ordinal);
                string expected = f[0].EndsWith("16", StringComparison.Ordinal) ? "D16_UNorm" :
                    f[0].EndsWith("24", StringComparison.Ordinal) ? "D24_UNorm_S8_UInt" : "D32_SFloat_S8_UInt";
                if (bool.Parse(f[1]) != (brg && !standard) || f[2] != expected ||
                    (f[9] == "Matched") != (grids[index] != null)) throw new FormatException("Phase format mismatch");
                if (f[9] != "Matched") continue;
                var grid = grids[index];
                double tag = double.Parse(f[7], System.Globalization.CultureInfo.InvariantCulture);
                double step = double.Parse(f[8], System.Globalization.CultureInfo.InvariantCulture);
                if (f[3] != expected || f[4] != expected || f[5] != expected || f[6] != expected ||
                    !(standard ? tag >= 0 && grid.Log2Scale == 0 :
                        tag == (grid.Mode == "d16" ? -3 : grid.Mode == "d24" ? -1 : -2) &&
                        Math.Abs(step * Math.Log(2) / grid.logStep - 1) < 1e-6))
                    throw new FormatException("Unexpected phase encoding");
            }
            string limitsPath = System.IO.Path.Combine(root, "phase-limits.csv");
            var limited = new bool[Modes.Length];
            if (System.IO.File.Exists(limitsPath))
            foreach (var line in System.IO.File.ReadLines(limitsPath))
            {
                var f = line.Split(',');
                int index = Array.IndexOf(Modes, f[0]);
                if (f.Length != 5 || index < 0 || limited[index] || grids[index] == null ||
                    f[1] is "Ready" or "FarClip" || grids[index].State != f[1] ||
                    int.Parse(f[2], System.Globalization.CultureInfo.InvariantCulture) < 100 ||
                    double.Parse(f[4], System.Globalization.CultureInfo.InvariantCulture) != .5 ||
                    (f[1] == "ClearCodeLimit" && int.Parse(f[3], System.Globalization.CultureInfo.InvariantCulture) != 0))
                    throw new FormatException("Invalid phase limit control: " + line);
                limited[index] = true;
            }
            for (int i = 0; i < grids.Length; i++)
                if (grids[i] != null && grids[i].State is not ("Ready" or "FarClip") && !limited[i])
                    throw new FormatException("Missing phase control for " + Modes[i]);
            return grids;
        }

        public string Record() => FormattableString.Invariant(
            $"{Mode},{Distance:R},{Near:R},{Far:R},{Log2Scale:R},{Step:R},{Distance-Offset[Count-1]:R},{Distance-Offset[0]:R},{Cycles},{string.Join("|",Histogram)},{State}") +
            (PieceBins==0?"":","+PieceBins.ToString(System.Globalization.CultureInfo.InvariantCulture));

        public static DepthPhaseGrid Parse(string line)
        {
            var f = line.Split(',');
            if (f.Length != 11 && (f.Length!=12 || f[11] is not ("8" or "16")))
                throw new FormatException("Invalid phase grid record");
            double Read(int i) => double.Parse(f[i], System.Globalization.CultureInfo.InvariantCulture);
            var grid = new DepthPhaseGrid(f[0], Read(1), Read(2), Read(3), Read(4),f.Length==12?(int)Read(11):0);
            if (f[10] != grid.State || f[9] != string.Join("|", grid.Histogram) || Read(8) != grid.Cycles ||
                !(double.IsNaN(grid.Step) ? double.IsNaN(Read(5)) : Close(Read(5), grid.Step)) || !Close(Read(6), grid.Distance-grid.Offset[Count-1]) ||
                !Close(Read(7), grid.Distance-grid.Offset[0])) throw new FormatException("Phase grid mismatch");
            return grid;
        }

        static bool Close(double a, double b) => double.IsFinite(a) &&
            Math.Abs(a - b) <= 1e-10 * Math.Max(1, Math.Abs(b));

        public bool Matches(int i, double x, double distance) => State == "Ready" && (uint)i < Count &&
            (float)x == Offset[i] && Close(distance, Distance - Offset[i]);
    }

    /// <summary>記録された探索を地点平均から再現し、画面と CLI で同じ境界を検証します。</summary>
    public sealed class DepthPhaseReplay
    {
        double fail, pass = double.NaN, failError = 1, passError;
        bool irregular;
        int next;
        readonly double threshold;
        public DepthPhaseReplay(double threshold = DepthErrorMetric.Primary)
        {
            DepthErrorMetric.Name(threshold);
            this.threshold = threshold;
        }
        public bool Finished { get; private set; }

        public void Verify(int iteration, double gap, double mean, double lower, double upper,
            string state, bool standard, double distance)
        {
            if (Finished || iteration != next || iteration >= 32 || !double.IsFinite(gap) ||
                !(mean >= 0 && mean <= 1) || (iteration == 0 ? gap != 0 || mean != .5 :
                    gap <= fail || !double.IsNaN(pass) && gap >= pass))
                throw new FormatException("Invalid phase iteration or gap");
            irregular |= mean > failError || mean < passError;
            if (mean > threshold) { fail = gap; failError = mean; }
            else { pass = gap; passError = mean; }
            double quantum = (double)BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits((float)distance)+1) - distance;
            bool limited = standard && pass - fail <= quantum;
            bool bracketed = fail > 0 && pass - fail <= pass / 256;
            string expected = iteration == 0 ? "Control" : limited ? "FloatInputLimit" :
                !bracketed ? "Searching" : irregular ? "NonMonotonic" : "Bracketed";
            if (state != expected || lower != fail || !upper.Equals(pass))
                throw new FormatException("Invalid phase bounds or search state");
            Finished = limited || bracketed;
            next++;
        }
    }

    /// <summary>同じ距離・板間隔で測った各位相の誤表示率を集計します。</summary>
    public readonly struct DepthPhaseSummary
    {
        public int Count { get; }
        public double Mean { get; }
        /// <summary>各位相の重複画素数で重み付けした平均。ほかの統計量は各位相を等しく扱います。</summary>
        public double Weighted { get; }
        public double Median { get; }
        public double Best { get; }
        public double Worst { get; }
        public double P90 { get; }
        public double P95 { get; }
        public double P99 { get; }
        /// <summary>全測定地点を母集団とした分散です。</summary>
        public double Variance { get; }

        private DepthPhaseSummary(double[] sorted, double mean, double weighted, double variance)
        {
            Count = sorted.Length;
            Mean = mean;
            Weighted = weighted;
            Median = Quantile(sorted, .5);
            Best = sorted[0];
            Worst = sorted[sorted.Length - 1];
            P90 = Quantile(sorted, .90);
            P95 = Quantile(sorted, .95);
            P99 = Quantile(sorted, .99);
            Variance = variance;
        }

        private static double Quantile(double[] sorted, double probability)
        {
            double rank = (sorted.Length - 1) * probability;
            int lower = (int)Math.Floor(rank);
            int upper = (int)Math.Ceiling(rank);
            return sorted[lower] + (rank - lower) * (sorted[upper] - sorted[lower]);
        }

        public static DepthPhaseSummary Calculate(double[] errors, int[] overlap)
        {
            if (errors == null) throw new ArgumentNullException(nameof(errors));
            if (overlap == null) throw new ArgumentNullException(nameof(overlap));
            if (errors.Length == 0)
                throw new ArgumentException("少なくとも1地点の測定が必要です。", nameof(errors));
            if (errors.Length != overlap.Length)
                throw new ArgumentException("誤表示率と重複画素数の地点数が一致しません。", nameof(overlap));

            long pixels = 0;
            double mean = 0, sumSquaredDeviations = 0;
            double sum = 0, correction = 0, weighted = 0, weightCorrection = 0;
            // The online mean may be just above 0.25 for 64 ties followed by 64 passes.
            // Sum the two means separately so the threshold decision is stable.
            static void Add(ref double total, ref double compensation, double value)
            {
                double adjusted = value - compensation;
                double next = total + adjusted;
                compensation = (next - total) - adjusted;
                total = next;
            }
            for (int i = 0; i < errors.Length; i++)
            {
                double error = errors[i];
                if (!(error >= 0 && error <= 1))
                    throw new ArgumentOutOfRangeException(nameof(errors), error, $"地点 {i} の誤表示率は 0～1 の有限値で指定してください。");
                if (overlap[i] <= 0)
                    throw new ArgumentOutOfRangeException(nameof(overlap), overlap[i], $"地点 {i} の重複画素数は正でなければなりません。");

                // 誤率がほぼ同じときの桁落ちを避けて母分散を求めます。
                double delta = error - mean;
                mean += delta / (i + 1);
                sumSquaredDeviations += delta * (error - mean);
                pixels += overlap[i];
                Add(ref sum, ref correction, error);
                Add(ref weighted, ref weightCorrection, error * overlap[i]);
            }

            var sorted = (double[])errors.Clone();
            Array.Sort(sorted);
            return new DepthPhaseSummary(sorted, sum / errors.Length, weighted / pixels, sumSquaredDeviations / errors.Length);
        }
    }
}
