using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using L = Omni.Logical;
using LogicalTransform = Omni.Logical.Transform;
using Object = UnityEngine.Object;
using D05 = Omni.Verification.Editor.LongTriangleDepthVerificationSceneBuilder;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Omni の基礎を、標準の Unity と並べて見せる Scene(Functions/Basics/B01〜B05)を作ります。
    /// 設計: Docs/refactoring-designs/20261114-0100-omni-basics-comparison-scenes.md
    /// <para>
    /// 画面を 3 つに分けます。左は標準の Unity(Logical を持たない普通の Transform と、RadialCamera の無い普通の Camera。Layer 30)、
    /// 中は Omni(Logical と RadialCamera。Layer 31)、右は正解の見本(中と同じ視点から CPU の double で描いた絵。<see cref="OmniReferenceColumn"/>)。
    /// 主 Camera(中)を動かすと、左も同じに動きます(<see cref="OmniVerificationMirrorCamera"/>)。
    /// 左右の枠は同じ位置に重ねて置き、Camera の Culling Mask で自分の列の物だけを映します。
    /// </para>
    /// </summary>
    public static class BasicsComparisonSceneBuilder
    {
        public const string FolderRelative = RenderingRegressionSceneBuilder.ScenesRelative + "/Basics";
        public static readonly string GeneratedFolder = RenderingRegressionSceneBuilder.Generated + "/Basics";
        public const int StandardLayer = 30, OmniLayer = 31;
        public const string CameraName = "Basics Camera";

        /// <summary>Scene の一覧(名前、見出し、説明)。</summary>
        public static readonly string[] SceneNames = { "B01_NearAndFar", "B02_FarFromOrigin", "B03_DepthFighting", "B04_FarPicking", "B05_FarLighting" };

        public static string ScenePath(string name) => OmniProductPaths.Combine(FolderRelative + "/" + name + ".unity");

        /// <summary>全部の Scene を作り直します。</summary>
        public static string BuildAll() => string.Join("\n", SceneNames.Select(Build));

        /// <summary>1 つの Scene を作り直して保存します。開いていた Scene の構成は元へ戻します。</summary>
        public static string Build(string name)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Play Mode を終えてから作り直してください。");
            string[] dirty = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt)
                .Where(scene => scene.IsValid() && scene.isLoaded && scene.isDirty).Select(scene => scene.path).ToArray();
            if (dirty.Length > 0) throw new InvalidOperationException("未保存の変更がある Scene が開いているので止めました: " + string.Join(", ", dirty));
            string path = ScenePath(name);
            SceneSetup[] previous = EditorSceneManager.GetSceneManagerSetup();
            bool restore = previous.Length > 0 && previous.All(setup => !string.IsNullOrEmpty(setup.path));
            string previousGuid = AssetDatabase.AssetPathToGUID(path);
            try
            {
                D05.EnsureFolder(Path.GetDirectoryName(path)?.Replace('\\', '/'));
                D05.EnsureFolder(GeneratedFolder);
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var context = new Context(name);
                switch (name)
                {
                    case "B01_NearAndFar": NearAndFar(context); break;
                    case "B02_FarFromOrigin": FarFromOrigin(context); break;
                    case "B03_DepthFighting": DepthFighting(context); break;
                    case "B04_FarPicking": FarPicking(context); break;
                    case "B05_FarLighting": FarLighting(context); break;
                    default: throw new ArgumentException("知らない Scene: " + name);
                }
                context.Finish();
                if (!EditorSceneManager.SaveScene(scene, path)) throw new IOException("Scene を保存できませんでした: " + path);
                if (!string.IsNullOrEmpty(previousGuid) && AssetDatabase.AssetPathToGUID(path) != previousGuid)
                    throw new IOException("作り直しで Scene の GUID が変わりました: " + path);
                AssetDatabase.SaveAssets();
            }
            finally
            {
                if (restore) EditorSceneManager.RestoreSceneManagerSetup(previous);
            }
            return "Built basics comparison: " + path;
        }

        /// <summary>撮影(「名前|x|y|z|pitch|yaw」も可)。保存先: Logs/OmniBasics/&lt;Scene&gt;-&lt;名前&gt;.png</summary>
        public static System.Collections.IEnumerator CaptureRoutine(string spec, Action<string> done)
        {
            int bar = spec.IndexOf('|');
            string scene = bar < 0 ? spec : spec.Substring(0, bar);
            string rest = bar < 0 ? "default" : spec.Substring(bar + 1);
            return D05.CaptureSplitRoutine(ScenePath(scene), CameraName, 3, Path.Combine("Logs", "OmniBasics"), scene + "-" + rest, done);
        }

        // --- Scene ごとの中身 -------------------------------------------------------------

        private static void NearAndFar(Context c)
        {
            c.Frame(0, 0, 0);
            c.StandardNear = 0.01f; c.StandardFar = 1e12f; c.OmniNear = "0.01";
            Material glass = c.Material("Frame", new Color(0.3f, 0.32f, 0.36f, 1f));
            Material desk = c.Material("Desk", new Color(0.55f, 0.4f, 0.25f, 1f));
            Material paper = c.Material("Paper", new Color(0.95f, 0.95f, 0.9f, 1f));
            Material moon = c.Material("Moon", new Color(0.75f, 0.74f, 0.72f, 1f));
            Material sun = c.Material("Sun", new Color(1f, 0.85f, 0.4f, 1f), emissive: true);
            // 2 cm 先の窓枠(画面の縁の 4 本の棒)。
            foreach ((double x, double y, Vector3 s) in new[] { (0.0, 1.7 + 0.011, new Vector3(0.05f, 0.002f, 0.002f)), (0.0, 1.7 - 0.011, new Vector3(0.05f, 0.002f, 0.002f)),
                         (0.019, 1.7, new Vector3(0.002f, 0.024f, 0.002f)), (-0.019, 1.7, new Vector3(0.002f, 0.024f, 0.002f)) })
                c.Box("Window frame", glass, x, y, 0.02, s);
            // 1.5 m 先の机と、机の上 1 mm の紙。
            c.Box("Desk", desk, 0, 1.2, 1.5, new Vector3(1.2f, 0.05f, 0.6f));
            c.Box("Paper", paper, 0.1, 1.2 + 0.025 + 0.0005, 1.5, new Vector3(0.21f, 0.001f, 0.297f));
            // 実寸・実距離の月(半径 1,737 km、38.4 万 km 先)と太陽(半径 69.6 万 km、1.496 億 km 先)。視線の少し上と右。
            c.Sphere("Moon", moon, 3.84e8 * Math.Sin(-0.12), 3.84e8 * Math.Sin(0.08), 3.84e8, 1.7374e6);
            c.Sphere("Sun", sun, 1.496e11 * Math.Sin(0.15), 1.496e11 * Math.Sin(0.1), 1.496e11, 6.957e8);
            c.Notes(
                ("標準の Unity: near 1 cm・far 10¹² m の 1 つの Camera で、2 cm 先の窓枠・机の上 1 mm の紙・月・太陽を描く。DX12 の標準の深度(逆 Z の float)は精度が高く、原点の近くなら崩れない(2026-11-14 の撮影)。崩れるのは、原点から遠い場所(B02・B04・B05)",
                 "Standard Unity: one camera with near 1 cm and far 10^12 m draws the 2 cm window frame, the paper 1 mm above the desk, the Moon and the Sun. DX12's standard reversed-Z float depth is precise enough near the origin (captured 2026-11-14); breakage appears far from the origin (B02, B04, B05)"),
                ("Omni: near 1 cm、far は無限。Logical の位置と対数の奥行きで、2 cm 先の窓枠から 1.5 億 km 先の太陽まで同じ画面に描く",
                 "Omni: near 1 cm and unlimited far. Logical positions and logarithmic depth draw everything from the 2 cm window frame to the Sun 150 million km away"));
        }

        private static void FarFromOrigin(Context c)
        {
            c.Frame(1e7, 0, 0);
            Material desk = c.Material("Desk", new Color(0.55f, 0.4f, 0.25f, 1f));
            Material cup = c.Material("Cup", new Color(0.2f, 0.45f, 0.85f, 1f));
            Material book = c.Material("Book", new Color(0.8f, 0.2f, 0.2f, 1f));
            Material floor = c.Material("Floor", new Color(0.6f, 0.6f, 0.62f, 1f));
            c.Box("Floor", floor, 0, 0, 2, new Vector3(6f, 0.02f, 6f));
            c.Box("Desk", desk, 0, 0.75, 2, new Vector3(1.2f, 0.05f, 0.6f));
            c.Box("Cup", cup, -0.3, 0.83, 1.9, new Vector3(0.08f, 0.1f, 0.08f));
            c.Box("Book", book, 0.25, 0.79, 2.05, new Vector3(0.2f, 0.03f, 0.28f));
            c.Notes(
                ("標準の Unity: 原点から 1,000 万 m の部屋。float の位置の刻みは約 1 m なので、机・コップ・本の頂点が 1 m 刻みに丸まる",
                 "Standard Unity: a room 10 million m from the origin. Float positions step by about 1 m, so the desk, cup and book snap to 1 m"),
                ("Omni: 同じ部屋を Logical の位置で描く。原点から遠くても、原点の近くと同じ形",
                 "Omni: the same room with Logical positions. It looks the same as near the origin"));
        }

        private static void DepthFighting(Context c)
        {
            c.Frame(0, 0, 0);
            c.StandardNear = 0.01f; c.StandardFar = 2e5f; c.OmniNear = "0.01";
            Material red = c.Material("Red", new Color(0.85f, 0.2f, 0.2f, 1f));
            Material blue = c.Material("Blue", new Color(0.2f, 0.4f, 0.9f, 1f));
            // 1 km 先に 20 cm 離した 2 枚、100 km 先に 20 m 離した 2 枚(手前が赤)。
            c.Box("Near red", red, -150, 1.7, 1000, new Vector3(200f, 200f, 0.01f));
            c.Box("Near blue", blue, -150, 1.7, 1000.2, new Vector3(200f, 200f, 0.01f));
            c.Box("Far red", red, 15000, 1.7, 1e5, new Vector3(20000f, 20000f, 1f));
            c.Box("Far blue", blue, 15000, 1.7, 1e5 + 20, new Vector3(20000f, 20000f, 1f));
            c.Notes(
                ("標準の Unity: near 1 cm・far 200 km。1 km 先(20 cm 差)と 100 km 先(20 m 差)の赤と青の板。DX12 の標準の深度(逆 Z の float)では縞にならず、手前の赤だけが見える(2026-11-14 の撮影)。24 ビットの整数の深度や OpenGL 系では縞になる",
                 "Standard Unity: near 1 cm, far 200 km. Red and blue plates 1 km away (20 cm apart) and 100 km away (20 m apart). DX12's reversed-Z float depth shows only the red plate (captured 2026-11-14); 24-bit integer depth or OpenGL-style depth would stripe"),
                ("Omni: 対数の奥行きなので、どの距離でも手前の赤だけが見える",
                 "Omni: logarithmic depth, so only the red plate in front shows at any distance"));
        }

        private static void FarPicking(Context c)
        {
            c.Frame(1e9, 0, 0);
            Material target = c.Material("Target", new Color(0.95f, 0.75f, 0.2f, 1f));
            Material floor = c.Material("Floor", new Color(0.6f, 0.6f, 0.62f, 1f));
            c.Box("Floor", floor, 0, 0, 3, new Vector3(6f, 0.02f, 6f));
            c.Box("Small target", target, -0.4, 1.4, 3, new Vector3(0.1f, 0.1f, 0.1f));
            c.Box("Large target", target, 0.5, 1.2, 3, new Vector3(0.4f, 0.4f, 0.4f));
            c.Notes(
                ("標準の Unity: 原点から 10⁹ m。float の刻みは約 64 m で、箱は形を保てない。Scene ビューでクリックしても、描いた位置で選べない",
                 "Standard Unity: 10^9 m from the origin. Float positions step by about 64 m, so the boxes lose their shape and cannot be picked where drawn"),
                ("Omni: 箱が正しい形で描ける。Scene ビューで箱をクリックして、描いた位置で選べるかを確かめる(実際のクリックでの確認は未実施)",
                 "Omni: the boxes keep their shape. Click a box in the Scene view to check it is picked where drawn (not yet verified with real clicks)"));
        }

        private static void FarLighting(Context c)
        {
            c.Frame(3.2e8, 0, 0);
            Material floor = c.Material("Floor", new Color(0.8f, 0.8f, 0.82f, 1f));
            Material box = c.Material("Box", new Color(0.3f, 0.6f, 0.9f, 1f));
            c.Box("Floor", floor, 0, 0, 4, new Vector3(8f, 0.02f, 8f));
            c.Box("Box", box, 0, 0.5, 4, new Vector3(1f, 1f, 1f));
            c.PointLight("Point Light", 0, 1.5, 2.5, 6f, 6f, new Color(1f, 0.8f, 0.5f, 1f));
            c.SunShadows = true;
            c.Notes(
                ("標準の Unity: 原点から 3.2×10⁸ m(地球と月の間)。float の刻みは約 32 m で、床・箱・点光源の位置が丸まり、照明と影が正しく出ない",
                 "Standard Unity: 3.2x10^8 m from the origin (between the Earth and the Moon). Float positions step by about 32 m, so the floor, box and point light are misplaced and lighting and shadows break"),
                ("Omni: 点光源を描く Camera の近くへ置き直すので、原点の近くと同じ照明と影。far より遠い点光源は今は照らさない(LIGHT-FAR-001)",
                 "Omni: point lights are moved next to the rendering camera, so lighting and shadows match the origin. Point lights beyond the far plane do not light yet (LIGHT-FAR-001)"));
        }

        // --- 共通の組み立て ---------------------------------------------------------------

        private sealed class Context
        {
            private readonly string m_Name;
            private GameObject m_Root;
            private Transform m_Standard;
            private LogicalTransform m_Omni;
            private (string Japanese, string English) m_StandardNote, m_OmniNote;
            public float StandardNear = 0.03f, StandardFar = 1000f;
            public string OmniNear = "0.03";
            public bool SunShadows;

            public Context(string name) => m_Name = name;

            public void Frame(double x, double y, double z)
            {
                RenderSettings.skybox = null;
                RenderSettings.fog = false;
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.2f, 0.21f, 0.24f, 1f);
                m_Root = new GameObject(m_Name + " Root");
                m_Root.AddComponent<LogicalTransform>();
                // 標準の列は Logical の祖先を持たない別の根にする(Logical の子にすると Omni が Logical の物として扱う)。
                m_Standard = new GameObject(m_Name + " Standard Unity Frame").transform;
                m_Standard.position = new Vector3((float)x, (float)y, (float)z);
                m_Omni = D05.CreateLogical(m_Root.transform, "Omni Frame");
                m_Omni.LocalPosition = V(x, y, z);
                m_Omni.SyncUnityTransform();
            }

            public Material Material(string name, Color color, bool emissive = false)
            {
                Material material = D05.SaveMaterial(GeneratedFolder, m_Name + "_" + name, Shader.Find("Universal Render Pipeline/Lit"), color, null, Vector2.one);
                if (emissive)
                {
                    material.EnableKeyword("_EMISSION");
                    material.SetColor("_EmissionColor", color * 4f);
                    EditorUtility.SetDirty(material);
                }
                return material;
            }

            public void Box(string name, Material material, double x, double y, double z, Vector3 scale) =>
                Pair(name, Resources.GetBuiltinResource<Mesh>("Cube.fbx"), material, x, y, z, scale);

            public void Sphere(string name, Material material, double x, double y, double z, double radius) =>
                Pair(name, Resources.GetBuiltinResource<Mesh>("New-Sphere.fbx"), material, x, y, z, Vector3.one * (float)(radius * 2));

            private void Pair(string name, Mesh mesh, Material material, double x, double y, double z, Vector3 scale)
            {
                var standard = new GameObject(name + " (Standard)");
                standard.layer = StandardLayer;
                standard.transform.SetParent(m_Standard, false);
                standard.transform.localPosition = new Vector3((float)x, (float)y, (float)z);
                standard.transform.localScale = scale;
                standard.AddComponent<MeshFilter>().sharedMesh = mesh;
                standard.AddComponent<MeshRenderer>().sharedMaterial = material;

                LogicalTransform omni = D05.CreateLogical(m_Omni.transform, name + " (Omni)");
                omni.gameObject.layer = OmniLayer;
                omni.LocalPosition = V(x, y, z);
                omni.LocalScale = V(scale.x, scale.y, scale.z);
                omni.SyncUnityTransform();
                omni.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                omni.gameObject.AddComponent<MeshRenderer>().sharedMaterial = material;
            }

            public void PointLight(string name, double x, double y, double z, float range, float intensity, Color color)
            {
                foreach (Transform parent in new[] { m_Standard, m_Omni.transform })
                {
                    var owner = new GameObject(name);
                    owner.transform.SetParent(parent, false);
                    owner.transform.localPosition = new Vector3((float)x, (float)y, (float)z);
                    Light light = owner.AddComponent<Light>();
                    light.type = LightType.Point;
                    light.range = range;
                    light.intensity = intensity;
                    light.color = color;
                    light.cullingMask = 1 << (parent == m_Standard ? StandardLayer : OmniLayer);
                }
            }

            public void Notes((string, string) standard, (string, string) omni)
            {
                m_StandardNote = standard;
                m_OmniNote = omni;
            }

            public void Finish()
            {
                var sun = new GameObject("Directional Light");
                sun.transform.SetParent(m_Root.transform, false);
                sun.transform.rotation = Quaternion.Euler(40f, -35f, 0f);
                Light light = sun.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.1f;
                light.shadows = SunShadows ? LightShadows.Hard : LightShadows.None;

                Camera omni = D05.CreateCamera(m_Omni.transform, CameraName, new Rect(1f / 3f, 0f, 1f / 3f, 1f), true);
                omni.cullingMask = 1 << OmniLayer;
                omni.nearClipPlane = Mathf.Max(0.01f, float.Parse(OmniNear, CultureInfo.InvariantCulture));
                omni.GetComponent<RadialCamera>().nearClip = L.ScalarField.FromString(OmniNear);

                var standardOwner = new GameObject(CameraName + " Standard");
                standardOwner.transform.SetParent(m_Standard, false);
                standardOwner.transform.localPosition = new Vector3(0f, D05.EyeHeight, 0f);
                Camera standard = standardOwner.AddComponent<Camera>();
                standard.clearFlags = CameraClearFlags.SolidColor;
                standard.backgroundColor = omni.backgroundColor;
                standard.fieldOfView = omni.fieldOfView;
                standard.rect = new Rect(0f, 0f, 1f / 3f, 1f);
                standard.nearClipPlane = StandardNear;
                standard.farClipPlane = StandardFar;
                standard.cullingMask = 1 << StandardLayer;
                standard.allowMSAA = false;
                UniversalAdditionalCameraData data = standard.GetUniversalAdditionalCameraData();
                data.renderPostProcessing = false;
                data.antialiasing = AntialiasingMode.None;
                RenderingRegressionSceneBuilder.InstallVerificationPipeline(standard);
                standardOwner.AddComponent<OmniVerificationMirrorCamera>().Source = omni;
                // 対数への切り替えで RadialCamera を付けさせない(左は標準の Unity のまま)。
                standardOwner.AddComponent<RadialSwitchExcludedCamera>();

                var labels = new List<OmniVerificationSceneControls.ColumnLabel>
                {
                    new OmniVerificationSceneControls.ColumnLabel("左: 標準の Unity", "Left: standard Unity",
                        StandardAnchor(new Vector3(0f, -3f, 6f)), m_StandardNote.Japanese, m_StandardNote.English)
                        { camera = standard, width = 400f, placement = OmniVerificationSceneControls.PlacementColumnTop },
                    new OmniVerificationSceneControls.ColumnLabel("中: Omni(最新)", "Middle: Omni (newest)",
                        D05.CreateAnchor(m_Omni.transform, "Omni label", new Vector3(0f, -3f, 6f)), m_OmniNote.Japanese, m_OmniNote.English)
                        { camera = omni, width = 400f, placement = OmniVerificationSceneControls.PlacementColumnTop },
                };
                OmniReferenceColumn.Add(omni, m_Omni.transform, CameraName, new Rect(2f / 3f, 0f, 1f / 3f, 1f), labels, 400f);
                OmniReferenceColumn.ExcludeReferenceLayerFromOtherCameras();
                OmniVerificationSceneControls controls = omni.GetComponent<OmniVerificationSceneControls>();
                controls.ConfigureLabels(
                    "Omni の基礎を、標準の Unity と並べて見せます。左は標準の Unity(普通の Transform と Camera)、中は Omni(Logical と対数の描画)、右は正解の見本(CPU が double で描いた本物の見え方)。3 つの画面は同じ配置を同じ位置から映します。",
                    "Shows an Omni basic next to standard Unity. Left: standard Unity (plain Transforms and Camera). Middle: Omni (Logical and logarithmic rendering). Right: the reference drawn on the CPU in double precision. All three show the same layout from the same pose.",
                    labels.ToArray());
                controls.ConfigureRadialOffNote(
                    "中の列は、対数描画を OFF にすると、原点から遠い物(安全域 1 万 m の外)を描きません。対数描画を ON に戻してください。",
                    "With logarithmic rendering off, the middle column does not draw objects beyond the 10,000 m safe range. Turn logarithmic rendering back on.");
            }

            private Transform StandardAnchor(Vector3 local)
            {
                var anchor = new GameObject("Standard label").transform;
                anchor.SetParent(m_Standard, false);
                anchor.localPosition = local;
                return anchor;
            }

            private static L.Vector3 V(double x, double y, double z) => new L.Vector3(S(x), S(y), S(z));

            private static L.Scalar S(double value) => D05.ParseScalar(value.ToString("R", CultureInfo.InvariantCulture));
        }
    }
}
