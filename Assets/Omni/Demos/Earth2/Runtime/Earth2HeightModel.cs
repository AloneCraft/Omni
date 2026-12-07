using System;
using Unity.Mathematics;

namespace Omni.Earth2{
    /// <summary>
    /// Earth2 の地面の高さの式(DevelopmentDocs/Plans/0.2.0/Earth2Design.md の「高さ」)。シェーダー(Earth2Height.hlsl)と同じ式の CPU の写し。
    /// 高さ = 実際の地球の標高(GEBCO、約 14 km 間隔。4 点を自分でつなぐ) + 生成した細部(勾配ノイズを波長を半分ずつ <see cref="Octaves"/> 回重ねる)。
    /// 細部は山ほど大きく(GEBCO の標高で強さを決める)、山の所では尾根のとがった形を混ぜ、傾きが大きい所では細かい波を弱める。
    /// 使う標高のデータ(GEBCO 08 の陸の標高)は海の深さを持たず、海は 0 m。標高 30 m 未満(海と海岸)は細部を足さない。
    /// ノイズは画像を使わず、整数の hash から作る(GPU と CPU で同じ答え。画像のつなぎの 8 bit の精度の差が無い)。
    /// 波ごとの座標 = 回転 R^i ·(位置)/ 波長。GPU は目の位置の分を CPU が倍精度で求めた端数(格子 <see cref="LatticePeriod"/> の周期)で受け取り、目からの差を足す。
    /// 値だけの静的な関数と、読むだけの標高の配列(別スレッドから読んでよい)。
    /// </summary>
    public sealed class Earth2HeightModel{
        /// <summary>重ねる波の数と、最も長い波長(m)。波長は 1 回ごとに半分(最後は約 1.2 m)。</summary>
        public const int Octaves=15;
        public const double LongestWavelength=20000.0;
        /// <summary>細部の強さ: 波長 28 km で 800 m、波長が半分になるごとに 2^−0.75 倍(今の Earth の EarthDefinition と同じ山地の粗さ)。</summary>
        public const double ReferenceWavelength=28000.0,ReferenceAmplitude=800.0,Hurst=0.75;
        /// <summary>ノイズの格子の周期(格子の番号をこの数で巻く。2 の累乗)。</summary>
        public const int LatticePeriod=1024;
        /// <summary>細部を足す強さを決める標高(m): 海岸(この高さ未満)で 0、低地で <see cref="LowlandWeight"/>、山地(この高さ以上)で 1。</summary>
        public const double CoastMeters=30,LowlandMeters=300,MountainMeters=2500,LowlandWeight=0.1;
        /// <summary>地面の高さの上限の見積もり(m。GEBCO の最高 約 8.8 km + 細部)。</summary>
        public const double MaximumHeight=11000.0;
        /// <summary>頂点で使う波の細かさ(シェーダーの EARTH2_VERTEX_DETAIL_SCALE と同じ)。頂点の高さは spacing × この数 で求める。</summary>
        public const double VertexDetailScale=8.0;

        /// <summary>波ごとの回転(正規直交。Quilez の回転)。</summary>
        public static readonly double3x3 Rotation=new double3x3(
            0.00,0.80,0.60,
            -0.80,0.36,-0.48,
            -0.60,-0.48,0.64);

        private readonly float[] heights;
        public readonly int Width,Rows;
        public readonly double Radius;
        /// <summary>GEBCO の格子の最大の傾き(緯度 89 度まで。高さの範囲の見積もりに使う)。</summary>
        public readonly double GebcoSlope;
        private readonly double[] amplitudes=new double[Octaves];
        private readonly double[] wavelengths=new double[Octaves];
        private static readonly double3x3[] Powers=BuildPowers();

        /// <summary>heights: 北の行から南へ、経度 −180 度の列から東へ、float32 の m。</summary>
        public Earth2HeightModel(float[] heights,int width,int rows,double radius){
            if(heights==null||heights.Length!=width*rows){throw new ArgumentException("標高の数が寸法と合わない。");}
            this.heights=heights;this.Width=width;this.Rows=rows;this.Radius=radius;
            for(int i=0;i<Octaves;i++){this.wavelengths[i]=Wavelength(i);this.amplitudes[i]=Amplitude(i);}
            this.GebcoSlope=MeasureSlope();
        }

        /// <summary>生の bytes(float32 little endian)から作る。</summary>
        public static Earth2HeightModel FromBytes(byte[] bytes,int width,int rows,double radius){
            if(bytes==null||bytes.Length!=width*rows*4){throw new ArgumentException("標高のデータの大きさが寸法と合わない。");}
            var values=new float[width*rows];
            Buffer.BlockCopy(bytes,0,values,0,bytes.Length);
            return new Earth2HeightModel(values,width,rows,radius);
        }

        public float[] RawHeights=>this.heights;

        public static double Wavelength(int octave)=>LongestWavelength*Math.Pow(0.5,octave);
        public static double Amplitude(int octave)=>ReferenceAmplitude*Math.Pow(Wavelength(octave)/ReferenceWavelength,Hurst);

        /// <summary>R^i(波 i の回転)。</summary>
        public static double3x3 RotationPower(int octave)=>Powers[octave];

        private static double3x3[] BuildPowers(){
            var result=new double3x3[Octaves];
            double3x3 m=double3x3.identity;
            for(int i=0;i<Octaves;i++){result[i]=m;m=math.mul(Rotation,m);}
            return result;
        }

        /// <summary>
        /// 目の位置 eye(天体の局所、m)の、波ごとの端数(R^i · eye / 波長 を格子の周期で巻いた値)。シェーダーへ渡す(_Earth2OctaveEye)。
        /// </summary>
        public static void OctaveEyeFractions(double3 eye,float4[] output){
            for(int i=0;i<Octaves;i++){
                double3 c=math.mul(Powers[i],eye)/Wavelength(i);
                double3 wrapped=c-math.floor(c/LatticePeriod)*LatticePeriod;
                output[i]=new float4((float)wrapped.x,(float)wrapped.y,(float)wrapped.z,0);
            }
        }

        /// <summary>波 i の重み(頂点の間隔または画素の広さ spacing に対して。波長が間隔の 4 倍以上で 1、2 倍以下で 0)。</summary>
        public static double OctaveWeight(double wavelength,double spacing)=>spacing<=0?1.0:math.saturate(math.log2(wavelength/spacing)-1.0);

        /// <summary>GEBCO の標高(m)。単位方向 up の位置で、4 点を線形につなぐ(シェーダーの Earth2Gebco と同じ)。</summary>
        public double Gebco(double3 up){
            double longitude=math.atan2(up.z,up.x),latitude=math.asin(math.clamp(up.y,-1.0,1.0));
            double x=(longitude/(2*Math.PI)+0.5)*this.Width-0.5;
            double y=(0.5-latitude/Math.PI)*this.Rows-0.5;
            double fx=math.floor(x),fy=math.floor(y);
            double tx=x-fx,ty=y-fy;
            int x0=Wrap((int)fx,this.Width),x1=Wrap((int)fx+1,this.Width);
            int y0=math.clamp((int)fy,0,this.Rows-1),y1=math.clamp((int)fy+1,0,this.Rows-1);
            double a=this.heights[y0*this.Width+x0],b=this.heights[y0*this.Width+x1],c=this.heights[y1*this.Width+x0],d=this.heights[y1*this.Width+x1];
            return math.lerp(math.lerp(a,b,tx),math.lerp(c,d,tx),ty);
        }

        private static int Wrap(int value,int size){int r=value%size;return r<0?r+size:r;}

        /// <summary>標高から、細部を足す強さ(0〜1)。</summary>
        public static double MountainWeight(double gebco){
            if(gebco<CoastMeters){return 0;}
            double lowland=math.saturate((gebco-CoastMeters)/(LowlandMeters-CoastMeters))*LowlandWeight;
            return lowland+(1-LowlandWeight)*math.smoothstep(LowlandMeters,MountainMeters,gebco);
        }

        /// <summary>
        /// 位置 position(天体の局所、m。球の上でなくてよい)の地面の高さ(m、海面から。海は 0)。spacing は頂点の間隔(m。0 なら全部の波)。
        /// 海の所を海面にそろえるのは呼ぶ側(<see cref="SurfaceHeight"/>)。
        /// </summary>
        public double Height(double3 position,double spacing){
            double3 up=math.normalize(position);
            double gebco=this.Gebco(up);
            double weight=MountainWeight(gebco);
            if(weight<=0){return gebco;}
            Character(up,out double ridgeMultiplier,out double amplitudeMultiplier,out double extraHurst);
            double sum=0;double3 slope=0;
            for(int i=0;i<Octaves;i++){
                double w=OctaveWeight(this.wavelengths[i],spacing);
                if(w<=0){break;}
                double3 c=math.mul(Powers[i],position)/this.wavelengths[i];
                double value=Noise(c,out double3 gradient);
                // 尾根: 山の所では、波 2 から先を「1 − 2|n|」(折れ目を丸めた絶対値)に寄せ、尾根の形にする(シェーダーと同じ式)。
                // 強さは地域の癖(ridgeMultiplier)で変わり、細かい波ほど弱い(削ったような細かい折れ目を作らない)。
                double ridge=i>=2?0.6*weight*ridgeMultiplier*RidgeFade(i):0.0;
                double smoothAbs=Math.Sqrt(value*value+RidgeRounding*RidgeRounding)-RidgeRounding;
                double smoothSign=value/Math.Sqrt(value*value+RidgeRounding*RidgeRounding);
                gradient=math.lerp(gradient,-1.2*smoothSign*gradient,ridge);
                value=math.lerp(value,0.6-1.2*smoothAbs,ridge);
                // 勾配を元の軸へ戻し(R^i の転置)、地面に沿う成分(傾き)だけを使う。
                double3 g=math.mul(math.transpose(Powers[i]),gradient)/this.wavelengths[i];
                g-=up*math.dot(g,up);
                double amplitude=this.amplitudes[i]*weight*w*amplitudeMultiplier*HurstScale(i,extraHurst);
                double damp=1.0/(1.0+math.dot(slope,slope));
                sum+=amplitude*value*damp;
                slope+=amplitude*g*damp;
            }
            return gebco+sum;
        }

        /// <summary>尾根の折れ目を丸める幅(ノイズの値の単位。|n| を sqrt(n² + s²) − s に置き換える)。</summary>
        public const double RidgeRounding=0.1;

        /// <summary>
        /// 地域の癖(約 1,000 km の広がりで、なめらかに変わる 3 つの値)。地面の向き up(単位ベクトル)だけで決まる。
        /// ridgeMultiplier = 尾根の強さの倍率(0.1 = まるい丘、1 = 尾根のはっきりした岩山)、
        /// amplitudeMultiplier = 細部の振れ幅の倍率(0.45〜1。1 より大きくしない = 高さの範囲の見積もりが今のまま成り立つ)、
        /// extraHurst = 細かい波ほど弱くする追加の指数(0〜0.15。大きいほどなめらか。0 以上なので振れ幅は増えない)。
        /// 低周波ノイズ 1 つの値と傾きから作るので、組み合わせは地域ごとにばらける。シェーダーの Earth2Character と同じ式。
        /// </summary>
        public static void Character(double3 up,out double ridgeMultiplier,out double amplitudeMultiplier,out double extraHurst){
            // ノイズは 1 回だけ引き、値・傾きの x 成分・傾きの y 成分から 3 つの値を作る(GPU の負荷を抑えるため。シェーダーと同じ式)。
            double a=Noise(up*3.0+new double3(17.3,4.1,9.7),out double3 g);
            ridgeMultiplier=math.lerp(0.1,1.0,math.smoothstep(0.3,0.7,0.5+1.1*a));
            amplitudeMultiplier=math.lerp(0.6,1.0,math.smoothstep(0.25,0.75,0.5+0.6*g.x));
            extraHurst=0.15*math.smoothstep(0.3,0.7,0.5+0.6*g.y);
        }

        /// <summary>細かい波(波 5 から 9)ほど尾根の形を弱める倍率(1 → 0.35)。</summary>
        public static double RidgeFade(int octave)=>math.lerp(1.0,0.35,math.smoothstep(5.0,9.0,octave));

        /// <summary>波 i の振れ幅へ掛ける、追加の指数の分(長い波は 1 に近く、細かい波ほど小さくなる)。</summary>
        public static double HurstScale(int octave,double extraHurst)=>Math.Pow(Wavelength(octave)/ReferenceWavelength,extraHurst);

        /// <summary>描く地面の高さ(m。海は海面 0 にそろえる)。カメラの地面の問い合わせに使う(全部の波)。</summary>
        public double SurfaceHeight(double3 position,double spacing=0)=>Math.Max(0.0,this.Height(position,spacing));

        /// <summary>
        /// 大きさ size(m)の区画の中で、地面の高さが中心の高さからどれだけ離れうるか(m)の上限。
        /// 区画より 4 倍以上長い波と GEBCO は傾き × 区画の半径で、それより短い波は振れ幅で見積もる(どちらも山の強さ 1 として)。
        /// </summary>
        public double Variation(double size){
            double slope=this.GebcoSlope,rest=0;
            for(int i=0;i<Octaves;i++){
                if(this.wavelengths[i]>=4*size){slope+=3.5*this.amplitudes[i]/this.wavelengths[i];}else{rest+=1.2*this.amplitudes[i];}
            }
            return 0.75*size*slope+rest;
        }

        private double[] variationByLevel;
        // 区画ごとの高さの範囲の覚え(地面は時間で変わらないので、同じ区画は前の答えを使う。主スレッドだけで使う)。上限を超えたら全部を捨てる。
        private readonly System.Collections.Generic.Dictionary<long,double2> rangeCache=new System.Collections.Generic.Dictionary<long,double2>();
        public const int RangeCacheCapacity=65536;

        /// <summary>区画の地面の高さの範囲(海面からの m)。中心の高さ(区画より 4 倍以上長い波まで)± 区画の中の振れ幅の上限。区画の番号ごとに覚える。</summary>
        public void TileRange(long key,int level,double3 up,double size,out double low,out double high){
            if(this.rangeCache.TryGetValue(key,out double2 cached)){low=cached.x;high=cached.y;return;}
            double center=this.SurfaceHeight(up*this.Radius,size);
            double variation=this.VariationAtLevel(level);
            low=Math.Max(0.0,center-variation);high=center+variation;
            if(this.rangeCache.Count>=RangeCacheCapacity){this.rangeCache.Clear();}
            this.rangeCache.Add(key,new double2(low,high));
        }

        /// <summary>段 level の区画(目安の大きさ = 半径 × uv の幅)の <see cref="Variation"/>(段ごとに 1 回だけ計算して覚える)。</summary>
        public double VariationAtLevel(int level){
            if(this.variationByLevel==null){
                var table=new double[Earth2Quadtree.LevelLimit+1];
                for(int l=0;l<table.Length;l++){table[l]=this.Variation(Earth2Quadtree.NominalSize(this.Radius,l));}
                this.variationByLevel=table;
            }
            return this.variationByLevel[level];
        }

        private double MeasureSlope(){
            double texel=2*Math.PI*this.Radius/this.Width;
            double worst=0;
            for(int r=0;r<this.Rows-1;r++){
                double latitude=(0.5-(r+0.5)/this.Rows)*Math.PI;
                if(Math.Abs(latitude)>89*Math.PI/180){continue;}
                double east=texel*Math.Cos(latitude),north=Math.PI*this.Radius/this.Rows;
                for(int c=0;c<this.Width;c++){
                    float h=Math.Max(0,this.heights[r*this.Width+c]);
                    float he=Math.Max(0,this.heights[r*this.Width+(c+1)%this.Width]),hs=Math.Max(0,this.heights[(r+1)*this.Width+c]);
                    worst=Math.Max(worst,Math.Max(Math.Abs(he-h)/east,Math.Abs(hs-h)/north));
                }
            }
            return worst;
        }

        /// <summary>
        /// 勾配ノイズ(値は約 −1〜1)と、座標での勾配。格子の番号は <see cref="LatticePeriod"/> で巻く。シェーダーの Earth2Noise と同じ式。
        /// </summary>
        public static double Noise(double3 p,out double3 gradient){
            double3 i=math.floor(p);double3 f=p-i;
            // 五次のつなぎ(2 階まで滑らか)
            double3 u=f*f*f*(f*(f*6-15)+10);
            double3 du=30*f*f*(f*(f-2)+1);
            int ix=(int)i.x,iy=(int)i.y,iz=(int)i.z;
            double3 ga=Gradient(ix,iy,iz),gb=Gradient(ix+1,iy,iz),gc=Gradient(ix,iy+1,iz),gd=Gradient(ix+1,iy+1,iz);
            double3 ge=Gradient(ix,iy,iz+1),gf=Gradient(ix+1,iy,iz+1),gg=Gradient(ix,iy+1,iz+1),gh=Gradient(ix+1,iy+1,iz+1);
            double va=math.dot(ga,f),vb=math.dot(gb,f-new double3(1,0,0)),vc=math.dot(gc,f-new double3(0,1,0)),vd=math.dot(gd,f-new double3(1,1,0));
            double ve=math.dot(ge,f-new double3(0,0,1)),vf=math.dot(gf,f-new double3(1,0,1)),vg=math.dot(gg,f-new double3(0,1,1)),vh=math.dot(gh,f-new double3(1,1,1));
            double k1=vb-va,k2=vc-va,k3=ve-va,k4=va-vb-vc+vd,k5=va-vc-ve+vg,k6=va-vb-ve+vf,k7=-va+vb+vc-vd+ve-vf-vg+vh;
            double value=va+u.x*k1+u.y*k2+u.z*k3+u.x*u.y*k4+u.y*u.z*k5+u.z*u.x*k6+u.x*u.y*u.z*k7;
            gradient=ga+u.x*(gb-ga)+u.y*(gc-ga)+u.z*(ge-ga)+u.x*u.y*(ga-gb-gc+gd)+u.y*u.z*(ga-gc-ge+gg)+u.z*u.x*(ga-gb-ge+gf)+u.x*u.y*u.z*(-ga+gb+gc-gd+ge-gf-gg+gh)
                +du*new double3(k1+u.y*k4+u.z*k6+u.y*u.z*k7,k2+u.z*k5+u.x*k4+u.z*u.x*k7,k3+u.x*k6+u.y*k5+u.x*u.y*k7);
            return value;
        }

        /// <summary>格子点の勾配(長さ 1 前後の向き)。整数の hash(pcg3d)から。シェーダーの Earth2LatticeGradient と同じ。</summary>
        public static double3 Gradient(int x,int y,int z){
            const uint Mask=LatticePeriod-1;
            uint3 v=new uint3((uint)x&Mask,(uint)y&Mask,(uint)z&Mask);
            v=v*1664525u+1013904223u;
            v.x+=v.y*v.z;v.y+=v.z*v.x;v.z+=v.x*v.y;
            v^=v>>16;
            v.x+=v.y*v.z;v.y+=v.z*v.x;v.z+=v.x*v.y;
            return new double3(v.x&0xffffu,v.y&0xffffu,v.z&0xffffu)/32767.5-1.0;
        }
    }

    /// <summary>
    /// 区画の地面の高さの範囲(<see cref="Earth2HeightModel"/> から)。値は基準の高さ ReferenceHeight(目の真下の地面)からの差。
    /// 粗い段(<see cref="DetailLevel"/> 未満)は地球全体の範囲(0〜<see cref="Earth2HeightModel.MaximumHeight"/>)。
    /// 細かい段は、区画の中心の高さ(区画より 4 倍以上長い波まで)± 区画の中の振れ幅の上限。
    /// </summary>
    public struct Earth2ModelHeights:IEarth2TileHeights{
        public const int DetailLevel=6;
        public Earth2HeightModel Model;
        public double ReferenceHeight;
        public void Range(long key,int level,double3 up,double size,out double low,out double high){
            if(this.Model==null||level<DetailLevel){low=-this.ReferenceHeight;high=Earth2HeightModel.MaximumHeight-this.ReferenceHeight;return;}
            this.Model.TileRange(key,level,up,size,out double absoluteLow,out double absoluteHigh);
            low=absoluteLow-this.ReferenceHeight;high=absoluteHigh-this.ReferenceHeight;
        }
    }
}
