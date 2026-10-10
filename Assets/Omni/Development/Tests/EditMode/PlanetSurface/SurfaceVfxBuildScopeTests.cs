using System;
using System.Reflection;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace Omni.PlanetSurface.Tests{
    /// <summary>明示した月面BuildのVFX検証が、Editor全体の別シーンへ漏れないことを検査します。</summary>
    public sealed class SurfaceVfxBuildScopeTests{
        [Test]
        public void ActualBuildScene_DoesNotValidateUnrelatedEditorBuildScenes(){
            Type type=null;
            foreach(var assembly in AppDomain.CurrentDomain.GetAssemblies()){
                type=assembly.GetType("Omni.Converter.RadialVfxBuildValidator");
                if(type!=null){break;}
            }
            Assert.That(type,Is.Not.Null);
            Assert.That(typeof(IProcessSceneWithReport).IsAssignableFrom(type),Is.True,
                "BuildPlayerOptions.scenesと異なるEditorBuildSettings.scenesを全件検査してはいけません。");
            Assert.That(typeof(IPreprocessBuildWithReport).IsAssignableFrom(type),Is.False);
            const string scenePath="Assets/Omni/Core/Verification/Functions/PlanetSurface/MoonSurfaceVerification.unity";
            Scene scene=SceneManager.GetSceneByPath(scenePath);
            bool opened=!scene.IsValid();
            if(opened){scene=EditorSceneManager.OpenScene(scenePath,OpenSceneMode.Additive);}
            try{
                var validator=(IProcessSceneWithReport)Activator.CreateInstance(type,true);
                MethodInfo validate=type.GetMethod("ValidateScene",BindingFlags.Static|BindingFlags.NonPublic);
                Assert.That(validate,Is.Not.Null);
                Assert.DoesNotThrow(()=>validate.Invoke(null,new object[]{scene}),"VFXのない月面を別シーンのVFXで拒否してはいけません。");
                Assert.DoesNotThrow(()=>validator.OnProcessScene(scene,null),"Build検証をPlay開始へ拡張してはいけません。");
                MethodInfo validateState=type.GetMethod("ValidateState",BindingFlags.Static|BindingFlags.NonPublic);
                Assert.That(validateState,Is.Not.Null);
                var stale=new RadialVfxSceneState{Backend=RadialVfxBackendState.Stale,RequiredAssets=1,ReadyAssets=0};
                var error=Assert.Throws<TargetInvocationException>(()=>validateState.Invoke(null,new object[]{stale}));
                Assert.That(error.InnerException,Is.TypeOf<BuildFailedException>(),"実際のBuildに含む未準備VFXは拒否を維持します。");
            }finally{
                if(opened){EditorSceneManager.CloseScene(scene,true);}
            }
        }
    }
}
