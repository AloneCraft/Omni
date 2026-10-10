using System;
using System.Collections.Generic;
using Omni.Converter;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// TerminalShadowIsolationのRadialの列だけ、MaterialをRadial版へ一時的に差し替えます。
    /// </summary>
    /// <remarks>
    /// 保存するSceneは元のMaterialだけを参照するため（Radialの生成物は追跡しない）、撮影やテストで
    /// Radialの列を使う間だけ差し替え、<see cref="Dispose"/> で元へ戻します。Sceneは保存しません。
    /// 既にRadialの契約を宣言するMaterialはそのまま使います（OmniDiffuseは元のURP Litで保存したRadial版の候補なので差し替えます）。
    /// Radial版は <see cref="RadialMaterialPreparationService"/> が作る追跡しない生成物です。
    /// </remarks>
    public sealed class TerminalShadowIsolationRadialMaterials : IDisposable
    {
        private readonly List<(Renderer Renderer, Material[] Materials)> m_Originals =
            new List<(Renderer Renderer, Material[] Materials)>();

        private TerminalShadowIsolationRadialMaterials()
        {
        }

        /// <summary>差し替えたRendererの数です。</summary>
        public int ReplacedRendererCount => m_Originals.Count;

        /// <summary>Sceneの全経路のうち、Radialの列のMaterialをRadial版へ差し替えます。</summary>
        public static TerminalShadowIsolationRadialMaterials Apply(Scene scene)
        {
            var scope = new TerminalShadowIsolationRadialMaterials();
            var radialBySource = new Dictionary<Material, Material>();
            try
            {
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (TerminalShadowIsolationRoute route in
                             root.GetComponentsInChildren<TerminalShadowIsolationRoute>(true))
                    {
                        if (!route.UsesRadialMaterials)
                        {
                            continue;
                        }

                        foreach (Renderer renderer in route.GetComponentsInChildren<Renderer>(true))
                        {
                            scope.Replace(renderer, radialBySource);
                        }
                    }
                }
            }
            catch
            {
                scope.Dispose();
                throw;
            }

            // Scene BRGはMaterialの差し替えを検知しないので、所有を作り直させます（呼び出し側が更新を消化する）。
            Omni.BatchRendering.RadialSceneBatchRendererService.RequestRebuild();
            return scope;
        }

        /// <summary>差し替えたMaterialを元へ戻します。</summary>
        public void Dispose()
        {
            for (int index = m_Originals.Count - 1; index >= 0; index--)
            {
                if (m_Originals[index].Renderer != null)
                {
                    m_Originals[index].Renderer.sharedMaterials = m_Originals[index].Materials;
                }
            }
            m_Originals.Clear();
            Omni.BatchRendering.RadialSceneBatchRendererService.RequestRebuild();
        }

        private void Replace(Renderer renderer, Dictionary<Material, Material> radialBySource)
        {
            Material[] materials = renderer.sharedMaterials;
            Material[] replaced = null;
            for (int index = 0; index < materials.Length; index++)
            {
                Material source = materials[index];
                if (source == null || RadialMaterialContract.DeclaresRadialTransform(source))
                {
                    continue;
                }

                if (!radialBySource.TryGetValue(source, out Material radial))
                {
                    if (!RadialMaterialPreparationService.TryEnsure(
                            source, false, out radial, out _, out string reason) ||
                        !RadialMaterialContract.DeclaresRadialTransform(radial))
                    {
                        throw new InvalidOperationException(
                            "Could not prepare the Radial version of a TerminalShadowIsolation material: " +
                            source.name + ". " + reason);
                    }
                    radialBySource[source] = radial;
                }

                replaced ??= (Material[])materials.Clone();
                replaced[index] = radial;
            }

            if (replaced == null)
            {
                return;
            }

            m_Originals.Add((renderer, materials));
            renderer.sharedMaterials = replaced;
        }
    }
}
