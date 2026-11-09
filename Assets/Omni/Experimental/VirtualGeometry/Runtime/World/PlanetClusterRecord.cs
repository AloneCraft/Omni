using System.Runtime.InteropServices;
using UnityEngine;

namespace VirtualGeometry.World{
    /// <summary>CameraごとのCell配置。64 byte。C#とHLSLは4つのfloat4で配置を共有する。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PlanetClusterRecord{
        public const int Stride=64;
        /// <summary>xyz: Cell原点−アンカー原点（Logicalで差を求めてからfloat化）、w: morphのカリングpadding。</summary>
        public Vector4 OriginPadding;
        /// <summary>四隅のmorph割合。</summary>
        public Vector4 Morph;
        /// <summary>親slot、N、slot頂点数、quadrant+1（0ならmorph無効）。既存PlanetMorphの符号化。</summary>
        public Vector4 MorphInfo;
        /// <summary>xyz: 親原点−Cell原点、w: cube face（接線の基底を選ぶ）。</summary>
        public Vector4 MorphOffsetFace;
    }
}
