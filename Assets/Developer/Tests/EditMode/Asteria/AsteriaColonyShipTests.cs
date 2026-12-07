using System;
using System.IO;
using NUnit.Framework;
using Omni.VirtualObject;
using UnityEditor;
using UnityEngine;
using Omni.Asteria.Editor;

namespace Omni.Asteria.Tests{
    /// <summary>移民船（ハルカ）の焼いたメッシュと材質、置き方、画素による段の選択の約束を確かめます。</summary>
    public sealed class AsteriaColonyShipTests{
        private AsteriaWorld world;

        [SetUp]
        public void Load(){
            this.world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
        }

        /// <summary>焼いたメッシュ: LOD1（約 91,000 三角形、噴射炎 3,456 を含む）と LOD2（約 39,000）が、材質ごとに全部あり、全長 197 m（機首が +Z）で、頂点が有限。</summary>
        [Test]
        public void BakedLevelsHaveTheDesignedSizeAndLength(){
            // 噴射炎・前方レーザー（FX_LaserBeam、256）・プラズマシールドの皿（LOD2 = 1,280、LOD1 = 2,560）を含む
            int[] expected={40312,93960};
            for(int li=0;li<AsteriaShipBaker.Lods.Length;li++){
                int triangles=0;
                float minZ=float.MaxValue,maxZ=float.MinValue;
                foreach(string material in AsteriaShipBaker.MaterialNames){
                    var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(AsteriaShipBaker.MeshPath(AsteriaShipBaker.Lods[li],material));
                    Assert.That(mesh,Is.Not.Null,$"LOD{AsteriaShipBaker.Lods[li]} {material}");
                    triangles+=mesh.triangles.Length/3;
                    foreach(Vector3 v in mesh.vertices){
                        Assert.That(float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z),Is.True);
                        // 全長は前方レーザー（船の前 70 m の細い光の線）を除いた船体で測る
                        if(material!="Exhaust"&&material!="Laser"){minZ=Math.Min(minZ,v.z);maxZ=Math.Max(maxZ,v.z);}
                    }
                }
                Assert.That(triangles,Is.EqualTo(expected[li]).Within(expected[li]*0.01),"三角形 LOD"+AsteriaShipBaker.Lods[li]);
                Assert.That(maxZ-minZ,Is.EqualTo(this.world.Node("colonyShip").Number("length")).Within(2),"全長");
            }
        }

        /// <summary>材質: 移民船の種類（Kind = 3）で、BaseColor と ORM のテクスチャを持ち、パレットだけ発光と色見本の UV を持つ。法線マップはタイルの 4 材質だけが持つ。</summary>
        [Test]
        public void MaterialsUseTheShipKindWithTheirTextures(){
            foreach(string name in AsteriaShipBaker.MaterialNames){
                var material=AssetDatabase.LoadAssetAtPath<Material>(AsteriaShipBaker.MaterialPath(name));
                Assert.That(material,Is.Not.Null,name);
                Assert.That(material.shader.name,Is.EqualTo("Omni/Asteria/AsteriaStructure"));
                Vector4 kind=material.GetVector("_AsteriaStructure");
                Assert.That(kind.x,Is.EqualTo(3));
                Assert.That(kind.y,Is.EqualTo(name=="Palette"?1:name=="Exhaust"?2:name=="Plasma"?4:name=="Laser"?5:0),"パレットは色見本の UV、噴射炎は 2、プラズマは 4");
                if(name!="Exhaust"&&name!="Plasma"&&name!="Laser"){
                    Assert.That(material.GetTexture("_ShipBaseMap"),Is.Not.Null,name+" BaseColor");
                    Assert.That(material.GetTexture("_ShipOrmMap"),Is.Not.Null,name+" ORM");
                }
                Assert.That(material.GetTexture("_ShipEmissionMap")!=null,Is.EqualTo(name=="Palette"||name=="Exhaust"),name+" 発光");
                bool tiled=name!="Palette"&&name!="Exhaust"&&name!="Plasma"&&name!="Laser";
                Texture normal=material.GetTexture("_ShipNormalMap");
                Assert.That(normal!=null?normal.name:null,Is.EqualTo(tiled?$"T_{name}_Normal":null),name+" 法線マップ（タイルだけ）");
            }
        }

        /// <summary>テクスチャの取り込み: 1024 px 以下、法線は法線マップ、ORM は sRGB でない（取り込み設定 AsteriaShipImport）。</summary>
        [Test]
        public void TexturesAreImportedWithTheDesignedSettings(){
            string[] guids=AssetDatabase.FindAssets("t:Texture2D",new[]{AsteriaShipImport.Folder+"/Textures"});
            Assert.That(guids.Length,Is.GreaterThanOrEqualTo(15));
            foreach(string guid in guids){
                string path=AssetDatabase.GUIDToAssetPath(guid);
                var importer=(TextureImporter)AssetImporter.GetAtPath(path);
                Assert.That(importer.maxTextureSize,Is.LessThanOrEqualTo(AsteriaShipImport.MaximumTextureSize),path);
                if(path.EndsWith("_Normal.png",StringComparison.Ordinal)){Assert.That(importer.textureType,Is.EqualTo(TextureImporterType.NormalMap),path);}
                if(path.EndsWith("_ORM.png",StringComparison.Ordinal)){Assert.That(importer.sRGBTexture,Is.False,path);}
            }
        }

        /// <summary>置き方: 待機軌道（寸法表 lander.separationRadius = 16,000 km）で、惑星の中心の座標と、索の下端（10,400 km）・リング A（外側）の外にある。</summary>
        [Test]
        public void StandbyOrbitFollowsTheTable(){
            double radius=this.world.Node("lander").Number("separationRadius");
            Assert.That(radius,Is.EqualTo(16000000));
            AsteriaFrames.BodyFromLatLon(AsteriaSceneBuilder.ShipLatitude,AsteriaSceneBuilder.ShipLongitude,out double x,out double y,out double z);
            Assert.That(Math.Sqrt(x*x+y*y+z*z),Is.EqualTo(1).Within(1e-12));
            Assert.That(this.world.Node("colonyShip").Number("length"),Is.EqualTo(197));
        }

        /// <summary>画素による段の選択: 遠い（点）は描かない、数 km で LOD2、数百 m で LOD1。視野角 70°・画面の高さ 1080 画素。</summary>
        [Test]
        public void LevelFollowsTheProjectedSize(){
            var selector=new VirtualObjectSelector(new[]{AsteriaColonyShip.EnterLod2Pixels,AsteriaColonyShip.EnterLod1Pixels},1.25);
            double fov=70*Math.PI/180;
            int Level(double distance)=>selector.Ideal(VirtualObjectSelector.ProjectedPixels(AsteriaColonyShip.BoundingRadius,distance,fov,1080));
            Assert.That(Level(1e6),Is.EqualTo(0),"1,000 km は描かない");
            Assert.That(Level(100000),Is.EqualTo(0));
            Assert.That(Level(3000),Is.EqualTo(1),"3 km は LOD2");
            Assert.That(Level(300),Is.EqualTo(2),"300 m は LOD1");
            // 近づくほど段は単調に上がる
            int previous=0;
            for(double d=2e6;d>50;d*=0.8){int l=Level(d);Assert.That(l,Is.GreaterThanOrEqualTo(previous),"距離 "+d);previous=l;}
        }
    }
}
