using System;
using System.Collections.Generic;
using Omni.Streaming;
using VirtualGeometry.World;
namespace VirtualGeometry.Streaming{
    public sealed partial class StreamedCellHeightSource:IPlanetCellHeightBoundsSource{
        private readonly Dictionary<StreamKey,(double,double)> coarseHeightRanges=new Dictionary<StreamKey,(double,double)>();
        public PlanetCellHeightStatus GetHeightRange(in PlanetCellKey key,int gridQuads,out double minimum,out double maximum){
            minimum=maximum=0;if(gridQuads!=64)return PlanetCellHeightStatus.Pending;
            if(key.Level>this.maximumLevel)return PlanetCellHeightStatus.NotProvided;
            if(!CellKeyMap.TryToStreamKey(this.layer,in key,out var stream))return PlanetCellHeightStatus.Unavailable;
            if(this.coarseHeightRanges.TryGetValue(stream,out var cached)){minimum=cached.Item1;maximum=cached.Item2;return PlanetCellHeightStatus.Ready;}
            // 取得要求は作らず、すでにresidentなpayloadだけを短時間借りる。
            if(!this.host.TryAcquire(stream,out var lease))return PlanetCellHeightStatus.Pending;
            using(lease){
                if(!(lease.Payload is CellHeightGrid grid))return PlanetCellHeightStatus.Unavailable;
                minimum=double.PositiveInfinity;maximum=double.NegativeInfinity;
                foreach(short value in grid.Heights){double h=value*(double)grid.Step;minimum=Math.Min(minimum,h);maximum=Math.Max(maximum,h);}
            }
            if(!PlanetHeightBounds.Valid(minimum,maximum))return PlanetCellHeightStatus.Unavailable;
            if(this.coarseHeightRanges.Count>=8192)this.coarseHeightRanges.Clear();this.coarseHeightRanges[stream]=(minimum,maximum);return PlanetCellHeightStatus.Ready;
        }
    }
    /// <summary>Catmull-RomをBezier制御点へ写し、補間値の凸包で囲う。元の格子を変更しない。</summary>
    public static class StreamedCubicHeightBounds{
        public static bool TryRange(CellHeightGrid grid,double minU,double minV,double maxU,double maxV,out double minimum,out double maximum){
            minimum=double.PositiveInfinity;maximum=double.NegativeInfinity;
            if(grid==null||grid.Side!=67||!double.IsFinite(minU)||!double.IsFinite(minV)||!double.IsFinite(maxU)||!double.IsFinite(maxV)||minU< -1||minV< -1||maxU>65||maxV>65||minU>maxU||minV>maxV)return false;
            int u0=Math.Clamp((int)Math.Floor(minU),-1,64),u1=Math.Clamp((int)Math.Floor(maxU),-1,64),v0=Math.Clamp((int)Math.Floor(minV),-1,64),v1=Math.Clamp((int)Math.Floor(maxV),-1,64);
            Span<double> rows=stackalloc double[16];double amplitude=0;
            for(int v=v0;v<=v1;v++)for(int u=u0;u<=u1;u++){
                double lowU=Math.Clamp(minU-u,0,1),highU=Math.Clamp(maxU-u,0,1),lowV=Math.Clamp(minV-v,0,1),highV=Math.Clamp(maxV-v,0,1);
                for(int j=0;j<4;j++){
                    int y=Math.Clamp(v-1+j,-1,65)+1;double step=grid.Step;
                    double p0=grid.Heights[y*67+Math.Clamp(u-1,-1,65)+1]*step,p1=grid.Heights[y*67+Math.Clamp(u,-1,65)+1]*step,p2=grid.Heights[y*67+Math.Clamp(u+1,-1,65)+1]*step,p3=grid.Heights[y*67+Math.Clamp(u+2,-1,65)+1]*step;
                    amplitude=Math.Max(amplitude,Math.Max(Math.Max(Math.Abs(p0),Math.Abs(p1)),Math.Max(Math.Abs(p2),Math.Abs(p3))));
                    Restrict(p1,p1+(p2-p0)/6,p2-(p3-p1)/6,p2,lowU,highU,out rows[j*4],out rows[j*4+1],out rows[j*4+2],out rows[j*4+3]);
                }
                for(int i=0;i<4;i++){
                    double a=rows[4+i],b=a+(rows[8+i]-rows[i])/6,c=rows[8+i]-(rows[12+i]-rows[4+i])/6,d=rows[8+i];
                    Restrict(a,b,c,d,lowV,highV,out a,out b,out c,out d);
                    minimum=Math.Min(minimum,Math.Min(Math.Min(a,b),Math.Min(c,d)));maximum=Math.Max(maximum,Math.Max(Math.Max(a,b),Math.Max(c,d)));
                }
            }
            double padding=1e-6+amplitude*1e-12;
            minimum-=padding;maximum+=padding;return PlanetHeightBounds.Valid(minimum,maximum);
        }
        private static double Lerp(double a,double b,double t)=>a+(b-a)*t;
        // de Casteljauで[low, high]の部分曲線へ制限する。返した4点の凸包がこの区間だけを囲う。
        private static void Restrict(double a,double b,double c,double d,double low,double high,out double p0,out double p1,out double p2,out double p3){
            double ab=Lerp(a,b,low),bc=Lerp(b,c,low),cd=Lerp(c,d,low),abc=Lerp(ab,bc,low),bcd=Lerp(bc,cd,low);
            double start=Lerp(abc,bcd,low),t=low<1?Math.Clamp((high-low)/(1-low),0,1):0;
            double q0=Lerp(start,bcd,t),q1=Lerp(bcd,cd,t),q2=Lerp(cd,d,t),r0=Lerp(q0,q1,t),r1=Lerp(q1,q2,t);
            p0=start;p1=q0;p2=r0;p3=Lerp(r0,r1,t);
        }
    }
    public sealed partial class StreamedPlanetHeightProvider:IPlanetHeightBoundsSource{
        private readonly Dictionary<PlanetCellKey,(double,double)> localHeightRanges=new Dictionary<PlanetCellKey,(double,double)>();
        public bool TryGetHeightRange(in PlanetCellFrame frame,double spacing,out double minimum,out double maximum){
            minimum=maximum=0;var key=frame.Key;if(key.Level<=this.source.MaximumLevel)return false;
            if(this.localHeightRanges.TryGetValue(key,out var cached)){minimum=cached.Item1;maximum=cached.Item2;return true;}
            var last=PlanetCellCoordinate.Last(key.Level);if(key.X.IsZero||key.Y.IsZero||key.X.Equals(last)||key.Y.Equals(last))return false;
            var ancestor=key;while(ancestor.Level>this.source.MaximumLevel)ancestor=ancestor.Parent();
            if(!CellKeyMap.TryToStreamKey(this.source.Layer,in ancestor,out var stream)||!this.source.TryGetPinned(in stream,out var grid))return false;
            PlanetCellMeshBuilder.CenterDirection(in frame,out double x,out double y,out double z);
            if(!CubeGridMap.TryExtendedGrid(x,y,z,key.Face,this.source.MaximumLevel,64,out double u,out double v))return false;
            double half=32*Math.Pow(2,this.source.MaximumLevel-key.Level),epsilon=1e-10+Math.Max(Math.Abs(u),Math.Abs(v))*1e-13;u-=stream.X*64.0;v-=stream.Y*64.0;
            double minU=Math.Max(-1,u-half-epsilon),minV=Math.Max(-1,v-half-epsilon),maxU=Math.Min(65,u+half+epsilon),maxV=Math.Min(65,v+half+epsilon);
            if(!StreamedCubicHeightBounds.TryRange(grid,minU,minV,maxU,maxV,out minimum,out maximum))return false;
            if(this.localHeightRanges.Count>=8192)this.localHeightRanges.Clear();this.localHeightRanges[key]=(minimum,maximum);return true;
        }
    }
}
