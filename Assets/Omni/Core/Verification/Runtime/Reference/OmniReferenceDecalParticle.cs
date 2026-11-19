using UnityEngine;

namespace Omni.Verification.Reference
{
    /// <summary>VFX の固定フレームにある1粒子の投影範囲を CPU が読みます。</summary>
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    public sealed class OmniReferenceDecalParticle : MonoBehaviour
    {
        [SerializeField] private Texture2D m_Texture;
        [SerializeField] private Vector3 m_LinearTint;
        [SerializeField] private float m_Size;
        [SerializeField] private float m_Smoothness;

        internal Texture2D Texture => m_Texture;
        internal Vector3 LinearTint => m_LinearTint;
        internal float Size => m_Size;
        internal float Smoothness => m_Smoothness;

        internal void Configure(Texture2D texture, Color linearTint, float size, float smoothness)
        {
            m_Texture = texture;
            m_LinearTint = new Vector3(linearTint.r, linearTint.g, linearTint.b);
            m_Size = size;
            m_Smoothness = smoothness;
        }
    }
}
