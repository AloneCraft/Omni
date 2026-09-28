using Unity.Entities;
using UnityEngine;

namespace Omni.Development.DotsRadial
{
    /// <summary>
    /// EditorのScene View描画と選択経路に渡す、実Entityに紐づく少数展示のsnapshotです。
    /// </summary>
    internal readonly struct DotsRadialSceneViewExhibit
    {
        internal readonly World World;
        internal readonly Entity Entity;
        internal readonly Mesh Mesh;
        internal readonly Material Material;
        internal readonly int PassIndex;
        internal readonly DotsRadialLogicalPose Pose;
        internal readonly DotsRadialLogicalBounds Bounds;
        internal readonly Color PreviewColor;
        internal readonly bool IsSpriteMask;
        internal readonly bool IsTwoDimensional;
        internal readonly ulong SceneCullingMask;

        internal DotsRadialSceneViewExhibit(
            World world,
            Entity entity,
            Mesh mesh,
            Material material,
            int passIndex,
            in DotsRadialLogicalPose pose,
            in DotsRadialLogicalBounds bounds,
            Color previewColor,
            bool isSpriteMask,
            bool isTwoDimensional,
            ulong sceneCullingMask)
        {
            World = world;
            Entity = entity;
            Mesh = mesh;
            Material = material;
            PassIndex = passIndex;
            Pose = pose;
            Bounds = bounds;
            PreviewColor = previewColor;
            IsSpriteMask = isSpriteMask;
            IsTwoDimensional = isTwoDimensional;
            SceneCullingMask = sceneCullingMask;
        }
    }
}
