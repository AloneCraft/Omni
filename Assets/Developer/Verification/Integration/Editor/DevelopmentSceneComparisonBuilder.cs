using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Omni.Converter;
using Omni.Verification.Reference;
using Omni.Verification.Vfx;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.VFX;
using Fixture = Omni.Verification.Editor.ShaderComparisonExampleBuilder;

namespace Omni.Verification.Editor
{
    /// <summary>開発用シーンの元の砂塵を、共通の3列で比較できるようにします。</summary>
    public static class DevelopmentSceneComparisonBuilder
    {
        private const string TerrainSandEffect = "VFXG_Terrain_Sand";
        private const string TerrainSandGraph = "Assets/Scenes/Oasis/VFX/VFXGraph/VFXG_TerrainSand.vfx";
        private const string TerrainSandSupport = "Assets/Developer/Verification/Integration/Generated/TerrainSand";
        private const string TerrainSandComparisonGraph = TerrainSandSupport + "/TerrainSandComparison.vfx";
        private const string SmokeShaderGraph = "Assets/Scenes/Oasis/VFX/Shaders/SG_VFX_Smoke.shadergraph";
        private const string ComparisonSmokeShaderGraph = TerrainSandSupport + "/TerrainSandComparisonSmoke.shadergraph";
        private const string ComparisonParticles = TerrainSandSupport + "/TerrainSandParticles.json";
        private const int ComparisonSteps = 120;
        private const float ComparisonStepSeconds = 1f / 60f;
        // 砂塵 Graph のプリウォーム1秒と、60 Hz の比較ステップを加えた時刻です。
        private const float ComparisonTimeSeconds = 1f + ComparisonSteps * ComparisonStepSeconds;
        private const string ReadbackBuffer = "OmniSandParticleReadback";
        private const int ReadbackCapacityPerSystem = 2048;
        private const int ReadbackVectorsPerParticle = 3;
        private static readonly string[] s_SandSystems = { "GroupedSpawn", "SparseSpawn" };

        /// <summary>地面の有無を切り替えた砂塵の2シーンを生成します。</summary>
        public static string BuildTerrainSand()
        {
            SceneSetup[] previous = DistanceComparisonSceneBuilder.RequireCleanEditMode();
            var cameras = AssetDatabase.LoadAssetAtPath<SceneAsset>(OmniComparisonSceneLoader.SharedCameraPath);
            if (cameras == null) throw new IOException("3Cameras.unity が見つかりません。");

            string destination = OmniComparisonSceneLoader.DevelopmentExamplesDirectory;
            string generated = RenderingRegressionSceneBuilder.Generated + "/BasicExamples";
            LongTriangleDepthVerificationSceneBuilder.EnsureFolder(destination);
            LongTriangleDepthVerificationSceneBuilder.EnsureFolder(generated);
            LongTriangleDepthVerificationSceneBuilder.EnsureFolder(TerrainSandSupport);
            WriteComparisonSmokeShaderGraph();
            VfxGraphAuthoring.CopyWithAutomaticBounds(
                AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(TerrainSandGraph),
                TerrainSandComparisonGraph, LoadShaderGraphVfxAsset(SmokeShaderGraph),
                LoadShaderGraphVfxAsset(ComparisonSmokeShaderGraph), "GroupedSpawn", "SparseSpawn");
            var pipeline = DistanceComparisonSceneBuilder.CreateComparisonPipeline(
                generated, "BasicExamples", RenderingMode.ForwardPlus);
            try
            {
                string withGround = BuildTerrainSandScene(cameras, pipeline, destination, withGround: true);
                string withoutGround = BuildTerrainSandScene(cameras, pipeline, destination, withGround: false);
                return string.Join("\n", withGround, withoutGround);
            }
            finally
            {
                EditorSceneManager.RestoreSceneManagerSetup(previous);
            }
        }

        /// <summary>砂塵の固定時刻で、描画前の粒子の位置・速度・年齢を読み取ります。</summary>
        public static IEnumerator CaptureTerrainSandParticles(Action<string> done)
        {
            Scene scene = SceneManager.GetActiveScene();
            if (!Application.isPlaying || scene.name is not (VerificationMigrationExampleBuilder.TerrainSandWithGround
                or VerificationMigrationExampleBuilder.TerrainSandWithoutGround))
                throw new InvalidOperationException("Play Mode で砂塵の比較シーンを開いてください。");
            VisualEffect source = Fixture.Find<VisualEffect>(scene).Single(effect =>
                effect.gameObject.layer == BasicsComparisonSceneBuilder.StandardLayer && effect.name == TerrainSandEffect);
            string path = TerrainSandSupport + "/TerrainSandReadback-" + Guid.NewGuid().ToString("N") + ".vfx";
            int slots = s_SandSystems.Length * ReadbackCapacityPerSystem * ReadbackVectorsPerParticle;
            using var buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, slots, sizeof(float) * 4);
            buffer.SetData(new Vector4[slots]);
            GameObject owner = null;
            try
            {
                var graph = VfxGraphAuthoring.CopyWithAutomaticBounds(
                    source.visualEffectAsset, path, null, null, AddParticleReadback, s_SandSystems);
                VfxGraphAuthoring.RequireExposedProperties(graph, (ReadbackBuffer, typeof(GraphicsBuffer)));
                owner = new GameObject("Terrain sand particle readback") { hideFlags = HideFlags.HideAndDontSave,
                    layer = source.gameObject.layer };
                Transform pose = source.transform;
                owner.transform.SetPositionAndRotation(pose.position, pose.rotation);
                owner.transform.localScale = pose.lossyScale;
                var effect = owner.AddComponent<VisualEffect>();
                EditorUtility.CopySerialized(source, effect);
                using (var serialized = new SerializedObject(effect))
                {
                    serialized.FindProperty("m_Asset").objectReferenceValue = graph;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                owner.GetComponent<Renderer>().forceRenderingOff = true;
                effect.SetGraphicsBuffer(ReadbackBuffer, buffer);
                effect.resetSeedOnPlay = false;
                effect.startSeed = source.startSeed;
                effect.Reinit();
                effect.pause = true;
                effect.Simulate(ComparisonStepSeconds, ComparisonSteps);
                for (int frame = 0; effect.aliveParticleCount == 0 && frame < 16; frame++) yield return null;

                AsyncGPUReadbackRequest request = AsyncGPUReadback.Request(buffer);
                while (!request.done) yield return null;
                if (request.hasError) throw new InvalidOperationException("砂塵の粒子バッファを読めませんでした。");
                var raw = request.GetData<Vector4>();
                var samples = new List<object>();
                var counts = new int[s_SandSystems.Length];
                for (int i = 0; i < raw.Length; i += ReadbackVectorsPerParticle)
                {
                    Vector4 position = raw[i];
                    Vector4 velocity = raw[i + 1];
                    if (velocity.w <= 0) continue;
                    Vector4 state = raw[i + 2];
                    // Custom Block の直後に VFX が同じ deltaTime で位置積分と Age を適用します。
                    var finalPosition = new Vector3(position.x, position.y, position.z) +
                        new Vector3(velocity.x, velocity.y, velocity.z) * state.y;
                    int particle = i / ReadbackVectorsPerParticle;
                    int system = particle / ReadbackCapacityPerSystem;
                    counts[system]++;
                    samples.Add(new { system = s_SandSystems[system], id = particle % ReadbackCapacityPerSystem,
                        position = new[] { finalPosition.x, finalPosition.y, finalPosition.z },
                        age = position.w + state.y,
                        velocity = new[] { velocity.x, velocity.y, velocity.z }, lifetime = velocity.w,
                        systemSeed = unchecked((uint)BitConverter.SingleToInt32Bits(state.x)) });
                }
                string folder = Path.GetFullPath(Path.Combine("TestResults", "TerrainSandCpuAttribution", Guid.NewGuid().ToString("N")));
                Directory.CreateDirectory(folder);
                string output = Path.Combine(folder, "particles.json");
                var systems = s_SandSystems.Select((system, i) => new { system, count = counts[i],
                    sourceCount = source.GetParticleSystemInfo(system).aliveCount,
                    observedCount = effect.GetParticleSystemInfo(system).aliveCount }).ToArray();
                File.WriteAllText(output, JsonConvert.SerializeObject(new
                {
                    scene = scene.path, comparisonTimeSeconds = ComparisonTimeSeconds, systems, samples,
                }, Formatting.Indented));
                if (systems.Any(system => system.count == 0 || system.count != system.sourceCount ||
                    system.count != system.observedCount))
                    throw new InvalidOperationException("粒子数が元の比較と一致しません。 " + output);
                done(output);
            }
            finally
            {
                if (owner != null) UnityEngine.Object.DestroyImmediate(owner);
                if (AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(path) != null)
                    AssetDatabase.DeleteAsset(path);
            }
        }

        private static void AddParticleReadback(VfxGraphBuilder builder)
        {
            object buffer = builder.Parameter(typeof(GraphicsBuffer), ReadbackBuffer, null, Vector2.zero);
            object builtIn = builder.Operator("VFXDynamicBuiltInParameter", new Vector2(-220, 0));
            builder.Set(builtIn, "m_BuiltInParameters", "VfxDeltaTime, SystemSeed");
            for (int i = 0; i < s_SandSystems.Length; i++)
            {
                string code = $@"void CaptureSandAttributes(in VFXAttributes attributes, RWStructuredBuffer<float4> buffer,
    float deltaTime, uint systemSeed)
{{
    if (attributes.particleId < {ReadbackCapacityPerSystem}u)
    {{
        uint index = {ReadbackVectorsPerParticle}u * ({i * ReadbackCapacityPerSystem}u + attributes.particleId);
        buffer[index] = float4(attributes.position, attributes.age);
        buffer[index + 1u] = float4(attributes.velocity, attributes.alive ? attributes.lifetime : 0.0);
        buffer[index + 2u] = float4(asfloat(systemSeed), deltaTime, 0.0, 0.0);
    }}
}}";
                object block = builder.CustomHlslBlock(builder.ParticleUpdate(s_SandSystems[i]), code);
                builder.Connect(buffer, builder.Slot(block, "_buffer"));
                builder.LinkSlots(builder.Output(builtIn, 0), builder.Slot(block, "_deltaTime"));
                builder.LinkSlots(builder.Output(builtIn, 1), builder.Slot(block, "_systemSeed"));
            }
        }

        private static UnityEngine.Object LoadShaderGraphVfxAsset(string path)
            => AssetDatabase.LoadAllAssetsAtPath(path).SingleOrDefault(asset => asset != null &&
                asset.GetType().Name == "ShaderGraphVfxAsset") ??
                throw new IOException("VFX 用 Shader Graph が見つかりません。 " + path);

        private static void WriteComparisonSmokeShaderGraph()
        {
            // 比較用の複製で Time の出力0だけを定数にします。ノードと出力 slot の ID は接続を維持します。
            using var input = File.OpenText(SmokeShaderGraph);
            using var reader = new JsonTextReader(input) { SupportMultipleContent = true };
            var objects = new List<JObject>();
            while (reader.Read()) objects.Add(JObject.Load(reader));
            var byId = objects.ToDictionary(obj => obj.Value<string>("m_ObjectId"), StringComparer.Ordinal);
            var timeNodes = objects.Where(obj => obj.Value<string>("m_Type") == "UnityEditor.ShaderGraph.TimeNode").ToArray();
            if (timeNodes.Length == 0) throw new InvalidOperationException("砂塵の Shader Graph に Time ノードがありません。");
            foreach (JObject node in timeNodes)
            {
                string id = node.Value<string>("m_ObjectId");
                var outputs = objects[0]["m_Edges"].Select(edge => edge["m_OutputSlot"])
                    .Where(slot => (string)slot["m_Node"]["m_Id"] == id).ToArray();
                if (outputs.Any(slot => (int)slot["m_SlotId"] != 0))
                    throw new InvalidOperationException("砂塵の Shader Graph は時刻以外の Time 出力も使用しています。 " + id);

                var slots = (JArray)node["m_Slots"];
                JObject output = byId[(string)slots[0]["m_Id"]];
                JObject inputSlot = byId[(string)slots[1]["m_Id"]];
                if (output.Value<int>("m_Id") != 0 || inputSlot.Value<int>("m_Id") != 1)
                    throw new InvalidOperationException("砂塵の Time ノードの slot 構成が変わりました。 " + id);
                output["m_DisplayName"] = output["m_ShaderOutputName"] = "Out";
                inputSlot["m_DisplayName"] = inputSlot["m_ShaderOutputName"] = "X";
                inputSlot["m_SlotType"] = 0;
                inputSlot["m_Value"] = inputSlot["m_DefaultValue"] = ComparisonTimeSeconds;
                foreach (JToken slot in slots.Skip(2).ToArray())
                {
                    objects.Remove(byId[(string)slot["m_Id"]]);
                    slot.Remove();
                }
                node["m_Type"] = "UnityEditor.ShaderGraph.Vector1Node";
                node["m_Name"] = "Float";
                node["m_Value"] = ComparisonTimeSeconds;
            }
            objects[0]["m_Path"] = "Omni Verification";
            string text = string.Join("\n\n", objects.Select(obj => obj.ToString(Formatting.Indented))) + "\n";
            if (File.Exists(ComparisonSmokeShaderGraph) && File.ReadAllText(ComparisonSmokeShaderGraph) == text) return;
            File.WriteAllText(ComparisonSmokeShaderGraph, text);
            AssetDatabase.ImportAsset(ComparisonSmokeShaderGraph, ImportAssetOptions.ForceSynchronousImport);
        }

        private static string BuildTerrainSandScene(SceneAsset cameras, UniversalRenderPipelineAsset pipeline,
            string destination, bool withGround)
        {
            string sourceName = withGround ? "TerrainSandOnly_Ground" : "TerrainSandOnly_NoGround";
            Scene source = EditorSceneManager.OpenScene($"{TerrainSandOnlySceneBuilder.SceneFolder}/{sourceName}.unity", OpenSceneMode.Single);
            var camera = Fixture.Find<Camera>(source).Single();
            var effect = Fixture.Find<VisualEffect>(source).Single(item => item.name == TerrainSandEffect);
            if (effect.visualEffectAsset == null)
                throw new InvalidOperationException("砂塵の VFX Graph が見つかりません。 " + source.path);
            MeshRenderer[] meshes = Fixture.Find<MeshRenderer>(source).ToArray();
            if (withGround ? meshes.Length != 1 || meshes[0].name != "Ground" : meshes.Length != 0)
                throw new InvalidOperationException("元のシーンにある地面の構成が想定と異なります。 " + source.path);

            var scene = new Fixture.ExampleScene(cameras, pipeline, camera.transform.position,
                camera.transform.rotation, camera.fieldOfView, camera.nearClipPlane, camera.farClipPlane);
            foreach (MeshRenderer mesh in meshes)
                scene.AddMesh(mesh, mesh.transform.position, mesh.transform.rotation, mesh.transform.lossyScale);
            foreach (Light light in Fixture.Find<Light>(source))
                scene.AddLight(light, light.transform.position, light.transform.rotation);

            var graph = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(TerrainSandComparisonGraph);
            if (graph == null) throw new IOException("比較用の砂塵 Graph が見つかりません。 " + TerrainSandComparisonGraph);
            var standard = CopySandEffect(scene, effect, graph, logarithmic: false);
            var logarithmic = CopySandEffect(scene, effect, graph, logarithmic: true);
            var snapshot = AssetDatabase.LoadAssetAtPath<TextAsset>(ComparisonParticles);
            if (snapshot == null) throw new IOException("砂塵の固定粒子データが見つかりません。 " + ComparisonParticles);
            var noise = AssetDatabase.LoadAssetAtPath<Texture2D>("Packages/com.unity.visualeffectgraph/Textures/Noise.tga");
            var terrainColor = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Scenes/Oasis/VFX/TXT/TX_Oasis_Color3.exr");
            if (noise == null || terrainColor == null) throw new IOException("砂塵の Shader Graph のテクスチャが見つかりません。");
            logarithmic.gameObject.AddComponent<OmniReferenceTerrainSand>().Configure(snapshot, noise, terrainColor,
                effect.GetFloat("Alpha"), effect.GetVector4("SandColor"));
            new GameObject("Initial VFX state").AddComponent<VfxComparisonInitialState>()
                .Configure(new[] { standard, logarithmic }, fixedComparisonSteps: ComparisonSteps);

            return scene.Save(withGround ? VerificationMigrationExampleBuilder.TerrainSandWithGround
                    : VerificationMigrationExampleBuilder.TerrainSandWithoutGround,
                withGround ? "砂塵と地面の境界" : "地面なしの砂塵",
                withGround ? "Compare the density of the dust where it meets the ground."
                    : "Compare the dust density against the background.",
                withGround ? "地面に重なる砂塵の濃さを見比べてください。"
                    : "背景を通して砂塵の濃さを見比べてください。",
                "The CPU projects the same particles and tests depth. Its dust pattern and color are approximate.",
                "CPU は同じ粒子の投影と深度を計算します。砂塵の模様と色は近似です。",
                requireDepthTexture: true, destinationFolder: destination);
        }

        private static VisualEffect CopySandEffect(Fixture.ExampleScene scene, VisualEffect original,
            VisualEffectAsset graph, bool logarithmic)
        {
            Transform pose = original.transform;
            GameObject owner = scene.MakeObject(logarithmic, original.name, pose.position, pose.rotation, pose.lossyScale);
            // 元シーンの風向きバインダーは対象未指定のため、VFX に保存済みの風向きと材質設定を使います。
            var copy = owner.AddComponent<VisualEffect>();
            EditorUtility.CopySerialized(original, copy);
            using (var serialized = new SerializedObject(copy))
            {
                serialized.FindProperty("m_Asset").objectReferenceValue = graph;
                // Unity の同一バッチでは片方のカメラで出力が省かれるため、列ごとに描画します。
                serialized.FindProperty("m_AllowInstancing").boolValue = false;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            if (owner.TryGetComponent(out Renderer renderer) && original.TryGetComponent(out Renderer source))
            {
                renderer.shadowCastingMode = source.shadowCastingMode;
                renderer.receiveShadows = source.receiveShadows;
            }
            return copy;
        }
    }
}
