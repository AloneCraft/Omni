using System;
using System.Collections.Generic;
using UnityEngine;
using global::VirtualGeometry.World;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// Asteria.unity の Planet（惑星の中心の Logical Transform、原点・回転なし）に付き、惑星の地表を VG（Virtual Geometry）の地形（同じ Planet の
    /// 汎用メッシュ VG(PlanetMeshGeometrySource と VirtualGeometryGeometryRenderer)）で表示します。高さは AsteriaHeightSource（配置の規則と同じ区画の値）、表示は AsteriaSurface シェーダー（.vgshader）。
    /// 旧 PlanetSurfaceLod の分割は使いません（Cell は視錐台の外を作らず、地上で最も細かい階層まで届きます）。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaPlanetSurface:MonoBehaviour,Omni.BatchRendering.IRadialBatchMaterialDependencyProvider{
        /// <summary>VG の Cell の最大階層（半径 6,500 km で 1 辺が約 0.6 m、頂点の間隔が約 9 mm）と、1 画素あたりの目標の quad の大きさ（画素）。</summary>
        public const int MaximumLevel=24;
        public const float TargetPixels=4f;
        /// <summary>常駐させる Cell の数と、1 つの視点で同時に描ける Cell の数(衛星と GPU 予算を分け合う)。</summary>
        public const int PoolCapacity=1536,DrawSlots=1152;
        /// <summary>互換のための既定値(旧経路の予算、ミリ秒)。<see cref="OverrideUpdateBudget"/> の引数の検査だけに使う。</summary>
        public const float DefaultBuildMilliseconds=4f;
        [SerializeField]private Material m_Material;
        [SerializeField]private L.Transform m_Viewer;
        [SerializeField]private AsteriaShading m_Shading;
        private VirtualGeometryGeometryRenderer m_Terrain;
        private PlanetMeshGeometrySource m_Source;
        private AsteriaHeightSource m_HeightSource;
        private string m_ReportedReason;
        private int m_IdleFrames;

        /// <summary>VG の地形の状態（撮影の待ちと受入の記録に使います）。</summary>
        public AsteriaTerrainDiagnostics Diagnostics=>AsteriaTerrainDiagnostics.Read(this.m_Terrain);

        /// <summary>地表の Cell を作る供給元（Start より前は null）。</summary>
        public VirtualGeometryGeometryRenderer Terrain=>this.m_Terrain;

        /// <summary>撮影の待機中だけ Cell を作る予算を上げるための口(旧経路の互換)。汎用の描画器は 1 フレームの作成時間を持たず、作成は worker が進めるので、何もしません。引数は検査だけします。</summary>
        public void OverrideUpdateBudget(double? milliseconds){
            double value=milliseconds??DefaultBuildMilliseconds;
            if(!double.IsFinite(value)||value<=0){throw new ArgumentOutOfRangeException(nameof(milliseconds));}
        }

        /// <summary>描画・接地が共有する高さ。</summary>
        public AsteriaHeightSource HeightSource{
            get{
                this.m_HeightSource??=new AsteriaHeightSource(this.m_Shading.World,this.m_Shading.Layout);
                return this.m_HeightSource;
            }
        }

        /// <summary>VG の地形の材質（.vgshader）は Scene BRG の変換の対象ではないので、公開しません。</summary>
        public void CollectBatchMaterialDependencies(List<Material> destination){
        }

        /// <summary>AsteriaSceneBuilder から参照を設定します。半径は寸法表（AsteriaShading の配置の規則）から読みます。</summary>
        /// <param name="material">AsteriaSurface 材質（.vgshader）。</param>
        /// <param name="viewer">Main Camera の Logical Transform。</param>
        /// <param name="shading">LogicalWorld の AsteriaShading（配置の規則と区画の値）。</param>
        public void Configure(Material material,L.Transform viewer,AsteriaShading shading){
            this.m_Material=material;
            this.m_Viewer=viewer;
            this.m_Shading=shading;
            this.m_HeightSource=null;
        }

        private void Start(){
            if(this.m_Material==null||this.m_Viewer==null||this.m_Shading==null){
                Debug.LogError("[Asteria] 惑星の地表の参照が不足しています。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            this.m_Terrain=this.GetComponent<VirtualGeometryGeometryRenderer>();
            if(this.m_Terrain==null||this.GetComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>()==null){
                Debug.LogError("[Asteria] VirtualGeometryGeometryRenderer と OmniPlanetPlacement が Planet にありません。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            try{
                this.m_Source=AsteriaSurfaceGeometry.Connect(this.m_Terrain,this.GetComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>(),this.HeightSource,this.m_Material,this.m_Shading.Layout.Radius,MaximumLevel,TargetPixels,PoolCapacity,DrawSlots);
            }catch(Exception error){
                Debug.LogError("[Asteria] 惑星の地表を用意できません: "+error.Message,this);
                this.enabled=false;
            }
        }

        /// <summary>VG が地表を描けない理由（Renderer に描画 Feature が無い・非対応の API など）を、変わったときに 1 回だけ警告へ出します。</summary>
        private void Update(){
            if(this.m_Terrain==null){return;}
            string reason=this.m_Terrain.DrawError;
            if(string.IsNullOrEmpty(reason)&&this.m_Terrain.CollectCalls==0&&++this.m_IdleFrames==300){reason="VG の描画器が一度も呼ばれません。使っている Renderer に VG の描画 Feature（Virtual Geometry）があるか確認してください。";}
            if(string.IsNullOrEmpty(reason)||reason==this.m_ReportedReason){return;}
            this.m_ReportedReason=reason;
            Debug.LogWarning("[AsteriaPlanet] VG: "+reason,this);
        }
    }
}
