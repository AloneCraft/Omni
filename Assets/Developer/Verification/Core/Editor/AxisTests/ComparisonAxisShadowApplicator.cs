using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Verification.Editor.AxisTests
{
    /// <summary>同じ軸の対象とライトを、URP カスケードまたは VSM で撮影する構成にします。</summary>
    internal sealed class ComparisonAxisShadowApplicator : ComparisonAxisApplicator
    {
        [SerializeField] private UniversalRenderPipelineAsset m_Pipeline;
        [SerializeField] private OmniVirtualShadowsFeature m_Feature;

        public override string RequiredFeature(string value) => value == "default" ? null : "shadow";

        public override void Apply(OmniComparisonSample sample, string value)
        {
            if (value == "default") return;
            if ((value != "cascade" && value != "virtual") || m_Pipeline == null || m_Feature == null ||
                RenderSettings.sun == null)
                throw new InvalidOperationException("影の方式、Renderer、主光源を確認してください。");
            sample.ConfigureShadowRenderer(m_Pipeline, value == "virtual" ? m_Feature : null, RenderSettings.sun);
        }

        internal static ComparisonAxisShadowApplicator EnsureAsset(string folder)
        {
            const string name = "ShadowMethod";
            string path = folder + "/" + name + "Applicator.asset";
            var applicator = AssetDatabase.LoadAssetAtPath<ComparisonAxisShadowApplicator>(path);
            var pipeline = DistanceComparisonSceneBuilder.CreateComparisonPipeline(folder, name, RenderingMode.ForwardPlus,
                CopyDepthMode.AfterOpaques);
            var renderer = (UniversalRendererData)pipeline.rendererDataList[0];
            if (renderer.depthPrimingMode != DepthPrimingMode.Forced)
            {
                // VSM の解決は不透明物の描画前に深度を読みます。
                renderer.depthPrimingMode = DepthPrimingMode.Forced;
                EditorUtility.SetDirty(renderer);
            }
            string rendererPath = AssetDatabase.GetAssetPath(renderer);
            var feature = AssetDatabase.LoadAllAssetsAtPath(rendererPath).OfType<OmniVirtualShadowsFeature>().SingleOrDefault();
            if (feature == null)
            {
                feature = CreateInstance<OmniVirtualShadowsFeature>();
                feature.name = "Omni Virtual Shadows";
                AssetDatabase.AddObjectToAsset(feature, renderer);
                using var settings = new SerializedObject(feature);
                settings.FindProperty("m_RefreshPagesPerFrame").intValue = 0;
                settings.ApplyModifiedPropertiesWithoutUndo();
            }
            if (!renderer.rendererFeatures.Contains(feature))
                RenderingRegressionSceneBuilder.SetFeatures(renderer, rendererPath, renderer.rendererFeatures.Append(feature).ToArray());
            ComparisonAxisFixture.EnsureDepthObservation(pipeline);
            AssetDatabase.SaveAssetIfDirty(renderer);
            if (applicator == null)
            {
                applicator = CreateInstance<ComparisonAxisShadowApplicator>();
                AssetDatabase.CreateAsset(applicator, path);
            }
            if (applicator.m_Pipeline != pipeline || applicator.m_Feature != feature)
            {
                applicator.m_Pipeline = pipeline;
                applicator.m_Feature = feature;
                EditorUtility.SetDirty(applicator);
                AssetDatabase.SaveAssetIfDirty(applicator);
            }
            return applicator;
        }
    }
}
