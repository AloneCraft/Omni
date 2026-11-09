using System;
using System.Collections.Generic;
using UnityEngine;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World{
    /// <summary>
    /// Cell の原点を半径 R の球面から外向きに持ち上げる高さ(m)を返す。sphereFrame は持ち上げていない Cell の値。
    /// 同じ Cell には常に同じ値を返すこと(選択の bounds と、生成した頂点の基準が一致する前提)。false または 0 なら持ち上げない。
    /// </summary>
    public delegate bool PlanetHeightShiftProvider(in PlanetCellFrame sphereFrame,out float shift);

    /// <summary>Cell の生成と描画の状態を、選択から問い合わせる口。</summary>
    public interface IPlanetCellResidency{
        /// <summary>頂点が生成済みで描けるか。</summary>
        bool IsReady(in PlanetCellKey key);
        /// <summary>生成を要求する。priority が大きいほど先に生成する。</summary>
        void Request(in PlanetCellKey key,float priority);
        /// <summary>この frame で使った(退避しない)。</summary>
        void Touch(in PlanetCellKey key);
        /// <summary>
        /// 生成した頂点から求めた実際の bounds。中心は Cell の原点(<see cref="PlanetCellFrame.Origin"/>、地表の高さまで持ち上げた点)からの相対位置。
        /// まだ無ければ false(解析的な bounds を使う)。
        /// </summary>
        bool TryGetBounds(in PlanetCellKey key,out Vector3 offset,out float radius);
    }

    /// <summary>Cell の細かさを決める誤差の定義(Docs/Plans/VirtualGeometryNaniteMigration.md の E1 / E2)。</summary>
    public enum PlanetErrorMetric{
        /// <summary>画面上の quad の一辺(px)。従来。視線と地面の角度は見ない。</summary>
        QuadSize=0,
        /// <summary>quad の一辺に sqrt(視線と地面のなす角の正弦)を掛ける。斜めに見る地面の奥行き方向の縮みを、半分だけ見込む。</summary>
        ProjectedArea=1
    }

    /// <summary>
    /// 選択に使う視点。カメラの位置は惑星のローカル座標の Logical で持ち、Cell との差を Logical で取ってから float にする
    /// (惑星が大きくても、カメラの近くの小さな Cell の判定が潰れない)。
    /// cull 空間での Cell の位置は CameraCull + LocalToCull·(Cell − カメラ)(LocalToCull は線形部分だけを使う)。
    /// </summary>
    public readonly struct PlanetSelectionView{
        public readonly LogicalVector3 CameraLocal;
        /// <summary>カメラの、惑星の半径 R からの高さ(|CameraLocal|−R を Logical で求めたもの)。</summary>
        public readonly float CameraAltitude;
        public readonly Matrix4x4 LocalToCull;
        public readonly Vector3 CameraCull;
        public readonly float MaximumScale;
        /// <summary>cull 空間の視錐台の6平面。null なら視錐台で落とさない。</summary>
        public readonly Plane[] CullPlanes;
        public readonly float ProjectionScale;
        public readonly float NearPlane;
        public readonly bool Orthographic;
        public readonly bool HorizonCulling;
        /// <summary>描画空間の写像（<see cref="PlanetPlacementFrame.Display"/>）。null なら実距離と実際の視錐台で選ぶ。</summary>
        public readonly IPlanetDisplayMapping Display;

        public PlanetSelectionView(in LogicalVector3 cameraLocal,in LogicalScalar radius,Matrix4x4 localToCull,Vector3 cameraCull,float maximumScale,Plane[] cullPlanes,
            float projectionScale,float nearPlane,bool orthographic,bool horizonCulling,IPlanetDisplayMapping display=null){
            this.Display=display;
            this.CameraLocal=cameraLocal;this.LocalToCull=localToCull;this.CameraCull=cameraCull;this.MaximumScale=maximumScale;this.CullPlanes=cullPlanes;
            this.ProjectionScale=projectionScale;this.NearPlane=nearPlane;this.Orthographic=orthographic;this.HorizonCulling=horizonCulling;
            this.CameraAltitude=float.PositiveInfinity;
            // TryLength は最大成分で正規化してから 2 乗するので、|v|² が固定小数点の範囲を超えない。
            if(LogicalVector3.TryLength(in cameraLocal,out LogicalScalar distance)&&LogicalScalar.TrySubtract(in distance,in radius,out LogicalScalar altitude)&&altitude.TryToFloat(out float value)){
                this.CameraAltitude=value;
            }
        }
    }

    /// <summary>
    /// カメラから見て描く Cell を選ぶ。6つの root から深さ優先で辿り、次の順に決める。
    /// 1. bounds で、視錐台と地平線の外なら描かない。bounds は、生成済みの Cell なら実際の頂点から求めたもの、
    ///    無ければ解析的なもの(半径 R±Hmax で Cell を囲む球。惑星全体の高さの幅を含むので大きい)。
    /// 2. 画面上の quad の大きさ(弧長×投影÷距離)がしきい値を超え、最大階層より浅ければ細分化を望む。
    ///    しきい値は前の frame に細分化していた Cell では (1−ヒステリシス) 倍、それ以外は (1+ヒステリシス) 倍。
    /// 3. 子4つがすべて生成済みなら子へ進み、そうでなければ自分を描いて子の生成を要求する(親は子が揃うまで描き続ける)。
    /// 4. 2:1 制約: 隣が2段以上細かい Cell は細分化する(子が揃っていなければ、描いたまま要求だけ出す)。
    /// root が生成済みでなければ、その面は描かない(穴を見せない)。
    /// bounds の中心は Cell の原点(Logical)からの相対位置で持ち、カメラとの差は Logical で取る。
    /// </summary>
    public sealed class PlanetCellSelector{
        private const int BalanceIterations=4;
        /// <summary>この階層から、解析的な bounds を <see cref="FrameBounds"/> で求める(面の座標の float では角が潰れるため)。</summary>
        public const int FrameBoundsLevel=14;
        private const int FrameCacheLimit=1<<16;
        private readonly Dictionary<PlanetCellKey,PlanetCellFrame> frames=new Dictionary<PlanetCellKey,PlanetCellFrame>();
        // 選択の中心の計算用に、Cell の原点を double にして覚える(Logical の引き算は 1 回に数 µs かかり、Cell の数だけ毎 frame 要る)。
        // double の差の誤差は 2^-52 × 惑星の大きさ。これが Cell の大きさ(2^-L × 惑星の大きさ)より十分小さい階層(<= FastLevelLimit)だけで使い、それより細かい階層は Logical で引く。
        private readonly Dictionary<PlanetCellKey,Unity.Mathematics.double3> originDoubles=new Dictionary<PlanetCellKey,Unity.Mathematics.double3>();
        private Unity.Mathematics.double3 cameraDouble;
        private bool cameraDoubleValid;
        private const int FastLevelLimit=36;
        private readonly List<Candidate> queue=new List<Candidate>();
        private readonly HashSet<PlanetCellKey> selected=new HashSet<PlanetCellKey>();
        private readonly List<PlanetCellKey> scratch=new List<PlanetCellKey>();
        private readonly LogicalScalar logicalRadius;
        private readonly PlanetHeightShiftProvider heightShift;
        public PlanetHeightRangeProvider HeightRange{get;set;}
        private readonly bool plane;

        public float Radius{get;}
        public LogicalScalar LogicalRadius=>this.logicalRadius;
        public float HeightAmplitude{get;}
        public int CellQuads{get;}
        public int MaximumLevel{get;}
        /// <summary>skirt を quad の弧長の何倍だけ下げるか。bounds に含める。</summary>
        public float SkirtQuads{get;}
        /// <summary>画面上の quad の大きさの目標(px)。</summary>
        public float TargetPixels{get;set;}=2f;
        /// <summary>手続き細部の元データ間隔(m)。0なら従来の画面誤差だけを使う。</summary>
        public float ProceduralSourceMeters{get;set;}
        /// <summary>元の1画素が1〜2画素へ拡大する間、形状の目標間隔を段階的に狭める。</summary>
        public float ResolveTargetPixels(float error,int level){
            if(!(this.ProceduralSourceMeters>0)||!(error>0))return this.TargetPixels;
            float pixels=error*this.ProceduralSourceMeters/this.QuadArc(level);
            float t=Mathf.Clamp01(pixels-1f);t=t*t*(3f-2f*t);
            return Mathf.Lerp(this.TargetPixels,Mathf.Min(this.TargetPixels,1f/(1f+this.Hysteresis)),t);
        }
        /// <summary>直近の選択で、葉数予算のため細分化できなかった枝数。</summary>
        public int LastBudgetLimitedRefinements{get;private set;}
        public float Hysteresis{get;set;}=0.1f;
        /// <summary>誤差の定義。既定は <see cref="PlanetErrorMetric.QuadSize"/>(従来どおり)。</summary>
        public PlanetErrorMetric ErrorMetric{get;set;}=PlanetErrorMetric.QuadSize;
        /// <summary><see cref="PlanetErrorMetric.ProjectedArea"/> で、視線と地面のなす角の正弦の下限。1 なら <see cref="PlanetErrorMetric.QuadSize"/> と同じ。</summary>
        public float MinimumGrazingSine{get;set;}=0.1f;
        /// <summary>
        /// 1 回の選択で選ぶ Cell（葉）の数の上限（0 は無制限）。細分化は、これを超えるなら行わず（その Cell を描いて子を要求しない）、必要な Cell の集合が pool の容量を超えて
        /// 細分化の要求が割り当てられないまま固まるのを避ける（WebGPU の pool は 935 スロットで、平面の遠方が階層 7 で固まった: README の WebGPU の節）。
        /// 接地の領域の細分化には掛けない（精度の約束のため）。選択済みと積んだ Cell の数に、この Cell を 4 つの子へ替える分を足して数える。
        /// </summary>
        public int MaximumSelectedCells{get;set;}
        /// <summary>
        /// 接地の領域(<see cref="PlanetContactRegion"/>)。領域に掛かる Cell は、画面の誤差によらず、ちょうど領域の階層まで細かくし、それより細かくしない
        /// (2:1 の均しでも細かくしない。隣との段差は skirt が隠す)。null なら無し。
        /// </summary>
        public IReadOnlyList<PlanetContactRegion> ContactRegions{get;set;}
        private readonly List<Vector3> regionFromCamera=new List<Vector3>();

        /// <param name="heightShift">Cell の原点を持ち上げる高さの供給元。null なら持ち上げない(原点は半径 R の球面上)。</param>
        public PlanetCellSelector(float radius,float heightAmplitude,int cellQuads,int maximumLevel,float skirtQuads,PlanetHeightShiftProvider heightShift=null):this(radius,heightAmplitude,cellQuads,maximumLevel,skirtQuads,heightShift,false){
        }

        // plane が true のとき、radius は平面の一辺 extent(m)。
        private PlanetCellSelector(float radius,float heightAmplitude,int cellQuads,int maximumLevel,float skirtQuads,PlanetHeightShiftProvider heightShift,bool plane){
            if(plane){radius*=0.5f;}
            if(!(radius>0)||float.IsInfinity(radius)){throw new ArgumentOutOfRangeException(nameof(radius));}
            if(!(heightAmplitude>=0)||(!plane&&heightAmplitude>=radius)){throw new ArgumentOutOfRangeException(nameof(heightAmplitude));}
            if(cellQuads<1){throw new ArgumentOutOfRangeException(nameof(cellQuads));}
            if(maximumLevel<0||maximumLevel>PlanetCellFrame.MaximumLevel){throw new ArgumentOutOfRangeException(nameof(maximumLevel));}
            if(!LogicalScalar.TryFromFloat(radius,out this.logicalRadius)){throw new ArgumentOutOfRangeException(nameof(radius));}
            this.Radius=radius;this.HeightAmplitude=heightAmplitude;this.CellQuads=cellQuads;this.MaximumLevel=maximumLevel;this.SkirtQuads=skirtQuads;
            this.heightShift=heightShift;this.plane=plane;
        }

        /// <summary>平面の root の面(<see cref="CubeSphere"/> の +Y の面と同じ向き: X が +x、Y が +z、法線 +Y)。</summary>
        public const int PlaneFace=2;

        /// <summary>
        /// 一辺 extent(m)の正方形の平面を、球の代わりに分ける選択。root は 1 つ(<see cref="PlaneFace"/>)で、局所座標の XZ の原点が正方形の中心。
        /// 球と違い、地平線で落とさず、Cell の原点は持ち上げず、1 quad の長さは extent·2^-L/N。<see cref="Radius"/> は extent の半分(正方形に外接しない、大きさの目安)。
        /// 平面の root の縁の <see cref="PlanetCellKey.Neighbor"/> は別の面の Key を返すが、その Key は選ばれないので 2:1 の均しには影響しない。
        /// </summary>
        public static PlanetCellSelector CreatePlane(float extent,float heightAmplitude,int cellQuads,int maximumLevel,float skirtQuads){
            return new PlanetCellSelector(extent,heightAmplitude,cellQuads,maximumLevel,skirtQuads,null,true);
        }

        /// <summary>平面の選択か(球の選択なら false)。</summary>
        public bool IsPlane=>this.plane;
        /// <summary>平面の一辺(m)。球では 0。</summary>
        public float Extent=>this.plane?this.Radius*2f:0f;

        /// <summary>この階層の1 quad の弧長(面の中央の値。等角写像なので面の中でほぼ一定)。親の半分。平面では 1 quad の長さ。</summary>
        public float QuadArc(int level){
            if(this.plane){return this.Radius*2f*MathF.Pow(2f,-level)/this.CellQuads;}
            return this.Radius*(Mathf.PI*0.5f)*MathF.Pow(2f,-level)/this.CellQuads;
        }

        /// <summary>skirt の深さ。</summary>
        public float SkirtDepth(int level){
            return this.QuadArc(level)*this.SkirtQuads;
        }

        /// <summary>Cell の面の座標の範囲(s0、t0、size)。float なので細かい階層では潰れる(形には使わない)。</summary>
        public static void FaceRange(in PlanetCellKey key,out float s0,out float t0,out float size){
            size=MathF.Pow(2f,-key.Level);
            s0=key.X.Fraction(key.Level);t0=key.Y.Fraction(key.Level);
        }

        /// <summary>
        /// Cell の中心の値。原点は、高さの供給元があれば地表の高さまで持ち上げた点、無ければ半径 R の球面上の点。求めた値は覚えておく。
        /// 持ち上げる高さが有限でない、または |高さ| ≥ R のときは持ち上げない。
        /// </summary>
        public PlanetCellFrame Frame(in PlanetCellKey key){
            if(this.frames.TryGetValue(key,out PlanetCellFrame frame)){return frame;}
            if(this.plane){
                if(!LogicalScalar.TryScaleByPowerOfTwo(in this.logicalRadius,1,out LogicalScalar extent)||!PlanetCellFrame.TryCreatePlane(in key,in extent,out frame)){throw new InvalidOperationException("Cell の中心を求められません: "+key);}
                if(this.frames.Count>=FrameCacheLimit){this.frames.Clear();}
                this.frames.Add(key,frame);
                return frame;
            }
            using(FrameCreateMarker.Auto()){
            if(!PlanetCellFrame.TryCreate(in key,in this.logicalRadius,out frame)){throw new InvalidOperationException("Cell の中心を求められません: "+key);}
            }
            return this.AdoptSphereFrame(in frame);
        }
        internal bool TryGetCachedFrame(in PlanetCellKey key,out PlanetCellFrame frame)=>this.frames.TryGetValue(key,out frame);
        // 球面の純計算だけをworkerで作り、高さproviderとcacheはmain threadで確定する。
        internal PlanetCellFrame AdoptSphereFrame(in PlanetCellFrame sphere){
            var key=sphere.Key;
            if(this.frames.TryGetValue(key,out var cached))return cached;
            var frame=sphere;
            using(FrameShiftMarker.Auto()){
            if(this.heightShift!=null&&this.heightShift(in frame,out float shift)&&shift!=0f&&Mathf.Abs(shift)<this.Radius&&frame.TryWithHeightShift(shift,out PlanetCellFrame lifted)){
                frame=lifted;
            }
            }
            if(this.frames.Count>=FrameCacheLimit){this.frames.Clear();}
            this.frames.Add(key,frame);
            return frame;
        }
        private static readonly Unity.Profiling.ProfilerMarker FrameCreateMarker=new Unity.Profiling.ProfilerMarker("Omni.Terrain.Frame.LogicalCreate"),FrameShiftMarker=new Unity.Profiling.ProfilerMarker("Omni.Terrain.Frame.HeightShift");

        /// <summary>Cell の原点(地表の高さまで持ち上げた点)からの相対位置 offset の点の、カメラからの相対位置(惑星のローカル座標の向き)。</summary>
        public Vector3 FromCamera(in PlanetSelectionView view,in PlanetCellKey key,Vector3 offset){
            PlanetCellFrame frame=this.Frame(in key);
            if(!LogicalVector3.TrySubtract(frame.Origin,view.CameraLocal,out LogicalVector3 difference)||!difference.TryToFloat3(out Unity.Mathematics.float3 relative)){
                throw new InvalidOperationException("Cell とカメラの差を求められません: "+key);
            }
            return (Vector3)relative+offset;
        }

        /// <summary>
        /// Cell の解析的な bounds。中心は Cell の原点からの相対位置。粗い階層は <see cref="SampledBounds"/>、細かい階層は <see cref="FrameBounds"/>。
        /// </summary>
        public void Bounds(in PlanetCellKey key,out Vector3 offset,out float radius){
            if(!this.plane&&key.Level>=3&&this.TryLocalHeightBounds(in key,out offset,out radius))return;
            if(this.plane){
                this.PlaneBounds(in key,out offset,out radius);
                return;
            }
            if(key.Level>=FrameBoundsLevel){
                this.FrameBounds(in key,out offset,out radius);
            }else{
                this.SampledBounds(in key,out offset,out radius);
            }
        }
        private bool TryLocalHeightBounds(in PlanetCellKey key,out Vector3 offset,out float radius){
            offset=default;radius=0;if(this.HeightRange==null)return false;var frame=this.Frame(in key);
            if(!this.HeightRange(in frame,out double low,out double high)||!PlanetHeightBounds.Valid(low,high)||low< -this.Radius*.5||high>this.Radius*.5)return false;
            double skirt=this.SkirtDepth(key.Level),center=(low+high-skirt)*.5-frame.HeightShift,angle=PlanetHeightBounds.AngularRadius(key.Level),outer=this.Radius+high;
            double extent=outer*angle+(high-low+skirt)*.5+outer*(1-Math.Cos(angle));
            // 相対位置のfloat丸めと方向の正規化誤差も含める。
            extent+=1e-4+(Math.Abs(center)+extent)*1e-6;offset=frame.ApproximateOrigin.normalized*(float)center;radius=(float)extent;
            return float.IsFinite(radius)&&radius>=0;
        }

        /// <summary>
        /// 平面の Cell の bounds。Cell の原点(平面上の中心)から、高さの幅(−skirt〜+振幅)の中間を中心にして、一辺 size の正方形と高さの幅を囲む球。
        /// </summary>
        public void PlaneBounds(in PlanetCellKey key,out Vector3 offset,out float radius){
            float size=this.Radius*2f*MathF.Pow(2f,-key.Level);
            float skirt=this.SkirtDepth(key.Level);
            offset=new Vector3(0,0.5f*(this.HeightAmplitude-skirt),0);
            float half=size*0.5f;float height=0.5f*(this.HeightAmplitude+skirt);
            radius=Mathf.Sqrt(2f*half*half+height*height);
        }

        /// <summary>
        /// 面の座標(float)の角・辺の中点・中心を、半径 R−Hmax−skirt と R+Hmax の両方で囲み、標本点の間で球面が外へふくらむ分(sagitta)を足す。
        /// 粗い階層用(Cell が大きいので、惑星のローカル座標の float で原点との差を取っても誤差は Cell より十分小さい)。
        /// </summary>
        public void SampledBounds(in PlanetCellKey key,out Vector3 offset,out float radius){
            FaceRange(in key,out float s0,out float t0,out float size);
            Vector3 middle=CubeSphere.Direction(key.Face,s0+size*0.5f,t0+size*0.5f);
            float inner=this.Radius-this.HeightAmplitude-this.SkirtDepth(key.Level);
            float outer=this.Radius+this.HeightAmplitude;
            Vector3 center=middle*(0.5f*(inner+outer));
            float farthest=0;float widest=0;
            for(int j=0;j<=2;j++){
                for(int i=0;i<=2;i++){
                    Vector3 direction=CubeSphere.Direction(key.Face,s0+size*0.5f*i,t0+size*0.5f*j);
                    farthest=Mathf.Max(farthest,Mathf.Max((direction*inner-center).magnitude,(direction*outer-center).magnitude));
                    widest=Mathf.Max(widest,Vector3.Angle(middle,direction)*Mathf.Deg2Rad);
                }
            }
            // 標本点(半角 widest/2 の間隔)の間の球面のふくらみ。
            float sagitta=outer*(1f-Mathf.Cos(Mathf.Min(widest,Mathf.PI*0.5f)*0.5f));
            radius=farthest+sagitta;
            offset=center-this.Frame(in key).ApproximateOrigin;
        }

        /// <summary>
        /// 中心を Cell の原点の方向に置き、半径を角度の幅から保守的に見積もる。細かい階層用。
        /// 等角写像では、Cell の中心から角・辺の中点までの角度は面の角度の幅 (π/2)·2^-L の最大 0.816 倍(面の角の Cell。
        /// 面の中央では √2/2 倍)なので、0.85 倍で見込む。
        /// </summary>
        public void FrameBounds(in PlanetCellKey key,out Vector3 offset,out float radius){
            PlanetCellFrame frame=this.Frame(in key);
            Vector3 direction=frame.ApproximateOrigin.normalized;
            float inner=this.Radius-this.HeightAmplitude-this.SkirtDepth(key.Level);
            float outer=this.Radius+this.HeightAmplitude;
            // 中心の半径 (inner+outer)/2 = R−skirt/2 と、原点(半径 R+HeightShift の点)との差だけを足す。
            offset=direction*(-0.5f*this.SkirtDepth(key.Level)-frame.HeightShift);
            float angle=Mathf.PI*0.5f*MathF.Pow(2f,-key.Level)*0.85f;
            radius=outer*angle+0.5f*(outer-inner)+outer*(1f-Mathf.Cos(angle));
        }

        /// <summary>
        /// 描く Cell を output に入れる。refined には今回細分化した Cell が入る(次の frame の previouslyRefined に渡す)。
        /// </summary>
        public void Select(in PlanetSelectionView view,IPlanetCellResidency residency,ISet<PlanetCellKey> previouslyRefined,List<PlanetCellKey> output,ISet<PlanetCellKey> refined){
            if(residency==null){throw new ArgumentNullException(nameof(residency));}
            if(output==null){throw new ArgumentNullException(nameof(output));}
            if(refined==null){throw new ArgumentNullException(nameof(refined));}
            output.Clear();refined.Clear();this.selected.Clear();this.queue.Clear();this.LastBudgetLimitedRefinements=0;
            double cameraX=0,cameraY=0,cameraZ=0;
            this.cameraDoubleValid=view.CameraLocal.X.TryToDouble(out cameraX)&&view.CameraLocal.Y.TryToDouble(out cameraY)&&view.CameraLocal.Z.TryToDouble(out cameraZ);
            if(this.cameraDoubleValid){this.cameraDouble=new Unity.Mathematics.double3(cameraX,cameraY,cameraZ);}
            if(this.originDoubles.Count>=FrameCacheLimit){this.originDoubles.Clear();}
            this.PrepareContactRegions(in view);
            if(this.plane){
                this.Consider(PlanetCellKey.Root(PlaneFace),in view,residency,previouslyRefined);
            }else{
                for(int face=0;face<CubeSphere.FaceCount;face++){this.Consider(PlanetCellKey.Root(face),in view,residency,previouslyRefined);}
            }
            // 細分化は、画面の誤差の大きい Cell から順に行う（最良優先）。上限（MaximumSelectedCells）に達したら、残りは粗いまま描く。
            // 深さ優先で細分化すると、先に訪れた枝が上限を使い切り、後の枝は誤差の大きさによらず粗いまま残った（俯瞰の平らな粗い面）。
            // 接地の領域の Cell は誤差が無限大の扱いで最初に処理し、上限の対象外にする（精度の約束のため）。
            while(this.queue.Count>0){
                Candidate candidate=this.PopQueue();
                PlanetCellKey key=candidate.Key;
                // 子が揃うまでは自分を描いて子を要求する（親は子が揃うまで描き続ける）。
                if(candidate.Contact){
                    if(this.TryRefine(in key,residency,float.MaxValue*0.5f)){
                        refined.Add(key);
                        for(int child=0;child<4;child++){this.Consider(key.Child(child),in view,residency,previouslyRefined);}
                    }else{
                        this.selected.Add(key);
                    }
                    continue;
                }
                bool withinBudget=this.WithinSelectionBudget();
                if(withinBudget&&this.TryRefine(in key,residency,candidate.Priority)){
                    refined.Add(key);
                    for(int child=0;child<4;child++){this.Consider(key.Child(child),in view,residency,previouslyRefined);}
                }else{
                    if(!withinBudget)this.LastBudgetLimitedRefinements++;
                    this.selected.Add(key);
                }
            }
            this.Balance(in view,residency,refined);
            output.AddRange(this.selected);
        }

        // 細分化を待つ Cell（優先度は画面の誤差。接地の領域は最大）。
        private readonly struct Candidate{
            public readonly PlanetCellKey Key;
            public readonly float Priority;
            public readonly bool Contact;
            public Candidate(in PlanetCellKey key,float priority,bool contact){this.Key=key;this.Priority=priority;this.Contact=contact;}
        }

        // 優先度の高い順（同じなら浅い階層、面、格子番号の順。入力が同じなら選択も同じになる）。
        private static bool Before(in Candidate a,in Candidate b){
            if(a.Priority!=b.Priority){return a.Priority>b.Priority;}
            if(a.Key.Level!=b.Key.Level){return a.Key.Level<b.Key.Level;}
            if(a.Key.Face!=b.Key.Face){return a.Key.Face<b.Key.Face;}
            if(a.Key.X.High!=b.Key.X.High){return a.Key.X.High<b.Key.X.High;}
            if(a.Key.X.Low!=b.Key.X.Low){return a.Key.X.Low<b.Key.X.Low;}
            if(a.Key.Y.High!=b.Key.Y.High){return a.Key.Y.High<b.Key.Y.High;}
            return a.Key.Y.Low<b.Key.Y.Low;
        }

        private void PushQueue(in Candidate candidate){
            this.queue.Add(candidate);
            int i=this.queue.Count-1;
            while(i>0){
                int parent=(i-1)>>1;
                if(!Before(this.queue[i],this.queue[parent])){break;}
                (this.queue[i],this.queue[parent])=(this.queue[parent],this.queue[i]);
                i=parent;
            }
        }

        private Candidate PopQueue(){
            Candidate top=this.queue[0];
            int last=this.queue.Count-1;
            this.queue[0]=this.queue[last];
            this.queue.RemoveAt(last);
            int i=0;
            while(true){
                int left=2*i+1,right=left+1,best=i;
                if(left<last&&Before(this.queue[left],this.queue[best])){best=left;}
                if(right<last&&Before(this.queue[right],this.queue[best])){best=right;}
                if(best==i){break;}
                (this.queue[i],this.queue[best])=(this.queue[best],this.queue[i]);
                i=best;
            }
            return top;
        }

        // Cell を、描く（selected）か、細分化の待ち（queue）か、視錐台の外（捨てる）に振り分ける。
        private void Consider(in PlanetCellKey key,in PlanetSelectionView view,IPlanetCellResidency residency,ISet<PlanetCellKey> previouslyRefined){
            if(!residency.IsReady(in key)){
                // root だけがここへ来る(子は親が「4つとも生成済み」を確かめてから渡す)。
                residency.Request(in key,float.MaxValue);
                return;
            }
            this.CellBounds(in view,in key,residency,out Vector3 center,out float radius);
            if(this.IsCulled(in view,center,radius)){return;}
            residency.Touch(in key);
            int contact=this.ContactLevel(center,radius);
            if(contact>=0){
                // 接地の領域: ちょうど領域の階層まで細かくし、それより細かくしない。
                if(key.Level<contact){this.PushQueue(new Candidate(in key,float.MaxValue,true));}else{this.selected.Add(key);}
                return;
            }
            float error=this.ScreenError(in view,in key,center,radius);
            bool wasRefined=previouslyRefined!=null&&previouslyRefined.Contains(key);
            float target=this.ResolveTargetPixels(error,key.Level);
            float threshold=target*(1f+this.Hysteresis);
            if(wasRefined){threshold=target*(1f-this.Hysteresis);}
            if(key.Level<this.MaximumLevel&&error>threshold){this.PushQueue(new Candidate(in key,error,false));}else{this.selected.Add(key);}
        }

        // この Cell を 4 つの子へ替えても、選ぶ Cell の数が上限に収まるか（選択済み + 待ちの Cell + 子 4 つ。待ちから取り出した後に呼ぶ）。
        private bool WithinSelectionBudget(){
            return this.MaximumSelectedCells<=0||this.selected.Count+this.queue.Count+4<=this.MaximumSelectedCells;
        }

        private bool WithinBalanceBudget(){
            return this.MaximumSelectedCells<=0||this.selected.Count+3<=this.MaximumSelectedCells+this.MaximumSelectedCells/4;
        }

        // 子4つがすべて生成済みなら true。足りない子は生成を要求する。
        private bool TryRefine(in PlanetCellKey key,IPlanetCellResidency residency,float priority){
            bool ready=true;
            for(int child=0;child<4;child++){
                PlanetCellKey childKey=key.Child(child);
                residency.Touch(in childKey);
                if(!residency.IsReady(in childKey)){
                    residency.Request(in childKey,priority);
                    ready=false;
                }
            }
            return ready;
        }

        // 隣の同じ階層の Cell が今回細分化され、その子がさらに細分化されていれば、隣は2段以上細かい。
        private void Balance(in PlanetSelectionView view,IPlanetCellResidency residency,ISet<PlanetCellKey> refined){
            for(int iteration=0;iteration<BalanceIterations;iteration++){
                this.scratch.Clear();
                foreach(PlanetCellKey key in this.selected){
                    if(key.Level>=this.MaximumLevel){continue;}
                    for(int direction=0;direction<PlanetCellKey.DirectionCount;direction++){
                        PlanetCellKey neighbor=key.Neighbor(direction);
                        if(refined.Contains(neighbor)&&HasRefinedChild(in neighbor,refined)){
                            this.scratch.Add(key);
                            break;
                        }
                    }
                }
                bool changed=false;
                foreach(PlanetCellKey key in this.scratch){
                    this.CellBounds(in view,in key,residency,out Vector3 center,out float radius);
                    // 接地の領域の Cell は、領域の階層より細かくしない。
                    int contact=this.ContactLevel(center,radius);
                    if(contact>=0&&key.Level>=contact){continue;}
                    float error=this.ScreenError(in view,in key,center,radius);
                    // 隣との階層差を縮める細分化は、上限の 1.25 倍まで許す（細分化の本体は上限を守り、バランスの分だけ余裕を持たせる）。
                    if(!this.WithinBalanceBudget()||!this.TryRefine(in key,residency,error)){continue;}
                    this.selected.Remove(key);refined.Add(key);changed=true;
                    for(int child=0;child<4;child++){
                        PlanetCellKey childKey=key.Child(child);
                        this.CellBounds(in view,in childKey,residency,out Vector3 childCenter,out float childRadius);
                        if(this.IsCulled(in view,childCenter,childRadius)){continue;}
                        residency.Touch(in childKey);
                        this.selected.Add(childKey);
                    }
                }
                if(!changed){return;}
            }
        }

        // 接地の領域の点の、カメラからの相対位置(Logical で差を取ってから float)。
        private void PrepareContactRegions(in PlanetSelectionView view){
            this.regionFromCamera.Clear();
            if(this.ContactRegions==null){return;}
            for(int r=0;r<this.ContactRegions.Count;r++){
                PlanetContactRegion region=this.ContactRegions[r];
                Vector3 relative=new Vector3(float.NaN,float.NaN,float.NaN);
                if(LogicalVector3.TrySubtract(in region.Point,view.CameraLocal,out LogicalVector3 difference)&&difference.TryToFloat3(out Unity.Mathematics.float3 value)){relative=value;}
                this.regionFromCamera.Add(relative);
            }
        }

        /// <summary>bounds(中心はカメラからの相対位置)が接地の領域に掛かれば、その領域の階層(複数なら最も細かいもの)。掛からなければ −1。</summary>
        private int ContactLevel(Vector3 center,float radius){
            int level=-1;
            if(this.ContactRegions==null){return level;}
            for(int r=0;r<this.regionFromCamera.Count&&r<this.ContactRegions.Count;r++){
                Vector3 point=this.regionFromCamera[r];
                if(float.IsNaN(point.x)){continue;}
                float reach=radius+this.ContactRegions[r].Radius;
                if((center-point).sqrMagnitude<=reach*reach){level=Mathf.Max(level,this.ContactRegions[r].Level);}
            }
            return level;
        }

        // bounds の中心のカメラからの相対位置と半径。
        private void CellBounds(in PlanetSelectionView view,in PlanetCellKey key,IPlanetCellResidency residency,out Vector3 center,out float radius){
            if(!residency.TryGetBounds(in key,out Vector3 offset,out radius)){this.Bounds(in key,out offset,out radius);}
            center=this.FromCameraFast(in view,in key,offset);
        }

        /// <summary>予測選択へ、生成に実際に使ったCell原点を同期する。boundsと原点の基準がずれないよう差分cacheも失効する。</summary>
        public void SetResidentFrame(in PlanetCellFrame frame){
            if(this.frames.TryGetValue(frame.Key,out var existing)&&existing.Origin.Equals(frame.Origin)&&existing.HeightShift==frame.HeightShift)return;
            if(this.frames.Count>=FrameCacheLimit){this.frames.Clear();this.originDoubles.Clear();}
            this.frames[frame.Key]=frame;this.originDoubles.Remove(frame.Key);
        }

        /// <summary>Cell の原点のカメラからの相対位置(<see cref="Select"/> を呼んだ後の同じ frame で、速い経路で求める。geomorph の寄せる割合の計算用)。</summary>
        public Vector3 OriginFromCamera(in PlanetSelectionView view,in PlanetCellKey key){
            return this.FromCameraFast(in view,in key,Vector3.zero);
        }

        // FromCamera と同じ値を、Cell の原点の double を使って速く求める(階層が細かすぎる、または double にできないときは FromCamera)。
        private Vector3 FromCameraFast(in PlanetSelectionView view,in PlanetCellKey key,Vector3 offset){
            if(this.cameraDoubleValid&&key.Level<=FastLevelLimit){
                if(!this.originDoubles.TryGetValue(key,out Unity.Mathematics.double3 origin)){
                    PlanetCellFrame frame=this.Frame(in key);
                    if(!frame.Origin.X.TryToDouble(out double x)||!frame.Origin.Y.TryToDouble(out double y)||!frame.Origin.Z.TryToDouble(out double z)){return this.FromCamera(in view,in key,offset);}
                    origin=new Unity.Mathematics.double3(x,y,z);
                    this.originDoubles.Add(key,origin);
                }
                Unity.Mathematics.double3 difference=origin-this.cameraDouble;
                return new Vector3((float)difference.x+offset.x,(float)difference.y+offset.y,(float)difference.z+offset.z);
            }
            return this.FromCamera(in view,in key,offset);
        }

        private static bool HasRefinedChild(in PlanetCellKey key,ISet<PlanetCellKey> refined){
            for(int child=0;child<4;child++){
                if(refined.Contains(key.Child(child))){return true;}
            }
            return false;
        }

        /// <summary>
        /// 画面上の誤差(px)。<see cref="ErrorMetric"/> が <see cref="PlanetErrorMetric.QuadSize"/> なら quad の一辺、
        /// <see cref="PlanetErrorMetric.ProjectedArea"/> なら、一辺に sqrt(視線と地面のなす角の正弦)を掛けた値(斜めに見る地面の奥行き方向の縮みを、半分だけ見込む)。
        /// </summary>
        public float ScreenError(in PlanetSelectionView view,in PlanetCellKey key,Vector3 center,float radius){
            if(this.ErrorMetric==PlanetErrorMetric.QuadSize){return this.ScreenError(in view,key.Level,center,radius,null);}
            Vector3 up=this.plane?Vector3.up:this.Frame(in key).ApproximateOrigin.normalized;
            return this.ScreenError(in view,key.Level,center,radius,up);
        }

        /// <summary>
        /// 同じ地表点を共有するCellのmorph用の誤差。surfaceNormalはその点の単位球面法線。
        /// E2でも親Cell中心の法線を使わず、同じ点・同じ階層なら同じ誤差になる。
        /// </summary>
        public float PointScreenError(in PlanetSelectionView view,int level,Vector3 center,Vector3 surfaceNormal){
            Vector3? up=this.ErrorMetric==PlanetErrorMetric.ProjectedArea?surfaceNormal:(Vector3?)null;
            return this.ScreenError(in view,level,center,0f,up);
        }

        /// <summary>画面上の quad の大きさ(px)。center はカメラからの相対位置。</summary>
        public float ScreenError(in PlanetSelectionView view,int level,Vector3 center,float radius){
            return this.ScreenError(in view,level,center,radius,null);
        }

        // up が null でなければ、視線と地面のなす角の正弦で誤差を縮める(<see cref="PlanetErrorMetric.ProjectedArea"/>)。写像(Display)と正射影では縮めない。
        private float ScreenError(in PlanetSelectionView view,int level,Vector3 center,float radius,Vector3? up){
            float arc=this.QuadArc(level);
            if(view.Orthographic){return arc*view.MaximumScale*view.ProjectionScale;}
            // 圧縮した空間を別のカメラ（俯瞰）から見るときは、写像後の距離と大きさで求める（実距離では、画面での大きさが合わない）。
            if(view.Display!=null&&view.Display.TryMap(center,radius,out Vector3 fromViewer,out float displayScale,out float displayCullRadius,out float displayErrorRadius)){
                float displayDistance=Mathf.Max(view.Display.NearPlane,fromViewer.magnitude-displayErrorRadius);
                return global::Omni.VirtualObject.VirtualObjectSelector.LinearScreenSize(arc*displayScale,displayDistance,view.ProjectionScale);
            }
            float distance=Mathf.Max(view.NearPlane,center.magnitude*view.MaximumScale-radius*view.MaximumScale);
            // VO の選択（VirtualObjectSelector）と同じ尺度の式を使う（画面上の大きさ = 長さ × 射影の倍率 ÷ 距離）
            float error=global::Omni.VirtualObject.VirtualObjectSelector.LinearScreenSize(arc*view.MaximumScale,distance,view.ProjectionScale);
            if(up.HasValue){
                // 地面から視線までの高さ ÷ 近い側の距離 = 視線と地面のなす角の正弦(平らな地面)。下限で、地平線近くの無限の細分化を止める。
                float sine=Mathf.Abs(Vector3.Dot(center,up.Value))*view.MaximumScale/distance;
                error*=Mathf.Sqrt(Mathf.Clamp(sine,this.MinimumGrazingSine,1f));
            }
            return error;
        }

        /// <summary>視錐台の外、または惑星の地平線の向こうにあるか。center はカメラからの相対位置。</summary>
        public bool IsCulled(in PlanetSelectionView view,Vector3 center,float radius){
            // 圧縮した空間を別のカメラ（俯瞰）から見るときは、写像後の bounds を、そのカメラの視錐台と比べる（従来は全面を通していた）。
            if(view.Display!=null&&view.Display.TryMap(center,radius,out Vector3 fromViewer,out float displayScale,out float displayRadius,out float displayErrorRadius)){
                Plane[] viewerPlanes=view.Display.ViewerPlanes;
                for(int i=0;viewerPlanes!=null&&i<viewerPlanes.Length;i++){
                    if(viewerPlanes[i].GetDistanceToPoint(fromViewer)< -displayRadius){return true;}
                }
            }
            if(view.CullPlanes!=null){
                Vector3 cullCenter=view.CameraCull+view.LocalToCull.MultiplyVector(center);
                float cullRadius=radius*view.MaximumScale;
                for(int i=0;i<view.CullPlanes.Length;i++){
                    if(view.CullPlanes[i].GetDistanceToPoint(cullCenter)< -cullRadius){return true;}
                }
            }
            // 地平線の判定は、見ているカメラの論理 eye の高さで行う。圧縮した空間を別のカメラ（俯瞰）が見るときは、その eye は論理上の別の点で、
            // 俯瞰に写っている Cell（描画空間の視錐台の中）を地平線の向こうとして落としてしまう（月の縁がぎざぎざに欠けた）ので、写像があるときは使わない。
            if(view.HorizonCulling&&!view.Orthographic&&!this.plane&&view.Display==null){
                // 遮る球は R−Hmax、地形の一番外は R+Hmax。カメラから見える最も遠い点までの距離を超える bounds は見えない。
                // d−Ro はカメラの高さ(Logical で求めた値)から作り、d と Ro が近いときの桁落ちを避ける。
                float occluder=this.Radius-this.HeightAmplitude;
                float outer=this.Radius+this.HeightAmplitude;
                float aboveOccluder=view.CameraAltitude+this.HeightAmplitude;
                if(aboveOccluder>0&&!float.IsInfinity(aboveOccluder)){
                    float toHorizon=Mathf.Sqrt(aboveOccluder*(aboveOccluder+2f*occluder));
                    float beyond=Mathf.Sqrt((outer-occluder)*(outer+occluder));
                    if(center.magnitude-radius>toHorizon+beyond){return true;}
                }
            }
            return false;
        }
    }
}
