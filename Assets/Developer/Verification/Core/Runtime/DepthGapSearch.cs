using System;
using System.Collections.Generic;
using Omni.Logical;

namespace Omni.Verification
{
    // カメラを原点、視線を +Z とした定量試験。位相は同じ距離での探索開始前に固定する。
    public readonly struct DepthPlatePlacement
    {
        public readonly Position3 Front;
        public readonly Position3 Back;
        public readonly Scalar ActualGap;

        DepthPlatePlacement(Position3 front, Position3 back, Scalar actualGap)
        {
            Front = front;
            Back = back;
            ActualGap = actualGap;
        }

        // 1 単位は 1/16 bit。整数部分は Scalar のまま移動してから端数を掛ける。
        public static bool TryGap(Scalar distance, int sixteenths, out Scalar gap)
        {
            gap = Scalar.Zero;
            if (distance <= Scalar.Zero || sixteenths < 0 ||
                !Scalar.TryScaleByPowerOfTwo(distance, -(sixteenths / 16), out var whole))
                return false;
            int fraction = sixteenths % 16;
            if (fraction == 0) gap = whole;
            else if (!Scalar.TryFromDouble(System.Math.Pow(2.0, -fraction / 16.0), out var scale) ||
                     !Scalar.TryMultiply(whole, scale, out gap)) return false;
            return gap > Scalar.Zero;
        }

        public static bool TryPlace(Scalar distance, Scalar phaseOffset, Scalar requested, out DepthPlatePlacement pair)
        {
            pair = default;
            if (distance <= Scalar.Zero || requested <= Scalar.Zero ||
                !Scalar.TryAdd(distance, phaseOffset, out var nearZ) || nearZ <= Scalar.Zero ||
                !Scalar.TryAdd(nearZ, requested, out var farZ) ||
                !Scalar.TrySubtract(farZ, nearZ, out var actual) || actual <= Scalar.Zero)
                return false;
            pair = new DepthPlatePlacement(
                new Position3(new Vector3(Scalar.Zero, Scalar.Zero, nearZ)),
                new Position3(new Vector3(Scalar.Zero, Scalar.Zero, farZ)), actual);
            return true;
        }
    }

    // 同じカメラと時刻で撮影した識別色の RGB。側面や別の面は正面マスクで除外する。
    public readonly struct DepthPlateResult
    {
        public readonly int Separated, Reversed, FirstWins, LastWins, Unknown, Indistinguishable;
        public int OrderDependent => FirstWins + LastWins;
        public int Overlap => Separated + Reversed + OrderDependent + Unknown + Indistinguishable;
        public bool Measurable => Overlap > 0 && Unknown == 0 && Indistinguishable == 0;

        DepthPlateResult(int separated, int reversed, int first, int last, int unknown, int same)
        {
            Separated = separated;
            Reversed = reversed;
            FirstWins = first;
            LastWins = last;
            Unknown = unknown;
            Indistinguishable = same;
        }

        public static DepthPlateResult Measure(ReadOnlySpan<uint> empty, ReadOnlySpan<uint> front,
            ReadOnlySpan<uint> back, ReadOnlySpan<uint> frontFirst, ReadOnlySpan<uint> backFirst,
            ReadOnlySpan<byte> faceMask)
        {
            int n = empty.Length;
            if (front.Length != n || back.Length != n || frontFirst.Length != n ||
                backFirst.Length != n || faceMask.Length != n)
                throw new ArgumentException("Plate captures and face mask must share a pixel grid.");
            int separated = 0, reversed = 0, first = 0, last = 0, unknown = 0, same = 0;
            for (int i = 0; i < n; i++)
            {
                if (faceMask[i] == 0) continue;
                uint f = front[i], b = back[i];
                if (f == empty[i] || b == empty[i]) continue;
                if (f == b) { ++same; continue; }
                uint x = frontFirst[i], y = backFirst[i];
                if (x == f && y == f) ++separated;
                else if (x == b && y == b) ++reversed;
                else if (x == f && y == b) ++first;
                else if (x == b && y == f) ++last;
                else ++unknown;
            }
            return new DepthPlateResult(separated, reversed, first, last, unknown, same);
        }

        // 両順の平均は全画素が順依存でも50%になるため、探索には各順を独立に使う。
        public int BackVisible(bool drawFrontFirst)
        {
            if (!Measurable) throw new InvalidOperationException("Invalid plate overlap or ambiguous colors.");
            return Reversed + (drawFrontFirst ? LastWins : FirstWins);
        }
    }

    // 一つの距離・位相・アタッチメントで左右の描画順を同時に走査する。
    // 1回の配置で単独2枚と両順を取り、各順の境界だけを追加測定する。
    public sealed class DepthPlateSweep
    {
        public enum State { Ready, Capturing, Finished, InputLost, MissingCoverage, Ambiguous }
        public State Status { get; private set; }
        public DepthGapSearch FrontFirst { get; private set; }
        public DepthGapSearch BackFirst { get; private set; }
        public DepthPlatePlacement Current { get; private set; }
        public readonly Scalar Distance, Phase;
        readonly SortedDictionary<int, DepthGapSearch.Sample> front = new(), back = new();
        readonly SortedSet<int> pending = new();
        int step = 16, index;
        DepthGapSearch refining;

        public DepthPlateSweep(Scalar distance, Scalar phase, int firstBit = 14, int lastBit = 32)
        {
            if (distance <= Scalar.Zero || firstBit < 0 || firstBit >= lastBit)
                throw new ArgumentOutOfRangeException(nameof(firstBit));
            Distance = distance;
            Phase = phase;
            int end = checked((lastBit + 1) * 16);
            for (int i = firstBit * 16; i < end; i += step) pending.Add(i);
        }

        void Subdivide(SortedDictionary<int, DepthGapSearch.Sample> scan)
        {
            int previous = -1;
            double rate = 0;
            foreach (var pair in scan)
            {
                double next = pair.Value.Rate;
                if (previous >= 0 && pair.Key - previous > step &&
                    ((rate <= 0.5 && next >= 0.5) || next < rate))
                    for (int j = previous + step; j < pair.Key; j += step) pending.Add(j);
                rate = next;
                previous = pair.Key;
            }
        }

        public bool Next()
        {
            if (Status == State.Capturing) throw new InvalidOperationException("Capture outstanding.");
            if (Status != State.Ready) return false;
            while (pending.Count == 0 && step > 1)
            {
                step /= 4;
                Subdivide(front);
                Subdivide(back);
            }
            Scalar gap;
            if (pending.Count > 0)
            {
                index = pending.Min;
                pending.Remove(index);
                if (!DepthPlatePlacement.TryGap(Distance, index, out gap))
                {
                    Status = State.InputLost;
                    return false;
                }
            }
            else
            {
                FrontFirst ??= DepthGapSearch.FromScan(new List<DepthGapSearch.Sample>(front.Values));
                BackFirst ??= DepthGapSearch.FromScan(new List<DepthGapSearch.Sample>(back.Values));
                refining = FrontFirst.Status == DepthGapSearch.Outcome.Measuring ? FrontFirst : BackFirst;
                if (refining.Status != DepthGapSearch.Outcome.Measuring)
                {
                    Status = State.Finished;
                    return false;
                }
                gap = refining.Requested;
            }
            if (!DepthPlatePlacement.TryPlace(Distance, Phase, gap, out var pair))
            {
                Status = State.InputLost;
                return false;
            }
            Current = pair;
            Status = State.Capturing;
            return true;
        }

        public void Submit(DepthPlateResult result)
        {
            if (Status != State.Capturing) throw new InvalidOperationException("No plate placement pending.");
            if (!result.Measurable)
            {
                Status = result.Overlap == 0 ? State.MissingCoverage : State.Ambiguous;
                return;
            }
            if (refining == null)
            {
                front.Add(index, new DepthGapSearch.Sample(Current.ActualGap, result.BackVisible(true), result.Overlap));
                back.Add(index, new DepthGapSearch.Sample(Current.ActualGap, result.BackVisible(false), result.Overlap));
            }
            else refining.Observe(Current.ActualGap, result, refining == FrontFirst);
            Status = State.Ready;
        }
    }

    // 距離、深度形式、描画順ごとに独立した探索を作る。測定は描画完了後にだけ進める。
    public sealed class DepthGapSearch
    {
        public enum Outcome { Measuring, WithinBand, Bracketed, NoBoundary, InputLimit, NonMonotonic, NotConverged }

        public readonly struct Sample
        {
            public readonly Scalar Gap;
            public readonly int Wrong;
            public readonly int Valid;
            public double Rate => (double)Wrong / Valid;

            public Sample(Scalar gap, int wrong, int valid)
            {
                if (valid <= 0 || wrong < 0 || wrong > valid)
                    throw new ArgumentOutOfRangeException(nameof(valid));
                Gap = gap;
                Wrong = wrong;
                Valid = valid;
            }
        }

        readonly List<Sample> history = new List<Sample>();
        public IReadOnlyList<Sample> History => history;
        public Sample? Narrow { get; private set; }
        public Sample? Wide { get; private set; }
        public Sample? Closest { get; private set; }
        public Scalar Requested { get; private set; }
        public Outcome Status { get; private set; }

        public DepthGapSearch(Scalar initial)
        {
            if (initial <= Scalar.Zero) throw new ArgumentOutOfRangeException(nameof(initial));
            Requested = initial;
        }

        // 広い間隔から狭い間隔への実測を最後まで確認する。追加撮影できる場合は範囲外も探索する。
        // 描画順ごとに別の走査を渡す。途中に 50% があっても後続の逆転を見落とさない。
        public static DepthGapSearch FromScan(IReadOnlyList<Sample> samples, bool expand = false)
        {
            if (samples == null || samples.Count < 2) throw new ArgumentException(nameof(samples));
            var search = new DepthGapSearch(samples[0].Gap);
            for (int i = 0; i < samples.Count; i++)
            {
                var point = samples[i];
                if (point.Valid <= 0) throw new ArgumentException(nameof(samples));
                search.history.Add(point);
                if (point.Gap <= Scalar.Zero || (i > 0 && point.Gap >= samples[i - 1].Gap))
                    search.Status = Outcome.InputLimit;
                else if (i > 0 && point.Rate < samples[i - 1].Rate && search.Status != Outcome.InputLimit)
                    search.Status = Outcome.NonMonotonic;
                if (!search.Closest.HasValue ||
                    System.Math.Abs(point.Rate - 0.5) < System.Math.Abs(search.Closest.Value.Rate - 0.5))
                    search.Closest = point;
                if (point.Rate < 0.5) search.Wide = point;
                if (point.Rate > 0.5 && !search.Narrow.HasValue) search.Narrow = point;
            }
            if (search.Status != Outcome.Measuring) return search;
            double rate = search.Closest.Value.Rate;
            if (rate >= 0.499 && rate <= 0.501) search.Status = Outcome.WithinBand;
            else if (!expand && (!search.Wide.HasValue || !search.Narrow.HasValue)) search.Status = Outcome.NoBoundary;
            else search.Advance((search.Narrow ?? search.Wide.Value).Gap);
            return search;
        }

        int iterations;

        public void Observe(Scalar actual, DepthPlateResult result, bool drawFrontFirst)
            => Observe(actual, result.BackVisible(drawFrontFirst), result.Overlap);

        public void Observe(Scalar actual, int wrong, int valid)
        {
            if (Status != Outcome.Measuring) throw new InvalidOperationException("Search has stopped.");
            var sample = new Sample(actual, wrong, valid);
            history.Add(sample);
            if (actual <= Scalar.Zero || (Narrow.HasValue && actual <= Narrow.Value.Gap) ||
                (Wide.HasValue && actual >= Wide.Value.Gap))
            {
                Status = Outcome.InputLimit;
                return;
            }
            if (!Closest.HasValue || System.Math.Abs(sample.Rate - 0.5) <= System.Math.Abs(Closest.Value.Rate - 0.5))
                Closest = sample;
            if ((Narrow.HasValue && sample.Rate > Narrow.Value.Rate) ||
                (Wide.HasValue && sample.Rate < Wide.Value.Rate))
            {
                Status = Outcome.NonMonotonic;
                return;
            }
            if (sample.Rate >= 0.499 && sample.Rate <= 0.501)
            {
                Status = Outcome.WithinBand;
                return;
            }
            if (sample.Rate > 0.5) Narrow = sample;
            else Wide = sample;
            ++iterations;
            Advance(actual);
        }

        void Advance(Scalar actual)
        {
            Scalar next;
            if (Narrow.HasValue && Wide.HasValue)
            {
                var lo = Narrow.Value.Gap;
                var hi = Wide.Value.Gap;
                // 先に比をとり、宇宙規模の間隔同士の積を避ける。
                if (!Scalar.TryDivide(hi, lo, out var ratio) ||
                    !Scalar.TryFromDouble(1.0001, out var limit))
                {
                    Status = Outcome.InputLimit;
                    return;
                }
                if (ratio <= limit)
                {
                    Status = Outcome.Bracketed;
                    return;
                }
                if (!Scalar.TrySqrt(ratio, out var factor) || !Scalar.TryMultiply(lo, factor, out next) ||
                    next <= lo || next >= hi)
                {
                    Status = Outcome.InputLimit;
                    return;
                }
            }
            else if (!Scalar.TryScaleByPowerOfTwo(actual, Narrow.HasValue ? 1 : -1, out next) ||
                     next <= Scalar.Zero || next.Equals(actual))
            {
                Status = Outcome.InputLimit;
                return;
            }
            if (iterations >= 96)
            {
                Status = Narrow.HasValue && Wide.HasValue ? Outcome.NotConverged : Outcome.NoBoundary;
                return;
            }
            Requested = next;
        }
    }
}
