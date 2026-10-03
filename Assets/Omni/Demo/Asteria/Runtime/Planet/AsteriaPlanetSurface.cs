using System;
using System.Collections.Generic;
using Omni.PlanetSurface;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// Asteria.unity の Planet（惑星の中心の Logical Transform、原点・回転なし）に付き、惑星の地表を共有の PlanetSurfaceLod で表示します。
    /// 高さは AsteriaHeightSource（配置の規則と同じ区画の値）、表示は AsteriaSurface シェーダー。共有の岩は使いません（月面の生成器が前提のため）。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaPlanetSurface:MonoBehaviour,Omni.BatchRendering.IRadialBatchMaterialDependencyProvider{
        [SerializeField]private PlanetSurfaceDefinition m_Definition;
        [SerializeField]private Material m_Material;
        [SerializeField]private L.Transform m_Viewer;
        [SerializeField]private AsteriaShading m_Shading;
        private PlanetSurfaceLod m_Lod;
        private AsteriaHeightSource m_HeightSource;
        private SurfaceQualityProfile m_Profile;
        private double m_DefaultUpdateBudget;

        /// <summary>LOD の状態（撮影の待ちと受入の記録に使います）。</summary>
        public PlanetSurfaceDiagnostics Diagnostics=>this.m_Lod!=null?this.m_Lod.Diagnostics:default;

        /// <summary>地表の LOD（Start より前は null）。</summary>
        public PlanetSurfaceLod Lod=>this.m_Lod;

        /// <summary>
        /// 撮影の待機中だけ、1 フレームあたりの更新予算（ミリ秒）を上げ、補間なしで細分化を重ねます。null で既定値に戻します。
        /// </summary>
        public void OverrideUpdateBudget(double? milliseconds){
            if(this.m_Profile==null||this.m_Lod==null){return;}
            double value=milliseconds??this.m_DefaultUpdateBudget;
            if(!double.IsFinite(value)||value<=0){throw new ArgumentOutOfRangeException(nameof(milliseconds));}
            this.m_Profile.UpdateBudgetMilliseconds=value;
            this.m_Lod.FastRefinement=milliseconds.HasValue;
        }

        /// <summary>描画・接地が共有する高さ。</summary>
        public AsteriaHeightSource HeightSource{
            get{
                this.m_HeightSource??=new AsteriaHeightSource(this.m_Shading.World,this.m_Shading.Layout);
                return this.m_HeightSource;
            }
        }

        /// <summary>実行時に生成するパッチの材質を、ビルド時の BRG 依存収集へ知らせます。</summary>
        public void CollectBatchMaterialDependencies(List<Material> destination){
            if(this.m_Material!=null){destination.Add(this.m_Material);}
        }

        /// <summary>AsteriaSceneBuilder から参照を設定します。</summary>
        /// <param name="definition">Configuration/AsteriaSurface.asset（半径 6,500 km、最大階層 20）。</param>
        /// <param name="material">AsteriaSurface 材質。</param>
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
            this.m_Lod=this.GetComponent<PlanetSurfaceLod>();
            if(this.m_Lod==null){this.m_Lod=this.gameObject.AddComponent<PlanetSurfaceLod>();}
            // 登録解除したパッチの破棄を遅らせ、Scene BRG の Fatal Fault を避けます（PlanetSurfaceLod.DeferRendererDestruction、opt-in）。
            this.m_Lod.DeferRendererDestruction=true;
            this.m_Profile=Profile(Application.platform);
            this.m_DefaultUpdateBudget=this.m_Profile.UpdateBudgetMilliseconds;
            this.m_Lod.Initialize(this.m_Definition,this.m_Material,this.m_Viewer,this.HeightSource,Array.Empty<MeshRenderer>(),null,false,this.m_Profile,null,0);
        }

        /// <summary>
        /// 地表 LOD の予算。WebGPU の標準（表示パッチ 512）では地上で細分化が止まり縦の筋に崩れた前例（EarthToMoon）があるので、2048 にします。
        /// 地上では 2048 枚を使い切り、カメラの真下でも階層 14（間隔 約 50 m）で止まります（共有の LOD は視錐台を見ずに全方位を細かくするため。
        /// 8192 枚なら階層 20 に届くが、収束に数分かかった）。平らな区域は問題なく、峡谷の段は地形ではなく近景のメッシュ（AsteriaCanyon）で描きます。
        /// 岩は使いません（MaximumVisibleRocks = 0）。
        /// </summary>
        public static SurfaceQualityProfile Profile(RuntimePlatform platform){
            SurfaceQualityProfile profile=platform==RuntimePlatform.WebGLPlayer?SurfaceQualityProfile.WebGpu():SurfaceQualityProfile.Windows();
            profile.MaximumVisiblePatches=2048;
            profile.CpuBudgetBytes=256L*1024*1024;
            profile.GpuBudgetBytes=Math.Max(profile.GpuBudgetBytes,256L*1024*1024);
            profile.MaximumVisibleRocks=0;
            return profile;
        }
    }
}
