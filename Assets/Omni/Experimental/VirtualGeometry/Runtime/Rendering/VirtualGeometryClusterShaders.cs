using System.Collections.Generic;
using UnityEngine;

namespace VirtualizedGeometry{
    /// <summary>HZB(深度のコピーと縮小)のcompute shaderと、そのkernel・property番号。computeはResources配下から1回だけ読む。</summary>
    internal static class VirtualGeometryClusterShaders{
        private const string HzbPath="VirtualGeometryCompute/VirtualGeometryHzb";
        private static ComputeShader hzb;
        public static int CopyDepthKernel{get;private set;}
        public static int DownsampleKernel{get;private set;}
        public static int BuildMipsKernel{get;private set;}

        /// <summary>cameraの現frameの深度から作るHZB(深度のコピーと縮小)。</summary>
        public static ComputeShader Hzb{
            get{
                if(hzb==null){
                    hzb=Resources.Load<ComputeShader>(HzbPath);
                    if(hzb!=null){
                        CopyDepthKernel=hzb.FindKernel("CopyDepth");DownsampleKernel=hzb.FindKernel("Downsample");BuildMipsKernel=hzb.FindKernel("BuildMips");
                    }
                }
                return hzb;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset(){
            hzb=null;
        }
    }
}
