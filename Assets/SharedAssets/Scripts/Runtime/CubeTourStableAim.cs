using Unity.Cinemachine;
using UnityEngine;

/// <summary>
/// <see cref="CubeTourCameraController"/> 専用のAimステージ(向き)コンポーネントです。
/// <para>
/// 標準の <see cref="CinemachineHardLookAt"/> は、注視方向がワールドの上方向
/// (<c>CameraState.ReferenceUp</c>)とほぼ平行になったとき
/// (<c>Vector3.Cross(dir, up).magnitude &lt; Epsilon</c>)に、
/// <c>Quaternion.LookRotation(dir, up)</c> から <c>Quaternion.FromToRotation(Vector3.forward, dir)</c>
/// へ計算式を切り替えます。この2式はロールが連続的に繋がらないため、カメラが
/// FocusTrackerの真上・真下(このシーンでは+Y/-Yのターゲット)へ来た瞬間にガタつきます。
/// </para>
/// <para>
/// 方向ベクトルだけからupを毎フレーム再計算する限り、この種の分岐（またはそれに相当する
/// 特異点）は避けられません（"hairy ball theorem"）。そこでこのコンポーネントは、
/// <b>直前フレームで実際に使ったupベクトルを次フレームの基準にする</b>という単純な方式を
/// 採ります。カメラの向きは毎フレーム連続的にしか変化しないため、前フレームのupは
/// 新しい方向ベクトルとほぼ直交に近く、退化(平行)することが実質的に起こりません。
/// 極(FocusTrackerの真上・真下)を跨いでも自然に連続します。
/// </para>
/// </summary>
[CameraPipeline(CinemachineCore.Stage.Aim)]
[DisallowMultipleComponent]
public sealed class CubeTourStableAim : CinemachineComponentBase
{
    private Vector3 m_LastUp = Vector3.up;

    public override bool IsValid => enabled && LookAtTarget != null;

    public override CinemachineCore.Stage Stage => CinemachineCore.Stage.Aim;

    public override void MutateCameraState(ref CameraState curState, float deltaTime)
    {
        if (!IsValid || !curState.HasLookAt())
        {
            return;
        }

        Vector3 dir = curState.ReferenceLookAt - curState.GetCorrectedPosition();
        if (dir.sqrMagnitude < Epsilon)
        {
            return;
        }

        Quaternion rotation = Quaternion.LookRotation(dir, m_LastUp);
        m_LastUp = rotation * Vector3.up;
        curState.RawOrientation = rotation;
    }
}
