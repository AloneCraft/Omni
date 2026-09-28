using Unity.Entities;
using Unity.Mathematics;
using Unity.Rendering;

namespace Omni.Development.DotsRadial
{
    /// <summary>Entityが正本として持つLogical姿勢と安定IDです。</summary>
    public struct DotsRadialLogicalPose : IComponentData
    {
        public Omni.Logical.Position3 Position;
        public Omni.Logical.Matrix3x3 Basis;
        public uint StableId;
        public byte Family;
    }

    /// <summary>
    /// Scene ViewナビゲーションがEntityの表面距離を解決するためのLogical全直径です。
    /// </summary>
    /// <remarks>
    /// Mesh boundsとLogical scaleの入力がどちらもfloatなので、Entityごとの追加容量を
    /// 抑えるため同じ精度で保持し、選択時にだけLogical Scalarへ変換します。
    /// </remarks>
    public struct DotsRadialLogicalBounds : IComponentData
    {
        public float Diameter;
    }

    /// <summary>2D Renderer adapterが読むカタログ参照です。</summary>
    public struct DotsRadial2DRenderable : IComponentData
    {
        public int CatalogIndex;
        public int SortingOrder;
    }

    /// <summary>3D明示描画adapterが読むカタログ参照です。</summary>
    public struct DotsRadialExplicitRenderable : IComponentData
    {
        public int CatalogIndex;
    }

    /// <summary>
    /// Research Baseの少数の静的展示を負荷Entityとは別chunkへ分離するtagです。
    /// Scene View観察用の保守的な有限Boundsが負荷計測へ波及しないために使います。
    /// </summary>
    public struct DotsRadialGalleryExhibit : IComponentData
    {
    }

    [MaterialProperty("_RadialGlobal_UseRadialTransform")]
    public struct DotsRadialUseTransform : IComponentData { public float Value; }

    [MaterialProperty("_RadialGlobal_RadialTransformRelative")]
    public struct DotsRadialTransformRelative : IComponentData { public float4 Value; }

    [MaterialProperty("_RadialGlobal_RadialTransformExponents")]
    public struct DotsRadialTransformExponents : IComponentData { public float4 Value; }

    [MaterialProperty("_RadialGlobal_RadialTransformBasisRow0")]
    public struct DotsRadialBasisRow0 : IComponentData { public float4 Value; }

    [MaterialProperty("_RadialGlobal_RadialTransformBasisRow1")]
    public struct DotsRadialBasisRow1 : IComponentData { public float4 Value; }

    [MaterialProperty("_RadialGlobal_RadialTransformBasisRow2")]
    public struct DotsRadialBasisRow2 : IComponentData { public float4 Value; }

    [MaterialProperty("_RadialGlobal_RadialTransformNormalRow0")]
    public struct DotsRadialNormalRow0 : IComponentData { public float4 Value; }

    [MaterialProperty("_RadialGlobal_RadialTransformNormalRow1")]
    public struct DotsRadialNormalRow1 : IComponentData { public float4 Value; }

    [MaterialProperty("_RadialGlobal_RadialTransformNormalRow2")]
    public struct DotsRadialNormalRow2 : IComponentData { public float4 Value; }

    [MaterialProperty("_RadialGlobal_UseRigidAnchor")]
    public struct DotsRadialUseRigidAnchor : IComponentData { public float Value; }

    [MaterialProperty("_RadialGlobal_LabelVisible")]
    public struct DotsRadialLabelVisible : IComponentData { public float Value; }
}
