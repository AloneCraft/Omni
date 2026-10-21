using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VirtualizedGeometry;
using VirtualizedGeometry.Editor;

namespace VirtualGeometry.Omni.Tests{
    /// <summary>
    /// 階層(BVH)の中間の段(chunk): group の画面上の誤差の上限が、members のどの group の誤差(<c>ScreenError</c>)よりも小さくならないこと(小さいと、細分化を望む group を判定せずに戻る)、
    /// 並べ替えが段ごとの置換であること、root を含む chunk は必ず判定させること。
    /// </summary>
    public sealed class VirtualGeometryGroupChunkTests{
        private static VirtualGeometryPage BuildPage(){
            int width=120,height=120;
            var vertices=new Vector3[(width+1)*(height+1)];var normals=new Vector3[vertices.Length];var uv=new Vector2[vertices.Length];
            for(int y=0;y<=height;y++){for(int x=0;x<=width;x++){int i=y*(width+1)+x;float px=x*0.73f,py=y*0.61f;vertices[i]=new Vector3(px,py,Mathf.Sin(px*0.31f)*Mathf.Cos(py*0.23f)*3f);normals[i]=Vector3.forward;uv[i]=new Vector2(x/(float)width,y/(float)height);}}
            var triangles=new int[width*height*6];int offset=0;
            for(int y=0;y<height;y++){for(int x=0;x<width;x++){int a=y*(width+1)+x,b=a+1,c=a+width+1,d=c+1;triangles[offset++]=a;triangles[offset++]=c;triangles[offset++]=b;triangles[offset++]=b;triangles[offset++]=c;triangles[offset++]=d;}}
            var settings=new VirtualGeometryBuildSettings{MaxTrianglesPerCluster=64,GenerateHierarchy=true,HierarchyFanout=4,SimplificationRatio=0.5f,PositionQuantizationBits=16};
            return VirtualGeometryBuilder.Build(new VirtualGeometryMeshInput(vertices,normals,uv,new[]{triangles}),settings).Page;
        }

        // ScreenError(VirtualGeometrySelect.compute)と同じ式(object は一様な拡大 scale だけ、回転・移動なし)。
        private static float ScreenError(VirtualGeometryHierarchyNode node,Vector3 camera,float scale,float projection,float near){
            float distance=Mathf.Max(near,Vector3.Distance(camera,node.BoundsCenter*scale)-node.BoundsRadius*scale);
            return node.GeometricError*scale*projection/distance;
        }

        [Test]
        public void ChunkBound_NeverFallsBelowAnyMemberScreenError(){
            VirtualGeometryPage page=BuildPage();
            uint[] sorted=VirtualGeometryHierarchy.SortByLevel(page.Nodes,out int[] starts);
            Vector4[] chunks=VirtualGeometryHierarchy.BuildGroupChunks(page.Nodes,sorted,starts,page.RootNodeIndices);
            int first=starts[1],total=starts[starts.Length-1]-first;
            Assert.That(chunks.Length,Is.EqualTo(((total+VirtualGeometryHierarchy.ChunkSize-1)/VirtualGeometryHierarchy.ChunkSize)*2));
            var random=new System.Random(4242);
            for(int trial=0;trial<400;trial++){
                var camera=new Vector3((float)random.NextDouble()*200f-60f,(float)random.NextDouble()*160f-40f,(float)random.NextDouble()*120f-60f);
                float scale=0.5f+(float)random.NextDouble()*3f,projection=300f+(float)random.NextDouble()*2000f,near=0.1f;
                for(int c=0;c<chunks.Length/2;c++){
                    Vector4 sphere=chunks[c*2];float maximumError=chunks[c*2+1].x;
                    float distance=Mathf.Max(near,Vector3.Distance(camera,new Vector3(sphere.x,sphere.y,sphere.z)*scale)-sphere.w*scale);
                    float bound=maximumError*scale*projection/distance;
                    int begin=first+c*VirtualGeometryHierarchy.ChunkSize,end=Mathf.Min(begin+VirtualGeometryHierarchy.ChunkSize,first+total);
                    for(int i=begin;i<end;i++){
                        float member=ScreenError(page.Nodes[sorted[i]],camera,scale,projection,near);
                        Assert.That(bound,Is.GreaterThanOrEqualTo(member*(1f-1e-4f)),"chunk "+c+" member "+i+" trial "+trial);
                    }
                }
            }
        }

        [Test]
        public void Reordering_KeepsEachLevelsGroupsAndRootChunksAreNeverPruned(){
            VirtualGeometryPage page=BuildPage();
            uint[] sorted=VirtualGeometryHierarchy.SortByLevel(page.Nodes,out int[] plainStarts);
            uint[] original=(uint[])sorted.Clone();
            Vector4[] chunks=VirtualGeometryHierarchy.BuildGroupChunks(page.Nodes,sorted,plainStarts,page.RootNodeIndices);
            for(int level=0;level<plainStarts.Length-1;level++){
                var before=new HashSet<uint>();var after=new HashSet<uint>();
                for(int i=plainStarts[level];i<plainStarts[level+1];i++){before.Add(original[i]);after.Add(sorted[i]);}
                Assert.That(after,Is.EquivalentTo(before),"level "+level+" keeps its groups");
                for(int i=plainStarts[level];i<plainStarts[level+1];i++){Assert.That(page.Nodes[sorted[i]].Level,Is.EqualTo((uint)level));}
            }
            int first=plainStarts[1];
            foreach(uint root in page.RootNodeIndices){
                if(root==uint.MaxValue){continue;}
                int position=System.Array.IndexOf(sorted,root);
                Assert.That(position,Is.GreaterThanOrEqualTo(first),"roots are not level 0");
                int chunk=(position-first)/VirtualGeometryHierarchy.ChunkSize;
                Assert.That(chunks[chunk*2+1].x,Is.EqualTo(float.MaxValue),"the chunk with a root is always evaluated");
            }
        }
    }
}
