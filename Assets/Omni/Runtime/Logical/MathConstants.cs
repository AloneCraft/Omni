using System;

namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Logic", sourceAssembly: null, sourceClassName: "LogicalMathConstants")]
    internal static class MathConstants
    {
        internal const int GeneratedTotalBits = 128;
        internal const int GeneratedFractionalBits = 32;

        internal static Omni.Logical.Scalar Pi
        {
            get
            {
                Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
                limbs[0] = 0x00000003243f6a89UL;
                return new Omni.Logical.Scalar(new Omni.Logical.IntRaw(limbs));
            }
        }

        internal static Omni.Logical.Scalar Tau
        {
            get
            {
                Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
                limbs[0] = 0x00000006487ed511UL;
                return new Omni.Logical.Scalar(new Omni.Logical.IntRaw(limbs));
            }
        }

        internal static Omni.Logical.Scalar E
        {
            get
            {
                Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
                limbs[0] = 0x00000002b7e15163UL;
                return new Omni.Logical.Scalar(new Omni.Logical.IntRaw(limbs));
            }
        }

        internal static Omni.Logical.Scalar Phi
        {
            get
            {
                Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
                limbs[0] = 0x000000019e3779b9UL;
                return new Omni.Logical.Scalar(new Omni.Logical.IntRaw(limbs));
            }
        }

        internal static Omni.Logical.Scalar Sqrt2
        {
            get
            {
                Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
                limbs[0] = 0x000000016a09e668UL;
                return new Omni.Logical.Scalar(new Omni.Logical.IntRaw(limbs));
            }
        }

    }
}
