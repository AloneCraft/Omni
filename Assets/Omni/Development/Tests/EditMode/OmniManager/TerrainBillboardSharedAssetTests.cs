using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
namespace Omni.Editor.Manager.Tests {
public sealed class TerrainBillboardSharedAssetTests {
[Test] public void SharedAssetSurvivesAnotherPrototypeRollback() {
var owned=new List<Object>();Terrain terrain=null;bool old=LogAssert.ignoreFailingMessages;
try {
LogAssert.ignoreFailingMessages=true;var shader=Shader.Find("Hidden/InternalErrorShader");var src=new Material(shader);var radial=new Material(shader);var missing=new Material(shader);owned.Add(src);owned.Add(radial);owned.Add(missing);
var asset=new BillboardAsset{material=src,width=2,height=3};owned.Add(asset);asset.SetVertices(new[]{new Vector2(0,0),new Vector2(1,0),new Vector2(0,1),new Vector2(1,1)});asset.SetIndices(new ushort[]{0,2,1,1,2,3});asset.SetImageTexCoords(new[]{new Vector4(0,0,1,1)});
var good=new GameObject("Good");owned.Add(good);good.AddComponent<BillboardRenderer>().billboard=asset;
var bad=new GameObject("Bad");owned.Add(bad);var far=new GameObject("BillboardFirst");far.transform.SetParent(bad.transform,false);far.AddComponent<BillboardRenderer>().billboard=asset;var broken=GameObject.CreatePrimitive(PrimitiveType.Cube);broken.transform.SetParent(bad.transform,false);broken.GetComponent<MeshRenderer>().sharedMaterial=missing;
var data=new TerrainData{heightmapResolution=33,size=new Vector3(100,10,100)};owned.Add(data);data.treePrototypes=new[]{new TreePrototype{prefab=good},new TreePrototype{prefab=bad}};
data.SetTreeInstances(new[]{Tree(0,.2f),Tree(1,.4f),Tree(0,.6f)},false);
var go=Terrain.CreateTerrainGameObject(data);owned.Add(go);terrain=go.GetComponent<Terrain>();go.AddComponent<Omni.Logical.Transform>();go.AddComponent<RadialTerrainVegetationBinding>().Configure(data,new[]{new RadialTerrainVegetationBinding.MaterialPair{Source=src,Radial=radial}},new Material[0]);
var all=new List<Renderer>();Assert.That(RadialTerrainVegetationBackend.TryPrepareAll(terrain,all,out string reason),Is.True,reason);Assert.That(RadialTerrainVegetationBackend.GetDiagnostics(terrain).Count,Is.EqualTo(1));Assert.That(all.Count,Is.EqualTo(2));
var a=all[0] as BillboardRenderer;var b=all[1] as BillboardRenderer;Assert.That(a,Is.Not.Null);Assert.That(b,Is.Not.Null);var copy=a.billboard;Assert.That(copy,Is.SameAs(b.billboard));Assert.That(copy.material,Is.SameAs(radial));Assert.That(asset.material,Is.SameAs(src));
RadialTerrainVegetationBackend.Release(terrain);Assert.That(copy==null,Is.True,"shared clone must be released once");Assert.That(asset.material,Is.SameAs(src));
} finally {if(terrain!=null)RadialTerrainVegetationBackend.Release(terrain);for(int i=owned.Count-1;i>=0;i--)if(owned[i]!=null)Object.DestroyImmediate(owned[i]);LogAssert.ignoreFailingMessages=old;}
}
static TreeInstance Tree(int prototype,float x)=>new TreeInstance{prototypeIndex=prototype,position=new Vector3(x,0,.2f),widthScale=1,heightScale=1,color=Color.white,lightmapColor=Color.white};
}}
