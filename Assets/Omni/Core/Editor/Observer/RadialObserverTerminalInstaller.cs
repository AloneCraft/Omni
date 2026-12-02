using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.Observer.Editor
{
    /// <summary>
    /// sceneへ観察Rigを置きます。sceneの<c>SceneMetaData</c>は、Awakeで
    /// Root・PlayerRig・自分以外のシーンルートを全て非アクティブにします（複数シーン構成のため）。
    /// シーンルート直下に置いたRigは消されるので、必ず<c>SceneMetaData.Root</c>の子へ置きます。
    /// </summary>
    public static class RadialObserverTerminalInstaller
    {

        /// <summary>-executeMethod用。コマンドライン <c>-observerScenes a.unity;b.unity</c> のSceneへ置きます。</summary>
        public static void InstallFromCommandLine()
        {
            string[] args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] != "-observerScenes")
                {
                    continue;
                }

                foreach (string path in args[i + 1].Split(';'))
                {
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        Install(path.Trim());
                    }
                }
            }
        }

        public static void Install(string ScenePath)
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            GameObject root = FindSceneRoot(scene);
            if (root == null)
            {
                Debug.LogError("[Omni] " + ScenePath + " has no SceneMetaData.Root; the rig was not placed.");
                return;
            }

            Transform parent = root.transform;
            var existing = Object.FindAnyObjectByType<RadialObserverRig>(FindObjectsInactive.Include);
            if (existing != null)
            {
                if (existing.transform.parent == parent)
                {
                    Debug.Log("[Omni] scene already has the RadialObserverRig under Root.");
                    return;
                }

                Object.DestroyImmediate(existing.gameObject);
            }

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath("8fff3a104c875574f981785a8f094381"));
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            instance.transform.SetParent(parent, false);
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            instance.name = "RadialObserverRig";
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[Omni] Placed RadialObserverRig under SceneMetaData.Root of scene.");
        }

        // SceneMetaDataはAssembly-CSharp（asmdefなし）にあるため、型名とフィールド名でRootを読む。
        private static GameObject FindSceneRoot(UnityEngine.SceneManagement.Scene scene)
        {
            foreach (GameObject go in scene.GetRootGameObjects())
            {
                foreach (MonoBehaviour behaviour in go.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (behaviour == null || behaviour.GetType().Name != "SceneMetaData")
                    {
                        continue;
                    }

                    System.Reflection.FieldInfo field = behaviour.GetType().GetField("Root");
                    return field?.GetValue(behaviour) as GameObject;
                }
            }

            return null;
        }
    }
}
