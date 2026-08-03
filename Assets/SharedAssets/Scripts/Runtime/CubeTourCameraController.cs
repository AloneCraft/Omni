using Omni;
using Omni.Core;
using Unity.Cinemachine;
using Unity.Mathematics;
using UnityEngine;

/// <summary>
/// 複数のターゲットを順番に巡回するカメラツアーです。
/// FloatTransform.unity / LogicalTransform.unity の巨大座標テストで、
/// 同一の演出を「素のTransform」と「LogicalTransform + Float Origin」の
/// 両方で比較するために使います。
/// <para>
/// カメラ(Cinemachine の Follow/LookAt)は常に <see cref="m_FocusTracker"/> という
/// 専用の中継Transformを追います。トラッカーは止まらず、常に現在のターゲットから
/// 次のターゲットへ <see cref="m_SecondsPerTarget"/> 秒かけて移動し続けます。到達したら
/// 即座に次のターゲットへの移動を始めます。巡回順は <see cref="m_PingPong"/> に応じて、
/// 先頭から末尾まで進んだら折り返す往復（0→1→…→N-1→N-2→…→0→…）か、
/// 末尾の次は先頭へ戻るループ（0→1→…→N-1→0→…）のどちらかです。
/// </para>
/// <para>
/// カメラの向き（<see cref="CinemachineOrbitalFollow.HorizontalAxis"/>）は、1周（往復なら
/// 往路+復路、ループなら1周分）全体を通してちょうど360度（Y軸1回転）になるよう、
/// 経過時間から一定の速さで回します。1周にかかる時間はターゲット数と
/// <see cref="m_SecondsPerTarget"/> から求めるため、対象の数が変わっても1周＝1回転を保てます。
/// </para>
/// <para>
/// トラッカーが <see cref="LogicalTransform"/> を持つ場合(LogicalTransform.unity)は、
/// 論理位置(double3)を毎フレーム補間し、その値へ <see cref="LogicalFloatOrigin.SetOrigin"/> を
/// 都度合わせます。9点は互いに天文学的に離れているため、1フレームあたりの移動量を
/// 小さく保つこの方式でなければ、Origin リベースの前提（緩やかな移動）を満たせません。
/// トラッカーが素のTransformの場合(FloatTransform.unity)は、そのまま
/// <see cref="Vector3.Lerp"/> で補間します。中間座標もfloatの精度で破綻し得ますが、
/// それはこのシーンが実演したい内容そのものです。
/// </para>
/// </summary>
[RequireComponent(typeof(CinemachineCamera))]
[RequireComponent(typeof(CinemachineOrbitalFollow))]
public sealed class CubeTourCameraController : MonoBehaviour
{
    [Tooltip("巡回するターゲット。ユーザーがHierarchyから参照をドラッグして設定します。")]
    [SerializeField] private Transform[] m_Targets;

    [Tooltip("カメラが実際に追従する中継Transform。ターゲットの間をこれが滑らかに移動します。")]
    [SerializeField] private Transform m_FocusTracker;

    [Tooltip("trueなら先頭〜末尾で折り返す往復、falseなら末尾の次は先頭へ戻るループで巡回します。")]
    [SerializeField] private bool m_PingPong;

    [Tooltip("1つのターゲットから次のターゲットへ移動するのにかける秒数。")]
    [SerializeField] private float m_SecondsPerTarget = 6.0f;

    private CinemachineCamera m_Camera;
    private CinemachineOrbitalFollow m_Orbital;
    private LogicalTransform m_TrackerLogical;

    private int m_CurrentIndex;
    private int m_NextIndex;
    private int m_Direction = 1;
    private float m_PhaseTimer;
    private bool m_MissingTargetWarned;
    private bool m_InvalidTrackerWarned;

    // 「1周」(m_PingPongなら往復、そうでなければループ1周)でカメラの向きが
    // ちょうど1回転(360度)するよう、1周にかかる時間から角速度を求めて使います。
    private float m_RoundTripElapsed;
    private float m_RoundTripDuration = 1.0f;

    /// <summary>巡回するターゲットと、追従用の中継Transformを設定します。シーン生成スクリプトから使います。</summary>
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

        m_FocusTracker.TryGetComponent(out m_TrackerLogical);
        m_Camera.Follow = m_FocusTracker;
        m_Camera.LookAt = m_FocusTracker;

        int targetCount = m_Targets?.Length ?? 0;
        if (targetCount == 0 || !AllTargetsValid(targetCount))
        {
            return;
        }

        // 警告は Update() 側で一度だけ出すので、ここでは黙って初期化を見送ります。
        if (IsTrackerAncestorOfAnyTarget(targetCount))
        {
            return;
        }

        m_CurrentIndex = 0;
        m_NextIndex = 0;
        m_PhaseTimer = 0.0f;
        BeginRoundTrip(targetCount);
        MoveTrackerTowards(m_CurrentIndex, m_CurrentIndex, 1.0f);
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

        // トラッカーがターゲットの祖先だと、動かすたびにターゲットも一緒に動いて
        // 際限なく流れ去ります（詳細は IsTrackerAncestorOfAnyTarget）。直すまで停止します。
        if (IsTrackerAncestorOfAnyTarget(targetCount))
        {
            if (!m_InvalidTrackerWarned)
            {
                m_InvalidTrackerWarned = true;
                Debug.LogWarning(
                    $"[CubeTourCameraController] '{name}' の Focus Tracker '{m_FocusTracker.name}' が " +
                    "Targets の祖先（または本人）になっています。トラッカーを動かすとターゲットも" +
                    "一緒に動き、ターゲット群が毎フレーム流れ去るため停止しました。" +
                    "Targets の外側にある空の GameObject を Focus Tracker に指定してください。",
                    this);
            }
            return;
        }
        m_InvalidTrackerWarned = false;

        // Targetsの要素数が減っている場合に備え、常に有効な範囲へ戻します。
        if (m_CurrentIndex >= targetCount)
        {
            m_CurrentIndex = 0;
            m_NextIndex = 0;
            m_PhaseTimer = 0.0f;
            BeginRoundTrip(targetCount);
        }

        if (targetCount > 1)
        {
            m_RoundTripElapsed += Time.deltaTime;
            float progress = Mathf.Repeat(m_RoundTripElapsed, m_RoundTripDuration) / m_RoundTripDuration;
            float angle = progress * 360.0f;
            if (angle > 180.0f)
            {
                angle -= 360.0f;
            }
            m_Orbital.HorizontalAxis.Value = angle;
        }

        m_PhaseTimer += Time.deltaTime;

        float t = m_SecondsPerTarget > 0.0f ? Mathf.Clamp01(m_PhaseTimer / m_SecondsPerTarget) : 1.0f;
        MoveTrackerTowards(m_CurrentIndex, m_NextIndex, t);

        if (t >= 1.0f)
        {
            m_CurrentIndex = m_NextIndex;
            m_PhaseTimer = 0.0f;

            // 先頭へ戻ってきた＝1周完了(往復なら復路の終端、ループなら1周の終端)。
            // 次の1周のために回転を仕切り直します。
            if (m_CurrentIndex == 0)
            {
                BeginRoundTrip(targetCount);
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

    /// <summary>
    /// <see cref="m_FocusTracker"/> が <see cref="m_Targets"/> のいずれかの祖先（または本人）に
    /// なっているかどうかを返します。
    /// <para>
    /// この配置だと <see cref="MoveTrackerTowards"/> がトラッカーを動かすたびに、その子である
    /// ターゲットのワールド座標も同じだけ動きます。次のフレームは動いた後のターゲット位置を
    /// 入力に補間するため、トラッカーは同じ向きへ延々と押し出され続け、ターゲット群ごと
    /// 毎フレーム流れ去ります。到達しない＝ツアーが成立しないので、呼び出し側で止めます。
    /// </para>
    /// </summary>
    private bool IsTrackerAncestorOfAnyTarget(int targetCount)
    {
        for (int i = 0; i < targetCount; i++)
        {
            for (Transform current = m_Targets[i]; current != null; current = current.parent)
            {
                if (current == m_FocusTracker)
                {
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// 新しい1周の開始を記録し、「1周＝ちょうど360度」になる1周の所要時間を求め直します。
    /// </summary>
    private void BeginRoundTrip(int targetCount)
    {
        m_Direction = 1;
        m_RoundTripElapsed = 0.0f;

        if (targetCount <= 1)
        {
            m_RoundTripDuration = 1.0f;
            return;
        }

        m_RoundTripDuration = m_PingPong
            ? 2 * (targetCount - 1) * m_SecondsPerTarget
            : targetCount * m_SecondsPerTarget;
    }

    private void MoveTrackerTowards(int fromIndex, int toIndex, float t)
    {
        Transform from = m_Targets[fromIndex];
        Transform to = m_Targets[toIndex];

        if (m_TrackerLogical != null &&
            from.TryGetComponent(out LogicalTransform fromLogical) &&
            to.TryGetComponent(out LogicalTransform toLogical) &&
            fromLogical.TryGetWorldLogical(out double3 fromPos, out quaternion _, out double _) &&
            toLogical.TryGetWorldLogical(out double3 toPos, out quaternion _, out double _))
        {
            double3 interpolated = math.lerp(fromPos, toPos, (double)t);
            m_TrackerLogical.LogicalLocalPosition = interpolated;

            // Originをトラッカーの現在位置へ毎フレーム合わせ続けます。移動量は1フレーム分の
            // 補間幅だけなので、9点間の全距離を1回で移動するSetOriginと違いfloatの表現範囲を
            // 超えません（LogicalFloatOriginRebaseSystem.ShiftRootsのオーバーフロー事故を参照）。
            LogicalFloatOrigin.SetOrigin(interpolated);
            return;
        }

        // LogicalTransformを持たない素のTransform同士（FloatTransform.unity）は、
        // そのままVector3.Lerpで補間します。中間座標がfloatの精度で破綻するのは
        // このシーンが実演したい内容そのものなので、あえて何もガードしません。
        m_FocusTracker.position = Vector3.Lerp(from.position, to.position, t);
    }
}
