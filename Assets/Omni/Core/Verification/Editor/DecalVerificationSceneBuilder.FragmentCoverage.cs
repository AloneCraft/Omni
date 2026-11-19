using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    public static partial class DecalVerificationSceneBuilder
    {
        internal const string FragmentCoverageFolder = "Fixtures/RenderingCoverage";

        private static readonly string[] FragmentCoverageNames = { "AO", "MAOS", "NormalBlend", "NormalReplace" };

        /// <summary>色・発光を使わない Decal の元 Graph と元 Material を参照する4シーンを生成します。</summary>
        public static string BuildFragmentCoverage(string outputRoot = null)
        {
            string destination = outputRoot ?? (OmniProductPaths.IsPackage ? "Assets/OmniVerification" : RenderingRegressionSceneBuilder.Root);
            destination = destination.Replace('\\', '/').TrimEnd('/');
            if (!destination.StartsWith("Assets/", StringComparison.Ordinal) || destination.Contains("..") || destination.Contains(":"))
                throw new ArgumentException("Coverage output must be inside the project's Assets folder.", nameof(outputRoot));
            string materials = destination + "/Generated/RenderingCoverage/Materials";
            var paths = new List<string>();
            foreach (string name in FragmentCoverageNames)
                paths.Add(destination + "/" + FragmentCoverageFolder + "/Decal" + name + ".unity");
            ValidateEditorState(paths);
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            Scene previousActive = SceneManager.GetActiveScene();
            var previousTargets = new Scene[paths.Count];
            bool reloadsSetup = false;
            for (int index = 0; index < paths.Count; index++)
            {
                previousTargets[index] = SceneManager.GetSceneByPath(paths[index]);
                reloadsSetup |= previousTargets[index].IsValid() && previousTargets[index].isLoaded;
            }
            LightmapsMode previousMode = LightmapSettings.lightmapsMode;
            LightmapData[] previousLightmaps = CopyLightmaps(LightmapSettings.lightmaps);
            var generated = new Scene[paths.Count];
            try
            {
                EnsureFolder(materials);
                EnsureFolder(destination + "/" + FragmentCoverageFolder);
                Material receiver = CreateSurfaceMaterial(materials + "/Receiver_Source.mat",
                    "Universal Render Pipeline/Lit", Color.white, CreateInputCheckerTexture(materials + "/ReceiverChecker.asset", Color.white, new Color(.3f, .3f, .3f, 1f)));
                Material marker = CreateSurfaceMaterial(materials + "/Marker_Source.mat",
                    "Universal Render Pipeline/Unlit", new Color(1f, .85f, .08f, 1f));
                for (int index = 0; index < paths.Count; index++)
                {
                    string name = FragmentCoverageNames[index];
                    string graphPath = RenderingRegressionSceneBuilder.Root + "/" + FragmentCoverageFolder + "/Decal" + name + ".shadergraph";
                    Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(graphPath);
                    if (shader == null) throw new FileNotFoundException("Decal coverage source Graph is missing.", graphPath);
                    Material decal = CreateSourceMaterial(materials + "/Decal" + name + "_Source.mat", shader);
                    string guid = AssetDatabase.AssetPathToGUID(paths[index]);
                    Scene scene = generated[index] = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                    SceneManager.SetActiveScene(scene);
                    if (previousTargets[index].IsValid() && previousTargets[index].isLoaded)
                        EditorSceneManager.CloseScene(previousTargets[index], true);
                    PopulateScene(decal, receiver, marker, "Decal " + name + " Coverage Fixture");
                    if (!EditorSceneManager.SaveScene(scene, paths[index])) throw new IOException("Could not save " + paths[index]);
                    if (!string.IsNullOrEmpty(guid) && AssetDatabase.AssetPathToGUID(paths[index]) != guid)
                        throw new IOException("Decal coverage scene GUID changed: " + paths[index]);
                }
            }
            finally
            {
                try
                {
                    if (reloadsSetup) EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
                    else
                    {
                        if (previousActive.IsValid() && previousActive.isLoaded) SceneManager.SetActiveScene(previousActive);
                        for (int index = generated.Length - 1; index >= 0; index--)
                            if (generated[index].IsValid() && generated[index].isLoaded) EditorSceneManager.CloseScene(generated[index], true);
                    }
                }
                finally { RestoreLightmaps(previousMode, previousLightmaps); }
            }
            return "Built Decal fragment coverage: " + string.Join(", ", paths);
        }
    }
}
