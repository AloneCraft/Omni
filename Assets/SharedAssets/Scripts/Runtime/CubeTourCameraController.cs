using Omni;
using Unity.Cinemachine;
using Unity.Mathematics;
using UnityEngine;

/// <summary>
/// 複数のターゲットを順番に巡回するカメラツアーです。
/// FloatTransform.unity / LogicalTransform.unity の巨大座標テストで、
/// 同一の演出を「素のTransform」と「LogicalTransform + Float Origin」の
/// 両方で比較するために使います。
/// <para>
/// <see cref="m_FocusTracker"/> はカメラ(Cinemachine の Follow/LookAt)が常に注視する
/// 固定の視点で、位置は動かしません。巡回するのはカメラ側で、現在のターゲットから
/// 次のターゲットへ <see cref="m_SecondsPerTarget"/> 秒かけて遷移し続けます。到達したら
/// 即座に次のターゲットへの遷移を始めます。巡回順は <see cref="m_PingPong"/> に応じて、
/// 先頭から末尾まで進んだら折り返す往復（0→1→…→N-1→N-2→…→0→…）か、
/// 末尾の次は先頭へ戻るループ（0→1→…→N-1→0→…）のどちらかです。
/// </para>
/// <para>
/// 遷移中は、FocusTrackerから現在のターゲットまでの距離・向きと、次のターゲットまでの
/// 距離・向きを求め、距離は<see cref="Mathf.Lerp"/>、向きは<see cref="Vector3.Slerp"/>で
/// （どちらもtで）補間して、<see cref="CinemachineOrbitalFollow.Radius"/> /
/// <see cref="CinemachineOrbitalFollow.HorizontalAxis"/> /
/// <see cref="CinemachineOrbitalFollow.VerticalAxis"/> へ毎フレーム設定します。
/// これにより、遷移の両端(t=0とt=1)でカメラは各ターゲットの実際の位置に一致します。
/// 位置そのものを直線補間すると、FocusTrackerが直線の脇にある場合に途中で距離が
/// 両端より縮む（弦と半径の関係によるダメ込み）ため距離は線形補間し、向きは
/// HorizontalAxis/VerticalAxisをそれぞれ独立に補間すると2点を結ぶ最短経路からずれる
/// （意図しない軸の回転に見える）ため、向きベクトル自体を球面線形補間してから
/// Horizontal/Verticalへ変換します。この変換は
/// <c>Quaternion.Euler(vertical,horizontal,0) * Vector3.back</c>
/// （<see cref="CinemachineOrbitalFollow"/> がオフセットを組み立てる式）の逆算で、
/// Asin/Atan2だけの分岐のない閉形式にしています。
/// </para>
/// <para>
/// ターゲットが <see cref="LogicalTransform"/> を持つ場合(LogicalTransform.unity)は、
/// 論理位置(double3)から距離・向きを求めます。素のTransformの場合(FloatTransform.unity)は
/// <see cref="Transform.position"/> から求めます。値がfloatの精度で破綻し得るのは
/// このシーンが実演したい内容そのものです。
/// </para>
/// </summary>
[RequireComponent(typeof(CinemachineCamera))]
[RequireComponent(typeof(CinemachineOrbitalFollow))]
[RequireComponent(typeof(CubeTourStableAim))]
public sealed class CubeTourCameraController : MonoBehaviour
{
    [Tooltip("巡回するターゲット。ユーザーがHierarchyから参照をドラッグして設定します。")]
    [SerializeField] private Transform[] m_Targets;

    [Tooltip("カメラが注視する固定の視点。位置は動かしません。")]
    [SerializeField] private Transform m_FocusTracker;

    [Tooltip("trueなら先頭〜末尾で折り返す往復、falseなら末尾の次は先頭へ戻るループで巡回します。")]
    [SerializeField] private bool m_PingPong;

    [Tooltip("1つのターゲットから次のターゲットへ移動するのにかける秒数。")]
    [SerializeField] private float m_SecondsPerTarget = 6.0f;

    private CinemachineCamera m_Camera;
    private CinemachineOrbitalFollow m_Orbital;

    private int m_CurrentIndex;
    private int m_NextIndex;
    private int m_Direction = 1;
    private float m_PhaseTimer;
    private float m_LastHorizontal;
    private bool m_HasLastHorizontal;
    private bool m_MissingTargetWarned;

    /// <summary>巡回するターゲットと、注視用の固定Transformを設定します。シーン生成スクリプトから使います。</summary>
    public void Configure(Transform[] targets, Transform focusTracker)
    {
        m_Targets = targets;
        m_FocusTracker = focusTracker;
    }

    private void Awake()
    {
        m_Camera = GetComponent<CinemachineCamera>();
        m_Orbital = GetComponent<CinemachineOrbitalFollow>();
    }

    private void OnEnable()
    {
        if (m_FocusTracker == null)
        {
            return;
        }

        m_Camera.Follow = m_FocusTracker;
        m_Camera.LookAt = m_FocusTracker;

        // FocusTrackerは動かず、Radius/Horizontal/VerticalAxisは毎フレーム自前で
        // 滑らかな軌道(Slerp/Lerp)を計算し尽くしている。Cinemachine側の位置ダンピングは
        // 「追従対象が動いたときに遅れて追いつく」ためのものでこの用途とは噛み合わず、
        // 円弧を描くオフセットに対して回転するローカル座標系で減衰をかけてしまい、
        // 軌道がぎこちなくなる原因になるため無効化する。
        m_Orbital.TrackerSettings.PositionDamping = Vector3.zero;

        int targetCount = m_Targets?.Length ?? 0;
        if (targetCount == 0 || !AllTargetsValid(targetCount))
        {
            return;
        }

        m_CurrentIndex = 0;
        m_NextIndex = 0;
        m_PhaseTimer = 0.0f;
        ResetDirection();
        ApplyOrbit(m_Targets[m_CurrentIndex], m_Targets[m_CurrentIndex], 1.0f);
    }

    private void Update()
    {
        int targetCount = m_Targets?.Length ?? 0;
        if (targetCount == 0 || m_FocusTracker == null)
        {
            return;
        }

        // 破棄済み(Missing)なTargetが混じっていたら、直すまで安全に何もしません
        // (InitialTransformの再生成でTargets参照が古くなった場合などにクラッシュを防ぐため)。
        if (!AllTargetsValid(targetCount))
        {
            if (!m_MissingTargetWarned)
            {
                m_MissingTargetWarned = true;
                Debug.LogWarning(
                    $"[CubeTourCameraController] '{name}' のTargetsに破棄済みの参照が含まれています。" +
                    "Inspectorで再設定してください。",
                    this);
            }
            return;
        }
        m_MissingTargetWarned = false;

        // Targetsの要素数が減っている場合に備え、常に有効な範囲へ戻します。
        if (m_CurrentIndex >= targetCount)
        {
            m_CurrentIndex = 0;
            m_NextIndex = 0;
            m_PhaseTimer = 0.0f;
            ResetDirection();
        }

        m_PhaseTimer += Time.deltaTime;

        float t = m_SecondsPerTarget > 0.0f ? Mathf.Clamp01(m_PhaseTimer / m_SecondsPerTarget) : 1.0f;
        ApplyOrbit(m_Targets[m_CurrentIndex], m_Targets[m_NextIndex], t);

        if (t >= 1.0f)
        {
            m_CurrentIndex = m_NextIndex;

            // 超過分を切り捨てて0にすると、実時間との間にズレが少しずつ蓄積し、
            // 遷移のたびに角度・距離の変化速度がわずかに不揃いになります。
            // 超過分を繰り越すことでこれを防ぎます。
            m_PhaseTimer = m_SecondsPerTarget > 0.0f ? m_PhaseTimer - m_SecondsPerTarget : 0.0f;

            // 先頭へ戻ってきた＝1周完了(往復なら復路の終端、ループなら1周の終端)。
            if (m_CurrentIndex == 0)
            {
                ResetDirection();
            }

            if (m_PingPong)
            {
                int next = m_CurrentIndex + m_Direction;
                if (next < 0 || next >= targetCount)
                {
                    m_Direction = -m_Direction;
                    next = Mathf.Clamp(m_CurrentIndex + m_Direction, 0, targetCount - 1);
                }
                m_NextIndex = next;
            }
            else
            {
                m_NextIndex = (m_CurrentIndex + 1) % targetCount;
            }
        }
    }

    /// <summary>
    /// <see cref="m_Targets"/> の先頭 <paramref name="targetCount"/> 個が、
    /// 破棄されずに残っているかどうかを返します。
    /// </summary>
    private bool AllTargetsValid(int targetCount)
    {
        for (int i = 0; i < targetCount; i++)
        {
            if (m_Targets[i] == null)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>往復の折り返し方向を先頭(0)からの前進にリセットします。</summary>
    private void ResetDirection()
    {
        m_Direction = 1;
    }

    /// <summary>
    /// <paramref name="from"/> と <paramref name="to"/> それぞれのFocusTrackerからの
    /// 距離・向きを求め、<paramref name="t"/> で補間して
    /// <see cref="m_Orbital"/> のRadius/HorizontalAxis/VerticalAxisへ反映します。
    /// 向きは <see cref="Vector3.Slerp"/> で球面線形補間してからHorizontal/Verticalへ
    /// 変換します。HorizontalAxis(Y軸回りのyaw)とVerticalAxis(X軸回りのpitch)を
    /// それぞれ独立にLerpAngleすると、2つの向きを結ぶ最短経路がY/X以外の軸(例えばZ軸)
    /// 回りの回転だった場合に経路がずれ、意図しない軸の回転に見えてしまうためです。
    /// </summary>
    private void ApplyOrbit(Transform from, Transform to, float t)
    {
        GetOrbitParameters(from, out float distanceFrom, out Vector3 directionFrom);
        GetOrbitParameters(to, out float distanceTo, out Vector3 directionTo);
        Vector3 direction = Vector3.Slerp(directionFrom, directionTo, t);
        (float horizontal, float vertical) = DirectionToOrbitAngles(direction);

        m_Orbital.Radius = Mathf.Lerp(distanceFrom, distanceTo, t);
        m_Orbital.HorizontalAxis.Value = m_Orbital.HorizontalAxis.ClampValue(horizontal);
        m_Orbital.VerticalAxis.Value = m_Orbital.VerticalAxis.ClampValue(vertical);
    }

    /// <summary>
    /// <paramref name="target"/> と <see cref="m_FocusTracker"/> の距離、および
    /// FocusTrackerから見たTargetの方向を求めます。どちらかが <see cref="LogicalTransform"/>
    /// を持つ場合は論理位置(double3)から、持たない場合は <see cref="Transform.position"/> から求めます。
    /// </summary>
    private void GetOrbitParameters(Transform target, out float distance, out Vector3 direction)
    {
        double3 targetLogicalPos = default;
        double3 trackerLogicalPos = default;
        bool targetHasLogical = target.TryGetComponent(out LogicalTransform targetLogical) &&
            targetLogical.TryGetWorldLogical(out targetLogicalPos, out quaternion _, out double _);
        bool trackerHasLogical = m_FocusTracker.TryGetComponent(out LogicalTransform trackerLogical) &&
            trackerLogical.TryGetWorldLogical(out trackerLogicalPos, out quaternion _, out double _);

        if (targetHasLogical || trackerHasLogical)
        {
            double3 targetPos = targetHasLogical ? targetLogicalPos : new double3(target.position);
            double3 trackerPos = trackerHasLogical ? trackerLogicalPos : new double3(m_FocusTracker.position);
            double3 offset = targetPos - trackerPos;
            double length = math.length(offset);
            distance = (float)length;
            if (length > 0.0)
            {
                double3 normalized = offset / length;
                direction = new Vector3((float)normalized.x, (float)normalized.y, (float)normalized.z);
            }
            else
            {
                direction = Vector3.back;
            }
            return;
        }

        Vector3 rawOffset = target.position - m_FocusTracker.position;
        distance = rawOffset.magnitude;
        direction = distance > 0.0f ? rawOffset / distance : Vector3.back;
    }

    /// <summary>
    /// FocusTrackerから見た<paramref name="direction"/>を、<see cref="CinemachineOrbitalFollow"/>の
    /// Horizontal/VerticalAxis角度(度)に変換します。<see cref="CinemachineOrbitalFollow"/>が
    /// オフセットを組み立てる式 <c>Quaternion.Euler(vertical,horizontal,0) * Vector3.back</c>
    /// （TrackerSettings.BindingModeがWorldSpaceのため参照姿勢は常にQuaternion.identity）を
    /// 直接逆算します。<c>UnityVectorExtensions.SafeFromToRotation</c>は内部で
    /// (直交成分がほぼ0かどうかによる)分岐を持ち、方向が上下の極(Vector3.up/down)へ近づくと
    /// 分岐の切り替わりで角度が不連続に飛ぶため使わず、Asin/Atan2だけで求める分岐のない
    /// 閉形式にしています。
    /// <para>
    /// ただし方向が真上/真下(極)へ近づくと、水平角(Horizontal)はAtan2(-x,-z)のxとzが
    /// どちらもゼロへ近づく比から求めることになり、Slerpの丸め誤差だけで大きく暴れます
    /// （極では垂直角(Vertical)がcosV≈0になり水平角が実質どの値でも同じ位置になるため、
    /// 数学的にも不定）。極付近(x,zの合成成分がごく小さい)では新たに計算し直さず、
    /// 直前に確定した<see cref="m_LastHorizontal"/>を使い回すことで、この不安定な瞬間の
    /// ガタつきを避けます。cosV≈0の付近では水平角が実際の位置にほぼ影響しないため、
    /// 据え置いても位置のズレは無視できるほど小さくなります。
    /// </para>
    /// </summary>
    private (float horizontal, float vertical) DirectionToOrbitAngles(Vector3 direction)
    {
        float vertical = Mathf.Asin(Mathf.Clamp(direction.y, -1.0f, 1.0f)) * Mathf.Rad2Deg;

        const float PolePlanarSqrThreshold = 1e-6f;
        float planarSqrMagnitude = direction.x * direction.x + direction.z * direction.z;

        float horizontal;
        if (planarSqrMagnitude < PolePlanarSqrThreshold && m_HasLastHorizontal)
        {
            horizontal = m_LastHorizontal;
        }
        else
        {
            horizontal = Mathf.Atan2(-direction.x, -direction.z) * Mathf.Rad2Deg;
            m_LastHorizontal = horizontal;
            m_HasLastHorizontal = true;
        }

        return (horizontal, vertical);
    }
}
