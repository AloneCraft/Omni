using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>名所の形（AsteriaLandmarkModel、AsteriaMeshKit）が寸法表と設計図の約束どおりであることを確かめます。</summary>
    public sealed class AsteriaLandmarkTests{
        private AsteriaWorld world;

        [SetUp]
        public void Load(){
            this.world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
        }

        [Test]
        public void SpireHasTheTableHeightAndBase(){
            Mesh mesh=AsteriaLandmarkModel.SpireTower(this.world).Build("SpireTest",0);
            try{
                Bounds b=mesh.bounds;
                // 頂部は crown.top = 12,000 m。最上段（9,000〜11,000 m）の角の小尖塔の先は 11,000 + 1.6 × 0.32 × 2,000 = 12,024 m で少し高い（設計図と同じ）
                Assert.That(b.max.y,Is.EqualTo(12024).Within(1));
                Assert.That(b.min.y,Is.EqualTo(0).Within(1e-3),"根元は地面");
                // 基部の幅 2,400 m。根元を囲む小尖塔の輪（半径 0.95 × 2,400 = 2,280 m）が外側に立つので、全体は約 4.6 km
                Assert.That(b.size.x,Is.InRange(2400f,4800f));
                Assert.That(b.size.z,Is.InRange(2400f,4800f));
            }finally{Object.DestroyImmediate(mesh);}
        }

        [Test]
        public void HeroTowerTwinPadAndBannerArePlacedByTheTable(){
            Mesh mesh=AsteriaLandmarkModel.HeroTowers(this.world).Build("HeroTest",0);
            try{
                Bounds b=mesh.bounds;
                // 塔の高さは 3,200 m。3 段目（2,200〜2,900 m）の角の小尖塔の先が 2,900 + 1.5 × 0.3 × 700 = 3,215 m で少し高い（設計図と同じ）
                Assert.That(b.max.y,Is.EqualTo(3215).Within(1));
                // 双子の塔は東へ 900 m（幅 420 m なので東端は 1,110 m）
                Assert.That(b.max.x,Is.EqualTo(900+420/2f).Within(30));
                // 西の面の垂れ幕（壁 -300 m から張り出す稜線の外、壁から 12 m、厚さ 2 m）
                Assert.That(b.min.x,Is.EqualTo(-300-13).Within(0.5));
                // 発着台は北側（+Z）に張り出す: 塔の北端 200 m + 直径 40 m + 6 m
                Assert.That(b.max.z,Is.EqualTo(200+40+6).Within(1));
            }finally{Object.DestroyImmediate(mesh);}
        }

        /// <summary>角柱の三角形はすべて外を向く（Unity の約束: cross(b−a, c−a) が表）。</summary>
        [Test]
        public void FrustumTrianglesFaceOutward(){
            var kit=new AsteriaMeshKit();
            kit.Frustum(Vector2.zero,0,3000,new Vector2(2400,2400),new Vector2(2200,2200),AsteriaPart.Structure,0.18f);
            Mesh mesh=kit.Build("FrustumTest",0);
            try{
                Vector3[] v=mesh.vertices;
                int[] t=mesh.triangles;
                var center=new Vector3(0,1500,0);
                for(int i=0;i<t.Length;i+=3){
                    Vector3 a=v[t[i]],b=v[t[i+1]],c=v[t[i+2]];
                    Vector3 face=Vector3.Cross(b-a,c-a);
                    Assert.That(Vector3.Dot(face,(a+b+c)/3-center),Is.GreaterThan(0),"三角形 "+i/3);
                }
                // 面の分割: どの辺も 200 m を大きく超えない（Radial の頂点ごとの圧縮のため）
                for(int i=0;i<t.Length;i+=3){
                    Assert.That(Vector3.Distance(v[t[i]],v[t[i+1]]),Is.LessThan(300));
                }
            }finally{Object.DestroyImmediate(mesh);}
        }

        /// <summary>地表の丸み: 中心から 30 km の頂点は 30²/(2R) ≒ 69 m 下がる。</summary>
        [Test]
        public void CurvatureDropsDistantVertices(){
            var kit=new AsteriaMeshKit();
            kit.Box(new Vector3(30000,10,0),new Vector3(20,20,20),AsteriaPart.Light);
            Mesh mesh=kit.Build("CurvatureTest",this.world.PlanetRadius);
            try{
                float expected=(float)(30000.0*30000.0/(2*this.world.PlanetRadius));
                Assert.That(mesh.bounds.min.y,Is.EqualTo(0-expected).Within(0.5f));
            }finally{Object.DestroyImmediate(mesh);}
        }
    }
}
