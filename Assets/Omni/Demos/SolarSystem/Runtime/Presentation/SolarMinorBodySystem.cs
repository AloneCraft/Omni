using System;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;

namespace Omni.SolarSystem{
    /// <summary>
    /// 小天体の層（2026-10-07 のユーザー指示「太陽系を完全再現。カイパーベルト・小惑星帯・全ての惑星の衛星も。軌道線を入れる」）。
    /// 詳しく描く 32 天体（<see cref="SolarBody"/>）以外の全衛星・準惑星・小惑星（H &lt; 14.4）・TNO を、GPU のインスタンスで点と軌道線として描きます。
    /// 楕円（親の中心から）と平均近点角を毎フレーム GPU へ渡し、位置と Radial の写像はシェーダー（Common/SolarMinorBodies.hlsl）が求めます。
    /// 軌道線は全部の天体に薄く引き、O キー（<see cref="SolarSystemDirector.OrbitsVisible"/>）で切り替えます。大きさ比較の間は隠します。
    /// </summary>
    public sealed class SolarMinorBodySystem:MonoBehaviour{
        /// <summary>GPU の天体の 1 行（Common/SolarMinorBodies.hlsl の SolarMinorBodyGpu と同じ並び、64 バイト）。</summary>
        private struct BodyGpu{
            public Vector3 Center;public float Eccentricity;
            public Vector3 AxisA;public float Radius;
            public Vector3 AxisB;public float ParentSlot;
            public Vector4 Look;
        }

        /// <summary>親の位置の添字: 0 = 太陽、1..9 = 惑星（SolarBody の値）、10 = 冥王星。</summary>
        public const int ParentSlotCount=11,PlutoSlot=10;
        /// <summary>軌道線の 1 本の線分の数。衛星と準惑星は近づいて大きく見るので細かく、数の多い小惑星・TNO は粗く。</summary>
        public const int FineOrbitSegments=256,CoarseOrbitSegments=64;

        [Tooltip("小天体の表（Data/MinorBodies.bytes、Tools/GenerateSolarSystemMinorBodies.py が作る）。")]
        [SerializeField]private TextAsset m_Table;
        [SerializeField]private Material m_PointMaterial;
        [SerializeField]private Material m_LineMaterial;
        [SerializeField]private SolarSystemDirector m_Director;
        [Tooltip("点の最小の大きさ（画素、半径）。")]
        [SerializeField]private float m_MinPointPixels=1.2f;
        [SerializeField]private float m_PointBrightness=1f;
        [SerializeField]private float m_OrbitStrength=1f;

        private static readonly int BodiesId=Shader.PropertyToID("_SolarMinorBodies"),AnomalyId=Shader.PropertyToID("_SolarMinorMeanAnomaly"),
            ParentsId=Shader.PropertyToID("_SolarMinorParents"),ViewId=Shader.PropertyToID("_SolarMinorView"),KindColorId=Shader.PropertyToID("_SolarMinorKindColor"),
            NearId=Shader.PropertyToID("_SolarMinorNear"),OrbitLinesId=Shader.PropertyToID("_SolarOrbitLines");

        /// <summary>種類ごとの色（rgb）と軌道線の濃さ（a）。添字は <see cref="SolarMinorBodyKind"/>。</summary>
        private static readonly Vector4[] KindColors={
            new Vector4(0.75f,0.80f,0.90f,0.020f), // 衛星（土星だけで 270 本あり、内側から見ると周りじゅうを横切るので薄く）
            new Vector4(1.00f,0.95f,0.85f,0.120f), // 準惑星
            new Vector4(0.85f,0.75f,0.60f,0.0015f),// 小惑星帯（3 万本あるので、重なりで帯の形が見える程度）
            new Vector4(0.95f,0.70f,0.45f,0.0025f),// トロヤ群
            new Vector4(0.55f,0.75f,1.00f,0.0040f),// TNO
            new Vector4(0.65f,0.90f,0.70f,0.0080f),// ケンタウルス族
            new Vector4(1.00f,0.50f,0.45f,0.0200f),// 地球近傍
            new Vector4(0.70f,0.70f,0.70f,0.0040f),// その他
        };

        private SolarMinorBodyTable m_Rows;
        private SolarExplorationCatalog m_SelectedCatalog;
        private SolarSelectedMinorRenderer m_SelectedRenderer;
        private string m_SelectedFailure="Unavailable",m_SelectedCamera="";private bool m_SelectedSubmitted;
        private int m_SelectedFrame=-1,m_SelectedSnapshotFrame=-1;
        private static readonly int SelectedRowId=Shader.PropertyToID("_SolarSelectedMinorRow");
        /// <summary>選択小天体の直近の近景 submit 拒否理由。GPU描画可否ではない。</summary>
        public string SelectedNearFailure=>this.m_SelectedFailure;
        /// <summary>直近のcameraでのAPI submit。GPU可視性は表さない。</summary>
        public bool SelectedNearSubmitted=>this.m_SelectedSubmitted;
        private ulong m_SelectedEvaluationSequence;
        /// <summary>camera描画評価ごとに進む診断連番。frame内の再Renderで古い受付結果を再利用しないために使う。</summary>
        public ulong SelectedNearEvaluationSequence=>this.m_SelectedEvaluationSequence;
        /// <summary>直近のsubmitを評価したCamera EntityId。</summary>
        public string SelectedNearCamera=>this.m_SelectedCamera;
        /// <summary>直近の評価と取得済み camera snapshot の Unity frame。GPU結果ではない。</summary>
        public int SelectedNearFrame=>this.m_SelectedFrame;
        public int SelectedNearSnapshotFrame=>this.m_SelectedSnapshotFrame;
#if UNITY_EDITOR
        // SolarSystem 所有Playの因果撮影専用。非serializedで、Playerには存在しない。
        private string m_CausalOwner,m_CausalCamera;
        private ulong m_CausalScene;private int m_CausalRow=-1;
        private bool m_CausalHidden;
        private double m_CausalExpires;
        private void ClearCausalMask(){this.m_CausalOwner=null;this.m_CausalCamera=null;this.m_CausalRow=-1;this.m_CausalHidden=false;}
        private bool CausalIdentity()=>this.m_CausalOwner!=null&&this.isActiveAndEnabled&&
            this.gameObject.scene.handle.GetRawData()==this.m_CausalScene&&this.Selected==this.m_CausalRow&&
            this.m_Director!=null&&this.m_Director.MinorBodies==this&&this.m_Director.Started&&this.m_Director.Clock.Paused&&
            this.m_Director.RenderCamera!=null&&this.m_Director.RenderCamera.GetEntityId().ToString()==this.m_CausalCamera&&
            Time.realtimeSinceStartupAsDouble<=this.m_CausalExpires;
        // reflection固定入口。0 acquire、1 hide、2 show、3 release、4 heartbeat。
        private bool CausalMaskLease(string owner,ulong scene,string camera,int row,int action){
            if(action==0){
                if(string.IsNullOrEmpty(owner)||this.m_CausalOwner!=null||!this.m_SelectedSubmitted||
                    this.m_SelectedFrame!=Time.frameCount||this.m_SelectedSnapshotFrame!=Time.frameCount||this.m_SelectedCamera!=camera||
                    this.gameObject.scene.handle.GetRawData()!=scene||this.Selected!=row)return false;
                this.m_CausalOwner=owner;this.m_CausalScene=scene;this.m_CausalCamera=camera;this.m_CausalRow=row;
                this.m_CausalHidden=false;this.m_CausalExpires=Time.realtimeSinceStartupAsDouble+40;
                if(!this.CausalIdentity()){this.ClearCausalMask();return false;}return true;
            }
            if(this.m_CausalOwner!=owner||this.m_CausalScene!=scene||this.m_CausalCamera!=camera||this.m_CausalRow!=row)return false;
            if(action==3){this.ClearCausalMask();return true;}
            if(!this.CausalIdentity()){this.ClearCausalMask();return false;}
            if(action==1)this.m_CausalHidden=true;else if(action==2)this.m_CausalHidden=false;else if(action!=4)return false;
            this.m_CausalExpires=Time.realtimeSinceStartupAsDouble+40;return true;
        }
        private bool CausalMaskFor(Camera camera){
            if(this.m_CausalOwner==null)return false;
            if(!this.CausalIdentity()){this.ClearCausalMask();return false;}
            return this.m_CausalHidden&&camera!=null&&camera.GetEntityId().ToString()==this.m_CausalCamera;
        }
#endif
        private BodyGpu[] m_Bodies;
        private float[] m_Anomalies;
        private readonly Vector4[] m_Parents=new Vector4[ParentSlotCount];
        private GraphicsBuffer m_BodyBuffer,m_AnomalyBuffer,m_ParentBuffer;
        private MaterialPropertyBlock m_Block,m_FineLines,m_CoarseLines;
        private int m_MoonCount,m_FineCount,m_PlutoRow=-1;
        /// <summary>詳しく描く天体（<see cref="SolarBody.Pluto"/>、<see cref="SolarBody.Charon"/>、<see cref="SolarBody.Ceres"/>）と重なる行。点も軌道線も描かず、選べません。</summary>
        private bool[] m_Hidden;

        public SolarMinorBodyTable Table=>this.m_Rows;
        public int Count=>this.m_Rows?.Count??0;
        /// <summary>選んでいる小天体の行（−1 は無し）。詳しく描く天体を選ぶと解除されます（<see cref="SolarSystemDirector.Select"/>）。</summary>
        public int Selected{get;set;}=-1;
        /// <summary>選択描画と同じ正本から位置を解決する。移動取消で表示露出を解除しない。</summary>
        internal bool TrySelectedPosition(out L.Vector3 center){
            center=default;
            if(!this.isActiveAndEnabled||!this.m_DataReady||this.Selected<0||this.Selected>=this.Count||this.m_Table==null||
                this.m_Director==null||!this.m_Director.Started||this.m_Director.Clock==null||this.m_Director.Simulation==null){return false;}
            try{
                if(this.m_SelectedCatalog==null){this.m_SelectedCatalog=SolarExplorationCatalog.Create(this.m_Table.bytes);}
                var target=this.m_SelectedCatalog.Get(this.m_SelectedCatalog.MinorId(this.Selected));
                return SolarMinorPositionResolver.MatchesRenderedTable(this.m_SelectedCatalog,target,this.m_Rows)&&
                    SolarMinorPositionResolver.TryPosition(this.m_SelectedCatalog,target,this.m_Director.Clock.TtSeconds,this.m_Director.Position,out center);
            }catch(Exception error){this.m_SelectedFailure="SelectedPosition: "+error.Message;center=default;return false;}
        }

        /// <summary>クリックで選べる範囲（描画の画素、点の中心から）。詳しく描く天体の最小の半径（SolarSystemPicking.MinimumRadiusPixels）と同じ。</summary>
        public const float PickRadiusPixels=SolarSystemPicking.MinimumRadiusPixels;

        public void Configure(TextAsset table,Material points,Material lines,SolarSystemDirector director){
            this.m_Table=table;this.m_PointMaterial=points;this.m_LineMaterial=lines;this.m_Director=director;
        }

        /// <summary>
        /// 描画は LateUpdate ではなく各カメラの描画の直前（beginCameraRendering）に出す。LateUpdate で出した描画は、そのフレームの通常のカメラの描画にだけ届き、
        /// 受入の撮影のように別のタイミングで <c>Camera.Render()</c> を呼ぶと含まれなかった（Player の受入の撮影に小天体の層が写らなかった）。
        /// </summary>
        private bool m_DataReady;

        private void OnBeginCameraRendering(ScriptableRenderContext context,Camera camera){
            if(!this.m_DataReady||this.m_Rows==null||camera==null){return;}
            if(camera.cameraType==CameraType.Preview||camera.cameraType==CameraType.Reflection){return;}
            this.Render(camera);
        }

        private void OnEnable(){
            if(this.m_Director!=null){this.m_Director.MinorBodies=this;}
            if(this.m_Table==null){RenderPipelineManager.beginCameraRendering+=this.OnBeginCameraRendering;return;}
            this.m_Rows=SolarMinorBodyTable.Read(this.m_Table.bytes);
            int count=this.m_Rows.Count;
            this.m_Bodies=new BodyGpu[count];
            this.m_Anomalies=new float[count];
            this.m_MoonCount=0;
            this.m_Hidden=new bool[count];
            for(int i=0;i<count;i++){
                SolarMinorBodyTable.Row row=this.m_Rows[i];
                this.m_Hidden[i]=IsDrawnInDetail(row);
                if(row.IsMoon){this.m_MoonCount=i+1;}
                if(row.IsMoon||row.Kind==SolarMinorBodyKind.DwarfPlanet){this.m_FineCount=i+1;}
                if(row.Kind==SolarMinorBodyKind.DwarfPlanet&&row.Name=="Pluto"){this.m_PlutoRow=i;}
                this.m_Bodies[i]=new BodyGpu{
                    Eccentricity=(float)row.Eccentricity,Radius=(float)row.Radius,ParentSlot=ParentSlot(row.Parent),
                    Look=new Vector4((int)row.Kind,(float)row.AbsoluteMagnitude,(float)row.Albedo,this.m_Hidden[i]?1:0),
                };
                this.WriteEllipse(i,0);
            }
            this.m_BodyBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count,64);
            this.m_AnomalyBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count,4);
            this.m_ParentBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,ParentSlotCount,16);
            this.m_BodyBuffer.SetData(this.m_Bodies);
            this.m_Block=new MaterialPropertyBlock();this.m_FineLines=new MaterialPropertyBlock();this.m_CoarseLines=new MaterialPropertyBlock();
            try{this.m_SelectedRenderer=new SolarSelectedMinorRenderer(()=>this!=null&&this.isActiveAndEnabled&&this.Selected>=0&&this.m_Director!=null&&this.m_Director.Started&&this.m_Director.MinorBodiesVisible&&!this.m_Director.CompareActive);}catch(Exception e){this.m_SelectedFailure="RendererInit: "+e.Message;}
            // ExternalDrawPaths 登録が Core camera callback の購読を確立してから、この描画を購読する。
            RenderPipelineManager.beginCameraRendering+=this.OnBeginCameraRendering;
        }

        private void OnDisable(){
#if UNITY_EDITOR
            this.ClearCausalMask();
#endif
            RenderPipelineManager.beginCameraRendering-=this.OnBeginCameraRendering;
            this.m_DataReady=false;
            try{this.m_SelectedRenderer?.Dispose();}catch(Exception e){this.m_SelectedFailure="RendererDispose: "+e.Message;}
            this.m_SelectedRenderer=null;this.m_SelectedCatalog=null;this.m_SelectedSubmitted=false;this.m_SelectedCamera="";this.m_SelectedFrame=-1;this.m_SelectedSnapshotFrame=-1;
            this.m_BodyBuffer?.Release();this.m_BodyBuffer=null;
            this.m_AnomalyBuffer?.Release();this.m_AnomalyBuffer=null;
            this.m_ParentBuffer?.Release();this.m_ParentBuffer=null;
        }

        /// <summary>この行の天体は詳しく描く天体（ケレス、冥王星、カロン）として別に描くので、小天体の層では隠す。</summary>
        private static bool IsDrawnInDetail(in SolarMinorBodyTable.Row row){
            if(row.Kind==SolarMinorBodyKind.DwarfPlanet){return row.Name=="Pluto"||row.Name=="Ceres";}
            return row.IsMoon&&row.Name=="Charon";
        }

        private static float ParentSlot(int parent){
            if(parent==(int)SolarBody.Pluto){return PlutoSlot;}
            if(parent<0){return 0;}
            if(parent<SolarMinorBodyTable.MinorParentBase){return parent;}
            return PlutoSlot;
        }

        /// <summary>行 <paramref name="index"/> の楕円（黄道座標）を Unity 軸へ直して書きます。</summary>
        private void WriteEllipse(int index,double ttSeconds){
            SolarMinorBodyTable.Ellipse(this.m_Rows[index],ttSeconds,out Double3 center,out Double3 axisA,out Double3 axisB);
            ref BodyGpu body=ref this.m_Bodies[index];
            body.Center=Unity(center);body.AxisA=Unity(axisA);body.AxisB=Unity(axisB);
        }

        private static Vector3 Unity(Double3 ecliptic)=>new Vector3((float)ecliptic.X,(float)ecliptic.Z,(float)ecliptic.Y);
        private static Double3 UnityDouble(Double3 ecliptic)=>ecliptic.SwapYZ;

        /// <summary>行 <paramref name="index"/> の太陽中心の位置（Unity 軸・メートル・倍精度）。親の惑星は詳しく描く天体の位置を使います。</summary>
        public Double3 HeliocentricPosition(int index,double ttSeconds){
            SolarMinorBodyTable.Row row=this.m_Rows[index];
            Double3 local=UnityDouble(SolarMinorBodyTable.Position(row,ttSeconds));
            if(row.Parent<0){return local;}
            if(row.Parent<SolarMinorBodyTable.MinorParentBase){return SolarSystemMath.Read(this.m_Director.Simulation.Position((SolarBody)row.Parent))+local;}
            // 冥王星の衛星は、詳しく描く冥王星の中心のまわりを回す（表の冥王星の行ではなく）。
            if(row.Parent-SolarMinorBodyTable.MinorParentBase==this.m_PlutoRow){return SolarSystemMath.Read(this.m_Director.Simulation.Position(SolarBody.Pluto))+local;}
            return this.HeliocentricPosition(row.Parent-SolarMinorBodyTable.MinorParentBase,ttSeconds)+local;
        }

        /// <summary>
        /// 画面のクリック位置（左上原点の画素）に最も近い小天体の行（<see cref="PickRadiusPixels"/> 以内、無ければ −1）。
        /// クリックのときだけ全天体の位置を倍精度で求めます（数万回のケプラー方程式、1 回あたり数十ミリ秒）。
        /// </summary>
        public int Pick(L.Vector3 cameraPosition,Q cameraRotation,float verticalFovDegrees,float pixelWidth,float pixelHeight,float pointerX,float pointerY){
            if(this.m_Rows==null||this.m_Director==null||!(pixelWidth>0)||!(pixelHeight>0)){return -1;}
            double t=this.m_Director.Clock.TtSeconds;
            Double3 camera=SolarSystemMath.Read(cameraPosition);
            Q inverse=Q.Inverse(cameraRotation);
            double tanHalf=Math.Tan(verticalFovDegrees*0.5*Math.PI/180);
            double pixelsPerUnit=pixelHeight/(2*tanHalf);
            // 範囲内に複数あれば、見かけの等級が最も明るい天体（画面で目立つ点）を選びます。同じ明るさなら近い方。
            // 小惑星が密な所では、押した点に最も近いだけの天体だと暗い無名の小惑星になり、狙った明るい天体（ケレスなど）を選べなかった。
            int best=-1;double bestMagnitude=double.PositiveInfinity,bestDistance=double.PositiveInfinity,radius2=PickRadiusPixels*PickRadiusPixels;
            for(int i=0;i<this.m_Rows.Count;i++){
                if(this.m_Hidden[i]){continue;}
                Double3 heliocentric=this.HeliocentricPosition(i,t);
                Double3 relative=heliocentric-camera;
                if(!Project(relative,inverse,pixelsPerUnit,pixelWidth,pixelHeight,out double x,out double y)){continue;}
                double dx=x-pointerX,dy=y-pointerY,d=dx*dx+dy*dy;
                if(d>radius2){continue;}
                double magnitude=ApparentMagnitude(this.m_Rows[i],heliocentric.Length,relative.Length);
                if(magnitude<bestMagnitude-1e-6||(Math.Abs(magnitude-bestMagnitude)<=1e-6&&d<bestDistance)){bestMagnitude=magnitude;bestDistance=d;best=i;}
            }
            return best;
        }

        /// <summary>
        /// 見かけの等級（位相角は無視、点のシェーダーと同じ式）: m = H + 5 log10(太陽からの距離 au × 観測者からの距離 au)。
        /// 衛星は絶対等級が無いので直径とアルベドから H = 5 log10(1329 / (D km √p))。
        /// </summary>
        public static double ApparentMagnitude(in SolarMinorBodyTable.Row row,double sunDistanceMeters,double observerDistanceMeters){
            const double au=PlanetEphemeris.AstronomicalUnitMeters;
            double h=row.AbsoluteMagnitude<90?row.AbsoluteMagnitude:5*Math.Log10(1329/Math.Max(2*row.Radius*0.001*Math.Sqrt(Math.Max(row.Albedo,0.01)),1e-3));
            return h+5*Math.Log10(Math.Max(sunDistanceMeters/au*observerDistanceMeters/au,1e-12));
        }

        /// <summary>カメラからの相対位置を、描画領域の画素（左上原点、y は下向き）へ投影します。カメラの後ろなら false。</summary>
        private static bool Project(Double3 relative,Q inverse,double pixelsPerUnit,float pixelWidth,float pixelHeight,out double x,out double y){
            Vector3 view=inverse*new Vector3((float)relative.X,(float)relative.Y,(float)relative.Z);
            x=y=double.NaN;
            if(!(view.z>0)){return false;}
            x=pixelWidth*0.5+view.x/view.z*pixelsPerUnit;
            y=pixelHeight*0.5-view.y/view.z*pixelsPerUnit;
            return true;
        }

        /// <summary>名前が <paramref name="name"/> の行（大文字小文字を区別しない、最初の一致）。無ければ −1。</summary>
        public int Find(string name){
            if(this.m_Rows==null){return -1;}
            for(int i=0;i<this.m_Rows.Count;i++){if(!this.m_Hidden[i]&&string.Equals(this.m_Rows[i].Name,name,StringComparison.OrdinalIgnoreCase)){return i;}}
            return -1;
        }

        /// <summary>行 <paramref name="index"/> の今の画面上の位置（描画領域の画素、左上原点）。自動化の実入力の検証に使います。</summary>
        public bool TryScreenPoint(int index,L.Vector3 cameraPosition,Q cameraRotation,float verticalFovDegrees,float pixelWidth,float pixelHeight,out double x,out double y){
            x=y=double.NaN;
            if(this.m_Rows==null||index<0||index>=this.m_Rows.Count){return false;}
            double tanHalf=Math.Tan(verticalFovDegrees*0.5*Math.PI/180);
            // 描画領域の外は見えていない（カメラの前でも画面の外の天体は押せない）。
            return Project(this.HeliocentricPosition(index,this.m_Director.Clock.TtSeconds)-SolarSystemMath.Read(cameraPosition),Q.Inverse(cameraRotation),
                pixelHeight/(2*tanHalf),pixelWidth,pixelHeight,out x,out y)&&x>=0&&y>=0&&x<=pixelWidth&&y<=pixelHeight;
        }

        private void LateUpdate(){
            if(this.m_Rows==null||this.m_Director==null||this.m_Director.Simulation==null){return;}
            double t=this.m_Director.Clock.TtSeconds;
            // 親の太陽中心の位置。惑星は詳しく描く天体と同じ Logical 位置、冥王星は小天体の表から。
            this.m_Parents[0]=Vector4.zero;
            for(int slot=1;slot<=9;slot++){
                Double3 p=SolarSystemMath.Read(this.m_Director.Simulation.Position((SolarBody)slot));
                this.m_Parents[slot]=new Vector4((float)p.X,(float)p.Y,(float)p.Z,0);
            }
            // 冥王星の衛星の親は、詳しく描く冥王星の中心。
            Double3 plutoCenter=SolarSystemMath.Read(this.m_Director.Simulation.Position(SolarBody.Pluto));
            this.m_Parents[PlutoSlot]=new Vector4((float)plutoCenter.X,(float)plutoCenter.Y,(float)plutoCenter.Z,0);
            this.m_ParentBuffer.SetData(this.m_Parents);
            // 衛星は近点と昇交点が歳差で動くので、楕円を毎フレーム作り直します（表の先頭に並ぶ）。
            for(int i=0;i<this.m_MoonCount;i++){this.WriteEllipse(i,t);}
            if(this.m_MoonCount>0){this.m_BodyBuffer.SetData(this.m_Bodies,0,0,this.m_MoonCount);}
            for(int i=0;i<this.m_Anomalies.Length;i++){this.m_Anomalies[i]=(float)SolarMinorBodyTable.MeanAnomaly(this.m_Rows[i],t);}
            this.m_AnomalyBuffer.SetData(this.m_Anomalies);
            this.m_DataReady=true;
        }

        private bool TrySubmitSelected(Camera camera){
            this.m_SelectedSubmitted=false;this.m_SelectedCamera=camera!=null?camera.GetEntityId().ToString():"";this.m_SelectedFrame=Time.frameCount;this.m_SelectedSnapshotFrame=-1;
            if(this.m_SelectedRenderer==null){this.m_SelectedFailure="RendererUnavailable";return false;}
            if(this.Selected<0||this.Selected>=this.m_Rows.Count){this.m_SelectedRenderer.ClearTarget();this.m_SelectedFailure="NoSelection";return false;}
            if(this.m_Director==null||!this.m_Director.Started||this.m_Director.Clock==null||this.m_Director.Simulation==null||this.m_Table==null){this.m_SelectedFailure="SimulationUnavailable";return false;}
            try{
                if(this.m_SelectedCatalog==null)this.m_SelectedCatalog=SolarExplorationCatalog.Create(this.m_Table.bytes);
                var target=this.m_SelectedCatalog.Get(this.m_SelectedCatalog.MinorId(this.Selected));
                if(!SolarMinorPositionResolver.MatchesRenderedTable(this.m_SelectedCatalog,target,this.m_Rows)||
                    !SolarMinorPositionResolver.TryPosition(this.m_SelectedCatalog,target,this.m_Director.Clock.TtSeconds,this.m_Director.Position,out var center)){
                    this.m_SelectedRenderer.ClearTarget();this.m_SelectedFailure="SelectionResolveUnavailable";return false;
                }
                bool submitted=this.m_SelectedRenderer.TrySubmit(target,center,camera,this.m_Director.Clock.TtSeconds,this.m_Rows[this.Selected].Albedo,this.m_Director.Simulation,this.m_Director.Lighting,this.gameObject.layer);
                this.m_SelectedFailure=this.m_SelectedRenderer.LastFailure;this.m_SelectedSnapshotFrame=this.m_SelectedRenderer.LastSnapshotFrame;this.m_SelectedSubmitted=submitted;return submitted;
            }catch(Exception e){this.m_SelectedFailure="SelectionResolve: "+e.Message;return false;}
        }

        private void Render(Camera camera){
            // Hidden/Compareや描画拒否も評価として数え、未評価と区別する。
            unchecked{this.m_SelectedEvaluationSequence++;}
            // 大きさ比較の間は天体を実寸で一列に並べ替えているので、実際の位置の小天体の点は意味を持たない（軌道線と同じく出さない）。
            if(!this.m_Director.MinorBodiesVisible||this.m_Director.CompareActive){this.m_SelectedSubmitted=false;this.m_SelectedFailure="HiddenOrComparison";this.m_SelectedCamera=camera!=null?camera.GetEntityId().ToString():"";this.m_SelectedFrame=Time.frameCount;this.m_SelectedSnapshotFrame=-1;return;}
            float tanHalf=Mathf.Tan(camera.fieldOfView*0.5f*Mathf.Deg2Rad);
            var view=new Vector4(tanHalf,camera.pixelHeight,this.m_MinPointPixels,this.m_PointBrightness);
            foreach(MaterialPropertyBlock block in new[]{this.m_Block,this.m_FineLines,this.m_CoarseLines}){
                block.SetBuffer(BodiesId,this.m_BodyBuffer);
                block.SetBuffer(AnomalyId,this.m_AnomalyBuffer);
                block.SetBuffer(ParentsId,this.m_ParentBuffer);
                block.SetVector(ViewId,view);
                block.SetVectorArray(KindColorId,KindColors);
            }
            this.m_Block.SetVector(NearId,Vector4.zero);
            // 元の点を消すのは、このcameraで近景meshのsubmitが成立した場合だけ。
            int selectedRow;
#if UNITY_EDITOR
            if(this.CausalMaskFor(camera)){
                // Aで成立した同rowの点抑止を保持し、Bではmeshだけを提出しない。他row/軌道線/Shader globalは変更しない。
                selectedRow=this.Selected;this.m_SelectedSubmitted=false;this.m_SelectedFailure="CausalMasked";
                this.m_SelectedCamera=camera.GetEntityId().ToString();this.m_SelectedFrame=Time.frameCount;this.m_SelectedSnapshotFrame=-1;
            }else
#endif
            selectedRow=this.TrySubmitSelected(camera)?this.Selected:-1;
            this.m_Block.SetFloat(SelectedRowId,selectedRow);
            this.m_FineLines.SetVector(OrbitLinesId,new Vector4(FineOrbitSegments,this.m_OrbitStrength,0,0));
            this.m_CoarseLines.SetVector(OrbitLinesId,new Vector4(CoarseOrbitSegments,this.m_OrbitStrength,this.m_FineCount,0));
            var bounds=new Bounds(Vector3.zero,Vector3.one*1e30f);
            int count=this.m_Rows.Count;
            // camera を指定しないと、この描画は同じフレームで後に描くカメラにも出る（Scene View で出した分が Game にも重なり、
            // 加算合成の軌道線が Scene View の再描画の有無で 1 倍と 2 倍に点滅する）。呼ばれたカメラにだけ描く。
            if(this.m_PointMaterial!=null){
                var points=new RenderParams(this.m_PointMaterial){camera=camera,worldBounds=bounds,matProps=this.m_Block,layer=this.gameObject.layer,shadowCastingMode=ShadowCastingMode.Off,receiveShadows=false};
                Graphics.RenderPrimitives(points,MeshTopology.Triangles,6,count);
            }
            if(this.m_LineMaterial!=null&&this.m_Director.OrbitsVisible&&!this.m_Director.CompareActive){
                var fine=new RenderParams(this.m_LineMaterial){camera=camera,worldBounds=bounds,matProps=this.m_FineLines,layer=this.gameObject.layer,shadowCastingMode=ShadowCastingMode.Off,receiveShadows=false};
                if(this.m_FineCount>0){Graphics.RenderPrimitives(fine,MeshTopology.Lines,FineOrbitSegments*2,this.m_FineCount);}
                var coarse=new RenderParams(this.m_LineMaterial){camera=camera,worldBounds=bounds,matProps=this.m_CoarseLines,layer=this.gameObject.layer,shadowCastingMode=ShadowCastingMode.Off,receiveShadows=false};
                if(count>this.m_FineCount){Graphics.RenderPrimitives(coarse,MeshTopology.Lines,CoarseOrbitSegments*2,count-this.m_FineCount);}
            }
        }
    }
}
