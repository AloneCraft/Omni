using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>UnityMaterialBallの現在のマテリアル状態を副作用なしで読み取る一時診断。</summary>
    public static class OmniQuickCheck
    {
        [MenuItem("Tools/Omni/Quick Check UnityMaterialBall")]
        public static void Run()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Terminal/TerminalScene.unity", OpenSceneMode.Single);
            var sb = new StringBuilder();

            Transform root = null;
            foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (t.name == "UnityMaterialBall") { root = t; break; }
            }

            if (root == null)
            {
                sb.AppendLine("root not found");
            }
            else
            {
                sb.AppendLine($"root path={GetPath(root)}");
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                {
                    Material[] mats = r.sharedMaterials;
                    for (int j = 0; j < mats.Length; j++)
                    {
                        sb.AppendLine($"  {r.name}[{j}] = " +
                            (mats[j] != null ? $"{mats[j].name} (shader={mats[j].shader?.name})" : "<null>"));
                    }
                }
            }

            File.WriteAllText(Path.GetFullPath("ProbeOutput/QuickCheck.result.txt"), sb.ToString(), Encoding.UTF8);
            Debug.Log(sb.ToString());
            if (Application.isBatchMode)
                EditorApplication.Exit(0);
        }

        private static string GetPath(Transform t)
        {
            string path = t.name;
            while (t.parent != null) { t = t.parent; path = t.name + "/" + path; }
            return path;
        }
    }
}
