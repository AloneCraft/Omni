using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omni.Moon.Editor{
    /// <summary>
    /// 地面の POM の高さテクスチャ(RHalf、<see cref="MoonDefinition.PomTextureSize"/> 画素の正方形、1 周期 <see cref="MoonDefinition.PomPeriodMeters"/> m で継ぎ目なく繰り返す)を作る。
    /// 中身は、実寸の高さ場(m): 小さなクレーター(半径 3〜16 cm の冪分布、深さ/直径 ≈ 0.18 × 風化、縁の盛り上がりつき)と、小石(半径 4 mm〜5 cm、凸)と、細かい起伏(周期的な勾配ノイズ、波長 4 mm〜0.5 m)。
    /// 最も高い所を 1、最も深い所を 0 に正規化して(外れ値は両端の 0.1% で切る)、ミップ全段つきの生のバイト列として書く。
    /// 実際の深さ(m)は shader の _MoonPomParams.y(<see cref="MoonDefinition.PomDepthMeters"/>)で決まる。結果は決定的(乱数の種が固定)。
    /// 出力: Assets/Omni/Demos/Moon/Resources/MoonPomHeight.bytes(TextAsset。実行時に <see cref="MoonDefinition.PomHeightResource"/> で読む。
    /// MoonStreamingSettings は MoonStreaming.cs の中にありファイル名と一致しないため、資産の参照(m_Script)が結ばれない。そこに参照を持たせず Resources にした)。
    /// </summary>
    public static class MoonPomHeightBuilder{
        public const string BytesPath="Assets/Omni/Demos/Moon/Resources/MoonPomHeight.bytes";
        /// <summary>
        /// 小石(粗層の 1 周期 = 2.048 m 四方に置く数と半径 m)。累積数 N(>r) ∝ r^-2.5。礫(半径 3〜10 mm、テクセル 2 mm の 1.5〜5 個分)と、小石(半径 1〜6 cm、半径 1 cm 以上が約 13 個/m²)の 2 群
        /// (アポロ 11 の足跡写真の土の部分: 1 m 四方に 1〜3 cm の小石が十数個、細かい礫が一面に散らばる)。
        /// </summary>
        private static readonly (int count,double minimumRadius,double maximumRadius)[] PebbleGroups={(900,0.003,0.010),(55,0.010,0.060)};
        private const string PreviewFolder="TestResults/Streaming/moon-pom";

#if OMNI_DEVELOPMENT
        [MenuItem("Window/Omni Development/Moon/Build POM Height")]
#endif
        public static void Build(){
            int size=MoonDefinition.PomTextureSize;
            double texel=MoonDefinition.PomPeriodMeters/size;
            float[] field=new float[size*size];
            AddRoughness(field,size);
            AddCraters(field,size,texel);
            // 正規化(0.1% と 99.9% で切る)。小石は正規化のあとに足す(頂が面 = 1 で止まる。足してから正規化すると、大きな石の頂が 99.9% で切られて平らになり、他の起伏の高さも圧縮される)。
            float[] sorted=(float[])field.Clone();
            Array.Sort(sorted);
            float low=sorted[(int)(sorted.Length*0.001)],high=sorted[(int)(sorted.Length*0.999)];
            for(int i=0;i<field.Length;i++){field[i]=Mathf.Clamp01((field[i]-low)/(high-low));}
            AddPebbles(field,size,texel,MoonDefinition.PomPeriodMeters,high-low,20261023);
            var half=new ushort[size*size];
            var dither=new System.Random(20261024);
            double sum=0;
            for(int i=0;i<field.Length;i++){
                float h=Mathf.Clamp01(field[i]);
                sum+=h;
                half[i]=ToHalfDithered(h,dither);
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

        /// <summary>
        /// 細層(周期 <see cref="MoonDefinition.PomFinePeriodMeters"/>、<see cref="MoonDefinition.PomFineTextureSize"/>² RHalf)。目の高さ 1 cm(1 画素 0.0145 mm)で、粗層(2 mm/テクセル)が
        /// 130 倍に拡大されてぼけるのを補う。粗層と同じ累積数 N(>r) ∝ r⁻² の冪分布・同じ形を、半径 2〜10 mm へ縮めたもの(密度は粗層 143/m² @ 3 cm から外挿して約 130 個/周期)。
        /// 出力: Assets/Omni/Demos/Moon/Resources/MoonPomHeightFine.bytes(粗層は変えない)。
        /// </summary>
#if OMNI_DEVELOPMENT
        [MenuItem("Window/Omni Development/Moon/Build POM Height (fine layers)")]
#endif
        public static void BuildFineLayers(){
            // 細層の起伏の最短の波長は 1 mm(周期 64 mm の 1/64)。以前は 0.25 mm(最終 octave 8)まで入れて、目の高さ 1 cm(テクセルが約 4 画素)で、勾配ノイズの等高線が
            // 傾き 0.25(14°)の細かい輪(指紋のような模様)になった。1 mm より細かい粒は微層(周期 4 mm)が受け持つ。
            BuildLayer(FineBytesPath,MoonDefinition.PomFineTextureSize,MoonDefinition.PomFinePeriodMeters,roughnessFirstOctave:2,roughnessLastOctave:6,
                craterCount:130,minimumRadius:0.002,maximumRadius:0.010,seed:20261022);
            BuildLayer(MicroBytesPath,MoonDefinition.PomMicroTextureSize,MoonDefinition.PomMicroPeriodMeters,roughnessFirstOctave:1,roughnessLastOctave:7,
                craterCount:0,minimumRadius:0.0001,maximumRadius:0.0005,seed:20261023);   // 微層は粒(等方なノイズ)だけ。縁つきの小クレーターは、目の高さ 1 cm で同心円の「指紋」に見えた。
        }

        public static void BuildFineLayersCommandLine(){
            try{BuildFineLayers();EditorApplication.Exit(0);}
            catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}
        }

        public const string FineBytesPath="Assets/Omni/Demos/Moon/Resources/MoonPomHeightFine.bytes";
        public const string MicroBytesPath="Assets/Omni/Demos/Moon/Resources/MoonPomHeightMicro.bytes";

        /// <summary>
        /// 1 層の高さテクスチャ(周期 periodMeters で継ぎ目なく繰り返す)を作って bytesPath へ書く。粗層と同じ作り: 周期的な勾配ノイズ(Hurst 0.55、波長 0.5 m で振幅 2 cm からの冪)+ 小クレーター
        /// (深さ/直径 ≈ 0.18 × 風化)。最も高い所を 1、最も深い所を 0 に正規化する。shader の深さ(m)は <c>MoonDefinition.Pom*DepthMeters</c> で別に決める。
        /// </summary>
        private static void BuildLayer(string bytesPath,int size,double periodMeters,int roughnessFirstOctave,int roughnessLastOctave,int craterCount,double minimumRadius,double maximumRadius,int seed){
            double texel=periodMeters/size;
            float[] field=new float[size*size];
            AddRoughness(field,size,periodMeters,roughnessFirstOctave,roughnessLastOctave);
            AddCraters(field,size,texel,periodMeters,craterCount,minimumRadius,maximumRadius,seed,rimHeight:0.04);
            float[] sorted=(float[])field.Clone();
            Array.Sort(sorted);
            float low=sorted[(int)(sorted.Length*0.001)],high=sorted[(int)(sorted.Length*0.999)];
            var half=new ushort[size*size];
            var dither=new System.Random(20261024);
            double sum=0;
            for(int i=0;i<field.Length;i++){
                float h=Mathf.Clamp01((field[i]-low)/(high-low));
                sum+=h;
                half[i]=ToHalfDithered(h,dither);
            }
            var texture=new Texture2D(size,size,TextureFormat.RHalf,true,true);
            texture.SetPixelData(half,0);
            texture.Apply(true,false);
            byte[] bytes=texture.GetRawTextureData();
            Directory.CreateDirectory(Path.GetDirectoryName(bytesPath));
            File.WriteAllBytes(bytesPath,bytes);
            UnityEngine.Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(bytesPath,ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("[Moon] POM layer built: "+bytesPath+" "+bytes.Length+" bytes, period "+periodMeters+" m, range(m) "+(high-low).ToString("0.000000")+" (physical peak-to-pit), mean level "+(sum/field.Length).ToString("0.000"));
        }

        // 周期的な勾配ノイズの足し合わせ。波長 = 周期/格子数。Hurst 0.55(振幅 ∝ 波長^0.55)、実寸で波長 0.5 m の振幅を 2 cm とする。
        private static void AddRoughness(float[] field,int size)=>AddRoughness(field,size,MoonDefinition.PomPeriodMeters,2,9);

        private static void AddRoughness(float[] field,int size,double period,int firstOctave,int lastOctave){
            const double hurst=0.55,amplitudeAtHalfMeter=0.02;
            for(int octave=firstOctave;octave<=lastOctave;octave++){
                int cells=1<<octave;                 // 粗層: 4(波長 0.5 m)〜512(波長 4 mm)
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

        private static void AddCraters(float[] field,int size,double texel)=>AddCraters(field,size,texel,MoonDefinition.PomPeriodMeters,600,0.03,0.16,20261019);

        private static void AddCraters(float[] field,int size,double texel,double period,int count,double minimumRadius,double maximumRadius,int seed,double rimHeight=0.12){
            var random=new System.Random(seed);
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
                        z+=rimHeight*depth*Math.Exp(-Math.Pow((rho-1.0)/0.25,2));
                        int ix=(int)Math.Floor(cx/texel)+dx,iy=(int)Math.Floor(cy/texel)+dy;
                        ix=((ix%size)+size)%size;iy=((iy%size)+size)%size;
                        field[iy*size+ix]+=(float)z;
                    }
                }
            }
        }

        /// <summary>
        /// 小石(土に半ば埋まって突き出た、丸い塊)を、平均の高さより上に出る凸として足す(面が最上面の約束の中で、小石の頂が面に届く)。形は楕円の半球(軸比 0.7〜1、向きは乱数)、
        /// 高さは半径の 1.0〜1.6 倍を、物体の高さ場の圧縮(実寸の山谷の差を深さ 3 cm に縮める)を見込んだ値として足し(頂は面 = 1 で止まる)、縁は急(球より角ばる)、まわりの土は少し沈む(小石が土を押しのけた縁)。累積数 N(>r) ∝ r^-2.5(月面の岩のサイズ分布の傾き)。周期的に繋がる(端をまたいで巻き戻す)。
        /// </summary>
        private static void AddPebbles(float[] field,int size,double texel,double period,double physicalRange,int seed){
            var random=new System.Random(seed);
            foreach(var group in PebbleGroups){AddPebbleGroup(field,size,texel,period,physicalRange,group.count,group.minimumRadius,group.maximumRadius,random);}
        }

        // field は正規化済み(0〜1)。小石の高さ(m)を physicalRange(正規化の幅 = 実寸の山谷の差)で割って足し、面(1)で止める。
        private static void AddPebbleGroup(float[] field,int size,double texel,double period,double physicalRange,int count,double minimumRadius,double maximumRadius,System.Random random){
            const double exponent=2.5;
            double floor=Math.Pow(minimumRadius/maximumRadius,exponent);
            for(int n=0;n<count;n++){
                double u=random.NextDouble()*(1.0-floor)+floor;
                double radius=minimumRadius/Math.Pow(u,1.0/exponent);
                double height=radius*(1.0+0.6*random.NextDouble())/physicalRange;
                double axis=0.7+0.3*random.NextDouble(),angle=random.NextDouble()*Math.PI;
                double cosine=Math.Cos(angle),sine=Math.Sin(angle);
                double cx=random.NextDouble()*period,cy=random.NextDouble()*period;
                int reach=(int)Math.Ceiling(radius*1.6/texel);
                for(int dy=-reach;dy<=reach;dy++){
                    for(int dx=-reach;dx<=reach;dx++){
                        double px=(dx+0.5)*texel,py=(dy+0.5)*texel;
                        double along=(px*cosine+py*sine)/radius,across=(-px*sine+py*cosine)/(radius*axis);
                        double rho=Math.Sqrt(along*along+across*across);
                        if(rho>1.6){continue;}
                        double z=rho<=1.0?height*Math.Sqrt(1.0-rho*rho*rho):-0.12*height*Math.Exp(-Math.Pow((rho-1.0)/0.25,2));
                        int ix=(int)Math.Floor(cx/texel)+dx,iy=(int)Math.Floor(cy/texel)+dy;
                        ix=((ix%size)+size)%size;iy=((iy%size)+size)%size;
                        field[iy*size+ix]=Mathf.Clamp01(field[iy*size+ix]+(float)z);
                    }
                }
            }
        }

        /// <summary>
        /// 高さ h(0〜1)を half(11 bit の精度)にする。丸めるだけだと、緩やかな斜面が等高線の段になり、倍率の高い近景(目の高さ 1 cm)で、法線(隣のテクセルとの差)の段が同心円の筋(指紋のような輪)に見える。
        /// 丸める前に、1 ULP の三角分布の揺らぎを足して(ディザ)、段を細かい粒に散らす(高さの誤差は 1 ULP 以下で、深さ 3 cm の粗層でも 15 µm)。
        /// </summary>
        private static ushort ToHalfDithered(float h,System.Random random){
            if(h<=0f){return 0;}
            double ulp=Math.Pow(2.0,Math.Floor(Math.Log(h,2.0))-10.0);
            double noise=(random.NextDouble()+random.NextDouble()-1.0)*ulp;
            return (ushort)Unity.Mathematics.math.f32tof16(Mathf.Clamp01((float)(h+noise)));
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
