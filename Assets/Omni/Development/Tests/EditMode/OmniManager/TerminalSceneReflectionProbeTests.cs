using System.Collections;
using System.Linq;
using NUnit.Framework;
using Omni.BatchRendering;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using Omni.TestSupport;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// TerminalSceneの焼成Reflection Probeを製品のScene BRGで焼くときの契約を検証します。
    /// 展示球の太陽ハイライトを透明板へ映す暖色の光点は、配布元（URP 3D Sample）に無い見た目で、
    /// Omniは足さない方針です（2026-10-10決定）。展示球はstaticでなく、Main Probeにも入りません。
    /// </summary>
    public sealed class TerminalSceneReflectionProbeTests
    {
        private static readonly string ScenePath="Assets/Scenes/Terminal/TerminalScene.unity";
        private const string TemporaryBakeFolder="Assets/__TerminalSceneReflectionProbeTests";

        // Room3 Bの真下にある制御台PedestalTestはstaticではないため、製品Scene BRGで焼いても
        // 本体も影も写ってはならない。修正前は影が床へ落ち、この領域の輝度が約0.08まで下がった。
        [UnityTest]
        public IEnumerator SceneBrgBakeExcludesNonStaticResidentsAndShadows(){
            SceneSetup[] setup=EditorSceneManager.GetSceneManagerSetup();
            RadialSceneBatchBackendMode originalMode=RadialBatchRendererRegistry.Mode;
            GameObject pedestal=null;
            ReflectionProbe probe=null;
            Texture baked=null;
            RadialLoadedScenesScope radial=null;
            try{
                UnityEngine.SceneManagement.Scene scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
                // 製品のProbeはRadial状態のScene BRGで焼きます。保存済みSceneは標準状態なので切り替えます。
                radial=RadialLoadedScenesScope.Enter(scene);
                GameObject[] roots=scene.GetRootGameObjects();
                probe=roots.SelectMany(root=>root.GetComponentsInChildren<ReflectionProbe>(true)).Single(item=>item.name=="Reflection Probe Room3 B");
                pedestal=roots.SelectMany(root=>root.GetComponentsInChildren<Transform>(true)).Single(item=>item.name=="PedestalTest"&&item.parent!=null&&item.parent.name=="ControlPanel2 (2)").gameObject;
                Assert.That(pedestal.GetComponentsInChildren<Renderer>(true).All(renderer=>(GameObjectUtility.GetStaticEditorFlags(renderer.gameObject)&StaticEditorFlags.ReflectionProbeStatic)==0),Is.True);
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.BatchRendererGroup);
                RadialSceneBatchRendererService.RequestRebuild();
                for(int frame=0;frame<60&&!(RadialSceneBatchRendererService.IsActive&&RadialSceneBatchRendererService.ResidentInstanceCount>0);frame++){
                    RadialSceneBatchRendererService.ProcessPendingChanges();
                    yield return null;
                }
                Assert.That(RadialSceneBatchRendererService.IsActive,Is.True,RadialSceneBatchRendererService.LastFailureReason);
                baked=probe.bakedTexture;
                float withPedestal=BakeFloorLuminance(probe,"with");
                pedestal.SetActive(false);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                yield return null;
                float withoutPedestal=BakeFloorLuminance(probe,"without");
                Assert.That(withPedestal,Is.EqualTo(withoutPedestal).Within(0.01f));
            }finally{
                if(pedestal!=null){
                    pedestal.SetActive(true);
                }
                radial?.Dispose();
                if(probe!=null){
                    probe.bakedTexture=baked;
                }
                RadialSceneBatchRendererService.SetMode(originalMode);
                AssetDatabase.DeleteAsset(TemporaryBakeFolder);
                if(setup.Length>0){
                    EditorSceneManager.RestoreSceneManagerSetup(setup);
                }else{
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                }
            }
        }

        private static float BakeFloorLuminance(ReflectionProbe probe,string label){
            if(!AssetDatabase.IsValidFolder(TemporaryBakeFolder)){
                AssetDatabase.CreateFolder("Assets","__TerminalSceneReflectionProbeTests");
            }
            string path=TemporaryBakeFolder+"/"+label+".exr";
            Assert.That(Lightmapping.BakeReflectionProbe(probe,path),Is.True);
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
            Texture cubemap=AssetDatabase.LoadAssetAtPath<Texture>(path);
            // -Y面で制御台が写る位置。EXRの上から124～131行目は、GPU読み戻しでは下から124～131行目に当たる。
            return ReadRegionMeanLuminance(cubemap,CubemapFace.NegativeY,new RectInt(109,cubemap.height-132,10,8));
        }

        private static float ReadRegionMeanLuminance(Texture cubemap,CubemapFace face,RectInt region){
            var converted=new Cubemap(cubemap.width,TextureFormat.RGBAHalf,false);
            try{
                Assert.That(Graphics.ConvertTexture(cubemap,converted),Is.True);
                AsyncGPUReadbackRequest request=AsyncGPUReadback.Request(converted,0,region.x,region.width,region.y,region.height,(int)face,1,TextureFormat.RGBAHalf);
                request.WaitForCompletion();
                Assert.That(request.hasError,Is.False);
                NativeArray<ushort> halves=request.GetData<ushort>();
                double sum=0;
                int count=0;
                for(int i=0;i+3<halves.Length;i+=4){
                    sum+=0.2126f*Mathf.HalfToFloat(halves[i])+0.7152f*Mathf.HalfToFloat(halves[i+1])+0.0722f*Mathf.HalfToFloat(halves[i+2]);
                    count++;
                }
                return (float)(sum/count);
            }finally{
                Object.DestroyImmediate(converted);
            }
        }
    }
}
