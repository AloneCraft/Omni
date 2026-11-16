using System;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using VirtualGeometry.Streaming;
using VirtualGeometry.World;

namespace Omni.Moon.Tests{
    /// <summary>地面の POM の座標系(<see cref="MoonPomMapping"/>): Cell の原点の位相と双対基底が、面の座標から決まる w を再現し、隣の Cell・別の階層と境界で連続すること。</summary>
    public sealed class MoonPomMappingTests{
        private const double Period=MoonDefinition.PomPeriodMeters;
        private const double Radius=MoonDefinition.RadiusMeters+500.0;

        private static PlanetCellKey Key(int face,int level,uint x,uint y){
            return new PlanetCellKey(face,level,new PlanetCellCoordinate(x,0),new PlanetCellCoordinate(y,0));
        }

        // 物体空間の位置(Cell の原点からの差)から、CPU の値で w を求める(shader の式)。
        private static double2 WFromMapping(in PlanetCellKey key,double3 positionFromOrigin,double originRadius){
            Assert.That(MoonPomMapping.TryCell(in key,Period,out Vector2 phase,out Vector3 dualU,out Vector3 dualV),Is.True);
            double3 du=new double3(dualU.x,dualU.y,dualU.z),dv=new double3(dualV.x,dualV.y,dualV.z);
            return new double2(phase.x+math.dot(positionFromOrigin,du)/originRadius,phase.y+math.dot(positionFromOrigin,dv)/originRadius);
        }

        private static double3 OriginOf(in PlanetCellKey key){
            CubeGridMap.DirectionFromCell(key.Face,key.Level,(uint)key.X.Low,(uint)key.Y.Low,0.5,0.5,out double x,out double y,out double z);
            return new double3(x,y,z)*Radius;
        }

        private static double3 PointOf(in PlanetCellKey key,double u,double v){
            CubeGridMap.DirectionFromCell(key.Face,key.Level,(uint)key.X.Low,(uint)key.Y.Low,u,v,out double x,out double y,out double z);
            return new double3(x,y,z)*Radius;
        }

        // 点の w の正確な値(写像そのもの、double)。
        private static double2 ExactW(double3 position){
            Assert.That(MoonPomMapping.TryChart(math.normalize(position),Period,out double wu,out double wv),Is.True);
            return new double2(wu,wv);
        }

        private static double WrappedDifference(double a,double b){
            double d=a-b;
            return d-Math.Round(d);
        }

        [Test]
        public void MappingReproducesTheChartCoordinateInsideACell([Values(0,2,5)] int face,[Values(18,20,24)] int level){
            // 1 次の近似(Cell の中は双対基底による線形)の誤差は Cell の幅の 2 乗に比例する。POM が描かれる目から 40 m 以内の Cell は階層 18(10 m)以上。
            // 階層 16(41 m)では、着地点から遠い所(面 2、着地点の反対側に近い)で 9 mm ずれる。
            uint count=1u<<level;
            uint x=count/3+1,y=count/2+7;
            PlanetCellKey key=Key(face,level,x,y);
            double3 origin=OriginOf(in key);
            double worst=0;
            for(int j=0;j<=4;j++){
                for(int i=0;i<=4;i++){
                    double u=i/4.0,v=j/4.0;
                    double3 point=PointOf(in key,u,v);
                    double2 w=WFromMapping(in key,point-origin,Radius);
                    double2 exact=ExactW(point);
                    worst=Math.Max(worst,Math.Max(Math.Abs(WrappedDifference(w.x,exact.x)),Math.Abs(WrappedDifference(w.y,exact.y))));
                }
            }
            Assert.That(worst,Is.LessThan(1e-3),"face "+face+" level "+level+": the worst error is "+worst*Period*1000+" mm");
        }

        // 目の高さ 1 cm で細層(テクセル 62 µm)・微層(8 µm)の座標が合うには、粗層の w が深い階層でもマイクロメートルの精度で要る(細層・微層は粗層の w に整数倍率を掛けるので、誤差も同じ倍率で効く)。
        [Test]
        public void MappingIsAccurateToMicrometersAtTheDeepestLevels([Values(26,28,30)] int level){
            uint count=1u<<level;
            PlanetCellKey key=Key(2,level,count/3+1,count/2+7);
            double3 origin=OriginOf(in key);
            double worstMeters=0;
            for(int j=0;j<=4;j++){
                for(int i=0;i<=4;i++){
                    double u=i/4.0,v=j/4.0;
                    double3 point=PointOf(in key,u,v);
                    double2 w=WFromMapping(in key,point-origin,Radius);
                    double2 exact=ExactW(point);
                    worstMeters=Math.Max(worstMeters,Math.Max(Math.Abs(WrappedDifference(w.x,exact.x)),Math.Abs(WrappedDifference(w.y,exact.y)))*Period);
                }
            }
            Assert.That(worstMeters,Is.LessThan(2e-6),"level "+level+": the worst coordinate error is "+worstMeters*1e6+" µm (the fine layer's texel is 62 µm)");
            // 微層の座標(粗層の w × 512)の誤差は、微層のテクセル(7.8 µm)の 1/4 より小さい。
            Assert.That(worstMeters,Is.LessThan(MoonDefinition.PomMicroPeriodMeters/MoonDefinition.PomMicroTextureSize/4.0),"the micro layer's coordinate error stays within a quarter texel");
        }

        [Test]
        public void TheFineAndMicroPeriodsAreWholeFractionsOfTheCoarsePeriod(){
            Assert.That(MoonDefinition.PomFinePeriodMeters*MoonDefinition.PomFineScale,Is.EqualTo(MoonDefinition.PomPeriodMeters).Within(1e-15));
            Assert.That(MoonDefinition.PomMicroPeriodMeters*MoonDefinition.PomMicroScale,Is.EqualTo(MoonDefinition.PomPeriodMeters).Within(1e-15));
            Assert.That(MoonDefinition.PomMicroScale%MoonDefinition.PomFineScale,Is.EqualTo(0),"each finer layer is a whole multiple of the one above (the phase of one is the other's times a whole number)");
            // 1 画素(目の高さ 1 cm で約 0.0145 mm)に対して、層のテクセル: 粗層 2 mm(138 倍)、細層 62.5 µm(4.3 倍)、微層 7.8 µm(画素より細かい)。
            Assert.That(MoonDefinition.PomFinePeriodMeters/MoonDefinition.PomFineTextureSize,Is.EqualTo(62.5e-6).Within(1e-9));
            Assert.That(MoonDefinition.PomMicroPeriodMeters/MoonDefinition.PomMicroTextureSize,Is.LessThan(0.0145e-3));
        }

        [Test]
        public void ThePomCoordinateSystemStopsAtLevel30(){
            Assert.That(MoonPomMapping.TryCell(Key(0,30,12345,6789),Period,out _,out _,out _),Is.True);
            Assert.That(MoonPomMapping.TryCell(Key(0,31,12345,6789),Period,out _,out _,out _),Is.False);
            Assert.That(MoonDefinition.MaximumLevel,Is.LessThanOrEqualTo(30),"the level cap must not exceed the POM coordinate system");
        }

        [Test]
        public void NeighbouringCellsAgreeOnTheirSharedEdge([Values(0,3)] int face,[Values(18,22)] int level){
            uint count=1u<<level;
            uint x=count/2,y=count/4+3;
            PlanetCellKey a=Key(face,level,x,y),b=Key(face,level,x+1,y);
            PlanetCellKey above=Key(face,level,x,y+1);
            for(int k=0;k<=4;k++){
                double t=k/4.0;
                double2 fromA=WFromMapping(in a,PointOf(in a,1.0,t)-OriginOf(in a),Radius);
                double2 fromB=WFromMapping(in b,PointOf(in b,0.0,t)-OriginOf(in b),Radius);
                Assert.That(Math.Abs(WrappedDifference(fromA.x,fromB.x)),Is.LessThan(1e-3),"u edge, level "+level);
                Assert.That(Math.Abs(WrappedDifference(fromA.y,fromB.y)),Is.LessThan(1e-3),"u edge v, level "+level);
                double2 up=WFromMapping(in above,PointOf(in above,t,0.0)-OriginOf(in above),Radius);
                double2 down=WFromMapping(in a,PointOf(in a,t,1.0)-OriginOf(in a),Radius);
                Assert.That(Math.Abs(WrappedDifference(up.x,down.x)),Is.LessThan(1e-3),"v edge, level "+level);
                Assert.That(Math.Abs(WrappedDifference(up.y,down.y)),Is.LessThan(1e-3),"v edge v, level "+level);
            }
        }

        [Test]
        public void ParentAndChildAgreeAtTheSamePoint(){
            const int level=20;
            uint count=1u<<level;
            PlanetCellKey child=Key(1,level,count/2+5,count/2+9);
            PlanetCellKey parent=child.Parent();
            // 子の (0.25, 0.75) は、親の中では ((X 下位ビット+0.25)/2, ...)。
            double u=0.25,v=0.75;
            uint childX=(uint)child.X.Low,childY=(uint)child.Y.Low;
            double parentU=((childX&1u)+u)/2.0,parentV=((childY&1u)+v)/2.0;
            double3 point=PointOf(in child,u,v);
            double2 fromChild=WFromMapping(in child,point-OriginOf(in child),Radius);
            double2 fromParent=WFromMapping(in parent,point-OriginOf(in parent),Radius);
            Assert.That(Math.Abs(WrappedDifference(fromChild.x,fromParent.x)),Is.LessThan(2e-3));
            Assert.That(Math.Abs(WrappedDifference(fromChild.y,fromParent.y)),Is.LessThan(2e-3));
            Assert.That(parentU,Is.InRange(0.0,1.0));Assert.That(parentV,Is.InRange(0.0,1.0));
        }

        [Test]
        public void TheDualBasisLiesInTheGroundPlane(){
            PlanetCellKey key=Key(4,20,300000,410000);
            Assert.That(MoonPomMapping.TryCell(in key,Period,out _,out Vector3 dualU,out Vector3 dualV),Is.True);
            double3 up=math.normalize(OriginOf(in key));
            Assert.That(Math.Abs(math.dot(up,new double3(dualU.x,dualU.y,dualU.z))/math.length(new double3(dualU.x,dualU.y,dualU.z))),Is.LessThan(1e-4));
            Assert.That(Math.Abs(math.dot(up,new double3(dualV.x,dualV.y,dualV.z))/math.length(new double3(dualV.x,dualV.y,dualV.z))),Is.LessThan(1e-4));
        }

        // 等角の写像: どの Cell でも、地面に沿った 2 方向の双対基底は、長さが等しく直交する(模様が一方向に伸びない)。
        // 立方体の面の座標では、着地点で縮尺が方向で 1.36 倍違い、約 8° ずれていた(足元の模様が縦に 2 倍以上伸びた)。
        [Test]
        public void TheDualBasisIsIsotropicEverywhere([Values(0,1,2,3,4,5)] int face,[Values(10,20,28)] int level){
            uint count=1u<<level;
            foreach(var fraction in new[]{0.07,0.31,0.5,0.93}){
                PlanetCellKey key=Key(face,level,(uint)(count*fraction),(uint)(count*(1.0-fraction*0.8)));
                Assert.That(MoonPomMapping.TryCell(in key,Period,out _,out Vector3 dualU,out Vector3 dualV),Is.True,"face "+face+" level "+level);
                double3 u=new double3(dualU.x,dualU.y,dualU.z),v=new double3(dualV.x,dualV.y,dualV.z);
                Assert.That(math.length(u)/math.length(v),Is.EqualTo(1.0).Within(2e-3),"equal length, face "+face+" level "+level+" fraction "+fraction);
                Assert.That(math.dot(u,v)/(math.length(u)*math.length(v)),Is.EqualTo(0.0).Within(2e-3),"orthogonal, face "+face+" level "+level+" fraction "+fraction);
            }
        }

        // 縮尺は着地点で 1 周期 = Period m(その点で、地面に沿って 1 m 動くと w が 1/Period 変わる)。離れると滑らかにずれる(1 km で 0.02% 未満)。
        [Test]
        public void TheChartScaleIsOnePeriodAtTheLandingSite(){
            double3 site=MoonTourMath.Direction(MoonDefinition.PomChartLatitudeDegrees,MoonDefinition.PomChartLongitudeDegrees);
            MoonTourMath.LocalFrame(site,out double3 east,out double3 north);
            double r=MoonDefinition.RadiusMeters;
            foreach(var heading in new[]{east,north,math.normalize(east+north)}){
                double3 shifted=math.normalize(site+heading*(1.0/r));
                Assert.That(MoonPomMapping.TryChart(site,Period,out double u0,out double v0),Is.True);
                Assert.That(MoonPomMapping.TryChart(shifted,Period,out double u1,out double v1),Is.True);
                Assert.That(Math.Sqrt((u1-u0)*(u1-u0)+(v1-v0)*(v1-v0))*Period,Is.EqualTo(1.0).Within(1e-3),"1 m on the ground is 1/period in w");
            }
            double3 near=math.normalize(site+east*(1000.0/r));
            MoonPomMapping.TryChart(near,Period,out double un,out double vn);
            MoonPomMapping.TryChart(math.normalize(near+east*(1.0/r)),Period,out double un1,out double vn1);
            Assert.That(Math.Sqrt((un1-un)*(un1-un)+(vn1-vn)*(vn1-vn))*Period,Is.EqualTo(1.0).Within(2e-4),"1 km away the scale has hardly moved");
        }

        // 立方体の辺をまたいでも w が連続する(面の座標では辺で切れた)。
        [Test]
        public void TheCoordinateIsContinuousAcrossACubeEdge(){
            double3 onEdge=math.normalize(new double3(1,1,0.3));
            double3 a=math.normalize(onEdge+new double3(0.001,-0.001,0)/MoonDefinition.RadiusMeters),b=math.normalize(onEdge+new double3(-0.001,0.001,0)/MoonDefinition.RadiusMeters);
            MoonPomMapping.TryChart(a,Period,out double au,out double av);
            MoonPomMapping.TryChart(b,Period,out double bu,out double bv);
            Assert.That(Math.Abs(au-bu)*Period,Is.LessThan(0.01));
            Assert.That(Math.Abs(av-bv)*Period,Is.LessThan(0.01));
        }
    }

    /// <summary>
    /// 粗層を Cell の頂点の本物の高さにする(<see cref="MoonPomDisplacementProvider"/>)と、その CPU の高さ場(<see cref="MoonPomHeightField"/>)。
    /// GPU の texture と同じ式(trilinear・wrap)であること、平均が 0 で地面を動かさないこと、メッシュの間隔より短い波長がミップで落ちること。
    /// </summary>
    public sealed class MoonPomDisplacementTests{
        private static byte[] HalfChain(float[] baseLevel,int size){
            var bytes=new System.Collections.Generic.List<byte>();
            float[] level=baseLevel;
            for(int s=size;s>=1;s>>=1){
                foreach(float value in level){ushort half=(ushort)math.f32tof16(value);bytes.Add((byte)(half&0xff));bytes.Add((byte)(half>>8));}
                if(s==1){break;}
                int next=s/2;
                var smaller=new float[next*next];
                for(int y=0;y<next;y++){for(int x=0;x<next;x++){
                    smaller[y*next+x]=0.25f*(level[(2*y)*s+2*x]+level[(2*y)*s+2*x+1]+level[(2*y+1)*s+2*x]+level[(2*y+1)*s+2*x+1]);
                }}
                level=smaller;
            }
            return bytes.ToArray();
        }

        [Test]
        public void TheFieldReproducesTexelCentersWrapsAndAveragesInTheMips(){
            const int size=8;
            var baseLevel=new float[size*size];
            for(int i=0;i<baseLevel.Length;i++){baseLevel[i]=((i*37)%16)/16f;}
            var field=new MoonPomHeightField(HalfChain(baseLevel,size),size);
            for(int y=0;y<size;y++){for(int x=0;x<size;x++){
                Assert.That(field.Sample((x+0.5)/size,(y+0.5)/size,0),Is.EqualTo(baseLevel[y*size+x]).Within(1e-3),"texel centre "+x+","+y);
            }}
            Assert.That(field.Sample(0.3+5.0,0.7-3.0,0),Is.EqualTo(field.Sample(0.3,0.7,0)).Within(1e-9),"wraps with the period");
            double mean=0;foreach(float value in baseLevel){mean+=value;}mean/=baseLevel.Length;
            Assert.That(field.Mean,Is.EqualTo(mean).Within(2e-3),"the coarsest mip is the mean");
            Assert.That(field.Sample(0.123,0.456,20),Is.EqualTo(field.Mean).Within(1e-9),"a lod beyond the chain is the mean everywhere");
            Assert.That(field.Sample(0.25,0.25,0.5),Is.InRange(Math.Min(field.Sample(0.25,0.25,0),field.Sample(0.25,0.25,1))-1e-3,Math.Max(field.Sample(0.25,0.25,0),field.Sample(0.25,0.25,1))+1e-3),"between two mips");
        }

        private static MoonPomDisplacementProvider Provider(out MoonPomHeightField field){
            TextAsset asset=UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(Omni.Moon.Editor.MoonPomHeightBuilder.BytesPath);
            Assert.That(asset,Is.Not.Null,"the coarse height resource");
            field=new MoonPomHeightField(asset.bytes,MoonDefinition.PomTextureSize);
            return new MoonPomDisplacementProvider(PlanetZeroHeightProvider.Instance,field,MoonDefinition.PomPeriodMeters,MoonDefinition.PomPhysicalRangeMeters);
        }

        private static double3 SitePoint(System.Random random,double radiusMeters){
            double3 site=MoonTourMath.Direction(MoonDefinition.PomChartLatitudeDegrees,MoonDefinition.PomChartLongitudeDegrees);
            MoonTourMath.LocalFrame(site,out double3 east,out double3 north);
            double a=(random.NextDouble()-0.5)*20.0/radiusMeters,b=(random.NextDouble()-0.5)*20.0/radiusMeters;
            return math.normalize(site+east*a+north*b);
        }

        [Test]
        public void TheDisplacementHasNoMeanAndTheMipsRemoveWhatTheMeshCannotShow(){
            MoonPomDisplacementProvider provider=Provider(out MoonPomHeightField field);
            var random=new System.Random(7);
            double sum=0,sumSquares=0,coarseSquares=0;int n=4000;
            double max=double.MinValue,min=double.MaxValue;
            for(int i=0;i<n;i++){
                double3 d=SitePoint(random,MoonDefinition.RadiusMeters);
                double full=provider.DisplacementMeters(d.x,d.y,d.z,0);
                double coarse=provider.DisplacementMeters(d.x,d.y,d.z,1.0);
                sum+=full;sumSquares+=full*full;coarseSquares+=coarse*coarse;
                max=Math.Max(max,full);min=Math.Min(min,full);
            }
            double mean=sum/n,spread=Math.Sqrt(sumSquares/n),coarseSpread=Math.Sqrt(coarseSquares/n);
            Assert.That(Math.Abs(mean),Is.LessThan(0.15*spread),"the displacement is about mean-free (mean "+mean*1000+" mm, spread "+spread*1000+" mm)");
            Assert.That(coarseSpread,Is.LessThan(0.05*spread),"a mesh spacing of 1 m removes everything the texture holds (period 2 m, texels 2 mm)");
            Assert.That(max-min,Is.GreaterThan(0.03),"pits and pebbles span centimetres: "+(max-min)*1000+" mm");
        }

        [Test]
        public void TheDisplacementVariesSmoothlyWithTheSpacingAndAddsToTheBasis(){
            MoonPomDisplacementProvider provider=Provider(out _);
            var random=new System.Random(11);
            for(int i=0;i<200;i++){
                double3 d=SitePoint(random,MoonDefinition.RadiusMeters);
                double a=provider.DisplacementMeters(d.x,d.y,d.z,0.0100),b=provider.DisplacementMeters(d.x,d.y,d.z,0.0105);
                Assert.That(Math.Abs(a-b),Is.LessThan(0.002),"no jump between neighbouring mesh spacings (the LOD of a cell)");
                Assert.That(provider.SampleHeightMeters(d.x,d.y,d.z,0.01),Is.EqualTo(provider.DisplacementMeters(d.x,d.y,d.z,0.01)).Within(1e-12),"the basis is zero here, so the height is the displacement");
                Assert.That(provider.SampleShadingHeightMeters(d.x,d.y,d.z,0.01),Is.EqualTo(provider.SampleHeightMeters(d.x,d.y,d.z,0.01)).Within(1e-12));
            }
            Assert.That(provider.MaximumAbsoluteHeightMeters,Is.GreaterThanOrEqualTo(MoonDefinition.PomPhysicalRangeMeters));
        }

        [Test]
        public void ThePebblesStandOutOfTheMeanLevelByCentimetres(){
            MoonPomDisplacementProvider provider=Provider(out MoonPomHeightField field);
            double highest=0;
            for(int y=0;y<512;y++){for(int x=0;x<512;x++){
                highest=Math.Max(highest,(field.Sample((x+0.5)/512,(y+0.5)/512,0)-field.Mean)*MoonDefinition.PomPhysicalRangeMeters);
            }}
            Assert.That(highest,Is.GreaterThan(0.02),"the tallest pebble tops reach more than 2 cm above the mean ("+highest*1000+" mm)");
        }
    }
}
