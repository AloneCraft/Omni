using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.Bake;
using Omni.Converter;
using Omni.Rendering.Radial;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 焼き込みのデータの GUID と名前が、Scene の GUID だけから決まることを検証します。
    /// どの Scene をどの順で焼き込んでも、消して作り直しても、同じデータに同じ GUID が付きます。
    /// </summary>
    public sealed class RadialBakeAssetIdentityTests
    {
        private const string BakeFolder = "Assets/Radial/Bake";
        private string m_Folder;
        private string m_Name;
        private Scene m_PreviousScene;
        private HashSet<string> m_ExistingBakes;
        private readonly List<Scene> m_Scenes = new List<Scene>();

        [SetUp]
        public void SetUp()
        {
            string id = Guid.NewGuid().ToString("N");
            m_Folder = "Assets/OmniBakeIdentityFixture_" + id;
            m_Name = "BakeIdentity_" + id;
            m_PreviousScene = SceneManager.GetActiveScene();
            m_ExistingBakes = new HashSet<string>(BakeFiles());
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(m_Folder));
            AssetDatabase.CreateFolder(m_Folder, "A");
            AssetDatabase.CreateFolder(m_Folder, "B");
        }

        [TearDown]
        public void TearDown()
        {
            foreach (Scene scene in m_Scenes)
                if (scene.IsValid() && scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
            m_Scenes.Clear();
            if (m_PreviousScene.IsValid() && m_PreviousScene.isLoaded) SceneManager.SetActiveScene(m_PreviousScene);
            AssetDatabase.DeleteAsset(m_Folder);
            foreach (string file in BakeFiles())
                if (!m_ExistingBakes.Contains(file)) AssetDatabase.DeleteAsset(file);
            RadialGlobalRenderSystem.MarkDirty();
        }

        [Test]
        public void DeletedBake_IsRecreatedWithTheSameGuidAndName()
        {
            Scene scene = OpenScene("A");
            string path = Bake(scene, out string guid);

            Assert.That(AssetDatabase.DeleteAsset(path), Is.True);
            string recreatedPath = Bake(scene, out string recreatedGuid);

            Assert.That(recreatedGuid, Is.EqualTo(guid));
            Assert.That(recreatedPath, Is.EqualTo(path));
        }

        [Test]
        public void ScenesWithTheSameName_HaveTheirOwnBakesInAnyOrder()
        {
            Scene a = OpenScene("A");
            Scene b = OpenScene("B");
            Assert.That(a.name, Is.EqualTo(b.name));
            string pathA = Bake(a, out string guidA);
            string pathB = Bake(b, out string guidB);
            Assert.That(pathB, Is.Not.EqualTo(pathA));

            Assert.That(AssetDatabase.DeleteAsset(pathA), Is.True);
            Assert.That(AssetDatabase.DeleteAsset(pathB), Is.True);
            Assert.That(Bake(b, out string recreatedB), Is.EqualTo(pathB));
            Assert.That(Bake(a, out string recreatedA), Is.EqualTo(pathA));

            Assert.That(recreatedA, Is.EqualTo(guidA));
            Assert.That(recreatedB, Is.EqualTo(guidB));
        }

        [Test]
        public void MovedSceneAndMovedBake_KeepUsingTheSameBake()
        {
            Scene scene = OpenScene("A");
            string path = Bake(scene, out string guid);
            Assert.That(AssetDatabase.MoveAsset(path, m_Folder + "/Moved.asset"), Is.Empty);
            Assert.That(AssetDatabase.MoveAsset(scene.path, m_Folder + "/Renamed.unity"), Is.Empty);

            Assert.That(Bake(SceneManager.GetSceneByPath(m_Folder + "/Renamed.unity"), out string again),
                Is.EqualTo(m_Folder + "/Moved.asset"));
            Assert.That(again, Is.EqualTo(guid));
        }

        /// <summary>GUID を計算で決める前に作った、Scene の名前のデータは、GUID を変えずにそのまま使います。</summary>
        [Test]
        public void BakeNamedAfterTheScene_IsReusedWithoutChangingItsGuid()
        {
            Scene scene = OpenScene("A");
            string oldPath = CreateOldBake(AssetDatabase.AssetPathToGUID(scene.path));
            string oldGuid = AssetDatabase.AssetPathToGUID(oldPath);

            Assert.That(Bake(scene, out string guid), Is.EqualTo(oldPath));
            Assert.That(guid, Is.EqualTo(oldGuid));
        }

        [Test]
        public void BakeNamedAfterAnotherSceneWithTheSameName_IsLeftAlone()
        {
            Scene a = OpenScene("A");
            Scene b = OpenScene("B");
            string oldPath = CreateOldBake(AssetDatabase.AssetPathToGUID(a.path));
            byte[] before = File.ReadAllBytes(oldPath);

            Assert.That(Bake(b, out _), Is.Not.EqualTo(oldPath));
            Assert.That(File.ReadAllBytes(oldPath), Is.EqualTo(before));
        }

        /// <summary>段階 2 の Material の写しは正しい生成物なので、検査は何も報告しません。</summary>
        [Test]
        public void Validator_DoesNotReportMaterialCopiesThatOmniMakes()
        {
            string path = m_Folder + "/Source.mat";
            AssetDatabase.CreateAsset(new Material(Shader.Find("Universal Render Pipeline/Lit")), path);
            Material source = AssetDatabase.LoadAssetAtPath<Material>(path);
            OmniMaterialCopies.SetRootForTests(OmniGeneratedAssetPaths.UserDataRoot + "/" + Path.GetFileName(m_Folder));
            try
            {
                Material copy = OmniMaterialCopies.Write(
                    new[] { new OmniMaterialCopies.Copy(OmniMaterialCopies.Kind.Radial, new Material(source), source) }, null)[0];
                string copyPath = AssetDatabase.GetAssetPath(copy);
                foreach (OmniIssue issue in OmniValidator.ValidateAll())
                    Assert.That(issue.TargetAssetPath, Is.Not.EqualTo(copyPath), issue.Description);
            }
            finally
            {
                OmniMaterialCopies.SetRootForTests(null);
                AssetDatabase.DeleteAsset(OmniGeneratedAssetPaths.UserDataRoot + "/" + Path.GetFileName(m_Folder));
            }
        }

        private static string[] BakeFiles() => Directory.Exists(BakeFolder)
            ? Array.ConvertAll(Directory.GetFiles(BakeFolder, "*.asset"), file => file.Replace('\\', '/'))
            : Array.Empty<string>();

        private Scene OpenScene(string folder)
        {
            string path = m_Folder + "/" + folder + "/" + m_Name + ".unity";
            File.WriteAllText(path,
                "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n" +
                "--- !u!1660057539 &9223372036854775807\nSceneRoots:\n  m_Roots: []\n");
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            m_Scenes.Add(scene);
            var host = new GameObject("Bake Camera");
            SceneManager.MoveGameObjectToScene(host, scene);
            Camera camera = host.AddComponent<Camera>();
            camera.enabled = false;
            RadialCamera.GetOrAdd(camera);
            return scene;
        }

        // 毎回空の Registry を渡し、Registry が無くなった Project と同じ条件で焼き込みます。
        private static string Bake(Scene scene, out string guid)
        {
            RadialBakeRegistry registry = ScriptableObject.CreateInstance<RadialBakeRegistry>();
            try
            {
                RadialCamera driver = null;
                foreach (GameObject root in scene.GetRootGameObjects())
                    if (root.TryGetComponent(out RadialBakeBinding binding)) UnityEngine.Object.DestroyImmediate(binding.gameObject);
                    else if (driver == null) driver = root.GetComponentInChildren<RadialCamera>();
                RadialBaker.UpdateSceneBakeAfterSwitch(scene, driver, registry, bakeUnregisteredScene: true);
                Assert.That(registry.TryGetData(AssetDatabase.AssetPathToGUID(scene.path), out BakeData data), Is.True);
                string path = AssetDatabase.GetAssetPath(data);
                guid = AssetDatabase.AssetPathToGUID(path);
                Assert.That(File.ReadAllText(path + ".meta"), Does.Contain(guid));
                Assert.That(data.SceneGuid, Is.EqualTo(AssetDatabase.AssetPathToGUID(scene.path)));
                return path;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(registry);
            }
        }

        private string CreateOldBake(string sceneGuid)
        {
            var data = ScriptableObject.CreateInstance<BakeData>();
            data.SetData(sceneGuid, default, default, false, "old", Array.Empty<BakeEntry>(), Array.Empty<FarFieldGroup>());
            if (!AssetDatabase.IsValidFolder(BakeFolder))
            {
                Directory.CreateDirectory(BakeFolder);
                AssetDatabase.Refresh();
            }
            string path = BakeFolder + "/" + m_Name + ".RadialBake.asset";
            AssetDatabase.CreateAsset(data, path);
            return path;
        }
    }
}
