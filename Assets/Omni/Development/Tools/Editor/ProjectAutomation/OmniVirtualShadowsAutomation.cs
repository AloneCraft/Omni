using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Omni.Verification.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.Development.Editor{
    /// <summary>
    /// 仮想シャドウマップ(Docs/Plans/VirtualShadowMaps.md)の検証の自動化。Tools/Invoke-OmniVirtualShadows.ps1 から Temp/OmniVirtualShadows/request.txt で呼ぶ。
    /// install(PC High の Renderer へ「既定は無効」で登録) | build(検証 Scene) | open | play | stop | status | settle(Play 中。ページを全部捨て、要求されたページが全部描かれるまでのフレーム数と最長のフレーム時間を測る) | measure:&lt;名前&gt;(Play 中。壁ごとに仮想シャドウマップと URP のカスケード影で撮り、影の縁の階段を測る)
    /// </summary>
    [InitializeOnLoad]
    public static class OmniVirtualShadowsAutomation{
        private const string Request="Temp/OmniVirtualShadows/request.txt";
        private const string Response="Temp/OmniVirtualShadows/response.txt";
        private const string OutputRoot="Logs/VirtualShadows";
        private const string RendererPath="Assets/Settings/PC/PC_High_Renderer.asset";
        private const int Width=1920,Height=1080;
        private static double s_Next;
        private static Measure s_Measure;
        private static double s_SettleDeadline;

        static OmniVirtualShadowsAutomation(){
            Directory.CreateDirectory(Path.GetDirectoryName(Request));
            EditorApplication.update+=Poll;
        }

        private static void Poll(){
            if(s_Measure!=null){s_Measure.Step();return;}
            if(s_SettleDeadline>0){
                // settle: 測り終わる(または 60 秒)まで待って返す。
                string report=OmniVirtualShadowsFeature.SettleReport;
                if(report==null&&EditorApplication.isPlaying&&EditorApplication.timeSinceStartup<s_SettleDeadline){return;}
                s_SettleDeadline=0;
                File.WriteAllText(Response,report!=null?"OK\n"+report+"\n"+OmniVirtualShadowsFeature.LastStatistics:"ERROR\nsettle が終わりませんでした。\n"+OmniVirtualShadowsFeature.LastStatistics);
                return;
            }
            if(EditorApplication.timeSinceStartup<s_Next||EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
            s_Next=EditorApplication.timeSinceStartup+0.3;
            if(!File.Exists(Request)){return;}
            string text=File.ReadAllText(Request).Trim();File.Delete(Request);
            try{
                if(text=="settle"){
                    if(!EditorApplication.isPlaying){throw new InvalidOperationException("settle は Play 中だけ実行できます。");}
                    OmniVirtualShadowsFeature.BeginSettleProbe();
                    s_SettleDeadline=EditorApplication.timeSinceStartup+60;
                    return;
                }
                if(text.StartsWith("measure:",StringComparison.Ordinal)){
                    if(!EditorApplication.isPlaying){throw new InvalidOperationException("measure は Play 中だけ実行できます。");}
                    s_Measure=new Measure(text.Substring(8));
                    return;
                }
                File.WriteAllText(Response,"OK\n"+Execute(text));
            }catch(Exception e){
                File.WriteAllText(Response,"ERROR\n"+e);Debug.LogException(e);
            }
        }

        private static string Execute(string text){
            if(text.StartsWith("debug:",StringComparison.Ordinal)){
                Shader.SetGlobalFloat("_VsmDebug",float.Parse(text.Substring(6),CultureInfo.InvariantCulture));
                return "debug="+text.Substring(6);
            }
            if(text.StartsWith("skip:",StringComparison.Ordinal)){
                // 重さの切り分け: 1 = 要求のパスを止める、2 = ページを描かない、4 = 描き直しを止める、8 = 仮想シャドウマップ全体を止める(URP の影)。和で指定。
                int skip=int.Parse(text.Substring(5),CultureInfo.InvariantCulture);
                OmniVirtualShadowsFeature.DiagnosticSkip=skip&7;
                OmniVirtualShadowsFeature.SuppressForComparison=(skip&8)!=0;
                return "skip="+skip;
            }
            switch(text){
                case "install":return Install();
                case "build":return LightingVerificationSceneBuilder.BuildVirtualShadows();
                case "open":
                    if(EditorApplication.isPlaying){throw new InvalidOperationException("Play 中です。");}
                    EditorSceneManager.OpenScene(LightingVerificationSceneBuilder.VirtualShadowScene,OpenSceneMode.Single);
                    return "opened "+LightingVerificationSceneBuilder.VirtualShadowScene;
                case "play":OmniVirtualShadowsFeature.ClearStatistics();EditorApplication.isPlaying=true;return "entering play";
                case "stop":EditorApplication.isPlaying=false;return "exiting play";
                case "casters":return Casters();
                case "reset":OmniVirtualShadowsFeature.ResetPages();return "reset requested";
                case "status":
                    return $"PlayMode={EditorApplication.isPlaying}\nScene={SceneManager.GetActiveScene().path}\n{OmniVirtualShadowsFeature.LastStatistics}";
            }
            throw new ArgumentException("Unknown command: "+text);
        }

        /// <summary>影を落とす設定の Renderer を、大きい順に並べる(診断用)。名前、種類、大きさ、中心、見えるか(forceRenderingOff・enabled)、材質。</summary>
        private static string Casters(){
            var list=new List<(float Size,string Line)>();
            foreach(Renderer renderer in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)){
                if(renderer.shadowCastingMode==UnityEngine.Rendering.ShadowCastingMode.Off){continue;}
                Bounds b=renderer.bounds;
                float size=b.size.magnitude;
                string material=renderer.sharedMaterial!=null?renderer.sharedMaterial.name+" ["+renderer.sharedMaterial.shader.name+"]":"(none)";
                list.Add((size,string.Format(CultureInfo.InvariantCulture,"{0} | {1} | size=({2:0.0},{3:0.0},{4:0.0}) center=({5:0.0},{6:0.0},{7:0.0}) | mode={8} enabled={9} forceOff={10} | {11}",
                    TransformPath(renderer.transform),renderer.GetType().Name,b.size.x,b.size.y,b.size.z,b.center.x,b.center.y,b.center.z,renderer.shadowCastingMode,renderer.enabled,renderer.forceRenderingOff,material)));
            }
            list.Sort((x,y)=>y.Size.CompareTo(x.Size));
            var text=new StringBuilder();
            text.AppendLine("casters="+list.Count);
            for(int i=0;i<list.Count&&i<40;i++){text.AppendLine(list[i].Line);}
            return text.ToString();
        }

        private static string TransformPath(Transform t){
            string path=t.name;
            for(Transform p=t.parent;p!=null;p=p.parent){path=p.name+"/"+path;}
            return path;
        }

        /// <summary>PC High の Renderer に仮想シャドウマップを登録する(既定は無効。検証 Scene の OmniVirtualShadowsSceneSwitch で有効)。既にあれば何もしない。</summary>
        private static string Install(){
            var data=AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if(data==null){throw new InvalidOperationException("Renderer がありません: "+RendererPath);}
            if(data.rendererFeatures.Any(f=>f is OmniVirtualShadowsFeature)){return "already installed";}
            var feature=ScriptableObject.CreateInstance<OmniVirtualShadowsFeature>();
            feature.name="Omni Virtual Shadows";
            AssetDatabase.AddObjectToAsset(feature,data);
            data.rendererFeatures.Add(feature);
            data.SetDirty();
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
            return "installed into "+RendererPath;
        }

        /// <summary>壁ごとに撮って測る。各撮影は、ページが揃うまで(要求が 0 で描くページも 0 が 3 回続くまで、最大 300 回)描き直してから撮る。</summary>
        private sealed class Measure{
            private readonly string name,folder;
            private readonly IReadOnlyList<VirtualShadowVerificationLayout.Wall> walls=VirtualShadowVerificationLayout.Walls;
            private readonly StringBuilder report=new StringBuilder();
            private readonly Camera camera;
            private readonly Transform root;
            private readonly Light sun;
            private readonly RenderTexture target;
            private int wall,mode,renders,stable;
            private readonly Vector3 originalPosition;private readonly Quaternion originalRotation;

            public Measure(string name){
                this.name=name;
                this.folder=Path.Combine(OutputRoot,name);
                Directory.CreateDirectory(this.folder);
                this.camera=Camera.main;
                if(this.camera==null){throw new InvalidOperationException("Main Camera がありません。");}
                GameObject finite=GameObject.Find("Finite Bake Space");
                if(finite==null){throw new InvalidOperationException("検証 Scene(VirtualShadows.unity)が開かれていません。");}
                this.root=finite.transform;
                this.sun=RenderSettings.sun;
                this.target=new RenderTexture(Width,Height,24,RenderTextureFormat.ARGB32){name="VirtualShadowMeasure"};
                this.target.Create();
                this.originalPosition=this.camera.transform.localPosition;this.originalRotation=this.camera.transform.localRotation;
                this.report.AppendLine("壁 距離m 方式 ページ 測った点 被覆 最大のずれpx 標準偏差px 合格");
                this.Begin();
            }

            private void Begin(){
                var w=this.walls[this.wall];
                this.camera.transform.localPosition=w.CameraPosition;
                this.camera.transform.localRotation=w.CameraRotation;
                OmniVirtualShadowsFeature.SuppressForComparison=this.mode==1;
                this.renders=0;this.stable=0;
            }

            public void Step(){
                try{
                    this.camera.targetTexture=this.target;
                    this.camera.Render();
                    this.camera.targetTexture=null;
                    this.renders++;
                    var stats=OmniVirtualShadowsFeature.LastStatistics;
                    bool settled=this.mode==1?this.renders>=5:(stats.PendingPages==0&&stats.RenderedPages==0&&stats.RequestedPages>0);
                    // 視点を動かした直後は、要求の読み戻しが数フレーム遅れて届く(前の視点の要求のまま「落ち着いた」と見えてしまう)。最低 20 回は描いてから判定する。
                    this.stable=settled&&this.renders>=20?this.stable+1:0;
                    if(this.stable<5&&this.renders<400){return;}
                    this.Capture(stats);
                    this.mode++;
                    if(this.mode>1){this.mode=0;this.wall++;}
                    if(this.wall>=this.walls.Count){this.Finish(null);return;}
                    this.Begin();
                }catch(Exception e){this.Finish(e);}
            }

            private void Capture(OmniVirtualShadowStatistics stats){
                var w=this.walls[this.wall];
                string method=this.mode==0?"vsm":"urp";
                RenderTexture previous=RenderTexture.active;
                RenderTexture.active=this.target;
                var image=new Texture2D(Width,Height,TextureFormat.RGBA32,false);
                image.ReadPixels(new Rect(0,0,Width,Height),0,0);image.Apply();
                RenderTexture.active=previous;
                File.WriteAllBytes(Path.Combine(this.folder,$"wall{w.Index}_{w.Distance:0}m_{method}.png"),image.EncodeToPNG());
                EdgeResult edge=MeasureEdge(image,w);
                UnityEngine.Object.DestroyImmediate(image);
                bool pass=edge.Coverage>=0.9&&edge.MaxResidual<=1.0;
                this.report.AppendLine(string.Format(CultureInfo.InvariantCulture,"{0} {1:0} {2} {3} {4} {5:0.00} {6:0.00} {7:0.00} {8}",
                    w.Index,w.Distance,method,this.mode==0?stats.UsedPages:0,edge.Found,edge.Coverage,edge.MaxResidual,edge.Deviation,pass?"合格":"不合格"));
            }

            private readonly struct EdgeResult{
                public readonly int Found;public readonly double Coverage,MaxResidual,Deviation;
                public EdgeResult(int found,double coverage,double max,double deviation){this.Found=found;this.Coverage=coverage;this.MaxResidual=max;this.Deviation=deviation;}
            }

            /// <summary>
            /// 壁の上辺が落とす影の縁(地面の直線)を画面へ写し、縁に沿った 200 点で、縁に直角に明るさを調べて明暗の切り替わる位置を求める。
            /// 位置を縁に沿った直線で当てはめ、直線からのずれの最大(画素)を返す。階段があると、ずれが大きくなる。
            /// </summary>
            private EdgeResult MeasureEdge(Texture2D image,VirtualShadowVerificationLayout.Wall w){
                Vector3 lightForward=this.root.InverseTransformDirection(this.sun.transform.forward);
                w.ShadowEdge(lightForward,out Vector3 a,out Vector3 b);
                Vector3 wa=this.root.TransformPoint(a),wb=this.root.TransformPoint(b);
                // 影の側: 縁から壁の根元の側(光の水平な向きの逆)。
                Vector3 towardWall=this.root.TransformDirection(-new Vector3(lightForward.x,0,lightForward.z).normalized);
                Color32[] pixels=image.GetPixels32();
                var positions=new List<(double t,double s)>();
                const int samples=200;const float radius=14f;
                for(int i=0;i<samples;i++){
                    double t=0.2+0.6*i/(samples-1);
                    Vector3 p=Vector3.Lerp(wa,wb,(float)t);
                    Vector3 sp=Pixel(p),sq=Pixel(p+towardWall*(float)(w.Distance*0.01));
                    if(sp.z<=0){continue;}
                    Vector2 along=(Vector2)(Pixel(wb)-Pixel(wa));
                    Vector2 normal=new Vector2(-along.y,along.x).normalized;
                    if(Vector2.Dot((Vector2)(sq-sp),normal)<0){normal=-normal;}
                    // normal は影の側を向く。影の側(+)と光の側(-)の明るさの中間で切り替わる位置を探す。
                    float shadow=Luminance(pixels,(Vector2)sp+normal*radius),lit=Luminance(pixels,(Vector2)sp-normal*radius);
                    if(float.IsNaN(shadow)||float.IsNaN(lit)||lit-shadow<0.04f){continue;}
                    float threshold=(shadow+lit)*0.5f;
                    float previousValue=Luminance(pixels,(Vector2)sp-normal*radius);
                    for(float s=-radius+0.1f;s<=radius;s+=0.1f){
                        float value=Luminance(pixels,(Vector2)sp+normal*s);
                        if(float.IsNaN(value)){break;}
                        if(previousValue>=threshold&&value<threshold){
                            double crossing=s-0.1f+0.1f*(previousValue-threshold)/Math.Max(previousValue-value,1e-6f);
                            positions.Add((t,crossing));
                            break;
                        }
                        previousValue=value;
                    }
                }
                if(positions.Count<10){return new EdgeResult(positions.Count,positions.Count/(double)samples,double.NaN,double.NaN);}
                // 直線(t に対する一次式)で当てはめたずれ。
                double mt=positions.Average(p=>p.t),ms=positions.Average(p=>p.s);
                double cov=positions.Sum(p=>(p.t-mt)*(p.s-ms)),var=positions.Sum(p=>(p.t-mt)*(p.t-mt));
                double slope=var>0?cov/var:0;
                double max=0,sum=0;
                foreach(var p in positions){double r=p.s-(ms+slope*(p.t-mt));max=Math.Max(max,Math.Abs(r));sum+=r*r;}
                return new EdgeResult(positions.Count,positions.Count/(double)samples,max,Math.Sqrt(sum/positions.Count));
            }

            /// <summary>撮影した画像(Width×Height、左下が原点)の画素の位置。Game ビューの大きさに依らない。</summary>
            private Vector3 Pixel(Vector3 world){
                Vector3 v=this.camera.WorldToViewportPoint(world);
                return new Vector3(v.x*Width,v.y*Height,v.z);
            }

            private static float Luminance(Color32[] pixels,Vector2 p){
                if(p.x<1||p.y<1||p.x>=Width-2||p.y>=Height-2){return float.NaN;}
                int x0=(int)p.x,y0=(int)p.y;float fx=p.x-x0,fy=p.y-y0;
                float L(int x,int y){Color32 c=pixels[y*Width+x];return (0.2126f*c.r+0.7152f*c.g+0.0722f*c.b)/255f;}
                return Mathf.Lerp(Mathf.Lerp(L(x0,y0),L(x0+1,y0),fx),Mathf.Lerp(L(x0,y0+1),L(x0+1,y0+1),fx),fy);
            }

            private void Finish(Exception error){
                s_Measure=null;
                OmniVirtualShadowsFeature.SuppressForComparison=false;
                this.camera.targetTexture=null;
                this.camera.transform.localPosition=this.originalPosition;this.camera.transform.localRotation=this.originalRotation;
                this.target.Release();UnityEngine.Object.DestroyImmediate(this.target);
                string text=this.report.ToString();
                File.WriteAllText(System.IO.Path.Combine(this.folder,"report.txt"),text);
                File.WriteAllText(Response,error==null?"OK\n"+text+"出力="+this.folder:"ERROR\n"+error+"\n"+text);
                if(error!=null){Debug.LogException(error);}
            }
        }
    }
}
