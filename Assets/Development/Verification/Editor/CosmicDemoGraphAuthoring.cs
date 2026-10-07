using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// CosmicScale のデモのシェーダーの Shader Graph 版（<see cref="Folder"/>）をコードから作ります（開発環境専用。生成物はコミットし、
    /// 利用者の環境では実行しません）。<see cref="GraphSampleAuthoring"/> の見本と違い、色と照明の計算は Custom Function ではなく
    /// Graph のノードで組みます。ノードで書けない計算（画面上の微分を使う UV の継ぎ目の選択）だけを Custom Function に置きます。
    /// 手書きのシェーダーとプロパティの名前をそろえるので、既存の Material は値を保ったままシェーダーだけを差し替えられます。
    /// </summary>
    internal static class CosmicDemoGraphAuthoring
    {
        public const string Folder = "Assets/Omni/Demo/CosmicScale/Shaders/Graphs";
        public const string NodesHlslPath = Folder + "/CosmicGraphNodes.hlsl";
        public const string MoonGraphPath = Folder + "/CosmicMoon.shadergraph";
        public const string EarthGraphPath = Folder + "/CosmicEarth.shadergraph";
        public const string GasGiantNodesHlslPath = Folder + "/CosmicGasGiantNodes.hlsl";
        public const string GasGiantGraphPath = Folder + "/CosmicGasGiant.shadergraph";

        private static readonly string[] s_UnlitBlocks =
        {
            "VertexDescription.Position", "VertexDescription.Normal", "VertexDescription.Tangent",
            "SurfaceDescription.BaseColor", "SurfaceDescription.Alpha",
        };

        [MenuItem("Window/Omni Development/Verification/Author CosmicScale Shader Graphs")]
        private static void AuthorMenu() => Debug.Log(AuthorAll());

        public static string AuthorAll()
        {
            var authored = new List<string> { AuthorMoon(), AuthorEarth(), AuthorGasGiant() };
            AssetDatabase.SaveAssets();
            return "Authored CosmicScale Shader Graphs: " + string.Join(", ", authored);
        }

        /// <summary>
        /// 月（CosmicPlanetLit の kind 0）: URP Unlit、不透明。演出用の主光源（_CosmicKeyLight）と時間（_CosmicTime）は global、
        /// 画像（_BaseMap）・色（_BaseColor）・自転の周期（_CosmicP0.x）は Material。月面の拡散は、満月で縁が暗くならない
        /// Lommel-Seeliger と Lambert の混合です（手書き版 CosmicPlanetSurface.hlsl と同じ式）。
        /// </summary>
        public static string AuthorMoon()
        {
            var g = GraphSampleBuilder.Create(new GraphSampleBuilder.TargetSettings("UniversalUnlitSubTarget", s_UnlitBlocks,
                ("surfaceType", "Opaque"), ("renderFace", "Front"), ("castShadows", false), ("receiveShadows", false)));

            g.SetShaderPath("Omni/CosmicScale/Graph");
            object baseMap = g.AddTexture2DProperty("Base Map", "_BaseMap");
            object baseColor = g.AddVector4Property("Color", "_BaseColor", Vector4.one);
            object p0 = g.AddVector4Property("Parameters 0", "_CosmicP0", Vector4.zero);
            // ノードでは使わないが、手書きのシェーダーと同じ Material の値（段の番号・種類・シード）を保つプロパティ。
            // 天体の材質を作る側（CosmicScaleSceneBuilder など）や撮影の確認が Material.GetVector／SetVector で読み書きする。
            g.AddVector4Property("Body (index, kind, seed, -)", "_CosmicBody", Vector4.zero);
            g.AddVector4Property("Parameters 1", "_CosmicP1", Vector4.zero);
            g.AddVector4Property("Parameters 2", "_CosmicP2", Vector4.zero);
            g.AddVector4Property("Parameters 3", "_CosmicP3", Vector4.zero);
            object keyLight = g.AddVector4Property("Key Light", "_CosmicKeyLight", new Vector4(0f, 1f, 0f, 1f));
            object time = g.AddVector4Property("Time", "_CosmicTime", Vector4.zero);
            g.SetGlobal(keyLight);
            g.SetGlobal(time);

            // ── 自転: 周期 P0.x が 0 なら止める。phase = frac(秒 / 周期) ──
            object periodNode = g.AddPropertyNode(p0, new Vector2(-1900, -500));
            object periodSplit = g.AddNode("UnityEditor.ShaderGraph.SplitNode", new Vector2(-1650, -500));
            g.Connect(periodNode, 0, periodSplit, 0);
            object periodSafe = g.AddNode("UnityEditor.ShaderGraph.MaximumNode", new Vector2(-1400, -500));
            g.Connect(periodSplit, 1, periodSafe, 0);
            g.SetInputValue(periodSafe, 1, 1e-6f);
            object timeNode = g.AddPropertyNode(time, new Vector2(-1900, -650));
            object timeSplit = g.AddNode("UnityEditor.ShaderGraph.SplitNode", new Vector2(-1650, -650));
            g.Connect(timeNode, 0, timeSplit, 0);
            object turns = g.AddNode("UnityEditor.ShaderGraph.DivideNode", new Vector2(-1150, -600));
            g.Connect(timeSplit, 1, turns, 0);
            g.Connect(periodSafe, 2, turns, 1);
            object phase = g.AddNode("UnityEditor.ShaderGraph.FractionNode", new Vector2(-900, -600));
            g.Connect(turns, 2, phase, 0);
            object spinOn = g.AddNode("UnityEditor.ShaderGraph.StepNode", new Vector2(-1150, -400));
            g.SetInputValue(spinOn, 0, 1e-6f);
            g.Connect(periodSplit, 1, spinOn, 1);
            object spin = g.AddNode("UnityEditor.ShaderGraph.MultiplyNode", new Vector2(-650, -500));
            g.Connect(phase, 1, spin, 0);
            g.Connect(spinOn, 2, spin, 1);

            // ── 画像: 球の UV（継ぎ目の選択だけ Custom Function）→ Sample Texture 2D → 色 ──
            object position = g.AddNode("UnityEditor.ShaderGraph.PositionNode", new Vector2(-1400, -150), ("m_Space", "Object"));
            object uv = g.AddCustomFunction("CosmicSphereUv", NodesHlslPath, new Vector2(-450, -300),
                new[] { ("PositionOS", "Vector3"), ("Spin", "Float") }, new[] { ("UV", "Vector2") });
            g.Connect(position, 0, uv, 0);
            g.Connect(spin, 2, uv, 1);
            object sample = g.AddNode("UnityEditor.ShaderGraph.SampleTexture2DNode", new Vector2(-150, -300));
            g.Connect(g.AddPropertyNode(baseMap, new Vector2(-450, -450)), 0, sample, 1);
            g.Connect(uv, 2, sample, 2);
            object tint = g.AddNode("UnityEditor.ShaderGraph.MultiplyNode", new Vector2(150, -300));
            g.Connect(sample, 0, tint, 0);
            g.Connect(g.AddPropertyNode(baseColor, new Vector2(-150, -150)), 0, tint, 1);
            object albedo = g.AddNode("UnityEditor.ShaderGraph.SwizzleNode", new Vector2(400, -300), ("maskInput", "xyz"));
            g.Connect(tint, 2, albedo, 0);

            // ── 照明: 法線 N、視線 V、主光源の向き L ──
            object normalRaw = g.AddNode("UnityEditor.ShaderGraph.NormalVectorNode", new Vector2(-1650, 0), ("m_Space", "World"));
            object normal = g.AddNode("UnityEditor.ShaderGraph.NormalizeNode", new Vector2(-1400, 0));
            g.Connect(normalRaw, 0, normal, 0);
            // 視線: Unlit の Graph では View Direction ノードが論理視線にならないので、Custom Function（Radial の論理視線）を使う。
            object view = g.AddCustomFunction("CosmicLogicalView", NodesHlslPath, new Vector2(-1650, 150),
                new[] { ("PositionOS", "Vector3") }, new[] { ("ViewWS", "Vector3") });
            g.Connect(position, 0, view, 0);
            object keyNode = g.AddPropertyNode(keyLight, new Vector2(-1900, 350));
            object keyDirection = g.AddNode("UnityEditor.ShaderGraph.SwizzleNode", new Vector2(-1650, 300), ("maskInput", "xyz"));
            g.Connect(keyNode, 0, keyDirection, 0);
            object light = g.AddNode("UnityEditor.ShaderGraph.NormalizeNode", new Vector2(-1400, 300));
            g.Connect(keyDirection, 1, light, 0);
            object keySplit = g.AddNode("UnityEditor.ShaderGraph.SplitNode", new Vector2(-1650, 450));
            g.Connect(keyNode, 0, keySplit, 0);

            // mu0 = dot(N, L)、mu = saturate(dot(N, V))
            object mu0 = g.AddNode("UnityEditor.ShaderGraph.DotProductNode", new Vector2(-1100, 100));
            g.Connect(normal, 1, mu0, 0);
            g.Connect(light, 1, mu0, 1);
            object muDot = g.AddNode("UnityEditor.ShaderGraph.DotProductNode", new Vector2(-1100, 250));
            g.Connect(normal, 1, muDot, 0);
            g.Connect(view, 1, muDot, 1);
            object mu = g.AddNode("UnityEditor.ShaderGraph.SaturateNode", new Vector2(-850, 250));
            g.Connect(muDot, 2, mu, 0);

            // Lommel-Seeliger: ls = 2 max(mu0,0) / (max(mu0,0) + mu + 1e-4)（mu0 が負なら 0）
            object mu0Positive = g.AddNode("UnityEditor.ShaderGraph.MaximumNode", new Vector2(-850, 100));
            g.Connect(mu0, 2, mu0Positive, 0);
            g.SetInputValue(mu0Positive, 1, 0f);
            object numerator = g.AddNode("UnityEditor.ShaderGraph.MultiplyNode", new Vector2(-600, 50));
            g.Connect(mu0Positive, 2, numerator, 0);
            g.SetInputValue(numerator, 1, 2f);
            object sum = g.AddNode("UnityEditor.ShaderGraph.AddNode", new Vector2(-600, 200));
            g.Connect(mu0Positive, 2, sum, 0);
            g.Connect(mu, 1, sum, 1);
            object denominator = g.AddNode("UnityEditor.ShaderGraph.AddNode", new Vector2(-350, 200));
            g.Connect(sum, 2, denominator, 0);
            g.SetInputValue(denominator, 1, 1e-4f);
            object ls = g.AddNode("UnityEditor.ShaderGraph.DivideNode", new Vector2(-100, 100));
            g.Connect(numerator, 2, ls, 0);
            g.Connect(denominator, 2, ls, 1);
            object lsHalf = g.AddNode("UnityEditor.ShaderGraph.MultiplyNode", new Vector2(150, 100));
            g.Connect(ls, 2, lsHalf, 0);
            g.SetInputValue(lsHalf, 1, 0.5f);

            // diffuse = lerp(saturate(mu0), ls * 0.5, 0.6)
            object lambert = g.AddNode("UnityEditor.ShaderGraph.SaturateNode", new Vector2(-850, 350));
            g.Connect(mu0, 2, lambert, 0);
            object diffuse = g.AddNode("UnityEditor.ShaderGraph.LerpNode", new Vector2(400, 150));
            g.Connect(lambert, 1, diffuse, 0);
            g.Connect(lsHalf, 2, diffuse, 1);
            g.SetInputValue(diffuse, 2, 0.6f);

            // 光 = 強さ(KeyLight.w) * diffuse + 環境光、色 = albedo * 光 * 1.35
            object lit = g.AddNode("UnityEditor.ShaderGraph.MultiplyNode", new Vector2(650, 150));
            g.Connect(keySplit, 4, lit, 0);
            g.Connect(diffuse, 3, lit, 1);
            object ambient = g.AddNode("UnityEditor.ShaderGraph.Vector3Node", new Vector2(650, 350));
            g.SetInputValues(ambient, 1, 0.012f, 0.013f, 0.016f);
            object light3 = g.AddNode("UnityEditor.ShaderGraph.AddNode", new Vector2(900, 200));
            g.Connect(lit, 2, light3, 0);
            g.Connect(ambient, 0, light3, 1);
            object shaded = g.AddNode("UnityEditor.ShaderGraph.MultiplyNode", new Vector2(1150, 0));
            g.Connect(albedo, 1, shaded, 0);
            g.Connect(light3, 2, shaded, 1);
            object exposure = g.AddNode("UnityEditor.ShaderGraph.MultiplyNode", new Vector2(1400, 0));
            g.Connect(shaded, 2, exposure, 0);
            g.SetInputValue(exposure, 1, 1.35f);
            g.Connect(exposure, 2, g.Block("SurfaceDescription.BaseColor"), 0);

            g.Write(MoonGraphPath);
            return MoonGraphPath;
        }

        /// <summary>グラフの「出力の端子」（ノードと出力の slot の組）。式の形でノードを繋ぐための薄い入れ物です。</summary>
        private readonly struct Port
        {
            public readonly object Node;
            public readonly int Slot;
            public Port(object node, int slot) { Node = node; Slot = slot; }
        }

        /// <summary>ノードを足して式の形で繋ぐ小さな補助（位置は並べるだけで意味を持たない）。</summary>
        private sealed class Wiring
        {
            private readonly GraphSampleBuilder m_G;
            private int m_Count;
            public Wiring(GraphSampleBuilder g) { m_G = g; }
            private Vector2 Next() { int i = m_Count++; return new Vector2(-1800 + (i % 14) * 260, -700 + (i / 14) * 150); }
            public object Node(string type, params (string, object)[] settings) => m_G.AddNode("UnityEditor.ShaderGraph." + type + "Node", Next(), settings);
            public Port Float(float value) { object n = Node("Vector1"); m_G.SetInputValue(n, 1, value); return new Port(n, 0); }
            public Port Vec3(float x, float y, float z) { object n = Node("Vector3"); m_G.SetInputValues(n, 1, x, y, z); return new Port(n, 0); }
            public Port Property(object property) => new Port(m_G.AddPropertyNode(property, Next()), 0);
            /// <summary>2 入力・出力が slot 2 のノード（Add・Subtract・Multiply・Divide・Dot・Maximum・Minimum・Power）。</summary>
            public Port Bin(string type, Port a, Port b) { object n = Node(type); Link(a, n, 0); Link(b, n, 1); return new Port(n, 2); }
            /// <summary>1 入力・出力が slot 1 のノード（Saturate・Normalize・Fraction・OneMinus）。</summary>
            public Port Un(string type, Port a) { object n = Node(type); Link(a, n, 0); return new Port(n, 1); }
            public Port Swizzle(Port a, string mask) { object n = Node("Swizzle", ("maskInput", mask)); Link(a, n, 0); return new Port(n, 1); }
            public Port Lerp(Port a, Port b, Port t) { object n = Node("Lerp"); Link(a, n, 0); Link(b, n, 1); Link(t, n, 2); return new Port(n, 3); }
            public Port Smoothstep(Port edge1, Port edge2, Port x) { object n = Node("Smoothstep"); Link(edge1, n, 0); Link(edge2, n, 1); Link(x, n, 2); return new Port(n, 3); }
            /// <summary>Split ノードの成分（0 = R … 3 = A）。</summary>
            public Port Channel(Port a, int index) { object n = Node("Split"); Link(a, n, 0); return new Port(n, 1 + index); }
            public void Link(Port from, object to, int toSlot) => m_G.Connect(from.Node, from.Slot, to, toSlot);
        }

        /// <summary>
        /// 地球（CosmicPlanetLit の kind 1）: URP Unlit、不透明。昼の画像、雲（流れる）、街明かり、海の照り返し、大気の縁を、
        /// Graph のノードで組みます（手書き版 CosmicPlanetSurface.hlsl と同じ式）。球の UV の継ぎ目の選択だけ Custom Function です。
        /// 画像は _BaseMap（昼）・_CloudMap・_LandMask・_NightMap。_CosmicP0: x = 自転の周期（秒）、y = 雲の追加の流れ（周/分）、
        /// z = 雲の不透明度、w = 街明かりの強さ。
        /// </summary>
        public static string AuthorEarth()
        {
            var g = GraphSampleBuilder.Create(new GraphSampleBuilder.TargetSettings("UniversalUnlitSubTarget", s_UnlitBlocks,
                ("surfaceType", "Opaque"), ("renderFace", "Front"), ("castShadows", false), ("receiveShadows", false)));
            g.SetShaderPath("Omni/CosmicScale/Graph");
            object baseMap = g.AddTexture2DProperty("Base Map", "_BaseMap");
            object nightMap = g.AddTexture2DProperty("Night Lights", "_NightMap");
            object cloudMap = g.AddTexture2DProperty("Clouds", "_CloudMap");
            object landMask = g.AddTexture2DProperty("Land Mask", "_LandMask");
            object baseColor = g.AddVector4Property("Color", "_BaseColor", Vector4.one);
            object p0 = g.AddVector4Property("Parameters 0", "_CosmicP0", Vector4.zero);
            g.AddVector4Property("Body (index, kind, seed, -)", "_CosmicBody", Vector4.zero);
            g.AddVector4Property("Parameters 1", "_CosmicP1", Vector4.zero);
            g.AddVector4Property("Parameters 2", "_CosmicP2", Vector4.zero);
            g.AddVector4Property("Parameters 3", "_CosmicP3", Vector4.zero);
            object keyLight = g.AddVector4Property("Key Light", "_CosmicKeyLight", new Vector4(0f, 1f, 0f, 1f));
            object time = g.AddVector4Property("Time", "_CosmicTime", Vector4.zero);
            g.SetGlobal(keyLight);
            g.SetGlobal(time);
            var w = new Wiring(g);

            // ── 自転と雲の流れ ──
            Port p0Value = w.Property(p0);
            Port period = w.Channel(p0Value, 0);
            Port cloudFlow = w.Channel(p0Value, 1);
            Port cloudOpacity = w.Channel(p0Value, 2);
            Port nightStrength = w.Channel(p0Value, 3);
            Port seconds = w.Channel(w.Property(time), 0);
            object spinStep = w.Node("Step");
            g.SetInputValue(spinStep, 0, 1e-6f);
            w.Link(period, spinStep, 1);
            var spinOn = new Port(spinStep, 2);
            Port safePeriod = w.Bin("Maximum", period, w.Float(1e-6f));
            Port spin = w.Bin("Multiply", w.Un("Fraction", w.Bin("Divide", seconds, safePeriod)), spinOn);

            // ── 球の UV（継ぎ目の選択だけ Custom Function）──
            object position = g.AddNode("UnityEditor.ShaderGraph.PositionNode", new Vector2(-1900, 600), ("m_Space", "Object"));
            object uvFunction = g.AddCustomFunction("CosmicSphereUv", NodesHlslPath, new Vector2(-1600, 600),
                new[] { ("PositionOS", "Vector3"), ("Spin", "Float") }, new[] { ("UV", "Vector2") });
            g.Connect(position, 0, uvFunction, 0);
            w.Link(spin, uvFunction, 1);
            var uv = new Port(uvFunction, 2);

            // 雲の UV = (uv.x - frac(秒 × P0.y / 60), uv.y)
            Port cloudShift = w.Un("Fraction", w.Bin("Divide", w.Bin("Multiply", seconds, cloudFlow), w.Float(60f)));
            object shiftVector = w.Node("Vector2");
            w.Link(w.Bin("Multiply", cloudShift, w.Float(-1f)), shiftVector, 1);
            g.SetInputValue(shiftVector, 2, 0f);
            Port cloudUv = w.Bin("Add", uv, new Port(shiftVector, 0));

            // ── 画像 ──
            Port Sample(object map, Port coordinate)
            {
                object sample = w.Node("SampleTexture2D");
                w.Link(w.Property(map), sample, 1);
                w.Link(coordinate, sample, 2);
                return new Port(sample, 0);
            }
            Port albedo = w.Swizzle(w.Bin("Multiply", Sample(baseMap, uv), w.Property(baseColor)), "xyz");
            Port land = w.Channel(Sample(landMask, uv), 0);
            Port cloud = w.Un("Saturate", w.Bin("Multiply", w.Channel(Sample(cloudMap, cloudUv), 0), cloudOpacity));
            Port nightLights = w.Swizzle(Sample(nightMap, uv), "xyz");

            // ── 照明の入力: N、V、L、強さ I、mu0 = dot(N, L)、mu = saturate(dot(N, V)) ──
            object normalRaw = g.AddNode("UnityEditor.ShaderGraph.NormalVectorNode", new Vector2(-1900, 800), ("m_Space", "World"));
            Port normal = w.Un("Normalize", new Port(normalRaw, 0));
            // 視線: Unlit の Graph では View Direction ノードが論理視線にならないので、Custom Function（Radial の論理視線）を使う。
            object viewFunction = g.AddCustomFunction("CosmicLogicalView", NodesHlslPath, new Vector2(-1900, 950),
                new[] { ("PositionOS", "Vector3") }, new[] { ("ViewWS", "Vector3") });
            g.Connect(position, 0, viewFunction, 0);
            var view = new Port(viewFunction, 1);
            Port key = w.Property(keyLight);
            Port light = w.Un("Normalize", w.Swizzle(key, "xyz"));
            Port intensity = w.Channel(key, 3);
            Port mu0 = w.Bin("DotProduct", normal, light);
            Port mu = w.Un("Saturate", w.Bin("DotProduct", normal, view));
            Port lambert = w.Un("Saturate", mu0);

            // ── 昼の面: 霞を screen 合成（1 - (1 - albedo)(1 - haze)）、雲で白へ ──
            Port haze = w.Vec3(0.02f, 0.045f, 0.12f);
            Port hazed = w.Un("OneMinus", w.Bin("Multiply", w.Un("OneMinus", albedo), w.Un("OneMinus", haze)));
            Port surface = w.Lerp(hazed, w.Vec3(0.92f, 0.93f, 0.95f), cloud);

            // ── 海の照り返し ──
            Port water = w.Bin("Multiply", w.Un("Saturate", w.Un("OneMinus", land)), w.Un("OneMinus", cloud));
            Port halfVector = w.Un("Normalize", w.Bin("Add", light, view));
            Port specular = w.Bin("Power", w.Un("Saturate", w.Bin("DotProduct", normal, halfVector)), w.Float(200f));
            Port glintRaw = w.Bin("Multiply", w.Bin("Multiply", w.Bin("Multiply", water, w.Float(0.02f * 202f / (2f * Mathf.PI))), specular), lambert);
            Port glint = w.Bin("Minimum", glintRaw, w.Float(0.6f));

            // ── 夜の街明かり ──
            Port night = w.Bin("Multiply", w.Smoothstep(w.Float(0.08f), w.Float(-0.12f), mu0),
                w.Un("OneMinus", w.Bin("Multiply", cloud, w.Float(0.8f))));
            Port lights = w.Bin("Multiply", w.Bin("Multiply", nightLights, nightStrength), night);

            // ── 大気の縁 ──
            Port rim = w.Bin("Multiply", w.Bin("Power", w.Un("OneMinus", mu), w.Float(4f)),
                w.Un("Saturate", w.Bin("Add", mu0, w.Float(0.15f))));
            Port rimColor = w.Bin("Multiply", w.Vec3(0.10f, 0.24f, 0.60f), w.Bin("Multiply", w.Bin("Multiply", intensity, rim), w.Float(0.35f)));

            // 色 = 面 × (I·saturate(mu0) + 環境光) + I·glint + 街明かり + 縁
            Port diffuse = w.Bin("Add", w.Bin("Multiply", intensity, lambert), w.Vec3(0.012f, 0.013f, 0.016f));
            Port color = w.Bin("Add", w.Bin("Add", w.Bin("Add", w.Bin("Multiply", surface, diffuse),
                w.Bin("Multiply", intensity, glint)), lights), rimColor);
            w.Link(color, g.Block("SurfaceDescription.BaseColor"), 0);
            g.Write(EarthGraphPath);
            return EarthGraphPath;
        }

        /// <summary>
        /// ガス惑星（木星・海王星・土星）: URP Unlit、不透明。帯・流れ・渦の大気は手続き生成（数百行のノイズ）なので、手書き版と共有する
        /// 部品を Custom Function ノード 1 つで呼び（HLSL の資産を Graph から使う見本）、周縁減光・明暗境界・かすみの照明は
        /// Graph のノードで組みます（手書き版 CosmicGasGiantSurface.hlsl と同じ式）。_CosmicBody: y = 種類、z = シード。
        /// _CosmicP0: x = 自転の周期、y = 流れの強さ、z = リセットの周期、w = 巨大渦の周期。
        /// </summary>
        public static string AuthorGasGiant()
        {
            var g = GraphSampleBuilder.Create(new GraphSampleBuilder.TargetSettings("UniversalUnlitSubTarget", s_UnlitBlocks,
                ("surfaceType", "Opaque"), ("renderFace", "Front"), ("castShadows", false), ("receiveShadows", false)));
            g.SetShaderPath("Omni/CosmicScale/Graph");
            g.AddTexture2DProperty("Base Map", "_BaseMap");
            g.AddVector4Property("Color", "_BaseColor", Vector4.one);
            object body = g.AddVector4Property("Body (index, kind, seed, -)", "_CosmicBody", Vector4.zero);
            object p0 = g.AddVector4Property("Parameters 0", "_CosmicP0", Vector4.zero);
            g.AddVector4Property("Parameters 1", "_CosmicP1", Vector4.zero);
            g.AddVector4Property("Parameters 2", "_CosmicP2", Vector4.zero);
            g.AddVector4Property("Parameters 3", "_CosmicP3", Vector4.zero);
            object keyLight = g.AddVector4Property("Key Light", "_CosmicKeyLight", new Vector4(0f, 1f, 0f, 1f));
            object time = g.AddVector4Property("Time", "_CosmicTime", Vector4.zero);
            g.SetGlobal(keyLight);
            g.SetGlobal(time);
            var w = new Wiring(g);

            // ── 大気の色とかすみの色（Custom Function）──
            object position = g.AddNode("UnityEditor.ShaderGraph.PositionNode", new Vector2(-1900, 600), ("m_Space", "Object"));
            object atmosphere = g.AddCustomFunction("CosmicGasGiantAlbedo", GasGiantNodesHlslPath, new Vector2(-1500, 600),
                new[] { ("PositionOS", "Vector3"), ("Seconds", "Float"), ("Body", "Vector4"), ("P0", "Vector4") },
                new[] { ("Albedo", "Vector3"), ("Haze", "Vector3") });
            g.Connect(position, 0, atmosphere, 0);
            w.Link(w.Channel(w.Property(time), 0), atmosphere, 1);
            w.Link(w.Property(body), atmosphere, 2);
            w.Link(w.Property(p0), atmosphere, 3);
            var albedo = new Port(atmosphere, 4);
            var hazeColor = new Port(atmosphere, 5);

            // ── 照明の入力: N、V、L、強さ I、mu0 = dot(N, L)、mu = saturate(dot(N, V)) ──
            object normalRaw = g.AddNode("UnityEditor.ShaderGraph.NormalVectorNode", new Vector2(-1900, 800), ("m_Space", "World"));
            Port normal = w.Un("Normalize", new Port(normalRaw, 0));
            // 視線との内積 mu: Unlit の Graph では View Direction ノードが論理視線にならない（Lit だけ変換器が差し替える）ので、
            // Radial の論理視線（物体空間の位置から求める）と法線の内積を Custom Function で求める。
            object muFunction = g.AddCustomFunction("CosmicLogicalMu", GasGiantNodesHlslPath, new Vector2(-1400, 1100),
                new[] { ("PositionOS", "Vector3"), ("NormalWS", "Vector3") }, new[] { ("Mu", "Float") });
            g.Connect(position, 0, muFunction, 0);
            w.Link(normal, muFunction, 1);
            Port key = w.Property(keyLight);
            Port light = w.Un("Normalize", w.Swizzle(key, "xyz"));
            Port intensity = w.Channel(key, 3);
            Port mu0 = w.Bin("DotProduct", normal, light);
            var mu = new Port(muFunction, 2);

            // 周縁減光 limb = 0.55 + 0.45 mu^0.35、明暗境界 diffuse = smoothstep(-0.08, 0.25, mu0) × saturate(0.85 mu0 + 0.15)
            Port limb = w.Bin("Add", w.Float(0.55f), w.Bin("Multiply", w.Float(0.45f), w.Bin("Power", mu, w.Float(0.35f))));
            Port diffuse = w.Bin("Multiply", w.Smoothstep(w.Float(-0.08f), w.Float(0.25f), mu0),
                w.Un("Saturate", w.Bin("Add", w.Bin("Multiply", mu0, w.Float(0.85f)), w.Float(0.15f))));
            // かすみ = 色 × (1 - mu)^3 × saturate(mu0 + 0.2)
            Port haze = w.Bin("Multiply", w.Bin("Multiply", hazeColor, w.Bin("Power", w.Un("OneMinus", mu), w.Float(3f))),
                w.Un("Saturate", w.Bin("Add", mu0, w.Float(0.2f))));

            // 色 = albedo × (diffuse × limb × I + 0.012) + かすみ × I × 0.4
            Port lit = w.Bin("Add", w.Bin("Multiply", w.Bin("Multiply", diffuse, limb), intensity), w.Float(0.012f));
            Port color = w.Bin("Add", w.Bin("Multiply", albedo, lit), w.Bin("Multiply", haze, w.Bin("Multiply", intensity, w.Float(0.4f))));
            w.Link(color, g.Block("SurfaceDescription.BaseColor"), 0);
            g.Write(GasGiantGraphPath);
            return GasGiantGraphPath;
        }
    }
}
