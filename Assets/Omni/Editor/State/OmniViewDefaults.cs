using System;
using Omni.Core;
using Unity.Mathematics;

namespace Omni.Editor.State
{
    /// <summary>
    /// 永続設定から生成されるScene Viewの既定値を保持します。
    /// </summary>
    internal readonly struct OmniViewDefaults :
        IEquatable<OmniViewDefaults>
    {
        internal OmniViewDefaults(
            ScaleProjectionMode projectionMode,
            double3 editorAnchor,
            double editorUnitSize,
            bool logicalBounds,
            bool distortionGuides)
        {
            if (!OmniViewValidation.IsValid(projectionMode))
            {
                throw new ArgumentOutOfRangeException(nameof(projectionMode));
            }

            if (!OmniViewValidation.IsFinite(editorAnchor))
            {
                throw new ArgumentOutOfRangeException(nameof(editorAnchor));
            }

            if (!OmniViewValidation.IsValidEditorUnitSize(editorUnitSize))
            {
                throw new ArgumentOutOfRangeException(nameof(editorUnitSize));
            }

            ProjectionMode = projectionMode;
            EditorAnchor = editorAnchor;
            EditorUnitSize = editorUnitSize;
            LogicalBounds = logicalBounds;
            DistortionGuides = distortionGuides;
        }

        internal static OmniViewDefaults SafeDefaults =>
            new(
                ScaleProjectionMode.Linear,
                double3.zero,
                1.0,
                false,
                false);

        internal ScaleProjectionMode ProjectionMode { get; }

        internal double3 EditorAnchor { get; }

        internal double EditorUnitSize { get; }

        internal bool LogicalBounds { get; }

        internal bool DistortionGuides { get; }

        public bool Equals(OmniViewDefaults other)
        {
            return
                ProjectionMode == other.ProjectionMode &&
                EditorAnchor.Equals(other.EditorAnchor) &&
                EditorUnitSize.Equals(other.EditorUnitSize) &&
                LogicalBounds == other.LogicalBounds &&
                DistortionGuides == other.DistortionGuides;
        }

        public override bool Equals(object obj)
        {
            return
                obj is OmniViewDefaults other &&
                Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)ProjectionMode;
                hash = (hash * 397) ^ EditorAnchor.GetHashCode();
                hash = (hash * 397) ^ EditorUnitSize.GetHashCode();
                hash = (hash * 397) ^ LogicalBounds.GetHashCode();
                hash = (hash * 397) ^ DistortionGuides.GetHashCode();
                return hash;
            }
        }
    }
}
