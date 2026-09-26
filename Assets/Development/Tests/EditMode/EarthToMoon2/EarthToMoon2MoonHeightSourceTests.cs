using System;
using NUnit.Framework;
using Omni.EarthToMoon2.Editor;
using Omni.PlanetSurface;
using UnityEditor;
using UnityEngine;

namespace Omni.EarthToMoon2.Tests{
    /// <summary>
    /// 月面の高さ正本(生成クレーターの凹みを含む)の契約を検証します。接地と最も細かいメッシュが同じ地表になること、
    /// 頂点法線と法線atlasにはクレーターを入れないこと(陰影を二重にしない)、造成面が平らなこと、SLDEMを到着地点の±9.5kmで使うことです。
    /// </summary>
    public sealed class EarthToMoon2MoonHeightSourceTests{
        private const double MinimumSpacing=0.25;

        private static EarthToMoon2MoonHeightSource Create(){
            var definition=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>(EarthToMoon2SceneBuilder.MoonDefinitionPath);
            var regional=AssetDatabase.LoadAssetAtPath<TextAsset>(EarthToMoon2SceneBuilder.MoonRegionalPath);
            Assert.That(definition,Is.Not.Null);Assert.That(regional,Is.Not.Null);
            var source=EarthToMoon2MoonSurface.CreateHeightSource(definition,regional,EarthToMoon2SceneBuilder.MoonRegionalHash,MinimumSpacing);
            Assert.That(source,Is.InstanceOf<EarthToMoon2MoonHeightSource>());
            return (EarthToMoon2MoonHeightSource)source;
        }

        private static double PlaneRadius=>EarthToMoon2Math.Read(EarthToMoon2Math.MoonRadius)+EarthToMoon2RideModel.MoonAnchorElevation;

        /// <summary>到着地点を原点とする東・北(m)の月面の方向です。</summary>
        private static SurfaceVector Direction(double east,double north){
            return (EarthToMoon2MoonHeightSource.Up*PlaneRadius+EarthToMoon2MoonHeightSource.East*east+EarthToMoon2MoonHeightSource.North*north).Normalized;
        }

        private static readonly (double east,double north)[] Points={(70,10),(130,-90),(420,260),(-1800,900),(3500,-2600),(12000,4000),(-25000,31000)};

        [Test]
        public void SampleHeightBlend(){
            var source=Create();
            {
                //法線atlasが使う合成(自然地形×重み+上書き)は、クレーターを含まない頂点法線用の高さと一致する
                foreach(var p in Points){
                    SurfaceVector d=Direction(p.east,p.north);
                    foreach(double spacing in new[]{0.5,4.0,64.0}){
                        double atlas=source.SampleHeightBlend(d).Apply(source.NaturalSource.SampleHeightMeters(d,spacing));
                        Assert.That(atlas,Is.EqualTo(source.SampleShadingHeightMeters(d,spacing)).Within(1e-6));
                    }
                }
            }
        }

        [Test]
        public void SampleHeightMeters(){
            var source=Create();
            {
                //間隔0(接地・岩)のクレーターの凹みは、最も細かいメッシュの間隔と同じ(共有coreの生成帯域は従来どおり間隔0で全帯域)
                foreach(var p in Points){
                    SurfaceVector d=Direction(p.east,p.north);
                    Assert.That(source.SampleCraterHeightMeters(d,0),Is.EqualTo(source.SampleCraterHeightMeters(d,MinimumSpacing)).Within(1e-12));
                    Assert.That(source.SampleHeightMeters(d.X,d.Y,d.Z),Is.EqualTo(source.SampleShadingHeightMeters(d,0)+source.SampleCraterHeightMeters(d,MinimumSpacing)).Within(1e-9));
                }
            }
            {
                //到着施設の造成面は平ら(クレーターも実データも入らない)
                foreach(var p in new[]{(0.0,0.0),(20.0,-15.0),(-30.0,20.0)}){
                    Assert.That(source.SampleHeightMeters(Direction(p.Item1,p.Item2),MinimumSpacing),
                        Is.EqualTo(EarthToMoon2RideModel.MoonAnchorElevation).Within(1e-6));
                }
            }
            {
                //到着地点から5kmでも、低周波はSLDEM(以前は±256mだけ)。実データの範囲では直径250m以上の生成クレーターを置かないので、粗い間隔の高さはSLDEMそのもの
                var regional=AssetDatabase.LoadAssetAtPath<TextAsset>(EarthToMoon2SceneBuilder.MoonRegionalPath).GetData<float>();
                double radius=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>(EarthToMoon2SceneBuilder.MoonDefinitionPath).RadiusMeters;
                foreach(var p in new[]{(5000.0,1200.0),(-3000.0,-6500.0),(7800.0,-7800.0)}){
                    SurfaceVector d=Direction(p.Item1,p.Item2);
                    double e=d.X,forward=d.Y,n=d.Z;
                    double x=Math.Atan2(e,forward)*radius,z=Math.Atan2(n,Math.Sqrt(e*e+forward*forward))*radius;
                    double column=171.5+x/radius*180/Math.PI*512,row=171.5-z/radius*180/Math.PI*512;
                    int x0=(int)Math.Floor(column),y0=(int)Math.Floor(row);
                    double u=column-x0,v=row-y0;
                    double a=regional[y0*344+x0]*(1-u)+regional[y0*344+x0+1]*u;
                    double b=regional[(y0+1)*344+x0]*(1-u)+regional[(y0+1)*344+x0+1]*u;
                    Assert.That(source.SampleHeightMeters(d,128),Is.EqualTo(a*(1-v)+b*v).Within(1e-3));
                }
            }
        }

        [Test]
        public void SampleShadingHeightMeters(){
            var source=Create();
            {
                //頂点法線用の高さは、形状の高さからクレーターの凹みだけを除いたもの
                int dented=0;
                foreach(var p in Points){
                    SurfaceVector d=Direction(p.east,p.north);
                    foreach(double spacing in new[]{0.25,1.0,8.0}){
                        double crater=source.SampleCraterHeightMeters(d,spacing);
                        if(crater!=0){dented++;}
                        Assert.That(source.SampleShadingHeightMeters(d,spacing),Is.EqualTo(source.SampleHeightMeters(d,spacing)-crater).Within(1e-9));
                    }
                }
                // 近い点で比べられていることを確かめます(凹みのない点だけでは契約の確認になりません)。
                var dense=new System.Collections.Generic.List<double>();
                for(int i=0;i<400;i++){dense.Add(source.SampleCraterHeightMeters(Direction(200+i*0.7,150),0.25));}
                Assert.That(dense.FindAll(h=>h!=0).Count,Is.GreaterThan(40));
            }
        }

        [Test]
        public void TryGetPlane(){
            {
                //到着地点の側だけで平面座標を使う(月の裏側は範囲外)
                Assert.That(EarthToMoon2MoonHeightSource.TryGetPlane(new SurfaceVector(0,-1,0),PlaneRadius,out _,out _),Is.False);
                Assert.That(EarthToMoon2MoonHeightSource.TryGetPlane(Direction(61000,0),PlaneRadius,out _,out _),Is.False);
            }
            {
                //月面座標(MoonPoint、シェーダーへ渡す東・北・上)の点を月のローカル座標(MoonRootの回転=MoonRotation)へ戻すと、
                //平面座標はシェーダーの式((東,北)×k、kは月の中心からの距離の比)と一致する
                Quaternion inverse=Quaternion.Inverse(EarthToMoon2RideModel.MoonRotation);
                foreach(var p in new[]{(0.0,0.0,0.0),(1500.0,-40.0,-800.0),(-30000.0,900.0,22000.0)}){
                    var delta=EarthToMoon2Math.Subtract(EarthToMoon2RideModel.MoonPoint(p.Item1,p.Item2,p.Item3),EarthToMoon2Math.MoonCenter);
                    Vector3 local=inverse*new Vector3((float)EarthToMoon2Math.Read(delta.X),(float)EarthToMoon2Math.Read(delta.Y),(float)EarthToMoon2Math.Read(delta.Z));
                    Assert.That(EarthToMoon2MoonHeightSource.TryGetPlane(new SurfaceVector(local.x,local.y,local.z),PlaneRadius,out double east,out double north),Is.True);
                    double a=1+p.Item2/PlaneRadius;
                    double k=1/Math.Sqrt(a*a+(p.Item1*p.Item1+p.Item3*p.Item3)/(PlaneRadius*PlaneRadius));
                    Assert.That(east,Is.EqualTo(p.Item1*k).Within(0.5));
                    Assert.That(north,Is.EqualTo(p.Item3*k).Within(0.5));
                }
            }
            // 描画(E2LunarCraterPlane、画素の月面座標から)とCPU(方向から)が同じ平面座標を返す。
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(EarthToMoon2CraterFieldTests.ContractPath);
            Assert.That(shader,Is.Not.Null);
            var random=new System.Random(926);
            var inputs=new Vector4[512];
            for(int i=0;i<inputs.Length;i++){
                inputs[i]=new Vector4((float)((random.NextDouble()-0.5)*110000),(float)((random.NextDouble()-0.5)*110000),
                    (float)((random.NextDouble()-0.5)*4000),(float)PlaneRadius);
            }
            Vector4[] actual=EarthToMoon2CraterFieldTests.Dispatch(shader,"Plane",inputs);
            for(int i=0;i<inputs.Length;i++){
                var position=EarthToMoon2MoonHeightSource.Up*(PlaneRadius+inputs[i].z)+EarthToMoon2MoonHeightSource.East*inputs[i].x+EarthToMoon2MoonHeightSource.North*inputs[i].y;
                Assert.That(EarthToMoon2MoonHeightSource.TryGetPlane(position,PlaneRadius,out double east,out double north),Is.True);
                Assert.That(actual[i].x,Is.EqualTo(east).Within(0.02));
                Assert.That(actual[i].y,Is.EqualTo(north).Within(0.02));
            }
        }
    }
}
