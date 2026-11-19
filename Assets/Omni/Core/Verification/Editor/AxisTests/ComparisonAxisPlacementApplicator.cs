using System;
using UnityEditor;
using UnityEngine;
using D05 = Omni.Verification.Editor.LongTriangleDepthVerificationSceneBuilder;
using L = Omni.Logical;

namespace Omni.Verification.Editor.AxisTests
{
    /// <summary>視点を固定し、標準と対数の比較対象を距離に応じて横に移動します。</summary>
    internal sealed class ComparisonAxisPlacementApplicator : ComparisonAxisApplicator
    {
        public override int Order => 90;

        public override bool SupportsFeature(string value, string feature) =>
            value == "0" || feature is "normal" or "apv";

        public override void Apply(OmniComparisonSample sample, string value)
        {
            L.Scalar fraction = D05.ParseScalar(value);
            if (fraction == L.Scalar.Zero) return;
            int moved = 0;
            foreach (Transform target in sample.LogarithmicRoot)
            {
                if (!target.TryGetComponent<L.Transform>(out var logical)) continue;
                Transform standard = sample.StandardRoot.Find(target.name);
                var position = logical.LocalPosition;
                if (standard == null ||
                    !L.Scalar.TrySubtract(position.Z, sample.InitialViewpoint.LocalPosition.Z, out var distance) ||
                    !L.Scalar.TryMultiply(distance, fraction, out var offset) ||
                    !L.Scalar.TryAdd(position.X, offset, out var x))
                    throw new InvalidOperationException("配置軸の対象または座標を確認してください。");

                var adjusted = new L.Vector3(x, position.Y, position.Z);
                if (!adjusted.TryToFloat3(out var unityPosition))
                    throw new InvalidOperationException("配置軸の座標を標準カメラで扱えません。");
                logical.LocalPosition = adjusted;
                logical.SyncUnityTransform();
                standard.localPosition = new Vector3(unityPosition.x, unityPosition.y, unityPosition.z);
                moved++;
            }
            if (moved == 0) throw new InvalidOperationException("配置軸を適用する対象がありません。");
        }

        internal static ComparisonAxisPlacementApplicator EnsureAsset(string folder)
        {
            string path = folder + "/PlacementApplicator.asset";
            var asset = AssetDatabase.LoadAssetAtPath<ComparisonAxisPlacementApplicator>(path);
            if (asset != null) return asset;
            asset = CreateInstance<ComparisonAxisPlacementApplicator>();
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }
    }
}
