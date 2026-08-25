using Omni;
using Omni.Core;
using Omni.Localization;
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
/// 固定小数点の論理位置から距離・向きを求めます。素のTransformの場合(FloatTransform.unity)は
/// <see cref="Transform.position"/> から求めます。値がfloatの精度で破綻し得るのは
/// このシーンが実演したい内容そのものです。
/// </para>
/// </summary>
[RequireComponent(typeof(CinemachineCamera))]
[RequireComponent(typeof(CinemachineOrbitalFollow))]
[RequireComponent(typeof(CubeTourStableAim))]
public sealed class CubeTourCameraController : MonoBehaviour
{
    // 巡回するターゲット。TargetsRootが設定されていればOnEnable/Updateのたびに
    // ResolveTargetsByNameで毎回上書きされる内部キャッシュなので、Inspectorには出さない
    // (シリアライズもしない。手動でドラッグしても次のOnEnable/Updateで消える)。
    private Transform[] m_Targets;

    [Tooltip("名前でターゲットを解決する場合の検索ルート（例: InitialTransformのGameObject）。" +
        "設定すると、この直下の子からInitialTransformの6端点名（\"-X\",\"+X\",\"-Y\",\"+Y\",\"-Z\",\"+Z\"）を" +
        "毎回探し直してm_Targetsを更新します。InitialTransformのようにInspector編集のたびに" +
        "GameObjectを破棄・再生成する相手は、直接のTransform参照が再生成のたびに破棄済み(Missing)に" +
        "なるため、名前を正本にして解決し直す必要があります。")]
    [SerializeField] private Transform m_TargetsRoot;

    [Tooltip("カメラが注視する固定の視点。位置は動かしません。")]
    [SerializeField] private Transform m_FocusTracker;

    [Tooltip("trueなら先頭〜末尾で折り返す往復、falseなら末尾の次は先頭へ戻るループで巡回します。")]
    [SerializeField] private bool m_PingPong;

    [Tooltip("1つのターゲットから次のターゲットへ移動するのにかける秒数。")]
    [SerializeField] private float m_SecondsPerTarget = 6.0f;

    [Tooltip("各区間内での速度の緩急の強さ。0なら等速（従来通り）。値を上げるほど、" +
        "ターゲットへの到達直前・出発直後は静止に近いほど遅く、区間の中間はほぼ瞬間移動するほど" +
        "極端になります（アーティファクトをターゲット付近でじっくり確認するため）。" +
        "目安は20〜30程度（さらに極端にしたい場合はもっと上げても数値的には破綻しません）。")]
    [SerializeField] private float m_EaseSharpness = 24.0f;

    [Tooltip("各ターゲットの±この距離(m、FocusTrackerから見た実距離基準)の範囲は、" +
        "緩急を付けず一定速度で通過します。ターゲットの直近はCubeがカメラの視界を塞ぐため、" +
        "そこで極端に減速すると視界を塞がれたまま止まって見えてしまうのを防ぐためです。" +
        "0にするとこのゾーンなし（区間全体にEaseSharpnessが適用されます）。")]
    [SerializeField] private float m_ConstantSpeedZoneMeters = 2.0f;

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

        ResolveTargetsByName();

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

        // 破棄済み(Missing)なTargetが混じっていたら、まず名前解決をやり直します
        // (InitialTransformの再生成でTargets参照が古くなった場合など)。
        // それでも直らなければ、直すまで安全に何もしません。
        if (!AllTargetsValid(targetCount))
        {
            ResolveTargetsByName();
            targetCount = m_Targets?.Length ?? 0;
        }

        if (targetCount == 0 || !AllTargetsValid(targetCount))
        {
            if (!m_MissingTargetWarned)
            {
                m_MissingTargetWarned = true;
                Debug.LogWarning(
                    OmniL10n.Tr(
                        "[CubeTourCameraController] '{0}''s Targets contain a destroyed reference. It " +
                        "could not be found via name resolution through m_TargetsRoot either, so please " +
                        "reconfigure it in the Inspector.", name),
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

        // 区間の完了判定(下のif)は等速のtで行う。緩急・定速ゾーンの適用はApplyOrbit内で行う
        // (区間の実距離(Radius/角度)が要るため、ジオメトリを持つApplyOrbit側に寄せている)。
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

    /// <summary>
    /// InitialTransformが各軸に付ける6端点の名前です（Hierarchy上の並び順と同じ順序）。
    /// <see cref="m_TargetsRoot"/>が設定されたときの名前解決に使います。
    /// </summary>
    private static readonly string[] s_AxisEndpointNames =
    {
        "-X", "+X", "-Y", "+Y", "-Z", "+Z",
    };

    /// <summary>
    /// <see cref="m_TargetsRoot"/>が設定されていれば、<see cref="s_AxisEndpointNames"/>の
    /// 各名前を<see cref="m_TargetsRoot"/>の直下の子から探し直して<see cref="m_Targets"/>を
    /// 丸ごと上書きします。<see cref="InitialTransform"/>のようにInspector編集のたびに
    /// GameObjectを破棄・再生成する相手は、直接のTransform参照が再生成のたびに
    /// 破棄済み(Missing)になるため、名前を正本にして毎回引き直す必要があります。
    /// <see cref="m_TargetsRoot"/>が未設定なら何もしません(<see cref="m_Targets"/>は
    /// 手動で設定された既存の参照のまま、これまで通り動きます)。
    /// </summary>
    private void ResolveTargetsByName()
    {
        if (m_TargetsRoot == null)
        {
            return;
        }

        var resolved = new Transform[s_AxisEndpointNames.Length];
        for (int i = 0; i < s_AxisEndpointNames.Length; i++)
        {
            resolved[i] = m_TargetsRoot.Find(s_AxisEndpointNames[i]);
        }
        m_Targets = resolved;
    }

    /// <summary>往復の折り返し方向を先頭(0)からの前進にリセットします。</summary>
    private void ResetDirection()
    {
        m_Direction = 1;
    }

    /// <summary>
    /// 線形の<paramref name="t"/>(0〜1)を、両端(0と1)ほど遅く、中間(0.5)ほど速くなる
    /// S字カーブへ変換します。シグモイド関数を0〜1で厳密に0→1になるよう正規化した形で、
    /// <paramref name="sharpness"/>が大きいほど両端の停滞と中間の急加速が強調されます。
    /// 0以下なら等速(t自身)を返します。
    /// </summary>
    private static float EaseInOutSharp(float t, float sharpness)
    {
        if (sharpness <= 0.0f)
        {
            return t;
        }

        float s0 = Sigmoid(0.0f, sharpness);
        float s1 = Sigmoid(1.0f, sharpness);
        float st = Sigmoid(t, sharpness);
        return Mathf.Clamp01((st - s0) / (s1 - s0));
    }

    private static float Sigmoid(float t, float sharpness)
    {
        return 1.0f / (1.0f + Mathf.Exp(-sharpness * (t - 0.5f)));
    }

    /// <summary>
    /// <paramref name="from"/> と <paramref name="to"/> それぞれのFocusTrackerからの
    /// 距離・向きを求め、区間の実弧長(Radius×なす角)から<see cref="m_ConstantSpeedZoneMeters"/>を
    /// <see cref="RemapWithConstantSpeedEdges"/>で位置比率へ変換した上で、
    /// <see cref="m_Orbital"/> のRadius/HorizontalAxis/VerticalAxisへ反映します。
    /// 向きは <see cref="Vector3.Slerp"/> で球面線形補間してからHorizontal/Verticalへ
    /// 変換します。HorizontalAxis(Y軸回りのyaw)とVerticalAxis(X軸回りのpitch)を
    /// それぞれ独立にLerpAngleすると、2つの向きを結ぶ最短経路がY/X以外の軸(例えばZ軸)
    /// 回りの回転だった場合に経路がずれ、意図しない軸の回転に見えてしまうためです。
    /// </summary>
    /// <param name="t">区間内の生の(等速の)経過比率(0〜1)。</param>
    private void ApplyOrbit(Transform from, Transform to, float t)
    {
        GetOrbitParameters(from, out float distanceFrom, out Vector3 directionFrom);
        GetOrbitParameters(to, out float distanceTo, out Vector3 directionTo);

        float radius = (distanceFrom + distanceTo) * 0.5f;
        float angleBetween = Vector3.Angle(directionFrom, directionTo) * Mathf.Deg2Rad;
        float arcLength = radius * angleBetween;
        float edgeFraction = arcLength > 1e-4f
            ? Mathf.Clamp(m_ConstantSpeedZoneMeters / arcLength, 0.0f, 0.49f)
            : 0.0f;

        float positionT = RemapWithConstantSpeedEdges(t, edgeFraction, m_EaseSharpness);

        Vector3 direction = Vector3.Slerp(directionFrom, directionTo, positionT);
        (float horizontal, float vertical) = DirectionToOrbitAngles(direction);

        m_Orbital.Radius = Mathf.Lerp(distanceFrom, distanceTo, positionT);
        m_Orbital.HorizontalAxis.Value = m_Orbital.HorizontalAxis.ClampValue(horizontal);
        m_Orbital.VerticalAxis.Value = m_Orbital.VerticalAxis.ClampValue(vertical);
    }

    /// <summary>
    /// 生の(等速)<paramref name="t"/>(0〜1)を、両端から<paramref name="edgeFraction"/>の範囲は
    /// 等速(t自身)、残る中央部分は<see cref="EaseInOutSharp"/>で緩急を付けた位置比率へ変換します。
    /// <para>
    /// ターゲットの直近はCubeがカメラの視界を塞ぐため、そこで極端に減速すると
    /// 視界を塞がれたまま止まって見えてしまいます。<paramref name="edgeFraction"/>の範囲だけは
    /// 一定速度で素通りさせ、そこから外れた（Cubeに塞がれない）範囲でじっくり観察できる
    /// 極端な緩急を付けます。両端の境界(t=edgeFraction, 1-edgeFraction)では位置が連続に
    /// つながるように正規化しています（EaseInOutSharpが0/1で厳密に0/1を返すため）。
    /// </para>
    /// </summary>
    private static float RemapWithConstantSpeedEdges(float t, float edgeFraction, float sharpness)
    {
        if (edgeFraction <= 0.0f)
        {
            return EaseInOutSharp(t, sharpness);
        }

        if (t <= edgeFraction || t >= 1.0f - edgeFraction)
        {
            return t;
        }

        float coreSpan = 1.0f - 2.0f * edgeFraction;
        float localT = (t - edgeFraction) / coreSpan;
        float localEased = EaseInOutSharp(localT, sharpness);
        return edgeFraction + localEased * coreSpan;
    }

    /// <summary>
    /// 対象のワールド論理位置を返します。<see cref="LogicalTransform"/>を持たない相手は
    /// Unity位置に<see cref="LogicalFloatOrigin.Origin"/>を足して論理空間へ揃えます
    /// （2点の差を取ればOriginは相殺されるため、Originが非ゼロでも正しく動きます）。
    /// </summary>
    private static LogicalPosition3 GetWorldLogicalPosition(Transform target)
    {
        if (target.TryGetComponent(out LogicalTransform logical) &&
            logical.TryGetWorldLogicalExactTrs(
                out LogicalPosition3 world, out LogicalQuaternion _, out LogicalVector3 _))
        {
            return world;
        }

        Vector3 unity = target.position;
        if (!LogicalFloatOrigin.TryUnityToLogical(
                new double3(unity.x, unity.y, unity.z), out LogicalPosition3 result))
        {
            return LogicalPosition3.Zero;
        }

        return result;
    }

    /// <summary>
    /// <paramref name="target"/> と <see cref="m_FocusTracker"/> の距離、および
    /// FocusTrackerから見たTargetの方向を、論理空間上の位置（<see cref="GetWorldLogicalPosition"/>）
    /// から求めます。
    /// </summary>
    private void GetOrbitParameters(Transform target, out float distance, out Vector3 direction)
    {
        distance = 0f;
        direction = Vector3.back;

        LogicalPosition3 targetPos = GetWorldLogicalPosition(target);
        LogicalPosition3 trackerPos = GetWorldLogicalPosition(m_FocusTracker);
        if (!LogicalPosition3.TryDifference(targetPos, trackerPos, out LogicalVector3 offset) ||
            !LogicalVector3.TryLength(offset, out LogicalScalar length))
        {
            return;
        }

        double lengthValue = length.ToDouble();
        distance = (float)lengthValue;
        if (lengthValue > 0.0 && LogicalVector3.TryNormalize(offset, out LogicalVector3 normalized))
        {
            direction = new Vector3(
                (float)normalized.X.ToDouble(),
                (float)normalized.Y.ToDouble(),
                (float)normalized.Z.ToDouble());
        }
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
