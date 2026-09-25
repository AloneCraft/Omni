using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.EarthToMoon2.Tests{
    /// <summary>
    /// 歩行モード(P10)の施設の歩行面を検証します。上面は塊の最大値、段差0.5mより高い塊は壁、搭乗路は客室の前から施設の外まで歩けます。
    /// 環状の塊はEarthToMoon2MeshKit.Ringと同じ多角形・同じ区間単位の切り欠きです。
    /// </summary>
    public sealed class EarthToMoon2WalkSurfaceTests{
        private static readonly double Cabin=EarthToMoon2RideModel.CabinOffset;

        private static (double X,double Z) Radial(double degrees,double radius){
            double a=degrees*Math.PI/180;
            return (Math.Cos(a)*radius,Math.Sin(a)*radius);
        }

        /// <summary>
        /// 生成済みの地上アンカーのメッシュ(EarthGroundFrame_*、頂点は施設の局所座標)と光線の最初の交差の名前を返します。当たらなければnullです。
        /// </summary>
        private static string FirstGroundFrameHit(Vector3 origin,Vector3 direction,float length){
            string nearestName=null;float nearest=length;
            foreach(string guid in AssetDatabase.FindAssets("EarthGroundFrame_ t:Mesh",new[]{"Assets/Omni/Demo/EarthToMoon2/Meshes/Structures"})){
                var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(AssetDatabase.GUIDToAssetPath(guid));
                Assert.That(mesh.isReadable,Is.True,mesh.name);
                Vector3[] vertices=mesh.vertices;int[] triangles=mesh.triangles;
                for(int i=0;i<triangles.Length;i+=3){
                    Vector3 a=vertices[triangles[i]],e1=vertices[triangles[i+1]]-a,e2=vertices[triangles[i+2]]-a,p=Vector3.Cross(direction,e2);
                    float determinant=Vector3.Dot(e1,p);
                    if(Mathf.Abs(determinant)<1e-9f){continue;}
                    Vector3 t=origin-a,q=Vector3.Cross(t,e1);
                    float u=Vector3.Dot(t,p)/determinant,v=Vector3.Dot(direction,q)/determinant,d=Vector3.Dot(e2,q)/determinant;
                    if(u<0||v<0||u+v>1||d<=0||d>=nearest){continue;}
                    nearest=d;nearestName=mesh.name;
                }
            }
            return nearestName;
        }

        [Test]
        public void TopAt(){
            var earth=EarthToMoon2WalkSurface.EarthAnchor();
            {
                //施設の外は地形の上(0)
                Assert.That(earth.TopAt(0,-1000),Is.EqualTo(0));
                Assert.That(earth.TopAt(1000,1000),Is.EqualTo(0));
            }
            {
                //基部の台座(東の方位、半径60m)は64m
                Assert.That(earth.TopAt(0,60),Is.EqualTo(64));
            }
            {
                //搭乗路の床と乗降台は、基部の切り欠き(236.25〜303.75度の3区間)の中にある
                Assert.That(earth.TopAt(Cabin,-48),Is.EqualTo(0.4));
                Assert.That(earth.TopAt(Cabin,-7),Is.EqualTo(0.5));
            }
            {
                //段状テラスは重なる環の高い方(下段9m、上段17m)
                Assert.That(earth.TopAt(200,0),Is.EqualTo(9));
                Assert.That(earth.TopAt(300,0),Is.EqualTo(17));
            }
            {
                //8角形のテラスは辺の中央で頂点より内側にある(外縁430mの辺の中央は397m)
                var edge=Radial(0,400);
                Assert.That(earth.TopAt(edge.X,edge.Z),Is.EqualTo(0));
                var vertex=Radial(22.5,420);
                Assert.That(earth.TopAt(vertex.X,vertex.Z),Is.EqualTo(9));
            }
            {
                //腕の橋脚の上段は22m
                var pier=Radial(22.5,562);
                Assert.That(earth.TopAt(pier.X,pier.Z),Is.EqualTo(22));
            }
            {
                //フィンとテザーは乗れない塊。搭乗路の両側の2枚(247.5度・292.5度)は最下部が開口
                var fin=Radial(22.5,60);
                Assert.That(earth.TopAt(fin.X,fin.Z),Is.EqualTo(EarthToMoon2WalkSurface.SolidHeightMeters));
                var doorway=Radial(292.5,30);
                Assert.That(earth.TopAt(doorway.X,doorway.Z),Is.EqualTo(0));
                Assert.That(earth.TopAt(0,0),Is.EqualTo(EarthToMoon2WalkSurface.SolidHeightMeters));
            }
        }

        [Test]
        public void CanStep(){
            var earth=EarthToMoon2WalkSurface.EarthAnchor();
            {
                //地面から搭乗路の床(0.4m)へは上がれる
                Assert.That(earth.CanStep(0,Cabin,-48),Is.True);
            }
            {
                //床から手すり(1.5m)へは上がれない
                Assert.That(earth.CanStep(0.4,Cabin+5,-48),Is.False);
            }
            {
                //テラスの外側の壁(地面から9m)は上がれず、上段から下段へは降りられる
                Assert.That(earth.CanStep(0,191,0),Is.False);
                Assert.That(earth.CanStep(17,200,0),Is.True);
            }
            {
                //基部の外周(14m)は地面から上がれない
                Assert.That(earth.CanStep(0,0,115),Is.False);
            }
        }

        [Test]
        public void EarthAnchor(){
            var earth=EarthToMoon2WalkSurface.EarthAnchor();
            {
                //客室の後ろの乗降台から、芯の入口の敷居、搭乗路、基部と段状テラスの切り欠き、エプロンを通って施設の外まで一歩ずつ歩ける
                double feet=earth.TopAt(Cabin,-2);
                Assert.That(feet,Is.EqualTo(0.5));
                for(double z=-2.5;z>=-1000;z-=0.5){
                    Assert.That(earth.CanStep(feet,Cabin,z),Is.True,$"z={z}");
                    feet=earth.TopAt(Cabin,z);
                }
                Assert.That(feet,Is.EqualTo(0));
            }
            {
                //乗降台から芯の中(客室の位置)へ入れる
                Assert.That(earth.CanStep(0.5,Cabin,0),Is.True);
            }
            {
                //搭乗路から横へは手すりで出られない
                Assert.That(earth.CanStep(0.4,Cabin-5,-48),Is.False);
            }
            {
                //生成された施設メッシュでも、搭乗路(乗降台から床の端まで)の膝と目線の高さに障害物がない(塔のフィンが通路をふさがない)
                foreach(float x in new[]{2f,4f,(float)Cabin}){
                    foreach(float y in new[]{0.9f,2.1f}){
                        Assert.That(FirstGroundFrameHit(new Vector3(x,y,-2),Vector3.back,84),Is.Null,$"x={x} y={y}");
                        Assert.That(earth.TopAt(x,-40)-0.4,Is.LessThanOrEqualTo(EarthToMoon2WalkSurface.StepHeightMeters));
                    }
                }
                //同じ判定で、通路の右側に立つ芯の柱には当たる(判定が障害物を検出できることの確認)
                Assert.That(FirstGroundFrameHit(new Vector3(8,2.1f,-2),Vector3.back,84),Does.Contain("AnchorTower_0"));
                Assert.That(earth.CanStep(0.4,8,-18.5),Is.False);
            }
            {
                //芯の中から搭乗路と反対側へは、フィンにふさがれて出られない
                var back=Radial(90,21);
                Assert.That(earth.CanStep(0,back.X,back.Z),Is.False);
            }
        }

        [Test]
        public void MoonArrival(){
            var moon=EarthToMoon2WalkSurface.MoonArrival();
            {
                //乗降台(0.3m)へは月面から上がれる
                Assert.That(moon.TopAt(Cabin,-2),Is.EqualTo(0.3));
                Assert.That(moon.CanStep(0,Cabin,-2),Is.True);
            }
            {
                //テザー両脇の柱とテザーは通れない
                Assert.That(moon.CanStep(0,2,0),Is.False);
                Assert.That(moon.CanStep(0,-2,0),Is.False);
                Assert.That(moon.TopAt(0,0),Is.EqualTo(EarthToMoon2WalkSurface.SolidHeightMeters));
            }
            {
                //施設の外は月面の上
                Assert.That(moon.TopAt(50,50),Is.EqualTo(0));
            }
        }
    }
}
