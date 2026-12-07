using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>着陸艇のメッシュが、寸法表の大きさ（全長 18 m・幅 9 m・高さ 5 m）に収まり、部位と向きの約束を満たすことを確かめます。</summary>
    public sealed class AsteriaLanderModelTests{
        private AsteriaWorld world;

        [SetUp]
        public void Load(){this.world=AsteriaWorld.Parse(System.IO.File.ReadAllText(AsteriaWorld.AssetPath));}

        /// <summary>機体の外形は、寸法表の全長・幅・高さの範囲（噴射口まで含めて全長 18 m、パッドを含めて幅 9 m、高さ 5 m）に収まり、大きさの 9 割以上を使う。足の底が y = 0。</summary>
        [Test]
        public void BodyMatchesTheTableDimensions(){
            AsteriaNode lander=this.world.Node("lander");
            double length=lander.Number("length"),width=lander.Number("width"),height=lander.Number("height");
            Mesh mesh=AsteriaLanderModel.BuildBody();
            try{
                Bounds b=mesh.bounds;
                Assert.That(b.size.z,Is.InRange(length*0.9,length*1.02),"全長");
                Assert.That(b.size.x,Is.InRange(width*0.9,width*1.03),"幅");
                Assert.That(b.size.y,Is.InRange(height*0.85,height*1.02),"高さ");
                Assert.That(b.min.y,Is.EqualTo(0).Within(1e-4),"足の底");
                Assert.That(Math.Abs(b.center.x),Is.LessThan(0.01),"左右の中央");
                Assert.That(mesh.triangles.Length/3,Is.InRange(300,6000));
                foreach(Vector3 v in mesh.vertices){Assert.That(float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z),Is.True);}
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        /// <summary>部位は LanderHull・LanderGlass・LanderDark・LanderHeat（機体）、噴射は LanderPlume だけ。機体に噴射の部位は無く、噴射に機体の部位は無い。法線は単位長で、面の向きは法線と合う（外向き）。</summary>
        [Test]
        public void PartsAndWindingAreConsistent(){
            Mesh body=AsteriaLanderModel.BuildBody(),plume=AsteriaLanderModel.BuildPlume();
            try{
                var bodyParts=new List<Vector2>();body.GetUVs(1,bodyParts);
                var plumeParts=new List<Vector2>();plume.GetUVs(1,plumeParts);
                var present=new HashSet<int>(bodyParts.Select(p=>(int)p.x));
                foreach(int part in new[]{(int)AsteriaPart.LanderHull,(int)AsteriaPart.LanderGlass,(int)AsteriaPart.LanderDark,(int)AsteriaPart.LanderHeat}){Assert.That(present.Contains(part),Is.True,"部位 "+part);}
                Assert.That(present.Contains((int)AsteriaPart.LanderPlume),Is.False,"機体に噴射の部位がある");
                Assert.That(plumeParts.All(p=>(int)p.x==(int)AsteriaPart.LanderPlume),Is.True,"噴射に噴射以外の部位がある");
                foreach(Mesh mesh in new[]{body,plume}){
                    Vector3[] vertices=mesh.vertices,normals=mesh.normals;int[] triangles=mesh.triangles;
                    for(int t=0;t<triangles.Length;t+=3){
                        Vector3 face=Vector3.Cross(vertices[triangles[t+1]]-vertices[triangles[t]],vertices[triangles[t+2]]-vertices[triangles[t]]);
                        if(face.sqrMagnitude<1e-10f){continue;}
                        Assert.That(normals[triangles[t]].magnitude,Is.EqualTo(1f).Within(1e-3f));
                        Assert.That(Vector3.Dot(face,normals[triangles[t]]),Is.GreaterThan(0),"面の向きが法線と逆: "+mesh.name+" "+t/3);
                    }
                }
            }finally{UnityEngine.Object.DestroyImmediate(body);UnityEngine.Object.DestroyImmediate(plume);}
        }

        /// <summary>噴射は尾の後ろ（−Z）にあり、長さは PlumeLength 以内。UV0.y は根元からの長さ（0..PlumeLength）。</summary>
        [Test]
        public void PlumeIsBehindTheTail(){
            Mesh plume=AsteriaLanderModel.BuildPlume();
            try{
                Bounds b=plume.bounds;
                Assert.That(b.max.z,Is.LessThanOrEqualTo(-8.4f),"噴射は尾の後ろ");
                Assert.That(b.min.z,Is.GreaterThanOrEqualTo(-9f-AsteriaLanderModel.PlumeLength-1e-3f));
                var uv=new List<Vector2>();plume.GetUVs(0,uv);
                Assert.That(uv.Max(u=>u.y),Is.InRange(0.5f*AsteriaLanderModel.PlumeLength,AsteriaLanderModel.PlumeLength+0.1f));
                Assert.That(uv.Min(u=>u.y),Is.GreaterThanOrEqualTo(0f));
            }finally{UnityEngine.Object.DestroyImmediate(plume);}
        }
    }
}
