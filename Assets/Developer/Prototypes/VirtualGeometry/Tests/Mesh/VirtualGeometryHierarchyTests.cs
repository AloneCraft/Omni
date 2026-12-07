using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using VirtualizedGeometry.Editor;

namespace VirtualizedGeometry.Tests{
    /// <summary>
    /// 階層(groupのDAG)の約束: 変換結果の構造(各clusterの生産者と消費者、誤差と球の単調性)、CPU参照の選択が「穴も重なりもない」cutを返すこと。
    /// </summary>
    public sealed class VirtualGeometryHierarchyTests{
        private static readonly VirtualGeometryBuildSettings Defaults=new VirtualGeometryBuildSettings{
            MaxTrianglesPerCluster=64,GenerateHierarchy=true,HierarchyFanout=4,SimplificationRatio=0.5f,PositionQuantizationBits=16
        };

        [Test]
        public void ScreenError_HandlesProjectionScaleAndCameraInsideBoundsConservatively(){
            VirtualGeometryHierarchyNode node=CreateNode(Vector3.zero,1,1,0,1,0,0,0);
            VirtualGeometryLodSelectionContext orthographic=Context(Matrix4x4.Scale(new Vector3(0.5f,2,1)),new Vector3(0,0,-10),true,90,5,1000,0.1f,1,0);
            VirtualGeometryLodSelectionContext perspective=Context(Matrix4x4.Scale(new Vector3(0.5f,2,1)),new Vector3(0,0,-10),false,90,5,1000,0.1f,1,0);
            VirtualGeometryLodSelectionContext inside=Context(Matrix4x4.Scale(new Vector3(0.5f,2,1)),Vector3.zero,false,90,5,1000,0.1f,1,0);

            Assert.That(VirtualGeometryCpuReferenceSelector.CalculateScreenError(node,orthographic),Is.EqualTo(200).Within(0.001));
            Assert.That(VirtualGeometryCpuReferenceSelector.CalculateScreenError(node,perspective),Is.EqualTo(125).Within(0.001));
            float insideError=VirtualGeometryCpuReferenceSelector.CalculateScreenError(node,inside);
            Assert.That(float.IsFinite(insideError),Is.True);
            Assert.That(insideError,Is.EqualTo(10000).Within(0.1));
        }

        [Test]
        public void Selection_FallsBackToTheCoarseGroupWhenAnyInputPageIsMissing(){
            VirtualGeometryPage page=CreateTwoLeafPage(false);
            VirtualGeometryLodSelectionContext context=Context(Matrix4x4.identity,new Vector3(0,0,-5),false,60,5,1080,0.1f,0.1f,0);

            // 入力を出力するgroupのpageが1つでも欠けると、細分化せず、粗いgroupの出力を使う。
            VirtualGeometryLodSelectionResult missing=VirtualGeometryCpuReferenceSelector.Select(page,context,pageId=>pageId==0||pageId==1,null);
            Assert.That(missing.SelectedClusters,Is.EqualTo(new[]{2}));
            Assert.That(missing.RefinedNodes,Is.Empty);

            VirtualGeometryLodSelectionResult resident=VirtualGeometryCpuReferenceSelector.Select(page,context,_=>true,null);
            Assert.That(resident.SelectedClusters,Is.EqualTo(new[]{0,1}));
            Assert.That(resident.SelectedNodes,Is.EqualTo(new[]{0,1}));
            Assert.That(resident.RefinedNodes,Is.EqualTo(new[]{2}));
        }

        [Test]
        public void Selection_RejectsAGroupThatListsItselfAsAnInput(){
            VirtualGeometryPage cycle=CreateTwoLeafPage(true);
            VirtualGeometryLodSelectionContext context=Context(Matrix4x4.identity,new Vector3(0,0,-5),false,60,5,1080,0.1f,0.1f,0);
            Assert.Throws<InvalidDataException>(()=>VirtualGeometryCpuReferenceSelector.Select(cycle,context,_=>true,null));
        }

        [Test]
        public void Selection_UsesHysteresisWithoutBreakingTheCut(){
            VirtualGeometryPage page=CreateTwoLeafPage(false);
            // 画面誤差が閾値のちょうど境界(上げる閾値 1+h と、下げる閾値 1-h の間)にある距離。
            float error=VirtualGeometryCpuReferenceSelector.CalculateScreenError(page.Nodes[2],Context(Matrix4x4.identity,new Vector3(0,0,-5),false,60,5,1080,0.1f,1,0));
            float target=error/1.0f;
            VirtualGeometryLodSelectionContext inBand=Context(Matrix4x4.identity,new Vector3(0,0,-5),false,60,5,1080,0.1f,target,0.5f);
            VirtualGeometryLodSelectionResult fresh=VirtualGeometryCpuReferenceSelector.Select(page,inBand,_=>true,null);
            VirtualGeometryLodSelectionResult kept=VirtualGeometryCpuReferenceSelector.Select(page,inBand,_=>true,new HashSet<int>{2});
            Assert.That(fresh.SelectedClusters,Is.EqualTo(new[]{2}),"帯の中で前回細分化していなければ、細分化しない");
            Assert.That(kept.SelectedClusters,Is.EqualTo(new[]{0,1}),"帯の中で前回細分化していれば、細分化を保つ");
        }

        [Test]
        public void Build_CreatesAnAcyclicDagWithDeterministicBytes(){
            VirtualGeometryMeshInput input=CreateWaveGrid(18,12);
            VirtualGeometryBuildSettings settings=new VirtualGeometryBuildSettings{
                MaxTrianglesPerCluster=8,GenerateHierarchy=true,HierarchyFanout=4,SimplificationRatio=0.5f,PositionQuantizationBits=16
            };

            VirtualGeometryBuildOutput first=VirtualGeometryBuilder.Build(input,settings);
            VirtualGeometryBuildOutput second=VirtualGeometryBuilder.Build(input,settings);
            VirtualGeometryPage page=VirtualGeometryPageCodec.Read(first.PageBytes);
            int leafCount=0;
            foreach(VirtualGeometryHierarchyNode node in page.Nodes){if(node.ChildCount==0){leafCount++;}}

            Assert.That(first.PageBytes,Is.EqualTo(second.PageBytes));
            Assert.That(page.Nodes.Length,Is.GreaterThan(leafCount));
            Assert.That(page.RootNodeIndices.Length,Is.EqualTo(page.MaterialCount));
            Assert.That(page.RootNodeIndices[0],Is.Not.EqualTo(uint.MaxValue));
            // 読み込み時の検証(各clusterの生産者・消費者、誤差と球の単調性、到達可能性)を通っている。
            Assert.DoesNotThrow(()=>VirtualGeometryPageCodec.Read(first.PageBytes));
            Assert.That(page.GroupLinks.Length,Is.GreaterThan(0));
        }

        [Test]
        public void Build_RegroupsEachLevelSoTheOutputsOfOneGroupFeedDifferentGroups(){
            // 段ごとに束ね方をずらすので、1つのgroupの出力clusterは、次の段の別々のgroupへ入る(木ではなくDAG)。
            VirtualGeometryBuildOutput output=VirtualGeometryBuilder.Build(CreateWaveGrid(32,32),Defaults);
            VirtualGeometryPage page=VirtualGeometryPageCodec.Read(output.PageBytes);
            bool splitConsumers=false;
            foreach(VirtualGeometryHierarchyNode node in page.Nodes){
                if(node.Level==0||node.ClusterCount<2){continue;}
                int first=page.Clusters[node.FirstCluster].Parent;
                for(uint c=1;c<node.ClusterCount;c++){
                    if(page.Clusters[node.FirstCluster+c].Parent!=first){splitConsumers=true;}
                }
            }
            Assert.That(splitConsumers,Is.True,"出力clusterが別々の消費者へ振り分けられるgroupがある");
        }

        [Test]
        public void Build_ContinuesLevelsUntilRootFitsOneCluster(){
            VirtualGeometryBuildOutput output=VirtualGeometryBuilder.Build(CreateWaveGrid(32,32),Defaults);
            VirtualGeometryPage page=VirtualGeometryPageCodec.Read(output.PageBytes);
            int root=(int)page.RootNodeIndices[0];
            Assert.That(Triangles(page,page.Nodes[root]),Is.LessThanOrEqualTo(Defaults.MaxTrianglesPerCluster));
            Assert.That(page.Nodes[root].Level,Is.GreaterThan(3u));
            AssertMonotonic(page);
            VirtualGeometryLodSelectionContext context=Context(Matrix4x4.identity,new Vector3(0,0,-1000),false,60,5,1080,0.1f,2,0);
            Assert.DoesNotThrow(()=>VirtualGeometryCpuReferenceSelector.Select(page,context,_=>true,null));
            // Proxyは最粗のgroup(root)の出力から作る。
            Mesh proxy=VirtualGeometryProxyBuilder.Create(output,out int proxyTriangles,out float proxyError);
            try{
                Assert.That(proxyTriangles,Is.EqualTo(Triangles(page,page.Nodes[root])));
                Assert.That(proxyError,Is.EqualTo(page.Nodes[root].GeometricError));
            }finally{UnityEngine.Object.DestroyImmediate(proxy);}
            {
                // 小さな閉じた部品(面ごとに頂点が分かれた箱)が集まったmeshも、部品を小さい順に取り除いてrootが1 cluster以下になる。
                // 箱は形を保つ縮約では消せないため、取り除かないとrootが全三角形のまま残る。取り除いた部品の大きさは誤差に入る。
                const float BoxSize=0.2f;
                VirtualGeometryBuildOutput boxes=VirtualGeometryBuilder.Build(CreateBoxes(18,18,BoxSize),Defaults);
                VirtualGeometryPage boxPage=VirtualGeometryPageCodec.Read(boxes.PageBytes);
                VirtualGeometryHierarchyNode boxRoot=boxPage.Nodes[boxPage.RootNodeIndices[0]];
                Assert.That(Triangles(boxPage,boxRoot),Is.LessThanOrEqualTo(Defaults.MaxTrianglesPerCluster));
                Assert.That(boxRoot.GeometricError,Is.GreaterThanOrEqualTo(BoxSize*0.5f));
                AssertMonotonic(boxPage);
                Assert.DoesNotThrow(()=>VirtualGeometryCpuReferenceSelector.Select(boxPage,context,_=>true,null));
            }
        }

        [TestCase(64,4)]
        [TestCase(128,8)]
        public void Build_ReducesTrianglesGeometricallyPerLevelBecauseBordersAreNotPermanentlyLocked(int clusterTriangles,int fanout){
            // 束ね方を段ごとに変えるので、前の段の外周が次の段で簡略化できる。外周が固定されたままだと、粗い段でも三角形が減らない。
            var settings=new VirtualGeometryBuildSettings{MaxTrianglesPerCluster=clusterTriangles,GenerateHierarchy=true,HierarchyFanout=fanout,SimplificationRatio=0.5f,PositionQuantizationBits=16};
            VirtualGeometryBuildOutput output=VirtualGeometryBuilder.Build(CreateWaveGrid(64,64),settings);
            VirtualGeometryPage page=VirtualGeometryPageCodec.Read(output.PageBytes);
            var trianglesPerLevel=new SortedDictionary<uint,int>();
            foreach(VirtualGeometryHierarchyNode node in page.Nodes){
                trianglesPerLevel.TryGetValue(node.Level,out int sum);trianglesPerLevel[node.Level]=sum+Triangles(page,node);
            }
            int leafTriangles=trianglesPerLevel[0];
            string perLevel=string.Join(", ",trianglesPerLevel);
            Assert.That(trianglesPerLevel[3],Is.LessThan(leafTriangles/3),"level 3 is below 1/3 of the leaves (ideal 1/8): "+perLevel);
            Assert.That(trianglesPerLevel[5],Is.LessThan(leafTriangles/8),"level 5 is below 1/8 of the leaves (ideal 1/32): "+perLevel);
        }

        [Test]
        public void Selection_NeverLeavesAHoleOrOverlapsAcrossCamerasAndResidency(){
            VirtualGeometryBuildOutput output=VirtualGeometryBuilder.Build(CreateWaveGrid(32,32),Defaults);
            VirtualGeometryPage page=VirtualGeometryPageCodec.Read(output.PageBytes);
            var consumerOf=new Dictionary<int,List<int>>();
            for(int c=0;c<page.Clusters.Length;c++){
                int producer=(int)page.Clusters[c].ChildStart;
                // 同じgroupの出力clusterのうち、leaf cluster が覆う範囲に重なり得るもの(入力の系統)
                if(!consumerOf.ContainsKey(producer)){consumerOf[producer]=new List<int>();}
                consumerOf[producer].Add(c);
            }
            var rng=new System.Random(7);
            int[] distances={2,6,15,40,120,400,2000};
            foreach(int distance in distances){
                foreach(int residencyMode in new[]{0,1,2}){
                    VirtualGeometryLodSelectionContext context=Context(Matrix4x4.identity,new Vector3(0,0,-distance),false,60,5,1080,0.1f,2,0.1f);
                    Func<uint,bool> resident=pageId=>residencyMode==0||pageId==0||(residencyMode==1?pageId%3!=0:pageId%2==0);
                    VirtualGeometryLodSelectionResult result=null;
                    Assert.DoesNotThrow(()=>result=VirtualGeometryCpuReferenceSelector.Select(page,context,resident,null),"distance "+distance+" residency "+residencyMode);
                    AssertValidCut(page,result);
                }
            }
        }

        [Test]
        public void Build_KeepsClustersCompactAndBoundsEnclosingOnThinSurfaces(){
            // Practical sampleと同じ8×8・高さ±0.4の薄い波状平面。薄い軸がMorton順を支配するとclusterが散らばり、親の誤差が段で跳ねる。
            VirtualGeometryBuildOutput output=VirtualGeometryBuilder.Build(CreateThinWave(32),Defaults);
            VirtualGeometryPage page=VirtualGeometryPageCodec.Read(output.PageBytes);
            float leafRadius=0;
            var levelErrors=new SortedDictionary<uint,float>();
            for(int i=0;i<page.Nodes.Length;i++){
                VirtualGeometryHierarchyNode node=page.Nodes[i];
                if(node.ChildCount==0){leafRadius=Mathf.Max(leafRadius,node.BoundsRadius);}
                levelErrors.TryGetValue(node.Level,out float error);levelErrors[node.Level]=Mathf.Max(error,node.GeometricError);
                // 各groupの球は、自分の出力の頂点と、入力を出力するgroupの球を包む。
                for(uint c=0;c<node.ClusterCount;c++){
                    VirtualGeometryCluster cluster=page.Clusters[node.FirstCluster+c];
                    for(uint k=0;k<cluster.IndexCount;k++){
                        Assert.That(Vector3.Distance(page.Vertices[page.Indices[cluster.FirstIndex+k]].Position,node.BoundsCenter),Is.LessThanOrEqualTo(node.BoundsRadius+1e-4f));
                    }
                }
                for(uint c=0;c<node.ChildCount;c++){
                    VirtualGeometryHierarchyNode producer=page.Nodes[page.GroupLinks[node.FirstChild+c]];
                    Assert.That(Vector3.Distance(producer.BoundsCenter,node.BoundsCenter)+producer.BoundsRadius,Is.LessThanOrEqualTo(node.BoundsRadius+1e-4f));
                }
            }
            // 64 trianglesは面積約2なので、まとまったclusterの半径は1前後になる。
            Assert.That(leafRadius,Is.LessThan(2f));
            // 入力の球を包む分だけ保守的だが、段ごとの√3倍の累積はない。
            Assert.That(page.Nodes[page.RootNodeIndices[0]].BoundsRadius,Is.LessThanOrEqualTo(output.Bounds.extents.magnitude*1.3f));
            // L1以上では、1段ごとの誤差の増え方が数倍以内に収まる(L0は量子化誤差だけなので除く)。
            float previous=0;
            foreach(var pair in levelErrors){
                // group が少なくなり(この波の例では 2 つ)、外周の固定が頂点の過半になる段で、誤差が一気に上がるのは形の性質(compact な group ほど手前の段の誤差が小さいので、その段の比が大きく見える)。
                // 比の上限は、段ごとの累積の暴走(散らばった cluster)を検出する程度に置く。
                if(pair.Key>=2){Assert.That(pair.Value/previous,Is.LessThan(40f),"Level "+pair.Key+" errors: "+string.Join(", ",levelErrors));}
                previous=pair.Value;
            }
        }

        [Test]
        public void Build_QuantizesPositionsOnceAndKeepsSharedVertexIdsAcrossClusters(){
            VirtualGeometryMeshInput input=CreateWaveGrid(5,3);
            VirtualGeometryBuildOutput output=VirtualGeometryBuilder.Build(input,new VirtualGeometryBuildSettings{
                MaxTrianglesPerCluster=1,GenerateHierarchy=false,PositionQuantizationBits=8
            });
            Vector3 min=output.Bounds.min;
            Vector3 size=output.Bounds.size;
            foreach(VirtualGeometryPackedVertex vertex in output.Vertices){
                AssertQuantized(vertex.Position.x,min.x,size.x,255);
                AssertQuantized(vertex.Position.y,min.y,size.y,255);
                AssertQuantized(vertex.Position.z,min.z,size.z,255);
            }
            int sharedVertex=2*6+3;
            int containingClusters=0;
            foreach(VirtualGeometryCluster cluster in output.Clusters){
                bool found=false;
                for(uint i=0;i<cluster.IndexCount;i++){
                    if(output.Indices[cluster.FirstIndex+i]==sharedVertex){found=true;break;}
                }
                if(found){containingClusters++;}
            }
            Assert.That(containingClusters,Is.GreaterThan(1));
            Assert.That(output.Vertices.Length,Is.EqualTo(input.Positions.Length));
        }

        // 選んだclusterの集合が正しいcutか。
        //  1. 閉包: 細分化したgroupの出力clusterの消費者もすべて細分化している。
        //  2. 描くclusterは、消費者が細分化していて(最粗は常に)生産者が細分化していない。
        //  3. 重なりなし: 描くclusterの入力の系統(入力cluster、さらにその入力…)に、描くclusterが含まれない。
        //  4. 穴なし: どのleaf clusterも、自分か消費者側の系統に、描くclusterが1つ以上ある。
        [Test]
        public void RefineModes_IndependentWithHysteresisCutsTheSameAsChainedAlongACameraPath(){
            // 製品の既定(group ごとの独立な判定 + ヒステリシス)は、変換器が親の誤差を子の 1.25 倍以上にした asset で、段ごとの判定と同じ cut になる。
            // 前フレームの細分化の状態をそれぞれの方式で持ち回り、近づいて離れる経路の全フレームで、描く cluster と細分化した group が一致することを見る。
            VirtualGeometryBuildOutput output=VirtualGeometryBuilder.Build(CreateWaveGrid(32,32),Defaults);
            VirtualGeometryPage page=VirtualGeometryPageCodec.Read(output.PageBytes);
            var path=new List<float>();
            for(float d=3000;d>1.5f;d*=0.93f){path.Add(d);}
            for(float d=1.5f;d<3000;d*=1.07f){path.Add(d);}
            foreach(int residencyMode in new[]{0,1,2}){
                Func<uint,bool> resident=pageId=>residencyMode==0||pageId==0||(residencyMode==1?pageId%3!=0:pageId%2==0);
                HashSet<int> chainedState=null,independentState=null;
                for(int frame=0;frame<path.Count;frame++){
                    VirtualGeometryLodSelectionContext context=Context(Matrix4x4.identity,new Vector3(0,0,-path[frame]),false,60,5,1080,0.1f,2,0.1f);
                    VirtualGeometryLodSelectionResult chained=VirtualGeometryCpuReferenceSelector.Select(page,context,resident,chainedState,VirtualGeometryRefineMode.Chained);
                    VirtualGeometryLodSelectionResult independent=VirtualGeometryCpuReferenceSelector.Select(page,context,resident,independentState,VirtualGeometryRefineMode.IndependentWithHysteresis);
                    string label="residency "+residencyMode+" frame "+frame+" distance "+path[frame];
                    AssertValidCut(page,independent);
                    Assert.That(independent.RefinedNodes,Is.EquivalentTo(chained.RefinedNodes),label);
                    Assert.That(independent.SelectedClusters,Is.EquivalentTo(chained.SelectedClusters),label);
                    chainedState=new HashSet<int>(chained.RefinedNodes);independentState=new HashSet<int>(independent.RefinedNodes);
                }
            }
        }

        [Test]
        public void RefineModes_IndependentWithoutHysteresisNeverLeavesAHoleOrOverlaps(){
            VirtualGeometryBuildOutput output=VirtualGeometryBuilder.Build(CreateWaveGrid(32,32),Defaults);
            VirtualGeometryPage page=VirtualGeometryPageCodec.Read(output.PageBytes);
            foreach(int distance in new[]{2,6,15,40,120,400,2000}){
                foreach(int residencyMode in new[]{0,1,2}){
                    VirtualGeometryLodSelectionContext context=Context(Matrix4x4.identity,new Vector3(0,0,-distance),false,60,5,1080,0.1f,2,0.1f);
                    Func<uint,bool> resident=pageId=>residencyMode==0||pageId==0||(residencyMode==1?pageId%3!=0:pageId%2==0);
                    VirtualGeometryLodSelectionResult result=null;
                    Assert.DoesNotThrow(()=>result=VirtualGeometryCpuReferenceSelector.Select(page,context,resident,null,VirtualGeometryRefineMode.Independent),"distance "+distance+" residency "+residencyMode);
                    AssertValidCut(page,result);
                }
            }
        }

        private static void AssertValidCut(VirtualGeometryPage page,VirtualGeometryLodSelectionResult result){
            var refined=new HashSet<int>(result.RefinedNodes);
            foreach(int node in result.RefinedNodes){
                VirtualGeometryHierarchyNode group=page.Nodes[node];
                for(uint c=0;c<group.ClusterCount;c++){
                    int consumer=page.Clusters[group.FirstCluster+c].Parent;
                    Assert.That(consumer<0||refined.Contains(consumer),Is.True,"closure: group "+node);
                }
            }
            var selected=new HashSet<int>(result.SelectedClusters);
            foreach(int cluster in selected){
                int consumer=page.Clusters[cluster].Parent;
                Assert.That(consumer<0||refined.Contains(consumer),Is.True,"consumer refined: cluster "+cluster);
                Assert.That(refined.Contains((int)page.Clusters[cluster].ChildStart),Is.False,"producer not refined: cluster "+cluster);
            }
            // 入力の系統
            var inputsOf=new Dictionary<int,List<int>>();
            for(int c=0;c<page.Clusters.Length;c++){
                int consumer=page.Clusters[c].Parent;
                if(consumer<0){continue;}
                if(!inputsOf.TryGetValue(consumer,out List<int> list)){list=new List<int>();inputsOf[consumer]=list;}
                list.Add(c);
            }
            foreach(int cluster in selected){
                var stack=new Stack<int>();stack.Push((int)page.Clusters[cluster].ChildStart);
                var seen=new HashSet<int>();
                while(stack.Count>0){
                    int group=stack.Pop();
                    if(!seen.Add(group)||!inputsOf.TryGetValue(group,out List<int> inputs)){continue;}
                    foreach(int input in inputs){
                        Assert.That(selected.Contains(input),Is.False,"overlap: cluster "+cluster+" and its input lineage "+input);
                        stack.Push((int)page.Clusters[input].ChildStart);
                    }
                }
            }
            // 穴: 各leaf clusterから消費者側へ辿った系統(自分、消費者groupの出力、さらにその消費者…)に、描くclusterがある。
            for(int c=0;c<page.Clusters.Length;c++){
                if(page.Nodes[page.Clusters[c].ChildStart].Level!=0){continue;}
                bool covered=selected.Contains(c);
                var stack=new Stack<int>();stack.Push(c);var seen=new HashSet<int>();
                while(!covered&&stack.Count>0){
                    int cluster=stack.Pop();
                    int consumer=page.Clusters[cluster].Parent;
                    if(consumer<0||!seen.Add(consumer)){continue;}
                    VirtualGeometryHierarchyNode group=page.Nodes[consumer];
                    for(uint o=0;o<group.ClusterCount&&!covered;o++){
                        int output=(int)(group.FirstCluster+o);
                        if(selected.Contains(output)){covered=true;}
                        stack.Push(output);
                    }
                }
                Assert.That(covered,Is.True,"hole: leaf cluster "+c);
            }
        }

        private static void AssertMonotonic(VirtualGeometryPage page){
            for(int i=0;i<page.Nodes.Length;i++){
                VirtualGeometryHierarchyNode node=page.Nodes[i];
                for(uint c=0;c<node.ChildCount;c++){
                    VirtualGeometryHierarchyNode producer=page.Nodes[page.GroupLinks[node.FirstChild+c]];
                    Assert.That(producer.GeometricError,Is.LessThanOrEqualTo(node.GeometricError));
                    Assert.That(producer.Level,Is.LessThan(node.Level));
                }
            }
        }

        private static void AssertQuantized(float value,float min,float size,int levels){
            if(size<=1e-20f){Assert.That(value,Is.EqualTo(min));return;}
            float grid=(value-min)/size*levels;
            Assert.That(grid,Is.EqualTo(Mathf.Round(grid)).Within(0.001f));
        }

        private static VirtualGeometryMeshInput CreateThinWave(int size){
            Vector3[] vertices=new Vector3[(size+1)*(size+1)];Vector2[] uv=new Vector2[vertices.Length];
            for(int y=0;y<=size;y++){
                for(int x=0;x<=size;x++){
                    float px=(float)x/size*8-4;float py=(float)y/size*8-4;int i=y*(size+1)+x;
                    vertices[i]=new Vector3(px,py,Mathf.Sin(px*1.5f)*Mathf.Cos(py)*0.4f);uv[i]=new Vector2((float)x/size,(float)y/size);
                }
            }
            int[] triangles=new int[size*size*6];int offset=0;
            for(int y=0;y<size;y++){
                for(int x=0;x<size;x++){
                    int a=y*(size+1)+x;
                    triangles[offset++]=a;triangles[offset++]=a+size+1;triangles[offset++]=a+1;
                    triangles[offset++]=a+1;triangles[offset++]=a+size+1;triangles[offset++]=a+size+2;
                }
            }
            return new VirtualGeometryMeshInput(vertices,Array.Empty<Vector3>(),uv,new[]{triangles});
        }

        private static int Triangles(VirtualGeometryPage page,VirtualGeometryHierarchyNode node){
            int indices=0;
            for(uint c=0;c<node.ClusterCount;c++){indices+=(int)page.Clusters[node.FirstCluster+c].IndexCount;}
            return indices/3;
        }

        // 2つのleaf group(node 0、1。出力cluster 0、1)を入力にする最粗のgroup(node 2。出力cluster 2)。page は 0=最粗、1、2=leaf。
        // selfInput のときは、最粗のgroupが自分自身を入力に挙げる(不正)。
        private static VirtualGeometryPage CreateTwoLeafPage(bool selfInput){
            VirtualGeometryPackedVertex[] vertices={
                new VirtualGeometryPackedVertex(Vector3.zero,Vector3.forward,Vector2.zero),
                new VirtualGeometryPackedVertex(Vector3.right,Vector3.forward,Vector2.right),
                new VirtualGeometryPackedVertex(Vector3.up,Vector3.forward,Vector2.up)
            };
            uint[] indices={0,1,2};
            VirtualGeometryCluster[] clusters={
                new VirtualGeometryCluster{BoundsCenter=Vector3.left*0.5f,BoundsRadius=0.5f,FirstIndex=0,IndexCount=3,MaterialSlot=0,PageId=1,Parent=2,ChildStart=0},
                new VirtualGeometryCluster{BoundsCenter=Vector3.right*0.5f,BoundsRadius=0.5f,FirstIndex=0,IndexCount=3,MaterialSlot=0,PageId=2,Parent=2,ChildStart=1},
                new VirtualGeometryCluster{BoundsCenter=Vector3.zero,BoundsRadius=1,FirstIndex=0,IndexCount=3,MaterialSlot=0,PageId=0,Parent=-1,ChildStart=2}
            };
            VirtualGeometryHierarchyNode[] nodes={
                CreateNode(Vector3.left*0.5f,0.5f,0,0,1,0,0,1),
                CreateNode(Vector3.right*0.5f,0.5f,0,1,1,0,0,2),
                CreateNode(Vector3.zero,1,10,2,1,0,2,0)
            };
            uint[] links=selfInput?new[]{2u,1u}:new[]{0u,1u};
            if(selfInput){links=new[]{1u,2u};}
            return new VirtualGeometryPage(vertices,indices,clusters,nodes,links,new[]{2u},1,new Bounds(Vector3.zero,Vector3.one*2));
        }

        private static VirtualGeometryHierarchyNode CreateNode(Vector3 center,float radius,float error,uint firstCluster,uint clusterCount,uint firstLink,uint linkCount,uint pageId){
            return new VirtualGeometryHierarchyNode{
                BoundsCenter=center,BoundsRadius=radius,GeometricError=error,FirstCluster=firstCluster,ClusterCount=clusterCount,
                FirstChild=firstLink,ChildCount=linkCount,PageId=pageId,MaterialSlot=0,Level=linkCount==0?0u:1u,LeafStart=0,LeafCount=1
            };
        }

        private static VirtualGeometryLodSelectionContext Context(Matrix4x4 objectToWorld,Vector3 cameraPosition,bool orthographic,float fov,float orthoSize,int height,float near,float target,float hysteresis){
            return new VirtualGeometryLodSelectionContext(objectToWorld,cameraPosition,orthographic,fov,orthoSize,height,near,target,hysteresis);
        }

        private static VirtualGeometryMeshInput CreateWaveGrid(int width,int height){
            Vector3[] vertices=new Vector3[(width+1)*(height+1)];
            Vector3[] normals=new Vector3[vertices.Length];
            Vector2[] uv=new Vector2[vertices.Length];
            for(int y=0;y<=height;y++){
                for(int x=0;x<=width;x++){
                    int i=y*(width+1)+x;
                    float px=x*0.73f-2.13f;
                    float py=y*0.61f+0.17f;
                    vertices[i]=new Vector3(px,py,Mathf.Sin(px*1.31f)*Mathf.Cos(py*0.83f)*0.47f+0.031f*x*y);
                    normals[i]=Vector3.forward;
                    uv[i]=new Vector2(x/(float)width,y/(float)height);
                }
            }
            int[] triangles=new int[width*height*6];
            int offset=0;
            for(int y=0;y<height;y++){
                for(int x=0;x<width;x++){
                    int a=y*(width+1)+x;int b=a+1;int c=a+width+1;int d=c+1;
                    triangles[offset++]=a;triangles[offset++]=c;triangles[offset++]=b;
                    triangles[offset++]=b;triangles[offset++]=c;triangles[offset++]=d;
                }
            }
            return new VirtualGeometryMeshInput(vertices,normals,uv,new[]{triangles});
        }

        // 1辺sizeの箱をcolumns×rows個、間隔1で並べる。面ごとに頂点を分け(角ばった形の法線)、箱どうしはつながらない。
        private static VirtualGeometryMeshInput CreateBoxes(int columns,int rows,float size){
            Vector3[] axes={Vector3.right,Vector3.left,Vector3.up,Vector3.down,Vector3.forward,Vector3.back};
            var vertices=new List<Vector3>();var normals=new List<Vector3>();var uv=new List<Vector2>();var triangles=new List<int>();
            float half=size*0.5f;
            for(int y=0;y<rows;y++){
                for(int x=0;x<columns;x++){
                    Vector3 center=new Vector3(x,y,0);
                    foreach(Vector3 normal in axes){
                        Vector3 reference=Vector3.up;
                        if(Mathf.Abs(normal.y)>0.5f){reference=Vector3.forward;}
                        Vector3 u=Vector3.Cross(normal,reference).normalized*half;Vector3 v=Vector3.Cross(normal,u).normalized*half;
                        Vector3 face=center+normal*half;int start=vertices.Count;
                        vertices.Add(face-u-v);vertices.Add(face+u-v);vertices.Add(face+u+v);vertices.Add(face-u+v);
                        for(int corner=0;corner<4;corner++){normals.Add(normal);}
                        uv.Add(new Vector2(0,0));uv.Add(new Vector2(1,0));uv.Add(new Vector2(1,1));uv.Add(new Vector2(0,1));
                        triangles.Add(start);triangles.Add(start+1);triangles.Add(start+2);triangles.Add(start);triangles.Add(start+2);triangles.Add(start+3);
                    }
                }
            }
            return new VirtualGeometryMeshInput(vertices.ToArray(),normals.ToArray(),uv.ToArray(),new[]{triangles.ToArray()});
        }
    }
}
