using System;
using Omni.Logical;
using Omni.Units;

namespace Omni.Saturn
{
    /// <summary>
    /// 半径上位16bitをキーにする65,537点のKepler角速度表です。
    /// 表の構築と補間は固定小数点だけで行います。
    /// </summary>
    internal sealed class SaturnAngularVelocityLookup
    {
        private const int SegmentCount = 65536;
        private readonly AngularVelocity[] m_Values;

        private SaturnAngularVelocityLookup(AngularVelocity[] values)
        {
            this.m_Values = values;
        }

        internal static SaturnAngularVelocityLookup Build(SaturnDemoDefinition definition)
        {
            var values = new AngularVelocity[SegmentCount + 1];
            for (int index = 0; index <= SegmentCount; index++)
            {
                Scalar radius;
                if (index == SegmentCount)
                {
                    radius = definition.Ring.OuterRadius;
                }
                else if (!SaturnMath.TryLerp(
                    definition.Ring.InnerRadius,
                    definition.Ring.OuterRadius,
                    (uint)index << 16,
                    out radius))
                {
                    throw new InvalidOperationException("角速度表の半径補間に失敗しました。");
                }

                if (!AngularVelocity.TryFromKepler(
                    definition.GravitationalParameterScalar,
                    radius,
                    out values[index]))
                {
                    throw new InvalidOperationException("角速度表のKepler評価に失敗しました。");
                }
            }

            return new SaturnAngularVelocityLookup(values);
        }

        internal bool TryEvaluate(
            uint radialFractionQ32,
            ushort orbitClassQ16,
            out AngularVelocity result)
        {
            int index = (int)(radialFractionQ32 >> 16);
            ushort fraction = (ushort)radialFractionQ32;
            if (!AngularVelocity.TryLerpQ16(
                    this.m_Values[index],
                    this.m_Values[index + 1],
                    fraction,
                    out AngularVelocity kepler))
            {
                result = AngularVelocity.Zero;
                return false;
            }

            return AngularVelocity.TryApplyOrbitClassQ16(
                kepler,
                orbitClassQ16,
                out result);
        }
    }
}
