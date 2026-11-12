using System;
using NUnit.Framework;
using Omni.EarthToMoon.Editor;
using UnityEditor;
using UnityEngine;

namespace Omni.EarthToMoon.Tests{
    /// <summary>
    /// 月面の足元(P9 E1)の契約を検証します。月面座標の軸と、月面材質(LunarSurfaceLit)が共有材質を変えずに作られることです。
    /// </summary>
    public sealed class EarthToMoonMoonTests{
        [Test]
        public void MoonFrame(){
            {
                //月面座標の東・北・上(EarthToMoonIslandShadingがシェーダーへ渡す軸)は、MoonPointの局所軸と一致する
                Quaternion ground=EarthToMoonRideModel.MoonRotation;
                Vector3 east=ground*Vector3.right,north=ground*Vector3.forward,up=ground*Vector3.up;
                Vector3 Delta(double x,double h,double z){
                    var a=EarthToMoonRideModel.MoonPoint(0,0,0);
                    var b=EarthToMoonRideModel.MoonPoint(x,h,z);
                    var d=EarthToMoonMath.Subtract(b,a);
                    return new Vector3((float)EarthToMoonMath.Read(d.X),(float)EarthToMoonMath.Read(d.Y),(float)EarthToMoonMath.Read(d.Z));
                }
                Assert.That(Vector3.Distance(Delta(1,0,0),east),Is.LessThan(1e-5f));
                Assert.That(Vector3.Distance(Delta(0,0,1),north),Is.LessThan(1e-5f));
                Assert.That(Vector3.Distance(Delta(0,1,0),up),Is.LessThan(1e-5f));
            }
            {
                //上は月の中心から到着地点へ向かう(地表の外向き)
                var center=EarthToMoonMath.MoonCenter;
                var anchor=EarthToMoonRideModel.MoonPoint(0,0,0);
                var d=EarthToMoonMath.Subtract(anchor,center);
                var outward=new Vector3((float)EarthToMoonMath.Read(d.X),(float)EarthToMoonMath.Read(d.Y),(float)EarthToMoonMath.Read(d.Z)).normalized;
                Assert.That(Vector3.Dot(outward,EarthToMoonRideModel.MoonRotation*Vector3.up),Is.GreaterThan(0.9999f));
            }
        }

        [Test]
        public void MoonBodyRotationKeepsTheArrivalSiteAndTheMoonFacing(){
            // 月の本体(MoonRoot)のローカル座標は VG の向き(+X 到着地点 0N/0E、+Z 東経90度、+Y 北極)。
            // 地上フレーム(MoonRotation)の 上・東・北 と、月の本体の 到着地点・東経90度・北極 が同じ向きを指す(外から見た月の向きは 2026-11-12 より前と同じ)。
            Quaternion body=EarthToMoonRideModel.MoonBodyRotation,ground=EarthToMoonRideModel.MoonRotation;
            Vector3 Local(global::VirtualGeometry.World.PlanetDouble3 v)=>new Vector3((float)v.X,(float)v.Y,(float)v.Z);
            Assert.That(Vector3.Distance(body*Local(EarthToMoonMoonHeightSource.Up),ground*Vector3.up),Is.LessThan(1e-6f));
            Assert.That(Vector3.Distance(body*Local(EarthToMoonMoonHeightSource.East),ground*Vector3.right),Is.LessThan(1e-6f));
            Assert.That(Vector3.Distance(body*Local(EarthToMoonMoonHeightSource.North),ground*Vector3.forward),Is.LessThan(1e-6f));
            // 到着地点は、VG の正距円筒の向き(Moon デモのパック)で経度 0・緯度 0。
            var up=EarthToMoonMoonHeightSource.Up;
            Assert.That(Math.Atan2(up.Z,up.X),Is.EqualTo(0).Within(1e-12));
            Assert.That(Math.Asin(up.Y),Is.EqualTo(0).Within(1e-12));
        }

        [Test]
        public void ParseRockShapes(){
            var file=AssetDatabase.LoadAssetAtPath<TextAsset>(EarthToMoonSceneBuilder.Folder+"/Data/moon-rock-shapes.json");
            Vector3[][] shapes=EarthToMoonMoonSurface.ParseRockShapes(file);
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
                var builder=new SurfaceRockMeshBuilder(8,1737400,global::VirtualGeometry.World.PlanetZeroHeightProvider.Instance){ShapeTemplates=shapes};
                var rocks=new SurfaceRockCandidate[8];
                for(int i=0;i<rocks.Length;i++){
                    var direction=new global::VirtualGeometry.World.PlanetDouble3(0.01*i,0.02,1).Normalized;
                    rocks[i]=new SurfaceRockCandidate(default,direction,0.5+0.1*i,0.3*i,(uint)(1234+977*i));
                }
                builder.Reset(rocks,new global::VirtualGeometry.World.PlanetDouble3(0,0,1737400));
                while(builder.Step()){}
                var mesh=new Mesh();
                try{
                    builder.ApplyTo(mesh);
                    Vector3[] vertices=mesh.vertices;
                    for(int r=0;r<rocks.Length;r++){
                        double low=double.MaxValue,high=double.MinValue;
                        for(int v=r*60;v<r*60+60;v++){
                            var p=new global::VirtualGeometry.World.PlanetDouble3(vertices[v].x,vertices[v].y,vertices[v].z+1737400);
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

        [Test]
        public void LunarMaterial(){
            var lunar=AssetDatabase.LoadAssetAtPath<Material>(EarthToMoonSceneBuilder.Folder+"/Materials/LunarSurface.mat");
            Assert.That(lunar,Is.Not.Null,"月面の岩の材質(LunarSurface.mat)がありません。");
            {
                //岩の専用シェーダーと近景の詳細層を持つ
                Assert.That(lunar.shader.name,Is.EqualTo("Omni/EarthToMoon/LunarRockLit"));
                Assert.That(lunar.GetTexture("_MoonDetailA"),Is.InstanceOf<Texture2DArray>());
                Assert.That(lunar.GetTexture("_MoonDetailN"),Is.InstanceOf<Texture2DArray>());
            }
            {
                //岩の見分け(EarthToMoonMoonSurface.RockFlagProperty)は材質のプロパティで、地面の材質では0
                Assert.That(lunar.HasProperty(EarthToMoonMoonSurface.RockFlagProperty),Is.True);
                Assert.That(lunar.GetFloat(EarthToMoonMoonSurface.RockFlagProperty),Is.EqualTo(0));
            }
            {
                //月の地形(VG)の材質は、同じ値でシェーダーだけLunarTerrainVG
                var terrain=AssetDatabase.LoadAssetAtPath<Material>(EarthToMoonSceneBuilder.Folder+"/Materials/LunarTerrain.mat");
                Assert.That(terrain,Is.Not.Null);
                Assert.That(terrain.shader.name,Does.EndWith("Omni/EarthToMoon/LunarTerrainVG"));
            }
        }

        [Test]
        public void MoonTerrainDiagnosticsAreSettledOnlyWhenEveryCellIsReady(){
            //描いているCellがあり、未準備と作成中が無いときだけ落ち着いている
            Assert.That(new EarthToMoonTerrainDiagnostics(10,50,0,0).IsSettled,Is.True);
            Assert.That(new EarthToMoonTerrainDiagnostics(10,50,3,0).IsSettled,Is.False);
            Assert.That(new EarthToMoonTerrainDiagnostics(10,50,0,2).IsSettled,Is.False);
            //何も描いていない(未初期化)間は落ち着いたとみなさない
            Assert.That(default(EarthToMoonTerrainDiagnostics).IsSettled,Is.False);
        }
    }
}
