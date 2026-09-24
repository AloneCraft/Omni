using System;
using Layout=Omni.EarthToMoon2.EarthToMoon2IslandLayout;

namespace Omni.EarthToMoon2.Editor{
    /// <summary>
    /// 島の生成結果から、地表シェーダー(E2IslandSurface.hlsl)が読む3枚のテクスチャ(Layout.TextureSize四方、5m間隔の画素中心)を焼きます。
    /// - アルベド(sRGB、A=島を重ねる重み): 陸は近景6層の平均アルベドをマスクで混ぜた色。水域は水柱の吸収を通した海底の色で、
    ///   深さ25〜60mで重みを0にして地球の昼画像(外洋)へ戻します。近景は同じ平均・同じ光学式を使うため、遠景と近景の色が一致します。
    /// - マスク(線形RGBA): 砂・岩・植生・サンゴ(残りは土)。
    /// - 高さ(16bit): 海抜をLayout.TextureHeightMin〜Maxで符号化。水深と濡れた砂の判定に使います。
    /// UnityEngineに依存しない純粋計算です。
    /// </summary>
    public static class EarthToMoon2IslandTextureBaker{
        /// <summary>水の拡散減衰係数(1/m、赤・緑・青)。澄んだ熱帯の海の値です。シェーダーと同じ値を使います。</summary>
        public static readonly double[] WaterAttenuation={0.35,0.065,0.035};
        /// <summary>焼き込み規則を変えたら上げます(ビルダーが焼き直しの判定に使います)。</summary>
        public const int BakeVersion=2;
        /// <summary>濡れた砂へ切り替える海抜(メートル)。シェーダーのsmoothstep(0.3,0.9)と同じです。</summary>
        public const double WetLow=0.3,WetHigh=0.9;

        /// <param name="data">島の生成結果。</param>
        /// <param name="layerMeans">近景6層(砂・濡れ砂・玄武岩・サンゴ・草地・土)の線形平均アルベド[層][RGB]。</param>
        /// <param name="ocean">外洋の見かけの線形反射率(RGB)。</param>
        public static void Bake(EarthToMoon2IslandData data,double[][] layerMeans,double[] ocean,out byte[] albedo,out byte[] mask,out ushort[] height){
            if(layerMeans==null||layerMeans.Length!=6){throw new ArgumentException("近景は6層です。",nameof(layerMeans));}
            int size=Layout.TextureSize;
            albedo=new byte[size*size*4];mask=new byte[size*size*4];height=new ushort[size*size];
            var weights=new double[4];
            for(int y=0;y<size;y++){
                for(int x=0;x<size;x++){
                    // 画素中心(x+0.5)*5mは格子点x+0.5に当たります。
                    double gx=x+0.5,gy=y+0.5;
                    double h=SampleHeight(data,gx,gy);
                    SampleMask(data,gx,gy,weights);
                    double[] color=LinearAlbedo(h,weights,layerMeans,ocean,out double alpha);
                    int k=(y*size+x)*4;
                    for(int c=0;c<3;c++){albedo[k+c]=ToByte(LinearToSrgb(color[c]));}
                    albedo[k+3]=ToByte(alpha);
                    for(int c=0;c<4;c++){mask[k+c]=ToByte(weights[c]);}
                    double encoded=(h-Layout.TextureHeightMin)/(Layout.TextureHeightMax-Layout.TextureHeightMin);
                    height[y*size+x]=(ushort)Math.Round(Math.Clamp(encoded,0,1)*65535);
                }
            }
        }

        /// <summary>海抜hとマスク(砂・岩・植生・サンゴ)から、焼き込みの線形アルベドと重みを求めます。</summary>
        public static double[] LinearAlbedo(double h,double[] weights,double[][] layerMeans,double[] ocean,out double alpha){
            double sand=weights[0],rock=weights[1],veg=weights[2],coral=weights[3];
            double soil=Math.Max(0,1-sand-rock-veg-coral);
            double wet=1-SmoothStep(WetLow,WetHigh,h);
            var color=new double[3];
            for(int c=0;c<3;c++){
                color[c]=sand*(1-wet)*layerMeans[0][c]+sand*wet*layerMeans[1][c]+rock*layerMeans[2][c]+coral*layerMeans[3][c]+veg*layerMeans[4][c]+soil*layerMeans[5][c];
            }
            alpha=1;
            if(h<0){
                double depth=-h;
                for(int c=0;c<3;c++){
                    double t=Math.Exp(-2*WaterAttenuation[c]*depth);
                    color[c]=ocean[c]*(1-t)+color[c]*t;
                }
                alpha=1-SmoothStep(25,60,depth);
            }
            return color;
        }

        private static double SampleHeight(EarthToMoon2IslandData data,double gx,double gy){
            int r=data.Resolution;
            int x=(int)Math.Floor(gx),y=(int)Math.Floor(gy);
            double fx=gx-x,fy=gy-y;
            double Read(int i,int j)=>data.Heights[Math.Clamp(j,0,r-1)*r+Math.Clamp(i,0,r-1)];
            return (Read(x,y)*(1-fx)+Read(x+1,y)*fx)*(1-fy)+(Read(x,y+1)*(1-fx)+Read(x+1,y+1)*fx)*fy;
        }
        private static void SampleMask(EarthToMoon2IslandData data,double gx,double gy,double[] result){
            int r=data.Resolution;
            int x=(int)Math.Floor(gx),y=(int)Math.Floor(gy);
            double fx=gx-x,fy=gy-y;
            for(int c=0;c<4;c++){
                double Read(int i,int j)=>data.Masks[(Math.Clamp(j,0,r-1)*r+Math.Clamp(i,0,r-1))*4+c]/255.0;
                result[c]=(Read(x,y)*(1-fx)+Read(x+1,y)*fx)*(1-fy)+(Read(x,y+1)*(1-fx)+Read(x+1,y+1)*fx)*fy;
            }
        }
        public static double LinearToSrgb(double v){
            v=Math.Clamp(v,0,1);
            if(v<=0.0031308){return v*12.92;}
            return 1.055*Math.Pow(v,1/2.4)-0.055;
        }
        public static double SrgbToLinear(double v){
            if(v<=0.04045){return v/12.92;}
            return Math.Pow((v+0.055)/1.055,2.4);
        }
        private static byte ToByte(double v)=>(byte)Math.Round(Math.Clamp(v,0,1)*255);
        private static double SmoothStep(double a,double b,double v){
            double t=Math.Clamp((v-a)/(b-a),0,1);
            return t*t*(3-2*t);
        }
    }
}
