using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Verification.Reference
{
    /// <summary>比較シーン生成時に Decal Graph から読み取った一定の入力を CPU へ渡します。</summary>
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(DecalProjector))]
    public sealed class OmniReferenceDecalSurface : MonoBehaviour
    {
        [SerializeField] private Vector4 m_NormalAndOpacity;
        [SerializeField] private Vector4 m_Maos;

        internal Vector4 NormalAndOpacity => m_NormalAndOpacity;
        internal Vector4 Maos => m_Maos;

        internal void Configure(Vector4 normalAndOpacity, Vector4 maos)
        {
            m_NormalAndOpacity = normalAndOpacity;
            m_Maos = maos;
        }
    }
}
