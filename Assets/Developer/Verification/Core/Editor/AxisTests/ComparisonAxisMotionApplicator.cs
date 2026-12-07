using System;
using UnityEditor;
using UnityEngine;
using L = Omni.Logical;

namespace Omni.Verification.Editor.AxisTests
{
    /// <summary>比較ケースの対象に、標準と対数で等しい横移動を設定します。</summary>
    internal sealed class ComparisonAxisMotionApplicator : ComparisonAxisApplicator
    {
        public override bool SupportsFeature(string value, string feature) =>
            value == "static" || (value == "translate" && feature is "normal" or "apv" or "decal" or "shadow");

        public override void Apply(OmniComparisonSample sample, string value)
        {
            if (value == "static") return;
            if (sample.LogarithmicRoot.TryGetComponent<Omni.Verification.Reference.OmniReferenceApv>(out _))
            {
                ComparisonAxisApvFixture.ConfigureMotion(sample);
                return;
            }
            string target = sample.ReferenceProjectDecalColor ? "Projector" : "Comparison Target";
            Transform standard = sample.StandardRoot.Find(target);
            Transform logarithmic = sample.LogarithmicRoot.Find(target);
            if (value != "translate" || standard == null || logarithmic == null ||
                !logarithmic.TryGetComponent<L.Transform>(out var logical) ||
                !logical.LocalPosition.Z.TryToDouble(out double distance) || distance <= 0)
                throw new InvalidOperationException("動きの比較用対象と距離を確認してください。");
            sample.gameObject.AddComponent<OmniComparisonMotion>().Configure(standard, logical, distance * 0.015);
            if (sample.RenderShadows)
            {
                standard.gameObject.AddComponent<OmniVirtualShadowDynamicCaster>();
                logarithmic.gameObject.AddComponent<OmniVirtualShadowDynamicCaster>();
            }
        }

        internal static ComparisonAxisMotionApplicator EnsureAsset(string folder)
        {
            string path = folder + "/MotionApplicator.asset";
            var asset = AssetDatabase.LoadAssetAtPath<ComparisonAxisMotionApplicator>(path);
            if (asset != null) return asset;
            asset = CreateInstance<ComparisonAxisMotionApplicator>();
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }
    }
}
