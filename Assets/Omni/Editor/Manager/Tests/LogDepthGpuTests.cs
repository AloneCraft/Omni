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
        private static int Channel(Color32 value,int channel)=>channel==0?value.r:channel==1?value.g:value.b;

        private static Color32[] Render(bool radial,bool ortho,bool reverse,int excluded,bool crossing,bool visible=false,float centerX=0,string shaderPath=null)
        {
            Assert.That(SystemInfo.graphicsDeviceType,Is.Not.EqualTo(GraphicsDeviceType.Null));
            var shader=shaderPath==null?Shader.Find(visible?"Omni/RadialGlobalLit":"Hidden/Omni/RadialGpuPicker"):AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            Assert.That(shader,Is.Not.Null);
            Assert.That(ShaderUtil.ShaderHasError(shader),Is.False,"Picker shader compilation");
            var material=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
            if(visible)material.EnableKeyword("_EMISSION");
            var target=new RenderTexture(128,128,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            var readback=new Texture2D(128,128,TextureFormat.RGBA32,false,true);
            var mesh=new Mesh {vertices=new[]{new Vector3(-8,-8,0),new Vector3(8,-8,0),new Vector3(8,8,0),new Vector3(-8,8,0)},triangles=new[]{0,2,1,0,3,2}};
            mesh.normals=new[]{Vector3.back,Vector3.back,Vector3.back,Vector3.back};
            var command=new CommandBuffer();
            var previous=RenderTexture.active;
            bool previousAsync=ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation=false;
            Vector4 previousOrtho=Shader.GetGlobalVector("unity_OrthoParams");
            try
            {
                target.Create();
                Matrix4x4 projection=ortho?Matrix4x4.Ortho(-15,15,-15,15,0.1f,1000):Matrix4x4.Perspective(60,1,0.1f,1000);
                Matrix4x4 gpu=GL.GetGPUProjectionMatrix(projection,true);
                Matrix4x4 view=Matrix4x4.Scale(new Vector3(1,1,-1));
                command.SetRenderTarget(target);
                command.SetViewport(new Rect(0,0,128,128));
                command.SetViewProjectionMatrices(view,projection);
                command.ClearRenderTarget(true,true,Color.black,1.0f);
                command.SetGlobalVector("unity_OrthoParams",new Vector4(30,30,0,ortho?1:0));
                material.SetInt("_OmniPickerCull",0);
                material.SetInt("_OmniPickerZTest",(int)CompareFunction.LessEqual);
                int count=crossing?2:3;
                for(int step=0;step<count;step++)
                {
                    int i=reverse?count-1-step:step;
                    if(!crossing&&i<excluded)continue;
                    Color color=crossing?(i==0?Color.red:Color.blue):(i==0?Color.red:i==1?Color.green:Color.blue);
                    float depth=crossing?20:20+10*i;
                    Matrix4x4 rotation=Matrix4x4.Rotate(crossing?Quaternion.Euler(0,i==0?35:-35,0):Quaternion.identity);
                    var block=new MaterialPropertyBlock();
                    block.SetVector("_SelectionID",color);
                    block.SetColor("_BaseColor",Color.black);
                    block.SetColor("_EmissionColor",color);
                    command.SetGlobalVector("_SelectionID",color);
                    block.SetMatrix("_OmniPickerProjection",gpu);
                    block.SetMatrix("_OmniPickerViewProjection",gpu*view);
                    block.SetFloat("_RadialGlobal_UseRadialTransform",radial?1:0);
                    block.SetFloat("_RadialGlobal_Mode",2);
                    block.SetFloat("_RadialGlobal_LinearRadius",10);
                    block.SetFloat("_RadialGlobal_RadialScale",1);
                    block.SetFloat("_RadialGlobal_Log2ViewScale",0);
                    block.SetVector("_RadialGlobal_RadialTransformRelative",new Vector4(centerX,0,depth,0));
                    block.SetVector("_RadialGlobal_RadialTransformExponents",Vector4.zero);
                    block.SetVector("_RadialGlobal_RadialTransformBasisRow0",rotation.GetRow(0));
                    block.SetVector("_RadialGlobal_RadialTransformBasisRow1",rotation.GetRow(1));
                    block.SetVector("_RadialGlobal_RadialTransformBasisRow2",rotation.GetRow(2));
                    block.SetVector("_RadialGlobal_EyeRelative",Vector4.zero);
                    block.SetFloat("_RadialGlobal_EyeRelativeExponent",0);
                    block.SetVector("_RadialGlobal_ViewRow0",new Vector4(1,0,0,0));
                    block.SetVector("_RadialGlobal_ViewRow1",new Vector4(0,1,0,0));
                    block.SetVector("_RadialGlobal_ViewRow2",new Vector4(0,0,-1,0));
                    command.DrawMesh(mesh,Matrix4x4.TRS(new Vector3(centerX,0,depth),Quaternion.identity,Vector3.one),material,0,0,block);
                }
                Graphics.ExecuteCommandBuffer(command);
                RenderTexture.active=target;
                readback.ReadPixels(new Rect(0,0,128,128),0,0);readback.Apply();
                Directory.CreateDirectory("Temp/OmniLogDepthVerification");
                File.WriteAllBytes($"Temp/OmniLogDepthVerification/gpu-{radial}-{ortho}-{reverse}-{excluded}-{crossing}-{visible}-{centerX}-{(shaderPath == null ? "dedicated" : shaderPath.Contains("/BRG/") ? "brg-sidecar" : "generated-lit")}.png",readback.EncodeToPNG());
                return readback.GetPixels32();
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation=previousAsync;
                Shader.SetGlobalVector("unity_OrthoParams",previousOrtho);
                RenderTexture.active=previous;command.Dispose();target.Release();
                Object.DestroyImmediate(target);Object.DestroyImmediate(readback);Object.DestroyImmediate(material);Object.DestroyImmediate(mesh);
            }
        }
    }
}
