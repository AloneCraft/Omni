using UnityEngine;

namespace Omni.Logical
{
    /// <summary>
    /// Rendererを持たない対象（頂点をGPUで生成する地形など）に付けて、Scene Viewの接近・飛行の基準になる大きさを
    /// Inspectorで宣言するcomponentです。実装は<see cref="INavigationBoundsSource"/>の標準版です。
    /// 実行時の表示やLogical Transformには影響しません。
    /// </summary>
    [AddComponentMenu("Omni/Navigation Bounds")]
    [DisallowMultipleComponent]
    public sealed class NavigationBounds : MonoBehaviour, INavigationBoundsSource
    {
        [SerializeField] private UnityEngine.Vector3 m_Center = UnityEngine.Vector3.zero;
        [SerializeField] private UnityEngine.Vector3 m_Size = UnityEngine.Vector3.one;

        /// <summary>この GameObject のローカル空間での中心(m)。</summary>
        public UnityEngine.Vector3 Center
        {
            get => m_Center;
            set => m_Center = value;
        }

        /// <summary>ローカル空間での大きさ(m)。負の値は無効として扱われます。</summary>
        public UnityEngine.Vector3 Size
        {
            get => m_Size;
            set => m_Size = value;
        }

        /// <inheritdoc />
        public bool TryGetNavigationLocalBounds(out Bounds localBounds)
        {
            localBounds = new Bounds(m_Center, m_Size);
            return true;
        }
    }
}
