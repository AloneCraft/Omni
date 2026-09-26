using System;
using NUnit.Framework;
using Omni.EarthToMoon2.Editor;
using UnityEditor;
using UnityEngine;

namespace Omni.EarthToMoon2.Tests{
    /// <summary>
    /// 月面の足元(P9 E1)の契約を検証します。月面座標の軸と、月面材質(LunarSurfaceLit)が共有材質を変えずに作られることです。
    /// </summary>
    public sealed class EarthToMoon2MoonTests{
        [Test]
        public void MoonFrame(){
            {
                //月面座標の東・北・上(EarthToMoon2IslandShadingがシェーダーへ渡す軸)は、MoonPointの局所軸と一致する
                Quaternion ground=EarthToMoon2RideModel.MoonRotation;
                Vector3 east=ground*Vector3.right,north=ground*Vector3.forward,up=ground*Vector3.up;
                Vector3 Delta(double x,double h,double z){
                    var a=EarthToMoon2RideModel.MoonPoint(0,0,0);
                    var b=EarthToMoon2RideModel.MoonPoint(x,h,z);
                    var d=EarthToMoon2Math.Subtract(b,a);
                    return new Vector3((float)EarthToMoon2Math.Read(d.X),(float)EarthToMoon2Math.Read(d.Y),(float)EarthToMoon2Math.Read(d.Z));
                }
                Assert.That(Vector3.Distance(Delta(1,0,0),east),Is.LessThan(1e-5f));
                Assert.That(Vector3.Distance(Delta(0,0,1),north),Is.LessThan(1e-5f));
                Assert.That(Vector3.Distance(Delta(0,1,0),up),Is.LessThan(1e-5f));
            }
            {
                //上は月の中心から到着地点へ向かう(地表の外向き)
                var center=EarthToMoon2Math.MoonCenter;
                var anchor=EarthToMoon2RideModel.MoonPoint(0,0,0);
                var d=EarthToMoon2Math.Subtract(anchor,center);
                var outward=new Vector3((float)EarthToMoon2Math.Read(d.X),(float)EarthToMoon2Math.Read(d.Y),(float)EarthToMoon2Math.Read(d.Z)).normalized;
                Assert.That(Vector3.Dot(outward,EarthToMoon2RideModel.MoonRotation*Vector3.up),Is.GreaterThan(0.9999f));
            }
        }

        [Test]
        public void ParseRockShapes(){
            var file=AssetDatabase.LoadAssetAtPath<TextAsset>(EarthToMoon2SceneBuilder.Folder+"/Data/moon-rock-shapes.json");
            Vector3[][] shapes=EarthToMoon2MoonSurface.ParseRockShapes(file);
            {
                //スキャン岩7種類、各12頂点、水平の直径が1
                Assert.That(shapes.Length,Is.EqualTo(7));
                foreach(Vector3[] shape in shapes){
                    Assert.That(shape.Length,Is.EqualTo(12));
                    float horizontal=0;
                    foreach(Vector3 p in shape){horizontal=Mathf.Max(horizontal,new Vector2(p.x,p.z).magnitude*2);}
                    Assert.That(horizontal,Is.EqualTo(1).Within(1e-3f));
                }
            }
            {
                //型を使った岩は、型の高さの30〜50%(頂点のばらつき±8%を含めて25〜55%)が地面に埋まる
                var builder=new Omni.PlanetSurface.SurfaceRockMeshBuilder(8,1737400,new FlatHeight()){ShapeTemplates=shapes};
                var rocks=new Omni.PlanetSurface.SurfaceRockCandidate[8];
                for(int i=0;i<rocks.Length;i++){
                    var direction=new Omni.PlanetSurface.SurfaceVector(0.01*i,0.02,1).Normalized;
                    rocks[i]=new Omni.PlanetSurface.SurfaceRockCandidate(default,direction,0.5+0.1*i,0.3*i,(uint)(1234+977*i));
                }
                builder.Reset(rocks,new Omni.PlanetSurface.SurfaceVector(0,0,1737400));
                while(builder.Step()){}
                var mesh=new Mesh();
                try{
                    builder.ApplyTo(mesh);
                    Vector3[] vertices=mesh.vertices;
                    for(int r=0;r<rocks.Length;r++){
                        double low=double.MaxValue,high=double.MinValue;
                        for(int v=r*60;v<r*60+60;v++){
                            var p=new Omni.PlanetSurface.SurfaceVector(vertices[v].x,vertices[v].y,vertices[v].z+1737400);
                            double h=p.Length-1737400;
                            low=Math.Min(low,h);high=Math.Max(high,h);
                        }
                        double buried=-low/(high-low);
                        Assert.That(buried,Is.InRange(0.25,0.55),"rock "+r);
                    }
                }finally{
                    UnityEngine.Object.DestroyImmediate(mesh);
                }
            }
        }
        private sealed class FlatHeight:Omni.PlanetSurface.IPlanetSurfaceHeightSource{
            public double MaximumAbsoluteHeightMeters=>0;
            public double SampleHeightMeters(double unitX,double unitY,double unitZ)=>0;
        }

        [Test]
        public void LunarMaterial(){
            var lunar=AssetDatabase.LoadAssetAtPath<Material>(EarthToMoon2SceneBuilder.Folder+"/Materials/LunarSurface.mat");
            var shared=AssetDatabase.LoadAssetAtPath<Material>(EarthToMoon2SceneBuilder.MoonMaterialPath);
            Assert.That(lunar,Is.Not.Null,"buildで月面材質を作ってから実行してください。");
            {
                //専用シェーダーと近景の詳細層を持ち、共有材質の値とキーワードを保つ
                Assert.That(lunar.shader.name,Is.EqualTo("Omni/EarthToMoon2/LunarSurfaceLit"));
                Assert.That(lunar.GetTexture("_MoonDetailA"),Is.InstanceOf<Texture2DArray>());
                Assert.That(lunar.GetTexture("_MoonDetailN"),Is.InstanceOf<Texture2DArray>());
                Assert.That(lunar.GetTexture("_PlanetAlbedoTiles"),Is.EqualTo(shared.GetTexture("_PlanetAlbedoTiles")));
                Assert.That(lunar.shaderKeywords,Is.EquivalentTo(shared.shaderKeywords));
            }
            {
                //岩の見分け(PlanetSurfaceLod.RockMaterialFlagProperty)は材質のプロパティで、地面の材質では0
                Assert.That(lunar.HasProperty(EarthToMoon2MoonSurface.RockFlagProperty),Is.True);
                Assert.That(lunar.GetFloat(EarthToMoon2MoonSurface.RockFlagProperty),Is.EqualTo(0));
            }
            {
                //共有材質(EarthToMoonの月面)は原本のシェーダーのまま
                Assert.That(shared.shader.name,Is.EqualTo("Omni/PlanetSurface/ProceduralLit"));
            }
        }

        [Test]
        public void CatchUpBudget(){
            Omni.PlanetSurface.PlanetSurfaceDiagnostics Lod(int deepest,int desired)=>new Omni.PlanetSurface.PlanetSurfaceDiagnostics(100,100,deepest,1000,desired);
            {
                //遅れていなければ既定の予算
                Assert.That(EarthToMoon2MoonSurface.CatchUpBudget(2,60,Lod(9,10)),Is.EqualTo(2));
                Assert.That(EarthToMoon2MoonSurface.CatchUpBudget(2,60,Lod(12,3)),Is.EqualTo(2));
            }
            {
                //遅れている間はフレーム時間の2割(フレームレートの低いEditorほど1フレームに多く進める)
                Assert.That(EarthToMoon2MoonSurface.CatchUpBudget(2,30,Lod(5,10)),Is.EqualTo(6).Within(1e-9));
            }
            {
                //上限は10ms
                Assert.That(EarthToMoon2MoonSurface.CatchUpBudget(2,100,Lod(1,18)),Is.EqualTo(10));
            }
            {
                //フレームレートの高いPlayerでは既定の予算のまま
                Assert.That(EarthToMoon2MoonSurface.CatchUpBudget(2,8,Lod(1,18)),Is.EqualTo(2));
            }
            {
                //フレーム時間が未測定(有限でない)なら既定の予算
                Assert.That(EarthToMoon2MoonSurface.CatchUpBudget(2,double.NaN,Lod(1,18)),Is.EqualTo(2));
            }
        }
    }
}
