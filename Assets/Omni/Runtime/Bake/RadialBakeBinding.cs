using System;
using UnityEngine;

namespace Omni.Bake
{
    /// <summary>
    /// シーン内 Renderer の配列を、対応する <see cref="Omni.Rendering.Radial.BakeData"/> の
    /// <see cref="Omni.Rendering.Radial.BakeData.Entries"/> と同じ並びで保持する橋渡しです。
    /// <para>
    /// GlobalObjectId は Editor 専用でランタイムから引けず、ヒエラルキーパス文字列は
    /// リネームで壊れるため、Unity のシーンローカル参照（コンポーネント経由のオブジェクト参照）で
    /// 対応を安定させます。シーンにつき1つ、<c>RadialBaker</c> が生成・更新します。
    /// </para>
    /// </summary>
    public sealed class RadialBakeBinding : MonoBehaviour
    {
        [SerializeField] private Omni.Rendering.Radial.BakeData m_Data;
        [SerializeField] private Renderer[] m_Renderers = Array.Empty<Renderer>();

        [NonSerialized] private int m_RuntimeRevision = 1;

        /// <summary>紐づく <see cref="Omni.Rendering.Radial.BakeData"/> です。</summary>
        public Omni.Rendering.Radial.BakeData Data => m_Data;

        /// <summary>対応する Renderer の数（Data.Entries.Length と一致するはずです）。</summary>
        public int RendererCount => m_Renderers.Length;

        /// <summary>
        /// 非保存の対応表revisionです。BVHの完全検証後に作ったRuntime contextが、
        /// Renderer配列の差し替えをCamera hot pathでO(1)検出するために使います。
        /// </summary>
        internal int RuntimeRevision => m_RuntimeRevision;

        /// <summary>index番目の Renderer を返します（<see cref="Omni.Rendering.Radial.BakeData.Entries"/>[index] に対応）。</summary>
        public Renderer GetRenderer(int index) =>
            index >= 0 && index < m_Renderers.Length ? m_Renderers[index] : null;

        /// <summary>ベイク結果とRenderer対応表を設定します。RadialBaker からのみ呼ばれる想定です。</summary>
        public void SetData(Omni.Rendering.Radial.BakeData data, Renderer[] renderers)
        {
            m_Data = data;
            m_Renderers = renderers ?? Array.Empty<Renderer>();
            IncrementRuntimeRevision();
            Omni.RadialIndexedRendererCulling.NotifyBakeCommitted(this);
            Omni.RadialGlobalRenderSystem.MarkDirty();
        }

        private void OnEnable()
        {
            IncrementRuntimeRevision();
            Omni.RadialGlobalRenderSystem.MarkDirty();
        }

        private void OnDisable()
        {
            IncrementRuntimeRevision();
            Omni.RadialGlobalRenderSystem.MarkDirty();
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            IncrementRuntimeRevision();
            Omni.RadialGlobalRenderSystem.MarkDirty();
        }
#endif

        private void IncrementRuntimeRevision()
        {
            unchecked
            {
                m_RuntimeRevision++;
                if (m_RuntimeRevision == 0)
                {
                    m_RuntimeRevision = 1;
                }
            }
        }
    }
}
