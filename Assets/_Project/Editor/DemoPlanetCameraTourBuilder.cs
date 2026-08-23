using System;
using Omni.Localization;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor
{
    /// <summary>
    /// Demo.unity の Planet 子オブジェクトにあるCinemachineCameraを、ランタイムControllerへ配線します。
    /// <para>
    /// このビルダーは初期配線と、Planetの子構成を変更した後の明示的な再生成に使います。
    /// 生成後のカメラ設定はSunプレハブ側で管理し、Timelineアセットは変更しません。
    /// </para>
    /// </summary>
    public static class DemoPlanetCameraTourBuilder
    {
        private const string DemoScenePath = "Assets/Scenes/Demo/Demo.unity";
        private const string TourRootName = "Planet Camera Tour";
        private const string MenuPath = "Tools/Omni/Demo/Build Planet Camera Tour";

        /// <summary>
        /// 開いているDemoシーンへPlanet Camera Tour Controllerを生成します。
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
                throw new InvalidOperationException(OmniL10n.Tr("No Planet GameObject was found in Demo.unity."));
            }

            Camera mainCamera = FindMainCamera();
            if (mainCamera == null)
            {
                throw new InvalidOperationException(OmniL10n.Tr("No Main Camera was found in Demo.unity."));
            }

            Transform[] targets = GetDirectChildren(planet.transform);
            if (targets.Length == 0)
            {
                throw new InvalidOperationException(
                    OmniL10n.Tr("Planet has no direct child objects to use as look-at targets."));
            }

            CinemachineVirtualCameraBase[] cameras = CollectSunCameras(targets);

            RemoveExistingTourRoot();
            RemoveLogicalTransformFromCamera(mainCamera.gameObject);

            CinemachineBrain brain = mainCamera.GetComponent<CinemachineBrain>();
            if (brain == null)
            {
                brain = mainCamera.gameObject.AddComponent<CinemachineBrain>();
            }

            DisableFreeCamera(mainCamera.gameObject);

            GameObject tourRoot = new GameObject(TourRootName);
            Undo.RegisterCreatedObjectUndo(tourRoot, "Create Planet Camera Tour");

            DemoPlanetCameraTourController controller =
                tourRoot.AddComponent<DemoPlanetCameraTourController>();
            ConfigureController(controller, planet.transform, brain);

            SceneManager.MoveGameObjectToScene(tourRoot, scene);
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(scene);

            Debug.Log(
                OmniL10n.Tr(
                    "[DemoPlanetCameraTourBuilder] Created the Planet Camera Tour Controller. " +
                    "Targets: {0}, Cameras: {1}, Scene: {2}",
                    targets.Length, cameras.Length, scene.path),
                tourRoot);
        }

        private static Camera FindMainCamera()
        {
            GameObject mainCameraObject = GameObject.FindGameObjectWithTag("MainCamera");
            if (mainCameraObject != null &&
                mainCameraObject.TryGetComponent(out Camera taggedCamera))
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

        private static CinemachineVirtualCameraBase[] CollectSunCameras(
            Transform[] targets)
        {
            var cameras = new CinemachineVirtualCameraBase[targets.Length];
            for (int i = 0; i < targets.Length; i++)
            {
                Transform target = targets[i];
                CinemachineVirtualCameraBase[] candidates =
                    target.GetComponentsInChildren<CinemachineVirtualCameraBase>(true);

                if (candidates.Length != 1)
                {
                    throw new InvalidOperationException(OmniL10n.Tr(
                        "The CinemachineCamera count on '{0}' directly under Planet is invalid. " +
                        "Found: {1}, Required: 1", target.name, candidates.Length));
                }

                cameras[i] = candidates[0];
            }

            return cameras;
        }

        private static void ConfigureController(
            DemoPlanetCameraTourController controller,
            Transform planet,
            CinemachineBrain brain)
        {
            SerializedObject serializedController = new SerializedObject(controller);
            SerializedProperty planetProperty =
                serializedController.FindProperty("m_Planet");
            SerializedProperty brainProperty =
                serializedController.FindProperty("m_Brain");

            if (planetProperty == null || brainProperty == null)
            {
                throw new InvalidOperationException(
                    OmniL10n.Tr("The SerializedFields for wiring up DemoPlanetCameraTourController were not found."));
            }

            planetProperty.objectReferenceValue = planet;
            brainProperty.objectReferenceValue = brain;
            serializedController.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void RemoveLogicalTransformFromCamera(GameObject mainCameraObject)
        {
            // BrainがTransformを書き込む実カメラにはLogicalTransformを併用しません。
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

        private static void RemoveExistingTourRoot()
        {
            GameObject existing = GameObject.Find(TourRootName);
            if (existing != null)
            {
                Undo.DestroyObjectImmediate(existing);
            }
        }
    }
}