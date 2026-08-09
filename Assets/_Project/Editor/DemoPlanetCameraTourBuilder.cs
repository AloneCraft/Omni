using System;
using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;

namespace Omni.Editor
{
    /// <summary>
    /// Demo.unity の Planet 子オブジェクトを、Cinemachine の Timeline ショットへ変換します。
    /// <para>
    /// このビルダーは初期演出の生成と、Planet の子構成を変更した後の明示的な再生成に使います。
    /// 生成後の Timeline はユーザーが直接編集できるため、再生成は自動では行いません。
    /// </para>
    /// </summary>
    public static class DemoPlanetCameraTourBuilder
    {
        private const string DemoScenePath = "Assets/Scenes/Demo/Demo.unity";
        private const string TimelineAssetPath = "Assets/Scenes/Demo/DemoPlanetTour.playable";
        private const string TourRootName = "Planet Camera Tour";
        private const string MenuPath = "Tools/Omni/Demo/Build Planet Camera Tour";
        private const double HoldSeconds = 4.0;
        private const double TransitionSeconds = 1.0;
        private const double ShotDuration = HoldSeconds + TransitionSeconds;

        /// <summary>
        /// 開いているDemoシーンへPlanet注視カメラを生成します。
        /// シーンが開かれていない場合は、Demo.unityを開いてから生成します。
        /// </summary>
        [MenuItem(MenuPath)]
        public static void BuildPlanetCameraTour()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != DemoScenePath)
            {
                scene = EditorSceneManager.OpenScene(DemoScenePath, OpenSceneMode.Single);
            }

            Build(scene);
        }

        /// <summary>
        /// UnityのバッチモードからDemoシーンを生成するための入口です。
        /// </summary>
        public static void ExecuteBuildPlanetCameraTour()
        {
            BuildPlanetCameraTour();
        }

        private static void Build(Scene scene)
        {
            GameObject planet = GameObject.Find("Planet");
            if (planet == null)
            {
                throw new InvalidOperationException("Demo.unity に Planet GameObject が見つかりません。");
            }

            Camera mainCamera = FindMainCamera();
            if (mainCamera == null)
            {
                throw new InvalidOperationException("Demo.unity に Main Camera が見つかりません。");
            }

            Transform[] targets = GetDirectChildren(planet.transform);
            if (targets.Length == 0)
            {
                throw new InvalidOperationException("Planet に注視対象となる直下の子オブジェクトがありません。");
            }

            RemoveExistingTourRoot();
            DeleteExistingTimelineAsset();
            RemoveLogicalTransformFromCamera(mainCamera.gameObject);

            CinemachineBrain brain = mainCamera.GetComponent<CinemachineBrain>();
            if (brain == null)
            {
                brain = mainCamera.gameObject.AddComponent<CinemachineBrain>();
            }

            // Timeline側で1秒ブレンドを明示するため、Brainの暗黙ブレンドはカットにします。
            brain.DefaultBlend = new CinemachineBlendDefinition(
                CinemachineBlendDefinition.Styles.Cut,
                0.0f);

            DisableFreeCamera(mainCamera.gameObject);

            GameObject tourRoot = new GameObject(TourRootName);
            Undo.RegisterCreatedObjectUndo(tourRoot, "Create Planet Camera Tour");

            CinemachineVirtualCameraBase[] virtualCameras = CreateVirtualCameras(
                tourRoot.transform,
                mainCamera,
                targets);

            PlayableDirector director = tourRoot.AddComponent<PlayableDirector>();
            tourRoot.AddComponent<DemoPlanetCameraTourPlayback>();
            TimelineAsset timeline = CreateTimelineAsset(virtualCameras, director, brain);
            director.playableAsset = timeline;
            director.playOnAwake = true;
            director.extrapolationMode = DirectorWrapMode.Loop;
            director.timeUpdateMode = DirectorUpdateMode.GameTime;

            SceneManager.MoveGameObjectToScene(tourRoot, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(scene);

            Debug.Log(
                $"[DemoPlanetCameraTourBuilder] Planet Camera Tourを生成しました。" +
                $"対象数: {targets.Length}, Timeline長: {timeline.duration:0.##}秒, " +
                $"シーン: {scene.path}",
                tourRoot);
        }

        private static Camera FindMainCamera()
        {
            GameObject mainCameraObject = GameObject.FindGameObjectWithTag("MainCamera");
            if (mainCameraObject != null && mainCameraObject.TryGetComponent(out Camera taggedCamera))
            {
                return taggedCamera;
            }

            GameObject namedCamera = GameObject.Find("Main Camera");
            return namedCamera != null ? namedCamera.GetComponent<Camera>() : null;
        }

        private static Transform[] GetDirectChildren(Transform root)
        {
            var children = new Transform[root.childCount];
            for (int i = 0; i < root.childCount; i++)
            {
                children[i] = root.GetChild(i);
            }

            return children;
        }

        private static void RemoveLogicalTransformFromCamera(GameObject mainCameraObject)
        {
            // Omniの設計では、BrainがTransformを書き込む実カメラにLogicalTransformを併用しません。
            Component logicalTransform = mainCameraObject.GetComponent("LogicalTransform");
            if (logicalTransform != null)
            {
                Undo.DestroyObjectImmediate(logicalTransform);
            }
        }

        private static void DisableFreeCamera(GameObject mainCameraObject)
        {
            // URPのFreeCameraは型が公開APIではないため、名前で安全に無効化します。
            Component freeCamera = mainCameraObject.GetComponent("FreeCamera");
            if (freeCamera is Behaviour behaviour)
            {
                behaviour.enabled = false;
            }
        }

        private static CinemachineVirtualCameraBase[] CreateVirtualCameras(
            Transform parent,
            Camera mainCamera,
            IReadOnlyList<Transform> targets)
        {
            var virtualCameras = new CinemachineVirtualCameraBase[targets.Count];
            Vector3 cameraPosition = mainCamera.transform.position;
            Quaternion cameraRotation = mainCamera.transform.rotation;

            for (int i = 0; i < targets.Count; i++)
            {
                Transform target = targets[i];
                var cameraObject = new GameObject($"Planet Camera {i + 1:00} - {target.name}");
                cameraObject.transform.SetParent(parent, true);
                cameraObject.transform.SetPositionAndRotation(cameraPosition, cameraRotation);

                CinemachineCamera virtualCamera = cameraObject.AddComponent<CinemachineCamera>();
                virtualCamera.LookAt = target;
                virtualCamera.Lens = CopyLens(mainCamera);
                cameraObject.AddComponent<CinemachineHardLookAt>();

                virtualCameras[i] = virtualCamera;
            }

            return virtualCameras;
        }

        private static LensSettings CopyLens(Camera source)
        {
            LensSettings lens = LensSettings.Default;
            lens.FieldOfView = source.fieldOfView;
            lens.NearClipPlane = source.nearClipPlane;
            lens.FarClipPlane = source.farClipPlane;
            lens.OrthographicSize = source.orthographicSize;
            return lens;
        }

        private static TimelineAsset CreateTimelineAsset(
            IReadOnlyList<CinemachineVirtualCameraBase> virtualCameras,
            PlayableDirector director,
            CinemachineBrain brain)
        {
            TimelineAsset timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            timeline.name = "Demo Planet Tour";
            AssetDatabase.CreateAsset(timeline, TimelineAssetPath);

            CinemachineTrack track = timeline.CreateTrack<CinemachineTrack>(null, "Planet Camera Shots");
            track.TrackPriority = 100;
            director.SetGenericBinding(track, brain);

            IReadOnlyList<int> sequence = CreatePingPongSequence(virtualCameras.Count);
            for (int i = 0; i < sequence.Count; i++)
            {
                int targetIndex = sequence[i];
                TimelineClip clip = track.CreateClip<CinemachineShot>();
                clip.start = i * HoldSeconds;
                clip.duration = ShotDuration;
                clip.displayName = $"Planet {targetIndex + 1:00} - {virtualCameras[targetIndex].name}";
                clip.blendInDuration = i == 0 ? 0.0 : TransitionSeconds;
                clip.blendOutDuration = i == sequence.Count - 1 ? 0.0 : TransitionSeconds;

                var shot = (CinemachineShot)clip.asset;
                shot.DisplayName = clip.displayName;
                shot.VirtualCamera = new ExposedReference<CinemachineVirtualCameraBase>
                {
                    exposedName = Guid.NewGuid().ToString("N"),
                };
                director.SetReferenceValue(shot.VirtualCamera.exposedName, virtualCameras[targetIndex]);
            }

            AssetDatabase.SaveAssets();
            return timeline;
        }

        private static List<int> CreatePingPongSequence(int targetCount)
        {
            var sequence = new List<int>(Mathf.Max(1, targetCount * 2 - 1));
            for (int i = 0; i < targetCount; i++)
            {
                sequence.Add(i);
            }

            for (int i = targetCount - 2; i >= 0; i--)
            {
                sequence.Add(i);
            }

            return sequence;
        }

        private static void RemoveExistingTourRoot()
        {
            GameObject existing = GameObject.Find(TourRootName);
            if (existing != null)
            {
                Undo.DestroyObjectImmediate(existing);
            }
        }

        private static void DeleteExistingTimelineAsset()
        {
            if (AssetDatabase.LoadAssetAtPath<TimelineAsset>(TimelineAssetPath) != null)
            {
                AssetDatabase.DeleteAsset(TimelineAssetPath);
            }
        }
    }
}
