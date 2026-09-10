using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>実GPUで最前面と背後の層、粗い交差面のピクセル深度を検証します。</summary>
    public sealed class LogDepthGpuTests
    {
        private enum DiagnosticRenderState
        {
            Normal,
            ZTestAlways,
            CullOff,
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
            const string path = "Assets/Omni/Generated/User/com.unity.render-pipelines.universal/Shaders/Lit.shader";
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
            const string path = "Assets/Omni/Generated/User/com.unity.render-pipelines.universal/Shaders/Lit.shader";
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
        [TestCase(false, "Assets/Omni/Generated/User/com.unity.render-pipelines.universal/Shaders/Lit.shader")]
        [TestCase(true, "Assets/Omni/Generated/User/com.unity.render-pipelines.universal/Shaders/Lit.shader")]
        public void GeneratedLit_AgreesWithPicker(bool reverse, string shaderPath)
        {
            var picking = Render(true, false, reverse, 0, true, false, 6);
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
            const string path = "Assets/Omni/Generated/User/com.unity.render-pipelines.universal/Shaders/Lit.shader";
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

        private static int Channel(Color32 value,int channel)=>channel==0?value.r:channel==1?value.g:value.b;

        [TestCase("DepthOnly", false, true)]
        [TestCase("DepthNormals", false, true)]
        [TestCase("DepthNormals", true, true)]
        [TestCase("DepthNormals", true, false)]
        public void SceneCubeSnapshot_DepthPrimingEqualPreservesCoverage(string depthPass, bool renderingLayers, bool depth32)
        {
            // 回帰時のCube、M=2^166、見下ろし視点。Scene/Logs/現在のEditor状態へ依存しない。
            var packet = JsonUtility.FromJson<CameraPacket>(File.ReadAllText(
                "Assets/Omni/Editor/Manager/Tests/DepthPrimingSceneCube.json"));
            const string path = "Assets/Omni/Generated/User/com.unity.render-pipelines.universal/Shaders/Lit.shader";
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
                "Assets/Omni/Editor/Manager/Tests/DepthPrimingSceneCube.json"));
            const string path = "Assets/Omni/Generated/User/com.unity.render-pipelines.universal/Shaders/Lit.shader";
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

        private static Color32[] Render(bool radial,bool ortho,bool reverse,int excluded,bool crossing,bool visible=false,float centerX=0,string shaderPath=null,string depthPass=null,bool closeSmooth=false,bool depth32=false,CameraPacket packet=null,bool inconsistentDepth=false,bool renderingLayers=false,int encodedExponent=0,float depthOverride=float.NaN,DiagnosticRenderState diagnostic=DiagnosticRenderState.Normal,bool forceUnlitColor=false,float log2ViewScale=0f)
        {
            Assert.That(SystemInfo.graphicsDeviceType,Is.Not.EqualTo(GraphicsDeviceType.Null));
            var shader=shaderPath==null?Shader.Find(visible?"Omni/RadialGlobalLit":"Hidden/Omni/RadialGpuPicker"):AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            Assert.That(shader,Is.Not.Null);
            // DrawMesh does not apply URP's RenderStateBlock. Reproduce Forced priming's
            // actual Equal/ZWrite Off state in an in-memory copy of the generated shader.
            Shader temporaryShader = null;
            if (depthPass != null || diagnostic != DiagnosticRenderState.Normal)
            {
                string source = File.ReadAllText(shaderPath)
                    .Replace("Shader \"Omni/Radial/", "Shader \"Hidden/Omni/LogDepthTest/");
                if (depthPass != null)
                    source = source.Replace("ZWrite[_ZWrite]", "ZWrite Off\n            ZTest Equal");
                if (diagnostic == DiagnosticRenderState.ZTestAlways)
                    source = source.Replace("ZWrite[_ZWrite]", "ZWrite Off\n            ZTest Always");
                else if (diagnostic == DiagnosticRenderState.CullOff)
                    source = source.Replace("Cull[_Cull]", "Cull Off");
                temporaryShader = ShaderUtil.CreateShaderAsset(source);
                shader = temporaryShader;
            }
            Assert.That(ShaderUtil.ShaderHasError(shader),Is.False,"Picker shader compilation");
            var material=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
            if(visible)material.EnableKeyword("_EMISSION");
            if (packet != null) material.DisableKeyword("_EMISSION");
            if (forceUnlitColor) material.EnableKeyword("_EMISSION");
            int width = packet != null ? 651 : 128, height = packet != null ? 915 : 128;
            var target=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            if (depth32) target.depthStencilFormat = UnityEngine.Experimental.Rendering.GraphicsFormat.D32_SFloat_S8_UInt;
            var readback=new Texture2D(width,height,TextureFormat.RGBA32,false,true);
            var mesh=new Mesh {vertices=new[]{new Vector3(-8,-8,0),new Vector3(8,-8,0),new Vector3(8,8,0),new Vector3(-8,8,0)},triangles=new[]{0,2,1,0,3,2}};
            mesh.normals=new[]{Vector3.back,Vector3.back,Vector3.back,Vector3.back};
            if (closeSmooth)
                mesh.vertices = new[] { new Vector3(-0.4f,-0.4f,0), new Vector3(0.4f,-0.4f,0), new Vector3(0.4f,0.4f,0), new Vector3(-0.4f,0.4f,0) };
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
            foreach(string name in new[]{"_MainLightPosition","_MainLightColor","_SelectionID"})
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
                if (packet != null)
                {
                    command.SetGlobalVector("_MainLightPosition", new Vector4(0, 1, 0, 0));
                    command.SetGlobalVector("_MainLightColor", new Vector4(2, 2, 2, 1));
                }
                material.SetInt("_OmniPickerCull",0);
                material.SetInt("_OmniPickerZTest",(int)CompareFunction.LessEqual);
                int count=packet != null?1:crossing?2:3;
                int prepass = depthPass == null ? -1 : material.FindPass(depthPass);
                if (depthPass != null) Assert.That(prepass, Is.GreaterThanOrEqualTo(0), depthPass);
                for (int phase = 0; phase < (depthPass == null ? 1 : 2); phase++)
                {
                if (renderingLayers)
                {
                    if (phase == 0) command.EnableShaderKeyword("_WRITE_RENDERING_LAYERS");
                    else command.DisableShaderKeyword("_WRITE_RENDERING_LAYERS");
                }
                if (phase == 1) command.ClearRenderTarget(false, true, Color.black);
                int pass = depthPass != null && phase == 0 ? prepass : 0;
                for(int step=0;step<count;step++)
                {
                    int i=reverse?count-1-step:step;
                    if(!crossing&&i<excluded)continue;
                    Color color=crossing?(i==0?Color.red:Color.blue):(i==0?Color.red:i==1?Color.green:Color.blue);
                    float depth = float.IsNaN(depthOverride)
                        ? closeSmooth ? 0.5f : crossing ? 20f : 20f + 10f * i
                        : depthOverride;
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
                    block.SetFloat("_RadialGlobal_Mode",closeSmooth?0:2);
                    block.SetFloat("_RadialGlobal_LinearRadius",10);
                    block.SetFloat("_RadialGlobal_RadialScale",1);
                    block.SetFloat("_RadialGlobal_Log2ViewScale",log2ViewScale);
                    block.SetVector("_RadialGlobal_RadialTransformRelative",new Vector4(centerX / packetScale,0,depth / packetScale,0));
                    block.SetVector("_RadialGlobal_RadialTransformExponents",new Vector4(encodedExponent,encodedExponent,0,0));
                    block.SetVector("_RadialGlobal_RadialTransformBasisRow0",basis0);
                    block.SetVector("_RadialGlobal_RadialTransformBasisRow1",basis1);
                    block.SetVector("_RadialGlobal_RadialTransformBasisRow2",basis2);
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
                    command.DrawMesh(mesh,packet != null ? packet.ObjectMatrix : Matrix4x4.TRS(new Vector3(centerX,0,depth),Quaternion.identity,Vector3.one),material,0,pass,block);
                }
                }
                Graphics.ExecuteCommandBuffer(command);
                RenderTexture.active=target;
                readback.ReadPixels(new Rect(0,0,width,height),0,0);readback.Apply();
                Directory.CreateDirectory("Temp/OmniLogDepthVerification");
                File.WriteAllBytes($"Temp/OmniLogDepthVerification/gpu-{radial}-{ortho}-{reverse}-{excluded}-{crossing}-{visible}-{centerX}-{depthPass ?? "no-prepass"}-layers{renderingLayers}-d32{depth32}-negative{inconsistentDepth}-e{encodedExponent}-{diagnostic}-{(shaderPath == null ? "dedicated" : shaderPath.Contains("/BRG/") ? "brg-sidecar" : "generated-lit")}.png",readback.EncodeToPNG());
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
                if (temporaryShader != null) Object.DestroyImmediate(temporaryShader);
            }
        }
    }
}
