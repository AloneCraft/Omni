using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using VirtualGeometry.World;

namespace VirtualizedGeometry{
    public sealed partial class VirtualGeometryRenderFeature{
        private sealed partial class DrawPass{
            private sealed class IndexedTerrainItem{
                public IVirtualGeometryIndexedTerrain Source;
                public VirtualGeometryDrawPlacement Placement;
                public Material Material;
                public int Pass;
                public PerObjectLighting Lighting;
                public readonly Vector4[] Planes=new Vector4[6];
            }
            private readonly List<IndexedTerrainItem> indexedTerrainItems=new List<IndexedTerrainItem>();
            private int indexedTerrainCount;

            private void CollectIndexedTerrain(IVirtualGeometryIndexedTerrain source,in VirtualGeometryDrawPlacement placed,
                UniversalLightData lightData,bool normals){
                if(!source.TryResolveDrawMaterial(0,out Material material,out int pass)){return;}
                if(prepassStage){pass=material.FindPass(normals?"VirtualGeometryDepthNormalsTerrain":"VirtualGeometryDepthOnlyTerrain");}
                if(pass<0){return;}
                if(indexedTerrainCount==indexedTerrainItems.Count){indexedTerrainItems.Add(new IndexedTerrainItem());}
                var item=indexedTerrainItems[indexedTerrainCount++];
                item.Source=source;item.Placement=placed;item.Material=material;item.Pass=pass;
                if(!lightingByLayer.TryGetValue(source.Layer,out PerObjectLighting lighting)){
                    lighting=CollectLights(lightData,source.Layer);lightingByLayer.Add(source.Layer,lighting);
                }
                item.Lighting=lighting;
            }

            private void EmitIndexedTerrain(RenderGraph graph,UniversalResourceData resources,TextureHandle depthTarget,TextureHandle normalsTarget,bool normals){
                for(int i=0;i<indexedTerrainCount;i++){
                    var item=indexedTerrainItems[i];var source=item.Source;if(!source.IsAlive){continue;}var placed=item.Placement;
                    MaterialPropertyBlock properties=placed.Properties;
                    for(int a=0;a<AmbientIds.Length;a++){properties.SetVector(AmbientIds[a],item.Lighting.Ambient[a]);}
                    properties.SetVector(LightDataId,item.Lighting.LightData);properties.SetVector(PackedLightIndicesId,item.Lighting.PackedLightIndices);
                    bool invert=placed.ObjectToWorld.determinant<0;
                    properties.SetVector(WorldTransformParamsId,new Vector4(0,0,0,invert?-1:1));
                    if(ReflectionProbe.defaultTexture!=null){properties.SetTexture(SpecCubeId,ReflectionProbe.defaultTexture);properties.SetVector(SpecCubeHdrId,ReflectionProbe.defaultTextureHDRDecodeValues);}
                    Plane[] planes=placed.Planes;
                    Vector4[] planeVectors=item.Planes;
                    if(planes!=null&&planes.Length==6){for(int p=0;p<6;p++){planeVectors[p]=new Vector4(planes[p].normal.x,planes[p].normal.y,planes[p].normal.z,planes[p].distance);}}
                    else{for(int p=0;p<6;p++){planeVectors[p]=this.planeVectors[p];}}
                    TextureHandle color=prepassStage?(normals?normalsTarget:default):resources.activeColorTexture;
                    try{
                        if(source.TryPrepareGpuRecords(graph,prepassStage,out var gpu)){
                            PlanetIndexedGraph.RecordGpuCut(graph,gpu.Batch,in gpu.Records,in gpu.View,source.IndexedCullShader,
                                gpu.Pool.Vertices,gpu.Pool.Bounds,color,depthTarget,item.Material,item.Pass,properties,placed.ObjectToWorld,placed.ObjectToCull,
                                planeVectors,placed.MaximumScale,source.EnableFrustumCulling,invert,!prepassStage,source.TerrainWords,source.TerrainStorage);
                        }else{
                            PlanetIndexedGraph.Record(graph,source.GetIndexedBatch(prepassStage),source.IndexedCullShader,
                                graph.ImportBuffer(source.TerrainVertices),graph.ImportBuffer(source.TerrainBounds),color,depthTarget,
                                item.Material,item.Pass,properties,placed.ObjectToWorld,placed.ObjectToCull,planeVectors,placed.MaximumScale,
                                source.EnableFrustumCulling,invert,!prepassStage,source.TerrainWords,source.TerrainStorage);
                        }
                    }catch(System.Exception error){source.AbortGpuRecords("Terrain Feature recording failed: "+error.Message);throw;}
                    source.MarkVirtualDrawn();
                }
            }
        }
    }
}
