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
                //共有材質(EarthToMoonの月面)は原本のシェーダーのまま
                Assert.That(shared.shader.name,Is.EqualTo("Omni/PlanetSurface/ProceduralLit"));
            }
        }
    }
}
