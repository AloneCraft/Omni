using UnityEngine;

namespace VirtualizedGeometry{
    /// <summary>asset/content/streaming設定が同じinstance間でgeometryとI/O/cacheを共有する。</summary>
    internal static class VirtualGeometryGpuResourceCache{
        private static readonly VirtualGeometryReferenceCache<VirtualGeometryGpuPage> cache=new VirtualGeometryReferenceCache<VirtualGeometryGpuPage>();
        public static int Count=>cache.ResourceCount;
        public static string Key(VirtualGeometryMeshAsset asset,VirtualGeometryStreamingMode mode,VirtualGeometryStreamingSettings settings){
            return asset.PageRelativePath+"|"+asset.ContentHash+"|"+mode+"|"+JsonUtility.ToJson(settings);
        }
        public static VirtualGeometryReferenceCache<VirtualGeometryGpuPage>.Lease Acquire(VirtualGeometryMeshAsset asset,VirtualGeometryStreamingMode mode,VirtualGeometryStreamingSettings settings){
            return cache.Acquire(Key(asset,mode,settings),()=>VirtualGeometryGpuPage.Load(asset,mode,settings));
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset(){cache.Reset();}
    }
}
