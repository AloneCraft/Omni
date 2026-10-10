using System;
using System.Collections.Generic;
using Omni.Converter;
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
        private static IDisposable s_MaterialSource;

        static OmniEntitiesDotsContentDetector()
        {
            s_Registration?.Dispose();
            s_MaterialSource?.Dispose();
            s_Registration = OmniDotsRadialGuard.Register(new OmniEntitiesDotsContentDetector());
            s_MaterialSource = OmniExternalMaterialSources.Register(new SubSceneMaterialSource());
            AssemblyReloadEvents.beforeAssemblyReload += () =>
            {
                s_Registration?.Dispose();
                s_Registration = null;
                s_MaterialSource?.Dispose();
                s_MaterialSource = null;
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

        /// <summary>
        /// 読み込み中のSubSceneが依存する永続Materialを返します。SubSceneが閉じていると、中のRendererは
        /// Sceneの走査に出ないため、Scene資産の依存から集めます（開発環境の許可がある間だけ）。
        /// </summary>
        private sealed class SubSceneMaterialSource : IOmniExternalMaterialSource
        {
            public IEnumerable<Material> EnumerateMaterials()
            {
                if (!OmniDotsRadialGuard.DevelopmentAllowed)
                {
                    yield break;
                }

                for (int index = 0; index < SceneManager.sceneCount; index++)
                {
                    Scene scene = SceneManager.GetSceneAt(index);
                    if (!scene.IsValid() || !scene.isLoaded)
                    {
                        continue;
                    }

                    foreach (GameObject root in scene.GetRootGameObjects())
                    {
                        foreach (SubScene subScene in root.GetComponentsInChildren<SubScene>(true))
                        {
                            string path = subScene.SceneAsset != null
                                ? AssetDatabase.GetAssetPath(subScene.SceneAsset)
                                : string.Empty;
                            if (string.IsNullOrEmpty(path))
                            {
                                continue;
                            }

                            foreach (string dependency in AssetDatabase.GetDependencies(path, true))
                            {
                                if (dependency.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
                                {
                                    yield return AssetDatabase.LoadAssetAtPath<Material>(dependency);
                                }
                            }
                        }
                    }
                }
            }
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
