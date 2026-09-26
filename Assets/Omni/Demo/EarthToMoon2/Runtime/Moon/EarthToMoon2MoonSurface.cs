using System;
using Omni.PlanetSurface;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.EarthToMoon2{
    /// <summary>
    /// EarthToMoon2.unityのMoonRootに付き、NASA標高(全球LOLAと0N/0EのSLDEM)を惑星共通LOD(PlanetSurfaceLod)へ接続します。
    /// EarthToMoonLunarSurfaceのforkで、基礎データ資産はEarthToMoonと同じものを参照し、月の予算を二重に使いません。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EarthToMoon2MoonSurface:MonoBehaviour,Omni.BatchRendering.IRadialBatchMaterialDependencyProvider{
        /// <summary>SLDEM局所グリッドの一辺の画素数です。</summary>
        private const int RegionalSize=344;
        [SerializeField]private PlanetSurfaceDefinition m_Definition;
        [SerializeField]private Material m_Material;
        [SerializeField]private L.Transform m_Viewer;
        [SerializeField]private TextAsset m_RegionalHeight;
        [SerializeField]private ComputeShader m_DetailShader;
        [SerializeField]private string m_RegionalDataHash;
        [SerializeField]private TextAsset m_RockShapes;
        [SerializeField]private MeshRenderer[] m_LegacyRenderers=Array.Empty<MeshRenderer>();
        private PlanetSurfaceLod m_Lod;
        private SurfaceQualityProfile m_Profile;
        private double m_DefaultUpdateBudget;
        private double? m_BudgetOverride;
        private double m_FrameMilliseconds;
        private IProceduralSurfaceHeightSource m_HeightSource;

        /// <summary>実行時に生成するLOD/岩の材質をビルド時BRG依存収集へ公開します。</summary>
        public void CollectBatchMaterialDependencies(System.Collections.Generic.List<Material> destination){
            if(this.m_Material!=null){destination.Add(this.m_Material);}
        }

        /// <summary>現在の共通LOD診断値を返します。</summary>
        public PlanetSurfaceDiagnostics Diagnostics{
            get{
                if(this.m_Lod!=null){return this.m_Lod.Diagnostics;}
                return default;
            }
        }
        public PlanetSurfaceLod Lod=>this.m_Lod;
        public double RadiusMeters=>this.m_Definition.RadiusMeters;

        /// <summary>EarthToMoon2SceneBuilderから、月面LODに必要なAsset参照を設定します。</summary>
        /// <param name="definition">EarthToMoonのMoonProcedural.asset(共有)。</param>
        /// <param name="material">月面の材質(EarthToMoon2のLunarSurface.mat。共有のMoonProcedural.matの値を写したもの)。</param>
        /// <param name="viewer">Main CameraのLogical Transform。MoonRootと同じ親空間である必要があります。</param>
        /// <param name="regionalHeight">0N/0EのSLDEM 344x344 float32メートル。</param>
        /// <param name="regionalDataHash">regionalHeightのsha256。高さキャッシュの識別に使います。</param>
        /// <param name="detailShader">SurfaceDetail.compute。</param>
        /// <param name="legacyRenderers">LOD準備前に表示する旧月面Renderer。</param>
        /// <param name="rockShapes">岩の型(Tools/PrepareEarthToMoon2Rocks.pyのmoon-rock-shapes.json)。nullなら従来の20面体です。</param>
        public void Configure(PlanetSurfaceDefinition definition,Material material,L.Transform viewer,TextAsset regionalHeight,string regionalDataHash,ComputeShader detailShader,MeshRenderer[] legacyRenderers,TextAsset rockShapes){
            this.m_RockShapes=rockShapes;
            this.m_Definition=definition;this.m_Material=material;this.m_Viewer=viewer;this.m_RegionalHeight=regionalHeight;
            this.m_RegionalDataHash=regionalDataHash;this.m_DetailShader=detailShader;this.m_HeightSource=null;
            this.m_LegacyRenderers=legacyRenderers??Array.Empty<MeshRenderer>();
        }

        private void Start(){
            if(this.m_Definition==null||this.m_Material==null||this.m_Viewer==null||
               this.m_Definition.BaseHeight==null||this.m_RegionalHeight==null||this.m_DetailShader==null){
                SurfaceVerificationLog.Error("[EarthToMoon2] 月面LODの参照が不足しています。EarthToMoon2SceneBuilderを実行してください。");
                this.enabled=false;
                return;
            }
            IProceduralSurfaceHeightSource source=this.HeightSource;
            this.m_Lod=this.GetComponent<PlanetSurfaceLod>();
            if(this.m_Lod==null){this.m_Lod=this.gameObject.AddComponent<PlanetSurfaceLod>();}
            // 登録解除したパッチの破棄を数フレーム遅らせ、Scene BRGのFatal Faultを避けます(PlanetSurfaceLod.DeferRendererDestruction、opt-in)。
            this.m_Lod.DeferRendererDestruction=true;
            // 岩(P9 E2): スキャン岩の型を使い、描画距離を150mへ広げます(共有の月面定義と既定プロファイルは変えません)。
            this.m_Lod.RockShapeTemplates=ParseRockShapes(this.m_RockShapes);
            // 岩はLunarSurfaceLitの_E2LunarRock=1の複製で描きます(地面の平面投影を掛けず、岩の質感と上面の塵にします)。
            this.m_Lod.RockMaterialFlagProperty=RockFlagProperty;
            SurfaceQualityProfile profile=SurfaceQualityProfile.Current();
            profile.RockDrawDistanceMeters=RockDrawDistanceMeters;
            this.m_Profile=profile;this.m_DefaultUpdateBudget=profile.UpdateBudgetMilliseconds;
            this.m_Lod.Initialize(this.m_Definition,this.m_Material,this.m_Viewer,source,this.m_LegacyRenderers,null,false,
                profile,this.m_DetailShader,(long)RegionalSize*RegionalSize*4);
            SurfaceVerificationLog.Info("[EarthToMoon2Moon] measured base + procedural detail + regional/facility overrides; viewer-following LOD.");
        }

        /// <summary>
        /// 表面LODの1フレームあたりの更新予算(ミリ秒)を一時的に変えます(EarthToMoon2EarthSurface.OverrideUpdateBudgetと同じ)。
        /// 再生開始前の待機と受入撮影の待機中だけ使い、nullで既定値(遅れているときの追いつき予算、CatchUpBudget)へ戻します。収束後の形状は予算に依存しません。
        /// </summary>
        public void OverrideUpdateBudget(double? milliseconds){
            if(this.m_Profile==null){return;}
            double value=this.m_DefaultUpdateBudget;
            if(milliseconds.HasValue){value=milliseconds.Value;}
            if(!double.IsFinite(value)||value<=0){throw new ArgumentOutOfRangeException(nameof(milliseconds));}
            this.m_BudgetOverride=milliseconds;
            this.m_Profile.UpdateBudgetMilliseconds=value;
        }

        /// <summary>現在の更新予算(ミリ秒)です。</summary>
        public double UpdateBudgetMilliseconds{get{
            if(this.m_Profile==null){return 0;}
            return this.m_Profile.UpdateBudgetMilliseconds;
        }}

        /// <summary>
        /// LODが要求階層から遅れているとみなす階層差です。月への降下は約47秒で高度440kmから地表まで下がり、要求階層は約14段上がります。
        /// 既定の予算(2ms、うち地形の生成は0.6ms)では、フレームレートの低いEditor(約16〜25FPS)で最深階層が1〜2のまま着陸し、
        /// 粗いパッチ(1辺約100km、実際の地表より数百m下)の上に小クレーターが小さく描かれ、細分化されたときに急に近づいて増えて見えました。
        /// </summary>
        public const int CatchUpLevelGap=2;
        /// <summary>遅れている間にLODへ回すフレーム時間の割合と、予算の上限(ミリ秒)です。</summary>
        public const double CatchUpFrameShare=0.2,CatchUpMaxMilliseconds=10;

        /// <summary>
        /// 遅れている間は、フレーム時間の一定割合(既定の予算以上、上限まで)をLODの更新予算にします。遅れていなければ既定の予算です。
        /// 割合で決めるので、フレームレートの高いPlayer(約100FPS)では既定の2msのままで、低い環境ほど1フレームに多く進め、実時間あたりの細分化の速さをそろえます。
        /// </summary>
        public static double CatchUpBudget(double defaultBudget,double frameMilliseconds,PlanetSurfaceDiagnostics diagnostics){
            if(diagnostics.DesiredLevel-diagnostics.DeepestLevel<CatchUpLevelGap||!double.IsFinite(frameMilliseconds)){return defaultBudget;}
            return Math.Clamp(frameMilliseconds*CatchUpFrameShare,defaultBudget,Math.Max(defaultBudget,CatchUpMaxMilliseconds));
        }

        private void Update(){
            if(this.m_Profile==null||this.m_Lod==null){return;}
            // フレーム時間は指数移動平均でならします(1フレームの跳びで予算を振らないため)。
            double frame=Time.unscaledDeltaTime*1000;
            if(frame>0&&frame<1000){
                if(this.m_FrameMilliseconds<=0){this.m_FrameMilliseconds=frame;}
                else{this.m_FrameMilliseconds+=(frame-this.m_FrameMilliseconds)*0.1;}
            }
            if(this.m_BudgetOverride.HasValue){return;}
            this.m_Profile.UpdateBudgetMilliseconds=CatchUpBudget(this.m_DefaultUpdateBudget,this.m_FrameMilliseconds,this.m_Lod.Diagnostics);
        }

        /// <summary>岩の複製材質だけ1にするLunarSurfaceLitのプロパティです。</summary>
        public const string RockFlagProperty="_E2LunarRock";

        /// <summary>月面の岩の描画距離(メートル)。既定プロファイルの80mより広げます。</summary>
        public const double RockDrawDistanceMeters=150;
        [Serializable]
        private sealed class RockShapeFile{
            public float[] flat=Array.Empty<float>();
        }
        /// <summary>岩の型(12頂点x3成分の平らな配列)を読みます。nullまたは空ならnull(従来の20面体)です。</summary>
        public static Vector3[][] ParseRockShapes(TextAsset file){
            if(file==null){return null;}
            float[] flat=JsonUtility.FromJson<RockShapeFile>(file.text).flat;
            if(flat.Length==0||flat.Length%36!=0){throw new ArgumentException("岩の型の値の数が不正です: "+flat.Length);}
            var shapes=new Vector3[flat.Length/36][];
            for(int i=0;i<shapes.Length;i++){
                shapes[i]=new Vector3[12];
                for(int j=0;j<12;j++){
                    int k=i*36+j*3;
                    shapes[i][j]=new Vector3(flat[k],flat[k+1],flat[k+2]);
                }
            }
            return shapes;
        }

        /// <summary>描画・岩・接地が共有する同一の地形です(生成クレーターの凹みを含みます。EarthToMoon2MoonHeightSource)。</summary>
        public IProceduralSurfaceHeightSource HeightSource{
            get{
                if(this.m_HeightSource==null){this.m_HeightSource=CreateHeightSource(this.m_Definition,this.m_RegionalHeight,this.m_RegionalDataHash);}
                return this.m_HeightSource;
            }
        }

        /// <summary>SLDEM(局所の実測標高)を使う範囲の半幅とフェザー(m)。344x344の格子(±10.15km)の内側です。生成クレーターの大きさの分担(EarthToMoon2CraterField)と同じ値です。</summary>
        public const double RegionalHalfMeters=EarthToMoon2CraterField.RealHalfMeters,RegionalFeatherMeters=EarthToMoon2CraterField.RealFeatherMeters;

        /// <summary>
        /// NASAの読み取り専用ビューを使用し、全球66MB・局所0.47MBの配列複製を作りません。
        /// 生成クレーターの凹みは、この品質プロファイル(SurfaceQualityProfile.Current)の最も細かいメッシュ間隔まで入れます。
        /// </summary>
        public static IProceduralSurfaceHeightSource CreateHeightSource(PlanetSurfaceDefinition definition,TextAsset regionalHeight,string regionalDataHash){
            return CreateHeightSource(definition,regionalHeight,regionalDataHash,SurfaceQualityProfile.Current().MinimumMeshSpacingMeters);
        }

        /// <summary>minimumSpacingMetersは最も細かいメッシュ間隔(m)で、接地と岩が使う間隔0の高さに使います。</summary>
        public static IProceduralSurfaceHeightSource CreateHeightSource(PlanetSurfaceDefinition definition,TextAsset regionalHeight,string regionalDataHash,double minimumSpacingMeters){
            if(definition==null||definition.BaseHeight==null||regionalHeight==null||string.IsNullOrWhiteSpace(regionalDataHash)){
                throw new ArgumentException("月面の定義・全球標高・局所標高・hashが必要です。");
            }
            int width=definition.HeightWidth,rows=definition.HeightHeight;
            var global=definition.BaseHeight.GetData<float>();
            var regional=regionalHeight.GetData<float>();
            if(global.Length!=(long)width*rows||regional.Length!=RegionalSize*RegionalSize){throw new ArgumentException("NASA標高寸法が不正です。");}
            double radius=definition.RadiusMeters;
            var grid=new SphericalHeightGrid(width,rows,(x,y)=>global[y*width+x],20000);
            var natural=new ConstrainedSurfaceEvaluator(grid,radius,definition.Generation);
            double Regional(double x,double z){
                double column=171.5+x/radius*180/Math.PI*512,row=171.5-z/radius*180/Math.PI*512;
                column=Math.Clamp(column,0,RegionalSize-1);row=Math.Clamp(row,0,RegionalSize-1);
                int x0=(int)Math.Floor(column),y0=(int)Math.Floor(row),x1=Math.Min(x0+1,RegionalSize-1),y1=Math.Min(y0+1,RegionalSize-1);
                double u=column-x0,v=row-y0;
                double a=regional[y0*RegionalSize+x0]*(1-u)+regional[y0*RegionalSize+x1]*u;
                double b=regional[y1*RegionalSize+x0]*(1-u)+regional[y1*RegionalSize+x1]*u;
                return a*(1-v)+b*v;
            }
            // 局所SLDEMは低周波の実測値だけを置換します。施設造成だけが最後に細部も平坦化します。
            // SLDEMは格子のほぼ全体(±9.5km)を使い、直径250m以上の実際のクレーターを凹みとして見せます(それより小さいものは生成クレーター)。
            // 以前は±256mだけでした。範囲の差(SLDEM-LOLA)は平均-1m、標準偏差19mで、差の大半はLOLAの解像度(約1.9km)で見えないクレーターです。
            var layered=new LayeredSurfaceHeightSource(natural,new ISurfaceHeightOverride[]{
                new LocalSurfaceHeightOverride(radius,EarthToMoon2MoonHeightSource.Up,EarthToMoon2MoonHeightSource.East,
                    RegionalHalfMeters,RegionalHalfMeters,RegionalFeatherMeters,Regional,20000,"sldem-grid344-ppd512-v1|"+regionalDataHash,false)
                },new ISurfaceHeightOverride[]{
                new LocalSurfaceHeightOverride(radius,EarthToMoon2MoonHeightSource.Up,EarthToMoon2MoonHeightSource.East,
                    EarthToMoon2CraterField.PadHalfEast,EarthToMoon2CraterField.PadHalfNorth,EarthToMoon2CraterField.PadFeather,
                    (x,z)=>EarthToMoon2RideModel.MoonAnchorElevation,20000,
                    FormattableString.Invariant($"arrival-grade-v1|{EarthToMoon2RideModel.MoonAnchorElevation:R}"),true)});
            // 平面座標の尺度は、シェーダーへ渡す到着地点の月面半径(EarthToMoon2IslandShadingの_E2MoonUp.w)と同じです。
            double planeRadius=EarthToMoon2Math.Read(EarthToMoon2Math.MoonRadius)+EarthToMoon2RideModel.MoonAnchorElevation;
            return new EarthToMoon2MoonHeightSource(layered,planeRadius,minimumSpacingMeters);
        }

        /// <summary>共通Logical親空間のカメラ位置を、回転した月面の標高+clearance(メートル)以上へ拘束します。</summary>
        public L.Vector3 ClampParentSpacePosition(L.Vector3 position,double clearance){
            var pose=this.GetComponent<L.Transform>();
            SurfaceVector point=this.ToLocalSurfacePosition(position,pose);
            if(point.Length==0){return position;}
            var constrained=SurfaceHeightContact.ClampRadius(point,this.HeightSource,this.m_Definition.RadiusMeters,clearance);
            if(constrained.Length<=point.Length){return position;}
            // 親空間でのdeltaを拡大するだけなので、巨大な絶対座標をfloatへ変換しません。
            var delta=EarthToMoon2Math.Subtract(position,pose.LocalPosition);
            return EarthToMoon2Math.Add(pose.LocalPosition,EarthToMoon2Math.Scale(delta,EarthToMoon2Math.Number(constrained.Length/point.Length)));
        }

        /// <summary>描画・岩・接地と同じ地形正本から、親空間位置の地表クリアランスをメートルで返します。</summary>
        public double GetSurfaceClearanceMeters(L.Vector3 position){
            SurfaceVector point=this.ToLocalSurfacePosition(position,this.GetComponent<L.Transform>());
            if(point.Length==0){throw new InvalidOperationException("月中心では地表クリアランスを定義できません。");}
            return SurfaceHeightContact.GetClearanceMeters(point,this.HeightSource,this.m_Definition.RadiusMeters);
        }

        /// <summary>方向を維持し、描画と同じ地表から指定距離(メートル)の親空間位置へ投影します。歩行モードの接地に使います。</summary>
        public L.Vector3 SetParentSpaceSurfaceClearance(L.Vector3 position,double clearance){
            var pose=this.GetComponent<L.Transform>();
            SurfaceVector point=this.ToLocalSurfacePosition(position,pose);
            if(point.Length==0){throw new InvalidOperationException("月中心では地表位置へ投影できません。");}
            SurfaceVector projected=SurfaceHeightContact.SetClearanceMeters(point,this.HeightSource,this.m_Definition.RadiusMeters,clearance);
            var delta=EarthToMoon2Math.Subtract(position,pose.LocalPosition);
            return EarthToMoon2Math.Add(pose.LocalPosition,EarthToMoon2Math.Scale(delta,EarthToMoon2Math.Number(projected.Length/point.Length)));
        }

        private SurfaceVector ToLocalSurfacePosition(L.Vector3 position,L.Transform pose){
            if(!EarthToMoon2Math.TryToLocal(position,pose,out double x,out double y,out double z)){throw new InvalidOperationException("月ローカル座標へ変換できません。");}
            return new SurfaceVector(x,y,z);
        }
    }
}
