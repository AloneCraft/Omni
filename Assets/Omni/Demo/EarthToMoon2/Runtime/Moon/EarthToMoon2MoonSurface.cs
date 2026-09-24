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
        [SerializeField]private MeshRenderer[] m_LegacyRenderers=Array.Empty<MeshRenderer>();
        private PlanetSurfaceLod m_Lod;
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
        /// <param name="material">EarthToMoonのMoonProcedural.mat(共有・BRG sidecar登録済み)。</param>
        /// <param name="viewer">Main CameraのLogical Transform。MoonRootと同じ親空間である必要があります。</param>
        /// <param name="regionalHeight">0N/0EのSLDEM 344x344 float32メートル。</param>
        /// <param name="regionalDataHash">regionalHeightのsha256。高さキャッシュの識別に使います。</param>
        /// <param name="detailShader">SurfaceDetail.compute。</param>
        /// <param name="legacyRenderers">LOD準備前に表示する旧月面Renderer。</param>
        public void Configure(PlanetSurfaceDefinition definition,Material material,L.Transform viewer,TextAsset regionalHeight,string regionalDataHash,ComputeShader detailShader,MeshRenderer[] legacyRenderers){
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
            this.m_Lod.Initialize(this.m_Definition,this.m_Material,this.m_Viewer,source,this.m_LegacyRenderers,null,false,
                SurfaceQualityProfile.Current(),this.m_DetailShader,(long)RegionalSize*RegionalSize*4);
            SurfaceVerificationLog.Info("[EarthToMoon2Moon] measured base + procedural detail + regional/facility overrides; viewer-following LOD.");
        }

        /// <summary>描画・岩・接地が共有する同一の地形です。</summary>
        public IProceduralSurfaceHeightSource HeightSource{
            get{
                if(this.m_HeightSource==null){this.m_HeightSource=CreateHeightSource(this.m_Definition,this.m_RegionalHeight,this.m_RegionalDataHash);}
                return this.m_HeightSource;
            }
        }

        /// <summary>NASAの読み取り専用ビューを使用し、全球66MB・局所0.47MBの配列複製を作りません。</summary>
        public static IProceduralSurfaceHeightSource CreateHeightSource(PlanetSurfaceDefinition definition,TextAsset regionalHeight,string regionalDataHash){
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
            return new LayeredSurfaceHeightSource(natural,new ISurfaceHeightOverride[]{
                new LocalSurfaceHeightOverride(radius,new SurfaceVector(0,1,0),new SurfaceVector(1,0,0),
                    256,256,64,Regional,20000,"sldem-grid344-ppd512-v1|"+regionalDataHash,false)
                },new ISurfaceHeightOverride[]{
                new LocalSurfaceHeightOverride(radius,new SurfaceVector(0,1,0),new SurfaceVector(1,0,0),
                    55,45,20,(x,z)=>EarthToMoon2RideModel.MoonAnchorElevation,20000,
                    FormattableString.Invariant($"arrival-grade-v1|{EarthToMoon2RideModel.MoonAnchorElevation:R}"),true)});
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
