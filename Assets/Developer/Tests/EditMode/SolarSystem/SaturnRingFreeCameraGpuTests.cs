using System;
using System.IO;
using NUnit.Framework;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.SolarSystem.Tests
{
    /// <summary>Travel/選択/Directorを持たないcameraを公式camera packet経路へ接続する描画試験。</summary>
    public sealed class SaturnRingFreeCameraGpuTests
    {
        [Test]
        public void CameraWithoutTourStateDrawsFixedGrainsAtTheRingAndStopsOutsideTheLayer()
        {
            var preview = EditorSceneManager.NewPreviewScene();
            var go = new GameObject("Saturn free camera owned fixture"); SceneManager.MoveGameObjectToScene(go, preview);
            var camera = go.AddComponent<Camera>(); camera.scene = preview; camera.cullingMask = 1 << 31; camera.fieldOfView = 60;
            camera.transform.rotation = Quaternion.Euler(18, 0, 0); camera.nearClipPlane = .01f; camera.farClipPlane = 10000;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.black;
            go.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = false;
            var rt = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear); rt.Create(); camera.targetTexture = rt;
            var renderer = SolarSaturnRingRenderer.ForEditGame(camera, () => true);
            var positions = new Omni.Logical.Vector3[SolarBodies.Count];
            for (int i = 0; i < positions.Length; i++) { positions[i] = SolarSystemMath.Vector(1e13 + i * 1e11, 1e13, 1e13); }
            var center = SolarSystemMath.Vector(-1e8, -12, 0); positions[(int)SolarBody.Saturn] = center;
            var frame=Matrix3.Identity;
            positions[(int)SolarBody.Sun] = SolarSystemMath.Vector(0, 149597870700, 0);
            Assert.That(SolarMinorLightingFrame.TryCreate(0, positions, 1, 0, out var lighting), Is.True);
            bool submitted = false;
            Action<ScriptableRenderContext, Camera> draw = (context, view) =>
            { if (view == camera) { submitted = renderer.TrySubmitEditGame(view, 31, center, frame, 0, lighting); } };
            RenderPipelineManager.beginCameraRendering += draw;
            try
            {
                camera.Render(); Assert.That(submitted, Is.True, renderer.LastFailure);
                Assert.That(renderer.LastSubmittedCount, Is.GreaterThan(0), renderer.LastStatus);
                Assert.That(VirtualizedGeometry.VirtualGeometryDiagnostics.LastPairedForwardDraws, Is.GreaterThan(0));
                var saved = RenderTexture.active; var image = new Texture2D(512, 512, TextureFormat.RGBAFloat, false, true);
                try
                {
                    RenderTexture.active = rt; image.ReadPixels(new Rect(0, 0, 512, 512), 0, 0); image.Apply(); int count = 0;
                    foreach (var pixel in image.GetPixels()) { if (pixel.r + pixel.g + pixel.b > .001) { count++; } }
                    Directory.CreateDirectory("TestResults/SaturnRingDistance/FreeCameraGpu");
                    File.WriteAllBytes("TestResults/SaturnRingDistance/FreeCameraGpu/no-tour.png", image.EncodeToPNG());
                    Assert.That(count, Is.GreaterThan(100), "Actual near/middle grain pixels required");
                }
                finally { RenderTexture.active = saved; UnityEngine.Object.DestroyImmediate(image); }
                // 環を見下ろす複数方向で、提出だけでなく実際の粒の画素を確認する。
                foreach(float pitch in new[]{-20f,0f,18f,60f})foreach(float yaw in new[]{0f,90f,180f,270f}){
                    camera.transform.rotation=Quaternion.Euler(pitch,yaw,0);camera.Render();
                    Assert.That(submitted,Is.True,$"pitch {pitch}, yaw {yaw}: {renderer.LastFailure}");
                    Assert.That(renderer.LastSubmittedCount,Is.GreaterThan(0),$"pitch {pitch}, yaw {yaw}");
                    if(pitch>=0)Assert.That(VirtualizedGeometry.VirtualGeometryDiagnostics.LastPairedForwardDraws,Is.GreaterThan(0),$"VG pitch {pitch}, yaw {yaw}");
                    var old=RenderTexture.active;var pixels=new Texture2D(512,512,TextureFormat.RGBAFloat,false,true);
                    try{RenderTexture.active=rt;pixels.ReadPixels(new Rect(0,0,512,512),0,0);pixels.Apply();int visible=0;
                        foreach(var pixel in pixels.GetPixels())if(pixel.r+pixel.g+pixel.b>.001)visible++;
                        Assert.That(visible,Is.GreaterThan(100),$"pitch {pitch}, yaw {yaw}: visible grain pixels");
                    }finally{RenderTexture.active=old;UnityEngine.Object.DestroyImmediate(pixels);}
                }
                // 実際の土星は傾きと自転を持つため、世界座標の方向を環固定座標と混同しない。
                foreach(var tilted in new[]{Matrix3.RotationX(.45)*Matrix3.RotationZ(.7),Matrix3.RotationX(-.55)*Matrix3.RotationZ(2.1)}){
                    frame=tilted;center=SolarSystemMath.Vector(frame*new Double3(-1e8,-12,0));positions[(int)SolarBody.Saturn]=center;
                    Assert.That(SolarMinorLightingFrame.TryCreate(0,positions,1,0,out lighting),Is.True);
                    foreach(float yaw in new[]{0f,90f,180f,270f}){
                        var localView=Quaternion.Euler(18,yaw,0);
                        camera.transform.rotation=Quaternion.LookRotation(SolarSystemMath.ToVector3(frame*SolarSystemMath.ToDouble3(localView*Vector3.forward)),
                            SolarSystemMath.ToVector3(frame*SolarSystemMath.ToDouble3(localView*Vector3.up)));
                        camera.Render();Assert.That(submitted,Is.True,$"tilted yaw {yaw}: {renderer.LastFailure}");
                        Assert.That(renderer.LastSubmittedCount,Is.GreaterThan(0),$"tilted yaw {yaw}");
                        Assert.That(VirtualizedGeometry.VirtualGeometryDiagnostics.LastPairedForwardDraws,Is.GreaterThan(0),$"VG tilted yaw {yaw}");
                        var old=RenderTexture.active;var pixels=new Texture2D(512,512,TextureFormat.RGBAFloat,false,true);
                        try{RenderTexture.active=rt;pixels.ReadPixels(new Rect(0,0,512,512),0,0);pixels.Apply();int visible=0;
                            foreach(var pixel in pixels.GetPixels())if(pixel.r+pixel.g+pixel.b>.001)visible++;
                            Assert.That(visible,Is.GreaterThan(100),$"tilted yaw {yaw}: visible grain pixels");
                        }finally{RenderTexture.active=old;UnityEngine.Object.DestroyImmediate(pixels);}
                    }
                }
                frame=Matrix3.Identity;camera.transform.rotation=Quaternion.Euler(18,0,0);
                center = SolarSystemMath.Vector(-1e8, -2000, 0);positions[(int)SolarBody.Saturn] = center;
                Assert.That(SolarMinorLightingFrame.TryCreate(0, positions, 1, 0, out lighting), Is.True);
                camera.Render();Assert.That(submitted,Is.True,renderer.LastFailure);Assert.That(renderer.LastMiddleBlockCount,Is.GreaterThan(0),"Resolved middle grains must survive outside the CPU near window");
                var previous=RenderTexture.active;var middleImage=new Texture2D(512,512,TextureFormat.RGBAFloat,false,true);
                try{
                    RenderTexture.active=rt;middleImage.ReadPixels(new Rect(0,0,512,512),0,0);middleImage.Apply();int middlePixels=0;
                    foreach(var pixel in middleImage.GetPixels()){if(pixel.r+pixel.g+pixel.b>.001)middlePixels++;}
                    File.WriteAllBytes("TestResults/SaturnRingDistance/FreeCameraGpu/middle-2000m.png",middleImage.EncodeToPNG());
                    Assert.That(middlePixels,Is.GreaterThan(100),"Actual GPU-generated 2D grain pixels required outside the CPU window");
                }finally{RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(middleImage);}
                center = SolarSystemMath.Vector(-1e8, -20000, 0); positions[(int)SolarBody.Saturn] = center;
                Assert.That(SolarMinorLightingFrame.TryCreate(0, positions, 1, 0, out lighting), Is.True);
                camera.Render(); Assert.That(renderer.LastStatus, Is.EqualTo("OutsideNearLayer")); Assert.That(renderer.LastSubmittedCount, Is.Zero);
            }
            finally
            {
                RenderPipelineManager.beginCameraRendering -= draw; renderer.Dispose(); camera.targetTexture = null;
                rt.Release(); UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(go); EditorSceneManager.ClosePreviewScene(preview);
            }
        }
    }
}
