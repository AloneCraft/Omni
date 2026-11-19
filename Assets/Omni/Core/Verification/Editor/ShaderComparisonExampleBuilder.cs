using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Omni.Converter;
using Omni.Editor.Manager;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Omni.Verification.Reference;
using L = Omni.Logical;
using LogicalTransform = Omni.Logical.Transform;
using D05 = Omni.Verification.Editor.LongTriangleDepthVerificationSceneBuilder;

namespace Omni.Verification.Editor
{
    /// <summary>元のシェーダー検証の形状、材質、照明から、個別の3列比較を作ります。</summary>
    public static class ShaderComparisonExampleBuilder
    {
        internal const string WireframeExampleName = "Shader_12_SpatialMappingWireframe";

        private static readonly string s_SourceFolder = OmniProductPaths.Combine("Verification/Fixtures/Shaders");
        private static readonly string s_ModuleFolder = OmniProductPaths.Combine("Verification/Fixtures/Shaders/StandardModules");
        private static readonly string s_Examples = OmniProductPaths.Combine("Verification/Examples");
        private static readonly string s_PipelineFolder = RenderingRegressionSceneBuilder.Generated + "/BasicExamples";

        private static readonly (string Source, string Label, string GuideEnglish, string GuideJapanese)[] s_MeshModules =
        {
            ("01_BakedLit", "Baked Lit", "Compare the sphere's base colour and the surface below.", "球の色と、その下の面を見比べてください。"),
            ("02_ComplexLit", "Complex Lit", "Compare the sphere's highlights and outline.", "球のハイライトと輪郭を見比べてください。"),
            ("03_Lit", "Lit", "Compare the lit and shaded parts of the sphere.", "球に光が当たる部分と、陰になる部分を見比べてください。"),
            ("04_SpeedTree7", "SpeedTree 7", "Compare the capsule's texture and edges.", "カプセルの模様と輪郭を見比べてください。"),
            ("05_SpeedTree7Billboard", "SpeedTree 7 Billboard", "Compare the visible billboard and its edges.", "ビルボードと輪郭を見比べてください。"),
            ("06_SpeedTree8", "SpeedTree 8", "Compare the capsule's texture and edges.", "カプセルの模様と輪郭を見比べてください。"),
            ("07_ParticlesLit", "Particles Lit", "Compare the shape and lighting of the particles above the sphere.", "球の上にある粒子の形と陰影を見比べてください。"),
            ("08_ParticlesSimpleLit", "Particles Simple Lit", "Compare the shape and lighting of the particles above the sphere.", "球の上にある粒子の形と陰影を見比べてください。"),
            ("09_ParticlesUnlit", "Particles Unlit", "Compare the shape and colour of the particles above the sphere.", "球の上にある粒子の形と色を見比べてください。"),
            ("10_SimpleLit", "Simple Lit", "Compare the lit and shaded parts of the sphere.", "球に光が当たる部分と、陰になる部分を見比べてください。"),
            ("11_SpatialMappingOcclusion", "Spatial Mapping Occlusion", "Compare which background pixels the sphere hides.", "球が背後の色を隠す範囲を見比べてください。"),
            ("17_Unlit", "Unlit", "Compare the sphere's colour and outline.", "球の色と輪郭を見比べてください。"),
        };

        private static readonly string[] s_GraphModules =
        {
            "AutodeskInteractive", "AutodeskInteractiveMasked", "AutodeskInteractiveTransparent",
            "SpeedTree8_PBRLit", "SpeedTree9_URP",
        };

        private static readonly string[] s_TerrainModules =
        {
            "13_TerrainLit", "14_TerrainLitAdd", "15_TerrainLitBase", "16_TerrainLitBasemapGen",
        };

        private static readonly (string Name, string English, string Japanese)[] s_GraphSamples =
        {
            ("BlackHole", "Compare the bright ring and the lensed background.", "明るいリングと、重力レンズで曲がる背景を見比べてください。"),
            ("Nebula", "Compare the shape and colour of the glowing ring.", "星雲の輪と発光の色を見比べてください。"),
            ("Planet", "Compare the Moon's texture and day–night boundary.", "月の模様と昼夜の境界を見比べてください。"),
            ("Star", "Compare the surface pattern and brightness falloff at the edge.", "恒星の表面の模様と縁で暗くなる様子を見比べてください。"),
        };

        public static string Build(bool wireframeOnly = false) => Build(wireframeOnly, false);

        /// <summary>既存の高さメッシュを使う地形比較シーンだけを更新します。</summary>
        public static string BuildTerrainExamples(bool vegetationOnly = false) => Build(false, true, terrainVegetationOnly: vegetationOnly);

        /// <summary>固定視点の SpeedTree 7 Billboard 比較シーンだけを作ります。</summary>
        public static string BuildBillboardExample() => Build(false, false, moduleFilter: name => name == SpeedTreeBillboardExample.Module);

        /// <summary>ParticleSystem を使う比較シーンだけを更新します。</summary>
        public static string BuildParticleExamples() => Build(false, false,
            moduleFilter: name => name.Contains("_Particles", StringComparison.Ordinal));

        public static string BuildGraphExample(string graph)
        {
            if (graph is not ("DepthMarch" or "SixWay") && !s_GraphModules.Contains(graph, StringComparer.Ordinal) &&
                !s_GraphSamples.Any(sample => sample.Name == graph))
                throw new ArgumentException("比較用 Shader Graph が見つかりません。 " + graph, nameof(graph));
            return Build(false, false, graphOnly: graph);
        }

        private static string Build(bool wireframeOnly, bool terrainOnly, Func<string, bool> moduleFilter = null,
            string graphOnly = null, bool terrainVegetationOnly = false)
        {
            SceneSetup[] previous = DistanceComparisonSceneBuilder.RequireCleanEditMode();
            SceneAsset cameras = AssetDatabase.LoadAssetAtPath<SceneAsset>(OmniComparisonSceneLoader.SharedCameraPath);
            if (cameras == null) throw new IOException("3Cameras.unity が見つかりません。");
            D05.EnsureFolder(s_PipelineFolder);
            RenderPipelineAsset pipeline = DistanceComparisonSceneBuilder.CreateComparisonPipeline(s_PipelineFolder,
                "BasicExamples", RenderingMode.ForwardPlus);
            var paths = new List<string>();
            try
            {
                if (wireframeOnly) return BuildWireframe(cameras, pipeline);
                if (graphOnly != null)
                {
                    if (graphOnly == "DepthMarch") return BuildDepthMarch(cameras, pipeline);
                    if (graphOnly == "SixWay") return BuildSixWay(cameras, pipeline);
                    var graphSample = s_GraphSamples.FirstOrDefault(sample => sample.Name == graphOnly);
                    return graphSample.Name != null
                        ? BuildGraphEffect(cameras, pipeline, graphSample.Name, graphSample.English, graphSample.Japanese)
                        : BuildGraphModule(cameras, pipeline, graphOnly);
                }
                if (terrainOnly)
                {
                    BuildTerrainExamples(cameras, pipeline, paths, includeTerrainModules: !terrainVegetationOnly);
                    AssetDatabase.SaveAssets();
                    return string.Join("\n", paths);
                }
                foreach (var (sourceName, label, guideEnglish, guideJapanese) in s_MeshModules)
                {
                    bool billboard = sourceName == SpeedTreeBillboardExample.Module;
                    if (moduleFilter != null && !moduleFilter(sourceName)) continue;
                    Scene source = EditorSceneManager.OpenScene($"{s_ModuleFolder}/{sourceName}.unity", OpenSceneMode.Single);
                    MeshRenderer[] subjects = Find<RadialComparisonColumn>(source)
                        .Where(column => column.Kind == RadialComparisonColumn.ColumnKind.Urp)
                        .Select(column => column.GetComponent<MeshRenderer>()).Where(renderer => renderer != null && renderer.enabled)
                        .ToArray();
                    MeshRenderer subject = subjects.Single();
                    MeshRenderer floor = Find<MeshRenderer>(source).Single(renderer => renderer.name == "Plane");
                    Vector3 origin = new Vector3(subject.transform.position.x, 0, subject.transform.position.z);
                    ParticleSystem particles = Find<ParticleSystem>(source)
                        .FirstOrDefault(system => system.name == "Source Particle System");
                    Vector3 eye = particles != null ? new Vector3(0, 3.15f, -6.5f) : new Vector3(0, 1.65f, -4.1f);
                    // 元の床は一辺1 kmです。両 GPU 列で床の奥端まで収まるクリップ距離を使います。
                    float far = Mathf.Ceil(floor.bounds.extents.magnitude + (floor.bounds.center - origin - eye).magnitude) + 1f;
                    var scene = new ExampleScene(cameras, pipeline, eye, Quaternion.Euler(7, 0, 0), 45, 0.1f, far);
                    if (billboard)
                        SpeedTreeBillboardExample.Add(scene, subject.sharedMaterial, s_PipelineFolder,
                            new Vector3(0, floor.transform.position.y, 0));
                    else
                        scene.AddMesh(subject, subject.transform.position - origin, subject.transform.rotation, subject.transform.lossyScale);
                    if (particles != null) scene.AddParticleSystem(particles, origin);
                    if (sourceName == "11_SpatialMappingOcclusion")
                    {
                        MeshRenderer backdrop = Find<MeshRenderer>(source).Single(item => item.name == "Source Occlusion Backdrop");
                        scene.AddMesh(backdrop, backdrop.transform.position - origin, backdrop.transform.rotation, backdrop.transform.lossyScale);
                    }
                    // 床は元の mesh と材質を使い、中央を撮影する列に合わせます。
                    scene.AddMesh(floor, new Vector3(0, floor.transform.position.y, 0), floor.transform.rotation, floor.transform.lossyScale);
                    foreach (Light light in Find<Light>(source))
                        scene.AddLight(light, light.transform.position - origin, light.transform.rotation);
                    paths.Add(scene.Save("Shader_" + sourceName, label, guideEnglish, guideJapanese,
                        billboard ? "The CPU plate uses the same fixed view, UVs and alpha cutoff." : "CPU reference: geometry and basic shading.",
                        billboard ? "CPU の板は固定視点で同じ UV とアルファ判定を使います。" : "CPU の見本は形と基本的な陰影。",
                        renderShadows: !billboard, requireGpuImageParity: billboard || particles != null,
                        requireCpuImageParity: particles != null));
                }
                if (moduleFilter != null)
                {
                    AssetDatabase.SaveAssets();
                    return string.Join("\n", paths);
                }

                foreach (string graph in s_GraphModules)
                    paths.Add(BuildGraphModule(cameras, pipeline, graph));

                BuildTerrainExamples(cameras, pipeline, paths);

                foreach (var (name, english, japanese) in s_GraphSamples)
                    paths.Add(BuildGraphEffect(cameras, pipeline, name, english, japanese));
                paths.Add(BuildSixWay(cameras, pipeline));
                paths.Add(BuildDepthMarch(cameras, pipeline));
                paths.Add(BuildWireframe(cameras, pipeline));
                AssetDatabase.SaveAssets();
            }
            finally
            {
                EditorSceneManager.RestoreSceneManagerSetup(previous);
            }
            return string.Join("\n", paths);
        }

        internal static IEnumerable<T> Find<T>(Scene scene) where T : Component =>
            scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>());

        private static string BuildSixWay(SceneAsset cameras, RenderPipelineAsset pipeline)
        {
            string path = RenderingRegressionSceneBuilder.Root + "/" + SixWayVerificationSceneBuilder.SceneRelativePath;
            Scene source = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            Camera camera = Find<Camera>(source).Single();
            var scene = new ExampleScene(cameras, pipeline, camera.transform.position,
                camera.transform.rotation, 55f, camera.nearClipPlane, camera.farClipPlane);
            foreach (MeshRenderer mesh in Find<MeshRenderer>(source))
                scene.AddMesh(mesh, mesh.transform.position, mesh.transform.rotation, mesh.transform.lossyScale);
            foreach (Light light in Find<Light>(source)) scene.AddLight(light, light.transform.position, light.transform.rotation);
            return scene.Save("Lighting_SixWay", "Six-Way lighting",
                "Compare how the red, blue and green lights affect the two smoke cards.",
                "赤・青・緑の光が、向きの違う2枚の煙の板にどう当たるか見比べてください。",
                "The CPU uses the two smoke textures and the same lights.", "CPU も煙の透過テクスチャと同じ光源で描きます。",
                requireDepthTexture: true);
        }

        private static string BuildGraphModule(SceneAsset cameras, RenderPipelineAsset pipeline, string graph)
        {
            Scene source = EditorSceneManager.OpenScene($"{s_SourceFolder}/Graphs/{graph}.unity", OpenSceneMode.Single);
            var fixture = Find<ShaderGraphModuleVerificationFixture>(source).Single();
            Camera camera = fixture.Camera;
            Vector3 framePosition = camera.transform.parent.position;
            var scene = new ExampleScene(cameras, pipeline, camera.transform.position,
                camera.transform.rotation, camera.fieldOfView, camera.nearClipPlane, camera.farClipPlane, framePosition);
            MeshRenderer[] renderers = fixture.Near.Concat(fixture.Far).Cast<MeshRenderer>().ToArray();
            bool speedTree9 = graph == "SpeedTree9_URP";
            var meshes = new Dictionary<Mesh, Mesh>();
            Material[] materials = null;
            if (speedTree9)
            {
                foreach (Mesh mesh in renderers.Select(renderer => renderer.GetComponent<MeshFilter>().sharedMesh).Distinct())
                    meshes.Add(mesh, SpeedTree9FixtureMesh(mesh));
                Material material = new Material(renderers[0].sharedMaterial) { name = "SpeedTree9_FixedBranches" };
                // packed map を指定しない枝は、メタリックや粗さを材質のスカラーから読みます。
                material.SetFloat("EFFECT_EXTRA_TEX", 0);
                material.SetFloat("_HueVariationKwToggle", 0);
                materials = new[] { SaveGraphFixtureAsset(material) };
            }
            foreach (MeshRenderer renderer in renderers)
            {
                meshes.TryGetValue(renderer.GetComponent<MeshFilter>().sharedMesh, out Mesh mesh);
                scene.AddMesh(renderer, renderer.transform.position - framePosition, renderer.transform.rotation, renderer.transform.lossyScale,
                    materialOverride: materials, meshOverride: mesh);
            }
            foreach (Light light in Find<Light>(source))
                scene.AddLight(light, light.transform.position - framePosition, light.transform.rotation);
            return scene.Save("ShaderGraph_" + graph, graph,
                "Compare the sphere and plate in the near and distant groups.",
                "手前と奥にある球と板の形、色、光の当たり方を見比べてください。",
                speedTree9 ? "The sphere and plate use fixed branch vertex settings in all three views."
                    : "CPU reference: the meshes. Graph effects are compared between the GPU columns.",
                speedTree9 ? "枝用の頂点設定を使った球と板の形・照明を3列で比較。"
                    : "CPU はメッシュの見本。Graph の描画効果は標準と対数で比較。",
                requireGpuImageParity: speedTree9, requireCpuImageParity: speedTree9);
        }

        private static Mesh SpeedTree9FixtureMesh(Mesh source)
        {
            Mesh mesh = UnityEngine.Object.Instantiate(source);
            mesh.name = "SpeedTree9_" + source.name;
            // SpeedTree9 の UV2.w と UV3.w は Camera Facing Leaf の印です。
            // 枝の形は固定なので明示的に 0 にし、頂点色の AO は 1 にします。
            var noLeafAnchors = new List<Vector4>(new Vector4[mesh.vertexCount]);
            mesh.SetUVs(2, noLeafAnchors);
            mesh.SetUVs(3, noLeafAnchors);
            mesh.colors32 = Enumerable.Repeat((Color32)Color.white, mesh.vertexCount).ToArray();
            return SaveGraphFixtureAsset(mesh);
        }

        private static T SaveGraphFixtureAsset<T>(T generated) where T : UnityEngine.Object
        {
            string extension = generated is Material ? ".mat" : ".asset";
            string path = $"{s_PipelineFolder}/{generated.name}{extension}";
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(generated, path);
                return generated;
            }
            EditorUtility.CopySerialized(generated, existing);
            UnityEngine.Object.DestroyImmediate(generated);
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssetIfDirty(existing);
            return existing;
        }

        private static string BuildGraphEffect(SceneAsset cameras, RenderPipelineAsset pipeline, string name, string english, string japanese)
        {
            Scene source = EditorSceneManager.OpenScene($"{s_SourceFolder}/GraphSamples/{name}.unity", OpenSceneMode.Single);
            MeshRenderer subject = Find<MeshRenderer>(source).Single(renderer => renderer.name == "Shader Graph");
            VolumeProfile profile = Find<Volume>(source).Single().sharedProfile;
            float diameter = subject.bounds.size.magnitude / Mathf.Sqrt(3);
            Vector3 position = new Vector3(0, subject.transform.position.y, -diameter * 2.2f);
            var scene = new ExampleScene(cameras, pipeline, position, Quaternion.identity, 50, 0.03f, 100f);
            bool moon = name == "Planet", nebula = name == "Nebula", star = name == "Star", blackHole = name == "BlackHole";
            bool fixedComparisonTime = nebula || star || blackHole;
            Material sourceMaterial = subject.sharedMaterial;
            if (fixedComparisonTime)
            {
                // GPU と CPU の比較時刻を 0 秒に固定して、模様が時間で変わる元の材質も再利用できるようにします。
                var fixedTime = new Material(sourceMaterial) { name = name + "_FixedTime" };
                if (blackHole) fixedTime.SetFloat("_FixedTime", 0);
                else
                {
                    string property = nebula ? "_Ring" : "_Surface2";
                    Vector4 settings = fixedTime.GetVector(property);
                    settings[nebula ? 3 : 1] = 0;
                    fixedTime.SetVector(property, settings);
                }
                sourceMaterial = SaveGraphFixtureAsset(fixedTime);
            }
            // 明示的なシーン生成では、同じ時刻プロパティを持つ現行 Graph を両列で使います。
            if (!RadialMaterialPreparationService.TryEnsure(sourceMaterial, regenerateShader: true, out _, out _, out string reason))
                throw new IOException("比較用 Shader Graph の対数版を生成できません: " + reason);
            scene.AddMesh(subject, new Vector3(0, subject.transform.position.y, 0),
                subject.transform.rotation, subject.transform.lossyScale, fixedComparisonTime ? new[] { sourceMaterial } : null);
            var volume = new GameObject("Graph post-processing").AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = profile;
            Material reference = moon || fixedComparisonTime ? sourceMaterial : D05.SaveMaterial(s_PipelineFolder, "GraphEffectReference",
                Shader.Find("Universal Render Pipeline/Unlit"), new Color(0.53f, 0.58f, 0.65f), null, Vector2.one);
            const string MeshEnglish = "CPU reference: the source mesh. The GPU columns show the Graph effect.";
            const string MeshJapanese = "CPU の見本は元のメッシュ。Graph の効果は標準と対数で比較。";
            return scene.Save("GraphEffect_" + name, name, english, japanese,
                name switch
                {
                    "Planet" => "The CPU computes the Moon's texture and lighting. All columns use the same display effects.",
                    "Nebula" => "The CPU integrates the glowing gas at the same fixed time as both GPU columns.",
                    "Star" => "The three columns use the same fixed time to compare surface patterns and limb darkening.",
                    "BlackHole" => "At the same fixed time, the CPU traces curved light rays for the disk, shadow and stars.",
                    _ => MeshEnglish,
                },
                name switch
                {
                    "Planet" => "CPU は月面の模様と光を計算。表示効果は3列で共通。",
                    "Nebula" => "3列とも時刻を固定。CPU は星雲の光を光線に沿って積分。",
                    "Star" => "3列とも時刻を固定し、表面の模様と縁の減光を比較。",
                    "BlackHole" => "3列とも時刻を固定。CPU は光線を曲げて円盤・影・星空を描画。",
                    _ => MeshJapanese,
                },
                renderShadows: false, usePostProcessing: true, requireDepthTexture: blackHole,
                referenceMaterial: reference, requireGpuImageParity: fixedComparisonTime, requireCpuImageParity: fixedComparisonTime,
                referenceUsesPostProcessing: moon || fixedComparisonTime);
        }

        private static void BuildTerrainExamples(SceneAsset cameras, RenderPipelineAsset pipeline, List<string> paths, bool includeTerrainModules = true)
        {
            foreach (string module in includeTerrainModules ? s_TerrainModules : Array.Empty<string>())
            {
                Scene source = EditorSceneManager.OpenScene($"{s_ModuleFolder}/{module}.unity", OpenSceneMode.Single);
                Terrain terrain = Find<RadialComparisonColumn>(source)
                    .Where(column => column.Kind == RadialComparisonColumn.ColumnKind.Urp)
                    .Select(column => column.GetComponent<Terrain>()).Single(item => item != null);
                Vector3 origin = terrain.transform.position;
                Vector3 size = terrain.terrainData.size;
                Vector3 camera = new Vector3(size.x * 0.5f, size.y + size.z * 0.4f, -size.z * 0.8f);
                var scene = new ExampleScene(cameras, pipeline, camera,
                    Quaternion.LookRotation(size * 0.5f - camera), 50f, 0.1f, 100f);
                scene.AddTerrain(terrain, Vector3.zero);
                foreach (Light light in Find<Light>(source))
                    scene.AddLight(light, light.transform.position - origin, light.transform.rotation);
                paths.Add(scene.Save("Shader_" + module, module.Substring(3),
                    "Compare the shape and layer colours of the same terrain.",
                    "同じ地形の起伏と、地表のレイヤーの色を見比べてください。",
                    "The CPU uses the same terrain layers and evaluates their lighting.",
                    "CPU も同じレイヤーから地表の色と陰影を求めます。"));
            }
            {
                string path = TerrainCoverageCapture.ScenePath;
                Scene source = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                Camera camera = Find<Camera>(source).Single();
                var scene = new ExampleScene(cameras, pipeline, camera.transform.position * 1.6f,
                    Quaternion.LookRotation(new Vector3(0, 1, 8) - camera.transform.position * 1.6f),
                    camera.fieldOfView, camera.nearClipPlane, camera.farClipPlane);
                Terrain[] radialTerrains = Find<Terrain>(source)
                    .Select(terrain => scene.AddTerrain(terrain, terrain.transform.position, includeVegetation: true)).ToArray();
                OmniTerrainVegetationBinder.Result vegetation = OmniTerrainVegetationBinder.Apply(radialTerrains);
                if (vegetation.Bound == 0 || vegetation.Diagnostics.Count > 0)
                    throw new IOException("比較シーンに地形の植生を準備できません。\n" + string.Join("\n", vegetation.Diagnostics));
                foreach (Light light in Find<Light>(source))
                    scene.AddLight(light, light.transform.position, light.transform.rotation);
                paths.Add(scene.Save("Terrain_Vegetation", "Terrain and vegetation",
                    "Each column shows URP Terrain/Lit on the left and Terrain Lit Graph on the right. Both use the same TerrainData and vegetation layout.",
                    "各列の左は URP 標準 Terrain/Lit、右は Terrain Lit Graph。どちらも同じ TerrainData と植生配置です。",
                    "Grass on each terrain, left to right: mesh grass, camera-facing billboard grass, fixed-direction texture grass.\nThe CPU uses no wind.",
                    "各地形の左から、メッシュ草／ビルボード草（カメラ向き）／通常のテクスチャ草（向き固定）。\nCPU は風なし。"));
            }
        }

        private static string BuildWireframe(SceneAsset cameras, RenderPipelineAsset pipeline)
        {
            Scene source = EditorSceneManager.OpenScene($"{s_ModuleFolder}/12_SpatialMappingWireframe.unity", OpenSceneMode.Single);
            MeshRenderer cube = Find<RadialComparisonColumn>(source)
                .Single(column => column.Kind == RadialComparisonColumn.ColumnKind.Urp).GetComponent<MeshRenderer>();
            if (Omni.Converter.OmniStandardUrpSources.EnsureGenerated("Shaders/SpatialMappingWireframe.shader", out string reason) == null)
                throw new IOException("ワイヤーフレームの対数シェーダーを生成できません。 " + reason);
            string path = $"{s_PipelineFolder}/SpatialMappingWireframe.mat";
            Material wire = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (wire == null)
            {
                wire = new Material(cube.sharedMaterial);
                AssetDatabase.CreateAsset(wire, path);
            }
            else EditorUtility.CopySerialized(cube.sharedMaterial, wire);
            // 元の最大値では面全体に色が付くため、三角形の辺を判別できる太さにします。
            wire.SetFloat("_WireThickness", 740f);
            EditorUtility.SetDirty(wire);
            AssetDatabase.SaveAssetIfDirty(wire);

            var scene = new ExampleScene(cameras, pipeline, new Vector3(0, 0.65f, -4.2f),
                Quaternion.LookRotation(new Vector3(0, -0.65f, 4.2f)), 38f, 0.1f, 100f);
            scene.AddMesh(cube, Vector3.zero, Quaternion.Euler(12f, 25f, 0), cube.transform.lossyScale,
                new[] { wire });
            return scene.Save(WireframeExampleName, "Spatial Mapping Wireframe",
                "Compare the diagonal and outer edges of the cube.",
                "立方体の斜めの線と、外側の辺を見比べてください。",
                "Compare the line width and distance-based colours in all three columns.",
                "3列で線の太さと、距離に応じた色を見比べてください。");
        }

        private static string BuildDepthMarch(SceneAsset cameras, RenderPipelineAsset pipeline)
        {
            Scene source = EditorSceneManager.OpenScene($"{s_SourceFolder}/GraphSamples/DepthMarch.unity", OpenSceneMode.Single);
            var fixture = Find<GraphSampleFixture>(source).Single();
            Camera camera = fixture.FullscreenPass.Camera;
            Material material = FreezeDepthMarch(fixture.Source);
            var scene = new ExampleScene(cameras, pipeline, camera.transform.position, camera.transform.rotation,
                camera.fieldOfView, camera.nearClipPlane, camera.farClipPlane);
            // 元シーンの表示用に差し替わる材質を、新しいシーンに保存しないようにします。
            string materials = RenderingRegressionSceneBuilder.Generated + "/Materials/GraphSamples";
            Material floor = AssetDatabase.LoadAssetAtPath<Material>(materials + "/DepthMarch_Floor.mat");
            Material pillar = AssetDatabase.LoadAssetAtPath<Material>(materials + "/DepthMarch_Pillar.mat");
            if (floor == null || pillar == null) throw new IOException("Depth March のメッシュ用マテリアルがありません。");
            foreach (MeshRenderer mesh in Find<MeshRenderer>(source))
                scene.AddMesh(mesh, mesh.transform.position, mesh.transform.rotation, mesh.transform.lossyScale,
                    new[] { mesh.name == "Floor" ? floor : pillar });
            foreach (Light light in Find<Light>(source)) scene.AddLight(light, light.transform.position, light.transform.rotation);
            return scene.Save("GraphEffect_FullscreenDepth", "Fullscreen depth",
                "Look at where the pillars pass in front of and behind the sphere and ring.",
                "柱が球や輪の手前と奥に分かれる境目を見比べてください。",
                "The CPU evaluates the sphere and ring along each ray and compares their depth against the meshes.",
                "CPU は光線ごとに球と輪を描き、メッシュとの前後を判定。",
                requireDepthTexture: true, fullscreen: material, requireGpuImageParity: true, requireCpuImageParity: true);
        }

        private static Material FreezeDepthMarch(Material source)
        {
            string path = $"{s_PipelineFolder}/DepthMarchSnapshot.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(source);
                AssetDatabase.CreateAsset(material, path);
            }
            else EditorUtility.CopySerialized(source, material);
            Vector4 look = source.GetVector("_Look");
            look.x = 0; // 比較する3列でトーラスの時刻を揃えます。
            material.SetVector("_Look", look);
            EditorUtility.SetDirty(material);
            return material;
        }

        internal sealed class ExampleScene
        {
            private readonly Scene m_Output;
            private readonly Transform m_Standard;
            private readonly LogicalTransform m_Logarithmic;
            private readonly LogicalTransform m_Viewpoint;
            private readonly SceneAsset m_Cameras;
            private readonly RenderPipelineAsset m_Pipeline;
            private readonly float m_FieldOfView;
            private readonly float m_Near;
            private readonly float m_Far;
            private readonly List<Renderer> m_ReferenceOnly = new();
            private readonly List<OmniComparisonSample.BakedLightingPair> m_BakedLighting = new();
            private readonly List<ReflectionProbe> m_ReferenceProbes = new();
            private readonly Dictionary<Transform, (Transform Standard, LogicalTransform Logarithmic)> m_LogicalBranches = new();

            internal ExampleScene(SceneAsset cameras, RenderPipelineAsset pipeline,
                Vector3 position, Quaternion rotation, float fieldOfView, float near, float far,
                Vector3 framePosition = default, Vector3 logarithmicOffset = default)
            {
                Color ambient = RenderSettings.ambientLight;
                m_Cameras = cameras;
                m_Pipeline = pipeline;
                m_FieldOfView = fieldOfView;
                m_Near = near;
                m_Far = far;
                m_Output = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                SceneManager.SetActiveScene(m_Output);
                RenderSettings.skybox = null;
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = ambient;
                RenderSettings.reflectionIntensity = 0;

                m_Standard = new GameObject("Standard geometry",
                    typeof(RadialComparisonColumn)).transform;
                m_Standard.localPosition = framePosition;
                m_Standard.GetComponent<RadialComparisonColumn>().Configure(RadialComparisonColumn.ColumnKind.Urp);
                m_Logarithmic = CreateLogical(null, "Logarithmic geometry", framePosition + logarithmicOffset, Quaternion.identity, Vector3.one);
                m_Logarithmic.gameObject.AddComponent<RadialComparisonColumn>().Configure(RadialComparisonColumn.ColumnKind.RadialLog);
                var config = CreateLogical(null, "Comparison Sample", Vector3.zero, Quaternion.identity, Vector3.one);
                m_Viewpoint = CreateLogical(config.transform, "Initial Viewpoint", position - framePosition, rotation, Vector3.one);
            }

            internal void AddMesh(MeshRenderer source, Vector3 position, Quaternion rotation, Vector3 scale,
                Material[] materialOverride = null, bool preserveProbeUsage = false,
                Mesh meshOverride = null, bool bakeNearPatch = false)
            {
                Mesh mesh = meshOverride != null ? meshOverride : source.GetComponent<MeshFilter>().sharedMesh;
                Material[] materials = materialOverride ?? source.sharedMaterials;
                foreach (bool logarithmic in new[] { false, true })
                {
                    GameObject owner = MakeObject(logarithmic, source.name, position, rotation, scale);
                    var renderer = AddMeshComponents(owner, source, mesh, materials);
                    if (preserveProbeUsage) renderer.reflectionProbeUsage = source.reflectionProbeUsage;
                    if (logarithmic && bakeNearPatch)
                    {
                        var patch = owner.AddComponent<OmniNearPatch>();
                        if (!patch.IsBaked && !patch.Bake())
                            throw new IOException("近傍切り出し用のメッシュを用意できません。 " + mesh.name);
                    }
                }
            }

            internal void AddBakedMesh(MeshRenderer source, bool bakeIntoLightmap)
            {
                Transform pose = source.transform;
                Mesh mesh = source.GetComponent<MeshFilter>().sharedMesh;
                Material[] materials = source.sharedMaterials;
                var standard = AddReceiver(false);
                var logarithmic = AddReceiver(true);
                if (bakeIntoLightmap)
                    GameObjectUtility.SetStaticEditorFlags(standard.gameObject, StaticEditorFlags.ContributeGI);
                else
                    // 球は標準と同じ位置のライトプローブを読みます。アンカーは生成時に保存します。
                    logarithmic.probeAnchor = standard.transform;
                m_BakedLighting.Add(new OmniComparisonSample.BakedLightingPair(standard, logarithmic));

                MeshRenderer AddReceiver(bool useLogarithmic)
                {
                    GameObject owner = MakeObject(useLogarithmic, source.name, pose.position, pose.rotation, pose.lossyScale);
                    var renderer = AddMeshComponents(owner, source, mesh, materials);
                    renderer.lightProbeUsage = bakeIntoLightmap ? LightProbeUsage.Off : source.lightProbeUsage;
                    renderer.scaleInLightmap = source.scaleInLightmap;
                    return renderer;
                }
            }

            internal void AddLogicalMesh(MeshRenderer source, Transform sourceFrame, Material[] materials)
            {
                var (standard, logarithmic) = CopyLogicalBranch(source.transform, sourceFrame);
                Mesh mesh = source.GetComponent<MeshFilter>().sharedMesh;
                AddMeshComponents(standard.gameObject, source, mesh, materials);
                AddMeshComponents(logarithmic.gameObject, source, mesh, materials);
                if (source.TryGetComponent(out OmniNearPatch nearPatch))
                    EditorUtility.CopySerialized(nearPatch, logarithmic.gameObject.AddComponent<OmniNearPatch>());
            }

            private (Transform Standard, LogicalTransform Logarithmic) CopyLogicalBranch(Transform source, Transform sourceFrame)
            {
                if (source == sourceFrame) return (m_Standard, m_Logarithmic);
                if (m_LogicalBranches.TryGetValue(source, out var existing)) return existing;
                var (standardParent, logParent) = CopyLogicalBranch(source.parent, sourceFrame);
                var standard = new GameObject(source.name) { layer = BasicsComparisonSceneBuilder.StandardLayer };
                standard.transform.SetParent(standardParent, false);
                LogicalTransform logarithmic = D05.CreateLogical(logParent.transform, source.name);
                logarithmic.gameObject.layer = BasicsComparisonSceneBuilder.OmniLayer;
                if (!source.TryGetComponent(out LogicalTransform raw))
                    throw new IOException("Logical の元の座標を読み出せません: " + source.name);
                logarithmic.LocalPosition = raw.LocalPosition;
                logarithmic.LocalRotation = raw.LocalRotation;
                logarithmic.LocalScale = raw.LocalScale;
                logarithmic.SyncUnityTransform();
                if (!raw.LocalPosition.TryToFloat3(out var position) || !raw.LocalScale.TryToFloat3(out var scale) ||
                    !raw.LocalRotation.TryToFloat4(out float x, out float y, out float z, out float w))
                    throw new IOException("標準 Transform の範囲外です: " + source.name);
                standard.transform.SetLocalPositionAndRotation(position, new Quaternion(x, y, z, w));
                standard.transform.localScale = scale;
                m_LogicalBranches.Add(source, (standard.transform, logarithmic));
                return m_LogicalBranches[source];
            }

            private static MeshRenderer AddMeshComponents(GameObject owner, MeshRenderer source, Mesh mesh, Material[] materials)
            {
                owner.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer renderer = owner.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = materials;
                renderer.shadowCastingMode = source.shadowCastingMode;
                renderer.receiveShadows = source.receiveShadows;
                renderer.rendererPriority = source.rendererPriority;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                owner.AddComponent<Omni.BatchRendering.RadialSceneBatchRendererExclusion>();
                return renderer;
            }

            internal void AddLight(Light source, Vector3 position, Quaternion rotation)
            {
                foreach (bool logarithmic in new[] { false, true })
                {
                    GameObject owner = MakeObject(logarithmic, source.name, position, rotation, Vector3.one);
                    Light light = owner.AddComponent<Light>();
                    EditorUtility.CopySerialized(source, light);
                    light.cullingMask = 1 << owner.layer;
                }
            }

            internal void AddParticleSystem(ParticleSystem source, Vector3 origin)
            {
                var systems = new ParticleSystem[2];
                for (int index = 0; index < systems.Length; index++)
                {
                    bool logarithmic = index != 0;
                    GameObject owner = MakeObject(logarithmic, source.name, source.transform.position - origin,
                        source.transform.rotation, source.transform.lossyScale);
                    ParticleSystem system = owner.AddComponent<ParticleSystem>();
                    EditorUtility.CopySerialized(source, system);
                    var main = system.main;
                    main.playOnAwake = false;
                    main.simulationSpace = ParticleSystemSimulationSpace.Local;
                    ParticleSystemRenderer renderer = owner.GetComponent<ParticleSystemRenderer>();
                    EditorUtility.CopySerialized(source.GetComponent<ParticleSystemRenderer>(), renderer);
                    systems[index] = system;
                }
                new GameObject("Initial particle state").AddComponent<OmniParticleComparisonSnapshot>().Configure(systems);

                ParticleSystem standard = systems[0];
                OmniParticleComparisonSnapshot.SetInitialState(standard);
                var particles = new ParticleSystem.Particle[standard.particleCount];
                int count = standard.GetParticles(particles);
                Material[] materials = standard.GetComponent<ParticleSystemRenderer>().sharedMaterials;
                Mesh quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
                for (int index = 0; index < count; index++)
                {
                    ParticleSystem.Particle particle = particles[index];
                    Vector3 position = standard.transform.TransformPoint(particle.position);
                    float size = particle.GetCurrentSize(standard);
                    AddReferenceMesh($"Particle {index} (CPU)", quad, materials, position,
                        m_Viewpoint.transform.rotation, new Vector3(size, size, 1));
                }
            }

            internal Terrain AddTerrain(Terrain source, Vector3 position, bool includeVegetation = false)
            {
                Terrain logarithmicTerrain = null;
                foreach (bool logarithmic in new[] { false, true })
                {
                    GameObject owner = MakeObject(logarithmic, source.name, position, Quaternion.identity, Vector3.one);
                    Terrain terrain = owner.AddComponent<Terrain>();
                    EditorUtility.CopySerialized(source, terrain);
                    terrain.allowAutoConnect = false;
                    terrain.groupingID = logarithmic ? 31 : 30;
                    if (logarithmic) logarithmicTerrain = terrain;
                }
                Mesh mesh = TerrainMesh(source.terrainData);
                Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
                Material material = D05.SaveMaterial(s_PipelineFolder, "TerrainReference", shader,
                    new Color(0.55f, 0.57f, 0.62f), null, Vector2.one);
                MeshRenderer reference = AddReferenceMesh(source.name + " (CPU)", mesh, new[] { material }, position,
                    Quaternion.identity, Vector3.one);
                reference.gameObject.AddComponent<OmniReferenceTerrainSurface>().Configure(logarithmicTerrain);
                if (includeVegetation)
                {
                    AddTerrainTreeReferences(source.terrainData, position);
                    AddTerrainDetailReferences(source, position);
                }
                return logarithmicTerrain;
            }

            private void AddTerrainTreeReferences(TerrainData terrain, Vector3 terrainPosition)
            {
                TreePrototype[] prototypes = terrain.treePrototypes;
                for (int index = 0; index < terrain.treeInstanceCount; index++)
                {
                    TreeInstance tree = terrain.GetTreeInstance(index);
                    GameObject prefab = prototypes[tree.prototypeIndex].prefab;
                    // この検証シーンの木は、単一のメッシュを持つルートの LOD 0 を使います。
                    if (prefab == null || !prefab.TryGetComponent(out MeshFilter filter) ||
                        !prefab.TryGetComponent(out MeshRenderer renderer) || filter.sharedMesh == null)
                        throw new InvalidDataException($"CPU 用の木のメッシュを取得できません。{terrain.name} の木 {index}");
                    Vector3 position = terrainPosition + Vector3.Scale(tree.position, terrain.size);
                    Quaternion rotation = Quaternion.Euler(0, tree.rotation * Mathf.Rad2Deg, 0);
                    Vector3 scale = new Vector3(tree.widthScale, tree.heightScale, tree.widthScale);
                    AddReferenceMesh($"Terrain Tree {index} (CPU)", filter.sharedMesh, renderer.sharedMaterials,
                        position, rotation, scale);
                }
            }

            private void AddTerrainDetailReferences(Terrain source, Vector3 terrainPosition)
            {
                TerrainData terrain = source.terrainData;
                DetailPrototype[] prototypes = terrain.detailPrototypes;
                string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(terrain));
                for (int index = 0; index < prototypes.Length; index++)
                {
                    DetailPrototype prototype = prototypes[index];
                    var details = new List<DetailInstanceTransform>();
                    for (int z = 0; z < terrain.detailPatchCount; z++)
                    for (int x = 0; x < terrain.detailPatchCount; x++)
                        details.AddRange(terrain.ComputeDetailInstanceTransforms(x, z, index, source.detailObjectDensity, out _));
                    if (details.Count == 0) continue;
                    string density = source.detailObjectDensity.ToString("R", CultureInfo.InvariantCulture);
                    string path = $"{s_PipelineFolder}/TerrainDetailReference_{guid}_{index}_{density}.asset";
                    Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                    bool create = mesh == null;
                    if (create) mesh = new Mesh { name = terrain.name + " CPU detail", indexFormat = IndexFormat.UInt32 };
                    else mesh.Clear();
                    Material[] materials;
                    if (prototype.usePrototypeMesh)
                    {
                        GameObject prefab = prototype.prototype;
                        if (prefab == null || !prefab.TryGetComponent(out MeshFilter filter) ||
                            !prefab.TryGetComponent(out MeshRenderer renderer) || filter.sharedMesh == null ||
                            filter.sharedMesh.subMeshCount != 1)
                            throw new InvalidDataException($"CPU 用の草のメッシュを取得できません。{terrain.name} の Detail {index}");
                        mesh.CombineMeshes(details.Select(detail => new CombineInstance
                        {
                            mesh = filter.sharedMesh,
                            transform = Matrix4x4.TRS(new Vector3(detail.posX, detail.posY, detail.posZ),
                                Quaternion.Euler(0, detail.rotationY * Mathf.Rad2Deg, 0),
                                new Vector3(detail.scaleXZ, detail.scaleY, detail.scaleXZ)),
                        }).ToArray(), true);
                        materials = renderer.sharedMaterials;
                    }
                    else
                    {
                        bool billboard = prototype.renderMode == DetailRenderMode.GrassBillboard;
                        BuildReferenceGrassMesh(mesh, terrain, prototype, details, billboard, m_Viewpoint.transform.right);
                        Material grass = D05.SaveMaterial(s_PipelineFolder, $"TerrainDetailReference_{guid}_{index}",
                            Shader.Find("Universal Render Pipeline/Simple Lit"), Color.white, prototype.prototypeTexture, Vector2.one);
                        grass.SetOverrideTag(OmniReferenceScene.VertexColorTag, "True");
                        grass.SetFloat("_AlphaClip", 1f);
                        grass.SetFloat("_Cutoff", 0.5f);
                        grass.EnableKeyword("_ALPHATEST_ON");
                        materials = new[] { grass };
                    }
                    if (create) AssetDatabase.CreateAsset(mesh, path);
                    else EditorUtility.SetDirty(mesh);
                    MeshRenderer reference = AddReferenceMesh($"Terrain Detail {index} (CPU)", mesh, materials, terrainPosition,
                        Quaternion.identity, Vector3.one);
                    if (!prototype.usePrototypeMesh)
                        reference.shadowCastingMode = ShadowCastingMode.Off;
                }
            }

            private static void BuildReferenceGrassMesh(Mesh mesh, TerrainData terrain, DetailPrototype prototype, List<DetailInstanceTransform> blades,
                bool billboard, Vector3 cameraRight)
            {
                var vertices = new List<Vector3>();
                var normals = new List<Vector3>();
                var colors = new List<Color>();
                var uv = new List<Vector2>();
                var triangles = new List<int>();
                foreach (DetailInstanceTransform blade in blades)
                {
                    Vector3 center = new Vector3(blade.posX, blade.posY, blade.posZ);
                    Vector3 normal = terrain.GetInterpolatedNormal(center.x / terrain.size.x, center.z / terrain.size.z);
                    float healthyRatio = prototype.minWidth < prototype.maxWidth
                        ? Mathf.InverseLerp(prototype.minWidth, prototype.maxWidth, blade.scaleXZ)
                        : prototype.minHeight < prototype.maxHeight
                            ? Mathf.InverseLerp(prototype.minHeight, prototype.maxHeight, blade.scaleY)
                            : Mathf.PerlinNoise(blade.posX * prototype.noiseSpread, blade.posZ * prototype.noiseSpread);
                    Color tint = Color.Lerp(prototype.dryColor, prototype.healthyColor, healthyRatio);
                    Vector3 up = Vector3.up * blade.scaleY;
                    Quaternion rotation = Quaternion.Euler(0, blade.rotationY * Mathf.Rad2Deg, 0);
                    Vector3 right = billboard ? cameraRight : rotation * Vector3.right;
                    AddBlade(center, up, right * (0.5f * blade.scaleXZ), normal, tint);
                    if (!billboard) AddBlade(center, up, rotation * Vector3.forward * (0.5f * blade.scaleXZ), normal, tint);
                }
                mesh.SetVertices(vertices);
                mesh.SetNormals(normals);
                mesh.SetColors(colors);
                mesh.SetUVs(0, uv);
                mesh.SetTriangles(triangles, 0);

                void AddBlade(Vector3 center, Vector3 up, Vector3 halfSide, Vector3 normal, Color tint)
                {
                    int start = vertices.Count;
                    vertices.Add(center - halfSide);
                    vertices.Add(center + halfSide);
                    vertices.Add(center - halfSide + up);
                    vertices.Add(center + halfSide + up);
                    for (int vertex = 0; vertex < 4; vertex++)
                    {
                        normals.Add(normal);
                        // 風を止めた標準描画で測定した、根元から先端への色の勾配。
                        colors.Add(vertex < 2 ? tint * 0.622f : tint);
                    }
                    uv.Add(Vector2.zero);
                    uv.Add(Vector2.right);
                    uv.Add(Vector2.up);
                    uv.Add(Vector2.one);
                    triangles.Add(start);
                    triangles.Add(start + 2);
                    triangles.Add(start + 1);
                    triangles.Add(start + 1);
                    triangles.Add(start + 2);
                    triangles.Add(start + 3);
                }
            }

            internal void AddReferenceProbe(ReflectionProbe probe) => m_ReferenceProbes.Add(probe);

            internal MeshRenderer AddReferenceMesh(string name, Mesh mesh, Material[] materials, Vector3 position,
                Quaternion rotation, Vector3 scale)
            {
                GameObject owner = MakeObject(true, name, position, rotation, scale);
                owner.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = owner.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = materials;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                owner.AddComponent<Omni.BatchRendering.RadialSceneBatchRendererExclusion>();
                m_ReferenceOnly.Add(renderer);
                return renderer;
            }

            private static Mesh TerrainMesh(TerrainData terrain)
            {
                string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(terrain));
                string path = $"{s_PipelineFolder}/TerrainReference_{guid}.asset";
                int width = terrain.heightmapResolution;
                float[,] heights = terrain.GetHeights(0, 0, width, width);
                bool[,] visible = terrain.GetHoles(0, 0, width - 1, width - 1);
                Vector3 step = terrain.heightmapScale;
                var vertices = new Vector3[width * width];
                var triangles = new List<int>(6 * (width - 1) * (width - 1));
                for (int z = 0; z < width; z++)
                for (int x = 0; x < width; x++)
                {
                    int index = z * width + x;
                    vertices[index] = new Vector3(x * step.x, heights[z, x] * step.y, z * step.z);
                    if (x == width - 1 || z == width - 1 || !visible[z, x]) continue;
                    triangles.Add(index);
                    triangles.Add(index + width);
                    triangles.Add(index + 1);
                    triangles.Add(index + 1);
                    triangles.Add(index + width);
                    triangles.Add(index + width + 1);
                }
                Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                bool create = mesh == null;
                if (create) mesh = new Mesh { name = terrain.name + " heightfield" };
                else mesh.Clear();
                mesh.indexFormat = vertices.Length > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
                mesh.vertices = vertices;
                mesh.SetTriangles(triangles, 0);
                mesh.RecalculateNormals();
                if (create) AssetDatabase.CreateAsset(mesh, path);
                else EditorUtility.SetDirty(mesh);
                return mesh;
            }

            internal string Save(string name, string title, string guideEnglish, string guideJapanese,
                string detailEnglish, string detailJapanese, bool renderShadows = true,
                bool usePostProcessing = false, bool requireDepthTexture = false, Material referenceMaterial = null,
                Material fullscreen = null, (L.ScalarField Near, L.ScalarField Far)? radialRange = null,
                bool referenceProjectDecalColor = false, string destinationFolder = null, bool requireGpuImageParity = false,
                bool requireCpuImageParity = false, bool referenceUsesPostProcessing = false, string titleJapanese = null)
            {
                var sample = m_Viewpoint.transform.parent.gameObject.AddComponent<OmniComparisonSample>();
                sample.Configure(m_Standard, m_Logarithmic.transform, m_Viewpoint,
                    new[] { new OmniComparisonSample.SharedScene(m_Cameras) },
                    title, titleJapanese ?? title, guideEnglish, guideJapanese, detailEnglish, detailJapanese);
                sample.ConfigureRendering(m_FieldOfView,
                    L.ScalarField.FromString(m_Near.ToString("R", CultureInfo.InvariantCulture)),
                    L.ScalarField.FromString(m_Far.ToString("R", CultureInfo.InvariantCulture)), m_Pipeline, renderShadows);
                if (radialRange is { } range) sample.ConfigureRadialRange(range.Near, range.Far);
                if (m_ReferenceOnly.Count > 0) sample.ConfigureReferenceGeometry(m_ReferenceOnly.ToArray());
                if (usePostProcessing || requireDepthTexture || referenceUsesPostProcessing)
                    sample.ConfigureCameraEffects(usePostProcessing, requireDepthTexture, referenceUsesPostProcessing);
                if (referenceMaterial != null) sample.ConfigureReferenceMaterial(referenceMaterial);
                if (referenceProjectDecalColor) sample.ConfigureReferenceDecalColor();
                if (requireGpuImageParity) sample.RequireMatchingGpuImages();
                if (requireCpuImageParity) sample.RequireMatchingCpuImage();
                if (m_BakedLighting.Count > 0) sample.ConfigureBakedLighting(m_BakedLighting.ToArray());
                if (m_ReferenceProbes.Count > 0) sample.ConfigureReferenceProbes(m_ReferenceProbes.ToArray());
                if (fullscreen != null)
                {
                    var pass = sample.gameObject.AddComponent<GraphSampleFullscreenPass>();
                    pass.ComparisonCamerasOnly = true;
                    pass.Material = fullscreen;
                }
                string path = $"{destinationFolder ?? s_Examples}/{name}.unity";
                string guid = AssetDatabase.AssetPathToGUID(path);
                if (!EditorSceneManager.SaveScene(m_Output, path) ||
                    (!string.IsNullOrEmpty(guid) && guid != AssetDatabase.AssetPathToGUID(path)))
                    throw new IOException("シーンを同じ GUID で保存できませんでした: " + path);
                return path;
            }

            internal GameObject MakeObject(bool logarithmic, string name, Vector3 position, Quaternion rotation, Vector3 scale)
            {
                if (logarithmic)
                {
                    var logical = CreateLogical(m_Logarithmic.transform, name, position, rotation, scale);
                    logical.gameObject.layer = BasicsComparisonSceneBuilder.OmniLayer;
                    return logical.gameObject;
                }
                var owner = new GameObject(name) { layer = BasicsComparisonSceneBuilder.StandardLayer };
                owner.transform.SetParent(m_Standard, false);
                owner.transform.SetLocalPositionAndRotation(position, rotation);
                owner.transform.localScale = scale;
                return owner;
            }

            private static LogicalTransform CreateLogical(Transform parent, string name, Vector3 position, Quaternion rotation, Vector3 scale)
            {
                LogicalTransform logical = D05.CreateLogical(parent, name);
                if (!L.Vector3.TryFromFloat3(position, out L.Vector3 logicalPosition) ||
                    !L.Vector3.TryFromFloat3(scale, out L.Vector3 logicalScale) ||
                    !L.Quaternion.TryFromFloat4(rotation.x, rotation.y, rotation.z, rotation.w, out L.Quaternion logicalRotation))
                    throw new ArgumentException("比較シーン用の Logical 座標に変換できません: " + name);
                logical.LocalPosition = logicalPosition;
                logical.LocalRotation = logicalRotation;
                logical.LocalScale = logicalScale;
                logical.SyncUnityTransform();
                return logical;
            }
        }
    }
}
