using System.IO;
using Omni;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor
{
    /// <summary>
    /// 比較表示(変形前・変形後)が、物の大きさによって正しく写るかを切り分ける、小さな試験用の Scene を作ります。
    /// 原点の設定元カメラから見て、半径 1 m から 10²¹ m までの球を、それぞれ半径の 3 倍の距離に並べます。
    /// シェーダーは Omni 標準の <c>Omni/RadialGlobalLit</c> なので、CosmicScale 専用のシェーダーと宇宙の大きさの影響を分けて見られます。
    /// 位置と大きさは Logical に書きます(float では表せない大きさのため)。
    /// </summary>
    public static class ComparisonScaleSceneBuilder
    {
        public const string Folder = "Assets/Developer/Verification/Integration/Fixtures/Geometry/ComparisonScale";
        public const string ScenePath = Folder + "/ComparisonScale.unity";

        // 球の半径(m)。CosmicScale の範囲(ゴルフボールから銀河)を、桁を飛ばして覆う。
        private static readonly double[] Radii = { 1.0, 1.0e6, 1.0e12, 1.0e18, 1.0e21 };

        /// <summary>Scene を作って保存し、開きます。開いている Scene に保存していない変更があれば、何もしません。</summary>
        public static string Build()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                if (SceneManager.GetSceneAt(i).isDirty)
                {
                    throw new System.InvalidOperationException("An open scene has unsaved changes: " + SceneManager.GetSceneAt(i).path);
                }
            }

            Directory.CreateDirectory(Folder);
            AssetDatabase.Refresh();
            Shader shader = Shader.Find("Omni/RadialGlobalLit");
            if (shader == null)
            {
                throw new System.InvalidOperationException("Omni/RadialGlobalLit is missing.");
            }

            Material material = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/ScaleSphere.mat");
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, Folder + "/ScaleSphere.mat");
            }

            material.SetColor("_BaseColor", new Color(0.85f, 0.55f, 0.3f));
            EditorUtility.SetDirty(material);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var lightOwner = new GameObject("Directional Light");
            lightOwner.transform.rotation = Quaternion.Euler(35, -25, 0);
            Light light = lightOwner.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 2;

            var cameraOwner = new GameObject("Main Camera") { tag = "MainCamera" };
            Camera camera = cameraOwner.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.04f, 0.05f, 0.08f);
            Omni.Logical.Transform.AddTo(cameraOwner);
            RadialCamera.GetOrAdd(camera);

            for (int i = 0; i < Radii.Length; i++)
            {
                double radius = Radii[i];
                // 横に広げて並べる(同じ向きに並べると、小さい球が大きい球の陰になる)。
                double angle = (-40.0 + (80.0 * i / (Radii.Length - 1))) * System.Math.PI / 180.0;
                double distance = 3.0 * radius;
                GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                sphere.name = "Sphere_r" + radius.ToString("0e0", System.Globalization.CultureInfo.InvariantCulture);
                Object.DestroyImmediate(sphere.GetComponent<Collider>());
                sphere.GetComponent<Renderer>().sharedMaterial = material;
                Omni.Logical.Transform logical = Omni.Logical.Transform.AddTo(sphere);
                logical.LocalPosition = Vector(distance * System.Math.Sin(angle), 0.0, distance * System.Math.Cos(angle));
                // Unity の球の Mesh は直径 1 なので、大きさは直径。
                logical.LocalScale = Vector(2.0 * radius, 2.0 * radius, 2.0 * radius);
                logical.SyncUnityTransform();
            }

            if (!EditorSceneManager.SaveScene(scene, ScenePath))
            {
                throw new IOException("Could not save " + ScenePath);
            }

            AssetDatabase.SaveAssets();
            return "Created and opened " + ScenePath + " with spheres of radius 1 m to 1e21 m at three radii from the camera.";
        }

        private static Omni.Logical.Vector3 Vector(double x, double y, double z)
        {
            if (!Omni.Logical.Scalar.TryFromDouble(x, out Omni.Logical.Scalar lx) ||
                !Omni.Logical.Scalar.TryFromDouble(y, out Omni.Logical.Scalar ly) ||
                !Omni.Logical.Scalar.TryFromDouble(z, out Omni.Logical.Scalar lz))
            {
                throw new System.ArgumentOutOfRangeException(nameof(x), "A value is outside the Logical range.");
            }

            return new Omni.Logical.Vector3(in lx, in ly, in lz);
        }
    }
}
