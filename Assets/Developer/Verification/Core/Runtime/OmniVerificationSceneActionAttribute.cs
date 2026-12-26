using System;

namespace Omni.Verification
{
    /// <summary>
    /// 検証Scene固有の操作（Bake、Captureなど）を、そのSceneのScene View OverlayとInspectorへ出します。
    /// Editorのstaticメソッドに付けます。戻り値は結果の説明文字列で、引数は無しか、
    /// 対象Scene pathを受け取る <c>string</c> 1つです。
    /// </summary>
    /// <remarks>
    /// Scene固有の機能はメニューではなくSceneに置く方針です。<see cref="ScenePath"/> が「/」で終わる場合は、
    /// そのフォルダ直下のSceneすべてに出します（同じ生成器が作るModule Scene群など）。
    /// </remarks>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public sealed class OmniVerificationSceneActionAttribute : Attribute
    {
        public OmniVerificationSceneActionAttribute(string scenePath, string label)
        {
            this.m_ScenePath = scenePath;
            this.Label = label;
        }

        /// <summary>対象のScene path、または「/」で終わるフォルダです。<c>Assets/</c>か<c>Packages/</c>で始まらない値は、検証用資産の根（<see cref="OmniVerificationPaths.Root"/>）からの相対パスとして扱います。</summary>
        private readonly string m_ScenePath;
        public string ScenePath => m_ScenePath != null && (m_ScenePath.StartsWith("Assets/", StringComparison.Ordinal) || m_ScenePath.StartsWith("Packages/", StringComparison.Ordinal)) ? m_ScenePath : OmniVerificationPaths.Combine(m_ScenePath ?? string.Empty);

        /// <summary>ボタンの表示名です。</summary>
        public string Label { get; }

        /// <summary>同じSceneの操作を並べる順です。小さいほど先です。</summary>
        public int Order { get; set; }

        /// <summary>ボタンの説明です。</summary>
        public string Tooltip { get; set; }

        /// <summary>このSceneが対象ならtrueです。</summary>
        public bool Matches(string scenePath)
        {
            if (string.IsNullOrEmpty(scenePath) || string.IsNullOrEmpty(this.ScenePath))
            {
                return false;
            }

            if (this.ScenePath.EndsWith("/", StringComparison.Ordinal))
            {
                if (!scenePath.StartsWith(this.ScenePath, StringComparison.Ordinal))
                {
                    return false;
                }

                return scenePath.IndexOf('/', this.ScenePath.Length) < 0;
            }

            return string.Equals(scenePath, this.ScenePath, StringComparison.Ordinal);
        }
    }
}
