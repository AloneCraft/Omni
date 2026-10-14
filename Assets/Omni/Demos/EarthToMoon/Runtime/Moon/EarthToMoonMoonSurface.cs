using System;
using Omni.PlanetSurface;
using UnityEngine;
using global::VirtualGeometry.World;
using L=Omni.Logical;

namespace Omni.EarthToMoon{
    /// <summary>
    /// EarthToMoon.unityのMoonRootに付き、NASA標高(全球LOLAと0N/0EのSLDEM)と造成・生成クレーターの高さ正本(EarthToMoonMoonHeightSource)を、
    /// VG(Virtual Geometry)の地形(PlanetHeightTerrainSource)へ接続して月を描きます。同じMoonRootに付けるPlanetHeightTerrainSource・OmniPlanetPlacementが
    /// Cellの選択・配置・描画を、近くの岩はEarthToMoonMoonRocksが受け持ち、ここは高さの正本(描画・接地・岩が共有)と両者の組み立てを持ちます。
    /// 旧PlanetSurfaceLodの分割(と準備前の低分割の球MoonFallback_*)は使いません。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EarthToMoonMoonSurface:MonoBehaviour,Omni.BatchRendering.IRadialBatchMaterialDependencyProvider{
        /// <summary>SLDEM局所グリッドの一辺の画素数です。</summary>
        private const int RegionalSize=344;
        /// <summary>VGのCell(cube-sphereの四分木)の最大階層(月で1辺が約16 cm、頂点の間隔が約2.5 mm)と、1画素あたりの目標のCellの大きさ(画素)。</summary>
        public const int MaximumLevel=24;
        public const float TargetPixels=4f;
        /// <summary>Cellの頂点を作る1フレームの既定の予算(ミリ秒)。待機・受入・録画のロックステップが<see cref="OverrideUpdateBudget"/>で上げます。</summary>
        public const float DefaultBuildMilliseconds=4f;
        [SerializeField]private PlanetSurfaceDefinition m_Definition;
        [SerializeField]private Material m_Material;
        [SerializeField]private Material m_RockMaterial;
        [SerializeField]private L.Transform m_Viewer;
        [SerializeField]private TextAsset m_RegionalHeight;
        [SerializeField]private string m_RegionalDataHash;
        [SerializeField]private TextAsset m_RockShapes;
        private PlanetHeightTerrainSource m_Terrain;
        private EarthToMoonMoonRocks m_Rocks;
        private IProceduralSurfaceHeightSource m_HeightSource;
        private double? m_BudgetOverride;

        /// <summary>VGの地形の材質と岩の材質の元をビルド時BRG依存収集へ公開します(岩は実行時に複製します)。</summary>
        public void CollectBatchMaterialDependencies(System.Collections.Generic.List<Material> destination){
            if(this.m_RockMaterial!=null){destination.Add(this.m_RockMaterial);}
        }

        /// <summary>VGの地形のCellを作る供給元(MoonRootのPlanetHeightTerrainSource)。Start前はnullです。</summary>
        public PlanetHeightTerrainSource Terrain=>this.m_Terrain;
        /// <summary>近くの岩。Start前はnullです。</summary>
        public EarthToMoonMoonRocks Rocks=>this.m_Rocks;
        public double RadiusMeters=>this.m_Definition.RadiusMeters;

        /// <summary>地形の描画の診断値です(HUD・自動検証・受入が使います)。</summary>
        public readonly struct TerrainDiagnostics{
            /// <summary>描いているCellの最も深い階層。</summary>
            public readonly int DeepestLevel;
            /// <summary>描いているCellの数。</summary>
            public readonly int DrawnCells;
            /// <summary>選ばれたのにまだ頂点を作れていないCellの数。</summary>
            public readonly int NotReadyCells;
            /// <summary>頂点を作っている最中のCellの数。</summary>
            public readonly int CellsInFlight;
            public TerrainDiagnostics(int deepestLevel,int drawnCells,int notReadyCells,int cellsInFlight){this.DeepestLevel=deepestLevel;this.DrawnCells=drawnCells;this.NotReadyCells=notReadyCells;this.CellsInFlight=cellsInFlight;}
            /// <summary>選ばれたCellがすべて描ける状態で、作っているCellも無い(これ以上細かくならない)か。</summary>
            public bool IsSettled=>this.DrawnCells>0&&this.NotReadyCells==0&&this.CellsInFlight==0;
        }

        /// <summary>現在の地形の診断値を返します。地形が未初期化なら既定値(IsSettledはfalse)です。</summary>
        public TerrainDiagnostics Diagnostics{
            get{
                if(this.m_Terrain==null){return default;}
                int deepest=0;
                var selected=this.m_Terrain.LastSelected;
                for(int i=0;i<selected.Count;i++){if(selected[i].Level>deepest){deepest=selected[i].Level;}}
                return new TerrainDiagnostics(deepest,this.m_Terrain.LastDrawnCells,this.m_Terrain.LastNotReadyCells,this.m_Terrain.CellsInFlight);
            }
        }

        /// <summary>EarthToMoonSceneBuilderから、月面に必要なAsset参照を設定します。</summary>
        /// <param name="definition">旧EarthToMoonのMoonProcedural.asset(共有)。</param>
        /// <param name="terrainMaterial">VGの地形の材質(LunarTerrainVG.vgshaderを使うLunarTerrain.mat)。</param>
        /// <param name="rockMaterial">岩の材質の元(LunarSurfaceLitを使うLunarSurface.mat)。実行時に複製して_E2LunarRock=1にします。</param>
        /// <param name="viewer">Main CameraのLogical Transform。MoonRootと同じ親空間である必要があります。</param>
        /// <param name="regionalHeight">0N/0EのSLDEM 344x344 float32メートル。</param>
        /// <param name="regionalDataHash">regionalHeightのsha256。</param>
        /// <param name="rockShapes">岩の型(Tools/PrepareEarthToMoonRocks.pyのmoon-rock-shapes.json)。nullなら20面体です。</param>
        public void Configure(PlanetSurfaceDefinition definition,Material terrainMaterial,Material rockMaterial,L.Transform viewer,TextAsset regionalHeight,string regionalDataHash,TextAsset rockShapes){
            this.m_Definition=definition;this.m_Material=terrainMaterial;this.m_RockMaterial=rockMaterial;this.m_Viewer=viewer;
            this.m_RegionalHeight=regionalHeight;this.m_RegionalDataHash=regionalDataHash;this.m_RockShapes=rockShapes;this.m_HeightSource=null;
        }

        private void Start(){
            if(this.m_Definition==null||this.m_Material==null||this.m_RockMaterial==null||this.m_Viewer==null||
               this.m_Definition.BaseHeight==null||this.m_RegionalHeight==null){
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
            IProceduralSurfaceHeightSource source=this.HeightSource;
            this.m_Terrain.Material=this.m_Material;
            this.m_Terrain.BuildMillisecondsPerFrame=this.m_BudgetOverride.HasValue?(float)this.m_BudgetOverride.Value:DefaultBuildMilliseconds;
            // 標高データはmain threadで取り出し、スレッドごとの高さ正本(同じ読み取り専用データを共有)をワーカーが作る。
            var globalData=this.m_Definition.BaseHeight.GetData<float>();
            var regionalData=this.m_RegionalHeight.GetData<float>();
            int heightWidth=this.m_Definition.HeightWidth,heightRows=this.m_Definition.HeightHeight;
            double radius=this.m_Definition.RadiusMeters;
            SurfaceGenerationSettings generation=this.m_Definition.Generation;
            string hash=this.m_RegionalDataHash;
            double spacing=SurfaceQualityProfile.Current().MinimumMeshSpacingMeters;
            this.m_Terrain.Configure(new EarthToMoonMoonHeightProvider(()=>CreateHeightSource(globalData,regionalData,heightWidth,heightRows,radius,generation,hash,spacing),source.MaximumAbsoluteHeightMeters),(float)radius,MaximumLevel,TargetPixels);
            this.m_Rocks=this.GetComponent<EarthToMoonMoonRocks>();
            if(this.m_Rocks==null){this.m_Rocks=this.gameObject.AddComponent<EarthToMoonMoonRocks>();}
            this.m_Rocks.Initialize(source,this.m_Definition,this.m_RockMaterial,this.m_Viewer,ParseRockShapes(this.m_RockShapes));
            SurfaceVerificationLog.Info("[EarthToMoonMoon] VG terrain: measured base + regional/facility overrides + generated craters; viewer-following cells.");
        }

        private string m_ReportedReason;
        private int m_IdleFrames;
        /// <summary>VGが月を描けない理由(Rendererに描画Featureが無い・非対応のAPI・buffer不足など)を、変わったときに1回だけ警告へ出します。</summary>
        private void Update(){
            if(this.m_Terrain==null){return;}
            string reason=this.m_Terrain.LastError;
            Camera camera=Camera.main;
            if(string.IsNullOrEmpty(reason)&&camera!=null){reason=this.m_Terrain.UnsupportedReason(camera);}
            // 描画Featureが無いRendererでは、Cellの選択が一度も走らず(使っているslotが0のまま)、理由も記録されません。
            if(string.IsNullOrEmpty(reason)&&this.m_Terrain.UsedSlots==0&&++this.m_IdleFrames==300){reason="Cellが一度も選ばれません。使っているRendererにVGの描画Feature(Virtual Geometry)があるか確認してください。";}
            if(string.IsNullOrEmpty(reason)||reason==this.m_ReportedReason){return;}
            this.m_ReportedReason=reason;
            Debug.LogWarning("[EarthToMoonMoon] VG: "+reason,this);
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

        /// <summary>描画・岩・接地が共有する同一の地形です(生成クレーターの凹みを含みます。EarthToMoonMoonHeightSource)。</summary>
        public IProceduralSurfaceHeightSource HeightSource{
            get{
                if(this.m_HeightSource==null){this.m_HeightSource=CreateHeightSource(this.m_Definition,this.m_RegionalHeight,this.m_RegionalDataHash);}
                return this.m_HeightSource;
            }
        }

        /// <summary>SLDEM(局所の実測標高)を使う範囲の半幅とフェザー(m)。344x344の格子(±10.15km)の内側です。生成クレーターの大きさの分担(EarthToMoonCraterField)と同じ値です。</summary>
        public const double RegionalHalfMeters=EarthToMoonCraterField.RealHalfMeters,RegionalFeatherMeters=EarthToMoonCraterField.RealFeatherMeters;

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
            return CreateHeightSource(global,regional,width,rows,definition.RadiusMeters,definition.Generation,regionalDataHash,minimumSpacingMeters);
        }

        /// <summary>
        /// 標高データ(読み取り専用のNativeArray)から高さ正本を作ります。Unityのオブジェクトを触らないので、データを事前にmain threadで取り出せば、
        /// ワーカースレッドからも呼べます(<see cref="EarthToMoonMoonHeightProvider"/>がスレッドごとに1つ作ります)。
        /// </summary>
        public static IProceduralSurfaceHeightSource CreateHeightSource(Unity.Collections.NativeArray<float> global,Unity.Collections.NativeArray<float> regional,int width,int rows,double radius,SurfaceGenerationSettings generation,string regionalDataHash,double minimumSpacingMeters){
            if(global.Length!=(long)width*rows||regional.Length!=RegionalSize*RegionalSize){throw new ArgumentException("NASA標高寸法が不正です。");}
            var grid=new SphericalHeightGrid(width,rows,(x,y)=>global[y*width+x],20000);
            var natural=new ConstrainedSurfaceEvaluator(grid,radius,generation);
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
                new LocalSurfaceHeightOverride(radius,EarthToMoonMoonHeightSource.Up,EarthToMoonMoonHeightSource.East,
                    RegionalHalfMeters,RegionalHalfMeters,RegionalFeatherMeters,Regional,20000,"sldem-grid344-ppd512-v1|"+regionalDataHash,false)
                },new ISurfaceHeightOverride[]{
                new LocalSurfaceHeightOverride(radius,EarthToMoonMoonHeightSource.Up,EarthToMoonMoonHeightSource.East,
                    EarthToMoonCraterField.PadHalfEast,EarthToMoonCraterField.PadHalfNorth,EarthToMoonCraterField.PadFeather,
                    (x,z)=>EarthToMoonRideModel.MoonAnchorElevation,20000,
                    FormattableString.Invariant($"arrival-grade-v1|{EarthToMoonRideModel.MoonAnchorElevation:R}"),true)});
            // 平面座標の尺度は、シェーダーへ渡す到着地点の月面半径(EarthToMoonIslandShadingの_E2MoonUp.w)と同じです。
            double planeRadius=EarthToMoonMath.Read(EarthToMoonMath.MoonRadius)+EarthToMoonRideModel.MoonAnchorElevation;
            return new EarthToMoonMoonHeightSource(layered,planeRadius,minimumSpacingMeters);
        }

        /// <summary>共通Logical親空間のカメラ位置を、回転した月面の標高+clearance(メートル)以上へ拘束します。</summary>
        public L.Vector3 ClampParentSpacePosition(L.Vector3 position,double clearance){
            var pose=this.GetComponent<L.Transform>();
            SurfaceVector point=this.ToLocalSurfacePosition(position,pose);
            if(point.Length==0){return position;}
            var constrained=SurfaceHeightContact.ClampRadius(point,this.HeightSource,this.m_Definition.RadiusMeters,clearance);
            if(constrained.Length<=point.Length){return position;}
            // 親空間でのdeltaを拡大するだけなので、巨大な絶対座標をfloatへ変換しません。
            var delta=EarthToMoonMath.Subtract(position,pose.LocalPosition);
            return EarthToMoonMath.Add(pose.LocalPosition,EarthToMoonMath.Scale(delta,EarthToMoonMath.Number(constrained.Length/point.Length)));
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
            var delta=EarthToMoonMath.Subtract(position,pose.LocalPosition);
            return EarthToMoonMath.Add(pose.LocalPosition,EarthToMoonMath.Scale(delta,EarthToMoonMath.Number(projected.Length/point.Length)));
        }

        private SurfaceVector ToLocalSurfacePosition(L.Vector3 position,L.Transform pose){
            if(!EarthToMoonMath.TryToLocal(position,pose,out double x,out double y,out double z)){throw new InvalidOperationException("月ローカル座標へ変換できません。");}
            return new SurfaceVector(x,y,z);
        }
    }
}
