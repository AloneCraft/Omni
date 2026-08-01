using System;
using UnityEngine;

namespace Omni.Bake
{
    /// <summary>
    /// シーン内 Renderer の配列を、対応する <see cref="RadialBakeData"/> の
    /// <see cref="RadialBakeData.Entries"/> と同じ並びで保持する橋渡しです。
    /// <para>
    /// GlobalObjectId は Editor 専用でランタイムから引けず、ヒエラルキーパス文字列は
    /// リネームで壊れるため、Unity のシーンローカル参照（コンポーネント経由のオブジェクト参照）で
    /// 対応を安定させます。シーンにつき1つ、<c>RadialBaker</c> が生成・更新します。
    /// </para>
    /// </summary>
    public sealed class RadialBakeBinding : MonoBehaviour
    {
        [SerializeField] private RadialBakeData m_Data;
        [SerializeField] private Renderer[] m_Renderers = Array.Empty<Renderer>();

        /// <summary>紐づく <see cref="RadialBakeData"/> です。</summary>
        public RadialBakeData Data => m_Data;

        /// <summary>対応する Renderer の数（Data.Entries.Length と一致するはずです）。</summary>
        public int RendererCount => m_Renderers.Length;

        /// <summary>index番目の Renderer を返します（<see cref="RadialBakeData.Entries"/>[index] に対応）。</summary>
        public Renderer GetRenderer(int index) =>
            index >= 0 && index < m_Renderers.Length ? m_Renderers[index] : null;

        /// <summary>ベイク結果とRenderer対応表を設定します。RadialBaker からのみ呼ばれる想定です。</summary>
        public void SetData(RadialBakeData data, Renderer[] renderers)
        {
            m_Data = data;
            m_Renderers = renderers ?? Array.Empty<Renderer>();
        }
    }
}
