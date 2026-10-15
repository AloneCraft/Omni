using System.Collections;
using System.Linq;
using NUnit.Framework;
using Omni.Editor.Diagnostics;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.TestSupport
{
    /// <summary>
    /// Scene Viewを使うテストの共通の補助です。Omni.Manager.Tests と OmniVerification.Tests で
    /// 同じ本体が複製されていた CaptureSceneView と Find&lt;T&gt; をまとめています。
    /// </summary>
    public static class SceneViewTestSupport
    {
        /// <summary>Scene Viewを描いたGPU画像を path（.png）へ保存します。180フレーム待って、終わらなければ失敗します。</summary>
        public static IEnumerator CaptureSceneView(string path)
        {
            bool completed = false;
            bool succeeded = false;
            string report = null;
            OmniSceneViewCapture.Begin(
                path,
                (ok, evidence) =>
                {
                    completed = true;
                    succeeded = ok;
                    report = evidence;
                });
            for (int frame = 0; frame < 180 && !completed; frame++)
            {
                yield return null;
            }
            Assert.That(completed && succeeded, Is.True, report);
        }

        /// <summary>Scene内のルート以下から、名前が一致するComponentをちょうど1つ探します（無効なObjectも含む）。</summary>
        public static T Find<T>(Scene scene, string name) where T : Component =>
            scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true))
                .Single(component => component.name == name);
    }
}
