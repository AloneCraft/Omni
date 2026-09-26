using System.Linq;
using NUnit.Framework;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// TerminalSceneの焼成Reflection Probeへ展示球を含める契約を検証します。
    /// 見本Terminalの透明板にある暖色の光点は、Main Probeへ焼き込まれた展示球の太陽ハイライトを
    /// 奥側のPlatform Glassが環境反射したものです。展示球はstaticではないため、
    /// Reflection Probe Staticが外れると再焼成で光点が消えます。
    /// </summary>
    public sealed class TerminalSceneReflectionProbeTests
    {
        private const string ScenePath="Assets/Scenes/Terminal/TerminalScene.unity";
        private const string MainProbeData="Assets/Scenes/Terminal/TerminalScene/ReflectionProbe-2.exr";
        // 焼成データの+Z面の最大輝度は、展示球のハイライトを含むと約170、含まない旧データでは約13です。
        private const float DisplayBallHighlightMinimum=50f;

        [Test]
        public void DisplayBallIsBakedIntoMainProbe(){
            SceneSetup[] setup=EditorSceneManager.GetSceneManagerSetup();
            try{
                UnityEngine.SceneManagement.Scene scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
                GameObject[] roots=scene.GetRootGameObjects();
                {
                    //展示球の全RendererがReflection Probe Staticであること
                    Transform ball=roots.SelectMany(root=>root.GetComponentsInChildren<Transform>(true)).Single(item=>item.name=="UnityMaterialBall");
                    Renderer[] renderers=ball.GetComponentsInChildren<Renderer>(true);
                    Assert.That(renderers,Is.Not.Empty);
                    foreach(Renderer renderer in renderers){
                        Assert.That(
                            GameObjectUtility.GetStaticEditorFlags(renderer.gameObject)&StaticEditorFlags.ReflectionProbeStatic,
                            Is.EqualTo(StaticEditorFlags.ReflectionProbeStatic),
                            renderer.name+"が焼成Reflection Probeから外れると透明板の光点が消えます。");
                    }
                }
                {
                    //Main Probeの焼成データの+Z面に展示球のハイライトがあること
                    ReflectionProbe main=roots.SelectMany(root=>root.GetComponentsInChildren<ReflectionProbe>(true)).Single(item=>item.name=="Reflection Probe Main");
                    Assert.That(main.mode,Is.EqualTo(ReflectionProbeMode.Baked));
                    Assert.That(AssetDatabase.GetAssetPath(main.bakedTexture),Is.EqualTo(MainProbeData));
                    Assert.That(ReadFacePeakLuminance(main.bakedTexture,CubemapFace.PositiveZ),Is.GreaterThan(DisplayBallHighlightMinimum));
                }
            }finally{
                if(setup.Length>0){
                    EditorSceneManager.RestoreSceneManagerSetup(setup);
                }else{
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                }
            }
        }

        private static float ReadFacePeakLuminance(Texture cubemap,CubemapFace face){
            // 焼成CubemapはBC6H圧縮でCPUから読めないため、GPUでHalfへ変換して読み戻します。
            var converted=new Cubemap(cubemap.width,TextureFormat.RGBAHalf,false);
            try{
                Assert.That(Graphics.ConvertTexture(cubemap,converted),Is.True);
                AsyncGPUReadbackRequest request=AsyncGPUReadback.Request(converted,0,0,cubemap.width,0,cubemap.height,(int)face,1,TextureFormat.RGBAHalf);
                request.WaitForCompletion();
                Assert.That(request.hasError,Is.False);
                NativeArray<ushort> halves=request.GetData<ushort>();
                float peak=0f;
                for(int i=0;i+3<halves.Length;i+=4){
                    float luminance=0.2126f*Mathf.HalfToFloat(halves[i])+0.7152f*Mathf.HalfToFloat(halves[i+1])+0.0722f*Mathf.HalfToFloat(halves[i+2]);
                    peak=Mathf.Max(peak,luminance);
                }
                return peak;
            }finally{
                Object.DestroyImmediate(converted);
            }
        }
    }
}
