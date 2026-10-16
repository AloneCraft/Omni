using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 機械的な桁（AsteriaMechanicalGirder）が、再帰の深さで段階的に細かくなり、形は決定論で、両端と幅の中に収まることを確かめます。
    /// </summary>
    public sealed class AsteriaMechanicalGirderTests{
        private static readonly AsteriaMechanicalGirder.Dimensions Dimensions=new AsteriaMechanicalGirder.Dimensions(50f,30f,20f,1000f);

        private static Mesh Build(Vector3 from,Vector3 to,Vector3 across,int depth){
            var kit=new AsteriaMeshKit{MaxEdge=400f};
            AsteriaMechanicalGirder.Build(kit,from,to,across,depth,Dimensions,AsteriaPart.Structure);
            return kit.Build("girder",0);
        }

        [Test]
        public void DeeperGirdersHaveMoreMembersAndTriangles(){
            var from=Vector3.zero;var to=new Vector3(6000f,0f,0f);var across=Vector3.forward;
            int previous=0;
            for(int depth=0;depth<=2;depth++){
                Mesh mesh=Build(from,to,across,depth);
                try{
                    int triangles=(int)(mesh.GetIndexCount(0)/3);
                    TestContext.WriteLine($"深さ {depth}: 三角形 {triangles}、頂点 {mesh.vertexCount}");
                    Assert.That(triangles,Is.GreaterThan(previous),"深さが増えると細かくなる");
                    previous=triangles;
                }finally{UnityEngine.Object.DestroyImmediate(mesh);}
            }
        }

        /// <summary>
        /// 桁は from から to の間にあり、長さに直交する向きには、弦材の中心の半幅と断面の半分より外へ出ない（斜材の断面は弦材の内側に収まる）。
        /// </summary>
        [Test]
        public void GirderStaysBetweenItsEndsAndWithinItsWidth(){
            var from=new Vector3(0f,10f,0f);var to=new Vector3(6000f,10f,4800f);
            var across=Vector3.Cross(to-from,Vector3.up);
            Mesh mesh=Build(from,to,across,1);
            try{
                Vector3 axis=(to-from).normalized;
                Vector3 unit=across.normalized;
                float length=(to-from).magnitude;
                float maxSide=Dimensions.Offset+Dimensions.ChordSize*0.5f+1e-2f;
                foreach(Vector3 p in mesh.vertices){
                    Vector3 rel=p-from;
                    float along=Vector3.Dot(rel,axis);
                    float side=Vector3.Dot(rel,unit);
                    // 斜材の断面は、軸の向きに斜めに置かれるので、端から断面の半分ほど（斜材の大きさまで）はみ出す
                    Assert.That(along,Is.GreaterThanOrEqualTo(-Dimensions.DiagonalSize),"始点より前へ出ない（斜材の断面の分だけ許す）");
                    Assert.That(along,Is.LessThanOrEqualTo(length+Dimensions.DiagonalSize),"終点より先へ出ない（斜材の断面の分だけ許す）");
                    Assert.That(Mathf.Abs(side),Is.LessThanOrEqualTo(maxSide),"幅の外へ出ない");
                }
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        [Test]
        public void GirderIsDeterministic(){
            var from=Vector3.zero;var to=new Vector3(4000f,0f,3000f);var across=Vector3.Cross(to,Vector3.up);
            Mesh a=Build(from,to,across,2);
            Mesh b=Build(from,to,across,2);
            try{
                Assert.That(b.vertices,Is.EqualTo(a.vertices));
                Assert.That(b.triangles,Is.EqualTo(a.triangles));
            }finally{
                UnityEngine.Object.DestroyImmediate(a);
                UnityEngine.Object.DestroyImmediate(b);
            }
        }

        [Test]
        public void DegenerateGirdersAreEmpty(){
            Mesh zeroLength=Build(Vector3.one,Vector3.one,Vector3.forward,1);
            Mesh parallel=Build(Vector3.zero,Vector3.right*100f,Vector3.right,1);
            try{
                Assert.That(zeroLength.vertexCount,Is.EqualTo(0));
                Assert.That(parallel.vertexCount,Is.EqualTo(0),"across が長さの向きと平行なら作らない");
            }finally{
                UnityEngine.Object.DestroyImmediate(zeroLength);
                UnityEngine.Object.DestroyImmediate(parallel);
            }
        }

        [Test]
        public void ChildDimensionsShrink(){
            var child=Dimensions.Child();
            Assert.That(child.ChordSize,Is.LessThan(Dimensions.ChordSize));
            Assert.That(child.DiagonalSize,Is.LessThan(Dimensions.DiagonalSize));
            Assert.That(child.PanelLength,Is.LessThan(Dimensions.PanelLength));
            Assert.That(child.Offset,Is.LessThan(Dimensions.Offset));
        }

        [Test]
        public void NegativeDepthIsRejected(){
            var kit=new AsteriaMeshKit();
            Assert.Throws<ArgumentOutOfRangeException>(()=>AsteriaMechanicalGirder.Build(kit,Vector3.zero,Vector3.right*100f,Vector3.forward,-1,Dimensions,AsteriaPart.Structure));
        }
    }
}
