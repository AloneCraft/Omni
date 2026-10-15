using System;
using System.Collections.Generic;
using System.IO;

namespace Omni.CosmicScale{
    /// <summary>点群の1点（物体空間の位置は点群の半径を 1 とした単位、絶対等級、色、種類）。</summary>
    public readonly struct CosmicCloudPoint{
        public readonly CosmicVector Position;
        public readonly float AbsoluteMagnitude;
        public readonly float R,G,B;
        /// <summary>点の大きさの倍率（銀河は恒星より少し大きく描く）。</summary>
        public readonly float Size;
        /// <summary>位置が推定か（分光視差、手続き生成）。</summary>
        public readonly bool Estimated;
        /// <summary>銀河の形態（0 早期型・楕円、1 渦巻、2 不規則、3 不明）。恒星は −1（形を描かない）。</summary>
        public readonly int Morphology;
        /// <summary>銀河の直径の推定（kpc、光度から）。恒星は 0。</summary>
        public readonly float DiameterKpc;
        /// <summary>恒星の表面温度（K、型から）。分からないときは 0。</summary>
        public readonly float TemperatureK;
        /// <summary>天の川の差動回転の種族（<see cref="CosmicGalacticRotation.PopulationBulge"/> など）。回らない点群は 0。</summary>
        public readonly int Population;
        public CosmicCloudPoint(CosmicVector position,float absoluteMagnitude,float r,float g,float b,float size,bool estimated,int morphology=-1,float diameterKpc=0,float temperatureK=0,int population=0){
            this.Position=position;this.AbsoluteMagnitude=absoluteMagnitude;this.R=r;this.G=g;this.B=b;this.Size=size;this.Estimated=estimated;
            this.Morphology=morphology;this.DiameterKpc=diameterKpc;this.TemperatureK=temperatureK;this.Population=population;
        }
    }

    /// <summary>
    /// 階層の Scene の内部構造（点群）のデータ。実際のカタログ（変換済みの小さなバイナリ）と、カタログの外側を補う手続き生成。
    /// ・恒星: エール輝星カタログ第5版（BSC5、Hoffleit &amp; Warren 1991、パブリックドメイン、NASA HEASARC）。距離は 50 mas より大きい三角視差、
    ///   それ以外はスペクトル型の絶対等級からの推定（Tools/Build-CosmicHierarchyCatalogs.py）。位置は太陽中心。
    /// ・銀河: 2MASS Redshift Survey（2MRS、Huchra et al. 2012、NASA HEASARC）。距離は局所銀河群の系の視線速度 ÷ H0（Planck 2018 の 67.4 km/s/Mpc）。
    ///   視線速度が小さい近傍（特異速度が支配的）は除き、局所銀河群・近傍の銀河群はカタログ表の値を使います。赤方偏移空間の歪みはそのまま。
    /// ・推定（手続き生成）: 天の川の円盤（指数円盤 スケール長 2.6 kpc・厚さ 0.3 kpc、対数螺旋の腕、バルジ）と、2MRS より遠い宇宙の網。
    /// 物体空間は点群ごとの半径を 1 とする単位で返します（float の頂点でも精度が保てるように）。
    /// </summary>
    public static class CosmicHierarchyCatalogData{
        public const double Parsec=CosmicHierarchyCatalog.Parsec;
        /// <summary>ハッブル定数（km/s/Mpc、Planck 2018）。</summary>
        public const double HubbleConstant=67.4;
        /// <summary>太陽の局所銀河群に対する運動（Karachentsev &amp; Makarov 1996: 316 km/s、銀経 93°・銀緯 −4° の向き）。</summary>
        public const double LocalGroupApexSpeed=316,LocalGroupApexL=93,LocalGroupApexB=-4;
        /// <summary>これより小さい局所銀河群の系の視線速度の銀河は、距離が特異速度で決まらないので点群から除きます（km/s）。</summary>
        public const double MinimumVelocity=500;
        /// <summary>点群の半径（物体空間の単位 1 に当たるメートル）。</summary>
        /// <summary>2MRS の限界等級（Ks、Huchra et al. 2012）。</summary>
        public const double SurveyLimitKs=11.75;
        /// <summary>
        /// Ks 帯の光度関数の特性絶対等級 M*（Kochanek et al. 2001 の M* − 5 log h = −23.39 を h = 0.674 で）。傾き α は −1.09 を −1 に丸めます。
        /// </summary>
        public const double LuminosityFunctionKs=-24.25;
        /// <summary>選択効果の補正の上限（倍）。遠い端（約 250 Mpc より先）は数が少なく、補正を大きくすると少数の点が目立つため。</summary>
        public const double MaximumSelectionWeight=10;
        public const double StarCloudRadius=5000*Parsec,GalaxyCloudRadius=400e6*Parsec,MilkyWayCloudRadius=25000*Parsec,WebCloudRadius=14.3e9*Parsec;

        /// <summary>BSC5 の1星（赤経・赤緯 度、距離 pc、V 等級、B−V、推定か）。</summary>
        public readonly struct Star{
            public readonly float Ra,Dec,DistancePc,V,BV;public readonly bool Estimated;
            public Star(float ra,float dec,float distance,float v,float bv,bool estimated){this.Ra=ra;this.Dec=dec;this.DistancePc=distance;this.V=v;this.BV=bv;this.Estimated=estimated;}
            public float AbsoluteMagnitude=>(float)(this.V-5*Math.Log10(this.DistancePc/10.0));
        }
        /// <summary>2MRS の1銀河（赤経・赤緯 度、太陽中心の視線速度 km/s、Ks 等級、形態 0 早期型 1 渦巻 2 不規則 3 不明）。</summary>
        public readonly struct Galaxy{
            public readonly float Ra,Dec,Cz,Ks;public readonly byte Morphology;
            public Galaxy(float ra,float dec,float cz,float ks,byte morphology){this.Ra=ra;this.Dec=dec;this.Cz=cz;this.Ks=ks;this.Morphology=morphology;}
        }

        public static Star[] ReadStars(byte[] bytes){
            using var reader=new BinaryReader(new MemoryStream(bytes));
            Check(reader,"CHS1");
            int count=reader.ReadInt32();
            var stars=new Star[count];
            for(int i=0;i<count;i++){stars[i]=new Star(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadByte()!=0);}
            return stars;
        }

        public static Galaxy[] ReadGalaxies(byte[] bytes){
            using var reader=new BinaryReader(new MemoryStream(bytes));
            Check(reader,"CHG1");
            int count=reader.ReadInt32();
            var galaxies=new Galaxy[count];
            for(int i=0;i<count;i++){galaxies[i]=new Galaxy(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadByte());}
            return galaxies;
        }

        private static void Check(BinaryReader reader,string magic){
            string head=new string(reader.ReadChars(4));
            if(head!=magic){throw new InvalidDataException("点群のデータの形式が違います: "+head+"（期待 "+magic+"）");}
        }

        /// <summary>太陽中心の位置（ワールドの軸、メートル）。</summary>
        public static CosmicVector Position(Star star)=>CosmicFrames.Heliocentric(star.Ra,star.Dec,star.DistancePc*Parsec);

        /// <summary>局所銀河群の系の視線速度（km/s）。</summary>
        public static double LocalGroupVelocity(Galaxy galaxy){
            CosmicVector direction=CosmicFrames.Equatorial(galaxy.Ra,galaxy.Dec);
            CosmicVector apex=CosmicFrames.GalacticFromEquatorial.Transposed.Transform(CosmicFrames.Galactic(LocalGroupApexL,LocalGroupApexB));
            return galaxy.Cz+LocalGroupApexSpeed*CosmicVector.Dot(direction,apex);
        }

        /// <summary>太陽中心の位置（メートル）。距離は局所銀河群の系の速度 ÷ H0。近傍（<see cref="MinimumVelocity"/> 未満）は null。</summary>
        public static CosmicVector? Position(Galaxy galaxy){
            double v=LocalGroupVelocity(galaxy);
            if(v<MinimumVelocity){return null;}
            return CosmicFrames.Heliocentric(galaxy.Ra,galaxy.Dec,v/HubbleConstant*1e6*Parsec);
        }

        /// <summary>B−V から点の色（線形 RGB、最大の成分 1）。黒体の色温度の近似（Ballesteros 2012）。</summary>
        public static (float r,float g,float b) ColorOfBV(float bv)=>Blackbody(TemperatureOfBV(bv));

        /// <summary>B−V から表面温度（K、Ballesteros 2012）。</summary>
        public static double TemperatureOfBV(float bv)=>4600*(1/(0.92*bv+1.7)+1/(0.92*bv+0.62));

        private static (float r,float g,float b) Blackbody(double kelvin){
            double t=Math.Clamp(kelvin,1000,40000)/100;
            double r=t<=66?1:Math.Clamp(1.29293618*Math.Pow(t-60,-0.1332047592),0,1);
            double g=t<=66?Math.Clamp(0.39008157*Math.Log(t)-0.63184144,0,1):Math.Clamp(1.12989086*Math.Pow(t-60,-0.0755148492),0,1);
            double b=t>=66?1:(t<=19?0:Math.Clamp(0.54320679*Math.Log(t-10)-1.19625409,0,1));
            r*=r;g*=g;b*=b;
            double m=Math.Max(r,Math.Max(g,b));
            return ((float)(r/m),(float)(g/m),(float)(b/m));
        }

        /// <summary>恒星の点群（太陽中心、半径 <see cref="StarCloudRadius"/> を 1 とする単位）。</summary>
        public static List<CosmicCloudPoint> StarPoints(Star[] stars){
            var points=new List<CosmicCloudPoint>(stars.Length);
            foreach(Star s in stars){
                (float r,float g,float b)=ColorOfBV(s.BV);
                // 表面温度は B−V から（Ballesteros 2012 の式、いて座A* の星の地図の色）。
                float kelvin=float.IsNaN(s.BV)?0:Math.Clamp((float)(4600*(1/(0.92*s.BV+1.7)+1/(0.92*s.BV+0.62))),2500f,30000f);
                points.Add(new CosmicCloudPoint(Position(s)/StarCloudRadius,s.AbsoluteMagnitude,r,g,b,1,s.Estimated,-1,0,kelvin));
            }
            return points;
        }

        /// <summary>銀河の点群（太陽中心、半径 <see cref="GalaxyCloudRadius"/> を 1 とする単位）。絶対等級は Ks 等級から。</summary>
        public static List<CosmicCloudPoint> GalaxyPoints(Galaxy[] galaxies){
            var points=new List<CosmicCloudPoint>(galaxies.Length);
            foreach(Galaxy g in galaxies){
                CosmicVector? position=Position(g);
                if(position==null){continue;}
                double distancePc=position.Value.Length/Parsec;
                // 見落とした暗い銀河の光を、この銀河の光度に上乗せします（点の数は変えない）。
                float absolute=(float)(g.Ks-5*Math.Log10(distancePc/10.0)-2.5*Math.Log10(SelectionWeight(distancePc)));
                (float r,float gg,float b)=g.Morphology switch{0=>(1f,0.82f,0.62f),1=>(0.78f,0.86f,1f),2=>(0.62f,0.78f,1f),_=>(0.9f,0.88f,0.85f)};
                // 形を描くための直径は、選択効果の補正を入れない本来の光度から推定します。
                float diameter=(float)GalaxyDiameterKpc(g.Ks-5*Math.Log10(distancePc/10.0),g.Morphology);
                points.Add(new CosmicCloudPoint(position.Value/GalaxyCloudRadius,absolute,r,gg,b,1.4f,false,g.Morphology,diameter));
            }
            return points;
        }

        /// <summary>天の川と同じ明るさ（Ks の絶対等級 −24.0）の銀河の直径（kpc、星の円盤の目に見える大きさの概略）。</summary>
        public const double ReferenceGalaxyDiameterKpc=30,ReferenceGalaxyKs=-24.0;

        /// <summary>
        /// 銀河の直径の推定（kpc）。面輝度がほぼ一定（Freeman 則）とみなして直径 ∝ 光度^0.5 とし、楕円銀河は同じ光度で 0.7 倍に小さくします。
        /// 2〜150 kpc に収めます（推定。2MRS には大きさが無い）。
        /// </summary>
        public static double GalaxyDiameterKpc(double absoluteKs,int morphology){
            double diameter=ReferenceGalaxyDiameterKpc*Math.Pow(10,-0.2*(absoluteKs-ReferenceGalaxyKs));
            if(morphology==0){diameter*=0.7;}
            return Math.Clamp(diameter,2,150);
        }

        /// <summary>
        /// 2MRS の選択効果の補正（光度の倍率、1 以上 <see cref="MaximumSelectionWeight"/> 以下）。2MRS は Ks ≤ 11.75 の明るい銀河だけなので、
        /// 遠いほど暗い銀河を見落とし、外から見ると天の川を中心とする球に見えます（観測者が宇宙の中心に見える誤解を招く）。
        /// 光度関数（Schechter、α = −1）では、限界より明るい銀河が担う光の割合は exp(−L限界 / L*) なので、その逆数を掛けて光度の密度を復元します。
        /// </summary>
        public static double SelectionWeight(double distancePc){
            double limit=SurveyLimitKs-5*Math.Log10(Math.Max(distancePc,10)/10);
            double x=Math.Pow(10,-0.4*(limit-LuminosityFunctionKs));
            return Math.Min(Math.Exp(x),MaximumSelectionWeight);
        }

        /// <summary>点ごとの間引きの一様乱数 [0, 1)（添字の整数ハッシュ、決定的）。</summary>
        public static float PointRandom(int index){
            uint h=(uint)index*0x9E3779B1u;
            h^=h>>16;h*=0x7FEB352Du;h^=h>>15;h*=0x846CA68Bu;h^=h>>16;
            return (h>>8)*(1f/16777216f);
        }

        /// <summary>
        /// 天の川の点群（推定・手続き生成、銀河中心、物体の Y = 円盤の法線、X = J2000 の銀河中心から太陽、半径 <see cref="MilkyWayCloudRadius"/> を 1）。
        /// 1点は分解できない星の集まり（明るい星を代表する）として、絶対等級を与えます。位置は J2000 の配置で、実行時に差動回転で動かします
        /// （<see cref="CosmicGalacticRotation"/>）。太陽の近く（1 kpc 以内）は、そのときの太陽の位置のまわりを描かずに恒星のカタログに任せます。
        /// </summary>
        public static List<CosmicCloudPoint> MilkyWayPoints(int count,int seed)=>MilkyWayPoints(count,seed,null);

        /// <summary>
        /// 天の川の点の代表に使う明るい星の範囲（BSC の絶対等級 M_V ≤ この値）と、若い星（B−V &lt; 0.25）・古い巨星（B−V ≥ 0.9）の境。
        /// BSC は肉眼の限界（V 6.5）までの数で、遠くから見て目に入る星の割合そのものです（M_V ≤ +1 で K 型 37%、B 型 26%、M 型 18%、A 型 12%、F・G 型 7%）。
        /// −1 にすると B 型が 6 割になり、青い点ばかりになった。
        /// </summary>
        public const float LuminousLimit=1f,YoungColorLimit=0.25f,OldColorLimit=0.9f;

        /// <summary>
        /// 天の川の点群。<paramref name="stars"/>（BSC）を渡すと、1点の型（色と明るさ）を BSC の明るい星（M_V ≤ <see cref="LuminousLimit"/>）の
        /// 実際の分布から引きます（バルジは古い巨星）。光の総量は種族ごとに以前の一様な等級の割り当てと同じに揃えます。
        /// 腕は回る密度波なので位置には埋め込まず（点は軸対称）、腕の上ほど明るく・若い星ほど腕に集まる濃淡は、描くときに今の腕の位相の明るさで付けます
        /// （<see cref="CosmicGalacticRotation.Weight"/>）。位置と種族の乱数は型の乱数と分けているので、渡しても渡さなくても点の位置は同じです。
        /// </summary>
        public static List<CosmicCloudPoint> MilkyWayPoints(int count,int seed,IReadOnlyList<Star> stars){
            var random=new Random(seed);
            StellarPools pools=stars!=null?StellarPools.From(stars):null;
            var typeRandom=new Random(seed*7919+17);
            var points=new List<CosmicCloudPoint>(count);
            const double scaleLength=2.6,scaleHeight=0.3;
            int bulge=count/6;
            while(points.Count<count){
                double x,y,z;bool inBulge=points.Count<bulge;
                if(inBulge){
                    x=Gaussian(random)*1.0;y=Gaussian(random)*0.6;z=Gaussian(random)*0.4;
                    // 棒（太陽と中心を結ぶ線から約 27°、推定）。
                    double angle=27*Math.PI/180;double bx=x*1.8;
                    x=bx*Math.Cos(angle)-z*Math.Sin(angle);z=bx*Math.Sin(angle)+z*Math.Cos(angle);
                }else{
                    double radius=-scaleLength*Math.Log(1-random.NextDouble()*0.995);
                    if(radius>22){continue;}
                    double theta=random.NextDouble()*2*Math.PI;
                    x=radius*Math.Cos(theta);z=radius*Math.Sin(theta);
                    y=-scaleHeight*Math.Log(1-random.NextDouble()*0.999)*(random.NextDouble()<0.5?-1:1);
                }
                bool young=!inBulge&&random.NextDouble()<CosmicGalacticRotation.YoungFraction;
                int population=inBulge?CosmicGalacticRotation.PopulationBulge:young?CosmicGalacticRotation.PopulationYoung:CosmicGalacticRotation.PopulationDisk;
                (float r,float g,float b)=young?(0.72f,0.82f,1f):(1f,0.85f,0.66f);
                float magnitude=(float)(inBulge?-2.5+random.NextDouble()*1.5:(young?-4.5:-2.5)+random.NextDouble()*2.0);
                float temperature=0;
                if(pools!=null){
                    // 若い星（O・B・A 型）の点は、描くときに腕の上だけ明るくなります（CosmicGalacticRotation.Weight）。
                    StellarPools.Kind kind=inBulge?StellarPools.Kind.Old:young?StellarPools.Kind.Young:StellarPools.Kind.Disk;
                    (float bv,float absolute)=pools.Sample(kind,typeRandom);
                    (r,g,b)=ColorOfBV(bv);
                    magnitude=absolute;
                    temperature=(float)TemperatureOfBV(bv);
                }
                points.Add(new CosmicCloudPoint(new CosmicVector(x,y,z)*(1000*Parsec/MilkyWayCloudRadius),magnitude,r,g,b,1,true,-1,0,temperature,population));
            }
            return points;
        }

        /// <summary>
        /// 天の川の点の型の母集団（BSC の明るい星）。古い巨星・円盤（全部）・若い星の 3 つに分け、どれも以前の一様な等級の割り当てと
        /// 光の平均が同じになるよう等級をずらします（バルジ −2.5〜−1.0、円盤 −2.5〜−0.5、若い星 −4.5〜−2.5 の一様分布の平均の光束）。
        /// </summary>
        public sealed class StellarPools{
            public enum Kind{Old,Disk,Young}
            private readonly (float bv,float absolute)[][] m_Pools=new (float,float)[3][];
            private readonly float[] m_Offset=new float[3];

            public static StellarPools From(IReadOnlyList<Star> stars){
                var old=new List<(float,float)>();var disk=new List<(float,float)>();var young=new List<(float,float)>();
                foreach(Star s in stars){
                    float m=s.AbsoluteMagnitude;
                    if(!(m<=LuminousLimit)||float.IsNaN(s.BV)){continue;}
                    disk.Add((s.BV,m));
                    if(s.BV>=OldColorLimit){old.Add((s.BV,m));}
                    if(s.BV<YoungColorLimit){young.Add((s.BV,m));}
                }
                var pools=new StellarPools();
                pools.Set(Kind.Old,old,-2.5,-1.0);pools.Set(Kind.Disk,disk,-2.5,-0.5);pools.Set(Kind.Young,young,-4.5,-2.5);
                return pools;
            }

            private void Set(Kind kind,List<(float bv,float absolute)> pool,double uniformBright,double uniformFaint){
                if(pool.Count==0){throw new InvalidOperationException("天の川の点の型の母集団が空です: "+kind);}
                double target=MeanFlux(uniformBright,uniformFaint),mean=0;
                foreach(var p in pool){mean+=Math.Pow(10,-0.4*p.absolute);}
                mean/=pool.Count;
                this.m_Pools[(int)kind]=pool.ToArray();
                this.m_Offset[(int)kind]=(float)(-2.5*Math.Log10(target/mean));
            }

            /// <summary>一様分布 [bright, faint] の等級の光束の平均。</summary>
            public static double MeanFlux(double bright,double faint){
                double k=0.4*Math.Log(10);
                return (Math.Exp(-k*bright)-Math.Exp(-k*faint))/(k*(faint-bright));
            }

            public int Count(Kind kind)=>this.m_Pools[(int)kind].Length;
            public float Offset(Kind kind)=>this.m_Offset[(int)kind];

            /// <summary>型を 1 つ引きます（B−V と、ずらした絶対等級に ±0.25 等のゆらぎ）。</summary>
            public (float bv,float absolute) Sample(Kind kind,Random random){
                var pool=this.m_Pools[(int)kind];
                var p=pool[random.Next(pool.Length)];
                return (p.bv,(float)(p.absolute+this.m_Offset[(int)kind]+(random.NextDouble()-0.5)*0.5));
            }
        }

        /// <summary>
        /// 2MRS より遠い宇宙の網（推定・手続き生成、観測者中心、半径 <see cref="WebCloudRadius"/> を 1）。
        /// 体積に一様に置いた候補を、3次元の値ノイズの稜線（フィラメント状）の強さで選びます。2MRS の範囲（約 400 Mpc）より内側には置きません。
        /// </summary>
        public static List<CosmicCloudPoint> WebPoints(int count,int seed){
            var random=new Random(seed);
            var points=new List<CosmicCloudPoint>(count);
            double inner=GalaxyCloudRadius/WebCloudRadius;
            int guard=0;
            while(points.Count<count&&guard++<count*200){
                var p=new CosmicVector(random.NextDouble()*2-1,random.NextDouble()*2-1,random.NextDouble()*2-1);
                double r=p.Length;
                if(r>1||r<inner){continue;}
                double ridge=Ridge(p*14,seed)*Ridge(p*37+new CosmicVector(5,9,3),seed+1);
                if(random.NextDouble()>Math.Pow(ridge,6)){continue;}
                points.Add(new CosmicCloudPoint(p,(float)(-23.5+random.NextDouble()*2),0.9f,0.88f,1f,1.6f,true));
            }
            return points;
        }

        private static double Gaussian(Random random){
            double u1=1-random.NextDouble(),u2=random.NextDouble();
            return Math.Sqrt(-2*Math.Log(u1))*Math.Cos(2*Math.PI*u2);
        }

        /// <summary>稜線（1 − |値ノイズ|、0..1）。</summary>
        private static double Ridge(CosmicVector p,int seed)=>1-Math.Abs(ValueNoise(p,seed));

        private static double ValueNoise(CosmicVector p,int seed){
            int xi=(int)Math.Floor(p.X),yi=(int)Math.Floor(p.Y),zi=(int)Math.Floor(p.Z);
            double fx=p.X-xi,fy=p.Y-yi,fz=p.Z-zi;
            double sx=fx*fx*(3-2*fx),sy=fy*fy*(3-2*fy),sz=fz*fz*(3-2*fz);
            double Lerp(double a,double b,double t)=>a+(b-a)*t;
            double c(int dx,int dy,int dz)=>Hash(xi+dx,yi+dy,zi+dz,seed);
            double x00=Lerp(c(0,0,0),c(1,0,0),sx),x10=Lerp(c(0,1,0),c(1,1,0),sx),x01=Lerp(c(0,0,1),c(1,0,1),sx),x11=Lerp(c(0,1,1),c(1,1,1),sx);
            return Lerp(Lerp(x00,x10,sy),Lerp(x01,x11,sy),sz);
        }

        /// <summary>格子点の値（−1..1、整数のハッシュで全環境同一）。</summary>
        private static double Hash(int x,int y,int z,int seed){
            unchecked{
                uint h=(uint)(x*374761393+y*668265263+z*1274126177+seed*974711);
                h=(h^(h>>13))*1274126177u;h^=h>>16;
                return h/(double)uint.MaxValue*2-1;
            }
        }
    }
}
