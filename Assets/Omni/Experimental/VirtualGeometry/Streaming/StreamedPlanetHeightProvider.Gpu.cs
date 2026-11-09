using System;
using System.Collections.Generic;
using Omni.Streaming;
using VirtualGeometry.World;

namespace VirtualGeometry.Streaming{
    public sealed partial class StreamedPlanetHeightProvider{
        private readonly struct Segment{
            public readonly uint Tile;
            public readonly int Begin,End;
            public Segment(uint tile,int begin,int end){Tile=tile;Begin=begin;End=end;}
        }
        private readonly struct Region{
            public readonly StreamKey Key;
            public readonly Segment U,V;
            public Region(StreamKey key,Segment u,Segment v){Key=key;U=u;V=v;}
        }
        private static uint PrimaryTile(double value,int level)=>(uint)Math.Clamp((long)Math.Floor(value/64),0,(1L<<level)-1);
        private static List<Segment> TileSegments(int n,double center,double step,int level){
            var result=new List<Segment>();int start=-1;uint tile=PrimaryTile(center+(-1-n*.5)*step,level);
            for(int i=0;i<=n+1;i++){
                uint next=PrimaryTile(center+(i-n*.5)*step,level);
                if(next!=tile){result.Add(new Segment(tile,start,i));tile=next;start=i;}
            }
            result.Add(new Segment(tile,start,n+2));return result;
        }
        /// <summary>同じcube面の各主tileから、CPUと同じclampを持つ係数をコピーする。haloの不足はPending。</summary>
        public PlanetGpuHeightInputStatus PrepareGpuHeightInput(in PlanetCellFrame frame,int gridQuads,double spacingMeters,int maximumPatches,
            out PlanetGpuHeightBasis input,out string reason){
            input=null;reason=null;int n=gridQuads,level=source.MaximumLevel;var key=frame.Key;
            if((n!=8&&n!=16)||maximumPatches<1){reason="unsupported streamed GPU input shape";return PlanetGpuHeightInputStatus.Invalid;}
            int shift=n==8?3:2;
            if(key.Level<=level+shift){reason="baked cells use the variable-grid CPU source";return PlanetGpuHeightInputStatus.Unsupported;}
            var last=PlanetCellCoordinate.Last(key.Level);
            if(key.X.IsZero||key.Y.IsZero||key.X.Equals(last)||key.Y.Equals(last)){
                reason="cube-face crossing has a nonlinear coordinate map; CPU preserves its exact sampling";return PlanetGpuHeightInputStatus.Unsupported;
            }
            PlanetCellMeshBuilder.CenterDirection(in frame,out double x,out double y,out double z);
            if(!CubeGridMap.TryExtendedGrid(x,y,z,key.Face,level,64,out double centerU,out double centerV)){reason="streamed grid projection unavailable";return PlanetGpuHeightInputStatus.Invalid;}
            double step=64.0/n*Math.Pow(2,level-key.Level);
            var columns=TileSegments(n,centerU,step,level);var rows=TileSegments(n,centerV,step,level);var regions=new List<Region>();bool pending=false,unavailable=false;
            foreach(var row in rows){foreach(var column in columns){
                var tile=new StreamKey(source.Layer,key.Face,level,column.Tile,row.Tile);
                var status=source.RequestPinnedGrid(in tile,1);pending|=status==PlanetCellHeightStatus.Pending;unavailable|=status==PlanetCellHeightStatus.Unavailable;
                regions.Add(new Region(tile,column,row));
            }}
            if(unavailable){reason="streamed primary grid is unavailable";return PlanetGpuHeightInputStatus.Invalid;}
            if(pending){reason="waiting for streamed primary grids including halo";return PlanetGpuHeightInputStatus.Pending;}
            double reference=SampleHeightMeters(x,y,z,spacingMeters);
            if(!double.IsFinite(reference)){reason="streamed center is non-finite";return PlanetGpuHeightInputStatus.Invalid;}
            var patches=new List<PlanetGpuCubicPatch>();
            foreach(var region in regions){
                if(!source.TryGetPinned(in region.Key,out var grid)||grid.Side!=67){reason="streamed grid has an invalid layout";return PlanetGpuHeightInputStatus.Invalid;}
                if(!PlanetGpuCubicHeight.TryBuildRegion(grid.Heights,grid.Side,grid.Step,n,centerU-region.Key.X*64.0,centerV-region.Key.Y*64.0,step,reference,
                    maximumPatches-patches.Count,region.U.Begin,region.V.Begin,region.U.End,region.V.End,out var copied)){
                    reason="streamed GPU coefficient range or patch budget exceeded";return PlanetGpuHeightInputStatus.Unsupported;
                }
                patches.AddRange(copied);
            }
            // CPUのStreamedPlanetHeightProviderは陰影にもgeometry面を使う。別面はcoarse CellHeightsの契約にだけ属する。
            input=new PlanetGpuHeightBasis(reference,reference,patches.ToArray());return PlanetGpuHeightInputStatus.Ready;
        }
    }
}
