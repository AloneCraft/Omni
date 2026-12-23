using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    public static class DepthBoundaryProbe
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        // Compare against zero in the depth unit itself. No camera, texture sampling or depth copy.
        // Report a bracket instead of assuming every driver rounds at exactly half a code.
        public static void Run()
        {
            Check(SystemInfo.usesReversedZBuffer && SystemInfo.IsFormatSupported(GraphicsFormat.D16_UNorm,GraphicsFormatUsage.Render),
                "Requires reversed Z and a renderable D16 attachment");
            var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Developer/Tests/EditMode/OmniManager/DepthBoundaryProbe.shader");
            Check(shader && shader.isSupported && !ShaderUtil.ShaderHasError(shader),"Missing probe shader");
            var material = new Material(shader);
            string folder = "TestResults/DepthBoundary/" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
            Directory.CreateDirectory(folder);
            File.WriteAllText(folder + "/device.txt", $"{Application.unityVersion} {SystemInfo.graphicsDeviceType} {SystemInfo.graphicsDeviceName} {SystemInfo.graphicsDeviceVersion}");
            using var csv = new StreamWriter(folder + "/boundary.csv");
            csv.WriteLine("path,lastZeroCode,firstNonzeroCode");
            var rt = new RenderTexture(new RenderTextureDescriptor(8192,1) {
                graphicsFormat=GraphicsFormat.R8G8B8A8_UNorm,depthStencilFormat=GraphicsFormat.D16_UNorm,msaaSamples=1 });
            try
            {
                Check(rt.Create() && rt.depthStencilFormat == GraphicsFormat.D16_UNorm,"Expected D16");
                for(int pass=0;pass<2;pass++)
                {
                    using var cmd = new CommandBuffer();
                    cmd.SetRenderTarget(rt);
                    cmd.ClearRenderTarget(true,true,Color.black,0);
                    cmd.DrawProcedural(Matrix4x4.identity,material,pass,MeshTopology.Triangles,8192*6);
                    cmd.DrawProcedural(Matrix4x4.identity,material,2,MeshTopology.Triangles,8192*6);
                    Graphics.ExecuteCommandBuffer(cmd);
                    var read = AsyncGPUReadback.Request(rt,0);
                    read.WaitForCompletion();
                    Check(!read.hasError,"Failed read");
                    var pixels=read.GetData<Color32>().ToArray();
                    int first=Array.FindIndex(pixels,c=>c.r>0);
                    Check(first>0 && pixels.Skip(first).All(c=>c.r==255),"Invalid transition");
                    string path = pass==0 ? "position" : "SV_Depth";
                    csv.WriteLine(FormattableString.Invariant($"{path},{(first-1)/4096.0:R},{first/4096.0:R}"));
                    Debug.Log($"D16 transition {SystemInfo.graphicsDeviceType} {SystemInfo.graphicsDeviceName} pass={pass} first={first} code={first/4096.0:R}");
                }
            }
            finally { rt.Release(); Object.DestroyImmediate(rt); Object.DestroyImmediate(material); }
            csv.Flush();
            Debug.Log($"D16 boundary saved {folder}");
        }
    }
}
