namespace Omni.Core
{
    /// <summary>
    /// Defines how logical positions are projected into renderable space.
    /// </summary>
    public enum ScaleProjectionMode
    {
        /// <summary>
        /// Uses a camera-relative linear projection.
        /// </summary>
        Linear,

        /// <summary>
        /// Compresses radial distance logarithmically while preserving direction.
        /// </summary>
        RadialLogarithmic
    }
}
