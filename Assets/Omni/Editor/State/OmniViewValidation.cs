using Omni.Core;

namespace Omni.Editor.State
{
    /// <summary>
    /// Phase 2のEditor状態値を検証します。
    /// </summary>
    internal static class OmniViewValidation
    {
        internal static bool IsValid(ScaleProjectionMode value)
        {
            return System.Enum.IsDefined(typeof(ScaleProjectionMode), value);
        }

        /// <summary>論理Editor単位長として使える正値かを検証します。</summary>
        internal static bool IsValidEditorUnitSize(in Omni.Logical.Scalar value)
        {
            return value > Omni.Logical.Scalar.Zero;
        }
    }
}
