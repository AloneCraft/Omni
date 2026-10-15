using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Editor.Build;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    public sealed class OmniForwardPlusOnlyBuildScopeTests
    {
        [Test]
        public void Begin()
        {
            var forward = ScriptableObject.CreateInstance<UniversalRendererData>();
            forward.renderingMode = RenderingMode.Forward;
            UniversalRenderPipelineAsset asset = UniversalRenderPipelineAsset.Create(forward);
            try
            {
                var assets = new List<UniversalRenderPipelineAsset> { asset };
                {
                    // カメラが使わない Forward の Renderer は、範囲の中だけ Forward+ になり、Dispose で戻る
                    using (OmniForwardPlusOnlyBuildScope scope =
                           OmniForwardPlusOnlyBuildScope.Begin(assets, new HashSet<ScriptableRendererData>()))
                    {
                        Assert.AreEqual(RenderingMode.ForwardPlus, forward.renderingMode);
                        CollectionAssert.AreEqual(new[] { forward.name }, scope.SwitchedRendererNames);
                    }

                    Assert.AreEqual(RenderingMode.Forward, forward.renderingMode);
                }
                {
                    // 測定用に止めている間は、何も切り替えない（プロジェクトの資産にも触れない）
                    OmniForwardPlusOnlyBuildScope.Enabled = false;
                    try
                    {
                        using (OmniForwardPlusOnlyBuildScope scope =
                               OmniForwardPlusOnlyBuildScope.Begin(BuildTarget.StandaloneWindows64, new string[0]))
                        {
                            CollectionAssert.IsEmpty(scope.SwitchedRendererNames);
                        }
                    }
                    finally
                    {
                        OmniForwardPlusOnlyBuildScope.Enabled = true;
                    }
                }
                {
                    // カメラが使う Forward の Renderer があれば、見た目が変わるので何も変えずに止める
                    Assert.Throws<InvalidOperationException>(() =>
                        OmniForwardPlusOnlyBuildScope.Begin(assets, new HashSet<ScriptableRendererData> { forward }));
                    Assert.AreEqual(RenderingMode.Forward, forward.renderingMode);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(asset);
                UnityEngine.Object.DestroyImmediate(forward);
            }
        }

        private const string TestRoot = "Assets/Radial/Tests/ForwardPlusOnlyBuildScope";

        /// <summary>
        /// ビルドの間に Renderer の資産が読み直されて、切り替えたときに掴んだ参照が偽の null になっても、資産パスから読み直して
        /// 元の方式へ戻し、ファイルへ保存する（掴んだ参照のままだと黙って飛ばし、Forward+ のまま残っていた）。
        /// </summary>
        [Test]
        public void Dispose_RestoresARendererAssetReloadedDuringTheBuild()
        {
            AssetDatabase.DeleteAsset(TestRoot);
            EnsureFolder(TestRoot);
            string path = TestRoot + "/ForwardRenderer.asset";
            string scratch = TestRoot + "/ForwardRendererScratch.asset";
            var forward = ScriptableObject.CreateInstance<UniversalRendererData>();
            forward.renderingMode = RenderingMode.Forward;
            UniversalRenderPipelineAsset asset = null;
            try
            {
                AssetDatabase.CreateAsset(forward, path);
                AssetDatabase.SaveAssets();
                asset = UniversalRenderPipelineAsset.Create(forward);
                OmniForwardPlusOnlyBuildScope scope = OmniForwardPlusOnlyBuildScope.Begin(
                    new List<UniversalRenderPipelineAsset> { asset }, new HashSet<ScriptableRendererData>());
                Assert.AreEqual(RenderingMode.ForwardPlus, forward.renderingMode);
                // ビルドは開始時に変更済みの資産を保存する。保存した後に資産を置き直し、掴んだ参照を確実に死なせる。
                EditorUtility.SetDirty(forward);
                AssetDatabase.SaveAssetIfDirty(forward);
                Assert.That(AssetDatabase.CopyAsset(path, scratch), Is.True);
                Assert.That(AssetDatabase.DeleteAsset(path), Is.True);
                Assert.That(AssetDatabase.MoveAsset(scratch, path), Is.Empty);
                Assert.That(forward == null, Is.True, "切り替えたときに掴んだ参照は死んでいる（ビルド中の偽の null の再現）");
                Assert.AreEqual(
                    RenderingMode.ForwardPlus,
                    AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path).renderingMode,
                    "前提: 置き直した資産は Forward+ のまま");

                scope.Dispose();

                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                Assert.AreEqual(
                    RenderingMode.Forward,
                    AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path).renderingMode,
                    "資産パスから読み直して元の方式へ戻し、保存する");
            }
            finally
            {
                if (asset != null)
                {
                    UnityEngine.Object.DestroyImmediate(asset);
                }

                if (forward != null && !EditorUtility.IsPersistent(forward))
                {
                    UnityEngine.Object.DestroyImmediate(forward);
                }

                AssetDatabase.DeleteAsset(TestRoot);
            }
        }

        /// <summary>
        /// 戻せない Renderer（掴んだ参照が null になり、読み直す資産も無い）があれば、黙って飛ばさずに LogError と例外にする。
        /// 戻せる Renderer は、例外の前に全部戻す。
        /// </summary>
        [Test]
        public void Dispose_FailsLoudlyWhenARendererCannotBeRestored()
        {
            var lost = ScriptableObject.CreateInstance<UniversalRendererData>();
            lost.renderingMode = RenderingMode.Forward;
            var kept = ScriptableObject.CreateInstance<UniversalRendererData>();
            kept.renderingMode = RenderingMode.Forward;
            UniversalRenderPipelineAsset asset = UniversalRenderPipelineAsset.Create(lost);
            try
            {
                var assets = new List<UniversalRenderPipelineAsset>
                {
                    asset,
                    UniversalRenderPipelineAsset.Create(kept),
                };
                try
                {
                    OmniForwardPlusOnlyBuildScope scope =
                        OmniForwardPlusOnlyBuildScope.Begin(assets, new HashSet<ScriptableRendererData>());
                    Assert.AreEqual(RenderingMode.ForwardPlus, lost.renderingMode);
                    Assert.AreEqual(RenderingMode.ForwardPlus, kept.renderingMode);
                    UnityEngine.Object.DestroyImmediate(lost);

                    LogAssert.Expect(LogType.Error, new Regex("元の方式へ戻せませんでした"));
                    Assert.Throws<InvalidOperationException>(() => scope.Dispose());
                    Assert.AreEqual(RenderingMode.Forward, kept.renderingMode, "戻せる Renderer は戻してから例外にする");
                    // 2 回目の Dispose は何もしない（同じ失敗を繰り返さない）。
                    Assert.DoesNotThrow(() => scope.Dispose());
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(assets[1]);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(asset);
                if (lost != null)
                {
                    UnityEngine.Object.DestroyImmediate(lost);
                }

                UnityEngine.Object.DestroyImmediate(kept);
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
    }
}
