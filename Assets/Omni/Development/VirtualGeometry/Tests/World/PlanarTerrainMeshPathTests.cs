using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;

namespace VirtualGeometry.Omni.Tests{
    /// <summary>
    /// 平面の地形をメッシュ版 VG で描く形(<see cref="PlanarGridPage"/> の共有の単位格子と、Cell ごとの instance を渡す <see cref="PlanarTerrainSource"/>)の契約。
    /// 単位格子 × Cell の大きさが、従来の Cell の頂点(<see cref="PlanarCellMeshBuilder"/>、三角形の並びは <see cref="VirtualGeometryGridLayout"/>)と同じ形になること、
    /// 階層が簡略化せずにどの距離でも全三角形を 1 回ずつ描くこと、選んだ Cell が重ならず倍率が Cell の大きさと一致することを検証する。
    /// </summary>
    public sealed class PlanarTerrainMeshPathTests{
        private const int Quads=PlanarGridPage.CellQuads;

        [Test]
        public void Page_HasTheExpectedClustersNodesAndEveryIndexIsInRange(){
            VirtualGeometryPage page=PlanarGridPage.Create();
            var layout=new VirtualGeometryGridLayout(Quads,PlanarGridPage.ClusterQuads);
            Assert.That(page.Vertices.Length,Is.EqualTo(layout.SlotVertexCount));
            int leafClusters=(Quads/PlanarGridPage.ClusterQuads)*(Quads/PlanarGridPage.ClusterQuads)+4*(Quads/PlanarGridPage.ClusterQuads);
            Assert.That(page.Nodes.Length,Is.EqualTo(leafClusters+1),"leaf group per cluster plus one coarsest group");
            Assert.That(page.Clusters.Length,Is.EqualTo(leafClusters*2),"leaf clusters plus their unsimplified copies");
            Assert.That(page.RootNodeIndices,Is.EqualTo(new[]{(uint)leafClusters}));
            Assert.That(page.GroupLinks.Length,Is.EqualTo(leafClusters));
            foreach(VirtualGeometryCluster cluster in page.Clusters){
                Assert.That(cluster.IndexCount%3,Is.EqualTo(0u));
                Assert.That(cluster.IndexCount/3,Is.LessThanOrEqualTo(128u),"clusters stay within the 128-triangle limit");
                for(uint k=0;k<cluster.IndexCount;k++){Assert.That(page.Indices[cluster.FirstIndex+k],Is.LessThan((uint)page.Vertices.Length));}
            }
            var root=page.Nodes[leafClusters];
            Assert.That(root.ChildCount,Is.EqualTo((uint)leafClusters));
            Assert.That(root.Level,Is.EqualTo(1u));
            for(int i=0;i<leafClusters;i++){
                Assert.That(page.GroupLinks[i],Is.EqualTo((uint)i));
                Assert.That(page.Nodes[i].ChildCount,Is.EqualTo(0u));
                Assert.That(page.Clusters[i].Parent,Is.EqualTo(leafClusters),"each leaf cluster is consumed by the coarsest group");
                Assert.That(page.Clusters[leafClusters+i].Parent,Is.EqualTo(-1),"the coarsest group's output is not consumed");
                Assert.That(page.Clusters[leafClusters+i].ChildStart,Is.EqualTo((uint)leafClusters));
            }
        }

        [Test]
        public void Page_HasTheSameTrianglesAsTheOldGridLayout(){
            VirtualGeometryPage page=PlanarGridPage.Create();
            var layout=new VirtualGeometryGridLayout(Quads,PlanarGridPage.ClusterQuads);
            var expected=new List<string>();
            for(int i=0;i<layout.TemplateIndices.Length;i+=3){expected.Add(Triangle(layout.TemplateIndices[i],layout.TemplateIndices[i+1],layout.TemplateIndices[i+2]));}
            var leaf=new List<string>();
            int leafClusters=page.Nodes.Length-1;
            for(int c=0;c<leafClusters;c++){
                VirtualGeometryCluster cluster=page.Clusters[c];
                for(uint k=0;k<cluster.IndexCount;k+=3){leaf.Add(Triangle(page.Indices[cluster.FirstIndex+k],page.Indices[cluster.FirstIndex+k+1],page.Indices[cluster.FirstIndex+k+2]));}
            }
            expected.Sort(StringComparer.Ordinal);leaf.Sort(StringComparer.Ordinal);
            Assert.That(leaf,Is.EqualTo(expected),"same oriented triangles, regrouped into 8x8 interior and per-edge skirt clusters");
        }

        // 回転しても同じ向きの三角形は同じ文字列にする(最小の頂点を先頭へ)。
        private static string Triangle(uint a,uint b,uint c){
            if(b<a&&b<c){return b+","+c+","+a;}
            if(c<a&&c<b){return c+","+a+","+b;}
            return a+","+b+","+c;
        }

        [Test]
        public void Page_ScaledByTheCellSizeEqualsTheOldCellVertices(){
            VirtualGeometryPage page=PlanarGridPage.Create();
            var builder=new PlanarCellMeshBuilder(Quads);
            var old=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
            const float quad=256f;float skirt=2f*quad;
            Assert.That(builder.Build(null,0.0,0.0,quad,skirt,new Vector4(0,0,1,0),old,0,out Vector4 _),Is.True);
            var scale=new Vector3(Quads*quad,skirt,Quads*quad);
            Assert.That(old.Length,Is.EqualTo(page.Vertices.Length));
            for(int i=0;i<old.Length;i++){
                Vector3 position=Vector3.Scale(page.Vertices[i].Position,scale);
                Assert.That(position,Is.EqualTo(old[i].Position),"position "+i);
                Assert.That(page.Vertices[i].Normal,Is.EqualTo(old[i].Normal),"normal "+i);
            }
        }

        [Test]
        public void Page_BoundsEncloseEveryVertexAndEveryClusterSphereEnclosesItsTriangles(){
            VirtualGeometryPage page=PlanarGridPage.Create();
            foreach(VirtualGeometryPackedVertex vertex in page.Vertices){Assert.That(page.Bounds.Contains(vertex.Position),Is.True);}
            foreach(VirtualGeometryCluster cluster in page.Clusters){
                for(uint k=0;k<cluster.IndexCount;k++){
                    Vector3 position=page.Vertices[page.Indices[cluster.FirstIndex+k]].Position;
                    Assert.That(Vector3.Distance(position,cluster.BoundsCenter),Is.LessThanOrEqualTo(cluster.BoundsRadius+1e-6f));
                }
            }
            int root=page.Nodes.Length-1;
            for(int i=0;i<root;i++){
                Assert.That(Vector3.Distance(page.Nodes[i].BoundsCenter,page.Nodes[root].BoundsCenter)+page.Nodes[i].BoundsRadius,Is.LessThanOrEqualTo(page.Nodes[root].BoundsRadius+1e-5f));
            }
        }

        [Test]
        public void Page_RootOutputClustersMapToTheSameDynamicBoundsAsTheirLeaves(){
            // 動的な cluster の bounds の表は、cluster の番号 % ClusterCount で引く。最粗の group の出力(leaf の写し)は、同じ順で並ぶこと。
            VirtualGeometryPage page=PlanarGridPage.Create();
            Assert.That(page.Clusters.Length,Is.EqualTo(PlanarGridPage.ClusterCount*2));
            for(int k=0;k<PlanarGridPage.ClusterCount;k++){
                VirtualGeometryCluster leaf=page.Clusters[k],copy=page.Clusters[PlanarGridPage.ClusterCount+k];
                Assert.That(copy.IndexCount,Is.EqualTo(leaf.IndexCount),"cluster "+k);
                for(uint i=0;i<leaf.IndexCount;i++){Assert.That(page.Indices[copy.FirstIndex+i],Is.EqualTo(page.Indices[leaf.FirstIndex+i]),"cluster "+k+" index "+i);}
            }
        }

        [Test]
        public void ClusterBounds_EncloseEveryTriangleVertexOfTheirClusterForCurvedCells(){
            // 球面のように曲げた頂点でも、cluster ごとの球は、その cluster の三角形が使う頂点をすべて含む。
            VirtualGeometryPage page=PlanarGridPage.Create();
            var vertices=new VirtualGeometryPackedVertex[page.Vertices.Length];
            for(int i=0;i<vertices.Length;i++){
                Vector3 flat=Vector3.Scale(page.Vertices[i].Position,new Vector3(6400f,500f,6400f));
                // 放物面(中心から遠いほど下がる)に、うねりを足す。
                float bend=-(flat.x*flat.x+flat.z*flat.z)/(2f*40000f);
                vertices[i]=new VirtualGeometryPackedVertex(new Vector3(flat.x,flat.y+bend+37f*Mathf.Sin(flat.x*0.01f),flat.z),Vector3.up,Vector2.zero);
            }
            var bounds=new Vector4[PlanarGridPage.ClusterCount];
            PlanarGridPage.ComputeClusterBounds(vertices,0,bounds);
            for(int k=0;k<PlanarGridPage.ClusterCount;k++){
                VirtualGeometryCluster cluster=page.Clusters[k];
                Vector3 center=bounds[k];float radius=bounds[k].w;
                for(uint i=0;i<cluster.IndexCount;i++){
                    float distance=Vector3.Distance(vertices[page.Indices[cluster.FirstIndex+i]].Position,center);
                    Assert.That(distance,Is.LessThanOrEqualTo(radius*1.0001f+1e-3f),"cluster "+k+" index "+i);
                }
            }
        }

        [Test]
        public void Selection_DrawsEveryLeafTriangleExactlyOnceAtAnyDistance(){
            VirtualGeometryPage page=PlanarGridPage.Create();
            int leafClusters=page.Nodes.Length-1;
            var all=new List<string>();
            for(int c=0;c<leafClusters;c++){
                VirtualGeometryCluster cluster=page.Clusters[c];
                for(uint k=0;k<cluster.IndexCount;k+=3){all.Add(Triangle(page.Indices[cluster.FirstIndex+k],page.Indices[cluster.FirstIndex+k+1],page.Indices[cluster.FirstIndex+k+2]));}
            }
            all.Sort(StringComparer.Ordinal);
            foreach(float distance in new[]{0.5f,3f,30f,3000f,3e6f}){
                // 単位格子を 1 辺 1024 m に拡大して置いた視点(1 辺の誤差 0 なので、距離に関わらず同じ結果になる)。
                Matrix4x4 objectToWorld=Matrix4x4.Scale(new Vector3(1024f,1024f,1024f));
                var context=new VirtualGeometryLodSelectionContext(objectToWorld,new Vector3(0,distance,0),false,60,5,1080,0.1f,2,0.1f);
                VirtualGeometryLodSelectionResult result=VirtualGeometryLodSelector.Select(page,context,pageId=>true,null);
                var drawn=new List<string>();
                foreach(int c in result.SelectedClusters){
                    VirtualGeometryCluster cluster=page.Clusters[c];
                    for(uint k=0;k<cluster.IndexCount;k+=3){drawn.Add(Triangle(page.Indices[cluster.FirstIndex+k],page.Indices[cluster.FirstIndex+k+1],page.Indices[cluster.FirstIndex+k+2]));}
                }
                drawn.Sort(StringComparer.Ordinal);
                Assert.That(drawn,Is.EqualTo(all),"distance "+distance);
            }
        }

        [Test]
        public void SharedPage_LoadsAsOneResidentHierarchyAndIsSharedByLeases(){
            using(var first=PlanarGridPage.Acquire())
            using(var second=PlanarGridPage.Acquire()){
                Assert.That(second.Value,Is.SameAs(first.Value),"cells of every plane layer share one GPU page");
                VirtualGeometryGpuPage page=first.Value;
                Assert.That(page.HasHierarchy,Is.True);
                Assert.That(page.NodeCount,Is.EqualTo(97));
                Assert.That(page.MaterialCount,Is.EqualTo(1));
                Assert.That(page.VisibleIndexCapacity,Is.EqualTo(27648),"every leaf index of one cell");
                Assert.That(page.CanUseIndependentCut,Is.True);
            }
        }

        // ---- PlanarTerrainSource が渡す Cell の instance ----
        private GameObject root;
        private Material source;

        [SetUp]
        public void SetUp(){
            this.source=null;this.root=null;
        }

        [TearDown]
        public void TearDown(){
            if(this.root!=null){UnityEngine.Object.DestroyImmediate(this.root);}
            if(this.source!=null){UnityEngine.Object.DestroyImmediate(this.source);}
        }

        private PlanarTerrainSource CreateSource(float extent,int maximumLevel){
            Shader lit=Shader.Find("Universal Render Pipeline/Lit");
            Assert.That(lit,Is.Not.Null);
            var plain=new Material(lit);
            Assert.That(VirtualGeometryMaterials.TryResolve(plain,out Material derived,out int _,out string reason),Is.True,reason);
            UnityEngine.Object.DestroyImmediate(plain);
            this.source=derived;
            this.root=new GameObject("PlanarTerrainMeshPathTests");
            this.root.SetActive(false);
            var terrain=this.root.AddComponent<PlanarTerrainSource>();
            terrain.Material=derived;
            terrain.Configure(extent,maximumLevel,2f);
            this.root.SetActive(true);
            return terrain;
        }

        private static VirtualGeometryClusterView ViewOf(Camera camera){
            var planes=new Plane[6];
            GeometryUtility.CalculateFrustumPlanes(camera,planes);
            float scale=camera.pixelHeight/(2f*Mathf.Tan(camera.fieldOfView*0.5f*Mathf.Deg2Rad));
            return new VirtualGeometryClusterView(camera,camera.transform.position,planes,scale,camera.nearClipPlane,false,camera.projectionMatrix*camera.worldToCameraMatrix);
        }

        [Test]
        public void Source_PassesCellInstancesWithTheCellSizeAsVertexScaleAndNoOverlap(){
            PlanarTerrainSource terrain=this.CreateSource(4096f,6);
            var cameraObject=new GameObject("camera");
            try{
                Camera camera=cameraObject.AddComponent<Camera>();
                camera.transform.position=new Vector3(300f,3f,-200f);
                camera.transform.rotation=Quaternion.Euler(20f,40f,0f);
                camera.fieldOfView=60f;camera.nearClipPlane=0.1f;camera.farClipPlane=100000f;
                camera.targetTexture=new RenderTexture(1280,720,24);
                var drawables=new List<IVirtualGeometryDrawable>();
                ((IVirtualGeometryDrawableProvider)terrain).CollectDrawables(camera,ViewOf(camera),drawables);
                Assert.That(terrain.LastError,Is.Null);
                Assert.That(drawables.Count,Is.GreaterThan(10),"a plane under the camera selects many cells");
                Assert.That(terrain.LastDrawnCells,Is.EqualTo(drawables.Count));
                var rectangles=new List<Rect>();
                var levels=new HashSet<float>();
                foreach(IVirtualGeometryDrawable drawable in drawables){
                    Assert.That(drawable.IsAlive,Is.True);
                    Assert.That(drawable.TryGetDrawPage(camera,out VirtualGeometryGpuPage page),Is.True);
                    Assert.That(page.NodeCount,Is.EqualTo(97));
                    Assert.That(drawable.TryPlace(camera,ViewOf(camera),null,out VirtualGeometryDrawPlacement placed),Is.True);
                    Assert.That(drawable.TryResolveDrawMaterial(0,out Material material,out int pass),Is.True);
                    Assert.That(material,Is.Not.Null);Assert.That(pass,Is.GreaterThanOrEqualTo(0));
                    // 倍率 = (Cell の一辺, skirt の深さ, 一辺)。_PlanetCellQuad は 1 quad の長さで、一辺はその 64 倍。
                    Vector4 quad=placed.Properties.GetVector("_PlanetCellQuad");
                    Assert.That(placed.VertexScale.x,Is.EqualTo(Quads*quad.x).Within(1e-3f*placed.VertexScale.x));
                    Assert.That(placed.VertexScale.z,Is.EqualTo(placed.VertexScale.x));
                    Assert.That(placed.VertexScale.y,Is.EqualTo(2f*quad.x).Within(1e-4f),"skirt depth is skirtQuads (2) quads");
                    Assert.That(placed.MaximumScale,Is.GreaterThanOrEqualTo(placed.VertexScale.x*0.999f));
                    // 描画の行列には倍率を含めない(回転と平行移動だけ)。cull の行列には含める。
                    Assert.That(new Vector3(placed.ObjectToWorld.m00,placed.ObjectToWorld.m10,placed.ObjectToWorld.m20).magnitude,Is.EqualTo(1f).Within(1e-5f));
                    Assert.That(new Vector3(placed.ObjectToCull.m00,placed.ObjectToCull.m10,placed.ObjectToCull.m20).magnitude,Is.EqualTo(placed.VertexScale.x).Within(1e-3f*placed.VertexScale.x));
                    Vector3 center=placed.ObjectToWorld.GetColumn(3);
                    rectangles.Add(new Rect(center.x-placed.VertexScale.x*0.5f,center.z-placed.VertexScale.z*0.5f,placed.VertexScale.x,placed.VertexScale.z));
                    levels.Add(quad.x);
                }
                Assert.That(levels.Count,Is.GreaterThan(1),"near cells are finer than far cells");
                for(int i=0;i<rectangles.Count;i++){
                    for(int j=i+1;j<rectangles.Count;j++){
                        Rect a=rectangles[i],b=rectangles[j];
                        float overlapX=Mathf.Min(a.xMax,b.xMax)-Mathf.Max(a.xMin,b.xMin);
                        float overlapY=Mathf.Min(a.yMax,b.yMax)-Mathf.Max(a.yMin,b.yMin);
                        Assert.That(overlapX>1e-3f&&overlapY>1e-3f,Is.False,"cells "+i+" and "+j+" overlap");
                    }
                }
                // 次の frame は同じ Cell の instance を使い回し、減った分は生きていない印になる。
                camera.transform.position=new Vector3(300f,3000f,-200f);
                camera.transform.rotation=Quaternion.Euler(90f,0f,0f);
                var again=new List<IVirtualGeometryDrawable>();
                ((IVirtualGeometryDrawableProvider)terrain).CollectDrawables(camera,ViewOf(camera),again);
                int alive=0;
                foreach(IVirtualGeometryDrawable drawable in drawables){if(drawable.IsAlive){alive++;}}
                Assert.That(alive,Is.EqualTo(again.Count),"only the instances passed this frame are alive");
            }finally{
                if(cameraObject.GetComponent<Camera>().targetTexture!=null){cameraObject.GetComponent<Camera>().targetTexture.Release();}
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        [Test]
        public void Source_SelectionAndPlacementCpuCostStaysSmallAtTheDeepestLevels(){
            // 一辺 2^25 m の平面を最大階層まで細かく選ぶ(地面すれすれの視点)。Cell の選択と配置の CPU 時間が、1 frame の予算(数 ms)に収まること。
            PlanarTerrainSource terrain=this.CreateSource(PlanarTerrainSource.DefaultExtent,20);
            var cameraObject=new GameObject("camera");
            try{
                Camera camera=cameraObject.AddComponent<Camera>();
                camera.transform.position=new Vector3(0.37f,1.7f,0.21f);camera.transform.rotation=Quaternion.Euler(8f,30f,0f);
                camera.fieldOfView=60f;camera.nearClipPlane=0.05f;camera.farClipPlane=1e7f;
                camera.targetTexture=new RenderTexture(1920,1080,24);
                var drawables=new List<IVirtualGeometryDrawable>();
                double worst=0,total=0;int frames=30;int cells=0;
                for(int i=0;i<frames;i++){
                    drawables.Clear();
                    camera.transform.position=new Vector3(0.37f+0.05f*i,1.7f,0.21f);
                    VirtualGeometryClusterView view=ViewOf(camera);
                    var timer=System.Diagnostics.Stopwatch.StartNew();
                    ((IVirtualGeometryDrawableProvider)terrain).CollectDrawables(camera,in view,drawables);
                    timer.Stop();
                    if(i>=5){worst=Math.Max(worst,timer.Elapsed.TotalMilliseconds);total+=timer.Elapsed.TotalMilliseconds;}
                    cells=drawables.Count;
                }
                UnityEngine.Debug.Log("PlanarTerrainSource CPU: cells="+cells+" mean="+(total/(frames-5)).ToString("0.000")+" ms worst="+worst.ToString("0.000")+" ms (last frame: select="+terrain.LastSelectMilliseconds.ToString("0.000")+" ms, frames+placement="+terrain.LastPrepareMilliseconds.ToString("0.000")+" ms) levels=["+terrain.DescribeSelectedLevels()+"]");
                Assert.That(cells,Is.GreaterThan(20));
                Assert.That(worst,Is.LessThan(25.0),"selection + placement for one camera");
            }finally{
                if(cameraObject.GetComponent<Camera>().targetTexture!=null){cameraObject.GetComponent<Camera>().targetTexture.Release();}
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        [Test]
        public void Source_DisabledInstancesAreNotAlive(){
            PlanarTerrainSource terrain=this.CreateSource(4096f,4);
            var cameraObject=new GameObject("camera");
            try{
                Camera camera=cameraObject.AddComponent<Camera>();
                camera.transform.position=new Vector3(0,5f,0);camera.transform.rotation=Quaternion.Euler(30f,0f,0f);
                var drawables=new List<IVirtualGeometryDrawable>();
                ((IVirtualGeometryDrawableProvider)terrain).CollectDrawables(camera,ViewOf(camera),drawables);
                Assert.That(drawables.Count,Is.GreaterThan(0));
                terrain.enabled=false;
                foreach(IVirtualGeometryDrawable drawable in drawables){Assert.That(drawable.IsAlive,Is.False);}
                Assert.That(new List<IVirtualGeometryDrawableProvider>(VirtualGeometryDrawableProviders.All).Contains(terrain),Is.False);
            }finally{
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }
    }
}
