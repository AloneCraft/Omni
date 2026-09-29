using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.Editor.Build;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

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
    }
}
