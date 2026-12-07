using System;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace VirtualGeometry.World.Tests{
    /// <summary>EditModeの完了通知をUIの前面状態に依存させず、実SRP queueへ提出する検証専用driver。</summary>
    [SetUpFixture]
    public sealed class WorldGpuSubmissionFrames{
        private Scene preview;private Camera camera;private RenderTexture target;private bool pumping;private double nextFrame;private int frames;
        [OneTimeSetUp] public void Start(){
            if(!SystemInfo.supportsComputeShaders||!SystemInfo.supportsAsyncGPUReadback||GraphicsSettings.currentRenderPipeline==null){return;}
            preview=EditorSceneManager.NewPreviewScene();var go=new GameObject("VG test GPU submission"){hideFlags=HideFlags.HideAndDontSave};SceneManager.MoveGameObjectToScene(go,preview);
            camera=go.AddComponent<Camera>();camera.enabled=false;camera.cullingMask=0;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;
            target=new RenderTexture(16,16,24){hideFlags=HideFlags.HideAndDontSave};target.Create();EditorApplication.update+=Pump;
        }
        private void Pump(){
            if(pumping||camera==null||EditorApplication.isCompiling||EditorApplication.timeSinceStartup<nextFrame){return;}
            nextFrame=EditorApplication.timeSinceStartup+.05;pumping=true;
            try{
                var request=new RenderPipeline.StandardRequest{destination=target,isPreview=true};
                if(RenderPipeline.SupportsRenderRequest(camera,request)){RenderPipeline.SubmitRenderRequest(camera,request);frames++;}
                // Editorのswapchain presentを待たず、記録済みcommandをdriverへ提出する（完了の同期待ちはしない）。
                GL.Flush();
            }finally{pumping=false;}
        }
        [OneTimeTearDown] public void Stop(){
            EditorApplication.update-=Pump;TestContext.Out.WriteLine("VG EditMode SRP submission frames="+frames);
            if(target!=null){target.Release();UnityEngine.Object.DestroyImmediate(target);}if(preview.IsValid()){EditorSceneManager.ClosePreviewScene(preview);}camera=null;target=null;
        }
    }
}
