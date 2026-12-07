using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace VirtualGeometry.Omni.Editor{
    /// <summary>確認用に camera を撮る。実際の URP の StandardRequest で描画し、同期の ReadPixels で読む(確認専用。毎 frame 使うものではない)。</summary>
    public static class ScaleComparisonCapture{
        public static Texture2D Capture(Camera source,int width,int height){
            RenderTexture target=RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear,1);
            RenderTexture previous=RenderTexture.active;
            RenderTexture oldTarget=source.targetTexture;
            try{
                source.targetTexture=target;
                RenderPipeline.StandardRequest request=new RenderPipeline.StandardRequest{destination=target};
                if(!RenderPipeline.SupportsRenderRequest(source,request)){
                    throw new InvalidOperationException("Active pipeline does not support StandardRequest.");
                }
                RenderPipeline.SubmitRenderRequest(source,request);
                RenderTexture.active=target;
                Texture2D result=new Texture2D(width,height,TextureFormat.RGBA32,false,true);
                result.ReadPixels(new Rect(0,0,width,height),0,0);
                result.Apply();
                return result;
            }finally{
                source.targetTexture=oldTarget;
                RenderTexture.active=previous;
                RenderTexture.ReleaseTemporary(target);
            }
        }
    }
}
