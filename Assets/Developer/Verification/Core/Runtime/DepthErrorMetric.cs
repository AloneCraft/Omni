using System;

namespace Omni.Verification
{
    /// <summary>同じ重複画素集合に対し、描画順を等しい重みで評価する。</summary>
    public static class DepthErrorMetric
    {
        public const double Primary = .25;
        public const double Practical = .05;
        public const double HighQuality = .01;

        public static double Average(int overlap, int frontWrong, int backWrong)
        {
            if (overlap <= 0) throw new ArgumentOutOfRangeException(nameof(overlap));
            if (frontWrong < 0 || frontWrong > overlap) throw new ArgumentOutOfRangeException(nameof(frontWrong));
            if (backWrong < 0 || backWrong > overlap) throw new ArgumentOutOfRangeException(nameof(backWrong));
            return ((long)frontWrong + backWrong) / (2d * overlap);
        }

        public static string Name(double threshold) =>
            threshold == Primary ? "E25" : threshold == Practical ? "E05" :
            threshold == HighQuality ? "E01" : throw new ArgumentOutOfRangeException(nameof(threshold));
    }
}
