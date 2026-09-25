using System;

namespace Omni.EarthToMoon2{
    /// <summary>
    /// 地上アンカーの架空の火山島(太平洋赤道、経度-150)の配置契約です。生成器・高さ上書き層・シェーダーが同じ値を使います。
    /// 島座標は施設パッド中心を原点とする東(E)・北(N)のメートルで、海面(高さ0)の球面上の弧長です。
    /// 高さ格子は南西端から東へi、北へjの行優先(j*Resolution+i)で、格子点(i,j)は(E,N)=(-HalfExtent+i*Cell,-HalfExtent+j*Cell)です。
    /// </summary>
    public static class EarthToMoon2IslandLayout{
        /// <summary>生成規則を変えたら上げます。生成物の再作成とキャッシュ識別子の更新に使います。</summary>
        public const int GeneratorVersion=2;
        public const int Seed=20260925;
        public const int Resolution=2049;
        public const double CellMeters=5;
        public const double HalfExtentMeters=(Resolution-1)*CellMeters/2;
        /// <summary>
        /// 施設パッドの平坦半径。基礎とエプロン(半径900m)と外周スカートを覆うため、計画の700mより広く取ります。
        /// この半径の内側は海抜EarthPadElevationちょうどで、外側PadBlendMetersで自然地形へつなぎます。
        /// </summary>
        public const double PadRadiusMeters=920,PadBlendMeters=200;
        /// <summary>島の重心(山体と海岸線の基準)。パッドから東へ1100m。生成器と受入ショット(S3)が使います。</summary>
        public const double CenterEastMeters=1100,CenterNorthMeters=0;
        /// <summary>高さ格子が表す範囲の上限と下限(メートル)。外洋斜面は解析関数で-4500m付近まで下がります。</summary>
        public const double MaximumHeightMeters=1000,MinimumHeightMeters=-5000;
        /// <summary>高さ上書き層の外周で自然標高へ戻す幅(メートル)。</summary>
        public const double FeatherMeters=320;
        /// <summary>シェーダー用テクスチャ(アルベド・マスク・高さ)の一辺。格子の範囲を同じ間隔(5m)の画素中心で覆います。</summary>
        public const int TextureSize=2048;
        /// <summary>高さテクスチャ(16bit)の符号化範囲。水深と汀線の判定に十分な範囲だけを持ちます。</summary>
        public const double TextureHeightMin=-200,TextureHeightMax=1000;

        /// <summary>格子座標(浮動小数の添字)を島座標から求めます。</summary>
        public static double GridX(double east)=>(east+HalfExtentMeters)/CellMeters;
        public static double GridY(double north)=>(north+HalfExtentMeters)/CellMeters;
        public static double East(double gridX)=>gridX*CellMeters-HalfExtentMeters;
        public static double North(double gridY)=>gridY*CellMeters-HalfExtentMeters;

        /// <summary>パッド造成の重み。1でパッド面、0で自然地形です。</summary>
        public static double PadWeight(double east,double north){
            double r=Math.Sqrt(east*east+north*north);
            if(r<=PadRadiusMeters){return 1;}
            double t=Math.Clamp((r-PadRadiusMeters)/PadBlendMeters,0,1);
            return 1-t*t*(3-2*t);
        }

        /// <summary>
        /// 格子の高さをCatmull-Romで補間します。0.76m間隔のLOD頂点で5m格子の折れ目が出ないようにするためです。
        /// 範囲外は端の値で延長します。
        /// </summary>
        public static double SampleBicubic(Func<int,float> heights,int resolution,double gx,double gy){
            int x=(int)Math.Floor(gx),y=(int)Math.Floor(gy);
            double fx=gx-x,fy=gy-y;
            double result=0;
            for(int j=-1;j<=2;j++){
                int yy=Math.Clamp(y+j,0,resolution-1);
                double wy=CatmullRom(fy,j);
                double row=0;
                for(int i=-1;i<=2;i++){
                    int xx=Math.Clamp(x+i,0,resolution-1);
                    row+=CatmullRom(fx,i)*heights(yy*resolution+xx);
                }
                result+=wy*row;
            }
            return result;
        }
        private static double CatmullRom(double t,int tap){
            double t2=t*t,t3=t2*t;
            if(tap==-1){return 0.5*(-t3+2*t2-t);}
            if(tap==0){return 0.5*(3*t3-5*t2+2);}
            if(tap==1){return 0.5*(-3*t3+4*t2+t);}
            return 0.5*(t3-t2);
        }
    }
}
