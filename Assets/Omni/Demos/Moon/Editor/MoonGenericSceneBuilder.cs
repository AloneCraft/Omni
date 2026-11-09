using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;

namespace Omni.Moon.Editor{
    /// <summary>保存済みMoonを複製し、Moon2のMoonオブジェクトだけを汎用mesh rendererへ接続する。</summary>
    public static class MoonGenericSceneBuilder{
        public const string ScenePath=MoonSceneBuilder.Folder+"/Moon2.unity";

#if OMNI_DEVELOPMENT
        [MenuItem("Window/Omni Development/Moon/Build Moon2 Scene")]
#endif
        public static void Build(){
            if(EditorApplication.isPlayingOrWillChangePlaymode){throw new InvalidOperationException("Moon2 scene generation requires Edit Mode.");}
            var saved=EditorSceneManager.GetSceneManagerSetup();
            foreach(var item in saved){if(string.IsNullOrEmpty(item.path)||UnityEngine.SceneManagement.SceneManager.GetSceneByPath(item.path).isDirty){throw new InvalidOperationException("Open scenes must be saved and clean.");}}
            try{
                var scene=EditorSceneManager.OpenScene(MoonSceneBuilder.ScenePath,OpenSceneMode.Single);
                var setup=UnityEngine.Object.FindFirstObjectByType<MoonStreamingSetup>();
                if(setup==null){throw new InvalidOperationException("The source Moon scene has no streaming setup.");}
                var surface=setup.GetComponent<PlanetHeightTerrainSource>();
                if(surface==null){throw new InvalidOperationException("The source Moon scene is not the Surface reference.");}
                UnityEngine.Object.DestroyImmediate(surface);
                setup.gameObject.AddComponent<VirtualGeometryGeometryRenderer>();
                if(!EditorSceneManager.SaveScene(scene,ScenePath)){throw new InvalidOperationException("Could not save Moon2.");}
            }finally{EditorSceneManager.RestoreSceneManagerSetup(saved);}
        }
    }
}
