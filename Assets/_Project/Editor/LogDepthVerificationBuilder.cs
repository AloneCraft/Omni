using System.IO;
using Omni;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor
{
    /// <summary>対数深度・重なり選択・Transform回転を確認する独立デモを生成します。</summary>
    public static class LogDepthVerificationBuilder
    {
        public const string ScenePath = "Assets/Scenes/LogDepthVerification/LogDepthVerification.unity";

        [MenuItem("Omni/Tests/Build Log Depth Verification")]
        public static void BuildFromMenu() => Debug.Log(Build());

        public static string Build()
        {
            const string folder = "Assets/Scenes/LogDepthVerification";
            Directory.CreateDirectory(folder);
            AssetDatabase.Refresh();
            Scene original = SceneManager.GetActiveScene();
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                Shader shader = Shader.Find("Omni/RadialGlobalLit");
                if (shader == null) throw new System.InvalidOperationException("RadialGlobalLit missing");
                Material red = Material(folder, "FrontRed", shader, new Color(0.9f, 0.15f, 0.1f));
                Material green = Material(folder, "MiddleGreen", shader, new Color(0.15f, 0.8f, 0.2f));
                Material blue = Material(folder, "BackBlue", shader, new Color(0.1f, 0.25f, 0.95f));
                Material yellow = Material(folder, "RotationMarker", shader, Color.yellow);
                Cube("A_Front_Click_1", new Vector3(0,0,20), new Vector3(4,4,1), red);
                Cube("B_Middle_Click_2", new Vector3(0,0,30), new Vector3(6,6,1), green);
                Cube("C_Back_Click_3", new Vector3(0,0,40), new Vector3(8,8,1), blue);
                var first = Cube("Crossing_Red", new Vector3(18,0,50), new Vector3(20,12,0.2f), red);
                first.transform.rotation = Quaternion.Euler(0,45,0);
                var second = Cube("Crossing_Blue", new Vector3(18,0,50), new Vector3(20,12,0.2f), blue);
                second.transform.rotation = Quaternion.Euler(0,-45,0);
                Cube("Linear_Log_Transition", new Vector3(-6,-3,10), new Vector3(2,2,14), green);
                Cube("Safety_Boundary_Crossing", new Vector3(4000,0,10000), new Vector3(1500,1500,2000), blue);
                Cube("Far_Field", new Vector3(200000,0,500000), Vector3.one*30000, green);
                var ordinary = Cube("Rotate_Ordinary_Transform", new Vector3(-8,0,25), Vector3.one*3, red);
                Marker(ordinary.transform, yellow);
                var logical = new GameObject("Logical_Parent");
                logical.transform.position = new Vector3(-15,0,45);
                logical.AddComponent<Omni.Logical.Transform>();
                var child = Cube("Rotate_Ordinary_Child", Vector3.zero, Vector3.one*4, blue);
                child.transform.SetParent(logical.transform, false);
                Marker(child.transform, yellow);
                var lightOwner = new GameObject("Directional Light");
                lightOwner.transform.rotation = Quaternion.Euler(35,-25,0);
                var light = lightOwner.AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 2;
                var cameraOwner = new GameObject("Main Camera"); cameraOwner.tag = "MainCamera";
                var camera = cameraOwner.AddComponent<Camera>();
                camera.nearClipPlane = 0.1f; camera.farClipPlane = 1000000;
                camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(0.04f,0.05f,0.08f);
                var radial = RadialCamera.GetOrAdd(camera);
                radial.mode = RadialMode.ThresholdLinearLog; radial.linearRadius = 10; radial.SetIdentityViewScale();
                View("View_Front", Vector3.zero, Quaternion.identity);
                View("View_Oblique", new Vector3(-20,10,-10), Quaternion.Euler(10,25,0));
                View("View_Boundary", new Vector3(4000,0,8000), Quaternion.identity);
                if (!EditorSceneManager.SaveScene(scene, ScenePath)) throw new System.IO.IOException(ScenePath);
                AssetDatabase.SaveAssets();
                return "Created " + ScenePath + "; A -> B -> C -> A, crossing planes, boundary, rotation markers.";
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
                if (original.IsValid() && original.isLoaded) SceneManager.SetActiveScene(original);
            }
        }

        private static Material Material(string folder, string name, Shader shader, Color color)
        {
            string path = folder + "/" + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null) { material = new Material(shader); AssetDatabase.CreateAsset(material, path); }
            material.SetColor("_BaseColor", color);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static GameObject Cube(string name, Vector3 position, Vector3 scale, Material material)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube); cube.name = name;
            cube.transform.SetPositionAndRotation(position, Quaternion.identity); cube.transform.localScale = scale;
            cube.GetComponent<Renderer>().sharedMaterial = material; return cube;
        }

        private static void Marker(Transform parent, Material material)
        {
            var marker = Cube("Local_Z_Marker", Vector3.zero, new Vector3(0.2f,0.2f,0.5f), material);
            marker.transform.SetParent(parent,false); marker.transform.localPosition = new Vector3(0,0,0.65f);
        }

        private static void View(string name, Vector3 position, Quaternion rotation)
        {
            var target = new GameObject(name); target.transform.SetPositionAndRotation(position, rotation);
        }
    }
}
