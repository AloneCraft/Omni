using System;
using System.Collections.Generic;

namespace Omni.Verification
{
    /// <summary>GPU Captureと独立期待値の測定結果です。未取得値はNaNで表します。</summary>
    public sealed class RenderingRegressionEvaluationInput
    {
        public int RenderedSampleCount;
        public float ScreenErrorPixels = float.NaN;
        public float ScreenTolerancePixels = float.NaN;
        public float MotionErrorPixels = float.NaN;
        public float MotionTolerancePixels = float.NaN;
        public float NormalErrorDegrees = float.NaN;
        public float NormalToleranceDegrees = float.NaN;
        public float RelativePositionError = float.NaN;
        public float RelativePositionTolerance = float.NaN;
        public float ColorAbsoluteError = float.NaN;
        public float ColorTolerance = float.NaN;
        public float DepthCoverageInteriorError = float.NaN;
        public float NormalCoverageInteriorError = float.NaN;
        public float DepthCoverageTolerance = float.NaN;
        public float NormalCoverageTolerance = float.NaN;

        /// <summary>VFX fixture を描く経路なら true です。対象範囲の画素だけでは VFX の証拠になりません。</summary>
        public bool RequiresVfxParticles;
        public int AliveVfxParticleCount;
    }

    /// <summary>評価状態と、合否の根拠になる測定名を返します。</summary>
    public readonly struct RenderingRegressionEvaluationResult
    {
        public RenderingRegressionEvaluationResult(
            RenderingRegressionStatus status, string reason, int measurementCount)
        {
            Status = status;
            Reason = reason ?? string.Empty;
            MeasurementCount = measurementCount;
        }

        public RenderingRegressionStatus Status { get; }
        public string Reason { get; }
        public int MeasurementCount { get; }
    }

    /// <summary>
    /// 取得できた測定だけを許容値と比較します。背景だけの画像や測定値ゼロ埋めを合格にしません。
    /// </summary>
    public static class RenderingRegressionEvaluator
    {
        public static RenderingRegressionEvaluationResult Evaluate(
            RenderingRegressionEvaluationInput input)
        {
            if (input == null)
            {
                return Failed("Evaluation input is missing.", 0);
            }
            if (input.RenderedSampleCount <= 0)
            {
                return Failed("The target produced no rendered-sample evidence.", 0);
            }
            // 対象範囲には受け側の床など VFX 以外も写るため、粒子が無いまま一致しても合格にしない。
            if (input.RequiresVfxParticles && input.AliveVfxParticleCount <= 0)
            {
                return Failed("The VFX fixture had no alive particles, so the capture has no VFX evidence.", 0);
            }

            var failures = new List<string>();
            int measured = 0;
            Compare("screen", input.ScreenErrorPixels, input.ScreenTolerancePixels, failures, ref measured);
            Compare("motion", input.MotionErrorPixels, input.MotionTolerancePixels, failures, ref measured);
            Compare("normal", input.NormalErrorDegrees, input.NormalToleranceDegrees, failures, ref measured);
            Compare("position", input.RelativePositionError, input.RelativePositionTolerance, failures, ref measured);
            Compare("color", input.ColorAbsoluteError, input.ColorTolerance, failures, ref measured);
            Compare("depth coverage interior", input.DepthCoverageInteriorError,
                input.DepthCoverageTolerance, failures, ref measured);
            Compare("normal coverage interior", input.NormalCoverageInteriorError,
                input.NormalCoverageTolerance, failures, ref measured);
            if (measured == 0)
            {
                return new RenderingRegressionEvaluationResult(
                    RenderingRegressionStatus.NotRun,
                    "Rendered evidence exists, but no independent expected-value measurement was supplied.",
                    0);
            }
            if (failures.Count > 0)
            {
                return Failed(string.Join("; ", failures), measured);
            }
            return new RenderingRegressionEvaluationResult(
                RenderingRegressionStatus.Passed,
                "All available independent measurements are within tolerance.",
                measured);
        }

        private static void Compare(
            string name,
            float error,
            float tolerance,
            List<string> failures,
            ref int measured)
        {
            bool hasError = float.IsFinite(error);
            bool hasTolerance = float.IsFinite(tolerance) && tolerance >= 0f;
            if (!hasError && !hasTolerance)
            {
                return;
            }
            measured++;
            if (!hasError || !hasTolerance || error < 0f || error > tolerance)
            {
                failures.Add(name + " error=" + error + " tolerance=" + tolerance);
            }
        }

        private static RenderingRegressionEvaluationResult Failed(string reason, int count) =>
            new(RenderingRegressionStatus.Failed, reason, count);
    }
}
