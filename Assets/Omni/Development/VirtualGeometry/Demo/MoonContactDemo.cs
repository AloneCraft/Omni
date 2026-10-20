using System;
using System.Collections.Generic;
using System.Globalization;
using Unity.Mathematics;
using UnityEngine;
using VirtualGeometry.World;
using LogicalScalarField=Omni.Logical.ScalarField;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalTransform=Omni.Logical.Transform;
using LogicalVector3=Omni.Logical.Vector3;
using RadialCamera=Omni.RadialCamera;

namespace VirtualGeometry.Omni{
    /// <summary>
    /// 月の接触シーン（MoonContactPrecision.unity）。普通月（CosmicSphere の単一メッシュ球）・VG 月 A・VG 月 B（PlanetHeightTerrainSource、高さ一定の球）を、
    /// 倍精度で 2R だけ離して置き（<see cref="MoonContactLayout"/>）、接触点へテレポートして、サッカーボールを視点の前に置いて見る。
    /// 隙間/埋まりは Logical から読み戻した位置で計算し（<see cref="MoonContactReport"/>）、HUD に mm で出す。描画は対数（Radial）。
    /// 操作: W S A D Q E で飛ぶ（接触点までの距離に比例した速さ。Shift で 10 倍、Ctrl で 1/10）、右ドラッグで向き、PageUp / PageDown でボールまでの距離、
    /// 1・2 で接触点へテレポート、C で全景（HUD のボタンも同じ）、7・8 で論理ニアクリップを細かく/粗く、R で初期化。この component は camera（Logical.Transform と RadialCamera を持つ）に付ける。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MoonContactDemo:MonoBehaviour{
        /// <summary>テレポートの既定の、視点から接触点までの距離（m）。ボールはこの距離（= 接触点）に置く。</summary>
        public const double DefaultViewDistance=0.5;
        public const double FlySpeed=0.3;
        public const int MaximumLevel=26;
        public const float TargetPixels=4f;
        public const string BallButton="ボール";
        public static readonly string[] ButtonNames={"普通月↔VG月A","VG月A↔VG月B","0.5 m","20 m","300 m","全景"};
        /// <summary>ボタンのマウスオーバー説明（<see cref="ButtonNames"/> と同じ順）。</summary>
        public static readonly string[] ButtonDescriptions={
            "普通月（単一メッシュの球）と VG 月 A の接触点へテレポートする。視点は接触点から今の距離、ボールは接触点に置く。",
            "VG 月 A と VG 月 B の接触点へテレポートする。",
            "接触点から 0.5 m の距離へ寄る。ボールが接触点に写り、HUD の隙間が mm で読める。",
            "接触点から 20 m の距離へ引く。",
            "接触点から 300 m の距離へ引く。",
            "3 つの月の全体を、太陽の側の約 1,400 万 m から見る。水平に見る接触点の近くは月の面が暗いので、月が描かれていることはこの絵で確かめる。",
        };
        /// <summary>全景の視点の、原点からの距離（m）。3 つの月（半径 1737.4 km、Y 軸に積む）が視野角 50° の中に収まり、太陽の側から見る。</summary>
        public const double OverviewDistance=1.4e7;
        public static readonly double[] DistancePresets={0.5,20,300};

        [SerializeField] private GameObject ordinaryMoon;
        [SerializeField] private GameObject vgMoonA;
        [SerializeField] private GameObject vgMoonB;
        [SerializeField] private GameObject ball;
        [SerializeField] private PrecisionHud hud;

        private LogicalTransform cameraLogical,ordinaryLogical,aLogical,bLogical,ballLogical;
        private RadialCamera radial;
        private PlanetHeightTerrainSource sourceA,sourceB;
        private readonly ViewpointBall viewpointBall=new ViewpointBall();
        private IScaleComparisonKeys keys=ScaleComparisonKeyboard.Instance;
        private double3 cameraPosition;
        private double yaw,pitch;
        private double viewDistance=DefaultViewDistance;
        private MoonContactPair pair=MoonContactPair.OrdinaryAndVgA;
        private int nearPreset;
        private double ordinarySeparation;
        private double meshGap;
        private bool separationSolved;
        private bool initialized;
        private string failure;
        private float hudTime;
        private MoonContactReport lastReport;
        private bool hasReport;

        public bool IsInitialized=>this.initialized;
        public string Failure=>this.failure;
        public MoonContactPair Pair=>this.pair;
        public double OrdinarySeparationMeters=>this.ordinarySeparation;
        public double MeshGapMeters=>this.meshGap;
        public bool OrdinarySeparationSolved=>this.separationSolved;
        public double3 CameraPosition=>this.cameraPosition;
        public double Yaw=>this.yaw;
        public double Pitch=>this.pitch;
        public double ViewDistance=>this.viewDistance;
        public double BallDistance=>this.viewpointBall.Distance;
        public int NearPreset=>this.nearPreset;
        public MoonContactReport LastReport=>this.lastReport;
        public PrecisionHud Hud=>this.hud;
        public PlanetHeightTerrainSource VgA=>this.sourceA;
        public PlanetHeightTerrainSource VgB=>this.sourceB;
        public GameObject OrdinaryMoon{get=>this.ordinaryMoon;set=>this.ordinaryMoon=value;}
        public GameObject VgMoonA{get=>this.vgMoonA;set=>this.vgMoonA=value;}
        public GameObject VgMoonB{get=>this.vgMoonB;set=>this.vgMoonB=value;}
        public GameObject Ball{get=>this.ball;set=>this.ball=value;}
        public PrecisionHud HudComponent{get=>this.hud;set=>this.hud=value;}

        public IScaleComparisonKeys Keys{
            get=>this.keys;
            set=>this.keys=value??ScaleComparisonKeyboard.Instance;
        }

        /// <summary>飛ぶ速さ・ホイールの量にかける倍率 = 今の論理 near ÷ 通常の論理 near。</summary>
        public double ScaleFactor=>ScaleComparisonDemo.ScaleNearMeters[this.nearPreset]/ScaleComparisonDemo.DefaultNearMeters;

        private void Start(){
            this.Initialize();
        }

        private void Update(){
            if(!this.initialized&&!this.Initialize()){return;}
            this.ReadKeys(Time.deltaTime);
            this.Apply();
            this.hudTime-=Time.deltaTime;
            if(this.hudTime<=0f){
                this.hudTime=0.1f;
                this.RefreshHud();
            }
        }

        /// <summary>月・ボール・camera を置き、VG の月を設定して、HUD を組み立てる。</summary>
        public bool Initialize(){
            this.initialized=false;this.failure=null;
            if(this.ordinaryMoon==null||this.vgMoonA==null||this.vgMoonB==null||this.ball==null){return this.Fail("3 つの月とボールが必要です。");}
            this.cameraLogical=this.GetComponent<LogicalTransform>();
            this.radial=this.GetComponent<RadialCamera>();
            this.ordinaryLogical=this.ordinaryMoon.GetComponent<LogicalTransform>();
            this.aLogical=this.vgMoonA.GetComponent<LogicalTransform>();
            this.bLogical=this.vgMoonB.GetComponent<LogicalTransform>();
            this.ballLogical=this.ball.GetComponent<LogicalTransform>();
            this.sourceA=this.vgMoonA.GetComponent<PlanetHeightTerrainSource>();
            this.sourceB=this.vgMoonB.GetComponent<PlanetHeightTerrainSource>();
            if(this.cameraLogical==null||this.radial==null||this.ordinaryLogical==null||this.aLogical==null||this.bLogical==null||this.ballLogical==null||this.sourceA==null||this.sourceB==null){
                return this.Fail("Logical.Transform・RadialCamera・PlanetHeightTerrainSource が足りません。");
            }
            if(!this.radial.enabled){return this.Fail("RadialCamera が無効です。このデモは RadialCamera を有効にして保存した Scene が前提です（標準状態で保存し直すと、遠方の面が描かれず深度も荒れます）。");}
            // 普通月が A に埋まらないよう離す距離を、メッシュの三角形から倍精度で解く。
            var filter=this.ordinaryMoon.GetComponent<MeshFilter>();
            Mesh mesh=filter!=null?filter.sharedMesh:null;
            if(mesh==null){return this.Fail("普通月のメッシュがありません。");}
            Vector3[] vertices=mesh.vertices;int[] triangles=mesh.triangles;
            this.separationSolved=MoonContactLayout.TrySolveOrdinarySeparation(vertices,triangles,out this.ordinarySeparation,out double residual);
            this.meshGap=MeshSphereGap.MinimumGap(vertices,triangles,MoonContactLayout.OrdinaryCenter(this.ordinarySeparation),2*MoonContactLayout.MoonRadius,MoonContactLayout.VgACenter,MoonContactLayout.MoonRadius);
            if(!this.separationSolved){this.failure="普通月の離す距離が収束しませんでした（残りの隙間 "+residual.ToString("R",CultureInfo.InvariantCulture)+" m）。";}
            if(!DemoLogical.TrySetPosition(this.ordinaryLogical,MoonContactLayout.OrdinaryCenter(this.ordinarySeparation))||
                !DemoLogical.TrySetPosition(this.aLogical,MoonContactLayout.VgACenter)||
                !DemoLogical.TrySetPosition(this.bLogical,MoonContactLayout.VgBCenter)||
                !DemoLogical.TrySetUniformScale(this.ordinaryLogical,2*MoonContactLayout.MoonRadius)||
                !DemoLogical.TrySetUniformScale(this.aLogical,1)||
                !DemoLogical.TrySetUniformScale(this.bLogical,1)||
                !DemoLogical.TrySetUniformScale(this.ballLogical,2*MoonContactLayout.BallRadius)){
                return this.Fail("月またはボールの位置・大きさを Logical にできません。");
            }
            foreach(LogicalTransform logical in new[]{this.ordinaryLogical,this.aLogical,this.bLogical,this.ballLogical}){
                logical.LocalRotation=global::Omni.Logical.Quaternion.Identity;
                logical.SyncUnityTransform();
            }
            // VG の月: 高さ一定（null）の球。格子の基準は、それぞれの北極（接触点）。
            this.ConfigureVg(this.sourceA);
            this.ConfigureVg(this.sourceB);
            Shader.SetGlobalVector("_CosmicKeyLight",new Vector4(0.7f,0.55f,0.25f,1.3f));
            Shader.SetGlobalVector("_PlanetKeyLight",new Vector4(0.7f,0.55f,0.25f,1.3f));
            this.SetNearPreset(0);
            this.viewpointBall.Distance=DefaultViewDistance;
            this.BuildHud();
            this.Teleport(MoonContactPair.OrdinaryAndVgA,DefaultViewDistance);
            this.initialized=true;
            return this.Apply();
        }

        private void ConfigureVg(PlanetHeightTerrainSource source){
            source.Configure(null,(float)MoonContactLayout.MoonRadius,MaximumLevel,TargetPixels);
            if(DemoLogical.TryFromDouble3(new double3(0,MoonContactLayout.MoonRadius,0),out LogicalVector3 north)){source.SetReferencePoint(in north);}
        }

        private void BuildHud(){
            if(this.hud==null){this.hud=this.GetComponent<PrecisionHud>();}
            if(this.hud==null){return;}
            var buttons=new List<KeyValuePair<string,Action>>{
                new KeyValuePair<string,Action>(ButtonNames[0],()=>this.Teleport(MoonContactPair.OrdinaryAndVgA,this.viewDistance)),
                new KeyValuePair<string,Action>(ButtonNames[1],()=>this.Teleport(MoonContactPair.VgAAndVgB,this.viewDistance)),
                new KeyValuePair<string,Action>(ButtonNames[2],()=>this.Teleport(this.pair,DistancePresets[0])),
                new KeyValuePair<string,Action>(ButtonNames[3],()=>this.Teleport(this.pair,DistancePresets[1])),
                new KeyValuePair<string,Action>(ButtonNames[4],()=>this.Teleport(this.pair,DistancePresets[2])),
                new KeyValuePair<string,Action>(ButtonNames[5],()=>this.Overview()),
            };
            this.hud.Build("月の接触の精度（対数描画）",buttons,ButtonDescriptions);
        }

        /// <summary>論理ニアクリップのプリセット（<see cref="ScaleComparisonDemo.ScaleNearMeters"/>）を選ぶ。</summary>
        public bool SetNearPreset(int index){
            if(this.radial==null){return false;}
            this.nearPreset=Math.Max(0,Math.Min(ScaleComparisonDemo.ScaleNearMeters.Length-1,index));
            if(!LogicalScalar.TryFromDouble(ScaleComparisonDemo.ScaleNearMeters[this.nearPreset],out LogicalScalar near)){return false;}
            this.radial.nearClip=(LogicalScalarField)near;
            return true;
        }

        /// <summary>
        /// 接触点へテレポートする: 視点を接触点から −Z 側へ distance 離し、+Z へ水平に向ける。ボールは視点から distance 先 = 接触点の中心に置く。
        /// </summary>
        public void Teleport(MoonContactPair target,double distance){
            this.pair=target;
            this.viewDistance=math.clamp(distance,1e-3,MoonContactLayout.MoonRadius);
            this.cameraPosition=MoonContactLayout.TeleportCameraPosition(target,this.viewDistance);
            this.yaw=0;this.pitch=0;
            this.viewpointBall.Distance=this.viewDistance;
        }

        /// <summary>
        /// 全景: 3 つの月の全体を、太陽の側（光へ向かう向き _CosmicKeyLight の方向）の遠くから、原点（VG 月 A の中心）へ向けて見る。
        /// 接触点の近くは、水平に見ると上の月の面が「天井」になり、光が当たらず暗い（面が光の反対を向く）ので、描かれていることの確認はこの全景で行う。
        /// </summary>
        public void Overview(){
            var toLight=new double3(0.7,0.55,0.25);
            double3 direction=math.normalize(toLight);
            this.cameraPosition=direction*OverviewDistance;
            double3 forward=-direction;
            this.yaw=math.degrees(math.atan2(forward.x,forward.z));
            this.pitch=math.degrees(-math.asin(forward.y));
            this.viewpointBall.Distance=ViewpointBall.MaximumDistance;
        }

        public bool Apply(){
            if(this.cameraLogical==null){return false;}
            double3 forward=DemoLogical.Forward(this.yaw,this.pitch);
            if(!DemoLogical.TrySetPosition(this.cameraLogical,this.cameraPosition)||!DemoLogical.TrySetRotation(this.cameraLogical,DemoLogical.LookRotation(forward))){
                return this.Fail("視点の位置または向きを Logical にできません。");
            }
            this.cameraLogical.SyncUnityTransform();
            if(!this.viewpointBall.Apply(this.ballLogical,this.cameraPosition,forward)){return this.Fail("ボールの位置を Logical にできません。");}
            this.ballLogical.SyncUnityTransform();
            return true;
        }

        /// <summary>HUD の数値を、Logical から読み戻した位置で作り直す。</summary>
        public MoonContactReport BuildReport(){
            DemoLogical.TryReadPosition(this.ordinaryLogical,out double3 ordinary);
            DemoLogical.TryReadPosition(this.aLogical,out double3 a);
            DemoLogical.TryReadPosition(this.bLogical,out double3 b);
            DemoLogical.TryReadPosition(this.cameraLogical,out double3 viewpoint);
            DemoLogical.TryReadPosition(this.ballLogical,out double3 ballCenter);
            this.lastReport=new MoonContactReport(this.pair,ordinary,a,b,this.ordinarySeparation,this.meshGap,viewpoint,ballCenter);
            this.hasReport=true;
            return this.lastReport;
        }

        private void RefreshHud(){
            if(this.hud==null||!this.hud.IsBuilt){return;}
            MoonContactReport report=this.BuildReport();
            string text=report.Format();
            text+="\n論理 near  "+ScaleComparisonDemo.ScaleNames[this.nearPreset]+"   ボールまでの距離  "+this.viewpointBall.Distance.ToString("0.###",CultureInfo.InvariantCulture)+" m";
            if(!this.separationSolved){text+="\n<color=#ff8080>普通月の離す距離が収束しませんでした</color>";}
            if(this.failure!=null){text+="\n<color=#ff8080>"+this.failure+"</color>";}
            this.hud.SetBody(text);
        }

        private void ReadKeys(float dt){
            IScaleComparisonKeys input=this.keys;
            double3 forward=DemoLogical.Forward(this.yaw,this.pitch);
            double3 right=DemoLogical.Right(this.yaw);
            double3 move=double3.zero;
            if(input.Held(ScaleComparisonKey.FlyForward)){move+=forward;}
            if(input.Held(ScaleComparisonKey.FlyBack)){move-=forward;}
            if(input.Held(ScaleComparisonKey.FlyRight)){move+=right;}
            if(input.Held(ScaleComparisonKey.FlyLeft)){move-=right;}
            if(input.Held(ScaleComparisonKey.FlyUp)){move+=new double3(0,1,0);}
            if(input.Held(ScaleComparisonKey.FlyDown)){move-=new double3(0,1,0);}
            double length=math.length(move);
            if(length>0){
                double toContact=math.length(this.cameraPosition-MoonContactLayout.ContactPoint(this.pair));
                double speed=Math.Max(FlySpeed*this.ScaleFactor,0.5*toContact);
                if(input.Held(ScaleComparisonKey.Coarse)){speed*=10;}
                if(input.Held(ScaleComparisonKey.Fine)){speed*=0.1;}
                this.cameraPosition+=move/length*speed*dt;
            }
            Vector2 look=input.LookDelta();
            this.yaw+=look.x*0.2;this.pitch=Math.Max(-89,Math.Min(89,this.pitch-look.y*0.2));
            if(input.PressedThisFrame(ScaleComparisonKey.BallZPlus)){this.viewpointBall.Scale(1.25);}
            if(input.PressedThisFrame(ScaleComparisonKey.BallZMinus)){this.viewpointBall.Scale(0.8);}
            if(input.PressedThisFrame(ScaleComparisonKey.Corner)){this.Teleport(MoonContactPair.OrdinaryAndVgA,this.viewDistance);}
            if(input.PressedThisFrame(ScaleComparisonKey.SelectFace)){this.Teleport(MoonContactPair.VgAAndVgB,this.viewDistance);}
            if(input.PressedThisFrame(ScaleComparisonKey.Frame)){this.Overview();}
            if(input.PressedThisFrame(ScaleComparisonKey.ScaleFiner)){this.SetNearPreset(this.nearPreset+1);}
            if(input.PressedThisFrame(ScaleComparisonKey.ScaleCoarser)){this.SetNearPreset(this.nearPreset-1);}
            if(input.PressedThisFrame(ScaleComparisonKey.Reset)){
                this.SetNearPreset(0);this.Teleport(MoonContactPair.OrdinaryAndVgA,DefaultViewDistance);
            }
        }

        private bool Fail(string reason){
            this.failure=reason;
            return false;
        }
    }
}
