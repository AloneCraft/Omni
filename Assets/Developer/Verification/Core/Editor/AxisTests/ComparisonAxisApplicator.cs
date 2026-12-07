using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Verification.Editor.AxisTests
{
    /// <summary>新しい軸の値を、両列で共有するテスト対象へ適用します。</summary>
    public abstract class ComparisonAxisApplicator : ScriptableObject
    {
        public virtual int Order => 100;
        public virtual IReadOnlyList<SceneAsset> SharedScenes => Array.Empty<SceneAsset>();
        public virtual string RequiredFeature(string value) => null;
        public virtual bool SupportsFeature(string value, string feature) => feature != "apv";

        /// <summary>カメラの接続前に、標準と対数に同じ条件を設定します。</summary>
        public abstract void Apply(OmniComparisonSample sample, string value);

        /// <summary>軸が追加した効果に失敗がある場合、その理由を返します。</summary>
        public virtual string FindFailure(string value, Color32[] standard, Color32[] logarithmic, Color32[] reference,
            int width, int height) => null;
    }
}
