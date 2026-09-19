using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Omni.Development
{
    /// <summary>
    /// 既存アセットのGUIDを維持したまま、Asset Store配布物と内部開発物を分離します。
    /// Assets/Omniを配布ルート、Assets/Developmentを内部開発ルートとして扱います。
    /// </summary>
    internal static class OmniAssetStoreLayoutMigration
    {
        private const string MenuPath =
            "Tools/Omni/Development/Migrate Asset Store Layout";

        private static readonly (string Source, string Destination)[] s_Moves =
        {
            ("Assets/Scenes/Demo/Earth to Moon", "Assets/Omni/Demo/EarthToMoon"),
            ("Assets/_Project/Editor/EarthToMoon", "Assets/Omni/Demo/EarthToMoon/Editor/EarthToMoon"),
            ("Assets/_Project/Editor/PlanetSurface", "Assets/Omni/Demo/EarthToMoon/Editor/PlanetSurface"),
            ("Assets/_Project/Scripts/PlanetSurface", "Assets/Omni/Demo/EarthToMoon/Runtime/PlanetSurface"),
            ("Assets/_Project/ScriptableObjects/PlanetSurface", "Assets/Omni/Demo/EarthToMoon/Configuration/PlanetSurface"),
            ("Assets/_Project/Materials/PlanetSurface", "Assets/Omni/Demo/EarthToMoon/Materials/PlanetSurface"),
            ("Assets/_Project/Shaders/PlanetSurface", "Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface"),
            ("Assets/_Project/Editor/Tests/PlanetSurface", "Assets/Development/Tests/EditMode/PlanetSurface"),
            ("Assets/Scenes/Demo/Black.mat", "Assets/Omni/Demo/Materials/Black.mat"),
            ("Assets/UI Toolkit/UnityThemes/UnityDefaultRuntimeTheme.tss", "Assets/Omni/Runtime/UI/UnityDefaultRuntimeTheme.tss"),

            ("Assets/OmniVerification", "Assets/Omni/Verification"),
            ("Assets/Omni/Verification/Tests", "Assets/Development/Tests/EditMode/OmniVerification"),
            ("Assets/Omni/Verification/Automation", "Assets/Development/Tests/Harness/OmniVerification"),
            ("Assets/Omni/Verification/Scenes/Omni_RenderingRegression.unity", "Assets/Omni/Verification/Hub.unity"),
            ("Assets/Omni/Verification/Scenes/D02_EyePlaneStraddling.unity", "Assets/Omni/Verification/Functions/Depth/D02_EyePlaneStraddling.unity"),
            ("Assets/Omni/Verification/Scenes/D03_DepthPrimingPasses.unity", "Assets/Omni/Verification/Functions/Depth/D03_DepthPrimingPasses.unity"),
            ("Assets/Omni/Verification/Scenes/D04_HugeFloorLimit.unity", "Assets/Omni/Verification/Functions/Depth/D04_HugeFloorLimit.unity"),
            ("Assets/Omni/Verification/Scenes/Isolation", "Assets/Omni/Verification/Functions/Isolation"),
            ("Assets/Omni/Verification/Scenes/Omni_EditorSceneView.unity", "Assets/Omni/Verification/Functions/Diagnostics/Omni_EditorSceneView.unity"),
            ("Assets/Omni/Verification/Scenes/Omni_Performance.unity", "Assets/Omni/Verification/Functions/Diagnostics/Omni_Performance.unity"),
            ("Assets/Settings/PC/PC_High_Renderer.asset", "Assets/Omni/Verification/Settings/PC_High_Renderer.asset"),
            ("Assets/Scenes/Terminal/Art/Props/Materials/StencilOnly_Mat.mat", "Assets/Omni/Verification/Settings/Stencil/StencilOnly_Mat.mat"),
            ("Assets/SharedAssets/Shaders/HLSL/StencilOnly.shader", "Assets/Omni/Verification/Settings/Stencil/StencilOnly.shader"),

            ("Assets/Development/Samples", "Assets/Samples"),
            ("Assets/Development/ReferenceScenes/Garden", "Assets/Scenes/Garden"),
            ("Assets/Development/ReferenceScenes/Oasis", "Assets/Scenes/Oasis"),
            ("Assets/Development/ReferenceScenes/Terminal", "Assets/Scenes/Terminal"),
            ("Assets/Development/ReferenceScenes/Cockpit", "Assets/Scenes/Cockpit"),
            ("Assets/Development/Acceptance/Galaxy", "Assets/Development/Tests/LegacyScenarios/Galaxy"),
            ("Assets/Development/Acceptance/Saturn", "Assets/Development/Tests/LegacyScenarios/Saturn"),
            ("Assets/Scenes/CameraCombinationVerification", "Assets/Development/Tests/Functions/CameraCombinationVerification"),
            ("Assets/Scenes/LogDepthVerification", "Assets/Development/Tests/Functions/LogDepthVerification"),
            ("Assets/Scenes/Logical", "Assets/Development/Tests/Functions/Logical"),
            ("Assets/Scenes/Rendering", "Assets/Development/Tests/Functions/Rendering"),
            ("Assets/Scenes/Scale", "Assets/Development/Tests/Functions/Scale"),
            ("Assets/_Project/Materials/OmniInteractionStages", "Assets/Development/Tests/Fixtures/OmniInteractionStages/Materials"),
            ("Assets/_Project/Scenes/OmniInteractionStages", "Assets/Development/Tests/Fixtures/OmniInteractionStages/Scenes"),
            ("Assets/_Project/Scenes/CameraCombinationBisection", "Assets/Development/Tests/Fixtures/CameraCombinationBisection"),
            ("Assets/_Project/Scenes/TmpRadialDiagnostics", "Assets/Development/Tests/Fixtures/TmpRadialDiagnostics"),
            ("Assets/_Project/Editor/MetaHuman", "Assets/Development/Tools/Editor/MetaHuman"),
            ("Assets/Editor", "Assets/Development/Tests/Harness/Editor/Legacy"),
            ("Assets/Development/Tests/Harness/LegacyEditor", "Assets/Development/Tests/Harness/Editor/Legacy"),
            ("Assets/Scripts", "Assets/Development/Tests/Harness/LegacyRuntime"),
            ("Assets/Plugins", "Assets/Development/ThirdParty/Plugins"),
            ("Assets/Development/ReferenceAssets/SharedAssets", "Assets/SharedAssets"),
            ("Assets/Development/ReferenceAssets/Settings", "Assets/Settings"),
            ("Assets/Development/ReferenceAssets/Tree_Textures", "Assets/Tree_Textures"),
            ("Assets/Development/ReferenceAssets/Tutorials", "Assets/Tutorials"),
            ("Assets/Omni/Editor/Manager/Tests", "Assets/Development/Tests/EditMode/OmniManager"),
            ("Assets/Omni/Runtime/BatchRendering/Tests", "Assets/Development/Tests/EditMode/OmniRuntime/BatchRendering"),
            ("Assets/Omni/Runtime/Celestial/Tests", "Assets/Development/Tests/EditMode/OmniRuntime/Celestial"),
            ("Assets/Omni/Generated/Bake", "Assets/Radial/Bake"),
            ("Assets/Omni/Generated/BRG", "Assets/Radial/BRG"),
            ("Assets/Omni/Generated/Diagnostics", "Assets/Radial/Diagnostics"),
            ("Assets/Omni/Generated/Hlsl", "Assets/Radial/Hlsl"),
            ("Assets/Omni/Generated/Packages", "Assets/Radial/Packages"),
            ("Assets/Omni/Generated/PlanetSurfaceBuild", "Assets/Radial/PlanetSurfaceBuild"),
            ("Assets/Omni/Generated/Project", "Assets/Radial/Project"),
            ("Assets/Omni/Generated/Saturn", "Assets/Radial/Saturn"),
            ("Assets/Omni/Generated/Terrain", "Assets/Radial/Terrain"),
            ("Assets/Omni/Generated/unity_builtin_extra_Materials", "Assets/Radial/unity_builtin_extra_Materials"),
            ("Assets/Omni/Generated/User", "Assets/Radial/User"),
            ("Assets/Omni/Generated.manifest.json", "Assets/Radial/Generated.manifest.json"),
            ("Assets/Radial/Bake/Demo.RadialBake.asset", "Assets/Omni/Demo/PlanetTour/Generated/Bake/Demo.RadialBake.asset"),
            ("Assets/Radial/Project/Scenes/Demo/Black.mat", "Assets/Omni/Demo/PlanetTour/Generated/Materials/Black.mat"),
            ("Assets/Radial/Project/Scenes/Demo/Emissive.mat", "Assets/Omni/Demo/PlanetTour/Generated/Materials/Emissive.mat"),
            ("Assets/Radial/Project/Scenes/Demo/Gold.mat", "Assets/Omni/Demo/PlanetTour/Generated/Materials/Gold.mat"),
            ("Assets/Radial/Project/Scenes/Demo/Ground.mat", "Assets/Omni/Demo/PlanetTour/Generated/Materials/Ground.mat"),
            ("Assets/Radial/Project/Scenes/Demo/Metal_Black.mat", "Assets/Omni/Demo/PlanetTour/Generated/Materials/Metal_Black.mat"),
            ("Assets/Radial/Project/Scenes/Demo/Sun.mat", "Assets/Omni/Demo/PlanetTour/Generated/Materials/Sun.mat"),
            ("Assets/Radial/Project/Scenes/Demo/White.mat", "Assets/Omni/Demo/PlanetTour/Generated/Materials/White.mat"),
            ("Assets/Omni/Resources/RadialBakeRegistry.asset", "Assets/Radial/Resources/RadialBakeRegistry.asset"),
            ("Assets/Development/ReferenceAssets/Tree.prefab", "Assets/Tree.prefab"),
            ("Assets/Development/Tests/EditMode/OmniManager/Goldens/Assets~Development~ReferenceAssets~SharedAssets~TextMeshPro~Shaders~TMP_SDF-Mobile.shader.golden.txt", "Assets/Development/Tests/EditMode/OmniManager/Goldens/Assets~SharedAssets~TextMeshPro~Shaders~TMP_SDF-Mobile.shader.golden.txt"),
            ("Assets/Development/Tests/EditMode/OmniManager/Goldens/Assets~Development~ReferenceAssets~SharedAssets~FirstPersonController~Mobile~UI~UI_Cirkle_Shader.shader.golden.txt", "Assets/Development/Tests/EditMode/OmniManager/Goldens/Assets~SharedAssets~FirstPersonController~Mobile~UI~UI_Cirkle_Shader.shader.golden.txt"),
            ("Assets/_Recovery", "Assets/Development/Recovery"),
            ("Assets/_Project/Editor", "Assets/Development/Tools/Editor/ProjectAutomation"),
        };


        private static readonly (string Source, string Destination)[] s_GeneratedPathMoves =
        {
            ("Assets/Radial/User/Development/ReferenceScenes/Cockpit", "Assets/Radial/User/Scenes/Cockpit"),
            ("Assets/Radial/User/Development/ReferenceScenes/Garden", "Assets/Radial/User/Scenes/Garden"),
            ("Assets/Radial/User/Development/ReferenceScenes/Oasis", "Assets/Radial/User/Scenes/Oasis"),
            ("Assets/Radial/User/Development/ReferenceScenes/Terminal", "Assets/Radial/User/Scenes/Terminal"),
            ("Assets/Radial/User/Development/ReferenceAssets/SharedAssets", "Assets/Radial/User/SharedAssets"),
            ("Assets/Radial/User/Development/Samples", "Assets/Radial/User/Samples"),

            ("Assets/Radial/Project/Scenes/Demo/Earth to Moon", "Assets/Radial/Project/Omni/Demo/EarthToMoon"),
            ("Assets/Radial/Project/Scenes/Demo", "Assets/Radial/Project/Omni/Demo/PlanetTour"),
            ("Assets/Radial/Project/Development/ReferenceScenes/Cockpit", "Assets/Radial/Project/Scenes/Cockpit"),
            ("Assets/Radial/Project/Development/ReferenceScenes/Garden", "Assets/Radial/Project/Scenes/Garden"),
            ("Assets/Radial/Project/Development/ReferenceScenes/Oasis", "Assets/Radial/Project/Scenes/Oasis"),
            ("Assets/Radial/Project/Development/ReferenceScenes/Terminal", "Assets/Radial/Project/Scenes/Terminal"),
            ("Assets/Radial/Project/Development/Acceptance/Galaxy", "Assets/Radial/Project/Development/Tests/LegacyScenarios/Galaxy"),
            ("Assets/Radial/Project/Development/Acceptance/Saturn", "Assets/Radial/Project/Development/Tests/LegacyScenarios/Saturn"),
            ("Assets/Radial/Project/Scenes/CameraCombinationVerification", "Assets/Radial/Project/Development/Tests/Functions/CameraCombinationVerification"),
            ("Assets/Radial/Project/Scenes/Logical", "Assets/Radial/Project/Development/Tests/Functions/Logical/Transform"),
            ("Assets/Radial/Project/Scenes/LogicalOriginalTransform", "Assets/Radial/Project/Development/Tests/Functions/Logical/OriginalTransform"),
            ("Assets/Radial/Project/Development/ReferenceAssets/SharedAssets", "Assets/Radial/Project/SharedAssets"),
            ("Assets/Radial/Project/Development/Samples", "Assets/Radial/Project/Samples"),
            ("Assets/Radial/Project/OmniVerification", "Assets/Radial/Project/Omni/Verification"),
            ("Assets/Radial/Project/_Project/Materials/OmniInteractionStages", "Assets/Radial/Project/Development/Tests/Fixtures/OmniInteractionStages/Materials"),
            ("Assets/Radial/Project/Development/ReferenceAssets/Tree_Materials", "Assets/Radial/Project/Tree_Materials"),
        };

        private static readonly (string Source, string Destination)[] s_GeneratedTextRewrites =
        {
            ("\"Assets/Development/ReferenceAssets/SharedAssets/", "\"Assets/SharedAssets/"),
            ("Omni/Radial/Development/ReferenceAssets/SharedAssets/", "Omni/Radial/SharedAssets/"),
            ("Assets/Development/ReferenceScenes/Cockpit/", "Assets/Scenes/Cockpit/"),
            ("Assets/Development/ReferenceScenes/Garden/", "Assets/Scenes/Garden/"),
            ("Assets/Development/ReferenceScenes/Oasis/", "Assets/Scenes/Oasis/"),
            ("Assets/Development/ReferenceScenes/Terminal/", "Assets/Scenes/Terminal/"),
            ("Omni/Radial/Development/ReferenceScenes/Cockpit/", "Omni/Radial/Scenes/Cockpit/"),
            ("Omni/Radial/Development/ReferenceScenes/Garden/", "Omni/Radial/Scenes/Garden/"),
            ("Omni/Radial/Development/ReferenceScenes/Oasis/", "Omni/Radial/Scenes/Oasis/"),
            ("Omni/Radial/Development/ReferenceScenes/Terminal/", "Omni/Radial/Scenes/Terminal/"),
            ("Assets/Development/Samples/", "Assets/Samples/"),
            ("Omni/Radial/Development/Samples/", "Omni/Radial/Samples/"),
        };

        private static readonly string[] s_ObsoleteAcceptanceScenes =
        {
            "Assets/Scenes/Demo/Demo.unity",
            "Assets/Development/Tests/LegacyScenarios/Galaxy/Galaxy.unity",
            "Assets/Development/Tests/LegacyScenarios/Galaxy/ScaleProbe.unity",
            "Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity",
        };

        private static readonly string[] s_EmptyFolderCandidates =
        {
            "Assets/Scenes/Demo",
            "Assets/Scenes",
            "Assets/UI Toolkit/UnityThemes",
            "Assets/UI Toolkit",
            "Assets/_Project/Materials",
            "Assets/_Project/Scenes",
            "Assets/_Project/ScriptableObjects",
            "Assets/_Project/Scripts",
            "Assets/_Project/Shaders",
            "Assets/_Project/Editor/Tests",
            "Assets/_Project",
            "Assets/Scenes/Demo",
            "Assets/Scenes",
            "Assets/Resources",
            "Assets/Omni/Generated/BRG",
            "Assets/Omni/Verification/Scenes",
            "Assets/Omni/Resources/Omni",
            "Assets/Omni/Demo 1",
            "Assets/Omni/Demo 2",
            "Assets/Omni/Demo 3",
            "Assets/Omni/Demo 4",
            "Assets/Omni/Demo 5",
            "Assets/Omni/Demo 6",
            "Assets/Omni/Demo 7",
            "Assets/Omni/Demo 8",
            "Assets/Omni/Demo 9",
            "Assets/Omni/Demo 10",
            "Assets/Omni/Demo 11",
            "Assets/Omni/Demo 12",
            "Assets/Omni/Demo 13",
            "Assets/Omni/Verification 1",
            "Assets/Omni/Verification 2",
            "Assets/Omni/Verification 3",
            "Assets/Omni/Verification 4",
            "Assets/Omni/Demo/EarthToMoon/Editor 1",
            "Assets/Omni/Demo/EarthToMoon/Editor 2",
            "Assets/Omni/Demo/EarthToMoon/Runtime 1",
            "Assets/Omni/Demo/EarthToMoon/Runtime 2",
            "Assets/Development/Acceptance 1",
            "Assets/Development/Acceptance",
            "Assets/Development/ReferenceAssets 1",
            "Assets/Development/ReferenceAssets 2",
            "Assets/Development/ReferenceAssets 3",
            "Assets/Development/ReferenceAssets",
            "Assets/Scenes 1",
            "Assets/Scenes 2",
            "Assets/Scenes 3",
            "Assets/Development/ReferenceScenes",
            "Assets/Development/Samples",
            "Assets/Radial/User/Development/ReferenceScenes",
            "Assets/Radial/Project/Development/ReferenceScenes",
            "Assets/Radial/User/Development/Samples",
            "Assets/Radial/Project/Development/Samples",
            "Assets/Development/Tests 1",
            "Assets/Development/Tests 2",
            "Assets/Development/Tests 3",
            "Assets/Development/Tests 4",
            "Assets/Development/Tests 5",
            "Assets/Development/Tests 6",
            "Assets/Development/Tests 7",
            "Assets/Development/Tests 8",
            "Assets/Development/Tests 9",
            "Assets/Development/Tests 10",
            "Assets/Development/Tests 11",
        };

        /// <summary>
        /// Unity EditorメニューからAsset Store向け配置へ移行します。
        /// </summary>
        [MenuItem(MenuPath)]
        public static void RunFromMenu()
        {
            Debug.Log(Run());
        }

        /// <summary>
        /// 移行済み項目をスキップしながらアセットを移動します。
        /// </summary>
        /// <returns>移動件数とスキップ件数です。</returns>
        public static string Run()
        {
            var moved = new List<string>();
            var skipped = new List<string>();
            var errors = new List<string>();

            foreach ((string source, string destination) in s_Moves)
            {
                MoveIfPresent(source, destination, moved, skipped, errors);
            }

            foreach ((string source, string destination) in s_GeneratedPathMoves)
            {
                if (string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(source)) &&
                    string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(destination)))
                {
                    skipped.Add(destination);
                    continue;
                }

                MoveIfPresent(source, destination, moved, skipped, errors);
            }

            RewriteGeneratedManifestPaths();
            int repairedMaterialReferences = RepairShippedShaderOwnership(
                moved, errors);
            if (repairedMaterialReferences > 0)
            {
                moved.Add($"Canonicalized {repairedMaterialReferences} managed Shader Material references");
            }

            int rewritten = RewriteGeneratedTextPaths(errors);
            if (rewritten > 0)
            {
                moved.Add($"Rewrote source paths in {rewritten} generated text assets");
            }


            foreach (string scenePath in s_ObsoleteAcceptanceScenes)
            {
                if (!File.Exists(Path.GetFullPath(scenePath)))
                {
                    skipped.Add(scenePath);
                    continue;
                }

                if (AssetDatabase.DeleteAsset(scenePath))
                {
                    moved.Add($"Deleted obsolete acceptance scene: {scenePath}");
                }
                else
                {
                    errors.Add($"Could not delete obsolete acceptance scene: {scenePath}");
                }
            }

            foreach (string folder in s_EmptyFolderCandidates)
            {
                DeleteIfEmpty(folder);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            if (errors.Count > 0)
            {
                throw new InvalidOperationException(
                    "Asset Store layout migration failed:\n" +
                    string.Join("\n", errors));
            }

            return $"Asset Store layout migration completed: " +
                   $"moved={moved.Count}, skipped={skipped.Count}.";
        }

        private static int RepairShippedShaderOwnership(
            ICollection<string> moved,
            ICollection<string> errors)
        {
            Omni.OmniShaderCatalog catalog =
                Omni.Converter.OmniShaderCatalogResolver.Catalog;
            if (catalog == null)
            {
                errors.Add("Could not repair managed Shader ownership: catalog is missing.");
                return 0;
            }

            const string managedUrpRoot =
                "Assets/Radial/User/com.unity.render-pipelines.universal/";
            string legacyDemoRoot = string.Join(
                "/", "Assets", "Omni", "Demo", "EarthToMoon", "Generated");
            string[] shaderGuids = AssetDatabase.FindAssets(
                "t:Shader", new[] { "Assets" });
            string[] materialGuids = AssetDatabase.FindAssets(
                "t:Material", new[] { "Assets" });
            int repaired = 0;

            foreach (Omni.OmniShaderCatalog.Entry entry in catalog.Entries)
            {
                Shader expected = entry?.OmniShader;
                if (expected == null)
                {
                    continue;
                }

                string expectedPath = AssetDatabase.GetAssetPath(expected);
                string expectedGuid = AssetDatabase.AssetPathToGUID(expectedPath);
                foreach (string shaderGuid in shaderGuids)
                {
                    string candidatePath = AssetDatabase.GUIDToAssetPath(shaderGuid);
                    if (string.Equals(
                            candidatePath, expectedPath, StringComparison.OrdinalIgnoreCase) ||
                        (!candidatePath.StartsWith(
                             managedUrpRoot, StringComparison.OrdinalIgnoreCase) &&
                         !candidatePath.StartsWith(
                             legacyDemoRoot + "/", StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    Shader candidate = AssetDatabase.LoadAssetAtPath<Shader>(candidatePath);
                    if (candidate == null || !string.Equals(
                            candidate.name, expected.name, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    string legacyReference = "guid: " + shaderGuid;
                    string canonicalReference = "guid: " + expectedGuid;
                    foreach (string materialGuid in materialGuids)
                    {
                        string materialPath = AssetDatabase.GUIDToAssetPath(materialGuid);
                        try
                        {
                            string absolute = Path.GetFullPath(materialPath);
                            string text = File.ReadAllText(absolute, Encoding.UTF8);
                            if (!text.Contains(legacyReference, StringComparison.Ordinal))
                            {
                                continue;
                            }

                            File.WriteAllText(
                                absolute,
                                text.Replace(legacyReference, canonicalReference),
                                new UTF8Encoding(false));
                            AssetDatabase.ImportAsset(
                                materialPath, ImportAssetOptions.ForceUpdate);
                            repaired++;
                        }
                        catch (Exception exception)
                        {
                            errors.Add(
                                $"Could not canonicalize Shader in {materialPath}: " +
                                exception.Message);
                        }
                    }

                    string sidecarPath =
                        "Assets/Radial/BRG/Shaders/" + shaderGuid + "_BRG.shader";
                    if (!string.IsNullOrEmpty(
                            AssetDatabase.AssetPathToGUID(sidecarPath)))
                    {
                        AssetDatabase.DeleteAsset(sidecarPath);
                    }

                    if (AssetDatabase.DeleteAsset(candidatePath))
                    {
                        moved.Add($"Deleted managed Shader duplicate: {candidatePath}");
                    }
                    else
                    {
                        errors.Add($"Could not delete managed Shader duplicate: {candidatePath}");
                    }
                }
            }

            foreach (string hlslName in new[]
                     {
                         "LitForwardPass.hlsl",
                         "DepthOnlyPass.hlsl",
                         "LitDepthNormalsPass.hlsl",
                     })
            {
                string hlslPath = legacyDemoRoot + "/Hlsl/" + hlslName;
                if (!string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(hlslPath)))
                {
                    AssetDatabase.DeleteAsset(hlslPath);
                }
            }

            DeleteIfEmpty(legacyDemoRoot + "/Shaders");
            DeleteIfEmpty(legacyDemoRoot + "/Hlsl");
            DeleteIfEmpty(legacyDemoRoot);
            return repaired;
        }

        private static void MoveIfPresent(
            string source,
            string destination,
            ICollection<string> moved,
            ICollection<string> skipped,
            ICollection<string> errors)
        {
            string sourceGuid = AssetDatabase.AssetPathToGUID(source);
            string destinationGuid = AssetDatabase.AssetPathToGUID(destination);
            bool sourceExistsOnDisk = File.Exists(Path.GetFullPath(source)) ||
                                      Directory.Exists(Path.GetFullPath(source));
            if (string.IsNullOrEmpty(sourceGuid) || !sourceExistsOnDisk)
            {
                if (!string.IsNullOrEmpty(destinationGuid))
                {
                    skipped.Add(destination);
                    return;
                }

                errors.Add($"Source and destination are missing: {source} -> {destination}");
                return;
            }

            if (!string.IsNullOrEmpty(destinationGuid))
            {
                if (AssetDatabase.IsValidFolder(source) &&
                    AssetDatabase.IsValidFolder(destination))
                {
                    MergeFolder(source, destination, moved, skipped, errors);
                    DeleteIfEmpty(source);
                    return;
                }

                if (source.StartsWith("Assets/Omni/Generated/", StringComparison.Ordinal) &&
                    destination.StartsWith("Assets/Radial/", StringComparison.Ordinal))
                {
                    if (!AssetDatabase.DeleteAsset(destination))
                    {
                        errors.Add($"Could not replace generated destination: {destination}");
                        return;
                    }

                    destinationGuid = null;
                }
                else if (source.StartsWith(
                             "Assets/Radial/", StringComparison.Ordinal) &&
                         destination.StartsWith(
                             "Assets/Radial/", StringComparison.Ordinal))
                {
                    if (!AssetDatabase.DeleteAsset(destination))
                    {
                        errors.Add($"Could not replace generated destination: {destination}");
                        return;
                    }

                    destinationGuid = null;
                }
                else
                {
                    errors.Add($"Destination already exists: {destination}");
                    return;
                }
            }

            int separator = destination.LastIndexOf('/');
            EnsureFolder(destination.Substring(0, separator));
            string error = AssetDatabase.MoveAsset(source, destination);
            if (string.IsNullOrEmpty(error))
            {
                moved.Add($"{source} -> {destination}");
            }
            else
            {
                errors.Add($"{source} -> {destination}: {error}");
            }
        }

        private static void CopyIfPresent(
            string source,
            string destination,
            ICollection<string> copied,
            ICollection<string> skipped,
            ICollection<string> errors)
        {
            if (string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(source)))
            {
                errors.Add($"Copy source is missing: {source}");
                return;
            }

            if (!string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(destination)))
            {
                skipped.Add(destination);
                return;
            }

            EnsureFolder(destination.Substring(0, destination.LastIndexOf('/')));
            if (AssetDatabase.CopyAsset(source, destination))
            {
                copied.Add($"{source} -> {destination}");
            }
            else
            {
                errors.Add($"Copy failed: {source} -> {destination}");
            }
        }

        private static void MergeFolder(
            string source,
            string destination,
            ICollection<string> moved,
            ICollection<string> skipped,
            ICollection<string> errors)
        {
            foreach (string childGuid in AssetDatabase.FindAssets(string.Empty, new[] { source }))
            {
                string child = AssetDatabase.GUIDToAssetPath(childGuid);
                if (string.Equals(child, source, StringComparison.Ordinal) ||
                    !string.Equals(Path.GetDirectoryName(child)?.Replace('\\', '/'), source, StringComparison.Ordinal))
                {
                    continue;
                }

                string childDestination = destination + "/" + Path.GetFileName(child);
                MoveIfPresent(child, childDestination, moved, skipped, errors);
            }
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
            {
                return;
            }

            string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            string name = Path.GetFileName(folder);
            if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(name))
            {
                throw new InvalidOperationException($"Invalid asset folder: {folder}");
            }

            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, name);
        }

        private static void DeleteIfEmpty(string folder)
        {
            if (!AssetDatabase.IsValidFolder(folder))
            {
                return;
            }

            string absolute = Path.GetFullPath(folder);
            bool hasContent = Directory.EnumerateFileSystemEntries(absolute)
                .Any(path => !path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase));
            if (!hasContent)
            {
                AssetDatabase.DeleteAsset(folder);
            }
        }

        private static void RewriteGeneratedManifestPaths()
        {
            string canonicalPath =
                Omni.Converter.OmniGeneratedAssetPaths.GuidManifestPath;
            string legacyPath =
                Omni.Converter.OmniGeneratedAssetPaths.LegacyGuidManifestPath;
            string canonicalAbsolute = Path.GetFullPath(canonicalPath);
            string legacyAbsolute = Path.GetFullPath(legacyPath);
            string sourceAbsolute = File.Exists(canonicalAbsolute)
                ? canonicalAbsolute
                : legacyAbsolute;
            if (!File.Exists(sourceAbsolute))
            {
                return;
            }

            string original = File.ReadAllText(sourceAbsolute, Encoding.UTF8);
            string updated = original;
            foreach ((string source, string destination) in s_GeneratedPathMoves)
            {
                updated = updated.Replace(source + "/", destination + "/");
            }

            bool requiresCanonicalMigration =
                !string.Equals(sourceAbsolute, canonicalAbsolute, StringComparison.OrdinalIgnoreCase);
            if (!requiresCanonicalMigration &&
                string.Equals(original, updated, StringComparison.Ordinal))
            {
                return;
            }

            string temporaryPath =
                canonicalAbsolute + ".tmp." + Guid.NewGuid().ToString("N");
            try
            {
                Directory.CreateDirectory(
                    Path.GetDirectoryName(canonicalAbsolute) ?? ".");
                File.WriteAllText(
                    temporaryPath,
                    updated,
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                if (File.Exists(canonicalAbsolute))
                {
                    File.Replace(temporaryPath, canonicalAbsolute, null);
                }
                else
                {
                    File.Move(temporaryPath, canonicalAbsolute);
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning(
                    "Canonical GUID manifest path rewrite was deferred: " +
                    exception.Message);
            }
            finally
            {
                try
                {
                    if (File.Exists(temporaryPath))
                    {
                        File.Delete(temporaryPath);
                    }
                }
                catch (Exception cleanupException)
                {
                    Debug.LogWarning(
                        "Temporary GUID manifest cleanup was deferred: " +
                        cleanupException.Message);
                }
            }
        }

        private static int RewriteGeneratedTextPaths(ICollection<string> errors)
        {
            const string generatedRoot = "Assets/Radial";
            string absoluteRoot = Path.GetFullPath(generatedRoot);
            if (!Directory.Exists(absoluteRoot))
            {
                return 0;
            }

            var allowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".compute",
                ".hlsl",
                ".json",
                ".shader",
                ".shadergraph",
            };
            int rewritten = 0;
            foreach (string absolutePath in Directory.EnumerateFiles(
                         absoluteRoot, "*", SearchOption.AllDirectories))
            {
                if (!allowedExtensions.Contains(Path.GetExtension(absolutePath)))
                {
                    continue;
                }

                try
                {
                    string text = File.ReadAllText(absolutePath, Encoding.UTF8);
                    string updated = text;
                    foreach ((string source, string destination) in s_GeneratedTextRewrites)
                    {
                        updated = updated.Replace(source, destination);
                    }

                    const string repeatedAssetPrefix =
                        "Assets/Development/ReferenceAssets/Development/ReferenceAssets/";
                    const string canonicalAssetPrefix = "Assets/";
                    while (updated.Contains(repeatedAssetPrefix, StringComparison.Ordinal))
                    {
                        updated = updated.Replace(repeatedAssetPrefix, canonicalAssetPrefix);
                    }

                    const string repeatedShaderPrefix =
                        "Omni/Radial/Development/ReferenceAssets/Development/ReferenceAssets/";
                    const string canonicalShaderPrefix = "Omni/Radial/";
                    while (updated.Contains(repeatedShaderPrefix, StringComparison.Ordinal))
                    {
                        updated = updated.Replace(repeatedShaderPrefix, canonicalShaderPrefix);
                    }

                    if (string.Equals(text, updated, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    File.WriteAllText(absolutePath, updated, new UTF8Encoding(false));
                    string assetPath = absolutePath.Substring(
                            Path.GetFullPath(".").TrimEnd(Path.DirectorySeparatorChar).Length + 1)
                        .Replace('\\', '/');
                    AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
                    rewritten++;
                }
                catch (Exception exception)
                {
                    errors.Add($"Could not rewrite generated source path in {absolutePath}: " +
                               exception.Message);
                }
            }

            return rewritten;
        }
    }
}
