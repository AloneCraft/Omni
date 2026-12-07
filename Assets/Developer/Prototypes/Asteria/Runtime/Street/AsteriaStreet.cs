using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using Omni.VirtualObject;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// 夜の通り（計画書 DevelopmentDocs/Plans/AsteriaNightStreet.md「決定案」と「E4 の設計」）。1 本の通りを 1 つの Virtual Object として、画素の大きさで段を選ぶ
    /// （段 0: 床・建物の箱・床の導線、段 1: 外装のトリムシート・壁の配管とダクト・構造柱とアーチ・配管橋、段 2: キャットウォーク・壁の機械・軌道・床の印。段 3（動くもの・目の窓）は次の弾）。
    /// 段は層の積み増しで、層は参照の数で登録する（<see cref="AsteriaStreetLayers"/>。新しい段を登録してから古い段を外しても、共有の層は外れない）。
    /// 置き場は通りの枠（<see cref="AsteriaStreetFrame"/>。名所の塔の Site の子の原点 O）で、メッシュは Site の子の GameObject（実行時に作り、Scene には保存しない）。
    /// 線光源は配置（<see cref="AsteriaStreetLayout"/>）の発光の線と同じ値から作り、段に依らず置いている間ずっと渡す（光は段で切り替えない。計画書 E4 の設計の 3）。
    /// 既定では置かない。<see cref="Show"/> で置く（段 0 はその場で作り、最初のフレームから描く）。材質は AsteriaStructure の Kind 3・y = 6（床と壁の 2 つ）。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaStreet:MonoBehaviour,IRadialBatchMaterialDependencyProvider,IAsteriaStreetLayerHost,IAsteriaStreetLayerSource{
        /// <summary>段の選択の尺度（m。都市の区画と同じ。通りの長さに依らない）と、段 1・2 へ上がる画素の大きさ、ヒステリシス。</summary>
        public const float SelectionSize=2000f;
        public static readonly double[] EnterPixels={1000,4000};
        public const double Hysteresis=1.25;
        /// <summary>次の段の入口の何倍で先に作り始めるか（表示はしない）と、何倍を下回ったら作った層を手放すか。</summary>
        public const double PrefetchFactor=0.5,ReleaseFactor=0.35;
        /// <summary>Prepare の 1 フレームの予算（ミリ秒。通り全体で 1 つ）と、外した層のメッシュを破棄するまでのフレーム数（解除と同じフレームに破棄しない）。</summary>
        public const double PrepareMilliseconds=3;
        public const int DiscardDelayFrames=30;

        [SerializeField]private AsteriaShading m_Shading;
        [SerializeField]private Material m_FloorMaterial;
        [SerializeField]private Material m_WallMaterial;
        [SerializeField]private AsteriaStreetActorAssets m_ActorAssets;
        [SerializeField]private Quaternion m_AndroidFacingCorrection=Quaternion.identity;
        [SerializeField]private Quaternion m_MechFacingCorrection=Quaternion.identity;
        [SerializeField]private bool m_FacingValidated;
        [SerializeField]private bool m_ActorsEnabled;

        private sealed class Owner{public GameObject Object;public MeshRenderer Renderer;public RadialBatchInstanceHandle Handle;}

        private static readonly int LayerCount=Enum.GetValues(typeof(AsteriaStreetLayer)).Length;
        private readonly AsteriaStreetLayerBuild[] builds=new AsteriaStreetLayerBuild[LayerCount];
        private readonly List<Owner>[] owners=new List<Owner>[LayerCount];
        private readonly int[] hiddenFrame=new int[LayerCount];
        private readonly List<AsteriaLineLight> lights=new();
        // 各光源の端点の通りの局所座標（精度の検査 street:debug:5・6 の真値。メッシュの頂点と同じ float の値）
        private readonly List<(Vector3 A,Vector3 B)> localLights=new();
        private readonly Dictionary<AsteriaLineLightKind,float> kindRange=new();
        private static readonly int ProbeAId=Shader.PropertyToID("_AsteriaStreetProbeA");
        private static readonly int ProbeBId=Shader.PropertyToID("_AsteriaStreetProbeB");
        private readonly AsteriaStreetSsr ssr=new();
        private readonly AsteriaStreetDepthGate gate=new();
        private readonly AsteriaStreetBudget budget=new(PrepareMilliseconds);
        private readonly AsteriaStreetActorCollection actorCollection=new();
        [NonSerialized]private bool actorCollectionConfigured;
        [NonSerialized]private bool diagnosticFacingConfigured,diagnosticActorsEnabled,resumeShownOnEnable;
        [NonSerialized]private Quaternion diagnosticAndroidCorrection,diagnosticMechCorrection;
        private AsteriaStreetLayout layout;
        private AsteriaStreetLayers layers;
        private AsteriaStreetTier[] tiers;
        private VirtualObjectController controller;
        private AsteriaStreetFrame frame;
        private Transform site;
        private bool shown;
        private bool discardPending;
        private int hiddenAtFrame;

        // ─────────────── 床の画素の印（画面空間の反射。E2） ───────────────
        /// <summary>
        /// 床の画素の印（Stencil の bit。AsteriaStructure の ForwardLit が材質ごとの _AsteriaStencilRef・_AsteriaStencilWriteMask で書く）。
        /// 床の材質が bit を立て（Ref = bit）、壁の材質（建物・外装・設備・導線の発光の帯。床の上に貼る物を含む）が同じ bit を消す（Ref = 0、WriteMask = bit）。
        /// 描画の順序によらず、最前面の不透明が床・壁の材質で、床なら bit が立ったまま残る（深度は 3 cm の差を距離に依らず分けられないので、画面空間の反射はこの印で床の画素を決める）。
        /// </summary>
        public const int FloorStencilBit=1;
        public const string StencilRefProperty="_AsteriaStencilRef",StencilWriteMaskProperty="_AsteriaStencilWriteMask";

        /// <summary>床と壁の材質へ、床の画素の印（<see cref="FloorStencilBit"/>）を書く設定を入れる（AsteriaSceneBuilder が材質の資産へ適用する。値の正本はここ）。</summary>
        public static void ConfigureFloorStencil(Material floor,Material wall){
            floor.SetFloat(StencilRefProperty,FloorStencilBit);floor.SetFloat(StencilWriteMaskProperty,FloorStencilBit);
            wall.SetFloat(StencilRefProperty,0f);wall.SetFloat(StencilWriteMaskProperty,FloorStencilBit);
        }

        /// <summary>床と壁の材質が、床の画素の印を書く設定か（古い材質の資産は印を書かない。その場合 SSR はパスを足さず、forward が鏡面を足す）。</summary>
        public static bool MarksFloorStencil(Material floor,Material wall){
            if(floor==null||wall==null||!floor.HasProperty(StencilRefProperty)||!floor.HasProperty(StencilWriteMaskProperty)||!wall.HasProperty(StencilRefProperty)||!wall.HasProperty(StencilWriteMaskProperty)){return false;}
            int floorRef=(int)floor.GetFloat(StencilRefProperty),floorMask=(int)floor.GetFloat(StencilWriteMaskProperty);
            int wallRef=(int)wall.GetFloat(StencilRefProperty),wallMask=(int)wall.GetFloat(StencilWriteMaskProperty);
            return (floorMask&FloorStencilBit)!=0&&(floorRef&FloorStencilBit)!=0&&(wallMask&FloorStencilBit)!=0&&(wallRef&FloorStencilBit)==0;
        }

        // ─────────────── 状態 ───────────────
        public bool Shown=>this.shown;
        /// <summary>通りの原点（局所座標 0）の天体座標（m）と向き。置いたあと。</summary>
        public double CenterX=>this.frame.OriginX;
        public double CenterY=>this.frame.OriginY;
        public double CenterZ=>this.frame.OriginZ;
        public Quaternion Rotation=>this.frame.Rotation;
        public AsteriaStreetFrame Frame=>this.frame;
        /// <summary>置いた原点 O の、名所の塔の Site の局所での高さ（m）と北への距離（m）。</summary>
        public double OriginSiteY=>this.frame.SiteY;
        public double OriginSiteZ=>this.frame.SiteZ;
        public int LightCount=>this.lights.Count;
        public AsteriaStreetLayout Layout=>this.layout;
        /// <summary>床の画面空間の反射（実験 E2。既定は無効）。</summary>
        public AsteriaStreetSsr Ssr=>this.ssr;
        /// <summary>線光源の深度の門（隠れる fragment の線光源のループを飛ばす。既定は有効）。</summary>
        public AsteriaStreetDepthGate DepthGate=>this.gate;
        /// <summary>段の強制（−1 = 画素で選ぶ、0〜2 = その段）。street:tier。</summary>
        public int ForcedTier{get;set;}=-1;
        /// <summary>次の段の先読み（既定は有効）。street:prefetch。</summary>
        public bool Prefetch{get;set;}=true;
        /// <summary>直近の Tick の画素・距離（m、外接直方体まで）・段・望まれた段・遷移の回数。</summary>
        public double Pixels{get;private set;}
        public double Distance{get;private set;}
        public int Tier=>this.controller?.Level??0;
        public int DesiredTier=>this.controller?.DesiredLevel??0;
        public int Transitions=>this.controller?.Transitions??0;
        public string LastFailure=>this.controller?.LastFailure?.Message??"none";
        /// <summary>Prepare に使った時間（ミリ秒）: 直近のフレームと、置いてからの 1 フレームの最長。段 0 を作った時間。</summary>
        public double LastPrepareMilliseconds{get;private set;}
        public double MaxPrepareMilliseconds{get;private set;}
        public double Tier0BuildMilliseconds{get;private set;}
        /// <summary>段の切り替え（層の Show）の時間の内訳（ミリ秒。直近のフレームと最長）: GameObject の作成と BRG への登録。</summary>
        public double LastShowCreateMilliseconds{get;private set;}
        public double LastShowRegisterMilliseconds{get;private set;}
        public double MaxShowMilliseconds{get;private set;}
        private double showCreateMilliseconds,showRegisterMilliseconds,hideMilliseconds,discardMilliseconds;
        /// <summary>層を外す（BRG から解除）・手放す（破棄）時間（ミリ秒。置いてからの 1 フレームの最長）。</summary>
        public double MaxHideMilliseconds{get;private set;}
        public double MaxDiscardMilliseconds{get;private set;}
        /// <summary>直近のフレームで登録・解除した Renderer の数と、置いてからの最大。</summary>
        public int LastRegistered{get;private set;}
        public int MaxRegistered{get;private set;}
        private int registeredThisFrame;
        /// <summary>描いている段の三角形の数。</summary>
        public int TriangleCount=>this.controller?.ShownTriangleCount??0;
        /// <summary>段 k（0〜2）の三角形の数（作り終えていない層は作った分だけ）。</summary>
        public int TierTriangles(int tier)=>this.tiers!=null&&tier>=0&&tier<this.tiers.Length?this.tiers[tier].TriangleCount:0;
        public long ResidentBytes{get{long sum=0;foreach(AsteriaStreetLayerBuild b in this.builds){if(b!=null){sum+=b.Bytes;}}return sum;}}
        /// <summary>層の作成の状態（診断・試験）。</summary>
        public AsteriaStreetLayerBuild Build(AsteriaStreetLayer layer)=>this.builds[(int)layer];
        public AsteriaStreetLayers Layers=>this.layers;
        public AsteriaStreetActorAssets ActorAssets=>this.m_ActorAssets;
        public bool ActorFacingValidated=>this.m_FacingValidated;
        public bool ActorsEnabled=>this.m_ActorsEnabled;
        /// <summary>Automationから確認済みIDの Idle/WalkInPlace を切り替えます。</summary>
        public bool PlayActor(string id,AsteriaStreetActorMotion motion)=>this.actorCollection.Play(id,motion);
        /// <summary>保存済み設定と診断overrideを区別して、Graph/finite/raw状態を返します。</summary>
        public string DescribeActors()=>FormattableString.Invariant($"facingValidated={this.m_FacingValidated} enabled={this.m_ActorsEnabled} diagnosticFacing={this.diagnosticFacingConfigured} diagnosticEnabled={this.diagnosticActorsEnabled}\n")+this.actorCollection.Describe();

        /// <summary>実PBRで前後確認済みの補正だけを保存します。AsteriaSceneBuilderがStreetへ配線します。</summary>
        public void ConfigureValidatedActors(AsteriaStreetActorAssets assets,Quaternion androidCorrection,Quaternion mechCorrection,bool enabled){
            ValidateActorFacing(assets,androidCorrection,mechCorrection);
            this.SetActorAssets(assets);
            this.m_AndroidFacingCorrection=androidCorrection;
            this.m_MechFacingCorrection=mechCorrection;
            this.m_FacingValidated=true;
            this.m_ActorsEnabled=enabled;
            if(enabled&&this.shown&&this.isActiveAndEnabled){this.ShowActors();}
        }

        /// <summary>未確認の方向を試す診断専用設定です。保存済み補正や検証済みフラグへ昇格しません。</summary>
        public void ConfigureActors(AsteriaStreetActorAssets assets,Quaternion androidCorrection,Quaternion mechCorrection){
            if(assets!=this.m_ActorAssets){throw new ArgumentException("診断にはStreetへ接続済みのactor SOを使います。");}
            ValidateActorFacing(assets,androidCorrection,mechCorrection);
            this.actorCollection.DestroyAll();this.actorCollectionConfigured=false;
            this.diagnosticAndroidCorrection=androidCorrection;
            this.diagnosticMechCorrection=mechCorrection;
            this.diagnosticFacingConfigured=true;this.diagnosticActorsEnabled=false;
        }

        /// <summary>SO参照を接続します。資産交換時には過去のFacing検証と診断設定を引き継ぎません。</summary>
        public void SetActorAssets(AsteriaStreetActorAssets assets){
            this.actorCollection.DestroyAll();this.actorCollectionConfigured=false;
            this.m_ActorAssets=assets;this.m_FacingValidated=false;this.m_ActorsEnabled=false;
            this.diagnosticFacingConfigured=false;this.diagnosticActorsEnabled=false;
        }

        /// <summary>保存済み確認値、または明示diagnostic configureに限り14体を表示します。</summary>
        public void ShowActors(){
            if(!this.shown||!this.isActiveAndEnabled){throw new InvalidOperationException("有効なStreetでstreet:onを先に実行してください。");}
            if(!this.m_FacingValidated&&!this.diagnosticFacingConfigured){throw new InvalidOperationException("Facing未確認です。診断時だけstreet:actors:configure:<androidYawDeg>:<mechYawDeg>を先に実行してください。");}
            if(!this.actorCollectionConfigured){
                Quaternion android=this.diagnosticFacingConfigured?this.diagnosticAndroidCorrection:this.m_AndroidFacingCorrection;
                Quaternion mech=this.diagnosticFacingConfigured?this.diagnosticMechCorrection:this.m_MechFacingCorrection;
                ValidateActorFacing(this.m_ActorAssets,android,mech);
                this.actorCollection.Configure(this.m_ActorAssets,LogicalFacing(android),LogicalFacing(mech),true);
                this.actorCollectionConfigured=true;
            }
            this.actorCollection.Show(this.site,this.frame);
            if(this.diagnosticFacingConfigured){this.diagnosticActorsEnabled=true;}else{this.m_ActorsEnabled=true;}
        }

        /// <summary>明示offでは自動表示の要求も解除します。Street.Hideは要求を保持して非表示にします。</summary>
        public void HideActors(){this.m_ActorsEnabled=false;this.diagnosticActorsEnabled=false;this.actorCollection.Hide();}

        private static void ValidateActorFacing(AsteriaStreetActorAssets assets,Quaternion android,Quaternion mech){
            if(assets==null||assets.android==null||assets.mech==null){throw new ArgumentException("Android/Mech actor SOが必要です。");}
            LogicalFacing(android);LogicalFacing(mech);
        }

        private static L.Quaternion LogicalFacing(Quaternion value){
            if(!L.Quaternion.TryFromFloat4(value.x,value.y,value.z,value.w,out L.Quaternion raw)||
               !L.Quaternion.TryNormalize(raw,out L.Quaternion normalized)){
                throw new ArgumentException("Street actorのFacing correctionが無効です。");
            }
            return normalized;
        }

        public void Configure(AsteriaShading shading,Material floor,Material wall){
            this.m_Shading=shading;this.m_FloorMaterial=floor;this.m_WallMaterial=wall;
        }

        public void CollectBatchMaterialDependencies(List<Material> destination){
            if(this.m_FloorMaterial!=null){destination.Add(this.m_FloorMaterial);}
            if(this.m_WallMaterial!=null){destination.Add(this.m_WallMaterial);}
        }

        // ─────────────── 線光源の届く距離（計測用の上書き） ───────────────
        /// <summary>計測用（street:range:&lt;種類&gt;:&lt;m&gt;。0 で設計の値）: 種類 kind の届く距離を上書きする。置いた後は置き直す。</summary>
        public void SetKindRange(AsteriaLineLightKind kind,float metres){if(metres>0f){this.kindRange[kind]=metres;}else{this.kindRange.Remove(kind);}}
        /// <summary>種類 kind の今の届く距離（m）。</summary>
        public float RangeOf(AsteriaLineLightKind kind)=>this.kindRange.TryGetValue(kind,out float v)?v:AsteriaLineLightRanges.Design(kind);
        public string DescribeRanges()=>FormattableString.Invariant($"ranges guide={this.RangeOf(AsteriaLineLightKind.FloorGuide):0.##} edge={this.RangeOf(AsteriaLineLightKind.FloorEdge):0.##} dash={this.RangeOf(AsteriaLineLightKind.FloorDash):0.##} pipe={this.RangeOf(AsteriaLineLightKind.WallPipe):0.##} catwalk={this.RangeOf(AsteriaLineLightKind.CatwalkEdge):0.##} structure={this.RangeOf(AsteriaLineLightKind.Structure):0.##}m");

        /// <summary>通りの局所座標 → 天体座標（倍精度）。</summary>
        public void LocalToBody(Vector3 local,out double x,out double y,out double z)=>this.frame.ToBody(local.x,local.y,local.z,out x,out y,out z);

        /// <summary>光源の端点の通りの局所座標（精度の検査の真値）。</summary>
        public (Vector3 A,Vector3 B) LocalLight(int index)=>this.localLights[index];

        // ─────────────── 置く・片付ける ───────────────

        /// <summary>通りを置いて線光源を有効にする（既に置いていれば何もしない）。段 0 はここで作り、すぐ描く。</summary>
        public void Show(){
            if(this.shown){return;}
            if(!this.isActiveAndEnabled){throw new InvalidOperationException("無効なStreetは表示できません。");}
            if(this.m_Shading==null||this.m_FloorMaterial==null||this.m_WallMaterial==null){
                throw new InvalidOperationException("AsteriaStreet の参照が不足しています。AsteriaSceneBuilder を実行してください。");
            }
            // 名所の塔の Site（AsteriaLandmarks が Start で作る）を探して、その子として原点 O に置く。無ければ置かない（Fail Closed）
            AsteriaLandmarks landmarks=FindAnyObjectByType<AsteriaLandmarks>();
            if(landmarks==null||!AsteriaStreetFrame.TryFromLandmarks(landmarks,this.m_Shading.World,out AsteriaStreetFrame f)){
                throw new InvalidOperationException("名所の塔の Site がありません（AsteriaLandmarks の Start の後に置きます）。");
            }
            if(this.site!=landmarks.HeroSite.Transform){this.DestroyAll();}
            this.frame=f;
            this.site=landmarks.HeroSite.Transform;
            this.layout??=new AsteriaStreetLayout(landmarks.KitCatalog);
            this.BuildLights();
            AsteriaLineLights.SetLights(this.lights,this.frame.OriginX,this.frame.OriginY,this.frame.OriginZ,this.frame.Rotation);
            for(int i=0;i<LayerCount;i++){this.builds[i]??=new AsteriaStreetLayerBuild((AsteriaStreetLayer)i,this.layout.Items((AsteriaStreetLayer)i));}
            // 段 0 は最初の Tick から描けるよう、ここで作り切る（以前に作った層は残っていれば使う）
            var watch=System.Diagnostics.Stopwatch.StartNew();
            foreach(AsteriaStreetLayer l in AsteriaStreetLayout.TierLayers(0)){this.builds[(int)l].Complete();this.EnsureOwners(l);}
            this.Tier0BuildMilliseconds=watch.Elapsed.TotalMilliseconds;
            this.layers=new AsteriaStreetLayers(this);
            this.tiers=new AsteriaStreetTier[AsteriaStreetLayout.TierCount];
            for(int t=0;t<this.tiers.Length;t++){this.tiers[t]=new AsteriaStreetTier(t,this.layers,this,()=>this.budget);}
            this.controller=new VirtualObjectController(new VirtualObjectSelector(EnterPixels,Hysteresis),this.tiers);
            this.MaxPrepareMilliseconds=0;this.MaxRegistered=0;this.MaxShowMilliseconds=0;this.MaxHideMilliseconds=0;this.MaxDiscardMilliseconds=0;this.MaxOwnerMilliseconds=0;
            this.discardPending=false;
            this.shown=true;
            RenderPipelineManager.beginCameraRendering+=this.OnBeginCamera;
            this.Tick();
            try{
                if(this.diagnosticFacingConfigured?this.diagnosticActorsEnabled:this.m_ActorsEnabled&&this.m_FacingValidated){this.ShowActors();}
            }catch{this.Hide();throw;}
        }

        /// <summary>片付けて光を止める。メッシュは <see cref="DiscardDelayFrames"/> フレーム後に破棄する（解除と同じフレームに破棄しない。その間に置き直せば使い回す）。</summary>
        public void Hide(){
            this.resumeShownOnEnable=false;
            if(!this.shown){return;}
            this.actorCollection.Hide();
            RenderPipelineManager.beginCameraRendering-=this.OnBeginCamera;
            this.shown=false;
            this.controller.ReleaseAll();
            AsteriaLineLights.Clear();
            this.ssr.Release();
            this.gate.Release();
            this.discardPending=true;
            this.hiddenAtFrame=Time.frameCount;
        }

        private void BuildLights(){
            this.lights.Clear();this.localLights.Clear();
            foreach(AsteriaStreetLine line in this.layout.LightLines()){
                Vector3 la=line.LightA,lb=line.LightB;
                this.frame.ToBody(la.x,la.y,la.z,out double ax,out double ay,out double az);
                this.frame.ToBody(lb.x,lb.y,lb.z,out double bx,out double by,out double bz);
                this.lights.Add(new AsteriaLineLight(ax,ay,az,bx,by,bz,line.Radius,this.RangeOf(line.Kind),line.Radiance,line.Kind));
                this.localLights.Add((la,lb));
            }
        }

        private void Update(){
            this.actorCollection.Tick(Time.deltaTime);
            if(this.shown){this.Tick();}
            else if(this.discardPending&&Time.frameCount-this.hiddenAtFrame>=DiscardDelayFrames){this.DestroyAll();this.discardPending=false;}
        }

        /// <summary>段を選び、層を作り、描く段を切り替える（1 フレームに 1 回）。</summary>
        private void Tick(){
            this.budget.BeginFrame();
            this.registeredThisFrame=0;
            this.showCreateMilliseconds=this.showRegisterMilliseconds=this.hideMilliseconds=this.discardMilliseconds=0;
            double pixels=this.ComputePixels(out double distance);
            this.Distance=distance;
            if(this.ForcedTier>=0){pixels=this.ForcedTier==0?0:this.ForcedTier==1?2000:1e9;}
            this.Pixels=pixels;
            this.controller.Tick(pixels);
            // 先読み（次の段の入口の 0.5 倍から作り始める。表示はしない）と、手放し（入口の 0.35 倍を下回った、描いていない段の層を破棄）
            for(int t=1;t<this.tiers.Length;t++){
                double enter=EnterPixels[t-1];
                if(this.Prefetch&&pixels>=enter*PrefetchFactor&&!this.tiers[t].IsReady&&!this.budget.Exhausted){this.tiers[t].Prepare();}
                if(pixels<enter*ReleaseFactor&&this.controller.Level<t){this.DiscardTier(t);}
            }
            this.LastPrepareMilliseconds=this.budget.Used;
            if(this.LastPrepareMilliseconds>this.MaxPrepareMilliseconds){this.MaxPrepareMilliseconds=this.LastPrepareMilliseconds;}
            if(this.showCreateMilliseconds+this.showRegisterMilliseconds>0){
                this.LastShowCreateMilliseconds=this.showCreateMilliseconds;this.LastShowRegisterMilliseconds=this.showRegisterMilliseconds;
                this.MaxShowMilliseconds=Math.Max(this.MaxShowMilliseconds,this.showCreateMilliseconds+this.showRegisterMilliseconds);
            }
            this.MaxHideMilliseconds=Math.Max(this.MaxHideMilliseconds,this.hideMilliseconds);
            this.MaxDiscardMilliseconds=Math.Max(this.MaxDiscardMilliseconds,this.discardMilliseconds);
            this.LastRegistered=this.registeredThisFrame;
            if(this.registeredThisFrame>this.MaxRegistered){this.MaxRegistered=this.registeredThisFrame;}
        }

        /// <summary>
        /// 主のカメラから見た通りの画面の大きさ（画素）。<see cref="SelectionSize"/> m を、視点から通りの外接直方体（通りの局所。壁・建物の高さを含む）の最も近い点までの距離で割る
        /// （距離は Logical の倍精度で引いてから求める）。内側なら最大（最も細かい段）。カメラの位置が取れなければ 0（段 0）。
        /// </summary>
        private double ComputePixels(out double distance){
            distance=double.PositiveInfinity;
            Camera camera=Camera.main;
            if(camera==null||!TryEyeBody(camera,this.m_Shading,out double ex,out double ey,out double ez)){return 0;}
            this.frame.ToLocal(ex,ey,ez,out double x,out double y,out double s);
            distance=DistanceToBounds(this.layout.LocalBounds,x,y,s);
            double height=AsteriaViewScale.ScreenHeight(camera);
            return PixelsAt(distance,camera.fieldOfView,height>0?height:1080);
        }

        /// <summary>距離 distance（m）での画素の大きさ（内側 = 0 m は最大）。</summary>
        public static double PixelsAt(double distance,double fovDegrees,double screenHeight){
            if(!(distance>1e-6)){return double.MaxValue;}
            float projection=VirtualObjectSelector.ProjectionScale((float)(fovDegrees*Math.PI/180.0),(float)screenHeight);
            return VirtualObjectSelector.LinearScreenSize(SelectionSize,(float)distance,projection);
        }

        /// <summary>通りの局所の点 (x, y, s) から外接直方体までの距離（m。内側は 0）。</summary>
        public static double DistanceToBounds(Bounds bounds,double x,double y,double s){
            double dx=Math.Max(0,Math.Max(bounds.min.x-x,x-bounds.max.x));
            double dy=Math.Max(0,Math.Max(bounds.min.y-y,y-bounds.max.y));
            double dz=Math.Max(0,Math.Max(bounds.min.z-s,s-bounds.max.z));
            return Math.Sqrt(dx*dx+dy*dy+dz*dz);
        }

        private static bool TryEyeBody(Camera camera,AsteriaShading shading,out double ex,out double ey,out double ez){
            ex=ey=ez=0;
            return AsteriaMath.TryGetEye(camera,out L.Position3 eye)&&
                   AsteriaMath.TryGetWorldPosition(shading.PlanetTransform,out L.Position3 center)&&
                   AsteriaMath.TryDifference(eye,center,out ex,out ey,out ez);
        }

        // ─────────────── 層の作成（IAsteriaStreetLayerSource） ───────────────

        public bool IsLayerReady(AsteriaStreetLayer layer){
            AsteriaStreetLayerBuild b=this.builds[(int)layer];
            List<Owner> list=this.owners[(int)layer];
            return b!=null&&b.Done&&list!=null&&list.Count==b.Chunks.Count;
        }

        /// <summary>メッシュを作り終えるまではメッシュ、その後はチャンクの GameObject（Renderer は無効）を予算の中で 1 つ以上作る。</summary>
        public void StepLayer(AsteriaStreetLayer layer,AsteriaStreetBudget budget){
            int i=(int)layer;
            AsteriaStreetLayerBuild b=this.builds[i];
            if(b==null){return;}
            if(!b.Done){b.Step(budget);return;}
            List<Owner> list=this.owners[i]??=new List<Owner>();
            if(list.Count>b.Chunks.Count){this.DestroyOwners(i);}
            while(list.Count<b.Chunks.Count&&budget.MayStart(this.ownerEstimate)){
                double t0=budget.Used;
                list.Add(this.CreateOwner(layer,list.Count,b.Chunks[list.Count]));
                double cost=budget.Used-t0;
                this.MaxOwnerMilliseconds=Math.Max(this.MaxOwnerMilliseconds,cost);
                this.ownerEstimate=Math.Max(cost,this.ownerEstimate*0.9);
                budget.MarkWorked();
            }
        }

        /// <summary>チャンクの GameObject 1 つの作成の時間の最長（ミリ秒。診断）と、次の作成の見積り。</summary>
        public double MaxOwnerMilliseconds{get;private set;}
        private double ownerEstimate;

        public int LayerTriangles(AsteriaStreetLayer layer)=>this.builds[(int)layer]?.Triangles??0;
        public long LayerBytes(AsteriaStreetLayer layer)=>this.builds[(int)layer]?.Bytes??0;

        // ─────────────── 層の登録（IAsteriaStreetLayerHost） ───────────────

        public void ShowLayer(AsteriaStreetLayer layer){
            int i=(int)layer;
            AsteriaStreetLayerBuild build=this.builds[i];
            if(build==null||!build.Done){throw new InvalidOperationException("層 "+layer+" のメッシュを作っていません。");}
            var watch=System.Diagnostics.Stopwatch.StartNew();
            List<Owner> list=this.EnsureOwners(layer);
            double created=watch.Elapsed.TotalMilliseconds;
            foreach(Owner o in list){
                o.Renderer.enabled=true;
                o.Handle=RadialBatchRendererRegistry.Register(o.Renderer);
                this.registeredThisFrame++;
            }
            this.showCreateMilliseconds+=created;
            this.showRegisterMilliseconds+=watch.Elapsed.TotalMilliseconds-created;
        }

        /// <summary>層のチャンクの GameObject（Renderer は無効）を作る（作ってあればそのまま）。</summary>
        private List<Owner> EnsureOwners(AsteriaStreetLayer layer){
            int i=(int)layer;
            AsteriaStreetLayerBuild build=this.builds[i];
            List<Owner> list=this.owners[i]??=new List<Owner>();
            if(list.Count!=build.Chunks.Count){this.DestroyOwners(i);for(int c=0;c<build.Chunks.Count;c++){list.Add(this.CreateOwner(layer,c,build.Chunks[c]));}}
            return list;
        }

        public void HideLayer(AsteriaStreetLayer layer){
            int i=(int)layer;
            List<Owner> list=this.owners[i];
            if(list==null){return;}
            var watch=System.Diagnostics.Stopwatch.StartNew();
            foreach(Owner o in list){
                // 解除した Renderer は通常の描画へ戻るので、すぐ無効にする（破棄は DiscardDelayFrames の後）
                if(o.Handle.IsValid){RadialBatchRendererRegistry.Unregister(o.Handle);}
                o.Handle=default;
                if(o.Renderer!=null){o.Renderer.enabled=false;}
                this.registeredThisFrame++;
            }
            this.hiddenFrame[i]=Time.frameCount;
            this.hideMilliseconds+=watch.Elapsed.TotalMilliseconds;
        }

        private Owner CreateOwner(AsteriaStreetLayer layer,int chunk,Mesh mesh){
            var obj=new GameObject("Street_"+layer+"_"+chunk){hideFlags=HideFlags.DontSave};
            // Logical Transform は SetParent より先に付けます（祖先の検査のため）。
            var pose=obj.AddComponent<L.Transform>();
            // 名所の塔の Site の子（Site の局所の原点 O、回転なし = 塔と同じ向き）
            obj.transform.SetParent(this.site,false);
            pose.LocalPosition=AsteriaMath.Vector(0.0,this.frame.SiteY,this.frame.SiteZ);
            pose.LocalRotation=L.Quaternion.Identity;
            pose.SyncUnityTransform();
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=AsteriaStreetLayout.UsesFloorMaterial(layer)?this.m_FloorMaterial:this.m_WallMaterial;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            renderer.enabled=false;
            return new Owner{Object=obj,Renderer=renderer};
        }

        private void DestroyOwners(int i){
            List<Owner> list=this.owners[i];
            if(list==null){return;}
            foreach(Owner o in list){
                if(o.Handle.IsValid){RadialBatchRendererRegistry.Unregister(o.Handle);}
                if(o.Object!=null){Destroy(o.Object);}
            }
            list.Clear();
        }

        /// <summary>段 tier で足す層のうち、描いていなくて外してから DiscardDelayFrames が過ぎた層のメッシュを破棄する。</summary>
        private void DiscardTier(int tier){
            foreach(AsteriaStreetLayer l in AsteriaStreetLayout.TierLayers(tier)){
                int i=(int)l;
                AsteriaStreetLayerBuild b=this.builds[i];
                if(b==null||this.layers.IsShown(l)){continue;}
                if(b.ItemsDone==0&&b.Chunks.Count==0){continue;}
                if(Time.frameCount-this.hiddenFrame[i]<DiscardDelayFrames){continue;}
                var watch=System.Diagnostics.Stopwatch.StartNew();
                this.DestroyOwners(i);
                b.Discard();
                this.discardMilliseconds+=watch.Elapsed.TotalMilliseconds;
            }
        }

        private void DestroyAll(){
            for(int i=0;i<LayerCount;i++){
                this.DestroyOwners(i);
                if(this.builds[i]!=null){this.builds[i].Discard();this.builds[i]=null;}
            }
        }

        // ─────────────── 描画の前 ───────────────

        private void OnBeginCamera(ScriptableRenderContext context,Camera camera){
            if(!this.shown){return;}
            bool have=TryEyeBody(camera,this.m_Shading,out double ex,out double ey,out double ez);
            // 通りの原点のカメラ相対の位置（倍精度の差を float に）と軸、光源の数（区画の一覧は Show で置いたもの）
            AsteriaLineLights.BeginCamera(have,ex,ey,ez);
            this.gate.BeginCamera(camera,AsteriaLineLights.Uploaded>0);
            if(have){this.UploadProbeFrame();}
            this.ssr.BeginCamera(camera,have,AsteriaStreetLayout.WallX,AsteriaStreetLayout.FloorStart,AsteriaStreetLayout.FloorEnd,this.m_FloorMaterial!=null?this.m_FloorMaterial.GetVector("_AsteriaStructure").z:0.05f,MarksFloorStencil(this.m_FloorMaterial,this.m_WallMaterial));
        }

        /// <summary>精度の検査用（street:debug:5・6）に、調べる光源の局所の端点（メッシュと同じ float の値）を渡す。</summary>
        private void UploadProbeFrame(){
            if(this.localLights.Count==0){return;}
            int index=Mathf.Clamp(AsteriaLineLights.ProbeIndex,0,this.localLights.Count-1);
            Shader.SetGlobalVector(ProbeAId,this.localLights[index].A);
            Shader.SetGlobalVector(ProbeBId,this.localLights[index].B);
        }

        /// <summary>状態（street:status）。</summary>
        public string Describe(){
            var b=new System.Text.StringBuilder();
            b.Append(FormattableString.Invariant($"tier={this.Tier} desired={this.DesiredTier} forced={this.ForcedTier} pixels={(this.Pixels>1e8?"inside":this.Pixels.ToString("0.#",System.Globalization.CultureInfo.InvariantCulture))} distance={(double.IsInfinity(this.Distance)?-1:this.Distance):0.#}m transitions={this.Transitions} failure={this.LastFailure} prefetch={this.Prefetch}"));
            b.Append(FormattableString.Invariant($" shownTriangles={this.TriangleCount} tierTriangles={this.TierTriangles(0)}/{this.TierTriangles(1)}/{this.TierTriangles(2)} residentMB={this.ResidentBytes/1048576.0:0.0} tier0BuildMs={this.Tier0BuildMilliseconds:0.0} prepareMs last={this.LastPrepareMilliseconds:0.00} max={this.MaxPrepareMilliseconds:0.00} registered last={this.LastRegistered} max={this.MaxRegistered} showMs create={this.LastShowCreateMilliseconds:0.00} register={this.LastShowRegisterMilliseconds:0.00} max={this.MaxShowMilliseconds:0.00} hideMaxMs={this.MaxHideMilliseconds:0.00} discardMaxMs={this.MaxDiscardMilliseconds:0.00} ownerMaxMs={this.MaxOwnerMilliseconds:0.00}"));
            b.Append(FormattableString.Invariant($" actorAssets={(this.m_ActorAssets!=null)} actorFacingValidated={this.m_FacingValidated} actorEnabled={this.m_ActorsEnabled} actorDiagnostic={this.diagnosticFacingConfigured} actorCount={this.actorCollection.Count}"));
            if(this.layout!=null){b.Append(FormattableString.Invariant($" buildings={this.layout.Buildings.Count} facadeSkipped={this.layout.FacadeSkipped}"));}
            b.AppendLine();
            for(int i=0;i<LayerCount;i++){
                AsteriaStreetLayerBuild l=this.builds[i];
                if(l==null){continue;}
                b.Append(FormattableString.Invariant($"  {(AsteriaStreetLayer)i}: refs={this.layers?.References((AsteriaStreetLayer)i)??0} done={l.Done} items={l.ItemsDone}/{l.ItemCount} chunks={l.Chunks.Count} tris={l.Triangles} maxChunkVerts={l.MaxChunkVertexCount} longestEdge={l.LongestEdge:0.##}m maxItemMs={l.MaxItemMilliseconds:0.00} maxFlushMs={l.MaxFlushMilliseconds:0.00}"));
                b.AppendLine();
            }
            return b.ToString();
        }

        private void OnDestroy(){
            if(this.shown){RenderPipelineManager.beginCameraRendering-=this.OnBeginCamera;}
            this.shown=false;
            this.controller?.ReleaseAll();
            this.actorCollection.Dispose();
            this.DestroyAll();
            AsteriaLineLights.Clear();
            this.ssr.Release();
            this.gate.Release();
        }

        private void OnDisable(){
            // Update停止中は30フレームの期限を監視できないため、Graphとactor rootを即時解放します。
            bool wasShown=this.shown;
            this.Hide();
            this.actorCollection.DestroyAll();
            this.resumeShownOnEnable=wasShown;
        }

        private void OnEnable(){
            if(!this.resumeShownOnEnable){return;}
            this.resumeShownOnEnable=false;
            this.Show();
        }
    }
}
