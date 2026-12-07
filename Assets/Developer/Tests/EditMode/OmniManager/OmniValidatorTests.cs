using NUnit.Framework;
using Unity.Cinemachine;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary><see cref="OmniValidator"/> の検出部品を確かめます。</summary>
    public sealed class OmniValidatorTests
    {
        /// <summary>
        /// LogicalTransform を、Transform を書く Cinemachine の部品と同じ物に付けると、有効化のときにエラーを出す
        /// (部品の型は名前から 1 回だけ探して控える。2026-11-22 に GetComponent(string) から変えたので、見落としが無いことを確かめる)。
        /// </summary>
        [TestCase(typeof(CinemachineBrain))]
        [TestCase(typeof(CinemachineCamera))]
        public void LogicalTransformReportsCinemachineWriter(System.Type writer)
        {
            GameObject go = EditorUtility.CreateGameObjectWithHideFlags(
                writer.Name, HideFlags.HideAndDontSave, typeof(Camera));
            try
            {
                go.AddComponent(writer);
                UnityEngine.TestTools.LogAssert.Expect(
                    LogType.Error,
                    new System.Text.RegularExpressions.Regex(
                        "LogicalTransform.*" + writer.Name));
                go.AddComponent<Omni.Logical.Transform>();
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void HasCinemachineTransformWriter()
        {
            {
                //CinemachineBrainを持つ
                GameObject go = EditorUtility.CreateGameObjectWithHideFlags(
                    "CinemachineBrain", HideFlags.HideAndDontSave, typeof(Camera));
                try
                {
                    go.AddComponent<CinemachineBrain>();
                    Assert.That(OmniValidator.HasCinemachineTransformWriter(go), Is.True);
                }
                finally
                {
                    Object.DestroyImmediate(go);
                }
            }
            {
                //vcam（CinemachineVirtualCameraBaseの派生のCinemachineCamera）を持つ
                GameObject go = EditorUtility.CreateGameObjectWithHideFlags(
                    "CinemachineCamera", HideFlags.HideAndDontSave);
                try
                {
                    go.AddComponent<CinemachineCamera>();
                    Assert.That(OmniValidator.HasCinemachineTransformWriter(go), Is.True);
                }
                finally
                {
                    Object.DestroyImmediate(go);
                }
            }
            {
                //Cinemachineを持たない
                GameObject go = EditorUtility.CreateGameObjectWithHideFlags(
                    "Camera", HideFlags.HideAndDontSave, typeof(Camera));
                try
                {
                    Assert.That(OmniValidator.HasCinemachineTransformWriter(go), Is.False);
                }
                finally
                {
                    Object.DestroyImmediate(go);
                }
            }
        }
    }
}
