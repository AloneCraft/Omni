using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.EarthToMoon.Editor{
    public static partial class EarthToMoonSceneBuilder{
        public static readonly string PostProcessPath=Folder+"/Configuration/PostProcess.asset";

        /// <summary>
        /// P10のポストエフェクト。Main Cameraだけがポストエフェクトを描き(ConfigureCamera)、このSceneのグローバルVolumeで
        /// ACES、Bloom(しきい値1.0、強度0.3)、弱いVignette、露出(EarthToMoonPhaseExposureが毎フレーム設定)を掛けます。
        /// SSAO・被写界深度・モーションブラーは使いません。共有のURP資産は変更しません。
        /// </summary>
        private static void ConfigurePostProcess(Scene scene,EarthToMoonDirector director){
            VolumeProfile profile=AssetDatabase.LoadAssetAtPath<VolumeProfile>(PostProcessPath);
            if(profile==null){
                profile=ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile,PostProcessPath);
            }
            var tonemapping=ProfileComponent<Tonemapping>(profile);
            tonemapping.mode.Override(TonemappingMode.ACES);
            var bloom=ProfileComponent<Bloom>(profile);
            bloom.threshold.Override(1);bloom.intensity.Override(0.3f);
            var vignette=ProfileComponent<Vignette>(profile);
            vignette.intensity.Override(0.15f);vignette.smoothness.Override(0.4f);
            var adjustments=ProfileComponent<ColorAdjustments>(profile);
            adjustments.postExposure.Override(EarthToMoonPhaseExposure.EarthEv);
            EditorUtility.SetDirty(profile);
            GameObject g=RootObject(scene,"Post Process");
            var volume=g.GetComponent<Volume>();if(volume==null){volume=g.AddComponent<Volume>();}
            volume.isGlobal=true;volume.priority=0;volume.weight=1;volume.sharedProfile=profile;
            var exposure=g.GetComponent<EarthToMoonPhaseExposure>();if(exposure==null){exposure=g.AddComponent<EarthToMoonPhaseExposure>();}
            exposure.Configure(director,volume);
            EditorUtility.SetDirty(volume);EditorUtility.SetDirty(exposure);
        }

        private static T ProfileComponent<T>(VolumeProfile profile) where T:VolumeComponent{
            if(profile.TryGet(out T component)){return component;}
            component=profile.Add<T>(false);
            component.name=typeof(T).Name;
            AssetDatabase.AddObjectToAsset(component,profile);
            return component;
        }
    }
}
