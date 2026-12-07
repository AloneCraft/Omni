using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using Omni.Verification.Reference;
using Omni.Verification.Vfx;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.VFX;
using D05 = Omni.Verification.Editor.LongTriangleDepthVerificationSceneBuilder;
using Fixture = Omni.Verification.Editor.ShaderComparisonExampleBuilder;

namespace Omni.Verification.Editor
{
    /// <summary>モジュールの粒子と対応する参照メッシュを3列で表示します。</summary>
    public static class VfxComparisonExampleBuilder
    {
        internal const string UnlitQuadExample = "Vfx_01_UnlitQuad";

        internal static bool UsesUntexturedGeometry(string example) =>
            example is UnlitQuadExample or "Vfx_02_UnlitTriangle" or "Vfx_03_UnlitOctagon" or
                "Vfx_04_UnlitMesh" or "Vfx_05_UnlitCube" or "Vfx_11_ShaderGraphQuad" or "Vfx_12_ShaderGraphStrip";

        public static string Build(string module = null)
        {
            VfxModuleDefinition[] definitions = VfxModuleDefinitions.All
                .Where(item => module == null || item.Name == module).ToArray();
            if (definitions.Length == 0) throw new ArgumentException("VFX モジュールが見つかりません。 " + module, nameof(module));
            SceneSetup[] previous = DistanceComparisonSceneBuilder.RequireCleanEditMode();
            SceneAsset cameras = AssetDatabase.LoadAssetAtPath<SceneAsset>(OmniComparisonSceneLoader.SharedCameraPath);
            if (cameras == null) throw new IOException("3Cameras.unity が見つかりません。");
            string generated = RenderingRegressionSceneBuilder.Generated + "/BasicExamples";
            D05.EnsureFolder(generated);
            var pipeline = DistanceComparisonSceneBuilder.CreateComparisonPipeline(generated, "BasicExamples",
                RenderingMode.ForwardPlus);
            var decalPipeline = DecalComparisonExampleBuilder.CreatePipeline();
            // 透明 VFX を描く前に、受け面の深度を両列で参照できるようにします。
            var softPipeline = definitions.Any(item => item.Name == "10_SoftParticle")
                ? DistanceComparisonSceneBuilder.CreateComparisonPipeline(generated, "VfxSoftParticles",
                    RenderingMode.ForwardPlus, CopyDepthMode.AfterOpaques)
                : null;
            var paths = new List<string>();
            Material geometry = AssetDatabase.LoadAssetAtPath<Material>(VfxModuleVerificationSceneBuilder.ReferenceUnlitPath);
            if (geometry == null) throw new IOException("VFX の参照用 Unlit マテリアルが見つかりません。");
            Material litGeometry = AssetDatabase.LoadAssetAtPath<Material>(VfxModuleVerificationSceneBuilder.ReferenceLitPath);
            if (litGeometry == null) throw new IOException("VFX の参照用 Lit マテリアルが見つかりません。");
            // VFXDefault.shadergraph の Base Color は白です。
            Material graphGeometry = definitions.Any(item => item.Kind == VfxModuleOutputKind.ShaderGraph)
                ? VfxModuleVerificationSceneBuilder.CreateMaterial(generated + "/VfxDefaultGraphReference.mat",
                    "Universal Render Pipeline/Unlit", Color.white, 0f)
                : null;
            Material softGeometry = null;
            Texture2D dot = null;
            if (softPipeline != null || definitions.Any(item => item.Kind == VfxModuleOutputKind.Decal))
            {
                dot = AssetDatabase.LoadAssetAtPath<Texture2D>(VfxModuleDefinitions.DefaultDotTexturePath);
                if (dot == null) throw new IOException("粒子のテクスチャが見つかりません。 " + VfxModuleDefinitions.DefaultDotTexturePath);
            }
            if (softPipeline != null)
            {
                softGeometry = VfxModuleVerificationSceneBuilder.CreateMaterial(generated + "/VfxSoftParticleReference.mat",
                    "Universal Render Pipeline/Unlit", VfxModuleVerificationSceneBuilder.VfxReferenceColor, 0f);
                softGeometry.SetTexture("_BaseMap", dot);
                EditorUtility.SetDirty(softGeometry);
                AssetDatabase.SaveAssetIfDirty(softGeometry);
            }
            Mesh quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            Mesh triangle = Polygon(generated, "VfxTriangleReference", new[]
            {
                new Vector3(-0.5f, -0.2886751f), new Vector3(0, 0.5773503f), new Vector3(0.5f, -0.2886751f),
            });
            const float octagonDiagonal = 0.5f * (1f - VfxModuleDefinitions.OctagonCropFactor);
            Mesh octagon = Polygon(generated, "VfxOctagonReference", new[]
            {
                new Vector3(-0.5f, 0), new Vector3(-octagonDiagonal, octagonDiagonal),
                new Vector3(0, 0.5f), new Vector3(octagonDiagonal, octagonDiagonal),
                new Vector3(0.5f, 0), new Vector3(octagonDiagonal, -octagonDiagonal),
                new Vector3(0, -0.5f), new Vector3(-octagonDiagonal, -octagonDiagonal),
            });
            Mesh line = definitions.Any(item => item.Context == "VFXLineOutput")
                ? RasterMesh(generated, "VfxLineReference", MeshTopology.Lines, new[] { Vector3.zero, Vector3.up })
                : null;
            Mesh point = definitions.Any(item => item.Context == "VFXPointOutput")
                ? RasterMesh(generated, "VfxPointReference", MeshTopology.Points, new[] { Vector3.zero })
                : null;
            try
            {
                foreach (VfxModuleDefinition definition in definitions)
                {
                    Scene source = EditorSceneManager.OpenScene(VfxModuleDefinitions.ScenePath(definition), OpenSceneMode.Single);
                    var fixture = Fixture.Find<VfxModuleVerificationFixture>(source).Single();
                    Camera camera = fixture.Camera;
                    Vector3 frame = camera.transform.parent.position;
                    bool decal = definition.Kind == VfxModuleOutputKind.Decal;
                    bool thinPrimitive = definition.Context is "VFXLineOutput" or "VFXLineStripOutput" or "VFXPointOutput";
                    bool softParticle = definition.Name == "10_SoftParticle";
                    string example = "Vfx_" + definition.Name;
                    bool untexturedGeometry = UsesUntexturedGeometry(example);
                    RenderPipelineAsset selected = decal ? decalPipeline : softParticle ? softPipeline : pipeline;
                    Material shapeMaterial = softParticle ? softGeometry : definition.Kind switch
                    {
                        VfxModuleOutputKind.ShaderGraph => graphGeometry,
                        VfxModuleOutputKind.Lit => litGeometry,
                        _ => geometry,
                    };
                    var scene = new Fixture.ExampleScene(cameras, selected, camera.transform.position,
                        camera.transform.rotation, camera.fieldOfView, camera.nearClipPlane, camera.farClipPlane, frame);
                    var effects = new List<VisualEffect>();
                    AddGroup(fixture.NearEffect, fixture.NearReference.Cast<MeshRenderer>());
                    AddGroup(fixture.FarEffect, fixture.FarReference.Cast<MeshRenderer>());
                    foreach (MeshRenderer item in fixture.Environment.Cast<MeshRenderer>())
                        scene.AddMesh(item, item.transform.position - frame, item.transform.rotation, item.transform.lossyScale);
                    foreach (Light light in Fixture.Find<Light>(source))
                        scene.AddLight(light, light.transform.position - frame, light.transform.rotation);

                    new GameObject("Initial VFX state").AddComponent<VfxComparisonInitialState>().Configure(effects.ToArray());
                    paths.Add(scene.Save(example, definition.Name.Substring(3),
                        untexturedGeometry ? "Compare the shape and color of the particles in each group."
                            : "Compare the shape and shading of both particle groups.",
                        untexturedGeometry ? "手前と奥の粒子の輪郭と色を、3列で見比べてください。"
                            : "手前と奥にある粒子の形と陰影を見比べてください。",
                        decal ? "Compare the same particle texture projected onto the receivers in all three views."
                            : untexturedGeometry ? "All three views show untextured particles."
                            : "Both GPU columns show the same particle snapshot. CPU reference: matching geometry.",
                        decal ? "3列とも同じ粒子テクスチャを受け面に投影。"
                            : untexturedGeometry ? "3列とも無地の粒子。"
                            : "両GPU列は同じ時刻の粒子。CPU の見本は対応する形。",
                        requireDepthTexture: decal || softParticle,
                        referenceProjectDecalColor: decal,
                        requireGpuImageParity: untexturedGeometry || thinPrimitive,
                        requireCpuImageParity: untexturedGeometry || thinPrimitive));

                    void AddGroup(VisualEffect effect, IEnumerable<MeshRenderer> reference)
                    {
                        Vector3 position = effect.transform.position - frame;
                        foreach (bool logarithmic in new[] { false, true })
                        {
                            GameObject owner = scene.MakeObject(logarithmic, effect.name, position, effect.transform.rotation,
                                effect.transform.lossyScale);
                            var clone = owner.AddComponent<VisualEffect>();
                            EditorUtility.CopySerialized(effect, clone);
                            if (thinPrimitive || decal || softParticle)
                            {
                                // Unity の同一バッチに2列を混在させると、標準カメラ用の出力が失われます。
                                using var serialized = new SerializedObject(clone);
                                var allowInstancing = serialized.FindProperty("m_AllowInstancing") ??
                                    throw new InvalidOperationException("VisualEffect の Instancing 設定が見つかりません。");
                                allowInstancing.boolValue = false;
                                serialized.ApplyModifiedPropertiesWithoutUndo();
                            }
                            if (owner.TryGetComponent(out Renderer renderer) && effect.TryGetComponent(out Renderer original))
                            {
                                renderer.shadowCastingMode = original.shadowCastingMode;
                                renderer.receiveShadows = original.receiveShadows;
                            }
                            effects.Add(clone);
                        }
                        if (definition.HasReference)
                        {
                            foreach (MeshRenderer mesh in reference)
                            {
                                Vector3 local = mesh.transform.position - mesh.transform.parent.position;
                                scene.AddReferenceMesh(mesh.name + " (CPU)", mesh.GetComponent<MeshFilter>().sharedMesh,
                                    mesh.sharedMaterials, position + local, mesh.transform.rotation, mesh.transform.lossyScale);
                            }
                            return;
                        }
                        float scale = effect.transform.lossyScale.x;
                        float spacing = VfxModuleDefinitions.Spacing * scale;
                        float size = VfxModuleDefinitions.ParticleSize * scale;
                        float distance = Vector3.Dot(effect.transform.position - camera.transform.position, camera.transform.forward);
                        float pixelSize = 2 * distance * Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f) /
                            DistanceComparisonPresentation.ColumnHeight;
                        if (definition.Context.Contains("Strip"))
                        {
                            bool lineStrip = definition.Context == "VFXLineStripOutput";
                            scene.AddReferenceMesh("Strip (CPU)", quad, new[] { shapeMaterial }, position, camera.transform.rotation,
                                new Vector3(4 * spacing, lineStrip ? pixelSize : size, 1));
                            return;
                        }
                        bool isPoint = definition.Context == "VFXPointOutput";
                        bool isLine = definition.Context == "VFXLineOutput";
                        Mesh shape = definition.Name switch
                        {
                            "02_UnlitTriangle" => triangle,
                            "03_UnlitOctagon" => octagon,
                            "07_UnlitLine" => line,
                            "09_UnlitPoint" => point,
                            _ => quad,
                        };
                        for (int index = 0; index < VfxModuleDefinitions.ParticleCount; index++)
                        {
                            Vector3 local = new Vector3(index % 3 - 1, index / 3 - 1, 0) * spacing;
                            if (decal)
                            {
                                GameObject volume = scene.MakeObject(true, $"Decal particle {index} (CPU)",
                                    position + local, effect.transform.rotation, Vector3.one);
                                volume.AddComponent<OmniReferenceDecalParticle>().Configure(dot,
                                    VfxModuleVerificationSceneBuilder.VfxReferenceColor.linear, size, VfxModuleDefinitions.DecalSmoothness);
                                continue;
                            }
                            float height = isLine ? 0.8f * spacing : size;
                            MeshRenderer referenceParticle = scene.AddReferenceMesh($"Particle {index} (CPU)", shape, new[] { shapeMaterial },
                                position + local, isPoint || isLine ? effect.transform.rotation : camera.transform.rotation,
                                new Vector3(size, height, 1));
                            if (softParticle)
                                referenceParticle.gameObject.AddComponent<OmniReferenceSoftParticle>()
                                    .Configure(VfxModuleDefinitions.SoftParticleFadeDistance);
                        }
                    }
                }
            }
            finally
            {
                EditorSceneManager.RestoreSceneManagerSetup(previous);
            }
            return string.Join("\n", paths);
        }

        private static Mesh Polygon(string folder, string name, Vector3[] vertices)
        {
            string path = $"{folder}/{name}.asset";
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool create = mesh == null;
            if (create) mesh = new Mesh { name = name };
            else mesh.Clear();
            mesh.vertices = vertices;
            var triangles = new List<int>();
            for (int index = 1; index < vertices.Length - 1; index++)
            {
                triangles.Add(0);
                triangles.Add(index);
                triangles.Add(index + 1);
            }
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            if (create) AssetDatabase.CreateAsset(mesh, path);
            else
            {
                EditorUtility.SetDirty(mesh);
                AssetDatabase.SaveAssetIfDirty(mesh);
            }
            return mesh;
        }

        private static Mesh RasterMesh(string folder, string name, MeshTopology topology, Vector3[] vertices)
        {
            string path = $"{folder}/{name}.asset";
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh != null) return mesh;
            mesh = new Mesh { name = name, vertices = vertices };
            mesh.SetIndices(Enumerable.Range(0, vertices.Length).ToArray(), topology, 0);
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }
    }
}
