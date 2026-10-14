using System.Collections.Generic;
using UnityEngine;

namespace VirtualizedGeometry{
    internal static class VirtualGeometryClusterSourceRegistry{
        private static readonly List<VirtualGeometryClusterSource> sources=new List<VirtualGeometryClusterSource>();
        public static IReadOnlyList<VirtualGeometryClusterSource> Sources=>sources;
        public static void Add(VirtualGeometryClusterSource source){if(source!=null&&!sources.Contains(source)){sources.Add(source);}}
        public static void Remove(VirtualGeometryClusterSource source){sources.Remove(source);}
    }

    /// <summary>実行時生成clusterが使うcompute shaderと、そのkernel・property番号。computeはResources配下から1回だけ読む。</summary>
    internal static class VirtualGeometryClusterShaders{
        public static readonly int SlotVertexCountId=Shader.PropertyToID("_VGSlotVertexCount");
        public static readonly int SlotClusterCountId=Shader.PropertyToID("_VGSlotClusterCount");
        public static readonly int PoolVerticesId=Shader.PropertyToID("_VGPoolVertices");
        public static readonly int TemplateRangesId=Shader.PropertyToID("_VGClusterTemplateRanges");
        public static readonly int TemplateIndicesId=Shader.PropertyToID("_VGClusterTemplateIndices");
        public static readonly int ClusterBoundsId=Shader.PropertyToID("_VGClusterBounds");
        public static readonly int BoundsSlotsId=Shader.PropertyToID("_VGBoundsSlots");
        public static readonly int BoundsSlotCountId=Shader.PropertyToID("_VGBoundsSlotCount");
        public static readonly int CandidateSlotsId=Shader.PropertyToID("_VGCandidateSlots");
        public static readonly int CandidateCountId=Shader.PropertyToID("_VGCandidateCount");
        public static readonly int DrawRecordsId=Shader.PropertyToID("_VGDrawRecords");
        public static readonly int DrawCountId=Shader.PropertyToID("_VGDrawCount");
        public static readonly int FrustumEnabledId=Shader.PropertyToID("_VGFrustumEnabled");
        public static readonly int OcclusionEnabledId=Shader.PropertyToID("_VGOcclusionEnabled");
        public static readonly int VisibleIndicesId=Shader.PropertyToID("_VGVisibleIndices");
        public static readonly int ArgumentsId=Shader.PropertyToID("_VGArguments");
        public static readonly int StatisticsId=Shader.PropertyToID("_VGCullingStatistics");
        private const string CullPath="VirtualGeometryCompute/VirtualGeometryClusterCull";
        private const string HzbPath="VirtualGeometryCompute/VirtualGeometryHzb";
        private static ComputeShader cull,hzb;
        public static int BoundsKernel{get;private set;}
        public static int ResetKernel{get;private set;}
        public static int CullKernel{get;private set;}
        public static int CopyDepthKernel{get;private set;}
        public static int DownsampleKernel{get;private set;}

        /// <summary>slotのbounds生成と、cameraごとのclusterのcull(Frustum・HZB)。</summary>
        public static ComputeShader Cull{
            get{
                if(cull==null){
                    cull=Resources.Load<ComputeShader>(CullPath);
                    if(cull!=null){
                        BoundsKernel=cull.FindKernel("ComputeBounds");ResetKernel=cull.FindKernel("ResetArguments");CullKernel=cull.FindKernel("CullClusters");
                    }
                }
                return cull;
            }
        }

        /// <summary>cameraの現frameの深度から作るHZB(深度のコピーと縮小)。</summary>
        public static ComputeShader Hzb{
            get{
                if(hzb==null){
                    hzb=Resources.Load<ComputeShader>(HzbPath);
                    if(hzb!=null){
                        CopyDepthKernel=hzb.FindKernel("CopyDepth");DownsampleKernel=hzb.FindKernel("Downsample");
                    }
                }
                return hzb;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset(){
            cull=null;hzb=null;
        }
    }
}
