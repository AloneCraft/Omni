using UnityEngine;

namespace Omni.Editor.State
{
    /// <summary>
    /// Grid X/Y/Z の間隔の基数です。
    /// </summary>
    public enum OmniGridSpacingBase
    {
        [InspectorName("1")]
        One = 1,
        [InspectorName("2")]
        Two = 2,
        [InspectorName("4")]
        Four = 4,
        [InspectorName("5")]
        Five = 5,
        [InspectorName("8")]
        Eight = 8,
        [InspectorName("10")]
        Ten = 10,
        [InspectorName("16")]
        Sixteen = 16,
    }
}
