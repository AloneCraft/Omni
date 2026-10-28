using System;
using UnityEngine;

namespace VirtualizedGeometry{
    internal sealed partial class VirtualGeometryGpuPage{
        // Ownership belongs to the immutable shared view; page disposal never frees a buffer still used by another draw.
        internal GraphicsBuffer SharedPositionWords{get;private set;}
        internal bool VerticesShared=>SharedPositionWords!=null;
        internal bool VerticesAnchored{get;private set;}
        private VirtualGeometrySharedIndexTemplates.Lease sharedIndexTemplate;
        internal static VirtualGeometryGpuPage LoadAnchored(VirtualGeometryPage topology,GraphicsBuffer attributes,GraphicsBuffer localPositions,GraphicsBuffer bounds,int clustersPerMesh){
            var page=LoadShared(topology,attributes,localPositions,Vector2.zero,0,false);
            page.VerticesAnchored=true;page.DynamicBoundsBuffer=bounds;page.DynamicClusterCount=clustersPerMesh;return page;
        }
        internal static VirtualGeometryGpuPage LoadShared(VirtualGeometryPage topology,GraphicsBuffer attributes,GraphicsBuffer positions,Vector2 uvMinimum,float uvExtent,bool uvPacked){
            if(topology==null||attributes==null||positions==null||attributes.stride!=4||positions.stride!=4||attributes.count<topology.Vertices.Length*(uvPacked?3:4)){throw new ArgumentException("Invalid shared vertex buffers.");}
            var page=LoadCore(topology,attributes,positions);
            page.VertexUvPacked=uvPacked;page.UvMinimum=uvPacked?uvMinimum:Vector2.zero;page.UvExtent=uvPacked?uvExtent:0;
            return page;
        }
    }
}
