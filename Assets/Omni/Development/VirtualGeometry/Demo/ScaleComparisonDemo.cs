using System;
using System.Globalization;
using Unity.Mathematics;
using UnityEngine;
using VirtualGeometry.World;
using RadialCamera=Omni.RadialCamera;
using LogicalQuaternion=Omni.Logical.Quaternion;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalScalarField=Omni.Logical.ScalarField;
using LogicalTransform=Omni.Logical.Transform;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.Omni{
    /// <summary>
    /// 4 枚の平面(角が原点で接する)に、サッカーボールを置いて、面の高さのずれを見るデモ(Omni の Radial 対数描画)。
    /// 4 枚は、VG の面(<see cref="PlanarTerrainSource"/>、一辺 1000 km)、Standard10Km(10 m の Plane を 10^3 倍)、Standard100Km(10^4 倍)、Standard1000Km(10^5 倍)。
    /// すべて y=0 に置き、角(x=0, z=0)で接する(<see cref="ScaleComparisonLayout"/>)。Standard は分割せず、1 枚の Plane を拡大しただけの面。
    /// 操作: 面を選び(2)、その面の高さを 1mm ずつ動かす([ ])。ボールは 1(原点へ)、5(選んだ面の高さに置く = 半分埋まる)。
    /// 位置はすべて Logical で計算する。この component は camera の GameObject(Logical.Transform と RadialCamera を持つ)に付ける。
    /// </summary>
    // [ExecuteAlways]: Play を止めた Edit Mode でも、Play 開始と同じ絵(ボールと camera の既定の視点)を Game View に出す。
    // Edit Mode でも操作パネルのボタンは動く(状態の書き込みは EditModeTick の Apply が配置へ反映する)。キー入力と、ドリブル(Update で進む)だけは Play のときだけ(Update の先頭と、ドリブルのボタンの灰色で止める)。
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed partial class ScaleComparisonDemo:MonoBehaviour{
        /// <summary>1 単位 = 0.1mm。</summary>
        public const double UnitMeters=1e-4;
        /// <summary>テレポートと C で、ボールの中心から camera までの距離(m)。</summary>
        public const float FrameDistance=0.35f;
        /// <summary>飛ぶ速さ(m/s)。Shift で 10 倍、Ctrl で 1/10。</summary>
        public const double FlySpeed=0.3;
        /// <summary>論理ニアクリップのプリセット(m)。通常(0.03)、1 mm、1 µm、1 nm、10 pm。camera の Near は 0.3 のままで、View Scale M = 0.3 ÷ 論理 near にする。</summary>
        public static readonly double[] ScaleNearMeters={0.03,1e-3,1e-6,1e-9,1e-11};
        public static readonly string[] ScaleNames={"通常 0.03 m","1 mm","1 µm","1 nm","10 pm"};
        /// <summary>面の呼び名(<see cref="ScaleComparisonFace"/> の順)。</summary>
        public static readonly string[] FaceNames={"VG の面","Standard10Km","Standard100Km","Standard1000Km"};
        /// <summary>
        /// 面の色(材質の _BaseColor。ScaleComparisonSceneBuilder がシーン生成時に保存する)。画面の見出しも同じ色相にする。赤系にしないのは、ボールの赤い線の検出(赤さ = r − (g+b)/2)に、面の色が混ざらないようにするため。
        /// </summary>
        public static readonly Color[] FaceColors={new Color(0.30f,0.60f,0.25f,1),new Color(0.62f,0.36f,0.72f,1),new Color(0.25f,0.40f,0.75f,1),new Color(0.55f,0.55f,0.55f,1)};
        /// <summary>ボールの点光源の強さ(Omni の面は <c>_CosmicBallLight</c>、VG の面は <c>_PlanetBallLight</c> の w)。減衰は 1 / (1 + (d / 0.4 m)²)。0 で消す。</summary>
        public const float BallLightIntensity=0.35f;
        private static readonly int CosmicBallLightId=Shader.PropertyToID("_CosmicBallLight");
        private static readonly int PlanetBallLightId=Shader.PropertyToID("_PlanetBallLight");
        /// <summary>
        /// VG の面の細かさ(<see cref="PlanarTerrainSource.TargetPixels"/>。大きいほど粗く、選ぶ Cell が減る)。Editor で、カメラを水平に向けたときの実測(Game View 最大化): 2 = 約 500 個の Cell で VG の面だけで約 14 ms、
        /// 6 = 270 個で 57 fps、12 = 144 個で 76 fps、24 = 83 個で 88 fps。面は平らなので、粗くしても形は変わらない(最大階層 17 は変えない)。
        /// ScaleComparisonSceneBuilder も、この値を VG の面の設定に書く。
        /// </summary>
        public const float VgTargetPixels=16f;
        /// <summary>
        /// WebGPU の VG の面の細かさ。WebGPU の pool は 128 MiB の binding 上限で 935 スロットに絞られ（<c>VirtualGeometryClusterSource.ResolveCapacities</c>）、
        /// 16 では 1000 km の面が要求する Cell が pool に収まらず、要求が割り当てられない（starved が数十万）ため、面の遠方が欠ける。粗くして選ぶ Cell を減らす（面は平らなので形は変わらない）。
        /// </summary>
        public const float VgTargetPixelsWebGpu=64f;
        public static float EffectiveVgTargetPixels=>TargetPixelsOverride>0f?TargetPixelsOverride:(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.WebGPU?VgTargetPixelsWebGpu:VgTargetPixels);
        /// <summary>確認用: 0 より大きければ、<see cref="EffectiveVgTargetPixels"/> がこの値になる（<c>?vg-target-pixels=N</c>）。</summary>
        public static float TargetPixelsOverride;
        /// <summary>通常の論理 near(m)。飛ぶ速さ・ホイールの量は、論理 near のこの比に比例する。</summary>
        public const double DefaultNearMeters=0.03;
        /// <summary>camera の Near の設定値(m)。論理 near を変えても 0.3 のまま(View Scale M = この値 ÷ 論理 near)。</summary>
        public const float DefaultCameraNearMeters=0.3f;
        /// <summary>面の高さを 1 回で動かす量(0.1mm 単位。10 = 1 mm)。</summary>
        private const long FaceStepUnits=10;
        // Omni の CosmicPlanetLit(ボール)は URP のライトを使わず、_CosmicKeyLight(画面に向かう光の向き、強さ)で照らす。
        // 向きは ScaleComparisonSceneBuilder の太陽(travel = (-0.7, -0.55, -0.25))の逆、強さは太陽の 1.3。VG の面にも同じ値を渡す(_PlanetKeyLight)。
        private static readonly int CosmicKeyLightId=Shader.PropertyToID("_CosmicKeyLight");
        private static readonly int PlanetKeyLightId=Shader.PropertyToID("_PlanetKeyLight");
        private static readonly Vector4 KeyLight=new Vector4(0.7f,0.55f,0.25f,1.3f);

        [SerializeField] private ScaleComparisonLayout layout=ScaleComparisonLayout.Default;
        // 4 枚の面の物体(ScaleComparisonFace の順)。それぞれが Logical の面。
        [SerializeField] private GameObject[] faces=new GameObject[ScaleComparisonLayout.FaceCount];
        // ボール(Omni のサッカーボール。通常の MeshRenderer、CosmicPlanetLit)。
        [SerializeField] private GameObject ball;
        [SerializeField] private bool showHud=true;

        private PlanarTerrainSource vg;
        private LogicalTransform ballLogical,cameraLogical;
        // 面ごとの Logical の物体(<see cref="faces"/> の順)。Initialize で集める。
        private LogicalTransform[] faceLogical;
        private RadialCamera radial;
        private Camera unityCamera;
        // 論理ニアクリップのプリセットの番号(<see cref="ScaleNearMeters"/>)。
        private int scalePreset;
        // 選んでいる面(<see cref="ScaleComparisonFace"/> の番号)と、各面の高さのずれ(0.1mm 単位)。
        private int selectedFace;
        private readonly long[] faceOffsetUnits=new long[ScaleComparisonLayout.FaceCount];
        // camera の Near の実測を、描画の外(Update)で見た結果(OnGUI で読むと、Omni が描画中に書き換えた値が読めて、誤警告になる)。
        private bool cameraNearSampled;
        private bool cameraNearWarned;
        private bool initialized;
        private string failure;
        // ボールの中心の、原点からのずれ(0.1mm 単位の整数): x=+x 方向、y=上向き、z=+z 方向。
        private long offsetX,offsetY,offsetZ;
        private float cameraYaw=180f,cameraPitch=10f;
        private Quaternion cameraRotation=Quaternion.identity;
        private double3 cameraPosition;
        private float repeatX,repeatY,repeatZ;
        private float repeatFace;
        // 見ている点へ埋めたときの結果(<see cref="BuryAtAim"/>)。
        private string aimNote,faceNote;
        // ドリブル(ボールの高さの動き)。中は、ボールの前後左右をカメラの前 FrameDistance に固定する。
        // ドリブルは Unity の物理エンジン(独立した物理シーン)で動かす。物理シーンは、最初に始めたときに作る。
        private readonly ScaleComparisonDribble dribble=new ScaleComparisonDribble();
        // ドリブルの速さの倍率(1 = 普通。小さいほどゆっくり)。
        private float dribbleSpeed=1f;
        // 操作パネルを出しているか(キー H)。
        private bool showPanel=true;
        /// <summary>左の操作パネルの幅(GUI の点)。画面が狭いときは、画面に合わせて縮める。</summary>
        private const float PanelWidth=380f;
        private static readonly string[] PanelTabNames={"ボール","面","カメラ","キー"};
        // 開いているタブ(0 = ボール、1 = 面、2 = カメラ、3 = キー)と、そのスクロール位置・内容の高さ(前の描画で求めた値)。
        private int panelTab;
        private Vector2 panelScroll;
        private float tabContentHeight;
        // 操作パネルの文字(0.1 秒ごとに作り直す)と、その高さ・幅・次に作り直す時刻。
        private const float HudRefreshSeconds=0.1f;
        private string statusText,faceListText,cameraText,keysText;
        private float statusHeight;
        private float textWidthUsed;
        private float hudRefreshTime;
        private GUIStyle style;
        private GUIStyle noteStyle;
        private GUIStyle buttonStyle;
        private IScaleComparisonKeys keys=ScaleComparisonKeyboard.Instance;

        public bool IsInitialized=>this.initialized;
        public string Failure=>this.failure;
        public ScaleComparisonLayout Layout=>this.layout;
        public int SelectedFace=>this.selectedFace;
        public long OffsetX=>this.offsetX;
        public long OffsetY=>this.offsetY;
        public long OffsetZ=>this.offsetZ;
        /// <summary>面の高さのずれ(0.1mm 単位)。</summary>
        public long FaceOffsetUnits(int face){return this.faceOffsetUnits[face];}
        public float CameraYaw=>this.cameraYaw;
        public float CameraPitch=>this.cameraPitch;
        public Quaternion CameraRotation=>this.cameraRotation;
        public double3 CameraPosition=>this.cameraPosition;
        /// <summary>ドリブル中か。</summary>
        public bool IsDribbling=>this.dribble.Running;
        /// <summary>ドリブルの速さの下限(倍率)。</summary>
        public const float MinimumDribbleSpeed=0.05f;
        /// <summary>ドリブルの速さの倍率(1 = 普通、小さいほどゆっくり)。時間の進みだけを変えるので、最高の高さ 1 m は変わらない。<see cref="MinimumDribbleSpeed"/> 〜 1 に収める。</summary>
        public float DribbleSpeed{
            get=>this.dribbleSpeed;
            set=>this.dribbleSpeed=Mathf.Clamp(value,MinimumDribbleSpeed,1f);
        }
        public GameObject[] Faces{get=>this.faces;set=>this.faces=value;}
        public GameObject Ball{get=>this.ball;set=>this.ball=value;}
        /// <summary>論理ニアクリップのプリセットの番号。</summary>
        public int ScalePreset=>this.scalePreset;
        /// <summary>飛ぶ速さ・ホイールの量にかける倍率 = 今の論理 near ÷ 通常の論理 near。</summary>
        public double ScaleFactor=>ScaleNearMeters[this.scalePreset]/DefaultNearMeters;
        /// <summary>論理 near を Omni から読み戻した値(m)。読めなければ NaN。</summary>
        public double LogicalNearMeters{
            get{
                if(this.radial==null){return double.NaN;}
                if(this.radial.EffectiveNearClip.TryToFloat(out float value)){return value;}
                return double.NaN;
            }
        }
        /// <summary>View Scale M の log2 を Omni から読み戻した値。</summary>
        public float LogicalLog2ViewScale{get{if(this.radial==null){return float.NaN;}return this.radial.EffectiveLog2ViewScale;}}
        /// <summary>
        /// 今の <c>Camera.nearClipPlane</c>(m)。Omni は描画中にこの値を写像後の値(log2(1+0.3) ≒ 0.378)へ書き換えて、描画後に戻すので、
        /// 描画の外で読めば <see cref="DefaultCameraNearMeters"/> のはず。違うときは、戻し漏れ(描画の例外など)の手がかり。
        /// </summary>
        public float CameraNearPlane{get{if(this.unityCamera==null){return float.NaN;}return this.unityCamera.nearClipPlane;}}
        /// <summary><see cref="CameraNearPlane"/> が設定の Near と違うか(描画の途中の値が残っている)。</summary>
        public bool CameraNearRewritten{get{return !float.IsNaN(this.CameraNearPlane)&&Mathf.Abs(this.CameraNearPlane-DefaultCameraNearMeters)>1e-4f;}}
        /// <summary>キーの入力元(既定は Input System。null を入れると既定に戻る)。</summary>
        public IScaleComparisonKeys Keys{
            get=>this.keys;
            set{
                if(value==null){this.keys=ScaleComparisonKeyboard.Instance;}else{this.keys=value;}
            }
        }

        // ドリブルの物理シーンを片付ける。
        private void OnDestroy(){
            this.dribble.Dispose();
        }

        private void OnEnable(){
            this.initialized=false;this.failure=null;
#if UNITY_EDITOR
            if(!Application.isPlaying){UnityEditor.EditorApplication.update+=this.EditModeTick;}
#endif
        }

#if UNITY_EDITOR
        private void OnDisable(){
            UnityEditor.EditorApplication.update-=this.EditModeTick;
        }

        // Edit Mode の更新(EditorApplication.update): 初期化(配置、_CosmicKeyLight)と、camera・ボールの配置を、1 回ずつ行う。
        // その後は、VG の Cell の生成が進むよう、数 tick に 1 回、プレイヤーループと全 View の再描画を要求する(Edit Mode では Time.frameCount が進まず、生成が止まりやすい)。
        // シーンの dirty は、配置の書き込み(Logical.Transform の SyncUnityTransform)で立つので、Edit Mode の更新のたびに元へ戻す(開いただけで「保存しますか」と聞かれないように)。
        private int editModeTicks;

        private void EditModeTick(){
            if(this==null||Application.isPlaying){return;}
            bool wasDirty=this.gameObject.scene.IsValid()&&this.gameObject.scene.isDirty;
            if(!this.initialized){
                if(!this.FacesReady()){return;}
                if(!this.Initialize()){return;}
            }else if(!this.FacesReady()){
                this.initialized=false;return;
            }
            this.editModeTicks++;
            if(this.editModeTicks%4==0){
                this.Apply();
                UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
                UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            }
            this.KeepSceneClean(wasDirty);
        }

        // CosmicPlanetSurface.KeepSceneClean と同じ(EditorSceneManager.ClearSceneDirtiness をリフレクションで呼ぶ)。
        private void KeepSceneClean(bool wasDirty){
            UnityEngine.SceneManagement.Scene scene=this.gameObject.scene;
            if(wasDirty||!scene.IsValid()||!scene.isDirty){return;}
            System.Reflection.MethodInfo clear=typeof(UnityEditor.SceneManagement.EditorSceneManager).GetMethod("ClearSceneDirtiness",
                System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic);
            clear?.Invoke(null,new object[]{scene});
        }
#endif

        private void Update(){
            // Edit Mode(ExecuteAlways)の Update では、キー入力を動かさない(初期化と配置は EditModeTick が行う)。
            if(!Application.isPlaying){return;}
            this.SampleCameraNear();
            if(this.initialized&&!this.FacesReady()){
                this.initialized=false;
                return;
            }
            if(!this.initialized){
                if(!this.FacesReady()){return;}
                if(!this.Initialize()){return;}
            }
            this.ReadKeys();
            this.UpdateDribble(Time.deltaTime);
            this.Apply();
        }

        // Camera.nearClipPlane を、描画の外(Update)で見る。OnGUI で読むと、Omni が描画中に書き換えた値が読めて、誤警告になる。
        // Update でも設定の 0.3 と違えば、Omni の書き換えが戻っていない(描画の例外など)ので、初回だけ Console に警告を出す。
        private void SampleCameraNear(){
            if(this.unityCamera==null){return;}
            this.cameraNearSampled=this.CameraNearRewritten;
            if(this.cameraNearSampled&&!this.cameraNearWarned){
                this.cameraNearWarned=true;
                Debug.LogWarning("[ScaleComparison] Camera.nearClipPlane が "+this.CameraNearPlane.ToString("G4",CultureInfo.InvariantCulture)+" です(設定は "+DefaultCameraNearMeters+")。Omni が描画中に書き換えた値が、描画の後に戻っていない可能性があります。");
            }
        }

        /// <summary>VG の面の Selector が使える状態か(面の物体が揃っているか)。</summary>
        public bool FacesReady(){
            if(this.faces==null||this.faces.Length!=4){return false;}
            for(int i=0;i<this.faces.Length;i++){
                if(this.faces[i]==null){return false;}
            }
            PlanarTerrainSource source=this.faces[(int)ScaleComparisonFace.Vg].GetComponent<PlanarTerrainSource>();
            return source!=null&&source.Selector!=null;
        }

        /// <summary>4 枚の面とボールと camera を置く。VG の面の Selector が使えるようになってから呼ぶ。</summary>
        public bool Initialize(){
            this.initialized=false;
            if(!this.FacesReady()||this.ball==null){return this.Fail("4 枚の面とボールが必要です。");}
            this.vg=this.faces[(int)ScaleComparisonFace.Vg].GetComponent<PlanarTerrainSource>();
            this.vg.TargetPixels=VgTargetPixels;
            this.ballLogical=this.ball.GetComponent<LogicalTransform>();
            this.cameraLogical=this.GetComponent<LogicalTransform>();
            if(this.ballLogical==null||this.cameraLogical==null){return this.Fail("ボールと camera に Omni の Logical.Transform が必要です。");}
            // 面ごとの Logical を集める。
            this.faceLogical=new LogicalTransform[ScaleComparisonLayout.FaceCount];
            for(int f=0;f<this.faceLogical.Length;f++){
                this.faceLogical[f]=this.faces[f].GetComponent<LogicalTransform>();
                if(this.faceLogical[f]==null){return this.Fail(FaceNames[f]+" に Omni の Logical.Transform が必要です。");}
            }
            // 論理ニアクリップの切り替えは、camera の RadialCamera に SetViewScale で行う(camera の Near は 0.3 のまま)。
            this.radial=this.GetComponent<RadialCamera>();
            this.unityCamera=this.GetComponent<Camera>();
            if(this.radial==null||this.unityCamera==null){return this.Fail("camera に RadialCamera と Camera が必要です。");}
            this.selectedFace=0;
            this.dribble.Stop();
            Array.Clear(this.faceOffsetUnits,0,this.faceOffsetUnits.Length);
            this.SetScalePreset(0);
            this.WriteKeyLight();
            // ボールの直径(Omni の CosmicSphere は直径 1 の単位球なので、直径 2·BallRadius へ拡大する)。
            if(!LogicalScalar.TryFromDouble(2*ScaleComparisonLayout.BallRadius,out LogicalScalar ballDiameter)){return this.Fail("ボールの大きさを Logical にできません。");}
            this.ballLogical.LocalScale=new LogicalVector3(in ballDiameter,in ballDiameter,in ballDiameter);
            this.ballLogical.SyncUnityTransform();
            this.ApplyFaces();
            this.initialized=true;
            this.offsetX=0;this.offsetY=0;this.offsetZ=0;
            this.FrameBall(180f,10f,FrameDistance);
            return this.Apply()&&this.failure==null;
        }

        /// <summary>
        /// 4 枚の面を、大きさと位置(角を原点に接する)へ置く。Standard は一辺 N 倍(Logical の倍率)、VG は倍率 1。
        /// 面の高さのずれ(<see cref="faceOffsetUnits"/>)は、位置の y に足す。面の色と格子の値は ScaleComparisonSceneBuilder が材質に書いている。
        /// </summary>
        private bool ApplyFaces(){
            for(int f=0;f<this.faceLogical.Length;f++){
                var face=(ScaleComparisonFace)f;
                double standardScale=this.layout.StandardScale(face);
                double scale=standardScale>0?standardScale:1;
                if(!LogicalScalar.TryFromDouble(scale,out LogicalScalar s)){return this.Fail(FaceNames[f]+" の倍率を Logical にできません。");}
                double3 center=this.layout.FaceCenter(face);
                double y=center.y+this.faceOffsetUnits[f]*UnitMeters;
                if(!TryFromDouble3(new double3(center.x,y,center.z),out LogicalVector3 position)){return this.Fail(FaceNames[f]+" の位置を Logical にできません。");}
                LogicalTransform logical=this.faceLogical[f];
                logical.LocalScale=new LogicalVector3(in s,in s,in s);
                logical.LocalPosition=position;
                logical.LocalRotation=LogicalQuaternion.Identity;
                logical.SyncUnityTransform();
            }
            return true;
        }

        /// <summary>論理ニアクリップのプリセットを選ぶ(<see cref="ScaleNearMeters"/>)。camera の Near(0.3 m)を論理 near で割った View Scale M を、論理 near を直接代入して決める。</summary>
        public bool SetScalePreset(int index){
            if(this.radial==null||this.unityCamera==null){return false;}
            this.scalePreset=Math.Max(0,Math.Min(ScaleNearMeters.Length-1,index));
            // 論理 near を直接代入する(SetViewScale は camera.nearClipPlane を読むが、Omni は描画中にこの値を写像後の値(約 0.378)へ書き換えて描画後に戻すので、
            // 描画の途中の値を読むと M がずれる)。論理 near を決めれば M は Omni が求める。
            if(!LogicalScalar.TryFromDouble(ScaleNearMeters[this.scalePreset],out LogicalScalar near)){return false;}
            this.radial.nearClip=(LogicalScalarField)near;
            return true;
        }

        /// <summary>ドリブルを止め、ボールを 4 枚の角(原点)へ置き、camera を既定の向きで置く。</summary>
        public void TeleportToCorner(){
            if(!this.initialized){return;}
            this.dribble.Stop();
            this.offsetX=0;this.offsetY=0;this.offsetZ=0;
            this.FrameBall(180f,10f,FrameDistance);
        }

        /// <summary>
        /// ボールの中心の (x, z)(m)の下にある面の高さ(m)。面の境界(x=0 または z=0)の上では、いま操作している面。
        /// 面の広がりは見ない(面の外では面が無いが、象限の面の高さを使う)。
        /// </summary>
        public double GroundHeight(double x,double z){
            ScaleComparisonFace face=ScaleComparisonLayout.FaceAt(x,z,(ScaleComparisonFace)this.selectedFace);
            return this.faceOffsetUnits[(int)face]*UnitMeters;
        }

        /// <summary>
        /// ドリブル中の、ボールからカメラまでの水平の距離(m)。2.5 m(最高 1 m の跳ねが全部画面に入る)の 1/4。
        /// 近いので、カメラの高さ <see cref="DribbleCameraHeight"/> を中心に、上下 ±0.29 m(視野角 50°)の外は画面に入らない(Q E でカメラの高さを変えられる)。
        /// </summary>
        public const double DribbleDistance=0.625;
        /// <summary>ドリブルを始めるときの、カメラの高さ(地面から。m)。水平に向けて、地面から 1 m の高さまでが画面に入る。</summary>
        public const double DribbleCameraHeight=0.6;

        /// <summary>
        /// ドリブルを始める。ボールは、いまの (x, z) の下の面の高さ(ボールの半分が埋まった高さ)から跳ね始める。
        /// 跳ねるボールが画面に入るよう、カメラを、いまの向き(yaw)のまま、ボールから <see cref="DribbleDistance"/> 後ろ、地面から <see cref="DribbleCameraHeight"/> の高さへ置き、水平に向ける。
        /// </summary>
        public void StartDribble(){
            if(!this.initialized){return;}
            double x=this.offsetX*UnitMeters;
            double z=this.offsetZ*UnitMeters;
            double ground=this.GroundHeight(x,z);
            this.dribble.Start(ground);
            this.offsetY=(long)Math.Round(this.dribble.Height/UnitMeters);
            this.aimNote=null;
            double yaw=this.cameraYaw*Math.PI/180.0;
            this.cameraPitch=0f;
            this.cameraPosition=new double3(x-Math.Sin(yaw)*DribbleDistance,ground+DribbleCameraHeight,z-Math.Cos(yaw)*DribbleDistance);
        }

        /// <summary>ドリブルを止める(ボールはその場の高さで止まる)。</summary>
        public void StopDribble(){
            this.dribble.Stop();
        }

        /// <summary>ドリブルの開始 / 停止を切り替える。</summary>
        public void ToggleDribble(){
            if(this.dribble.Running){
                this.StopDribble();
            }else{
                this.StartDribble();
            }
        }

        // ドリブル中だけ: ボールの (x, z) をカメラの前 DribbleDistance(向いている水平の方向)に置き、高さ y をドリブルで進める。
        private void UpdateDribble(double seconds){
            if(!this.dribble.Running){return;}
            double yaw=this.cameraYaw*Math.PI/180.0;
            double x=this.cameraPosition.x+Math.Sin(yaw)*DribbleDistance;
            double z=this.cameraPosition.z+Math.Cos(yaw)*DribbleDistance;
            this.dribble.Step(seconds*this.dribbleSpeed,this.GroundHeight(x,z));
            this.offsetX=(long)Math.Round(x/UnitMeters);
            this.offsetY=(long)Math.Round(this.dribble.Height/UnitMeters);
            this.offsetZ=(long)Math.Round(z/UnitMeters);
        }

        /// <summary>ボールの中心を、選んだ面の高さに置く(今の横の位置 x、z のまま)。ボールの半分がその面に埋まり、赤い線(ボールの中心の高さ)と面の境界のずれが、面の高さの誤差になる。</summary>
        public void BuryBall(){
            if(!this.initialized){return;}
            this.offsetY=this.faceOffsetUnits[this.selectedFace];
            this.FrameBall(180f,15f,FrameDistance);
        }

        /// <summary>
        /// 見ている点へ埋める: camera の中心線と、選んだ面の高さの平面との交点へ、ボールの中心を置く(x、z は交点、y は選んだ面の高さ)。
        /// camera は動かさないので、ボールは画面の中央に出る。下を見ていない、交点が camera の前に無い、交点が選んだ面の外のときは置かず、理由を <see cref="AimNote"/> に残す。
        /// </summary>
        public bool BuryAtAim(){
            if(!this.initialized){return false;}
            double3 forward=ForwardOf(this.cameraYaw,this.cameraPitch);
            if(forward.y>-1e-9){
                this.aimNote="下を見ていないので、面との交点がありません(見下ろしてから押してください)";
                return false;
            }
            long height=this.faceOffsetUnits[this.selectedFace];
            double t=(height*UnitMeters-this.cameraPosition.y)/forward.y;
            if(t<=0){
                this.aimNote="面との交点が camera の前にありません";
                return false;
            }
            double3 hit=this.cameraPosition+forward*t;
            var face=(ScaleComparisonFace)this.selectedFace;
            double3 center=this.layout.FaceCenter(face);
            double half=this.layout.FaceSize(face)*0.5;
            if(Math.Abs(hit.x-center.x)>half||Math.Abs(hit.z-center.z)>half){
                this.aimNote="見ている点が「"+FaceNames[this.selectedFace]+"」の外です(面の内側を見てください)";
                return false;
            }
            this.offsetX=(long)Math.Round(hit.x/UnitMeters);
            this.offsetY=height;
            this.offsetZ=(long)Math.Round(hit.z/UnitMeters);
            this.aimNote="見ている点("+hit.x.ToString("0.000",CultureInfo.InvariantCulture)+", "+hit.z.ToString("0.000",CultureInfo.InvariantCulture)+" m)へ、ボールを「"+FaceNames[this.selectedFace]+"」の高さに置きました";
            return this.Apply();
        }

        /// <summary>見ている点へ埋めたときの結果(HUD に出す 1 行。成功・失敗の理由)。まだ押していなければ null。</summary>
        public string AimNote=>this.aimNote;

        /// <summary>選ぶ面を次の面へ(VG → Standard10Km → Standard100Km → Standard1000Km → VG)。</summary>
        public void SelectNextFace(){
            this.selectedFace=(this.selectedFace+1)%ScaleComparisonLayout.FaceCount;
        }

        /// <summary>選んだ面の高さを units(0.1mm 単位。正で上げる)だけ変える。ボールは動かさない(面だけが動く)。</summary>
        public void AdjustFace(int face,long units){
            if(!this.initialized){return;}
            this.faceOffsetUnits[face]+=units;
            this.ApplyFaces();
            this.WriteKeyLight();
            string direction="上げました";
            if(units<0){direction="下げました";}
            this.faceNote=Tint(face)+" を "+Mm(Math.Abs(units))+" "+direction+" → 高さ "+Height(this.faceOffsetUnits[face]);
        }

        /// <summary>選んだ面の高さのずれを 0 に戻す(ほかの面は変えない)。</summary>
        public void ResetFace(int face){
            if(!this.initialized){return;}
            this.AdjustFace(face,-this.faceOffsetUnits[face]);
            this.faceNote=Tint(face)+" の高さを 0 に戻しました";
        }

        /// <summary>面の高さを最後に動かした結果(面タブに出す 1 行)。まだ動かしていなければ null。</summary>
        public string FaceNote=>this.faceNote;

        /// <summary>camera を、ボールの中心から distance だけ離れた、yaw・pitch の向きの位置に置く(ボールの中心を向く)。</summary>
        public void FrameBall(float yaw,float pitch,float distance){
            this.cameraYaw=yaw;this.cameraPitch=pitch;
            this.cameraPosition=this.BallCenterDouble()-ForwardOf(yaw,pitch)*distance;
        }

        /// <summary>camera の位置と向き(yaw、pitch)を直接決める(検証用)。</summary>
        public bool PlaceCamera(double3 position,float yaw,float pitch){
            this.cameraYaw=yaw;this.cameraPitch=pitch;this.cameraPosition=position;
            return this.Apply();
        }

        /// <summary>ボールの位置を直接決める(検証用。0.1mm 単位。原点からのずれ)。</summary>
        public bool SetBallOffset(long x,long y,long z){
            this.offsetX=x;this.offsetY=y;this.offsetZ=z;
            return this.Apply();
        }

        // 向き(yaw、pitch)の前方。pitch は水平から下を向く角度(正で下向き)。
        private static double3 ForwardOf(float yaw,float pitch){
            double y=yaw*Math.PI/180.0;double p=pitch*Math.PI/180.0;
            return new double3(Math.Sin(y)*Math.Cos(p),-Math.Sin(p),Math.Cos(y)*Math.Cos(p));
        }

        /// <summary>ボールの中心(倍精度。原点からのずれ)。</summary>
        public double3 BallCenterDouble(){
            return new double3(this.offsetX*UnitMeters,this.offsetY*UnitMeters,this.offsetZ*UnitMeters);
        }

        /// <summary>ボールと camera を、今の状態に合わせて置く。失敗したら理由を <see cref="Failure"/> に残す。</summary>
        public bool Apply(){
            if(!this.initialized){return false;}
            this.failure=null;
            double3 center=this.BallCenterDouble();
            if(!TryFromDouble3(center,out LogicalVector3 position)){return this.Fail("ボールの位置を Logical にできません。");}
            this.ballLogical.LocalPosition=position;
            this.ballLogical.LocalRotation=LogicalQuaternion.Identity;
            this.ballLogical.SyncUnityTransform();
            bool applied=this.ApplyCamera();
            this.SetBallLight();
            return applied;
        }

        // 主光源の向き・強さを、Omni の面(_CosmicKeyLight)と VG の面(_PlanetKeyLight)に書く。光は常に上から。
        private void WriteKeyLight(){
            Shader.SetGlobalVector(CosmicKeyLightId,KeyLight);
            Shader.SetGlobalVector(PlanetKeyLightId,KeyLight);
        }

        // ボールの点光源の位置を、面のシェーダーへ渡す(Shader.SetGlobalVector)。
        // Omni の面: ボールの中心のカメラからの相対位置。VG の面: ボールの中心 − VG の面の高さ(VG の面の基準点は、VG の角の y)。
        // どちらも倍精度で引いてから float にする。原子の周りはもう無いので、強さは常に BallLightIntensity。
        private void SetBallLight(){
            double3 ball=this.BallCenterDouble();
            double3 relative=ball-this.cameraPosition;
            Shader.SetGlobalVector(CosmicBallLightId,new Vector4((float)relative.x,(float)relative.y,(float)relative.z,BallLightIntensity));
            double reference=this.faceOffsetUnits[(int)ScaleComparisonFace.Vg]*UnitMeters;
            Shader.SetGlobalVector(PlanetBallLightId,new Vector4((float)ball.x,(float)(ball.y-reference),(float)ball.z,BallLightIntensity));
        }

        // camera を、保存している位置と向き(yaw、pitch)に置く。位置は飛んで動くので、ボールには付けない。
        private bool ApplyCamera(){
            double3 forward=ForwardOf(this.cameraYaw,this.cameraPitch);
            if(!TryFromDouble3(this.cameraPosition,out LogicalVector3 position)){
                return this.Fail("camera の位置を Logical にできません。");
            }
            this.cameraRotation=Quaternion.LookRotation(new Vector3((float)forward.x,(float)forward.y,(float)forward.z),Vector3.up);
            if(!LogicalQuaternion.TryFromFloat4(this.cameraRotation.x,this.cameraRotation.y,this.cameraRotation.z,this.cameraRotation.w,out LogicalQuaternion logical)){return this.Fail("camera の回転を Logical にできません。");}
            this.cameraLogical.LocalPosition=position;
            this.cameraLogical.LocalRotation=logical;
            this.cameraLogical.SyncUnityTransform();
            return true;
        }

        private void ReadKeys(){
            IScaleComparisonKeys input=this.keys;
            long step=10;
            if(input.Held(ScaleComparisonKey.Coarse)){step=100;}
            if(input.Held(ScaleComparisonKey.Fine)){step=1;}
            // ドリブル中は、ボールの位置をドリブルが決めるので、矢印キーと埋める操作は効かない。
            if(!this.dribble.Running){
                this.NudgeKey(input,ScaleComparisonKey.BallXMinus,-step,ref this.offsetX,ref this.repeatX);
                this.NudgeKey(input,ScaleComparisonKey.BallXPlus,step,ref this.offsetX,ref this.repeatX);
                this.NudgeKey(input,ScaleComparisonKey.BallDown,-step,ref this.offsetY,ref this.repeatY);
                this.NudgeKey(input,ScaleComparisonKey.BallUp,step,ref this.offsetY,ref this.repeatY);
                this.NudgeKey(input,ScaleComparisonKey.BallZMinus,-step,ref this.offsetZ,ref this.repeatZ);
                this.NudgeKey(input,ScaleComparisonKey.BallZPlus,step,ref this.offsetZ,ref this.repeatZ);
            }
            this.Fly(input);
            if(input.PressedThisFrame(ScaleComparisonKey.Corner)){this.TeleportToCorner();}
            if(input.PressedThisFrame(ScaleComparisonKey.SelectFace)){this.SelectNextFace();}
            if(input.PressedThisFrame(ScaleComparisonKey.Dribble)){this.ToggleDribble();}
            if(input.PressedThisFrame(ScaleComparisonKey.Panel)){this.showPanel=!this.showPanel;}
            if(!this.dribble.Running){
                if(input.PressedThisFrame(ScaleComparisonKey.Bury)){this.BuryBall();}
                if(input.PressedThisFrame(ScaleComparisonKey.BuryAim)){this.BuryAtAim();}
            }
            if(input.PressedThisFrame(ScaleComparisonKey.ScaleFiner)){this.SetScalePreset(this.scalePreset+1);}
            if(input.PressedThisFrame(ScaleComparisonKey.ScaleCoarser)){this.SetScalePreset(this.scalePreset-1);}
            // 選んだ面の高さ: 押した瞬間に 1 回、押し続けると 0.4 秒後から 0.06 秒ごとに繰り返す(面を動かすのは、ここだけ)。
            long faceStep=FaceStepUnits;
            if(input.Held(ScaleComparisonKey.Coarse)){faceStep=100;}
            if(input.Held(ScaleComparisonKey.Fine)){faceStep=1;}
            this.FaceKey(input,ScaleComparisonKey.FaceDown,-faceStep);
            this.FaceKey(input,ScaleComparisonKey.FaceUp,faceStep);
            if(input.PressedThisFrame(ScaleComparisonKey.Reset)){this.ResetDemo();}
        }

        /// <summary>初期化: ボールを原点へ、面の高さのずれを 0 へ、論理 near を通常へ。</summary>
        public void ResetDemo(){
            if(!this.initialized){return;}
            this.SetScalePreset(0);
            this.selectedFace=0;
            this.dribbleSpeed=1f;
            Array.Clear(this.faceOffsetUnits,0,this.faceOffsetUnits.Length);
            this.faceNote=null;
            this.ApplyFaces();
            this.WriteKeyLight();
            this.TeleportToCorner();
        }

        // 飛ぶ: W S は向いている方向の前後、A D は左右、Q E は世界の上下。Home End とホイールは向いている方向へ。右ドラッグで向きを変え、C でボールに向け直す。
        // 斜めに押したときも速さは同じ(正規化する)。Shift で 10 倍、Ctrl で 1/10。
        private void Fly(IScaleComparisonKeys input){
            // 飛ぶ速さ・ホイールの量は、論理ニアクリップに比例して小さくなる(論理 near 10 pm では、通常の 3e-10 倍)。
            double speed=FlySpeed*this.ScaleFactor;
            if(input.Held(ScaleComparisonKey.Coarse)){speed*=10;}
            if(input.Held(ScaleComparisonKey.Fine)){speed*=0.1;}
            double3 forward=ForwardOf(this.cameraYaw,this.cameraPitch);
            double yaw=this.cameraYaw*Math.PI/180.0;
            double3 right=new double3(Math.Cos(yaw),0,-Math.Sin(yaw));
            double3 up=new double3(0,1,0);
            double3 move=double3.zero;
            if(input.Held(ScaleComparisonKey.FlyForward)||input.Held(ScaleComparisonKey.ZoomIn)){move+=forward;}
            if(input.Held(ScaleComparisonKey.FlyBack)||input.Held(ScaleComparisonKey.ZoomOut)){move-=forward;}
            if(input.Held(ScaleComparisonKey.FlyRight)){move+=right;}
            if(input.Held(ScaleComparisonKey.FlyLeft)){move-=right;}
            if(input.Held(ScaleComparisonKey.FlyUp)){move+=up;}
            if(input.Held(ScaleComparisonKey.FlyDown)){move-=up;}
            double length=math.length(move);
            if(length>0){this.cameraPosition+=move/length*speed*Time.deltaTime;}
            // ホイールは 1 目盛りで 0.1 m(速さの倍率に比例)。
            float wheel=Mathf.Clamp(input.ZoomDelta(),-3f,3f);
            if(wheel!=0f){this.cameraPosition+=forward*(wheel*0.1*speed/FlySpeed);}
            // (speed/FlySpeed = スケールの倍率 × Shift・Ctrl の倍率)
            Vector2 look=input.LookDelta();
            this.cameraYaw+=look.x*0.2f;this.cameraPitch-=look.y*0.2f;
            this.cameraPitch=Mathf.Clamp(this.cameraPitch,-89f,89f);
            if(input.PressedThisFrame(ScaleComparisonKey.Frame)){
                // ドリブル中は、ボールが付いてくる距離(DribbleDistance)に合わせる。
                float distance=FrameDistance;
                if(this.dribble.Running){distance=(float)DribbleDistance;}
                this.FrameBall(this.cameraYaw,this.cameraPitch,distance);
            }
        }

        // 押した瞬間に 1 回、押し続けると 0.4 秒後から 0.06 秒ごとに繰り返す。同じ軸の 2 つのキーは timer を共有する。
        private void NudgeKey(IScaleComparisonKeys input,ScaleComparisonKey key,long delta,ref long value,ref float timer){
            if(input.PressedThisFrame(key)){
                value+=delta;timer=0.4f;
            }else if(input.Held(key)){
                timer-=Time.deltaTime;
                if(timer<=0){value+=delta;timer=0.06f;}
            }
        }

        // 選んだ面の高さを、押した瞬間と繰り返しで動かす(NudgeKey と同じ間隔)。
        private void FaceKey(IScaleComparisonKeys input,ScaleComparisonKey key,long delta){
            if(input.PressedThisFrame(key)){
                this.AdjustFace(this.selectedFace,delta);this.repeatFace=0.4f;
            }else if(input.Held(key)){
                this.repeatFace-=Time.deltaTime;
                if(this.repeatFace<=0){this.AdjustFace(this.selectedFace,delta);this.repeatFace=0.06f;}
            }
        }

        private static bool TryFromDouble3(double3 value,out LogicalVector3 result){
            result=default;
            if(!LogicalScalar.TryFromDouble(value.x,out LogicalScalar x)||!LogicalScalar.TryFromDouble(value.y,out LogicalScalar y)||!LogicalScalar.TryFromDouble(value.z,out LogicalScalar z)){return false;}
            result=new LogicalVector3(in x,in y,in z);
            return true;
        }

        private bool Fail(string reason){
            this.failure=reason;
            return false;
        }
    }
}
