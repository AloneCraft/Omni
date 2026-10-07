using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 保存しないGameObject（LODの地面パッチなど）の作成・破棄で<c>hierarchyChanged</c>が連続して発火しても、
    /// Omni Managerが再走査を頼まない（画面が振動しない）ことの回帰です。再走査の入力の署名が、
    /// 保存対象のRendererだけで変わることを確かめます。
    /// </summary>
    public sealed class OmniManagerHierarchySignatureTests
    {
        private SceneSetup[] m_PreviousSceneSetup;

        [SetUp]
        public void SetUp()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Assert.That(SceneManager.GetSceneAt(index).isDirty, Is.False,
                    "編集中のSceneを差し替えるテストではdirtyなSceneを保存せず保護します。");
            }

            m_PreviousSceneSetup = EditorSceneManager.GetSceneManagerSetup();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [TearDown]
        public void TearDown()
        {
            if (m_PreviousSceneSetup != null &&
                m_PreviousSceneSetup.Any(setup => !string.IsNullOrEmpty(setup.path)))
            {
                EditorSceneManager.RestoreSceneManagerSetup(m_PreviousSceneSetup);
            }
            else
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        [Test]
        public void Signature_IgnoresNonPersistentObjects_AndTracksPersistentRenderers()
        {
            string empty = OmniManagerWindow.BuildPersistentContentSignature();

            // 保存しないRenderer（地面パッチ相当）を作って壊しても、署名は変わらない。
            var patch = new GameObject("patch") { hideFlags = HideFlags.HideAndDontSave };
            patch.AddComponent<MeshFilter>();
            patch.AddComponent<MeshRenderer>();
            Assert.That(OmniManagerWindow.BuildPersistentContentSignature(), Is.EqualTo(empty),
                "保存しないGameObjectの作成は再走査の入力を変えません。");
            Object.DestroyImmediate(patch);
            Assert.That(OmniManagerWindow.BuildPersistentContentSignature(), Is.EqualTo(empty));

            // 保存対象のRendererは署名を変える（追加、名前、material）。
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                string added = OmniManagerWindow.BuildPersistentContentSignature();
                Assert.That(added, Is.Not.EqualTo(empty), "保存対象のRendererの追加は署名を変えます。");

                cube.name = "renamed cube";
                string renamed = OmniManagerWindow.BuildPersistentContentSignature();
                Assert.That(renamed, Is.Not.EqualTo(added), "名前の変更は一覧の場所の表示が変わるので署名を変えます。");

                cube.GetComponent<MeshRenderer>().sharedMaterial = null;
                Assert.That(OmniManagerWindow.BuildPersistentContentSignature(), Is.Not.EqualTo(renamed),
                    "materialの変更は署名を変えます。");
            }
            finally
            {
                Object.DestroyImmediate(cube);
            }

            Assert.That(OmniManagerWindow.BuildPersistentContentSignature(), Is.EqualTo(empty));
        }
    }
}
