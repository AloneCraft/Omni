using System;
using System.Collections.Generic;
using Omni.Editor.Build;
using Unity.Entities;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Development.DotsRadial.Editor
{
    /// <summary>サンプルの17 MaterialのShaderの状態です。</summary>
    public enum DotsRadialSampleShaderState
    {
        /// <summary>カタログかMaterialが無く、判定できません。</summary>
        Missing,
        /// <summary>すべて標準URPのShaderです（保存する状態）。</summary>
        Standard,
        /// <summary>すべてRadial版のShaderです。</summary>
        Radial,
        /// <summary>標準とRadialが混ざっています。</summary>
        Mixed,
    }

    /// <summary>
    /// DOTSサンプルのMaterialの状態と、Omni Managerの切替への参加です。
    /// </summary>
    /// <remarks>
    /// サンプルは標準URPのMaterialで保存します。開発環境ではOmni Managerの「対数レンダリング」が、
    /// 製品の切替（<c>OmniMaterialShaderSwitchService</c>）で17 MaterialのShaderを非DOTSと同じ手順で切り替えます
    /// （開発環境の許可（Omni.ProjectMaintenanceのOmniDevelopmentDotsAllowance）が前提）。サンプルのカタログは所有者として登録し、
    /// Rendererを持たないMaterialを切替の対象に加え、切替後のEditor World再構築を受けます。
    /// 保存とコミットの前にManagerの「標準レンダリング」で標準へ戻します。設計: DevelopmentDocs/Plans/0.2.0/DotsRadialDevelopmentSwitch.md。
    /// </remarks>
    [InitializeOnLoad]
    public static class DotsRadialSampleState
    {
        private static IDisposable s_Registration;

        static DotsRadialSampleState()
        {
            s_Registration?.Dispose();
            s_Registration = OmniDotsRadialGuard.RegisterMaterialOwner(new Owner());
            AssemblyReloadEvents.beforeAssemblyReload += () =>
            {
                s_Registration?.Dispose();
                s_Registration = null;
            };
        }

        /// <summary>17 MaterialのShaderの状態を返します。</summary>
        public static DotsRadialSampleShaderState GetState()
        {
            DotsRadialCatalogAsset catalog = LoadCatalog();
            if (catalog == null || catalog.Entries.Count != DotsRadialShaderDefinitions.All.Count)
            {
                return DotsRadialSampleShaderState.Missing;
            }

            int radial = 0;
            int standard = 0;
            foreach (DotsRadialCatalogAsset.Entry entry in catalog.Entries)
            {
                if (entry == null || entry.Material == null || entry.Material.shader == null)
                {
                    return DotsRadialSampleShaderState.Missing;
                }

                if (entry.UsesRadialShader)
                {
                    radial++;
                }
                else if (entry.IsExpectedShader(entry.Material.shader))
                {
                    standard++;
                }
                else
                {
                    return DotsRadialSampleShaderState.Missing;
                }
            }

            if (radial == catalog.Entries.Count)
            {
                return DotsRadialSampleShaderState.Radial;
            }

            return standard == catalog.Entries.Count
                ? DotsRadialSampleShaderState.Standard
                : DotsRadialSampleShaderState.Mixed;
        }

        private static DotsRadialCatalogAsset LoadCatalog()
        {
            return AssetDatabase.LoadAssetAtPath<DotsRadialCatalogAsset>(DotsRadialSampleBuilder.CatalogPath);
        }

        private static bool IsSampleSceneLoaded()
        {
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                if (scene.isLoaded &&
                    (scene.path == DotsRadialSampleBuilder.ThreeDimensionalScenePath ||
                     scene.path == DotsRadialSampleBuilder.ComparisonScenePath))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>サンプルのSceneを読み込んでいる間だけ、カタログのMaterialを切替の対象にします。</summary>
        private sealed class Owner : OmniDotsRadialGuard.IMaterialOwner
        {
            public IEnumerable<Material> EnumerateMaterials()
            {
                if (!IsSampleSceneLoaded())
                {
                    yield break;
                }

                DotsRadialCatalogAsset catalog = LoadCatalog();
                if (catalog == null)
                {
                    yield break;
                }

                foreach (DotsRadialCatalogAsset.Entry entry in catalog.Entries)
                {
                    if (entry != null && entry.Material != null)
                    {
                        yield return entry.Material;
                    }
                }
            }

            public int CountRadialPositionedEntities()
            {
                int count = 0;
                foreach (World world in World.All)
                {
                    if (world == null || !world.IsCreated)
                    {
                        continue;
                    }

                    using EntityQuery query = world.EntityManager.CreateEntityQuery(
                        ComponentType.ReadOnly<DotsRadialUseTransform>());
                    count += query.CalculateEntityCount();
                }

                return count;
            }

            public void OnMaterialsSwitched()
            {
                // Entities GraphicsのRenderMeshArrayと明示描画を、新しいShaderで作り直します。
                DotsRadialEditorWorldLifetime.RestartLoadedOwners();
            }
        }
    }
}
