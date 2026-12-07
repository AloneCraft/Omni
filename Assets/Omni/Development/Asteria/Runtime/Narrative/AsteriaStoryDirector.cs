using System;
using UnityEngine;
using UnityEngine.Timeline;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// 物語の進行（M5）。Asteria.unity の StoryDirector に付き、語り（AsteriaNarration）の時計に合わせて、Main Camera を AsteriaStoryTimeline のショットに沿って動かし、
    /// ショットの切り替えで主星の時刻を替える。Play すると語りも始める。Stop か、自由カメラの入力で止まる（入力が無ければ最後まで進む）。
    /// ショットの位置は世界の座標（惑星の中心が原点）へ解く: 惑星の極座標・地表（地面からの高さと、基準半径からの高さ）・移民船の局所座標・衛星からのずれ。
    /// 同じ種類の始点と終点は、その種類の値（緯度・経度・高さ、局所の座標）を補間する（緯度・経度の補間は地表に沿う弧になり、惑星の中を突き抜けない）。
    /// 種類が違うときは、世界の座標を直線で補間する。
    /// D2（夜の通りの局所座標のショット）では、発着台の昇降台（AsteriaLandmarks）をカメラの目の高さに合わせて動かし、夜の通り（AsteriaStreet）を置く。
    /// 物語の終わり（AsteriaStoryTimeline.Duration）で止め、自由カメラを夜の通りの歩行（D2 の終わりの姿勢: s = <see cref="AsteriaStoryTimeline.DescentStandNorth"/> m、x = 0、北向き）にする。
    /// D2 が舞台に残した変更（通り・昇降台・主星）は <see cref="RestoreStage"/> で D2 の前へ戻す（<see cref="AsteriaStoryStage"/>）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AsteriaStoryDirector:MonoBehaviour{
        /// <summary>
        /// エンディング（D1 の終わりの暗転）の扱い（計画書 DevelopmentDocs/Plans/AsteriaNightStreet.md「未決定」の降下とエンディングの順序）。
        /// TitleThenEpilogue（案 B、既定）: 今の暗転とタイトル「つづく」を残し、黒を <see cref="EndingHoldSeconds"/> 秒置いてから D2 の降下をエピローグとして明るくする。
        /// 既存の Player・Web のエンディングの受入（終わりの 7 秒前から流してタイトルを撮る）は、基準の時刻を EndingTime にすればそのまま通る。
        /// NoTitle（案 A）: 暗転は残し、タイトルを出さず、黒を置かずに D2 の頭から明るくする。受入の変更が要る（Player の smoke の 07b_ending_title と、
        /// Web の通しの確認のタイトルの項目を「暗転だけ」に替える。計画書の「降下とエンディングの順序」の節）。
        /// </summary>
        public enum AsteriaEndingStyle{TitleThenEpilogue,NoTitle}
        /// <summary>採用しているエンディングの扱い（定数で切り替える）。</summary>
        public const AsteriaEndingStyle EndingStyle=AsteriaEndingStyle.TitleThenEpilogue;

        /// <summary>主星の時刻の基準の地点（名所の塔。寸法表 landmarks.heroTower）。</summary>
        public const double SunLatitude=0.259,SunLongitude=0.700;

        [SerializeField]private AsteriaShading m_Shading;
        [SerializeField]private AsteriaNarration m_Narration;
        [SerializeField]private AsteriaColonyShip m_Ship;
        [SerializeField]private AsteriaFreeCamera m_FreeCamera;
        [SerializeField]private AsteriaSwarm m_Swarm;
        [SerializeField]private AsteriaLander m_Lander;
        [SerializeField]private AsteriaRelay m_Relay;
        [SerializeField]private L.Transform m_Viewer;
        [Tooltip("物語の Timeline(ショットの並びの正本。クリップ 1 本が 1 ショット)。クリップを動かす・伸ばす・値を直すと物語が変わる。無い・不正なら物語は始まらない。")]
        [SerializeField]private TimelineAsset m_StoryTimeline;
        /// <summary>物語の Timeline(ショットの並びの正本)。</summary>
        public TimelineAsset StoryTimeline{get=>this.m_StoryTimeline;set=>this.m_StoryTimeline=value;}
        private bool storyLoaded;

        /// <summary>
        /// 係留中の着陸艇の位置（船の局所座標: 下 = 惑星の側へ DockDistance m、前後は Z = DockZ。船の胴は半径 10.8 m 以下の区間なので、屋根を胴へ向けて 0.15 m 離す。着陸艇の高さ 4.7 m）。
        /// 係留を解くと、船の局所の −Y（惑星の側）へ、加速度 SeparationAcceleration（m/s²）で離れる。
        /// </summary>
        public const float DockDistance=10.8f+0.15f+4.7f,DockZ=-56f;
        public const double SeparationAcceleration=0.6;
        /// <summary>カメラの前方に付いて降りる着陸艇（Chase）の、カメラからの位置（前 / 右 / 下 m）と、機首の向きの振り（カメラの上の軸まわり°）。</summary>
        public const float ChaseForward=55f,ChaseRight=5f,ChaseDown=5.5f,ChaseYaw=-28f;
        /// <summary>着陸の降下を始めるときの発着台からの高さ（m）。</summary>
        public const double LandingHover=25;

        private AsteriaHeightSource height;
        private bool active,ended;
        private double[] moonRadius;
        private AsteriaStoryShot lastShot;
        // 夜の通りの枠（D2）・昇降台・夜の通り（Scene の参照ではなく実行時に探す。無ければ D2 は位置を解けず、台・通りを出さない）
        private AsteriaLandmarks landmarks;
        private AsteriaStreet street;
        private AsteriaStoryStage stage;

        /// <summary>物語が進んでいるか。</summary>
        public bool Active=>this.active;
        /// <summary>物語が終わりまで進んで止まった（D2 の後、自由カメラを歩行にした）。自由カメラの操作や Stop で止めたときは false。次の PlayFrom で false に戻る。</summary>
        public bool Ended=>this.ended;
        /// <summary>いまのショットの名前（無ければ空）。</summary>
        public string CurrentShotName=>this.lastShot?.Name??string.Empty;

        /// <summary>AsteriaSceneBuilder から参照を設定します。</summary>
        public void Configure(AsteriaShading shading,AsteriaNarration narration,AsteriaColonyShip ship,AsteriaFreeCamera freeCamera,L.Transform viewer,AsteriaSwarm swarm=null,AsteriaLander lander=null,AsteriaRelay relay=null){
            this.m_Shading=shading;this.m_Narration=narration;this.m_Ship=ship;this.m_FreeCamera=freeCamera;this.m_Viewer=viewer;this.m_Swarm=swarm;this.m_Lander=lander;this.m_Relay=relay;
        }

        /// <summary>
        /// 物語の Timeline のアセットからショットの並びを読み、使う(<see cref="AsteriaStoryTimeline.TryUse"/>)。他の部品(BGM・Web の準備)も同じ並びを読むので、Awake で読む。
        /// 無い・不正なら、エラーを出して物語を始めない(コードの表へ戻らない)。
        /// </summary>
        private void Awake(){this.LoadStory();}

        /// <summary>ショットの並びをアセットから読み直す(読めたら true)。</summary>
        public bool LoadStory(){
            this.storyLoaded=false;
            if(!AsteriaStoryShotTrack.TryRead(this.m_StoryTimeline,out AsteriaStoryShot[] shots,out string error)||!AsteriaStoryTimeline.TryUse(shots,out error)){
                Debug.LogError("[Asteria] 物語の Timeline を使えないので、物語を始めません: "+error,this);
                return false;
            }
            this.storyLoaded=true;
            return true;
        }

        private void Start(){
            if(this.m_Shading==null||this.m_Viewer==null){
                Debug.LogError("[Asteria] 物語の進行の参照が不足しています。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            this.height=new AsteriaHeightSource(this.m_Shading.World,this.m_Shading.Layout);
            AsteriaMoon[] moons=AsteriaMoon.Read(this.m_Shading.World);
            this.moonRadius=new double[moons.Length];
            for(int i=0;i<moons.Length;i++){this.moonRadius[i]=moons[i].Radius;}
        }

        /// <summary>物語の時刻 from 秒から、語りと一緒に始める。</summary>
        public bool PlayFrom(double from){
            if(this.height==null||!this.storyLoaded){return false;}
            if(this.m_Narration!=null&&!this.m_Narration.PlayFrom(from)){return false;}
            this.active=true;this.ended=false;
            // 歩行のままだと、次の入力で今のカメラが通りへ写されるので、飛行へ戻しておく（物語の間はカメラを物語が置く）
            this.m_FreeCamera?.ExitWalk();
            this.ApplyAt(from);
            return true;
        }

        /// <summary>物語を止める（語りも止める）。カメラはそのまま。</summary>
        public void Stop(){
            this.active=false;
            // 空中に止まった着陸艇は消す（発着台に降りたあとの駐機は残す）
            if(this.m_Lander!=null&&this.lastShot!=null&&this.lastShot.Lander!=AsteriaLanderMode.Pad){this.m_Lander.Hide();}
            this.m_Narration?.Stop();
        }

        private void LateUpdate(){
            // 終わりの画面は、自由カメラを操作し始めたら外す（操作できる画面へ戻る）
            if(this.ended&&this.m_FreeCamera!=null&&this.m_FreeCamera.Engaged){this.ended=false;}
            if(!this.active||this.height==null){return;}
            if(this.m_FreeCamera!=null&&this.m_FreeCamera.Engaged){this.Stop();return;}
            double time=this.m_Narration!=null?this.m_Narration.ClockSeconds:0;
            this.ApplyAt(time);
            if(time>=AsteriaStoryTimeline.Duration){
                this.ended=true;this.Stop();
                // D2 の終わりの姿勢（台の北の縁の目の高さ、北向き水平）のまま歩行へ渡す
                if(this.m_FreeCamera!=null&&!this.m_FreeCamera.EnterWalk(AsteriaStoryTimeline.DescentStandNorth,0,0)){Debug.LogWarning("[Asteria] 物語の終わりに歩行へ入れません: "+this.m_FreeCamera.LastWalkRefusal);}
            }
        }

        /// <summary>時刻 time（物語の秒）のカメラの姿勢を置き、ショットが替わっていれば主星の時刻を替える（声は鳴らさない。撮影の確認用にも使う）。</summary>
        public void ApplyAt(double time){
            if(this.height==null||!this.storyLoaded){return;}
            AsteriaStoryShot shot=AsteriaStoryTimeline.ShotAt(time,out double fraction);
            double move=Math.Clamp((fraction-shot.MoveStart)/Math.Max(1e-9,shot.MoveEnd-shot.MoveStart),0,1);
            double t=move*move*(3-2*move);
            if(!ReferenceEquals(shot,this.lastShot)){
                this.lastShot=shot;
                if(shot.Sun!=AsteriaStorySun.Keep){
                    var sun=shot.Sun==AsteriaStorySun.Day?AsteriaTimeOfDay.Day:shot.Sun==AsteriaStorySun.Dusk?AsteriaTimeOfDay.Dusk:AsteriaTimeOfDay.Night;
                    this.Stage.BeforeSunChange(shot.CameraFrom.Kind==AsteriaStoryPointKind.StreetLocal);
                    this.m_Shading.SetTimeOfDay(sun,SunLatitude,SunLongitude,true);
                }
            }
            Resolve(shot.CameraFrom,shot.CameraTo,t,out double cx,out double cy,out double cz);
            Resolve(shot.TargetFrom,shot.TargetTo,t,out double tx,out double ty,out double tz);
            double dx=tx-cx,dy=ty-cy,dz=tz-cz;
            if(shot.AngularPan){
                // 視線の向きを、始点の向きから終点の向きへ球面補間する（PanStart より前は始点の向き）
                Resolve(shot.TargetFrom,out double fx,out double fy,out double fz);
                Resolve(shot.TargetTo,out double ex,out double ey,out double ez);
                Vector3 from=new Vector3((float)(fx-cx),(float)(fy-cy),(float)(fz-cz)).normalized,to=new Vector3((float)(ex-cx),(float)(ey-cy),(float)(ez-cz)).normalized;
                double p=Math.Clamp((fraction-shot.PanStart)/Math.Max(1e-9,shot.PanEnd-shot.PanStart),0,1);
                Vector3 look=Vector3.Slerp(from,to,(float)(p*p*(3-2*p)));
                dx=look.x;dy=look.y;dz=look.z;
            }
            if(!(dx*dx+dy*dy+dz*dz>1e-6)){return;}
            double r=Math.Sqrt(cx*cx+cy*cy+cz*cz);
            Vector3 up=new((float)(cx/r),(float)(cy/r),(float)(cz/r));
            bool street=shot.CameraFrom.Kind==AsteriaStoryPointKind.StreetLocal;
            if(street&&this.TryStreetFrame(out AsteriaStreetFrame streetFrame)){
                // 通りの上（歩行と同じ軸。D2 の終わりの姿勢が歩行の最初の姿勢と一致する）
                up=new Vector3((float)streetFrame.UpX,(float)streetFrame.UpY,(float)streetFrame.UpZ);
            }
            this.UpdateStreetScene(street,cx,cy,cz);   // D2 の通り・昇降台（舞台に残る変更は RestoreStage で戻す）
            if(shot.CameraFrom.Kind==AsteriaStoryPointKind.ShipLocal&&this.m_Ship!=null){up=this.m_Ship.transform.rotation*Vector3.up;}
            if(shot.CameraFrom.Kind==AsteriaStoryPointKind.RelayLocal&&this.m_Relay!=null){
                // 中継の上は主星の向き（視線とほぼ平行）なので、上は板の面の中の Z 軸にする（視線が上と平行になって向きが定まらないのを避ける）
                up=Quaternion.FromToRotation(Vector3.up,this.m_Relay.Normal)*Vector3.forward;
            }
            if((shot.CameraFrom.Kind==AsteriaStoryPointKind.MoonSurface||shot.CameraFrom.Kind==AsteriaStoryPointKind.MoonSunSurface)&&this.TryMoonCenter(shot.CameraFrom.Index,out double mx,out double my,out double mz)){
                // 衛星の表面では、上は衛星の中心から離れる向き
                double mr=Math.Sqrt((cx-mx)*(cx-mx)+(cy-my)*(cy-my)+(cz-mz)*(cz-mz));
                if(mr>0){up=new Vector3((float)((cx-mx)/mr),(float)((cy-my)/mr),(float)((cz-mz)/mr));}
            }
            this.m_Viewer.LocalPosition=AsteriaMath.Vector(cx,cy,cz);
            Vector3 lookDirection=new Vector3((float)dx,(float)dy,(float)dz);
            // 視線が上とほぼ平行（惑星の真下を見る、船の下を見る）なら、向きが定まらない。上を別の軸（惑星の座標の Z、それも平行なら X）に替える
            if(Mathf.Abs(Vector3.Dot(lookDirection.normalized,up.normalized))>0.97f){up=Mathf.Abs(Vector3.Dot(lookDirection.normalized,Vector3.forward))<0.9f?Vector3.forward:Vector3.right;}
            Quaternion cameraRotation=Quaternion.LookRotation(lookDirection,up);
            this.m_Viewer.LocalRotation=AsteriaMath.Rotation(cameraRotation);
            this.m_Viewer.SyncUnityTransform();
            this.UpdateLander(time,shot,cx,cy,cz,cameraRotation);
            Camera camera=this.m_Viewer.GetComponent<Camera>();
            if(camera!=null){
                double fov=shot.Fov;
                if(shot.FovTo>0){
                    double z=Math.Clamp((fraction-shot.FovStart)/Math.Max(1e-9,1-shot.FovStart),0,1);
                    fov=shot.Fov*Math.Pow(shot.FovTo/shot.Fov,z*z*(3-2*z));
                }
                camera.fieldOfView=(float)fov;
            }
            this.m_FreeCamera?.ExitWalk();
            this.m_FreeCamera?.Release();
        }

        // ───────────────────────── 夜の通り（D2） ─────────────────────────

        /// <summary>夜の通りの枠（名所の塔の Site から。AsteriaLandmarks の Start の後）。</summary>
        private bool TryStreetFrame(out AsteriaStreetFrame frame){
            if(this.landmarks==null){this.landmarks=FindAnyObjectByType<AsteriaLandmarks>();}
            if(this.landmarks!=null&&this.landmarks.StreetFrame.IsValid){frame=this.landmarks.StreetFrame;return true;}
            return AsteriaStreetFrame.TryFromLandmarks(this.landmarks,this.m_Shading.World,out frame);
        }

        /// <summary>
        /// D2 の間は、昇降台の上面をカメラの目の高さ − 1.7 m に置き（発着台の上面と <see cref="AsteriaElevatorModel.BottomClearance"/> = 8 cm で止める）、夜の通りを置く（物語が置いたものだけ、D2 より前へ戻ると片付ける）。
        /// D2 より前のショットでは、台を上（発着台の開口を埋める位置）へ戻す。
        /// </summary>
        private void UpdateStreetScene(bool d2,double cx,double cy,double cz){
            double eye=double.NaN;
            if(d2&&this.TryStreetFrame(out AsteriaStreetFrame frame)){frame.ToLocal(cx,cy,cz,out _,out eye,out _);}
            this.Stage.Update(d2,eye);
        }

        private AsteriaStoryStage Stage=>this.stage??=new AsteriaStoryStage(new StageTarget(this));

        /// <summary>
        /// D2 が舞台に残した変更を D2 の前へ戻す: 昇降台を上へ、物語が置いた夜の通りを片付け、主星を D2 の前の位置へ、歩行をやめる。
        /// 物語が止まっていても呼べる（Player の撮影が D2 の後に別の場面を撮る前に呼ぶ。通りを置いたまま・台を下ろしたまま・主星を夜のまま撮らないため）。
        /// 進行中なら止める。昇降台は常に上へ戻す。通りと主星は、D2 を通っていなければ変えない（<see cref="AsteriaStoryStage.Restore"/>）。
        /// </summary>
        public void RestoreStage(){
            if(this.active){this.Stop();}
            this.m_FreeCamera?.ExitWalk();
            this.m_FreeCamera?.Release();
            this.Stage.Restore();
            this.ended=false;
            // 次の PlayFrom が、今のショットの副作用（主星・通り）をもう一度評価する
            this.lastShot=null;
        }

        /// <summary>D2 の舞台（通り・昇降台・主星）への口の実装。</summary>
        private sealed class StageTarget:IAsteriaStoryStageTarget{
            private readonly AsteriaStoryDirector director;
            public StageTarget(AsteriaStoryDirector director){this.director=director;}
            private AsteriaStreet Street{
                get{
                    if(this.director.street==null){this.director.street=FindAnyObjectByType<AsteriaStreet>();}
                    return this.director.street;
                }
            }
            private AsteriaLandmarks Landmarks{
                get{
                    this.director.TryStreetFrame(out _);   // landmarks を探す
                    return this.director.landmarks;
                }
            }
            public bool StreetShown=>this.Street!=null&&this.Street.Shown;
            public void ShowStreet(){
                if(this.Street==null){throw new InvalidOperationException("AsteriaStreet がありません。");}
                this.Street.Show();
            }
            public void HideStreet(){this.Street?.Hide();}
            public bool ElevatorAvailable=>this.director.TryStreetFrame(out _)&&this.Landmarks!=null&&this.Landmarks.ElevatorAvailable;
            public double ElevatorTopHeight=>this.Landmarks!=null?this.Landmarks.ElevatorTopHeight:0;
            public void SetElevatorHeight(double height){this.Landmarks?.SetElevatorHeight(height);}
            public Vector2 SubsolarPoint{
                get=>this.director.m_Shading.SubsolarPoint;
                set=>this.director.m_Shading.SetSubsolarPoint(value.x,value.y,true);
            }
            public void Warn(string message)=>Debug.LogWarning(message);
        }

        // ───────────────────────── エンディング ─────────────────────────

        /// <summary>
        /// エンディングの黒への暗転が始まる、D1 の終わり（AsteriaStoryTimeline.EndingTime）より前の秒数と、タイトルが出る秒数。
        /// 案 B は黒を EndingHoldSeconds 秒置き（タイトルは最後の EndingTitleOutSeconds 秒で消える）、続く EpilogueFadeInSeconds 秒で D2 を明るくする。
        /// </summary>
        public const double EndingFadeSeconds=6,EndingTitleSeconds=4,EndingHoldSeconds=3,EndingTitleOutSeconds=1,EpilogueFadeInSeconds=3;
        private GUIStyle titleStyle,subStyle;
        private Font japaneseFont;

        /// <summary>採用しているエンディングの扱いでの暗転の濃さ（0..1）。</summary>
        public static double EndingFade(double clock)=>EndingFade(clock,EndingStyle);

        /// <summary>
        /// エンディングの暗転の濃さ（0..1）。D1 の終わりの EndingFadeSeconds 前から黒へ上がり、案 B は EndingHoldSeconds 秒黒のまま、その後 EpilogueFadeInSeconds 秒で 0 へ下がる
        /// （D2 の降下が見える）。案 A は黒を置かずに下がる。物語が止まっていても時計の値だけで決まる。
        /// </summary>
        public static double EndingFade(double clock,AsteriaEndingStyle style){
            double end=AsteriaStoryTimeline.EndingTime;
            if(clock<=end){return Math.Clamp((clock-(end-EndingFadeSeconds))/EndingFadeSeconds,0,1);}
            double hold=style==AsteriaEndingStyle.TitleThenEpilogue?EndingHoldSeconds:0;
            return Math.Clamp(1-(clock-(end+hold))/EpilogueFadeInSeconds,0,1);
        }

        /// <summary>採用しているエンディングの扱いでのタイトルの濃さ（0..1）。</summary>
        public static double EndingTitleAlpha(double clock)=>EndingTitleAlpha(clock,EndingStyle);

        /// <summary>タイトル「アステリア」「つづく」の濃さ（0..1）。案 B は D1 の終わりの EndingTitleSeconds 前から出て、黒を置く間の最後の EndingTitleOutSeconds 秒で消える。案 A は出さない。</summary>
        public static double EndingTitleAlpha(double clock,AsteriaEndingStyle style){
            if(style!=AsteriaEndingStyle.TitleThenEpilogue){return 0;}
            double end=AsteriaStoryTimeline.EndingTime;
            double rise=Math.Clamp((clock-(end-EndingTitleSeconds))/EndingTitleSeconds*1.5,0,1);
            double fall=Math.Clamp((end+EndingHoldSeconds-clock)/EndingTitleOutSeconds,0,1);
            return rise*fall;
        }

        private void OnGUI(){
            // 暗転とタイトルは語りの時計で決まる（終わりまで進んで止まったあとは D2 の後なので暗転は 0）
            if(!this.ended&&(this.m_Narration==null||!this.m_Narration.Playing)){return;}
            double clock=this.ended?AsteriaStoryTimeline.Duration:this.m_Narration.ClockSeconds;
            double fade=EndingFade(clock);
            if(fade<=0){return;}
            float scale=Screen.height/1080f;
            GUI.color=new Color(0,0,0,(float)(fade*fade*(3-2*fade)));
            GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),Texture2D.whiteTexture);
            double title=EndingTitleAlpha(clock);
            if(title>0&&this.m_Narration!=null){
                bool japanese=this.m_Narration.Japanese;
                this.EnsureEndingStyles(japanese,scale);
                float alpha=(float)title;
                GUI.color=new Color(0.82f,1f,0.86f,alpha);
                GUI.Label(new Rect(0,Screen.height*0.40f,Screen.width,110*scale),japanese?"アステリア":"ASTERIA",this.titleStyle);
                GUI.Label(new Rect(0,Screen.height*0.40f+120*scale,Screen.width,50*scale),japanese?"つづく":"To be continued",this.subStyle);
            }
            GUI.color=Color.white;
        }

        private void EnsureEndingStyles(bool japanese,float scale){
            int size=Mathf.RoundToInt(88*scale);
            if(this.titleStyle!=null&&this.titleStyle.fontSize==size){return;}
            Font font=null;
            if(japanese){
                this.japaneseFont??=Font.CreateDynamicFontFromOSFont(new[]{"Yu Gothic UI","Meiryo UI","Meiryo","MS UI Gothic","Noto Sans CJK JP","Arial"},size);
                font=this.japaneseFont;
            }
            this.titleStyle=new GUIStyle(GUI.skin.label){fontSize=size,alignment=TextAnchor.MiddleCenter,font=font};
            this.subStyle=new GUIStyle(GUI.skin.label){fontSize=Mathf.RoundToInt(30*scale),alignment=TextAnchor.MiddleCenter,font=font};
            this.titleStyle.normal.textColor=Color.white;this.subStyle.normal.textColor=Color.white;
        }

        private void OnDestroy(){
            if(this.japaneseFont!=null){Destroy(this.japaneseFont);}
        }

        // ───────────────────────── 位置の解決 ─────────────────────────

        private void Resolve(AsteriaStoryPoint from,AsteriaStoryPoint to,double t,out double x,out double y,out double z){
            if(from.Kind==to.Kind&&from.Index==to.Index){
                this.Resolve(new AsteriaStoryPoint(from.Kind,Mix(from.A,to.A,t),Mix(from.B,to.B,t),Mix(from.C,to.C,t),from.Index),out x,out y,out z);
                return;
            }
            this.Resolve(from,out double fx,out double fy,out double fz);
            this.Resolve(to,out double ex,out double ey,out double ez);
            x=Mix(fx,ex,t);y=Mix(fy,ey,t);z=Mix(fz,ez,t);
        }

        private void Resolve(AsteriaStoryPoint p,out double x,out double y,out double z){
            x=y=z=0;
            switch(p.Kind){
                case AsteriaStoryPointKind.PlanetPolar:
                case AsteriaStoryPointKind.SurfaceAboveGround:
                case AsteriaStoryPointKind.SurfaceAbsolute:{
                    AsteriaFrames.BodyFromLatLon(p.A,p.B,out double ux,out double uy,out double uz);
                    double radius;
                    if(p.Kind==AsteriaStoryPointKind.PlanetPolar){radius=p.C;}
                    else{
                        double radiusBase=this.m_Shading.Layout.Radius;
                        radius=p.Kind==AsteriaStoryPointKind.SurfaceAbsolute?radiusBase+p.C:radiusBase+this.height.SampleHeightMeters(ux,uy,uz,0)+p.C;
                    }
                    x=ux*radius;y=uy*radius;z=uz*radius;
                    break;
                }
                case AsteriaStoryPointKind.ShipLocal:{
                    if(this.m_Ship==null||!TryOffset(this.m_Ship.transform,this.m_Shading.PlanetTransform,out x,out y,out z)){x=y=z=0;break;}
                    Vector3 world=this.m_Ship.transform.rotation*new Vector3((float)p.A,(float)p.B,(float)p.C);
                    x+=world.x;y+=world.y;z+=world.z;
                    break;
                }
                case AsteriaStoryPointKind.SwarmLocal:{
                    if(this.m_Swarm==null||this.m_Swarm.Model==null){x=y=z=0;break;}
                    int index=p.Index<0?this.m_Swarm.Model.LargestBrokenIndex():p.Index;
                    if(index<0||!this.m_Swarm.TryGetCollectorPosition(index,out x,out y,out z)){x=y=z=0;break;}
                    AsteriaCollector collector=this.m_Swarm.Model.Collectors[index];
                    Quaternion frame=Quaternion.FromToRotation(Vector3.up,collector.Normal)*Quaternion.AngleAxis(collector.Roll*Mathf.Rad2Deg,Vector3.up);
                    Vector3 offset=frame*new Vector3((float)p.A,(float)p.B,(float)p.C);
                    x+=offset.x;y+=offset.y;z+=offset.z;
                    break;
                }
                case AsteriaStoryPointKind.RelayLocal:{
                    if(this.m_Relay==null||!this.m_Relay.enabled){x=y=z=0;break;}
                    Vector3 offset=Quaternion.FromToRotation(Vector3.up,this.m_Relay.Normal)*new Vector3((float)p.A,(float)p.B,(float)p.C);
                    x=this.m_Relay.RelayX+offset.x;y=this.m_Relay.RelayY+offset.y;z=this.m_Relay.RelayZ+offset.z;
                    break;
                }
                case AsteriaStoryPointKind.MoonSurface:
                case AsteriaStoryPointKind.MoonSunSurface:{
                    if(!this.TryMoonCenter(p.Index,out double mx,out double my,out double mz)){x=y=z=0;break;}
                    double mr=Math.Sqrt(mx*mx+my*my+mz*mz);
                    if(!(mr>0)||this.moonRadius==null||p.Index<0||p.Index>=this.moonRadius.Length){x=y=z=0;break;}
                    // +X は惑星の中心の向き（MoonSurface）か主星の向き（MoonSunSurface）、軌道の法線（天体座標の Z）を +Z に直交化した座標
                    Vector3 toPlanet=p.Kind==AsteriaStoryPointKind.MoonSunSurface?this.m_Shading.SunDirection:new Vector3((float)(-mx/mr),(float)(-my/mr),(float)(-mz/mr));
                    Vector3 axisY=Vector3.Cross(Vector3.forward,toPlanet).normalized;
                    Vector3 axisZ=Vector3.Cross(toPlanet,axisY);
                    double lat=p.A*Math.PI/180,lon=p.B*Math.PI/180,radius=this.moonRadius[p.Index]+p.C;
                    double cl=Math.Cos(lat);
                    x=mx+radius*(cl*Math.Cos(lon)*toPlanet.x+cl*Math.Sin(lon)*axisY.x+Math.Sin(lat)*axisZ.x);
                    y=my+radius*(cl*Math.Cos(lon)*toPlanet.y+cl*Math.Sin(lon)*axisY.y+Math.Sin(lat)*axisZ.y);
                    z=mz+radius*(cl*Math.Cos(lon)*toPlanet.z+cl*Math.Sin(lon)*axisY.z+Math.Sin(lat)*axisZ.z);
                    break;
                }
                case AsteriaStoryPointKind.StreetLocal:{
                    if(!this.TryStreetFrame(out AsteriaStreetFrame frame)){x=y=z=0;break;}
                    frame.ToBody(p.A,p.B,p.C,out x,out y,out z);
                    break;
                }
                case AsteriaStoryPointKind.MoonOffset:{
                    Transform moon=this.m_Shading.MoonTransform(p.Index);
                    if(moon==null||!TryOffset(moon,this.m_Shading.PlanetTransform,out x,out y,out z)){x=y=z=0;break;}
                    x+=p.A;y+=p.B;z+=p.C;
                    break;
                }
            }
        }

        /// <summary>ショットの着陸艇の扱い（AsteriaLanderMode）に従って、着陸艇を置く。</summary>
        private void UpdateLander(double time,AsteriaStoryShot shot,double cx,double cy,double cz,Quaternion cameraRotation){
            AsteriaLander lander=this.m_Lander;
            if(lander==null){return;}
            switch(shot.Lander){
                case AsteriaLanderMode.Docked:
                case AsteriaLanderMode.Separating:{
                    if(this.m_Ship==null||!TryOffset(this.m_Ship.transform,this.m_Shading.PlanetTransform,out double sx,out double sy,out double sz)){lander.Hide();return;}
                    double since=shot.Lander==AsteriaLanderMode.Separating?Math.Max(0,time-AsteriaStoryTimeline.SeparationStart):0;
                    double drop=0.5*SeparationAcceleration*since*since;
                    Quaternion shipRotation=this.m_Ship.transform.rotation;
                    Vector3 offset=shipRotation*new Vector3(0,(float)(-(DockDistance+drop)),DockZ);
                    // 屋根を船の軸へ向ける（足は惑星の側）: 着陸艇の局所 +Y を船の −Y へ、機首は船の +Z（前）のまま
                    lander.Place(sx+offset.x,sy+offset.y,sz+offset.z,shipRotation*Quaternion.AngleAxis(180,Vector3.forward),0,0);
                    break;
                }
                case AsteriaLanderMode.Chase:{
                    Vector3 forward=cameraRotation*Vector3.forward,up=cameraRotation*Vector3.up,right=cameraRotation*Vector3.right;
                    Vector3 offset=forward*ChaseForward+right*ChaseRight-up*ChaseDown;
                    double altitude=Math.Sqrt(cx*cx+cy*cy+cz*cz)-this.m_Shading.Layout.Radius;
                    // 機首の赤熱: 高度 100 km 以下で上がり、60 km で最大、15 km 以下で下がる（大気突入の発光〔演出〕。空力加熱の計算ではない）
                    double heat=Math.Clamp((1.0e5-altitude)/4.0e4,0,1)*Math.Clamp((altitude-1.5e4)/1.5e4,0,1);
                    lander.Place(cx+offset.x,cy+offset.y,cz+offset.z,Quaternion.LookRotation(Quaternion.AngleAxis(ChaseYaw,up)*forward,up),(float)heat,0.25f);
                    break;
                }
                case AsteriaLanderMode.Pad:{
                    AsteriaFrames.BodyFromLatLon(AsteriaStoryTimeline.PadLatitude-AsteriaStoryTimeline.LanderSouthDegrees,AsteriaStoryTimeline.PadLongitude,out double ux,out double uy,out double uz);
                    double u=Math.Clamp((time-AsteriaStoryTimeline.LandingStart)/(AsteriaStoryTimeline.TouchdownTime-AsteriaStoryTimeline.LandingStart),0,1);
                    double hover=LandingHover*(1-u*u*(3-2*u));
                    double radius=this.m_Shading.Layout.Radius+AsteriaStoryTimeline.PadAltitude+hover;
                    AsteriaFreeCameraModel.Basis(ux,uy,uz,out double ex,out double ey,out double ez,out _,out _,out _);
                    // 降りる間は、機体の下の 4 つのノズルが逆噴射する（接地までに弱まる）。尾のメインの噴射は使わない。降りたあとは止める
                    float lift=time<AsteriaStoryTimeline.TouchdownTime?(float)(1-0.5*u):0f;
                    lander.Place(ux*radius,uy*radius,uz*radius,Quaternion.LookRotation(new Vector3((float)ex,(float)ey,(float)ez),new Vector3((float)ux,(float)uy,(float)uz)),0,0,lift);
                    break;
                }
                default:lander.Hide();break;
            }
        }

        private bool TryMoonCenter(int index,out double x,out double y,out double z){
            x=y=z=0;
            Transform moon=this.m_Shading.MoonTransform(index);
            return moon!=null&&TryOffset(moon,this.m_Shading.PlanetTransform,out x,out y,out z);
        }

        /// <summary>transform の位置（惑星の中心から、天体座標、倍精度）。</summary>
        private static bool TryOffset(Transform target,Transform center,out double x,out double y,out double z){
            x=y=z=0;
            return AsteriaMath.TryGetWorldPosition(target,out L.Position3 a)&&AsteriaMath.TryGetWorldPosition(center,out L.Position3 b)&&AsteriaMath.TryDifference(a,b,out x,out y,out z);
        }

        private static double Mix(double a,double b,double t)=>a+(b-a)*t;
    }
}
