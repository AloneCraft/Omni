using System;

namespace Omni.Converter
{
    /// <summary>
    /// Shader Graph 10 より前の形式（Master Node の形式。<c>m_SerializedProperties</c> と <c>JSONnodeData</c> を持ち、Target が無い）の Graph を見分けます。
    /// <para>
    /// この形式を今の形式へ上げる公開 API は Unity に無いので、製品では理由を返して止めます（Fail Closed）。
    /// 利用者が Shader Graph の画面で開いて保存し直すと、今の形式になります。
    /// URP 同梱の AutodeskInteractive（FBX の取り込みで自動的に割り当てられる）も旧形式です。版別の一式には、開発元で上げて変換した物を入れます。
    /// </para>
    /// </summary>
    public static class OmniShaderGraphLegacyUpgrader
    {
        public delegate bool UpgradeHandler(string text, string assetGuid, out string upgraded, out string reason);

        /// <summary>版別の一式を作る開発用の道具だけが登録します。製品では null です。</summary>
        public static UpgradeHandler ManufacturingUpgrade { get; set; }

        /// <summary>旧形式（Master Node の形式）の Graph か。</summary>
        public static bool IsLegacyFormat(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            return text.IndexOf("\"m_SerializedProperties\"", StringComparison.Ordinal) >= 0 &&
                text.IndexOf("\"JSONnodeData\"", StringComparison.Ordinal) >= 0 &&
                text.IndexOf("\"m_ActiveTargets\"", StringComparison.Ordinal) < 0;
        }

        /// <summary>旧形式の Graph を今の形式へ上げます。製品では、直し方を理由に入れて false を返します。</summary>
        public static bool TryUpgrade(string text, string assetGuid, out string upgraded, out string reason)
        {
            if (ManufacturingUpgrade != null) return ManufacturingUpgrade(text, assetGuid, out upgraded, out reason);
            upgraded = null;
            reason = "Shader Graph が古い形式です。Shader Graph の画面で開いて保存し直してから、もう一度変換してください。" +
                "パッケージの中の Graph は、Assets へ複製してから保存し直してください";
            return false;
        }
    }
}
