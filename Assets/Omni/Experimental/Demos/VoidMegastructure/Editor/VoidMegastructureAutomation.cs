using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Omni.Verification;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.PcgWfc.VirtualObject.Editor{
    /// <summary>
    /// 見本「虚空に浮かぶ入れ子の巨大構造物」の Scene を作り、撮影するファイル要求の受け口(Tools/Invoke-PcgWfcSample.ps1)。
    /// Temp/PcgWfc/request.txt を読み、Temp/PcgWfc/response.txt へ結果を書く。1 行目は request-id(応答の 1 行目で返す)。
    /// 命令: build、open、play、stop、status、shot:名前:x:y:z:yaw:pitch(Play 中だけ)、shots(決まった 4 か所)。
    /// </summary>
    [InitializeOnLoad]
    public static class VoidMegastructureAutomation{
        public const string DemoRoot="Assets/Omni/Experimental/Demos/VoidMegastructure";
        public const string ScenePath=DemoRoot+"/VoidMegastructure.unity";
        public const string MaterialPath=DemoRoot+"/Materials/VoidMegastructure.mat";
        private const string Request="Temp/PcgWfc/request.txt";
        private const string Response="Temp/PcgWfc/response.txt";
        private const string LogFolder="Logs/PcgWfc/Shots";
        private const string RequestIdHeader="request-id=";
        private const int CaptureWidth=1920,CaptureHeight=1080;
        /// <summary>作りかけの区画が無くなるのを待つ上限(秒)。過ぎたら、作りかけのまま撮って記録する。</summary>
        private const double ShotDeadlineSeconds=120;
        private static readonly Color FogColor=new Color(0.63f,0.67f,0.72f);

        /// <summary>決まった撮影の場所(遠景 10 km、中景 1 km、近景 50 m、10 m)。名前:x:y:z:yaw:pitch。</summary>
        private static readonly string[] StandardShots={
            "far10km:7000:3000:-7000:-45:15",
            "mid1km:900:300:-700:-50:10",
            "near50m:0:0:0:0:0",
            "close10m:0:0:0:0:0",
        };

        private static double s_Next;
        private static string s_RequestId;
        private static ShotJob s_Job;

        private sealed class Shot{
            public string Label;public Vector3 Position;public float Yaw,Pitch;
            /// <summary>近景の撮影: 位置を、構造物の面から Distance m 離れた所に置き直す。</summary>
            public float NearSurface;
            public static Shot Parse(string spec){
                string[] p=spec.Split(':');
                if(p.Length!=6){throw new FormatException("shot は 名前:x:y:z:yaw:pitch です: "+spec);}
                float F(int i)=>float.Parse(p[i],NumberStyles.Float,CultureInfo.InvariantCulture);
                var shot=new Shot{Label=p[0],Position=new Vector3(F(1),F(2),F(3)),Yaw=F(4),Pitch=F(5)};
                if(shot.Label=="near50m"){shot.NearSurface=50;}
                if(shot.Label=="close10m"){shot.NearSurface=10;}
                return shot;
            }
        }

        private sealed class ShotJob{
            public readonly Queue<Shot> Shots=new Queue<Shot>();
            public Shot Current;public double Placed;public double ReadySince=-1;
            public string Folder;public string RequestId;
            public readonly StringBuilder Report=new StringBuilder();
        }

        static VoidMegastructureAutomation(){EditorApplication.update+=Poll;}

        private static void Poll(){
            if(EditorApplication.timeSinceStartup<s_Next||EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
            s_Next=EditorApplication.timeSinceStartup+0.3;
            if(s_Job!=null){PollJob();return;}
            if(!File.Exists(Request)){return;}
            string raw=File.ReadAllText(Request);
            File.Delete(Request);
            string text;
            int newline=raw.IndexOf('\n');
            if(raw.StartsWith(RequestIdHeader,StringComparison.Ordinal)&&newline>0){
                s_RequestId=raw.Substring(RequestIdHeader.Length,newline-RequestIdHeader.Length).Trim();
                text=raw.Substring(newline+1).Trim();
            }else{s_RequestId=null;text=raw.Trim();}
            try{
                switch(text){
                    case "build":Write("OK\n"+Build());return;
                    case "open":EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);Write("OK\nopened "+ScenePath);return;
                    case "play":
                        // 他の人が別の Scene を Play している最中に、割り込まない(Scene を開き直せず、止めてしまうため)。
                        if(EditorApplication.isPlaying&&SceneManager.GetActiveScene().path!=ScenePath){throw new InvalidOperationException("別の Scene を Play 中です: "+SceneManager.GetActiveScene().path+"。割り込まないので、何もしません。");}
                        if(SceneManager.GetActiveScene().path!=ScenePath){EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);}
                        EditorApplication.isPlaying=true;Write("OK\nplay requested");return;
                    case "stop":
                        // この見本の Play だけを止める。他の Scene の Play は止めない。
                        if(EditorApplication.isPlaying&&SceneManager.GetActiveScene().path!=ScenePath){throw new InvalidOperationException("この見本ではない Scene を Play 中です: "+SceneManager.GetActiveScene().path+"。止めません。");}
                        EditorApplication.isPlaying=false;Write("OK\nstop requested");return;
                    case "status":Write("OK\n"+Status());return;
                    case "shots":BeginShots(StandardShots);return;
                }
                if(text.StartsWith("shot:",StringComparison.Ordinal)){BeginShots(new[]{text.Substring(5)});return;}
                throw new ArgumentException("知らない命令です: "+text);
            }catch(Exception e){
                Write("ERROR\n"+e);
                Debug.LogException(e);
            }
        }

        [MenuItem("Omni/PcgWfc/見本: 虚空の巨大構造物の Scene を作る")]
        private static void BuildMenu(){Debug.Log("[VoidMegastructure] "+Build());}

        /// <summary>見本の Scene と材料を作って保存する(あれば作り直す)。</summary>
        public static string Build(){
            if(EditorApplication.isPlaying){throw new InvalidOperationException("Play 中は作れません。");}
            Directory.CreateDirectory(Path.GetDirectoryName(MaterialPath));
            Material material=AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if(material==null){
                Shader lit=Shader.Find("Universal Render Pipeline/Lit");
                if(lit==null){throw new InvalidOperationException("URP の Lit が見つかりません。");}
                material=new Material(lit){name="VoidMegastructure"};
                AssetDatabase.CreateAsset(material,MaterialPath);
            }
            material.SetColor("_BaseColor",new Color(0.56f,0.55f,0.52f));
            material.SetFloat("_Smoothness",0.15f);
            material.SetFloat("_Metallic",0f);
            EditorUtility.SetDirty(material);

            Scene scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var sun=new GameObject("Sun");
            Light light=sun.AddComponent<Light>();
            light.type=LightType.Directional;light.intensity=2.2f;light.color=new Color(1f,0.95f,0.86f);light.shadows=LightShadows.Soft;
            sun.transform.rotation=Quaternion.Euler(38f,-35f,0f);
            RenderSettings.sun=light;

            RenderSettings.skybox=null;
            RenderSettings.ambientMode=AmbientMode.Trilight;
            RenderSettings.ambientSkyColor=new Color(0.55f,0.6f,0.68f);
            RenderSettings.ambientEquatorColor=new Color(0.42f,0.44f,0.46f);
            RenderSettings.ambientGroundColor=new Color(0.16f,0.16f,0.17f);
            RenderSettings.fog=true;RenderSettings.fogMode=FogMode.Exponential;RenderSettings.fogDensity=0.00022f;RenderSettings.fogColor=FogColor;

            var cameraObject=new GameObject("Main Camera"){tag="MainCamera"};
            Camera camera=cameraObject.AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=FogColor;
            camera.nearClipPlane=0.3f;camera.farClipPlane=20000f;camera.fieldOfView=60f;
            cameraObject.transform.SetPositionAndRotation(new Vector3(900,300,-700),Quaternion.Euler(10,-50,0));
            OmniVerificationFlyCamera.GetOrAdd(camera);

            var root=new GameObject("Void Megastructure");
            VoidMegastructure mega=root.AddComponent<VoidMegastructure>();
            mega.Material=material;mega.ViewCamera=camera;
            // 仮想シャドウマップ(Renderer の OmniVirtualShadowsFeature は、既定がオフなので、この Scene で使うと宣言する)。
            root.AddComponent<OmniVirtualShadowsSceneSwitch>();

            EditorSceneManager.SaveScene(scene,ScenePath);
            AssetDatabase.SaveAssets();
            return "saved "+ScenePath;
        }

        private static string Status(){
            if(!EditorApplication.isPlaying){return "playing=False scene="+SceneManager.GetActiveScene().path;}
            VoidMegastructure mega=UnityEngine.Object.FindAnyObjectByType<VoidMegastructure>();
            if(mega==null){return "playing=True mega=none";}
            Camera camera=mega.ViewCamera!=null?mega.ViewCamera:Camera.main;
            return FormattableString.Invariant($"playing=True regions={mega.RegionCount} pending={mega.PendingCount} shown={mega.ShownSummary()} triangles={mega.ShownTriangles} failed={mega.FailedRepresentationCount} failure={mega.Failure??"-"} camera={(camera!=null?camera.transform.position.ToString("F1"):"-")}");
        }

        private static void BeginShots(string[] specs){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Play 中だけ撮影できます(play を先に実行してください)。");}
            var job=new ShotJob{Folder=LogFolder+"/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture),RequestId=s_RequestId};
            foreach(string spec in specs){job.Shots.Enqueue(Shot.Parse(spec));}
            Directory.CreateDirectory(job.Folder);
            s_Job=job;
        }

        private static void PollJob(){
            ShotJob job=s_Job;
            try{
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("撮影中に Play が終了しました。");}
                VoidMegastructure mega=UnityEngine.Object.FindAnyObjectByType<VoidMegastructure>();
                if(mega==null){throw new InvalidOperationException("VoidMegastructure がありません。");}
                Camera camera=mega.ViewCamera!=null?mega.ViewCamera:Camera.main;
                double now=EditorApplication.timeSinceStartup;
                if(job.Current==null){
                    if(job.Shots.Count==0){s_Job=null;Write("OK\n"+job.Report+"folder="+Path.GetFullPath(job.Folder),job.RequestId);return;}
                    job.Current=job.Shots.Dequeue();
                    Place(camera,job.Current);
                    job.Placed=now;job.ReadySince=-1;
                    return;
                }
                bool ready=mega.PendingCount==0&&now-job.Placed>=2;
                if(!ready){job.ReadySince=-1;}else if(job.ReadySince<0){job.ReadySince=now;}
                bool expired=now-job.Placed>ShotDeadlineSeconds;
                if(!expired&&(job.ReadySince<0||now-job.ReadySince<1.5)){return;}
                string png=RenderPng(camera,job.Folder,job.Current.Label,out double covered);
                // 背景(霧の色)と違う画素の割合。0 なら構造物が写っていない(背景だけの画像を合格にしない)。
                string line=FormattableString.Invariant($"{job.Current.Label}: settled={!expired} waited={now-job.Placed:0}s covered={covered:P1} {Status()} png={png}");
                job.Report.AppendLine(line);
                File.WriteAllText(job.Folder+"/"+job.Current.Label+".txt",line+"\n");
                job.Current=null;
            }catch(Exception e){
                s_Job=null;
                Write("ERROR\n"+job.Report+"\n"+e,job.RequestId);Debug.LogException(e);
            }
        }

        /// <summary>
        /// カメラを置く。近景は、原点に一番近い区画のメッシュから、寄る向きに一番出ている頂点(外側の角)を選び、
        /// そこから決まった距離だけ離れた所に置いて、その頂点を見る(区画のメッシュに当たり判定は無いため)。
        /// </summary>
        private static void Place(Camera camera,Shot shot){
            var fly=camera.GetComponent<OmniVerificationFlyCamera>();
            if(fly!=null){fly.enabled=false;}
            Quaternion rotation=Quaternion.Euler(shot.Pitch,shot.Yaw,0);
            Vector3 position=shot.Position;
            if(shot.NearSurface>0){
                Vector3 direction=new Vector3(-0.6f,0.35f,-0.75f).normalized;
                Vector3 corner=OuterVertex(position,direction);
                position=corner+direction*shot.NearSurface;
                rotation=Quaternion.LookRotation(corner-position,Vector3.up);
            }
            camera.transform.SetPositionAndRotation(position,rotation);
        }

        private static Vector3 OuterVertex(Vector3 around,Vector3 direction){
            MeshFilter best=null;float bestDistance=float.MaxValue;
            foreach(MeshFilter f in UnityEngine.Object.FindObjectsByType<MeshFilter>()){
                var r=f.GetComponent<MeshRenderer>();
                if(f.sharedMesh==null||r==null||!r.enabled||!f.gameObject.activeInHierarchy){continue;}
                float d=Vector3.Distance(r.bounds.center,around);
                if(d<bestDistance){bestDistance=d;best=f;}
            }
            if(best==null){throw new InvalidOperationException("描かれている区画がありません。");}
            Vector3[] vertices=best.sharedMesh.vertices;
            Vector3 result=best.transform.position;float bestDot=float.MinValue;
            foreach(Vector3 v in vertices){
                Vector3 world=best.transform.TransformPoint(v);
                float dot=Vector3.Dot(world,direction);
                if(dot>bestDot){bestDot=dot;result=world;}
            }
            return result;
        }

        /// <summary>カメラを 1920x1080 の Half の RenderTexture へ描き、sRGB の 8 bit に直して PNG で保存する。</summary>
        private static string RenderPng(Camera camera,string folder,string label,out double covered){
            var target=new RenderTexture(CaptureWidth,CaptureHeight,24,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear){name="PcgWfcCapture"};
            RenderTexture previous=camera.targetTexture;
            try{
                camera.targetTexture=target;camera.Render();
                RenderTexture active=RenderTexture.active;RenderTexture.active=target;
                var linear=new Texture2D(CaptureWidth,CaptureHeight,TextureFormat.RGBAHalf,false,true);
                linear.ReadPixels(new Rect(0,0,CaptureWidth,CaptureHeight),0,0);linear.Apply();
                RenderTexture.active=active;
                Color[] pixels=linear.GetPixels();
                Color fog=FogColor;int differ=0;
                for(int i=0;i<pixels.Length;i++){
                    Color c=pixels[i];
                    var srgb=new Color(Mathf.LinearToGammaSpace(Mathf.Clamp01(c.r)),Mathf.LinearToGammaSpace(Mathf.Clamp01(c.g)),Mathf.LinearToGammaSpace(Mathf.Clamp01(c.b)),1);
                    if(Mathf.Abs(srgb.r-fog.r)+Mathf.Abs(srgb.g-fog.g)+Mathf.Abs(srgb.b-fog.b)>0.03f){differ++;}
                    pixels[i]=srgb;
                }
                covered=differ/(double)pixels.Length;
                var image=new Texture2D(CaptureWidth,CaptureHeight,TextureFormat.RGB24,false);
                image.SetPixels(pixels);image.Apply();
                Directory.CreateDirectory(folder);
                string path=Path.GetFullPath(folder+"/"+label+".png");
                File.WriteAllBytes(path,image.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(image);UnityEngine.Object.DestroyImmediate(linear);
                return path;
            }finally{camera.targetTexture=previous;target.Release();UnityEngine.Object.DestroyImmediate(target);}
        }

        private static void Write(string body)=>Write(body,s_RequestId);

        private static void Write(string body,string requestId){
            Directory.CreateDirectory(Path.GetDirectoryName(Response));
            string header=requestId!=null?RequestIdHeader+requestId+"\n":"";
            string temporary=Response+".tmp";
            File.WriteAllText(temporary,header+body,new UTF8Encoding(false));
            if(File.Exists(Response)){File.Delete(Response);}
            File.Move(temporary,Response);
        }
    }
}
