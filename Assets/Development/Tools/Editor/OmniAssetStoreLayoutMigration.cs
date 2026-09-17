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
            ("Assets/_Project/DemoPlanetCameraTourController.cs", "Assets/Omni/Demo/EarthToMoon/Runtime/Presentation/DemoPlanetCameraTourController.cs"),
            ("Assets/_Project/DemoPlanetCameraTourPlayback.cs", "Assets/Omni/Demo/EarthToMoon/Runtime/Presentation/DemoPlanetCameraTourPlayback.cs"),
            ("Assets/_Project/Editor/DemoPlanetCameraTourBuilder.cs", "Assets/Omni/Demo/EarthToMoon/Editor/DemoPlanetCameraTourBuilder.cs"),
            ("Assets/_Project/Editor/EarthToMoon", "Assets/Omni/Demo/EarthToMoon/Editor/EarthToMoon"),
            ("Assets/_Project/Editor/PlanetSurface", "Assets/Omni/Demo/EarthToMoon/Editor/PlanetSurface"),
            ("Assets/_Project/Scripts/PlanetSurface", "Assets/Omni/Demo/EarthToMoon/Runtime/PlanetSurface"),
            ("Assets/_Project/ScriptableObjects/PlanetSurface", "Assets/Omni/Demo/EarthToMoon/Configuration/PlanetSurface"),
            ("Assets/_Project/Materials/PlanetSurface", "Assets/Omni/Demo/EarthToMoon/Materials/PlanetSurface"),
            ("Assets/_Project/Shaders/PlanetSurface", "Assets/Omni/Demo/EarthToMoon/Shaders/PlanetSurface"),
            ("Assets/_Project/Scenes/PlanetSurface", "Assets/Omni/Demo/EarthToMoon/Scenes/PlanetSurface"),
            ("Assets/_Project/Editor/Tests/PlanetSurface", "Assets/Development/Tests/EditMode/PlanetSurface"),
            ("Assets/Omni/Generated/User/com.unity.render-pipelines.universal/Shaders/Lit.shader", "Assets/Omni/Demo/EarthToMoon/Generated/Shaders/Lit.shader"),
            ("Assets/Scenes/Demo/Demo.unity", "Assets/Omni/Verification/Functions/Shaders/LegacyPlanetTour.unity"),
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
            ("Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/Decals/PaintSplat/PaintSplat_Graph.shadergraph", "Assets/Omni/Verification/Functions/Decal/Shaders/PaintSplat_Graph.shadergraph"),
            ("Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/Decals/PaintSplat/PaintSplat_Mat.mat", "Assets/Omni/Verification/Functions/Decal/Materials/PaintSplat_Mat.mat"),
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
            ("Assets/Omni/Generated/Bake", "Assets/OmniUserData/Generated/Bake"),
            ("Assets/Omni/Generated/BRG", "Assets/OmniUserData/Generated/BRG"),
            ("Assets/Omni/Generated/Diagnostics", "Assets/OmniUserData/Generated/Diagnostics"),
            ("Assets/Omni/Generated/Hlsl", "Assets/OmniUserData/Generated/Hlsl"),
            ("Assets/Omni/Generated/Packages", "Assets/OmniUserData/Generated/Packages"),
            ("Assets/Omni/Generated/PlanetSurfaceBuild", "Assets/OmniUserData/Generated/PlanetSurfaceBuild"),
            ("Assets/Omni/Generated/Project", "Assets/OmniUserData/Generated/Project"),
            ("Assets/Omni/Generated/Saturn", "Assets/OmniUserData/Generated/Saturn"),
            ("Assets/Omni/Generated/Terrain", "Assets/OmniUserData/Generated/Terrain"),
            ("Assets/Omni/Generated/unity_builtin_extra_Materials", "Assets/OmniUserData/Generated/unity_builtin_extra_Materials"),
            ("Assets/Omni/Generated/User", "Assets/OmniUserData/Generated/User"),
            ("Assets/Omni/Generated.manifest.json", "Assets/OmniUserData/Generated.manifest.json"),
            ("Assets/OmniUserData/Generated/Bake/Demo.RadialBake.asset", "Assets/Omni/Demo/PlanetTour/Generated/Bake/Demo.RadialBake.asset"),
            ("Assets/OmniUserData/Generated/Project/Scenes/Demo/Black.mat", "Assets/Omni/Demo/PlanetTour/Generated/Materials/Black.mat"),
            ("Assets/OmniUserData/Generated/Project/Scenes/Demo/Emissive.mat", "Assets/Omni/Demo/PlanetTour/Generated/Materials/Emissive.mat"),
            ("Assets/OmniUserData/Generated/Project/Scenes/Demo/Gold.mat", "Assets/Omni/Demo/PlanetTour/Generated/Materials/Gold.mat"),
            ("Assets/OmniUserData/Generated/Project/Scenes/Demo/Ground.mat", "Assets/Omni/Demo/PlanetTour/Generated/Materials/Ground.mat"),
            ("Assets/OmniUserData/Generated/Project/Scenes/Demo/Metal_Black.mat", "Assets/Omni/Demo/PlanetTour/Generated/Materials/Metal_Black.mat"),
            ("Assets/OmniUserData/Generated/Project/Scenes/Demo/Sun.mat", "Assets/Omni/Demo/PlanetTour/Generated/Materials/Sun.mat"),
            ("Assets/OmniUserData/Generated/Project/Scenes/Demo/White.mat", "Assets/Omni/Demo/PlanetTour/Generated/Materials/White.mat"),
            ("Assets/Omni/Resources/RadialBakeRegistry.asset", "Assets/OmniUserData/Resources/RadialBakeRegistry.asset"),
            ("Assets/Development/ReferenceAssets/Tree.prefab", "Assets/Tree.prefab"),
            ("Assets/Development/Tests/EditMode/OmniManager/Goldens/Assets~Development~ReferenceAssets~SharedAssets~TextMeshPro~Shaders~TMP_SDF-Mobile.shader.golden.txt", "Assets/Development/Tests/EditMode/OmniManager/Goldens/Assets~SharedAssets~TextMeshPro~Shaders~TMP_SDF-Mobile.shader.golden.txt"),
            ("Assets/_Recovery", "Assets/Development/Recovery"),
            ("Assets/Scenes/Demo", "Assets/Omni/Demo/PlanetTour"),
            ("Assets/_Project/Editor", "Assets/Development/Tools/Editor/ProjectAutomation"),
        };

        private static readonly (string Source, string Destination)[] s_Copies =
        {
            ("Assets/OmniUserData/Generated/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl", "Assets/Omni/Demo/EarthToMoon/Generated/Hlsl/LitForwardPass.hlsl"),
            ("Assets/OmniUserData/Generated/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl", "Assets/Omni/Demo/EarthToMoon/Generated/Hlsl/DepthOnlyPass.hlsl"),
            ("Assets/OmniUserData/Generated/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/LitDepthNormalsPass.hlsl", "Assets/Omni/Demo/EarthToMoon/Generated/Hlsl/LitDepthNormalsPass.hlsl"),
        };

        private static readonly (string Source, string Destination)[] s_GeneratedPathMoves =
        {
            ("Assets/OmniUserData/Generated/User/Development/ReferenceScenes/Cockpit", "Assets/OmniUserData/Generated/User/Scenes/Cockpit"),
            ("Assets/OmniUserData/Generated/User/Development/ReferenceScenes/Garden", "Assets/OmniUserData/Generated/User/Scenes/Garden"),
            ("Assets/OmniUserData/Generated/User/Development/ReferenceScenes/Oasis", "Assets/OmniUserData/Generated/User/Scenes/Oasis"),
            ("Assets/OmniUserData/Generated/User/Development/ReferenceScenes/Terminal", "Assets/OmniUserData/Generated/User/Scenes/Terminal"),
            ("Assets/OmniUserData/Generated/User/Development/ReferenceAssets/SharedAssets", "Assets/OmniUserData/Generated/User/SharedAssets"),
            ("Assets/OmniUserData/Generated/User/Development/Samples", "Assets/OmniUserData/Generated/User/Samples"),

            ("Assets/OmniUserData/Generated/Project/Scenes/Demo/Earth to Moon", "Assets/OmniUserData/Generated/Project/Omni/Demo/EarthToMoon"),
            ("Assets/OmniUserData/Generated/Project/Scenes/Demo", "Assets/OmniUserData/Generated/Project/Omni/Demo/PlanetTour"),
            ("Assets/OmniUserData/Generated/Project/Development/ReferenceScenes/Cockpit", "Assets/OmniUserData/Generated/Project/Scenes/Cockpit"),
            ("Assets/OmniUserData/Generated/Project/Development/ReferenceScenes/Garden", "Assets/OmniUserData/Generated/Project/Scenes/Garden"),
            ("Assets/OmniUserData/Generated/Project/Development/ReferenceScenes/Oasis", "Assets/OmniUserData/Generated/Project/Scenes/Oasis"),
            ("Assets/OmniUserData/Generated/Project/Development/ReferenceScenes/Terminal", "Assets/OmniUserData/Generated/Project/Scenes/Terminal"),
            ("Assets/OmniUserData/Generated/Project/Development/Acceptance/Galaxy", "Assets/OmniUserData/Generated/Project/Development/Tests/LegacyScenarios/Galaxy"),
            ("Assets/OmniUserData/Generated/Project/Development/Acceptance/Saturn", "Assets/OmniUserData/Generated/Project/Development/Tests/LegacyScenarios/Saturn"),
            ("Assets/OmniUserData/Generated/Project/Scenes/CameraCombinationVerification", "Assets/OmniUserData/Generated/Project/Development/Tests/Functions/CameraCombinationVerification"),
            ("Assets/OmniUserData/Generated/Project/Scenes/Logical", "Assets/OmniUserData/Generated/Project/Development/Tests/Functions/Logical/Transform"),
            ("Assets/OmniUserData/Generated/Project/Scenes/LogicalOriginalTransform", "Assets/OmniUserData/Generated/Project/Development/Tests/Functions/Logical/OriginalTransform"),
            ("Assets/OmniUserData/Generated/Project/Development/ReferenceAssets/SharedAssets", "Assets/OmniUserData/Generated/Project/SharedAssets"),
            ("Assets/OmniUserData/Generated/Project/Development/Samples", "Assets/OmniUserData/Generated/Project/Samples"),
            ("Assets/OmniUserData/Generated/Project/OmniVerification", "Assets/OmniUserData/Generated/Project/Omni/Verification"),
            ("Assets/OmniUserData/Generated/Project/_Project/Materials/OmniInteractionStages", "Assets/OmniUserData/Generated/Project/Development/Tests/Fixtures/OmniInteractionStages/Materials"),
            ("Assets/OmniUserData/Generated/Project/Development/ReferenceAssets/Tree_Materials", "Assets/OmniUserData/Generated/Project/Tree_Materials"),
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
            "Assets/OmniUserData/Generated/User/Development/ReferenceScenes",
            "Assets/OmniUserData/Generated/Project/Development/ReferenceScenes",
            "Assets/OmniUserData/Generated/User/Development/Samples",
            "Assets/OmniUserData/Generated/Project/Development/Samples",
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
            int rewritten = RewriteGeneratedTextPaths(errors);
            if (rewritten > 0)
            {
                moved.Add($"Rewrote source paths in {rewritten} generated text assets");
            }

            foreach ((string source, string destination) in s_Copies)
            {
                CopyIfPresent(source, destination, moved, skipped, errors);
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
                    destination.StartsWith("Assets/OmniUserData/Generated/", StringComparison.Ordinal))
                {
                    if (!AssetDatabase.DeleteAsset(destination))
                    {
                        errors.Add($"Could not replace generated destination: {destination}");
                        return;
                    }

                    destinationGuid = null;
                }
                else if (source.StartsWith(
                             "Assets/OmniUserData/Generated/", StringComparison.Ordinal) &&
                         destination.StartsWith(
                             "Assets/OmniUserData/Generated/", StringComparison.Ordinal))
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
            const string manifestPath = "Assets/OmniUserData/Generated.manifest.json";
            string absolute = Path.GetFullPath(manifestPath);
            if (!File.Exists(absolute))
            {
                return;
            }

            string text = File.ReadAllText(absolute, Encoding.UTF8);
            string updated = text;
            foreach ((string source, string destination) in s_GeneratedPathMoves)
            {
                updated = updated.Replace(source + "/", destination + "/");
            }

            if (!string.Equals(text, updated, StringComparison.Ordinal))
            {
                try
                {
                    File.WriteAllText(absolute, updated, new UTF8Encoding(false));
                    AssetDatabase.ImportAsset(manifestPath, ImportAssetOptions.ForceUpdate);
                }
                catch (IOException exception)
                {
                    // Unity can memory-map an imported TextAsset on Windows. The manifest is a
                    // regenerable cache, so a transient lock must not prevent source asset moves
                    // or obsolete scene cleanup from completing.
                    Debug.LogWarning(
                        "Generated manifest path rewrite was deferred because the file is locked: "+
                        exception.Message);
                }
            }
        }

        private static int RewriteGeneratedTextPaths(ICollection<string> errors)
        {
            const string generatedRoot = "Assets/OmniUserData/Generated";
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
