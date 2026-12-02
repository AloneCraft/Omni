using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Build
{
    /// <summary>
    /// 開発用の Player ビルド（回帰、EarthToMoon、SolarSystem）の間だけ、Scene とパイプラインが使わない Shader の
    /// variant を外します。残す Shader の計算は <see cref="OmniBuildShaderClosure"/> が行い、この型は
    /// <c>IPreprocessShaders</c>（<see cref="OmniBuildShaderStripper"/>）を有効にして、外した数を記録するだけです。
    /// 製品の Player ビルドには適用しません（利用者のコードが実行時に探す Shader を落とす危険があるため）。
    /// </summary>
    public sealed class OmniBuildShaderScope : IDisposable
    {
        private static OmniBuildShaderScope s_Active;

        private readonly OmniBuildShaderRequest m_Request;
        private readonly Dictionary<string, int> m_Stripped = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> m_UnclassifiedHidden = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> m_StrippedByKeyword = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<string> m_KeywordWarnings = new List<string>();
        private bool m_Disposed;

        private OmniBuildShaderScope(OmniBuildShaderRequest request, OmniBuildShaderClosure closure)
        {
            this.m_Request = request;
            this.Closure = closure;
        }

        /// <summary>このビルドで残す Shader の集合。</summary>
        public OmniBuildShaderClosure Closure { get; }

        /// <summary>有効な範囲。ビルドが終わるか失敗したら <c>Dispose</c> で解除する（<c>using</c> で使う）。</summary>
        public static OmniBuildShaderScope Begin(OmniBuildShaderRequest request)
        {
            if (s_Active != null)
            {
                throw new InvalidOperationException("Shader の間引きの範囲がすでに有効です: " + s_Active.m_Request.Label);
            }

            OmniBuildShaderClosure closure = OmniBuildShaderClosure.Compute(request);
            var scope = new OmniBuildShaderScope(request, closure);
            scope.LogKept();
            s_Active = scope;
            return scope;
        }

        /// <summary>今有効な範囲（無ければ null）。開発用の実測（census）が、Shader ごとの判定と理由を読むのに使う。</summary>
        public static OmniBuildShaderScope Active => s_Active;

        internal void Record(string shaderName, int variants)
        {
            this.m_Stripped.TryGetValue(shaderName, out int count);
            this.m_Stripped[shaderName] = count + variants;
        }

        /// <summary>このビルドで、含んでいたら variant を外すキーワード（<see cref="OmniBuildShaderRequest.StripKeywords"/>）。</summary>
        internal HashSet<string> StripKeywords => this.m_Request.StripKeywords;

        internal bool CanStripKeywordsFrom(Shader shader)
        {
            string path = this.m_Request.StripKeywordsShaderPath;
            return path == null || string.Equals(path, AssetDatabase.GetAssetPath(shader), StringComparison.Ordinal);
        }

        internal void RecordKeywordStrip(string keyword)
        {
            this.m_StrippedByKeyword.TryGetValue(keyword, out int count);
            this.m_StrippedByKeyword[keyword] = count + 1;
        }

        internal void RecordKeywordWarning(string message)
        {
            this.m_KeywordWarnings.Add(message);
        }

        internal void RecordUnclassifiedHidden(string shaderName, int variants)
        {
            this.m_UnclassifiedHidden.TryGetValue(shaderName, out int count);
            this.m_UnclassifiedHidden[shaderName] = count + variants;
        }

        /// <summary>解除して、外した Shader と件数をログに出す。</summary>
        public void Dispose()
        {
            if (this.m_Disposed)
            {
                return;
            }

            this.m_Disposed = true;
            if (ReferenceEquals(s_Active, this))
            {
                s_Active = null;
            }

            if (this.m_UnclassifiedHidden.Count > 0)
            {
                // どの理由にも当たらずに Hidden/ の規則だけで残ったもの。パイプラインの理由が内部 Shader を覆えているかの実測に使う。
                Debug.Log("[" + this.m_Request.Label + "] 理由なしで Hidden/ の規則だけで残した Shader " +
                    this.m_UnclassifiedHidden.Count + " 個（variant " + this.m_UnclassifiedHidden.Values.Sum() + " 件）: " +
                    string.Join(", ", this.m_UnclassifiedHidden.OrderByDescending(pair => pair.Value)
                        .Select(pair => pair.Key + "(" + pair.Value + ")")));
            }

            if (this.m_StrippedByKeyword.Count > 0)
            {
                // 1 つの variant が複数のキーワードを含むときは、最初に見つかったキーワードで数える。
                Debug.Log("[" + this.m_Request.Label + "] 使わないキーワードを含む variant " + this.m_StrippedByKeyword.Values.Sum() +
                    " 件を外しました: " + string.Join(", ", this.m_StrippedByKeyword.OrderByDescending(pair => pair.Value)
                        .Select(pair => pair.Key + "(" + pair.Value + ")")));
            }

            foreach (string warning in this.m_KeywordWarnings.Distinct())
            {
                Debug.LogWarning("[" + this.m_Request.Label + "] " + warning);
            }

            if (this.m_Stripped.Count == 0)
            {
                return;
            }

            Debug.Log("[" + this.m_Request.Label + "] Scene とパイプラインが使わない Shader " + this.m_Stripped.Count +
                " 個の variant " + this.m_Stripped.Values.Sum() + " 件を外しました: " +
                string.Join(", ", this.m_Stripped.OrderByDescending(pair => pair.Value)
                    .Select(pair => pair.Key + "(" + pair.Value + ")")));
        }

        private void LogKept()
        {
            IEnumerable<IGrouping<string, KeyValuePair<string, string>>> byReason = this.Closure.KeepReasons
                .GroupBy(pair => pair.Value.Split(':', ' ')[0]);
            Debug.Log("[" + this.m_Request.Label + "] 残す Shader " + this.Closure.KeepReasons.Count + " 個（理由別: " +
                string.Join(", ", byReason.OrderBy(group => group.Key).Select(group => group.Key + "=" + group.Count())) +
                "）。");
            foreach (string warning in this.Closure.Warnings)
            {
                Debug.LogWarning("[" + this.m_Request.Label + "] " + warning);
            }
        }
    }

    /// <summary>
    /// <see cref="OmniBuildShaderScope"/> が有効な間だけ、残す集合にない Shader の variant を外します。
    /// URP の stripper より後に動きます。
    /// </summary>
    internal sealed class OmniBuildShaderStripper : IPreprocessShaders
    {
        public int callbackOrder => 10000;

        public void OnProcessShader(Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
        {
            OmniBuildShaderScope scope = OmniBuildShaderScope.Active;
            if (scope == null || data.Count == 0)
            {
                return;
            }

            switch (scope.Closure.Classify(shader))
            {
                case OmniBuildShaderClosure.Decision.UnclassifiedHidden:
                    scope.RecordUnclassifiedHidden(shader.name, data.Count);
                    return;
                case OmniBuildShaderClosure.Decision.Strip:
                    scope.Record(shader.name, data.Count);
                    data.Clear();
                    return;
                default:
                    StripVariantsWithKeywords(scope, shader, snippet, data);
                    return;
            }
        }

        /// <summary>
        /// 残す Shader の variant から、<see cref="OmniBuildShaderScope.StripKeywords"/> のキーワードを含むものを外す。
        /// 全部が外れる場合は外さない（その Pass を描ける variant が無くなるため）。
        /// </summary>
        private static void StripVariantsWithKeywords(
            OmniBuildShaderScope scope, Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
        {
            HashSet<string> keywords = scope.StripKeywords;
            if (keywords.Count == 0 || data.Count == 0 || !scope.CanStripKeywordsFrom(shader))
            {
                return;
            }

            var remove = new List<int>();
            var found = new List<string>();
            for (int index = 0; index < data.Count; index++)
            {
                string keyword = FirstStrippedKeyword(data[index].shaderKeywordSet.GetShaderKeywords(), keywords);
                if (keyword != null)
                {
                    remove.Add(index);
                    found.Add(keyword);
                }
            }

            if (remove.Count == 0)
            {
                return;
            }

            if (remove.Count == data.Count)
            {
                scope.RecordKeywordWarning("使わないキーワードで外すと " + shader.name + " の " + snippet.passName +
                    " を描ける variant が無くなるので、外しませんでした(" + string.Join(", ", found.Distinct()) + ")。");
                return;
            }

            for (int index = remove.Count - 1; index >= 0; index--)
            {
                data.RemoveAt(remove[index]);
                scope.RecordKeywordStrip(found[index]);
            }
        }

        /// <summary><paramref name="variantKeywords"/> のうち、<paramref name="strip"/> にある最初のキーワード（無ければ null）。</summary>
        internal static string FirstStrippedKeyword(ShaderKeyword[] variantKeywords, ISet<string> strip)
        {
            foreach (ShaderKeyword keyword in variantKeywords)
            {
                if (strip.Contains(keyword.name))
                {
                    return keyword.name;
                }
            }

            return null;
        }
    }
}
