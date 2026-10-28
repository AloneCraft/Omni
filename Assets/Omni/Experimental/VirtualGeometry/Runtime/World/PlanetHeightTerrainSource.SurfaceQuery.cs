using System;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World{
    public sealed partial class PlanetHeightTerrainSource{
        /// <summary>
        /// 指定levelの描画と同じ頂点の三角形から高さを求める。生成済みを要求する場合は、接地領域を登録してから呼ぶ。
        /// 入力待ちをReadyへ置き換えず、全帯域のTrySampleHeightとは明示的に分離する。
        /// </summary>
        public bool TrySampleMeshHeight(in LogicalVector3 point,int level,bool requireResident,out double height){
            height=0;
            if(this.Selector==null||level<0||level>Math.Min(62,this.MaximumLevel)||
                !point.X.TryToDouble(out double x)||!point.Y.TryToDouble(out double y)||!point.Z.TryToDouble(out double z)){return false;}
            PlanetCellKey key=PlanetCellLocator.KeyAt(x,y,z,level);
            if(requireResident&&!this.IsReady(in key)){return false;}
            PlanetCellFrame frame=this.Selector.Frame(in key);
            ReadOnlySpan<double> input=default;
            if(this.cellHeights!=null){
                PlanetCellHeightStatus status=this.cellHeights.TryGetRingHeights(in key,float.MaxValue*0.5f,this.ringHeights,this.ringShading,out _);
                if(status==PlanetCellHeightStatus.Pending||status==PlanetCellHeightStatus.Unavailable){return false;}
                if(status==PlanetCellHeightStatus.Ready){input=this.ringHeights;}
            }
            return PlanetMeshSurfaceSampler.TrySample(in frame,this.radius,CellQuads,this.heights,input,in point,out height,this.Selector.QuadArc(level));
        }
    }
}
