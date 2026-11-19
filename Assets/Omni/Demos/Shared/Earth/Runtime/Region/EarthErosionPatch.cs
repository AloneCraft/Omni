using System;

namespace Omni.Earth{
    /// <summary>
    /// 侵食の結果(降りる場所の周りの、緯度経度の点の格子)。行 0 が北端、列 0 が西端。点の間隔は南北も東西も <see cref="CellMeters"/>(m)。
    /// 高さ(m)のほかに、崩れた石と土の厚さ(m)と、水の集まり(0〜1)を持つ。
    /// 高さは、見ている細かさ(メッシュの間隔)に合わせて粗くした段(1 段ごとに間隔 2 倍)から読み、段の間はなめらかに混ぜる
    /// (細かい溝を粗いメッシュの頂点で飛び飛びに拾わない。全体の起伏の帯域の重みと同じ考え方)。
    /// 読み込んだ後は変わらないので、複数のスレッドから読める。
    /// </summary>
    public sealed class EarthErosionPatch{
        private const double MetersPerDegree=Math.PI/180.0*EarthDefinition.RadiusMeters;
        /// <summary>高さの段の数(0 段が元の格子)。</summary>
        public const int Levels=7;

        private readonly float[][] heights;
        private readonly int[] sizes;
        private readonly float[] loose,flow;

        public int Points{get;}
        public double CellMeters{get;}
        public double North{get;}
        public double West{get;}
        public double LatitudeStep{get;}
        public double LongitudeStep{get;}
        public double FeatherMeters{get;}
        public double South=>this.North-(this.Points-1)*this.LatitudeStep;
        public double East=>this.West+(this.Points-1)*this.LongitudeStep;
        public float MinimumHeight{get;}
        public float MaximumHeight{get;}

        /// <param name="heights">高さ(m)。points × points、行 0 が北。</param>
        /// <param name="loose">崩れた石と土の厚さ(m)。</param>
        /// <param name="flow">水の集まり(0〜1)。</param>
        public EarthErosionPatch(EarthErosionSettings settings,float[] heights,float[] loose,float[] flow){
            if(settings==null){throw new ArgumentNullException(nameof(settings));}
            int n=settings.Points;
            if(heights==null||heights.Length!=n*n||loose==null||loose.Length!=n*n||flow==null||flow.Length!=n*n){throw new ArgumentException("侵食の結果の大きさが合いません。");}
            this.Points=n;
            this.CellMeters=settings.CellMeters;
            this.FeatherMeters=settings.FeatherMeters;
            Frame(settings,out double north,out double west,out double latitudeStep,out double longitudeStep);
            this.North=north;this.West=west;this.LatitudeStep=latitudeStep;this.LongitudeStep=longitudeStep;
            this.loose=loose;this.flow=flow;
            this.heights=new float[Levels][];this.sizes=new int[Levels];
            this.heights[0]=heights;this.sizes[0]=n;
            for(int k=1;k<Levels;k++){this.heights[k]=Reduce(this.heights[k-1],this.sizes[k-1],out this.sizes[k]);}
            float minimum=float.MaxValue,maximum=float.MinValue;
            foreach(float h in heights){
                if(!float.IsFinite(h)){throw new ArgumentException("侵食の結果に数でない値があります。");}
                minimum=Math.Min(minimum,h);maximum=Math.Max(maximum,h);
            }
            this.MinimumHeight=minimum;this.MaximumHeight=maximum;
        }

        /// <summary>格子の北端・西端と点の間隔(度)。東西の間隔は中心の緯度で m に合わせる。</summary>
        public static void Frame(EarthErosionSettings settings,out double north,out double west,out double latitudeStep,out double longitudeStep){
            latitudeStep=settings.CellMeters/MetersPerDegree;
            longitudeStep=latitudeStep/Math.Cos(settings.CenterLatitude*Math.PI/180.0);
            double half=(settings.Points-1)*0.5;
            north=settings.CenterLatitude+half*latitudeStep;
            west=settings.CenterLongitude-half*longitudeStep;
        }

        /// <summary>点 (row, column) の緯度経度(度)。</summary>
        public static void PointLatitudeLongitude(EarthErosionSettings settings,double row,double column,out double latitude,out double longitude){
            Frame(settings,out double north,out double west,out double latitudeStep,out double longitudeStep);
            latitude=north-row*latitudeStep;longitude=west+column*longitudeStep;
        }

        // 点の格子を半分にする([1, 2, 1] / 4 の重みで、1 点おき)。端は端の値を繰り返す。
        private static float[] Reduce(float[] source,int size,out int reduced){
            reduced=(size-1)/2+1;
            int r=reduced;
            var result=new float[r*r];
            for(int y=0;y<r;y++){
                int sy=2*y;
                for(int x=0;x<r;x++){
                    int sx=2*x;
                    double sum=0;
                    for(int j=-1;j<=1;j++){
                        int yy=Math.Clamp(sy+j,0,size-1);
                        double wy=j==0?2:1;
                        for(int i=-1;i<=1;i++){
                            int xx=Math.Clamp(sx+i,0,size-1);
                            sum+=wy*(i==0?2:1)*source[yy*size+xx];
                        }
                    }
                    result[y*r+x]=(float)(sum/16.0);
                }
            }
            return result;
        }

        public bool Contains(double latitude,double longitude)=>latitude<=this.North&&latitude>=this.South&&longitude>=this.West&&longitude<=this.East;

        /// <summary>範囲の縁から内側の距離による重み(外は 0、内側 <see cref="FeatherMeters"/> より奥は 1。なめらか)。</summary>
        public double EdgeWeight(double latitude,double longitude){
            double north=(this.North-latitude)*MetersPerDegree,south=(latitude-this.South)*MetersPerDegree;
            double scale=MetersPerDegree*Math.Cos(latitude*Math.PI/180.0);
            double west=(longitude-this.West)*scale,east=(this.East-longitude)*scale;
            double t=Math.Clamp(Math.Min(Math.Min(north,south),Math.Min(west,east))/this.FeatherMeters,0.0,1.0);
            return t*t*(3-2*t);
        }

        /// <summary>
        /// 高さ(m)。spacingMeters はメッシュの間隔(0 なら元の格子)。間隔が点の間隔の 2^k 倍なら k 段目を読み、段の間は混ぜる。
        /// 範囲の外は端の値(呼ぶ側が <see cref="EdgeWeight"/> を掛ける)。
        /// </summary>
        public double SampleHeight(double latitude,double longitude,double spacingMeters){
            double row=(this.North-latitude)/this.LatitudeStep,column=(longitude-this.West)/this.LongitudeStep;
            double level=spacingMeters>this.CellMeters?Math.Min(Math.Log(spacingMeters/this.CellMeters,2.0),Levels-1):0.0;
            int k=(int)Math.Floor(level);
            double t=level-k;
            double value=this.Bicubic(k,row,column);
            if(t>0&&k+1<Levels){value+=(this.Bicubic(k+1,row,column)-value)*t;}
            return value;
        }

        private double Bicubic(int level,double row,double column){
            float[] values=this.heights[level];
            int n=this.sizes[level];
            double scale=1.0/(1<<level);
            double y=row*scale,x=column*scale;
            int iy=(int)Math.Floor(y),ix=(int)Math.Floor(x);
            double ty=y-iy,tx=x-ix;
            CatmullRom(tx,out double x0,out double x1,out double x2,out double x3);
            CatmullRom(ty,out double y0,out double y1,out double y2,out double y3);
            double result=0;
            for(int j=0;j<4;j++){
                int yy=Math.Clamp(iy+j-1,0,n-1)*n;
                double wy=j==0?y0:j==1?y1:j==2?y2:y3;
                double rowSum=x0*values[yy+Math.Clamp(ix-1,0,n-1)]+x1*values[yy+Math.Clamp(ix,0,n-1)]+x2*values[yy+Math.Clamp(ix+1,0,n-1)]+x3*values[yy+Math.Clamp(ix+2,0,n-1)];
                result+=wy*rowSum;
            }
            return result;
        }

        private static void CatmullRom(double t,out double w0,out double w1,out double w2,out double w3){
            double t2=t*t,t3=t2*t;
            w0=-0.5*t3+t2-0.5*t;w1=1.5*t3-2.5*t2+1.0;w2=-1.5*t3+2.0*t2+0.5*t;w3=0.5*t3-0.5*t2;
        }

        /// <summary>点 (row, column) の高さ(m、元の格子)。</summary>
        public float HeightAt(int row,int column)=>this.heights[0][row*this.Points+column];
        /// <summary>点 (row, column) の崩れた石と土の厚さ(m)。</summary>
        public float LooseAt(int row,int column)=>this.loose[row*this.Points+column];
        /// <summary>点 (row, column) の水の集まり(0〜1)。</summary>
        public float FlowAt(int row,int column)=>this.flow[row*this.Points+column];

        /// <summary>
        /// GPU の画像: 高さ(R16、高さ m = <see cref="MinimumHeight"/> + (<see cref="MaximumHeight"/> − 最小) × 読んだ値)と、
        /// 崩れた石と水の集まり(RG16: R = 厚さ ÷ <paramref name="looseMeters"/>、G = 水の集まり)。どちらも mip あり(2×2 の平均)。
        /// 画素 (c, r) の中心が点 (r, c)。
        /// </summary>
        public void CreateTextures(double looseMeters,out UnityEngine.Texture2D height,out UnityEngine.Texture2D maps){
            int n=this.Points;
            double range=Math.Max(this.MaximumHeight-this.MinimumHeight,1e-3);
            var h=new float[n*n];var a=new float[n*n];var b=new float[n*n];
            for(int i=0;i<h.Length;i++){
                h[i]=(float)((this.heights[0][i]-this.MinimumHeight)/range);
                a[i]=(float)Math.Clamp(this.loose[i]/looseMeters,0.0,1.0);
                b[i]=Math.Clamp(this.flow[i],0f,1f);
            }
            height=new UnityEngine.Texture2D(n,n,UnityEngine.TextureFormat.R16,true,true){
                name="EarthErosionHeight",wrapMode=UnityEngine.TextureWrapMode.Clamp,filterMode=UnityEngine.FilterMode.Trilinear,hideFlags=UnityEngine.HideFlags.DontSave};
            maps=new UnityEngine.Texture2D(n,n,UnityEngine.TextureFormat.RG16,true,true){
                name="EarthErosionMaps",wrapMode=UnityEngine.TextureWrapMode.Clamp,filterMode=UnityEngine.FilterMode.Trilinear,hideFlags=UnityEngine.HideFlags.DontSave};
            int w=n,level=0;
            while(true){
                var h16=new ushort[w*w];var ab=new byte[w*w*2];
                for(int i=0;i<w*w;i++){
                    h16[i]=(ushort)Math.Round(Math.Clamp(h[i],0f,1f)*65535.0);
                    ab[2*i]=(byte)Math.Round(Math.Clamp(a[i],0f,1f)*255.0);ab[2*i+1]=(byte)Math.Round(Math.Clamp(b[i],0f,1f)*255.0);
                }
                height.SetPixelData(h16,level);maps.SetPixelData(ab,level);
                if(w==1||level+1>=height.mipmapCount){break;}
                int next=Math.Max(1,w/2);
                h=Half(h,w,next);a=Half(a,w,next);b=Half(b,w,next);
                w=next;level++;
            }
            height.Apply(false,true);maps.Apply(false,true);
        }

        // 次の mip(Unity の大きさの決まり: 幅 / 2 の切り捨て)。2×2 の平均。
        private static float[] Half(float[] source,int size,int next){
            var result=new float[next*next];
            for(int y=0;y<next;y++){
                int y0=Math.Min(2*y,size-1),y1=Math.Min(2*y+1,size-1);
                for(int x=0;x<next;x++){
                    int x0=Math.Min(2*x,size-1),x1=Math.Min(2*x+1,size-1);
                    result[y*next+x]=0.25f*(source[y0*size+x0]+source[y0*size+x1]+source[y1*size+x0]+source[y1*size+x1]);
                }
            }
            return result;
        }
    }
}
