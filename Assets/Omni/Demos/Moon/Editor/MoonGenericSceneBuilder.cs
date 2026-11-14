using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;

namespace Omni.Moon.Editor{
    /// <summary>保存済みの Surface 版(OldMoon)を複製し、Moon オブジェクトだけを汎用 mesh renderer へ接続して、Moon のデモの Scene として保存する。</summary>
    public static class MoonGenericSceneBuilder{
        public const string ScenePath=MoonSceneBuilder.ScenePath;

        public static void Build(){
            if(EditorApplication.isPlayingOrWillChangePlaymode){throw new InvalidOperationException("Moon scene generation requires Edit Mode.");}
            var saved=EditorSceneManager.GetSceneManagerSetup();
            foreach(var item in saved){if(string.IsNullOrEmpty(item.path)||UnityEngine.SceneManagement.SceneManager.GetSceneByPath(item.path).isDirty){throw new InvalidOperationException("Open scenes must be saved and clean.");}}
            try{
                var scene=EditorSceneManager.OpenScene(MoonSceneBuilder.SurfaceScenePath,OpenSceneMode.Single);
                var setup=UnityEngine.Object.FindAnyObjectByType<MoonStreamingSetup>();
                if(setup==null){throw new InvalidOperationException("The source Moon scene has no streaming setup.");}
                var surface=setup.GetComponent<PlanetHeightTerrainSource>();
                if(surface==null){throw new InvalidOperationException("The source Moon scene is not the Surface reference.");}
                UnityEngine.Object.DestroyImmediate(surface);
                setup.gameObject.AddComponent<VirtualGeometryGeometryRenderer>();
                if(!EditorSceneManager.SaveScene(scene,ScenePath)){throw new InvalidOperationException("Could not save Moon.");}
            }finally{EditorSceneManager.RestoreSceneManagerSetup(saved);}
        }
    }
}
