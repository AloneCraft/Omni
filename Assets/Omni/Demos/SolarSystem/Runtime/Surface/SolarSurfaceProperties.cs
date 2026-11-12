using System;
using UnityEngine;
using VirtualGeometry.World;

namespace Omni.SolarSystem.Surface{
    /// <summary>SolarSystemの地表で、タイル・画素法線(VG の PlanetNoiseShadingSource)・色のゆらぎ(VG の PlanetNoiseColorSource)をCellへ渡す。</summary>
    internal sealed class SolarSurfaceProperties:IPlanetCellPropertySource{
        /// <summary>色のゆらぎの強さ(色に掛ける 1 ± この値)。</summary>
        public const float ColorNoiseStrength=.08f;
        private readonly PlanetNoiseShadingSource shading;
        private readonly PlanetNoiseColorSource color;
        public SolarSurfaceProperties(IPlanetCellPropertySource tiles,PlanetNoiseShadingSource shading,SolarSurfaceDefinition definition,int capacity){
            this.shading=shading;
            // 色のゆらぎは内側にタイルを持つ(タイル → ゆらぎの順に書く)。
            this.color=new PlanetNoiseColorSource(tiles,definition.ReferenceRadiusMeters,Math.Max(.01,definition.SourceAlbedoMeters),ColorNoiseStrength,ColorSeed(definition),capacity);
        }
        /// <summary>色のゆらぎのシード。月は月の共通の値(BodySurfaceProfiles.Moon.ColorSeed)と同じになる。</summary>
        public static uint ColorSeed(SolarSurfaceDefinition definition)=>definition.DetailSeed^((uint)definition.Body*0x9e3779b9u);
        public void WriteProperties(in PlanetCellKey key,float priority,MaterialPropertyBlock block){
            this.color.WriteProperties(in key,priority,block);
            if(this.shading!=null)this.shading.WriteProperties(in key,priority,block);else block.SetVector("_VGNoiseShadingInfo",Vector4.zero);
        }
    }
    public sealed partial class SolarSurfaceController{
        /// <summary>クレーターの凹みを入れる最も細かいメッシュの間隔(m)。間隔0の問い合わせ(接地)に使う。</summary>
        public const double CraterMinimumSpacingMeters=0.05;
        /// <summary>天体の生成クレーターの場。月の共通の値(BodySurfaceProfiles.Moon.Craters)を持つ天体だけ。それ以外は null。</summary>
        internal static PlanetCraterField CreateCraterField(SolarSurfaceDefinition definition){
            if(definition.Body!=Omni.SolarSystem.Ephemeris.SolarBody.Moon){return null;}
            var c=Omni.Demos.Bodies.BodySurfaceProfiles.Moon.Craters;
            if(c==null){return null;}
            return new PlanetCraterField(definition.ReferenceRadiusMeters,new PlanetCraterSettings(c.Seed,c.Levels,c.SmallestDiameterMeters,c.EquilibriumLimitMeters));
        }
        private void ConfigureSurfaceDetails(SolarSurfaceDefinition definition){
            PlanetNoiseShadingSource shading=null;
            // ゼロ振幅の推定地形は細部の起伏を新しい実測値に置き換えない。
            if(definition.SourceHeightMeters>0&&this.m_Heights is PlanetAmplifiedHeightProvider layer&&layer.CutoffAmplitudeMeters>0&&(!(layer.Basis is PlanetAmplifiedHeightProvider inner)||inner.CutoffAmplitudeMeters>0)){
                shading=PlanetNoiseShadingSource.Create(this.m_Heights,this.m_Terrain.PoolCapacity);this.m_Heights=shading;
            }
            IPlanetCellPropertySource properties=new SolarSurfaceProperties(this.m_Connector!=null?this.m_Connector.Tiles:null,shading,definition,this.m_Terrain.PoolCapacity);
            // 生成クレーターの陰影へ、高さと同じ場の Cell ごとの値を渡す(月だけ)。
            if(this.m_CraterField!=null){properties=new PlanetCraterShadingSource(properties,this.m_CraterField,this.m_Terrain.PoolCapacity);}
            this.m_Terrain.CellProperties=properties;
            // x(色画像の画素)と w(色のゆらぎの強さ)は PlanetNoiseColorSource が Cell ごとに _VGColorNoiseInfo へ書く。ここは y(高さの画素)と z(半径)を使う。
            this.m_Material.SetVector("_SolarSourceResolution",new Vector4((float)definition.SourceAlbedoMeters,(float)definition.SourceHeightMeters,(float)definition.ReferenceRadiusMeters,SolarSurfaceProperties.ColorNoiseStrength));
            this.m_Terrain.ProceduralSourceMeters=(float)definition.SourceHeightMeters;
            if(definition.SourceHeightMeters>0)this.m_Terrain.SelectedBudgetFraction=Math.Max(this.m_Terrain.SelectedBudgetFraction,.4f);
            this.m_Terrain.PredictionEnabled=true;
        }
    }
}
