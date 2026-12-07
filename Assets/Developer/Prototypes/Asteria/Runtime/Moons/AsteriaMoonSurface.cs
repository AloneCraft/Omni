using System;
using System.Collections.Generic;
using UnityEngine;
using global::VirtualGeometry.World;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// Asteria.unity の衛星（Ishua、Noctis。衛星の中心の Logical Transform、回転なし）に付き、地表を VG（Virtual Geometry）の地形（同じ衛星の
    /// 汎用メッシュ VG(PlanetMeshGeometrySource と VirtualGeometryGeometryRenderer)）で表示します。高さは AsteriaMoonHeightSource、表示は AsteriaSurface シェーダー（.vgshader。材質の _AsteriaBody で衛星の見た目に切り替わる）。
    /// 衛星の位置は AsteriaSceneBuilder が元期の軌道の位置に置きます（物語の時刻での移動は M5）。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaMoonSurface:MonoBehaviour,Omni.BatchRendering.IRadialBatchMaterialDependencyProvider{
        /// <summary>VG の Cell の最大階層（衛星は惑星より小さいので、頂点の間隔が 1 mm 台になる前に止める）。</summary>
        public const int MaximumLevel=22;
        public const float TargetPixels=4f;
        /// <summary>常駐させる Cell の数と、1 つの視点で同時に描ける Cell の数(惑星と GPU 予算を分け合うので、惑星より小さい)。</summary>
        public const int PoolCapacity=640,DrawSlots=480;
        public const float DefaultBuildMilliseconds=4f;
        [SerializeField]private Material m_Material;
        [SerializeField]private L.Transform m_Viewer;
        [SerializeField]private AsteriaShading m_Shading;
        /// <summary>天体の番号（寸法表の moons の順に 1, 2, …）。</summary>
        [SerializeField]private int m_Body=1;
        private VirtualGeometryGeometryRenderer m_Terrain;
        private PlanetMeshGeometrySource m_Source;
        private AsteriaMoonHeightSource m_HeightSource;
        private string m_ReportedReason;
        private int m_IdleFrames;

        /// <summary>VG の地形の状態（撮影の待ちと受入の記録に使います）。</summary>
        public AsteriaTerrainDiagnostics Diagnostics=>AsteriaTerrainDiagnostics.Read(this.m_Terrain);
        /// <summary>地表の Cell を作る供給元（Start より前は null）。</summary>
        public VirtualGeometryGeometryRenderer Terrain=>this.m_Terrain;
        public int Body=>this.m_Body;

        /// <summary>撮影の待機中だけ Cell を作る予算を上げるための口(旧経路の互換)。汎用の描画器は 1 フレームの作成時間を持たず、作成は worker が進めるので、何もしません。引数は検査だけします。</summary>
        public void OverrideUpdateBudget(double? milliseconds){
            double value=milliseconds??DefaultBuildMilliseconds;
            if(!double.IsFinite(value)||value<=0){throw new ArgumentOutOfRangeException(nameof(milliseconds));}
        }

        /// <summary>AsteriaSceneBuilder から参照を設定します。半径は寸法表の衛星（body 番目）から読みます。</summary>
        public void Configure(Material material,L.Transform viewer,AsteriaShading shading,int body){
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
            if(this.m_Material==null||this.m_Viewer==null||this.m_Shading==null){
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
            this.m_Terrain=this.GetComponent<VirtualGeometryGeometryRenderer>();
            if(this.m_Terrain==null||this.GetComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>()==null){
                Debug.LogError("[Asteria] VirtualGeometryGeometryRenderer と OmniPlanetPlacement が衛星にありません。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            this.m_HeightSource=new AsteriaMoonHeightSource(new AsteriaMoonTerrain(moons[this.m_Body-1],this.m_Shading.World.Seed));
            try{
                this.m_Source=AsteriaSurfaceGeometry.Connect(this.m_Terrain,this.GetComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>(),this.m_HeightSource,this.m_Material,moons[this.m_Body-1].Radius,MaximumLevel,TargetPixels,PoolCapacity,DrawSlots);
            }catch(Exception error){
                Debug.LogError("[Asteria] 衛星の地表を用意できません: "+error.Message,this);
                this.enabled=false;
            }
        }

        private void Update(){
            if(this.m_Terrain==null){return;}
            string reason=this.m_Terrain.DrawError;
            if(string.IsNullOrEmpty(reason)&&this.m_Terrain.CollectCalls==0&&++this.m_IdleFrames==300){reason="VG の描画器が一度も呼ばれません。使っている Renderer に VG の描画 Feature（Virtual Geometry）があるか確認してください。";}
            if(string.IsNullOrEmpty(reason)||reason==this.m_ReportedReason){return;}
            this.m_ReportedReason=reason;
            Debug.LogWarning("[AsteriaMoon] VG: "+reason,this);
        }
    }
}
