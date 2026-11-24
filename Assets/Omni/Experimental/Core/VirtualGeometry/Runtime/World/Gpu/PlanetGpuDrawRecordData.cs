using System.Runtime.InteropServices;
using Unity.Mathematics;
using UnityEngine;

namespace VirtualGeometry.World{
    /// <summary>G2球面アンカーに、持ち上げた原点から描画原点への差とLogical由来の単位方向を加える。</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct PlanetGpuDrawAnchor{
        internal const int Stride=96;
        internal PlanetGpuAnchor Sphere;
        internal Vector4 FromDrawShift,Direction;
    }
    /// <summary>割当/生成完了/親世代の変更時に差分更新するslotの値。Metrics=(heightShift,quadArc,0,exact/fixed flags)。</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct PlanetGpuSlotGeometry{
        internal const int Stride=64;
        internal Vector4 Bounds,Metrics,ParentOffset;
        internal uint4 Identity;
    }
    /// <summary>接地のCell原点−描画原点をLogicalで引いた正本。Identity=(slot世代,pool epoch,view,anchor revision)。</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct PlanetGpuExactOrigin{
        internal const int Stride=32;
        internal Vector4 FromDraw;
        internal uint4 Identity;
    }
    /// <summary>frameの有限な容量とstamp。選択数自体はGPU state[5]から読む。</summary>
    internal readonly struct PlanetGpuDrawRecordView{
        internal readonly int Capacity,PoolCapacity,AnchorCount,ExactCapacity,GridQuads,MaximumLevel,Shape;
        internal readonly uint Epoch,View,Cut,AnchorRevision;
        internal PlanetGpuDrawRecordView(int capacity,int poolCapacity,int anchorCount,int exactCapacity,int n,int maximumLevel,int shape,uint epoch,uint view,uint cut,uint anchors){
            Capacity=capacity;PoolCapacity=poolCapacity;AnchorCount=anchorCount;ExactCapacity=exactCapacity;GridQuads=n;MaximumLevel=maximumLevel;Shape=shape;Epoch=epoch;View=view;Cut=cut;AnchorRevision=anchors;
        }
    }
}
