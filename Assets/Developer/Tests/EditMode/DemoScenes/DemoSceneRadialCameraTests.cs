using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.DemoScenes.Tests{
    /// <summary>
    /// 天体規模のデモの保存済み Scene で、カメラの RadialCamera が有効であること。
    /// これらのカメラは Unity の Camera の far が 1000 m なので、RadialCamera が無効だと 1 km より遠い物が切られて描かれない
    /// (描画方式の記録が標準のときは自動で有効に戻らない)。fbdd4d21 が Scene を標準状態の形(RadialCamera 無効)へそろえたときに、
    /// Moon・SolarSystem・CosmicEvents・CosmicHierarchy で何も描かれず、EarthToMoon の降下と Asteria の海・軌道線が欠けた。
    /// </summary>
    public sealed class DemoSceneRadialCameraTests{
        [TestCase("Assets/Omni/Demos/Moon/Moon.unity")]
        [TestCase("Assets/Omni/Demos/SolarSystem/SolarSystem.unity")]
        [TestCase("Assets/Omni/Demos/EarthToMoon/EarthToMoon.unity")]
        [TestCase("Assets/Omni/Demos/CosmicScale/CosmicScale.unity")]
        [TestCase("Assets/Omni/Demos/CosmicScale/CosmicEvents.unity")]
        [TestCase("Assets/Omni/Demos/CosmicScale/CosmicHierarchy.unity")]
        [TestCase("Assets/Developer/Prototypes/Asteria/Asteria.unity")]
        public void TheSavedMainCameraKeepsRadialCameraEnabled(string scenePath){
            Scene scene=EditorSceneManager.OpenScene(scenePath,OpenSceneMode.Additive);
            try{
                RadialCamera radial=null;
                foreach(GameObject root in scene.GetRootGameObjects()){
                    foreach(Camera camera in root.GetComponentsInChildren<Camera>(true)){
                        if(!camera.CompareTag("MainCamera")){continue;}
                        radial=camera.GetComponent<RadialCamera>();
                        if(radial!=null){break;}
                    }
                    if(radial!=null){break;}
                }
                Assert.That(radial,Is.Not.Null,scenePath+": MainCamera に RadialCamera がありません。");
                Assert.That(radial.enabled,Is.True,scenePath+": RadialCamera が無効で保存されています(遠方が Camera の far で切られます)。");
            }finally{
                if(scene.IsValid()&&scene.isLoaded&&SceneManager.sceneCount>1){EditorSceneManager.CloseScene(scene,true);}
            }
        }
    }
}
