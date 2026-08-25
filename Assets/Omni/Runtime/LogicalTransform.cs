using System;
using System.Collections.Generic;
using Omni.Core;
using Omni;
using Omni.Localization;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Serialization;

namespace Omni
{
    /// <summary>
    /// Omniの論理変換を保持するRuntimeコンポーネントです。
    /// 論理値（位置・回転・符号付きXYZ Scale）を正本とし、
    /// Unity Transformは通常Unity座標のlossyスナップショットとして扱います。
    /// 通常更新でUnity Transformから論理値を読み戻すことはありません。
    /// 論理親子関係は transform.parent の LogicalTransform から自動解決します。
    ///
    /// 内部の論理値は固定小数点（<see cref="LogicalPrecision"/>で構成を確認可能。
    /// Project Settings &gt; Omni で変更可）で保持し、
    /// 親子合成（<see cref="TryGetWorldLogicalExact"/>/<see cref="SetWorldLogicalExact"/>）は
    /// 途中でdoubleへ変換せず固定小数点のまま行います。
    /// <para>
    /// <b>公開APIには正本の完全精度を保つExact系（<see cref="ExactLocalPosition"/>・
    /// <see cref="ExactLocalRotation"/>・<see cref="ExactLocalScale"/>・
    /// <see cref="TryGetWorldLogicalExactTrs"/>・<see cref="SetWorldLogicalExact"/>等）と、
    /// doubleやfloat32へ丸めて返す損失APIの2系統があります。</b>
    /// 損失APIは<c>[Obsolete]</c>を付けたうえで残していますが、これは非推奨のまま維持する
    /// 意図的な判断です——唯一の残存呼び出し元である<c>Assets/Scenes/Galaxy/</c>（作業中の
    /// 別機能）の移行が済むまでの猶予であり、新規コードはExact系だけを使ってください。
    /// </para>
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [AddComponentMenu("Omni/Logical Transform")]
    public sealed class LogicalTransform : MonoBehaviour, ISceneViewLogicalPositionProvider,
        ISerializationCallbackReceiver
    {
        /// <summary>
        /// 論理親をたどる際の最大深度です。循環参照を検出するために使用します。
        /// </summary>
        private const int MaxHierarchyDepth = 256;

        /// <summary>
        /// Unity Transformへ書き出す座標の安全域です。この大きさでのfloat 1ulpは約6cmで、
        /// RadialWarp.hlslが引用する誤差許容量と同じ値です。つまりこれは余裕を持った
        /// 安全マージンではなく、描画がまともに成立する限界そのものです。通常運用で
        /// ここへ到達するのはFloat Originのリベースが機能していないときだけなので、
        /// クランプが発動したら（インスタンスにつき1回だけ）警告します。
        /// </summary>

        // 論理値（正本）。LogicalScalar/LogicalRotationScalarの生の2の補数表現
        // （Limb0..Limb3順）をulong[4]配列としてシリアライズする
        // （個別ulongフィールドではなく配列にまとめ、フィールド数の爆発を避ける）。
        [FormerlySerializedAs("m_FixedPositionX")]
        [FormerlySerializedAs("m_LargePositionX")]
        [SerializeField] private ulong[] m_ExactPositionX = new ulong[LogicalPrecision.LimbCount];
        [FormerlySerializedAs("m_FixedPositionY")]
        [FormerlySerializedAs("m_LargePositionY")]
        [SerializeField] private ulong[] m_ExactPositionY = new ulong[LogicalPrecision.LimbCount];
        [FormerlySerializedAs("m_FixedPositionZ")]
        [FormerlySerializedAs("m_LargePositionZ")]
        [SerializeField] private ulong[] m_ExactPositionZ = new ulong[LogicalPrecision.LimbCount];
        [FormerlySerializedAs("m_FixedRotationX")]
        [FormerlySerializedAs("m_LargeRotationX")]
        [SerializeField] private ulong[] m_ExactRotationX = new ulong[LogicalPrecision.LimbCount];
        [FormerlySerializedAs("m_FixedRotationY")]
        [FormerlySerializedAs("m_LargeRotationY")]
        [SerializeField] private ulong[] m_ExactRotationY = new ulong[LogicalPrecision.LimbCount];
        [FormerlySerializedAs("m_FixedRotationZ")]
        [FormerlySerializedAs("m_LargeRotationZ")]
        [SerializeField] private ulong[] m_ExactRotationZ = new ulong[LogicalPrecision.LimbCount];
        [FormerlySerializedAs("m_FixedRotationW")]
        [FormerlySerializedAs("m_LargeRotationW")]
        [SerializeField] private ulong[] m_ExactRotationW = new ulong[LogicalPrecision.LimbCount];
        [FormerlySerializedAs("m_FixedScale")]
        [FormerlySerializedAs("m_LargeScale")]
        // 旧Uniform Scaleの保存欄。Schema 2への一度きりの移行入力としてだけ保持します。
        [SerializeField, HideInInspector]
        private ulong[] m_ExactUniformScale = new ulong[LogicalPrecision.LimbCount];

        [SerializeField] private ulong[] m_ExactScaleX = new ulong[LogicalPrecision.LimbCount];
        [SerializeField] private ulong[] m_ExactScaleY = new ulong[LogicalPrecision.LimbCount];
        [SerializeField] private ulong[] m_ExactScaleZ = new ulong[LogicalPrecision.LimbCount];

        // Schema 1以前はUniform Scale、Schema 2以降は符号付きXYZ Scaleです。
        [SerializeField] private int m_SerializedSchemaVersion;
        private const int CurrentSchemaVersion = 2;

        // 上のlimb配列を保存したときのビット構成。Project Settings で構成を変えたとき、
        // 同じビット列が別の数値を意味してしまうのを防ぐための刻印。
        [SerializeField] private int m_SerializedTotalBits = 256;
        [SerializeField] private int m_SerializedFractionalBits = 128;

        // 固定小数点フィールドへ一度でも移行済みであればtrue。falseの間はOnEnable/OnValidateで
        // 下の旧フィールドから自動移行する（既存シーンのシリアライズ済みdouble値を破壊しないため）。
        [FormerlySerializedAs("m_HasFixed256Data")]
        [FormerlySerializedAs("m_HasLargeData")]
        [SerializeField] private bool m_HasExactData;

        // レガシー（Phase 0以前）の論理値。固定小数点への一度きりの自動移行の入力としてのみ使い、
        // m_HasExactData=true になった後は参照しない。既存シーンのマイグレーション用に保持する。
        [SerializeField] private double m_LogicalLocalPositionX;
        [SerializeField] private double m_LogicalLocalPositionY;
        [SerializeField] private double m_LogicalLocalPositionZ;
        [SerializeField] private float m_LogicalLocalRotationX;
        [SerializeField] private float m_LogicalLocalRotationY;
        [SerializeField] private float m_LogicalLocalRotationZ;
        [SerializeField] private float m_LogicalLocalRotationW = 1.0f;
        [SerializeField] private double m_UniformScale = 1.0;

        // AddComponentで新規生成された個体と、Scene/Prefabから復元された個体を区別します。
        [NonSerialized] private bool m_WasDeserialized;
        [NonSerialized] private bool m_DetachPrepared;
        private static bool s_ApplicationQuitting;
        private static readonly List<PendingDirectRemoval> s_PendingDirectRemovals = new();
        private static DirectRemovalFallbackDispatcher s_DirectRemovalDispatcher;

        private readonly struct PendingDirectRemoval
        {
            internal readonly GameObject Owner;
            internal readonly Vector3 LocalPosition;
            internal readonly Quaternion LocalRotation;
            internal readonly Vector3 LocalScale;
            internal readonly bool WasClamped;
            internal readonly string ObjectName;

            internal PendingDirectRemoval(
                GameObject owner,
                Vector3 localPosition,
                Quaternion localRotation,
                Vector3 localScale,
                bool wasClamped,
                string objectName)
            {
                Owner = owner;
                LocalPosition = localPosition;
                LocalRotation = localRotation;
                LocalScale = localScale;
                WasClamped = wasClamped;
                ObjectName = objectName;
            }
        }

        // 不正階層の警告は 1 インスタンスにつき 1 度だけ出します（毎フレーム出さないため）。
        private bool m_HierarchyWarningShown;

        // limb配列の長さ不一致（MigrateLogicalPrecisionIfNeededが未実行、またはビット幅の
        // 刻印とデータが食い違っている状態）の警告も 1 インスタンスにつき 1 度だけ出します。
        private bool m_LimbLengthWarningShown;


        // 安全域(LogicalPhysicalSafety.Limit)を超えたためUnity Transformが論理値の正本ではなく
        // なっている（精度を落とした写しか、表現不能なプレースホルダのいずれか）かどうかです。
        // どちらの場合も CaptureFromTransform で取り込んではいけません（取り込むと真の姿勢が
        // 消えるか、精度が落ちた値で正本を上書きしてしまいます）。
        private bool m_PoseNeutralizedForFiniteProxy;

        // 上記のうち、実際にUnity Transformへ中立値（localPosition=0 / localScale=1）の
        // プレースホルダを書き込んだ（＝world姿勢がWorldPoseNativeLimitを超えて表現不能だった）
        // かどうかです。m_PoseNeutralizedForFiniteProxyがtrueでもこちらがfalseなら、
        // Transformには精度を落とした実値が入っています。
        private bool m_TransformIsPlaceholder;

        // 正本ではない Transform への外部書き込みを検出した警告も 1 度だけ出します。
        private bool m_NeutralizedPoseWriteWarningShown;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // 「1つのTransformには書き手が1人だけ」という不変条件のウォッチドッグです。
        // SyncUnityTransformが書いた姿勢を記録しておき、次回呼び出し時の書き込み前の
        // 実際の値と比較します。差があれば、定義上SyncUnityTransform以外の何かが
        // このTransformを書き換えたことになるため、誤検出は原理的に起こりません。
        private bool m_HasLastWrittenPose;
        private Vector3 m_LastWrittenPosition;
        private Quaternion m_LastWrittenRotation;
        private Vector3 m_LastWrittenScale;
        private bool m_OtherWriterWarningShown;

        /// <summary>
        /// <see cref="CheckSingleWriterInvariant"/>が、このインスタンスについて
        /// 単一書き手の不変条件違反を検出済みならtrueです。Inspector等の診断表示から、
        /// Consoleを見ずにこの状態を確認できるようにするためのものです。
        /// </summary>
        public bool HasDetectedConflictingWriter => m_OtherWriterWarningShown;
#endif

        /// <summary>
        /// 論理親（合成の基準となる祖先の <see cref="LogicalTransform"/>）を返します。
        /// <para>
        /// 祖先を遡って最初に見つかったものを返すため、間に素の Transform が挟まっていると
        /// <b>その Transform のローカル変換が合成から抜け落ちます</b>。これは
        /// <see cref="LogicalTransformHierarchy"/> の規則で禁止されている構成です。
        /// 検出したら警告し、壊れた結果を出さないよう <c>null</c> を返して合成を打ち切ります。
        /// </para>
        /// </summary>
        private LogicalTransform GetLogicalParent()
        {
            // 階層が変わっていなければ前回の解決結果をそのまま使う。
            if (m_HasParentCache && m_ParentCacheGeneration == s_HierarchyGeneration)
            {
                return m_CachedLogicalParent;
            }

            m_ParentCacheGeneration = s_HierarchyGeneration;
            m_HasParentCache = true;
            m_CachedLogicalParent = ResolveLogicalParent();
            return m_CachedLogicalParent;
        }

        private LogicalTransform ResolveLogicalParent()
        {
            // 規則判定は LogicalTransformHierarchy に一本化する（ここで別実装を書くと
            // Editor 側の検証と食い違い、片方だけが違反を見逃すため）。
            if (!LogicalTransformHierarchy.IsValid(this, out LogicalTransform offendingAncestor))
            {
                WarnInvalidHierarchyOnce(offendingAncestor);
                return null;
            }

            // 直った後に再び壊された場合も再警告できるよう、有効と判定できた時点でリセットする。
            m_HierarchyWarningShown = false;

            // 規則を満たす場合、論理親は「直接の親にある LogicalTransform」のみ。
            Transform parent = transform.parent;
            return parent != null ? parent.GetComponent<LogicalTransform>() : null;
        }

        private void WarnInvalidHierarchyOnce(LogicalTransform offendingAncestor)
        {
            if (m_HierarchyWarningShown)
            {
                return;
            }

            m_HierarchyWarningShown = true;
            Debug.LogError(
                $"[Omni] {LogicalTransformHierarchy.DescribeViolation(this, offendingAncestor)}",
                this);
        }

        /// <summary>
        /// 論理ローカル位置を取得または設定します。
        /// 非有限値、またはLogicalScalarの表現範囲を超える値を
        /// 設定した場合は無視し、直前の有効値を保持します。
        /// </summary>
        /// <remarks>
        /// <b>これは正本(<see cref="ExactPosition"/>)のdouble(53bit仮数)への損失ビューです。</b>
        /// 完全精度が必要な場合は<see cref="ExactLocalPosition"/>を使ってください。
        /// </remarks>
        [Obsolete("Use ExactLocalPosition instead. This double3 view loses precision beyond " +
            "the 53-bit double mantissa.")]
        public double3 LogicalLocalPosition
        {
            get
            {
                LogicalVector3 position = ExactPosition.Value;
                return new double3(position.X.ToDouble(), position.Y.ToDouble(), position.Z.ToDouble());
            }
            set
            {
                if (!IsFinite(value))
                {
                    return;
                }

                if (!LogicalScalar.TryFromDouble(value.x, out LogicalScalar x) ||
                    !LogicalScalar.TryFromDouble(value.y, out LogicalScalar y) ||
                    !LogicalScalar.TryFromDouble(value.z, out LogicalScalar z))
                {
                    return;
                }

                ExactPosition = new LogicalPosition3(new LogicalVector3(x, y, z));
            }
        }

        /// <summary>
        /// 論理ローカル回転を取得または設定します。
        /// 設定値は正規化して保持し、ゼロ長や非有限値は無視します。
        /// </summary>
        /// <remarks>
        /// <b>これは正本(<see cref="ExactRotation"/>、Q1.382)のfloat32(24bit仮数)への
        /// 損失ビューです。</b>回転の正本は位置よりさらに高精度（分解能約2⁻³⁸²）なのに対し、
        /// このプロパティはUnityの<see cref="quaternion"/>型が持つfloat精度（24bit仮数）まで
        /// 落とします。完全精度が必要な場合は<see cref="ExactLocalRotation"/>を使ってください。
        /// </remarks>
        [Obsolete("Use ExactLocalRotation instead. This quaternion view loses precision to " +
            "float32's 24-bit mantissa (the exact store keeps ~382 fractional bits).")]
        public quaternion LogicalLocalRotation
        {
            get
            {
                LogicalQuaternion rotation = ExactRotation;
                return new quaternion(
                    (float)rotation.X.ToDouble(),
                    (float)rotation.Y.ToDouble(),
                    (float)rotation.Z.ToDouble(),
                    (float)rotation.W.ToDouble());
            }
            set
            {
                if (!TryNormalize(value, out quaternion normalized))
                {
                    return;
                }

                if (!TryLogicalQuaternionFromNormalizedQuaternion(normalized, out LogicalQuaternion fixedRotation))
                {
                    return;
                }

                ExactRotation = fixedRotation;
            }
        }

        /// <summary>
        /// 符号とゼロを保持する論理ローカルXYZ Scaleです。
        /// 非有限値またはLogicalScalarの表現範囲外の値は無視します。
        /// </summary>
        /// <remarks>
        /// <b>これは正本(<see cref="ExactScale"/>)のdouble(53bit仮数)への損失ビューです。</b>
        /// 完全精度が必要な場合は<see cref="ExactLocalScale"/>を使ってください。
        /// </remarks>
        [Obsolete("Use ExactLocalScale instead. This double3 view loses precision beyond " +
            "the 53-bit double mantissa.")]
        public double3 LogicalLocalScale
        {
            get
            {
                LogicalVector3 scale = ExactScale;
                return new double3(scale.X.ToDouble(), scale.Y.ToDouble(), scale.Z.ToDouble());
            }
            set
            {
                if (!IsFinite(value) ||
                    !LogicalScalar.TryFromDouble(value.x, out LogicalScalar x) ||
                    !LogicalScalar.TryFromDouble(value.y, out LogicalScalar y) ||
                    !LogicalScalar.TryFromDouble(value.z, out LogicalScalar z))
                {
                    return;
                }

                ExactScale = new LogicalVector3(x, y, z);
            }
        }

        /// <summary>
        /// 論理値がどこかで書き換わるたびに進む世代番号です。
        /// </summary>
        /// <remarks>
        /// <c>ulong</c>です。<c>int</c>だと約21億回の変更で符号付きオーバーフローにより
        /// 巻き戻り、巻き戻った先の値をたまたま持っていたインスタンスの
        /// <see cref="m_WorldCoreCacheGeneration"/>が偽の一致を起こして、
        /// 全インスタンスが同時に古いワールド変換を有効として返しかねません（実機では未確認、
        /// コードレビューで発見）。<c>ulong</c>なら毎フレーム複数回更新しても実務上到達しません。
        /// </remarks>
        private static ulong s_LogicalGeneration;

        /// <summary>
        /// 論理値の変更を数える通し番号です。
        /// </summary>
        internal static ulong LogicalGeneration => s_LogicalGeneration;

        /// <summary>
        /// 階層（親子関係・コンポーネントの付け外し）が変わるたびに進む世代番号です。
        /// </summary>
        private static ulong s_HierarchyGeneration;

        // メモ化したワールド変換のうち、位置・回転・基底（Scaleは含まない）。
        // s_LogicalGeneration と一致する間だけ有効です。基底からScaleを取り出す
        // 厳密分解（TryDecomposeBasisExact、Gram-Schmidt）には一切依存しないため、
        // Scaleを必要としない読み取り（TryGetWorldLogicalAffine等、毎フレーム描画から
        // 呼ばれる経路を含む）はこちらだけで完結し、分解の成否に描画可否が左右されません。
        // ulongには「未計算」を表すセンチネル値が無いため、専用のboolフラグで持ちます
        // （0や特定の巨大値をセンチネルにすると、世代番号がちょうどその値になった
        // 瞬間に誤ヒットする恐れがあるため）。
        private bool m_HasWorldCoreCache;
        private ulong m_WorldCoreCacheGeneration;
        private bool m_WorldCoreCacheSucceeded;
        private LogicalPosition3 m_WorldCoreCachePosition;
        private LogicalQuaternion m_WorldCoreCacheRotation;
        private LogicalMatrix3x3 m_WorldCoreCacheBasis;

        // メモ化したワールドScale。呼び出し側が実際にScaleを要求したときだけ、
        // 上記の基底を厳密分解して求めます。祖先へは再帰しません
        // （祖先の寄与は上記の基底へ既に合成済みのため）。
        private bool m_HasWorldScaleCache;
        private ulong m_WorldScaleCacheGeneration;
        private bool m_WorldScaleCacheSucceeded;
        private LogicalVector3 m_WorldScaleCacheValue;

        // メモ化した論理親。s_HierarchyGeneration と一致する間だけ有効です。
        private bool m_HasParentCache;
        private ulong m_ParentCacheGeneration;
        private LogicalTransform m_CachedLogicalParent;

        /// <summary>
        /// 論理値の変更を全インスタンスのメモ化へ知らせます。
        /// </summary>
        private static void InvalidateLogicalCaches()
        {
            s_LogicalGeneration++;
        }

        /// <summary>
        /// 階層の変更を知らせます。論理値のメモ化も巻き添えで失効させます
        /// （親が変われば自分のワールド変換も変わるため）。
        /// </summary>
        private static void InvalidateHierarchyCaches()
        {
            s_HierarchyGeneration++;
            s_LogicalGeneration++;
        }

        /// <summary>
        /// <see cref="LogicalIntRaw.FromLimbArray"/>は長さ不一致を無言でゼロへ落とします
        /// （壊れたデータに対する安全側フォールバックとしては正しい挙動です）。しかしこの
        /// 呼び出し元まで無言のままだと、「移行し忘れた巨大な値が突然ゼロになった」という
        /// 事故に誰も気付けません。ここで長さだけ検査し、1インスタンスにつき1度だけ知らせます。
        /// </summary>
        private void WarnIfLimbLengthMismatch(string fieldName, ulong[] limbs)
        {
            if (m_LimbLengthWarningShown || limbs == null ||
                limbs.Length == LogicalPrecision.LimbCount)
            {
                return;
            }

            m_LimbLengthWarningShown = true;
            Debug.LogWarning(
                OmniL10n.Tr(
                    "[Omni] '{0}''s '{1}' has {2} limbs but the current configuration expects {3}. " +
                    "It was read as zero. This usually means MigrateLogicalPrecisionIfNeeded has not " +
                    "run yet, or the stamped bit width does not match the saved data.",
                    name, fieldName, limbs.Length, LogicalPrecision.LimbCount),
                this);
        }

        private LogicalPosition3 ExactPosition
        {
            get
            {
                WarnIfLimbLengthMismatch(nameof(m_ExactPositionX), m_ExactPositionX);
                WarnIfLimbLengthMismatch(nameof(m_ExactPositionY), m_ExactPositionY);
                WarnIfLimbLengthMismatch(nameof(m_ExactPositionZ), m_ExactPositionZ);
                return new LogicalPosition3(new LogicalVector3(
                    new LogicalScalar(LogicalIntRaw.FromLimbArray(m_ExactPositionX)),
                    new LogicalScalar(LogicalIntRaw.FromLimbArray(m_ExactPositionY)),
                    new LogicalScalar(LogicalIntRaw.FromLimbArray(m_ExactPositionZ))));
            }
            set
            {
                m_ExactPositionX = value.Value.X.Raw.ToLimbArray();
                m_ExactPositionY = value.Value.Y.Raw.ToLimbArray();
                m_ExactPositionZ = value.Value.Z.Raw.ToLimbArray();
                InvalidateLogicalCaches();
            }
        }

        private LogicalQuaternion ExactRotation
        {
            get
            {
                WarnIfLimbLengthMismatch(nameof(m_ExactRotationX), m_ExactRotationX);
                WarnIfLimbLengthMismatch(nameof(m_ExactRotationY), m_ExactRotationY);
                WarnIfLimbLengthMismatch(nameof(m_ExactRotationZ), m_ExactRotationZ);
                WarnIfLimbLengthMismatch(nameof(m_ExactRotationW), m_ExactRotationW);
                return new LogicalQuaternion(
                    new LogicalRotationScalar(LogicalIntRaw.FromLimbArray(m_ExactRotationX)),
                    new LogicalRotationScalar(LogicalIntRaw.FromLimbArray(m_ExactRotationY)),
                    new LogicalRotationScalar(LogicalIntRaw.FromLimbArray(m_ExactRotationZ)),
                    new LogicalRotationScalar(LogicalIntRaw.FromLimbArray(m_ExactRotationW)));
            }
            set
            {
                m_ExactRotationX = value.X.Raw.ToLimbArray();
                m_ExactRotationY = value.Y.Raw.ToLimbArray();
                m_ExactRotationZ = value.Z.Raw.ToLimbArray();
                m_ExactRotationW = value.W.Raw.ToLimbArray();
                InvalidateLogicalCaches();
            }
        }

        private LogicalVector3 ExactScale
        {
            get
            {
                WarnIfLimbLengthMismatch(nameof(m_ExactScaleX), m_ExactScaleX);
                WarnIfLimbLengthMismatch(nameof(m_ExactScaleY), m_ExactScaleY);
                WarnIfLimbLengthMismatch(nameof(m_ExactScaleZ), m_ExactScaleZ);
                return new LogicalVector3(
                    new LogicalScalar(LogicalIntRaw.FromLimbArray(m_ExactScaleX)),
                    new LogicalScalar(LogicalIntRaw.FromLimbArray(m_ExactScaleY)),
                    new LogicalScalar(LogicalIntRaw.FromLimbArray(m_ExactScaleZ)));
            }
            set
            {
                m_ExactScaleX = value.X.Raw.ToLimbArray();
                m_ExactScaleY = value.Y.Raw.ToLimbArray();
                m_ExactScaleZ = value.Z.Raw.ToLimbArray();
                InvalidateLogicalCaches();
            }
        }

        /// <summary>
        /// 論理ローカル位置を、doubleへ変換せず固定小数点のまま取得・設定します。
        /// <see cref="LogicalLocalPosition"/>(double3)はこのプロジェクト設定のフル精度
        /// （既定を超える構成では17桁を超え得ます）を経由できないため、Inspector等で
        /// フル精度の編集・表示が必要な場合はこちらを使います。
        /// </summary>
        public LogicalVector3 ExactLocalPosition
        {
            get => ExactPosition.Value;
            set => ExactPosition = new LogicalPosition3(value);
        }

        /// <summary>
        /// 論理ローカル回転を、doubleへ変換せず固定小数点のまま取得・設定します。
        /// 設定値は正規化して保持します。
        /// </summary>
        public LogicalQuaternion ExactLocalRotation
        {
            get => ExactRotation;
            set => ExactRotation = LogicalQuaternion.TryNormalize(value, out LogicalQuaternion normalized)
                ? normalized
                : LogicalQuaternion.Identity;
        }

        /// <summary>
        /// 符号付きXYZ Scaleを、doubleへ変換せず固定小数点のまま取得・設定します。
        /// </summary>
        public LogicalVector3 ExactLocalScale
        {
            get => ExactScale;
            set => ExactScale = value;
        }

        /// <summary>
        /// 論理親を考慮したワールド論理値を計算します。
        /// </summary>
        /// <remarks>
        /// <b>これはdouble3/quaternionへの損失ビューです。</b>
        /// 完全精度が必要な場合は<see cref="TryGetWorldLogicalExactTrs"/>を使ってください。
        /// </remarks>
        [Obsolete("Use TryGetWorldLogicalExactTrs instead. This double3/quaternion overload " +
            "loses precision (position to double's 53-bit mantissa, rotation to float32's 24-bit " +
            "mantissa).")]
        public bool TryGetWorldLogicalTrs(
            out double3 worldPosition,
            out quaternion worldRotation,
            out double3 worldScale)
        {
            worldPosition = double3.zero;
            worldRotation = quaternion.identity;
            worldScale = new double3(1.0);

            if (!TryGetWorldLogicalExactInternal(
                    0,
                    out LogicalPosition3 fixedPosition,
                    out LogicalQuaternion fixedRotation,
                    out LogicalVector3 fixedScale,
                    out LogicalMatrix3x3 _))
            {
                return false;
            }

            worldPosition = new double3(
                fixedPosition.Value.X.ToDouble(),
                fixedPosition.Value.Y.ToDouble(),
                fixedPosition.Value.Z.ToDouble());
            worldRotation = LogicalAffineMath.ToQuaternion(fixedRotation);
            worldScale = new double3(
                fixedScale.X.ToDouble(), fixedScale.Y.ToDouble(), fixedScale.Z.ToDouble());

            return IsFinite(worldPosition) && IsFinite(worldScale) &&
                math.all(math.isfinite(worldRotation.value));
        }

        /// <summary>
        /// 論理親を考慮したワールド論理値を、固定小数点のまま（doubleへ変換せず）取得します。
        /// カメラ相対差の計算を固定小数点精度のまま行うために使います。
        /// </summary>
        public bool TryGetWorldLogicalExact(
            out LogicalPosition3 worldPosition,
            out LogicalQuaternion worldRotation,
            out LogicalScalar worldScale)
        {
            worldScale = LogicalScalar.One;
            if (!TryGetWorldLogicalExactTrs(
                    out worldPosition, out worldRotation, out LogicalVector3 scale))
            {
                return false;
            }

            worldScale = MaxAbsolute(scale.X, MaxAbsolute(scale.Y, scale.Z));
            return true;
        }

        /// <summary>符号付きXYZ Scaleを含むワールド論理TRSを固定小数点のまま返します。</summary>
        public bool TryGetWorldLogicalExactTrs(
            out LogicalPosition3 worldPosition,
            out LogicalQuaternion worldRotation,
            out LogicalVector3 worldScale)
        {
            return TryGetWorldLogicalExactInternal(
                0, out worldPosition, out worldRotation,
                out worldScale, out LogicalMatrix3x3 _);
        }

        /// <summary>
        /// 論理親を含むワールド位置と、回転・非均一Scale・Shearを保持する基底を返します。
        /// </summary>
        public bool TryGetWorldLogicalAffine(
            out LogicalPosition3 worldPosition,
            out LogicalMatrix3x3 worldBasis)
        {
            return TryGetWorldLogicalCoreInternal(
                0, out worldPosition, out LogicalQuaternion _, out worldBasis);
        }

        /// <summary>
        /// ワールド論理値を、論理親を考慮してローカル論理値へ変換して設定します。
        /// </summary>
        /// <remarks>
        /// <b>入力のdouble3/quaternionの精度が上限になります。</b>
        /// 完全精度が必要な場合は<see cref="SetWorldLogicalExact"/>を使ってください。
        /// 本メソッドは内部で<see cref="SetWorldLogicalExact"/>へ委譲するだけの薄いラッパーです。
        /// </remarks>
        [Obsolete("Use SetWorldLogicalExact instead. This double3/quaternion overload caps " +
            "precision at the input's (position to double's 53-bit mantissa, rotation to " +
            "float32's 24-bit mantissa).")]
        public bool SetWorldLogical(
            double3 worldPosition,
            quaternion worldRotation,
            double3 worldScale)
        {
            if (!IsFinite(worldPosition) ||
                !IsFinite(worldScale) ||
                !TryNormalize(worldRotation, out quaternion worldRotationNormalized))
            {
                return false;
            }

            if (!LogicalScalar.TryFromDouble(worldPosition.x, out LogicalScalar wx) ||
                !LogicalScalar.TryFromDouble(worldPosition.y, out LogicalScalar wy) ||
                !LogicalScalar.TryFromDouble(worldPosition.z, out LogicalScalar wz) ||
                !LogicalScalar.TryFromDouble(worldScale.x, out LogicalScalar wsx) ||
                !LogicalScalar.TryFromDouble(worldScale.y, out LogicalScalar wsy) ||
                !LogicalScalar.TryFromDouble(worldScale.z, out LogicalScalar wsz) ||
                !TryLogicalQuaternionFromNormalizedQuaternion(worldRotationNormalized, out LogicalQuaternion worldRotationFixed))
            {
                return false;
            }

            var worldPositionFixed = new LogicalPosition3(new LogicalVector3(wx, wy, wz));
            var worldScaleFixed = new LogicalVector3(wsx, wsy, wsz);
            return SetWorldLogicalExact(
                worldPositionFixed, worldRotationFixed, worldScaleFixed);
        }

        /// <summary>
        /// ワールド論理TRSを固定小数点のまま設定します。
        /// 親のゼロScaleなどで逆変換できない場合は何も変更せず失敗します。
        /// </summary>
        public bool SetWorldLogicalExact(
            in LogicalPosition3 worldPositionFixed,
            in LogicalQuaternion worldRotation,
            in LogicalVector3 worldScaleFixed)
        {
            if (!LogicalQuaternion.TryNormalize(
                    worldRotation, out LogicalQuaternion worldRotationFixed))
            {
                return false;
            }

            if (!LogicalAffineMath.TryCreateBasis(
                    worldRotationFixed, worldScaleFixed, out LogicalMatrix3x3 worldBasis))
            {
                return false;
            }

            LogicalTransform parent = GetLogicalParent();
            if (parent == null)
            {
                ExactPosition = worldPositionFixed;
                ExactRotation = worldRotationFixed;
                ExactScale = worldScaleFixed;
                return true;
            }

            if (!parent.TryGetWorldLogicalCoreInternal(
                    0,
                    out LogicalPosition3 parentPosition,
                    out LogicalQuaternion parentRotation,
                    out LogicalMatrix3x3 parentBasis) ||
                !parentBasis.TryInverse(out LogicalMatrix3x3 inverseParentBasis))
            {
                return false;
            }

            if (!LogicalQuaternion.TryConjugate(parentRotation, out LogicalQuaternion inverseParentRotation) ||
                !LogicalVector3.TrySubtract(worldPositionFixed.Value, parentPosition.Value, out LogicalVector3 relative) ||
                !LogicalMatrix3x3.TryMultiplyVector(inverseParentBasis, relative, out LogicalVector3 localPositionVec) ||
                !LogicalQuaternion.TryMultiply(inverseParentRotation, worldRotationFixed, out LogicalQuaternion localRotationFixed) ||
                !LogicalMatrix3x3.TryMultiply(
                    inverseParentBasis, worldBasis, out LogicalMatrix3x3 localBasis) ||
                !LogicalAffineMath.TryDecomposeBasisExact(
                    localBasis, localRotationFixed, out localRotationFixed, out LogicalVector3 localScaleFixed))
            {
                return false;
            }

            ExactPosition = new LogicalPosition3(localPositionVec);
            ExactRotation = localRotationFixed;
            ExactScale = localScaleFixed;
            return true;
        }

        /// <summary>
        /// 固定小数点のワールド差分をローカル論理位置へ変換して加算します。
        /// 巨大な絶対位置をdoubleへ出さないため、Radialギズモの微小移動に使用します。
        /// </summary>
        public bool TranslateWorldLogicalExact(in LogicalVector3 worldDelta)
        {
            LogicalVector3 localDelta = worldDelta;
            LogicalTransform parent = GetLogicalParent();
            if (parent != null)
            {
                if (!parent.TryGetWorldLogicalAffine(
                        out LogicalPosition3 _, out LogicalMatrix3x3 parentBasis) ||
                    !parentBasis.TryInverse(out LogicalMatrix3x3 inverseParentBasis) ||
                    !LogicalMatrix3x3.TryMultiplyVector(
                        inverseParentBasis, worldDelta, out localDelta))
                {
                    return false;
                }
            }

            if (!LogicalVector3.TryAdd(
                    ExactPosition.Value, localDelta, out LogicalVector3 moved))
            {
                return false;
            }

            ExactPosition = new LogicalPosition3(moved);
            return true;
        }

        /// <summary>
        /// Unity Transformの現在のワールド姿勢を取り込み、
        /// 論理親を考慮してローカル論理値へ変換します。
        /// </summary>
        public bool CaptureFromTransform(Transform source)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            Vector3 position = source.localPosition;
            Vector3 scale = source.localScale;
            Quaternion rotation = source.localRotation;
            var localRotation = new quaternion(
                rotation.x,
                rotation.y,
                rotation.z,
                rotation.w);

            if (!LogicalScalar.TryFromDouble(position.x, out LogicalScalar px) ||
                !LogicalScalar.TryFromDouble(position.y, out LogicalScalar py) ||
                !LogicalScalar.TryFromDouble(position.z, out LogicalScalar pz) ||
                !LogicalScalar.TryFromDouble(scale.x, out LogicalScalar sx) ||
                !LogicalScalar.TryFromDouble(scale.y, out LogicalScalar sy) ||
                !LogicalScalar.TryFromDouble(scale.z, out LogicalScalar sz) ||
                !TryNormalize(localRotation, out quaternion normalized) ||
                !TryLogicalQuaternionFromNormalizedQuaternion(
                    normalized, out LogicalQuaternion exactRotation))
            {
                return false;
            }

            ExactPosition = new LogicalPosition3(new LogicalVector3(px, py, pz));
            ExactRotation = exactRotation;
            ExactScale = new LogicalVector3(sx, sy, sz);
            m_HasExactData = true;
            m_SerializedSchemaVersion = CurrentSchemaVersion;
            StampCurrentLogicalPrecision();
            return true;
        }

        /// <summary>
        /// ローカル論理姿勢（<see cref="LogicalLocalPosition"/>・<see cref="LogicalLocalScale"/>、
        /// Float Originの減算は行いません——ローカル値はそもそもOrigin非依存です）をUnity
        /// Transformへ書き出します。安全域（<see cref="LogicalPhysicalSafety.Limit"/>）を超える
        /// 対象は、Unityネイティブが破綻する限界（<see cref="WorldPoseNativeLimit"/>）までは
        /// 精度を落とした実値を、それを超える場合は有限な代理値（プレースホルダ）を書きます。
        /// このLogicalTransformの唯一の正当な書き手です
        /// （他に書き手がいないことをOnEnableのチェックとウォッチドッグで検査しています）。
        /// </summary>
        public void SyncUnityTransform()
        {
            SyncUnityTransform(checkInvariant: true);
        }

        /// <summary>
        /// <paramref name="checkInvariant"/>にfalseを渡すと、<see cref="CheckSingleWriterInvariant"/>を
        /// スキップします。Edit Modeでのドラッグをこの直前に<see cref="CaptureFromTransform"/>で
        /// 取り込んだ直後の呼び出しなど、差分があることを承知の上で意図的に同期する場合に使います。
        /// </summary>
        private void SyncUnityTransform(bool checkInvariant)
        {
            if(!TryGetUnityLocalPose(
                    clampToFinite: true,
                    out Vector3 localPosition,
                    out Quaternion localRotation,
                    out Vector3 localScale,
                    out bool _))
            {
                return;
            }

            double worldPoseMagnitude=ResolveWorldPoseMagnitude();
            bool requiresProxy=!IsWithinPhysicalSafety(localPosition)||
                !IsWithinPhysicalSafety(localScale)||
                worldPoseMagnitude>LogicalPhysicalSafety.Limit;
            m_PoseNeutralizedForFiniteProxy=requiresProxy;
            m_TransformIsPlaceholder=false;
            if(requiresProxy)
            {
                // 安全域(LogicalPhysicalSafety.Limit)を超えた対象は、ドラッグ取り込み(Update)や
                // ギズモ操作からは引き続き保護します（Transformは論理姿勢の正本ではないため）。
                // ただしUnityネイティブが実際に破綻する限界(WorldPoseNativeLimit)までは、
                // 固定小数点の論理姿勢は変更せず、Unityネイティブへ渡すTransformだけへ
                // 精度を落とした実値を書き、標準Scene Viewでもおよそ正しい位置に描けるようにします。
                // それを超える場合だけ、実際の中心・回転・ScaleがMPBからGPUへ渡ることを前提に、
                // 有限な代理値（プレースホルダ）へ固定します。
                if(worldPoseMagnitude>WorldPoseNativeLimit)
                {
                    localPosition=Vector3.zero;
                    localScale=Vector3.one;
                    m_TransformIsPlaceholder=true;
                }

                RadialGlobalRenderSystem.MarkDirty();
            }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (checkInvariant)
            {
                CheckSingleWriterInvariant();
            }
#endif

            // 値が既に一致していれば書きません。Transformはネイティブオブジェクトなので、
            // 同じ値を書いてもシーンがdirtyになります。OnValidateとOnEnableはUndo/Redoの直後にも
            // 呼ばれるため、無条件に書くとUndoがせっかく戻した未保存フラグを立て直してしまいます。
            if (transform.localPosition != localPosition ||
                transform.localRotation != localRotation ||
                transform.localScale != localScale)
            {
                transform.SetLocalPositionAndRotation(localPosition, localRotation);
                transform.localScale = localScale;
            }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // 書き込みを省いた場合も必ず記録します。m_LastWritten*は非シリアライズのためUndoでは
            // 巻き戻らず、古いままだとUpdate()の監視が「Sceneビューでドラッグされた」と誤認して
            // CaptureFromTransformを呼び、固定小数点の論理値をfloat精度へ落としてしまいます。
            RecordWrittenPose();
#endif
        }

        /// <summary>
        /// 直近の<see cref="SyncUnityTransform()"/>が、安全域(<see cref="LogicalPhysicalSafety.Limit"/>)を
        /// 超えたためUnity Transformを論理姿勢の正本として扱えない状態にした場合にtrueです。
        /// <para>
        /// この状態では Unity Transform の値は精度を落とした写しか、表現不能なプレースホルダの
        /// いずれかであり、どちらの場合も論理姿勢の正本ではありません。位置しきい値の判定や
        /// ギズモのロック可否は、Transform の値ではなくこのプロパティで判断してください
        /// （プレースホルダの場合は <c>position=0</c> なので、値で見ると「安全域内」に
        /// 見えてしまいます）。実際にプレースホルダが書かれたかどうかは
        /// <see cref="IsUnityTransformPlaceholder"/>で区別してください。
        /// </para>
        /// </summary>
        public bool IsPoseNeutralizedForFiniteProxy => m_PoseNeutralizedForFiniteProxy;

        /// <summary>
        /// 直近の<see cref="SyncUnityTransform()"/>が、world姿勢が<see cref="WorldPoseNativeLimit"/>を
        /// 超えて表現不能だったため、Unity Transformへ中立値
        /// （<c>localPosition=0</c> / <c>localScale=1</c>）のプレースホルダを書き込んだ状態ならtrueです。
        /// <para>
        /// <see cref="IsPoseNeutralizedForFiniteProxy"/>がtrueでもこちらがfalseの場合、
        /// Transformには安全域(<see cref="LogicalPhysicalSafety.Limit"/>)は超えているものの
        /// <see cref="WorldPoseNativeLimit"/>には収まる、精度を落とした実値が入っています。
        /// </para>
        /// </summary>
        public bool IsUnityTransformPlaceholder => m_TransformIsPlaceholder;

        private static bool IsWithinPhysicalSafety(Vector3 value)
        {
            float limit=LogicalPhysicalSafety.Limit;
            return float.IsFinite(value.x)&&float.IsFinite(value.y)&&float.IsFinite(value.z)&&
                Mathf.Abs(value.x)<=limit&&Mathf.Abs(value.y)<=limit&&Mathf.Abs(value.z)<=limit;
        }

        // Unity ネイティブがworldAABBの構築で実際に破綻する限界(≈1.8e19)より十分手前の値です。
        // RadialGlobalRenderSystem.MaxSafeSortComponent・RadialObserverCulling.MaxCullingExtent・
        // LogicalRenderProxyRegistry.MaxCullingBoundsCenterMagnitudeが同じ理由から
        // 同じ1e18を採用しているのに揃えます。カメラ至近の対象に対する描画精度の指標(1e6)は
        // ネイティブの限界ではないため、ここでは使いません。
        private const double WorldPoseNativeLimit=1.0e18;

        /// <summary>
        /// 親階層を含む論理ワールド姿勢の最大成分（位置とbasis各列の絶対値の最大）を返します。
        /// 姿勢が解決できない場合は<see cref="double.PositiveInfinity"/>を返します。
        /// </summary>
        /// <remarks>
        /// Unityは描画前にworldAABBを組み立てるため、局所値だけが小さくてもこの値が大きい対象は
        /// Materialの対応判定より前にInvalid worldAABBを出し得ます。<see cref="SyncUnityTransform()"/>
        /// はこの値を2つの独立したしきい値（<see cref="LogicalPhysicalSafety.Limit"/>と
        /// <see cref="WorldPoseNativeLimit"/>）と比較して使うため、解決は1回だけ行います。
        /// </remarks>
        private double ResolveWorldPoseMagnitude()
        {
            if(!LogicalRenderPose.TryResolve(this.transform,out LogicalRenderPose pose)||
                !pose.TryGetWorldPosition(out double3 position)||
                !LogicalRenderPose.IsFinite(pose.Basis))
            {
                return double.PositiveInfinity;
            }

            double magnitude=math.cmax(math.abs(position));
            magnitude=math.max(magnitude,math.cmax(math.abs(pose.Basis.c0)));
            magnitude=math.max(magnitude,math.cmax(math.abs(pose.Basis.c1)));
            magnitude=math.max(magnitude,math.cmax(math.abs(pose.Basis.c2)));
            return magnitude;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>
        /// 前回<see cref="SyncUnityTransform"/>が書いた姿勢と現在のTransformを比較します。
        /// 誰も割り込んでいなければ一致するはずなので、差があれば定義上他の書き手が存在します。
        /// </summary>
        private void CheckSingleWriterInvariant()
        {
            if (!m_HasLastWrittenPose || m_OtherWriterWarningShown)
            {
                return;
            }

            if (transform.localPosition != m_LastWrittenPosition ||
                transform.localRotation != m_LastWrittenRotation ||
                transform.localScale != m_LastWrittenScale)
            {
                m_OtherWriterWarningShown = true;
                Debug.LogError(
                    OmniL10n.Tr(
                        "[Omni] '{0}''s Transform was modified through a path other than {1}. " +
                        "LogicalTransform must be the sole writer of the Transform. Check for " +
                        "co-existing Cinemachine, physics, or other scripts.",
                        name, nameof(SyncUnityTransform)),
                    this);
            }
        }

        /// <remarks>
        /// 必ず<b>ローカル</b>で記録します。<see cref="SyncUnityTransform()"/>が書くのがローカル
        /// だからです。以前はposition/rotationをワールドで記録していたため、祖先が動いただけで
        /// 「他の書き手がいる」「Scene Viewでドラッグされた」と誤検出し、
        /// <see cref="CaptureFromTransform"/>が論理姿勢を上書きしていました。
        /// </remarks>
        private void RecordWrittenPose()
        {
            m_HasLastWrittenPose = true;
            m_LastWrittenPosition = transform.localPosition;
            m_LastWrittenRotation = transform.localRotation;
            m_LastWrittenScale = transform.localScale;
        }
#endif

        private bool TryGetUnityLocalPose(
            bool clampToFinite,
            out Vector3 position,
            out Quaternion rotation,
            out Vector3 scale,
            out bool wasClamped)
        {
            // 正本(ExactLocal*)からこのメソッド内だけでUnity境界(float)へ narrow します。
            // LogicalLocalPosition等のdouble/float版プロパティは経由しません。
            LogicalVector3 logicalPosition = ExactLocalPosition;
            LogicalVector3 logicalScale = ExactLocalScale;
            position = Vector3.zero;
            rotation = Quaternion.identity;
            scale = Vector3.one;
            wasClamped = false;

            if (!TryConvertToFloat(logicalPosition.X.ToDouble(), clampToFinite, ref wasClamped, out float px) ||
                !TryConvertToFloat(logicalPosition.Y.ToDouble(), clampToFinite, ref wasClamped, out float py) ||
                !TryConvertToFloat(logicalPosition.Z.ToDouble(), clampToFinite, ref wasClamped, out float pz) ||
                !TryConvertToFloat(logicalScale.X.ToDouble(), clampToFinite, ref wasClamped, out float sx) ||
                !TryConvertToFloat(logicalScale.Y.ToDouble(), clampToFinite, ref wasClamped, out float sy) ||
                !TryConvertToFloat(logicalScale.Z.ToDouble(), clampToFinite, ref wasClamped, out float sz))
            {
                return false;
            }

            position = new Vector3(px, py, pz);
            scale = new Vector3(sx, sy, sz);

            LogicalQuaternion logicalRotation = ExactLocalRotation;
            var rotationValue = new double4(
                logicalRotation.X.ToDouble(),
                logicalRotation.Y.ToDouble(),
                logicalRotation.Z.ToDouble(),
                logicalRotation.W.ToDouble());
            rotation = IsFinite(rotationValue)
                ? new Quaternion(
                    (float)rotationValue.x,
                    (float)rotationValue.y,
                    (float)rotationValue.z,
                    (float)rotationValue.w)
                : Quaternion.identity;
            return IsFinite(position) && IsFinite(scale);
        }

        /// <summary>
        /// このLogicalTransformが仕様上禁止されたUnity Hierarchy配置
        /// （LogicalTransform → 通常Transform → LogicalTransformの再開）にあるかどうかを判定します。
        /// </summary>
        public bool IsInForbiddenHierarchyPlacement()
        {
            return !LogicalTransformHierarchy.IsValid(this, out _);
        }

        /// <summary>
        /// 現在の論理ローカルTRSを有限なUnity Transformへlossy Bakeします。
        /// float範囲外なら何も変更せず失敗します。
        /// </summary>
        public bool TryBakeToUnityTransformLossy(out LogicalDetachResult result)
        {
            if (!TryGetUnityLocalPose(
                    clampToFinite: false,
                    out Vector3 localPosition,
                    out Quaternion localRotation,
                    out Vector3 localScale,
                    out bool _))
            {
                result = new LogicalDetachResult(
                    LogicalDetachStatus.FloatRangeExceeded, string.Empty);
                return false;
            }

            transform.SetLocalPositionAndRotation(localPosition, localRotation);
            transform.localScale = localScale;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            RecordWrittenPose();
#endif
            result = new LogicalDetachResult(LogicalDetachStatus.Success, string.Empty);
            return true;
        }

        /// <summary>
        /// LogicalTransformを通常Unity TransformへBakeしてから削除します。
        /// 直接のLogical子は1段上へ昇格し、現在のワールド論理姿勢を維持します。
        /// </summary>
        public bool TryDetach(out LogicalDetachResult result)
        {
            if (this == null)
            {
                result = new LogicalDetachResult(
                    LogicalDetachStatus.AlreadyDetached, string.Empty);
                return false;
            }

            if (IsInForbiddenHierarchyPlacement())
            {
                result = new LogicalDetachResult(
                    LogicalDetachStatus.InvalidHierarchy, string.Empty);
                return false;
            }

            if (!TryCaptureDirectLogicalChildren(out DirectChildSnapshot[] children))
            {
                result = new LogicalDetachResult(
                    LogicalDetachStatus.ConversionFailed, string.Empty);
                return false;
            }

            Vector3 previousLocalPosition = transform.localPosition;
            Quaternion previousLocalRotation = transform.localRotation;
            Vector3 previousLocalScale = transform.localScale;
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                UnityEditor.Undo.RecordObject(transform, "Detach Logical Transform");
            }
#endif
            if (!TryBakeToUnityTransformLossy(out result))
            {
                return false;
            }

            if (!TryPromoteDirectLogicalChildren(children))
            {
                transform.SetLocalPositionAndRotation(previousLocalPosition, previousLocalRotation);
                transform.localScale = previousLocalScale;
                result = new LogicalDetachResult(
                    LogicalDetachStatus.SingularParent, string.Empty);
                return false;
            }

            m_DetachPrepared = true;
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                UnityEditor.Undo.DestroyObjectImmediate(this);
            }
            else
            {
                Destroy(this);
            }
#else
            Destroy(this);
#endif
            result = new LogicalDetachResult(LogicalDetachStatus.Success, string.Empty);
            return true;
        }

        private readonly struct DirectChildSnapshot
        {
            internal readonly LogicalTransform Child;
            internal readonly LogicalPosition3 Position;
            internal readonly LogicalQuaternion Rotation;
            internal readonly LogicalVector3 Scale;
            internal readonly LogicalVector3 LocalPosition;
            internal readonly LogicalQuaternion LocalRotation;
            internal readonly LogicalVector3 LocalScale;

            internal DirectChildSnapshot(
                LogicalTransform child,
                in LogicalPosition3 position,
                in LogicalQuaternion rotation,
                in LogicalVector3 scale)
            {
                Child = child;
                Position = position;
                Rotation = rotation;
                Scale = scale;
                LocalPosition = child.ExactLocalPosition;
                LocalRotation = child.ExactLocalRotation;
                LocalScale = child.ExactLocalScale;
            }
        }

        private bool TryCaptureDirectLogicalChildren(out DirectChildSnapshot[] snapshots)
        {
            var children = new System.Collections.Generic.List<DirectChildSnapshot>();
            foreach (Transform childTransform in transform)
            {
                if (!childTransform.TryGetComponent(out LogicalTransform child))
                {
                    continue;
                }

                if (!child.TryGetWorldLogicalExactTrs(
                        out LogicalPosition3 position,
                        out LogicalQuaternion rotation,
                        out LogicalVector3 scale))
                {
                    snapshots = Array.Empty<DirectChildSnapshot>();
                    return false;
                }

                children.Add(new DirectChildSnapshot(child, position, rotation, scale));
            }

            snapshots = children.ToArray();
            return true;
        }

        private bool TryPromoteDirectLogicalChildren(DirectChildSnapshot[] snapshots)
        {
            Transform newParent = transform.parent;
            var promoted = new System.Collections.Generic.List<DirectChildSnapshot>();
            for (int i = 0; i < snapshots.Length; i++)
            {
                DirectChildSnapshot snapshot = snapshots[i];
                if (snapshot.Child == null)
                {
                    continue;
                }

#if UNITY_EDITOR
                if (!Application.isPlaying)
                {
                    UnityEditor.Undo.SetTransformParent(
                        snapshot.Child.transform, newParent, "Detach Logical Transform");
                    UnityEditor.Undo.RecordObject(snapshot.Child, "Detach Logical Transform");
                }
                else
#endif
                {
                    snapshot.Child.transform.SetParent(newParent, false);
                }
                NotifyCollectionsChanged();
                if (!snapshot.Child.SetWorldLogicalExact(
                        snapshot.Position, snapshot.Rotation, snapshot.Scale))
                {
                    RollbackPromotedChildren(promoted);
                    RollbackPromotedChild(snapshot);
                    return false;
                }

                snapshot.Child.SyncUnityTransform();
                promoted.Add(snapshot);
            }

            return true;
        }

        private void RollbackPromotedChildren(
            System.Collections.Generic.List<DirectChildSnapshot> promoted)
        {
            for (int i = promoted.Count - 1; i >= 0; i--)
            {
                RollbackPromotedChild(promoted[i]);
            }
        }

        private void RollbackPromotedChild(in DirectChildSnapshot snapshot)
        {
            if (snapshot.Child == null)
            {
                return;
            }

            snapshot.Child.transform.SetParent(transform, false);
            snapshot.Child.ExactLocalPosition = snapshot.LocalPosition;
            snapshot.Child.ExactLocalRotation = snapshot.LocalRotation;
            snapshot.Child.ExactLocalScale = snapshot.LocalScale;
            snapshot.Child.SyncUnityTransform();
            NotifyCollectionsChanged();
        }

        private void InitializeFromTransform()
        {
            ExactPosition = LogicalPosition3.Zero;
            ExactRotation = LogicalQuaternion.Identity;
            ExactScale = LogicalVector3.One;
            m_HasExactData = true;
            m_SerializedSchemaVersion = CurrentSchemaVersion;
            StampCurrentLogicalPrecision();
            CaptureFromTransform(transform);
        }

        /// <inheritdoc/>
        public void OnBeforeSerialize()
        {
        }

        /// <inheritdoc/>
        public void OnAfterDeserialize()
        {
            m_WasDeserialized = true;
        }

        private void OnEnable()
        {
            if (!m_WasDeserialized && !m_HasExactData)
            {
                InitializeFromTransform();
            }
            else
            {
                MigrateLegacyFieldsIfNeeded();

                // ビット幅の移行(MigrateLogicalPrecisionIfNeeded)を、スキーマの移行
                // (MigrateScaleSchemaIfNeeded)より先に行います。逆順だと、後者が
                // 現在のビット幅で書いたm_ExactScaleX/Y/Zを、前者が「まだ旧ビット幅のはず」と
                // 誤認して変換を試み、長さ不一致で失敗し、位置・回転を含む移行全体が
                // 無言で中止されます（実機では未確認、コードレビューで発見）。
                MigrateLogicalPrecisionIfNeeded();
                MigrateScaleSchemaIfNeeded();
            }

            NotifyCollectionsChanged();
            WarnIfConflictingWriterPresent();

            // リベースは次に発火するまでUnity Transformを更新しません。
            // 無効だった間に論理値やOriginが変わっていた場合に備え、有効化時点で一度同期します（D6）。
            // Undo/Redoやプレハブ適用等、setterを経由せず論理値が直接書き換わった直後の再同期
            // でもあるため、既存Transformとの不一致は想定内としてCheckSingleWriterInvariantの
            // 対象外にします（不一致自体はUndo等が原因であり、他の書き手の存在を意味しません）。
            SyncUnityTransform(checkInvariant: false);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntimeLifetime()
        {
            s_ApplicationQuitting = false;
            s_PendingDirectRemovals.Clear();
            s_DirectRemovalDispatcher = null;
            Application.quitting -= MarkApplicationQuitting;
            Application.quitting += MarkApplicationQuitting;
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void ResetEditorLifetime()
        {
            s_ApplicationQuitting = false;
            UnityEditor.EditorApplication.quitting -= MarkApplicationQuitting;
            UnityEditor.EditorApplication.quitting += MarkApplicationQuitting;
        }
#endif

        private static void MarkApplicationQuitting()
        {
            s_ApplicationQuitting = true;
        }

        // Cinemachine側でTransformを独自に書き換えることが判明している具象コンポーネント名。
        // CinemachineBrain: ブレンド結果を自身のTransform（実カメラ）へ書く。
        // CinemachineCamera: vcam自身もFollow/LookAtに基づき自身のTransformを書く。
        private static readonly string[] s_ConflictingCinemachineComponentNames =
        {
            "CinemachineBrain",
            "CinemachineCamera",
        };

        /// <summary>
        /// 同じGameObjectに、Transformを独自に書き換える既知のコンポーネント
        /// （CinemachineBrain/vcam・CharacterController・非kinematic Rigidbody）が
        /// 同居していないかを確認します。「1つのTransformには書き手が1人だけ」という
        /// 不変条件が壊れる代表的な構成を、症状が出る前に検出するためのものです。
        /// </summary>
        private void WarnIfConflictingWriterPresent()
        {
            // 型参照ではなく文字列で調べています。このアセンブリ(Radial.Runtime)は
            // Cinemachineに依存させない設計方針のためです。
            foreach (string componentName in s_ConflictingCinemachineComponentNames)
            {
                if (GetComponent(componentName) != null)
                {
                    Debug.LogError(
                        OmniL10n.Tr(
                            "[Omni] '{0}' has both LogicalTransform and {1}. Both try to become the " +
                            "writer of the Transform, so they conflict. Attach only FloatOriginFocus to " +
                            "the actual camera, and do not attach LogicalTransform.",
                            name, componentName),
                        this);
                }
            }

            if (TryGetComponent<CharacterController>(out _))
            {
                Debug.LogError(
                    OmniL10n.Tr(
                        "[Omni] '{0}' has both LogicalTransform and CharacterController. Both try to " +
                        "become the writer of the Transform, so they conflict.", name),
                    this);
            }

            if (TryGetComponent(out Rigidbody rigidbody) && !rigidbody.isKinematic)
            {
                Debug.LogError(
                    OmniL10n.Tr(
                        "[Omni] '{0}' has both LogicalTransform and a non-kinematic Rigidbody. Both the " +
                        "physics engine and LogicalTransform try to become the writer of the Transform, " +
                        "so they conflict.", name),
                    this);
            }
        }

        private void OnDisable()
        {
            // 無効化されると再導出の起点が変わります（起点が無効なら
            // LogicalFloatOriginRebaseSystem は配下へ降りて代わりの起点を探します）。
            NotifyCollectionsChanged();
        }

        private void OnTransformParentChanged()
        {
            // 親が変わると論理ルートかどうかが変わります。ビルドでは
            // EditorApplication.hierarchyChanged が存在しないため、これが唯一の通知経路です。
            NotifyCollectionsChanged();

            // ドラッグ等での親子付け替え直後に禁止配置を即座に検知させる。GetLogicalParent()は
            // 内部でResolveLogicalParent()を呼び、無効な階層ならWarnInvalidHierarchyOnce()経由で
            // Debug.LogErrorする（既存の検証・警告経路をこのタイミングで能動的にトリガーするだけ）。
            GetLogicalParent();
        }

        /// <summary>
        /// この <see cref="LogicalTransform"/> を収集しているシステムへ、一覧の作り直しを促します。
        /// </summary>
        private static void NotifyCollectionsChanged()
        {
            // 有効・無効・親替えはいずれも論理親の解決結果を変えうるので、
            // 階層キャッシュもここで失効させます。
            InvalidateHierarchyCaches();

            LogicalFloatOriginRebaseSystem.MarkDirty();
        }

        private void OnValidate()
        {
            // Inspector 編集・Undo/Redo・プレハブ適用は limb 配列を setter を通さず
            // 直接書き換えます。ここで失効させないと、メモ化が巻き戻る前の値を返し続け
            // 「Undo したのに描画が戻らない」という無言の不具合になります。
            InvalidateLogicalCaches();

            MigrateLegacyFieldsIfNeeded();
            // 順序の理由はOnEnable側の同じ並びのコメントを参照。
            MigrateLogicalPrecisionIfNeeded();
            MigrateScaleSchemaIfNeeded();
            SanitizeSerializedValues();

            if (IsInForbiddenHierarchyPlacement())
            {
                Debug.LogWarning(
                    OmniL10n.Tr(
                        "[Omni]: '{0}' is in a forbidden Hierarchy placement " +
                        "(LogicalTransform → normal Transform → LogicalTransform resumed). " +
                        "Do not resume LogicalTransform across a normal Transform.", name),
                    this);
            }

            // Inspectorでの論理値編集をSceneビューへ即座に反映します（D6）。
            // 通常はリベース時にしか同期しないため、これが無いと編集結果が見た目に出ません。
            // OnValidateはInspector編集・Undo/Redo・プレハブ適用等、setterを経由せず論理値が
            // 直接書き換わった直後にも呼ばれるため、既存Transformとの不一致は想定内として
            // CheckSingleWriterInvariantの対象外にします（このコメント冒頭の通り）。
            SyncUnityTransform(checkInvariant: false);
        }

        private void OnDestroy()
        {
            HandleDirectRemovalFallback();
        }

        private void HandleDirectRemovalFallback()
        {
            if (m_DetachPrepared || s_ApplicationQuitting || gameObject == null)
            {
                return;
            }

            if (!TryGetUnityLocalPose(
                    clampToFinite: true,
                    out Vector3 localPosition,
                    out Quaternion localRotation,
                    out Vector3 localScale,
                    out bool wasClamped))
            {
                return;
            }

            var pending = new PendingDirectRemoval(
                gameObject,
                localPosition,
                localRotation,
                localScale,
                wasClamped,
                name);
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                // OnDestroy中は「コンポーネントだけ削除」と「GameObjectごと破棄」を区別できません。
                // 次のEditor更新まで待ち、所有GameObjectが生存している場合だけBakeします。
                UnityEditor.EditorApplication.delayCall += () =>
                    ApplyPendingDirectRemoval(in pending);
                return;
            }
#endif
            EnqueueRuntimeDirectRemoval(in pending);
        }

        private static void EnqueueRuntimeDirectRemoval(in PendingDirectRemoval pending)
        {
            s_PendingDirectRemovals.Add(pending);
            if (s_DirectRemovalDispatcher != null)
            {
                return;
            }

            var dispatcherObject = new GameObject("Omni LogicalTransform Detach Fallback")
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            DontDestroyOnLoad(dispatcherObject);
            s_DirectRemovalDispatcher =
                dispatcherObject.AddComponent<DirectRemovalFallbackDispatcher>();
        }

        private static void DrainPendingDirectRemovals()
        {
            if (s_PendingDirectRemovals.Count == 0)
            {
                return;
            }

            PendingDirectRemoval[] pending = s_PendingDirectRemovals.ToArray();
            s_PendingDirectRemovals.Clear();
            for (int i = 0; i < pending.Length; i++)
            {
                ApplyPendingDirectRemoval(in pending[i]);
            }
        }

        private static void ApplyPendingDirectRemoval(in PendingDirectRemoval pending)
        {
            // GameObjectごと破棄された場合、Unityのnull判定がtrueになるので何もしません。
            // Undo等でLogicalTransformが既に復元された場合も、その正本を上書きしません。
            if (pending.Owner == null ||
                pending.Owner.TryGetComponent<LogicalTransform>(out _))
            {
                return;
            }

            Transform ownerTransform = pending.Owner.transform;
            ownerTransform.SetLocalPositionAndRotation(
                pending.LocalPosition, pending.LocalRotation);
            ownerTransform.localScale = pending.LocalScale;

            if (pending.WasClamped)
            {
                Debug.LogError(
                    OmniL10n.Tr(
                        "[Omni] '{0}''s {1} was removed without going through the official Detach API, " +
                        "and the logical value was outside float range, so the Transform was clamped to " +
                        "a finite ±float.MaxValue.", pending.ObjectName, nameof(LogicalTransform)),
                    pending.Owner);
            }
        }

        private sealed class DirectRemovalFallbackDispatcher : MonoBehaviour
        {
            private void LateUpdate()
            {
                DrainPendingDirectRemovals();
            }
        }

        private void Reset()
        {
            ExactPosition = LogicalPosition3.Zero;
            ExactRotation = LogicalQuaternion.Identity;
            ExactScale = LogicalVector3.One;
            m_ExactUniformScale = LogicalScalar.One.Raw.ToLimbArray();
            m_HasExactData = true;
            m_SerializedSchemaVersion = CurrentSchemaVersion;
            StampCurrentLogicalPrecision();

            // レガシー旧フィールドも一貫した既定値にしておく
            // （m_HasExactData=trueのため移行ロジックからは参照されない）。
            m_LogicalLocalPositionX = 0.0;
            m_LogicalLocalPositionY = 0.0;
            m_LogicalLocalPositionZ = 0.0;
            StoreLegacyRotation(quaternion.identity);
            m_UniformScale = 1.0;

            // Transformの現在値を論理値の初期値としてコピーする
            CaptureFromTransform(transform);

#if UNITY_EDITOR
            // 子オブジェクトにアタッチされた場合、ルートまでの親に
            // LogicalTransformが必要かチェックする。
            if (HasAncestorWithoutLogicalTransform(transform))
            {
                // batch modeではDisplayDialogが常にfalse（＝キャンセル）を返すため、
                // ここで問い合わせると利用者が付けたコンポーネントが無言で自己破棄される。
                if (Application.isBatchMode)
                {
                    return;
                }

                // 子のAddComponentが作ったUndoグループを記録。
                int baseGroup = UnityEditor.Undo.GetCurrentGroup();

                bool attach = UnityEditor.EditorUtility.DisplayDialog(
                    "LogicalTransform",
                    OmniL10n.Tr(
                        "The parent object has no LogicalTransform.\n" +
                        "Attach LogicalTransform up to the root?"),
                    OmniL10n.Tr("OK (Add)"),
                    OmniL10n.Tr("Cancel"));
                if (attach)
                {
                    AttachLogicalTransformToAncestors(transform);

                    // 子のAddComponent + 全親のAddComponentを1 Undoに統合
                    UnityEditor.Undo.CollapseUndoOperations(baseGroup);
                }
                else
                {
                    DestroyImmediate(this);
                    return;
                }
            }
#endif
        }

        /// <summary>
        /// <paramref name="start"/> の祖先に <see cref="LogicalTransform"/> を持たないものが
        /// あるかどうかを判定します。
        /// </summary>
        internal static bool HasAncestorWithoutLogicalTransform(Transform start)
        {
            for (Transform t = start != null ? start.parent : null; t != null; t = t.parent)
            {
                if (!t.TryGetComponent<LogicalTransform>(out _))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// <paramref name="start"/> の祖先のうち <see cref="LogicalTransform"/> を持たないものすべてに
        /// ルートまで付与します。
        /// </summary>
        internal static void AttachLogicalTransformToAncestors(Transform start)
        {
            if (start == null)
            {
                return;
            }

            var missingParents = new System.Collections.Generic.List<Transform>();
            for (Transform t = start.parent; t != null; t = t.parent)
            {
                if (!t.TryGetComponent<LogicalTransform>(out _))
                {
                    missingParents.Add(t);
                }
            }

            // ルートから順に追加する。子から追加すると各親のResetが
            // さらにダイアログを連鎖させるため、この順序は変えないこと。
            missingParents.Reverse();
            foreach (Transform t in missingParents)
            {
                if (t != null && !t.TryGetComponent<LogicalTransform>(out _))
                {
                    t.gameObject.AddComponent<LogicalTransform>();
                }
            }
        }

        /// <summary>
        /// レガシー（Phase 0以前）のdouble/floatフィールドから固定小数点表現へ一度だけ移行します。
        /// </summary>
        private void MigrateLegacyFieldsIfNeeded()
        {
            if (m_HasExactData)
            {
                return;
            }

            double posX = IsFinite(m_LogicalLocalPositionX) ? m_LogicalLocalPositionX : 0.0;
            double posY = IsFinite(m_LogicalLocalPositionY) ? m_LogicalLocalPositionY : 0.0;
            double posZ = IsFinite(m_LogicalLocalPositionZ) ? m_LogicalLocalPositionZ : 0.0;

            LogicalScalar x = LogicalScalar.TryFromDouble(posX, out LogicalScalar fx) ? fx : LogicalScalar.Zero;
            LogicalScalar y = LogicalScalar.TryFromDouble(posY, out LogicalScalar fy) ? fy : LogicalScalar.Zero;
            LogicalScalar z = LogicalScalar.TryFromDouble(posZ, out LogicalScalar fz) ? fz : LogicalScalar.Zero;
            ExactPosition = new LogicalPosition3(new LogicalVector3(x, y, z));

            var legacyRotation = new quaternion(
                m_LogicalLocalRotationX, m_LogicalLocalRotationY, m_LogicalLocalRotationZ, m_LogicalLocalRotationW);
            ExactRotation = TryNormalize(legacyRotation, out quaternion normalizedLegacyRotation) &&
                             TryLogicalQuaternionFromNormalizedQuaternion(normalizedLegacyRotation, out LogicalQuaternion migratedRotation)
                ? migratedRotation
                : LogicalQuaternion.Identity;

            double scale = IsFinite(m_UniformScale) && m_UniformScale > 0.0 ? m_UniformScale : 1.0;
            LogicalScalar migratedScale =
                LogicalScalar.TryFromDouble(scale, out LogicalScalar fScale) &&
                !fScale.IsZero && !fScale.IsNegative
                    ? fScale
                    : LogicalScalar.One;
            ExactScale = new LogicalVector3(migratedScale, migratedScale, migratedScale);
            m_ExactUniformScale = migratedScale.Raw.ToLimbArray();

            m_HasExactData = true;
            m_SerializedSchemaVersion = CurrentSchemaVersion;

            // 旧double値から作り直した値は必ず現在の構成なので、刻印も現在に揃える。
            StampCurrentLogicalPrecision();
        }

        /// <summary>旧Uniform Scaleを符号付きXYZ Scaleへ一度だけ複製します。</summary>
        private void MigrateScaleSchemaIfNeeded()
        {
            if (m_SerializedSchemaVersion >= CurrentSchemaVersion)
            {
                return;
            }

            LogicalScalar uniform =
                m_ExactUniformScale != null &&
                m_ExactUniformScale.Length == LogicalPrecision.LimbCount
                    ? new LogicalScalar(LogicalIntRaw.FromLimbArray(m_ExactUniformScale))
                    : LogicalScalar.One;
            if (uniform.IsZero && IsFinite(m_UniformScale) && m_UniformScale > 0.0 &&
                LogicalScalar.TryFromDouble(m_UniformScale, out LogicalScalar legacyUniform))
            {
                uniform = legacyUniform;
            }

            ExactScale = new LogicalVector3(uniform, uniform, uniform);
            m_SerializedSchemaVersion = CurrentSchemaVersion;
        }

        /// <summary>
        /// 保存時のビット構成が現在の <see cref="LogicalPrecision"/> と違う場合、
        /// 数値として等価な新しいビット列へ読み替えます。
        /// </summary>
        private void MigrateLogicalPrecisionIfNeeded()
        {
            if (m_SerializedTotalBits == LogicalPrecision.TotalBits &&
                m_SerializedFractionalBits == LogicalPrecision.FractionalBits)
            {
                return;
            }

            if (!LogicalPrecisionMigration.IsValidWidth(m_SerializedTotalBits))
            {
                Debug.LogError(
                    OmniL10n.Tr(
                        "[Omni] '{0}''s saved bit width {1} is invalid. Since the coordinates cannot be " +
                        "converted, the value and its stamp are left unchanged.", name, m_SerializedTotalBits),
                    this);
                return;
            }

            int sourceTotalBits = m_SerializedTotalBits;
            int sourceFractionalBits = m_SerializedFractionalBits;

            // 全部そろって初めて書き戻す。途中でひとつでも失敗したら何も変えない。
            // m_ExactUniformScaleも含めます。MigrateScaleSchemaIfNeededがこの直後に読むため、
            // ここで変換し損ねると「旧ビット幅の値を現在のビット幅として誤読し、
            // レガシーUniform Scaleが黙ってLogicalScalar.Oneへ落ちる」という
            // 別の無言の不具合を作ってしまいます。
            if (!TryConvertScalar(m_ExactPositionX, sourceTotalBits, sourceFractionalBits, out ulong[] positionX) ||
                !TryConvertScalar(m_ExactPositionY, sourceTotalBits, sourceFractionalBits, out ulong[] positionY) ||
                !TryConvertScalar(m_ExactPositionZ, sourceTotalBits, sourceFractionalBits, out ulong[] positionZ) ||
                !TryConvertScalar(m_ExactScaleX, sourceTotalBits, sourceFractionalBits, out ulong[] scaleX) ||
                !TryConvertScalar(m_ExactScaleY, sourceTotalBits, sourceFractionalBits, out ulong[] scaleY) ||
                !TryConvertScalar(m_ExactScaleZ, sourceTotalBits, sourceFractionalBits, out ulong[] scaleZ) ||
                !TryConvertScalar(
                    m_ExactUniformScale, sourceTotalBits, sourceFractionalBits, out ulong[] uniformScale) ||
                // 回転の小数点位置は総ビット数から導出されるので、位置・スケールとは別経路。
                !TryConvertRotation(m_ExactRotationX, sourceTotalBits, out ulong[] rotationX) ||
                !TryConvertRotation(m_ExactRotationY, sourceTotalBits, out ulong[] rotationY) ||
                !TryConvertRotation(m_ExactRotationZ, sourceTotalBits, out ulong[] rotationZ) ||
                !TryConvertRotation(m_ExactRotationW, sourceTotalBits, out ulong[] rotationW))
            {
                Debug.LogError(
                    OmniL10n.Tr(
                        "[Omni] '{0}''s value cannot be represented in Q{1}.{2} ({3}bit, range ±2^{1}). " +
                        "It has not been converted, to protect the value. This object is currently unable " +
                        "to read its logical value. Either increase the integer bits in Project Settings > " +
                        "Omni, or revert to the original configuration ({4}bit / {5}bit fractional). " +
                        "Do not save in this state.",
                        name, LogicalPrecision.IntegerBits, LogicalPrecision.FractionalBits,
                        LogicalPrecision.TotalBits, sourceTotalBits, sourceFractionalBits),
                    this);
                return;
            }

            m_ExactPositionX = positionX;
            m_ExactPositionY = positionY;
            m_ExactPositionZ = positionZ;
            m_ExactScaleX = scaleX;
            m_ExactScaleY = scaleY;
            m_ExactScaleZ = scaleZ;
            m_ExactUniformScale = uniformScale;
            m_ExactRotationX = rotationX;
            m_ExactRotationY = rotationY;
            m_ExactRotationZ = rotationZ;
            m_ExactRotationW = rotationW;

            // プロパティ経由ではなく limb 配列を直接差し替えたので、明示的に失効させます。
            InvalidateLogicalCaches();

            StampCurrentLogicalPrecision();
        }

        private static bool TryConvertScalar(
            ulong[] limbs, int sourceTotalBits, int sourceFractionalBits, out ulong[] converted)
        {
            return LogicalPrecisionMigration.TryConvertScalar(
                limbs, sourceTotalBits, sourceFractionalBits, out converted);
        }

        private static bool TryConvertRotation(
            ulong[] limbs, int sourceTotalBits, out ulong[] converted)
        {
            return LogicalPrecisionMigration.TryConvertRotation(limbs, sourceTotalBits, out converted);
        }

        private void StampCurrentLogicalPrecision()
        {
            m_SerializedTotalBits = LogicalPrecision.TotalBits;
            m_SerializedFractionalBits = LogicalPrecision.FractionalBits;
        }

        private void SanitizeSerializedValues()
        {
            LogicalQuaternion rotation = ExactRotation;
            LogicalQuaternion sanitized =
                LogicalQuaternion.TryNormalize(rotation, out LogicalQuaternion normalizedRotation)
                    ? normalizedRotation
                    : LogicalQuaternion.Identity;

            // 既に正規化済みなら書きません。setterはlimb配列を毎回作り直してキャッシュも失効させるため、
            // OnValidate（Undo/Redoでも呼ばれます）のたびに、Undoが復元したばかりの配列を
            // 無意味に置き換えてしまいます。
            if (!sanitized.Equals(rotation))
            {
                ExactRotation = sanitized;
            }
        }

        private bool TryGetWorldLogicalExactInternal(
            int depth,
            out LogicalPosition3 worldPosition,
            out LogicalQuaternion worldRotation,
            out LogicalVector3 worldScale,
            out LogicalMatrix3x3 worldBasis)
        {
            worldScale = LogicalVector3.One;
            if (!TryGetWorldLogicalCoreInternal(
                    depth, out worldPosition, out worldRotation, out worldBasis))
            {
                return false;
            }

            return TryGetWorldLogicalScaleInternal(worldBasis, worldRotation, out worldScale);
        }

        /// <summary>
        /// 論理親を考慮したワールド位置・回転・基底を、Scaleの分解を一切行わずに計算します。
        /// </summary>
        /// <remarks>
        /// 基底からScaleを取り出す厳密分解（<see cref="LogicalAffineMath.TryDecomposeBasisExact"/>、
        /// Gram-Schmidt）が必要なのはScaleを実際に要求する呼び出し側だけなので、階層をさかのぼる
        /// 再帰も含めてこのメソッドは分解を一切経由しません。祖先のいずれかでScale分解が
        /// 失敗しうる状態でも、位置・回転・基底だけを必要とする読み取り
        /// （<see cref="TryGetWorldLogicalAffine"/>など、毎フレーム描画から呼ばれる経路を含む）は
        /// 道連れにされません。
        /// </remarks>
        private bool TryGetWorldLogicalCoreInternal(
            int depth,
            out LogicalPosition3 worldPosition,
            out LogicalQuaternion worldRotation,
            out LogicalMatrix3x3 worldBasis)
        {
            worldPosition = LogicalPosition3.Zero;
            worldRotation = LogicalQuaternion.Identity;
            worldBasis = LogicalMatrix3x3.Identity;
            if (depth > MaxHierarchyDepth)
            {
                return false;
            }

            // 論理値が誰も変えていなければ前回の合成結果をそのまま返す。
            if (m_HasWorldCoreCache && m_WorldCoreCacheGeneration == s_LogicalGeneration)
            {
                worldPosition = m_WorldCoreCachePosition;
                worldRotation = m_WorldCoreCacheRotation;
                worldBasis = m_WorldCoreCacheBasis;
                return m_WorldCoreCacheSucceeded;
            }

            bool succeeded = ComputeWorldLogicalCore(
                depth, out worldPosition, out worldRotation, out worldBasis);

            m_WorldCoreCacheGeneration = s_LogicalGeneration;
            m_HasWorldCoreCache = true;
            m_WorldCoreCacheSucceeded = succeeded;
            m_WorldCoreCachePosition = worldPosition;
            m_WorldCoreCacheRotation = worldRotation;
            m_WorldCoreCacheBasis = worldBasis;
            return succeeded;
        }

        /// <summary>
        /// 自身のワールド基底からScale（符号付きXYZ）を厳密に抽出します。
        /// </summary>
        /// <remarks>
        /// 祖先へは再帰しません。祖先の寄与は<see cref="TryGetWorldLogicalCoreInternal"/>が
        /// 既に合成済みのworldBasis/worldRotationへ織り込み済みのため、分解はこのオブジェクト
        /// 自身について1回行えば足ります。
        /// </remarks>
        private bool TryGetWorldLogicalScaleInternal(
            in LogicalMatrix3x3 worldBasis,
            in LogicalQuaternion worldRotation,
            out LogicalVector3 worldScale)
        {
            worldScale = LogicalVector3.One;

            if (m_HasWorldScaleCache && m_WorldScaleCacheGeneration == s_LogicalGeneration)
            {
                worldScale = m_WorldScaleCacheValue;
                return m_WorldScaleCacheSucceeded;
            }

            bool succeeded = LogicalAffineMath.TryDecomposeBasisExact(
                worldBasis, worldRotation, out LogicalQuaternion _, out worldScale);

            m_WorldScaleCacheGeneration = s_LogicalGeneration;
            m_HasWorldScaleCache = true;
            m_WorldScaleCacheSucceeded = succeeded;
            m_WorldScaleCacheValue = worldScale;
            return succeeded;
        }

        private bool ComputeWorldLogicalCore(
            int depth,
            out LogicalPosition3 worldPosition,
            out LogicalQuaternion worldRotation,
            out LogicalMatrix3x3 worldBasis)
        {
            worldPosition = LogicalPosition3.Zero;
            worldRotation = LogicalQuaternion.Identity;
            worldBasis = LogicalMatrix3x3.Identity;

            LogicalPosition3 localPosition = ExactPosition;
            LogicalQuaternion localRotation = ExactRotation;
            LogicalVector3 localScale = ExactScale;
            if (!LogicalAffineMath.TryCreateBasis(
                    localRotation, localScale, out LogicalMatrix3x3 localBasis))
            {
                return false;
            }

            LogicalTransform parent = GetLogicalParent();
            if (parent == null)
            {
                worldPosition = localPosition;
                worldRotation = localRotation;
                worldBasis = localBasis;
                return true;
            }

            if (!parent.TryGetWorldLogicalCoreInternal(
                    depth + 1,
                    out LogicalPosition3 parentPosition,
                    out LogicalQuaternion parentRotation,
                    out LogicalMatrix3x3 parentBasis))
            {
                return false;
            }

            if (!LogicalQuaternion.TryMultiply(parentRotation, localRotation, out worldRotation) ||
                !LogicalMatrix3x3.TryMultiplyVector(
                    parentBasis, localPosition.Value, out LogicalVector3 transformedLocal) ||
                !LogicalPosition3.TryAdd(parentPosition, transformedLocal, out worldPosition) ||
                !LogicalMatrix3x3.TryMultiply(parentBasis, localBasis, out worldBasis))
            {
                return false;
            }

            return true;
        }

        private void StoreLegacyRotation(quaternion value)
        {
            m_LogicalLocalRotationX = value.value.x;
            m_LogicalLocalRotationY = value.value.y;
            m_LogicalLocalRotationZ = value.value.z;
            m_LogicalLocalRotationW = value.value.w;
        }

        /// <summary>
        /// 既に正規化済みの（float精度）quaternionをLogicalQuaternionへ変換し、
        /// 固定小数点側でも正規化します（double/float段階の正規化誤差を吸収するため）。
        /// </summary>
        private static bool TryLogicalQuaternionFromNormalizedQuaternion(quaternion normalized, out LogicalQuaternion result)
        {
            result = LogicalQuaternion.Identity;
            if (!LogicalRotationScalar.TryFromDouble(normalized.value.x, out LogicalRotationScalar x) ||
                !LogicalRotationScalar.TryFromDouble(normalized.value.y, out LogicalRotationScalar y) ||
                !LogicalRotationScalar.TryFromDouble(normalized.value.z, out LogicalRotationScalar z) ||
                !LogicalRotationScalar.TryFromDouble(normalized.value.w, out LogicalRotationScalar w))
            {
                return false;
            }

            var raw = new LogicalQuaternion(x, y, z, w);
            return LogicalQuaternion.TryNormalize(raw, out result);
        }

        private static bool TryNormalize(quaternion value, out quaternion normalized)
        {
            normalized = quaternion.identity;
            if (!TryNormalizeToDouble4(value, out double4 result))
            {
                return false;
            }

            normalized = new quaternion(
                (float)result.x,
                (float)result.y,
                (float)result.z,
                (float)result.w);
            return IsFinite(normalized.value);
        }

        private static bool TryNormalizeToDouble4(quaternion value, out double4 normalized)
        {
            normalized = new double4(0.0, 0.0, 0.0, 1.0);
            float4 components = value.value;
            if (!IsFinite(components))
            {
                return false;
            }

            double x = components.x;
            double y = components.y;
            double z = components.z;
            double w = components.w;
            double lengthSquared = (x * x) + (y * y) + (z * z) + (w * w);
            if (!IsFinite(lengthSquared) || lengthSquared <= 0.0)
            {
                return false;
            }

            double inverseLength = 1.0 / Math.Sqrt(lengthSquared);
            normalized = new double4(
                x * inverseLength,
                y * inverseLength,
                z * inverseLength,
                w * inverseLength);
            return IsFinite(normalized);
        }

        private static LogicalScalar MaxAbsolute(LogicalScalar left, LogicalScalar right)
        {
            LogicalScalar absLeft = Absolute(left);
            LogicalScalar absRight = Absolute(right);
            return absLeft >= absRight ? absLeft : absRight;
        }

        private static LogicalScalar Absolute(LogicalScalar value)
        {
            if (!value.IsNegative)
            {
                return value;
            }

            return LogicalScalar.TryNegate(value, out LogicalScalar absolute)
                ? absolute
                : LogicalScalar.MaxValue;
        }

        private static bool TryConvertToFloat(
            double value, bool clampToFinite, ref bool wasClamped, out float result)
        {
            result = 0.0f;
            if (!IsFinite(value))
            {
                return false;
            }

            if (value > float.MaxValue || value < -float.MaxValue)
            {
                if (!clampToFinite)
                {
                    return false;
                }

                result = value < 0.0 ? -float.MaxValue : float.MaxValue;
                wasClamped = true;
                return true;
            }

            result = (float)value;
            return !float.IsNaN(result) && !float.IsInfinity(result);
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool IsFinite(double3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(Vector3 value)
        {
            return
                !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
                !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
                !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }

        private static bool IsFinite(double4 value)
        {
            return
                IsFinite(value.x) &&
                IsFinite(value.y) &&
                IsFinite(value.z) &&
                IsFinite(value.w);
        }

        private static bool IsFinite(float4 value)
        {
            return
                !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
                !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
                !float.IsNaN(value.z) && !float.IsInfinity(value.z) &&
                !float.IsNaN(value.w) && !float.IsInfinity(value.w);
        }

        /// <summary>
        /// Edit ModeでScene Viewのドラッグ等によりTransformが直接動かされた場合、
        /// その姿勢を論理値へ取り込みます（<see cref="SyncUnityTransform()"/>による
        /// 論理値→Transformの一方向同期に対する、Edit Mode限定の逆方向経路）。
        /// Play中は<see cref="CheckSingleWriterInvariant"/>が本来の競合検出を担うため、
        /// ここでは何もしません。
        /// </summary>
        private void Update()
        {
#if UNITY_EDITOR
            if (Application.isPlaying || !m_HasLastWrittenPose)
            {
                return;
            }

            if (transform.localPosition == m_LastWrittenPosition &&
                transform.localRotation == m_LastWrittenRotation &&
                transform.localScale == m_LastWrittenScale)
            {
                return;
            }

            // 安全域外にある間は、Unity Transformのローカル値は論理姿勢の正本ではありません
            // （プレースホルダ、または精度を落とした写しのいずれか）。取り込むと真の姿勢が
            // 消えるか精度が落ちた値で正本を上書きしてしまうため、取り込まずに論理値から
            // 書き戻して外部の変更を打ち消します。
            if (m_PoseNeutralizedForFiniteProxy)
            {
                if (!m_NeutralizedPoseWriteWarningShown)
                {
                    m_NeutralizedPoseWriteWarningShown = true;
                    Debug.LogWarning(
                        OmniL10n.Tr(
                            "[Omni] '{0}' is outside the real-coordinate sphere (object), so the Unity " +
                            "Transform is not the source of truth for the logical pose. Moving this " +
                            "Transform directly will not be reflected in the logical pose. Edit position, " +
                            "rotation, and scale via the Inspector's Logical Transform.", name),
                        this);
                }

                SyncUnityTransform(checkInvariant: false);
                return;
            }

            CaptureFromTransform(transform);
            SyncUnityTransform(checkInvariant: false);
#endif
        }
    }
}
