using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>スウォーム（AsteriaSwarmModel）が、寸法表どおりの数・帯・大きさ・割れの割合で、決定論に作られ、メッシュが形の約束を満たすことを確かめます。</summary>
    public sealed class AsteriaSwarmTests{
        private AsteriaWorld world;
        private AsteriaSwarmModel model;

        [SetUp]
        public void Load(){
            this.world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            this.model=new AsteriaSwarmModel(this.world);
        }

        /// <summary>数は寸法表の 4,000。同じ寸法表からは同じ配置（決定論）。</summary>
        [Test]
        public void CountAndDeterminismFollowTheTable(){
            Assert.That(this.model.Collectors.Count,Is.EqualTo((int)this.world.Node("swarm").Number("count")));
            var other=new AsteriaSwarmModel(this.world);
            for(int i=0;i<this.model.Collectors.Count;i+=97){
                Assert.That(other.Collectors[i].X,Is.EqualTo(this.model.Collectors[i].X));
                Assert.That(other.Collectors[i].FlatToFlat,Is.EqualTo(this.model.Collectors[i].FlatToFlat));
                Assert.That(other.Collectors[i].Broken,Is.EqualTo(this.model.Collectors[i].Broken));
            }
        }

        /// <summary>距離は、どれかの帯の内側と外側の間（AU）。有限。上面の法線は主星（原点）を向く単位ベクトル。</summary>
        [Test]
        public void CollectorsLieInTheBandsAndFaceTheStar(){
            double au=this.world.Node("constants").Number("astronomicalUnit");
            var bands=this.world.Node("swarm").Children("bands");
            double lo=double.MaxValue,hi=0;
            foreach(AsteriaNode b in bands){lo=Math.Min(lo,b.Number("innerAU"));hi=Math.Max(hi,b.Number("outerAU"));}
            foreach(AsteriaCollector c in this.model.Collectors){
                double r=c.Distance/au;
                Assert.That(double.IsFinite(c.X)&&double.IsFinite(c.Y)&&double.IsFinite(c.Z),Is.True);
                Assert.That(r,Is.InRange(lo-1e-9,hi+1e-9));
                Vector3 n=c.Normal;
                Assert.That(n.magnitude,Is.EqualTo(1f).Within(1e-4f));
                // 位置と法線は反対向き（法線 · 位置の単位ベクトル = −1）
                Assert.That((n.x*c.X+n.y*c.Y+n.z*c.Z)/c.Distance,Is.EqualTo(-1).Within(1e-4));
            }
        }

        /// <summary>大きさは 10〜100 km（対数一様: 中央値は幾何平均 31.6 km 付近）。割れた板は 70% 前後。段は 0..7 で、大きさの段と一致する。</summary>
        [Test]
        public void SizesAndBreakageFollowTheDistributions(){
            double min=this.model.MinimumSize,max=this.model.MaximumSize;
            var sizes=new double[this.model.Collectors.Count];
            int broken=0;
            var perBucket=new int[AsteriaSwarmModel.BucketCount];
            for(int i=0;i<sizes.Length;i++){
                AsteriaCollector c=this.model.Collectors[i];
                sizes[i]=c.FlatToFlat;
                Assert.That(c.FlatToFlat,Is.InRange(min,max));
                Assert.That(c.Bucket,Is.InRange(0,AsteriaSwarmModel.BucketCount-1));
                if(c.Broken){broken++;}
                perBucket[c.Bucket]++;
                // 段の範囲に入っている
                double lo=min*Math.Pow(max/min,(double)c.Bucket/AsteriaSwarmModel.BucketCount),hi=min*Math.Pow(max/min,(double)(c.Bucket+1)/AsteriaSwarmModel.BucketCount);
                Assert.That(c.FlatToFlat,Is.InRange(lo*(1-1e-9),hi*(1+1e-9)));
            }
            Array.Sort(sizes);
            Assert.That(sizes[sizes.Length/2],Is.EqualTo(Math.Sqrt(min*max)).Within(Math.Sqrt(min*max)*0.1),"対数一様の中央値");
            Assert.That((double)broken/sizes.Length,Is.EqualTo(this.model.BrokenFraction).Within(0.03));
            foreach(int count in perBucket){Assert.That(count,Is.GreaterThan(this.model.Collectors.Count/AsteriaSwarmModel.BucketCount/2),"どの段にも板がある");}
            Assert.That(this.model.LargestBrokenIndex(),Is.GreaterThanOrEqualTo(0));
            Assert.That(this.model.Collectors[this.model.LargestBrokenIndex()].Broken,Is.True);
        }

        /// <summary>メッシュ: 上面は +Y、下面は −Y を向き、頂点は有限で、板の外径（外接円）に収まり、割れた板は割れていない板より三角形が少ない（セルが欠ける）。</summary>
        [Test]
        public void PlateMeshesHaveTheDesignedShape(){
            double size=this.model.BucketSize(AsteriaSwarmModel.BucketCount-1);
            Mesh intact=this.model.BuildPlateMesh(size,false,1),broken=this.model.BuildPlateMesh(size,true,1);
            try{
                double circumradius=size/Math.Sqrt(3);
                foreach(Mesh mesh in new[]{intact,broken}){
                    Assert.That(mesh.vertexCount,Is.GreaterThan(0));
                    foreach(Vector3 v in mesh.vertices){
                        Assert.That(float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z),Is.True);
                        Assert.That(Math.Sqrt(v.x*v.x+v.z*v.z),Is.LessThanOrEqualTo(circumradius*(1+1e-4)));
                        Assert.That(Math.Abs(v.y),Is.LessThanOrEqualTo(this.model.Thickness*0.5+1e-3));
                    }
                }
                Assert.That(broken.triangles.Length,Is.LessThan(intact.triangles.Length));
                // 面の向き: 上面（部位 9）の法線は +Y、下面（10）で y が負の面は −Y
                var parts=new System.Collections.Generic.List<Vector2>();
                intact.GetUVs(1,parts);
                Vector3[] normals=intact.normals,vertices=intact.vertices;
                int topChecked=0,bottomChecked=0;
                for(int i=0;i<vertices.Length;i++){
                    if(parts[i].x==9f){Assert.That(normals[i].y,Is.GreaterThan(0.99f));topChecked++;}
                    else if(parts[i].x==10f&&Math.Abs(normals[i].y)>0.99f){Assert.That(normals[i].y,Is.LessThan(-0.99f));bottomChecked++;}
                }
                Assert.That(topChecked,Is.GreaterThan(100));
                Assert.That(bottomChecked,Is.GreaterThan(100));
                // 割れた板は UV1.y（割れの印）が 1
                var brokenParts=new System.Collections.Generic.List<Vector2>();
                broken.GetUVs(1,brokenParts);
                Assert.That(brokenParts.TrueForAll(p=>p.y==1f),Is.True);
            }finally{
                UnityEngine.Object.DestroyImmediate(intact);UnityEngine.Object.DestroyImmediate(broken);
            }
        }

        /// <summary>
        /// 三角形の数は、六角形を 6 つの正三角形に分けて 1 辺 n 分割（n = 外接円の半径 ÷ セル 2 km を四捨五入、1〜14）した n² × 6 を、上面と下面で 2 倍し、
        /// 割れていない板は側面 12 を足した数（割れた板は上下の小三角形を約 35% 欠く）。
        /// </summary>
        [Test]
        public void TriangleCountFollowsTheSubdivision(){
            foreach(int bucket in new[]{0,3,AsteriaSwarmModel.BucketCount-1}){
                double size=this.model.BucketSize(bucket);
                int n=Math.Clamp((int)Math.Round(size/Math.Sqrt(3)/this.model.CellSize),1,AsteriaSwarmModel.MaximumSubdivision);
                Mesh mesh=this.model.BuildPlateMesh(size,false,1);
                try{
                    Assert.That(mesh.triangles.Length/3,Is.EqualTo(2*6*n*n+12),"段 "+bucket+" n="+n);
                    Assert.That(mesh.triangles.Length/3,Is.LessThan(4000),"1 枚の三角形の上限");
                }finally{UnityEngine.Object.DestroyImmediate(mesh);}
            }
        }
    }
}
