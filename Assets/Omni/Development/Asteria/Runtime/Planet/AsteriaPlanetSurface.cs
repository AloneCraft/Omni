using System;
using System.Collections.Generic;
using Omni.PlanetSurface;
using UnityEngine;
using global::VirtualGeometry.World;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// Asteria.unity の Planet（惑星の中心の Logical Transform、原点・回転なし）に付き、惑星の地表を VG（Virtual Geometry）の地形（同じ Planet の
    /// PlanetHeightTerrainSource）で表示します。高さは AsteriaHeightSource（配置の規則と同じ区画の値）、表示は AsteriaSurface シェーダー（.vgshader）。
    /// 旧 PlanetSurfaceLod の分割は使いません（Cell は視錐台の外を作らず、地上で最も細かい階層まで届きます）。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaPlanetSurface:MonoBehaviour,Omni.BatchRendering.IRadialBatchMaterialDependencyProvider{
        /// <summary>VG の Cell の最大階層（半径 6,500 km で 1 辺が約 0.6 m、頂点の間隔が約 9 mm）と、1 画素あたりの目標の quad の大きさ（画素）。</summary>
        public const int MaximumLevel=24;
        public const float TargetPixels=4f;
        /// <summary>Cell の頂点を作る 1 フレームの既定の予算（ミリ秒）。</summary>
        public const float DefaultBuildMilliseconds=4f;
        [SerializeField]private PlanetSurfaceDefinition m_Definition;
        [SerializeField]private Material m_Material;
        [SerializeField]private L.Transform m_Viewer;
        [SerializeField]private AsteriaShading m_Shading;
        private PlanetHeightTerrainSource m_Terrain;
        private AsteriaHeightSource m_HeightSource;
        private double? m_BudgetOverride;
        private string m_ReportedReason;
        private int m_IdleFrames;

        /// <summary>VG の地形の状態（撮影の待ちと受入の記録に使います）。</summary>
        public AsteriaTerrainDiagnostics Diagnostics=>AsteriaTerrainDiagnostics.Read(this.m_Terrain);

        /// <summary>地表の Cell を作る供給元（Start より前は null）。</summary>
        public PlanetHeightTerrainSource Terrain=>this.m_Terrain;

        /// <summary>撮影の待機中だけ、Cell を作る 1 フレームの予算（ミリ秒）を上げます。null で既定値に戻します。</summary>
        public void OverrideUpdateBudget(double? milliseconds){
            double value=milliseconds??DefaultBuildMilliseconds;
            if(!double.IsFinite(value)||value<=0){throw new ArgumentOutOfRangeException(nameof(milliseconds));}
            this.m_BudgetOverride=milliseconds;
            if(this.m_Terrain!=null){this.m_Terrain.BuildMillisecondsPerFrame=(float)value;}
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

        /// <summary>AsteriaSceneBuilder から参照を設定します。</summary>
        /// <param name="definition">Configuration/AsteriaSurface.asset（半径 6,500 km）。</param>
        /// <param name="material">AsteriaSurface 材質（.vgshader）。</param>
        /// <param name="viewer">Main Camera の Logical Transform。</param>
        /// <param name="shading">LogicalWorld の AsteriaShading（配置の規則と区画の値）。</param>
        public void Configure(PlanetSurfaceDefinition definition,Material material,L.Transform viewer,AsteriaShading shading){
            this.m_Definition=definition;
            this.m_Material=material;
            this.m_Viewer=viewer;
            this.m_Shading=shading;
            this.m_HeightSource=null;
        }

        private void Start(){
            if(this.m_Definition==null||this.m_Material==null||this.m_Viewer==null||this.m_Shading==null){
                Debug.LogError("[Asteria] 惑星の地表の参照が不足しています。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            this.m_Terrain=this.GetComponent<PlanetHeightTerrainSource>();
            if(this.m_Terrain==null||this.GetComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>()==null){
                Debug.LogError("[Asteria] PlanetHeightTerrainSource と OmniPlanetPlacement が Planet にありません。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            this.m_Terrain.Material=this.m_Material;
            this.m_Terrain.BuildMillisecondsPerFrame=this.m_BudgetOverride.HasValue?(float)this.m_BudgetOverride.Value:DefaultBuildMilliseconds;
            this.m_Terrain.Configure(new AsteriaTerrainHeightProvider(this.HeightSource),(float)this.m_Definition.RadiusMeters,MaximumLevel,TargetPixels);
        }

        /// <summary>VG が地表を描けない理由（Renderer に描画 Feature が無い・非対応の API など）を、変わったときに 1 回だけ警告へ出します。</summary>
        private void Update(){
            if(this.m_Terrain==null){return;}
            string reason=this.m_Terrain.LastError;
            Camera camera=Camera.main;
            if(string.IsNullOrEmpty(reason)&&camera!=null){reason=this.m_Terrain.UnsupportedReason(camera);}
            if(string.IsNullOrEmpty(reason)&&this.m_Terrain.UsedSlots==0&&++this.m_IdleFrames==300){reason="Cell が一度も選ばれません。使っている Renderer に VG の描画 Feature（Virtual Geometry）があるか確認してください。";}
            if(string.IsNullOrEmpty(reason)||reason==this.m_ReportedReason){return;}
            this.m_ReportedReason=reason;
            Debug.LogWarning("[AsteriaPlanet] VG: "+reason,this);
        }
    }
}
