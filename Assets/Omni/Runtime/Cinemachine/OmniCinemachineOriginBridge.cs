using Unity.Cinemachine;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// Float Origin のリベース（ワールド全体の一括シフト）を、Cinemachineの内部キャッシュへ
    /// 橋渡しする静的クラスです。コンポーネントではなく、起動時に自動で配線されます。
    /// <para>
    /// <b>なぜ必要か</b>: <see cref="LogicalFloatOriginRebaseSystem"/>がシーンルートを
    /// <c>delta</c>だけ動かすとき、各vcamのBody/Aimコンポーネントは「前フレームのターゲット位置」
    /// 等を独自にキャッシュしているため、そのフレームだけダンピングが効いて大きく揺れます
    /// （キャッシュがシフト前の値のまま）。Cinemachine自身が提供する
    /// <see cref="CinemachineVirtualCameraBase.OnTargetObjectWarped"/>はこのキャッシュを
    /// 補正するためのAPIです。
    /// </para>
    /// <para>
    /// <b>なぜ素直に呼べないか</b>: このAPIは「ターゲットだけが単独でワープした」前提で、
    /// 追従中のvcamは自分のTransformにも同じdeltaを加算します
    /// （<c>CinemachineCamera.OnTargetObjectWarped</c>が<c>target == Follow</c>のとき
    /// <c>transform.position += positionDelta</c>する）。本ブリッジが呼ばれる時点では、
    /// vcam自身のTransformも（ルートの一括シフトの一環として）既に正しい位置へ動かされて
    /// いるため、素直に呼ぶと二重適用になります。そのため対象vcamのTransformを
    /// 呼び出し前後で退避・復元し、「キャッシュだけを直す」操作へ変換します。
    /// </para>
    /// <para>
    /// ブレンド中の <c>SnapshotBlendSource</c>（ブレンドのアウトゴーイング側が固定化する
    /// カメラ状態）は公開APIでは補正できないため、<see cref="LogicalFloatOriginRebaseSystem.RebaseSuppressed"/>
    /// にこのクラスの判定を差し込み、いずれかのBrainがブレンド中はリベース自体を見送らせます
    /// （見送りの強制上限は<see cref="LogicalFloatOriginFocus"/>側が持ちます）。
    /// </para>
    /// </summary>
    internal static class OmniCinemachineOriginBridge
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Initialize()
        {
            LogicalFloatOriginRebaseSystem.RootsShifted -= OnRootsShifted;
            LogicalFloatOriginRebaseSystem.RootsShifted += OnRootsShifted;
            LogicalFloatOriginRebaseSystem.RebaseSuppressed = IsAnyBrainBlending;
        }

        private static bool IsAnyBrainBlending()
        {
            int brainCount = CinemachineBrain.ActiveBrainCount;
            for (int i = 0; i < brainCount; i++)
            {
                CinemachineBrain brain = CinemachineBrain.GetActiveBrain(i);
                if (brain != null && brain.IsBlending)
                {
                    return true;
                }
            }

            return false;
        }

        private static void OnRootsShifted(Vector3 delta)
        {
            int vcamCount = CinemachineCore.VirtualCameraCount;
            for (int i = 0; i < vcamCount; i++)
            {
                CinemachineVirtualCameraBase vcam = CinemachineCore.GetVirtualCamera(i);
                if (vcam == null)
                {
                    continue;
                }

                NotifyWarped(vcam, vcam.Follow, delta);

                // FollowとLookAtが同じTransformなら二重に処理する必要はありません。
                if (vcam.LookAt != vcam.Follow)
                {
                    NotifyWarped(vcam, vcam.LookAt, delta);
                }
            }
        }

        /// <summary>
        /// 指定vcamへ、targetが<paramref name="delta"/>ぶんワープしたことを通知します。
        /// vcam自身のTransformは既に正しい位置にあるため、呼び出し前後で退避・復元して
        /// <see cref="CinemachineVirtualCameraBase.OnTargetObjectWarped"/>のTransform書き込みを
        /// 打ち消します（内部キャッシュの補正だけを残します）。
        /// </summary>
        private static void NotifyWarped(CinemachineVirtualCameraBase vcam, Transform target, Vector3 delta)
        {
            if (target == null)
            {
                return;
            }

            Transform vcamTransform = vcam.transform;
            Vector3 positionBefore = vcamTransform.position;
            Quaternion rotationBefore = vcamTransform.rotation;

            vcam.OnTargetObjectWarped(target, delta);

            vcamTransform.SetPositionAndRotation(positionBefore, rotationBefore);
        }
    }
}
