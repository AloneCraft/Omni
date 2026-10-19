using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace ParallaxMeasure.Editor{
    /// <summary>
    /// 視差の測定を Edit Mode で実行する(Scene を開かず、保存しない一時の測定台を使う)。開発用コマンド <c>parallax-measure:sweep</c> から呼ばれる。
    /// 結果は <c>TestResults/ParallaxMeasure/&lt;実行ID&gt;/</c> の report.txt・result.json・画像(目の高さごとの Off / Single / Pom と、Off との差の増幅)。
    /// </summary>
    public static class ParallaxMeasureChecks{
        public const string OutputRoot="TestResults/ParallaxMeasure";
        const int TempLayer=31;
        const int Width=640,Height=360;
        const int ImageWidth=960,ImageHeight=540;
        static readonly float[] Heights={0.1f,0.2f,0.5f,1f,2f};

        /// <summary>command: "sweep"(全体)または "quick"(目の高さ 0.1 / 1 m だけ)。</summary>
        public static string Run(string command){
            if(command=="diag"){return Diag();}
            bool quick=command=="quick";
            string runId=DateTime.Now.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture);
            string directory=Path.Combine(OutputRoot,runId);
            Directory.CreateDirectory(directory);
            ParallaxSettings basis=ParallaxSettings.Default;
            var configs=new[]{
                ("Single(仰角下限0.1 = 以前の実験と同じ)",basis.With(ParallaxMode.Single,ParallaxMeasureRig.SingleMinEyeUp)),
                ("Single(仰角下限0.02)",basis.With(ParallaxMode.Single,ParallaxMeasureRig.PomMinEyeUp)),
                ("Pom(仰角下限0.02)",basis.With(ParallaxMode.Pom,ParallaxMeasureRig.PomMinEyeUp)),
            };
            float[] heights=quick?new[]{0.1f,1f}:Heights;
            using(ParallaxBench bench=ParallaxBench.CreateTemporary(TempLayer)){
                var log=new StringBuilder();
                SweepResult result=ParallaxSweep.Run(bench,heights,configs,Width,Height,ParallaxMeasureRig.DefaultLookDistance,ParallaxMeasureRig.DefaultFov,0.2f,line=>log.AppendLine(line));
                string report=ParallaxSweep.Format(result);
                File.WriteAllText(Path.Combine(directory,"report.txt"),report,new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(directory,"result.json"),JsonUtility.ToJson(result,true),new UTF8Encoding(false));
                SaveImages(bench,heights,directory,basis);
                return Summary(result,directory);
            }
        }

        /// <summary>camera の絵が真っ黒になる原因の切り分け用。描き方を変えて、平均の色と地面を描いた画素数を返す。</summary>
        static string Diag(){
            var sb=new StringBuilder();
            using(ParallaxBench bench=ParallaxBench.CreateTemporary(TempLayer)){
                ViewPose pose=ViewPose.Looking(1f,0f,4f,60f,Width,Height);
                bench.Apply(ParallaxSettings.Default);
                bench.SetPose(pose);
                Camera cam=bench.Camera;
                Shader shader=bench.Material.shader;
                sb.AppendLine("shader messages="+ShaderUtil.GetShaderMessageCount(shader)+" passCount="+bench.Material.passCount+" forwardEnabled="+bench.Material.GetShaderPassEnabled("UniversalForward")+" hasError="+ShaderUtil.ShaderHasError(shader));
                foreach(var m in ShaderUtil.GetShaderMessages(shader)){sb.AppendLine("  "+m.severity+" "+m.platform+" line "+m.line+": "+m.message+" "+m.messageDetails);}
                sb.AppendLine("pipeline="+(UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline!=null?UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline.name:"none"));
                sb.AppendLine("camera enabled="+cam.enabled+" mask="+cam.cullingMask+" pos="+cam.transform.position+" fwd="+cam.transform.forward+" fov="+cam.fieldOfView+" aspect="+cam.aspect);
                float[] geom=bench.RenderGeometry(pose);
                sb.AppendLine("geometryGround="+ParallaxSweep.CountGeometry(geom));
                var request=new UnityEngine.Rendering.RenderPipeline.StandardRequest();
                sb.AppendLine("supportsStandardRequest="+UnityEngine.Rendering.RenderPipeline.SupportsRenderRequest(cam,request));
                Color32[] a=bench.CaptureCamera(pose);
                sb.AppendLine("A StandardRequest: drawn="+ParallaxSweep.CountDrawn(a,geom)+" mean="+Mean(a));
                SavePng(Path.Combine(OutputRoot,"diag_A.png"),a,pose);
                // B: Camera.Render() を直接。
                var rt=RenderTexture.GetTemporary(Width,Height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
                RenderTexture prev=RenderTexture.active;
                cam.targetTexture=rt;cam.enabled=true;
                cam.Render();
                cam.enabled=false;
                RenderTexture.active=rt;
                var tex=new Texture2D(Width,Height,TextureFormat.RGBA32,false,true);
                tex.ReadPixels(new Rect(0,0,Width,Height),0,0);tex.Apply();
                Color32[] b=tex.GetPixels32();
                RenderTexture.active=prev;cam.targetTexture=null;RenderTexture.ReleaseTemporary(rt);UnityEngine.Object.DestroyImmediate(tex);
                sb.AppendLine("B Camera.Render: drawn="+ParallaxSweep.CountDrawn(b,geom)+" mean="+Mean(b));
                SavePng(Path.Combine(OutputRoot,"diag_B.png"),b,pose);
                // C: URP/Unlit を貼った同じ地面(シェーダーの問題か、描画経路の問題かの切り分け)。
                var ground=GameObject.Find("ParallaxBench.Ground");
                sb.AppendLine("ground found by name="+(ground!=null));
                Shader unlit=Shader.Find("Universal Render Pipeline/Unlit");
                var unlitMaterial=new Material(unlit){hideFlags=HideFlags.HideAndDontSave};
                unlitMaterial.SetColor("_BaseColor",Color.white);
                Renderer[] renderers=Resources.FindObjectsOfTypeAll<MeshRenderer>();
                foreach(Renderer r in renderers){
                    if(r.gameObject.name=="ParallaxBench.Ground"){
                        Material original=r.sharedMaterial;
                        r.sharedMaterial=unlitMaterial;
                        Color32[] c=bench.CaptureCamera(pose);
                        sb.AppendLine("C Unlit white: drawn="+ParallaxSweep.CountDrawn(c,geom)+" mean="+Mean(c)+" layer="+r.gameObject.layer+" enabled="+r.enabled+" shadowMode="+r.shadowCastingMode+" materialShader="+original.shader.name);
                        SavePng(Path.Combine(OutputRoot,"diag_C.png"),c,pose);
                        r.sharedMaterial=original;
                    }
                }
                UnityEngine.Object.DestroyImmediate(unlitMaterial);
            }
            return sb.ToString();
        }

        static string Mean(Color32[] image){
            double r=0,g=0,b=0;
            foreach(Color32 c in image){r+=c.r;g+=c.g;b+=c.b;}
            return (r/image.Length).ToString("0.0",CultureInfo.InvariantCulture)+","+(g/image.Length).ToString("0.0",CultureInfo.InvariantCulture)+","+(b/image.Length).ToString("0.0",CultureInfo.InvariantCulture);
        }

        static void SaveImages(ParallaxBench bench,float[] heights,string directory,ParallaxSettings basis){
            foreach(float eye in heights){
                ViewPose pose=ViewPose.Looking(eye,0f,ParallaxMeasureRig.DefaultLookDistance,ParallaxMeasureRig.DefaultFov,ImageWidth,ImageHeight);
                string tag="eye"+eye.ToString("0.0",CultureInfo.InvariantCulture);
                bench.Apply(basis.With(ParallaxMode.Off,0.02f));
                Color32[] off=bench.CaptureCamera(pose);
                SavePng(Path.Combine(directory,tag+"_off.png"),off,pose);
                foreach(var (name,mode,minUp) in new[]{("single",ParallaxMode.Single,ParallaxMeasureRig.SingleMinEyeUp),("pom",ParallaxMode.Pom,ParallaxMeasureRig.PomMinEyeUp)}){
                    bench.Apply(basis.With(mode,minUp));
                    Color32[] on=bench.CaptureCamera(pose);
                    SavePng(Path.Combine(directory,tag+"_"+name+".png"),on,pose);
                    var diff=new Color32[on.Length];
                    for(int i=0;i<on.Length;i++){
                        int d=(Mathf.Abs(on[i].r-off[i].r)+Mathf.Abs(on[i].g-off[i].g)+Mathf.Abs(on[i].b-off[i].b))/3*4;
                        byte v=(byte)Mathf.Min(255,d);
                        diff[i]=new Color32(v,v,v,255);
                    }
                    SavePng(Path.Combine(directory,tag+"_"+name+"_diff.png"),diff,pose);
                }
            }
        }

        static void SavePng(string path,Color32[] pixels,ViewPose pose){
            Texture2D tex=ParallaxBench.ToTexture(pixels,pose.width,pose.height);
            try{File.WriteAllBytes(path,tex.EncodeToPNG());}finally{UnityEngine.Object.DestroyImmediate(tex);}
        }

        static string Summary(SweepResult r,string directory){
            var sb=new StringBuilder();
            CultureInfo ci=CultureInfo.InvariantCulture;
            int notDrawn=0;
            foreach(SweepEntry e in r.entries){if(!e.drawn){notDrawn++;}}
            sb.Append(string.Format(ci,"parallax-measure: entries={0} notDrawn={1} pathAgreementMean={2:0.00} over8={3:0.0}% output={4}",
                r.entries.Count,notDrawn,r.pathAgreementMean,r.pathAgreementOver8*100f,directory.Replace('\\','/')));
            foreach(SweepEntry e in r.entries){
                sb.Append(string.Format(ci,"\n  eye={0:0.#} {1}: drawn={2} oracleP99={3:0.000}mm",e.eyeHeight,e.label,e.drawn,e.oracleP99Mm));
            }
            return sb.ToString();
        }
    }
}
