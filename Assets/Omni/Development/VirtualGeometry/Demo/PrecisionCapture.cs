using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace VirtualGeometry.Omni{
    /// <summary>
    /// camera の絵を、実際の URP の StandardRequest で描き、同期の ReadPixels で読む（精度シーンの測定用。毎フレーム使うものではない）。
    /// 画面の HUD（UI Toolkit）は camera の描画に含まれないので、3D の絵だけが得られる。
    /// </summary>
    public static class PrecisionCapture{
        public static Texture2D Capture(Camera source,int width,int height){
            RenderTexture target=RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear,1);
            RenderTexture previous=RenderTexture.active;
            RenderTexture oldTarget=source.targetTexture;
            try{
                source.targetTexture=target;
                var request=new RenderPipeline.StandardRequest{destination=target};
                if(!RenderPipeline.SupportsRenderRequest(source,request)){
                    throw new InvalidOperationException("Active pipeline does not support StandardRequest.");
                }
                RenderPipeline.SubmitRenderRequest(source,request);
                RenderTexture.active=target;
                var result=new Texture2D(width,height,TextureFormat.RGBA32,false,true);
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
