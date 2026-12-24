using System.Collections.Generic;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// 他社のパッケージが自分で作って持つ、隠し材質のシェーダーを差し替えます。
    /// 材質を取り出す公開の入口が無いので、元のシェーダーを使う隠し材質を探します。
    /// 差し替え先は、対数カメラ以外では元と同じ絵を描くシェーダーに限ります。
    /// </summary>
    internal sealed class OmniHiddenMaterialShaders
    {
        // 材質がまだ作られていない間、毎回の検索を避ける。
        private const double RetrySeconds = 0.25;

        private readonly Shader m_Original;
        private readonly Shader m_Replacement;
        private readonly List<Material> m_Materials = new();
        private bool m_SearchRequested = true;
        private double m_RetryAt;

        internal OmniHiddenMaterialShaders(Shader original, Shader replacement)
        {
            m_Original = original;
            m_Replacement = replacement;
        }

        internal bool UsesReplacement(Shader replacement) => m_Replacement == replacement;

        /// <summary>
        /// 材質が作り直されていれば探し直し、シェーダーを差し替えます。
        /// <paramref name="expected"/> 個に足りない間は、間隔を空けて探し続けます。
        /// </summary>
        internal void Apply(int expected)
        {
            if (m_Original == null || m_Replacement == null) return;
            bool search = m_SearchRequested;
            for (int i = 0; i < m_Materials.Count; i++)
            {
                if (m_Materials[i] == null) search = true;
                else if (m_Materials[i].shader == m_Original) m_Materials[i].shader = m_Replacement;
            }

            double now = Time.realtimeSinceStartupAsDouble;
            if (!search && (m_Materials.Count >= expected || now < m_RetryAt)) return;

            m_SearchRequested = false;
            m_RetryAt = now + RetrySeconds;
            m_Materials.Clear();
            foreach (Material material in Resources.FindObjectsOfTypeAll<Material>())
            {
                // 利用者の資産には触れない。
                if (material.hideFlags != HideFlags.HideAndDontSave) continue;
                Shader shader = material.shader;
                if (shader != m_Original && shader != m_Replacement) continue;
                if (shader == m_Original) material.shader = m_Replacement;
                m_Materials.Add(material);
            }
        }

        internal void Restore()
        {
            foreach (Material material in m_Materials)
                if (material != null && m_Original != null && material.shader == m_Replacement)
                    material.shader = m_Original;
            m_Materials.Clear();
            m_SearchRequested = true;
        }
    }
}
