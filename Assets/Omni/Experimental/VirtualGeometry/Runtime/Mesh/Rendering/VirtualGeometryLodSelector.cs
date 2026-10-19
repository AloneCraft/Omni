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

    /// <summary>GPU選択と同じ誤差式・置換規則・streaming feedback規則を持つCPU参照実装。</summary>
    public static class VirtualGeometryLodSelector{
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
            float projectionScale=0.5f*context.PixelHeight/Mathf.Tan(context.VerticalFieldOfViewDegrees*Mathf.Deg2Rad*0.5f);
            return worldError*projectionScale/distance;
        }

        /// <summary>
        /// groupのDAGから、画面に描くclusterの集合(cut)を決める。GPUの階層選択(SelectionPass: RefineGroups と SelectClusters)と同じ規則。
        /// groupを粗い段から細かい段へ順に見て、「このgroupの出力を使わず、入力(1段細かい表現)へ細分化するか」(refine)を決める。
        /// refine(g) = 到達している ∧ 誤差が閾値を超える ∧ 入力を出力するgroupのpageがすべて常駐している。
        /// 到達している = gの出力clusterを入力に取るgroup(消費者)がすべてrefineしている(最粗のgroupは常に到達している)。
        /// clusterは「消費者がrefineしている ∧ 生産者がrefineしていない」ときに描く。
        /// 閾値のヒステリシスと常駐を入れても、消費者の閉包を取るので、穴も重なりも出ない。
        /// </summary>
        public static VirtualGeometryLodSelectionResult Select(VirtualGeometryPage page,VirtualGeometryLodSelectionContext context,
            Func<uint,bool> isPageResident,ISet<int> previouslyRefined){
            if(page==null){throw new ArgumentNullException(nameof(page));}
            if(isPageResident==null){throw new ArgumentNullException(nameof(isPageResident));}
            if(page.Nodes.Length==0||page.RootNodeIndices.Length!=page.MaterialCount){throw new InvalidDataException("Page has no valid hierarchy roots.");}
            VirtualGeometryPageCodec.ValidateHierarchy(page);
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
            foreach(int index in order){
                VirtualGeometryHierarchyNode node=page.Nodes[index];
                bool reached=true;
                for(uint i=0;i<node.ClusterCount&&reached;i++){
                    int consumer=page.Clusters[node.FirstCluster+i].Parent;
                    if(consumer>=0&&!refine[consumer]){reached=false;}
                }
                bool inputsResident=node.ChildCount>0;
                for(uint i=0;i<node.ChildCount&&inputsResident;i++){
                    inputsResident=isPageResident(page.Nodes[page.GroupLinks[node.FirstChild+i]].PageId);
                }
                bool wasRefined=previouslyRefined!=null&&previouslyRefined.Contains(index);
                float threshold=context.TargetErrorPixels*(wasRefined?1f-context.Hysteresis:1f+context.Hysteresis);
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

        private static float MaximumScale(Matrix4x4 matrix){
            float x=new Vector3(matrix.m00,matrix.m10,matrix.m20).magnitude;
            float y=new Vector3(matrix.m01,matrix.m11,matrix.m21).magnitude;
            float z=new Vector3(matrix.m02,matrix.m12,matrix.m22).magnitude;
            float scale=Mathf.Max(x,Mathf.Max(y,z));
            if(!float.IsFinite(scale)){throw new ArgumentException("Object transform has a non-finite scale.",nameof(matrix));}
            return scale;
        }
    }
}
