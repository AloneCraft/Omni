using System;
using Omni.PlanetSurface;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.EarthToMoon2{
    /// <summary>
    /// EarthToMoon2.unityのEarthRootに付き、地球を惑星共通LOD(PlanetSurfaceLod)で表示します。
    /// 高さはNASA/GEBCOの陸標高(海面=0)を低周波の正本とし、月面のような手続き地形帯域は加えません(起伏比0)。
    /// 島(施設パッドを含む)は高さ上書き層(EarthToMoon2IslandHeight)として重ねます。表示はEarthSurfaceLit(昼・夜・雲・陸海反射・島)です。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EarthToMoon2EarthSurface:MonoBehaviour,Omni.BatchRendering.IRadialBatchMaterialDependencyProvider{
        [SerializeField]private PlanetSurfaceDefinition m_Definition;
        [SerializeField]private Material m_Material;
        [SerializeField]private L.Transform m_Viewer;
        [SerializeField]private MeshRenderer[] m_LegacyRenderers=Array.Empty<MeshRenderer>();
        /// <summary>島の高さ格子(float32、EarthToMoon2IslandLayout.Resolution四方)とその内容hash。</summary>
        [SerializeField]private TextAsset m_IslandHeights;
        [SerializeField]private string m_IslandHash="";
        private PlanetSurfaceLod m_Lod;
        private SurfaceQualityProfile m_Profile;
        private double m_DefaultUpdateBudget;
        private IPlanetSurfaceHeightSource m_HeightSource;

        /// <summary>実行時に生成するLODパッチの材質をビルド時BRG依存収集へ公開します。</summary>
        public void CollectBatchMaterialDependencies(System.Collections.Generic.List<Material> destination){
            if(this.m_Material!=null){destination.Add(this.m_Material);}
        }
        public PlanetSurfaceDiagnostics Diagnostics{
            get{
                if(this.m_Lod!=null){return this.m_Lod.Diagnostics;}
                return default;
            }
        }
        public double RadiusMeters=>this.m_Definition.RadiusMeters;

        /// <summary>EarthToMoon2SceneBuilderから参照を設定します。</summary>
        /// <param name="definition">Configuration/EarthSurface.asset(BodyId=Earth、起伏比0、岩なし)。</param>
        /// <param name="material">EarthSurfaceLit材質。</param>
        /// <param name="viewer">Main CameraのLogical Transform。EarthRootと同じ親空間である必要があります。</param>
        /// <param name="legacyRenderers">LOD準備前に表示する立方体球Renderer。</param>
        /// <param name="islandHeights">島の高さ格子。nullなら島を重ねません。</param>
        /// <param name="islandHash">島の高さ格子の内容hash。</param>
        public void Configure(PlanetSurfaceDefinition definition,Material material,L.Transform viewer,MeshRenderer[] legacyRenderers,TextAsset islandHeights,string islandHash){
            this.m_Definition=definition;this.m_Material=material;this.m_Viewer=viewer;this.m_HeightSource=null;
            this.m_LegacyRenderers=legacyRenderers??Array.Empty<MeshRenderer>();
            this.m_IslandHeights=islandHeights;this.m_IslandHash=islandHash??"";
        }

        private void Start(){
            if(this.m_Definition==null||this.m_Material==null||this.m_Viewer==null||this.m_Definition.BaseHeight==null){
                SurfaceVerificationLog.Error("[EarthToMoon2] 地球表面LODの参照が不足しています。EarthToMoon2SceneBuilderを実行してください。");
                this.enabled=false;
                return;
            }
            this.m_Lod=this.GetComponent<PlanetSurfaceLod>();
            if(this.m_Lod==null){this.m_Lod=this.gameObject.AddComponent<PlanetSurfaceLod>();}
            // 登録解除したパッチの破棄を数フレーム遅らせ、Scene BRGのFatal Faultを避けます(PlanetSurfaceLod.DeferRendererDestruction、opt-in)。
            this.m_Lod.DeferRendererDestruction=true;
            this.m_Profile=EarthProfile(Application.platform);this.m_DefaultUpdateBudget=this.m_Profile.UpdateBudgetMilliseconds;
            this.m_Lod.Initialize(this.m_Definition,this.m_Material,this.m_Viewer,this.HeightSource,this.m_LegacyRenderers,null,false,this.m_Profile,null,0);
            SurfaceVerificationLog.Info("[EarthToMoon2Earth] GEBCO land elevation + sea level + island layer("+(this.m_IslandHeights!=null)+"); viewer-following LOD.");
        }

        /// <summary>
        /// 表面LODの1フレームあたりの更新予算(ミリ秒)を一時的に変えます。受入撮影の待機中だけ使い、撮影後にnullで既定値へ戻します。
        /// 収束後の形状は予算に依存しないため、撮影結果は変わらず、収束までの待ち時間だけが短くなります。
        /// </summary>
        public void OverrideUpdateBudget(double? milliseconds){
            if(this.m_Profile==null){return;}
            double value=this.m_DefaultUpdateBudget;
            if(milliseconds.HasValue){value=milliseconds.Value;}
            if(!double.IsFinite(value)||value<=0){throw new ArgumentOutOfRangeException(nameof(milliseconds));}
            this.m_Profile.UpdateBudgetMilliseconds=value;
        }
        public double UpdateBudgetMilliseconds{
            get{
                if(this.m_Profile==null){return 0;}
                return this.m_Profile.UpdateBudgetMilliseconds;
            }
        }

        /// <summary>描画・接地が共有する地球の高さ正本です。</summary>
        public IPlanetSurfaceHeightSource HeightSource{
            get{
                if(this.m_HeightSource==null){this.m_HeightSource=CreateHeightSource(this.m_Definition,this.m_IslandHeights,this.m_IslandHash);}
                return this.m_HeightSource;
            }
        }

        /// <summary>
        /// 地球の標高に島の上書き層を重ねた高さ正本です。島の格子はTextAssetの読み取り専用ビューで参照し、複製しません。
        /// 海面メッシュ(P5)ができるまでは、島の海底を海面0で頭打ちにします。
        /// </summary>
        public static IPlanetSurfaceHeightSource CreateHeightSource(PlanetSurfaceDefinition definition,TextAsset islandHeights,string islandHash){
            var natural=(ConstrainedSurfaceEvaluator)CreateHeightSource(definition);
            if(islandHeights==null){return natural;}
            int count=EarthToMoon2IslandLayout.Resolution*EarthToMoon2IslandLayout.Resolution;
            var island=islandHeights.GetData<float>();
            if(island.Length!=count){throw new ArgumentException("島の高さ格子の寸法が不正です。");}
            if(string.IsNullOrWhiteSpace(islandHash)){throw new ArgumentException("島の高さ格子の内容hashが必要です。");}
            var layer=new EarthToMoon2IslandHeight(definition.RadiusMeters,i=>island[i],islandHash,true);
            return new LayeredSurfaceHeightSource(natural,Array.Empty<ISurfaceHeightOverride>(),new ISurfaceHeightOverride[]{layer});
        }

        /// <summary>正距円筒のfloat32メートル(北から南の行)を読み取り専用ビューで参照し、配列を複製しません。</summary>
        public static IPlanetSurfaceHeightSource CreateHeightSource(PlanetSurfaceDefinition definition){
            if(definition==null||definition.BaseHeight==null){throw new ArgumentException("地球の定義と標高が必要です。");}
            int width=definition.HeightWidth,rows=definition.HeightHeight;
            var heights=definition.BaseHeight.GetData<float>();
            if(heights.Length!=(long)width*rows){throw new ArgumentException("地球標高の寸法が不正です。");}
            var grid=new SphericalHeightGrid(width,rows,(x,y)=>heights[y*width+x],20000);
            return new ConstrainedSurfaceEvaluator(grid,definition.RadiusMeters,definition.Generation);
        }

        /// <summary>
        /// 地球の表面LODの予算です。WebGPU(ブラウザ)の標準予算は表示パッチ512枚で、地上の足元(S3)では細分化が要求の20段に届かず13段で止まり、
        /// 近くの大きな三角形がRadialの頂点ごとの圧縮で縦の筋に崩れました。地球だけ表示パッチをWindowsと同じ2048枚にし、
        /// それに合わせてCPUとGPUの予算を256MBにします(格子16分割で見積もりは約150MBと160MB。法線タイルはWebGPUの128のまま)。
        /// </summary>
        public static SurfaceQualityProfile EarthProfile(RuntimePlatform platform){
            if(platform!=RuntimePlatform.WebGLPlayer){return SurfaceQualityProfile.Windows();}
            SurfaceQualityProfile profile=SurfaceQualityProfile.WebGpu();
            profile.MaximumVisiblePatches=2048;
            profile.CpuBudgetBytes=256L*1024*1024;profile.GpuBudgetBytes=256L*1024*1024;
            return profile;
        }

        /// <summary>島の高さ上書き層(描画と同じ格子、海底は海面0で頭打ち)を返します。受入ショット(S3)の汀線探索に使います。</summary>
        public EarthToMoon2IslandHeight CreateIslandLayer(){
            if(this.m_Definition==null||this.m_IslandHeights==null){throw new InvalidOperationException("島の高さ格子が設定されていません。");}
            var island=this.m_IslandHeights.GetData<float>();
            if(island.Length!=EarthToMoon2IslandLayout.Resolution*EarthToMoon2IslandLayout.Resolution){throw new InvalidOperationException("島の高さ格子の寸法が不正です。");}
            return new EarthToMoon2IslandHeight(this.m_Definition.RadiusMeters,i=>island[i],this.m_IslandHash,true);
        }

        /// <summary>親空間位置の地表(海面を含む)からの高さ(メートル)を返します。</summary>
        public double GetSurfaceClearanceMeters(L.Vector3 position){
            if(!EarthToMoon2Math.TryToLocal(position,this.GetComponent<L.Transform>(),out double x,out double y,out double z)){throw new InvalidOperationException("地球ローカル座標へ変換できません。");}
            var point=new SurfaceVector(x,y,z);
            if(point.Length==0){throw new InvalidOperationException("地球中心では地表クリアランスを定義できません。");}
            return SurfaceHeightContact.GetClearanceMeters(point,this.HeightSource,this.m_Definition.RadiusMeters);
        }

        /// <summary>方向を維持し、描画と同じ地表(海面を含む)から指定距離(メートル)の親空間位置へ投影します。歩行モードの接地に使います。</summary>
        public L.Vector3 SetParentSpaceSurfaceClearance(L.Vector3 position,double clearance){
            var pose=this.GetComponent<L.Transform>();
            if(!EarthToMoon2Math.TryToLocal(position,pose,out double x,out double y,out double z)){throw new InvalidOperationException("地球ローカル座標へ変換できません。");}
            var point=new SurfaceVector(x,y,z);
            if(point.Length==0){throw new InvalidOperationException("地球中心では地表位置へ投影できません。");}
            SurfaceVector projected=SurfaceHeightContact.SetClearanceMeters(point,this.HeightSource,this.m_Definition.RadiusMeters,clearance);
            // 親空間でのdeltaを拡大するだけなので、巨大な絶対座標をfloatへ変換しません。
            var delta=EarthToMoon2Math.Subtract(position,pose.LocalPosition);
            return EarthToMoon2Math.Add(pose.LocalPosition,EarthToMoon2Math.Scale(delta,EarthToMoon2Math.Number(projected.Length/point.Length)));
        }

        /// <summary>親空間位置の真下の地形の標高(メートル、平均半径基準。海と島の海底は0)です。</summary>
        public double GetSurfaceHeightMeters(L.Vector3 position){
            if(!EarthToMoon2Math.TryToLocal(position,this.GetComponent<L.Transform>(),out double x,out double y,out double z)){throw new InvalidOperationException("地球ローカル座標へ変換できません。");}
            var point=new SurfaceVector(x,y,z);
            if(point.Length==0){throw new InvalidOperationException("地球中心では標高を定義できません。");}
            SurfaceVector unit=point.Normalized;
            return this.HeightSource.SampleHeightMeters(unit.X,unit.Y,unit.Z);
        }

        /// <summary>
        /// PlanetSurfaceの天体座標(+Z北極、+Y経度0、+X東経90度)を、EarthToMoon2RideModel.EarthGeographicの親空間へ向ける回転です。
        /// 北極は+Y、経度0と東経90度はアンカー経度(-150)を+Zに置いた向きになります。
        /// </summary>
        public static Quaternion BodyRotation(){
            L.Vector3 north=EarthToMoon2RideModel.EarthGeographic(90,0,0);
            L.Vector3 meridian=EarthToMoon2RideModel.EarthGeographic(0,0,0);
            Vector3 up=Direction(meridian),forward=Direction(north);
            // LookRotationはローカル+Zをforward(北)、+Yをup(経度0)へ向け、+Xは右手系の東経90度になります。
            return Quaternion.LookRotation(forward,up);
        }
        private static Vector3 Direction(L.Vector3 v){
            return new Vector3((float)EarthToMoon2Math.Read(v.X),(float)EarthToMoon2Math.Read(v.Y),(float)EarthToMoon2Math.Read(v.Z)).normalized;
        }
    }
}
