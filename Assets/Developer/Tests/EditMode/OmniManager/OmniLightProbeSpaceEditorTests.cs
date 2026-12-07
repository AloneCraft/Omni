using NUnit.Framework;
using Omni.Editor.BatchRendering;
using Omni.Lighting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// OmniLightProbeSpaceのInspectorから、Sceneを変更せずにLight Probe空間診断を実行できることを確認します。
    /// Test Runnerの未保存Sceneへ依存しないよう、Preview Sceneで検証します。
    /// </summary>
    public sealed class OmniLightProbeSpaceEditorTests
    {
        private Scene m_Scene;
        private bool m_SuppressedBefore;

        [SetUp]
        public void SetUp()
        {
            m_SuppressedBefore = OmniLightProbeSpaceNotificationMonitor.SuppressAutomaticChecksForTests;
            OmniLightProbeSpaceNotificationMonitor.SuppressAutomaticChecksForTests = true;
            m_Scene = EditorSceneManager.NewPreviewScene();
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Scene.IsValid())
            {
                EditorSceneManager.ClosePreviewScene(m_Scene);
            }

            OmniLightProbeSpaceNotificationMonitor.SuppressAutomaticChecksForTests = m_SuppressedBefore;
        }

        [Test]
        public void CreateInspectorGUI()
        {
            OmniLightProbeSpace space = CreateSpace();
            UnityEditor.Editor editor = UnityEditor.Editor.CreateEditor(space);
            try
            {
                {
                    //InspectorにValidateボタンと結果の表示先がある
                    VisualElement root = editor.CreateInspectorGUI();
                    Assert.That(root, Is.Not.Null);
                    Assert.That(
                        root.Q<Button>(OmniLightProbeSpaceEditor.ValidateButtonName),
                        Is.Not.Null);
                    Assert.That(
                        root.Q(OmniLightProbeSpaceEditor.ReportContainerName),
                        Is.Not.Null);
                }
            }
            finally
            {
                Object.DestroyImmediate(editor);
            }
        }

        [Test]
        public void Validate()
        {
            {
                //ValidateはComponentのSceneを診断し、Sceneを変更しない
                OmniLightProbeSpace space = CreateSpace();
                Assert.That(m_Scene.isDirty, Is.False);

                OmniLightProbeSpaceValidationReport report = OmniLightProbeSpaceEditor.Validate(space);

                Assert.That(report, Is.Not.Null);
                Assert.That(report.Scene, Is.EqualTo(m_Scene));
                Assert.That(report.Status, Is.EqualTo(OmniLightProbeSpaceStatus.NotApplicable));
                Assert.That(m_Scene.isDirty, Is.False);
            }
            {
                //Componentが無ければ診断しない
                Assert.That(OmniLightProbeSpaceEditor.Validate(null), Is.Null);
            }
        }

        private OmniLightProbeSpace CreateSpace()
        {
            var root = new GameObject("Light Probe Space Editor Test Root");
            SceneManager.MoveGameObjectToScene(root, m_Scene);
            return root.AddComponent<OmniLightProbeSpace>();
        }
    }
}
