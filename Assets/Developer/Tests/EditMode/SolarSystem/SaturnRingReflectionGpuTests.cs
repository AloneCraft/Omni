using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Omni.SolarSystem.Exploration;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.SolarSystem.Tests
{
    /// <summary>所有RTで実Shaderの球面反射を比較する。VG選択・実OS入力・Playerの受入とは区別する。</summary>
    public sealed class SaturnRingReflectionGpuTests
    {
        [Serializable] private sealed class Data { public float[] positions, normals; public int[] indices; }
        [Serializable]private sealed class RockFluxMetrics{public float phase;public int samples;public double meshFlux,spriteFlux,farFlux,relativeDifference,farRelativeDifference;}
        private const int Size = 256;
        [Serializable]private sealed class FarFadeMetrics{public float viewCosine;public float[] coverage;public float full;}
        [TestCase(1f)][TestCase(.1f)][TestCase(.015f)]
        public void FarCoverageHandoffRemainsComplementaryAtGrazingAngles(float mu){
            var shader=ShaderUtil.CreateShaderAsset(@"Shader ""Hidden/SaturnFarFadeReference"" { SubShader { Pass { Cull Off HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
            #include ""Assets/Omni/Demos/Shared/Shaders/SaturnRingIce.hlsl""
            float _Mu,_Resolved;
            float4 vert(float4 p:POSITION):SV_POSITION{return TransformObjectToHClip(p.xyz);}
            float4 frag():SV_Target{return float4(OmniSaturnFarCoverage(.04,_Mu,_Resolved),0,0,1);}
            ENDHLSL } } }",true);
            var material=new Material(shader);var quad=Quad();var values=new float[5];
            try{
                material.SetFloat("_Mu",mu);
                for(int i=0;i<5;i++){material.SetFloat("_Resolved",i*.25f);values[i]=Draw(quad,material,0,null)[Size/2*Size+Size/2].r;}
                string folder="TestResults/SaturnRingDistance/FarCoverage";Directory.CreateDirectory(folder);
                File.WriteAllText(folder+"/"+mu.ToString(System.Globalization.CultureInfo.InvariantCulture)+".json",JsonUtility.ToJson(new FarFadeMetrics{viewCosine=mu,coverage=values,full=values[0]},true));
                CheckShader(shader);Assert.That(values[0],Is.GreaterThan(.01));
                for(int i=0;i<5;i++)Assert.That(values[i],Is.EqualTo(values[0]*(1-i*.25f)).Within(.0002),"Representation coverage must fade linearly even when the optical column is thick");
            }finally{UnityEngine.Object.DestroyImmediate(quad);UnityEngine.Object.DestroyImmediate(material);UnityEngine.Object.DestroyImmediate(shader);}
        }
        [Test]public void CpuGpuWindowHandoffKeepsFullParticleCoverage(){
            const string folder="TestResults/SaturnRingDistance/WindowHandoff";Directory.CreateDirectory(folder);SolarSaturnRingRenderer.EnsureParticleAtlas();
            var cpu=new Material(Resources.Load<Shader>("SolarSystem/SolarSaturnRingRock"));var gpu=new Material(Resources.Load<Shader>("SolarSystem/SaturnRingParticleField"));
            var buffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,16);buffer.SetData(new[]{new Vector4(-256,384,0,8)});
            var positions=new List<Vector3>();var grains=new List<Vector4>();var seeds=new List<Vector2>();var full=new List<Vector2>();var partial=new List<Vector2>();var indices=new List<int>();
            double projection=128/Math.Tan(30*Math.PI/180),end=SaturnRingParticleField.WindowEnd(projection);
            for(long x=6249984;x<6250016;x++)for(long z=24;z<56;z++)for(int slot=0;slot<2;slot++){
                var g=SaturnRingParticleField.GrainAt(x,z,slot);double dx=g.X-1e8,dy=g.Y-12,distance=Math.Sqrt(dx*dx+dy*dy+g.Z*g.Z);
                double r=g.Radius*Math.Sqrt(SaturnRingParticleField.BandDensity(Math.Sqrt(g.X*g.X+g.Z*g.Z))*SaturnRingAppearance.AreaFactor(g.Seed));
                float resolved=(float)SaturnRingParticleField.Smooth((2*r*projection/distance-.3)/1.2),window=(float)SaturnRingParticleField.Smooth((end-distance)/128);int first=positions.Count;
                positions.AddRange(new[]{new Vector3(-.5f,-.5f),new Vector3(.5f,-.5f),new Vector3(.5f,.5f),new Vector3(-.5f,.5f)});
                for(int k=0;k<4;k++){grains.Add(new Vector4((float)dx,(float)dy,(float)g.Z,(float)(r*2)));seeds.Add(new Vector2(g.Seed&65535,g.Seed>>16));full.Add(new Vector2(0,resolved));partial.Add(new Vector2(0,resolved*window));}
                indices.AddRange(new[]{first,first+2,first+1,first,first+3,first+2});
            }
            var mesh=new Mesh();mesh.SetVertices(positions);mesh.SetUVs(1,grains);mesh.SetUVs(2,full);mesh.SetUVs(3,seeds);mesh.SetTriangles(indices,0);
            try{
                Configure(cpu,Vector3.up,0);Configure(gpu,Vector3.up,0);cpu.SetFloat("_RingBatch",1);gpu.SetFloat("_RingBatch",2);
                gpu.SetBuffer("_RingFieldBlocks",buffer);gpu.SetVector("_RingFieldEye",new Vector4(1e8f,12,0,(float)projection));gpu.SetVector("_RingFieldWindow",new Vector4((float)(end-128),(float)end,0,0));
                var reference=CaptureField(mesh,cpu,false,folder+"/reference.png",0,Quaternion.identity);mesh.SetUVs(2,partial);
                var hybrid=CaptureField(mesh,cpu,false,folder+"/handoff.png",0,Quaternion.identity,gpu);double signal=0,error=0;
                for(int i=0;i<reference.Length;i++){double a=reference[i].r+reference[i].g+reference[i].b,b=hybrid[i].r+hybrid[i].g+hybrid[i].b;signal+=a;error+=Math.Abs(a-b);}
                File.WriteAllText(folder+"/metrics.json",JsonUtility.ToJson(new RockFluxMetrics{meshFlux=signal,spriteFlux=error,relativeDifference=error/Math.Max(.001,signal)},true));
                Assert.That(signal,Is.GreaterThan(10));Assert.That(error/signal,Is.LessThan(.04),"The CPU/GPU overlap must partition coverage, not reuse the same lower Bayer interval");
            }finally{buffer.Dispose();UnityEngine.Object.DestroyImmediate(mesh);UnityEngine.Object.DestroyImmediate(cpu);UnityEngine.Object.DestroyImmediate(gpu);}
        }
        [TestCase(0)][TestCase(70)][TestCase(160)]
        public void EightGeneratedRockShapesKeepAggregateSpriteFluxWithinFivePercent(float phase){
            string folder="TestResults/SaturnRingDistance/RockFlux-"+phase;Directory.CreateDirectory(folder);
            string source=File.ReadAllText("Assets/Omni/Demos/SolarSystem/Resources/SolarSystem/SaturnRingIceMesh.shader");
            var shader=ShaderUtil.CreateShaderAsset(source.Replace("Omni/SolarSystem/SaturnRingIceMesh","Hidden/SaturnActualRockFlux").Replace("#pragma vertex RingVgVertex","#pragma vertex MinorVertex"),true);
            var near=new Material(shader);var sprite=new Material(Resources.Load<Shader>("SolarSystem/SolarSaturnRingRock"));var meshes=new Mesh[8];var quad=Quad();
            var meanShader=ShaderUtil.CreateShaderAsset(MeanSource,true);var meanMaterial=new Material(meanShader);
            var counts=new int[8];double a=0,b=0,area=0;int samples=0;float oldTime=Shader.GetGlobalFloat("_SaturnRingSeconds"),oldDebug=Shader.GetGlobalFloat("_SaturnRingDebug");
            try{
                Shader.SetGlobalFloat("_SaturnRingSeconds",0);Shader.SetGlobalFloat("_SaturnRingDebug",0);Shader.SetGlobalFloat("_SaturnDetailStrength",1);
                Shader.SetGlobalTexture("_SaturnRockNormals",Resources.Load<Texture2DArray>("SolarSystem/SaturnRockNormals"));
                var light=new Vector3(Mathf.Sin(phase*Mathf.Deg2Rad),0,-Mathf.Cos(phase*Mathf.Deg2Rad));Configure(near,light,1);Configure(sprite,light,0);
                meanMaterial.SetVector("_Light",light);double farMean=Measure(Draw(quad,meanMaterial,0,null)).mean;
                for(int shape=0;shape<8;shape++){
                    var page=VirtualizedGeometry.VirtualGeometryPageCodec.Read(Resources.Load<TextAsset>("SolarSystem/SaturnRingIcePage"+(shape==0?"":shape.ToString())).bytes);
                    var triangles=new List<int>();var clusters=new HashSet<uint>();foreach(var node in page.Nodes)if(node.ChildCount==0)for(uint c=node.FirstCluster;c<node.FirstCluster+node.ClusterCount;c++)clusters.Add(c);
                    foreach(uint c in clusters){var cluster=page.Clusters[c];for(uint i=cluster.FirstIndex;i<cluster.FirstIndex+cluster.IndexCount;i++)triangles.Add((int)page.Indices[i]);}
                    meshes[shape]=new Mesh{vertices=page.Vertices.Select(v=>v.Position).ToArray(),normals=page.Vertices.Select(v=>v.Normal).ToArray(),triangles=triangles.ToArray()};meshes[shape].RecalculateBounds();
                }
                for(int i=0;i<512&&samples<256;i++){
                    uint seed=SaturnRingParticleField.GrainAt(6000000+(i/2)%16,(i/2)/16,i%2).Seed;int shape=(int)(seed%8);if(counts[shape]>=32)continue;counts[shape]++;samples++;
                    var limbs=new Vector4(seed&65535,seed>>16,0,0);near.SetVector("_RingSeed",limbs);sprite.SetVector("_RingSeed",limbs);
                    var rotation=Matrix4x4.Rotate(SaturnRingAppearance.Rotation(seed,0));
                    for(int row=0;row<3;row++)near.SetVector("_RingBasisRow"+row,rotation.GetRow(row));
                    var mesh=Draw(meshes[shape],near,0,counts[shape]==1?folder+"/shape-"+shape+".png":null,rotation);
                    var pixels=Draw(quad,sprite,0,null,Matrix4x4.Scale(Vector3.one*Mathf.Sqrt(SaturnRingAppearance.AreaFactor(seed))));
                    a+=mesh.Sum(p=>(double)(p.r+p.g+p.b)/3);b+=pixels.Sum(p=>(double)(p.r+p.g+p.b)/3);
                    area+=SaturnRingAppearance.AreaFactor(seed);
                }
                Assert.That(samples,Is.EqualTo(256));double error=Math.Abs(a-b)/Math.Max(.001,a);
                double projection=.5*Size/Math.Tan(2*Math.PI/180),farFlux=area*Math.PI*.25*projection*projection/(30*30-.25)*farMean,farError=Math.Abs(a-farFlux)/Math.Max(.001,a);
                File.WriteAllText(folder+"/metrics.json",JsonUtility.ToJson(new RockFluxMetrics{phase=phase,samples=samples,meshFlux=a,spriteFlux=b,farFlux=farFlux,relativeDifference=error,farRelativeDifference=farError},true));
                Assert.That(a,Is.GreaterThan(1));Assert.That(error,Is.LessThan(.05),"Actual authored rock geometry versus area-matched sprite aggregate");
                Assert.That(farError,Is.LessThan(.05),"Generated rock area and isotropic scattering statistics versus actual rock flux");
            }finally{foreach(var mesh in meshes)if(mesh!=null)UnityEngine.Object.DestroyImmediate(mesh);UnityEngine.Object.DestroyImmediate(quad);UnityEngine.Object.DestroyImmediate(near);UnityEngine.Object.DestroyImmediate(sprite);UnityEngine.Object.DestroyImmediate(shader);UnityEngine.Object.DestroyImmediate(meanMaterial);UnityEngine.Object.DestroyImmediate(meanShader);Shader.SetGlobalFloat("_SaturnRingSeconds",oldTime);Shader.SetGlobalFloat("_SaturnRingDebug",oldDebug);}
        }
        [Test]
        public void FarSheetCompilesAndItsGpuMipRetainsTheSameParticleCrossSection()
        {
            SolarSaturnRingRenderer.EnsureParticleAtlas();
            var texture=Shader.GetGlobalTexture("_SaturnRingParticleAtlas") as Texture2D;Assert.That(texture,Is.Not.Null);
            var request=AsyncGPUReadback.Request(texture,texture.mipmapCount-1);request.WaitForCompletion();Assert.That(request.hasError,Is.False);
            var values=request.GetData<ushort>();Assert.That(values.Length,Is.EqualTo(2));
            Assert.That(Mathf.HalfToFloat(values[0]),Is.EqualTo(SaturnRingParticleField.MeanOpticalDepth).Within(.003));
            var shader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Omni/Demos/SolarSystem/Shaders/SolarRing.shader");var material=new Material(shader);
            try { for(int pass=0;pass<material.passCount;pass++)ShaderUtil.CompilePass(material,pass,true);CheckShader(shader); }
            finally { UnityEngine.Object.DestroyImmediate(material); }
        }
        [TestCase(12,18,0)][TestCase(-12,-18,0)][TestCase(0,0,0)][TestCase(12,18,35)]
        public void CpuAndGpuBillboardFieldsKeepTheSameParticlePixels(float height,float pitch,float tilt)
        {
            string folder="TestResults/SaturnRingDistance/FieldParity-"+height+"-"+tilt;Directory.CreateDirectory(folder);
            var cpu=new Material(Resources.Load<Shader>("SolarSystem/SolarSaturnRingRock"));
            var gpu=new Material(Resources.Load<Shader>("SolarSystem/SaturnRingParticleField"));
            var buffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,16);buffer.SetData(new[]{new Vector4(-256,-256,0,0)});
            var seeds=new List<Vector2>();var positions=new List<Vector3>();var grains=new List<Vector4>();var coverage=new List<Vector2>();var indices=new List<int>();
            float projection=128/Mathf.Tan(30*Mathf.Deg2Rad);
            for(long x=6249984;x<6250016;x++)for(long z=-16;z<16;z++)for(int slot=0;slot<2;slot++)
            {
                var grain=SaturnRingParticleField.GrainAt(x,z,slot);double dx=grain.X-1e8,dy=grain.Y-height,dz=grain.Z;
                double radius=grain.Radius*Math.Sqrt(SaturnRingParticleField.BandDensity(Math.Sqrt(grain.X*grain.X+grain.Z*grain.Z))*SaturnRingAppearance.AreaFactor(grain.Seed));
                float resolved=1-SaturnRingParticleField.Weights(2*radius*projection/Math.Sqrt(dx*dx+dy*dy+dz*dz),0).z;
                int first=positions.Count;positions.AddRange(new[]{new Vector3(-.5f,-.5f),new Vector3(.5f,-.5f),new Vector3(.5f,.5f),new Vector3(-.5f,.5f)});
                for(int i=0;i<4;i++){seeds.Add(new Vector2(grain.Seed&65535u,grain.Seed>>16));grains.Add(new Vector4((float)dx,(float)dy,(float)dz,(float)(radius*2)));coverage.Add(new Vector2(0,resolved));}
                indices.AddRange(new[]{first,first+2,first+1,first,first+3,first+2});
            }
            var mesh=new Mesh();mesh.SetVertices(positions);mesh.SetUVs(1,grains);mesh.SetUVs(2,coverage);mesh.SetUVs(3,seeds);mesh.SetTriangles(indices,0);
            try
            {
                var rotation=Quaternion.Euler(0,0,tilt);var basis=Matrix4x4.Rotate(rotation);
                foreach(var material in new[]{cpu,gpu}){Configure(material,rotation*Vector3.up,0);material.SetFloat("_RingBatch",1);for(int row=0;row<3;row++)material.SetVector("_RingBasisRow"+row,basis.GetRow(row));}
                gpu.SetBuffer("_RingFieldBlocks",buffer);gpu.SetVector("_RingFieldEye",new Vector4(1e8f,height,0,projection));gpu.SetVector("_RingFieldWindow",new Vector4(-128,0,0,0));
                var a=CaptureField(mesh,cpu,false,folder+"/cpu.png",pitch,rotation);var b=CaptureField(mesh,gpu,true,folder+"/gpu.png",pitch,rotation);CheckShader(cpu.shader);CheckShader(gpu.shader);
                int countA=0,countB=0;double error=0,signal=0;
                for(int i=0;i<a.Length;i++){float av=a[i].r+a[i].g+a[i].b,bv=b[i].r+b[i].g+b[i].b;if(av>.001)countA++;if(bv>.001)countB++;error+=Math.Abs(av-bv);signal+=av;}
                File.WriteAllText(folder+"/metrics.json",JsonUtility.ToJson(new Metrics { meshPixels=countA,spritePixels=countB,meshMean=signal/a.Length,spriteMean=error/Math.Max(1,signal) },true));
                Assert.That(countA,Is.GreaterThan(1000));Assert.That(countB,Is.GreaterThan(1000));
                Assert.That(error/Math.Max(1,signal),Is.LessThan(.04),"CPU/GPU field positions, density, shading and coverage must agree");
            }
            finally { buffer.Dispose();UnityEngine.Object.DestroyImmediate(mesh);UnityEngine.Object.DestroyImmediate(cpu);UnityEngine.Object.DestroyImmediate(gpu); }
        }
        private static Color[] CaptureField(Mesh mesh,Material material,bool procedural,string path,float pitch,Quaternion rotation,Material overlay=null)
        {
            var rt=new RenderTexture(Size,Size,24,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);rt.Create();
            var image=new Texture2D(Size,Size,TextureFormat.RGBAFloat,false,true);var cmd=new CommandBuffer();var previous=RenderTexture.active;var oldEye=Shader.GetGlobalVector("_WorldSpaceCameraPos");
            try{
                cmd.SetRenderTarget(rt);cmd.ClearRenderTarget(true,true,Color.black);
                var view=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.Rotate(Quaternion.Inverse(Quaternion.Euler(pitch,0,0)))*Matrix4x4.Rotate(Quaternion.Inverse(rotation));
                cmd.SetViewProjectionMatrices(view,GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(60,1,.01f,20000),true));cmd.SetGlobalVector("_WorldSpaceCameraPos",Vector4.zero);cmd.SetInvertCulling(SystemInfo.graphicsUVStartsAtTop);
                if(procedural)cmd.DrawProcedural(Matrix4x4.Rotate(rotation),material,0,MeshTopology.Triangles,32*32*2*6,1);else cmd.DrawMesh(mesh,Matrix4x4.Rotate(rotation),material,0,0);
                if(overlay!=null)cmd.DrawProcedural(Matrix4x4.Rotate(rotation),overlay,0,MeshTopology.Triangles,32*32*2*6,1);
                Graphics.ExecuteCommandBuffer(cmd);RenderTexture.active=rt;image.ReadPixels(new Rect(0,0,Size,Size),0,0);image.Apply();File.WriteAllBytes(path,image.EncodeToPNG());return image.GetPixels();
            }finally{Shader.SetGlobalVector("_WorldSpaceCameraPos",oldEye);RenderTexture.active=previous;cmd.Release();rt.Release();UnityEngine.Object.DestroyImmediate(rt);UnityEngine.Object.DestroyImmediate(image);}
        }
        [TestCase(0)] [TestCase(70)] [TestCase(160)]
        public void MeshAnd2DGrainsMatchTheIntegratedSphereReflection(float phase)
        {
            string folder = "TestResults/SaturnRingDistance/Gpu-" + phase;
            Directory.CreateDirectory(folder);
            var source = File.ReadAllText("Assets/Omni/Demos/SolarSystem/Resources/SolarSystem/SaturnRingIceMesh.shader");
            // 実meshの材質を使い、頂点入力だけを通常meshへ差し替えた対照。VGの選択試験ではない。
            var shader = ShaderUtil.CreateShaderAsset(source.Replace("Omni/SolarSystem/SaturnRingIceMesh", "Hidden/SaturnMeshReflectionReference").Replace("#pragma vertex RingVgVertex", "#pragma vertex MinorVertex"), true);
            var meanShader = ShaderUtil.CreateShaderAsset(MeanSource, true);
            var mediumShader = Resources.Load<Shader>("SolarSystem/SolarSaturnRingRock");
            var meshMaterial = new Material(shader); var mediumMaterial = new Material(mediumShader); var meanMaterial = new Material(meanShader);
            Mesh sphere = null, quad = null;
            try
            {
                Assert.That(mediumShader, Is.Not.Null);
                sphere = Sphere(); quad = Quad();
                Vector3 light = new Vector3(Mathf.Sin(phase * Mathf.Deg2Rad), 0, -Mathf.Cos(phase * Mathf.Deg2Rad));
                Configure(meshMaterial, light, 1); Configure(mediumMaterial, light, 0); meanMaterial.SetVector("_Light", light);
                var near = Draw(sphere, meshMaterial, 0, folder + "/mesh.png");
                var middle = Draw(quad, mediumMaterial, 0, folder + "/2d.png");
                var mean = Draw(quad, meanMaterial, 0, folder + "/mean.png");
                CheckShader(shader); CheckShader(mediumShader); CheckShader(meanShader);
                var a = Measure(near); var b = Measure(middle); var c = Measure(mean);
                File.WriteAllText(folder + "/metrics.json", JsonUtility.ToJson(new Metrics { meshPixels = a.count, spritePixels = b.count, meshMean = a.mean, spriteMean = b.mean, integratedMean = c.mean }, true));
                Assert.That(a.count, Is.GreaterThan(1500), "Target mesh pixels required; background agreement is invalid");
                Assert.That(b.count, Is.GreaterThan(1500));
                Assert.That(Math.Abs(a.count - b.count) / (double)b.count, Is.LessThan(.04), "Silhouette/position continuity");
                Assert.That(Math.Abs(a.mean - b.mean) / Math.Max(.001, a.mean), Is.LessThan(.06), "Mesh to sprite energy continuity");
                Assert.That(Math.Abs(b.mean - c.mean) / Math.Max(.001, b.mean), Is.LessThan(.04), "Sprite to far sphere-distribution energy continuity");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sphere); UnityEngine.Object.DestroyImmediate(quad);
                UnityEngine.Object.DestroyImmediate(meshMaterial); UnityEngine.Object.DestroyImmediate(mediumMaterial); UnityEngine.Object.DestroyImmediate(meanMaterial);
                UnityEngine.Object.DestroyImmediate(shader); UnityEngine.Object.DestroyImmediate(meanShader);
            }
        }
        [Serializable] private sealed class Metrics { public int meshPixels, spritePixels; public double meshMean, spriteMean, integratedMean; }
        private static (int count, double mean) Measure(Color[] pixels)
        {
            int count = 0; double sum = 0;
            foreach (var pixel in pixels) { double value = (pixel.r + pixel.g + pixel.b) / 3; if (value > .0001) { count++; sum += value; } }
            return (count, sum / Math.Max(1, count));
        }
        private static void Configure(Material material, Vector3 light, float near)
        {
            material.SetFloat("_RadialGlobal_Mode", -1); material.SetFloat("_RadialGlobal_UseRadialTransform", 0);
            material.SetVector("_MinorSun", new Vector4(light.x, light.y, light.z, 1)); material.SetFloat("_MinorAlbedo", .6f);
            material.SetFloat("_MinorSunAngle", .01f); material.SetVectorArray("_MinorOccluders", new Vector4[4]);
            material.SetVector("_RingBasisRow0", new Vector4(1, 0, 0)); material.SetVector("_RingBasisRow1", new Vector4(0, 1, 0)); material.SetVector("_RingBasisRow2", new Vector4(0, 0, 1));
            material.SetFloat("_RingNearCoverage", near); material.SetFloat("_RingResolvedCoverage", 1);
        }
        private static Color[] Draw(Mesh mesh, Material material, int pass, string path,Matrix4x4? transform=null)
        {
            var rt = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var image = new Texture2D(Size, Size, TextureFormat.RGBAFloat, false, true); var cmd = new CommandBuffer();
            RenderTexture saved = RenderTexture.active;
            Vector4 savedEye = Shader.GetGlobalVector("_WorldSpaceCameraPos");
            try
            {
                rt.Create(); cmd.SetRenderTarget(rt); cmd.ClearRenderTarget(true, true, Color.black);
                Matrix4x4 view = Matrix4x4.Scale(new Vector3(1, 1, -1)) * Matrix4x4.Translate(new Vector3(0, 0, 30));
                cmd.SetViewProjectionMatrices(view, GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(4, 1, .01f, 100), true));
                // RT用GPU投影のY反転は、直接CommandBufferで描く対照でもURPと同じ巻き順補正が必要。
                cmd.SetInvertCulling(SystemInfo.graphicsUVStartsAtTop);
                cmd.SetGlobalVector("_WorldSpaceCameraPos", new Vector4(0, 0, -30, 1));
                cmd.DrawMesh(mesh, transform??Matrix4x4.identity, material, 0, pass); Graphics.ExecuteCommandBuffer(cmd);
                RenderTexture.active = rt; image.ReadPixels(new Rect(0, 0, Size, Size), 0, 0); image.Apply();
                var values = image.GetPixels(); if(path!=null)File.WriteAllBytes(path, image.EncodeToPNG()); return values;
            }
            finally { Shader.SetGlobalVector("_WorldSpaceCameraPos", savedEye); RenderTexture.active = saved; cmd.Release(); rt.Release(); UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(image); }
        }
        private static void CheckShader(Shader shader)
        { Assert.That(ShaderUtil.ShaderHasError(shader), Is.False, string.Join("\n", ShaderUtil.GetShaderMessages(shader).Select(m => m.message))); }
        private static Mesh Sphere()
        {
            var data = JsonUtility.FromJson<Data>(File.ReadAllText("Assets/Developer/Prototypes/VirtualGeometry/Tests/Mesh/Fixtures/SharedIceCandidate.json"));
            var vertices = new Vector3[data.positions.Length / 3]; var normals = new Vector3[vertices.Length];
            for (int i = 0; i < vertices.Length; i++) { normals[i] = new Vector3(data.positions[i * 3], data.positions[i * 3 + 1], data.positions[i * 3 + 2]).normalized; vertices[i] = normals[i] * .5f; }
            var mesh = new Mesh { vertices = vertices, normals = normals, triangles = data.indices }; mesh.RecalculateBounds(); return mesh;
        }
        private static Mesh Quad()
        { var mesh = new Mesh { vertices = new[] { new Vector3(-.5f, -.5f), new Vector3(.5f, -.5f), new Vector3(.5f, .5f), new Vector3(-.5f, .5f) }, triangles = new[] { 0, 2, 1, 0, 3, 2 } }; mesh.RecalculateBounds(); return mesh; }
        private const string MeanSource = @"Shader ""Hidden/SaturnMeanReflectionReference"" { SubShader { Pass { Cull Off HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
            #include ""Assets/Omni/Demos/Shared/Shaders/SaturnRingIce.hlsl""
            float4 _Light;
            float4 vert(float4 p:POSITION):SV_POSITION{return TransformObjectToHClip(p.xyz);}
            half4 frag():SV_Target{return half4(OmniSaturnRingSphereMean(normalize(_Light.xyz),float3(0,0,-1))*.6,1);}
            ENDHLSL } } }";
    }
}
