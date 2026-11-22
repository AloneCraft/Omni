using System.Collections.Generic;
using Omni.Converter;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.PcgWfc.Dots.Editor{
    /// <summary>
    /// <see cref="VoxelArena"/> が実行時に作るチャンクの Renderer の Material(永続の資産)を、Radial への切り替えの対象に載せる。
    /// チャンクの Renderer は Play するまで存在しないので、Scene の Renderer を走査する切り替えには見つからず、
    /// URP Lit のまま標準の深度で描かれていた(動くブロックの Radial の深度と、前後関係が合わない)。
    /// Omni の外部 Material 供給元(<see cref="IOmniExternalMaterialSource"/>)として登録し、切り替えに見つけてもらう。
    /// </summary>
    [InitializeOnLoad]
    internal static class VoxelArenaRadialMaterialSource{
        private sealed class Source:IOmniExternalMaterialSource{
            public IEnumerable<Material> EnumerateMaterials(){
                var result=new List<Material>();
                for(int i=0;i<SceneManager.sceneCount;i++){
                    Scene scene=SceneManager.GetSceneAt(i);
                    if(!scene.isLoaded){continue;}
                    foreach(GameObject root in scene.GetRootGameObjects()){
                        foreach(VoxelArena arena in root.GetComponentsInChildren<VoxelArena>(true)){
                            if(arena!=null&&arena.Material!=null){result.Add(arena.Material);}
                        }
                    }
                }
                return result;
            }
        }

        static VoxelArenaRadialMaterialSource(){
            System.IDisposable registration=OmniExternalMaterialSources.Register(new Source());
            AssemblyReloadEvents.beforeAssemblyReload+=registration.Dispose;
        }
    }
}
