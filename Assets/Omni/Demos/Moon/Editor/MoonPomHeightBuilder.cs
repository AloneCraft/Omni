using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omni.Moon.Editor{
    /// <summary>
    /// 地面の POM の高さテクスチャ(RHalf、<see cref="MoonDefinition.PomTextureSize"/> 画素の正方形、1 周期 <see cref="MoonDefinition.PomPeriodMeters"/> m で継ぎ目なく繰り返す)を作る。
    /// 中身は、実寸の高さ場(m): 小さなクレーター(半径 3〜16 cm の冪分布、深さ/直径 ≈ 0.18 × 風化、縁の盛り上がりつき)と、細かい起伏(周期的な勾配ノイズ、波長 4 mm〜0.5 m)。
    /// 最も高い所を 1、最も深い所を 0 に正規化して(外れ値は両端の 0.1% で切る)、ミップ全段つきの生のバイト列として書く。
    /// 実際の深さ(m)は shader の _MoonPomParams.y(<see cref="MoonDefinition.PomDepthMeters"/>)で決まる。結果は決定的(乱数の種が固定)。
    /// 出力: Assets/Omni/Demos/Moon/Resources/MoonPomHeight.bytes(TextAsset。実行時に <see cref="MoonDefinition.PomHeightResource"/> で読む。
    /// MoonStreamingSettings は MoonStreaming.cs の中にありファイル名と一致しないため、資産の参照(m_Script)が結ばれない。そこに参照を持たせず Resources にした)。
    /// </summary>
    public static class MoonPomHeightBuilder{
        public const string BytesPath="Assets/Omni/Demos/Moon/Resources/MoonPomHeight.bytes";
        private const string PreviewFolder="TestResults/Streaming/moon-pom";

        [MenuItem("Window/Omni Development/Moon/Build POM Height")]
        public static void Build(){
            int size=MoonDefinition.PomTextureSize;
            double texel=MoonDefinition.PomPeriodMeters/size;
            float[] field=new float[size*size];
            AddRoughness(field,size);
            AddCraters(field,size,texel);
            // 正規化(0.1% と 99.9% で切る)。
            float[] sorted=(float[])field.Clone();
            Array.Sort(sorted);
            float low=sorted[(int)(sorted.Length*0.001)],high=sorted[(int)(sorted.Length*0.999)];
            var half=new ushort[size*size];
            double sum=0;
            for(int i=0;i<field.Length;i++){
                float h=Mathf.Clamp01((field[i]-low)/(high-low));
                sum+=h;
                half[i]=(ushort)Unity.Mathematics.math.f32tof16(h);
            }
            var texture=new Texture2D(size,size,TextureFormat.RHalf,true,true);
            texture.SetPixelData(half,0);
            texture.Apply(true,false);
            byte[] bytes=texture.GetRawTextureData();
            Directory.CreateDirectory(Path.GetDirectoryName(BytesPath));
            File.WriteAllBytes(BytesPath,bytes);
            WritePreview(half,size);
            UnityEngine.Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(BytesPath,ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("[Moon] POM height built: "+bytes.Length+" bytes, range(m) "+(high-low).ToString("0.0000")+" (physical peak-to-pit), mean level "+(sum/field.Length).ToString("0.000"));
        }

        public static void BuildCommandLine(){
            try{Build();EditorApplication.Exit(0);}
            catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}
        }

        // 周期的な勾配ノイズの足し合わせ。波長 = 周期/格子数。Hurst 0.55(振幅 ∝ 波長^0.55)、実寸で波長 0.5 m の振幅を 2 cm とする。
        private static void AddRoughness(float[] field,int size){
            const double hurst=0.55,amplitudeAtHalfMeter=0.02;
            double period=MoonDefinition.PomPeriodMeters;
            for(int octave=2;octave<=9;octave++){
                int cells=1<<octave;                 // 4(波長 0.5 m)〜512(波長 4 mm)
                double wavelength=period/cells;
                double amplitude=amplitudeAtHalfMeter*Math.Pow(wavelength/0.5,hurst);
                uint seed=0x9e3779b9u*(uint)(octave+1);
                for(int y=0;y<size;y++){
                    double fy=(double)y/size*cells;
                    for(int x=0;x<size;x++){
                        double fx=(double)x/size*cells;
                        field[y*size+x]+=(float)(amplitude*GradientNoise(fx,fy,cells,seed));
                    }
                }
            }
        }

        private static void AddCraters(float[] field,int size,double texel){
            var random=new System.Random(20261019);
            double period=MoonDefinition.PomPeriodMeters;
            const double minimumRadius=0.03,maximumRadius=0.16;
            int count=600;
            for(int n=0;n<count;n++){
                // 累積数 N(>r) ∝ r^-2 の冪分布(下限と上限で切る)。
                double u=random.NextDouble()*(1.0-Math.Pow(minimumRadius/maximumRadius,2))+Math.Pow(minimumRadius/maximumRadius,2);
                double radius=minimumRadius/Math.Sqrt(u);
                double depth=0.18*2*radius*(0.4+0.6*random.NextDouble());   // 深さ/直径 ≈ 0.18、風化で浅い
                double cx=random.NextDouble()*period,cy=random.NextDouble()*period;
                int reach=(int)Math.Ceiling(radius*1.6/texel);
                for(int dy=-reach;dy<=reach;dy++){
                    for(int dx=-reach;dx<=reach;dx++){
                        double px=(dx+0.5)*texel,py=(dy+0.5)*texel;
                        double rho=Math.Sqrt(px*px+py*py)/radius;
                        if(rho>1.6){continue;}
                        double z=0;
                        if(rho<=1.0){z=-depth*(1.0-rho*rho);}
                        z+=0.12*depth*Math.Exp(-Math.Pow((rho-1.0)/0.25,2));
                        int ix=(int)Math.Floor(cx/texel)+dx,iy=(int)Math.Floor(cy/texel)+dy;
                        ix=((ix%size)+size)%size;iy=((iy%size)+size)%size;
                        field[iy*size+ix]+=(float)z;
                    }
                }
            }
        }

        // 周期 cells の 2 次元勾配ノイズ(範囲はおよそ −1〜1)。
        private static double GradientNoise(double x,double y,int cells,uint seed){
            int ix=(int)Math.Floor(x),iy=(int)Math.Floor(y);
            double fx=x-ix,fy=y-iy;
            double sx=Fade(fx),sy=Fade(fy);
            double n00=Corner(ix,iy,fx,fy,cells,seed),n10=Corner(ix+1,iy,fx-1,fy,cells,seed);
            double n01=Corner(ix,iy+1,fx,fy-1,cells,seed),n11=Corner(ix+1,iy+1,fx-1,fy-1,cells,seed);
            double a=n00+(n10-n00)*sx,b=n01+(n11-n01)*sx;
            return (a+(b-a)*sy)*1.4142;
        }

        private static double Fade(double t)=>t*t*t*(t*(t*6-15)+10);

        private static double Corner(int ix,int iy,double dx,double dy,int cells,uint seed){
            uint h=Hash((uint)(((ix%cells)+cells)%cells),(uint)(((iy%cells)+cells)%cells),seed);
            double angle=h*(2.0*Math.PI/4294967296.0);
            return Math.Cos(angle)*dx+Math.Sin(angle)*dy;
        }

        private static uint Hash(uint x,uint y,uint seed){
            uint h=seed^(x*0x27d4eb2du)^(y*0x165667b1u);
            h^=h>>15;h*=0x2c1b3c6du;h^=h>>12;h*=0x297a2d39u;h^=h>>15;
            return h;
        }

        private static void WritePreview(ushort[] half,int size){
            Directory.CreateDirectory(PreviewFolder);
            var preview=new Texture2D(size,size,TextureFormat.RGBA32,false,true);
            var pixels=new Color32[size*size];
            for(int i=0;i<pixels.Length;i++){
                byte v=(byte)Mathf.Clamp(Mathf.RoundToInt(Unity.Mathematics.math.f16tof32(half[i])*255f),0,255);
                pixels[i]=new Color32(v,v,v,255);
            }
            preview.SetPixels32(pixels);preview.Apply();
            File.WriteAllBytes(Path.Combine(PreviewFolder,"pom-height.png"),ImageConversion.EncodeToPNG(preview));
            UnityEngine.Object.DestroyImmediate(preview);
        }
    }
}
