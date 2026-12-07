using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Asteria.Editor;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// キットの instance（リングの区画・スパイア・副塔。実物の 1/100 の FBX）を、実物の大きさへ拡大して焼く処理（AsteriaKitInstance）の契約。
    /// 倍率・辺の分割（Radial の対数圧縮は頂点ごと）・法線・巻き・向き・丸み、実際のキットのメッシュを実物の寸法へ拡大したときの寸法。
    /// </summary>
    public sealed class AsteriaKitInstanceTests{
        /// <summary>幅 w（x）・奥行き d（z）の水平な板（法線は上、反時計回りの 2 三角形）。</summary>
        private static Mesh Plate(float w,float d,float y=0f){
            var mesh=new Mesh();
            mesh.SetVertices(new[]{new Vector3(0,y,0),new Vector3(0,y,d),new Vector3(w,y,d),new Vector3(w,y,0)});
            mesh.SetNormals(new[]{Vector3.up,Vector3.up,Vector3.up,Vector3.up});
            mesh.SetUVs(0,new[]{new Vector2(0,0),new Vector2(0,1),new Vector2(1,1),new Vector2(1,0)});
            mesh.SetTriangles(new[]{0,1,2,0,2,3},0);
            return mesh;
        }

        private static (float longest,float area,bool allUp) Measure(Mesh mesh){
            Vector3[] v=mesh.vertices;int[] t=mesh.triangles;
            float longest=0,area=0;bool up=true;
            for(int i=0;i<t.Length;i+=3){
                Vector3 a=v[t[i]],b=v[t[i+1]],c=v[t[i+2]];
                longest=Mathf.Max(longest,Vector3.Distance(a,b),Vector3.Distance(b,c),Vector3.Distance(c,a));
                Vector3 n=Vector3.Cross(b-a,c-a);
                area+=n.magnitude*0.5f;
                if(n.y<=0){up=false;}
            }
            return (longest,area,up);
        }

        private static void Destroy(params Mesh[] meshes){foreach(Mesh m in meshes){UnityEngine.Object.DestroyImmediate(m);}}

        [Test]
        public void ScalesEveryAxisAndKeepsTheAreaAndTheWinding(){
            Mesh source=Plate(10f,20f);
            Mesh result=AsteriaKitInstance.Scaled(source,new Vector3(100f,100f,100f),100000f,"t");
            try{
                Assert.AreEqual(new Vector3(1000f,0f,2000f),result.bounds.size);
                (float longest,float area,bool up)=Measure(result);
                Assert.AreEqual(1000f*2000f,area,1f,"面積は倍率の二乗");
                Assert.IsTrue(up,"巻きは元のまま（法線は上）");
                Assert.AreEqual(2,(int)(result.GetIndexCount(0)/3),"辺が maxEdge 以下なら分割しない");
            }finally{Destroy(source,result);}
        }

        [Test]
        public void SplitsLongEdgesUntilEveryEdgeFitsTheLimitWithoutChangingTheShape(){
            Mesh source=Plate(10f,20f);
            Mesh result=AsteriaKitInstance.Scaled(source,new Vector3(100f,100f,100f),200f,"t");
            try{
                (float longest,float area,bool up)=Measure(result);
                Assert.LessOrEqual(longest,200.01f,"どの辺も 200 m 以下（Radial の対数圧縮は頂点ごと）");
                Assert.AreEqual(1000f*2000f,area,10f,"分割しても面積は変わらない");
                Assert.IsTrue(up);
                Assert.Greater((int)(result.GetIndexCount(0)/3),20,"1,000 × 2,000 m の板が 200 m 以下の三角形に分かれる");
                foreach(Vector3 n in result.normals){Assert.AreEqual(Vector3.up,n);}
                foreach(Vector2 uv in result.uv){Assert.That(uv.x,Is.InRange(0f,1f));Assert.That(uv.y,Is.InRange(0f,1f));}
            }finally{Destroy(source,result);}
        }

        [Test]
        public void NonUniformScaleKeepsNormalsPerpendicularToTheSurface(){
            // x = 2、y = 1 の方向へ傾いた面（法線 (-1, 2, 0) の向き）を、x 方向だけ 3 倍
            var mesh=new Mesh();
            mesh.SetVertices(new[]{new Vector3(0,0,0),new Vector3(2,1,0),new Vector3(2,1,1),new Vector3(0,0,1)});
            Vector3 normal=Vector3.Cross(new Vector3(2,1,0),new Vector3(0,0,1)).normalized;
            mesh.SetNormals(new[]{normal,normal,normal,normal});
            mesh.SetUVs(0,new[]{Vector2.zero,Vector2.zero,Vector2.zero,Vector2.zero});
            mesh.SetTriangles(new[]{0,1,2,0,2,3},0);
            Mesh result=AsteriaKitInstance.Scaled(mesh,new Vector3(3f,1f,1f),1e6f,"t");
            try{
                Vector3[] v=result.vertices;Vector3[] n=result.normals;int[] t=result.triangles;
                Vector3 expected=Vector3.Cross(v[t[1]]-v[t[0]],v[t[2]]-v[t[0]]).normalized;
                for(int i=0;i<n.Length;i++){Assert.Greater(Vector3.Dot(n[i],expected),0.9999f,"法線は拡大後の面に垂直（逆数の倍率）");}
            }finally{Destroy(mesh,result);}
        }

        [Test]
        public void YawOffsetAndCurvatureAreBakedInThatOrder(){
            Mesh source=Plate(10f,10f);
            Mesh result=AsteriaKitInstance.Scaled(source,Vector3.one*100f,1e6f,"t",90f,new Vector3(500f,0f,0f),curvatureRadius:6_500_000);
            try{
                // 90°（Y 軸まわり）: (x, z) → (z, −x)。板の角 (1000, 1000) は (1000, −1000)、offset で x が +500。
                Bounds b=result.bounds;
                Assert.AreEqual(500f,b.min.x,1f);Assert.AreEqual(1500f,b.max.x,1f);
                Assert.AreEqual(-1000f,b.min.z,1f);Assert.AreEqual(0f,b.max.z,1f);
                // 丸み: 原点から最も遠い頂点（x = 1500, z = −1000）が d² / 2R だけ下がる
                float expected=-(1500f*1500f+1000f*1000f)/(2f*6_500_000f);
                Assert.AreEqual(expected,b.min.y,0.01f);
                Assert.AreEqual(-(500f*500f)/(2f*6_500_000f),b.max.y,1e-4f,"原点に最も近い頂点（x = 500, z = 0）の下がり");
            }finally{Destroy(source,result);}
        }

        /// <summary>Tag は照明の経路を選ぶ（AsteriaStructurePass の kitFacade は |Tag| > 0.4）。リングは軌道の照明、副塔は地表の照明。</summary>
        [Test]
        public void TheTagChoosesTheLightingPath(){
            Assert.Less(AsteriaKitInstance.OrbitTag,0.4f);
            Assert.Greater(AsteriaKitInstance.SurfaceTag,0.4f);
            Mesh source=Plate(1f,1f);
            Mesh orbit=AsteriaKitInstance.Scaled(source,Vector3.one,10f,"t");
            Mesh surface=AsteriaKitInstance.Scaled(source,Vector3.one,10f,"t",tag:AsteriaKitInstance.SurfaceTag);
            try{
                var a=new List<Vector2>();orbit.GetUVs(1,a);
                var c=new List<Vector2>();surface.GetUVs(1,c);
                foreach(Vector2 p in a){Assert.AreEqual(AsteriaKitInstance.OrbitTag,p.y);}
                foreach(Vector2 p in c){Assert.AreEqual(AsteriaKitInstance.SurfaceTag,p.y);}
            }finally{Destroy(source,orbit,surface);}
        }

        [Test]
        public void ProvidesTheVertexAttributesTheKitMaterialReads(){
            Mesh source=Plate(1f,1f);
            Mesh result=AsteriaKitInstance.Scaled(source,Vector3.one,10f,"t");
            try{
                var parts=new List<Vector2>();result.GetUVs(1,parts);
                Assert.AreEqual(result.vertexCount,parts.Count);
                foreach(Vector2 p in parts){Assert.AreEqual((float)AsteriaPart.Structure,p.x);Assert.Greater(p.y,0f,"Tag > 0 は灯りの点いた地区と同じ扱い");}
                foreach(Vector4 t in result.tangents){Assert.AreEqual(0f,t.sqrMagnitude,"元のメッシュに接線が無ければ長さ 0（シェーダーは法線マップを使わない）");}
                Assert.AreEqual(UnityEngine.Rendering.IndexFormat.UInt32,result.indexFormat);
            }finally{Destroy(source,result);}
        }

        /// <summary>
        /// 接線（キットの材質の法線マップの向き）: 元の接線を、拡大・辺の分割・向きの回転に通す。どの頂点も u の向きのまま法線に垂直で、符号（v の向き）を保つ。
        /// </summary>
        [Test]
        public void CarriesTheSourceTangentsThroughScaleSplitAndYaw(){
            Mesh source=Plate(10f,10f);
            // 板の u は +x、v は +z。法線（上）× 接線（+x）= −z なので、v が +z になる符号は −1
            source.SetTangents(new[]{new Vector4(1,0,0,-1),new Vector4(1,0,0,-1),new Vector4(1,0,0,-1),new Vector4(1,0,0,-1)});
            Mesh result=AsteriaKitInstance.Scaled(source,new Vector3(3f,1f,2f),4f,"t",90f);
            try{
                Assert.Greater(result.vertexCount,4,"辺が分割されて頂点が増える");
                // 90°（Y 軸まわり）で +x は −z へ回る
                Vector3[] n=result.normals;Vector4[] t=result.tangents;
                Assert.AreEqual(result.vertexCount,t.Length);
                for(int i=0;i<t.Length;i++){
                    Assert.AreEqual(0f,Vector3.Distance(new Vector3(0,0,-1),(Vector3)t[i]),1e-5f,"接線は回した u の向き");
                    Assert.AreEqual(-1f,t[i].w,"符号を保つ");
                    Assert.AreEqual(0f,Vector3.Dot(n[i],(Vector3)t[i]),1e-5f,"法線に垂直");
                }
            }finally{Destroy(source,result);}
        }

        [Test]
        public void RefusesUnreadableMeshesBadScalesAndRunawaySplits(){
            Mesh source=Plate(1f,1f);
            try{
                Assert.Throws<ArgumentOutOfRangeException>(()=>AsteriaKitInstance.Scaled(source,new Vector3(1f,0f,1f),10f,"t"));
                Assert.Throws<ArgumentOutOfRangeException>(()=>AsteriaKitInstance.Scaled(source,Vector3.one,0f,"t"));
                Assert.Throws<ArgumentNullException>(()=>AsteriaKitInstance.Scaled(null,Vector3.one,10f,"t"));
                Assert.Throws<InvalidOperationException>(()=>AsteriaKitInstance.Scaled(Plate(1f,1f),Vector3.one*1e7f,1f,"t"),"割りすぎは三角形の上限で止まる");
                source.UploadMeshData(true);   // 読み書き不可にする
                Assert.Throws<InvalidOperationException>(()=>AsteriaKitInstance.Scaled(source,Vector3.one,10f,"t"));
            }finally{Destroy(source);}
        }

        [Test]
        public void ScaleForDividesTheRealSizeByTheReference(){
            Assert.AreEqual(new Vector3(100f,100f,100f),AsteriaKitInstance.ScaleFor(new Vector3(4000f,2000f,24000f),new Vector3(40f,20f,240f)));
            Assert.AreEqual(new Vector3(100f,80f,66.666664f),AsteriaKitInstance.ScaleFor(new Vector3(4000f,1600f,16000f),new Vector3(40f,20f,240f)));
            Assert.Throws<ArgumentException>(()=>AsteriaKitInstance.ScaleFor(Vector3.one,new Vector3(1f,0f,1f)));
        }

        [Test]
        public void PickLodReturnsTheRequestedOrTheNextAdoptedLodAndPrefersFinerWhenMissing(){
            var meshes=new[]{new Mesh{name="0"},new Mesh{name="1"},new Mesh{name="2"}};
            try{
                var all=new AsteriaKitCatalog.Variant{Lods=meshes};
                Assert.AreEqual("0",AsteriaKitCatalog.PickLod(all,0).name);
                Assert.AreEqual("1",AsteriaKitCatalog.PickLod(all,1).name);
                var web=new AsteriaKitCatalog.Variant{Lods=new[]{null,meshes[1],meshes[2]}};
                Assert.AreEqual("1",AsteriaKitCatalog.PickLod(web,0).name,"web は LOD0 を採用しない: 希望の LOD0 には使える中でいちばん細かい LOD1");
                Assert.AreEqual("2",AsteriaKitCatalog.PickLod(web,2).name);
                var coarseOnly=new AsteriaKitCatalog.Variant{Lods=new[]{meshes[0],null,null}};
                Assert.AreEqual("0",AsteriaKitCatalog.PickLod(coarseOnly,2).name,"希望より粗い LOD が無ければ細かい側へ");
                Assert.IsNull(AsteriaKitCatalog.PickLod(new AsteriaKitCatalog.Variant(),0));
                Assert.IsNull(AsteriaKitCatalog.PickLod(null,0));
            }finally{foreach(Mesh m in meshes){UnityEngine.Object.DestroyImmediate(m);}}
        }

        // ---- 実際のキット -------------------------------------------------------------------------

        private static AsteriaKitCatalog.Variant Variant(AsteriaKitCatalog master,string type,int index)=>master.Find(type).Variants[index];

        [Test]
        public void TheRealRingBayScaledToRingASizeFitsTheRingDimensionsExactlyAndStaysWithinTheEdgeLimit(){
            AsteriaKitCatalog master=AsteriaKitCatalogBuilder.BuildMaster();
            AsteriaKitCatalog.Variant bay=Variant(master,"RingBay",0);
            Assert.AreEqual(new Vector3(40f,20f,240f),bay.RefSize,"拡大の基準の寸法（kit.json の refSize）");
            Mesh source=AsteriaKitCatalog.PickLod(bay,1);
            Assert.IsTrue(source.isReadable,"instance の FBX は読み書き可能");
            // リング A の 1 区画: 4,000 × 2,000（厚さ）× 24,000 m。倍率はどの軸もちょうど 100
            Vector3 scale=AsteriaKitInstance.ScaleFor(new Vector3(4000f,2000f,24000f),bay.RefSize);
            Assert.AreEqual(new Vector3(100f,100f,100f),scale);
            Mesh result=AsteriaKitInstance.Scaled(source,scale,AsteriaRingDetail.KitMaxEdge,"ring");
            try{
                Vector3 size=result.bounds.size;
                // 区画の外形（長さ 4,000・幅 24,000・厚さ 2,000 m）に、弦材・柱の太さぶんが少しだけ加わる範囲に収まる
                Assert.AreEqual(4000f,size.x,200f,"区画の長さ（接線）");
                Assert.AreEqual(2000f,size.y,300f,"厚さ");
                Assert.AreEqual(24000f,size.z,600f,"幅");
                Assert.LessOrEqual(Measure2(result),AsteriaRingDetail.KitMaxEdge+0.1f,"辺は KitMaxEdge 以下");
                Assert.Less((int)(result.GetIndexCount(0)/3),400000,"1 区画の三角形は詳細（約 7,000）より多くてもよいが、数十万以内");
            }finally{Destroy(result);}
        }

        private static float Measure2(Mesh mesh){
            Vector3[] v=mesh.vertices;int[] t=mesh.triangles;float longest=0;
            for(int i=0;i<t.Length;i+=3){longest=Mathf.Max(longest,Vector3.Distance(v[t[i]],v[t[i+1]]),Vector3.Distance(v[t[i+1]]  ,v[t[i+2]]),Vector3.Distance(v[t[i+2]],v[t[i]]));}
            return longest;
        }

        [Test]
        public void TheRealSubSpiresReachTheWorldTableHeightsWithTheScaleClosestToOneHundred(){
            AsteriaKitCatalog master=AsteriaKitCatalogBuilder.BuildMaster();
            AsteriaKitCatalog.TypeEntry entry=master.Find("SubSpire");
            Assert.AreEqual(2,entry.Variants.Count);
            var world=AsteriaWorld.Parse(System.IO.File.ReadAllText(AsteriaWorld.AssetPath));
            double[] heights=world.Node("landmarks","centralSpire").Numbers("secondaryHeights");
            foreach(double h in heights){
                AsteriaKitCatalog.Variant best=entry.Variants.OrderBy(v=>Math.Abs(Math.Log(h/v.RefSize.y/100.0))).First();
                float s=(float)(h/best.RefSize.y);
                Assert.That(s,Is.InRange(50f,150f),"副塔 "+h+" m の倍率は fit の範囲（50〜150）");
                Mesh result=AsteriaKitInstance.Scaled(AsteriaKitCatalog.PickLod(best,0),Vector3.one*s,200f,"sub");
                try{
                    Assert.AreEqual(h,result.bounds.size.y,h*0.001,"高さは寸法表の値ちょうど（冠の先まで）");
                    Assert.LessOrEqual(Measure2(result),200.1f);
                }finally{Destroy(result);}
            }
        }

        [Test]
        public void InstanceFbxFilesAreReadableAndFacadeFbxFilesAreNot(){
            foreach(string path in System.IO.Directory.GetFiles(AsteriaKitImport.ModelsFolder,"*.fbx")){
                var importer=(UnityEditor.ModelImporter)UnityEditor.AssetImporter.GetAtPath(path.Replace('\\','/'));
                Assert.AreEqual(AsteriaKitImport.IsInstanceFile(path),importer.isReadable,path);
            }
            Assert.IsTrue(AsteriaKitImport.IsInstanceFile("a/RingBay_V0.fbx"));
            Assert.IsTrue(AsteriaKitImport.IsInstanceFile("a/Spire_V1.fbx"));
            Assert.IsTrue(AsteriaKitImport.IsInstanceFile("a/SubSpire_V0.fbx"));
            Assert.IsFalse(AsteriaKitImport.IsInstanceFile("a/Tower_V0.fbx"));
        }
    }
}
