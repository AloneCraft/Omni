using System;
using System.Collections.Generic;
using Omni.PlanetSurface;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// Asteria.unity の衛星（Serena、Noctis。衛星の中心の Logical Transform、回転なし）に付き、地表を共有の PlanetSurfaceLod で表示します。
    /// 高さは AsteriaMoonHeightSource、表示は AsteriaSurface シェーダー（材質の _AsteriaBody で衛星の見た目に切り替わる）。
    /// 衛星の位置は AsteriaSceneBuilder が元期の軌道の位置に置きます（物語の時刻での移動は M5）。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaMoonSurface:MonoBehaviour,Omni.BatchRendering.IRadialBatchMaterialDependencyProvider{
        [SerializeField]private PlanetSurfaceDefinition m_Definition;
        [SerializeField]private Material m_Material;
        [SerializeField]private L.Transform m_Viewer;
        [SerializeField]private AsteriaShading m_Shading;
        /// <summary>天体の番号（寸法表の moons の順に 1, 2, …）。</summary>
        [SerializeField]private int m_Body=1;
        private PlanetSurfaceLod m_Lod;
        private AsteriaMoonHeightSource m_HeightSource;
        private SurfaceQualityProfile m_Profile;
        private double m_DefaultUpdateBudget;

        /// <summary>LOD の状態（撮影の待ちと受入の記録に使います）。</summary>
        public PlanetSurfaceDiagnostics Diagnostics=>this.m_Lod!=null?this.m_Lod.Diagnostics:default;
        /// <summary>地表の LOD（Start より前は null）。</summary>
        public PlanetSurfaceLod Lod=>this.m_Lod;
        public int Body=>this.m_Body;

        /// <summary>撮影の待機中だけ、1 フレームあたりの更新予算（ミリ秒）を上げ、補間なしで細分化を重ねます。null で既定値に戻します。</summary>
        public void OverrideUpdateBudget(double? milliseconds){
            if(this.m_Profile==null||this.m_Lod==null){return;}
            double value=milliseconds??this.m_DefaultUpdateBudget;
            if(!double.IsFinite(value)||value<=0){throw new ArgumentOutOfRangeException(nameof(milliseconds));}
            this.m_Profile.UpdateBudgetMilliseconds=value;
            this.m_Lod.FastRefinement=milliseconds.HasValue;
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

        /// <summary>実行時に生成するパッチの材質を、ビルド時の BRG 依存収集へ知らせます。</summary>
        public void CollectBatchMaterialDependencies(List<Material> destination){
            if(this.m_Material!=null){destination.Add(this.m_Material);}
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
            this.m_HeightSource=new AsteriaMoonHeightSource(new AsteriaMoonTerrain(moons[this.m_Body-1],this.m_Shading.World.Seed));
            this.m_Lod=this.GetComponent<PlanetSurfaceLod>();
            if(this.m_Lod==null){this.m_Lod=this.gameObject.AddComponent<PlanetSurfaceLod>();}
            // 登録解除したパッチの破棄を遅らせ、Scene BRG の Fatal Fault を避けます（PlanetSurfaceLod.DeferRendererDestruction、opt-in）。
            this.m_Lod.DeferRendererDestruction=true;
            this.m_Profile=Profile(Application.platform);
            this.m_DefaultUpdateBudget=this.m_Profile.UpdateBudgetMilliseconds;
            this.m_Lod.Initialize(this.m_Definition,this.m_Material,this.m_Viewer,this.m_HeightSource,Array.Empty<MeshRenderer>(),null,false,this.m_Profile,null,0);
        }

        /// <summary>衛星の地表 LOD の予算（惑星より小さい。低空の通過は M4 で見直す）。岩は使いません。</summary>
        public static SurfaceQualityProfile Profile(RuntimePlatform platform){
            SurfaceQualityProfile profile=platform==RuntimePlatform.WebGLPlayer?SurfaceQualityProfile.WebGpu():SurfaceQualityProfile.Windows();
            profile.MaximumVisiblePatches=1024;
            profile.CpuBudgetBytes=128L*1024*1024;
            profile.GpuBudgetBytes=Math.Max(profile.GpuBudgetBytes,128L*1024*1024);
            profile.MaximumVisibleRocks=0;
            return profile;
        }
    }
}
