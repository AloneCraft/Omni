using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.Omni.Tests{
    /// <summary>
    /// 物体の三角形メッシュを地形の三角形メッシュへ落とす接地(<see cref="PlanetTerrainContact"/>)、CPU で作る Cell の頂点(<see cref="PlanetCellMeshBuilder"/>)、
    /// 細部の増幅(<see cref="PlanetAmplifiedHeightProvider"/>)、方向から Cell を探す処理(<see cref="PlanetCellLocator"/>)の外から見た振る舞い。
    /// </summary>
    public sealed class PlanetTerrainContactTests{
        private static readonly PlanetDouble3 Down=new PlanetDouble3(0,0,-1);

        private static PlanetTriangleSoup UvSphere(PlanetDouble3 center,double radius,int longitude,int latitude){
            var soup=new PlanetTriangleSoup();
            for(int j=0;j<=latitude;j++){
                double theta=Math.PI*j/latitude;
                for(int i=0;i<=longitude;i++){
                    double phi=2*Math.PI*i/longitude;
                    soup.AddVertex(center+new PlanetDouble3(Math.Sin(theta)*Math.Cos(phi),Math.Sin(theta)*Math.Sin(phi),Math.Cos(theta))*radius);
                }
            }
            for(int j=0;j<latitude;j++){
                for(int i=0;i<longitude;i++){
                    int a=j*(longitude+1)+i,b=a+1,c=a+longitude+1,d=c+1;
                    soup.AddTriangle(a,c,b);soup.AddTriangle(b,c,d);
                }
            }
            return soup;
        }

        private static PlanetTriangleSoup HeightGrid(Func<double,double,double> height,double half,int quads){
            var soup=new PlanetTriangleSoup();
            for(int j=0;j<=quads;j++){
                for(int i=0;i<=quads;i++){
                    double x=-half+2*half*i/quads,y=-half+2*half*j/quads;
                    soup.AddVertex(new PlanetDouble3(x,y,height(x,y)));
                }
            }
            for(int j=0;j<quads;j++){
                for(int i=0;i<quads;i++){
                    int a=j*(quads+1)+i,b=a+1,c=a+quads+1,d=c+1;
                    soup.AddTriangle(a,c,b);soup.AddTriangle(b,c,d);
                }
            }
            return soup;
        }

        [Test]
        public void BallOnAPlaneTouchesWithThePoleVertex(){
            const double r=0.11;
            PlanetTriangleSoup ball=UvSphere(new PlanetDouble3(0.0003,-0.0002,0.5),r,64,32);
            PlanetTriangleSoup plane=HeightGrid((x,y)=>0,0.2,40);
            Assert.That(PlanetTerrainContact.TrySolve(ball,plane,Down,out PlanetContactResult result),Is.True);
            Assert.That(result.Travel,Is.EqualTo(0.5-r).Within(1e-12));
            Assert.That(PlanetTerrainContact.VertexGap(ball,plane,Down,result.Travel),Is.InRange(-1e-12,1e-9),"動かした後に離れても、めり込んでもいない");
        }

        /// <summary>
        /// 斜面 z = s·x: 解析的な球は中心が r√(1+s²) の高さで触れる。多面体の球(頂点は球面の上、面は内側)は解析解以上で、差は sag 以下。
        /// 真上から半径で置く方法(移動量 h − r)は斜面にめり込む。
        /// </summary>
        [Test]
        public void BallOnASlopeStopsAtTheTangentHeight(){
            const double r=0.11,slope=0.3;
            const int longitude=128;
            PlanetTriangleSoup ball=UvSphere(new PlanetDouble3(0,0,0.5),r,longitude,longitude/2);
            PlanetTriangleSoup plane=HeightGrid((x,y)=>slope*x,0.2,60);
            Assert.That(PlanetTerrainContact.TrySolve(ball,plane,Down,out PlanetContactResult result),Is.True);
            double analytic=0.5-r*Math.Sqrt(1+slope*slope);
            double sag=r*(1-Math.Cos(Math.PI/(longitude/2)));
            Assert.That(result.Travel,Is.InRange(analytic-1e-12,analytic+sag+1e-12));
            Assert.That(PlanetTerrainContact.VertexGap(ball,plane,Down,result.Travel),Is.GreaterThanOrEqualTo(-1e-12));
            Assert.That(0.5-r,Is.GreaterThan(result.Travel+1e-3),"真上から半径で置くと 1 mm より深くめり込む");
        }

        /// <summary>細かい起伏(波長 3 mm、振幅 0.3 mm)でも、最初の接触で止まる(少しでも先へ動かすとめり込む)。</summary>
        [Test]
        public void BallOnBumpsStopsAtTheFirstContact(){
            PlanetTriangleSoup ball=UvSphere(new PlanetDouble3(0.00123,0.00077,0.3),0.11,128,64);
            PlanetTriangleSoup bumps=HeightGrid((x,y)=>0.0003*Math.Sin(x/0.003*2*Math.PI)*Math.Cos(y/0.0041*2*Math.PI),0.03,60);
            Assert.That(PlanetTerrainContact.TrySolve(ball,bumps,Down,out PlanetContactResult result),Is.True);
            Assert.That(PlanetTerrainContact.VertexGap(ball,bumps,Down,result.Travel),Is.GreaterThanOrEqualTo(-1e-12));
            Assert.That(PlanetTerrainContact.VertexGap(ball,bumps,Down,result.Travel+1e-6),Is.LessThan(0),"1 µm 先へ動かすとめり込む");
        }

        /// <summary>
        /// 凹みのある物体(皿を伏せた形: 縁が低く中央が高い)を、中央だけが高い地形に落とす。縁と尖りのどちらが先に触れるかで、止まる距離が変わる。
        /// </summary>
        [Test]
        public void ConcaveBodyIsStoppedByATerrainPeak(){
            var dish=new PlanetTriangleSoup();
            // 中央が高く(z=0.02)、縁が低い(z=0)、上下逆の浅い円錐。
            int apex=dish.AddVertex(new PlanetDouble3(0,0,0.12));
            const int ring=32;
            for(int i=0;i<ring;i++){double a=2*Math.PI*i/ring;dish.AddVertex(new PlanetDouble3(0.05*Math.Cos(a),0.05*Math.Sin(a),0.1));}
            for(int i=0;i<ring;i++){dish.AddTriangle(apex,1+i,1+(i+1)%ring);}
            // 地形: 中央に高さ 0.015 の尖り(縁の下は 0)。
            PlanetTriangleSoup peak=HeightGrid((x,y)=>Math.Max(0,0.015-0.5*Math.Sqrt(x*x+y*y)),0.08,40);
            Assert.That(PlanetTerrainContact.TrySolve(dish,peak,Down,out PlanetContactResult result),Is.True);
            // 尖りの先(z=0.015)が凹みの頂点(z=0.12)に当たるのは 0.105 動いた後、縁(z=0.1)が地面(0)に着くのは 0.1 動いた後。先に縁が着く。
            Assert.That(result.Travel,Is.EqualTo(0.1).Within(1e-9));
            // 尖りを高くすると(0.03)、縁より先に尖りが凹みの面に当たる(0.09 < 0.1)。
            PlanetTriangleSoup tall=HeightGrid((x,y)=>Math.Max(0,0.03-0.5*Math.Sqrt(x*x+y*y)),0.08,40);
            Assert.That(PlanetTerrainContact.TrySolve(dish,tall,Down,out PlanetContactResult tallResult),Is.True);
            Assert.That(tallResult.Travel,Is.EqualTo(0.09).Within(1e-9));
        }

        /// <summary>CPU で作る月の Cell(標高 0、階層 25、quad 約 1.3 mm)の頂点は、半径 R の球面の上にある(誤差 R·2^-52 の桁)。</summary>
        [Test]
        public void MoonCellVerticesLieOnTheSphere(){
            const double radius=1737400;
            Assert.That(LogicalScalar.TryFromDouble(radius,out LogicalScalar logicalRadius),Is.True);
            PlanetCellKey key=PlanetCellKey.Root(4);
            for(int level=0;level<25;level++){key=key.Child(level%4);}
            Assert.That(PlanetCellFrame.TryCreate(in key,in logicalRadius,out PlanetCellFrame frame),Is.True);
            var builder=new PlanetCellMeshBuilder(64);
            var vertices=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
            double quad=radius*Math.PI*0.5*Math.Pow(2,-key.Level)/64;
            Assert.That(builder.Build(in frame,radius,PlanetZeroHeightProvider.Instance,quad,(float)(quad*2),new Vector4(0,0,1,0),vertices,0,out Vector4 bounds,out double _,out double _),Is.True);
            frame.Origin.X.TryToDouble(out double ox);frame.Origin.Y.TryToDouble(out double oy);frame.Origin.Z.TryToDouble(out double oz);
            double worst=0;
            for(int i=0;i<65*65;i++){
                Vector3 p=vertices[i].Position;
                double x=ox+p.x,y=oy+p.y,z=oz+p.z;
                worst=Math.Max(worst,Math.Abs(Math.Sqrt(x*x+y*y+z*z)-radius));
            }
            Assert.That(worst,Is.LessThan(1e-8));
            Assert.That(bounds.w,Is.GreaterThan(quad*30).And.LessThan(quad*64));
            // skirt は grid の辺の頂点から内向きに下げる。
            int grid=65*65;
            Vector3 top=vertices[0].Position,skirt=vertices[grid].Position;
            Assert.That((top-skirt).magnitude,Is.EqualTo((float)(quad*2)).Within((float)(quad*1e-3)));
        }

        /// <summary>CPU の Cell の頂点は、GPU の生成と同じ式(移植元の float の PlanetCellGeometry 相当)と、その float の丸めの範囲で一致する。</summary>
        [Test]
        public void CellVerticesFollowTheGpuFormula(){
            const float radius=10000;
            Assert.That(LogicalScalar.TryFromFloat(radius,out LogicalScalar logicalRadius),Is.True);
            PlanetCellKey key=PlanetCellKey.Root(2).Child(1).Child(2).Child(3);
            Assert.That(PlanetCellFrame.TryCreate(in key,in logicalRadius,out PlanetCellFrame frame),Is.True);
            var builder=new PlanetCellMeshBuilder(64);
            var vertices=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
            Assert.That(builder.Build(in frame,radius,PlanetZeroHeightProvider.Instance,1,0,new Vector4(0,0,1,0),vertices,0,out Vector4 _,out double _,out double _),Is.True);
            for(int j=0;j<=64;j+=16){
                for(int i=0;i<=64;i+=16){
                    PlanetCellMeshBuilder.SpherePoint(in frame,64,radius,i,j,out double x,out double y,out double z,out double _,out double _,out double _);
                    Vector3 cpu=vertices[j*65+i].Position;
                    Assert.That(Math.Abs(cpu.x-x)+Math.Abs(cpu.y-y)+Math.Abs(cpu.z-z),Is.LessThan(1e-3),i+","+j);
                }
            }
        }

        [Test]
        public void AmplifiedDetailIsDeterministicBandLimitedAndBounded(){
            var amplified=new PlanetAmplifiedHeightProvider(PlanetZeroHeightProvider.Instance,1737400,950,20,0.87,0.001,12345);
            double x=0.3,y=0.4,z=Math.Sqrt(1-0.25);
            Assert.That(amplified.SampleHeightMeters(x,y,z,0.01),Is.EqualTo(amplified.SampleHeightMeters(x,y,z,0.01)));
            double full=amplified.DetailMeters(x,y,z,0);
            Assert.That(amplified.DetailMeters(x,y,z,0.01)+amplified.ResidualDetailMeters(x,y,z,0.01),Is.EqualTo(full).Within(1e-9),"細部 + 残差 = 全帯域");
            Assert.That(Math.Abs(full),Is.LessThanOrEqualTo(amplified.DetailMaximumMeters));
            Assert.That(PlanetAmplifiedHeightProvider.BandWeight(1,0.5),Is.EqualTo(0),"波長が間隔の 2 倍で 0");
            Assert.That(PlanetAmplifiedHeightProvider.BandWeight(4,1),Is.EqualTo(1),"4 倍で 1");
            Assert.That(amplified.Octaves,Is.EqualTo(20),"950 m から 1 mm まで");
        }

        private sealed class AllReady:IPlanetCellResidency{
            public bool IsReady(in PlanetCellKey key){return true;}
            public void Request(in PlanetCellKey key,float priority){}
            public void Touch(in PlanetCellKey key){}
            public bool TryGetBounds(in PlanetCellKey key,out Vector3 offset,out float radius){offset=default;radius=0;return false;}
        }

        /// <summary>
        /// 接地の領域に掛かる Cell は、カメラが遠くても近くても、ちょうど領域の階層で選ばれる(遠ければ細かく、近ければ粗く、画面の誤差の判定を上書きする)。
        /// 領域から離れた Cell は、従来どおり画面の誤差で決まる。
        /// </summary>
        [Test]
        public void ContactRegionPinsTheCellLevel(){
            const float radius=1737400;
            const int contactLevel=25;
            Assert.That(LogicalScalar.TryFromFloat(radius,out LogicalScalar logicalRadius),Is.True);
            var point=new LogicalVector3(LogicalScalar.Zero,logicalRadius,LogicalScalar.Zero);
            var region=new PlanetContactRegion(in point,0.11f,contactLevel);
            foreach(double height in new[]{0.3,3000.0,3.0e6}){
                var selector=new PlanetCellSelector(radius,0f,64,40,2){TargetPixels=2,Hysteresis=0.1f,ContactRegions=new[]{region}};
                Assert.That(LogicalScalar.TryFromDouble(height,out LogicalScalar lift),Is.True);
                Assert.That(LogicalScalar.TryAdd(in logicalRadius,in lift,out LogicalScalar eye),Is.True);
                var camera=new LogicalVector3(LogicalScalar.Zero,eye,LogicalScalar.Zero);
                var view=new PlanetSelectionView(in camera,in logicalRadius,Matrix4x4.identity,Vector3.zero,1,null,1000,0.01f,false,true);
                var output=new List<PlanetCellKey>();var refined=new HashSet<PlanetCellKey>();
                selector.Select(in view,new AllReady(),null,output,refined);
                HashSet<PlanetCellKey> around=PlanetCellLocator.KeysAround(in point,0.11f,contactLevel,radius);
                int pinned=0;
                foreach(PlanetCellKey key in output){
                    PlanetCellKey probe=key;
                    // 選ばれた Cell が領域の Cell(またはその子孫)なら、階層はちょうど領域の階層。
                    while(probe.Level>contactLevel){probe=probe.Parent();}
                    if(probe.Level==contactLevel&&around.Contains(probe)){
                        Assert.That(key.Level,Is.EqualTo(contactLevel),"高さ "+height+" m の "+key);
                        pinned++;
                    }
                }
                Assert.That(pinned,Is.GreaterThan(0),"高さ "+height+" m で領域の Cell が選ばれる");
            }
        }

        [Test]
        public void DescentPathHoldsEveryAncestorChildren(){
            var key=new PlanetCellKey(2,6,new PlanetCellCoordinate(21,0),new PlanetCellCoordinate(40,0));
            var path=new HashSet<PlanetCellKey>();
            PlanetCellLocator.AddDescentPath(in key,path);
            PlanetCellKey ancestor=key;
            while(ancestor.Level>0){
                ancestor=ancestor.Parent();
                for(int child=0;child<4;child++){Assert.That(path,Does.Contain(ancestor.Child(child)),"階層 "+ancestor.Level+" の子 "+child);}
            }
            Assert.That(path,Does.Contain(key),"自身は親の子として入る");
            Assert.That(path.Count,Is.EqualTo(key.Level*4),"階層 1 から key まで、各階層 4 つ");
            for(int face=0;face<CubeSphere.FaceCount;face++){Assert.That(path.Contains(PlanetCellKey.Root(face)),Is.False,"root は選択が常に要求する");}
        }

        [Test]
        public void LocatorFindsTheCellThatContainsTheDirection(){
            for(int face=0;face<CubeSphere.FaceCount;face++){
                PlanetCellKey key=PlanetCellKey.Root(face);
                for(int level=0;level<22;level++){key=key.Child((level*3+face)%4);}
                Assert.That(LogicalScalar.TryFromDouble(1737400,out LogicalScalar radius),Is.True);
                Assert.That(PlanetCellFrame.TryCreate(in key,in radius,out PlanetCellFrame frame),Is.True);
                PlanetCellMeshBuilder.CenterDirection(in frame,out double dx,out double dy,out double dz);
                Assert.That(PlanetCellLocator.KeyAt(dx,dy,dz,key.Level),Is.EqualTo(key),"面 "+face);
                HashSet<PlanetCellKey> around=PlanetCellLocator.KeysAround(frame.SphereOrigin,0.11f,key.Level,1737400);
                Assert.That(around,Does.Contain(key));
                Assert.That(around.Count,Is.InRange(4,64));
            }
        }
    }
}
