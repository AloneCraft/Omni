using System;
using System.Collections.Generic;
using Omni;
using Omni.Bake;
using Omni.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 開発用の検証Sceneだけを焼き直す入口です。配布物には入りません（このフォルダーのasmrefで、開発用のProjectの中だけ <see cref="RadialBaker"/> に足します）。
    /// </summary>
    public static partial class RadialBaker
    {
        private const string GardenScenePath =
            "Assets/Scenes/Garden/GardenScene.unity";

        // Omni.Logical.Transformを正本とするSceneのうち、汎用スキーマ再ベイク対象です。
        // GardenはScene/Binding/Registryを変更しない専用asset-only経路だけから処理します。
        private static readonly string[] MigrationScenePaths =
        {
            "Assets/Developer/Verification/Integration/Fixtures/Geometry/CameraCombinationVerification/CameraCombinationVerification.unity",
            "Assets/Developer/Verification/Integration/Fixtures/Geometry/Logical/OriginalTransform/LogicalOriginalTransform.unity",
            "Assets/Developer/Verification/Integration/Fixtures/Geometry/Rendering/Radial/Transform/RadialTransformVerification.unity",
            "Assets/Developer/Verification/Integration/Fixtures/Geometry/Logical/Transform/LogicalTransform.unity",
            "Assets/Developer/Verification/Integration/Fixtures/Geometry/Scale/Scale.unity",
        };

        public static void RebakeRadialDataMenuItem()
        {
            Debug.Log(RebakeRadialData());
        }

        /// <summary>
        /// Logical移行対象7 Sceneを明示的に走査し、既存Bindingがそのまま使えるSceneだけを
        /// 再ベイクします。BindingがないSceneに新規コンポーネントを追加したり、Sceneを保存したりは
        /// しません。Bindingを安全に復元できない旧Bake assetはschemaを推測して移行せず、
        /// fail-openのまま明示的な完全再ベイクを要求します。
        /// </summary>
        /// <remarks>
        /// 特にCameraCombinationVerificationは利用者のdirty差分を保護するため、Bindingを自動追加しません。
        /// Binding追加とScene保存は明示承認を要する別作業です。
        /// </remarks>
        public static string RebakeRadialData()
        {
            if (Application.isPlaying)
            {
                return "[RadialBaker] rebake-logical-radial skipped: Play Mode is active.";
            }

            var rebaked = new List<string>();
            var schemaMigrated = new List<string>();
            var skipped = new List<string>();
            foreach (string scenePath in MigrationScenePaths)
            {
                bool openedByCommand = !TryGetLoadedScene(scenePath, out Scene scene);
                if (openedByCommand)
                {
                    if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null)
                    {
                        skipped.Add($"{scenePath} (scene missing)");
                        continue;
                    }

                    scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                }

                try
                {
                    if (TryGetCompatibleExistingBinding(scene, out string compatibilityReason))
                    {
                        Omni.Rendering.Radial.BakeData data = BakeScene(scene);
                        if (data != null)
                        {
                            rebaked.Add(scene.name);
                        }
                        else
                        {
                            skipped.Add($"{scene.name} (bake returned no data)");
                        }
                    }
                    else if (TryMigrateExistingBakeAssetSchemaOnly(scene, out string migrationReason))
                    {
                        schemaMigrated.Add($"{scene.name} ({migrationReason})");
                    }
                    else
                    {
                        skipped.Add($"{scene.name} ({compatibilityReason})");
                    }
                }
                finally
                {
                    if (openedByCommand)
                    {
                        // この経路ではEnsureBindingが既存一致ならSceneをdirty化しない。
                        // 万一dirtyになっていても保存せず閉じるため、Scene本体の変更は残さない。
                        EditorSceneManager.CloseScene(scene, true);
                    }
                }
            }

            return "[RadialBaker] rebake-logical-radial: rebaked=" +
                string.Join(", ", rebaked) + "; schema-only=" +
                string.Join(", ", schemaMigrated) + "; skipped=" +
                string.Join(", ", skipped) + ".";
        }

        /// <summary>
        /// Gardenの既存Bake assetだけをschema v2で再生成します。既存BindingとRegistryが
        /// 同じassetを指す場合に限り実行し、Scene・Binding・Registryは保存しません。
        /// </summary>
        public static string RebakeGardenRadialData()
        {
            if (Application.isPlaying)
            {
                return "[RadialBaker] rebake-garden-radial skipped: Play Mode is active.";
            }

            bool openedByCommand = !TryGetLoadedScene(GardenScenePath, out Scene scene);
            if (!openedByCommand && scene.isDirty)
            {
                return "[RadialBaker] rebake-garden-radial skipped: " +
                    "the loaded Garden Scene has unsaved changes.";
            }

            if (openedByCommand)
            {
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(GardenScenePath) == null)
                {
                    return "[RadialBaker] rebake-garden-radial skipped: Garden scene is missing.";
                }

                scene = EditorSceneManager.OpenScene(GardenScenePath, OpenSceneMode.Additive);
            }

            try
            {
                Omni.Rendering.Radial.BakeData existingData =
                    AssetDatabase.LoadAssetAtPath<Omni.Rendering.Radial.BakeData>(GetBakeAssetPath(scene));
                if (existingData == null)
                {
                    return "[RadialBaker] rebake-garden-radial skipped: Bake asset missing.";
                }

                RadialBakeBinding binding = FindExistingBinding(scene);
                if (binding == null)
                {
                    return "[RadialBaker] rebake-garden-radial skipped: " +
                        "RadialBakeBinding missing.";
                }

                string sceneGuid = AssetDatabase.AssetPathToGUID(scene.path);
                RadialBakeRegistry registry = RadialBakeRegistry.Instance;
                if (registry == null ||
                    !registry.TryGetData(sceneGuid, out Omni.Rendering.Radial.BakeData registeredData) ||
                    registeredData != existingData)
                {
                    return "[RadialBaker] rebake-garden-radial skipped: " +
                        "existing Registry mapping does not match the Garden Bake asset.";
                }

                List<Renderer> currentRenderers = CollectSceneTargetsReadOnly(scene);
                if (!TryValidateGardenRendererSet(
                        scene,
                        binding,
                        existingData,
                        currentRenderers,
                        out string compatibilityReason))
                {
                    return "[RadialBaker] rebake-garden-radial skipped: " +
                        compatibilityReason + ".";
                }

                bool rebaked = TryBakeExistingGardenAssetOnly(
                    scene,
                    binding,
                    existingData,
                    out string bakeReason);
                return rebaked
                    ? "[RadialBaker] rebake-garden-radial: rebaked GardenScene without saving Scene, Binding, or Registry."
                    : "[RadialBaker] rebake-garden-radial skipped: " + bakeReason + ".";
            }
            finally
            {
                if (openedByCommand)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }

        /// <summary>
        /// Gardenの既存Bindingと現在Rendererを、配列順に依存しない双方向集合として検証します。
        /// null、重複、別Scene、追加、欠落、Data/件数不一致はすべてfail-closedです。
        /// </summary>
        internal static bool TryValidateGardenRendererSet(
            Scene scene,
            RadialBakeBinding binding,
            Omni.Rendering.Radial.BakeData data,
            IReadOnlyList<Renderer> currentRenderers,
            out string reason)
        {
            reason = string.Empty;
            if (!scene.IsValid() || !scene.isLoaded)
            {
                reason = "Garden Scene is invalid or not loaded";
                return false;
            }

            if (binding == null || data == null || binding.Data != data)
            {
                reason = "existing binding Data does not match the Garden Bake asset";
                return false;
            }

            if (currentRenderers == null)
            {
                reason = "current Renderer collection is unavailable";
                return false;
            }

            int bindingCount;
            try
            {
                bindingCount = binding.RendererCount;
            }
            catch (NullReferenceException)
            {
                reason = "existing binding Renderer array is null";
                return false;
            }

            if (bindingCount != data.Entries.Length ||
                bindingCount != currentRenderers.Count)
            {
                reason = "Bake entry, binding, and current Renderer counts do not match";
                return false;
            }

            var bindingSet = new HashSet<Renderer>();
            for (int index = 0; index < bindingCount; index++)
            {
                Renderer renderer;
                try
                {
                    renderer = binding.GetRenderer(index);
                }
                catch (NullReferenceException)
                {
                    reason = "existing binding Renderer array is null";
                    return false;
                }

                if (renderer == null)
                {
                    reason = "existing binding contains a null Renderer";
                    return false;
                }

                if (renderer.gameObject.scene != scene)
                {
                    reason = "existing binding contains a Renderer from another Scene";
                    return false;
                }

                if (!bindingSet.Add(renderer))
                {
                    reason = "existing binding contains a duplicate Renderer";
                    return false;
                }
            }

            var currentSet = new HashSet<Renderer>();
            for (int index = 0; index < currentRenderers.Count; index++)
            {
                Renderer renderer = currentRenderers[index];
                if (renderer == null)
                {
                    reason = "current Renderer collection contains a null reference";
                    return false;
                }

                if (renderer.gameObject.scene != scene)
                {
                    reason = "current Renderer collection contains a Renderer from another Scene";
                    return false;
                }

                if (!currentSet.Add(renderer))
                {
                    reason = "current Renderer collection contains a duplicate Renderer";
                    return false;
                }
            }

            foreach (Renderer renderer in bindingSet)
            {
                if (!currentSet.Contains(renderer))
                {
                    reason = "a Renderer from the existing binding is missing from the Scene";
                    return false;
                }
            }

            foreach (Renderer renderer in currentSet)
            {
                if (!bindingSet.Contains(renderer))
                {
                    reason = "the Scene contains a Renderer missing from the existing binding";
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// 既存Binding順をEntry IDの正本として、Gardenの既存Bake assetだけを更新します。
        /// Binding、Registry、Sceneには書き込まず、保存対象も既存Bake assetに限定します。
        /// </summary>
        private static bool TryBakeExistingGardenAssetOnly(
            Scene scene,
            RadialBakeBinding binding,
            Omni.Rendering.Radial.BakeData existingData,
            out string reason)
        {
            reason = string.Empty;
            RadialCamera driver = FindRadialCameraInScene(scene);
            if (driver == null)
            {
                reason = "no valid RadialCamera was found in Garden Scene";
                return false;
            }

            var renderersInEntryIdOrder = new List<Renderer>(binding.RendererCount);
            for (int entryId = 0; entryId < binding.RendererCount; entryId++)
            {
                Renderer renderer = binding.GetRenderer(entryId);
                if (renderer == null || renderer.gameObject.scene != scene)
                {
                    reason = "the validated binding changed before payload generation";
                    return false;
                }

                renderersInEntryIdOrder.Add(renderer);
            }

            RadialSettings settings = RadialSettings.FromDriver(driver);
            bool hasCameraRegion =
                TryComputeSceneRegion(renderersInEntryIdOrder, out Omni.Logical.Aabb region);
            if (!hasCameraRegion &&
                !Omni.Logical.Aabb.TryCreate(
                    Omni.Logical.Position3.Zero,
                    Omni.Logical.Vector3.Zero,
                    out region))
            {
                reason = "the fallback logical camera region could not be created";
                return false;
            }

            Omni.Rendering.Radial.BakeEntry[] entries = BuildEntries(
                renderersInEntryIdOrder,
                settings,
                region,
                hasCameraRegion);
            Omni.Rendering.Radial.FarFieldGroup[] groups = BuildFarFieldGroups(entries);
            RadialBakeSpatialIndex spatialIndex =
                RadialBakeSpatialIndexBuilder.Build(entries);
            string sceneGuid = AssetDatabase.AssetPathToGUID(scene.path);
            string contentHash = ComputeSceneContentHash(renderersInEntryIdOrder, sceneGuid, out _);

            // ここまでの構築が全て成功してから一度だけ既存assetへcommitします。
            // Entry/Group/BVHの部分更新を避け、Scene側の参照配列には触れません。
            existingData.SetData(
                sceneGuid,
                settings,
                in region,
                hasCameraRegion,
                contentHash,
                entries,
                groups,
                in spatialIndex);
            EditorUtility.SetDirty(existingData);
            AssetDatabase.SaveAssetIfDirty(existingData);
            return true;
        }

        /// <summary>
        /// Garden専用の読み取り専用収集です。Runtime対象cacheをdirty/refreshせず、
        /// RendererのMPB、localBounds、motion vector設定にも触れません。
        /// </summary>
        private static List<Renderer> CollectSceneTargetsReadOnly(Scene scene)
        {
            var result = new List<Renderer>();
            var sharedMaterials = new List<Material>();
            Renderer[] renderers = UnityEngine.Object.FindObjectsByType<Renderer>();
            for (int index = 0; index < renderers.Length; index++)
            {
                Renderer renderer = renderers[index];
                if (renderer == null ||
                    renderer.gameObject.scene != scene ||
                    RadialGlobalRenderSystem.IsWarpExcluded(renderer) ||
                    !UsesRadialShaderReadOnly(renderer, sharedMaterials))
                {
                    continue;
                }

                result.Add(renderer);
            }

            return result;
        }

        private static bool UsesRadialShaderReadOnly(
            Renderer renderer,
            List<Material> sharedMaterials)
        {
            sharedMaterials.Clear();
            renderer.GetSharedMaterials(sharedMaterials);
            for (int index = 0; index < sharedMaterials.Count; index++)
            {
                Material material = sharedMaterials[index];
                if (material == null || material.shader == null)
                {
                    continue;
                }

                if (string.Equals(
                        Omni.Converter.OmniUrpSubshader.Tag(material.shader, "OmniRadial", string.Empty),
                        "True",
                        StringComparison.OrdinalIgnoreCase) ||
                    RadialMaterialContract.DeclaresRadialTransform(material))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryGetLoadedScene(string scenePath, out Scene scene)
        {
            scene = default;
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene candidate = SceneManager.GetSceneAt(index);
                if (candidate.isLoaded && candidate.path == scenePath)
                {
                    scene = candidate;
                    return true;
                }
            }

            return false;
        }

        private static bool TryGetCompatibleExistingBinding(Scene scene, out string reason)
        {
            reason = string.Empty;
            Omni.Rendering.Radial.BakeData data = AssetDatabase.LoadAssetAtPath<Omni.Rendering.Radial.BakeData>(GetBakeAssetPath(scene));
            if (data == null)
            {
                reason = "Bake asset missing";
                return false;
            }

            RadialBakeBinding binding = FindExistingBinding(scene);
            if (binding == null)
            {
                reason = "RadialBakeBinding missing";
                return false;
            }

            List<Renderer> renderers = CollectSceneTargets(scene);
            renderers.Sort((left, right) =>
                string.CompareOrdinal(GetHierarchyPath(left.transform), GetHierarchyPath(right.transform)));
            if (!BindingMatches(binding, data, renderers))
            {
                reason = "existing binding does not match current renderers";
                return false;
            }

            return true;
        }

        private static bool TryMigrateExistingBakeAssetSchemaOnly(Scene scene, out string reason)
        {
            reason = string.Empty;
            string path = GetBakeAssetPath(scene);
            Omni.Rendering.Radial.BakeData data = AssetDatabase.LoadAssetAtPath<Omni.Rendering.Radial.BakeData>(path);
            if (data == null ||
                !data.TryGetSpatialIndex(out _) ||
                !RadialBakeSpatialQuery.HasValidSpatialIndex(FindExistingBinding(scene)))
            {
                reason = "legacy or invalid bake requires a full rebake";
                return false;
            }

            EditorUtility.SetDirty(data);
            AssetDatabase.ForceReserializeAssets(new[] { path });
            reason = "existing v2 asset reserialized without changing the scene";
            return true;
        }
    }
}
