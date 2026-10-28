using System;
using System.Collections.Generic;
using Omni.Streaming;
using VirtualGeometry.World;

namespace VirtualGeometry.Streaming{
    public sealed partial class StreamedCellHeightSource{
        private sealed class Ring{
            public readonly PlanetCellMeshBuilder Builder;
            public readonly double[] X,Y,Z;
            public Ring(int n){Builder=new PlanetCellMeshBuilder(n);int count=(n+3)*(n+3);X=new double[count];Y=new double[count];Z=new double[count];}
        }
        private readonly Dictionary<int,Ring> variableRings=new Dictionary<int,Ring>();
        /// <summary>同じquad間隔になる64格子の階層。細かい側は最大階層のpinだけを行い、供給元へ委ねる。</summary>
        public PlanetCellHeightStatus TryGetRingHeights(in PlanetCellFrame frame,int gridQuads,float priority,double[] ringHeights,double[] shadingHeights,out bool hasShading){
            hasShading=false;var key=frame.Key;
            if(gridQuads==64){return TryGetRingHeights(in key,priority,ringHeights,shadingHeights,out hasShading);}
            if(gridQuads!=8&&gridQuads!=16){throw new ArgumentOutOfRangeException(nameof(gridQuads));}
            int count=(gridQuads+3)*(gridQuads+3),shift=gridQuads==8?3:2;
            if(ringHeights==null||ringHeights.Length<count||shadingHeights!=null&&shadingHeights.Length<count){throw new ArgumentException("variable grid arrays must hold the entire halo");}
            bool fine=key.Level>maximumLevel+shift;
            int sampleLevel=fine?maximumLevel:Math.Max(0,key.Level-shift);
            if(!variableRings.TryGetValue(gridQuads,out var ring)){ring=new Ring(gridQuads);variableRings.Add(gridQuads,ring);}
            ring.Builder.GridDirections(in frame,1,ring.X,ring.Y,ring.Z);
            bool pending=false,unavailable=false;
            // Nが小さいほどhaloは物理的に広い。元tileの端のclampで代用せず、その点の主tileを確保する。
            for(int point=0;point<count;point++){
                var status=RequestGridAtLevel(ring.X[point],ring.Y[point],ring.Z[point],sampleLevel,priority,out _);
                pending|=status==PlanetCellHeightStatus.Pending;unavailable|=status==PlanetCellHeightStatus.Unavailable;
            }
            if(unavailable){return PlanetCellHeightStatus.Unavailable;}if(pending){return PlanetCellHeightStatus.Pending;}
            if(fine){return PlanetCellHeightStatus.NotProvided;}
            for(int point=0;point<count;point++){
                RequestGridAtLevel(ring.X[point],ring.Y[point],ring.Z[point],sampleLevel,priority,out var tile);
                if(!TryGetPinned(in tile,out var grid)||grid.Side!=67||!CubeGridMap.TryExtendedGrid(ring.X[point],ring.Y[point],ring.Z[point],tile.Face,sampleLevel,64,out double u,out double v)){return PlanetCellHeightStatus.Unavailable;}
                u-=tile.X*64.0;v-=tile.Y*64.0;
                ringHeights[point]=StreamedPlanetHeightProvider.Interpolate(grid,u,v);
                if(shadingHeights!=null){shadingHeights[point]=StreamedPlanetHeightProvider.Interpolate(grid,u,v,true);hasShading|=grid.HasShading;}
            }
            ReadyQueries++;return PlanetCellHeightStatus.Ready;
        }
        /// <summary>主tileの同定とpin。main thread専用で、隣tileのhaloによる近似を行わない。</summary>
        internal PlanetCellHeightStatus RequestGridAtLevel(double x,double y,double z,int level,float priority,out StreamKey key){
            key=default;
            if(level<0||level>maximumLevel||CubeGridMap.FacesNearestFirst(x,y,z,faceOrder)==0){return PlanetCellHeightStatus.Unavailable;}
            int face=faceOrder[0];
            if(!CubeGridMap.TryExtendedGrid(x,y,z,face,level,64,out double u,out double v)){return PlanetCellHeightStatus.Unavailable;}
            long last=(1L<<level)-1;
            key=new StreamKey(layer,face,level,(uint)Math.Clamp((long)Math.Floor(u/64),0,last),(uint)Math.Clamp((long)Math.Floor(v/64),0,last));
            return EnsurePinned(in key,priority);
        }
        internal PlanetCellHeightStatus RequestPinnedGrid(in StreamKey key,float priority)=>EnsurePinned(in key,priority);
    }
}
