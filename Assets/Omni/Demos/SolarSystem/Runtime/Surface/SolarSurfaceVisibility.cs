using System;
namespace Omni.SolarSystem.Surface{
    /// <summary>画素マスクは左下原点（画素中心はindex+0.5）、投影中心は左上原点の連続座標。可視性の補助証拠であり明るさの品質評価ではない。</summary>
    public static class SolarSurfaceVisibility{
        public static bool SupportsTarget(bool[] mask,int width,int height,double centerX,double centerY,double radius){
            if(mask==null||width<=0||height<=0||(long)width*height!=mask.Length||!double.IsFinite(centerX)||!double.IsFinite(centerY)||!double.IsFinite(radius)||radius<2||centerX<0||centerX>=width||centerY<0||centerY>=height)return false;
            // 3x3全隣接がlitのcore mask。1px細線は残らず、円板内部は1px erosionされる。
            var core=new bool[mask.Length];
            for(int y=1;y<height-1;y++)for(int x=1;x<width-1;x++){
                bool all=true;
                for(int ny=y-1;ny<=y+1&&all;ny++)for(int nx=x-1;nx<=x+1;nx++)if(!mask[ny*width+nx]){all=false;break;}
                core[y*width+x]=all;
            }
            double cy=height-centerY,r=radius*1.1+2;
            if(centerX-r<0||cy-r<0||centerX+r>=width||cy+r>=height)return false;
            int x0=Math.Max(0,(int)Math.Floor(centerX-r)),x1=Math.Min(width-1,(int)Math.Ceiling(centerX+r));
            int y0=Math.Max(0,(int)Math.Floor(cy-r)),y1=Math.Min(height-1,(int)Math.Ceiling(cy+r));
            var seen=new bool[mask.Length];var queue=new int[(x1-x0+1)*(y1-y0+1)];
            for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++){
                int start=y*width+x;double dx=x+.5-centerX,dy=y+.5-cy;
                if(seen[start]||!core[start]||dx*dx+dy*dy>r*r)continue;
                int head=0,tail=0,minX=x,maxX=x,minY=y,maxY=y,count=0;double sumX=0,sumY=0;bool crossesBoundary=false;queue[tail++]=start;seen[start]=true;
                while(head<tail){int i=queue[head++],px=i%width,py=i/width;count++;sumX+=px+.5;sumY+=py+.5;minX=Math.Min(minX,px);maxX=Math.Max(maxX,px);minY=Math.Min(minY,py);maxY=Math.Max(maxY,py);
                    for(int ny=py-1;ny<=py+1;ny++)for(int nx=px-1;nx<=px+1;nx++){
                        if(nx<0||nx>=width||ny<0||ny>=height)continue;int n=ny*width+nx;double nx0=nx+.5-centerX,ny0=ny+.5-cy;
                        if(core[n]&&nx0*nx0+ny0*ny0>r*r){crossesBoundary=true;continue;}
                        if(nx<x0||nx>x1||ny<y0||ny>y1)continue;
                        if(!seen[n]&&core[n]){seen[n]=true;queue[tail++]=n;}
                    }
                }
                int bw=maxX-minX+1,bh=maxY-minY+1;
                double centroidX=sumX/count-centerX,centroidY=sumY/count-cy;
                if(!crossesBoundary&&count>=Math.Max(6,Math.PI*radius*radius*.20)&&count<=Math.PI*radius*radius*1.10&&
                    centroidX*centroidX+centroidY*centroidY<=radius*radius*.45*.45&&bw>=radius*.5&&bh>=radius*.5&&count>=bw*bh*.12)return true;
            }
            return false;
        }
    }
}
