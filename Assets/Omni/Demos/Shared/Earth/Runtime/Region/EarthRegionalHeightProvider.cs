using System;
using VirtualGeometry.World;

namespace Omni.Earth{
    /// <summary>細部を足す前の高さ(m)を返せる高さの供給元。岩の多さなど、細部ではなく地形の大きな形で決める値に使う。</summary>
    public interface IEarthBasisHeight{
        double BasisHeightMeters(double unitX,double unitY,double unitZ);
        /// <summary>湖と川の水の割合(0〜1)。分からなければ 0。</summary>
        double WaterFraction(double unitX,double unitY,double unitZ);
    }

    /// <summary>
    /// 地球全体の高さ(<see cref="EarthReliefHeightProvider"/>)に、地域の実在の標高(<see cref="EarthRegionDem"/>)を混ぜる。
    /// 粗い格子の範囲の外は全体の高さのまま。縁から内側 <see cref="FeatherMeters"/> をかけて地域の高さへ替える。
    /// 細かい格子がある所は、その縁から内側 <see cref="FineFeatherMeters"/> をかけて粗い格子から細かい格子へ替える。
    /// 地域の高さには、格子より短い波長の起伏だけを手続きで足す(格子の 2 点ぶんの波長から 0.5 m まで。強さの規則は全体の起伏と同じ)。
    /// 見ている距離(メッシュの間隔)で格子を切り替えない。切り替えると、同じ場所の高さが Cell の細かさごとに変わり、継ぎ目に段ができる。
    /// 同じ引数には常に同じ値を返し、複数のスレッドから呼べる。
    /// </summary>
    public sealed class EarthRegionalHeightProvider:IThreadSafePlanetHeightProvider,IEarthBasisHeight{
        public const double FeatherMeters=30000,FineFeatherMeters=5000;
        /// <summary>地域で足す細かい起伏の、波長が半分になるごとの振幅の割合の指数(2^−H)。</summary>
        public const double RegionalHurst=1.0;
        private const double MetersPerDegree=Math.PI/180.0*EarthDefinition.RadiusMeters;

        private readonly EarthReliefHeightProvider global;
        private readonly EarthRegionDem coarse,fine;
        private readonly EarthErodedRelief coarseDetail,fineDetail;

        private readonly EarthRegionWaterMask water;

        /// <param name="water">水の地図(省略可)。水の上では細かい起伏を足さない(湖と川の水面を平らにする)。</param>
        public EarthRegionalHeightProvider(EarthReliefHeightProvider global,EarthRegionDem coarse,EarthRegionDem fine,EarthRegionWaterMask water=null){
            this.water=water;
            this.global=global??throw new ArgumentNullException(nameof(global));
            this.coarse=coarse??throw new ArgumentNullException(nameof(coarse));
            this.fine=fine;
            this.coarseDetail=Detail(coarse);
            this.fineDetail=fine!=null?Detail(fine):null;
            // 上界: 地球のいちばん高い山(約 8,850 m)と、全体の上界の大きい方に、細部の振幅を足す
            this.MaximumAbsoluteHeightMeters=Math.Max(global.MaximumAbsoluteHeightMeters,8900+this.coarseDetail.MaximumMeters);
        }

        // 格子の 2 点ぶんの波長より短い起伏。振幅は全体の起伏と同じ規則(28 km で 800 m、波長が半分になるごとに 2^−H 倍)で、その波長での値。
        // 重ね方は地域の外と同じく、傾きで細部を弱める(EarthErodedRelief)。傾きの初めの値は、実在の標高の格子の傾き。
        private static EarthErodedRelief Detail(EarthRegionDem dem){
            double cutoff=2*dem.StepDegrees*MetersPerDegree;
            double amplitude=EarthDefinition.ReliefAmplitudeMeters*Math.Pow(cutoff/EarthDefinition.ReliefCutoffMeters,EarthDefinition.ReliefHurst);
            // 格子より短い波長では、振幅をより速く減らす(なめらかさの指数 1.0)。0.75 では目の近くが数 m ごとのこぶの連なりになった。
            return new EarthErodedRelief(EarthDefinition.RadiusMeters,cutoff,amplitude,
                RegionalHurst,EarthDefinition.ReliefMinimumWavelengthMeters,EarthDefinition.ReliefSeed^0x41704C53u);
        }

        /// <summary>標高の格子の傾き(m/m、天体座標の 3 次元のベクトル)。格子 1 マス離れた東西南北の 4 点の差。</summary>
        private static void DemSlope(EarthRegionDem dem,double latitude,double longitude,out double sx,out double sy,out double sz){
            sx=sy=sz=0;
            double d=dem.StepDegrees;
            if(!dem.TrySample(latitude+d,longitude,out double n)||!dem.TrySample(latitude-d,longitude,out double s)||
               !dem.TrySample(latitude,longitude+d,out double e)||!dem.TrySample(latitude,longitude-d,out double w)){return;}
            double cosLatitude=Math.Max(Math.Cos(latitude*Math.PI/180.0),1e-3);
            double gNorth=(n-s)/(2*d*MetersPerDegree),gEast=(e-w)/(2*d*MetersPerDegree*cosLatitude);
            double lat=latitude*Math.PI/180.0,lon=longitude*Math.PI/180.0;
            // 東と北の単位ベクトル(EarthRegion.hlsl の EarthRegionNormal と同じ取り決め)
            double ex=-Math.Sin(lon),ey=0,ez=Math.Cos(lon);
            double nx=-Math.Sin(lat)*Math.Cos(lon),ny=Math.Cos(lat),nz=-Math.Sin(lat)*Math.Sin(lon);
            sx=gNorth*nx+gEast*ex;sy=gNorth*ny+gEast*ey;sz=gNorth*nz+gEast*ez;
        }

        public double MaximumAbsoluteHeightMeters{get;}
        public EarthRegionDem Coarse=>this.coarse;
        public EarthRegionDem Fine=>this.fine;
        public EarthRegionWaterMask Water=>this.water;

        /// <summary>範囲の縁から内側の距離(m。外なら負)の、混ぜる重み(0〜1、なめらか)。</summary>
        public static double EdgeWeight(EarthRegionDem dem,double latitude,double longitude,double featherMeters){
            double north=(dem.North-latitude)*MetersPerDegree,south=(latitude-dem.South)*MetersPerDegree;
            double scale=MetersPerDegree*Math.Cos(latitude*Math.PI/180.0);
            double west=(longitude-dem.West)*scale,east=(dem.East-longitude)*scale;
            double inside=Math.Min(Math.Min(north,south),Math.Min(west,east));
            double t=Math.Clamp(inside/featherMeters,0.0,1.0);
            return t*t*(3-2*t);
        }

        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            EarthRegionMath.LatitudeLongitude(unitX,unitY,unitZ,out double latitude,out double longitude);
            double weight=EdgeWeight(this.coarse,latitude,longitude,FeatherMeters);
            if(weight<=0){return this.global.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters);}
            double region=this.Regional(unitX,unitY,unitZ,latitude,longitude,spacingMeters);
            if(weight>=1){return region;}
            double outside=this.global.SampleHeightMeters(unitX,unitY,unitZ,spacingMeters);
            return outside+(region-outside)*weight;
        }

        private double Regional(double x,double y,double z,double latitude,double longitude,double spacing){
            double land=this.water!=null?1.0-this.water.Sample(latitude,longitude):1.0;
            this.coarse.TrySample(latitude,longitude,out double coarseBasis);
            double result=coarseBasis+this.Detail(this.coarse,this.coarseDetail,coarseBasis,land,x,y,z,latitude,longitude,spacing);
            if(this.fine==null){return result;}
            double fineWeight=EdgeWeight(this.fine,latitude,longitude,FineFeatherMeters);
            if(fineWeight<=0||!this.fine.TrySample(latitude,longitude,out double fineBasis)){return result;}
            double fineResult=fineBasis+this.Detail(this.fine,this.fineDetail,fineBasis,land,x,y,z,latitude,longitude,spacing);
            return result+(fineResult-result)*fineWeight;
        }

        private double Detail(EarthRegionDem dem,EarthErodedRelief detail,double basis,double land,double x,double y,double z,double latitude,double longitude,double spacing){
            double scale=land*EarthReliefHeightProvider.Weight(basis);
            if(scale<=0){return 0;}
            DemSlope(dem,latitude,longitude,out double sx,out double sy,out double sz);
            return detail.DetailMeters(x,y,z,spacing,scale,sx,sy,sz);
        }

        public double WaterFraction(double unitX,double unitY,double unitZ){
            if(this.water==null){return 0;}
            EarthRegionMath.LatitudeLongitude(unitX,unitY,unitZ,out double latitude,out double longitude);
            return this.water.Sample(latitude,longitude);
        }

        /// <summary>細部を足す前の高さ(全体の格子の標高と、地域の実在の標高を、同じ重みで混ぜたもの)。</summary>
        public double BasisHeightMeters(double unitX,double unitY,double unitZ){
            double outside=this.global.Basis.SampleHeightMeters(unitX,unitY,unitZ,0);
            EarthRegionMath.LatitudeLongitude(unitX,unitY,unitZ,out double latitude,out double longitude);
            double weight=EdgeWeight(this.coarse,latitude,longitude,FeatherMeters);
            if(weight<=0||!this.coarse.TrySample(latitude,longitude,out double region)){return outside;}
            if(this.fine!=null&&this.fine.TrySample(latitude,longitude,out double fineBasis)){
                region+=(fineBasis-region)*EdgeWeight(this.fine,latitude,longitude,FineFeatherMeters);
            }
            return outside+(region-outside)*weight;
        }
    }
}
