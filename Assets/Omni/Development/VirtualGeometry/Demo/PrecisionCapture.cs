using System;
using System.Collections;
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
        /// <summary>
        /// 非同期の読み戻し版（WebGPU は同期の ReadPixels を持たない）。StartCoroutine か <c>yield return</c> で動かす。終わると done に画像（失敗は null）を渡す。
        /// 行の並びは <see cref="Capture"/> と同じ（Editor の DX12 で、同じ画面の 2 つの画像が画素ごとに一致することを precision-check:vo の READBACK で確かめた）。
        /// </summary>
        public static IEnumerator CaptureAsync(Camera source,int width,int height,Action<Texture2D> done){
            RenderTexture target=RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear,1);
            RenderTexture oldTarget=source.targetTexture;
            AsyncGPUReadbackRequest readback;
            try{
                source.targetTexture=target;
                var request=new RenderPipeline.StandardRequest{destination=target};
                if(!RenderPipeline.SupportsRenderRequest(source,request)){
                    throw new InvalidOperationException("Active pipeline does not support StandardRequest.");
                }
                RenderPipeline.SubmitRenderRequest(source,request);
                readback=AsyncGPUReadback.Request(target,0,TextureFormat.RGBA32);
            }finally{
                source.targetTexture=oldTarget;
            }
            while(!readback.done){yield return null;}
            Texture2D result=null;
            if(!readback.hasError){
                Unity.Collections.NativeArray<byte> data=readback.GetData<byte>();
                var bytes=new byte[data.Length];
                data.CopyTo(bytes);
                var flipped=bytes;
                result=new Texture2D(width,height,TextureFormat.RGBA32,false,true);
                result.LoadRawTextureData(flipped);
                result.Apply();
            }
            RenderTexture.ReleaseTemporary(target);
            done(result);
        }
    }
}
