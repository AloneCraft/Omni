using System;
using Omni.Demos.Bodies;
using Omni.Moon;
using Omni.Streaming.Unity;
using UnityEngine;
using global::VirtualGeometry.Streaming;
using global::VirtualGeometry.World;
using L=Omni.Logical;

namespace Omni.EarthToMoon{
    /// <summary>
    /// EarthToMoon.unityのMoonRootに付き、月をVG(Virtual Geometry)の地形(PlanetHeightTerrainSource)で描きます。
    /// 月全体の標高は Moon デモと同じパック(StreamingAssets/MoonPacks、LOLA、階層4まで)を少しずつ読み込みます(Omni.Moon の MoonStreaming)。
    /// その上に、到着地点の高解像度の実測(SLDEM)、Moon デモと同じ細部と砂の凸凹(月の共通の値 BodySurfaceProfiles.Moon)、基地の地ならし、
    /// 生成クレーター(月全体の共通部品 VG の PlanetCraterField。Moon・SolarSystem と同じ値)を重ねます。SLDEM の範囲では、SLDEM が表せる長い波の凸凹を足しません(PlanetDetailBandSuppression)。
    /// 接地・岩の問い合わせは、細かい格子が届いていない所を常駐する粗い層(階層3、ResidentCellHeights)で答えます。VGのCellは粗い層で作りません。
    /// 月のローカル座標は VG の向き(+X が到着地点 0N/0E、+Z が東経90度、+Y が北極)で、MoonRoot の回転は EarthToMoonRideModel.MoonBodyRotation です。
    /// 近くの岩は EarthToMoonMoonRocks が受け持ちます。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EarthToMoonMoonSurface:MonoBehaviour,Omni.BatchRendering.IRadialBatchMaterialDependencyProvider{
        /// <summary>SLDEM局所グリッドの一辺の画素数と、1度あたりの画素数です。</summary>
        private const int RegionalSize=344,RegionalPixelsPerDegree=512;
        /// <summary>VGのCell(cube-sphereの四分木)の最大階層(月で1辺が約16 cm、頂点の間隔が約2.5 mm)と、1画素あたりの目標のCellの大きさ(画素)。</summary>
        public const int MaximumLevel=24;
        public const float TargetPixels=4f;
        /// <summary>Cellの頂点を作る1フレームの既定の予算(ミリ秒)。待機・受入・録画のロックステップが<see cref="OverrideUpdateBudget"/>で上げます。</summary>
        public const float DefaultBuildMilliseconds=4f;
        /// <summary>生成クレーターの凹みを形状へ入れる、最も細かいメッシュ間隔(m)。接地と岩が使う間隔0の高さにも使います。これより小さいクレーターはシェーダーの陰影だけです。</summary>
        public const double MinimumMeshSpacingMeters=0.25;
        /// <summary>
        /// 接地・岩の問い合わせの予備にする常駐する粗い層の階層(約5.3 km 間隔、384 Cell、約3.5 MB)。
        /// 2026-11-12 の測定で決めた(設計 Docs/refactoring-designs/20261112-1136-planet-surface-to-vg-heights.md)。
        /// </summary>
        public const int ResidentLevel=3;
        /// <summary>月の基準半径(m)。LOLA とパックの高さの基準(Moon デモと同じ)。</summary>
        public static double RadiusMeters=>MoonDefinition.RadiusMeters;
        [SerializeField]private Material m_Material;
        [SerializeField]private Material m_RockMaterial;
        [SerializeField]private L.Transform m_Viewer;
        [SerializeField]private TextAsset m_RegionalHeight;
        [SerializeField]private string m_RegionalDataHash;
        [SerializeField]private TextAsset m_RockShapes;
        /// <summary>Moon デモと同じパックの読み込みの設定(Omni/Demos/Moon/Configuration/MoonStreamingSettings.asset)。</summary>
        [SerializeField]private MoonStreamingSettings m_StreamingSettings;
        private PlanetHeightTerrainSource m_Terrain;
        private EarthToMoonMoonRocks m_Rocks;
        private MoonStreaming m_Streaming;
        private StreamedTerrainConnector m_Connector;
        private CellTileCache m_Tiles;
        private Material m_TerrainMaterialInstance;
        private static readonly int TilesId=Shader.PropertyToID("_E2MoonTiles");
        /// <summary>色のゆらぎの強さ(色に掛ける 1 ± この値)。SolarSystem の地表と同じ値。</summary>
        public const float ColorNoiseStrength=.08f;
        private ResidentCellHeights m_Resident;
        private PlanetCraterHeightProvider m_CellHeights,m_QueryHeights;
        private PlanetLayeredHeightProvider m_QueryGrading;
        private double? m_BudgetOverride;
        /// <summary>
        /// 月面の Cell の高さを同時に計算するワーカーの数。論理コアの半分(2〜16)。月への降下は 2 秒ごとに高度が半分になり、2 秒ごとに
        /// 見える Cell(約 100〜140 個)が全部 1 段細かい Cell に替わる。1 Cell の高さの計算は約 47 ms(SLDEM・地ならし・クレーター)なので、
        /// Scene に保存してある 6 では追いつかず、作成待ちが最大 120〜155 個たまって、粗い地形が 1〜2 秒遅れて細かくなった(2026-11-12 の測定)。
        /// </summary>
        public static int TerrainWorkerCount()=>Mathf.Clamp(Environment.ProcessorCount/2,2,16);

        /// <summary>VGの地形の材質と岩の材質の元をビルド時BRG依存収集へ公開します(岩は実行時に複製します)。</summary>
        public void CollectBatchMaterialDependencies(System.Collections.Generic.List<Material> destination){
            if(this.m_RockMaterial!=null){destination.Add(this.m_RockMaterial);}
        }

        /// <summary>VGの地形のCellを作る供給元(MoonRootのPlanetHeightTerrainSource)。Start前はnullです。</summary>
        public PlanetHeightTerrainSource Terrain=>this.m_Terrain;
        /// <summary>近くの岩。Start前はnullです。</summary>
        public EarthToMoonMoonRocks Rocks=>this.m_Rocks;
        /// <summary>常駐する粗い層。Start前はnullです。</summary>
        public ResidentCellHeights ResidentHeights=>this.m_Resident;

        /// <summary>現在の地形の診断値を返します。地形が未初期化なら既定値(IsSettledはfalse)です。</summary>
        public EarthToMoonTerrainDiagnostics Diagnostics=>EarthToMoonTerrainDiagnostics.Read(this.m_Terrain);

        /// <summary>EarthToMoonSceneBuilderから、月面に必要なAsset参照を設定します。</summary>
        /// <param name="streamingSettings">パックの読み込みの設定(Moon デモの MoonStreamingSettings.asset)。</param>
        /// <param name="terrainMaterial">VGの地形の材質(LunarTerrainVG.vgshaderを使うLunarTerrain.mat)。</param>
        /// <param name="rockMaterial">岩の材質の元(LunarRockLitを使うLunarSurface.mat)。実行時に複製して_E2LunarRock=1にします。</param>
        /// <param name="viewer">Main CameraのLogical Transform。MoonRootと同じ親空間である必要があります。</param>
        /// <param name="regionalHeight">0N/0EのSLDEM 344x344 float32メートル。</param>
        /// <param name="regionalDataHash">regionalHeightのsha256。</param>
        /// <param name="rockShapes">岩の型(Tools/PrepareEarthToMoonRocks.pyのmoon-rock-shapes.json)。nullなら20面体です。</param>
        public void Configure(MoonStreamingSettings streamingSettings,Material terrainMaterial,Material rockMaterial,L.Transform viewer,TextAsset regionalHeight,string regionalDataHash,TextAsset rockShapes){
            this.m_StreamingSettings=streamingSettings;this.m_Material=terrainMaterial;this.m_RockMaterial=rockMaterial;this.m_Viewer=viewer;
            this.m_RegionalHeight=regionalHeight;this.m_RegionalDataHash=regionalDataHash;this.m_RockShapes=rockShapes;
        }

        private void Start(){
            if(this.m_StreamingSettings==null||this.m_Material==null||this.m_RockMaterial==null||this.m_Viewer==null||this.m_RegionalHeight==null||string.IsNullOrWhiteSpace(this.m_RegionalDataHash)){
                SurfaceVerificationLog.Error("[EarthToMoon] 月面の参照が不足しています。EarthToMoonSceneBuilderを実行してください。");
                this.enabled=false;
                return;
            }
            this.m_Terrain=this.GetComponent<PlanetHeightTerrainSource>();
            if(this.m_Terrain==null||this.GetComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>()==null){
                SurfaceVerificationLog.Error("[EarthToMoon] MoonRootにPlanetHeightTerrainSourceとOmniPlanetPlacementがありません。EarthToMoonSceneBuilderを実行してください。");
                this.enabled=false;
                return;
            }
            // パック(Moon デモと同じ)の読み込み。取得・展開は StreamingBehaviour が毎フレーム進める。
            this.m_Streaming=MoonStreaming.Create(this.m_StreamingSettings);
            StreamingBehaviour driver=this.GetComponent<StreamingBehaviour>();
            if(driver==null){driver=this.gameObject.AddComponent<StreamingBehaviour>();}
            driver.Attach(this.m_Streaming.Host,this.m_Streaming.FrameBudget);
            this.m_Connector=this.GetComponent<StreamedTerrainConnector>();
            if(this.m_Connector==null){this.m_Connector=this.gameObject.AddComponent<StreamedTerrainConnector>();}
            this.m_Connector.Connect(this.m_Terrain,this.m_Streaming.Host,MoonDefinition.HeightLayer,MoonDefinition.PackMaximumLevel);
            this.m_Resident=new ResidentCellHeights(this.m_Streaming.Host,MoonDefinition.HeightLayer,ResidentLevel,MoonDefinition.HeightMaximumMeters);

            float[] regional=this.m_RegionalHeight.GetData<float>().ToArray();
            var streamed=new StreamedPlanetHeightProvider(this.m_Connector.Source,MoonDefinition.HeightMaximumMeters);
            // Cellを作る正本(届いていない所は NaN で、偽の高さで作らない)と、接地・岩の正本(届いていない所は常駐する粗い層で答える)。
            this.m_CellHeights=CreateHeightSource(streamed,regional,this.m_RegionalDataHash,out _);
            this.m_QueryHeights=CreateHeightSource(new PlanetFallbackHeightProvider(streamed,this.m_Resident),regional,this.m_RegionalDataHash,out this.m_QueryGrading);

            // 色: Moon デモと同じパックの色タイルを Cell ごとに読み(届くまでは材質の月全体の画像)、色画像より細かい帯域に色のゆらぎを掛ける
            // (降下中の見え方を SolarSystem と同じ VG の部品で描く。シードは月の共通の値)。タイルの配列は材質の複製に置く(元の材質の資産を書き換えない)。
            this.m_Tiles=new CellTileCache(MoonDefinition.TileCacheSlices,MoonDefinition.AlbedoTileSize);
            this.m_Connector.ConnectTiles(this.m_Streaming.Host,MoonDefinition.AlbedoLayer,MoonDefinition.AlbedoMaximumLevel,this.m_Tiles,MoonDefinition.AlbedoBorder);
            // 生成クレーターの陰影(VG の PlanetCraters.hlsl)へ、高さと同じクレーターの場の Cell ごとの値を渡す。
            var color=new PlanetNoiseColorSource(this.m_Connector.Tiles,RadiusMeters,MoonDefinition.AlbedoSourceMeters,ColorNoiseStrength,
                BodySurfaceProfiles.Moon.ColorSeed,this.m_Terrain.PoolCapacity);
            this.m_Terrain.CellProperties=new PlanetCraterShadingSource(color,this.m_CellHeights.Field,this.m_Terrain.PoolCapacity);
            this.m_TerrainMaterialInstance=new Material(this.m_Material){name=this.m_Material.name+" (Instance)"};
            this.m_TerrainMaterialInstance.SetTexture(TilesId,this.m_Tiles.Texture);
            this.m_Terrain.Material=this.m_TerrainMaterialInstance;
            this.m_Terrain.BuildMillisecondsPerFrame=this.m_BudgetOverride.HasValue?(float)this.m_BudgetOverride.Value:DefaultBuildMilliseconds;
            this.m_Terrain.WorkerCount=TerrainWorkerCount();
            this.m_Terrain.Configure(this.m_CellHeights,(float)RadiusMeters,MaximumLevel,TargetPixels);
            this.m_Rocks=this.GetComponent<EarthToMoonMoonRocks>();
            if(this.m_Rocks==null){this.m_Rocks=this.gameObject.AddComponent<EarthToMoonMoonRocks>();}
            // 岩は接地と同じ正本と、重ね書きの層の岩を置く重み(地ならしでは 0)を使う。分布とシードは月の共通の値。
            PlanetLayeredHeightProvider grading=this.m_QueryGrading;
            this.m_Rocks.Initialize(this.m_QueryHeights,d=>grading.SampleHeightBlend(d.X,d.Y,d.Z).ScatterWeight,RadiusMeters,BodySurfaceProfiles.Moon.Rocks,
                this.m_RockMaterial,this.m_Viewer,ParseRockShapes(this.m_RockShapes));
            SurfaceVerificationLog.Info("[EarthToMoonMoon] VG terrain: Moon packs (level "+MoonDefinition.PackMaximumLevel+", resident level "+ResidentLevel+") + SLDEM + detail/regolith + grading + generated craters.");
        }

        private string m_ReportedReason;
        private int m_IdleFrames;
        private void Update(){
            if(this.m_Terrain==null){return;}
            this.m_Resident?.Tick();
            // 視点の真下の細かい格子を確保し続ける(接地・岩が読む。Cell を作らない利用者は毎フレーム確保を更新する)。
            if(this.m_Connector?.Source!=null&&this.m_Viewer!=null&&
               EarthToMoonMath.TryToLocal(this.m_Viewer.LocalPosition,this.GetComponent<L.Transform>(),out double x,out double y,out double z)){
                double length=Math.Sqrt(x*x+y*y+z*z);
                if(length>0){this.m_Connector.Source.RequestGridAt(x/length,y/length,z/length,1f);}
            }
            // VGが月を描けない理由(Rendererに描画Featureが無い・非対応のAPI・buffer不足など)を、変わったときに1回だけ警告へ出します。
            string reason=this.m_Terrain.LastError;
            Camera camera=Camera.main;
            if(string.IsNullOrEmpty(reason)&&camera!=null){reason=this.m_Terrain.UnsupportedReason(camera);}
            // 描画Featureが無いRendererでは、Cellの選択が一度も走らず(使っているslotが0のまま)、理由も記録されません。
            if(string.IsNullOrEmpty(reason)&&this.m_Terrain.UsedSlots==0&&++this.m_IdleFrames==300){reason="Cellが一度も選ばれません。使っているRendererにVGの描画Feature(Virtual Geometry)があるか確認してください。";}
            if(string.IsNullOrEmpty(reason)||reason==this.m_ReportedReason){return;}
            this.m_ReportedReason=reason;
            Debug.LogWarning("[EarthToMoonMoon] VG: "+reason,this);
        }

        private void OnDestroy(){
            this.m_Resident?.Dispose();this.m_Resident=null;
            if(this.m_Terrain!=null&&this.m_Terrain.CellProperties is PlanetCraterShadingSource){this.m_Terrain.CellProperties=null;}
            this.m_Connector?.Disconnect();
            this.m_Tiles?.Dispose();this.m_Tiles=null;
            if(this.m_TerrainMaterialInstance!=null){Destroy(this.m_TerrainMaterialInstance);this.m_TerrainMaterialInstance=null;}
            this.m_Streaming?.Dispose();this.m_Streaming=null;
        }

        /// <summary>
        /// 地形のCellを作る1フレームの予算(ミリ秒)を一時的に変えます(EarthToMoonEarthSurface.OverrideUpdateBudgetと同じ使い方)。
        /// 再生開始前の待機・受入撮影・録画のロックステップの間だけ上げ、nullで既定値(<see cref="DefaultBuildMilliseconds"/>)へ戻します。収束後の形状は予算に依存しません。
        /// </summary>
        public void OverrideUpdateBudget(double? milliseconds){
            double value=DefaultBuildMilliseconds;
            if(milliseconds.HasValue){value=milliseconds.Value;}
            if(!double.IsFinite(value)||value<=0){throw new ArgumentOutOfRangeException(nameof(milliseconds));}
            this.m_BudgetOverride=milliseconds;
            if(this.m_Terrain!=null){this.m_Terrain.BuildMillisecondsPerFrame=(float)value;}
        }

        /// <summary>現在のCellを作る予算(ミリ秒)です。</summary>
        public double UpdateBudgetMilliseconds{get{
            if(this.m_BudgetOverride.HasValue){return this.m_BudgetOverride.Value;}
            return DefaultBuildMilliseconds;
        }}

        /// <summary>岩の複製材質だけ1にするLunarSurfaceLitのプロパティです。</summary>
        public const string RockFlagProperty="_E2LunarRock";

        [Serializable]
        private sealed class RockShapeFile{
            public float[] flat=Array.Empty<float>();
        }
        /// <summary>岩の型(12頂点x3成分の平らな配列)を読みます。nullまたは空ならnull(20面体)です。</summary>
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

        /// <summary>接地・岩が使う地形の正本です(生成クレーターの凹みを含みます。届いていない所は常駐する粗い層で答えます)。Start前はnullです。</summary>
        public PlanetCraterHeightProvider HeightSource=>this.m_QueryHeights;
        /// <summary>VGのCellを作る地形の正本です(届いていない所は NaN)。Start前はnullです。</summary>
        public PlanetCraterHeightProvider CellHeightSource=>this.m_CellHeights;

        /// <summary>SLDEM(局所の実測標高)を使う範囲の半幅とフェザー(m)。344x344の格子(±10.15km)の内側です。生成クレーターの大きさの分担(EarthToMoonMoonFrame)と同じ値です。</summary>
        public const double RegionalHalfMeters=EarthToMoonMoonFrame.RealHalfMeters,RegionalFeatherMeters=EarthToMoonMoonFrame.RealFeatherMeters;
        /// <summary>SLDEM が表せる最短の波長(m、格子の間隔の 2 倍)。SLDEM の範囲では、これより長い波の手続きの細部を足しません。</summary>
        public static double RegionalResolvedWavelengthMeters=>2*RadiusMeters*Math.PI/180/RegionalPixelsPerDegree;

        /// <summary>
        /// 月面の高さの正本を組み立てます。basis は月全体の標高(パック。VG の向き)で、複数のスレッドから呼べること。
        /// 重ねる順: SLDEM(低周波の置き換え) → 細部・砂(Moon デモと同じ値とシード) → SLDEM の範囲で長い波を引く → 地ならし → 生成クレーター。
        /// </summary>
        /// <param name="regional">0N/0E の SLDEM(344×344、行は北から南、列は西から東の float32 メートル)。</param>
        /// <param name="grading">地ならしの層まで(クレーターを含まない)。岩を置く重みに使います。</param>
        public static PlanetCraterHeightProvider CreateHeightSource(IPlanetHeightProvider basis,float[] regional,string regionalDataHash,out PlanetLayeredHeightProvider grading){
            if(basis==null){throw new ArgumentNullException(nameof(basis));}
            if(regional==null||regional.Length!=RegionalSize*RegionalSize){throw new ArgumentException("SLDEMの寸法が不正です。");}
            if(string.IsNullOrWhiteSpace(regionalDataHash)){throw new ArgumentException("SLDEMの内容hashが必要です。");}
            double radius=RadiusMeters;
            double Regional(double east,double north){
                double column=(RegionalSize-1)*0.5+east/radius*180/Math.PI*RegionalPixelsPerDegree,row=(RegionalSize-1)*0.5-north/radius*180/Math.PI*RegionalPixelsPerDegree;
                column=Math.Clamp(column,0,RegionalSize-1);row=Math.Clamp(row,0,RegionalSize-1);
                int x0=(int)Math.Floor(column),y0=(int)Math.Floor(row),x1=Math.Min(x0+1,RegionalSize-1),y1=Math.Min(y0+1,RegionalSize-1);
                double u=column-x0,v=row-y0;
                double a=regional[y0*RegionalSize+x0]*(1-u)+regional[y0*RegionalSize+x1]*u;
                double b=regional[y1*RegionalSize+x0]*(1-u)+regional[y1*RegionalSize+x1]*u;
                return a*(1-v)+b*v;
            }
            // SLDEM は格子のほぼ全体(±9.5km)を使い、直径250m以上の実際のクレーターを凹みとして見せます(それより小さいものは生成クレーター)。
            var sldem=new PlanetLocalHeightOverride(radius,EarthToMoonMoonFrame.Up,EarthToMoonMoonFrame.East,
                RegionalHalfMeters,RegionalHalfMeters,RegionalFeatherMeters,Regional,20000,"sldem-grid344-ppd512-v1|"+regionalDataHash,false,RegionalResolvedWavelengthMeters);
            var measured=new PlanetLayeredHeightProvider(basis,sldem);
            BodySurfaceProfile moon=BodySurfaceProfiles.Moon;
            double cutoff=2*MoonDefinition.QuadArcMeters(MoonDefinition.PackMaximumLevel);
            var detail=new PlanetAmplifiedHeightProvider(measured,radius,cutoff,moon.DetailAmplitudeMeters,moon.DetailHurst,MoonDefinition.MinimumWavelengthMeters,moon.DetailSeed);
            var regolith=new PlanetAmplifiedHeightProvider(detail,radius,moon.RegolithWavelengthMeters,moon.RegolithAmplitudeMeters,moon.RegolithHurst,MoonDefinition.MinimumWavelengthMeters,moon.RegolithSeed);
            var natural=new PlanetDetailBandSuppression(regolith,sldem);
            // 施設造成だけが最後に細部も平坦化します(基地の面は到着地点の実測標高)。
            var pad=new PlanetLocalHeightOverride(radius,EarthToMoonMoonFrame.Up,EarthToMoonMoonFrame.East,
                EarthToMoonMoonFrame.PadHalfEast,EarthToMoonMoonFrame.PadHalfNorth,EarthToMoonMoonFrame.PadFeather,
                (x,z)=>EarthToMoonRideModel.MoonAnchorElevation,20000,FormattableString.Invariant($"arrival-grade-v1|{EarthToMoonRideModel.MoonAnchorElevation:R}"),true);
            grading=new PlanetLayeredHeightProvider(natural,pad);
            // 平面座標の尺度は、シェーダーへ渡す到着地点の月面半径(EarthToMoonIslandShadingの_E2MoonUp.w)と同じです。
            double planeRadius=EarthToMoonMath.Read(EarthToMoonMath.MoonRadius)+EarthToMoonRideModel.MoonAnchorElevation;
            // 生成クレーター(月全体の共通部品)。造成面の上では重み 0(shader の natural と同じ)。
            return PlanetCraterHeightProvider.Create(grading,EarthToMoonMoonFrame.CreateCraterField(),MinimumMeshSpacingMeters,
                d=>EarthToMoonMoonFrame.NaturalWeight(d,planeRadius));
        }

        /// <summary>共通Logical親空間のカメラ位置を、回転した月面の標高+clearance(メートル)以上へ拘束します。足元の高さが届いていなければ、位置を変えません。</summary>
        public L.Vector3 ClampParentSpacePosition(L.Vector3 position,double clearance){
            var pose=this.GetComponent<L.Transform>();
            PlanetDouble3 point=this.ToLocalSurfacePosition(position,pose);
            double length=point.Length;
            if(length==0||this.m_QueryHeights==null){return position;}
            PlanetDouble3 unit=point/length;
            double ground=this.m_QueryHeights.SampleHeightMeters(unit.X,unit.Y,unit.Z,0);
            if(!double.IsFinite(ground)){return position;}
            double target=RadiusMeters+ground+clearance;
            if(length>=target){return position;}
            // 親空間でのdeltaを拡大するだけなので、巨大な絶対座標をfloatへ変換しません。
            var delta=EarthToMoonMath.Subtract(position,pose.LocalPosition);
            return EarthToMoonMath.Add(pose.LocalPosition,EarthToMoonMath.Scale(delta,EarthToMoonMath.Number(target/length)));
        }

        /// <summary>描画・岩・接地と同じ地形正本から、親空間位置の地表クリアランスをメートルで返します。足元の高さが届いていなければ NaN です。</summary>
        public double GetSurfaceClearanceMeters(L.Vector3 position){
            PlanetDouble3 point=this.ToLocalSurfacePosition(position,this.GetComponent<L.Transform>());
            double length=point.Length;
            if(length==0){throw new InvalidOperationException("月中心では地表クリアランスを定義できません。");}
            if(this.m_QueryHeights==null){return double.NaN;}
            PlanetDouble3 unit=point/length;
            return length-(RadiusMeters+this.m_QueryHeights.SampleHeightMeters(unit.X,unit.Y,unit.Z,0));
        }

        /// <summary>方向を維持し、描画と同じ地表から指定距離(メートル)の親空間位置へ投影します。歩行モードの接地に使います。</summary>
        public L.Vector3 SetParentSpaceSurfaceClearance(L.Vector3 position,double clearance){
            var pose=this.GetComponent<L.Transform>();
            PlanetDouble3 point=this.ToLocalSurfacePosition(position,pose);
            double length=point.Length;
            if(length==0){throw new InvalidOperationException("月中心では地表位置へ投影できません。");}
            if(this.m_QueryHeights==null){throw new InvalidOperationException("月面の高さがまだ準備できていません。");}
            PlanetDouble3 projected=PlanetHeightClearance.SetClearanceMeters(point,this.m_QueryHeights,RadiusMeters,clearance);
            var delta=EarthToMoonMath.Subtract(position,pose.LocalPosition);
            return EarthToMoonMath.Add(pose.LocalPosition,EarthToMoonMath.Scale(delta,EarthToMoonMath.Number(projected.Length/length)));
        }

        private readonly Plane[] m_PredictionPlanes=new Plane[6];
        /// <summary>先読みが選んでよい、生成済みの Cell から先の段数(<see cref="PlanetLayerSource.PredictionLevelsBeyondGenerated"/>)。</summary>
        public const int PrefetchLevelsBeyondGenerated=1;
        /// <summary>
        /// 台本の先の視点(<paramref name="position"/>・<paramref name="rotation"/>、カメラと同じ親空間)で見える Cell を、低い優先度で前もって作らせます
        /// (VG の <see cref="PlanetLayerSource.Predict"/>。今見えている Cell の要求より後に回り、Cell の置き場の 1 割までしか使いません)。
        /// 降下では 2 秒ごとに見える Cell が 1 段細かいものへ替わるので、その場で頼むと作り終わるまで粗い Cell が残ります。
        /// 描画・選択の履歴は変えません。先の視点が作れない(変換できない、カメラの大きさが 0)ときは何もしません。
        /// </summary>
        public PlanetPredictionResult Prefetch(L.Vector3 position,L.Quaternion rotation,Camera camera,double secondsAhead){
            if(this.m_Terrain==null||this.m_Terrain.Selector==null||camera==null||camera.scaledPixelHeight<1||camera.scaledPixelWidth<1){return default;}
            var pose=this.GetComponent<L.Transform>();
            if(!EarthToMoonMath.TryToLocal(position,pose,out double x,out double y,out double z)){return default;}
            // 向きは float で足りる(位置は Logical のまま選択へ渡す)。
            Quaternion local=Quaternion.Inverse(EarthToMoonMath.UnityRotation(pose.LocalRotation))*EarthToMoonMath.UnityRotation(rotation);
            float near=Mathf.Max(.001f,camera.nearClipPlane);
            float far=Mathf.Max(near*2,(float)(Math.Sqrt(x*x+y*y+z*z)+RadiusMeters*3));
            float aspect=(float)camera.scaledPixelWidth/camera.scaledPixelHeight;
            Matrix4x4 projection=Matrix4x4.Perspective(camera.fieldOfView,aspect,near,far);
            GeometryUtility.CalculateFrustumPlanes(projection,this.m_PredictionPlanes);
            float scale=camera.scaledPixelHeight/(2*Mathf.Tan(camera.fieldOfView*Mathf.Deg2Rad*.5f));
            // 月ローカル → カメラ空間(Unity のカメラ空間は -Z が前)。カメラは原点。
            Matrix4x4 toCamera=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.Rotate(Quaternion.Inverse(local));
            var view=new PlanetSelectionView(EarthToMoonMath.Local(x,y,z),this.m_Terrain.Selector.LogicalRadius,toCamera,Vector3.zero,1,this.m_PredictionPlanes,scale,near,false,true);
            this.m_Terrain.PredictionEnabled=true;
            // 月の高さの供給元は Cell ごとの高さの範囲を返さないので、生成済みの Cell の 1 段先までに限る(限らないと最も細かい段まで選ぶ)。
            this.m_Terrain.PredictionLevelsBeyondGenerated=PrefetchLevelsBeyondGenerated;
            return this.m_Terrain.Predict(in view,(float)(1/(1+Math.Max(0,secondsAhead))));
        }

        /// <summary>先読みの要求を取り消します(シーク・自由視点・再生の停止)。作り終わった Cell は消しません。</summary>
        public void CancelPrefetch(){this.m_Terrain?.CancelPrediction();}

        private PlanetDouble3 ToLocalSurfacePosition(L.Vector3 position,L.Transform pose){
            if(!EarthToMoonMath.TryToLocal(position,pose,out double x,out double y,out double z)){throw new InvalidOperationException("月ローカル座標へ変換できません。");}
            return new PlanetDouble3(x,y,z);
        }
    }
}
