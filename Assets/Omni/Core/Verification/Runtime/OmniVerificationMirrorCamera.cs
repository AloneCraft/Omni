using UnityEngine;
using LogicalTransform = Omni.Logical.Transform;

namespace Omni.Verification
{
    /// <summary>
    /// 画面を分けて同じ配置を別の方式で並べる検証 Scene で、主 Camera の動きを写す副 Camera です。
    /// 主 Camera の Logical の親からの位置・向き(LocalPosition・LocalRotation)と、対数の描画の有効・無効を、
    /// この Camera の Logical の親からの位置・向きへ毎フレーム写します。主 Camera の自由飛行(LateUpdate)の後に動きます。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    [DefaultExecutionOrder(1000)]
    public sealed class OmniVerificationMirrorCamera : MonoBehaviour
    {
        [Tooltip("動きを写す元の主 Camera です。")]
        [SerializeField]
        private Camera m_Source;

        public Camera Source
        {
            get => this.m_Source;
            set => this.m_Source = value;
        }

        private void LateUpdate()
        {
            if (this.m_Source == null)
            {
                return;
            }

            if (this.m_Source.TryGetComponent(out LogicalTransform source) && this.TryGetComponent(out LogicalTransform target))
            {
                target.LocalPosition = source.LocalPosition;
                target.LocalRotation = source.LocalRotation;
                target.SyncUnityTransform();
            }

            Camera camera = this.GetComponent<Camera>();
            camera.fieldOfView = this.m_Source.fieldOfView;
            if (this.m_Source.TryGetComponent(out RadialCamera sourceRadial) && this.TryGetComponent(out RadialCamera radial) &&
                radial.enabled != sourceRadial.enabled)
            {
                radial.enabled = sourceRadial.enabled;
            }
        }
    }
}
