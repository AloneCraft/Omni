using System;

namespace VirtualGeometry.World{
    /// <summary>
    /// 正距円筒(緯度経度)の格子の標高(m)を、方向から求める供給元(<see cref="IPlanetHeightProvider"/>)。
    /// 格子は北の行から南へ、経度 −180° の列から東へ、画素の中心が格子点(LOLA などの全球の地図の並び)。
    /// 方向の規約: +Y が北極、+X が経度 0°、+Z が経度 +90°(経度 = atan2(z, x)、緯度 = asin(y))。別の規約の天体は、呼び出し側で軸を入れ替える。
    /// 帯域制限: 格子を 2×2 ずつ平均した mip を作り、メッシュの間隔が赤道の 1 画素より広いときは、間隔に合う 2 つの mip を補間する
    /// (粗い Cell が細かい起伏を拾って遠景がちらつかない。間隔 0 は元の格子の双線形補間)。
    /// 値は呼び出し側が持つ配列から作り(コピーする)、作った後は変えない。スレッドから同時に呼んでよい。
    /// </summary>
    public sealed partial class PlanetEquirectangularHeightProvider:IThreadSafePlanetHeightProvider{
        private readonly float[][] levels;
        private readonly int[] widths,heights;
        private readonly double radius;

        public int Width=>this.widths[0];
        public int Height=>this.heights[0];
        public int MipCount=>this.levels.Length;
        public double MaximumAbsoluteHeightMeters{get;}
        /// <summary>赤道での 1 画素の大きさ(m)。</summary>
        public double TexelMeters=>2*Math.PI*this.radius/this.widths[0];

        public PlanetEquirectangularHeightProvider(float[] values,int width,int height,double radiusMeters){
            if(values==null){throw new ArgumentNullException(nameof(values));}
            if(width<2||height<2||values.Length!=width*height){throw new ArgumentException("格子の大きさが値の数と合いません。");}
            if(!(radiusMeters>0)){throw new ArgumentOutOfRangeException(nameof(radiusMeters));}
            this.radius=radiusMeters;
            int count=1;
            for(int w=width,h=height;w>=4&&h>=4&&(w%2==0)&&(h%2==0);w/=2,h/=2){count++;}
            this.levels=new float[count][];this.widths=new int[count];this.heights=new int[count];
            this.levels[0]=(float[])values.Clone();this.widths[0]=width;this.heights[0]=height;
            double maximum=0;
            foreach(float value in values){
                if(float.IsNaN(value)||float.IsInfinity(value)){throw new ArgumentException("格子に有限でない値があります。");}
                maximum=Math.Max(maximum,Math.Abs(value));
            }
            this.MaximumAbsoluteHeightMeters=maximum;
            for(int level=1;level<count;level++){
                int w=this.widths[level-1]/2,h=this.heights[level-1]/2;
                float[] source=this.levels[level-1];int sw=this.widths[level-1];
                var target=new float[w*h];
                for(int y=0;y<h;y++){
                    for(int x=0;x<w;x++){
                        int a=(2*y)*sw+2*x,b=a+sw;
                        target[y*w+x]=(float)(((double)source[a]+source[a+1]+source[b]+source[b+1])*0.25);
                    }
                }
                this.levels[level]=target;this.widths[level]=w;this.heights[level]=h;
            }
        }

        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            double longitude=Math.Atan2(unitZ,unitX);
            double latitude=Math.Asin(Math.Clamp(unitY,-1.0,1.0));
            double u=longitude/(2*Math.PI)+0.5;
            double v=0.5-latitude/Math.PI;
            if(!(spacingMeters>0)){return this.Sample(0,u,v);}
            double level=Math.Log(spacingMeters/this.TexelMeters,2.0);
            if(!(level>0)){return this.Sample(0,u,v);}
            int last=this.levels.Length-1;
            if(level>=last){return this.Sample(last,u,v);}
            int lower=(int)Math.Floor(level);
            double t=level-lower;
            double a=this.Sample(lower,u,v),b=this.Sample(lower+1,u,v);
            return a+(b-a)*t;
        }

        // mip level の格子の双線形補間(経度は巡回、緯度は端で止める)。u・v は 0〜1(画素の中心は (i+0.5)/w)。
        private double Sample(int level,double u,double v){
            int w=this.widths[level],h=this.heights[level];
            float[] grid=this.levels[level];
            double x=u*w-0.5,y=v*h-0.5;
            double fx=Math.Floor(x),fy=Math.Floor(y);
            double tx=x-fx,ty=y-fy;
            int x0=(int)fx,y0=(int)fy;
            int x1=x0+1,y1=y0+1;
            x0=((x0%w)+w)%w;x1=((x1%w)+w)%w;
            y0=Math.Clamp(y0,0,h-1);y1=Math.Clamp(y1,0,h-1);
            double a=grid[y0*w+x0],b=grid[y0*w+x1],c=grid[y1*w+x0],d=grid[y1*w+x1];
            double top=a+(b-a)*tx,bottom=c+(d-c)*tx;
            return top+(bottom-top)*ty;
        }

        /// <summary>格子を 2×2 ずつ平均して半分の大きさにする(大きな実データを小さくして持つとき)。幅と高さは偶数。</summary>
        public static float[] Downsample(float[] values,int width,int height,out int halfWidth,out int halfHeight){
            if(values==null||width%2!=0||height%2!=0||values.Length!=width*height){throw new ArgumentException("幅と高さは偶数で、値の数と合うこと。");}
            halfWidth=width/2;halfHeight=height/2;
            var result=new float[halfWidth*halfHeight];
            for(int y=0;y<halfHeight;y++){
                for(int x=0;x<halfWidth;x++){
                    int a=(2*y)*width+2*x,b=a+width;
                    result[y*halfWidth+x]=(float)(((double)values[a]+values[a+1]+values[b]+values[b+1])*0.25);
                }
            }
            return result;
        }
    }
}
