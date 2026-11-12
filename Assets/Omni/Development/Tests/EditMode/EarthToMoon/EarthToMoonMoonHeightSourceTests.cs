using System;
using NUnit.Framework;
using Omni.EarthToMoon.Editor;
using UnityEditor;
using UnityEngine;
using global::VirtualGeometry.World;

namespace Omni.EarthToMoon.Tests{
    /// <summary>
    /// 月面の高さ正本(パックの標高 → SLDEM → 細部・砂 → SLDEM の範囲で長い波を引く → 地ならし → 生成クレーター(VG の共通部品))の契約を検証します。
    /// 接地と最も細かいメッシュが同じ地表になること、頂点法線にはクレーターを入れないこと(陰影を二重にしない)、造成面が平らなこと、
    /// SLDEM を到着地点の±9.5kmで使い、そこでは SLDEM が表せる長い波の凸凹を足さないことです。
    /// 月全体の標高はパックの代わりに解析的な高さを使います(組み立ての契約はパックの有無に依らない)。
    /// </summary>
    public sealed class EarthToMoonMoonHeightSourceTests{
        private const double MinimumSpacing=EarthToMoonMoonSurface.MinimumMeshSpacingMeters;

        /// <summary>パックの代わりの、なめらかな月全体の標高(m)。</summary>
        private sealed class Basis:IThreadSafePlanetHeightProvider{
            public double MaximumAbsoluteHeightMeters=>3000;
            public double SampleHeightMeters(double x,double y,double z,double spacing)=>-700+300*Math.Sin(3*x+y)+200*Math.Cos(5*z-2*y);
        }

        private static float[] Regional(){
            var asset=AssetDatabase.LoadAssetAtPath<TextAsset>(EarthToMoonSceneBuilder.MoonRegionalPath);
            Assert.That(asset,Is.Not.Null,EarthToMoonSceneBuilder.MoonRegionalPath);
            return asset.GetData<float>().ToArray();
        }

        private const string ContractPath="Assets/Omni/Development/Tests/EditMode/EarthToMoon/EarthToMoonMoonFrameContract.compute";

        private static PlanetCraterHeightProvider Create(out PlanetLayeredHeightProvider grading)=>
            EarthToMoonMoonSurface.CreateHeightSource(new Basis(),Regional(),EarthToMoonSceneBuilder.MoonRegionalHash,out grading);

        private static double PlaneRadius=>EarthToMoonMath.Read(EarthToMoonMath.MoonRadius)+EarthToMoonRideModel.MoonAnchorElevation;

        /// <summary>到着地点を原点とする東・北(m)の月面の方向です。</summary>
        private static PlanetDouble3 Direction(double east,double north){
            return (EarthToMoonMoonFrame.Up*PlaneRadius+EarthToMoonMoonFrame.East*east+EarthToMoonMoonFrame.North*north).Normalized;
        }

        private static readonly (double east,double north)[] Points={(70,10),(130,-90),(420,260),(-1800,900),(3500,-2600),(12000,4000),(-25000,31000)};

        [Test]
        public void CratersAreInTheShapeButNotInTheShadingHeight(){
            var source=Create(out _);
            int dented=0;
            foreach(var p in Points){
                PlanetDouble3 d=Direction(p.east,p.north);
                //間隔0(接地・岩)のクレーターの凹みは、最も細かいメッシュの間隔と同じ
                Assert.That(source.SampleCraterHeightMeters(d.X,d.Y,d.Z,0),Is.EqualTo(source.SampleCraterHeightMeters(d.X,d.Y,d.Z,MinimumSpacing)).Within(1e-12));
                foreach(double spacing in new[]{0.25,1.0,8.0}){
                    double crater=source.SampleCraterHeightMeters(d.X,d.Y,d.Z,spacing);
                    if(crater!=0){dented++;}
                    Assert.That(source.SampleShadingHeightMeters(d.X,d.Y,d.Z,spacing),Is.EqualTo(source.SampleHeightMeters(d.X,d.Y,d.Z,spacing)-crater).Within(1e-9));
                }
            }
            // 近い点で比べられていることを確かめます(凹みのない点だけでは契約の確認になりません)。
            var dense=new System.Collections.Generic.List<double>();
            for(int i=0;i<400;i++){PlanetDouble3 d=Direction(200+i*0.7,150);dense.Add(source.SampleCraterHeightMeters(d.X,d.Y,d.Z,0.25));}
            Assert.That(dense.FindAll(h=>h!=0).Count,Is.GreaterThan(40));
        }

        [Test]
        public void TheArrivalPadIsFlatAtTheAnchorElevationAndHasNoRocks(){
            var source=Create(out PlanetLayeredHeightProvider grading);
            foreach(var p in new[]{(0.0,0.0),(20.0,-15.0),(-30.0,20.0)}){
                PlanetDouble3 d=Direction(p.Item1,p.Item2);
                Assert.That(source.SampleHeightMeters(d.X,d.Y,d.Z,MinimumSpacing),Is.EqualTo(EarthToMoonRideModel.MoonAnchorElevation).Within(1e-6));
                Assert.That(grading.SampleHeightBlend(d.X,d.Y,d.Z).ScatterWeight,Is.EqualTo(0).Within(1e-12),"地ならしの中に岩を置かない");
            }
            PlanetDouble3 far=Direction(3000,3000);
            Assert.That(grading.SampleHeightBlend(far.X,far.Y,far.Z).ScatterWeight,Is.EqualTo(1),"地ならしの外は岩を置く");
        }

        [Test]
        public void InsideTheSldemRangeTheCoarseHeightIsTheMeasuredGridWithoutFakeLongWaves(){
            // 到着地点から 5 km でも低周波は SLDEM。SLDEM の範囲では SLDEM が表せる長い波の凸凹を足さず、直径 250 m 以上の生成クレーターも置かないので、
            // 粗い間隔(128 m)の高さは SLDEM の格子の補間そのもの。
            var source=Create(out _);
            float[] regional=Regional();
            double radius=EarthToMoonMoonSurface.RadiusMeters;
            foreach(var p in new[]{(5000.0,1200.0),(-3000.0,-6500.0),(7800.0,-7800.0)}){
                PlanetDouble3 d=Direction(p.Item1,p.Item2);
                double e=PlanetDouble3.Dot(d,EarthToMoonMoonFrame.East),forward=PlanetDouble3.Dot(d,EarthToMoonMoonFrame.Up),n=PlanetDouble3.Dot(d,EarthToMoonMoonFrame.North);
                double x=Math.Atan2(e,forward)*radius,z=Math.Atan2(n,Math.Sqrt(e*e+forward*forward))*radius;
                double column=171.5+x/radius*180/Math.PI*512,row=171.5-z/radius*180/Math.PI*512;
                int x0=(int)Math.Floor(column),y0=(int)Math.Floor(row);
                double u=column-x0,v=row-y0;
                double a=regional[y0*344+x0]*(1-u)+regional[y0*344+x0+1]*u;
                double b=regional[(y0+1)*344+x0]*(1-u)+regional[(y0+1)*344+x0+1]*u;
                Assert.That(source.SampleHeightMeters(d.X,d.Y,d.Z,128),Is.EqualTo(a*(1-v)+b*v).Within(1e-3));
            }
        }

        [Test]
        public void OutsideTheSldemRangeTheDetailMatchesTheMoonDemo(){
            // SLDEM の範囲の外では、細部・砂は Moon デモと同じ(同じ遮断波長・値・シード)で、長い波を引かない。
            var source=Create(out _);
            var basis=new Basis();
            var moon=Omni.Demos.Bodies.BodySurfaceProfiles.Moon;
            double radius=EarthToMoonMoonSurface.RadiusMeters;
            var detail=new PlanetAmplifiedHeightProvider(basis,radius,2*Omni.Moon.MoonDefinition.QuadArcMeters(Omni.Moon.MoonDefinition.PackMaximumLevel),
                moon.DetailAmplitudeMeters,moon.DetailHurst,Omni.Moon.MoonDefinition.MinimumWavelengthMeters,moon.DetailSeed);
            var regolith=new PlanetAmplifiedHeightProvider(detail,radius,moon.RegolithWavelengthMeters,moon.RegolithAmplitudeMeters,moon.RegolithHurst,Omni.Moon.MoonDefinition.MinimumWavelengthMeters,moon.RegolithSeed);
            foreach(var p in new[]{(30000.0,2000.0),(-45000.0,-12000.0)}){
                PlanetDouble3 d=Direction(p.Item1,p.Item2);
                foreach(double spacing in new[]{0.5,16.0,512.0}){
                    double crater=source.SampleCraterHeightMeters(d.X,d.Y,d.Z,spacing);
                    Assert.That(source.SampleHeightMeters(d.X,d.Y,d.Z,spacing)-crater,Is.EqualTo(regolith.SampleHeightMeters(d.X,d.Y,d.Z,spacing)).Within(1e-9));
                }
            }
        }

        [Test]
        public void TryGetPlane(){
            {
                //到着地点の側だけで平面座標を使う(月の裏側は範囲外)
                Assert.That(EarthToMoonMoonFrame.TryGetPlane(new PlanetDouble3(-1,0,0),PlaneRadius,out _,out _),Is.False);
                Assert.That(EarthToMoonMoonFrame.TryGetPlane(Direction(61000,0),PlaneRadius,out _,out _),Is.False);
            }
            {
                //月面座標(MoonPoint、シェーダーへ渡す東・北・上)の点を月のローカル座標(MoonRootの回転=MoonBodyRotation)へ戻すと、
                //平面座標はシェーダーの式((東,北)×k、kは月の中心からの距離の比)と一致する
                Quaternion inverse=Quaternion.Inverse(EarthToMoonRideModel.MoonBodyRotation);
                foreach(var p in new[]{(0.0,0.0,0.0),(1500.0,-40.0,-800.0),(-30000.0,900.0,22000.0)}){
                    var delta=EarthToMoonMath.Subtract(EarthToMoonRideModel.MoonPoint(p.Item1,p.Item2,p.Item3),EarthToMoonMath.MoonCenter);
                    Vector3 local=inverse*new Vector3((float)EarthToMoonMath.Read(delta.X),(float)EarthToMoonMath.Read(delta.Y),(float)EarthToMoonMath.Read(delta.Z));
                    Assert.That(EarthToMoonMoonFrame.TryGetPlane(new PlanetDouble3(local.x,local.y,local.z),PlaneRadius,out double east,out double north),Is.True);
                    double a=1+p.Item2/PlaneRadius;
                    double k=1/Math.Sqrt(a*a+(p.Item1*p.Item1+p.Item3*p.Item3)/(PlaneRadius*PlaneRadius));
                    Assert.That(east,Is.EqualTo(p.Item1*k).Within(0.5));
                    Assert.That(north,Is.EqualTo(p.Item3*k).Within(0.5));
                }
            }
            // 描画(E2LunarPlanePoint、画素の月面座標から)とCPU(方向から)が同じ平面座標を返す。
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(ContractPath);
            Assert.That(shader,Is.Not.Null);
            var random=new System.Random(926);
            var inputs=new Vector4[512];
            for(int i=0;i<inputs.Length;i++){
                inputs[i]=new Vector4((float)((random.NextDouble()-0.5)*110000),(float)((random.NextDouble()-0.5)*110000),
                    (float)((random.NextDouble()-0.5)*4000),(float)PlaneRadius);
            }
            Vector4[] actual=Dispatch(shader,"Plane",inputs);
            for(int i=0;i<inputs.Length;i++){
                var position=EarthToMoonMoonFrame.Up*(PlaneRadius+inputs[i].z)+EarthToMoonMoonFrame.East*inputs[i].x+EarthToMoonMoonFrame.North*inputs[i].y;
                Assert.That(EarthToMoonMoonFrame.TryGetPlane(position,PlaneRadius,out double east,out double north),Is.True);
                Assert.That(actual[i].x,Is.EqualTo(east).Within(0.02));
                Assert.That(actual[i].y,Is.EqualTo(north).Within(0.02));
            }
        }

        /// <summary>契約用のcomputeを1回実行し、結果を同期して読み戻します(EditModeの非同期の読み戻しは、Editorがフレームを進めないと完了しません)。</summary>
        private static Vector4[] Dispatch(ComputeShader shader,string kernelName,Vector4[] inputs){
            using(var input=new ComputeBuffer(inputs.Length,16))
            using(var output=new ComputeBuffer(inputs.Length,16)){
                input.SetData(inputs);
                int kernel=shader.FindKernel(kernelName);
                shader.SetBuffer(kernel,"_Inputs",input);shader.SetBuffer(kernel,"_Results",output);
                shader.SetInt("_Count",inputs.Length);
                shader.Dispatch(kernel,(inputs.Length+63)/64,1,1);
                var result=new Vector4[inputs.Length];
                output.GetData(result);
                return result;
            }
        }
    }
}
