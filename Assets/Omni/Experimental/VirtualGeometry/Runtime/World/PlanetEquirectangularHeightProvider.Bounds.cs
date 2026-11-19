using System;
namespace VirtualGeometry.World{
    public sealed partial class PlanetEquirectangularHeightProvider:IPlanetHeightBoundsSource{
        public bool TryGetHeightRange(in PlanetCellFrame frame,double spacing,out double minimum,out double maximum){
            minimum=double.PositiveInfinity;maximum=double.NegativeInfinity;
            PlanetCellMeshBuilder.CenterDirection(in frame,out double x,out double y,out double z);double latitude=Math.Asin(Math.Clamp(y,-1,1)),longitude=Math.Atan2(z,x),angle=PlanetHeightBounds.AngularRadius(frame.Key.Level);
            double minV=.5-Math.Min(Math.PI*.5,latitude+angle)/Math.PI,maxV=.5-Math.Max(-Math.PI*.5,latitude-angle)/Math.PI;
            bool all=angle>=Math.PI*.5||Math.Abs(latitude)+angle>=Math.PI*.5;
            double delta=all?Math.PI:Math.Asin(Math.Clamp(Math.Sin(angle)/Math.Cos(latitude),0,1));
            double minU=(longitude-delta)/(2*Math.PI)+.5,maxU=(longitude+delta)/(2*Math.PI)+.5;
            double mip=spacing>0?Math.Log(spacing/this.TexelMeters,2):0;if(!double.IsFinite(mip))mip=0;mip=Math.Clamp(mip,0,this.levels.Length-1);
            int lower=(int)Math.Floor(mip),upper=(int)Math.Ceiling(mip);
            if(!this.TryBilinearRange(lower,minU,minV,maxU,maxV,out minimum,out maximum)||
                !this.TryBilinearRange(upper,minU,minV,maxU,maxV,out double upperMin,out double upperMax)){
                minimum=-this.MaximumAbsoluteHeightMeters;maximum=this.MaximumAbsoluteHeightMeters;return true;
            }
            double blend=mip-lower;minimum+=(upperMin-minimum)*blend;maximum+=(upperMax-maximum)*blend;
            double padding=1e-6+this.MaximumAbsoluteHeightMeters*1e-12;minimum-=padding;maximum+=padding;return PlanetHeightBounds.Valid(minimum,maximum);
        }
        private bool TryBilinearRange(int level,double minU,double minV,double maxU,double maxV,out double minimum,out double maximum){
            minimum=double.PositiveInfinity;maximum=double.NegativeInfinity;
            int w=this.widths[level],h=this.heights[level];double minX=minU*w-.5,maxX=maxU*w-.5,minY=minV*h-.5,maxY=maxV*h-.5;
            int x0=(int)Math.Floor(minX),x1=(int)Math.Floor(maxX),y0=(int)Math.Floor(minY),y1=(int)Math.Floor(maxY);
            if((long)(x1-x0+1)*(y1-y0+1)>4096)return false;
            var grid=this.levels[level];
            for(int j=y0;j<=y1;j++)for(int i=x0;i<=x1;i++){
                int left=((i%w)+w)%w,right=(((i+1)%w)+w)%w,top=Math.Clamp(j,0,h-1),bottom=Math.Clamp(j+1,0,h-1);
                double a=grid[top*w+left],b=grid[top*w+right],c=grid[bottom*w+left],d=grid[bottom*w+right];
                double lowX=Math.Clamp(minX-i,0,1),highX=Math.Clamp(maxX-i,0,1),lowY=Math.Clamp(minY-j,0,1),highY=Math.Clamp(maxY-j,0,1);
                for(int corner=0;corner<4;corner++){
                    double tx=(corner&1)==0?lowX:highX,ty=(corner&2)==0?lowY:highY;
                    double upper=a+(b-a)*tx,lower=c+(d-c)*tx,value=upper+(lower-upper)*ty;
                    minimum=Math.Min(minimum,value);maximum=Math.Max(maximum,value);
                }
            }
            return true;
        }
    }
}
