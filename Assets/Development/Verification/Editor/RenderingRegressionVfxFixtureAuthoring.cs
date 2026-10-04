using System;
using System.Collections.Generic;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 回帰用VFX fixture（<c>Generated/VFX/*.vfx</c>）を、VFX Graph packageが標準で持つContext・Block・Operatorと、
    /// URPが提供する出力（URP Lit Mesh、URP Lit Strip、URP Decal）だけで組み立てます（開発環境専用）。
    /// packageのTemplateや<c>Samples~</c>は複製しません。テクスチャ・Mesh・ShaderGraphはpackage本体の既定資源を
    /// GUIDで参照します。組み立ては製品の<see cref="VfxGraphAuthoring"/>と<see cref="VfxGraphBuilder"/>を使います
    /// （型や設定名が変わったら例外で止めます）。
    /// 既存の<c>.vfx</c>は<c>.meta</c>（GUID）を保ったまま上書きし、SceneとProfileの参照を変えません。
    /// 生成物はコミットし、購入者の環境ではこの工程を実行しません。作り方を変えたら
    /// <see cref="RenderingRegressionSceneBuilder.VfxFixtureAuthoringVersion"/>を上げます。
    /// </summary>
    public static class RenderingRegressionVfxFixtureAuthoring
    {
        // VFX-011のPerformance行列の最大件数（100,000）を受けられる容量です。
        private const uint Capacity = 100000;
        // Stripは粒子を結んで描くため、ParticleCount 1件あたりこの数の粒子で1本を作ります。
        private const uint StripParticlesPerCount = 16;
        private const uint StripParticleCapacity = 1024;

        [MenuItem("Window/Omni Development/Verification/Author Rendering Regression VFX Fixtures")]
        private static void AuthorMenu() => Debug.Log(AuthorAll());

        /// <summary>6つのfixtureを作り直し、公開プロパティと依存を検証します。</summary>
        public static string AuthorAll()
        {
            string authored = AuthorAllTo(RenderingRegressionSceneBuilder.Generated + "/VFX", keepExistingGuids: true);
            AssetDatabase.SaveAssets();
            return "Authored Omni VFX fixtures: " + authored;
        }

        /// <summary>
        /// <paramref name="folder"/>へ6つのfixtureを作ります（テストは一時フォルダを渡します）。
        /// <paramref name="keepExistingGuids"/>がtrueなら、既存のfixtureは.meta（GUID）が無ければ作らずに止めます
        /// （SceneとProfileの参照を保つため。新しく足したVFX_SoftParticleだけは作ります）。
        /// </summary>
        internal static string AuthorAllTo(string folder, bool keepExistingGuids)
        {
            var authored = new List<string>
            {
                Author(folder, "VFX_Quad", BuildQuad, keepExistingGuids),
                Author(folder, "VFX_Mesh", BuildMesh, keepExistingGuids),
                Author(folder, "VFX_Strip", BuildStrip, keepExistingGuids),
                Author(folder, "VFX_ShaderGraph", BuildShaderGraph, keepExistingGuids),
                Author(folder, "VFX_LitDecal", BuildLitDecal, keepExistingGuids),
                Author(folder, RenderingRegressionSoftParticleFixture.FixtureName, BuildSoftParticle, requireExistingGuid: false),
            };
            return string.Join(", ", authored);
        }

        private static string Author(string folder, string name, Action<VfxGraphBuilder> build, bool requireExistingGuid)
        {
            var asset = VfxGraphAuthoring.Author(folder + "/" + name + ".vfx", build, requireExistingGuid);
            VfxGraphAuthoring.RequireExposedProperties(asset,
                ("ParticleCount", typeof(uint)),
                ("ParticleSize", typeof(float)),
                ("EmitterRange", typeof(float)));
            return name;
        }

        // 1つの粒子システムの共通部分です。Spawnerの1回のBurstでParticleCount個を出し、
        // 半径EmitterRangeの球の内側へ置き、大きさをParticleSizeにします。寿命は付けません。
        private static object BuildParticleSystem(
            VfxGraphBuilder graph,
            Parameters parameters,
            object spawner,
            string space,
            float centerX,
            float y,
            bool strip)
        {
            object initialize = graph.Context("VFXBasicInitialize", new Vector2(centerX, y));
            object data = graph.DataOf(initialize);
            if (strip)
            {
                graph.Set(data, "dataType", "ParticleStrip");
                graph.Set(data, "stripCapacity", 1u);
                graph.Set(data, "particlePerStripCount", StripParticleCapacity);
            }
            else
            {
                graph.Set(data, "capacity", Capacity);
            }
            graph.SetSpace(initialize, space);
            graph.Link(spawner, initialize);

            object position = graph.Block(initialize, "PositionShape",
                ("shape", "Sphere"), ("positionMode", "Volume"));
            object arcSphere = graph.Slot(position, "arcSphere");
            // World空間のシステムでも、球はEffectのTransformに対して置きます。
            graph.SetSlotSpace(arcSphere, "Local");
            graph.Connect(parameters.EmitterRange, graph.Slot(position, "arcSphere", "sphere", "radius"));

            object size = graph.Block(initialize, "SetAttribute", ("attribute", "size"));
            if (space == "World")
            {
                // World空間ではsizeがEffectのTransformの縮尺を受けません。Local空間の単位ベクトルを
                // Worldへ変換した長さ（Effectの縮尺）を掛け、Local空間のシステムと同じく
                // 「Graphの1単位＝bridgeが与える粒子寸法」にします。
                object worldScale = graph.WorldLengthOfLocalUnit(new Vector2(centerX - 600f, y + 300f));
                object multiply = graph.Operator("Multiply", new Vector2(centerX - 300f, y + 300f));
                graph.Connect(parameters.ParticleSize, graph.Input(multiply, 0));
                graph.LinkSlots(worldScale, graph.Input(multiply, 1));
                graph.LinkSlots(graph.Output(multiply, 0), graph.FirstInput(size));
            }
            else
            {
                graph.Connect(parameters.ParticleSize, graph.FirstInput(size));
            }

            object color = graph.Block(initialize, "SetAttribute", ("attribute", "color"));
            graph.SetValue(graph.FirstInput(color), new Vector3(1f, 0.55f, 0.15f));
            return initialize;
        }

        private static object BuildSpawner(VfxGraphBuilder graph, Parameters parameters, bool strip)
        {
            object spawner = graph.Context("VFXBasicSpawner", new Vector2(0f, 0f));
            object burst = graph.Block(spawner, "VFXSpawnerBurst",
                ("repeat", "Single"), ("spawnMode", "Constant"));
            object count = graph.Slot(burst, "Count");
            if (strip)
            {
                object multiply = graph.Operator("Multiply", new Vector2(-300f, 0f));
                graph.Connect(parameters.ParticleCount, graph.Input(multiply, 0));
                graph.SetValue(graph.Input(multiply, 1), (float)StripParticlesPerCount);
                graph.LinkSlots(graph.Output(multiply, 0), count);
            }
            else
            {
                graph.Connect(parameters.ParticleCount, count);
            }
            return spawner;
        }

        private static void BuildQuad(VfxGraphBuilder graph)
        {
            Parameters parameters = RegressionParameters(graph);
            object spawner = BuildSpawner(graph, parameters, strip: false);
            object initialize = BuildParticleSystem(graph, parameters, spawner, "Local", 0f, 300f, strip: false);
            object output = graph.Context("VFXPlanarPrimitiveOutput", new Vector2(0f, 800f));
            graph.Set(output, "primitiveType", "Quad");
            ConfigureOpaqueOutput(graph, output, castShadows: false);
            graph.Block(output, "Orient", ("mode", "FaceCameraPlane"));
            graph.Link(initialize, output);
        }

        private static void BuildMesh(VfxGraphBuilder graph)
        {
            // VFX-009（Mesh Local/World）のため、Local空間とWorld空間のシステムを1つずつ持ちます。
            Parameters parameters = RegressionParameters(graph);
            object spawner = BuildSpawner(graph, parameters, strip: false);
            foreach ((string space, float x) in new[] { ("Local", -400f), ("World", 400f) })
            {
                object initialize = BuildParticleSystem(graph, parameters, spawner, space, x, 300f, strip: false);
                object output = graph.Context("VFXURPLitMeshOutput", new Vector2(x, 800f));
                ConfigureOpaqueOutput(graph, output, castShadows: true);
                graph.Link(initialize, output);
            }
        }

        private static void BuildStrip(VfxGraphBuilder graph)
        {
            Parameters parameters = RegressionParameters(graph);
            object spawner = BuildSpawner(graph, parameters, strip: true);
            object initialize = BuildParticleSystem(graph, parameters, spawner, "Local", 0f, 300f, strip: true);
            object unlit = graph.Context("VFXQuadStripOutput", new Vector2(-400f, 800f));
            ConfigureOpaqueOutput(graph, unlit, castShadows: false);
            graph.Link(initialize, unlit);
            object lit = graph.Context("VFXURPLitQuadStripOutput", new Vector2(400f, 800f));
            ConfigureOpaqueOutput(graph, lit, castShadows: false);
            graph.Link(initialize, lit);
        }

        private static void BuildShaderGraph(VfxGraphBuilder graph)
        {
            Parameters parameters = RegressionParameters(graph);
            object spawner = BuildSpawner(graph, parameters, strip: false);
            object initialize = BuildParticleSystem(graph, parameters, spawner, "Local", 0f, 300f, strip: false);
            // VFX Graphの既定ShaderGraph（package本体の資源）で描くComposed出力です。
            object output = graph.ComposedQuadOutput(new Vector2(0f, 800f));
            ConfigureOpaqueOutput(graph, output, castShadows: false);
            // 既定のGraphは半透明ですがMaterial Overrideを許すので、出力側でSurfaceを不透明にします
            // （Inspectorで「Surface Type: Opaque」を選ぶのと同じ設定）。
            graph.OverrideSurfaceType(output, opaque: true);
            graph.Block(output, "Orient", ("mode", "FaceCameraPlane"));
            graph.Link(initialize, output);
        }

        private static void BuildLitDecal(VfxGraphBuilder graph)
        {
            // 受け面はGraph原点の単位球（半径0.5のSkinned Mesh）です。bridgeはこのEffectだけを
            // 直径Dへ拡大するので、EmitterRange 1、ParticleSize 1の投影体積はほぼ全て受け面に掛かります。
            Parameters parameters = RegressionParameters(graph);
            object spawner = BuildSpawner(graph, parameters, strip: false);
            object initialize = BuildParticleSystem(graph, parameters, spawner, "Local", 0f, 300f, strip: false);
            object output = graph.Context("VFXDecalURPOutput", new Vector2(0f, 800f));
            graph.Set(output, "generateMotionVector", true);
            graph.Link(initialize, output);
        }

        private static void BuildSoftParticle(VfxGraphBuilder graph)
        {
            // VFX-006: 不透明な受け面（深度を書く、青）と、その手前のsoft particleの粒子（緑、半透明）。
            // 位置はランダムにせず固定し、深度差を薄める距離の半分にします（RenderingRegressionSoftParticleFixture）。
            Parameters parameters = RegressionParameters(graph);
            object fadeDistance = graph.Parameter(typeof(float),
                RenderingRegressionSoftParticleFixture.FadeDistanceProperty,
                RenderingRegressionSoftParticleFixture.FadeDistance, new Vector2(-600f, 500f));
            object spawner = BuildSpawner(graph, parameters, strip: false);

            object receiver = BuildFixedSystem(graph, spawner, -400f,
                new Vector3(0f, 0f, RenderingRegressionSoftParticleFixture.ReceiverOffset),
                RenderingRegressionSoftParticleFixture.ReceiverColor);
            // 受け面の一辺はEmitterRange（bridgeは1を設定）に比例させ、粒子より十分大きくします。
            object receiverSize = graph.Block(receiver, "SetAttribute", ("attribute", "size"));
            object multiply = graph.Operator("Multiply", new Vector2(-700f, 600f));
            graph.Connect(parameters.EmitterRange, graph.Input(multiply, 0));
            graph.SetValue(graph.Input(multiply, 1), RenderingRegressionSoftParticleFixture.ReceiverSize);
            graph.LinkSlots(graph.Output(multiply, 0), graph.FirstInput(receiverSize));
            object receiverOutput = graph.Context("VFXPlanarPrimitiveOutput", new Vector2(-400f, 800f));
            graph.Set(receiverOutput, "primitiveType", "Quad");
            ConfigureOpaqueOutput(graph, receiverOutput, castShadows: false);
            graph.Block(receiverOutput, "Orient", ("mode", "FaceCameraPlane"));
            graph.Link(receiver, receiverOutput);

            object particle = BuildFixedSystem(graph, spawner, 400f, Vector3.zero,
                RenderingRegressionSoftParticleFixture.ParticleColor);
            object particleSize = graph.Block(particle, "SetAttribute", ("attribute", "size"));
            graph.Connect(parameters.ParticleSize, graph.FirstInput(particleSize));
            object particleOutput = graph.Context("VFXPlanarPrimitiveOutput", new Vector2(400f, 800f));
            graph.Set(particleOutput, "primitiveType", "Quad");
            graph.Set(particleOutput, "blendMode", "Alpha");
            graph.Set(particleOutput, "useSoftParticle", true);
            // URPは半透明出力のobject motionを生成しませんが、全fixtureで設定を有効にそろえます。
            graph.Set(particleOutput, "generateMotionVector", true);
            graph.Set(particleOutput, "castShadows", false);
            graph.Connect(fadeDistance, graph.Slot(particleOutput, "softParticleFadeDistance"));
            graph.Block(particleOutput, "Orient", ("mode", "FaceCameraPlane"));
            graph.Link(particle, particleOutput);
        }

        // 位置と色を固定値で与える粒子システムです（EmitterRangeの球へ散らさない）。
        private static object BuildFixedSystem(
            VfxGraphBuilder graph, object spawner, float x, Vector3 position, Color color)
        {
            object initialize = graph.Context("VFXBasicInitialize", new Vector2(x, 300f));
            graph.Set(graph.DataOf(initialize), "capacity", Capacity);
            graph.SetSpace(initialize, "Local");
            graph.Link(spawner, initialize);
            object setPosition = graph.Block(initialize, "SetAttribute", ("attribute", "position"));
            graph.SetPositionValue(graph.FirstInput(setPosition), position);
            object setColor = graph.Block(initialize, "SetAttribute", ("attribute", "color"));
            graph.SetValue(graph.FirstInput(setColor), new Vector3(color.r, color.g, color.b));
            return initialize;
        }

        private static void ConfigureOpaqueOutput(VfxGraphBuilder graph, object output, bool castShadows)
        {
            // URPはVFXのobject motionをOpaque出力でだけ生成します。
            graph.Set(output, "blendMode", "Opaque");
            graph.Set(output, "generateMotionVector", true);
            graph.Set(output, "castShadows", castShadows);
        }

        private readonly struct Parameters
        {
            public Parameters(object particleCount, object particleSize, object emitterRange)
            {
                ParticleCount = particleCount;
                ParticleSize = particleSize;
                EmitterRange = emitterRange;
            }

            public object ParticleCount { get; }
            public object ParticleSize { get; }
            public object EmitterRange { get; }
        }

        private static Parameters RegressionParameters(VfxGraphBuilder graph)
        {
            return new Parameters(
                graph.Parameter(typeof(uint), "ParticleCount", 1u, new Vector2(-600f, 0f)),
                graph.Parameter(typeof(float), "ParticleSize", 1f, new Vector2(-600f, 300f)),
                graph.Parameter(typeof(float), "EmitterRange", 1f, new Vector2(-600f, 400f)));
        }
    }
}
