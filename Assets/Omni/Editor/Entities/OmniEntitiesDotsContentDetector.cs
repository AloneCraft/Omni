using System;
using Omni.Editor.Build;
using Unity.Entities;
using Unity.Rendering;
using Unity.Scenes;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Entities
{
    /// <summary>
    /// Entities Graphicsがある環境で、SubSceneとEntities Graphicsの描画Entityを
    /// <see cref="OmniDotsRadialGuard"/>へ報告します。
    /// </summary>
    [InitializeOnLoad]
    internal sealed class OmniEntitiesDotsContentDetector : OmniDotsRadialGuard.IDetector
    {
        private static IDisposable s_Registration;

        static OmniEntitiesDotsContentDetector()
        {
            s_Registration?.Dispose();
            s_Registration = OmniDotsRadialGuard.Register(new OmniEntitiesDotsContentDetector());
            AssemblyReloadEvents.beforeAssemblyReload += () =>
            {
                s_Registration?.Dispose();
                s_Registration = null;
            };
        }

        public int CountSubScenes(Scene scene)
        {
            if (!scene.IsValid())
            {
                return 0;
            }

            int count = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                count += root.GetComponentsInChildren<SubScene>(true).Length;
            }

            return count;
        }

        public int CountEntitiesGraphicsEntities()
        {
            int count = 0;
            foreach (World world in World.All)
            {
                if (world == null || !world.IsCreated)
                {
                    continue;
                }

                using EntityQuery query = world.EntityManager.CreateEntityQuery(
                    ComponentType.ReadOnly<MaterialMeshInfo>());
                count += query.CalculateEntityCount();
            }

            return count;
        }
    }
}
