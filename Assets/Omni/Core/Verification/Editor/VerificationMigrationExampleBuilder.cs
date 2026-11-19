using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Fixture = Omni.Verification.Editor.ShaderComparisonExampleBuilder;
using L = Omni.Logical;

namespace Omni.Verification.Editor
{
    /// <summary>機能検証のシーンから、Examples に一つずつ撮影用シーンを作ります。</summary>
    public static class VerificationMigrationExampleBuilder
    {
        internal const string LunarApproach = "Distance_LunarApproach";
        internal const string DecalOctave = "Decal_CheckerFootprint";
        internal const string FloorUv = "Texture_FloorUvAtHighViewScale";
        internal const string TerrainSandWithGround = "Vfx_TerrainSandWithGround";
        internal const string TerrainSandWithoutGround = "Vfx_TerrainSandWithoutGround";
        private const string Development = "Assets/Omni/Development/";
        private const string DevelopmentRenderingCoverage = Development + "Verification/Fixtures/RenderingCoverage/";
        private static readonly string DecalAssets = RenderingRegressionSceneBuilder.Generated + "/DecalExamples";

        /// <summary>指定した比較サンプルを保存し、Editor が開いていたシーン構成を復元します。</summary>
        public static string Build(string name)
        {
            SceneSetup[] previous = DistanceComparisonSceneBuilder.RequireCleanEditMode();
            SceneAsset cameras = AssetDatabase.LoadAssetAtPath<SceneAsset>(OmniComparisonSceneLoader.SharedCameraPath);
            if (cameras == null) throw new IOException("共通シーン 3Cameras.unity が見つかりません。");
            string generated = RenderingRegressionSceneBuilder.Generated + "/BasicExamples";
            LongTriangleDepthVerificationSceneBuilder.EnsureFolder(generated);
            try
            {
                string path = name switch
                {
                    LunarApproach => BuildLunarApproach(cameras, generated),
                    DecalOctave => BuildDecalOctave(cameras),
                    FloorUv => BuildFloorUv(cameras),
                    _ => throw new ArgumentException("比較サンプル名が見つかりません。 " + name, nameof(name)),
                };
                AssetDatabase.SaveAssets();
                return path;
            }
            finally
            {
                EditorSceneManager.RestoreSceneManagerSetup(previous);
            }
        }

        private static string BuildLunarApproach(SceneAsset cameras, string generated)
        {
            string original = OmniProductPaths.Combine("Verification/Fixtures/Shaders/EarthToMoonStandardComparison.unity");
            Scene source = EditorSceneManager.OpenScene(original, OpenSceneMode.Single);
            Camera camera = Fixture.Find<Camera>(source).Single(item => item.name == "Standard Main Camera");
            RenderPipelineAsset pipeline = DistanceComparisonSceneBuilder.CreateComparisonPipeline(
                generated, "BasicExamples", RenderingMode.ForwardPlus);
            // 元の飛行経路が保存した8.4秒時点のカメラ姿勢を、3列の固定視点として使います。
            // 月面への距離に合わせ、標準だけ Near を遠くにして24ビットの深度範囲を使います。
            var scene = new Fixture.ExampleScene(cameras, pipeline, camera.transform.position, camera.transform.rotation,
                camera.fieldOfView, 1000f, camera.farClipPlane);
            foreach (MeshRenderer mesh in Fixture.Find<MeshRenderer>(source))
                scene.AddMesh(mesh, mesh.transform.position, mesh.transform.rotation, mesh.transform.lossyScale,
                    bakeNearPatch: mesh.name == "StandardMoon");
            foreach (Light light in Fixture.Find<Light>(source))
                scene.AddLight(light, light.transform.position, light.transform.rotation);

            return scene.Save(LunarApproach, "月への接近",
                "Compare the Moon's outline and the shading across the curved surface.",
                "月の輪郭と、曲面の明るさの変化を見比べてください。",
                "The original flight at 8.4 s. CPU shows the shape and direct light.",
                "元の飛行経路の8.4秒。CPU の見本は月の形と直接光。", renderShadows: false,
                radialRange: (L.ScalarField.FromString("0.03"), (L.ScalarField)RadialCamera.DefaultFarClip));
        }

        private static string BuildDecalOctave(SceneAsset cameras)
        {
            var pipeline = DecalComparisonExampleBuilder.CreatePipeline();
            Scene source = EditorSceneManager.OpenScene(DevelopmentRenderingCoverage + "DecalOctaveDemo.unity", OpenSceneMode.Single);
            Camera camera = Fixture.Find<Camera>(source).Single();
            var scene = new Fixture.ExampleScene(cameras, pipeline, camera.transform.position, camera.transform.rotation,
                camera.fieldOfView, camera.nearClipPlane, camera.farClipPlane);
            foreach (MeshRenderer mesh in Fixture.Find<MeshRenderer>(source))
                scene.AddMesh(mesh, mesh.transform.position, mesh.transform.rotation, mesh.transform.lossyScale);
            foreach (Light light in Fixture.Find<Light>(source))
                scene.AddLight(light, light.transform.position, light.transform.rotation);

            // 模様と投影体を引き継ぎ、配布用サンプルではパッケージ標準の Decal Graph を使います。
            Texture2D texture = GetDecalChecker();
            Material template = AssetDatabase.LoadAssetAtPath<Material>(DecalVerificationSceneBuilder.CheckerMaterialPath);
            Material material = CopyMaterial(template, "DecalFootprintChecker", template?.shader);
            material.SetTexture("Base_Map", texture);
            EditorUtility.SetDirty(material);
            foreach (DecalProjector projector in Fixture.Find<DecalProjector>(source))
                DecalComparisonExampleBuilder.AddProjector(scene, projector, material);

            return scene.Save(DecalOctave, "デカールの投影範囲",
                "Compare the checkerboard and where its four edges meet the floor markers.",
                "市松模様と、その四辺が床の目印に合うかを見比べてください。",
                "The CPU computes the footprint and checkerboard from the floor geometry.",
                "CPU も床の位置から投影範囲と市松模様を計算します。", requireDepthTexture: true,
                referenceProjectDecalColor: true);
        }

        private static string BuildFloorUv(SceneAsset cameras)
        {
            var pipeline = DecalComparisonExampleBuilder.CreatePipeline();
            Scene source = EditorSceneManager.OpenScene(DevelopmentRenderingCoverage + "FloorUvDemo.unity", OpenSceneMode.Single);
            Camera camera = Fixture.Find<Camera>(source).Single();
            string materials = Development + "Verification/Generated/Materials/";
            Material sourceMaterial = AssetDatabase.LoadAssetAtPath<Material>(materials + "FloorUvDemo_Current.mat");
            Shader lit = AssetDatabase.LoadAssetAtPath<Shader>("Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader");
            Material floor = CopyMaterial(sourceMaterial, "FloorUvChecker", lit);
            Texture2D checker = GetDecalChecker();
            floor.SetTexture("_BaseMap", checker);
            if (floor.HasProperty("_MainTex")) floor.SetTexture("_MainTex", checker);
            EditorUtility.SetDirty(floor);

            MeshRenderer receiver = Fixture.Find<MeshRenderer>(source).Single(mesh => mesh.name == DecalVerificationSceneBuilder.ReceiverName);
            string meshPath = AssetDatabase.GetAssetPath(receiver.GetComponent<MeshFilter>().sharedMesh);
            Mesh floorMesh = CopyAsset<Mesh>(meshPath, DecalAssets + "/FloorUvCheckerQuad.asset");
            var scene = new Fixture.ExampleScene(cameras, pipeline, camera.transform.position, camera.transform.rotation,
                camera.fieldOfView, camera.nearClipPlane, camera.farClipPlane);
            foreach (MeshRenderer mesh in Fixture.Find<MeshRenderer>(source))
            {
                bool isFloor = mesh == receiver;
                scene.AddMesh(mesh, mesh.transform.position, mesh.transform.rotation, mesh.transform.lossyScale,
                    materialOverride: isFloor ? new[] { floor } : null, meshOverride: isFloor ? floorMesh : null);
            }
            foreach (Light light in Fixture.Find<Light>(source))
                scene.AddLight(light, light.transform.position, light.transform.rotation);

            // Camera の 3 cm と論理 Near の 0.3 mm で、元の床 UV 試験の View Scale M=100 を再現します。
            return scene.Save(FloorUv, "対数の倍率を上げたときの床の模様",
                "Compare the floor pattern at its edges and across the diagonal between the two triangles.",
                "床の端と、2枚の三角形が接する対角線で、市松模様を見比べてください。",
                "The pattern comes from the floor material. Omni uses View Scale M=100.",
                "模様は床の材質。対数列の View Scale M=100。", renderShadows: false,
                radialRange: (L.ScalarField.FromString("0.0003"), L.ScalarField.FromString("1000")));
        }

        private static Texture2D GetDecalChecker() => CopyAsset<Texture2D>(
            Development + "Verification/Generated/Materials/DecalTerminalChecker_Texture.asset", DecalAssets + "/DecalFootprintChecker.asset");

        private static T CopyAsset<T>(string source, string destination) where T : UnityEngine.Object
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(destination);
            if (asset == null && AssetDatabase.CopyAsset(source, destination))
                asset = AssetDatabase.LoadAssetAtPath<T>(destination);
            if (asset == null) throw new IOException("比較に必要な資産を複製できません。 " + source);
            return asset;
        }

        private static Material CopyMaterial(Material template, string name, Shader shader)
        {
            if (template == null || shader == null) throw new IOException("比較に必要な材質が見つかりません。 " + name);
            string path = DecalAssets + "/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            if (material.shader != shader) material.shader = shader;
            material.CopyPropertiesFromMaterial(template);
            return material;
        }
    }
}
