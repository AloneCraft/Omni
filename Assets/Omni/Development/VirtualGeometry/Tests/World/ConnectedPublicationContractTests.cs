using System;
using NUnit.Framework;
using UnityEngine;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace VirtualGeometry.World.Tests{
    public sealed class ConnectedPublicationContractTests{
        private static VirtualGeometryPage Page(float error=0){
            var vertices=new[]{new VirtualGeometryPackedVertex(Vector3.zero,Vector3.forward,Vector2.zero),new VirtualGeometryPackedVertex(Vector3.right,Vector3.forward,Vector2.zero),new VirtualGeometryPackedVertex(Vector3.up,Vector3.forward,Vector2.zero)};
            return new VirtualGeometryPage(vertices,new uint[]{0,1,2},new[]{new VirtualGeometryCluster{IndexCount=3,Parent=-1}},new[]{new VirtualGeometryHierarchyNode{ClusterCount=1,GeometricError=error}},Array.Empty<uint>(),new uint[]{0},1,new Bounds(Vector3.zero,Vector3.one));
        }
        [Test]
        public void IrregularExplicitTrianglesRemainThePublishedDrawAndContactFrontier(){
            var page=Page();var region=new VirtualGeometryConnectedRegion(7,page,page,Array.Empty<VirtualGeometryVertexConnection>(),new uint[]{0,1,2},0,3);
            var cut=new VirtualGeometryConnectedCut(4,new[]{7},new[]{region});Assert.That(cut.Matches(4,new[]{7}),Is.True);Assert.That(cut.Matches(5,new[]{7}),Is.False);
            Assert.That(cut.SamePublication(new VirtualGeometryConnectedCut(4,new[]{7},new[]{region})),Is.True);
            Assert.That(cut.SamePublication(new VirtualGeometryConnectedCut(5,new[]{7},new[]{region})),Is.False);
            Assert.Throws<ArgumentException>(()=>new VirtualGeometryConnectedRegion(7,page,page,Array.Empty<VirtualGeometryVertexConnection>(),new uint[]{0,2,1},0));
        }
        [Test]
        public void DuplicateRegionOrVertexBindingsAreRejectedBeforeAcquiringPoolOwnership(){
            var page=Page();var region=new VirtualGeometryConnectedRegion(7,page,page,Array.Empty<VirtualGeometryVertexConnection>(),new uint[]{0,1,2},0);
            Assert.Throws<ArgumentException>(()=>new VirtualGeometryConnectedCut(1,new[]{7,7},new[]{region,region}));
            Assert.Throws<ArgumentException>(()=>new VirtualGeometryConnectedCut(1,new[]{8},new[]{region}));
            var origin=L.Vector3.Zero;var vertex=new VirtualGeometrySharedVertex(new VirtualGeometrySharedVertexId(new Guid("c6476cad-8aa0-48db-995f-be86ca1193a9"),1),1,in origin);
            var binding=new VirtualGeometryVertexConnection(0,in vertex,Vector3.forward,Vector2.zero);
            Assert.Throws<ArgumentException>(()=>new VirtualGeometryConnectedRegion(7,page,page,new[]{binding,binding},new uint[]{0,1,2},0));
        }
        [Test]
        public void IndependentPageLodCannotChangeTheTrianglesBehindThePublishedContactGeneration(){
            var page=Page(1);
            Assert.Throws<ArgumentException>(()=>new VirtualGeometryConnectedRegion(7,page,page,Array.Empty<VirtualGeometryVertexConnection>(),new uint[]{0,1,2},0));
        }
    }
}
