using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Player Build が対数（Radial）を使うかの判定（<see cref="OmniBuildRadialScope"/>）の契約です。
    /// 有効な RadialCamera の無いビルドでは Omni は関与せず、有るビルドと判定できないビルドでは従来どおり準備と検査をします（Fail Closed）。
    /// </summary>
    public sealed class OmniBuildRadialScopeTests
    {
        private const string TestRoot = "Assets/Radial/Tests/BuildRadialScope";
        private const string CameraGuidToken = "@CAMERA@";
        private const string ToggleGuidToken = "@TOGGLE@";

        [SetUp]
        public void SetUp()
        {
            AssetDatabase.DeleteAsset(TestRoot);
        }

        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset(TestRoot);
        }

        [Test]
        public void Evaluate_WithoutRadialCameraOmniStaysOut_WithItOrUndeterminedOmniChecks()
        {
            var scenes = new[] { "Assets/A.unity", "Assets/B.unity" };
            OmniSceneRadialClassification standard = new(OmniSceneRadialUsage.Standard, "no RadialCamera");
            OmniSceneRadialClassification radial = new(OmniSceneRadialUsage.Radial, "B uses RadialCamera");
            OmniSceneRadialClassification undetermined = new(OmniSceneRadialUsage.Undetermined, "B could not be read");

            {
                // RadialCamera 無し: 対数を使わない（Omni は検査しない）。
                OmniBuildRadialDecision decision = OmniBuildRadialScope.Evaluate(scenes, false, _ => standard);
                Assert.That(decision.UsesRadial, Is.False);
                Assert.That(decision.Determined, Is.True);
                CollectionAssert.AreEqual(scenes, decision.Scenes);
            }
            {
                // RadialCamera 有り（どれか 1 つ）: 対数を使う（検査する）。理由はその Scene の理由。
                OmniBuildRadialDecision decision = OmniBuildRadialScope.Evaluate(
                    scenes, false, scene => scene == "Assets/B.unity" ? radial : standard);
                Assert.That(decision.UsesRadial, Is.True);
                Assert.That(decision.Determined, Is.True);
                Assert.That(decision.Reason, Is.EqualTo(radial.Reason));
            }
            {
                // 判定不能: 対数を使うものとみなす（検査する、Fail Closed）。
                OmniBuildRadialDecision decision = OmniBuildRadialScope.Evaluate(
                    scenes, false, scene => scene == "Assets/B.unity" ? undetermined : standard);
                Assert.That(decision.UsesRadial, Is.True);
                Assert.That(decision.Determined, Is.False);
                Assert.That(decision.Reason, Is.EqualTo(undetermined.Reason));
            }
            {
                // 判定不能と対数が混ざれば、確かな理由（対数）を返す。
                OmniBuildRadialDecision decision = OmniBuildRadialScope.Evaluate(
                    scenes, false, scene => scene == "Assets/A.unity" ? undetermined : radial);
                Assert.That(decision.UsesRadial, Is.True);
                Assert.That(decision.Determined, Is.True);
                Assert.That(decision.Reason, Is.EqualTo(radial.Reason));
            }
            {
                // Manager が対数を記録している（ビルドの Scene の写しへ RadialCamera が付く）なら、Scene を見ずに対数。
                OmniBuildRadialDecision decision = OmniBuildRadialScope.Evaluate(scenes, true, _ => standard);
                Assert.That(decision.UsesRadial, Is.True);
                Assert.That(decision.Determined, Is.True);
            }
            {
                // 判定する Scene が無いビルドは判定できない（対数とみなす）。
                OmniBuildRadialDecision decision = OmniBuildRadialScope.Evaluate(
                    Array.Empty<string>(), false, _ => standard);
                Assert.That(decision.UsesRadial, Is.True);
                Assert.That(decision.Determined, Is.False);
            }

            // Play の開始やテストからの直接の呼び出し（BuildReport なし）は、Player Build として扱わない（従来どおり）。
            Assert.That(OmniBuildRadialScope.IsStandardPlayerBuild(null), Is.False);
        }

        [Test]
        public void ClassifySceneText_ReadsTheEnabledStateOfRadialCamera()
        {
            const string guid = "0123456789abcdef0123456789abcdef";
            const string other = "fedcba9876543210fedcba9876543210";
            Assert.That(Usage(Scene(Behaviour(1, guid, 1))), Is.EqualTo(OmniSceneRadialUsage.Radial));
            // 標準へ戻す切替は RadialCamera を消さずに無効にする。全て無効なら対数を使わない。
            Assert.That(Usage(Scene(Behaviour(1, guid, 0), Behaviour(2, guid, 0))), Is.EqualTo(OmniSceneRadialUsage.Standard));
            // 別の script の有効な MonoBehaviour は数えない。
            Assert.That(Usage(Scene(Behaviour(1, other, 1), Behaviour(2, guid, 0))), Is.EqualTo(OmniSceneRadialUsage.Standard));
            // 1 つでも有効なら対数。
            Assert.That(Usage(Scene(Behaviour(1, guid, 0), Behaviour(2, guid, 1))), Is.EqualTo(OmniSceneRadialUsage.Radial));
            // CRLF で保存されていても読む。
            Assert.That(Usage(Scene(Behaviour(1, guid, 1)).Replace("\n", "\r\n")), Is.EqualTo(OmniSceneRadialUsage.Radial));

            // 読めないものは判定不能（対数とみなす）。
            Assert.That(Usage("binary"), Is.EqualTo(OmniSceneRadialUsage.Undetermined), "テキストでない Scene");
            Assert.That(Usage(Scene(Behaviour(1, guid, 1).Replace("  m_Enabled: 1\n", string.Empty))),
                Is.EqualTo(OmniSceneRadialUsage.Undetermined), "m_Enabled が無い");
            Assert.That(Usage(Scene(Behaviour(1, guid, 0).Replace("--- !u!114 &1\n", "--- !u!114 &1 stripped\n"))),
                Is.EqualTo(OmniSceneRadialUsage.Undetermined), "Prefab のインスタンスの RadialCamera");
            Assert.That(Usage(Scene(Behaviour(1, other, 0))), Is.EqualTo(OmniSceneRadialUsage.Undetermined),
                "依存に RadialCamera があるのに Scene ファイルに無い");
            Assert.That(OmniBuildRadialScope.ClassifySceneText("Assets/A.unity", Scene(Behaviour(1, guid, 0)), string.Empty).Usage,
                Is.EqualTo(OmniSceneRadialUsage.Undetermined), "RadialCamera の GUID が無い");

            OmniSceneRadialUsage Usage(string text) =>
                OmniBuildRadialScope.ClassifySceneText("Assets/A.unity", text, guid).Usage;
        }

        /// <summary>
        /// 保存された Scene ファイルを、開かずに判定します（RadialCamera 無し／有効な RadialCamera／無効な RadialCamera だけ／
        /// RadialCameraToggle／見つからない Scene）。
        /// </summary>
        [Test]
        public void ClassifyScene_JudgesSavedScenesWithoutOpeningThem()
        {
            string cameraGuid = ScriptGuid(typeof(RadialCamera));
            string toggleGuid = ScriptGuid(typeof(RadialCameraToggle));
            EnsureFolder(TestRoot);
            string none = WriteScene("None.unity", Scene());
            string enabled = WriteScene("Enabled.unity", Scene(Behaviour(10, CameraGuidToken, 1)), cameraGuid, toggleGuid);
            string disabled = WriteScene("Disabled.unity", Scene(Behaviour(10, CameraGuidToken, 0)), cameraGuid, toggleGuid);
            string toggle = WriteScene(
                "Toggle.unity",
                Scene(Behaviour(10, CameraGuidToken, 0), Behaviour(11, ToggleGuidToken, 1)),
                cameraGuid,
                toggleGuid);
            int loadedScenes = SceneManager.sceneCount;

            Assert.That(OmniBuildRadialScope.ClassifyScene(none).Usage, Is.EqualTo(OmniSceneRadialUsage.Standard));
            Assert.That(OmniBuildRadialScope.ClassifyScene(enabled).Usage, Is.EqualTo(OmniSceneRadialUsage.Radial));
            Assert.That(OmniBuildRadialScope.ClassifyScene(disabled).Usage, Is.EqualTo(OmniSceneRadialUsage.Standard));
            OmniSceneRadialClassification toggled = OmniBuildRadialScope.ClassifyScene(toggle);
            Assert.That(toggled.Usage, Is.EqualTo(OmniSceneRadialUsage.Radial), "実行中に RadialCamera を有効にできる");
            StringAssert.Contains("RadialCameraToggle", toggled.Reason);
            OmniSceneRadialClassification missing = OmniBuildRadialScope.ClassifyScene(TestRoot + "/Missing.unity");
            Assert.That(missing.Usage, Is.EqualTo(OmniSceneRadialUsage.Undetermined));
            StringAssert.Contains("Missing.unity", missing.Reason);
            Assert.That(SceneManager.sceneCount, Is.EqualTo(loadedScenes), "判定のために Scene を開かない");

            // ビルド全体: 有効な RadialCamera の無いビルドは対数を使わない。1 つでも有効なら使う。
            Assert.That(OmniBuildRadialScope.Evaluate(new[] { none, disabled }, false, OmniBuildRadialScope.ClassifyScene).UsesRadial,
                Is.False);
            Assert.That(OmniBuildRadialScope.Evaluate(new[] { none, enabled }, false, OmniBuildRadialScope.ClassifyScene).UsesRadial,
                Is.True);
        }

        /// <summary>
        /// 対数を使わないと判定したビルドで、処理中の Scene が有効な RadialCamera を持つ（判定の Scene とビルドの Scene の食い違い、
        /// ビルドの途中で付けた）なら止める。無効な RadialCamera と、判定に入っていた Scene は止めない。
        /// </summary>
        [Test]
        public void Backstop_StopsAStandardBuildWhoseSceneHasAnEnabledRadialCamera()
        {
            Scene scene = EditorSceneManager.NewPreviewScene();
            try
            {
                // Preview Scene の path は空です。判定に入っていた Scene として扱います。
                var decision = new OmniBuildRadialDecision(false, true, "no enabled RadialCamera in 1 scene(s)", new[] { string.Empty });
                Assert.DoesNotThrow(() => OmniBuildRadialScope.ThrowIfSceneUsesRadial(scene, decision));

                // GameObject を無効にしてから付けるので、OnEnable は走らない（Component の有効だけを見る）。
                var gameObject = new GameObject("BackstopCamera");
                gameObject.SetActive(false);
                SceneManager.MoveGameObjectToScene(gameObject, scene);
                // Camera の無い RadialCamera は OnValidate が自身を消す予約をするので、Camera を先に付けます。
                gameObject.AddComponent<Camera>();
                RadialCamera camera = gameObject.AddComponent<RadialCamera>();
                camera.enabled = false;
                Assert.DoesNotThrow(() => OmniBuildRadialScope.ThrowIfSceneUsesRadial(scene, decision), "無効な RadialCamera は止めない");

                camera.enabled = true;
                BuildFailedException exception = Assert.Throws<BuildFailedException>(
                    () => OmniBuildRadialScope.ThrowIfSceneUsesRadial(scene, decision));
                StringAssert.Contains("RadialCamera", exception.Message);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            int slash = path.LastIndexOf('/');
            EnsureFolder(path.Substring(0, slash));
            Assert.That(AssetDatabase.CreateFolder(path.Substring(0, slash), path.Substring(slash + 1)), Is.Not.Empty, path);
        }

        private static string ScriptGuid(Type type)
        {
            foreach (string guid in AssetDatabase.FindAssets(type.Name + " t:MonoScript"))
            {
                var script = AssetDatabase.LoadAssetAtPath<MonoScript>(AssetDatabase.GUIDToAssetPath(guid));
                if (script != null && script.GetClass() == type)
                {
                    return guid;
                }
            }

            Assert.Fail("script not found: " + type.FullName);
            return null;
        }

        private static string WriteScene(string name, string text, string cameraGuid = null, string toggleGuid = null)
        {
            string path = TestRoot + "/" + name;
            text = text.Replace(CameraGuidToken, cameraGuid ?? string.Empty).Replace(ToggleGuidToken, toggleGuid ?? string.Empty);
            File.WriteAllText(Path.GetFullPath(path), text);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            Assert.That(AssetDatabase.AssetPathToGUID(path), Is.Not.Empty, path);
            return path;
        }

        /// <summary>GameObject 1 つ（Transform と、渡した MonoBehaviour）の Scene の YAML です。</summary>
        private static string Scene(params string[] behaviours)
        {
            var components = new List<string> { "  - component: {fileID: 3}\n" };
            for (int index = 0; index < behaviours.Length; index++)
            {
                components.Add("  - component: {fileID: " + (10 + index) + "}\n");
            }

            return "%YAML 1.1\n" +
                   "%TAG !u! tag:unity3d.com,2011:\n" +
                   "--- !u!1 &2\n" +
                   "GameObject:\n" +
                   "  m_ObjectHideFlags: 0\n" +
                   "  m_CorrespondingSourceObject: {fileID: 0}\n" +
                   "  m_PrefabInstance: {fileID: 0}\n" +
                   "  m_PrefabAsset: {fileID: 0}\n" +
                   "  serializedVersion: 6\n" +
                   "  m_Component:\n" +
                   string.Concat(components) +
                   "  m_Layer: 0\n" +
                   "  m_Name: Camera\n" +
                   "  m_TagString: Untagged\n" +
                   "  m_Icon: {fileID: 0}\n" +
                   "  m_NavMeshLayer: 0\n" +
                   "  m_StaticEditorFlags: 0\n" +
                   "  m_IsActive: 1\n" +
                   "--- !u!4 &3\n" +
                   "Transform:\n" +
                   "  m_ObjectHideFlags: 0\n" +
                   "  m_CorrespondingSourceObject: {fileID: 0}\n" +
                   "  m_PrefabInstance: {fileID: 0}\n" +
                   "  m_PrefabAsset: {fileID: 0}\n" +
                   "  m_GameObject: {fileID: 2}\n" +
                   "  serializedVersion: 2\n" +
                   "  m_LocalRotation: {x: 0, y: 0, z: 0, w: 1}\n" +
                   "  m_LocalPosition: {x: 0, y: 0, z: 0}\n" +
                   "  m_LocalScale: {x: 1, y: 1, z: 1}\n" +
                   "  m_ConstrainProportionsScale: 0\n" +
                   "  m_Children: []\n" +
                   "  m_Father: {fileID: 0}\n" +
                   "  m_LocalEulerAnglesHint: {x: 0, y: 0, z: 0}\n" +
                   string.Concat(behaviours) +
                   "--- !u!1660057539 &9223372036854775807\n" +
                   "SceneRoots:\n" +
                   "  m_ObjectHideFlags: 0\n" +
                   "  m_Roots:\n" +
                   "  - {fileID: 3}\n";
        }

        private static string Behaviour(int fileId, string scriptGuid, int enabled)
        {
            return "--- !u!114 &" + fileId + "\n" +
                   "MonoBehaviour:\n" +
                   "  m_ObjectHideFlags: 0\n" +
                   "  m_CorrespondingSourceObject: {fileID: 0}\n" +
                   "  m_PrefabInstance: {fileID: 0}\n" +
                   "  m_PrefabAsset: {fileID: 0}\n" +
                   "  m_GameObject: {fileID: 2}\n" +
                   "  m_Enabled: " + enabled + "\n" +
                   "  m_EditorHideFlags: 0\n" +
                   "  m_Script: {fileID: 11500000, guid: " + scriptGuid + ", type: 3}\n" +
                   "  m_Name: \n" +
                   "  m_EditorClassIdentifier: \n";
        }
    }
}
