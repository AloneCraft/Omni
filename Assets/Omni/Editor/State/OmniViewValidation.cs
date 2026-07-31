using Omni.Core;
using Unity.Mathematics;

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

        internal static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        internal static bool IsFinite(double3 value)
        {
            return
                IsFinite(value.x) &&
                IsFinite(value.y) &&
                IsFinite(value.z);
        }

        internal static bool IsValidEditorUnitSize(double value)
        {
            return IsFinite(value) && value > 0.0;
        }
    }
}
