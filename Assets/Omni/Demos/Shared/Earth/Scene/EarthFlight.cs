using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Omni.Earth.Demo{
    /// <summary>
    /// 決まった飛行(R5)を再生する。Play に入ると <see cref="EarthFlightPath"/> の道筋をたどり、同じ GameObject の <see cref="EarthOrbitCamera"/> の姿勢を決める。
    /// 数字キー・マウスのボタン・ホイールで手で動かすと止まる。F キーで最初から飛び直す。
    /// 画面の下にシークバーを出す: つまみで道筋の上の時刻を選ぶ(その場で止まる)。時刻(秒)と高度を表示する。
    /// 再生/一時停止ボタンかスペースキー、左右キーで 0.1 秒(Shift で 1 秒)ずつ動かす、H キーでバーを隠す・出す。
    /// カメラの部品より先に動かし(<c>DefaultExecutionOrder</c>)、同じフレームのうちに姿勢が書かれるようにする。
    /// </summary>
    [DefaultExecutionOrder(-20)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(EarthOrbitCamera))]
    public sealed class EarthFlight:MonoBehaviour{
        [SerializeField] private bool playOnStart=true;
        [SerializeField,Min(0.01f)] private float speed=1f;

        [SerializeField] private bool showSeekBar=true;

        private EarthOrbitCamera orbit;
        private double time;
        private double altitudeMeters;
        private static bool pointerOverBar;
        // 道筋の下の地面を、山の凸凹で視点が上下しないようにならした高さ(海面から m。0.1 秒ごと)。足元の地面の高さの正本が用意できてから、1 回だけ作る。
        private double[] smoothGround;
        private const double SmoothStep=0.1,SmoothMaxHalfSeconds=6.0,SmoothSigmaSeconds=2.0;
        private bool smoothingEnabled=true;
#if UNITY_EDITOR
        private int hdrDumpFrames,heightLogFrames;
        // 旗 scatterlog: 木の区画の作り方の記録(下の ScatterLogFrame)
        private int scatterLogState,scatterQuietFrames;
        private double scatterLogStart;
        private float scatterLogDeadline;
        private EarthGroundScatter[] scatters;
        private readonly System.Text.StringBuilder scatterCsv=new System.Text.StringBuilder();
        private readonly System.Collections.Generic.List<float> frameMilliseconds=new System.Collections.Generic.List<float>();
        private RenderTexture hdrTarget;
#endif

        /// <summary>マウスがシークバーの上にあるか。カメラの操作(<see cref="EarthOrbitCamera"/>)がバーへの操作で動かないように見る。</summary>
        public static bool PointerOverBar=>pointerOverBar;

        /// <summary>再生中か。</summary>
        public bool Playing{get;private set;}
        /// <summary>道筋の上の時刻(秒)。</summary>
        public double Time=>this.time;

        /// <summary>最初から飛ぶ。</summary>
        public void Play(){this.time=0;this.Playing=true;this.Step(0);}
        /// <summary>止める(姿勢はそのまま)。</summary>
        public void Stop(){this.Playing=false;}

        private void Start(){
#if UNITY_EDITOR
            // 撮影の道具(EarthCapture)が動いている間は自動で飛ばない(撮る姿勢を上書きしないように)
            if(UnityEditor.SessionState.GetBool("EarthCapture.Active",false)){return;}
#endif
            if(this.playOnStart){this.Play();}
#if UNITY_EDITOR
            this.ApplyEditorFlags();
#endif
        }

#if UNITY_EDITOR
        // 点滅などの原因を層ごとに切り分けるための Editor 用の旗(Temp/EarthPlayFlags.txt の行)。ファイルが無ければ何もしない。
        //   seek=49.76     その時刻(秒)へ移って止まって始める(再現用)
        //   from=44        その時刻(秒)から飛び始める(地表に近い区間だけを飛びながら撮る)
        //   trees=off      木(近く・遠く)を止める
        //   rocks=off      岩を止める
        //   post=off       カメラの後処理(ブルーム・レンズフレアなど)を切る
        //   stopnan=on     カメラの Stop NaNs をオンにする(Scene は切って保存してある。光点が NaN かどうかの切り分け用)
        //   stopnan=off    カメラの Stop NaNs を切る(Scene の既定と同じ)
        //   aa=off         カメラのアンチエイリアスを切る
        //   hdrdump        120 フレーム後に HDR の画面を読み、NaN/Inf と大きな値の画素を Temp/EarthHdr.txt に書く
        //   scatterlog=44  その時刻で止まって始め、木の区画がそろったら実時間で飛び、飛び終わるまでの木の区画の作り方(遅れて作った数・生成時間・速さ)を Temp/EarthScatter.csv と Temp/EarthScatter.txt に書く
        //   smooth=off     飛行の視点の高さを、足元の地面の凸凹に追従させる(ならさない。上下の揺れの比較用)
        //   heightlog      60 フレーム後に、道筋を 0.1 秒ごとにたどり、視点の海面からの高さの揺れを Temp/EarthHeight.csv と Temp/EarthHeight.txt に書く
        // 画面に出る前の明るさ(HDR)を浮動小数点のテクスチャへ描き、NaN/Inf と大きな値の画素の位置を Temp/EarthHdr.txt に書く(光点の元の画素を探す)。
        private void DumpHdr(){
            Camera camera=Camera.main;
            if(camera==null){return;}
            const int W=1280,H=720;
            RenderTexture rt=this.hdrTarget!=null?this.hdrTarget:new RenderTexture(W,H,24,RenderTextureFormat.ARGBFloat);
            Texture2D tex=new Texture2D(W,H,TextureFormat.RGBAFloat,false);
            RenderTexture previousActive=RenderTexture.active;
            try{
                if(this.hdrTarget==null){RenderTexture previousTarget=camera.targetTexture;camera.targetTexture=rt;camera.Render();camera.targetTexture=previousTarget;}
                RenderTexture.active=rt;tex.ReadPixels(new Rect(0,0,W,H),0,0);tex.Apply();
            }finally{RenderTexture.active=previousActive;}
            var pixels=tex.GetPixels();
            var text=new System.Text.StringBuilder();
            int bad=0,huge=0,saturated=0;float max=0;
            var top=new System.Collections.Generic.List<(float v,int x,int y)>();
            for(int i=0;i<pixels.Length;i++){
                Color c=pixels[i];
                float m=Mathf.Max(c.r,Mathf.Max(c.g,c.b));
                int x=i%W,y=i/W;
                if(float.IsNaN(c.r)||float.IsNaN(c.g)||float.IsNaN(c.b)||float.IsInfinity(c.r)||float.IsInfinity(c.g)||float.IsInfinity(c.b)){
                    bad++;if(bad<=40){text.Append("NONFINITE x=").Append(x).Append(" y=").Append(y).Append(" rgb=").Append(c.r).Append(',').Append(c.g).Append(',').Append(c.b).Append('\n');}
                    continue;
                }
                if(m>max){max=m;}
                if(m>=0.999f){saturated++;}
                if(m>200f){huge++;if(top.Count<40){top.Add((m,x,y));}}
            }
            text.Append("size=").Append(W).Append('x').Append(H).Append(" nonfinite=").Append(bad).Append(" saturated=").Append(saturated).Append(" over200=").Append(huge).Append(" maxFinite=").Append(max).Append('\n');
            foreach(var t in top){text.Append("BIG v=").Append(t.v).Append(" x=").Append(t.x).Append(" y=").Append(t.y).Append('\n');}
            System.IO.File.WriteAllText(System.IO.Path.Combine("Temp","EarthHdr.txt"),text.ToString());
            camera.targetTexture=null;if(this.hdrTarget!=null){Destroy(this.hdrTarget);this.hdrTarget=null;}else{Destroy(rt);}
            Destroy(tex);
        }

        // 0.1 秒ごとの、足元の地面・地面からの高さ・視点の海面からの高さ。揺れは、36〜62 秒(地面から 1 km 以下)の高さの 2 階差(m/(0.1 秒)^2)で見る。
        private void HeightLog(){
            if(this.orbit==null){this.orbit=this.GetComponent<EarthOrbitCamera>();}
            int n=(int)Math.Round(EarthFlightPath.Duration/0.1)+1;
            var height=new double[n];
            var csv=new System.Text.StringBuilder("t,groundM,altitudeM,heightAboveSeaM"+(char)10);
            for(int i=0;i<n;i++){
                this.Seek(i*0.1);
                height[i]=this.orbit.HeightAboveSeaMeters;
                csv.Append((i*0.1).ToString("0.0",System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(this.orbit.GroundMeters.ToString("0.00",System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(this.altitudeMeters.ToString("0.00",System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(height[i].ToString("0.00",System.Globalization.CultureInfo.InvariantCulture)).Append((char)10);
            }
            int from=(int)Math.Round(36.0/0.1),to=(int)Math.Round(62.0/0.1);
            double sum=0,max=0;int reversals=0,count=0;double previousSlope=0;
            for(int i=from;i<=to;i++){
                double second=(height[i+1]-2*height[i]+height[i-1])/(0.1*0.1);
                sum+=second*second;max=Math.Max(max,Math.Abs(second));count++;
                double slope=height[i+1]-height[i-1];
                if(i>from&&slope*previousSlope<0&&Math.Abs(slope)>0.2){reversals++;}
                if(Math.Abs(slope)>0.2){previousSlope=slope;}
            }
            string summary="smoothing="+(this.smoothingEnabled?"on":"off")+" 36-62s: rms(h'')="+Math.Sqrt(sum/count).ToString("0.00",System.Globalization.CultureInfo.InvariantCulture)+" m/s^2 max|h''|="+max.ToString("0.00",System.Globalization.CultureInfo.InvariantCulture)+" m/s^2 slopeReversals="+reversals;
            System.IO.File.WriteAllText(System.IO.Path.Combine("Temp","EarthHeight.csv"),csv.ToString());
            System.IO.File.WriteAllText(System.IO.Path.Combine("Temp","EarthHeight.txt"),summary+(char)10);
            this.Seek(0);
        }

        // 木の区画の作り方の記録。まず止まった姿勢で区画がそろうのを待ち(待ちが 0 の状態が 20 フレーム続くまで)、そろったら実時間で飛ぶ。
        // 飛んでいる間、1 フレームごとに (飛行の時刻、フレームの時間、近い木・遠い木の「作った数・作った時間・待ち・速さ・遅れて作った数」) を書く。
        private void ScatterLogFrame(){
            if(this.scatters==null||this.scatters.Length==0){this.scatters=FindObjectsByType<EarthGroundScatter>(FindObjectsInactive.Exclude);}
            if(UnityEngine.Time.realtimeSinceStartup>this.scatterLogDeadline){this.FinishScatterLog("timeout");return;}
            if(this.scatterLogState==1){
                bool ready=this.scatters.Length>0;
                foreach(EarthGroundScatter scatter in this.scatters){
                    if(scatter==null||scatter.Kind==EarthScatterKind.Rocks){continue;}
                    // 近くの木は、高さが範囲(80 m)より上なら、区画が 0 のままが正しい。遠くの木は 1.5 km より下なら区画がある。
                    if(scatter.PendingCount>0||!scatter.PrewarmComplete||(scatter.Kind==EarthScatterKind.TreesFar&&scatter.TileCount==0)){ready=false;}
                }
                this.scatterQuietFrames=ready?this.scatterQuietFrames+1:0;
                if(this.scatterQuietFrames<20){return;}
                foreach(EarthGroundScatter scatter in this.scatters){if(scatter!=null){scatter.ResetMeasurement();}}
                this.scatterCsv.Clear();this.frameMilliseconds.Clear();
                this.scatterCsv.Append("flightT,frameMs");
                foreach(EarthGroundScatter scatter in this.scatters){if(scatter!=null&&scatter.Kind!=EarthScatterKind.Rocks){string k=scatter.Kind.ToString();this.scatterCsv.Append(',').Append(k).Append("Built,").Append(k).Append("BuildMs,").Append(k).Append("Pending,").Append(k).Append("SpeedMps,").Append(k).Append("LateBuilds,").Append(k).Append("WorstLateM");}}
                this.scatterCsv.Append((char)10);
                this.Playing=true;this.scatterLogState=2;
                return;
            }
            var inv=System.Globalization.CultureInfo.InvariantCulture;
            float ms=UnityEngine.Time.unscaledDeltaTime*1000f;
            this.frameMilliseconds.Add(ms);
            this.scatterCsv.Append(this.time.ToString("0.000",inv)).Append(',').Append(ms.ToString("0.0",inv));
            foreach(EarthGroundScatter scatter in this.scatters){
                if(scatter==null||scatter.Kind==EarthScatterKind.Rocks){continue;}
                this.scatterCsv.Append(',').Append(scatter.BuiltThisFrame).Append(',').Append(scatter.BuildMillisecondsThisFrame.ToString("0.0",inv)).Append(',').Append(scatter.PendingCount)
                    .Append(',').Append(scatter.SpeedMetersPerSecond.ToString("0",inv)).Append(',').Append(scatter.LateBuilds).Append(',').Append(scatter.WorstLatenessMeters.ToString("0.0",inv));
            }
            this.scatterCsv.Append((char)10);
            if(!this.Playing){this.FinishScatterLog("done");}
        }

        private void FinishScatterLog(string reason){
            var inv=System.Globalization.CultureInfo.InvariantCulture;
            var text=new System.Text.StringBuilder();
            text.Append("reason=").Append(reason).Append(" frames=").Append(this.frameMilliseconds.Count).Append((char)10);
            if(this.frameMilliseconds.Count>0){
                var sorted=new System.Collections.Generic.List<float>(this.frameMilliseconds);sorted.Sort();
                float sum=0;foreach(float m in sorted){sum+=m;}
                text.Append("frameMs mean=").Append((sum/sorted.Count).ToString("0.0",inv)).Append(" p95=").Append(sorted[(int)(sorted.Count*0.95)].ToString("0.0",inv)).Append(" max=").Append(sorted[sorted.Count-1].ToString("0.0",inv)).Append((char)10);
            }
            if(this.scatters!=null){
                foreach(EarthGroundScatter scatter in this.scatters){
                    if(scatter==null||scatter.Kind==EarthScatterKind.Rocks){continue;}
                    text.Append(scatter.Kind).Append(" lateBuilds=").Append(scatter.LateBuilds).Append(" worstLatenessM=").Append(scatter.WorstLatenessMeters.ToString("0.0",inv))
                        .Append(" visibleDistanceM=").Append(scatter.VisibleDistance.ToString("0.0",inv)).Append(" buildRangeM=").Append(scatter.BuildRange.ToString("0.0",inv)).Append((char)10);
                }
            }
            System.IO.File.WriteAllText(System.IO.Path.Combine("Temp","EarthScatter.csv"),this.scatterCsv.ToString());
            System.IO.File.WriteAllText(System.IO.Path.Combine("Temp","EarthScatter.txt"),text.ToString());
            this.scatterLogState=0;
        }

        private void ApplyEditorFlags(){
            string path=System.IO.Path.Combine("Temp","EarthPlayFlags.txt");
            if(!System.IO.File.Exists(path)){return;}
            foreach(string line in System.IO.File.ReadAllLines(path)){
                string flag=line.Trim().ToLowerInvariant();
                if(flag.StartsWith("seek=",StringComparison.Ordinal)&&double.TryParse(flag.Substring(5),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double seconds)){this.Seek(seconds);}
                else if(flag.StartsWith("from=",StringComparison.Ordinal)&&double.TryParse(flag.Substring(5),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double from)){this.Seek(from);this.Playing=true;}
                else if(flag=="stopnan=on"||flag=="stopnan=off"||flag=="aa=off"){
                    // URP のカメラの設定を、名前で探して切り替える(URP を直に参照しない)。stopNaN = NaN の画素を黒にする、aa=off = アンチエイリアスを切る。
                    Camera camera=Camera.main;
                    Component data=camera!=null?camera.GetComponent("UniversalAdditionalCameraData"):null;
                    if(data!=null){
                        if(flag!="aa=off"){data.GetType().GetProperty("stopNaN")?.SetValue(data,flag=="stopnan=on");}
                        else{
                            System.Reflection.PropertyInfo aa=data.GetType().GetProperty("antialiasing");
                            if(aa!=null){aa.SetValue(data,System.Enum.ToObject(aa.PropertyType,0));}
                        }
                    }
                }
                else if(flag.StartsWith("scatterlog",StringComparison.Ordinal)){
                    double start=44;
                    if(flag.StartsWith("scatterlog=",StringComparison.Ordinal)){double.TryParse(flag.Substring(11),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out start);}
                    this.scatterLogStart=start;this.Seek(start);this.scatterLogState=1;this.scatterQuietFrames=0;this.scatterLogDeadline=UnityEngine.Time.realtimeSinceStartup+240f;this.scatters=null;
                }
                else if(flag=="smooth=off"){this.smoothingEnabled=false;this.smoothGround=null;}
                else if(flag=="heightlog"){this.heightLogFrames=60;}
                else if(flag=="hdrdump"){
                    this.hdrDumpFrames=120;
                    // カメラの通常のフレーム描画の出力先を、浮動小数点のテクスチャにする(強制描画では BRG などの状態が違うため)
                    Camera camera=Camera.main;
                    if(camera!=null){this.hdrTarget=new RenderTexture(1280,720,24,RenderTextureFormat.ARGBFloat);camera.targetTexture=this.hdrTarget;}
                }
                else if(flag=="post=off"){
                    // カメラの後処理(ブルーム・レンズフレアなど)を切る。URP を直に参照しないよう、名前で探して設定する。
                    Camera camera=Camera.main;
                    Component data=camera!=null?camera.GetComponent("UniversalAdditionalCameraData"):null;
                    System.Reflection.PropertyInfo property=data!=null?data.GetType().GetProperty("renderPostProcessing"):null;
                    if(property!=null){property.SetValue(data,false);}
                }
                else if(flag=="trees=off"||flag=="rocks=off"){
                    foreach(EarthGroundScatter item in FindObjectsByType<EarthGroundScatter>(FindObjectsInactive.Include,FindObjectsSortMode.None)){
                        bool isTree=item.gameObject.name.IndexOf("Tree",StringComparison.OrdinalIgnoreCase)>=0;
                        if((flag=="trees=off")==isTree){item.gameObject.SetActive(false);}
                    }
                }
            }
        }
#endif

        private void Update(){
#if UNITY_EDITOR
            if(this.hdrDumpFrames>0&&--this.hdrDumpFrames==0){this.DumpHdr();}
            if(this.scatterLogState!=0){this.ScatterLogFrame();}
            if(this.heightLogFrames>0&&--this.heightLogFrames==0){this.HeightLog();return;}
#endif
            Keyboard keyboard=Keyboard.current;
            Mouse mouse=Mouse.current;
            pointerOverBar=this.showSeekBar&&mouse!=null&&BarRect().Contains(new Vector2(mouse.position.x.ReadValue(),Screen.height-mouse.position.y.ReadValue()));
            if(keyboard!=null){
                if(keyboard.fKey.wasPressedThisFrame){this.Play();return;}
                if(keyboard.hKey.wasPressedThisFrame){this.showSeekBar=!this.showSeekBar;}
                if(keyboard.spaceKey.wasPressedThisFrame){this.TogglePlay();}
                bool shift=keyboard.shiftKey.isPressed;
                if(keyboard.leftArrowKey.wasPressedThisFrame){this.Seek(this.time-(shift?1.0:0.1));}
                if(keyboard.rightArrowKey.wasPressedThisFrame){this.Seek(this.time+(shift?1.0:0.1));}
            }
            if(!this.Playing){return;}
            if(ManualInput(keyboard,mouse)){this.Stop();return;}
            this.Step(UnityEngine.Time.deltaTime*this.speed);
        }

        private static bool ManualInput(Keyboard keyboard,Mouse mouse){
            if(keyboard!=null){
                for(int i=0;i<EarthOrbitCamera.Presets.Length;i++){
                    if(keyboard[Key.Digit1+i].wasPressedThisFrame){return true;}
                }
            }
            // バーの上での操作は、手でカメラを動かす操作ではない
            if(pointerOverBar){return false;}
            return mouse!=null&&(mouse.leftButton.isPressed||mouse.rightButton.isPressed||mouse.scroll.ReadValue().y!=0f);
        }

        private void Step(double dt){
            this.time+=dt;
            if(this.time>=EarthFlightPath.Duration){this.time=EarthFlightPath.Duration;this.Playing=false;}
            this.ApplyPose();
        }

        private void ApplyPose(){
            if(this.orbit==null){this.orbit=this.GetComponent<EarthOrbitCamera>();}
            EarthFlightPath.Pose p=EarthFlightPath.Evaluate(this.time);
            this.altitudeMeters=p.AltitudeMeters;
            double smooth=double.NaN;
            if(this.smoothingEnabled){
                if(this.smoothGround==null){this.BuildSmoothGround();}
                if(this.smoothGround!=null){smooth=this.SmoothGroundAt(this.time);}
            }
            this.orbit.SetPose(p.Latitude,p.Longitude,p.AltitudeMeters,p.Heading,p.Pitch,smooth);
        }

        // 道筋の下の地面の高さを 0.1 秒ごとに読み、山の頂をまたぐ幅(前後 6 秒)の最大でふくらませてから、ぼかす(標準偏差 2 秒)。
        // ふくらませる幅をぼかしの 3 倍にするのは、頂(2〜3 秒で 300 m ほど上下する)でぼかした高さが頂より低くなると、視点がその頂に追従して上下するため(前後 1.5 秒・標準偏差 3 秒では、頂で地面に追従した)。
        private void BuildSmoothGround(){
            int n=(int)Math.Round(EarthFlightPath.Duration/SmoothStep)+1;
            var ground=new double[n];
            for(int i=0;i<n;i++){
                EarthFlightPath.Pose p=EarthFlightPath.Evaluate(i*SmoothStep);
                double g=this.orbit.GroundAtMeters(p.Latitude,p.Longitude);
                if(double.IsNaN(g)){return;}
                ground[i]=g;
            }
            int half=(int)Math.Round(SmoothMaxHalfSeconds/SmoothStep),reach=(int)Math.Round(3.0*SmoothSigmaSeconds/SmoothStep);
            var widened=new double[n];
            for(int i=0;i<n;i++){
                double m=double.MinValue;
                for(int j=Math.Max(0,i-half);j<=Math.Min(n-1,i+half);j++){m=Math.Max(m,ground[j]);}
                widened[i]=m;
            }
            var weights=new double[2*reach+1];
            for(int k=-reach;k<=reach;k++){double x=k*SmoothStep/SmoothSigmaSeconds;weights[k+reach]=Math.Exp(-0.5*x*x);}
            var result=new double[n];
            for(int i=0;i<n;i++){
                double sum=0,total=0;
                for(int k=-reach;k<=reach;k++){int j=Math.Clamp(i+k,0,n-1);sum+=weights[k+reach]*widened[j];total+=weights[k+reach];}
                result[i]=sum/total;
            }
            this.smoothGround=result;
        }

        private double SmoothGroundAt(double seconds){
            double x=Math.Clamp(seconds,0.0,EarthFlightPath.Duration)/SmoothStep;
            int i=Math.Min((int)x,this.smoothGround.Length-2);
            double u=x-i;
            return this.smoothGround[i]*(1-u)+this.smoothGround[i+1]*u;
        }

        /// <summary>道筋の上の時刻(秒)へ移り、そこで止める。</summary>
        public void Seek(double seconds){
            this.Playing=false;
            this.time=Math.Clamp(seconds,0.0,EarthFlightPath.Duration);
            this.ApplyPose();
        }

        private void TogglePlay(){
            if(this.Playing){this.Stop();return;}
            if(this.time>=EarthFlightPath.Duration-1e-6){this.Play();}else{this.Playing=true;}
        }

        // 画面の大きさに合わせた倍率(高さ 720 画素で 1 倍)
        private static float Scale=>Mathf.Max(1f,Screen.height/720f);

        // 画面(左上が原点)の中のバーの長方形
        private static Rect BarRect(){
            float s=Scale;
            float height=100f*s;
            return new Rect(16f*s,Screen.height-height-16f*s,Screen.width-32f*s,height);
        }

        private void OnGUI(){
            if(!this.showSeekBar||!Application.isPlaying){return;}
            float s=Scale;
            Rect bar=BarRect();
            GUI.Box(bar,GUIContent.none);
            GUIStyle label=new GUIStyle(GUI.skin.label){fontSize=Mathf.RoundToInt(16*s),alignment=TextAnchor.MiddleLeft,richText=false};
            GUIStyle button=new GUIStyle(GUI.skin.button){fontSize=Mathf.RoundToInt(16*s)};
            float pad=10f*s;
            Rect buttonRect=new Rect(bar.x+pad,bar.y+pad,92f*s,26f*s);
            if(GUI.Button(buttonRect,this.Playing?"一時停止":"再生",button)){this.TogglePlay();}
            string altitude=this.altitudeMeters>=1000.0?(this.altitudeMeters/1000.0).ToString("0.00")+" km":this.altitudeMeters.ToString("0.0")+" m";
            string text="時刻 "+this.time.ToString("0.00")+" / "+EarthFlightPath.Duration.ToString("0.0")+" 秒    高度 "+altitude+"    (左右キー 0.1 秒、Shift 1 秒、スペース 再生/停止、H 隠す)";
            GUI.Label(new Rect(buttonRect.xMax+pad,bar.y+pad,bar.width-buttonRect.width-3f*pad,26f*s),text,label);
            // 今のカメラの姿勢。そのまま撮影(EarthCapture の -earthPoses)へ貼れる形(名前=緯度,経度,高度km,向き,俯角)で出す。
            if(this.orbit==null){this.orbit=this.GetComponent<EarthOrbitCamera>();}
            string pose="姿勢 p="+this.orbit.LatitudeDegrees.ToString("0.0000")+","+this.orbit.LongitudeDegrees.ToString("0.0000")+","+(this.orbit.AltitudeMeters/1000.0).ToString("0.0000")+","+this.orbit.HeadingDegrees.ToString("0.0")+","+this.orbit.PitchDegrees.ToString("0.0")+"    (緯度,経度,高度km,向き,俯角)";
            GUI.Label(new Rect(bar.x+pad,bar.y+pad+28f*s,bar.width-2f*pad,26f*s),pose,label);
            Rect sliderRect=new Rect(bar.x+pad,bar.y+pad+62f*s,bar.width-2f*pad,24f*s);
            float value=GUI.HorizontalSlider(sliderRect,(float)this.time,0f,(float)EarthFlightPath.Duration);
            if(Mathf.Abs(value-(float)this.time)>1e-4f){this.Seek(value);}
        }
    }
}
