using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
namespace Omni.Editor.Manager.Tests
{
    public sealed class TerrainBillboardRendererTests
    {
        [Test]
        public void ProductMaterialCollectionIncludesDistinctBillboardMaterial()
        {
            var shader=Shader.Find("Hidden/InternalErrorShader"); Assert.That(shader,Is.Not.Null);
            var meshMaterial=new Material(shader);var billboardMaterial=new Material(shader);
            var asset=new BillboardAsset { material=billboardMaterial };var tree=new GameObject("Tree");
            try
            {
                var mesh=GameObject.CreatePrimitive(PrimitiveType.Cube);mesh.transform.SetParent(tree.transform,false);mesh.GetComponent<MeshRenderer>().sharedMaterial=meshMaterial;
                var far=new GameObject("Far");far.transform.SetParent(tree.transform,false);far.AddComponent<BillboardRenderer>().billboard=asset;far.SetActive(false);
                var materials=new List<Material>();OmniTerrainVegetationBinder.CollectTreeMaterials(tree,materials);
                Assert.That(materials,Is.EquivalentTo(new[]{meshMaterial,billboardMaterial}));
                OmniTerrainVegetationBinder.CollectTreeMaterials(tree,materials);Assert.That(materials.Count,Is.EqualTo(2));
                Assert.That(asset.material,Is.SameAs(billboardMaterial));
            }
            finally { Object.DestroyImmediate(tree);Object.DestroyImmediate(asset);Object.DestroyImmediate(meshMaterial);Object.DestroyImmediate(billboardMaterial); }
        }

        [Test]
        public void TreeWithMeshAndBillboardLodMustRetainBoth()
        {
            var owned=new List<Object>(); Terrain terrain=null; bool previous=LogAssert.ignoreFailingMessages;
            try
            {
                LogAssert.ignoreFailingMessages=true;
                var shader=Shader.Find("Hidden/InternalErrorShader"); Assert.That(shader,Is.Not.Null);
                var source=new Material(shader); var radial=new Material(shader); owned.Add(source);owned.Add(radial);
                var tree=new GameObject("Billboard LOD fixture"); owned.Add(tree); var group=tree.AddComponent<LODGroup>();
                var near=GameObject.CreatePrimitive(PrimitiveType.Cube); near.transform.SetParent(tree.transform,false);near.GetComponent<MeshRenderer>().sharedMaterial=source;
                var billboardAsset=new BillboardAsset { material=source, width=2f,height=3f,bottom=0f }; owned.Add(billboardAsset);
                billboardAsset.SetVertices(new[]{new Vector2(0,0),new Vector2(1,0),new Vector2(0,1),new Vector2(1,1)});
                billboardAsset.SetIndices(new ushort[]{0,2,1,1,2,3}); billboardAsset.SetImageTexCoords(new[]{new Vector4(0,0,1,1)});
                var far=new GameObject("Billboard"); far.transform.SetParent(tree.transform,false); var billboard=far.AddComponent<BillboardRenderer>();billboard.billboard=billboardAsset;
                group.SetLODs(new[]{new LOD(0.5f,new Renderer[]{near.GetComponent<MeshRenderer>()}),new LOD(0.05f,new Renderer[]{billboard})}); group.RecalculateBounds();
                var data=new TerrainData{heightmapResolution=33,size=new Vector3(100,10,100)};owned.Add(data);
                data.treePrototypes=new[]{new TreePrototype{prefab=tree}};
                data.SetTreeInstances(new[]{new TreeInstance{prototypeIndex=0,position=new Vector3(.2f,0,.2f),widthScale=1,heightScale=1,color=Color.white,lightmapColor=Color.white}},false);
                var terrainObject=Terrain.CreateTerrainGameObject(data);owned.Add(terrainObject);terrain=terrainObject.GetComponent<Terrain>();terrainObject.AddComponent<Omni.Logical.Transform>();
                terrainObject.AddComponent<RadialTerrainVegetationBinding>().Configure(data,new[]{new RadialTerrainVegetationBinding.MaterialPair{Source=source,Radial=radial}},new Material[0]);
                var renderers=new List<MeshRenderer>(); Assert.That(RadialTerrainVegetationBackend.TryPrepare(terrain,renderers,out string reason),Is.True,reason);
                Assert.That(RadialTerrainVegetationBackend.GetDiagnostics(terrain),Is.Empty,"Billboard LOD must not remove the whole tree");
                Assert.That(renderers,Is.Not.Empty,"Near mesh must remain");
                var copied=renderers[0].GetComponentInParent<LODGroup>();Assert.That(copied,Is.Not.Null);
                var lods=copied.GetLODs();Assert.That(lods.Length,Is.EqualTo(2));Assert.That(lods[1].renderers,Is.Not.Empty);Assert.That(lods[1].renderers[0],Is.Not.Null);
                var all=new List<Renderer>(); Assert.That(RadialTerrainVegetationBackend.TryPrepareAll(terrain,all,out reason),Is.True,reason); Assert.That(all.Count,Is.EqualTo(2));
                var generatedBillboard=lods[1].renderers[0] as BillboardRenderer; Assert.That(generatedBillboard,Is.Not.Null); Assert.That(all,Does.Contain(generatedBillboard));
                Assert.That(generatedBillboard.billboard,Is.Not.SameAs(billboardAsset));Assert.That(generatedBillboard.billboard.material,Is.SameAs(radial));Assert.That(billboardAsset.material,Is.SameAs(source));
                Assert.That(RadialTerrainVegetationBackend.TryGetPoseSource(generatedBillboard,out var pose),Is.True);Assert.That(pose,Is.SameAs(generatedBillboard.transform));
                var cameraObject=new GameObject("Billboard camera");owned.Add(cameraObject);var camera=cameraObject.AddComponent<Camera>();camera.enabled=false;camera.transform.position=new Vector3(20,0,20);terrain.treeDistance=100;
                RadialTerrainVegetationBackend.SetCameraVisibility(terrain,camera,true);Assert.That(generatedBillboard.enabled,Is.True);
                RadialTerrainVegetationBackend.SetCameraVisibility(terrain,camera,false);Assert.That(generatedBillboard.enabled,Is.False);
                var copiedAsset=generatedBillboard.billboard;RadialTerrainVegetationBackend.Release(terrain);Assert.That(generatedBillboard==null,Is.True);Assert.That(copiedAsset==null,Is.True);Assert.That(billboardAsset.material,Is.SameAs(source));
            }
            finally { RadialTerrainVegetationBackend.Release(terrain); for(int i=owned.Count-1;i>=0;i--)Object.DestroyImmediate(owned[i]);LogAssert.ignoreFailingMessages=previous; }
        }
    }
}