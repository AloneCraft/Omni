using NUnit.Framework;
using Omni.Development.WindowCapture;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 窓の撮影(<see cref="OmniWindowCapture"/>)が、この Unity の版で使えることを確かめます。
    /// AI が比較表示の見た目を確かめる入口なので、Unity の版が変わって内部の関数が無くなったら、ここで分かるようにします。
    /// </summary>
    public sealed class OmniWindowCaptureTests
    {
        [Test]
        public void TheInternalGrabIsAvailableInThisUnityVersion()
        {
            Assert.That(OmniWindowCapture.IsAvailable, Is.True,
                "GUIView.GrabPixels was not found; the window capture for AI checks no longer works in this Unity version.");
        }

        [Test]
        public void ASceneViewCaptureHasTheWindowSizeAndIsNotBlank()
        {
            SceneView view = SceneView.lastActiveSceneView;
            if (view == null)
            {
                Assert.Ignore("No Scene View is open (batch mode); the capture needs a window.");
            }

            Texture2D image = OmniWindowCapture.Capture(view);
            try
            {
                float scale = EditorGUIUtility.pixelsPerPoint;
                Assert.That(image.width, Is.EqualTo(Mathf.Max(1, Mathf.RoundToInt(view.position.width * scale))));
                Assert.That(image.height, Is.EqualTo(Mathf.Max(1, Mathf.RoundToInt(view.position.height * scale))));
                // 窓には少なくともツールバーと描画の領域があるので、全部の画素が同じ色にはならない。
                Color32[] pixels = image.GetPixels32();
                bool varied = false;
                for (int i = 1; i < pixels.Length && !varied; i++)
                {
                    varied = !pixels[i].Equals(pixels[0]);
                }

                Assert.That(varied, Is.True, "the capture is a single color");
            }
            finally
            {
                Object.DestroyImmediate(image);
            }
        }
    }
}
