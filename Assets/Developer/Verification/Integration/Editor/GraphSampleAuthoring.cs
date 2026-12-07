using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Shader Graph の見本（<see cref="Folder"/>）をコードから作ります（開発環境専用。生成物はコミットし、利用者の環境では実行しません）。
    /// 重い処理（光線追跡など）は Custom Function ノード（File）の HLSL に置き、Graph は入力のノードとプロパティを繋ぐだけにします。
    /// 利用者は Graph を開いて、どの値がどこから来るか（物体空間の位置、カメラ、画面、深度、時間）を見られます。
    /// </summary>
    internal static class GraphSampleAuthoring
    {
        public static readonly string Folder = "Assets/Developer/Verification/Core/Shaders/GraphSamples";
        public static readonly string BlackHoleGraphPath = Folder + "/OmniGraphBlackHole.shadergraph";
        public static readonly string BlackHoleHlslPath = Folder + "/OmniGraphBlackHole.hlsl";
        public static readonly string NebulaGraphPath = Folder + "/OmniGraphNebula.shadergraph";
        public static readonly string NebulaHlslPath = Folder + "/OmniGraphNebula.hlsl";
        public static readonly string StarGraphPath = Folder + "/OmniGraphStar.shadergraph";
        public static readonly string StarHlslPath = Folder + "/OmniGraphStar.hlsl";
        public static readonly string PlanetGraphPath = Folder + "/OmniGraphPlanet.shadergraph";
        public static readonly string PlanetHlslPath = Folder + "/OmniGraphPlanet.hlsl";
        /// <summary>見本の値の出どころ（CosmicScale の手書き版の材質。値をそろえて比べるため）。</summary>
        public const string CosmicMaterials = "Assets/Omni/Demos/CosmicScale/Materials";
        /// <summary>CosmicScale の演出用の主光源（CosmicScaleDirector.KeyLightDirection と強さ 1.05）。</summary>
        public static readonly Vector4 KeyLight = new Vector4(-0.78f, 0.42f, -0.46f, 0f).normalized + new Vector4(0f, 0f, 0f, 1.05f);
        public static readonly string DepthMarchGraphPath = Folder + "/OmniGraphDepthMarch.shadergraph";
        public static readonly string DepthMarchHlslPath = Folder + "/OmniGraphDepthMarch.hlsl";

        /// <summary>全画面の深度の見本の値（世界空間、メートル）。Radial の線形の範囲（100 m）の中に置きます。</summary>
        public static readonly Vector4 DepthMarchSphere = new Vector4(0f, 1.2f, 0f, 1.2f);
        public static readonly Vector4 DepthMarchTorus = new Vector4(0f, 1.2f, 0f, 2.2f);
        public static readonly Vector4 DepthMarchLook = new Vector4(0.35f, 128f, 1000f, 0f);

        /// <summary>見本のブラックホールの値（CosmicScale のはくちょう座A と同じ）。</summary>
        public static readonly Vector4 BlackHoleShape = new Vector4(15f, 3f, 8.5f, 0f);
        public static readonly Vector4 BlackHoleDisk = new Vector4(7000f, 0.9f, 73f, 5f);
        public static readonly Vector4 BlackHoleRing = new Vector4(0f, 0f, 0f, 6f);
        public static readonly Vector4 BlackHoleLook = new Vector4(1f, 5f, 6f, 280f);

        private static void AuthorMenu() => Debug.Log(AuthorAll());

        /// <summary>全ての見本の Graph を作り直します。</summary>
        public static string AuthorAll()
        {
            var authored = new List<string> { AuthorBlackHole(), AuthorNebula(), AuthorStar(), AuthorPlanet(), AuthorDepthMarch() };
            AssetDatabase.SaveAssets();
            return "Authored Shader Graph samples: " + string.Join(", ", authored);
        }

        /// <summary>
        /// ブラックホール: URP Unlit、透明（Premultiply）、裏面を描く（カメラが境界の球の中に入っても描けるように）、深度は書かない。
        /// </summary>
        public static string AuthorBlackHole()
        {
            var g = GraphSampleBuilder.Create(new GraphSampleBuilder.TargetSettings(
                "UniversalUnlitSubTarget",
                new[]
                {
                    "VertexDescription.Position", "VertexDescription.Normal", "VertexDescription.Tangent",
                    "SurfaceDescription.BaseColor", "SurfaceDescription.Alpha",
                },
                ("surfaceType", "Transparent"),
                ("alphaMode", "Premultiply"),
                ("renderFace", "Back"),
                ("zWriteControl", "ForceDisabled"),
                ("zTestMode", "LEqual"),
                ("castShadows", false),
                ("receiveShadows", false)));

            object shape = g.AddVector4Property("Shape", "_Shape", BlackHoleShape);
            object disk = g.AddVector4Property("Disk", "_Disk", BlackHoleDisk);
            object ring = g.AddVector4Property("Ring", "_Ring", BlackHoleRing);
            object look = g.AddVector4Property("Look", "_Look", BlackHoleLook);
            object fixedTime = g.AddFloatProperty("Fixed Time", "_FixedTime", -1f);

            object position = g.AddNode("UnityEditor.ShaderGraph.PositionNode", new Vector2(-1100, -300), ("m_Space", "Object"));
            object camera = g.AddNode("UnityEditor.ShaderGraph.CameraNode", new Vector2(-1350, -100));
            object toObject = g.AddNode("UnityEditor.ShaderGraph.TransformNode", new Vector2(-1100, -100),
                ("conversion", GraphSampleBuilder.Conversion("World", "Object")), ("conversionType", "Position"));
            object screen = g.AddNode("UnityEditor.ShaderGraph.ScreenPositionNode", new Vector2(-1100, 100), ("mode", "Default"));
            object depth = g.AddNode("UnityEditor.ShaderGraph.SceneDepthNode", new Vector2(-1100, 250), ("depthSamplingMode", "Raw"));
            object time = g.AddNode("UnityEditor.ShaderGraph.TimeNode", new Vector2(-1100, 400));
            object shapeNode = g.AddPropertyNode(shape, new Vector2(-1100, 550));
            object diskNode = g.AddPropertyNode(disk, new Vector2(-1100, 620));
            object ringNode = g.AddPropertyNode(ring, new Vector2(-1100, 690));
            object lookNode = g.AddPropertyNode(look, new Vector2(-1100, 760));
            object fixedTimeNode = g.AddPropertyNode(fixedTime, new Vector2(-1100, 830));
            object function = g.AddCustomFunction("OmniGraphBlackHole", BlackHoleHlslPath, new Vector2(-600, 100),
                new[]
                {
                    ("PositionOS", "Vector3"), ("CameraOS", "Vector3"), ("ScreenUV", "Vector2"), ("SceneRawDepth", "Float"),
                    ("Time", "Float"), ("Shape", "Vector4"), ("Disk", "Vector4"), ("Ring", "Vector4"), ("Look", "Vector4"),
                    ("FixedTime", "Float"),
                },
                new[] { ("Color", "Vector3"), ("Alpha", "Float") });

            g.Connect(position, 0, function, 0);
            g.Connect(camera, 0, toObject, 0);
            g.Connect(toObject, 1, function, 1);
            g.Connect(screen, 0, function, 2);
            g.Connect(depth, 1, function, 3);
            g.Connect(time, 0, function, 4);
            g.Connect(shapeNode, 0, function, 5);
            g.Connect(diskNode, 0, function, 6);
            g.Connect(ringNode, 0, function, 7);
            g.Connect(lookNode, 0, function, 8);
            g.Connect(fixedTimeNode, 0, function, 9);
            g.Connect(function, 10, g.Block("SurfaceDescription.BaseColor"), 0);
            g.Connect(function, 11, g.Block("SurfaceDescription.Alpha"), 0);
            g.Write(BlackHoleGraphPath);
            return BlackHoleGraphPath;
        }

        private static readonly string[] s_UnlitBlocks =
        {
            "VertexDescription.Position", "VertexDescription.Normal", "VertexDescription.Tangent",
            "SurfaceDescription.BaseColor", "SurfaceDescription.Alpha",
        };

        private static Material CosmicMaterial(string name)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(CosmicMaterials + "/" + name + ".mat");
            if (material == null) throw new System.IO.FileNotFoundException("CosmicScale の材質がありません。", CosmicMaterials + "/" + name + ".mat");
            return material;
        }

        /// <summary>星雲（環状星雲）: URP Unlit、透明（Premultiply）、裏面を描く、深度は書かない。値は CosmicScale の Ring と同じ。</summary>
        public static string AuthorNebula()
        {
            Material ring = CosmicMaterial("Ring");
            Vector4 p3 = ring.GetVector("_CosmicP3");
            var g = GraphSampleBuilder.Create(new GraphSampleBuilder.TargetSettings("UniversalUnlitSubTarget", s_UnlitBlocks,
                ("surfaceType", "Transparent"), ("alphaMode", "Premultiply"), ("renderFace", "Back"),
                ("zWriteControl", "ForceDisabled"), ("zTestMode", "LEqual"), ("castShadows", false), ("receiveShadows", false)));
            object color0 = g.AddVector4Property("Color0", "_Color0", ring.GetVector("_CosmicP0"));
            object color1 = g.AddVector4Property("Color1", "_Color1", ring.GetVector("_CosmicP1"));
            object shape = g.AddVector4Property("Ring", "_Ring", ring.GetVector("_CosmicP2"));
            object look = g.AddVector4Property("Look", "_Look",
                new Vector4(p3.x, ring.GetVector("_CosmicBody").z, 32f * Mathf.Max(p3.w, 0.25f), 0f));
            object position = g.AddNode("UnityEditor.ShaderGraph.PositionNode", new Vector2(-1100, -300), ("m_Space", "Object"));
            object camera = g.AddNode("UnityEditor.ShaderGraph.CameraNode", new Vector2(-1350, -100));
            object toObject = g.AddNode("UnityEditor.ShaderGraph.TransformNode", new Vector2(-1100, -100),
                ("conversion", GraphSampleBuilder.Conversion("World", "Object")), ("conversionType", "Position"));
            object screen = g.AddNode("UnityEditor.ShaderGraph.ScreenPositionNode", new Vector2(-1100, 100), ("mode", "Default"));
            object time = g.AddNode("UnityEditor.ShaderGraph.TimeNode", new Vector2(-1100, 250));
            object function = g.AddCustomFunction("OmniGraphNebula", NebulaHlslPath, new Vector2(-600, 100),
                new[]
                {
                    ("PositionOS", "Vector3"), ("CameraOS", "Vector3"), ("ScreenUV", "Vector2"), ("Time", "Float"),
                    ("Color0", "Vector4"), ("Color1", "Vector4"), ("Ring", "Vector4"), ("Look", "Vector4"),
                },
                new[] { ("Color", "Vector3"), ("Alpha", "Float") });
            g.Connect(position, 0, function, 0);
            g.Connect(camera, 0, toObject, 0);
            g.Connect(toObject, 1, function, 1);
            g.Connect(screen, 0, function, 2);
            g.Connect(time, 0, function, 3);
            g.Connect(g.AddPropertyNode(color0, new Vector2(-1100, 400)), 0, function, 4);
            g.Connect(g.AddPropertyNode(color1, new Vector2(-1100, 470)), 0, function, 5);
            g.Connect(g.AddPropertyNode(shape, new Vector2(-1100, 540)), 0, function, 6);
            g.Connect(g.AddPropertyNode(look, new Vector2(-1100, 610)), 0, function, 7);
            g.Connect(function, 8, g.Block("SurfaceDescription.BaseColor"), 0);
            g.Connect(function, 9, g.Block("SurfaceDescription.Alpha"), 0);
            g.Write(NebulaGraphPath);
            return NebulaGraphPath;
        }

        /// <summary>恒星の表面（太陽）: URP Unlit、不透明。値は CosmicScale の Sun と同じ。</summary>
        public static string AuthorStar()
        {
            Material sun = CosmicMaterial("Sun");
            var g = GraphSampleBuilder.Create(new GraphSampleBuilder.TargetSettings("UniversalUnlitSubTarget", s_UnlitBlocks,
                ("surfaceType", "Opaque"), ("renderFace", "Front"), ("castShadows", false), ("receiveShadows", false)));
            object s0 = g.AddVector4Property("Surface0", "_Surface0", sun.GetVector("_CosmicP0"));
            object s1 = g.AddVector4Property("Surface1", "_Surface1", sun.GetVector("_CosmicP1"));
            object s2 = g.AddVector4Property("Surface2", "_Surface2", sun.GetVector("_CosmicP2"));
            Vector4 p3 = sun.GetVector("_CosmicP3");
            object s3 = g.AddVector4Property("Surface3", "_Surface3", new Vector4(p3.x, sun.GetVector("_CosmicBody").z, 0f, 0f));
            object position = g.AddNode("UnityEditor.ShaderGraph.PositionNode", new Vector2(-1100, -300), ("m_Space", "Object"));
            object normal = g.AddNode("UnityEditor.ShaderGraph.NormalVectorNode", new Vector2(-1100, -150), ("m_Space", "World"));
            object view = g.AddNode("UnityEditor.ShaderGraph.ViewDirectionNode", new Vector2(-1100, 0), ("m_Space", "World"));
            object time = g.AddNode("UnityEditor.ShaderGraph.TimeNode", new Vector2(-1100, 150));
            object function = g.AddCustomFunction("OmniGraphStar", StarHlslPath, new Vector2(-600, 100),
                new[]
                {
                    ("PositionOS", "Vector3"), ("NormalWS", "Vector3"), ("ViewDirectionWS", "Vector3"), ("Time", "Float"),
                    ("Surface0", "Vector4"), ("Surface1", "Vector4"), ("Surface2", "Vector4"), ("Surface3", "Vector4"),
                },
                new[] { ("Color", "Vector3") });
            g.Connect(position, 0, function, 0);
            g.Connect(normal, 0, function, 1);
            g.Connect(view, 0, function, 2);
            g.Connect(time, 0, function, 3);
            g.Connect(g.AddPropertyNode(s0, new Vector2(-1100, 300)), 0, function, 4);
            g.Connect(g.AddPropertyNode(s1, new Vector2(-1100, 370)), 0, function, 5);
            g.Connect(g.AddPropertyNode(s2, new Vector2(-1100, 440)), 0, function, 6);
            g.Connect(g.AddPropertyNode(s3, new Vector2(-1100, 510)), 0, function, 7);
            g.Connect(function, 8, g.Block("SurfaceDescription.BaseColor"), 0);
            g.Write(StarGraphPath);
            return StarGraphPath;
        }

        /// <summary>
        /// 月: URP Unlit、不透明。UV を求める Custom Function → Sample Texture 2D → 照明の Custom Function の順に繋ぎます
        /// （Graph の中で、画像の標本化を普通のノードで行う見本）。画像は Material で割り当てます。
        /// </summary>
        public static string AuthorPlanet()
        {
            var g = GraphSampleBuilder.Create(new GraphSampleBuilder.TargetSettings("UniversalUnlitSubTarget", s_UnlitBlocks,
                ("surfaceType", "Opaque"), ("renderFace", "Front"), ("castShadows", false), ("receiveShadows", false)));
            object baseMap = g.AddTexture2DProperty("Base Map", "_BaseMap");
            object keyLight = g.AddVector4Property("Key Light", "_KeyLight", KeyLight);
            object position = g.AddNode("UnityEditor.ShaderGraph.PositionNode", new Vector2(-1300, -200), ("m_Space", "Object"));
            object uv = g.AddCustomFunction("OmniGraphSphereUv", PlanetHlslPath, new Vector2(-1050, -200),
                new[] { ("PositionOS", "Vector3") }, new[] { ("UV", "Vector2") });
            object sample = g.AddNode("UnityEditor.ShaderGraph.SampleTexture2DNode", new Vector2(-800, -200));
            object normal = g.AddNode("UnityEditor.ShaderGraph.NormalVectorNode", new Vector2(-800, 50), ("m_Space", "World"));
            object view = g.AddNode("UnityEditor.ShaderGraph.ViewDirectionNode", new Vector2(-800, 200), ("m_Space", "World"));
            object light = g.AddCustomFunction("OmniGraphMoonLight", PlanetHlslPath, new Vector2(-450, 0),
                new[] { ("Albedo", "Vector3"), ("NormalWS", "Vector3"), ("ViewDirectionWS", "Vector3"), ("KeyLight", "Vector4") },
                new[] { ("Color", "Vector3") });
            g.Connect(position, 0, uv, 0);
            g.Connect(g.AddPropertyNode(baseMap, new Vector2(-1050, -350)), 0, sample, 1);
            g.Connect(uv, 1, sample, 2);
            g.Connect(sample, 0, light, 0);
            g.Connect(normal, 0, light, 1);
            g.Connect(view, 0, light, 2);
            g.Connect(g.AddPropertyNode(keyLight, new Vector2(-800, 350)), 0, light, 3);
            g.Connect(light, 4, g.Block("SurfaceDescription.BaseColor"), 0);
            g.Write(PlanetGraphPath);
            return PlanetGraphPath;
        }

        /// <summary>
        /// 全画面の深度: URP Fullscreen、Depth Write を有効（Eye Depth）、深度の比較は LEqual、アルファ合成。
        /// 描画は Scene の部品（GraphSampleFullscreenPass）が、不透明物の後に全画面の三角形で行います。
        /// </summary>
        public static string AuthorDepthMarch()
        {
            const string blocks = "UnityEditor.Rendering.Fullscreen.ShaderGraph.FullscreenBlocks";
            var g = GraphSampleBuilder.Create(new GraphSampleBuilder.TargetSettings(
                "UniversalFullscreenSubTarget",
                new[] { "SurfaceDescription.BaseColor", "SurfaceDescription.Alpha", blocks + "/eyeDepth" },
                "fullscreenData",
                new (string, object)[]
                {
                    ("fullscreenMode", "FullScreen"),
                    ("blendMode", "Alpha"),
                    ("depthWrite", true),
                    ("depthWriteMode", "LinearEye"),
                    ("depthTestMode", "LessEqual"),
                }));

            object sphere = g.AddVector4Property("Sphere", "_Sphere", DepthMarchSphere);
            object torus = g.AddVector4Property("Torus", "_Torus", DepthMarchTorus);
            object look = g.AddVector4Property("Look", "_Look", DepthMarchLook);

            object screen = g.AddNode("UnityEditor.ShaderGraph.ScreenPositionNode", new Vector2(-1100, -200), ("mode", "Default"));
            object camera = g.AddNode("UnityEditor.ShaderGraph.CameraNode", new Vector2(-1100, 0));
            object time = g.AddNode("UnityEditor.ShaderGraph.TimeNode", new Vector2(-1100, 250));
            object sphereNode = g.AddPropertyNode(sphere, new Vector2(-1100, 400));
            object torusNode = g.AddPropertyNode(torus, new Vector2(-1100, 470));
            object lookNode = g.AddPropertyNode(look, new Vector2(-1100, 540));
            object function = g.AddCustomFunction("OmniGraphDepthMarch", DepthMarchHlslPath, new Vector2(-600, 100),
                new[]
                {
                    ("ScreenUV", "Vector2"), ("CameraPositionWS", "Vector3"), ("CameraForwardWS", "Vector3"), ("Time", "Float"),
                    ("Sphere", "Vector4"), ("Torus", "Vector4"), ("Look", "Vector4"),
                },
                new[] { ("Color", "Vector3"), ("Alpha", "Float"), ("EyeDepth", "Float") });

            g.Connect(screen, 0, function, 0);
            g.Connect(camera, 0, function, 1);
            g.Connect(camera, 1, function, 2);
            g.Connect(time, 0, function, 3);
            g.Connect(sphereNode, 0, function, 4);
            g.Connect(torusNode, 0, function, 5);
            g.Connect(lookNode, 0, function, 6);
            g.Connect(function, 7, g.Block("SurfaceDescription.BaseColor"), 0);
            g.Connect(function, 8, g.Block("SurfaceDescription.Alpha"), 0);
            g.Connect(function, 9, g.Block("SurfaceDescription.FullscreenEyeDepth"), 0);
            g.Write(DepthMarchGraphPath);
            return DepthMarchGraphPath;
        }
    }
}
