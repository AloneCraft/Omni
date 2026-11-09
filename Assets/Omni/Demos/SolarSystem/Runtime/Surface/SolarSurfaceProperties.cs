using System;
using System.Collections.Generic;
using UnityEngine;
using VirtualGeometry.World;

namespace Omni.SolarSystem.Surface{
    /// <summary>SolarSystemの地表で、タイルと独立した高精度の色noise原点・画素法線をCellへ渡す。</summary>
    internal sealed class SolarSurfaceProperties:IPlanetCellPropertySource{
        private readonly IPlanetCellPropertySource tiles;
        private readonly PlanetNoiseShadingSource shading;
        private readonly PlanetAmplifiedHeightProvider color;
        private readonly Omni.Logical.Scalar radius;
        private readonly Dictionary<PlanetCellKey,Vector4[][]> cache=new Dictionary<PlanetCellKey,Vector4[][]>();
        private readonly int capacity;
        private static readonly int Info=Shader.PropertyToID("_SolarColorNoiseInfo");
        private static readonly int[] Arrays={Shader.PropertyToID("_SolarColorNoiseA"),Shader.PropertyToID("_SolarColorNoiseB"),Shader.PropertyToID("_SolarColorNoiseC"),Shader.PropertyToID("_SolarColorNoiseD")};
        public SolarSurfaceProperties(IPlanetCellPropertySource tiles,PlanetNoiseShadingSource shading,SolarSurfaceDefinition definition,int capacity){
            this.tiles=tiles;this.shading=shading;this.capacity=Math.Max(1,capacity);
            Omni.Logical.Scalar.TryFromDouble(definition.ReferenceRadiusMeters,out this.radius);
            double source=Math.Max(.01,definition.SourceAlbedoMeters);
            this.color=new PlanetAmplifiedHeightProvider(PlanetZeroHeightProvider.Instance,definition.ReferenceRadiusMeters,source*2,1,.8,.0026,definition.DetailSeed^((uint)definition.Body*0x9e3779b9u));
        }
        public void WriteProperties(in PlanetCellKey key,float priority,MaterialPropertyBlock block){
            this.tiles?.WriteProperties(in key,priority,block);
            if(this.shading!=null)this.shading.WriteProperties(in key,priority,block);else block.SetVector("_VGNoiseShadingInfo",Vector4.zero);
            if(!this.cache.TryGetValue(key,out var values)){
                if(!PlanetCellFrame.TryCreate(in key,in this.radius,out var frame))return;
                PlanetCellMeshBuilder.CenterDirection(in frame,out double x,out double y,out double z);
                int count=Math.Min(32,this.color.Octaves);values=new Vector4[4][];for(int a=0;a<4;a++)values[a]=new Vector4[count];
                for(int i=0;i<count;i++){
                    PlanetNoiseLattice.TryEncodeLayer(this.color,x,y,z,this.color.OctaveWavelength(i)*.25,out var a,out var b,out var c,out var d);
                    b.w=1;values[0][i]=a;values[1][i]=b;values[2][i]=c;values[3][i]=d;
                }
                if(this.cache.Count>=this.capacity)this.cache.Clear();this.cache.Add(key,values);
            }
            block.SetVector(Info,new Vector4(values[0].Length,0,0,0));
            for(int a=0;a<4;a++)block.SetVectorArray(Arrays[a],values[a]);
        }
    }
    public sealed partial class SolarSurfaceController{
        private void ConfigureSurfaceDetails(SolarSurfaceDefinition definition){
            PlanetNoiseShadingSource shading=null;
            // ゼロ振幅の推定地形は細部の起伏を新しい実測値に置き換えない。
            if(definition.SourceHeightMeters>0&&this.m_Heights is PlanetAmplifiedHeightProvider layer&&layer.CutoffAmplitudeMeters>0&&(!(layer.Basis is PlanetAmplifiedHeightProvider inner)||inner.CutoffAmplitudeMeters>0)){
                shading=PlanetNoiseShadingSource.Create(this.m_Heights,this.m_Terrain.PoolCapacity);this.m_Heights=shading;
            }
            this.m_Terrain.CellProperties=new SolarSurfaceProperties(this.m_Connector!=null?this.m_Connector.Tiles:null,shading,definition,this.m_Terrain.PoolCapacity);
            this.m_Material.SetVector("_SolarSourceResolution",new Vector4((float)definition.SourceAlbedoMeters,(float)definition.SourceHeightMeters,(float)definition.ReferenceRadiusMeters,.08f));
            this.m_Terrain.ProceduralSourceMeters=(float)definition.SourceHeightMeters;
            if(definition.SourceHeightMeters>0)this.m_Terrain.SelectedBudgetFraction=Math.Max(this.m_Terrain.SelectedBudgetFraction,.4f);
            this.m_Terrain.PredictionEnabled=true;
        }
    }
}
