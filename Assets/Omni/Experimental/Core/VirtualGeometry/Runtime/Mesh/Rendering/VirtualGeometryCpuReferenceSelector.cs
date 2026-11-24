using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace VirtualizedGeometry{
    public readonly struct VirtualGeometryLodSelectionContext{
        public Matrix4x4 ObjectToWorld{get;}
        public Vector3 CameraPosition{get;}
        public bool Orthographic{get;}
        public float VerticalFieldOfViewDegrees{get;}
        public float OrthographicSize{get;}
        public int PixelHeight{get;}
        public float NearPlane{get;}
        public float TargetErrorPixels{get;}
        public float Hysteresis{get;}

        public VirtualGeometryLodSelectionContext(Matrix4x4 objectToWorld,Vector3 cameraPosition,bool orthographic,float verticalFieldOfViewDegrees,
            float orthographicSize,int pixelHeight,float nearPlane,float targetErrorPixels,float hysteresis){
            if(!orthographic&&(verticalFieldOfViewDegrees<=0||verticalFieldOfViewDegrees>=180)){throw new ArgumentOutOfRangeException(nameof(verticalFieldOfViewDegrees));}
            if(orthographic&&orthographicSize<=0){throw new ArgumentOutOfRangeException(nameof(orthographicSize));}
            if(pixelHeight<=0){throw new ArgumentOutOfRangeException(nameof(pixelHeight));}
            if(!float.IsFinite(nearPlane)||nearPlane<=0){throw new ArgumentOutOfRangeException(nameof(nearPlane));}
            if(!float.IsFinite(targetErrorPixels)||targetErrorPixels<0){throw new ArgumentOutOfRangeException(nameof(targetErrorPixels));}
            if(!float.IsFinite(hysteresis)||hysteresis<0||hysteresis>=1){throw new ArgumentOutOfRangeException(nameof(hysteresis));}
            this.ObjectToWorld=objectToWorld;this.CameraPosition=cameraPosition;this.Orthographic=orthographic;
            this.VerticalFieldOfViewDegrees=verticalFieldOfViewDegrees;this.OrthographicSize=orthographicSize;this.PixelHeight=pixelHeight;
            this.NearPlane=nearPlane;this.TargetErrorPixels=targetErrorPixels;this.Hysteresis=hysteresis;
        }
    }

    /// <summary>選択がstreamingへ返すpage単位のfeedback。Missingは不足pageの要求、それ以外は利用中pageの保持。</summary>
    public readonly struct VirtualGeometryPageFeedback{
        public uint PageId{get;}
        public float Priority{get;}
        public bool Missing{get;}

        public VirtualGeometryPageFeedback(uint pageId,float priority,bool missing){
            this.PageId=pageId;this.Priority=priority;this.Missing=missing;
        }
    }

    public sealed class VirtualGeometryLodSelectionResult{
        public int[] SelectedNodes{get;}
        public int[] SelectedClusters{get;}
        public int[] RefinedNodes{get;}
        public VirtualGeometryPageFeedback[] Feedback{get;}

        internal VirtualGeometryLodSelectionResult(List<int> nodes,List<int> clusters,List<int> refined,List<VirtualGeometryPageFeedback> feedback){
            this.SelectedNodes=nodes.ToArray();this.SelectedClusters=clusters.ToArray();this.RefinedNodes=refined.ToArray();this.Feedback=feedback.ToArray();
        }
    }

    /// <summary>
    /// GPU の階層選択(<c>VirtualGeometrySelect.compute</c>)と同じ誤差式・細分化の規則・streaming の feedback の規則を持つ CPU の参照実装。
    /// GPU の描画の選択には使わない。GPU の選択と同じ cut になること、cut に穴も重なりも無いことを、テストがこの実装で確かめる。
    /// テストのほかには、archive の接続(VirtualGeometryConnection)が、CPU で cut を求めるのに段ごとの方式を使う。
    /// 細分化の方式(<see cref="VirtualGeometryRefineMode"/>)は GPU と同じ 3 つを持つ。
    /// </summary>
    public static class VirtualGeometryCpuReferenceSelector{
        public static float CalculateScreenError(VirtualGeometryHierarchyNode node,VirtualGeometryLodSelectionContext context){
            if(!float.IsFinite(node.GeometricError)||node.GeometricError<0||!float.IsFinite(node.BoundsRadius)||node.BoundsRadius<0){
                throw new InvalidDataException("Hierarchy node has an invalid error or radius.");
            }
            float scale=MaximumScale(context.ObjectToWorld);
            float worldError=node.GeometricError*scale;
            if(context.Orthographic){return worldError*context.PixelHeight/(2f*context.OrthographicSize);}
            Vector3 worldCenter=context.ObjectToWorld.MultiplyPoint3x4(node.BoundsCenter);
            float worldRadius=node.BoundsRadius*scale;
            float distance=Mathf.Max(context.NearPlane,Vector3.Distance(context.CameraPosition,worldCenter)-worldRadius);
            float projectionScale=VirtualGeometryScreenSize.PerspectiveProjectionScale(context.VerticalFieldOfViewDegrees,context.PixelHeight);
            return VirtualGeometryScreenSize.LinearPixels(worldError,distance,projectionScale);
        }

        /// <summary>
        /// groupのDAGから、画面に描くclusterの集合(cut)を決める。GPUの階層選択(RefineGroups と SelectClusters)と同じ規則。
        /// 「このgroupの出力を使わず、入力(1段細かい表現)へ細分化するか」(refine)を group ごとに決め、cluster は「消費者がrefineしている ∧ 生産者がrefineしていない」ときに描く。
        /// <see cref="VirtualGeometryRefineMode.Chained"/>: groupを粗い段から細かい段へ順に見て、refine(g) = 到達している ∧ 誤差が閾値を超える ∧ 入力を出力するgroupのpageがすべて常駐している。
        /// 到達している = gの出力clusterを入力に取るgroup(消費者)がすべてrefineしている(最粗のgroupは常に到達している)。
        /// <see cref="VirtualGeometryRefineMode.Independent"/> と <see cref="VirtualGeometryRefineMode.IndependentWithHysteresis"/>: refine(g) = 誤差が閾値を超える ∧ ready(g)。
        /// ready(g) = 入力を出力するgroupのpageがすべて常駐 ∧ 消費者がすべて ready(GPU では CPU が常駐から求めて常駐 buffer の後半に載せる値)。
        /// 誤差が単調(親は子の 1.25 倍以上)なら、どの方式でも閉包が成り立ち、穴も重なりも出ない。Independent はヒステリシスを使わない。
        /// </summary>
        public static VirtualGeometryLodSelectionResult Select(VirtualGeometryPage page,VirtualGeometryLodSelectionContext context,
            Func<uint,bool> isPageResident,ISet<int> previouslyRefined,VirtualGeometryRefineMode mode=VirtualGeometryRefineMode.Chained){
            if(page==null){throw new ArgumentNullException(nameof(page));}
            if(isPageResident==null){throw new ArgumentNullException(nameof(isPageResident));}
            if(page.Nodes.Length==0||page.RootNodeIndices.Length!=page.MaterialCount){throw new InvalidDataException("Page has no valid hierarchy roots.");}
            VirtualGeometryPageCodec.ValidateHierarchy(page);
            if(mode==VirtualGeometryRefineMode.Chained){
                // 段ごとの方式は、手続きの供給元と共有する選択器(VirtualGeometryGroupSelection)で決める。
                var graph=new PageGraph(page,context,isPageResident);
                var cut=VirtualGeometryGroupSelection.Select(graph,context.TargetErrorPixels,context.Hysteresis,previouslyRefined);
                return new VirtualGeometryLodSelectionResult(cut.Groups,cut.Outputs,cut.Refined,graph.FeedbackItems);
            }
            // ここから下は、group ごとに独立に決める方式(Independent と IndependentWithHysteresis)。
            int nodeCount=page.Nodes.Length;
            var order=new int[nodeCount];
            for(int i=0;i<order.Length;i++){order[i]=i;}
            Array.Sort(order,(left,right)=>{
                int comparison=page.Nodes[right].Level.CompareTo(page.Nodes[left].Level);
                return comparison!=0?comparison:left.CompareTo(right);
            });
            var isRoot=new bool[nodeCount];
            foreach(uint root in page.RootNodeIndices){if(root!=uint.MaxValue){isRoot[root]=true;}}
            var refine=new bool[nodeCount];
            var feedback=new List<VirtualGeometryPageFeedback>();
            bool independent=mode!=VirtualGeometryRefineMode.Chained;
            bool[] ready=independent?GroupReady(page,order,isPageResident):null;
            foreach(int index in order){
                VirtualGeometryHierarchyNode node=page.Nodes[index];
                bool reached=true;
                for(uint i=0;i<node.ClusterCount&&reached&&!independent;i++){
                    int consumer=page.Clusters[node.FirstCluster+i].Parent;
                    if(consumer>=0&&!refine[consumer]){reached=false;}
                }
                bool inputsResident=node.ChildCount>0;
                for(uint i=0;i<node.ChildCount&&inputsResident;i++){
                    inputsResident=isPageResident(page.Nodes[page.GroupLinks[node.FirstChild+i]].PageId);
                }
                if(independent){inputsResident=ready[index];}
                bool wasRefined=previouslyRefined!=null&&previouslyRefined.Contains(index);
                float threshold=mode==VirtualGeometryRefineMode.Independent?context.TargetErrorPixels:context.TargetErrorPixels*(wasRefined?1f-context.Hysteresis:1f+context.Hysteresis);
                float screenError=CalculateScreenError(node,context);
                bool wantsRefinement=node.ChildCount>0&&screenError>threshold;
                if(reached){
                    if(isRoot[index]){feedback.Add(new VirtualGeometryPageFeedback(node.PageId,screenError,false));}
                    if(wantsRefinement){
                        // 入力を出力するgroupのpageの優先度は、それを必要とするgroupのscreen errorに揃える。
                        // 誤差は消費者>=生産者なので、現在のcutが依存するpageは入力側の要求より低くならない。
                        for(uint i=0;i<node.ChildCount;i++){
                            uint producerPage=page.Nodes[page.GroupLinks[node.FirstChild+i]].PageId;
                            feedback.Add(new VirtualGeometryPageFeedback(producerPage,screenError,!isPageResident(producerPage)));
                        }
                    }
                }
                refine[index]=reached&&wantsRefinement&&inputsResident;
            }
            var selectedNodes=new SortedSet<int>();
            var selectedClusters=new List<int>();
            var refinedNodes=new List<int>();
            for(int index=0;index<nodeCount;index++){if(refine[index]){refinedNodes.Add(index);}}
            for(int clusterIndex=0;clusterIndex<page.Clusters.Length;clusterIndex++){
                VirtualGeometryCluster cluster=page.Clusters[clusterIndex];
                bool consumerRefined=cluster.Parent<0||refine[cluster.Parent];
                int producer=checked((int)cluster.ChildStart);
                if(!consumerRefined||refine[producer]){continue;}
                if(!isPageResident(page.Nodes[producer].PageId)){throw new InvalidDataException("A selected hierarchy node is not resident and has no valid fallback.");}
                selectedNodes.Add(producer);
                selectedClusters.Add(clusterIndex);
            }
            return new VirtualGeometryLodSelectionResult(new List<int>(selectedNodes),selectedClusters,refinedNodes,feedback);
        }

        /// <summary>既存assetのDAGを共通選択器へ渡す。page ABIとclusterの生産者/消費者を変えない。</summary>
        private sealed class PageGraph:IVirtualGeometryGroupGraph{
            private readonly VirtualGeometryPage page;
            private readonly VirtualGeometryLodSelectionContext context;
            private readonly Func<uint,bool> resident;
            private readonly bool[] roots;
            public readonly List<VirtualGeometryPageFeedback> FeedbackItems=new List<VirtualGeometryPageFeedback>();
            public IReadOnlyList<int> CoarseToFine{get;}
            public PageGraph(VirtualGeometryPage page,VirtualGeometryLodSelectionContext context,Func<uint,bool> resident){
                this.page=page;this.context=context;this.resident=resident;
                var order=new int[page.Nodes.Length];for(int i=0;i<order.Length;i++){order[i]=i;}
                Array.Sort(order,(left,right)=>{int comparison=page.Nodes[right].Level.CompareTo(page.Nodes[left].Level);return comparison!=0?comparison:left.CompareTo(right);});
                CoarseToFine=order;roots=new bool[page.Nodes.Length];foreach(uint root in page.RootNodeIndices){if(root!=uint.MaxValue){roots[root]=true;}}
            }
            public int OutputCount(int group)=>(int)page.Nodes[group].ClusterCount;
            public int OutputId(int group,int output)=>(int)page.Nodes[group].FirstCluster+output;
            public int Consumer(int group,int output)=>page.Clusters[OutputId(group,output)].Parent;
            public int InputCount(int group)=>(int)page.Nodes[group].ChildCount;
            public int Input(int group,int input)=>(int)page.GroupLinks[page.Nodes[group].FirstChild+input];
            public bool IsRoot(int group)=>roots[group];
            public bool IsResident(int group)=>resident(page.Nodes[group].PageId);
            public float ScreenError(int group)=>CalculateScreenError(page.Nodes[group],context);
            public void Feedback(int group,float priority,bool missing)=>FeedbackItems.Add(new VirtualGeometryPageFeedback(page.Nodes[group].PageId,priority,missing));
        }

        // ready(g) = (g の入力を出力する group の page がすべて常駐) ∧ (g の出力を入力に取る group がすべて ready)。消費者は必ず上の段にあるので、段の降順に 1 回で求まる。
        // GPU 側では VirtualGeometryGpuPage.RefreshGroupReady が同じ値を求め、常駐 buffer の後半に載せる。
        private static bool[] GroupReady(VirtualGeometryPage page,int[] levelDescending,Func<uint,bool> isPageResident){
            int count=page.Nodes.Length;
            var consumers=new List<int>[count];
            for(int c=0;c<count;c++){
                VirtualGeometryHierarchyNode node=page.Nodes[c];
                for(uint k=0;k<node.ChildCount;k++){
                    int producer=checked((int)page.GroupLinks[node.FirstChild+k]);
                    (consumers[producer]??=new List<int>()).Add(c);
                }
            }
            var ready=new bool[count];
            foreach(int g in levelDescending){
                VirtualGeometryHierarchyNode node=page.Nodes[g];
                bool ok=node.ChildCount>0;
                for(uint k=0;k<node.ChildCount&&ok;k++){ok=isPageResident(page.Nodes[page.GroupLinks[node.FirstChild+k]].PageId);}
                if(ok&&consumers[g]!=null){foreach(int c in consumers[g]){if(!ready[c]){ok=false;break;}}}
                ready[g]=ok;
            }
            return ready;
        }

        private static float MaximumScale(Matrix4x4 matrix){
            float scale=VirtualGeometryScreenSize.MaximumScale(matrix);
            if(!float.IsFinite(scale)){throw new ArgumentException("Object transform has a non-finite scale.",nameof(matrix));}
            return scale;
        }
    }
}
