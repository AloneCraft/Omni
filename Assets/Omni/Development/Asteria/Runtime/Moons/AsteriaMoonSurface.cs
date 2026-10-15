using System;
using System.Collections.Generic;
using Omni.PlanetSurface;
using UnityEngine;
using global::VirtualGeometry.World;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// Asteria.unity の衛星（Ishua、Noctis。衛星の中心の Logical Transform、回転なし）に付き、地表を VG（Virtual Geometry）の地形（同じ衛星の
    /// PlanetHeightTerrainSource）で表示します。高さは AsteriaMoonHeightSource、表示は AsteriaSurface シェーダー（.vgshader。材質の _AsteriaBody で衛星の見た目に切り替わる）。
    /// 衛星の位置は AsteriaSceneBuilder が元期の軌道の位置に置きます（物語の時刻での移動は M5）。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaMoonSurface:MonoBehaviour,Omni.BatchRendering.IRadialBatchMaterialDependencyProvider{
        /// <summary>VG の Cell の最大階層（衛星は惑星より小さいので、頂点の間隔が 1 mm 台になる前に止める）。</summary>
        public const int MaximumLevel=22;
        public const float TargetPixels=4f;
        public const float DefaultBuildMilliseconds=4f;
        [SerializeField]private PlanetSurfaceDefinition m_Definition;
        [SerializeField]private Material m_Material;
        [SerializeField]private L.Transform m_Viewer;
        [SerializeField]private AsteriaShading m_Shading;
        /// <summary>天体の番号（寸法表の moons の順に 1, 2, …）。</summary>
        [SerializeField]private int m_Body=1;
        private PlanetHeightTerrainSource m_Terrain;
        private AsteriaMoonHeightSource m_HeightSource;
        private double? m_BudgetOverride;
        private string m_ReportedReason;
        private int m_IdleFrames;

        /// <summary>VG の地形の状態（撮影の待ちと受入の記録に使います）。</summary>
        public AsteriaTerrainDiagnostics Diagnostics=>AsteriaTerrainDiagnostics.Read(this.m_Terrain);
        /// <summary>地表の Cell を作る供給元（Start より前は null）。</summary>
        public PlanetHeightTerrainSource Terrain=>this.m_Terrain;
        public int Body=>this.m_Body;

        /// <summary>撮影の待機中だけ、Cell を作る 1 フレームの予算（ミリ秒）を上げます。null で既定値に戻します。</summary>
        public void OverrideUpdateBudget(double? milliseconds){
            double value=milliseconds??DefaultBuildMilliseconds;
            if(!double.IsFinite(value)||value<=0){throw new ArgumentOutOfRangeException(nameof(milliseconds));}
            this.m_BudgetOverride=milliseconds;
            if(this.m_Terrain!=null){this.m_Terrain.BuildMillisecondsPerFrame=(float)value;}
        }

        /// <summary>AsteriaSceneBuilder から参照を設定します。</summary>
        public void Configure(PlanetSurfaceDefinition definition,Material material,L.Transform viewer,AsteriaShading shading,int body){
            this.m_Definition=definition;
            this.m_Material=material;
            this.m_Viewer=viewer;
            this.m_Shading=shading;
            this.m_Body=body;
            this.m_HeightSource=null;
        }

        /// <summary>VG の地形の材質（.vgshader）は Scene BRG の変換の対象ではないので、公開しません。</summary>
        public void CollectBatchMaterialDependencies(List<Material> destination){
        }

        private void Start(){
            if(this.m_Definition==null||this.m_Material==null||this.m_Viewer==null||this.m_Shading==null){
                Debug.LogError("[Asteria] 衛星の地表の参照が不足しています。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            AsteriaMoon[] moons=AsteriaMoon.Read(this.m_Shading.World);
            if(this.m_Body<1||this.m_Body>moons.Length){
                Debug.LogError($"[Asteria] 衛星の番号 {this.m_Body} が寸法表にありません。");
                this.enabled=false;
                return;
            }
            this.m_Terrain=this.GetComponent<PlanetHeightTerrainSource>();
            if(this.m_Terrain==null||this.GetComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>()==null){
                Debug.LogError("[Asteria] PlanetHeightTerrainSource と OmniPlanetPlacement が衛星にありません。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            this.m_HeightSource=new AsteriaMoonHeightSource(new AsteriaMoonTerrain(moons[this.m_Body-1],this.m_Shading.World.Seed));
            this.m_Terrain.Material=this.m_Material;
            this.m_Terrain.BuildMillisecondsPerFrame=this.m_BudgetOverride.HasValue?(float)this.m_BudgetOverride.Value:DefaultBuildMilliseconds;
            this.m_Terrain.Configure(new AsteriaTerrainHeightProvider(this.m_HeightSource),(float)this.m_Definition.RadiusMeters,MaximumLevel,TargetPixels);
        }

        private void Update(){
            if(this.m_Terrain==null){return;}
            string reason=this.m_Terrain.LastError;
            Camera camera=Camera.main;
            if(string.IsNullOrEmpty(reason)&&camera!=null){reason=this.m_Terrain.UnsupportedReason(camera);}
            if(string.IsNullOrEmpty(reason)&&this.m_Terrain.UsedSlots==0&&++this.m_IdleFrames==300){reason="Cell が一度も選ばれません。使っている Renderer に VG の描画 Feature（Virtual Geometry）があるか確認してください。";}
            if(string.IsNullOrEmpty(reason)||reason==this.m_ReportedReason){return;}
            this.m_ReportedReason=reason;
            Debug.LogWarning("[AsteriaMoon] VG: "+reason,this);
        }
    }
}
