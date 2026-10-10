using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>GraphicsSettings の <c>m_BrgStripping</c> だけを持つ、テスト用の入れ物です（実際の設定には触れません）。</summary>
    public sealed class OmniBrgStrippingStubSettings : ScriptableObject
    {
        public int m_BrgStripping;
    }
}
