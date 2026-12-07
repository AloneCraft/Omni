using System;
using System.Collections.Generic;
using Omni.Streaming;

namespace Omni.StreamingInspector{
    /// <summary>試験台の「カメラ」。世界(0〜1 の正方形)の中心と拡大率(0 = 世界全体、+1 ごとに視野の幅が半分)。</summary>
    public struct InspectorCamera{
        public double CenterX,CenterY;
        public double Zoom;

        public InspectorCamera(double centerX,double centerY,double zoom){this.CenterX=centerX;this.CenterY=centerY;this.Zoom=zoom;}

        /// <summary>視野の半分の幅(世界の幅に対する割合)。</summary>
        public double HalfSize=>0.5*Math.Pow(2.0,-this.Zoom);

        public void Clamp(double maximumZoom){
            this.Zoom=Math.Max(0.0,Math.Min(maximumZoom,this.Zoom));
            double half=this.HalfSize;
            this.CenterX=Math.Max(half<0.5?half:0.5,Math.Min(half<0.5?1.0-half:0.5,this.CenterX));
            this.CenterY=Math.Max(half<0.5?half:0.5,Math.Min(half<0.5?1.0-half:0.5,this.CenterY));
        }
    }

    /// <summary>
    /// カメラ → 関心(欲しいキーと優先度)。視野が約 <see cref="TilesAcross"/> マス幅になる階層(視野の階層)のマスを、中心に近いほど高い優先度で欲しがり、
    /// その外周の先読み(低い優先度)と、粗い階層の覆うマス(最も高い優先度。細かいマスが届くまで粗いマスで描くため)も欲しがる。
    /// </summary>
    public static class InterestMath{
        public const double TilesAcross=4.0;
        public const float AncestorPriority=900f;
        public const float ViewPriority=500f;
        public const float RingPriority=100f;

        /// <summary>視野の階層(0〜maximumLevel)。</summary>
        public static int ViewLevel(double zoom,int maximumLevel){
            int level=(int)Math.Round(zoom+Math.Log(TilesAcross,2.0));
            return Math.Max(0,Math.Min(maximumLevel,level));
        }

        /// <summary>階層 level で視野(カメラ)が覆うマスの範囲(外周 margin マスを含む。階層の外へは出ない)。</summary>
        public static void TileRange(in InspectorCamera camera,int level,int margin,out uint x0,out uint y0,out uint x1,out uint y1){
            double count=Math.Pow(2.0,level);
            double half=camera.HalfSize;
            long last=(long)count-1;
            long ax=(long)Math.Floor((camera.CenterX-half)*count)-margin,bx=(long)Math.Floor((camera.CenterX+half-1e-12)*count)+margin;
            long ay=(long)Math.Floor((camera.CenterY-half)*count)-margin,by=(long)Math.Floor((camera.CenterY+half-1e-12)*count)+margin;
            x0=(uint)Math.Max(0,Math.Min(last,ax));x1=(uint)Math.Max(0,Math.Min(last,bx));
            y0=(uint)Math.Max(0,Math.Min(last,ay));y1=(uint)Math.Max(0,Math.Min(last,by));
        }

        /// <summary>
        /// 関心を output へ追加する(先に Clear しない)。視野の階層のマス、外周 ringMargin マス、粗い階層(視野と重なるマス)。
        /// 1 回に出すマスの数は maximumTiles まで(超える分は低い優先度から捨てる)。
        /// </summary>
        public static void Compute(uint layer,int face,int maximumLevel,in InspectorCamera camera,int ringMargin,int maximumTiles,List<KeyValuePair<StreamKey,float>> output){
            int level=ViewLevel(camera.Zoom,maximumLevel);
            int start=output.Count;
            double count=Math.Pow(2.0,level);
            // 視野の階層と外周。
            TileRange(in camera,level,ringMargin,out uint rx0,out uint ry0,out uint rx1,out uint ry1);
            TileRange(in camera,level,0,out uint vx0,out uint vy0,out uint vx1,out uint vy1);
            for(uint y=ry0;y<=ry1;y++){
                for(uint x=rx0;x<=rx1;x++){
                    bool inView=x>=vx0&&x<=vx1&&y>=vy0&&y<=vy1;
                    double dx=(x+0.5)/count-camera.CenterX,dy=(y+0.5)/count-camera.CenterY;
                    float distance=(float)(Math.Sqrt(dx*dx+dy*dy)*count);
                    float priority=(inView?ViewPriority:RingPriority)-distance;
                    output.Add(new KeyValuePair<StreamKey,float>(new StreamKey(layer,face,level,x,y),priority));
                }
            }
            // 粗い階層(視野と重なるマス)。
            for(int coarse=level-1;coarse>=0;coarse--){
                TileRange(in camera,coarse,0,out uint cx0,out uint cy0,out uint cx1,out uint cy1);
                for(uint y=cy0;y<=cy1;y++){
                    for(uint x=cx0;x<=cx1;x++){
                        output.Add(new KeyValuePair<StreamKey,float>(new StreamKey(layer,face,coarse,x,y),AncestorPriority-(level-coarse)));
                    }
                }
            }
            if(maximumTiles>0&&output.Count-start>maximumTiles){
                output.Sort(start,output.Count-start,PriorityDescending.Instance);
                output.RemoveRange(start+maximumTiles,output.Count-start-maximumTiles);
            }
        }

        private sealed class PriorityDescending:IComparer<KeyValuePair<StreamKey,float>>{
            public static readonly PriorityDescending Instance=new PriorityDescending();
            public int Compare(KeyValuePair<StreamKey,float> a,KeyValuePair<StreamKey,float> b){
                int byPriority=b.Value.CompareTo(a.Value);
                return byPriority!=0?byPriority:a.Key.CompareTo(b.Key);
            }
        }

        /// <summary>自動巡回: 経路の時刻 t(秒)でのカメラ。世界の端から端を、拡大・縮小を繰り返しながら回る(決定的)。</summary>
        public static InspectorCamera TourCamera(double seconds,double maximumZoom){
            double u=seconds/40.0;
            double zoom=0.5*maximumZoom*(1.0-Math.Cos(u*2.0*Math.PI))*0.5+0.0;
            zoom=Math.Max(0.0,Math.Min(maximumZoom,zoom*1.6));
            double cx=0.5+0.38*Math.Sin(u*2.0*Math.PI*0.75+0.4);
            double cy=0.5+0.38*Math.Sin(u*2.0*Math.PI*1.0+1.7);
            var camera=new InspectorCamera(cx,cy,zoom);
            camera.Clamp(maximumZoom);
            return camera;
        }
    }
}
