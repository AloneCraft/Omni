#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UObject = UnityEngine.Object;

namespace Omni.Asteria.Editor
{
    /// <summary>AsteriaStreet生成actorの姿勢を専用PreviewSceneで計測する明示呼出し専用診断です。</summary>
    public static class AsteriaStreetActorAxisProbe
    {
        private const string Stage = "TestResults/ChatConsolidation/20261026-163640/Execution02/ActorAnimationAxisProbe";
        private const string Config = "Assets/Omni/Development/Asteria/Generated/StreetActors/AsteriaStreetActorAssets.asset";
        [Serializable] private sealed class Report
        {
            public string status = "Running", utc, unityVersion, exception;
            public string space = "identity Preview wrapper local; meters; feet=min.y (all vertices, not anatomical sole)";
            public List<Sample> samples = new List<Sample>();
            public List<CurveSample> sourceRootCurves = new List<CurveSample>();
        }
        [Serializable] private sealed class Sample
        {
            public string rig, variant, clip, assetPath;
            public float timeSeconds;
            public int vertices, renderers;
            public Vector3 min, max, size;
            public float feet;
            public List<Pose> poses = new List<Pose>();
        }
        [Serializable] private sealed class Pose
        {
            public string role, path;
            public Vector3 position, scale, worldUpInWrapper;
            public Quaternion rotation;
        }
        [Serializable] private sealed class CurveSample
        {
            public string rig, role, assetPath, clip, rootPath, property, bindingType;
            public float t0, t025, t05;
        }

        /// <summary>既存の明示Editorコマンドから1回呼び、専用stageに診断JSONを新規作成します。</summary>
        public static string Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("EditModeの安定状態でのみ実行してください。");
            var report = new Report { utc = DateTime.UtcNow.ToString("O"), unityVersion = Application.unityVersion };
            string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", Stage));
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "axis-probe-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff") + ".json");
            Scene active = SceneManager.GetActiveScene();
            Scene preview = default;
            try
            {
                var data = AssetDatabase.LoadAssetAtPath<AsteriaStreetActorAssets>(Config);
                if (data == null) throw new InvalidOperationException("生成actor設定がありません: " + Config);
                preview = EditorSceneManager.NewPreviewScene();
                Collect(report, preview, "Android", data.android,
                    "Assets/Omni/Development/LocalAssets/Fab/Android/MM_Idle.fbx",
                    "Assets/Omni/Development/LocalAssets/Fab/Android/MM_Walk_InPlace.fbx");
                Collect(report, preview, "Mech", data.mech,
                    "Assets/Omni/Development/LocalAssets/Fab/Mech/MM_Idle_ANIM.fbx",
                    "Assets/Omni/Development/LocalAssets/Fab/Mech/MM_Walk_InPlace_ANIM.fbx");
                report.status = "PassedCollection";
            }
            catch (Exception error)
            {
                report.status = "FailedCollection";
                report.exception = error.ToString();
                throw;
            }
            finally
            {
                if (preview.IsValid()) EditorSceneManager.ClosePreviewScene(preview);
                if (SceneManager.GetActiveScene() != active)
                {
                    report.status = "FailedCollection";
                    report.exception = (report.exception ?? "") + "\nActive scene changed unexpectedly; probe did not restore or switch scenes.";
                }
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                    writer.Write(JsonUtility.ToJson(report, true));
            }
            if (report.status != "PassedCollection") throw new InvalidOperationException(report.exception);
            return "Actor axis collection only (not upright acceptance): " + path;
        }

        private static void Collect(Report report, Scene scene, string rig, AsteriaStreetActorAssets.Actor actor,
            string sourceIdle, string sourceWalk)
        {
            if (actor == null || actor.preparedPrefab == null || actor.idle == null || actor.walkInPlace == null)
                throw new InvalidOperationException(rig + ": 生成assetの参照が不足しています。");
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(actor.normalization.sourceModelPath);
            if (source == null) throw new InvalidOperationException(rig + ": source modelがありません。");
            AnimationClip idle = Primary(sourceIdle), walk = Primary(sourceWalk);
            CollectCurves(report, rig, "Idle", sourceIdle, idle);
            CollectCurves(report, rig, "Walk", sourceWalk, walk);
            string rootName = FirstRoot(idle);
            Measure(report, scene, rig, "SourceFBXImportedPose", source, null, null, rootName, 0);
            Measure(report, scene, rig, "PreparedImportedPose", actor.preparedPrefab, actor.animatorPath, null, rootName, 0);
            foreach (AnimationClip clip in new[] { actor.idle, actor.walkInPlace })
                foreach (float t in new[] { 0f, .25f, .5f })
                    Measure(report, scene, rig, "PreparedAnimatedPose", actor.preparedPrefab, actor.animatorPath, clip, rootName, t);
        }

        private static void Measure(Report report, Scene scene, string rig, string variant, GameObject asset,
            string animatorPath, AnimationClip clip, string clipRootName, float time)
        {
            // Unity callbackを持つ未知componentをインスタンス化しない。生成actorとFBXの既知構成だけを対象とする。
            if (asset.GetComponentsInChildren<MonoBehaviour>(true).Length != 0)
                throw new InvalidOperationException(asset.name + ": MonoBehaviourを含むため診断対象外です。");
            GameObject wrapper = null;
            PlayableGraph graph = default;
            try
            {
                wrapper = EditorUtility.CreateGameObjectWithHideFlags("ActorAxisProbe", HideFlags.HideAndDontSave);
                wrapper.SetActive(false);
                SceneManager.MoveGameObjectToScene(wrapper, scene);
                GameObject instance = UObject.Instantiate(asset, wrapper.transform, false);
                foreach (Transform node in instance.GetComponentsInChildren<Transform>(true))
                {
                    node.gameObject.hideFlags = HideFlags.HideAndDontSave;
                    foreach (Component component in node.GetComponents<Component>())
                        if (component != null) component.hideFlags = HideFlags.HideAndDontSave;
                }
                wrapper.SetActive(true);
                if (clip != null)
                {
                    Transform target = string.IsNullOrEmpty(animatorPath) ? instance.transform : instance.transform.Find(animatorPath);
                    Animator animator = target != null ? target.GetComponent<Animator>() : null;
                    if (animator == null) throw new InvalidOperationException(rig + ": Animator pathが解決できません。");
                    animator.applyRootMotion = false;
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    animator.runtimeAnimatorController = null;
                    graph = PlayableGraph.Create("ActorAxisProbe");
                    graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var playable = AnimationClipPlayable.Create(graph, clip);
                    playable.SetApplyFootIK(false);
                    playable.SetApplyPlayableIK(false);
                    var output = AnimationPlayableOutput.Create(graph, "Pose", animator);
                    output.SetSourcePlayable(playable);
                    graph.Play();
                    playable.SetTime(time);
                    playable.SetSpeed(0);
                    graph.Evaluate(0);
                }
                var sample = new Sample
                {
                    rig = rig, variant = variant, clip = clip == null ? "<none>" : clip.name,
                    assetPath = AssetDatabase.GetAssetPath(asset), timeSeconds = time,
                    min = Vector3.positiveInfinity, max = Vector3.negativeInfinity
                };
                AddPose(sample, "instance/modelRoot", wrapper.transform, instance.transform);
                if (!string.IsNullOrEmpty(animatorPath))
                {
                    Transform model = instance.transform.Find(animatorPath);
                    if (model != null) AddPose(sample, "animatorRoot/modelRoot", wrapper.transform, model);
                }
                Transform clipRoot = instance.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == clipRootName);
                if (clipRoot != null) AddPose(sample, "sourceClipFirstRoot", wrapper.transform, clipRoot);
                foreach (SkinnedMeshRenderer renderer in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (renderer.sharedMesh == null) throw new InvalidOperationException("sharedMeshがありません。");
                    AddPose(sample, "renderer", wrapper.transform, renderer.transform);
                    if (renderer.rootBone != null) AddPose(sample, "rootBone", wrapper.transform, renderer.rootBone);
                    Mesh baked = new Mesh { name = "ActorAxisProbeBake", hideFlags = HideFlags.HideAndDontSave };
                    try
                    {
                        // falseでrenderer scaleを焼き込まず、renderer→wrapper変換で一度だけ適用する。
                        renderer.BakeMesh(baked, false);
                        Matrix4x4 matrix = wrapper.transform.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                        var vertices = new List<Vector3>();
                        baked.GetVertices(vertices);
                        foreach (Vector3 vertex in vertices)
                        {
                            Vector3 p = matrix.MultiplyPoint3x4(vertex);
                            if (!Finite(p.x) || !Finite(p.y) || !Finite(p.z)) throw new InvalidOperationException("非有限のBake頂点です。");
                            sample.min = Vector3.Min(sample.min, p);
                            sample.max = Vector3.Max(sample.max, p);
                            sample.vertices++;
                        }
                        sample.renderers++;
                    }
                    finally { UObject.DestroyImmediate(baked); }
                }
                if (sample.vertices == 0) throw new InvalidOperationException("Bake頂点が0です。");
                sample.size = sample.max - sample.min;
                sample.feet = sample.min.y;
                report.samples.Add(sample);
            }
            finally
            {
                if (graph.IsValid()) graph.Destroy();
                if (wrapper != null) UObject.DestroyImmediate(wrapper);
            }
        }

        private static void AddPose(Sample sample, string role, Transform wrapper, Transform node)
        {
            sample.poses.Add(new Pose
            {
                role = role, path = AnimationUtility.CalculateTransformPath(node, wrapper),
                position = node.localPosition, rotation = node.localRotation, scale = node.localScale,
                worldUpInWrapper = wrapper.InverseTransformDirection(node.up)
            });
        }
        private static AnimationClip Primary(string path)
        {
            AnimationClip[] clips = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                .Where(x => x.name == "Unreal Take").ToArray();
            if (clips.Length != 1) throw new InvalidOperationException("source clipが一意ではありません: " + path);
            return clips[0];
        }
        private static string FirstRoot(AnimationClip clip)
        {
            string path = AnimationUtility.GetCurveBindings(clip).FirstOrDefault(x => !string.IsNullOrEmpty(x.path)).path;
            if (string.IsNullOrEmpty(path)) throw new InvalidOperationException("source clipにroot pathがありません。");
            return path.Split('/')[0];
        }
        private static void CollectCurves(Report report, string rig, string role, string path, AnimationClip clip)
        {
            string root = FirstRoot(clip);
            foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(clip).Where(x => x.path == root))
            {
                AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, binding);
                if (curve == null) throw new InvalidOperationException("source root curveがありません。");
                report.sourceRootCurves.Add(new CurveSample
                {
                    rig = rig, role = role, assetPath = path, clip = clip.name, rootPath = root,
                    property = binding.propertyName, bindingType = binding.type.FullName,
                    t0 = curve.Evaluate(0), t025 = curve.Evaluate(.25f), t05 = curve.Evaluate(.5f)
                });
            }
        }
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
#endif
