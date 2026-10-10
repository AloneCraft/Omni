using System;
using System.Collections.Generic;
using System.Reflection;
using Omni.Converter;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 比較Sceneの、Radialの列（<see cref="RadialComparisonColumn.UsesRadialMaterials"/>）のMaterialだけを、
    /// 使う間だけRadial版へ差し替えます。<see cref="Dispose"/>で元へ戻します。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 保存する比較Sceneは全ての列で元（URP）のMaterialを参照します（追跡する資産はRadialの生成物を参照しない）。
    /// Radial版は<see cref="RadialMaterialPreparationService.TryEnsure"/>が<c>Assets/Radial</c>に作る追跡しない生成物です。
    /// </para>
    /// <para>
    /// 差し替えるもの: 印の下のRendererの<c>sharedMaterials</c>、Terrainの<c>materialTemplate</c>、
    /// Sceneの<see cref="StandardUrpShaderExplicitPassFixture"/>のRadialの列、Radial版の候補として登録したMaterial
    /// （<see cref="RadialComparisonAssets"/>）を使うRendererの枠、<see cref="LightingVerificationController"/>の
    /// Omni側の見本のMaterial。URPの列には触れません。
    /// 既にRadialの契約を宣言するMaterialはそのまま使います。元の<c>.mat</c>は書き換えず、Sceneも保存しません。
    /// 開始時に未保存の変更が無かったSceneは、戻した後も未保存の変更なしに戻します。
    /// </para>
    /// </remarks>
    public sealed class RadialComparisonScope : IDisposable
    {
        private readonly List<(Renderer Renderer, Material[] Materials)> m_Renderers =
            new List<(Renderer Renderer, Material[] Materials)>();
        private readonly List<(Terrain Terrain, Material Template)> m_Terrains =
            new List<(Terrain Terrain, Material Template)>();
        private readonly List<StandardUrpShaderExplicitPassFixture> m_ExplicitPasses =
            new List<StandardUrpShaderExplicitPassFixture>();
        private readonly List<(LightingVerificationController Controller, Material Previous)> m_Controllers =
            new List<(LightingVerificationController Controller, Material Previous)>();
        private readonly Dictionary<Material, Material> m_RadialBySource =
            new Dictionary<Material, Material>();
        private readonly Scene m_Scene;
        private readonly bool m_WasDirty;
        private bool m_Disposed;

        private RadialComparisonScope(Scene scene)
        {
            m_Scene = scene;
            m_WasDirty = scene.isDirty;
        }

        /// <summary>差し替えたRendererの数です。</summary>
        public int ReplacedRendererCount => m_Renderers.Count;

        /// <summary>差し替えたTerrainの数です。</summary>
        public int ReplacedTerrainCount => m_Terrains.Count;

        /// <summary>Sceneが比較の列の印を持つならtrueです。</summary>
        public static bool HasComparisonColumns(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return false;
            }

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.GetComponentInChildren<RadialComparisonColumn>(true) != null)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>SceneのRadialの列をRadial版へ差し替えます。Radial版を用意できなければ戻してから例外を投げます。</summary>
        public static RadialComparisonScope Apply(Scene scene)
        {
            var scope = new RadialComparisonScope(scene);
            try
            {
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (RadialComparisonColumn column in
                             root.GetComponentsInChildren<RadialComparisonColumn>(true))
                    {
                        if (!column.UsesRadialMaterials)
                        {
                            continue;
                        }

                        foreach (Renderer renderer in column.GetComponentsInChildren<Renderer>(true))
                        {
                            scope.ReplaceRenderer(renderer);
                        }

                        foreach (Terrain terrain in column.GetComponentsInChildren<Terrain>(true))
                        {
                            scope.ReplaceTerrain(terrain);
                        }
                    }

                    // 印の無いRadialの列: Radial版の候補として登録したMaterial（Lightingの検証のOmni*.mat）を使うRenderer。
                    foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                    {
                        scope.ReplaceCandidateSlots(renderer);
                    }

                    foreach (LightingVerificationController controller in
                             root.GetComponentsInChildren<LightingVerificationController>(true))
                    {
                        Material candidate = controller.OmniWitnessMaterial;
                        if (candidate == null || RadialMaterialContract.DeclaresRadialTransform(candidate))
                        {
                            continue;
                        }

                        Material previous = controller.ReplaceOmniWitnessMaterial(scope.GetRadial(candidate));
                        scope.m_Controllers.Add((controller, previous));
                    }

                    foreach (StandardUrpShaderExplicitPassFixture fixture in
                             root.GetComponentsInChildren<StandardUrpShaderExplicitPassFixture>(true))
                    {
                        if (fixture.OmniMaterial == null)
                        {
                            continue;
                        }

                        fixture.SetRadialOverride(scope.GetRadial(fixture.OmniMaterial));
                        scope.m_ExplicitPasses.Add(fixture);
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
            RadialGlobalRenderSystem.MarkDirty();
            // 差し替えは表示のためのもので、保存する変更ではありません（開いただけで「保存しますか」と聞かれないように）。
            if (!Application.isPlaying && !scope.m_WasDirty && scene.IsValid() && scene.isLoaded && scene.isDirty)
            {
                ClearSceneDirtiness(scene);
            }
            return scope;
        }

        /// <summary>
        /// 比較の列を持たない検証Sceneの、VFX以外の全Rendererと全TerrainをRadial版へ差し替えます。
        /// Radial有効の間だけ使います（無効にするときは<see cref="Dispose"/>で元へ戻す）。
        /// Scene BRGが自動で所有するRenderer（URPのMaterialからsidecarを作って描く）は差し替えません。Radial版のMaterialにはsidecarが無く、
        /// Play開始のScene BRGの検証が「sidecarが無い」で止まるためです。
        /// Radial版を用意できないMaterialはURPのまま残し（Radialでは描かれない＝Fail Closed）、その名前を<paramref name="skipped"/>へ返します。
        /// </summary>
        public static RadialComparisonScope ApplyAll(Scene scene, out List<string> skipped)
        {
            var scope = new RadialComparisonScope(scene);
            skipped = new List<string>();
            try
            {
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                    {
                        // VFXのRendererのMaterialは生成物なので触らない（Radialの取り込みの経路が扱う）。
                        if (renderer.GetComponent<UnityEngine.VFX.VisualEffect>() != null ||
                            IsOwnedBySceneBrg(renderer))
                        {
                            continue;
                        }

                        try
                        {
                            scope.ReplaceRenderer(renderer);
                        }
                        catch (InvalidOperationException exception)
                        {
                            skipped.Add(renderer.name + ": " + exception.Message);
                        }
                    }

                    foreach (Terrain terrain in root.GetComponentsInChildren<Terrain>(true))
                    {
                        try
                        {
                            scope.ReplaceTerrain(terrain);
                        }
                        catch (InvalidOperationException exception)
                        {
                            skipped.Add(terrain.name + ": " + exception.Message);
                        }
                    }
                }
            }
            catch
            {
                scope.Dispose();
                throw;
            }

            Omni.BatchRendering.RadialSceneBatchRendererService.RequestRebuild();
            RadialGlobalRenderSystem.MarkDirty();
            return scope;
        }

        /// <summary>差し替えたMaterialを元へ戻します。</summary>
        public void Dispose()
        {
            if (m_Disposed)
            {
                return;
            }

            m_Disposed = true;
            for (int index = m_Controllers.Count - 1; index >= 0; index--)
            {
                if (m_Controllers[index].Controller != null)
                {
                    m_Controllers[index].Controller.ReplaceOmniWitnessMaterial(m_Controllers[index].Previous);
                }
            }

            for (int index = m_ExplicitPasses.Count - 1; index >= 0; index--)
            {
                if (m_ExplicitPasses[index] != null)
                {
                    m_ExplicitPasses[index].SetRadialOverride(null);
                }
            }

            for (int index = m_Terrains.Count - 1; index >= 0; index--)
            {
                if (m_Terrains[index].Terrain != null)
                {
                    m_Terrains[index].Terrain.materialTemplate = m_Terrains[index].Template;
                }
            }

            for (int index = m_Renderers.Count - 1; index >= 0; index--)
            {
                if (m_Renderers[index].Renderer != null)
                {
                    m_Renderers[index].Renderer.sharedMaterials = m_Renderers[index].Materials;
                }
            }

            m_Controllers.Clear();
            m_ExplicitPasses.Clear();
            m_Terrains.Clear();
            m_Renderers.Clear();
            Omni.BatchRendering.RadialSceneBatchRendererService.RequestRebuild();
            RadialGlobalRenderSystem.MarkDirty();
            if (!m_WasDirty && m_Scene.IsValid() && m_Scene.isLoaded && m_Scene.isDirty)
            {
                ClearSceneDirtiness(m_Scene);
            }
        }

        private static MethodInfo s_IsExcluded;
        private static MethodInfo s_HasAutomaticDrawMaterial;

        /// <summary>Scene BRGが自動で所有する（URPのMaterialのsidecarで描く）MeshRendererならtrueです。</summary>
        private static bool IsOwnedBySceneBrg(Renderer renderer)
        {
            if (!(renderer is MeshRenderer meshRenderer))
            {
                return false;
            }

            s_IsExcluded ??= FindExclusionMethod("IsExcluded");
            s_HasAutomaticDrawMaterial ??= FindExclusionMethod("HasAutomaticDrawMaterial");
            var arguments = new object[] { meshRenderer };
            return !(bool)s_IsExcluded.Invoke(null, arguments) &&
                (bool)s_HasAutomaticDrawMaterial.Invoke(null, arguments);
        }

        private static MethodInfo FindExclusionMethod(string name)
        {
            MethodInfo method = typeof(Omni.BatchRendering.RadialSceneBatchRendererExclusion).GetMethod(
                name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (method == null)
            {
                throw new MissingMethodException(
                    typeof(Omni.BatchRendering.RadialSceneBatchRendererExclusion).FullName, name);
            }

            return method;
        }

        private void ReplaceRenderer(Renderer renderer)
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

                replaced ??= (Material[])materials.Clone();
                replaced[index] = GetRadial(source);
            }

            if (replaced == null)
            {
                return;
            }

            m_Renderers.Add((renderer, materials));
            renderer.sharedMaterials = replaced;
        }

        private void ReplaceCandidateSlots(Renderer renderer)
        {
            Material[] materials = renderer.sharedMaterials;
            Material[] replaced = null;
            for (int index = 0; index < materials.Length; index++)
            {
                if (!RadialComparisonAssets.IsCandidateMaterial(materials[index]))
                {
                    continue;
                }

                replaced ??= (Material[])materials.Clone();
                replaced[index] = GetRadial(materials[index]);
            }

            if (replaced == null)
            {
                return;
            }

            m_Renderers.Add((renderer, materials));
            renderer.sharedMaterials = replaced;
        }

        private void ReplaceTerrain(Terrain terrain)
        {
            Material source = terrain.materialTemplate;
            if (source == null || RadialMaterialContract.DeclaresRadialTransform(source))
            {
                return;
            }

            Material radial = GetRadial(source);
            m_Terrains.Add((terrain, source));
            terrain.materialTemplate = radial;
        }

        private Material GetRadial(Material source)
        {
            if (RadialMaterialContract.DeclaresRadialTransform(source))
            {
                return source;
            }

            if (m_RadialBySource.TryGetValue(source, out Material radial))
            {
                return radial;
            }

            if (!RadialMaterialPreparationService.TryEnsure(
                    source, false, out radial, out _, out string reason) ||
                radial == null || !RadialMaterialContract.DeclaresRadialTransform(radial))
            {
                throw new InvalidOperationException(
                    "Could not prepare the Radial version of a comparison material: " +
                    source.name + ". " + reason);
            }

            m_RadialBySource[source] = radial;
            return radial;
        }

        private static void ClearSceneDirtiness(Scene scene)
        {
            MethodInfo method = typeof(EditorSceneManager).GetMethod(
                "ClearSceneDirtiness",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (method == null)
            {
                throw new MissingMethodException(
                    typeof(EditorSceneManager).FullName, "ClearSceneDirtiness");
            }

            method.Invoke(null, new object[] { scene });
        }
    }
}
