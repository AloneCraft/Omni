using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Unity.Mathematics;
using L=Omni.Logical;

// 地表の材質のシェーダーは場面の材質から参照されるが、名前でも探す(材質が無いときの理由を出すため)。
[assembly:Omni.OmniRuntimeShaderLookup(Omni.Earth2.Earth2Surface.TerrainShaderName,"Earth2 の地表(Earth2Surface)が、区画のインスタンス描画に使う")]

namespace Omni.Earth2{
    /// <summary>地表の診断の表示。</summary>
    public enum Earth2DebugView{
        /// <summary>通常の色と光。</summary>
        None=0,
        /// <summary>区画ごとの色分け(段で色相、区画ごとに明るさ)。</summary>
        Tiles=1,
        /// <summary>真っ白(すき間を数えるため。光も空も無し)。</summary>
        Solid=2,
    }

    /// <summary>
    /// Earth2 の地表(DevelopmentDocs/Plans/0.2.0/Earth2Design.md)。天体(Logical の Transform が正本)に付ける。
    /// 毎フレーム・カメラごとに、立方体 6 面の 4 分木で区画を選び(<see cref="Earth2Quadtree"/>)、全部を同じ格子のインスタンス描画 1 回で描く。
    /// 作って取っておく形の物は無い(格子 1 つと、カメラごとの区画の一覧だけ)。地表の高さはシェーダーが計算する。
    /// 描く段は 2 つ: 奥行きと法線の段(AfterRenderingPrePasses)と色の段(AfterRenderingOpaques)。Picking は対象外、影は落とさない。
    /// この部品は登録と段の受け渡しだけを持ち、選択・一覧づくり・描画の中身は <see cref="Earth2TerrainDraw"/> にある(入れ方 A。B へ移しやすい形)。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class Earth2Surface:MonoBehaviour,Omni.Earth.IEarthGroundSource{
        public const string TerrainShaderName="Omni/Earth2/Terrain";

        [SerializeField] private Material material;
        /// <summary>球の半径(天体の局所の長さ。地球なら m)。</summary>
        [SerializeField] private double radius=Omni.Earth.EarthDefinition.RadiusMeters;
        /// <summary>区画を分ける距離の倍率(区画の目安の大きさの何倍より近ければ分けるか)。大きいほど細かい。</summary>
        // 既定 2(1 マスが画面の 約 6〜12 画素。細かさは画素の向きで出す)。3 では 2560×1440 の地上で区画が 約 1.5 倍になり、1 フレームが 約 6 ms 遅かった(2026-11-22)。
        [SerializeField,Min(2f)] private float splitDistance=2f;
        /// <summary>段の上限(地球で段 19 の 1 マスが約 0.4〜0.8 m)。20 だと平原の地面付近が 2560×1440 で平均 20 ms(2026-11-23。19 で 16 ms。見た目は同じ、すき間 0)。</summary>
        [SerializeField,Range(0,24)] private int maxLevel=18;
        /// <summary>1 つのカメラで描く区画の数の上限。</summary>
        [SerializeField,Min(64)] private int capacity=4096;
        [SerializeField] private Earth2DebugView debugView=Earth2DebugView.None;
        /// <summary>
        /// 奥行きを先に書く段(AfterRenderingPrePasses)でも地表を描くか。描くと画面の陰(SSAO)が地表の奥行きと法線を使えるが、頂点の計算が 2 回になる
        /// (2560×1440 の地上で地表の GPU が 約 2 倍。2026-11-22)。描かないときは、色の段の後で奥行きの画像を写す(空の合成などが地表の奥行きを読める)。
        /// </summary>
        [SerializeField] private bool depthPrepass=false;
        /// <summary>実際の地球の標高(GEBCO、float32 の m、北の行から、<see cref="Omni.Earth.EarthDefinition.HeightWidth"/>×<see cref="Omni.Earth.EarthDefinition.HeightRows"/>)。無ければ高さ 0 の球。</summary>
        [SerializeField] private TextAsset heightData;

        private Earth2HeightModel heights;
        private Texture2D heightTexture;
        private string heightFailure;
        private static readonly int GroundHeightId=Shader.PropertyToID("_EarthGroundHeight");
        private static readonly int GroundHeightParamsId=Shader.PropertyToID("_EarthGroundHeightParams");

        private IDisposable externalDraw;
        private IDisposable navigationSurface;
        private Mesh grid;
        private Earth2TerrainPass prepass,colorPass;
        private bool hooked;
        private readonly Dictionary<Camera,Earth2TerrainFrame> frames=new Dictionary<Camera,Earth2TerrainFrame>();
        // Scene View の比較表示の変形前を描く一覧(カメラごと。変形後の一覧とは区画の選び方が違う)。
        private readonly Dictionary<Camera,Earth2TerrainFrame> standardFrames=new Dictionary<Camera,Earth2TerrainFrame>();
        private IDisposable comparisonPoints;
        private readonly List<Camera> staleCameras=new List<Camera>();

        public Material Material{get=>this.material;set=>this.material=value;}
        public double Radius{get=>this.radius;set=>this.radius=value;}
        public float SplitDistance{get=>this.splitDistance;set=>this.splitDistance=value;}
        public int MaxLevel{get=>this.maxLevel;set=>this.maxLevel=value;}
        public Earth2DebugView DebugView{get=>this.debugView;set=>this.debugView=value;}
        public bool DepthPrepass{get=>this.depthPrepass;set=>this.depthPrepass=value;}
        internal Mesh Grid=>this.grid;
        /// <summary>地面の高さの式(標高のデータが無い・読めないときは null)。</summary>
        public Earth2HeightModel Heights=>this.heights;
        /// <summary>標高の画像(シェーダーが 4 点を読む。行 0 が南端)。</summary>
        internal Texture2D HeightTexture=>this.heightTexture;
        /// <summary>標高のデータを読めなかった理由(読めたら null)。</summary>
        public string HeightFailure=>this.heightFailure;

        /// <summary>最後に描いたカメラの、区画の数・選んで送った時間・描けなかった理由(診断用)。</summary>
        public Earth2SelectionStats LastStats{get;private set;}
        public double LastPrepareMilliseconds{get;private set;}
        /// <summary>最後に描いたカメラの基準の高さ(目の真下の地面 m)。</summary>
        public double LastReferenceHeight{get;private set;}
        public string LastFailure{get;private set;}
        /// <summary>最後に描けたカメラの名前(診断用)。</summary>
        public string LastCamera{get;private set;}

        public Earth2SelectionSettings Settings=>new Earth2SelectionSettings{
            Radius=this.radius,SplitDistance=this.splitDistance,MaxLevel=this.maxLevel,MinHeight=0,MaxHeight=0};

        public void Configure(Material terrain,TextAsset height){this.material=terrain;this.heightData=height;}

        /// <summary>
        /// 単位方向 (x, y, z) の下の、描く地面の海面からの高さ(m。海は 0)。カメラが地面にもぐらないための問い合わせ(<see cref="Omni.Earth.IEarthGroundSource"/>)。
        /// 頂点の高さは目からの距離で細かい波を省く。カメラの真下は最も細かい段なので、その段の頂点と同じ細かさで答える。標高のデータが無ければ NaN。
        /// </summary>
        public double GroundHeightMeters(double x,double y,double z){
            if(this.heights==null){return double.NaN;}
            var up=new Unity.Mathematics.double3(x,y,z);
            // GPU の頂点と同じ細かさで求める(カメラの真下は最も細かい段。頂点は「間隔 × VertexDetailScale」より細かい波を使わない)。
            double finest=Earth2Quadtree.NominalSize(this.radius,this.maxLevel)/Earth2Quadtree.GridCells*Earth2HeightModel.VertexDetailScale;
            return this.heights.SurfaceHeight(up*this.heights.Radius,finest);
        }

        /// <summary>地面の高さの上限(m)。視線が地面に当たる所を探すとき、この高さの球から先だけを調べる。</summary>
        private const double MaximumGroundMeters=9000.0;

        /// <summary>
        /// Logical の始点 (ox, oy, oz)(地球の中心が原点、m)から単位方向 (dx, dy, dz) への線が、描く地面に最初に当たる距離(m)。
        /// Scene View のホイールで近づく先(<see cref="ExternalNavigationSurfaces"/>)に使う。地面より上から、高さの差の半分ずつ進み、越えたら二分で詰める。
        /// </summary>
        public bool CastGround(double ox,double oy,double oz,double dx,double dy,double dz,out double distance){
            distance=0.0;
            if(this.heights==null){return false;}
            double top=this.radius+MaximumGroundMeters;
            double b=ox*dx+oy*dy+oz*dz,c=ox*ox+oy*oy+oz*oz-top*top,disc=b*b-c;
            if(disc<0.0){return false;}
            double root=Math.Sqrt(disc),t=Math.Max(-b-root,0.0),end=-b+root;
            if(end<=0.0){return false;}
            double previous=t;
            for(int i=0;i<512&&t<=end;i++){
                double above=this.HeightAboveGround(ox+dx*t,oy+dy*t,oz+dz*t,Math.Max(t*1e-3,1.0));
                if(double.IsNaN(above)){return false;}
                if(above<=0.0){
                    if(i==0){distance=t;return t>0.0;}
                    double lo=previous,hi=t;
                    for(int k=0;k<24;k++){
                        double mid=0.5*(lo+hi);
                        if(this.HeightAboveGround(ox+dx*mid,oy+dy*mid,oz+dz*mid,Math.Max(mid*1e-3,1.0))>0.0){lo=mid;}else{hi=mid;}
                    }
                    distance=hi;return true;
                }
                previous=t;
                t+=Math.Max(above*0.5,Math.Max(t*1e-4,0.5));
            }
            return false;
        }

        // 点 (x, y, z)(地球の中心が原点)の、その下の地面からの高さ(m)。spacing は高さを求める細かさ(m)。
        private double HeightAboveGround(double x,double y,double z,double spacing){
            double length=Math.Sqrt(x*x+y*y+z*z);
            if(length<=0.0){return double.NaN;}
            var up=new Unity.Mathematics.double3(x/length,y/length,z/length);
            double ground=this.heights.SurfaceHeight(up*this.heights.Radius,spacing);
            return length-(this.radius+Math.Max(ground,0.0));
        }

        // 標高のデータから、高さの式と標高の画像を作る。画像は雲の層の高さ(_EarthGroundHeight。今の Earth と同じ global)にも使う。
        private void LoadHeights(){
            this.heightFailure=null;
            if(this.heightData==null){this.heightFailure="標高のデータが無い(高さ 0 の球で描く)。";return;}
            try{
                int width=Omni.Earth.EarthDefinition.HeightWidth,rows=Omni.Earth.EarthDefinition.HeightRows;
                this.heights=Earth2HeightModel.FromBytes(this.heightData.bytes,width,rows,this.radius);
                float[] values=this.heights.RawHeights;
                // 画像の行 0 は南端(シェーダーの v = 緯度 / π + 0.5 と同じ。今の Earth の EarthSurfaceSetup.PublishGround と同じ並び)。
                var flipped=new float[values.Length];
                for(int r=0;r<rows;r++){Array.Copy(values,(rows-1-r)*width,flipped,r*width,width);}
                this.heightTexture=new Texture2D(width,rows,TextureFormat.RFloat,true,true){
                    name="Earth2Height",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,hideFlags=HideFlags.DontSave};
                this.heightTexture.wrapModeU=TextureWrapMode.Repeat;
                this.heightTexture.SetPixelData(flipped,0);
                this.heightTexture.Apply(true,true);
                Shader.SetGlobalTexture(GroundHeightId,this.heightTexture);
                Shader.SetGlobalVector(GroundHeightParamsId,new Vector4(1,0,0,0));
            }catch(Exception error){
                this.heights=null;
                this.heightFailure="標高のデータを読めない: "+error.Message;
                Debug.LogError("[Earth2] "+this.heightFailure,this);
            }
        }

        private void OnEnable(){
            // Omni の Renderer が無い Scene View でも、Radial のカメラの値と描画を有効にさせる(VG の OmniPlanetPlacement と同じ)。
            this.externalDraw=ExternalDrawPaths.Register(RequireSceneViewContent);
            this.navigationSurface=ExternalNavigationSurfaces.Register(this.CastGround);
            this.comparisonPoints=ExternalDrawPaths.RegisterComparisonPoints(this.ComparisonPoints);
            this.grid=Earth2TerrainDraw.CreateGrid();
            this.LoadHeights();
            Omni.Earth.EarthGroundSources.Active=this;
            this.prepass=new Earth2TerrainPass(this,true);
            this.colorPass=new Earth2TerrainPass(this,false);
            RenderPipelineManager.beginCameraRendering+=this.BeginCamera;
            this.hooked=true;
        }

        private void OnDisable(){
            if(this.hooked){RenderPipelineManager.beginCameraRendering-=this.BeginCamera;this.hooked=false;}
            if(ReferenceEquals(Omni.Earth.EarthGroundSources.Active,this)){Omni.Earth.EarthGroundSources.Active=null;}
            this.externalDraw?.Dispose();this.externalDraw=null;
            this.navigationSurface?.Dispose();this.navigationSurface=null;
            this.comparisonPoints?.Dispose();this.comparisonPoints=null;
            this.prepass?.Dispose();this.colorPass?.DisposeColor();this.prepass=null;this.colorPass=null;
            foreach(Earth2TerrainFrame frame in this.frames.Values){frame.Dispose();}
            this.frames.Clear();
            foreach(Earth2TerrainFrame frame in this.standardFrames.Values){frame.Dispose();}
            this.standardFrames.Clear();
            if(this.grid!=null){
                if(Application.isPlaying){Destroy(this.grid);}else{DestroyImmediate(this.grid);}
                this.grid=null;
            }
            if(this.heightTexture!=null){
                // global に置いた画像を消すので、雲の高さの値も「無し」に戻す(消した画像を指したままにしない)。
                if(Shader.GetGlobalTexture(GroundHeightId)==this.heightTexture){Shader.SetGlobalVector(GroundHeightParamsId,Vector4.zero);}
                if(Application.isPlaying){Destroy(this.heightTexture);}else{DestroyImmediate(this.heightTexture);}
                this.heightTexture=null;
            }
            this.heights=null;
        }

        private static ExternalDrawRequirements RequireSceneViewContent()=>ExternalDrawRequirements.SceneViewContent;

        private void BeginCamera(ScriptableRenderContext context,Camera camera){
            if(camera==null||this.material==null){return;}
            if(camera.cameraType!=CameraType.Game&&camera.cameraType!=CameraType.SceneView){return;}
            if((camera.cullingMask&(1<<this.gameObject.layer))==0){return;}
            // Scene View の比較表示が実物を隠す(客観で変形後が Shading 以外)ときは、変形後の地表を描かない。
            // 変形前が Shading のときは、写像しない地表も描く。地表は Omni の Renderer の外で描くので、どちらも自分で従う。
            bool radial=!Omni.ExternalDrawPaths.SuppressesComparisonTargets(camera);
            bool standard=Omni.ExternalDrawPaths.DrawsStandardComparison(camera);
            if(!radial&&!standard){return;}
            var data=camera.GetUniversalAdditionalCameraData();
            if(data==null||data.scriptableRenderer==null){return;}
            if(this.depthPrepass&&radial){data.scriptableRenderer.EnqueuePass(this.prepass);}
            data.scriptableRenderer.EnqueuePass(this.colorPass);
        }

        /// <summary>
        /// このカメラの描画の地表を用意する。奥行きの段で作った一覧は、同じ描画の色の段で使い回す(選び直さない)。
        /// 色の段だけが呼ばれたとき(奥行きの段が無いとき)は、その場で作る。
        /// </summary>
        internal Earth2TerrainFrame Prepare(Camera camera,bool prepassStage){
            if(!this.frames.TryGetValue(camera,out Earth2TerrainFrame frame)){
                this.ForgetDestroyedCameras();
                frame=new Earth2TerrainFrame();
                this.frames.Add(camera,frame);
            }
            if(!prepassStage&&frame.PreparedForColor){frame.PreparedForColor=false;return frame.Count>0?frame:null;}
            bool ok=Earth2TerrainDraw.TryPrepare(camera,this.transform,this.Settings,this.heights,this.capacity,frame);
            frame.PreparedForColor=prepassStage;
            this.LastStats=frame.Stats;this.LastPrepareMilliseconds=frame.PrepareMilliseconds;this.LastFailure=frame.Failure;this.LastReferenceHeight=frame.ReferenceHeight;
            if(ok){this.LastCamera=camera.name;}
            return ok?frame:null;
        }

        /// <summary>このカメラ(Scene View)の比較表示の変形前の地表を用意する(写像しない値。診断の値は変形後のまま残す)。</summary>
        internal Earth2TerrainFrame PrepareStandard(Camera camera){
            if(!this.standardFrames.TryGetValue(camera,out Earth2TerrainFrame frame)){
                this.ForgetDestroyedCameras();
                frame=new Earth2TerrainFrame();
                this.standardFrames.Add(camera,frame);
            }
            bool ok=Earth2TerrainDraw.TryPrepare(camera,this.transform,this.Settings,this.heights,this.capacity,frame,standard:true);
            ExternalDrawPaths.ReportStandardComparison(this,ok?frame.Count:0,frame.Failure);
            return ok?frame:null;
        }

        private void ForgetDestroyedCameras(){
            Forget(this.frames,this.staleCameras);
            Forget(this.standardFrames,this.staleCameras);
        }

        private static void Forget(Dictionary<Camera,Earth2TerrainFrame> frames,List<Camera> stale){
            stale.Clear();
            foreach(Camera key in frames.Keys){if(key==null){stale.Add(key);}}
            foreach(Camera key in stale){frames[key].Dispose();frames.Remove(key);}
        }

        // 対応点の線を引く点の、地球の全体の格子の間隔(度)と、写像の中心の真下から測る距離(m)。
        private const int ComparisonGridDegrees=10;
        private static readonly double[] ComparisonRingMeters={10,100,1e3,1e4,1e5,1e6};
        private const int ComparisonRingBearings=8;

        /// <summary>
        /// Scene View の比較表示の対応点の線を引く点(<see cref="ExternalDrawPaths.RegisterComparisonPoints"/>)。地表は Omni の Renderer の外で描くので、線の点を自分で渡す。
        /// 点は地面の上: 地球の全体の 10 度ごとの格子と、写像の中心(設定元のカメラ)の真下の地面から 10 m〜1,000 km の輪(8 方向)。
        /// 基準(anchor)は写像の中心の真下の地面に置く(写像の中心の近くの点ほど細かく見えるので、そこの float の精度を保つ)。
        /// </summary>
        private bool ComparisonPoints(Camera camera,List<Vector3> points,out L.RenderPose anchor){
            anchor=default;
            if(!L.RenderPose.TryResolve(this.transform,out L.RenderPose planetPose)||!planetPose.Basis.TryInverse(out L.Matrix3x3 inverse)){return false;}
            // 写像の中心の真下の地面(天体の局所)。中心を求められなければ天体の中心を基準にする(遠い点だけなので精度は足りる)。
            double3 center=double3.zero;
            if(VirtualGeometry.Omni.OmniRadialCull.TryGetSnapshot(camera,out Omni.Rendering.Radial.ViewSnapshot snapshot,out _,out _)&&
                L.Position3.TryDifference(snapshot.WarpCenter,planetPose.Position,out L.Vector3 fromPlanet)&&
                L.Matrix3x3.TryMultiplyVector(in inverse,in fromPlanet,out L.Vector3 local)&&
                local.X.TryToDouble(out double cx)&&local.Y.TryToDouble(out double cy)&&local.Z.TryToDouble(out double cz)){
                center=new double3(cx,cy,cz);
            }
            double3 origin=double3.zero;
            double centerLength=math.length(center);
            if(centerLength>0.0){origin=this.SurfacePoint(center/centerLength);}
            if(!L.Scalar.TryFromDouble(origin.x,out L.Scalar ox)||!L.Scalar.TryFromDouble(origin.y,out L.Scalar oy)||!L.Scalar.TryFromDouble(origin.z,out L.Scalar oz)){return false;}
            var originVector=new L.Vector3(ox,oy,oz);
            if(!L.Matrix3x3.TryMultiplyVector(in planetPose.Basis,in originVector,out L.Vector3 offset)||
                !L.Position3.TryAdd(in planetPose.Position,in offset,out L.Position3 anchorPosition)||
                !L.RenderPose.TryCreate(anchorPosition,planetPose.Basis,planetPose.PrecisionGuaranteed,out anchor)){
                return false;
            }
            for(int lat=-90+ComparisonGridDegrees;lat<90;lat+=ComparisonGridDegrees){
                double phi=math.radians((double)lat);
                for(int lon=0;lon<360;lon+=ComparisonGridDegrees){
                    double lambda=math.radians((double)lon);
                    var up=new double3(math.cos(phi)*math.cos(lambda),math.sin(phi),math.cos(phi)*math.sin(lambda));
                    points.Add((Vector3)(float3)(this.SurfacePoint(up)-origin));
                }
            }
            if(centerLength>0.0){
                double3 up=center/centerLength;
                double3 east=math.cross(new double3(0,1,0),up);
                if(math.lengthsq(east)<1e-12){east=new double3(1,0,0);}
                east=math.normalize(east);
                double3 north=math.cross(up,east);
                foreach(double meters in ComparisonRingMeters){
                    double angle=meters/this.radius;
                    for(int i=0;i<ComparisonRingBearings;i++){
                        double bearing=2.0*math.PI*i/ComparisonRingBearings;
                        double3 tangent=east*math.cos(bearing)+north*math.sin(bearing);
                        points.Add((Vector3)(float3)(this.SurfacePoint(up*math.cos(angle)+tangent*math.sin(angle))-origin));
                    }
                }
            }
            return points.Count>0;
        }

        // 単位方向 up の、描く地面の上の点(天体の局所、m)。
        private double3 SurfacePoint(double3 up){
            double height=this.GroundHeightMeters(up.x,up.y,up.z);
            return up*(this.radius+(double.IsNaN(height)?0.0:Math.Max(height,0.0)));
        }
    }
}
