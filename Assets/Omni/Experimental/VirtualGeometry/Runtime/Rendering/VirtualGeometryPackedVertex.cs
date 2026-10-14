using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace VirtualizedGeometry{
    /// <summary>C#とHLSLで共有する頂点(32 byte)。実行時生成clusterの頂点buffer(<see cref="VirtualGeometryClusterSource"/>)がこの形で持つ。</summary>
    [Serializable,StructLayout(LayoutKind.Sequential,Pack=4)]
    public struct VirtualGeometryPackedVertex{
        public const int Stride=32;
        public Vector3 Position;
        public Vector3 Normal;
        public Vector2 UV;

        public VirtualGeometryPackedVertex(Vector3 position,Vector3 normal,Vector2 uv){
            this.Position=position;
            this.Normal=normal;
            this.UV=uv;
        }
    }
}
