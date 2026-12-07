using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using D05 = Omni.Verification.Editor.LongTriangleDepthVerificationSceneBuilder;
using Fixture = Omni.Verification.Editor.ShaderComparisonExampleBuilder;

namespace Omni.Verification.Editor
{
    /// <summary>深度・座標系の検証用メッシュと視点を、同じ配置で見比べます。</summary>
    public static class GeometryComparisonExampleBuilder
    {
        private static readonly string s_Depth = DepthVerificationSceneBuilder.ScenesFolder;
        private static readonly string s_Generated = RenderingRegressionSceneBuilder.Generated + "/GeometryExamples";
        private const string GeometryFixtures = "Assets/Developer/Verification/Integration/Fixtures/Geometry";

        public static string Build()
        {
            SceneSetup[] previous = DistanceComparisonSceneBuilder.RequireCleanEditMode();
            SceneAsset cameras = AssetDatabase.LoadAssetAtPath<SceneAsset>(OmniComparisonSceneLoader.SharedCameraPath);
            if (cameras == null) throw new IOException("3Cameras.unity が見つかりません。");
            D05.EnsureFolder(s_Generated);
            var geometryPipeline = DistanceComparisonSceneBuilder.CreateComparisonPipeline(s_Generated, "Geometry",
                RenderingMode.Forward);
            var priming = DistanceComparisonSceneBuilder.CreateComparisonPipeline(s_Generated, "DepthPriming",
                RenderingMode.Forward);
            var renderer = (UniversalRendererData)priming.rendererDataList[0];
            renderer.depthPrimingMode = DepthPrimingMode.Forced;
            EditorUtility.SetDirty(renderer);
            var paths = new List<string>();
            try
            {
                AddDepth("D02_EyePlaneStraddling", "Depth_SurfacesCrossingTheCamera", "Eye-plane crossing",
                    "Fragments of the crossed plates should remain visible in front of the camera.",
                    "カメラ位置をまたぐ赤と青の板のうち、手前に残る部分を見比べてください。",
                    "Two planes tilted by 35 degrees in opposite directions.",
                    "左右に35°傾けた2枚の板。", geometryPipeline);
                AddDepth("D03_DepthPrimingPasses", "Depth_PrimedOverlappingSurfaces", "Depth priming",
                    "Compare the red–cyan boundary on the crossed plates.",
                    "交差する板の赤と水色の境界を見比べてください。",
                    "Both GPU columns use the depth prepass.",
                    "標準と対数の両方に深度プリパスを適用。", priming);
                AddDepth("D04_HugeFloorLimit", "LargeObject_SubdividedSurface", "A large subdivided surface",
                    "Compare the near cyan surface and check where the rear red surface appears.",
                    "手前の水色の面を見て、奥の赤がどこに出るか確かめてください。",
                    "1.2 km wide. 128 × 128 mesh divisions.",
                    "一辺1.2 km。128×128分割。", geometryPipeline, grid: 128);
                AddDepth("D04_HugeFloorLimit", "LargeObject_TwoTriangleSurface", "A large surface with two triangles",
                    "Compare visibility with LargeObject_SubdividedSurface.",
                    "同じ寸法の LargeObject_SubdividedSurface と見え方を比べてください。",
                    "1.2 km wide. Two triangles at the same positions as the subdivided example.",
                    "一辺1.2 km。分割版と同じ位置にある2三角形。", geometryPipeline, grid: 1);
                AddLongMesh("D05_LongTriangleBrg", D05.CameraName, "LargeObject_LongTriangles", "Long triangles",
                    "Compare the pillars where they meet the checkerboard ground.",
                    "長さの違う柱がチェッカーの床を通る境目を見比べてください。",
                    "The ground is 100 km long.", "床の奥行きは100 km。");
                AddLongMesh("D06_FacePlanePrecisionLimit", FacePlanePrecisionLimitSceneBuilder.CameraName,
                    "LargeObject_TiltedPillars", "Long tilted pillars",
                    "Compare the near portion of the tilted pillars and the ground.",
                    "傾いた柱の手前側と、地面に隠れる境界を見比べてください。",
                    "Representative pillar lengths up to one trillion metres.", "代表例は長さ1兆 mまでの柱。",
                    mesh => !mesh.name.StartsWith("Offset ", StringComparison.Ordinal) &&
                        (!mesh.name.Contains("^") || mesh.name.Contains("10^6 ") || mesh.name.Contains("10^9 ") || mesh.name.Contains("10^12 ")));
                AddLongMesh("D07_NearPatchSelection", NearPatchSelectionSceneBuilder.CameraName, "LargeObject_NearPatch",
                    "A close look at a long pillar", "Compare the part of the tilted pillar close to the camera.",
                    "10億 m の柱のうち、視点の近くを通る部分を見比べてください。",
                    "Unlit surfaces. The logarithmic column includes the CPU-generated near patch.",
                    "陰影を付けず形を比較。対数列は視点近くの Near Patch を使用。");
                AddDevelopment(GeometryFixtures + "/Logical/Transform/LogicalTransform", "Coordinates_NearAndFarChildren", "Child transforms",
                    "Compare the spheres attached to the original camera at 5 m and 5 km.",
                    "元のカメラの子にあった5 m先と5 km先の球を見比べてください。");
                AddDevelopment(GeometryFixtures + "/Logical/OriginalTransform/LogicalOriginalTransform", "Coordinates_NestedTransforms", "Nested transforms",
                    "Compare the rotated hierarchy and the nearby and distant spheres.",
                    "回転を含む階層と、手前・奥の球の位置を見比べてください。");
                AddDevelopment(GeometryFixtures + "/Rendering/Radial/Transform/RadialTransformVerification", "Coordinates_RadialChildTransforms", "Child transforms under radial projection",
                    "Compare the position and size of the spheres at 5 m and 5 km.",
                    "5 m先と5 km先の球の位置と大きさを見比べてください。");
                AddDevelopment(GeometryFixtures + "/LogDepthVerification/LogDepthVerification", "Depth_LogTransition", "Linear to logarithmic transition",
                    "Check the crossing surfaces and the markers around the depth transition.",
                    "交差する板と深度が切り替わる距離の目印を見比べてください。");
                AddScale(GeometryFixtures + "/Scale/Scale", "Scale_EightMetresToPlanetSize", "Metres to planetary scale",
                    "Compare the outlines of all three spheres.",
                    "上・中央・下の3つの球の輪郭を見比べてください。",
                    "Diameters: 8 m, 4,096 m and 16,777,216 m.", "直径は8 m、4,096 m、16,777,216 m。",
                    0.1f, 8e7f, new[] { "直径8m,", "直径4096m,", "直径16777216m," });
                AddScale(GeometryFixtures + "/CameraCombinationVerification/CameraCombinationVerification", "Scale_NanometresAndMetres",
                    "A 30 nm object and a metre-size object", "Compare the tiny shape above and the metre-size shape below.",
                    "上の約30 nmの形と、下の1 mの形の輪郭を見比べてください。",
                    "The standard near plane is 1 nm. Both objects are visible.",
                    "標準カメラの Near は1 nm。上段と下段の両方が見えます。",
                    1e-9f, 50f, new[] { "2.9802e-08,4.4936e-08", "1.0000e+00,3.0000e+00" });
                AddScale(GeometryFixtures + "/CameraCombinationVerification/CameraCombinationVerification", "Scale_MillimetresAndMetres",
                    "A millimetre-size object and a metre-size object", "Compare the millimetre-size shape above and the metre-size shape below.",
                    "上の約1 mmの形と、下の1 mの形の輪郭を見比べてください。",
                    "The near object is about 1.7 mm away.", "手前の物体までは約1.7 mm。",
                    0.0001f, 12f, new[] { "9.7656e-04,1.4648e-03", "1.0000e+00,3.0000e+00" });
                AssetDatabase.SaveAssets();
            }
            finally
            {
                EditorSceneManager.RestoreSceneManagerSetup(previous);
            }
            return string.Join("\n", paths);

            void AddDepth(string sourceName, string name, string title, string guideEnglish, string guideJapanese,
                string detailEnglish, string detailJapanese, RenderPipelineAsset pipeline, int grid = 0)
            {
                Scene source = EditorSceneManager.OpenScene($"{s_Depth}/{sourceName}.unity", OpenSceneMode.Single);
                Camera camera = Fixture.Find<Camera>(source).Single(candidate => candidate.name == "Reference Camera");
                MeshRenderer[] targets = source.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<DepthVerificationTarget>(true))
                    .Where(target => grid == 0 || target.GetComponentInParent<DepthVerificationSubdivisionGroup>(true).Subdivisions == grid)
                    .Select(target => target.GetComponent<MeshRenderer>()).ToArray();
                Transform pose = grid == 0 ? camera.transform : Fixture.Find<Transform>(source).Single(item => item.name == "Oblique");
                var scene = Create(source, cameras, pipeline, camera, pose);
                foreach (MeshRenderer mesh in targets)
                {
                    Material[] materials = mesh.sharedMaterials.Select(material => CopySurfaceMaterial(material)).ToArray();
                    scene.AddMesh(mesh, mesh.transform.position, mesh.transform.rotation, mesh.transform.lossyScale, materials);
                }
                paths.Add(scene.Save(name, title, guideEnglish, guideJapanese, detailEnglish, detailJapanese, renderShadows: false));
            }

            void AddDevelopment(string sourceName, string name, string title, string guideEnglish, string guideJapanese)
            {
                Scene source = EditorSceneManager.OpenScene($"{sourceName}.unity", OpenSceneMode.Single);
                Camera camera = Fixture.Find<Camera>(source).Single();
                // 元の正面では球が重なるため、両方の輪郭が見える位置から撮ります。
                bool compareSpheres = name.StartsWith("Coordinates_", StringComparison.Ordinal);
                Vector3 eye = compareSpheres ? camera.transform.position - camera.transform.right * 1.5f : camera.transform.position;
                Quaternion rotation = compareSpheres ? camera.transform.rotation * Quaternion.Euler(0, 7, 0) : camera.transform.rotation;
                float far = compareSpheres ? Mathf.Max(12000f, camera.farClipPlane) : camera.farClipPlane;
                var scene = new Fixture.ExampleScene(cameras, geometryPipeline, eye, rotation, camera.fieldOfView, camera.nearClipPlane, far);
                foreach (Light light in Fixture.Find<Light>(source))
                    scene.AddLight(light, light.transform.position, light.transform.rotation);
                foreach (MeshRenderer mesh in Fixture.Find<MeshRenderer>(source))
                {
                    Material[] materials = mesh.sharedMaterials.Select(material => material != null && material.HasProperty("_BaseColor")
                        ? CopySurfaceMaterial(material, lit: true) : LoadDefaultMaterial()).ToArray();
                    Vector3 position = mesh.transform.position;
                    // 座標比較で、同一平面に重なる箱の上面の色が描画順に依存しないようにする。
                    if (name == "Coordinates_NestedTransforms" && mesh.name == "Y軸回転Cube")
                        position.y += 0.0625f;
                    scene.AddMesh(mesh, position, mesh.transform.rotation, mesh.transform.lossyScale, materials);
                }
                paths.Add(scene.Save(name, title, guideEnglish, guideJapanese,
                    "Initial pose. CPU reference: geometry.", "開始時の配置。CPU の見本は形状。"));
            }

            void AddLongMesh(string sourceName, string cameraName, string name, string title,
                string guideEnglish, string guideJapanese, string detailEnglish, string detailJapanese,
                Func<MeshRenderer, bool> include = null)
            {
                Scene source = EditorSceneManager.OpenScene($"{s_Depth}/{sourceName}.unity", OpenSceneMode.Single);
                Camera camera = Fixture.Find<Camera>(source).Single(item => item.name == cameraName);
                Transform frame = camera.transform.parent;
                // カメラと対象を同じ枠の原点へ移し、長い形状による違いを観察します。
                var scene = new Fixture.ExampleScene(cameras, geometryPipeline, camera.transform.localPosition,
                    camera.transform.localRotation, camera.fieldOfView, camera.nearClipPlane, 200000f);
                foreach (MeshRenderer mesh in frame.GetComponentsInChildren<MeshRenderer>()
                    .Where(mesh => mesh.enabled && (include == null || include(mesh))))
                {
                    Material[] materials = mesh.sharedMaterials.Select(material => CopySurfaceMaterial(material,
                        lit: sourceName != "D07_NearPatchSelection")).ToArray();
                    scene.AddLogicalMesh(mesh, frame, materials);
                }
                foreach (Light light in Fixture.Find<Light>(source).Where(light => light.type == LightType.Directional || light.transform.IsChildOf(frame)))
                    scene.AddLight(light, light.transform.parent == frame ? light.transform.localPosition : Vector3.zero, light.transform.rotation);
                paths.Add(scene.Save(name, title, guideEnglish, guideJapanese, detailEnglish, detailJapanese, renderShadows: false));
            }

            void AddScale(string sourceName, string name, string title, string guideEnglish, string guideJapanese,
                string detailEnglish, string detailJapanese, float near, float far, string[] keys)
            {
                Scene source = EditorSceneManager.OpenScene($"{sourceName}.unity", OpenSceneMode.Single);
                MeshRenderer[] targets = keys.Select(key => Fixture.Find<MeshRenderer>(source).First(mesh =>
                    mesh.name.StartsWith(key, StringComparison.Ordinal) && mesh.GetComponent<Omni.Logical.Transform>() != null)).ToArray();
                var scene = new Fixture.ExampleScene(cameras, geometryPipeline, Vector3.zero, Quaternion.identity, 120f, near, far);
                Color[] colors = { new Color(0.22f, 0.55f, 0.9f), new Color(0.89f, 0.63f, 0.18f), new Color(0.26f, 0.76f, 0.45f) };
                Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
                for (int index = 0; index < targets.Length; index++)
                {
                    MeshRenderer mesh = targets[index];
                    float pitch = Mathf.Lerp(-35f, 35f, (float)index / (targets.Length - 1));
                    // 元のシーンでは視線上で重なるため、元の距離を使って上下に配置します。
                    Vector3 position = Quaternion.Euler(pitch, 0, 0) * (Vector3.forward * mesh.transform.localPosition.z * 1.15f);
                    Material material = D05.SaveMaterial(s_Generated, "Scale_" + index, unlit, colors[index], null, Vector2.one);
                    scene.AddMesh(mesh, position, mesh.transform.localRotation, mesh.transform.localScale, new[] { material });
                }
                paths.Add(scene.Save(name, title, guideEnglish, guideJapanese, detailEnglish, detailJapanese, renderShadows: false));
            }
        }

        private static Fixture.ExampleScene Create(Scene source, SceneAsset cameras, RenderPipelineAsset pipeline, Camera camera, Transform pose)
        {
            var scene = new Fixture.ExampleScene(cameras, pipeline, pose.position, pose.rotation,
                camera.fieldOfView, camera.nearClipPlane, camera.farClipPlane);
            foreach (Light light in Fixture.Find<Light>(source))
                scene.AddLight(light, light.transform.position, light.transform.rotation);
            return scene;
        }

        private static Material LoadDefaultMaterial()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            return D05.SaveMaterial(s_Generated, "DefaultGray", shader, new Color(0.65f, 0.65f, 0.65f), null, Vector2.one);
        }

        private static Material CopySurfaceMaterial(Material source, bool lit = false)
        {
            Shader shader = Shader.Find(lit ? "Universal Render Pipeline/Lit" : "Universal Render Pipeline/Unlit");
            string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(source));
            string name = (lit ? "Lit_" : "Depth_") + guid;
            Texture2D texture = source.HasProperty("_BaseMap") ? source.GetTexture("_BaseMap") as Texture2D : null;
            Vector2 tiling = texture != null ? source.GetTextureScale("_BaseMap") : Vector2.one;
            Material material = D05.SaveMaterial(s_Generated, name, shader, source.GetColor("_BaseColor"), texture, tiling);
            if (!lit && source.HasProperty("_Cull"))
                material.SetFloat("_Cull", source.GetFloat("_Cull"));
            EditorUtility.SetDirty(material);
            return material;
        }
    }
}
