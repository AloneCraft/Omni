using UnityEngine;

namespace Omni.Verification.Reference
{
    /// <summary>CPU 見本の粒子板に、受け面との距離で透明度を変える条件を指定します。</summary>
    [DisallowMultipleComponent]
    public sealed class OmniReferenceSoftParticle : MonoBehaviour
    {
        [SerializeField, Min(0.0001f)] private float m_FadeDistance = 0.5f;

        public float FadeDistance => m_FadeDistance;

        public void Configure(float distance) => m_FadeDistance = distance;
    }
}
