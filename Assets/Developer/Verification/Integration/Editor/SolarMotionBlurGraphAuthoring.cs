using UnityEditor;
using UnityEngine;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// SolarSystem のモーションブラーの Shader Graph(<see cref="GraphPath"/>)をコードから作ります(開発環境専用。生成物はコミットし、
    /// 利用者の環境では実行しません)。利用者が URP 標準の書き方だけで作る Fullscreen の Graph の見本で、Omni の変換器が
    /// Radial 版へ変換したときに、Scene Depth が物理の距離へ戻り、標準と同じように働くことを見せます。
    /// 計算は Custom Function(<see cref="HlslPath"/>)に置き、Graph は入力のノード(画面の位置、Scene Depth)と設定のプロパティを
    /// 繋ぐだけにします。元の色と動きの記録は HLSL の中で読みます(Shader Graph は Custom Function のファイルを URP Sample Buffer
    /// ノードの宣言より前に置くため、ノードの宣言に頼れない)。
    /// </summary>
    internal static class SolarMotionBlurGraphAuthoring
    {
        public static readonly string Folder = "Assets/Omni/Demos/SolarSystem/Shaders/Graphs";
        public static readonly string GraphPath = Folder + "/SolarMotionBlur.shadergraph";
        public static readonly string HlslPath = Folder + "/SolarMotionBlur.hlsl";
        /// <summary>設定の既定値: 強さ 0.35、動きの長さの上限 画面の 1.2%、標本数 12(SolarSystem の Volume と同じ)。</summary>
        public static readonly Vector4 DefaultSettings = new Vector4(0.35f, 0.012f, 12f, 0f);

        public static string AuthorAll()
        {
            string path = Author();
            AssetDatabase.SaveAssets();
            return "Authored SolarSystem motion blur Shader Graph: " + path;
        }

        /// <summary>
        /// URP Fullscreen、色を上書き(合成なし)、深度は書かない。描くのは不透明物と半透明物の後、ポストエフェクトの前。
        /// </summary>
        public static string Author()
        {
            var g = GraphSampleBuilder.Create(new GraphSampleBuilder.TargetSettings(
                "UniversalFullscreenSubTarget",
                new[] { "SurfaceDescription.BaseColor", "SurfaceDescription.Alpha" },
                "fullscreenData",
                new (string, object)[]
                {
                    ("fullscreenMode", "FullScreen"),
                    ("blendMode", "Disabled"),
                    ("depthWrite", false),
                    ("depthTestMode", "Disabled"),
                }));
            g.SetShaderPath("Omni Demos/SolarSystem");

            object settings = g.AddVector4Property("Settings", "_BlurSettings", DefaultSettings);

            // 画面の位置は既定(Default、0〜1 の UV)のまま使う。
            object screen = g.AddNode("UnityEditor.ShaderGraph.ScreenPositionNode", new Vector2(-1100, -200));
            object depth = g.AddNode("UnityEditor.ShaderGraph.SceneDepthNode", new Vector2(-1100, 300), ("depthSamplingMode", "Raw"));
            object settingsNode = g.AddPropertyNode(settings, new Vector2(-1100, 450));
            object function = g.AddCustomFunction("SolarMotionBlur", HlslPath, new Vector2(-600, 100),
                new[]
                {
                    ("UV", "Vector2"), ("CenterRawDepth", "Float"), ("Settings", "Vector4"),
                },
                new[] { ("Color", "Vector3"), ("Alpha", "Float") });

            g.Connect(screen, 0, function, 0);
            g.Connect(screen, 0, depth, 0);
            g.Connect(depth, 1, function, 1);
            g.Connect(settingsNode, 0, function, 2);
            g.Connect(function, 3, g.Block("SurfaceDescription.BaseColor"), 0);
            g.Connect(function, 4, g.Block("SurfaceDescription.Alpha"), 0);
            g.Write(GraphPath);
            return GraphPath;
        }
    }
}
