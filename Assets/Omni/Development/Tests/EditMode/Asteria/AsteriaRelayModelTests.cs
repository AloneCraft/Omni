using System;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>送電ビームの区間分けとメッシュが、全長を隙間なく覆い、float の刻みで潰れない大きさに収まることを確かめます。</summary>
    public sealed class AsteriaRelayModelTests{
        /// <summary>区間は 0 から全長まで隙間も重なりもなく続き、最初は 2 km、長さは等比で増える。半径は板の近くで 100 m、遠くで太くなる（単調）。</summary>
        [Test]
        public void SegmentsCoverTheBeamWithoutGaps(){
            const double total=2.3e9;
            AsteriaBeamSegment[] segments=AsteriaRelayModel.Segments(total);
            Assert.That(segments.Length,Is.EqualTo(AsteriaRelayModel.SegmentCount));
            Assert.That(segments[0].Start,Is.EqualTo(0));
            Assert.That(segments[0].Length,Is.EqualTo(AsteriaRelayModel.FirstSegmentLength).Within(1e-6));
            Assert.That(segments[segments.Length-1].End,Is.EqualTo(total).Within(1e-3));
            double ratio=segments[1].Length/segments[0].Length;
            for(int i=0;i<segments.Length;i++){
                Assert.That(segments[i].Length,Is.GreaterThan(0));
                if(i>0){
                    Assert.That(segments[i].Start,Is.EqualTo(segments[i-1].End).Within(1e-3));
                    Assert.That(segments[i].RadiusStart,Is.EqualTo(segments[i-1].RadiusEnd).Within(1e-6),"半径が区間の境で連続");
                    Assert.That(segments[i].RadiusStart,Is.GreaterThanOrEqualTo(segments[i-1].RadiusStart));
                    // 最後の区間は合計に合わせて端を寄せるので、等比の検査から外す
                    if(i<segments.Length-1){Assert.That(segments[i].Length/segments[i-1].Length,Is.EqualTo(ratio).Within(1e-6),"等比");}
                }
            }
            Assert.That(segments[0].RadiusStart,Is.EqualTo(AsteriaRelayModel.RadiusNear).Within(1e-6));
            Assert.That(segments[segments.Length-1].RadiusEnd,Is.EqualTo(AsteriaRelayModel.RadiusFar).Within(1e-3));
        }

        /// <summary>区間のメッシュは局所座標で長さの半分以内、頂点が有限で、細い端の半径が float の刻みの 16 倍以上ある（潰れない）。法線は外向き。</summary>
        [Test]
        public void SegmentMeshesAreUsableInFloat(){
            AsteriaBeamSegment[] segments=AsteriaRelayModel.Segments(2.3e9);
            foreach(AsteriaBeamSegment s in segments){
                Mesh mesh=AsteriaRelayModel.BuildSegmentMesh(s);
                try{
                    float half=(float)(s.Length*0.5);
                    double ulp=half*Math.Pow(2,-23);
                    Assert.That(s.RadiusStart,Is.GreaterThan(ulp*16),"区間 "+s.Start+" の細い端が float の刻みに潰れる");
                    foreach(Vector3 v in mesh.vertices){
                        Assert.That(float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z),Is.True);
                        Assert.That(Math.Abs(v.z),Is.LessThanOrEqualTo(half*1.0001f));
                    }
                    Vector3[] vertices=mesh.vertices,normals=mesh.normals;int[] triangles=mesh.triangles;
                    for(int t=0;t<triangles.Length;t+=3){
                        Vector3 face=Vector3.Cross(vertices[triangles[t+1]]-vertices[triangles[t]],vertices[triangles[t+2]]-vertices[triangles[t]]);
                        Assert.That(Vector3.Dot(face,normals[triangles[t]]),Is.GreaterThanOrEqualTo(0));
                    }
                }finally{UnityEngine.Object.DestroyImmediate(mesh);}
            }
        }

        /// <summary>短すぎる全長は拒否する（黙って潰れた管を作らない）。</summary>
        [Test]
        public void TooShortBeamIsRejected(){
            Assert.Throws<ArgumentOutOfRangeException>(()=>AsteriaRelayModel.Segments(1000));
        }
    }
}
