using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using L = Omni.Logical;

namespace Omni.Editor.Manager.Issues
{
    /// <summary>組み込み資産と Omni のカメラだけから匿名の再現候補を組み立てます。</summary>
    internal static class OmniIssueReproduction
    {
        private const string NeutralMaterial = "Packages/com.unity.render-pipelines.universal/Runtime/Materials/Lit.mat";

        internal static void Create(OmniIssueReport report, Renderer[] candidates)
        {
            if (candidates == null || candidates.Length == 0 || candidates.Any(r => r == null || !r.gameObject.scene.isLoaded))
                throw new ArgumentException("置換する Renderer を選択してください。");
            var camera = report.Camera;
            if (camera == null) throw new InvalidOperationException("撮影したカメラが閉じられました。再撮影してください。");
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("再現シーンの作成は Edit Mode で行ってください。");
            bool untitled = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt)
                .Any(scene => scene.isLoaded && string.IsNullOrEmpty(scene.path));
            if (untitled && OmniProductPaths.IsPackage)
                throw new InvalidOperationException("再現候補の作成には、開いている無題シーンの保存が必要です。比較画像と診断はそのまま利用できます。");
            // 外部公開する Scene に元の資産、スクリプト、Hierarchy、ライトマップ参照を複製しません。
            string project = Path.Combine(report.PrivatePath, "workspaces", Guid.NewGuid().ToString("N"));
            string assets = Path.Combine(project, "Assets");
            Directory.CreateDirectory(assets);
            Directory.CreateDirectory(Path.Combine(project, "ProjectSettings"));
            Directory.CreateDirectory(Path.Combine(project, "Packages"));
            foreach (var item in report.WorkspaceConfiguration())
                File.WriteAllText(Path.Combine(project, item.Key), item.Value);
            string path = Path.Combine(assets, "MinimalReproduction.unity");
            Scene previous = SceneManager.GetActiveScene();
            string template = OmniProductPaths.Combine("Editor/Manager/IssueReporting/EmptyReportScene.unity");
            if (untitled && SceneManager.GetSceneByPath(template).isLoaded)
                throw new InvalidOperationException("再現シーンのテンプレートは既に開かれています。");
            // UPM の読み取り専用シーンは Unity が開けません。無題シーンのある開発環境だけ空テンプレートを使います。
            Scene preview = untitled ? EditorSceneManager.OpenScene(template, OpenSceneMode.Additive)
                : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                if (preview.rootCount != 0 || (SceneManager.GetActiveScene() != preview && !SceneManager.SetActiveScene(preview)))
                    throw new InvalidOperationException("再現シーンの空テンプレートを確認できません。");
                var eye = Add(preview, "Camera", typeof(Camera));
                var copy = eye.GetComponent<Camera>();
                if (!L.RenderPose.TryResolve(camera.transform, out var eyePose))
                    throw new InvalidOperationException("撮影時の Logical カメラ位置を解決できません。");
                eye.transform.rotation = camera.transform.rotation;
                if (camera.TryGetComponent<L.Transform>(out var logicalEye) &&
                    logicalEye.TryGetWorldTrs(out _, out var rotation, out _) &&
                    rotation.TryToFloat4(out float x, out float y, out float z, out float w))
                    eye.transform.rotation = new Quaternion(x, y, z, w);
                copy.fieldOfView = camera.fieldOfView;
                copy.orthographic = camera.orthographic;
                copy.orthographicSize = camera.orthographicSize;
                copy.nearClipPlane = camera.nearClipPlane;
                copy.farClipPlane = camera.farClipPlane;
                eye.tag = "MainCamera";
                if (camera.TryGetComponent<RadialCamera>(out var source))
                {
                    var radial = eye.AddComponent<RadialCamera>();
                    radial.nearClip = source.nearClip;
                    radial.farClip = source.farClip;
                }
                var sun = Add(preview, "Light", typeof(Light)).GetComponent<Light>();
                sun.type = LightType.Directional;
                sun.transform.rotation = Quaternion.Euler(40, -25, 0);
                var cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                if (cube == null) throw new InvalidOperationException("組み込み Cube がありません。");
                foreach (var renderer in candidates.Distinct())
                {
                    var target = Add(preview, "Candidate", typeof(MeshFilter), typeof(MeshRenderer));
                    target.GetComponent<MeshFilter>().sharedMesh = cube;
                    target.GetComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(NeutralMaterial)
                        ?? throw new InvalidOperationException("URP の既定 Lit Material がありません。");
                    if (!L.RenderPose.TryResolve(renderer.transform, out var pose) ||
                        !Omni.Bake.RadialBakeBounds.TryResolve(renderer, in pose, out var box) ||
                        !L.Position3.TryDifference(box.Center, eyePose.Position, out var relative) ||
                        !relative.TryToFloat3(out var center) || !box.Extents.TryToFloat3(out var extents))
                        throw new InvalidOperationException("Logical の対象範囲をカメラ相対の Cube として表現できません。");
                    target.transform.position = new Vector3(center.x, center.y, center.z);
                    target.transform.localScale = 2f * new Vector3(extents.x, extents.y, extents.z);
                }
                if (!EditorSceneManager.SaveScene(preview, path, true) || !File.Exists(path))
                    throw new IOException("隔離プロジェクトへのシーン保存に失敗しました。");
            }
            finally
            {
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                EditorSceneManager.CloseScene(preview, true);
            }
            byte[] scene = File.ReadAllBytes(path);
            // 外部参照は組み込みリソースと RadialCamera のみ。暗黙の既定資産も配布前に検査します。
            VerifyReferences(scene, camera.GetComponent<RadialCamera>());
            var meta = System.Text.Encoding.UTF8.GetBytes("fileFormatVersion: 2\nguid: " + Guid.NewGuid().ToString("N") +
                "\nDefaultImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
            File.WriteAllBytes(path + ".meta", meta);
            report.SetWorkspace(project);
            report.RecordCandidate(scene, meta);
            File.WriteAllText(Path.Combine(report.PrivatePath, "workspace.txt"),
                Path.GetRelativePath(report.DirectoryPath, project));
        }

        private static GameObject Add(Scene scene, string name, params Type[] types)
        {
            var item = new GameObject(name);
            SceneManager.MoveGameObjectToScene(item, scene);
            foreach (var type in types) item.AddComponent(type);
            return item;
        }

        internal static void VerifyReferences(byte[] scene, RadialCamera radial)
        {
            string text = System.Text.Encoding.UTF8.GetString(scene);
            if (!text.StartsWith("%YAML", StringComparison.Ordinal))
                throw new InvalidOperationException("参照を検査できるテキスト形式のシーンが必要です。");
            string script = radial == null ? "" : AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(radial)));
            foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(text, @"guid:\s*([0-9a-fA-F]{32})"))
            {
                string guid = match.Groups[1].Value;
                if (guid != script && guid != AssetDatabase.AssetPathToGUID(NeutralMaterial) &&
                    guid != "0000000000000000e000000000000000" && guid != "0000000000000000f000000000000000" &&
                    guid != "00000000000000000000000000000000")
                    throw new InvalidOperationException("再現候補が許可外の資産を参照しています。");
            }
        }
    }
}
