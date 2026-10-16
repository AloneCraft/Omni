using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// リングの区画の詳細（AsteriaRingDetailModel）が、基材の模様（弦材の線・節の線）の真上に部材を置き、区画の枠に収まり、
    /// 三角形の向きが法線と合い、予算（区画あたりの三角形の数）に収まることを確かめます。
    /// </summary>
    public sealed class AsteriaRingDetailModelTests{
        private AsteriaWorld world;
        private AsteriaRingModel model;
        private AsteriaRing ring;
        private double bay;

        [SetUp]
        public void Load(){
            this.world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            this.model=new AsteriaRingModel(this.world);
            this.ring=this.model.Rings[AsteriaRingDetail.TrialRing];
            this.bay=this.model.BayFor(this.ring);
        }

        private List<AsteriaRingDetailModel.Member> Plan(int bayIndex)=>
            AsteriaRingDetailModel.Plan(this.ring.Width,this.ring.Thickness,this.bay,AsteriaRingDetailModel.CenterX(this.bay,bayIndex),this.model.Chords);

        /// <summary>弦材は基材の模様の線の位置（−W/2 + j W/5）に、面（±T/2）の上へ、上面と下面に 1 本ずつ。UV0 はその線の真上。</summary>
        [Test]
        public void RailsSitOnThePaintedChordLines(){
            double w=this.ring.Width,t=this.ring.Thickness;
            var rails=this.Plan(0).FindAll(m=>m.Kind==AsteriaRingDetailModel.MemberKind.Rail);
            Assert.That(rails.Count,Is.EqualTo(2*this.model.Chords));
            foreach(var rail in rails){
                double line=Math.Round((rail.Center.z+w/2)/(w/5))*(w/5)-w/2;
                Assert.That(rail.Center.z,Is.EqualTo(line).Within(1e-3),"弦材は線の上");
                Assert.That(rail.Uv.y,Is.EqualTo((float)line).Within(1e-3f),"UV0.y は線の位置");
                float surface=Mathf.Sign(rail.Center.y)*(float)t*0.5f;
                Assert.That(Mathf.Abs(rail.Center.y)-AsteriaRingDetailModel.RailHeight*0.5f,Is.EqualTo(Mathf.Abs(surface)).Within(1e-3f),"部材の内側の面は基材の面");
                Assert.That(rail.Size.x,Is.EqualTo((float)this.bay).Within(1e-3f),"弦材は区画の長さ");
            }
        }

        /// <summary>区画の両端の梁の UV0.x は、基材の模様の節（bay の整数倍）の上で、区画の端の位置と一致する。</summary>
        [Test]
        public void RibsSitOnThePaintedJoints(){
            foreach(int bayIndex in new[]{-3,-1,0,1,5}){
                double centerX=AsteriaRingDetailModel.CenterX(this.bay,bayIndex);
                var ribs=this.Plan(bayIndex).FindAll(m=>m.Kind==AsteriaRingDetailModel.MemberKind.Rib);
                Assert.That(ribs.Count,Is.EqualTo(4),"上下の面に 2 本ずつ");
                foreach(var rib in ribs){
                    double ratio=rib.Uv.x/this.bay;
                    Assert.That(ratio,Is.EqualTo(Math.Round(ratio)).Within(1e-6),"節は bay の整数倍");
                    double end=centerX+Math.Sign(rib.Center.x)*this.bay*0.5;
                    Assert.That(rib.Uv.x,Is.EqualTo((float)end).Within(1e-2f),"梁は区画の端の節");
                    Assert.That(Mathf.Abs(rib.Center.x)+AsteriaRingDetailModel.RibWidth*0.5f,Is.EqualTo((float)this.bay*0.5f).Within(1e-3f),"梁は区画の中に収まる");
                }
            }
        }

        /// <summary>
        /// 節の標識灯: 基材のシェーダーが標識灯を描く線（|UV0.y| = 半幅 − 150 m、節の両端）の真上に、梁の上面より上で置く。
        /// 発光は UV0 で決まるので、梁が基材の標識灯を覆っても、詳細の標識灯は消えない。
        /// </summary>
        [Test]
        public void JointLampsSitOnThePaintedLampLines(){
            float halfW=(float)this.ring.Width*0.5f,halfT=(float)this.ring.Thickness*0.5f;
            var lamps=this.Plan(0).FindAll(m=>m.Kind==AsteriaRingDetailModel.MemberKind.Lamp);
            Assert.That(lamps.Count,Is.EqualTo(8),"上下 × 両端 × 両側");
            foreach(var lamp in lamps){
                Assert.That(Mathf.Abs(lamp.Uv.y),Is.EqualTo(halfW-AsteriaRingDetailModel.LampInset).Within(1e-3f),"標識灯の線の位置");
                Assert.That(Mathf.Sign(lamp.Center.z),Is.EqualTo(Mathf.Sign(lamp.Uv.y)),"標識灯の線と同じ側");
                Assert.That(Mathf.Abs(lamp.Center.z),Is.EqualTo(halfW-AsteriaRingDetailModel.LampInset).Within(1e-3f),"線の上に置く");
                Assert.That(Mathf.Abs(lamp.Center.x),Is.EqualTo((float)this.bay*0.5f).Within(1e-3f),"両端の節の上");
                double ratio=lamp.Uv.x/this.bay;
                Assert.That(ratio,Is.EqualTo(Math.Round(ratio)).Within(1e-6),"節は bay の整数倍");
                Assert.That(Mathf.Abs(lamp.Center.y)-AsteriaRingDetailModel.LampHeight*0.5f,Is.EqualTo(halfT+AsteriaRingDetailModel.RibHeight).Within(1e-3f),"梁の上面の上");
            }
        }

        /// <summary>
        /// 機械の細部（Tag 1）と標識灯（Tag 0）が、頂点の UV1.y で区別される。標識灯は基材の模様の UV0 を一定に持ち、機械の細部は面の上の長さを持つ。
        /// </summary>
        [Test]
        public void MechanicalMembersAndLampsAreTaggedApart(){
            Mesh mesh=AsteriaRingDetailModel.Build("test",this.ring.Width,this.ring.Thickness,this.bay,AsteriaRingDetailModel.CenterX(this.bay,0),this.model.Chords);
            try{
                var parts=new List<Vector2>();
                mesh.GetUVs(1,parts);
                int mechanical=0,lamp=0;
                foreach(Vector2 p in parts){
                    Assert.That(p.y==0f||p.y==1f,Is.True,"Tag は 0 か 1");
                    if(p.y>0.5f){mechanical++;}else{lamp++;}
                }
                Assert.That(mechanical,Is.GreaterThan(lamp),"機械の細部のほうが多い");
                Assert.That(lamp,Is.GreaterThan(0),"標識灯はある");
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        /// <summary>
        /// 接線は UV0.x の向き（長さ方向）で、符号つきの従線（cross(法線, 接線) × w）が UV0.y の向きを指す。機械の細部の法線の揺らし方がこれに頼る。
        /// 箱の端の蓋（多角形）は UV の向きを持たないので、その三角形は数えない（大半の三角形で一致すること）。
        /// </summary>
        [Test]
        public void TangentsFollowTheUvDirections(){
            Mesh mesh=AsteriaRingDetailModel.Build("test",this.ring.Width,this.ring.Thickness,this.bay,AsteriaRingDetailModel.CenterX(this.bay,0),this.model.Chords);
            try{
                Vector3[] v=mesh.vertices;Vector3[] n=mesh.normals;Vector4[] t=mesh.tangents;int[] idx=mesh.triangles;
                var uv=new List<Vector2>();
                mesh.GetUVs(0,uv);
                Assert.That(t.Length,Is.EqualTo(v.Length),"すべての頂点に接線がある");
                int checkedTriangles=0,consistent=0;
                for(int i=0;i<idx.Length;i+=3){
                    int a=idx[i],b=idx[i+1],c=idx[i+2];
                    Vector2 duv1=uv[b]-uv[a],duv2=uv[c]-uv[a];
                    float det=duv1.x*duv2.y-duv2.x*duv1.y;
                    if(Mathf.Abs(det)<1e-4f){continue;}
                    Vector3 e1=v[b]-v[a],e2=v[c]-v[a];
                    Vector3 dpdu=(e1*duv2.y-e2*duv1.y)/det;
                    Vector3 dpdv=(e2*duv1.x-e1*duv2.x)/det;
                    if(dpdu.sqrMagnitude<1e-9f||dpdv.sqrMagnitude<1e-9f){continue;}
                    checkedTriangles++;
                    Vector3 normal=(n[a]+n[b]+n[c]).normalized;
                    Vector3 tangent=new Vector3(t[a].x,t[a].y,t[a].z);
                    Vector3 bitangent=Vector3.Cross(normal,tangent)*t[a].w;
                    bool alongU=Vector3.Dot(tangent.normalized,dpdu.normalized)>0.95f;
                    bool alongV=Vector3.Dot(bitangent.normalized,dpdv.normalized)>0.95f;
                    if(alongU&&alongV){consistent++;}
                }
                TestContext.WriteLine($"接線と UV の向きが一致した三角形 {consistent} / {checkedTriangles}");
                Assert.That(checkedTriangles,Is.GreaterThan(1000));
                Assert.That((float)consistent/checkedTriangles,Is.GreaterThan(0.9f),"大半の三角形で、接線と従線が UV の向きに一致する");
                for(int k=0;k<v.Length;k++){
                    Assert.That(Mathf.Abs(Vector3.Dot(new Vector3(t[k].x,t[k].y,t[k].z),n[k])),Is.LessThan(1e-3f),"接線は面の上");
                    Assert.That(Mathf.Abs(t[k].w),Is.EqualTo(1f).Within(1e-6f),"符号は ±1");
                }
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        [Test]
        public void MeshStaysInsideTheTileBoxAndWithinTheTriangleBudget(){
            Mesh mesh=AsteriaRingDetailModel.Build("test",this.ring.Width,this.ring.Thickness,this.bay,AsteriaRingDetailModel.CenterX(this.bay,0),this.model.Chords);
            try{
                Bounds b=mesh.bounds;
                float halfL=(float)this.bay*0.5f,halfT=(float)this.ring.Thickness*0.5f,halfW=(float)this.ring.Width*0.5f;
                // 節の標識灯は節の上に、両側へ LampSize/2 はみ出して置く（基材の標識灯と同じ位置）
                float lampHalf=AsteriaRingDetailModel.LampSize*0.5f;
                Assert.That(b.max.x,Is.LessThanOrEqualTo(halfL+lampHalf+1e-2f));
                Assert.That(b.min.x,Is.GreaterThanOrEqualTo(-halfL-lampHalf-1e-2f));
                Assert.That(b.max.y,Is.LessThanOrEqualTo(halfT+AsteriaRingDetailModel.RailHeight+1e-2f));
                Assert.That(b.min.y,Is.GreaterThanOrEqualTo(-halfT-AsteriaRingDetailModel.RailHeight-1e-2f));
                Assert.That(b.max.z,Is.LessThanOrEqualTo(halfW+AsteriaRingDetailModel.RailWidth*0.5f+1e-2f));
                Assert.That(b.min.z,Is.GreaterThanOrEqualTo(-halfW-AsteriaRingDetailModel.RailWidth*0.5f-1e-2f));
                int triangles=(int)(mesh.GetIndexCount(0)/3);
                // 斜材は深さ 1 の桁（弦材 2 本とジグザグの斜材）。桁のぶん、角柱だけの斜材より約 3,300 三角形増える。
                Assert.That(triangles,Is.InRange(500,8000),"区画あたりの三角形の予算");
                Assert.That(mesh.vertexCount,Is.LessThan(20000));
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        /// <summary>
        /// 外側の弦材と梁は基材の側面（z = ±W/2）より 150 m 外へ張り出す。張り出した部分の、基材に接していない面（上面の部材なら下向きの面）が欠けない
        /// （カメラが面の高さで側面の外にいるとき、穴になる）。側面の外（|z| が W/2 より大きい）に、基材側を向く面（法線が面の法線と逆）の頂点がある。
        /// </summary>
        [Test]
        public void OverhangingMembersKeepTheirFacingSurface(){
            Mesh mesh=AsteriaRingDetailModel.Build("test",this.ring.Width,this.ring.Thickness,this.bay,AsteriaRingDetailModel.CenterX(this.bay,0),this.model.Chords);
            try{
                float halfW=(float)this.ring.Width*0.5f,halfT=(float)this.ring.Thickness*0.5f;
                Vector3[] v=mesh.vertices,n=mesh.normals;
                int topFacingDown=0,bottomFacingUp=0;
                for(int i=0;i<v.Length;i++){
                    if(Mathf.Abs(v[i].z)<=halfW+1f){continue;}
                    // 張り出した部分（基材の側面より外）の、基材に接する側の面
                    if(Mathf.Abs(v[i].y-halfT)<1e-2f&&n[i].y<-0.9f){topFacingDown++;}
                    if(Mathf.Abs(v[i].y+halfT)<1e-2f&&n[i].y>0.9f){bottomFacingUp++;}
                }
                Assert.That(topFacingDown,Is.GreaterThan(0),"上面の部材の張り出しの下向きの面");
                Assert.That(bottomFacingUp,Is.GreaterThan(0),"下面の部材の張り出しの上向きの面");
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        /// <summary>すべての三角形は面積があり、表の向きが頂点の法線と合う（Unity の表は時計回り）。</summary>
        [Test]
        public void TrianglesAreNonDegenerateAndFaceTheirNormals(){
            Mesh mesh=AsteriaRingDetailModel.Build("test",this.ring.Width,this.ring.Thickness,this.bay,AsteriaRingDetailModel.CenterX(this.bay,0),this.model.Chords);
            try{
                Vector3[] v=mesh.vertices;Vector3[] n=mesh.normals;int[] idx=mesh.triangles;
                int degenerate=0,inverted=0;
                for(int i=0;i<idx.Length;i+=3){
                    Vector3 a=v[idx[i]],b=v[idx[i+1]],c=v[idx[i+2]];
                    Vector3 face=Vector3.Cross(b-a,c-a);
                    if(face.sqrMagnitude<1e-6f){degenerate++;continue;}
                    Vector3 normal=n[idx[i]]+n[idx[i+1]]+n[idx[i+2]];
                    if(Vector3.Dot(face,normal)<=0){inverted++;}
                }
                Assert.That(degenerate,Is.EqualTo(0),"面積のない三角形");
                Assert.That(inverted,Is.EqualTo(0),"法線と逆向きの三角形");
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        /// <summary>区画の枠はリングの半径の上にあり、中心の角度は区間の中心から弧の長さ ÷ 半径だけずれる。隣の区画との間は bay。</summary>
        [Test]
        public void TileFramesLieOnTheRingAndAdjacentTilesAreOneBayApart(){
            double a0=AsteriaRingDetailModel.AngleDeg(this.ring.Radius,AsteriaRingDetail.TrialSegment,AsteriaRingDetailModel.CenterX(this.bay,0));
            double a1=AsteriaRingDetailModel.AngleDeg(this.ring.Radius,AsteriaRingDetail.TrialSegment,AsteriaRingDetailModel.CenterX(this.bay,1));
            Assert.That((a1-a0)*Math.PI/180*this.ring.Radius,Is.EqualTo(this.bay).Within(1e-6));
            AsteriaRingPiece p0=this.ring.Frame("t0",a0,this.ring.Radius),p1=this.ring.Frame("t1",a1,this.ring.Radius);
            Assert.That(Math.Sqrt(p0.X*p0.X+p0.Y*p0.Y+p0.Z*p0.Z),Is.EqualTo(this.ring.Radius).Within(1e-6));
            double dx=p1.X-p0.X,dy=p1.Y-p0.Y,dz=p1.Z-p0.Z;
            double chord=Math.Sqrt(dx*dx+dy*dy+dz*dz);
            Assert.That(chord,Is.EqualTo(this.bay).Within(this.bay*1e-6),"弦の長さは弧の長さにほぼ等しい");
            // 隣の区画へは接線の向きに進む
            double along=dx*p0.TangentX+dy*p0.TangentY+dz*p0.TangentZ;
            Assert.That(along,Is.EqualTo(chord).Within(chord*1e-6));
        }

        [Test]
        public void PlanRejectsBadSizes(){
            Assert.Throws<ArgumentOutOfRangeException>(()=>AsteriaRingDetailModel.Plan(0,2000,4000,0,6));
            Assert.Throws<ArgumentOutOfRangeException>(()=>AsteriaRingDetailModel.Plan(24000,2000,4000,0,1));
        }
    }
}
