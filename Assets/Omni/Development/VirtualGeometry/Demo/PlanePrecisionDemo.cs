using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unity.Mathematics;
using UnityEngine;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalScalarField=Omni.Logical.ScalarField;
using LogicalTransform=Omni.Logical.Transform;
using RadialCamera=Omni.RadialCamera;
using VirtualGeometry.World;

namespace VirtualGeometry.Omni{
    /// <summary>
    /// 平面の精度シーン（PlanePrecision.unity）。左 = 単純拡大の面（10 m の Plane を 10^5 倍、1000 km）、右 = VG の面（PlanarTerrainSource、1000 km）を、
    /// 内側の辺を 1 m あけて並べる（<see cref="PlanePrecisionLayout"/>）。操作する球（サッカーボール）は常に画面の中央（三人称、ボールの中心を向く）。
    /// 球を面へ 0.1 mm 刻みで食い込ませ、HUD に「指示した食い込み量」と「描画で測れる食い込み量」を並べる。
    /// 描画で測れる量は、camera の絵を読み戻して、ボールと面の境目の高さを求めたもの（<see cref="PlanePixelMeter"/>）。指示した面の高さは 0。
    /// 操作: W S A D で球を動かす（camera の向き基準。Shift で 10 倍、Ctrl で 1/10）、↑ ↓ で食い込みを 0.1 mm（Shift 1 mm、Ctrl 10 mm）、
    /// 右ドラッグで向き、Home / End とホイールで camera の距離、1・2 で左・右の面へ、4 で測定、R で初期化。この component は camera に付ける。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlanePrecisionDemo:MonoBehaviour{
        public const double MoveSpeed=0.3;
        public const double DefaultCameraDistance=0.6;
        public const double DefaultPitch=25;
        /// <summary>球を面へ置く x（内側の辺から外へ）。</summary>
        public const double StartOffsetFromEdge=1.37;
        /// <summary>球を置く z。面の格子線（1 m ごと、内側の辺の中点が原点）が球の真下を通らないよう、線から 0.37 m ずらす（線が境目の測定に混ざる）。</summary>
        public const double StartZ=0.37;
        public const int CaptureWidth=2560;
        public const int CaptureHeight=1440;
        public const int HistoryLength=12;
        /// <summary>状態が変わってから、自動で測るまでの待ち（秒）。</summary>
        public const float AutoMeasureDelay=0.4f;
        /// <summary>面の色（材質の _BaseColor と、測定の色相の基準）。ボールの白・黒・赤と混ざらない彩度のある色。</summary>
        public static readonly Color LeftColor=new Color(0.25f,0.40f,0.75f,1f);
        public static readonly Color RightColor=new Color(0.30f,0.60f,0.25f,1f);
        public static readonly string[] ButtonNames={"左の面へ","右の面へ","食い込み 0","測定","端から 1 km","端から 100 km","面の中央"};

        [SerializeField] private PlanePrecisionLayout layout=PlanePrecisionLayout.Default;
        [SerializeField] private GameObject leftFace;
        [SerializeField] private GameObject rightFace;
        [SerializeField] private GameObject ball;
        [SerializeField] private PrecisionHud hud;

        private LogicalTransform cameraLogical,leftLogical,rightLogical,ballLogical;
        private PlanarTerrainSource vg;
        private Camera unityCamera;
        private RadialCamera radial;
        private IScaleComparisonKeys keys=ScaleComparisonKeyboard.Instance;
        private double ballX,ballZ;
        private long embedUnits;
        private double yaw,pitch=DefaultPitch,cameraDistance=DefaultCameraDistance;
        private bool initialized;
        private string failure;
        private float repeatTimer;
        private float hudTime;
        private int stateVersion,measuredVersion=-1;
        private float stateChangedAt;
        private PlanePixelMeter.Result lastResult;
        private long lastMeasuredEmbedUnits;
        private PlaneSide lastMeasuredSide;
        private bool hasMeasurement;
        private readonly List<double> history=new List<double>();
        /// <summary>設定すると、測定のたびに、測定の視点で撮った絵をこのパスへ PNG で保存する（検証用）。</summary>
        public string MeasureImagePath{get;set;}
        private Vector3[] ballVertices;
        private int[] ballTriangles;
        private double lastMeasurePitch;

        public bool IsInitialized=>this.initialized;
        public string Failure=>this.failure;
        public PlanePrecisionLayout Layout=>this.layout;
        public double BallX=>this.ballX;
        public double BallZ=>this.ballZ;
        public long EmbedUnits=>this.embedUnits;
        public double Yaw=>this.yaw;
        public double Pitch=>this.pitch;
        public double CameraDistance=>this.cameraDistance;
        public PlaneSide Side=>PlanePrecisionLayout.SideAt(this.ballX);
        public PlanePixelMeter.Result LastResult=>this.lastResult;
        public bool HasMeasurement=>this.hasMeasurement;
        public long LastMeasuredEmbedUnits=>this.lastMeasuredEmbedUnits;
        public IReadOnlyList<double> History=>this.history;
        /// <summary>最後の測定で使った見下ろす角（度）。</summary>
        public double LastMeasurePitch=>this.lastMeasurePitch;
        public PrecisionHud Hud=>this.hud;
        public GameObject LeftFace{get=>this.leftFace;set=>this.leftFace=value;}
        public GameObject RightFace{get=>this.rightFace;set=>this.rightFace=value;}
        public GameObject Ball{get=>this.ball;set=>this.ball=value;}
        public PrecisionHud HudComponent{get=>this.hud;set=>this.hud=value;}
        public IScaleComparisonKeys Keys{get=>this.keys;set=>this.keys=value??ScaleComparisonKeyboard.Instance;}

        public double3 BallCenter=>new double3(this.ballX,PlanePrecisionLayout.BallCenterHeight(this.embedUnits),this.ballZ);
        public double3 CameraPosition=>PlaneThirdPerson.CameraPosition(this.BallCenter,this.yaw,this.pitch,this.cameraDistance);

        private void Start(){
            this.Initialize();
        }

        private void Update(){
            if(!this.initialized&&!this.Initialize()){return;}
            this.ReadKeys(Time.deltaTime);
            this.Apply();
            if(this.measuredVersion!=this.stateVersion&&Time.unscaledTime-this.stateChangedAt>=AutoMeasureDelay){this.MeasureNow();}
            this.hudTime-=Time.deltaTime;
            if(this.hudTime<=0f){this.hudTime=0.1f;this.RefreshHud();}
        }

        public bool Initialize(){
            this.initialized=false;this.failure=null;
            if(this.leftFace==null||this.rightFace==null||this.ball==null){return this.Fail("2 枚の面とボールが必要です。");}
            this.cameraLogical=this.GetComponent<LogicalTransform>();
            this.radial=this.GetComponent<RadialCamera>();
            this.unityCamera=this.GetComponent<Camera>();
            this.leftLogical=this.leftFace.GetComponent<LogicalTransform>();
            this.rightLogical=this.rightFace.GetComponent<LogicalTransform>();
            this.ballLogical=this.ball.GetComponent<LogicalTransform>();
            this.vg=this.rightFace.GetComponent<PlanarTerrainSource>();
            if(this.cameraLogical==null||this.radial==null||this.unityCamera==null||this.leftLogical==null||this.rightLogical==null||this.ballLogical==null||this.vg==null){
                return this.Fail("Logical.Transform・RadialCamera・Camera・PlanarTerrainSource が足りません。");
            }
            if(this.vg.Selector==null){return false;}
            this.vg.TargetPixels=ScaleComparisonDemo.VgTargetPixels;
            if(!LogicalScalar.TryFromDouble(this.layout.ScaleLeft,out LogicalScalar leftScale)){return this.Fail("左の面の倍率を Logical にできません。");}
            this.leftLogical.LocalScale=new global::Omni.Logical.Vector3(in leftScale,in leftScale,in leftScale);
            if(!DemoLogical.TrySetPosition(this.leftLogical,this.layout.FaceCenter(PlaneSide.Left))||
                !DemoLogical.TrySetPosition(this.rightLogical,this.layout.FaceCenter(PlaneSide.Right))||
                !DemoLogical.TrySetUniformScale(this.rightLogical,1)||
                !DemoLogical.TrySetUniformScale(this.ballLogical,2*PlanePrecisionLayout.BallRadius)){
                return this.Fail("面またはボールの位置・大きさを Logical にできません。");
            }
            foreach(LogicalTransform logical in new[]{this.leftLogical,this.rightLogical,this.ballLogical}){
                logical.LocalRotation=global::Omni.Logical.Quaternion.Identity;
                logical.SyncUnityTransform();
            }
            // VG の面の格子は、内側の辺の中点（ワールドの x = +GapMeters/2）が基準。
            if(DemoLogical.TryFromDouble3(this.layout.InnerEdgeLocal(PlaneSide.Right),out global::Omni.Logical.Vector3 reference)){this.vg.SetReferencePoint(in reference);}
            Shader.SetGlobalVector("_CosmicKeyLight",new Vector4(0.7f,0.55f,0.25f,1.3f));
            Shader.SetGlobalVector("_PlanetKeyLight",new Vector4(0.7f,0.55f,0.25f,1.3f));
            if(LogicalScalar.TryFromDouble(ScaleComparisonDemo.DefaultNearMeters,out LogicalScalar near)){this.radial.nearClip=(LogicalScalarField)near;}
            this.BuildHud();
            this.GoToSide(PlaneSide.Left);
            this.initialized=true;
            return this.Apply();
        }

        private void BuildHud(){
            if(this.hud==null){this.hud=this.GetComponent<PrecisionHud>();}
            if(this.hud==null){return;}
            var buttons=new List<KeyValuePair<string,Action>>{
                new KeyValuePair<string,Action>(ButtonNames[0],()=>this.GoToSide(PlaneSide.Left)),
                new KeyValuePair<string,Action>(ButtonNames[1],()=>this.GoToSide(PlaneSide.Right)),
                new KeyValuePair<string,Action>(ButtonNames[2],()=>this.SetEmbed(0)),
                new KeyValuePair<string,Action>(ButtonNames[3],()=>this.MeasureNow()),
                new KeyValuePair<string,Action>(ButtonNames[4],()=>this.GoToSide(this.Side,1000)),
                new KeyValuePair<string,Action>(ButtonNames[5],()=>this.GoToSide(this.Side,100000)),
                new KeyValuePair<string,Action>(ButtonNames[6],()=>this.GoToSide(this.Side,this.layout.FaceSize(this.Side)*0.5)),
            };
            this.hud.Build("平面の精度（左: 単純拡大 / 右: VG、対数描画）",buttons);
        }

        /// <summary>球を、指定の面の内側の辺の近く（辺から StartOffsetFromEdge 外へ）、z = 0 に置く。</summary>
        public void GoToSide(PlaneSide side){
            this.GoToSide(side,StartOffsetFromEdge);
        }

        /// <summary>球を、指定の面の内側の辺から面の内側へ distanceFromEdge（m）の所、z = <see cref="StartZ"/> に置く。</summary>
        public void GoToSide(PlaneSide side,double distanceFromEdge){
            double3 edge=this.layout.InnerEdgeMidpoint(side);
            // 整数のメートルは面の格子線に乗る（線が境目の測定に混ざる）ので、小数部を 0.37 m にそろえる。
            double along=Math.Floor(distanceFromEdge)+0.37;
            this.ballX=side==PlaneSide.Left?edge.x-along:edge.x+along;
            this.ballZ=StartZ;
            this.history.Clear();
            this.MarkChanged();
        }

        public void SetEmbed(long units){
            if(units==this.embedUnits){return;}
            this.embedUnits=units;
            this.MarkChanged();
        }

        public void AdjustEmbed(long units){
            if(units==0){return;}
            this.embedUnits+=units;
            this.MarkChanged();
        }

        public void SetBallPosition(double x,double z){
            PlaneSide before=PlanePrecisionLayout.SideAt(this.ballX);
            this.ballX=x;this.ballZ=z;
            if(PlanePrecisionLayout.SideAt(x)!=before){this.history.Clear();}
            this.MarkChanged();
        }

        public void SetCamera(double yawDegrees,double pitchDegrees,double distance){
            this.yaw=yawDegrees;
            this.pitch=Math.Max(-89,Math.Min(89,pitchDegrees));
            this.cameraDistance=Math.Max(0.05,distance);
            this.MarkChanged();
        }

        private void MarkChanged(){
            this.stateVersion++;
            this.stateChangedAt=Time.unscaledTime;
        }

        public bool Apply(){
            if(this.cameraLogical==null){return false;}
            if(!DemoLogical.TrySetPosition(this.ballLogical,this.BallCenter)){return this.Fail("ボールの位置を Logical にできません。");}
            this.ballLogical.SyncUnityTransform();
            double3 forward=DemoLogical.Forward(this.yaw,this.pitch);
            if(!DemoLogical.TrySetPosition(this.cameraLogical,this.CameraPosition)||!DemoLogical.TrySetRotation(this.cameraLogical,DemoLogical.LookRotation(forward))){
                return this.Fail("視点の位置または向きを Logical にできません。");
            }
            this.cameraLogical.SyncUnityTransform();
            return true;
        }

        /// <summary>
        /// camera の絵を読み戻して、ボールと面の境目の高さを測る。結果は <see cref="LastResult"/>。
        /// 見下ろす角が大きいと、ボールと面の交線がボールの裏側に隠れるので、測るときだけ camera を遠く・低く・狭い視野角（望遠）にする（<see cref="PlaneMeasurementPose"/>）。
        /// 撮影は同じ frame の中で同期に行い、終わったらすぐ元の視点へ戻す。
        /// </summary>
        public PlanePixelMeter.Result MeasureNow(){
            this.measuredVersion=this.stateVersion;
            this.lastMeasuredEmbedUnits=this.embedUnits;this.lastMeasuredSide=this.Side;
            this.hasMeasurement=true;
            if(this.unityCamera==null){this.lastResult=new PlanePixelMeter.Result{Reason="camera がありません。"};return this.lastResult;}
            if(this.embedUnits<PlaneMeasurementPose.MinimumEmbedUnits){
                double circle=this.embedUnits>0?Math.Sqrt(2*PlanePrecisionLayout.BallRadius*this.embedUnits*PlanePrecisionLayout.UnitMeters)*1000:0;
                this.lastResult=new PlanePixelMeter.Result{Reason="画像で測れるのは食い込み 1 mm 以上です（ボールと面の交線の円の半径は "+circle.ToString("0.0",CultureInfo.InvariantCulture)+" mm で、数画素しかありません）。"};
                return this.lastResult;
            }
            Texture2D image=null;
            float oldFov=this.unityCamera.fieldOfView;
            double measurePitch=PlaneMeasurementPose.Pitch(this.embedUnits,DefaultPitch);
            double3 pose=PlaneThirdPerson.CameraPosition(this.BallCenter,this.yaw,measurePitch,PlaneMeasurementPose.Distance);
            try{
                this.Apply();
                if(!DemoLogical.TrySetPosition(this.cameraLogical,pose)||!DemoLogical.TrySetRotation(this.cameraLogical,DemoLogical.LookRotation(DemoLogical.Forward(this.yaw,measurePitch)))){
                    this.lastResult=new PlanePixelMeter.Result{Reason="測定の視点を Logical にできません。"};
                    return this.lastResult;
                }
                this.cameraLogical.SyncUnityTransform();
                this.unityCamera.fieldOfView=(float)PlaneMeasurementPose.Fov;
                image=PrecisionCapture.Capture(this.unityCamera,CaptureWidth,CaptureHeight);
                if(!string.IsNullOrEmpty(this.MeasureImagePath)){System.IO.File.WriteAllBytes(this.MeasureImagePath,image.EncodeToPNG());}
                float hue=this.HueOf(this.Side);
                PlanePixelMeter.RayHit surface=this.BallSurface();
                this.lastResult=PlanePixelMeter.Measure(image.GetPixels32(),CaptureWidth,CaptureHeight,PlaneMeasurementPose.Fov,pose,this.yaw,measurePitch,this.BallCenter,PlanePrecisionLayout.BallRadius,hue,surface);
                this.lastMeasurePitch=measurePitch;
            }catch(Exception exception){
                this.lastResult=new PlanePixelMeter.Result{Reason="読み戻しに失敗しました: "+exception.Message};
            }finally{
                this.unityCamera.fieldOfView=oldFov;
                if(image!=null){Destroy(image);}
                this.Apply();
            }
            if(this.lastResult.Valid){
                this.history.Add(this.lastResult.BoundaryHeightMeters);
                if(this.history.Count>HistoryLength){this.history.RemoveAt(0);}
            }
            return this.lastResult;
        }

        // 描かれるボールのメッシュそのもの（弦で球の内側に入る分を含める）。取れなければ理想の球。
        private PlanePixelMeter.RayHit BallSurface(){
            if(this.ballVertices==null){
                var filter=this.ball!=null?this.ball.GetComponent<MeshFilter>():null;
                Mesh mesh=filter!=null?filter.sharedMesh:null;
                if(mesh!=null){this.ballVertices=mesh.vertices;this.ballTriangles=mesh.triangles;}
            }
            if(this.ballVertices==null){return PlanePixelMeter.SphereHit(this.BallCenter,PlanePrecisionLayout.BallRadius);}
            return PlanePixelMeter.MeshHit(this.ballVertices,this.ballTriangles,this.BallCenter,2*PlanePrecisionLayout.BallRadius);
        }

        private float HueOf(PlaneSide side){
            Color.RGBToHSV(side==PlaneSide.Left?LeftColor:RightColor,out float hue,out float _,out float _);
            return hue*360f;
        }

        /// <summary>HUD の本文。</summary>
        public string BuildHudText(){
            var text=new StringBuilder();
            PlaneSide side=this.Side;
            string name=side==PlaneSide.Left?"左: 単純拡大の面（10 m の Plane を 10^5 倍）":"右: VG の面（PlanarTerrainSource）";
            text.Append("<b>").Append(name).Append("</b>   ボール x = ").Append(this.ballX.ToString("0.000",CultureInfo.InvariantCulture)).Append(" m\n");
            text.Append("指示した食い込み  <b>").Append(Mm(this.embedUnits*PlanePrecisionLayout.UnitMeters,false)).Append(" mm</b>   (ボール底 = 面 − 指示)\n");
            if(!this.hasMeasurement){
                text.Append("描画で測れる食い込み  未測定\n");
            }else if(this.lastResult.Valid){
                double measured=this.lastResult.BoundaryHeightMeters+this.lastMeasuredEmbedUnits*PlanePrecisionLayout.UnitMeters;
                text.Append("描画で測れる食い込み  <b>").Append(Mm(measured,false)).Append(" mm</b>   (測定時の指示 ").Append(Mm(this.lastMeasuredEmbedUnits*PlanePrecisionLayout.UnitMeters,false)).Append(" mm)\n");
                text.Append("描画上の面の高さ  <b>").Append(Mm(this.lastResult.BoundaryHeightMeters,true)).Append(" mm</b>   (指示した面の高さ 0)   1 画素 = ")
                    .Append((this.lastResult.MetersPerPixel*1000).ToString("0.000",CultureInfo.InvariantCulture)).Append(" mm   列 ").Append(this.lastResult.Columns)
                    .Append("  ばらつき ").Append((this.lastResult.SpreadMeters*1000).ToString("0.000",CultureInfo.InvariantCulture)).Append(" mm   測定の見下ろし ").Append(this.lastMeasurePitch.ToString("0.0",CultureInfo.InvariantCulture)).Append("°\n");
            }else{
                text.Append("描画で測れる食い込み  測定できません: ").Append(this.lastResult.Reason).Append("\n");
            }
            if(this.hasMeasurement){
                text.Append("描かれた面の画素  ").Append((this.lastResult.PlaneFraction*100).ToString("0.0",CultureInfo.InvariantCulture)).Append(" %（測定の視点）\n");
            }
            if(this.history.Count>0){
                double low=double.PositiveInfinity,high=double.NegativeInfinity;
                foreach(double value in this.history){low=Math.Min(low,value);high=Math.Max(high,value);}
                text.Append("直近 ").Append(this.history.Count).Append(" 回の描画上の面の高さ  最小 ").Append(Mm(low,true)).Append(" / 最大 ").Append(Mm(high,true)).Append(" mm  (幅 ")
                    .Append(((high-low)*1000).ToString("0.000",CultureInfo.InvariantCulture)).Append(" mm)\n");
            }
            text.Append("camera 距離 ").Append(this.cameraDistance.ToString("0.###",CultureInfo.InvariantCulture)).Append(" m   見下ろし ").Append(this.pitch.ToString("0.#",CultureInfo.InvariantCulture)).Append("°");
            if(this.failure!=null){text.Append("\n<color=#ff8080>").Append(this.failure).Append("</color>");}
            return text.ToString();
        }

        private static string Mm(double meters,bool signed){
            return (meters*1000.0).ToString(signed?"+0.000;-0.000;0.000":"0.0",CultureInfo.InvariantCulture);
        }

        private void RefreshHud(){
            if(this.hud==null||!this.hud.IsBuilt){return;}
            this.hud.SetBody(this.BuildHudText());
        }

        private void ReadKeys(float dt){
            IScaleComparisonKeys input=this.keys;
            double speed=MoveSpeed;
            if(input.Held(ScaleComparisonKey.Coarse)){speed*=10;}
            if(input.Held(ScaleComparisonKey.Fine)){speed*=0.1;}
            double forwardAmount=0,rightAmount=0;
            if(input.Held(ScaleComparisonKey.FlyForward)){forwardAmount+=1;}
            if(input.Held(ScaleComparisonKey.FlyBack)){forwardAmount-=1;}
            if(input.Held(ScaleComparisonKey.FlyRight)){rightAmount+=1;}
            if(input.Held(ScaleComparisonKey.FlyLeft)){rightAmount-=1;}
            if(forwardAmount!=0||rightAmount!=0){
                double norm=Math.Sqrt(forwardAmount*forwardAmount+rightAmount*rightAmount);
                double3 move=PlaneThirdPerson.HorizontalMove(this.yaw,forwardAmount/norm*speed*dt,rightAmount/norm*speed*dt);
                this.SetBallPosition(this.ballX+move.x,this.ballZ+move.z);
            }
            long step=1;
            if(input.Held(ScaleComparisonKey.Coarse)){step=10;}
            if(input.Held(ScaleComparisonKey.Fine)){step=100;}
            this.EmbedKey(input,ScaleComparisonKey.BallDown,step,dt);
            this.EmbedKey(input,ScaleComparisonKey.BallUp,-step,dt);
            Vector2 look=input.LookDelta();
            if(look.x!=0||look.y!=0){this.SetCamera(this.yaw+look.x*0.2,this.pitch-look.y*0.2,this.cameraDistance);}
            double zoom=input.ZoomDelta();
            if(input.Held(ScaleComparisonKey.ZoomIn)){zoom+=dt*3;}
            if(input.Held(ScaleComparisonKey.ZoomOut)){zoom-=dt*3;}
            if(zoom!=0){this.SetCamera(this.yaw,this.pitch,this.cameraDistance*Math.Pow(0.85,zoom));}
            if(input.PressedThisFrame(ScaleComparisonKey.Corner)){this.GoToSide(PlaneSide.Left);}
            if(input.PressedThisFrame(ScaleComparisonKey.SelectFace)){this.GoToSide(PlaneSide.Right);}
            if(input.PressedThisFrame(ScaleComparisonKey.Dribble)){this.MeasureNow();}
            if(input.PressedThisFrame(ScaleComparisonKey.Reset)){
                this.SetEmbed(0);this.SetCamera(0,DefaultPitch,DefaultCameraDistance);this.GoToSide(PlaneSide.Left);
            }
        }

        // 押した瞬間に 1 回、押し続けると 0.4 秒後から 0.06 秒ごとに繰り返す。
        private void EmbedKey(IScaleComparisonKeys input,ScaleComparisonKey key,long delta,float dt){
            if(input.PressedThisFrame(key)){
                this.AdjustEmbed(delta);this.repeatTimer=0.4f;
            }else if(input.Held(key)){
                this.repeatTimer-=dt;
                if(this.repeatTimer<=0){this.AdjustEmbed(delta);this.repeatTimer=0.06f;}
            }
        }

        private bool Fail(string reason){
            this.failure=reason;
            return false;
        }
    }
}
