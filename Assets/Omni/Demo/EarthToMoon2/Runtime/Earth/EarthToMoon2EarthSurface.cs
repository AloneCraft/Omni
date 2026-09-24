using System;
using Omni.PlanetSurface;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.EarthToMoon2{
    /// <summary>
    /// EarthToMoon2.unityのEarthRootに付き、地球を惑星共通LOD(PlanetSurfaceLod)で表示します。
    /// 高さはNASA/GEBCOの陸標高(海面=0)を低周波の正本とし、月面のような手続き地形帯域は加えません(起伏比0)。
    /// 島と施設パッドは高さ上書き層として後段で加えます。表示はEarthSurfaceLit(昼・夜・雲・陸海反射)です。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EarthToMoon2EarthSurface:MonoBehaviour,Omni.BatchRendering.IRadialBatchMaterialDependencyProvider{
        [SerializeField]private PlanetSurfaceDefinition m_Definition;
        [SerializeField]private Material m_Material;
        [SerializeField]private L.Transform m_Viewer;
        [SerializeField]private MeshRenderer[] m_LegacyRenderers=Array.Empty<MeshRenderer>();
        private PlanetSurfaceLod m_Lod;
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
        public void Configure(PlanetSurfaceDefinition definition,Material material,L.Transform viewer,MeshRenderer[] legacyRenderers){
            this.m_Definition=definition;this.m_Material=material;this.m_Viewer=viewer;this.m_HeightSource=null;
            this.m_LegacyRenderers=legacyRenderers??Array.Empty<MeshRenderer>();
        }

        private void Start(){
            if(this.m_Definition==null||this.m_Material==null||this.m_Viewer==null||this.m_Definition.BaseHeight==null){
                SurfaceVerificationLog.Error("[EarthToMoon2] 地球表面LODの参照が不足しています。EarthToMoon2SceneBuilderを実行してください。");
                this.enabled=false;
                return;
            }
            this.m_Lod=this.GetComponent<PlanetSurfaceLod>();
            if(this.m_Lod==null){this.m_Lod=this.gameObject.AddComponent<PlanetSurfaceLod>();}
            this.m_Lod.Initialize(this.m_Definition,this.m_Material,this.m_Viewer,this.HeightSource,this.m_LegacyRenderers,null,false,SurfaceQualityProfile.Current(),null,0);
            SurfaceVerificationLog.Info("[EarthToMoon2Earth] GEBCO land elevation + sea level; viewer-following LOD.");
        }

        /// <summary>描画・接地が共有する地球の高さ正本です。</summary>
        public IPlanetSurfaceHeightSource HeightSource{
            get{
                if(this.m_HeightSource==null){this.m_HeightSource=CreateHeightSource(this.m_Definition);}
                return this.m_HeightSource;
            }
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

        /// <summary>親空間位置の地表(海面を含む)からの高さ(メートル)を返します。</summary>
        public double GetSurfaceClearanceMeters(L.Vector3 position){
            if(!EarthToMoon2Math.TryToLocal(position,this.GetComponent<L.Transform>(),out double x,out double y,out double z)){throw new InvalidOperationException("地球ローカル座標へ変換できません。");}
            var point=new SurfaceVector(x,y,z);
            if(point.Length==0){throw new InvalidOperationException("地球中心では地表クリアランスを定義できません。");}
            return SurfaceHeightContact.GetClearanceMeters(point,this.HeightSource,this.m_Definition.RadiusMeters);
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
