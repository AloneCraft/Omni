using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Development
{
    /// <summary>
    /// 配布物(UPM)に入れる、デモに依存しない小さな Scene を作ります。
    /// <list type="bullet">
    /// <item><description><see cref="QuickStartScene"/>: パッケージの Samples タブから取り込む使い方の例（数 MB 未満）。</description></item>
    /// </list>
    /// Assets/Omni の外（Assets/Omni/Development）に置く開発用の元で、配布物の書き出しが取り込みます。
    /// </summary>
    public static class OmniPackageSampleBuilder
    {
        public const string QuickStartFolder = "Assets/Omni/Development/Distribution/PackageSamples/QuickStart";
        public const string QuickStartScene = QuickStartFolder + "/QuickStart.unity";

        // (名前, 距離[m], 直径[m], 色, Materialのファイル名)。見かけの大きさが似るよう、直径は距離の約 1/5 です。
        // 最初の天体は球です（名前は以前「Cube 10 m」でした）。配布済みの Material の GUID を保つため、ファイル名は元のまま「Cube 10 m」から作ります。
        private static readonly (string Name, string Distance, string Diameter, Color Color, string MaterialName)[] s_QuickStartBodies =
        {
            ("Sphere 10 m", "10", "2", new Color(0.95f, 0.55f, 0.25f), "Cube 10 m"),
            ("Hill 10 km", "10000", "2000", new Color(0.35f, 0.7f, 0.4f), "Hill 10 km"),
            ("Moon-sized 1 million km", "1000000000", "200000000", new Color(0.75f, 0.75f, 0.8f), "Moon-sized 1 million km"),
            ("Star-sized 1 light year", "9460730472580800", "1892146094516160", new Color(1.0f, 0.85f, 0.4f), "Star-sized 1 light year"),
        };

        private static void BuildMenu() => Debug.Log(Build());

        public static string Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Play Mode を終えてから実行してください。");
            }

            SceneSetup[] previous = EditorSceneManager.GetSceneManagerSetup();
            bool restore = previous.Length > 0 && previous.All(setup => !string.IsNullOrEmpty(setup.path));
            try
            {
                BuildQuickStart();
            }
            finally
            {
                if (restore)
                {
                    EditorSceneManager.RestoreSceneManagerSetup(previous);
                }
            }

            return "Built package sample scenes: " + QuickStartScene;
        }

        private static void BuildQuickStart()
        {
            EnsureFolder(QuickStartFolder);
            EnsureFolder(QuickStartFolder + "/Materials");
            string previousGuid = AssetDatabase.AssetPathToGUID(QuickStartScene);
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            CreateLight();
            Camera camera = CreateCamera(Vector3.zero, new Vector3(0f, 0f, 1f), 0.1f, 1.0e18f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.01f, 0.012f, 0.02f);

            var root = new GameObject("Bodies");
            foreach ((string name, string distance, string diameter, Color color, string materialName) in s_QuickStartBodies)
            {
                Material material = LitMaterial(QuickStartFolder + "/Materials/" + SafeName(materialName) + ".mat", color);
                CreateLogicalSphere(root.transform, name, distance, diameter, material);
            }

            Save(scene, QuickStartScene, previousGuid);
            File.WriteAllText(
                Path.GetFullPath(QuickStartFolder + "/README.md"), QuickStartReadme(), new System.Text.UTF8Encoding(false));
            AssetDatabase.ImportAsset(QuickStartFolder + "/README.md");
        }

        private static string QuickStartReadme()
        {
            return "# Omni Quick Start\n" +
                   "\n" +
                   "This sample shows what Omni is for: one scene whose objects sit at very different distances and sizes,\n" +
                   "from a 2 m sphere 10 m away to a star-sized sphere one light year away.\n" +
                   "\n" +
                   "1. Open `QuickStart.unity`. The project must use the Universal Render Pipeline.\n" +
                   "2. The camera already has a `RadialCamera`. In the standard rendering state the far bodies do not\n" +
                   "   draw correctly, because their positions are far outside what a single-precision renderer can hold.\n" +
                   "3. In the Scene View guide, select **Show me the Omni overlay**. Open the highlighted Omni Manager\n" +
                   "   control and choose **Logarithmic Rendering**. The bodies now draw at their true distances and\n" +
                   "   apparent sizes. If all overlays are hidden, turn on **Show Overlays** in the Scene View Overlays menu.\n" +
                   "4. Each body has an `Omni/Logical Transform`: its position and scale are exact fixed-point values,\n" +
                   "   and the Unity Transform is only a finite proxy for display. After comparing the near and far\n" +
                   "   objects, choose **Standard Rendering** in Omni Manager to switch back.\n" +
                   "\n" +
                   "The Asset Store demos (EarthToMoon, SolarSystem, CosmicScale) are available as\n" +
                   "`Omni-Demos-<version>.unitypackage`. Install the matching `com.omni.rendering.experimental` UPM package\n" +
                   "alongside Omni Core, then import the demo package through **Assets > Import Package > Custom Package**.\n" +
                   "Open the demos under `Assets/Samples/Omni/<version>/Demos`.\n" +
                   "\n" +
                   "Open `Packages/com.omni.rendering/Verification/Hub.unity` to check your project's rendering paths.\n";
        }

        private static void CreateLogicalSphere(Transform parent, string name, string distance, string diameter, Material material)
        {
            var owner = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            owner.name = name;
            Object.DestroyImmediate(owner.GetComponent<Collider>());
            owner.GetComponent<Renderer>().sharedMaterial = material;
            // Logical Transform は SetParent より先に付けます（祖先の検査ダイアログを出さないため）。
            var pose = owner.AddComponent<Omni.Logical.Transform>();
            owner.transform.SetParent(parent, false);
            pose.LocalPosition = new Omni.Logical.Vector3(Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, Parse(distance));
            pose.LocalScale = new Omni.Logical.Vector3(Parse(diameter), Parse(diameter), Parse(diameter));
            pose.SyncUnityTransform();
        }

        private static Omni.Logical.Scalar Parse(string text)
        {
            if (!Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar result))
            {
                throw new FormatException("Logical の十進数として読めません: " + text);
            }

            return result;
        }

        private static Camera CreateCamera(Vector3 position, Vector3 focus, float near, float far)
        {
            var owner = new GameObject("Main Camera") { tag = "MainCamera" };
            Camera camera = owner.AddComponent<Camera>();
            camera.nearClipPlane = near;
            camera.farClipPlane = far;
            camera.fieldOfView = 60f;
            camera.allowHDR = true;
            owner.transform.position = position;
            owner.transform.rotation = focus == position
                ? Quaternion.identity
                : Quaternion.LookRotation(focus - position, Vector3.up);
            RadialCamera.GetOrAdd(camera);
            return camera;
        }

        private static void CreateLight()
        {
            var sun = new GameObject("Directional Light");
            Light light = sun.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            light.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(48f, -32f, 0f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.18f, 0.2f, 0.24f, 1f);
        }

        private static void Primitive(Transform parent, PrimitiveType type, string name, Vector3 position, Vector3 scale, Material material)
        {
            GameObject owner = GameObject.CreatePrimitive(type);
            owner.name = name;
            Object.DestroyImmediate(owner.GetComponent<Collider>());
            owner.transform.SetParent(parent, false);
            owner.transform.localPosition = position;
            owner.transform.localScale = scale;
            owner.GetComponent<Renderer>().sharedMaterial = material;
        }

        private static Material LitMaterial(string path, Color color)
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit")
                ?? throw new InvalidOperationException("URP の Lit シェーダーがありません。");
            var generated = new Material(lit) { name = Path.GetFileNameWithoutExtension(path) };
            generated.SetColor("_BaseColor", color);
            generated.SetFloat("_Smoothness", 0.25f);
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(generated, path);
                return generated;
            }

            // 既存の Material は GUID を保ったまま、値を作り直します。
            EditorUtility.CopySerialized(generated, existing);
            Object.DestroyImmediate(generated);
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssetIfDirty(existing);
            return existing;
        }

        private static string SafeName(string name)
        {
            return string.Concat(name.Select(character => char.IsLetterOrDigit(character) ? character : '_'));
        }

        private static void Save(Scene scene, string path, string previousGuid)
        {
            if (!EditorSceneManager.SaveScene(scene, path))
            {
                throw new IOException("Scene を保存できませんでした: " + path);
            }

            if (!string.IsNullOrEmpty(previousGuid) && AssetDatabase.AssetPathToGUID(path) != previousGuid)
            {
                throw new IOException("作り直しで Scene の GUID が変わりました: " + path);
            }
        }

        private static void EnsureFolder(string path)
        {
            if (string.IsNullOrEmpty(path) || AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
