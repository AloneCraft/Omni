using System;

namespace Omni.CosmicScale{
    /// <summary>
    /// 天の川の差動回転（純関数、2026-10-05 のユーザー判断「天の川の差動回転を入れる」）。星は回転曲線 V(R) = Vc tanh(R / <see cref="TurnoverKpc"/>) に沿って
    /// それぞれの角速度 Ω(R) = V / R で回り、腕は一定のパターン速度で回る密度波（腕の上の星が入れ替わる）、棒（バルジ）は棒のパターン速度で剛体回転します。
    /// Vc は太陽の位置（R0）で周期が <see cref="CosmicOrbit.SunGalacticPeriodYears"/>（2.3 億年）になる値（約 221 km/s）で、太陽の公転
    /// （<see cref="CosmicOrbit.SunGalacticPhase"/>）と同じ角速度です。パターン速度は文献の範囲（腕 20〜30、棒 35〜50 km/s/kpc）からの推定です。
    /// 角度は天の川の座標系（Y = 円盤の法線、X = J2000 の中心から太陽の向き）で θ = atan2(z, x)、回転の向きの符号は
    /// <see cref="CosmicHierarchyModel.GalacticRotationSign"/>。時刻は J2000.0 からの秒で、J2000 の配置が点群の生成時の配置です。
    /// シェーダーの式は Shaders/Common/CosmicPointCloudShading.hlsl（点の回転と腕の濃淡）と CosmicHierarchySkyShading.hlsl（淡い光）。
    /// </summary>
    public static class CosmicGalacticRotation{
        public const double TurnoverKpc=1.5;
        /// <summary>腕と棒のパターン速度（km/s/kpc、推定）。</summary>
        public const double ArmPatternSpeed=25,BarPatternSpeed=40;
        public const double KilometersPerKiloparsec=CosmicHierarchyCatalog.Kiloparsec/1000;
        public static readonly double SecondsPerMyr=1e6*CosmicOrbit.JulianYearSeconds;
        /// <summary>km/s ÷ kpc を rad/Myr にする係数（約 1.0227e-3）。シェーダーの COSMIC_GALAXY_KMS_KPC_TO_RAD_MYR と同じ。</summary>
        public static readonly double RadPerMyrPerKmsPerKpc=SecondsPerMyr/KilometersPerKiloparsec;
        static double R0=>CosmicHierarchyCatalog.GalacticCenterDistance/CosmicHierarchyCatalog.Kiloparsec;

        /// <summary>回転曲線の平坦部の速さ Vc（km/s）。太陽の位置で周期 2.3 億年になるように決めます。</summary>
        public static double FlatSpeed=>2*Math.PI*R0*KilometersPerKiloparsec/(CosmicOrbit.SunGalacticPeriodYears*CosmicOrbit.JulianYearSeconds)/Math.Tanh(R0/TurnoverKpc);
        /// <summary>半径 R（kpc）の回転の速さ（km/s）。</summary>
        public static double Speed(double radiusKpc)=>FlatSpeed*Math.Tanh(Math.Max(radiusKpc,0)/TurnoverKpc);
        /// <summary>半径 R（kpc）の角速度（rad/Myr、向きの符号なし）。中心の近くは 1/R の発散を避けて 0.05 kpc で止めます。</summary>
        public static double Omega(double radiusKpc){double r=Math.Max(radiusKpc,0.05);return Speed(r)/r*RadPerMyrPerKmsPerKpc;}
        public static double ArmOmega=>ArmPatternSpeed*RadPerMyrPerKmsPerKpc;
        public static double BarOmega=>BarPatternSpeed*RadPerMyrPerKmsPerKpc;

        /// <summary>J2000.0 からの Myr。</summary>
        public static double Myr(double secondsSinceJ2000)=>secondsSinceJ2000/SecondsPerMyr;
        /// <summary>角速度 <paramref name="omega"/>（rad/Myr）で時刻 t まで回った角度（向きの符号つき、−π〜π に折り返す）。</summary>
        public static double Angle(double omega,double secondsSinceJ2000,double sign)=>Math.IEEERemainder(sign*omega*Myr(secondsSinceJ2000),2*Math.PI);
        public static double ArmAngle(double secondsSinceJ2000,double sign)=>Angle(ArmOmega,secondsSinceJ2000,sign);
        public static double BarAngle(double secondsSinceJ2000,double sign)=>Angle(BarOmega,secondsSinceJ2000,sign);

        /// <summary>
        /// 腕の濃淡 a³（0..1、a = (1 + cos φ)/2、φ = 本数 × (θ − 腕の角度 − ln(R/R0) / tan(ピッチ))）。点群の明るさと若い星の割合の元の式で、
        /// J2000（腕の角度 0）では以前の棄却法の位置の濃淡と同じ形です。
        /// </summary>
        public static double ArmStrength(double radiusKpc,double theta,double armAngle){
            double phase=CosmicMilkyWayLight.ArmCount*(theta-armAngle-Math.Log(Math.Max(radiusKpc,0.5)/R0)/Math.Tan(CosmicMilkyWayLight.PitchDegrees*Math.PI/180));
            double a=0.5+0.5*Math.Cos(phase);
            return a*a*a;
        }

        /// <summary>
        /// 点の明るさの倍率（種族ごとに、腕の濃淡 s の上での平均が 1）。以前は腕の上ほど点を多く置き（採用の確率 0.35 + 0.65 s）、若い星の確率を
        /// 0.15 + 0.45 s にしていました。腕が回ると位置の濃淡は崩れるので、点は軸対称に置き、明るさを今の腕の位相で変えて同じ光の分布にします。
        /// 円盤の古い星: (0.35 + 0.65 s)(0.85 − 0.45 s) / <see cref="DiskWeightMean"/>、若い星: (0.35 + 0.65 s)(0.15 + 0.45 s) / <see cref="YoungWeightMean"/>、バルジ: 1。
        /// </summary>
        public static double Weight(int population,double strength){
            double placed=0.35+0.65*strength;
            switch(population){
                case PopulationDisk:return placed*(0.85-0.45*strength)/DiskWeightMean;
                case PopulationYoung:return placed*(0.15+0.45*strength)/YoungWeightMean;
                default:return 1;
            }
        }
        /// <summary>
        /// 倍率 <see cref="Weight"/> の最大（古い星は s = 0.675 で約 1.214、若い星は s = 1 で約 3.028）。点群のシェーダーは確率 w / 最大 で点を残し、
        /// 残した点を最大倍明るくします（腕を点の密度で見せる。光の総量の期待値は w と同じ）。
        /// </summary>
        public static double MaxWeight(int population){
            switch(population){
                case PopulationDisk:{double s=0.395/0.585;return Weight(PopulationDisk,s);}
                case PopulationYoung:return Weight(PopulationYoung,1);
                default:return 1;
            }
        }
        /// <summary>種族（点群の頂点に入れる番号）。0 = 回らない点群（恒星のカタログ・銀河・宇宙の網）。</summary>
        public const int PopulationNone=0,PopulationBulge=1,PopulationDisk=2,PopulationYoung=3;
        /// <summary>若い星の点の割合（以前の若い星の確率 0.15 + 0.45 s の、採用の重み 0.35 + 0.65 s での平均）。</summary>
        public const double YoungFraction=YoungWeightMean/(DiskWeightMean+YoungWeightMean);
        /// <summary>E[(0.35 + 0.65 s)(0.85 − 0.45 s)] と E[(0.35 + 0.65 s)(0.15 + 0.45 s)]（s = ((1 + cos φ)/2)³、φ 一様。E[s] = 5/16、E[s²] = 231/1024）。</summary>
        public const double DiskWeightMean=0.2975+0.395*5.0/16-0.2925*231.0/1024,YoungWeightMean=0.0525+0.255*5.0/16+0.2925*231.0/1024;

        /// <summary>
        /// J2000 の位置（天の川の座標系、kpc）の点の、時刻 t の位置。バルジは棒と一緒に剛体回転、円盤は Ω(R) で回ります（円盤の面の中の回転、高さはそのまま）。
        /// </summary>
        public static CosmicVector Position(CosmicVector j2000Kpc,int population,double secondsSinceJ2000,double sign){
            if(population==PopulationNone){return j2000Kpc;}
            double radius=Math.Sqrt(j2000Kpc.X*j2000Kpc.X+j2000Kpc.Z*j2000Kpc.Z);
            double angle=population==PopulationBulge?BarAngle(secondsSinceJ2000,sign):Angle(Omega(radius),secondsSinceJ2000,sign);
            double c=Math.Cos(angle),s=Math.Sin(angle);
            return new CosmicVector(j2000Kpc.X*c-j2000Kpc.Z*s,j2000Kpc.Y,j2000Kpc.X*s+j2000Kpc.Z*c);
        }
    }
}
