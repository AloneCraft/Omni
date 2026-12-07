using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Editor.Manager;
using Omni.SolarSystem.Editor;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;

namespace Omni.SolarSystem.Tests{
    /// <summary>SolarSystem デモの Editor 側（メッシュ規約、製品デモへの登録、生成済み Scene の検査）を確かめます。</summary>
    public sealed class SolarSystemEditorTests{
        /// <summary>
        /// 球の三角形はすべて外向き（Unity の表の巻き順 = cross(b−a, c−a) が外向き）で、UV は経度0が u=0.5、東へ u が増え、北が v=1 であること。
        /// テクスチャ（Tools/PrepareSolarSystemTextures.py）と暦の Mesh ローカル規約（X=本初子午線、Y=北極、Z=東経90°）の一致を固定します。
        /// </summary>
        [Test]
        public void SphereIsOutwardAndUsesTheEquirectangularConvention(){
            Mesh mesh=SolarSystemMeshBuilder.CreateSphere(64,32,"TestSphere");
            try{
                Vector3[] vertices=mesh.vertices;Vector2[] uv=mesh.uv;int[] triangles=mesh.triangles;
                int outward=0,degenerate=0;
                for(int i=0;i<triangles.Length;i+=3){
                    Vector3 a=vertices[triangles[i]],b=vertices[triangles[i+1]],c=vertices[triangles[i+2]];
                    Vector3 normal=Vector3.Cross(b-a,c-a);
                    if(normal.sqrMagnitude<1e-14f){degenerate++;continue;}
                    if(Vector3.Dot(normal,a+b+c)>0){outward++;}
                }
                Assert.That(outward+degenerate,Is.EqualTo(triangles.Length/3),"内向きの三角形があります");
                for(int i=0;i<vertices.Length;i++){
                    Vector3 v=vertices[i]*2;
                    Assert.That(v.magnitude,Is.EqualTo(1).Within(1e-5));
                    if(Mathf.Abs(v.y)>0.999f){continue;}
                    double longitude=Math.Atan2(v.z,v.x);
                    double latitude=Math.Asin(v.y);
                    double u=(longitude+Math.PI)/(2*Math.PI);
                    double du=Math.Abs(uv[i].x-u);du=Math.Min(du,Math.Abs(du-1));
                    Assert.That(du,Is.LessThan(1e-5),"u "+i);
                    Assert.That(uv[i].y,Is.EqualTo((latitude+Math.PI/2)/Math.PI).Within(1e-5),"v "+i);
                }
                // 経度0（+X）の赤道の点は u=0.5、東経90°（+Z）は u=0.75。
                // 64 分割の隣の列は x=0.5·cos(5.6°)≈0.4976 なので、しきい値は 0.4999 にして経度0の列だけを拾います。
                int prime=Array.FindIndex(vertices,v=>Mathf.Abs(v.y)<1e-6f&&v.x>0.4999f);
                Assert.That(uv[prime].x,Is.EqualTo(0.5f).Within(1e-5));
                int east=Array.FindIndex(vertices,v=>Mathf.Abs(v.y)<1e-6f&&v.z>0.4999f);
                Assert.That(uv[east].x,Is.EqualTo(0.75f).Within(1e-5));
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        /// <summary>環の上面は +Y、下面は −Y を表にし、u は内縁 0 → 外縁 1 であること。</summary>
        [Test]
        public void RingFacesPointAwayFromTheEquatorialPlane(){
            Mesh mesh=SolarSystemMeshBuilder.CreateRing(0.6,1.2,32,4,"TestRing");
            try{
                Vector3[] vertices=mesh.vertices;Vector3[] normals=mesh.normals;int[] triangles=mesh.triangles;Vector2[] uv=mesh.uv;
                for(int i=0;i<triangles.Length;i+=3){
                    Vector3 a=vertices[triangles[i]],b=vertices[triangles[i+1]],c=vertices[triangles[i+2]];
                    Vector3 face=Vector3.Cross(b-a,c-a);
                    Assert.That(Mathf.Sign(face.y),Is.EqualTo(Mathf.Sign(normals[triangles[i]].y)),"triangle "+i/3);
                }
                for(int i=0;i<vertices.Length;i++){
                    float radius=new Vector2(vertices[i].x,vertices[i].z).magnitude;
                    Assert.That(uv[i].x,Is.EqualTo((radius-0.6f)/0.6f).Within(1e-4));
                }
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        [Test]
        public void DiameterScaleUsesIauRadiiInMeshAxes(){
            Double3 radii=SolarSystemEphemeris.RadiiMeters(SolarBody.Saturn);
            Omni.Logical.Vector3 scale=SolarSystemBody.DiameterScale(SolarBody.Saturn);
            Assert.That(SolarSystemMath.Read(scale.X),Is.EqualTo(radii.X*2).Within(1e-3));
            Assert.That(SolarSystemMath.Read(scale.Y),Is.EqualTo(radii.Z*2).Within(1e-3),"Y は極半径");
            Assert.That(SolarSystemMath.Read(scale.Z),Is.EqualTo(radii.Y*2).Within(1e-3));
        }

        [Test]
        public void SolarSystemIsAnAllowListedProductDemoOutsideBuildSettings(){
            Assert.That(OmniProductDemo.SolarSystemScenePath,Is.EqualTo(SolarSystemSceneBuilder.ScenePath));
            Assert.That(UnityEditor.EditorBuildSettings.scenes.Any(s=>s.path==SolarSystemSceneBuilder.ScenePath),Is.False);
        }

        /// <summary>生成済みの Scene を読み取り専用で検査します（build の後に通ること）。</summary>
        [Test]
        public void GeneratedSceneValidates(){
            Assert.That(File.Exists(SolarSystemSceneBuilder.ScenePath),Is.True,"SolarSystem.unity がありません（Tools/Invoke-SolarSystem.ps1 build）。");
            string report=SolarSystemValidation.Run();
            TestContext.WriteLine(report);
            Assert.That(report,Does.StartWith("validation passed"));
        }
    }
}
