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

        private static readonly string[] s_UnlitBlocks =
        {
            "VertexDescription.Position", "VertexDescription.Normal", "VertexDescription.Tangent",
            "SurfaceDescription.BaseColor", "SurfaceDescription.Alpha",
        };

        [MenuItem("Window/Omni Development/Verification/Author CosmicScale Shader Graphs")]
        private static void AuthorMenu() => Debug.Log(AuthorAll());

        public static string AuthorAll()
        {
            var authored = new List<string> { AuthorMoon() };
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
            object viewRaw = g.AddNode("UnityEditor.ShaderGraph.ViewDirectionNode", new Vector2(-1650, 150), ("m_Space", "World"));
            object view = g.AddNode("UnityEditor.ShaderGraph.NormalizeNode", new Vector2(-1400, 150));
            g.Connect(viewRaw, 0, view, 0);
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
    }
}
