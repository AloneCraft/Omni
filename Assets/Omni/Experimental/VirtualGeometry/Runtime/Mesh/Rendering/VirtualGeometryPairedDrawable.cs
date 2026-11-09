using UnityEngine;

namespace VirtualizedGeometry
{
    /// <summary>粒などの明示的な供給元だけがmotion入力を要求する。地形providerへ強制しない。</summary>
    internal interface IVirtualGeometryMotionProvider:IVirtualGeometryDrawableProvider { bool WantsMotionFor(Camera camera); }
    /// <summary>凍結した選択をMotionVectorsにも使う供給元だけの明示参加。</summary>
    internal interface IVirtualGeometryMotionDrawable : IVirtualGeometryPairedDrawable {}
    /// <summary>固定氷の既知shaderだけが明示するprepass/forward共有能力。通常providerへ暗黙に広げない。</summary>
    internal interface IVirtualGeometryPairedDrawable : IVirtualGeometryDrawable
    {
        Shader ApprovedShader { get; }
    }
}
