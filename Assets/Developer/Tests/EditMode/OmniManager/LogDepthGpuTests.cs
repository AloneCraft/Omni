using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>実GPUで最前面と背後の層、粗い交差面のピクセル深度を検証します。</summary>
    public sealed class LogDepthGpuTests
    {
        // The source is exactly Mimas face 5343 and the recorded diagnostic camera basis.
        // CommandBuffer/RT are owned in memory; no SceneView, focus, host input, or scene mutation.
        private static Vector3[] MimasCrossingPositions()
        {
            Assert.That(SystemInfo.graphicsDeviceType,Is.Not.EqualTo(GraphicsDeviceType.Null));
            Omni.Logical.SceneViewRenderContext unavailable=default;
            var notReady=Omni.Editor.Overlay.OmniSelfCenteredRadialGpuPicker.TryPickDetailed(null,in unavailable,new Vector2(float.NaN,0));
            Assert.That(notReady.Status,Is.EqualTo(Omni.Editor.Overlay.OmniSelfCenteredRadialGpuPicker.PickStatus.NotReady),"Unavailable is not an empty-pixel Miss");
            Mesh source=AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Omni/Demos/SolarSystem/Meshes/Mimas.asset");
            Assert.That(source,Is.Not.Null);var vertices=source.vertices;var triangles=source.triangles;
            const int face=5343;Assert.That(triangles.Length,Is.GreaterThan(face*3+2));
            double[] eye={-33537.04177758054,147567.47746868336,124558.41857810004};
            double[] right={.19574490850487503,.6581368794212075,-.7270074136575824};
            double[] up={.006172773371286078,.7405073299793387,.6720199490249953};
            double[] forward={.9806353808822166,-.13603213092960803,.14088800442875413};
            double[] scale={415600,381200,393400};var p=new Vector3[3];
            for(int i=0;i<3;i++){
                var v=vertices[triangles[face*3+i]];double x=v.x*scale[0]-eye[0],y=v.y*scale[1]-eye[1],z=v.z*scale[2]-eye[2];
                p[i]=new Vector3((float)(x*right[0]+y*right[1]+z*right[2]),(float)(x*up[0]+y*up[1]+z*up[2]),(float)(x*forward[0]+y*forward[1]+z*forward[2]));
            }
            Assert.That(p[0].z,Is.LessThan(0));Assert.That(p[1].z,Is.GreaterThan(0));Assert.That(p[2].z,Is.GreaterThan(0));
            return p;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RealMimasCrossing_OptInKeepsTargetAndTrueNearFarClip(bool depth32)
        {
            Vector3[] p=MimasCrossingPositions();
            Color32? firstId=null;
            // 実ShaderのForwardとprepassを別々にコンパイルし、Forced primingのEqualで比較する。
            var visible = RenderMimasPicking(p, false, true, .3f, 1000, visible: true,depth32:depth32);
            int covered = 0;
            foreach (var pixel in visible) if (pixel.r + pixel.g + pixel.b > 100) covered++;
            Assert.That(covered, Is.GreaterThan(1000), "actual Forward target coverage");
            foreach (string prepass in new[] { "DepthOnly", "DepthNormals" })
            {
                var primed = RenderMimasPicking(p, false, true, .3f, 1000, prepass, true,depth32:depth32);
                Assert.That(CountColorDifference(visible, primed), Is.Zero, prepass + " -> Forward Equal holes");
            }
            foreach(bool generic in new[]{false,true}){
                var off=RenderMimasPicking(p,generic,false,.3f,1000,depth32:depth32);
                var on=RenderMimasPicking(p,generic,true,.3f,1000,depth32:depth32);
                int center=45*160+80,empty=85*160+80;
                Assert.That(off[center].r,Is.LessThan(16),"original raster clip drops target at center");
                Assert.That(on[center].r,Is.GreaterThan(200),"opt-in picking target ID");
                if(firstId.HasValue)Assert.That(on[center],Is.EqualTo(firstId.Value),"same target ID for material and generic picker shaders");else firstId=on[center];
                Assert.That(on[empty].r,Is.LessThan(16),"empty ray remains a miss");
                foreach(float distance in new[]{.001f,100f}){
                    var outside=new[]{new Vector3(-1,-1,distance),new Vector3(0,1,distance),new Vector3(1,-1,distance)};
                    var clipped=RenderMimasPicking(outside,generic,true,.3f,4f,depth32:depth32);
                    Assert.That(clipped[center].r,Is.LessThan(16),"true near/far clipping");
                }
            }
        }
        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)]
        [TestCase(4)] [TestCase(5)] [TestCase(6)] [TestCase(7)]
        public void UnifiedDepth_RejectsInvalidHomogeneousOrProjectedValues(int mode)
        {
            var screen=new[]{new Vector3(-1,-1,0),new Vector3(-1,3,0),new Vector3(3,-1,0)};
            var pixels=RenderMimasPicking(screen,false,true,.3f,1000,probeMode:mode);
            int covered=CountVisible(pixels);
            Assert.That(covered,mode==0?Is.GreaterThan(1000):Is.EqualTo(0),"valid control / zero, negative, NaN and Infinity must be rejected");
        }

        [TestCase(false)] [TestCase(true)]
        public void ScaledPlane_VisibleAndPickingShareTrueClipIncludingFlatDebug(bool depth32)
        {
            var plane=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Developer/Prototypes/VirtualGeometry/Shaders/RadialScaledPlane.shader");
            Vector3[] p=MimasCrossingPositions();
            var visible=RenderMimasPicking(p,false,true,.3f,1000,visible:true,depth32:depth32,shaderOverride:plane);
            Assert.That(CountVisible(visible),Is.GreaterThan(1000));
            var generic=RenderMimasPicking(p,true,true,.3f,1000,depth32:depth32);
            foreach(string pass in new[]{"ScenePickingPass","SceneSelectionPass"})
            {
                var picked=RenderMimasPicking(p,false,true,.3f,1000,depth32:depth32,shaderOverride:plane,pickingPass:pass);
                for(int i=0;i<visible.Length;i++)
                {
                    bool covered=visible[i].r+visible[i].g+visible[i].b>100;
                    Assert.That(picked[i].r+picked[i].g+picked[i].b>100,Is.EqualTo(covered),pass+" pixel "+i);
                    Assert.That(generic[i].r+generic[i].g+generic[i].b>100,Is.EqualTo(covered),"generic pixel "+i);
                }
            }
            foreach(float z in new[]{.001f,100f})
            {
                var outside=new[]{new Vector3(-1,-1,z),new Vector3(0,1,z),new Vector3(1,-1,z)};
                var clipped=RenderMimasPicking(outside,false,true,.3f,4,visible:true,depth32:depth32,shaderOverride:plane);
                Assert.That(CountVisible(clipped),Is.Zero,"flat debug must also clip true near/far");
                var ordinary=RenderMimasPicking(outside,false,false,.3f,4,visible:true,depth32:depth32,shaderOverride:plane);
                Assert.That(CountVisible(ordinary),Is.Zero,"opt-out must restore ordinary raster near/far clipping");
            }
        }

        private static Color32[] RenderMimasPicking(Vector3[] positions,bool generic,bool optIn,float near,float far,string depthPass=null,bool visible=false,int probeMode=-1,bool depth32=false,Shader shaderOverride=null,string pickingPass=null)
        {
            Shader shader=shaderOverride!=null?shaderOverride:Shader.Find(probeMode>=0?"Hidden/Omni/Tests/RadialDepthContract":generic?"Hidden/Omni/RadialGpuPicker":"Omni/SolarSystem/SolarBodyLit");
            Assert.That(shader,Is.Not.Null);Assert.That(ShaderUtil.ShaderHasError(shader),Is.False);
            var material=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
            Shader temporaryShader=null;
            Material prepassMaterial=null;
            if (depthPass != null)
            {
                string path=AssetDatabase.GetAssetPath(shader);
                string source=OmniShaderIncludePaths.AbsolutizeRelativeIncludes(File.ReadAllText(path),path)
                    .Replace("Shader \"Omni/SolarSystem/SolarBodyLit\"","Shader \"Hidden/Omni/DepthTest/SolarEqual\"")
                    .Replace("ZTest LEqual", "ZTest Equal").Replace("ZWrite On", "ZWrite Off");
                temporaryShader=ShaderUtil.CreateShaderAsset(source);
                prepassMaterial=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
                Object.DestroyImmediate(material);
                material=new Material(temporaryShader){hideFlags=HideFlags.HideAndDontSave};
            }
            var mesh=new Mesh{hideFlags=HideFlags.HideAndDontSave};mesh.vertices=positions;mesh.triangles=new[]{0,1,2};
            var target=new RenderTexture(160,90,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            if(depth32)target.depthStencilFormat=UnityEngine.Experimental.Rendering.GraphicsFormat.D32_SFloat;
            var readback=new Texture2D(160,90,TextureFormat.RGBA32,false,true);var command=new CommandBuffer();
            var previous=RenderTexture.active;bool previousAsync=ShaderUtil.allowAsyncCompilation;int oldDiagnostic=Shader.GetGlobalInt("_OmniRadialDiagnosticEnabled");var oldOrtho=Shader.GetGlobalVector("unity_OrthoParams");var oldId=Shader.GetGlobalVector("_SelectionID");
            var oldV=Shader.GetGlobalMatrix("unity_MatrixV");var oldP=Shader.GetGlobalMatrix("glstate_matrix_projection");var oldVP=Shader.GetGlobalMatrix("unity_MatrixVP");
            try{
                ShaderUtil.allowAsyncCompilation=false;
                target.Create();
                if(depth32)Assert.That(target.depthStencilFormat,Is.EqualTo(UnityEngine.Experimental.Rendering.GraphicsFormat.D32_SFloat));
                Matrix4x4 projection=Matrix4x4.Perspective(50,160f/90f,near,far),gpu=GL.GetGPUProjectionMatrix(projection,true),view=Matrix4x4.Scale(new Vector3(1,1,-1));
                command.SetRenderTarget(target);command.SetViewport(new Rect(0,0,160,90));command.SetViewProjectionMatrices(view,projection);
                command.SetGlobalMatrix("unity_MatrixV",view);command.SetGlobalMatrix("glstate_matrix_projection",gpu);command.SetGlobalMatrix("unity_MatrixVP",gpu*view);
                command.SetGlobalInt("_OmniRadialDiagnosticEnabled",0);command.SetGlobalVector("unity_OrthoParams",Vector4.zero);command.SetGlobalVector("_SelectionID",Vector4.one);command.ClearRenderTarget(true,true,Color.black,1);
                var block=new MaterialPropertyBlock();block.SetVector("_SelectionID",Vector4.one);block.SetFloat("_OmniRadialConservativeDepth",optIn?1:0);
                var probeProjection=gpu;
                if(probeMode==5)probeProjection.SetRow(3,Vector4.zero);
                if(probeMode==6)probeProjection.m33=float.PositiveInfinity;
                if(probeMode==7)probeProjection.m22=float.NaN;
                block.SetMatrix("_ProbeProjection",probeProjection);block.SetFloat("_ProbeMode",probeMode);
                block.SetMatrix("_OmniPickerProjection",gpu);block.SetMatrix("_OmniPickerViewProjection",gpu*view);
                block.SetFloat("_RadialGlobal_UseRadialTransform",1);block.SetFloat("_RadialGlobal_Mode",0);block.SetFloat("_RadialGlobal_RadialScale",1);block.SetFloat("_RadialGlobal_Log2ViewScale",Mathf.Log(10,2));
                block.SetVector("_RadialGlobal_RadialTransformRelative",Vector4.zero);block.SetVector("_RadialGlobal_RadialTransformExponents",Vector4.zero);
                block.SetVector("_RadialGlobal_RadialTransformBasisRow0",new Vector4(1,0,0,0));block.SetVector("_RadialGlobal_RadialTransformBasisRow1",new Vector4(0,1,0,0));block.SetVector("_RadialGlobal_RadialTransformBasisRow2",new Vector4(0,0,1,0));
                block.SetFloat("_RadialGlobal_UseRigidAnchor",0);block.SetVector("_RadialGlobal_EyeRelative",Vector4.zero);block.SetFloat("_RadialGlobal_EyeRelativeExponent",0);
                block.SetVector("_RadialGlobal_ViewRow0",new Vector4(1,0,0,0));block.SetVector("_RadialGlobal_ViewRow1",new Vector4(0,1,0,0));block.SetVector("_RadialGlobal_ViewRow2",new Vector4(0,0,-1,0));
                material.SetInt("_OmniPickerCull",0);material.SetInt("_OmniPickerZTest",(int)CompareFunction.LessEqual);
                if(visible)
                {
                    mesh.normals=new[]{Vector3.back,Vector3.back,Vector3.back};
                    mesh.uv=new[]{Vector2.zero,Vector2.zero,Vector2.zero};
                    material.SetColor("_BaseColor",Color.white);
                    material.SetColor("_EmissionColor",Color.white);
                    material.SetVector("_SolarBody",new Vector4(0,1,0,0));
                    if(material.HasProperty("_FlatColor")){material.SetFloat("_FlatColor",1);material.SetColor("_FlatTint",Color.white);}
                }
                int pass=generic||probeMode>=0?0:material.FindPass(pickingPass??(visible?"ForwardLit":"ScenePickingPass"));Assert.That(pass,Is.GreaterThanOrEqualTo(0));
                if(prepassMaterial!=null)
                {
                    command.DrawMesh(mesh,Matrix4x4.identity,prepassMaterial,0,prepassMaterial.FindPass(depthPass),block);
                    command.ClearRenderTarget(false,true,Color.black);
                }
                command.DrawMesh(mesh,Matrix4x4.identity,material,0,pass,block);Graphics.ExecuteCommandBuffer(command);RenderTexture.active=target;
                readback.ReadPixels(new Rect(0,0,160,90),0,0);readback.Apply();
                string evidence="TestResults/RadialDepthUnification/20261030-core/after";
                Directory.CreateDirectory(evidence);
                File.WriteAllBytes(Path.Combine(evidence,$"mimas-{(generic?"generic":shaderOverride!=null?"plane":"solar")}-{optIn}-{near}-{far}-{depthPass}-{visible}-{pickingPass}-depth32-{depth32}-{probeMode}.png"),readback.EncodeToPNG());
                return readback.GetPixels32();
            }finally{
                ShaderUtil.allowAsyncCompilation=previousAsync;Shader.SetGlobalInt("_OmniRadialDiagnosticEnabled",oldDiagnostic);Shader.SetGlobalVector("unity_OrthoParams",oldOrtho);Shader.SetGlobalVector("_SelectionID",oldId);Shader.SetGlobalMatrix("unity_MatrixV",oldV);Shader.SetGlobalMatrix("glstate_matrix_projection",oldP);Shader.SetGlobalMatrix("unity_MatrixVP",oldVP);
                RenderTexture.active=previous;command.Dispose();target.Release();Object.DestroyImmediate(target);Object.DestroyImmediate(readback);Object.DestroyImmediate(material);Object.DestroyImmediate(mesh);
                if(prepassMaterial!=null)Object.DestroyImmediate(prepassMaterial);
                if(temporaryShader!=null)Object.DestroyImmediate(temporaryShader);
            }
        }

        private enum DiagnosticRenderState
        {
            Normal,
            ZTestAlways,
            CullOff,
            DepthPrimingLessEqual,
        }
        [TestCase(false,false,false)] [TestCase(false,false,true)]
        [TestCase(true,false,false)] [TestCase(true,false,true)]
        [TestCase(true,true,false)] [TestCase(true,true,true)]
        public void GpuDepth_FrontThenHiddenLayersAreIndependentOfDrawOrder(bool radial,bool ortho,bool reverse)
        {
            for(int excluded=0;excluded<3;excluded++)
            {
                var pixels=Render(radial,ortho,reverse,excluded,false);
                Color32 value=pixels[64*128+64];
                Assert.That(Channel(value,excluded),Is.GreaterThan(240),$"radial={radial}, ortho={ortho}, reverse={reverse}, layer={excluded}, actual={value}");
                for(int channel=0;channel<3;channel++) if(channel!=excluded)
                    Assert.That(Channel(value,channel),Is.LessThan(5));
            }
        }
        [TestCase(10f), TestCase(100f), TestCase(1000f), TestCase(10000f), TestCase(50000f)]
        public void GpuDepth_CloseParallelFaces_NearDrawnLastNeverLoses(float distance)
        {
            // Reversed-Z で同値のときにも手前の面が残る順で描き、厳密な逆転だけを検出する。
            string path = RadialTestShaders.Path("Shaders/Lit.shader");
            var pixels = Render(true, false, true, 0, false, true, shaderPath: path,
                depth32: true, depthOverride: distance, extent: distance * 0.8f,
                layerCount: 2, layerSeparation: distance * 1e-6f);
            int covered = 0, reversed = 0;
            for (int y = 16; y < 112; y++)
            for (int x = 16; x < 112; x++)
            {
                Color32 pixel = pixels[y * 128 + x];
                if (pixel.r > 240 || pixel.g > 240) covered++;
                if (pixel.g > pixel.r) reversed++;
            }
            Assert.That(covered, Is.EqualTo(96 * 96));
            Assert.That(reversed, Is.Zero);
        }
        [TestCase(false)] [TestCase(true)]
        public void GpuDepth_CoarseCrossingFacesSwitchFrontAtTheirIntersection(bool reverse)
        {
            var pixels=Render(true,false,reverse,0,true);
            Assert.That(pixels[64*128+48].b,Is.GreaterThan(240),"left crossing face");
            Assert.That(pixels[64*128+80].r,Is.GreaterThan(240),"right crossing face");
        }
        [TestCase(false)] [TestCase(true)]
        public void GpuDepth_StraddlingEyeWithEncodedExponentMatchesUnencodedPacket(bool reverse)
        {
            string path = RadialTestShaders.Path("Shaders/Lit.shader");
            // 中心を0.5m前に置き、yaw ±35°の頂点は視点面をまたぐが、near clipの前に
            // 十分な安定領域を残す。指数4のpacketは指数0と同じ物理姿勢を表す。
            var unencoded = Render(true, false, reverse, 0, true, true, 0, path,
                null, false, true, null, false, false, 0, 0.5f);
            var encoded = Render(true, false, reverse, 0, true, true, 0, path,
                null, false, true, null, false, false, 4, 0.5f);
            AssertStableFrontColorsMatch(unencoded, encoded, 128, 128);
        }

        [TestCase(false)] [TestCase(true)]
        public void GpuDepth_StraddlingEyeAtMoonViewScaleMatchesUnencodedPacket(bool reverse)
        {
            string path = RadialTestShaders.Path("Shaders/Lit.shader");
            // 月面の大きなView Scaleでも、原点正規化前に各頂点を丸めず倍率比を維持する。
            var unencoded = Render(true, false, reverse, 0, true, true, 0, path,
                null, false, true, null, false, false, 0, 0.5f,
                DiagnosticRenderState.Normal, false, 166.0f);
            var encoded = Render(true, false, reverse, 0, true, true, 0, path,
                null, false, true, null, false, false, 4, 0.5f,
                DiagnosticRenderState.Normal, false, 166.0f);
            AssertStableFrontColorsMatch(unencoded, encoded, 128, 128);
        }

        [TestCase(false,0f)] [TestCase(true,0f)] [TestCase(false,6f)] [TestCase(true,6f)]
        public void VisibleLitAndPicker_AgreeAtEveryCoveredCrossingPixel(bool reverse,float centerX)
        {
            var picking=Render(true,false,reverse,0,true,false,centerX);
            var visible=Render(true,false,reverse,0,true,true,centerX);
            for(int pixel=0;pixel<picking.Length;pixel++)
                if(picking[pixel].r>240||picking[pixel].b>240)
                    Assert.That(visible[pixel].r>visible[pixel].b,Is.EqualTo(picking[pixel].r>picking[pixel].b),
                        $"pixel={pixel%128},{pixel/128}; visible={visible[pixel]}, picking={picking[pixel]}");
        }
        [TestCase(false)]
        [TestCase(true)]
        public void GeneratedLit_AgreesWithPicker(bool reverse)
        {
            string shaderPath = RadialTestShaders.Path("Shaders/Lit.shader");
            // 生成した Lit は交点方式(面と視線の交点)の SubShader を持つので、製品のピッカーと同じく交点方式のピッカーと比べる。
            Shader facePicker = Shader.Find("Hidden/Omni/RadialGpuPickerFacePlane");
            Assert.That(facePicker, Is.Not.Null);
            var picking = Render(true, false, reverse, 0, true, false, 6, shaderOverride: facePicker);
            var visible = Render(true, false, reverse, 0, true, true, 6, shaderPath);
            int covered = 0;
            for (int pixel = 0; pixel < picking.Length; pixel++)
                if (picking[pixel].r > 240 || picking[pixel].b > 240)
                {
                    covered++;
                    Assert.That(visible[pixel].r + visible[pixel].b, Is.GreaterThan(100), $"missing color: {pixel}");
                    Assert.That(visible[pixel].r > visible[pixel].b, Is.EqualTo(picking[pixel].r > picking[pixel].b),
                        $"pixel={pixel % 128},{pixel / 128}; visible={visible[pixel]}, picking={picking[pixel]}");
                }
            Assert.That(covered, Is.GreaterThan(100));
        }
        [TestCase("DepthOnly", false)]
        [TestCase("DepthNormals", false)]
        [TestCase("DepthOnly", true)]
        [TestCase("DepthNormals", true)]
        public void GeneratedLit_DepthPrimingEqualPreservesEveryCoveredPixel(string depthPass, bool closeSmooth)
        {
            string path = RadialTestShaders.Path("Shaders/Lit.shader");
            var expected = Render(true, false, false, 0, true, true, closeSmooth ? 0.2f : 6, path, null, closeSmooth, true);
            var actual = Render(true, false, false, 0, true, true, closeSmooth ? 0.2f : 6, path, depthPass, closeSmooth, true);
            int covered = 0, missing = 0;
            for (int i = 0; i < expected.Length; i++)
                if (expected[i].r + expected[i].b > 100)
                {
                    covered++;
                    if (actual[i].r + actual[i].b < 100) missing++;
                }
            Assert.That(covered, Is.GreaterThan(100));
            Assert.That(missing, Is.Zero, $"{depthPass}: {missing}/{covered} pixels rejected by Equal depth test");
        }

        // Radial を使わない Camera（RadialCamera が無い・無効）で Radial 版の Lit を描いても、Depth Priming（Forced）で色が落ちないこと。
        // 深度の Pass と色の Pass が clip 位置を別の関数で求めると、同じ式でも clip z が数 ulp ずれ、Equal で三角形のかけら状に落ちる
        // （Oasis の岩と敷物、2026-11-12）。平行移動だけの板では丸めの差が出ないので、Oasis と同じく、原点から離れて
        // 回転と拡大のかかった物体を、傾いた Camera から描く。
        [TestCase("DepthOnly")]
        [TestCase("DepthNormals")]
        public void GeneratedLit_DepthPrimingEqualPreservesEveryCoveredPixelWithoutRadial(string depthPass)
        {
            string path = RadialTestShaders.Path("Shaders/Lit.shader");
            var cameraPosition = new Vector3(-12.37f, 4.81f, -131.6f);
            Quaternion cameraRotation = Quaternion.Euler(11.3f, 37.9f, 0f);
            var packet = new CameraPacket
            {
                Projection = Matrix4x4.Perspective(40f, 651f / 915f, 0.2f, 2000f),
                View = Matrix4x4.Scale(new Vector3(1, 1, -1)) *
                    Matrix4x4.TRS(cameraPosition, cameraRotation, Vector3.one).inverse,
                ObjectMatrix = Matrix4x4.TRS(
                    cameraPosition + cameraRotation * new Vector3(0.4f, -0.3f, 9.7f),
                    Quaternion.Euler(23f, 57f, 11f), new Vector3(3.7f, 2.1f, 5.3f)),
            };
            // 光源・露出に依存せず、ラスタライズ済み画素を観測するためだけにemissionを使う。
            var expected = Render(false, false, false, 0, false, true, 0, path, null, false, true, packet,
                forceUnlitColor: true);
            var actual = Render(false, false, false, 0, false, true, 0, path, depthPass, false, true, packet,
                forceUnlitColor: true);
            int covered = 0, missing = 0;
            for (int i = 0; i < expected.Length; i++)
                if (expected[i].r > 100)
                {
                    covered++;
                    if (actual[i].r < 100) missing++;
                }
            Assert.That(covered, Is.GreaterThan(1000));
            Assert.That(missing, Is.Zero, $"{depthPass}: {missing}/{covered} pixels rejected by Equal depth test without Radial");
        }

        [TestCase("DepthOnly", false)]
        [TestCase("DepthNormals", false)]
        [TestCase("DepthOnly", true)]
        [TestCase("DepthNormals", true)]
        public void RadialGlobalLit_DepthPrimingEqualPreservesEveryCoveredPixel(
            string depthPass, bool closeSmooth)
        {
            const string path = "Assets/Omni/Core/Runtime/Sharders/RadialGlobalLit.shader";
            var expected = Render(
                true, false, false, 0, true, true, closeSmooth ? 0.2f : 6,
                path, null, closeSmooth, true);
            var actual = Render(
                true, false, false, 0, true, true, closeSmooth ? 0.2f : 6,
                path, depthPass, closeSmooth, true);
            int covered = 0;
            int missing = 0;
            for (int i = 0; i < expected.Length; i++)
            {
                if (expected[i].r + expected[i].b <= 100)
                {
                    continue;
                }

                covered++;
                if (actual[i].r + actual[i].b < 100)
                {
                    missing++;
                }
            }

            Assert.That(covered, Is.GreaterThan(100));
            Assert.That(
                missing,
                Is.Zero,
                $"{depthPass}: {missing}/{covered} RadialGlobalLit pixels rejected by Equal depth test");
        }

        private const string GraphFixtureFolder = "Assets/Developer/Tests/EditMode/OmniManager/ShaderGraphDepth/";

        // 変換したShader Graphも、手書きShaderの変換と同じく画素ごとに写像した深度を書く。
        // 頂点の深度を補間するだけだと、粗い2枚の交差線がPickerとずれる。
        [TestCase(false, "Unlit")]
        [TestCase(true, "Unlit")]
        [TestCase(false, "Lit")]
        [TestCase(true, "Lit")]
        public void GeneratedGraph_AgreesWithPicker(bool reverse, string kind)
        {
            Shader graph = GenerateGraphFixture("OmniGraphDepthFixture" + kind);
            var picking = Render(true, false, reverse, 0, true, false, 6);
            var visible = Render(true, false, reverse, 0, true, true, 6,
                shaderOverride: graph, forwardPass: GraphForwardPass(kind));
            int covered = 0;
            int mismatched = 0;
            for (int pixel = 0; pixel < picking.Length; pixel++)
            {
                if (picking[pixel].r <= 240 && picking[pixel].b <= 240) continue;
                covered++;
                Assert.That(visible[pixel].r + visible[pixel].b, Is.GreaterThan(100), $"missing color: {pixel}");
                if (visible[pixel].r > visible[pixel].b != picking[pixel].r > picking[pixel].b) mismatched++;
            }
            Assert.That(covered, Is.GreaterThan(100));
            Assert.That(mismatched, Is.Zero, $"{kind}: {mismatched}/{covered} pixels disagree with the picker's front face");
        }

        // Depth Priming（Forced）と同じく、深度パスの後に色パスをZTest Equal・ZWrite Offで描く。
        // Graphは同じ式を各パスで別々にコンパイルするので、画素の深度がビット単位で一致しないと穴になる。
        [TestCase("Unlit", "DepthOnly", false)]
        [TestCase("Unlit", "DepthNormalsOnly", false)]
        [TestCase("Unlit", "DepthOnly", true)]
        [TestCase("Unlit", "DepthNormalsOnly", true)]
        [TestCase("Lit", "DepthOnly", false)]
        [TestCase("Lit", "DepthNormals", false)]
        [TestCase("Lit", "DepthOnly", true)]
        [TestCase("Lit", "DepthNormals", true)]
        // 符号化した指数と月面のView Scale（大きな値の打ち消し合いで、パスごとの丸めの差が表に出やすい）。
        [TestCase("Unlit", "DepthOnly", false, 4, 166f)]
        [TestCase("Unlit", "DepthNormalsOnly", false, 4, 166f)]
        [TestCase("Lit", "DepthOnly", false, 4, 166f)]
        [TestCase("Lit", "DepthNormals", false, 4, 166f)]
        public void GeneratedGraph_DepthPrimingEqualPreservesEveryCoveredPixel(
            string kind, string depthPass, bool closeSmooth, int encodedExponent = 0, float log2ViewScale = 0f)
        {
            Shader prepass = GenerateGraphFixture("OmniGraphDepthFixture" + kind);
            Shader equal = GenerateGraphFixture("OmniGraphDepthFixture" + kind + "Equal");
            float centerX = closeSmooth ? 0.2f : 6;
            var expected = Render(true, false, false, 0, true, true, centerX, null, null, closeSmooth, true,
                encodedExponent: encodedExponent, log2ViewScale: log2ViewScale,
                shaderOverride: prepass, forwardPass: GraphForwardPass(kind));
            var actual = Render(true, false, false, 0, true, true, centerX, null, depthPass, closeSmooth, true,
                encodedExponent: encodedExponent, log2ViewScale: log2ViewScale,
                shaderOverride: equal, prepassShaderOverride: prepass, forwardPass: GraphForwardPass(kind));
            int covered = 0, missing = 0;
            for (int i = 0; i < expected.Length; i++)
                if (expected[i].r + expected[i].b > 100)
                {
                    covered++;
                    if (actual[i].r + actual[i].b < 100) missing++;
                }
            Assert.That(covered, Is.GreaterThan(100));
            Assert.That(missing, Is.Zero, $"{kind} {depthPass}: {missing}/{covered} pixels rejected by Equal depth test");
        }

        // 画素ごとの深度はURPのvert/fragを#defineで包み直して足すので、深度を書くパスだけに入り、
        // 製品のPlayerのAPI（Windows: D3D・Vulkan、Web: WebGPU）でコンパイルできることを確かめる。
        [TestCase("Unlit")]
        [TestCase("Lit")]
        public void GeneratedGraph_FragmentDepthWrapsOnlyDepthWritingPassesAndCompilesForPlayerApis(string kind)
        {
            Shader graph = GenerateGraphFixture("OmniGraphDepthFixture" + kind);
            var wrapped = new HashSet<string>
            {
                GraphForwardPass(kind), "DepthOnly", kind == "Lit" ? "DepthNormals" : "DepthNormalsOnly",
                "SceneSelectionPass", "ScenePickingPass",
            };
            var targets = new[]
            {
                (UnityEditor.Rendering.ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64, new[] { "DOTS_INSTANCING_ON" }),
                (UnityEditor.Rendering.ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64, new string[0]),
                (UnityEditor.Rendering.ShaderCompilerPlatform.Vulkan, BuildTarget.StandaloneWindows64, new string[0]),
                (UnityEditor.Rendering.ShaderCompilerPlatform.WebGPU, BuildTarget.WebGL, new string[0]),
                (UnityEditor.Rendering.ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64, new[] { "LIGHTMAP_ON", "DYNAMICLIGHTMAP_ON" }),
                (UnityEditor.Rendering.ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64, new[] { "_ADDITIONAL_LIGHTS_VERTEX", "_MAIN_LIGHT_SHADOWS" }),
                (UnityEditor.Rendering.ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64, new[] { "_MAIN_LIGHT_SHADOWS_SCREEN" }),
                (UnityEditor.Rendering.ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64, new[] { "PROBE_VOLUMES_L1" }),
            };
            ShaderData.Subshader subshader = ShaderUtil.GetShaderData(graph).GetSubshader(0);
            var seen = new HashSet<string>();
            for (int passIndex = 0; passIndex < subshader.PassCount; passIndex++)
            {
                ShaderData.Pass pass = subshader.GetPass(passIndex);
                bool expectWrapped = wrapped.Contains(pass.Name);
                if (expectWrapped) seen.Add(pass.Name);
                var platform = UnityEditor.Rendering.ShaderCompilerPlatform.D3D;
                string code = pass.PreprocessVariant(UnityEditor.Rendering.ShaderType.Fragment, new string[0],
                    platform, BuildTarget.StandaloneWindows64, false).PreprocessedCode;
                Assert.That(code.Contains("OmniRadialGraphDepthVaryings"), Is.EqualTo(expectWrapped),
                    $"{kind} pass={pass.Name}: the fragment depth wrapper must be present only in depth-writing passes");
                Assert.That(System.Text.RegularExpressions.Regex.IsMatch(code,
                    @"\bVaryings\s+OmniRadialGraphScaleSurfaceVaryings\s*\("), Is.EqualTo(expectWrapped),
                    $"{kind} pass={pass.Name}: surface補間も深度wrapperと同じpassだけで有効です。");
                if (!expectWrapped) continue;
                Assert.That(System.Text.RegularExpressions.Regex.IsMatch(code,
                    @"OmniRadialGraphUnpackVaryings\s*\(\s*packedInput\s*\)"), Is.True,
                    $"{kind} pass={pass.Name}: URPのsurface評価より前にUnpackで復元します。");
                foreach (var (compiler, buildTarget, keywords) in targets)
                    foreach (UnityEditor.Rendering.ShaderType stage in new[]
                             { UnityEditor.Rendering.ShaderType.Vertex, UnityEditor.Rendering.ShaderType.Fragment })
                    {
                        ShaderData.VariantCompileInfo compiled = pass.CompileVariant(stage, keywords, compiler, buildTarget);
                        Assert.That(compiled.Success, Is.True,
                            $"{kind} pass={pass.Name} {compiler} [{string.Join(",", keywords)}] {stage}: " +
                            string.Join("; ", Array.ConvertAll(compiled.Messages, message => message.message)));
                    }
            }
            Assert.That(seen, Is.EquivalentTo(wrapped), kind);
        }

        private static string GraphForwardPass(string kind) => kind == "Lit" ? "ForwardLit" : "Unlit";

        private static Shader GenerateGraphFixture(string name)
        {
            string sourcePath = GraphFixtureFolder + name + ".shadergraph";
            string generatedPath = OmniShaderGenerator.Generate(sourcePath);
            Assert.That(generatedPath, Is.Not.Null, sourcePath);
            AssetDatabase.ImportAsset(generatedPath,
                ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(generatedPath);
            Assert.That(shader, Is.Not.Null, generatedPath);
            if (ShaderUtil.ShaderHasError(shader))
            {
                var errors = new List<string>();
                foreach (ShaderMessage message in ShaderUtil.GetShaderMessages(shader))
                    if (message.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                        errors.Add(message.message + " (" + message.file + ":" + message.line + ")");
                Assert.Fail(generatedPath + ": " + string.Join("\n", errors));
            }
            return shader;
        }

        private static int Channel(Color32 value,int channel)=>channel==0?value.r:channel==1?value.g:value.b;

        [TestCase("DepthOnly", false, true)]
        [TestCase("DepthNormals", false, true)]
        [TestCase("DepthNormals", true, true)]
        [TestCase("DepthNormals", true, false)]
        public void SceneCubeSnapshot_DepthPrimingEqualPreservesCoverage(string depthPass, bool renderingLayers, bool depth32)
        {
            // 回帰時のCube、M=2^166、見下ろし視点。Scene/Logs/現在のEditor状態へ依存しない。
            var packet = JsonUtility.FromJson<CameraPacket>(File.ReadAllText(
                "Assets/Developer/Tests/EditMode/OmniManager/DepthPrimingSceneCube.json"));
            string path = RadialTestShaders.Path("Shaders/Lit.shader");
            // 光源・露出に依存せず、ラスタライズ済み画素を観測するためだけにemissionを使う。
            var expected = Render(true,false,false,0,false,true,0,path,null,false,depth32,packet,
                forceUnlitColor: true);
            var actual = Render(true,false,false,0,false,true,0,path,depthPass,false,depth32,packet,
                false,renderingLayers,forceUnlitColor: true);
            var inconsistent = Render(true,false,false,0,false,true,0,path,depthPass,false,depth32,packet,
                true,renderingLayers,forceUnlitColor: true);
            int covered = 0, missing = 0;
            for (int i = 0; i < expected.Length; i++) if (expected[i].r > 100)
            { covered++; if (actual[i].r < 100) missing++; }
            Assert.That(covered, Is.GreaterThan(100));
            Assert.That(missing, Is.Zero, $"{depthPass}: {missing}/{covered} missing");
            int unexpected = 0;
            for (int i = 0; i < expected.Length; i++) if (expected[i].r > 100 && inconsistent[i].r > 100) unexpected++;
            Assert.That(unexpected, Is.Zero, "Negative control: mismatched prepass must fail Equal");
        }

        [Test]
        public void SceneCubeSnapshot_DiagnosticVariantsRecordRasterizationStage()
        {
            // 同一packetで通常、深度無視、面方向無視を描画し、失われる段階をTempへ残す。
            // 製品アセットには一切書き込まず、Render内のインメモリ派生shaderだけを使う。
            var packet = JsonUtility.FromJson<CameraPacket>(File.ReadAllText(
                "Assets/Developer/Tests/EditMode/OmniManager/DepthPrimingSceneCube.json"));
            string path = RadialTestShaders.Path("Shaders/Lit.shader");
            var normal = Render(true, false, false, 0, false, true, 0, path,
                null, false, true, packet, diagnostic: DiagnosticRenderState.Normal,
                forceUnlitColor: true);
            var always = Render(true, false, false, 0, false, true, 0, path,
                null, false, true, packet, diagnostic: DiagnosticRenderState.ZTestAlways,
                forceUnlitColor: true);
            var cullOff = Render(true, false, false, 0, false, true, 0, path,
                null, false, true, packet, diagnostic: DiagnosticRenderState.CullOff,
                forceUnlitColor: true);
            int normalPixels = CountVisible(normal);
            int alwaysPixels = CountVisible(always);
            int cullOffPixels = CountVisible(cullOff);
            string stage = normalPixels > 0
                ? "forward-visible"
                : alwaysPixels > 0
                    ? "depth-test"
                    : cullOffPixels > 0
                        ? "back-face-culling"
                        : "coverage-or-fragment-clipping";
            const string evidencePath =
                "Temp/OmniLogDepthVerification/scene-cube-diagnostic.txt";
            Directory.CreateDirectory("Temp/OmniLogDepthVerification");
            File.WriteAllText(
                evidencePath,
                $"normal={normalPixels}\nztstAlways={alwaysPixels}\ncullOff={cullOffPixels}\nclassification={stage}\n");
            Assert.That(File.Exists(evidencePath), Is.True);
        }

        [Test, Explicit("巨大床の原因切り分け用フル画像マトリクス。通常回帰では短縮テストを使用します。")]
        public void RadialHugeFloor_DepthTortureMatrixSeparatesCoverageFromDepthPasses()
        {
            // EarthToMoonのFoundationと地表の条件を、元Scene/Assetへ触れずに縮約する。
            // 2層の差は1cm、床は2三角形から128x128まで同じ平面を細分化する。
            string runId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
            string root = Path.Combine("TestResults", "OmniDepthTorture", runId);
            Directory.CreateDirectory(root);
            var report = new DepthTortureReport
            {
                runId = runId,
                generatedUtc = DateTime.UtcNow.ToString("O"),
                graphicsDevice = SystemInfo.graphicsDeviceType.ToString(),
                cases = new List<DepthTortureCaseResult>(),
            };
            var conditions = new[]
            {
                new DepthTortureCondition("linear-identity", false, 100f, 100f * Mathf.Log(2f)),
                new DepthTortureCondition("radial-r047-auto-s", true, 0.47f, 0.47f * Mathf.Log(2f)),
                new DepthTortureCondition("radial-r002-auto-s", true, 0.02f, 0.02f * Mathf.Log(2f)),
                // Rだけを変えた影響と、Auto Radial ScaleでSも変わった影響を分離する。
                new DepthTortureCondition("radial-r002-fixed-s047", true, 0.02f, 0.47f * Mathf.Log(2f)),
            };
            int[] subdivisions = { 1, 8, 32, 128 };
            var restoration = new DepthTortureRestoration
            {
                renderTextureActiveBefore = RenderTexture.active == null
                    ? "null"
                    : RenderTexture.active.GetEntityId().ToString(),
                renderingLayersBefore = Shader.IsKeywordEnabled("_WRITE_RENDERING_LAYERS"),
            };

            foreach (DepthTortureCondition condition in conditions)
            {
                string conditionRoot = Path.Combine(root, condition.name);
                Directory.CreateDirectory(conditionRoot);
                File.WriteAllText(
                    Path.Combine(conditionRoot, "condition.json"),
                    JsonUtility.ToJson(condition, true));
                Color32[] reference = Render(
                    condition.radial,
                    false,
                    false,
                    0,
                    false,
                    true,
                    shaderPath: GeneratedLitPath,
                    depth32: true,
                    depthOverride: 20f,
                    forceUnlitColor: true,
                    subdivisions: 128,
                    extent: 1200f,
                    layerCount: 2,
                    layerSeparation: 0.01f,
                    linearRadius: condition.linearRadius,
                    radialScale: condition.radialScale,
                    log2ViewScale: condition.Log2ViewScale,
                    tortureColors: true,
                    evidencePath: Path.Combine(conditionRoot, "reference-128-forward.png"));

                foreach (int subdivision in subdivisions)
                {
                    string caseRoot = Path.Combine(conditionRoot, $"grid-{subdivision}");
                    Directory.CreateDirectory(caseRoot);
                    Color32[] forward = RenderTortureCase(
                        condition, subdivision, false, null, DiagnosticRenderState.Normal,
                        Path.Combine(caseRoot, "forward.png"));
                    Color32[] reversedOrder = RenderTortureCase(
                        condition, subdivision, true, null, DiagnosticRenderState.Normal,
                        Path.Combine(caseRoot, "forward-reversed-order.png"));
                    Color32[] depthOnlyEqual = RenderTortureCase(
                        condition, subdivision, false, "DepthOnly", DiagnosticRenderState.Normal,
                        Path.Combine(caseRoot, "depthonly-equal.png"));
                    Color32[] depthOnlyLessEqual = RenderTortureCase(
                        condition, subdivision, false, "DepthOnly", DiagnosticRenderState.DepthPrimingLessEqual,
                        Path.Combine(caseRoot, "depthonly-lessequal.png"));
                    Color32[] depthNormalsEqual = RenderTortureCase(
                        condition, subdivision, false, "DepthNormals", DiagnosticRenderState.Normal,
                        Path.Combine(caseRoot, "depthnormals-equal.png"));

                    int targetPixels = CountTortureTarget(forward);
                    var result = new DepthTortureCaseResult
                    {
                        condition = condition.name,
                        subdivisions = subdivision,
                        triangleCount = subdivision * subdivision * 2,
                        targetPixels = targetPixels,
                        backLayerIntrusionPixels = CountBackLayerIntrusion(forward),
                        drawOrderDifferencePixels = CountColorDifference(forward, reversedOrder),
                        referenceDifferencePixels = CountColorDifference(forward, reference),
                        depthOnlyEqualDifferencePixels = CountColorDifference(forward, depthOnlyEqual),
                        depthOnlyLessEqualDifferencePixels = CountColorDifference(forward, depthOnlyLessEqual),
                        depthNormalsEqualDifferencePixels = CountColorDifference(forward, depthNormalsEqual),
                    };
                    report.cases.Add(result);
                    File.WriteAllText(
                        Path.Combine(caseRoot, "metrics.json"),
                        JsonUtility.ToJson(result, true));
                    WriteDifferenceMask(
                        Path.Combine(caseRoot, "depth-pass-difference-mask.png"),
                        forward, depthOnlyEqual, 128, 128);
                    WriteDifferenceMask(
                        Path.Combine(caseRoot, "draw-order-difference-mask.png"),
                        forward, reversedOrder, 128, 128);
                }
            }

            restoration.renderTextureActiveAfter = RenderTexture.active == null
                ? "null"
                : RenderTexture.active.GetEntityId().ToString();
            restoration.renderingLayersAfter = Shader.IsKeywordEnabled("_WRITE_RENDERING_LAYERS");
            restoration.restored =
                restoration.renderTextureActiveBefore == restoration.renderTextureActiveAfter &&
                restoration.renderingLayersBefore == restoration.renderingLayersAfter;
            File.WriteAllText(Path.Combine(root, "recovery.json"), JsonUtility.ToJson(restoration, true));
            File.WriteAllText(Path.Combine(root, "report.json"), JsonUtility.ToJson(report, true));
            File.WriteAllText(Path.Combine(root, "summary.log"), BuildDepthTortureSummary(report, restoration));

            Assert.That(restoration.restored, Is.True, "GPU diagnostic state must be restored.");
            foreach (DepthTortureCaseResult result in report.cases)
            {
                Assert.That(result.drawOrderDifferencePixels, Is.Zero,
                    $"Close surfaces changed with draw order: {result.condition}, grid={result.subdivisions}");
                Assert.That(result.depthOnlyEqualDifferencePixels, Is.Zero,
                    $"DepthOnly/Forward mismatch: {result.condition}, grid={result.subdivisions}");
                Assert.That(result.depthOnlyLessEqualDifferencePixels, Is.Zero,
                    $"DepthOnly LEqual/Forward mismatch: {result.condition}, grid={result.subdivisions}");
                Assert.That(result.depthNormalsEqualDifferencePixels, Is.Zero,
                    $"DepthNormals/Forward mismatch: {result.condition}, grid={result.subdivisions}");
                Assert.That(result.backLayerIntrusionPixels, Is.Zero,
                    $"Back layer intruded: {result.condition}, grid={result.subdivisions}");
            }

            Assert.That(FindTortureCase(report, "linear-identity", 1).targetPixels,
                Is.GreaterThan(100), "同じ巨大面は標準投影では画面を覆います。");
            // 旧来の「Radial で巨大な2三角形の被覆が失われる」負の対照は、S が小さく写像後の距離が描画空間の near より
            // 手前へ縮むことで起きていました。写像の S は 1 に固定（2026-10-04）で、この床は被覆を失わないため、確かめません。
            Assert.That(FindTortureCase(report, "radial-r047-auto-s", 8).referenceDifferencePixels,
                Is.Zero, "R=0.47は8分割で128分割の参照画像へ一致します。");
            Assert.That(FindTortureCase(report, "radial-r002-auto-s", 128).referenceDifferencePixels,
                Is.Zero, "R=0.02は128分割で被覆を復旧します。");
            Assert.That(FindTortureCase(report, "radial-r002-fixed-s047", 8).referenceDifferencePixels,
                Is.Zero, "Rと同時に変化するAuto Radial Scaleの影響も分離します。");
        }

        [Test]
        public void RadialLargeFloor_SubdivisionPreservesCoverageAcrossDepthPasses()
        {
            var condition = new DepthTortureCondition(
                "radial-r002-auto-s", true, 0.02f, 0.02f * Mathf.Log(2f));
            Color32[] forward = RenderTortureCase(
                condition, 128, false, null, DiagnosticRenderState.Normal, null);
            Color32[] depthOnly = RenderTortureCase(
                condition, 128, false, "DepthOnly", DiagnosticRenderState.Normal, null);
            Color32[] depthNormals = RenderTortureCase(
                condition, 128, false, "DepthNormals", DiagnosticRenderState.Normal, null);

            Assert.That(CountTortureTarget(forward), Is.GreaterThan(16000));
            Assert.That(CountBackLayerIntrusion(forward), Is.Zero);
            Assert.That(CountColorDifference(forward, depthOnly), Is.Zero);
            Assert.That(CountColorDifference(forward, depthNormals), Is.Zero);
        }

        [Test]
        public void RadialLargeFloor_RigidAnchorPreservesLowVertexCoverageAcrossDepthPasses()
        {
            var condition = new DepthTortureCondition(
                "radial-r002-auto-s", true, 0.02f, 0.02f * Mathf.Log(2f));
            Color32[] warped = RenderTortureCase(
                condition, 1, false, null, DiagnosticRenderState.Normal, null);
            Color32[] rigidForward = RenderTortureCase(
                condition, 1, false, null, DiagnosticRenderState.Normal, null, rigidAnchor: true);
            Color32[] rigidDepthOnly = RenderTortureCase(
                condition, 1, false, "DepthOnly", DiagnosticRenderState.Normal, null, rigidAnchor: true);
            Color32[] rigidDepthNormals = RenderTortureCase(
                condition, 1, false, "DepthNormals", DiagnosticRenderState.Normal, null, rigidAnchor: true);

            // 旧来の負の対照（頂点ごとの写像で巨大な2三角形の被覆が失われる）は、S が小さく写像後の距離が描画空間の near より
            // 手前へ縮むことで起きていました。写像の S は 1 に固定（2026-10-04）で被覆は失われないため、記録だけにします。
            TestContext.WriteLine($"warped coverage pixels={CountTortureTarget(warped)}");
            Assert.That(CountTortureTarget(rigidForward), Is.GreaterThan(100),
                "Rigid Anchorは頂点追加なしで局所平面の被覆を維持する必要があります。");
            Assert.That(CountBackLayerIntrusion(rigidForward), Is.Zero);
            Assert.That(CountColorDifference(rigidForward, rigidDepthOnly), Is.Zero);
            Assert.That(CountColorDifference(rigidForward, rigidDepthNormals), Is.Zero);
        }

        private static string GeneratedLitPath => RadialTestShaders.Path("Shaders/Lit.shader");

        [Serializable]
        private sealed class DepthTortureCondition
        {
            public string name;
            public bool radial;
            public float linearRadius;
            public float radialScale;

            /// <summary>
            /// 写像の S は 1 に固定なので、条件の S（radialScale）は同じ曲がり始めになる View Scale M = 1/S で与えます。
            /// linearRadius は条件の名前と記録のためだけに残しています（写像には使いません）。
            /// </summary>
            public float Log2ViewScale => radial ? Mathf.Log(1f / Mathf.Max(radialScale, 1e-6f), 2f) : 0f;

            public DepthTortureCondition(string name, bool radial, float linearRadius, float radialScale)
            {
                this.name = name;
                this.radial = radial;
                this.linearRadius = linearRadius;
                this.radialScale = radialScale;
            }
        }

        [Serializable]
        private sealed class DepthTortureCaseResult
        {
            public string condition;
            public int subdivisions;
            public int triangleCount;
            public int targetPixels;
            public int backLayerIntrusionPixels;
            public int drawOrderDifferencePixels;
            public int referenceDifferencePixels;
            public int depthOnlyEqualDifferencePixels;
            public int depthOnlyLessEqualDifferencePixels;
            public int depthNormalsEqualDifferencePixels;
        }

        [Serializable]
        private sealed class DepthTortureReport
        {
            public string runId;
            public string generatedUtc;
            public string graphicsDevice;
            public List<DepthTortureCaseResult> cases;
        }

        [Serializable]
        private sealed class DepthTortureRestoration
        {
            public string renderTextureActiveBefore;
            public string renderTextureActiveAfter;
            public bool renderingLayersBefore;
            public bool renderingLayersAfter;
            public bool restored;
        }

        private static DepthTortureCaseResult FindTortureCase(
            DepthTortureReport report,
            string condition,
            int subdivisions)
        {
            return report.cases.Find(result =>
                result.condition == condition && result.subdivisions == subdivisions);
        }

        private static Color32[] RenderTortureCase(
            DepthTortureCondition condition,
            int subdivisions,
            bool reverse,
            string depthPass,
            DiagnosticRenderState diagnostic,
            string evidencePath,
            bool rigidAnchor = false)
        {
            return Render(
                condition.radial,
                false,
                reverse,
                0,
                false,
                true,
                shaderPath: GeneratedLitPath,
                depthPass: depthPass,
                depth32: true,
                depthOverride: 20f,
                diagnostic: diagnostic,
                forceUnlitColor: true,
                subdivisions: subdivisions,
                extent: 1200f,
                layerCount: 2,
                layerSeparation: 0.01f,
                linearRadius: condition.linearRadius,
                radialScale: condition.radialScale,
                log2ViewScale: condition.Log2ViewScale,
                tortureColors: true,
                evidencePath: evidencePath,
                rigidAnchor: rigidAnchor);
        }

        private static string BuildDepthTortureSummary(
            DepthTortureReport report,
            DepthTortureRestoration restoration)
        {
            var writer = new System.Text.StringBuilder();
            writer.AppendLine($"runId={report.runId}");
            writer.AppendLine($"graphicsDevice={report.graphicsDevice}");
            foreach (DepthTortureCaseResult result in report.cases)
            {
                writer.AppendLine(
                    $"condition={result.condition}; grid={result.subdivisions}; triangles={result.triangleCount}; " +
                    $"target={result.targetPixels}; intrusion={result.backLayerIntrusionPixels}; " +
                    $"drawOrderDiff={result.drawOrderDifferencePixels}; referenceDiff={result.referenceDifferencePixels}; " +
                    $"depthOnlyEqualDiff={result.depthOnlyEqualDifferencePixels}; " +
                    $"depthOnlyLessEqualDiff={result.depthOnlyLessEqualDifferencePixels}; " +
                    $"depthNormalsEqualDiff={result.depthNormalsEqualDifferencePixels}");
            }
            writer.AppendLine($"stateRestored={restoration.restored}");
            return writer.ToString();
        }

        private static int CountTortureTarget(Color32[] pixels)
        {
            int count = 0;
            foreach (Color32 pixel in pixels)
                if (pixel.r > 100 || pixel.g > 100 || pixel.b > 100) count++;
            return count;
        }

        private static int CountBackLayerIntrusion(Color32[] pixels)
        {
            int count = 0;
            foreach (Color32 pixel in pixels)
                if (pixel.r > pixel.g + 32 && pixel.r > pixel.b + 32) count++;
            return count;
        }

        private static int CountColorDifference(Color32[] left, Color32[] right)
        {
            Assert.That(left.Length, Is.EqualTo(right.Length));
            int count = 0;
            for (int i = 0; i < left.Length; i++)
            {
                if (Mathf.Abs(left[i].r - right[i].r) > 8 ||
                    Mathf.Abs(left[i].g - right[i].g) > 8 ||
                    Mathf.Abs(left[i].b - right[i].b) > 8)
                    count++;
            }
            return count;
        }

        private static void WriteDifferenceMask(
            string path,
            Color32[] left,
            Color32[] right,
            int width,
            int height)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            try
            {
                var pixels = new Color32[left.Length];
                for (int i = 0; i < pixels.Length; i++)
                {
                    bool different =
                        Mathf.Abs(left[i].r - right[i].r) > 8 ||
                        Mathf.Abs(left[i].g - right[i].g) > 8 ||
                        Mathf.Abs(left[i].b - right[i].b) > 8;
                    pixels[i] = different
                        ? new Color32(255, 0, 255, 255)
                        : new Color32(0, 0, 0, 255);
                }
                texture.SetPixels32(pixels);
                texture.Apply();
                File.WriteAllBytes(path, texture.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        [System.Serializable] private sealed class CameraPacket
        {
            [System.Serializable] public struct Scalar { public string Name; public float Value; }
            [System.Serializable] public struct Vector { public string Name; public Vector4 Value; }
            public Matrix4x4 Projection, View, ObjectMatrix;
            public List<Scalar> Floats = new();
            public List<Vector> Vectors = new();
        }

        private static void AssertStableFrontColorsMatch(
            Color32[] expected,
            Color32[] actual,
            int width,
            int height)
        {
            int stableCoverage = 0;
            for (int y = 1; y < height - 1; y++)
            for (int x = 1; x < width - 1; x++)
            {
                int pixel = y * width + x;
                int front = FrontColor(expected[pixel]);
                if (front == 0 ||
                    FrontColor(expected[pixel - 1]) != front ||
                    FrontColor(expected[pixel + 1]) != front ||
                    FrontColor(expected[pixel - width]) != front ||
                    FrontColor(expected[pixel + width]) != front)
                    continue;
                stableCoverage++;
                Assert.That(FrontColor(actual[pixel]), Is.EqualTo(front),
                    $"Stable pixel {x},{y} differs between unencoded and exponent-encoded packets.");
            }
            Assert.That(stableCoverage, Is.GreaterThan(100));
        }

        private static int FrontColor(Color32 color)
        {
            return color.r > color.b + 16 ? 1 : color.b > color.r + 16 ? 2 : 0;
        }

        private static int CountVisible(Color32[] pixels)
        {
            int count = 0;
            foreach (Color32 pixel in pixels)
                if (pixel.r + pixel.g + pixel.b > 100) count++;
            return count;
        }

        private static Color32[] Render(bool radial,bool ortho,bool reverse,int excluded,bool crossing,bool visible=false,float centerX=0,string shaderPath=null,string depthPass=null,bool closeSmooth=false,bool depth32=false,CameraPacket packet=null,bool inconsistentDepth=false,bool renderingLayers=false,int encodedExponent=0,float depthOverride=float.NaN,DiagnosticRenderState diagnostic=DiagnosticRenderState.Normal,bool forceUnlitColor=false,float log2ViewScale=0f,int subdivisions=1,float extent=8f,int layerCount=0,float layerSeparation=10f,float linearRadius=10f,float radialScale=1f,bool tortureColors=false,string evidencePath=null,bool rigidAnchor=false,Shader shaderOverride=null,Shader prepassShaderOverride=null,string forwardPass=null)
        {
            Assert.That(SystemInfo.graphicsDeviceType,Is.Not.EqualTo(GraphicsDeviceType.Null));
            var shader=shaderOverride!=null?shaderOverride:shaderPath==null?Shader.Find(visible?"Omni/RadialGlobalLit":"Hidden/Omni/RadialGpuPicker"):AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            Assert.That(shader,Is.Not.Null);
            Shader sourceShader = prepassShaderOverride != null ? prepassShaderOverride : shader;
            // DrawMesh does not apply URP's RenderStateBlock. Reproduce Forced priming's
            // actual Equal/ZWrite Off state in an in-memory copy of the generated shader.
            // Shader Graphは生成コードを書き換えられないので、Equal/ZWrite Offを設定した別のGraph（shaderOverride）で描く。
            Shader temporaryShader = null;
            if (shaderOverride == null && (depthPass != null || diagnostic != DiagnosticRenderState.Normal))
            {
                // 本体のShaderはファイル相対のincludeを使う。資産パスの無いメモリ上の写しでは解決できないので、
                // 元のファイルの位置を基準にした資産パスへ直してから写す（BRGのsidecarと同じ変換、81077503）。
                string source = OmniShaderIncludePaths.AbsolutizeRelativeIncludes(
                        File.ReadAllText(shaderPath), shaderPath)
                    .Replace(
                        "Shader \"Omni/Radial",
                        "Shader \"Hidden/Omni/LogDepthTest/Radial");
                if (depthPass != null)
                {
                    string comparison = diagnostic == DiagnosticRenderState.DepthPrimingLessEqual
                        ? "LEqual"
                        : "Equal";
                    source = source.Replace(
                        "ZWrite[_ZWrite]",
                        $"ZWrite Off\n            ZTest {comparison}");
                }
                if (diagnostic == DiagnosticRenderState.ZTestAlways)
                    source = source.Replace("ZWrite[_ZWrite]", "ZWrite Off\n            ZTest Always");
                else if (diagnostic == DiagnosticRenderState.CullOff)
                    source = source.Replace("Cull[_Cull]", "Cull Off");
                temporaryShader = ShaderUtil.CreateShaderAsset(source);
                shader = temporaryShader;
            }
            Assert.That(ShaderUtil.ShaderHasError(shader),Is.False,"Picker shader compilation");
            var material=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
            Material prepassMaterial = depthPass == null
                ? null
                : new Material(sourceShader){hideFlags=HideFlags.HideAndDontSave};
            if(visible)material.EnableKeyword("_EMISSION");
            if (packet != null) material.DisableKeyword("_EMISSION");
            if (forceUnlitColor) material.EnableKeyword("_EMISSION");
            int width = packet != null ? 651 : 128, height = packet != null ? 915 : 128;
            var target=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            if (depth32) target.depthStencilFormat = UnityEngine.Experimental.Rendering.GraphicsFormat.D32_SFloat_S8_UInt;
            var readback=new Texture2D(width,height,TextureFormat.RGBA32,false,true);
            var mesh = CreateSubdividedQuad(subdivisions, extent);
            if (closeSmooth)
            {
                Object.DestroyImmediate(mesh);
                mesh = CreateSubdividedQuad(1, 0.4f);
            }
            if (packet != null)
            {
                Object.DestroyImmediate(mesh);
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                mesh = Object.Instantiate(cube.GetComponent<MeshFilter>().sharedMesh);
                Object.DestroyImmediate(cube);
            }
            var command=new CommandBuffer();
            var previous=RenderTexture.active;
            bool previousAsync=ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation=false;
            Vector4 previousOrtho=Shader.GetGlobalVector("unity_OrthoParams");
            bool previousLayers=Shader.IsKeywordEnabled("_WRITE_RENDERING_LAYERS");
            var previousVectors=new Dictionary<string,Vector4>();
            foreach(string name in new[]{"_MainLightPosition","_MainLightColor","_SelectionID","_ScaledScreenParams"})
                previousVectors.Add(name,Shader.GetGlobalVector(name));
            var previousMatrices=new Dictionary<string,Matrix4x4>();
            foreach(string name in new[]{"unity_MatrixV","glstate_matrix_projection","unity_MatrixVP"})
                previousMatrices.Add(name,Shader.GetGlobalMatrix(name));
            try
            {
                target.Create();
                command.DisableShaderKeyword("_WRITE_RENDERING_LAYERS");
                Matrix4x4 projection=ortho?Matrix4x4.Ortho(-15,15,-15,15,0.1f,1000):Matrix4x4.Perspective(60,1,0.1f,1000);
                if (packet != null) projection = packet.Projection;
                Matrix4x4 gpu=GL.GetGPUProjectionMatrix(projection,true);
                Matrix4x4 view=Matrix4x4.Scale(new Vector3(1,1,-1));
                if (packet != null) view = packet.View;
                command.SetRenderTarget(target);
                command.SetViewport(new Rect(0,0,width,height));
                command.SetViewProjectionMatrices(view,projection);
                if (packet != null)
                {
                    command.SetGlobalMatrix("unity_MatrixV", view);
                    command.SetGlobalMatrix("glstate_matrix_projection", gpu);
                    command.SetGlobalMatrix("unity_MatrixVP", gpu * view);
                }
                command.ClearRenderTarget(true,true,Color.black,1.0f);
                command.SetGlobalVector("unity_OrthoParams",new Vector4(30,30,0,ortho?1:0));
                // 交点方式(面と視線の交点)は画素の位置を描画先の大きさで画面の -1〜1 へ直す(カメラの描画では URP が設定する値)。
                command.SetGlobalVector("_ScaledScreenParams",new Vector4(width,height,1f+1f/width,1f+1f/height));
                if (packet != null)
                {
                    command.SetGlobalVector("_MainLightPosition", new Vector4(0, 1, 0, 0));
                    command.SetGlobalVector("_MainLightColor", new Vector4(2, 2, 2, 1));
                }
                material.SetInt("_OmniPickerCull",0);
                material.SetInt("_OmniPickerZTest",(int)CompareFunction.LessEqual);
                int count=packet != null?1:layerCount>0?layerCount:crossing?2:3;
                // ShaderUtil.CreateShaderAsset can compile a temporary forward variant while
                // Material.FindPass still exposes only its first pass. The real URP prepass
                // uses the original generated shader, so resolve and draw the prepass there.
                int prepass = depthPass == null ? -1 : prepassMaterial.FindPass(depthPass);
                if (depthPass != null) Assert.That(prepass, Is.GreaterThanOrEqualTo(0), depthPass);
                int colorPass = forwardPass == null ? 0 : material.FindPass(forwardPass);
                Assert.That(colorPass, Is.GreaterThanOrEqualTo(0), forwardPass);
                for (int phase = 0; phase < (depthPass == null ? 1 : 2); phase++)
                {
                if (renderingLayers)
                {
                    if (phase == 0) command.EnableShaderKeyword("_WRITE_RENDERING_LAYERS");
                    else command.DisableShaderKeyword("_WRITE_RENDERING_LAYERS");
                }
                if (phase == 1) command.ClearRenderTarget(false, true, Color.black);
                int pass = depthPass != null && phase == 0 ? prepass : colorPass;
                for(int step=0;step<count;step++)
                {
                    int i=reverse?count-1-step:step;
                    if(!crossing&&i<excluded)continue;
                    Color color=tortureColors
                        ? i==0?Color.cyan:Color.red
                        : crossing?(i==0?Color.red:Color.blue):(i==0?Color.red:i==1?Color.green:Color.blue);
                    float depth = float.IsNaN(depthOverride)
                        ? closeSmooth ? 0.5f : crossing ? 20f : 20f + 10f * i
                        : depthOverride + layerSeparation * i;
                    Matrix4x4 rotation=Matrix4x4.Rotate(crossing?Quaternion.Euler(0,i==0?35:-35,0):Quaternion.identity);
                    float packetScale = encodedExponent == 0 ? 1f : Mathf.Pow(2f, encodedExponent);
                    Vector4 basis0 = rotation.GetRow(0) / packetScale;
                    Vector4 basis1 = rotation.GetRow(1) / packetScale;
                    Vector4 basis2 = rotation.GetRow(2) / packetScale;
                    var block=new MaterialPropertyBlock();
                    block.SetVector("_SelectionID",color);
                    block.SetColor("_BaseColor",Color.black);
                    block.SetColor("_EmissionColor",color);
                    command.SetGlobalVector("_SelectionID",color);
                    block.SetMatrix("_OmniPickerProjection",gpu);
                    block.SetMatrix("_OmniPickerViewProjection",gpu*view);
                    block.SetFloat("_RadialGlobal_UseRadialTransform",radial?1:0);
                    block.SetFloat("_RadialGlobal_Mode",0);
                    block.SetFloat("_RadialGlobal_LinearRadius",linearRadius);
                    block.SetFloat("_RadialGlobal_RadialScale",radialScale);
                    block.SetFloat("_RadialGlobal_Log2ViewScale",log2ViewScale);
                    block.SetVector("_RadialGlobal_RadialTransformRelative",new Vector4(centerX / packetScale,0,depth / packetScale,0));
                    block.SetVector("_RadialGlobal_RadialTransformExponents",new Vector4(encodedExponent,encodedExponent,0,0));
                    block.SetVector("_RadialGlobal_RadialTransformBasisRow0",basis0);
                    block.SetVector("_RadialGlobal_RadialTransformBasisRow1",basis1);
                    block.SetVector("_RadialGlobal_RadialTransformBasisRow2",basis2);
                    block.SetFloat("_RadialGlobal_UseRigidAnchor",rigidAnchor?1f:0f);
                    block.SetVector("_RadialGlobal_EyeRelative",Vector4.zero);
                    block.SetFloat("_RadialGlobal_EyeRelativeExponent",0);
                    block.SetVector("_RadialGlobal_ViewRow0",new Vector4(1,0,0,0));
                    block.SetVector("_RadialGlobal_ViewRow1",new Vector4(0,1,0,0));
                    block.SetVector("_RadialGlobal_ViewRow2",new Vector4(0,0,-1,0));
                    if (packet != null)
                    {
                        block.SetColor("_BaseColor", Color.white);
                        foreach (var item in packet.Floats) block.SetFloat(item.Name, item.Value);
                        foreach (var item in packet.Vectors) block.SetVector(item.Name, item.Value);
                        if (inconsistentDepth && phase == 0) block.SetFloat("_RadialGlobal_Log2ViewScale", 198);
                    }
                    Material drawMaterial = depthPass != null && phase == 0
                        ? prepassMaterial
                        : material;
                    command.DrawMesh(mesh,packet != null ? packet.ObjectMatrix : Matrix4x4.TRS(new Vector3(centerX,0,depth),Quaternion.identity,Vector3.one),drawMaterial,0,pass,block);
                }
                }
                Graphics.ExecuteCommandBuffer(command);
                RenderTexture.active=target;
                readback.ReadPixels(new Rect(0,0,width,height),0,0);readback.Apply();
                string outputPath = evidencePath ??
                    $"Temp/OmniLogDepthVerification/gpu-{radial}-{ortho}-{reverse}-{excluded}-{crossing}-{visible}-{centerX}-{depthPass ?? "no-prepass"}-layers{renderingLayers}-d32{depth32}-negative{inconsistentDepth}-e{encodedExponent}-{diagnostic}-{(shaderOverride != null ? "graph-" + shaderOverride.name.Replace('/', '_') : shaderPath == null ? "dedicated" : shaderPath.Contains("/BRG/") ? "brg-sidecar" : "generated-lit")}.png";
                string outputDirectory = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(outputDirectory)) Directory.CreateDirectory(outputDirectory);
                File.WriteAllBytes(outputPath,readback.EncodeToPNG());
                return readback.GetPixels32();
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation=previousAsync;
                Shader.SetGlobalVector("unity_OrthoParams",previousOrtho);
                if(previousLayers) Shader.EnableKeyword("_WRITE_RENDERING_LAYERS");
                else Shader.DisableKeyword("_WRITE_RENDERING_LAYERS");
                foreach(var item in previousVectors) Shader.SetGlobalVector(item.Key,item.Value);
                foreach(var item in previousMatrices) Shader.SetGlobalMatrix(item.Key,item.Value);
                RenderTexture.active=previous;command.Dispose();target.Release();
                Object.DestroyImmediate(target);Object.DestroyImmediate(readback);Object.DestroyImmediate(material);Object.DestroyImmediate(mesh);
                if (prepassMaterial != null) Object.DestroyImmediate(prepassMaterial);
                if (temporaryShader != null) Object.DestroyImmediate(temporaryShader);
            }
        }

        private static Mesh CreateSubdividedQuad(int subdivisions, float extent)
        {
            Assert.That(subdivisions, Is.GreaterThanOrEqualTo(1));
            int width = subdivisions + 1;
            var vertices = new Vector3[width * width];
            var normals = new Vector3[vertices.Length];
            var triangles = new int[subdivisions * subdivisions * 6];
            for (int y = 0; y < width; y++)
            for (int x = 0; x < width; x++)
            {
                float px = Mathf.Lerp(-extent, extent, x / (float)subdivisions);
                float py = Mathf.Lerp(-extent, extent, y / (float)subdivisions);
                int vertex = y * width + x;
                vertices[vertex] = new Vector3(px, py, 0f);
                normals[vertex] = Vector3.back;
            }
            int triangle = 0;
            for (int y = 0; y < subdivisions; y++)
            for (int x = 0; x < subdivisions; x++)
            {
                int bottomLeft = y * width + x;
                int bottomRight = bottomLeft + 1;
                int topLeft = bottomLeft + width;
                int topRight = topLeft + 1;
                triangles[triangle++] = bottomLeft;
                triangles[triangle++] = topRight;
                triangles[triangle++] = bottomRight;
                triangles[triangle++] = bottomLeft;
                triangles[triangle++] = topLeft;
                triangles[triangle++] = topRight;
            }
            var mesh = new Mesh
            {
                name = $"OmniDepthTorture_{subdivisions}x{subdivisions}",
                vertices = vertices,
                normals = normals,
                triangles = triangles,
            };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}

namespace Omni.Editor.Manager.Tests
{
    /// <summary>実際の手書きShaderで、距離の異なる頂点を持つ面の模様と法線が自己中心Radialでも物理面に固定されることを確認します。</summary>
    public sealed class HandwrittenRadialVaryingGpuTests
    {
        private const int Size = 384;
        private const string Folder = "Temp/OmniHandwrittenRadialVarying";
        private const string Shaders = "Assets/Omni/Demos/CosmicScale/Shaders/";
        private readonly List<string> solarArrayWarnings = new List<string>();
        private readonly HashSet<string> existingBrgAssets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        [SetUp]
        public void BeginWarningObservation()
        {
            solarArrayWarnings.Clear();
            existingBrgAssets.Clear();
            if (Directory.Exists("Assets/Radial/BRG"))
                foreach (string file in Directory.GetFiles("Assets/Radial/BRG", "*", SearchOption.AllDirectories))
                    if (!file.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) existingBrgAssets.Add(file.Replace('\\', '/'));
            Application.logMessageReceived += ObserveSolarArrayWarning;
        }

        [TearDown]
        public void EndWarningObservation()
        {
            Application.logMessageReceived -= ObserveSolarArrayWarning;
            // 検査前から存在する生成物は保ち、この検査で増えたsidecarだけをUnity APIで削除する。
            if (Directory.Exists("Assets/Radial/BRG"))
                foreach (string file in Directory.GetFiles("Assets/Radial/BRG", "*", SearchOption.AllDirectories))
                {
                    string path = file.Replace('\\', '/');
                    if (!path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) && !existingBrgAssets.Contains(path))
                        Assert.That(AssetDatabase.DeleteAsset(path), Is.True, path);
                }
            Assert.That(solarArrayWarnings, Is.Empty, "検査がSolarの配列の容量を変更してはいけません。");
        }

        private void ObserveSolarArrayWarning(string message, string stackTrace, LogType type)
        {
            if (type == LogType.Warning && message.Contains("Property (_SolarSun)")) solarArrayWarnings.Add(message);
        }

        [TestCase("Assets/Omni/Demos/EarthToMoon/Shaders/EarthTerrainVG.shader", false)]
        [TestCase("Assets/Omni/Demos/Shared/Moon/Shaders/LunarTerrainVG.shader", false)]
        [TestCase("Assets/Omni/Demos/SolarSystem/Shaders/SolarTerrainLit.shader", false)]
        [TestCase("Assets/Developer/Prototypes/VirtualGeometry/Shaders/RadialScaledPlane.shader", false)]
        [TestCase("Assets/Developer/Prototypes/VirtualGeometry/Demo/Shaders/BallLit.shader", false)]
        [TestCase("Assets/Developer/Prototypes/Asteria/Shaders/AsteriaStructure.shader", false)]
        [TestCase("Assets/Developer/Prototypes/Asteria/Shaders/AsteriaStructure.shader", true)]
        public void TerrainAndBallShadingMatchesPhysicalSurface(string path, bool baselineControl)
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            // Is.Not.Null は使わない。Unity 6.6 の試験の仕組みは、物の番号(EntityId)が 0 の生きた物を null と判定する
            // (Editor のセッションごとに番号が変わり、たまたま 0 になった Shader で失敗した)。Unity の null 判定で確かめる。
            Assert.That(shader != null, Is.True, path);
            bool async = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            if (baselineControl)
            {
                // UVの補正だけを外した対照を作り、歪みを検出できる検査であることを確かめる。
                // 資産を書き換えずにコンパイルするので、Scene BRGや他の検証へ古い版を残さない。
                string include = "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaStructurePass.hlsl";
                string legacy = File.ReadAllText(include)
                    .Replace("output.uv = input.uv * weight;", "output.uv = input.uv;")
                    .Replace("input.uv *= inverseWeight;", "");
                string source = File.ReadAllText(path).Replace("Shader \"Omni/Asteria/AsteriaStructure\"", "Shader \"Hidden/Omni/Tests/AsteriaBeforeVaryingFix\"")
                    .Replace("#include \"" + include + "\"", legacy);
                shader = ShaderUtil.CreateShaderAsset(source);
                Assert.That(ShaderUtil.ShaderHasError(shader), Is.False);
            }
            var material = new Material(shader);
            Mesh mesh = CreateQuad(false);
            Texture2D emission = null;
            // BallLitの球は頂点位置と法線が同じ放射方向であることが入力契約。
            // 無関係な模型用法線を使うとStandardの頂点法線とRadialの球面法線が別の面になる。
            if (path.EndsWith("/BallLit.shader", StringComparison.Ordinal))
                mesh.normals = Array.ConvertAll(mesh.vertices, vertex => vertex.normalized);
            try
            {
                material.SetColor("_BaseColor", Color.white);
                material.SetColor("_EmissionColor", Color.gray);
                material.SetFloat("_Smoothness", 0.3f);
                material.SetVector("_SolarBody", Vector4.zero);
                material.SetVector("_SolarRadii", Vector4.one);
                material.SetVector("_CosmicBody", Vector4.zero);
                material.SetVector("_CosmicP3", Vector4.zero);
                if (path.EndsWith("/AsteriaStructure.shader", StringComparison.Ordinal))
                {
                    // 同じ実Shaderを、照明の変動を持たない発光パネルとして観測する。
                    // UVの線が折れる元の症状を、露出や街の光源の変動と分離する。
                    material.SetVector("_AsteriaStructure", new Vector4(3, 1, 0, 1));
                    material.SetVector("_AsteriaStructureColor", Vector4.zero);
                    emission = new Texture2D(8, 8, TextureFormat.RGBA32, false, true);
                    emission.filterMode = FilterMode.Bilinear;
                    var pixels = new Color[64];
                    for (int y = 0; y < 8; y++)
                        for (int x = 0; x < 8; x++) pixels[y * 8 + x] = new Color(x / 7f, y / 7f, (x % 2), 1);
                    emission.SetPixels(pixels);
                    emission.Apply();
                    material.SetTexture("_ShipEmissionMap", emission);
                    mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
                }
                int pass = material.FindPass("ForwardLit");
                Assert.That(pass, Is.GreaterThanOrEqualTo(0), path);
                ShaderUtil.CompilePass(material, pass, true);
                Directory.CreateDirectory(Folder);
                foreach (float height in new[] { -0.25f, 0.25f })
                {
                Matrix4x4 model = Matrix4x4.TRS(new Vector3(0.15f, -height, 2.4f), Quaternion.Euler(0, 55, 0), Vector3.one);
                string label = Path.GetFileNameWithoutExtension(path) + (baselineControl ? "_before" : "");
                Color32[] standard = Render(material, mesh, model, pass, 0, false, label, height);
                Color32[] radial = Render(material, mesh, model, pass, 0, true, label, height);
                long sum = 0;
                int covered = 0;
                for (int i = 0; i < standard.Length; i++)
                {
                    Color32 a = standard[i], b = radial[i];
                    if (Math.Max(a.r, Math.Max(a.g, a.b)) > 8) covered++;
                    sum += Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b);
                }
                double mean = sum / (Size * Size * 3.0 * 255);
                string evidence = $"{label} height={height} covered={covered} mean={mean:R}";
                File.AppendAllText(Folder + "/metrics.txt", evidence + Environment.NewLine);
                Assert.That(covered, Is.GreaterThan(500), evidence + ": 対象面が写っていません");
                if (baselineControl) Assert.That(mean, Is.GreaterThan(0.003), evidence + ": 元の補間の歪みを検出できません");
                else Assert.That(mean, Is.LessThan(0.003), evidence);
                }
            }
            finally
            {
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(material);
                if (emission != null) Object.DestroyImmediate(emission);
                if (baselineControl) Object.DestroyImmediate(shader);
                ShaderUtil.allowAsyncCompilation = async;
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ChangedHandwrittenShadersCompileEveryPass(bool surfaceKeywords)
        {
            string[] paths = {
                Shaders + "CosmicPlanetLit.shader", Shaders + "CosmicMicroLit.shader", Shaders + "CosmicSpacetimeGrid.shader",
                Shaders + "CosmicGasGiant.shader", Shaders + "CosmicStarSurface.shader",
                "Assets/Omni/Demos/EarthToMoon/Shaders/EarthTerrainVG.shader",
                "Assets/Omni/Demos/Shared/Moon/Shaders/LunarTerrainVG.shader",
                "Assets/Omni/Demos/SolarSystem/Shaders/SolarTerrainLit.shader",
                "Assets/Omni/Demos/SolarSystem/Shaders/SolarBodyLit.shader",
                "Assets/Omni/Demos/SolarSystem/Shaders/SolarRing.shader",
                "Assets/Developer/Prototypes/VirtualGeometry/Shaders/RadialScaledPlane.shader",
                "Assets/Developer/Prototypes/VirtualGeometry/Demo/Shaders/BallLit.shader",
                "Assets/Developer/Prototypes/Asteria/Shaders/AsteriaStructure.shader"
            };
            bool async = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            try
            {
                foreach (string path in paths)
                {
                    Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
                    // Is.Not.Null は使わない(EntityId が 0 の生きた物を null と判定するため。上の試験と同じ)。
                    Assert.That(shader != null, Is.True, path);
                    var material = new Material(shader);
                    try
                    {
                        if (surfaceKeywords)
                            foreach (string keyword in new[] { "_NORMALMAP", "_ALPHATEST_ON" })
                            {
                                var local = shader.keywordSpace.FindKeyword(keyword);
                                if (local.isValid) material.SetKeyword(local, true);
                            }
                        for (int pass = 0; pass < material.passCount; pass++) ShaderUtil.CompilePass(material, pass, true);
                        var errors = new List<string>();
                        foreach (var message in ShaderUtil.GetShaderMessages(shader))
                            if (message.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                                errors.Add(message.file + ":" + message.line + " " + message.message);
                        Assert.That(errors, Is.Empty, path + " " + string.Join(" | ", errors));
                        // 実行時にScene BRGが使うsidecarも最新の元Shaderから作り、全passのDOTS variantを確認する。
                        Assert.That(Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.TryEnsureBrgShader(
                            shader, out Shader brg, out string reason), Is.True, path + ": " + reason);
                        var keywords = new List<string>(material.shaderKeywords) { "DOTS_INSTANCING_ON" };
                        var subshader = ShaderUtil.GetShaderData(brg).GetSubshader(0);
                        var original = ShaderUtil.GetShaderData(shader).GetSubshader(0);
                        Assert.That(subshader.PassCount, Is.EqualTo(original.PassCount), path + ": BRGがpassを落としています。");
                        for (int pass = 0; pass < subshader.PassCount; pass++)
                        {
                            Assert.That(subshader.GetPass(pass).Name, Is.EqualTo(original.GetPass(pass).Name), path);
                            foreach (var stage in new[] { UnityEditor.Rendering.ShaderType.Vertex, UnityEditor.Rendering.ShaderType.Fragment })
                            {
                                var compiled = subshader.GetPass(pass).CompileVariant(stage, keywords.ToArray(),
                                    UnityEditor.Rendering.ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64);
                                Assert.That(compiled.Success, Is.True, path + " BRG " + subshader.GetPass(pass).Name + " " + stage + ": " +
                                    string.Join(" | ", Array.ConvertAll(compiled.Messages, message => message.message)));
                            }
                        }
                    }
                    finally { Object.DestroyImmediate(material); }
                }
            }
            finally { ShaderUtil.allowAsyncCompilation = async; }
        }

        [TestCase("CosmicPlanetLit", 3, false)]
        [TestCase("CosmicMicroLit", 2, false)]
        [TestCase("CosmicSpacetimeGrid", 0, true)]
        public void SurfaceMatchesStandardAtDifferentEyeHeights(string name, int debug, bool grid)
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(Shaders + name + ".shader");
            Assert.That(shader, Is.Not.Null);
            bool async = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            var material = new Material(shader);
            Mesh mesh = CreateQuad(grid);
            try
            {
                material.SetVector("_CosmicBody", Vector4.zero);
                material.SetVector("_CosmicP0", new Vector4(0.3f, 0.7f, 1, 1));
                material.SetVector("_CosmicP1", new Vector4(0.1f, 12, 0.1f, 0.05f));
                material.SetVector("_CosmicP2", new Vector4(3, 1, 8, 1));
                material.SetVector("_CosmicP3", new Vector4(1, 0, 0, 0));
                if (!grid) material.SetVector("_CosmicP3", Vector4.zero);
                int pass = material.FindPass("ForwardLit");
                Assert.That(pass, Is.GreaterThanOrEqualTo(0));
                ShaderUtil.CompilePass(material, pass, true);
                Assert.That(ShaderUtil.ShaderHasError(shader), Is.False, name);
                Directory.CreateDirectory(Folder);
                foreach (float height in new[] { -0.25f, 0.25f })
                {
                    Matrix4x4 model = Matrix4x4.TRS(new Vector3(0.15f, -height, 2.4f),
                        grid ? Quaternion.Euler(70, 15, 0) : Quaternion.Euler(0, 55, 0), Vector3.one);
                    Color32[] standard = Render(material, mesh, model, pass, debug, false, name, height);
                    Color32[] radial = Render(material, mesh, model, pass, debug, true, name, height);
                    long sum = 0;
                    int covered = 0;
                    for (int i = 0; i < standard.Length; i++)
                    {
                        Color32 a = standard[i], b = radial[i];
                        if (Math.Max(a.r, Math.Max(a.g, a.b)) > 8) covered++;
                        sum += Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b);
                    }
                    double mean = sum / (Size * Size * 3.0 * 255);
                    string evidence = $"{name} height={height} covered={covered} mean={mean:R}";
                    File.AppendAllText(Folder + "/metrics.txt", evidence + Environment.NewLine);
                    Assert.That(covered, Is.GreaterThan(500), evidence + ": 対象面が写っていません");
                    Assert.That(mean, Is.LessThan(0.003), evidence);
                }
            }
            finally
            {
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(material);
                ShaderUtil.allowAsyncCompilation = async;
            }
        }

        private static Mesh CreateQuad(bool grid)
        {
            var mesh = new Mesh();
            mesh.vertices = grid
                ? new[] { new Vector3(-0.9f, 0, -0.9f), new Vector3(0.9f, 0, -0.9f), new Vector3(0.9f, 0, 0.9f), new Vector3(-0.9f, 0, 0.9f) }
                : new[] { new Vector3(-0.9f, -0.9f, 0), new Vector3(0.9f, -0.9f, 0), new Vector3(0.9f, 0.9f, 0), new Vector3(-0.9f, 0.9f, 0) };
            mesh.uv = new[] { Vector2.zero, new Vector2(1f / 256, 0), Vector2.one / 256, new Vector2(0, 1f / 256) };
            mesh.normals = new[] { new Vector3(-0.6f, -0.3f, -1).normalized, new Vector3(0.6f, -0.3f, -1).normalized,
                new Vector3(0.6f, 0.3f, -1).normalized, new Vector3(-0.6f, 0.3f, -1).normalized };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            return mesh;
        }

        private static Color32[] Render(Material material, Mesh mesh, Matrix4x4 model, int pass,
            int debug, bool radial, string label, float height)
        {
            var target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var readback = new Texture2D(Size, Size, TextureFormat.RGBA32, false, true);
            var command = new CommandBuffer();
            RenderTexture previous = RenderTexture.active;
            var vectors = new Dictionary<string, Vector4>();
            foreach (string key in new[] { "unity_OrthoParams", "_CosmicTime", "_WorldSpaceCameraPos", "_MoonSun",
                "_MainLightPosition", "_MainLightColor", "_CosmicKeyLight", "_PlanetTileSlice", "_PlanetCellUp",
                "_AsteriaSunColor", "_AsteriaSunDirection", "_AsteriaLandmarkGlow", "_AsteriaCameraPlanet" })
                vectors.Add(key, Shader.GetGlobalVector(key));
            var matrices = new Dictionary<string, Matrix4x4>();
            foreach (string key in new[] { "unity_MatrixV", "glstate_matrix_projection", "unity_MatrixVP" })
                matrices.Add(key, Shader.GetGlobalMatrix(key));
            float previousDebug = Shader.GetGlobalFloat("_CosmicDebugView");
            Vector4[] previousState = Shader.GetGlobalVectorArray("_CosmicState") ?? Array.Empty<Vector4>();
            Vector4[] previousSun = Shader.GetGlobalVectorArray("_SolarSun") ?? Array.Empty<Vector4>();
            try
            {
                target.Create();
                Matrix4x4 projection = Matrix4x4.Perspective(55, 1, 0.01f, 100);
                Matrix4x4 view = Matrix4x4.Scale(new Vector3(1, 1, -1));
                command.SetRenderTarget(target);
                command.SetViewport(new Rect(0, 0, Size, Size));
                command.SetViewProjectionMatrices(view, projection);
                command.ClearRenderTarget(true, true, Color.black, 1);
                command.SetGlobalVector("unity_OrthoParams", Vector4.zero);
                command.SetGlobalVector("_WorldSpaceCameraPos", Vector4.zero);
                command.SetGlobalVector("_CosmicTime", new Vector4(1, 0, 0, 0));
                command.SetGlobalFloat("_CosmicDebugView", debug);
                Vector4 sun = new Vector4(0.2f, 0.4f, -1, 1);
                command.SetGlobalVector("_MoonSun", sun);
                command.SetGlobalVector("_CosmicKeyLight", sun);
                command.SetGlobalVector("_MainLightPosition", sun);
                command.SetGlobalVector("_MainLightColor", Vector4.one);
                command.SetGlobalVector("_PlanetTileSlice", new Vector4(-1, 0, 0, 0));
                command.SetGlobalVector("_PlanetCellUp", new Vector4(0, 0, -1, 10));
                command.SetGlobalVector("_AsteriaSunColor", Vector4.one);
                command.SetGlobalVector("_AsteriaSunDirection", new Vector4(0, -1, 0, 0));
                command.SetGlobalVector("_AsteriaLandmarkGlow", Vector4.one);
                command.SetGlobalVector("_AsteriaCameraPlanet", new Vector4(0, 10, 0, 1));
                // SolarShading.hlslの_SolarSun[32]と同じ容量を使う。Unityのglobal配列は初回設定後に拡張できない。
                var suns = new Vector4[32];
                for (int i = 0; i < suns.Length; i++) suns[i] = sun;
                command.SetGlobalVectorArray("_SolarSun", suns);
                var states = new Vector4[64];
                states[0] = Vector4.one;
                command.SetGlobalVectorArray("_CosmicState", states);
                var block = new MaterialPropertyBlock();
                block.SetFloat("_RadialGlobal_UseRadialTransform", radial ? 1 : 0);
                block.SetFloat("_RadialGlobal_Mode", 0);
                block.SetFloat("_RadialGlobal_RadialScale", 1);
                block.SetFloat("_RadialGlobal_Log2ViewScale", 3.321928f);
                block.SetVector("_RadialGlobal_RadialTransformRelative", model.GetColumn(3));
                block.SetVector("_RadialGlobal_RadialTransformExponents", Vector4.zero);
                block.SetVector("_RadialGlobal_EyeRelative", Vector4.zero);
                block.SetFloat("_RadialGlobal_EyeRelativeExponent", 0);
                for (int row = 0; row < 3; row++)
                {
                    block.SetVector("_RadialGlobal_RadialTransformBasisRow" + row, model.GetRow(row));
                    block.SetVector("_RadialGlobal_RadialTransformNormalRow" + row, model.GetRow(row));
                }
                block.SetVector("_RadialGlobal_ViewRow0", new Vector4(1, 0, 0, 0));
                block.SetVector("_RadialGlobal_ViewRow1", new Vector4(0, 1, 0, 0));
                block.SetVector("_RadialGlobal_ViewRow2", new Vector4(0, 0, -1, 0));
                // DrawMesh は Renderer の主光源マスクを設定しない。URP の非クラスタ経路でも主光源を有効にする。
                block.SetVector("unity_LightData", new Vector4(0, 0, 1, 0));
                command.DrawMesh(mesh, model, material, 0, pass, block);
                Graphics.ExecuteCommandBuffer(command);
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
                readback.Apply();
                File.WriteAllBytes($"{Folder}/{label}_{height}_{(radial ? "radial" : "standard")}.png", readback.EncodeToPNG());
                return readback.GetPixels32();
            }
            finally
            {
                foreach (var pair in vectors) Shader.SetGlobalVector(pair.Key, pair.Value);
                foreach (var pair in matrices) Shader.SetGlobalMatrix(pair.Key, pair.Value);
                Shader.SetGlobalFloat("_CosmicDebugView", previousDebug);
                Shader.SetGlobalVectorArray("_CosmicState", previousState.Length > 0 ? previousState : new Vector4[64]);
                Shader.SetGlobalVectorArray("_SolarSun", previousSun.Length > 0 ? previousSun : new Vector4[32]);
                RenderTexture.active = previous;
                command.Dispose();
                target.Release();
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(readback);
            }
        }
    }
}
