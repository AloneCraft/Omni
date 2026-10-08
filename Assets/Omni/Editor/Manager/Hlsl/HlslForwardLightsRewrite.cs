using System;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>
    /// URP の Lighting.hlsl を include するパス HLSL の直前へ、Forward の追加ライトを全可視ライトで評価する
    /// <c>RadialForwardLights.hlsl</c> を挿入します。Radial では描画位置が写像されるため、Unity が決める
    /// 物体ごとのライト一覧が物理位置のライトと合わず空になり、Forward だけ追加ライトが当たらなくなります。
    /// ヘッダーは Forward+（クラスタ）では何もしません。Lighting.hlsl を include しないファイルは変えません。
    /// </summary>
    internal static class HlslForwardLightsRewrite
    {
        internal const string LightingInclude =
            "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl\"";

        internal static string IncludeLine =>
            "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialForwardLights.hlsl") + "\"";

        internal static HlslRewriteRules.RuleResult Apply(string source)
        {
            if (string.IsNullOrEmpty(source))
                return new HlslRewriteRules.RuleResult { Text = source };

            int first = source.IndexOf(LightingInclude, StringComparison.Ordinal);
            if (first < 0 || source.Contains("RadialForwardLights.hlsl", StringComparison.Ordinal))
                return new HlslRewriteRules.RuleResult { Text = source };

            // 行頭（インデント込み）の直前へ入れ、同じ #if 層に置く。
            int lineStart = source.LastIndexOf('\n', first) + 1;
            string indent = source.Substring(lineStart, first - lineStart);
            if (indent.Trim().Length != 0)
                return new HlslRewriteRules.RuleResult
                {
                    Failed = true,
                    FailureReason = "The Lighting.hlsl include is not at the start of its line.",
                };

            string text = source.Substring(0, lineStart) + indent + IncludeLine + "\n" +
                source.Substring(lineStart);
            return new HlslRewriteRules.RuleResult { Text = text, MatchCount = 1 };
        }
    }
}
