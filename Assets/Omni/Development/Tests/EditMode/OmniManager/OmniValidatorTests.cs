using NUnit.Framework;
using Unity.Cinemachine;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary><see cref="OmniValidator"/> の検出部品を確かめます。</summary>
    public sealed class OmniValidatorTests
    {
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
