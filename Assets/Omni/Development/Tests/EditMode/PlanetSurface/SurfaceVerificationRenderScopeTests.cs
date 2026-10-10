using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.PlanetSurface.Tests{
    /// <summary>月面検証の等倍描画が、共有URP資産と他の品質設定を変更しないことを確認します。</summary>
    public sealed class SurfaceVerificationRenderScopeTests{
        private static IDisposable OpenScope(){
            Type type=typeof(MoonSurfaceVerification).Assembly.GetType("Omni.PlanetSurface.SurfaceVerificationRenderScope");
            Assert.That(type,Is.Not.Null,"検証用の等倍描画スコープが必要です。");
            return (IDisposable)Activator.CreateInstance(type);
        }

        [Test]
        public void Scope_ClonesPipelineAtNativeResolutionAndRestoresOriginal(){
            RenderPipelineAsset previous=QualitySettings.renderPipeline;
            var source=UnityEngine.Object.Instantiate((UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            source.renderScale=0.8f;
            IDisposable scope=null;
            try{
                QualitySettings.renderPipeline=source;
                scope=OpenScope();
                var owned=QualitySettings.renderPipeline as UniversalRenderPipelineAsset;
                Assert.That(owned,Is.Not.Null);
                Assert.That(owned,Is.Not.SameAs(source));
                Assert.That(owned.renderScale,Is.EqualTo(1f));
                Assert.That(source.renderScale,Is.EqualTo(0.8f));
                Assert.That(owned.hideFlags,Is.EqualTo(HideFlags.HideAndDontSave));
                scope.Dispose();scope.Dispose();
                Assert.That(QualitySettings.renderPipeline,Is.SameAs(source));
                Assert.That(owned==null,Is.True,"EditModeでは所有した複製だけを即時解放します。");
            }finally{
                scope?.Dispose();QualitySettings.renderPipeline=previous;
                UnityEngine.Object.DestroyImmediate(source);
            }
        }

        [Test]
        public void Dispose_DoesNotOverwriteAnotherOwnersPipeline(){
            RenderPipelineAsset previous=QualitySettings.renderPipeline;
            var replacement=UnityEngine.Object.Instantiate((UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            IDisposable scope=null;
            try{
                scope=OpenScope();
                QualitySettings.renderPipeline=replacement;
                scope.Dispose();
                Assert.That(QualitySettings.renderPipeline,Is.SameAs(replacement));
            }finally{
                scope?.Dispose();QualitySettings.renderPipeline=previous;
                UnityEngine.Object.DestroyImmediate(replacement);
            }
        }

        [Test]
        public void Dispose_AfterQualityChangeRestoresOnlyOwnedLevelAndKeepsCurrentLevel(){
            int initial=QualitySettings.GetQualityLevel();
            Assert.That(QualitySettings.names.Length,Is.GreaterThan(1));
            int other=(initial+1)%QualitySettings.names.Length;
            RenderPipelineAsset previous=QualitySettings.renderPipeline;
            RenderPipelineAsset otherPipeline=QualitySettings.GetRenderPipelineAssetAt(other);
            IDisposable scope=null;
            try{
                scope=OpenScope();
                QualitySettings.SetQualityLevel(other,false);
                scope.Dispose();
                Assert.That(QualitySettings.GetQualityLevel(),Is.EqualTo(other));
                Assert.That(QualitySettings.renderPipeline,Is.SameAs(otherPipeline));
                Assert.That(QualitySettings.GetRenderPipelineAssetAt(initial),Is.SameAs(previous));
            }finally{
                scope?.Dispose();QualitySettings.SetQualityLevel(initial,false);
                QualitySettings.renderPipeline=previous;
            }
        }
    }
}
