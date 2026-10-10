using System;

namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Logic", sourceAssembly: null, sourceClassName: "LogicalMathConstants")]
    internal static class MathConstants
    {
        internal const int GeneratedTotalBits = 192;
        internal const int GeneratedFractionalBits = 96;

        internal static Omni.Logical.Scalar Pi
        {
            get
            {
                Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
                limbs[0] = 0x85a308d313198a2eUL; limbs[1] = 0x00000003243f6a88UL;
                return new Omni.Logical.Scalar(new Omni.Logical.IntRaw(limbs));
            }
        }

        internal static Omni.Logical.Scalar Tau
        {
            get
            {
                Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
                limbs[0] = 0x0b4611a62633145cUL; limbs[1] = 0x00000006487ed511UL;
                return new Omni.Logical.Scalar(new Omni.Logical.IntRaw(limbs));
            }
        }

        internal static Omni.Logical.Scalar E
        {
            get
            {
                Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
                limbs[0] = 0x8aed2a6abf715881UL; limbs[1] = 0x00000002b7e15162UL;
                return new Omni.Logical.Scalar(new Omni.Logical.IntRaw(limbs));
            }
        }

        internal static Omni.Logical.Scalar Phi
        {
            get
            {
                Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
                limbs[0] = 0x7f4a7c15f39cc060UL; limbs[1] = 0x000000019e3779b9UL;
                return new Omni.Logical.Scalar(new Omni.Logical.IntRaw(limbs));
            }
        }

        internal static Omni.Logical.Scalar Sqrt2
        {
            get
            {
                Span<ulong> limbs = stackalloc ulong[Omni.Logical.Precision.LimbCount];
                limbs[0] = 0xf3bcc908b2fb1367UL; limbs[1] = 0x000000016a09e667UL;
                return new Omni.Logical.Scalar(new Omni.Logical.IntRaw(limbs));
            }
        }

    }
}
