using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor
{
    /// <summary>確認用プロジェクトへ追加した設定から、Sceneビューに測定条件を重ねる。</summary>
    [InitializeOnLoad]
    internal static class SampleInspectionOverlay
    {
        private const string GuideName = "Omni 測定ガイド";
        private const string Menu = "Tools/Omni/測定ガイドを表示";
        private const string Preference = "Omni.SampleInspectionOverlay.Visible";
        private const string FrameMenu = "Tools/Omni/測定カメラにSceneビューを合わせる";
        private const string CatalogPath = "Assets/Editor/OmniInspection/OmniInspectionCatalog.json";

        private static Scene cachedScene;
        private static Transform[] sceneTargets;
        private static Dictionary<string, string[]> catalog;

        [Serializable]
        private sealed class Catalog
        {
            public CatalogEntry[] scenes = Array.Empty<CatalogEntry>();
        }

        [Serializable]
        private sealed class CatalogEntry
        {
            public string scene = "";
            public string[] guide = Array.Empty<string>();
        }

        static SampleInspectionOverlay()
        {
            SceneView.duringSceneGui += Draw;
            EditorApplication.hierarchyChanged += () => sceneTargets = null;
            EditorApplication.projectChanged += () => catalog = null;
        }

        [MenuItem(FrameMenu)]
        private static void AlignToMeasurementCamera()
        {
            var view = SceneView.lastActiveSceneView;
            var camera = MeasurementCamera(Targets(SceneManager.GetActiveScene()));
            if (view != null && camera != null)
                view.AlignViewToObject(camera.transform);
        }

        [MenuItem(Menu)]
        private static void Toggle()
        {
            EditorPrefs.SetBool(Preference, !EditorPrefs.GetBool(Preference, true));
            SceneView.RepaintAll();
        }

        [MenuItem(Menu, true)]
        private static bool ValidateToggle()
        {
            UnityEditor.Menu.SetChecked(Menu, EditorPrefs.GetBool(Preference, true));
            return true;
        }

        private static void Draw(SceneView view)
        {
            Scene scene = SceneManager.GetActiveScene();
            if (Event.current.type != EventType.Repaint || !scene.isLoaded ||
                !EditorPrefs.GetBool(Preference, true)) return;

            string[] guide = SceneGuide(scene);
            if (guide == null || guide.Length == 0) return;
            Handles.BeginGUI();
            try
            {
                Rect guideArea = DrawGuide(view, guide);
                DrawSubjectLabels(view, scene, guide, guideArea);
            }
            finally { Handles.EndGUI(); }
        }

        private static string[] SceneGuide(Scene scene)
        {
            if (!scene.isLoaded) return null;
            if (catalog == null)
            {
                var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(CatalogPath);
                var entries = asset ? JsonUtility.FromJson<Catalog>(asset.text)?.scenes : null;
                catalog = (entries ?? Array.Empty<CatalogEntry>()).ToDictionary(entry => entry.scene, entry => entry.guide);
            }
            if (catalog.TryGetValue(scene.path, out string[] guide)) return guide;

            // 以前に作成した確認用コピーも表示できる。
            var legacy = scene.GetRootGameObjects().FirstOrDefault(root => root.name == GuideName && root.CompareTag("EditorOnly"));
            if (!legacy) return null;
            return legacy.transform.Cast<Transform>().Select(item => item.name).ToArray();
        }

        private static Transform[] Targets(Scene scene)
        {
            if (!scene.isLoaded) return System.Array.Empty<Transform>();
            if (sceneTargets == null || cachedScene != scene)
            {
                cachedScene = scene;
                sceneTargets = scene.GetRootGameObjects().Where(root => !root.CompareTag("EditorOnly"))
                    .SelectMany(root => root.GetComponentsInChildren<Transform>(true)).ToArray();
            }
            return sceneTargets;
        }

        private static Camera MeasurementCamera(Transform[] targets)
        {
            return targets.FirstOrDefault(target => target && target.CompareTag("MainCamera"))?.GetComponent<Camera>()
                ?? targets.Select(target => target ? target.GetComponent<Camera>() : null).FirstOrDefault(camera => camera);
        }

        private static void DrawSubjectLabels(SceneView view, Scene scene, string[] guide, Rect guideArea)
        {
            if (view.camera == null) return;
            Transform[] targets = Targets(scene);
            Camera camera = MeasurementCamera(targets);
            var style = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            style.normal.textColor = Color.white;
            var used = new List<Rect> { guideArea };
            var viewport = new Rect(0, 0, view.position.width, view.position.height);

            bool Anchor(Vector3 position, string description)
            {
                if (view.camera.WorldToViewportPoint(position).z <= 0) return false;
                Vector2 point = HandleUtility.WorldToGUIPoint(position);
                if (!viewport.Contains(point)) return false;
                var text = new GUIContent(description);
                float width = Mathf.Min(style.CalcSize(text).x + 12, viewport.width - 4);
                if (width < 24) return false;
                var size = new Vector2(width, style.CalcHeight(text, width - 12) + 6);
                var box = new Rect(Mathf.Clamp(point.x - size.x / 2, 2, Mathf.Max(2, viewport.width - size.x - 2)),
                    point.y - size.y - 12, size.x, size.y);
                while (box.yMin > 24 && used.Any(rect => rect.Overlaps(box)))
                    box.y -= box.height + 2;
                if (box.yMin < 24 || used.Any(rect => rect.Overlaps(box)))
                {
                    box.y = point.y + 12;
                    while (box.yMax < viewport.height && used.Any(rect => rect.Overlaps(box)))
                        box.y += box.height + 2;
                }
                if (box.yMax >= viewport.height) return false;
                used.Add(box);
                using (new Handles.DrawingScope(new Color(0.53f, 0.78f, 1f, 0.9f)))
                    Handles.DrawLine(point, new Vector3(box.center.x, box.yMax < point.y ? box.yMax : box.yMin));
                EditorGUI.DrawRect(box, new Color(0.06f, 0.09f, 0.14f, 0.95f));
                GUI.Label(box, text, style);
                return true;
            }

            if (scene.name == "LargeWorld")
            {
                if (camera == null) return;
                foreach (var target in targets)
                {
                    if (!target || !target.gameObject.activeInHierarchy) continue;
                    if (target.name.StartsWith("Cube_", System.StringComparison.Ordinal)
                        && target.parent && target.parent.name.StartsWith("Grid_", System.StringComparison.Ordinal))
                    {
                        Vector3 relative = target.position - camera.transform.position;
                        float depth = Vector3.Dot(camera.transform.forward, relative);
                        if (depth <= 0) continue;
                        Vector3 size = target.lossyScale;
                        Anchor(target.position, $"{Distance(relative.magnitude)}｜前方 {Distance(depth)}\n" +
                            $"{size.x:0.##}×{size.y:0.##}×{size.z:0.##} m");
                    }
                    else if (target.name.StartsWith("Red_", System.StringComparison.Ordinal))
                    {
                        string[] parts = target.name.Split('_');
                        if (parts.Length != 3 ||
                            !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double depth) ||
                            !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double gapRatio))
                            continue;
                        Vector3 size = target.lossyScale;
                        float distance = Vector3.Distance(camera.transform.position, target.position);
                        Anchor(target.position, $"前方 {Distance(depth)}｜赤・青の間隔 {Distance(depth * gapRatio)}\n" +
                            $"直線 {Distance(distance)}｜板 {Distance(size.y)}×{Distance(size.z)}");
                    }
                }
                return;
            }

            string sample = guide[0].Split('/')[0].Trim();
            var rules = SubjectRules(sample, scene.name);
            bool anchored = false;
            foreach (var (objectName, comment) in rules)
            {
                foreach (var target in targets.Where(item => item && item.gameObject.activeInHierarchy && item.name == objectName))
                {
                    if (!Anchor(SubjectCenter(target, includeChildren: true), comment)) continue;
                    anchored = true;
                    break;
                }
            }
            if (sample == "shadingrate" && scene.name == "LOD")
            {
                const string meshPath = "Assets/ThirdParty/ShadingRateDemo/Grassland/Mesh/GrassLOD1.obj";
                var grass = targets.FirstOrDefault(target => target && target.gameObject.activeInHierarchy &&
                    target.TryGetComponent<MeshFilter>(out var filter) &&
                    AssetDatabase.GetAssetPath(filter.sharedMesh) == meshPath);
                if (grass) anchored |= Anchor(SubjectCenter(grass), "草の LOD1 メッシュ・形と色");
            }
            if (!anchored && guide.Length > 2)
            {
                var subject = targets.Where(target => target && target.gameObject.activeInHierarchy &&
                    (target.TryGetComponent<Renderer>(out var renderer) && renderer.enabled ||
                     target.TryGetComponent<Terrain>(out _)))
                    .Select(target => SubjectCenter(target))
                    .Where(position =>
                    {
                        Vector3 point = view.camera.WorldToViewportPoint(position);
                        return point.z > 0 && point.x > 0 && point.x < 1 && point.y > 0 && point.y < 1;
                    })
                    .OrderBy(position => (position - view.camera.transform.position).sqrMagnitude);
                foreach (Vector3 point in subject)
                    if (Anchor(point, SceneFocus(scene.name, guide[2]))) break;
            }
        }

        private static Vector3 SubjectCenter(Transform target, bool includeChildren = false)
        {
            if (target.TryGetComponent<Renderer>(out var renderer)) return renderer.bounds.center;
            if (includeChildren)
            {
                var children = target.GetComponentsInChildren<Renderer>();
                if (children.Length > 0)
                {
                    Bounds bounds = children[0].bounds;
                    for (int i = 1; i < children.Length; i++) bounds.Encapsulate(children[i].bounds);
                    return bounds.center;
                }
            }
            return target.position;
        }

        private static string Distance(double meters)
        {
            if (meters >= 1000) return $"{meters / 1000:0.##} km";
            if (meters >= 1) return $"{meters:0.##} m";
            return meters >= 0.001 ? $"{meters * 1000:0.##} mm" : $"{meters * 1000000:0.##} µm";
        }

        private static (string Name, string Comment)[] SubjectRules(string sample, string scene) => (sample, scene) switch
        {
            (_, "SSAO") => new[] { ("Cubes", "建物の重なり・輪郭"), ("Floor", "床の接触陰影") },
            (_, "TrailEffect") => new[] { ("Sphere", "軌跡・遮蔽の比較"), ("TrailCam", "軌跡を記録するカメラ") },
            (_, "KeepFrame") => new[] { ("Particle System", "画面保持の発動前・保持中・解除後") },
            (_, "GlitchEffect") => new[] { ("GlitchObjects", "効果あり／なし・0.13秒／0.41秒") },
            (_, "DistortTunnel") => new[] { ("ThrusterTrail_A", "噴射軌跡 A"), ("ThrusterTrail_B", "噴射軌跡 B・近景の基準") },
            (_, "OasisScene") => new[] { ("Water", "水面のSSR・反射色"), ("Terrain", "遠景の霧・地形境界") },
            (_, "TerminalScene") => new[] { ("ST_Hologram_Icons", "ホログラムの輪郭と発光・1秒") },
            ("grass", _) => new[] { ("TerrainGroup_0", "草の近景・葉の重なりと影"), ("Cube", "遮蔽物の影") },
            ("outline", _) => new[] { ("Sphere", "球の輪郭の位置と太さ"), ("Cube", "角の輪郭と内部へのはみ出し") },
            ("shadingrate", "MDI-Demo") => new[] { ("Grass", "草の間接描画"), ("Tractor", "トラクターの間接描画") },
            ("toon", "KageBall") => new[] { ("Sphere_ShadingGrade", "球の下側の輪郭"), ("Plane", "床に落ちた影の位置と形") },
            ("toon", "MirrorTest") => new[] { ("Mirror", "鏡の中の像・標準復元"), ("Sphere_UTS2", "鏡に映る球") },
            ("urpfog", "TransparentScene") => new[] { ("Capsule", "透明物の前後の霧"), ("Overlay Camera", "重ね描き側のカメラ") },
            ("volumetric", _) => new[] { ("Ground", "手前と奥の霧の濃さ"), ("Global Volume", "霧の連続性と投影方式") },
            ("vfx", _) => new[] { ("VFX Samples Showcase", "時刻1秒・粒子の表示と非表示") },
            ("water", _) => new[] { ("Ocean", "水面の反射・遮蔽・表示の復帰") },
            _ => System.Array.Empty<(string, string)>(),
        };

        private static string SceneFocus(string scene, string fallback) => scene switch
        {
            "Decals" or "PaintSplat" => "デカールの位置・色と、下の面との重なり",
            "Lit" => "Lit面の色・照明・陰影の境界",
            "ScreenSpaceShadows" => "光が当たる面とスクリーン空間の影の境界",
            "MixedFOV" => "画角の異なるカメラを重ねたときの境界",
            "RenderGraphTint" => "Renderer Featureによる画面着色",
            "RenderPath2D" => "2D Rendererでの形と色",
            "RenderPath3D" => "3D Rendererでの照明・色・遮蔽",
            "XRTest" => "各視点で対象の位置・輪郭を比較",
            "LOD" => "草の LOD1 メッシュ・形と色",
            "TerminalScene" => "ホログラムの縁と発光を時刻1秒で比較",
            _ => fallback,
        };

        private static Rect DrawGuide(SceneView view, string[] guide)
        {
            float width = Mathf.Min(540, view.position.width - 24);
            if (width < 120) return Rect.zero;

            var heading = new GUIStyle(EditorStyles.boldLabel) { wordWrap = true, fontSize = 14 };
            var body = new GUIStyle(EditorStyles.label) { wordWrap = true };
            heading.normal.textColor = body.normal.textColor = Color.white;
            float contentWidth = width - 24;
            var title = new GUIContent(guide[0]);
            float height = 24 + heading.CalcHeight(title, contentWidth);
            int lineCount = Mathf.Min(guide.Length, guide[0].EndsWith(" / LargeWorld", StringComparison.Ordinal) ? 7 : 3);
            for (int i = 1; i < lineCount; i++)
                height += body.CalcHeight(new GUIContent(guide[i]), contentWidth) + 3;

            var background = new Rect(12, 38, width, height);
            EditorGUI.DrawRect(background, new Color(0.085f, 0.11f, 0.15f, 0.94f));
            float y = background.y + 9;
            Paint(title, heading);
            for (int i = 1; i < lineCount; i++)
                Paint(new GUIContent(guide[i]), body);
            return background;

            void Paint(GUIContent text, GUIStyle style)
            {
                float lineHeight = style.CalcHeight(text, contentWidth);
                GUI.Label(new Rect(background.x + 12, y, contentWidth, lineHeight), text, style);
                y += lineHeight + 3;
            }
        }
    }
}
