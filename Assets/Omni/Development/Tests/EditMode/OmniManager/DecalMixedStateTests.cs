using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 変換前と変換後のDecal Shaderを混在させない契約の検証です。
    /// 対数への切替でDecal Projectorの材質を変換できないときは、切替を失敗にして全てを元へ戻します
    /// （Decalだけ変換前のまま、ほかが変換後になる状態を作らない）。
    /// </summary>
    public sealed class DecalMixedStateTests
    {
        private const string TempFolder = "Assets/Omni/Development/Tests/EditMode/OmniManager/_DecalMixedStateTemp";
        private const string PackageDecalGraph = "Packages/com.unity.render-pipelines.universal/Shaders/Decal.shadergraph";

        // G:の全体切替は孤児の掃除などで数分かかる（隔離コピーは数十秒）。
        [Test, Timeout(900000)]
        public void SwitchToLogarithmic_FailsAndRollsBack_WhenTheDecalMaterialCannotBeConverted()
        {
            Assert.That(EditorApplication.isPlaying, Is.False);
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Assert.That(SceneManager.GetSceneAt(i).isDirty, Is.False,
                    "The test requires saved scenes before restoring the scene setup.");
            }

            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                // 壊したGraphの取り込みは、Unity自身がParse errorを出します（この試験が意図して作った壊れた入力）。
                LogAssert.ignoreFailingMessages = true;
                Directory.CreateDirectory(TempFolder);
                AssetDatabase.Refresh();

                // 変換できないDecal Graph: 元のGraphからAlphaを有効にするAffects*を全て外し、Alpha Blockを無効にします。
                string source = File.ReadAllText(Path.GetFullPath(PackageDecalGraph));
                string damaged = System.Text.RegularExpressions.Regex.Replace(
                    source, "\"(affectsAlbedo|affectsNormalBlend|affectsNormal|affectsMAOS|affectsEmission)\"\\s*:\\s*true",
                    "\"$1\": false");
                Assert.That(damaged, Is.Not.EqualTo(source), "The damaged graph must differ from the source.");
                string graphPath = TempFolder + "/DamagedDecal.shadergraph";
                File.WriteAllText(Path.GetFullPath(graphPath), damaged);
                AssetDatabase.ImportAsset(graphPath, ImportAssetOptions.ForceSynchronousImport);
                Shader damagedShader = AssetDatabase.LoadAssetAtPath<Shader>(graphPath);
                Assert.That(damagedShader, Is.Not.Null, "The damaged graph must import as a shader.");

                var decalMaterial = new Material(damagedShader) { name = "DamagedDecalMaterial" };
                string decalMaterialPath = TempFolder + "/DamagedDecal.mat";
                AssetDatabase.CreateAsset(decalMaterial, decalMaterialPath);
                var litMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "FloorLit" };
                string litMaterialPath = TempFolder + "/FloorLit.mat";
                AssetDatabase.CreateAsset(litMaterial, litMaterialPath);

                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var cameraObject = new GameObject("Camera", typeof(Camera));
                cameraObject.transform.position = new Vector3(0f, 5f, -5f);
                cameraObject.transform.LookAt(Vector3.zero);
                var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
                floor.name = "Floor";
                floor.GetComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(litMaterialPath);
                var projectorObject = new GameObject("Decal", typeof(DecalProjector));
                projectorObject.transform.SetPositionAndRotation(new Vector3(0f, 1f, 0f), Quaternion.Euler(90f, 0f, 0f));
                var projector = projectorObject.GetComponent<DecalProjector>();
                projector.material = AssetDatabase.LoadAssetAtPath<Material>(decalMaterialPath);
                string scenePath = TempFolder + "/MixedState.unity";
                Assert.That(EditorSceneManager.SaveScene(scene, scenePath), Is.True);

                Shader decalShaderBefore = projector.material.shader;
                Shader floorShaderBefore = floor.GetComponent<MeshRenderer>().sharedMaterial.shader;
                string cameraRadialBefore = cameraObject.GetComponent("RadialCamera") != null ? "present" : "absent";

                RadialRenderingSwitch.RadialRenderingSwitchResult result =
                    RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);

                string detail = $"succeeded={result.Succeeded} failedAt={result.FailedAt} reason={result.Reason}";
                TestContext.WriteLine(detail);
                DecalProjector afterProjector = Object.FindObjectsByType<DecalProjector>(FindObjectsInactive.Include)
                    .Single(item => item.name == "Decal");
                MeshRenderer afterFloor = GameObject.Find("Floor").GetComponent<MeshRenderer>();
                bool decalConverted = afterProjector.material.shader != decalShaderBefore;
                bool floorConverted = afterFloor.sharedMaterial.shader != floorShaderBefore;
                bool radialCameraAdded = GameObject.Find("Camera").GetComponent("RadialCamera") != null &&
                    cameraRadialBefore == "absent";

                if (result.Succeeded)
                {
                    // 切替が成功したなら、Decalも変換されていなければなりません（混在させない）。
                    Assert.That(decalConverted, Is.True,
                        "MIXED STATE: the switch succeeded but the Decal material stayed unconverted. " + detail);
                }
                else
                {
                    // 失敗したなら、Decal・床・カメラの全てが元のままでなければなりません。
                    Assert.That(decalConverted, Is.False, "The failed switch must roll the Decal material back. " + detail);
                    Assert.That(floorConverted, Is.False, "MIXED STATE: the floor was converted although the switch failed. " + detail);
                    Assert.That(radialCameraAdded, Is.False, "The failed switch must not leave a RadialCamera. " + detail);
                }
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
                RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Standard);
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                AssetDatabase.DeleteAsset(TempFolder);
                if (setup.Length > 0 && setup.Any(item => item.isLoaded && item.isActive))
                    EditorSceneManager.RestoreSceneManagerSetup(setup);
            }
        }
    }
}
