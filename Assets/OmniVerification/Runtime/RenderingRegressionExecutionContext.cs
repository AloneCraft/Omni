using System;

namespace Omni.Verification
{
    /// <summary>
    /// 一回の描画回帰で全実行経路が共有する、狭小化前の論理条件です。
    /// Omni_RenderingRegression / Omni_EditorSceneView / Omni_Performance の各Adapterが参照します。
    /// </summary>
    public readonly struct RenderingRegressionExecutionContext
    {
        private RenderingRegressionExecutionContext(
            RenderingRegressionCase regressionCase,
            RenderingRegressionPreset preset,
            RenderingRegressionScale scale,
            in Omni.Logical.Scalar diameter,
            in Omni.Logical.Scalar logicalNear,
            in Omni.Logical.Scalar logicalFar)
        {
            CaseId = regressionCase.id;
            FixtureId = regressionCase.fixtureId;
            TrajectoryId = regressionCase.trajectoryId;
            PresetId = preset.id;
            ScaleId = scale.id;
            Diameter = diameter;
            LogicalNear = logicalNear;
            LogicalFar = logicalFar;
            LinearRadius = preset.linearRadius;
            RadialScale = preset.radialScale;
            Log2ViewScale = preset.log2ViewScale;
            Seed = preset.seed;
            FixedDeltaSeconds = preset.fixedDeltaSeconds;
            WarmupSteps = Math.Max(0, preset.warmupSteps);
            CaptureStep = Math.Max(Math.Max(0, preset.warmupSteps), preset.captureStep);
        }

        public string CaseId { get; }
        public string FixtureId { get; }
        public string TrajectoryId { get; }
        public string PresetId { get; }
        public string ScaleId { get; }
        public Omni.Logical.Scalar Diameter { get; }
        public Omni.Logical.Scalar LogicalNear { get; }
        public Omni.Logical.Scalar LogicalFar { get; }
        public float LinearRadius { get; }
        public float RadialScale { get; }
        public float Log2ViewScale { get; }
        public int Seed { get; }
        public double FixedDeltaSeconds { get; }
        public int WarmupSteps { get; }
        public int CaptureStep { get; }

        /// <summary>Case、Preset、Scaleを検証し、全Adapterへ渡せる不変な条件へ解決します。</summary>
        public static bool TryCreate(
            RenderingRegressionCase regressionCase,
            RenderingRegressionPreset preset,
            RenderingRegressionScale scale,
            out RenderingRegressionExecutionContext context,
            out string reason)
        {
            context = default;
            reason = string.Empty;
            if (regressionCase == null || preset == null || scale == null)
            {
                reason = "Case, preset and scale are required.";
                return false;
            }
            if (!scale.TryGetDiameter(out Omni.Logical.Scalar diameter) ||
                !Omni.Logical.Scalar.TryParse(preset.logicalNearMeters, out Omni.Logical.Scalar near) ||
                !Omni.Logical.Scalar.TryParse(preset.logicalFarMeters, out Omni.Logical.Scalar far) ||
                near <= Omni.Logical.Scalar.Zero ||
                far <= near)
            {
                reason = "Scale diameter and Logical Near/Far must be positive and ordered.";
                return false;
            }

            // 最大Fixtureの奥端をFar境界で切らない。D自体を書き換えず、観察範囲だけを広げます。
            if (far <= diameter &&
                Omni.Logical.Scalar.TryParse("2", out Omni.Logical.Scalar two) &&
                Omni.Logical.Scalar.TryMultiply(diameter, two, out Omni.Logical.Scalar expandedFar))
            {
                far = expandedFar;
            }
            if (far <= diameter)
            {
                reason = "Logical Far cannot contain the complete fixture diameter.";
                return false;
            }

            context = new RenderingRegressionExecutionContext(
                regressionCase, preset, scale, diameter, near, far);
            return true;
        }
    }
}
