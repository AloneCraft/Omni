using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 回帰用VFX fixture（<c>Generated/VFX/*.vfx</c>）を、VFX Graph packageが標準で持つContext・Block・Operatorと、
    /// URPが提供する出力（URP Lit Mesh、URP Lit Strip、URP Decal）だけで組み立てます（開発環境専用）。
    /// packageのTemplateや<c>Samples~</c>は複製しません。テクスチャ・Mesh・ShaderGraphはpackage本体の既定資源を
    /// GUIDで参照します。VFX Graphの編集APIはinternalなので反射で使い、型や設定名が変わったら例外で止めます。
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

        // VFX Graphが新規作成時に書く内容と同じ、空のGraphだけを持つYAMLです。
        private const string EmptyGraphYaml =
            "%YAML 1.1\n" +
            "%TAG !u! tag:unity3d.com,2011:\n" +
            "--- !u!114 &114350483966674976\n" +
            "MonoBehaviour:\n" +
            "  m_Script: {fileID: 11500000, guid: 7d4c867f6b72b714dbb5fd1780afe208, type: 3}\n" +
            "--- !u!2058629511 &1\n" +
            "VisualEffectResource:\n" +
            "  m_Graph: {fileID: 114350483966674976}\n";

        [MenuItem("Window/Omni Development/Verification/Author Rendering Regression VFX Fixtures")]
        private static void AuthorMenu() => Debug.Log(AuthorAll());

        /// <summary>6つのfixtureを作り直し、公開プロパティと依存を検証します。</summary>
        public static string AuthorAll()
        {
            var authored = new List<string>
            {
                Author("VFX_Quad", BuildQuad),
                Author("VFX_Mesh", BuildMesh),
                Author("VFX_Strip", BuildStrip),
                Author("VFX_ShaderGraph", BuildShaderGraph),
                Author("VFX_LitDecal", BuildLitDecal),
                Author(RenderingRegressionSoftParticleFixture.FixtureName, BuildSoftParticle, allowNew: true),
            };
            AssetDatabase.SaveAssets();
            return "Authored Omni VFX fixtures: " + string.Join(", ", authored);
        }

        private static string Author(string name, Action<GraphBuilder> build, bool allowNew = false)
        {
            string path = RenderingRegressionSceneBuilder.Generated + "/VFX/" + name + ".vfx";
            string metaPath = path + ".meta";
            // 既存のfixtureはGUIDを保つため、.metaが無ければ作らずに止めます（新しく足すfixtureだけ作ります）。
            if (!allowNew && !File.Exists(metaPath))
            {
                throw new FileNotFoundException(
                    "The fixture GUID must already exist so that scenes and profiles keep their references.",
                    metaPath);
            }

            File.WriteAllText(path, EmptyGraphYaml, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(path,
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            object resource = Vfx.GetResourceAtPath(path);
            object graphModel = Vfx.GetOrCreateGraph(resource);
            // 途中で失敗した前回の作成物がメモリ上のGraphに残ることがあるため、必ず空から組みます。
            Vfx.Invoke(graphModel, "RemoveAllChildren", true);
            if ((int)Vfx.Invoke(graphModel, "GetNbChildren") != 0)
            {
                throw new InvalidOperationException("The VFX graph could not be emptied: " + path);
            }
            var builder = new GraphBuilder(graphModel);
            build(builder);
            Vfx.WriteAssetWithSubAssets(resource);
            AssetDatabase.ImportAsset(path,
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);

            var asset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(path);
            if (asset == null)
            {
                throw new InvalidOperationException("The authored VFX fixture was not imported: " + path);
            }
            ValidateExposedProperties(asset, path);
            return name;
        }

        private static void ValidateExposedProperties(VisualEffectAsset asset, string path)
        {
            var exposed = new List<VFXExposedProperty>();
            asset.GetExposedProperties(exposed);
            foreach ((string name, Type type) in new[]
                     {
                         ("ParticleCount", typeof(uint)),
                         ("ParticleSize", typeof(float)),
                         ("EmitterRange", typeof(float)),
                     })
            {
                if (!exposed.Any(property => property.name == name && property.type == type))
                {
                    throw new InvalidOperationException(
                        $"{path} does not expose {type.Name} {name}.");
                }
            }
        }

        // 1つの粒子システムの共通部分です。Spawnerの1回のBurstでParticleCount個を出し、
        // 半径EmitterRangeの球の内側へ置き、大きさをParticleSizeにします。寿命は付けません。
        private static object BuildParticleSystem(
            GraphBuilder graph,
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

        private static object BuildSpawner(GraphBuilder graph, Parameters parameters, bool strip)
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

        private static void BuildQuad(GraphBuilder graph)
        {
            Parameters parameters = graph.RegressionParameters();
            object spawner = BuildSpawner(graph, parameters, strip: false);
            object initialize = BuildParticleSystem(graph, parameters, spawner, "Local", 0f, 300f, strip: false);
            object output = graph.Context("VFXPlanarPrimitiveOutput", new Vector2(0f, 800f));
            graph.Set(output, "primitiveType", "Quad");
            ConfigureOpaqueOutput(graph, output, castShadows: false);
            graph.Block(output, "Orient", ("mode", "FaceCameraPlane"));
            graph.Link(initialize, output);
        }

        private static void BuildMesh(GraphBuilder graph)
        {
            // VFX-009（Mesh Local/World）のため、Local空間とWorld空間のシステムを1つずつ持ちます。
            Parameters parameters = graph.RegressionParameters();
            object spawner = BuildSpawner(graph, parameters, strip: false);
            foreach ((string space, float x) in new[] { ("Local", -400f), ("World", 400f) })
            {
                object initialize = BuildParticleSystem(graph, parameters, spawner, space, x, 300f, strip: false);
                object output = graph.Context("VFXURPLitMeshOutput", new Vector2(x, 800f));
                ConfigureOpaqueOutput(graph, output, castShadows: true);
                graph.Link(initialize, output);
            }
        }

        private static void BuildStrip(GraphBuilder graph)
        {
            Parameters parameters = graph.RegressionParameters();
            object spawner = BuildSpawner(graph, parameters, strip: true);
            object initialize = BuildParticleSystem(graph, parameters, spawner, "Local", 0f, 300f, strip: true);
            object unlit = graph.Context("VFXQuadStripOutput", new Vector2(-400f, 800f));
            ConfigureOpaqueOutput(graph, unlit, castShadows: false);
            graph.Link(initialize, unlit);
            object lit = graph.Context("VFXURPLitQuadStripOutput", new Vector2(400f, 800f));
            ConfigureOpaqueOutput(graph, lit, castShadows: false);
            graph.Link(initialize, lit);
        }

        private static void BuildShaderGraph(GraphBuilder graph)
        {
            Parameters parameters = graph.RegressionParameters();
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

        private static void BuildLitDecal(GraphBuilder graph)
        {
            // 受け面はGraph原点の単位球（半径0.5のSkinned Mesh）です。bridgeはこのEffectだけを
            // 直径Dへ拡大するので、EmitterRange 1、ParticleSize 1の投影体積はほぼ全て受け面に掛かります。
            Parameters parameters = graph.RegressionParameters();
            object spawner = BuildSpawner(graph, parameters, strip: false);
            object initialize = BuildParticleSystem(graph, parameters, spawner, "Local", 0f, 300f, strip: false);
            object output = graph.Context("VFXDecalURPOutput", new Vector2(0f, 800f));
            graph.Set(output, "generateMotionVector", true);
            graph.Link(initialize, output);
        }

        private static void BuildSoftParticle(GraphBuilder graph)
        {
            // VFX-006: 不透明な受け面（深度を書く、青）と、その手前のsoft particleの粒子（緑、半透明）。
            // 位置はランダムにせず固定し、深度差を薄める距離の半分にします（RenderingRegressionSoftParticleFixture）。
            Parameters parameters = graph.RegressionParameters();
            object fadeDistance = graph.ExposedParameter(typeof(float),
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
            GraphBuilder graph, object spawner, float x, Vector3 position, Color color)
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

        private static void ConfigureOpaqueOutput(GraphBuilder graph, object output, bool castShadows)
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

        /// <summary>VFX Graphのinternal型を反射で組み立てる薄い層です。失敗は必ず例外にします。</summary>
        private sealed class GraphBuilder
        {
            private readonly object m_Graph;

            public GraphBuilder(object graph)
            {
                m_Graph = graph ?? throw new InvalidOperationException("VFX graph was not created.");
            }

            public Parameters RegressionParameters()
            {
                return new Parameters(
                    Parameter(typeof(uint), "ParticleCount", 1u, new Vector2(-600f, 0f)),
                    Parameter(typeof(float), "ParticleSize", 1f, new Vector2(-600f, 300f)),
                    Parameter(typeof(float), "EmitterRange", 1f, new Vector2(-600f, 400f)));
            }

            public object Context(string typeName, Vector2 position)
            {
                object context = Vfx.Create(typeName);
                Vfx.SetPosition(context, position);
                Vfx.AddChild(m_Graph, context);
                return context;
            }

            public object Operator(string typeName, Vector2 position)
            {
                object model = Vfx.Create(typeName);
                Vfx.SetPosition(model, position);
                Vfx.AddChild(m_Graph, model);
                return model;
            }

            public object ComposedQuadOutput(Vector2 position)
            {
                object output = Vfx.Create("VFXComposedParticleOutput");
                Set(output, "m_Topology", Vfx.Create("ParticleTopologyPlanarPrimitive"));
                Set(output, "shaderGraph", Vfx.DefaultShaderGraph());
                Vfx.SetPosition(output, position);
                Vfx.AddChild(m_Graph, output);
                return output;
            }

            public object Block(object context, string typeName, params (string Name, object Value)[] settings)
            {
                object block = Vfx.Create(typeName);
                foreach ((string name, object value) in settings)
                {
                    Set(block, name, value);
                }
                Vfx.AddChild(context, block);
                return block;
            }

            public void OverrideSurfaceType(object output, bool opaque)
            {
                // URPのVFX出力は、Material Overrideを許すShaderGraphのSurfaceを materialSettings の
                // _Surface（0: Opaque、1: Transparent）から読みます（VFXURPBinder.GetBlendModeFromMaterial）。
                object settings = Vfx.Create("VFXMaterialSerializedSettings");
                var map = (IDictionary)Vfx.GetField(settings, "m_PropertyMap");
                map["_Surface"] = opaque ? 0f : 1f;
                Set(output, "materialSettings", settings);
            }

            /// <summary>Local空間の(1, 0, 0)をWorld空間へ変換した長さを出すOperatorの出力slotです。</summary>
            public object WorldLengthOfLocalUnit(Vector2 position)
            {
                object change = Operator("ChangeSpace", position);
                Type vectorType = Vfx.FindType("Vector");
                Vfx.Invoke(change, "SetOperandType", vectorType);
                Set(change, "m_targetSpace", "World");
                object input = Input(change, 0);
                SetSlotSpace(input, "Local");
                object unit = Activator.CreateInstance(vectorType);
                Vfx.SetFieldValue(unit, "vector", Vector3.right);
                SetValue(input, unit);
                object length = Operator("Length", position + new Vector2(150f, 0f));
                LinkSlots(Output(change, 0), Input(length, 0));
                return Output(length, 0);
            }

            public object DataOf(object context) => Vfx.Invoke(context, "GetData");

            public void Link(object from, object to) => Vfx.LinkContexts(from, to);

            public void Set(object model, string setting, object value) => Vfx.SetSetting(model, setting, value);

            public void SetSpace(object context, string space) => Vfx.SetEnumProperty(context, "space", space);

            public void SetSlotSpace(object slot, string space) => Vfx.SetEnumProperty(slot, "space", space);

            public object Slot(object model, params string[] path) => Vfx.FindSlot(model, path);

            public object FirstInput(object model) => Input(model, 0);

            public object Input(object model, int index) => Vfx.Slots(model, "inputSlots")[index];

            public object Output(object model, int index) => Vfx.Slots(model, "outputSlots")[index];

            public void SetValue(object slot, object value) => Vfx.SetProperty(slot, "value", value);

            public void LinkSlots(object output, object input) => Vfx.LinkSlots(output, input);

            public void Connect(object parameter, object input)
            {
                LinkSlots(Output(parameter, 0), input);
                // 接続を保持するUIノードを作ります（Graphを開いたときにも接続が見えるように）。
                Vfx.Invoke(parameter, "ValidateNodes");
            }

            public object ExposedParameter(Type type, string exposedName, object value, Vector2 position) =>
                Parameter(type, exposedName, value, position);

            /// <summary>Position型のslot（SetAttribute positionの入力）へ、Local空間の固定位置を入れます。</summary>
            public void SetPositionValue(object slot, Vector3 position)
            {
                Type positionType = Vfx.FindType("Position");
                if (positionType == null || positionType.FullName != "UnityEditor.VFX.Position")
                {
                    throw new InvalidOperationException(
                        "UnityEditor.VFX.Position was not found: " + positionType?.FullName);
                }
                object value = Activator.CreateInstance(positionType);
                Vfx.SetFieldValue(value, "position", position);
                SetSlotSpace(slot, "Local");
                SetValue(slot, value);
            }

            private object Parameter(Type type, string exposedName, object value, Vector2 position)
            {
                object parameter = Vfx.Create("VFXParameter");
                Vfx.Invoke(parameter, "Init", type);
                Vfx.AddChild(m_Graph, parameter);
                Set(parameter, "m_ExposedName", exposedName);
                Set(parameter, "m_Exposed", true);
                Vfx.SetProperty(parameter, "value", value);
                Vfx.SetPosition(parameter, position);
                return parameter;
            }
        }

        /// <summary>VFX GraphとURPのEditor assemblyのinternal APIへの反射呼び出しです。</summary>
        private static class Vfx
        {
            private const BindingFlags Instance =
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            private const BindingFlags Static =
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

            private static readonly string[] s_Assemblies =
            {
                "Unity.VisualEffectGraph.Editor",
                "Unity.RenderPipelines.Universal.Editor",
                "UnityEditor.VFXModule",
            };

            public static Type FindType(string simpleName)
            {
                Type[] matches = AppDomain.CurrentDomain.GetAssemblies()
                    .Where(assembly => s_Assemblies.Contains(assembly.GetName().Name))
                    .SelectMany(SafeTypes)
                    .Where(type => type.Name == simpleName)
                    .ToArray();
                if (matches.Length != 1)
                {
                    throw new InvalidOperationException(
                        $"Expected exactly one VFX type named {simpleName}, found {matches.Length}.");
                }
                return matches[0];
            }

            private static IEnumerable<Type> SafeTypes(Assembly assembly)
            {
                try
                {
                    return assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException exception)
                {
                    return exception.Types.Where(type => type != null);
                }
            }

            public static object Create(string typeName)
            {
                Type type = FindType(typeName);
                if (typeof(ScriptableObject).IsAssignableFrom(type))
                {
                    return ScriptableObject.CreateInstance(type);
                }
                return Activator.CreateInstance(type, true);
            }

            public static object GetResourceAtPath(string path)
            {
                object resource = FindType("VisualEffectResource")
                    .GetMethod("GetResourceAtPath", Static, null, new[] { typeof(string) }, null)
                    ?.Invoke(null, new object[] { path });
                return resource ?? throw new InvalidOperationException("VisualEffectResource was not found: " + path);
            }

            public static object GetOrCreateGraph(object resource)
            {
                Type extensions = FindType("VisualEffectResourceExtensions");
                object graph = extensions.GetMethod("GetGraph", Static)?.Invoke(null, new[] { resource });
                if (graph == null)
                {
                    graph = extensions.GetMethod("CreateGraph", Static)?.Invoke(null, new[] { resource });
                }
                return graph;
            }

            public static void WriteAssetWithSubAssets(object resource)
            {
                MethodInfo write = FindType("VisualEffectResourceExtensions")
                    .GetMethod("WriteAssetWithSubAssets", Static);
                if (write == null)
                {
                    throw new MissingMethodException("VisualEffectResourceExtensions.WriteAssetWithSubAssets");
                }
                write.Invoke(null, new[] { resource });
            }

            public static object DefaultShaderGraph()
            {
                Type defaults = FindType("VFXResources").GetNestedType("defaultResources", Static);
                object shaderGraph = defaults?.GetProperty("shaderGraphVfx", Static)?.GetValue(null);
                if (shaderGraph is not UnityEngine.Object asset || asset == null ||
                    !AssetDatabase.GetAssetPath(asset).StartsWith("Packages/", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "The VFX Graph package default ShaderGraph was not found.");
                }
                return shaderGraph;
            }

            public static void AddChild(object parent, object child)
            {
                MethodInfo addChild = FindMethod(parent.GetType(), "AddChild", 3);
                addChild.Invoke(parent, new[] { child, -1, (object)true });
            }

            public static void LinkContexts(object from, object to)
            {
                MethodInfo canLink = FindType("VFXContext").GetMethod("CanLink", Static);
                if (canLink == null)
                {
                    throw new MissingMethodException("VFXContext.CanLink");
                }
                if (!(bool)canLink.Invoke(null, new[] { from, to, 0, (object)0 }))
                {
                    throw new InvalidOperationException(
                        $"Cannot link {from.GetType().Name} to {to.GetType().Name}.");
                }
                FindMethod(from.GetType(), "LinkTo", 3).Invoke(from, new[] { to, 0, (object)0 });
            }

            public static void LinkSlots(object output, object input)
            {
                MethodInfo link = FindMethod(output.GetType(), "Link", 2);
                if (!(bool)link.Invoke(output, new[] { input, (object)true }))
                {
                    throw new InvalidOperationException(
                        $"Cannot link slot {Name(output)} to {Name(input)}.");
                }
            }

            public static void SetSetting(object model, string name, object value)
            {
                // Modelに無い設定（Composed出力のshaderGraph等）は、Model自身が内部の部品へ委譲します。
                FieldInfo field = FindField(model.GetType(), name);
                object converted = value;
                if (field != null && field.FieldType.IsEnum && value is string text)
                {
                    converted = Enum.Parse(field.FieldType, text);
                }
                MethodInfo setSetting = model.GetType().GetMethod(
                    "SetSettingValue", Instance, null, new[] { typeof(string), typeof(object) }, null);
                if (setSetting == null)
                {
                    throw new MissingMethodException(model.GetType().Name + ".SetSettingValue");
                }
                setSetting.Invoke(model, new[] { name, converted });
            }

            public static void SetEnumProperty(object target, string name, string value)
            {
                PropertyInfo property = FindProperty(target.GetType(), name);
                if (property == null || !property.PropertyType.IsEnum)
                {
                    throw new MissingMemberException(target.GetType().Name, name);
                }
                property.SetValue(target, Enum.Parse(property.PropertyType, value));
                object actual = property.GetValue(target);
                if (!string.Equals(actual.ToString(), value, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"{target.GetType().Name}.{name} stayed {actual} instead of {value}.");
                }
            }

            public static void SetProperty(object target, string name, object value)
            {
                PropertyInfo property = FindProperty(target.GetType(), name);
                if (property == null)
                {
                    throw new MissingMemberException(target.GetType().Name, name);
                }
                property.SetValue(target, value);
            }

            public static void SetFieldValue(object target, string name, object value)
            {
                FieldInfo field = FindField(target.GetType(), name);
                if (field == null)
                {
                    throw new MissingFieldException(target.GetType().Name, name);
                }
                field.SetValue(target, value);
            }

            public static object GetField(object target, string name)
            {
                FieldInfo field = FindField(target.GetType(), name);
                if (field == null)
                {
                    throw new MissingFieldException(target.GetType().Name, name);
                }
                return field.GetValue(target);
            }

            public static void SetPosition(object model, Vector2 position)
            {
                PropertyInfo property = FindProperty(model.GetType(), "position");
                property?.SetValue(model, position);
            }

            public static object Invoke(object target, string name, params object[] arguments)
            {
                MethodInfo method = FindMethod(target.GetType(), name, arguments.Length);
                return method.Invoke(target, arguments);
            }

            public static IList Slots(object model, string property)
            {
                return (IList)FindProperty(model.GetType(), property)?.GetValue(model)
                    ?? throw new MissingMemberException(model.GetType().Name, property);
            }

            public static object FindSlot(object model, string[] path)
            {
                IEnumerable current = Slots(model, "inputSlots");
                object slot = null;
                foreach (string segment in path)
                {
                    slot = current.Cast<object>().FirstOrDefault(candidate => Name(candidate) == segment);
                    if (slot == null)
                    {
                        string available = string.Join(", ", current.Cast<object>().Select(Name));
                        throw new InvalidOperationException(
                            $"{model.GetType().Name} has no slot {string.Join("/", path)} (at {segment}; available: {available}).");
                    }
                    current = (IEnumerable)FindProperty(slot.GetType(), "children")?.GetValue(slot)
                        ?? Array.Empty<object>();
                }
                return slot;
            }

            private static string Name(object slot)
            {
                return FindProperty(slot.GetType(), "name")?.GetValue(slot) as string ?? "<unnamed>";
            }

            private static MethodInfo FindMethod(Type type, string name, int parameterCount, bool required = true)
            {
                for (Type current = type; current != null; current = current.BaseType)
                {
                    MethodInfo method = current
                        .GetMethods(Instance | BindingFlags.DeclaredOnly)
                        .FirstOrDefault(candidate => candidate.Name == name &&
                            candidate.GetParameters().Length == parameterCount);
                    if (method != null)
                    {
                        return method;
                    }
                }
                if (required)
                {
                    throw new MissingMethodException(type.Name, name);
                }
                return null;
            }

            private static PropertyInfo FindProperty(Type type, string name)
            {
                for (Type current = type; current != null; current = current.BaseType)
                {
                    PropertyInfo property = current.GetProperty(name, Instance | BindingFlags.DeclaredOnly);
                    if (property != null)
                    {
                        return property;
                    }
                }
                return null;
            }

            private static FieldInfo FindField(Type type, string name)
            {
                for (Type current = type; current != null; current = current.BaseType)
                {
                    FieldInfo field = current.GetField(name, Instance | BindingFlags.DeclaredOnly);
                    if (field != null)
                    {
                        return field;
                    }
                }
                return null;
            }
        }
    }
}
