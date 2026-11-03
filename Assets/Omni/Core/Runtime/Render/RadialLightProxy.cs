using UnityEngine;
using UnityEngine.Rendering;

namespace Omni
{
    /// <summary>
    /// 安全域の外にある Spot／Point Light の Unity Transform を、描画する Camera ごとの camera 相対位置へ置きます。
    /// <para>
    /// URP の追加ライトの位置・範囲・影行列は、Light の Unity Transform から作られます。Logical 位置が巨大な光の
    /// Unity Transform は代理値（原点）になるため、そのままでは範囲外として照明にも影にも寄与しません。
    /// この Component は、描画の直前に「光の Logical 位置 - Camera の Logical 位置」を有限値にして、native Camera
    /// の位置（安全域外では原点 proxy）へ足した位置を、所有権つきの表示用代理位置として設定します。
    /// ユーザーの Transform を外から書き換えず、<see cref="Omni.Logical.Transform"/> の単一書き手の制約を守ります。
    /// </para>
    /// <para>
    /// 安全域内の光には何もしません。複数 Camera では、描画する Camera ごとに値を書き直します。
    /// </para>
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Light))]
    [AddComponentMenu("")]
    public sealed class RadialLightProxy : MonoBehaviour
    {
        private Omni.Logical.Transform m_Logical;

        private void OnEnable()
        {
            m_Logical = GetComponent<Omni.Logical.Transform>();
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            if (m_Logical != null) m_Logical.TryReleasePresentationPlaceholder(this);
        }

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (m_Logical == null || camera == null || !m_Logical.IsPoseNeutralizedForFiniteProxy) return;
            if (!TryGetPhysicalPosition(transform, camera, out Vector3 position)) return;
            m_Logical.TryAcquirePresentationPlaceholder(this, position);
        }

        /// <summary>
        /// Transformの Logical 位置を、描画Cameraの native 位置からの相対で物理位置にします。
        /// native Cameraは安全域外では原点proxy、安全域内では実位置にあるので、どちらでも同じ式で成立します。
        /// </summary>
        internal static bool TryGetPhysicalPosition(Transform target, Camera camera, out Vector3 position)
        {
            position = default;
            if (!Omni.Logical.RenderPose.TryResolve(camera.transform, out Omni.Logical.RenderPose cameraPose) ||
                !Omni.Logical.RenderPose.TryResolve(target, out Omni.Logical.RenderPose pose) ||
                !Omni.Logical.Position3.TryDifference(pose.Position, cameraPose.Position, out Omni.Logical.Vector3 relative) ||
                !relative.TryToFloat3(out Unity.Mathematics.float3 finite))
            {
                return false;
            }

            position = camera.transform.position + new Vector3(finite.x, finite.y, finite.z);
            return float.IsFinite(position.x) && float.IsFinite(position.y) && float.IsFinite(position.z);
        }
    }
}
