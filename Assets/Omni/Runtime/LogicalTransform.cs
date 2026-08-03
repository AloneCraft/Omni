using System;
using Omni.Core;
using ScaleSpace;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Serialization;

namespace Omni
{
    /// <summary>
    /// Omniの論理変換を保持するRuntimeコンポーネントです。
    /// 論理値（位置・回転・Uniform Scale）を正本とし、
    /// Unity Transformは<see cref="SyncUnityTransform"/>を介して
    /// 投影後の描画位置を書き出す出力先としてのみ扱います。
    /// 通常更新でUnity Transformから論理値を読み戻すことはありません。
    /// 論理親子関係は transform.parent の LogicalTransform から自動解決します。
    ///
    /// 内部の論理値は固定小数点（<see cref="LogicalPrecision"/>で構成を確認可能。
    /// Project Settings &gt; Omni で変更可）で保持し、
    /// 親子合成（<see cref="TryGetWorldLogical"/>/<see cref="SetWorldLogical"/>）は
    /// 途中でdoubleへ変換せず固定小数点のまま行います。公開APIの型（double3/quaternion/double）は
    /// 既存呼び出し元（ScaleProjectionMath、LogicalCamera、Editor操作、既存テスト）との
    /// 互換性のため維持し、その境界でだけ固定小数点⇔double変換を行います。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [AddComponentMenu("Omni/Logical Transform")]
    public sealed class LogicalTransform : MonoBehaviour
    {
        /// <summary>
        /// 論理親をたどる際の最大深度です。循環参照を検出するために使用します。
        /// </summary>
        private const int MaxHierarchyDepth = 256;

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
        [SerializeField] private ulong[] m_ExactUniformScale = new ulong[LogicalPrecision.LimbCount];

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

        // 不正階層の警告は 1 インスタンスにつき 1 度だけ出します（毎フレーム出さないため）。
        private bool m_HierarchyWarningShown;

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
            if (m_ParentCacheGeneration == s_HierarchyGeneration)
            {
                return m_CachedLogicalParent;
            }

            m_ParentCacheGeneration = s_HierarchyGeneration;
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
        /// Uniform Scaleを取得または設定します。
        /// 非有限値や0以下の値、LogicalScalarの表現範囲を超える値は無視し、
        /// 直前の有効値を保持します。
        /// </summary>
        public double UniformScale
        {
            get => ExactUniformScale.ToDouble();
            set
            {
                if (!IsFinite(value) || value <= 0.0)
                {
                    return;
                }

                if (!LogicalScalar.TryFromDouble(value, out LogicalScalar scale) ||
                    scale.IsZero || scale.IsNegative)
                {
                    return;
                }

                ExactUniformScale = scale;
            }
        }

        /// <summary>
        /// 論理値がどこかで書き換わるたびに進む世代番号です。
        /// </summary>
        private static int s_LogicalGeneration;

        /// <summary>
        /// 論理値の変更を数える通し番号です。
        /// </summary>
        internal static int LogicalGeneration => s_LogicalGeneration;

        /// <summary>
        /// 階層（親子関係・コンポーネントの付け外し）が変わるたびに進む世代番号です。
        /// </summary>
        private static int s_HierarchyGeneration;

        // メモ化したワールド変換。s_LogicalGeneration と一致する間だけ有効です。
        private int m_WorldCacheGeneration = -1;
        private bool m_WorldCacheSucceeded;
        private LogicalPosition3 m_WorldCachePosition;
        private LogicalQuaternion m_WorldCacheRotation;
        private LogicalScalar m_WorldCacheScale;

        // メモ化した論理親。s_HierarchyGeneration と一致する間だけ有効です。
        private int m_ParentCacheGeneration = -1;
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

        private LogicalPosition3 ExactPosition
        {
            get => new LogicalPosition3(new LogicalVector3(
                new LogicalScalar(LogicalIntRaw.FromLimbArray(m_ExactPositionX)),
                new LogicalScalar(LogicalIntRaw.FromLimbArray(m_ExactPositionY)),
                new LogicalScalar(LogicalIntRaw.FromLimbArray(m_ExactPositionZ))));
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
            get => new LogicalQuaternion(
                new LogicalRotationScalar(LogicalIntRaw.FromLimbArray(m_ExactRotationX)),
                new LogicalRotationScalar(LogicalIntRaw.FromLimbArray(m_ExactRotationY)),
                new LogicalRotationScalar(LogicalIntRaw.FromLimbArray(m_ExactRotationZ)),
                new LogicalRotationScalar(LogicalIntRaw.FromLimbArray(m_ExactRotationW)));
            set
            {
                m_ExactRotationX = value.X.Raw.ToLimbArray();
                m_ExactRotationY = value.Y.Raw.ToLimbArray();
                m_ExactRotationZ = value.Z.Raw.ToLimbArray();
                m_ExactRotationW = value.W.Raw.ToLimbArray();
                InvalidateLogicalCaches();
            }
        }

        private LogicalScalar ExactUniformScale
        {
            get => new LogicalScalar(LogicalIntRaw.FromLimbArray(m_ExactUniformScale));
            set
            {
                m_ExactUniformScale = value.Raw.ToLimbArray();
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
        /// Uniform Scaleを、doubleへ変換せず固定小数点のまま取得・設定します。
        /// 非正の値は無視し、直前の有効値を保持します。
        /// </summary>
        public LogicalScalar ExactLocalUniformScale
        {
            get => ExactUniformScale;
            set
            {
                if (value.IsZero || value.IsNegative)
                {
                    return;
                }

                ExactUniformScale = value;
            }
        }

        /// <summary>
        /// 論理親を考慮したワールド論理値を計算します。
        /// </summary>
        public bool TryGetWorldLogical(
            out double3 worldPosition,
            out quaternion worldRotation,
            out double worldScale)
        {
            worldPosition = double3.zero;
            worldRotation = quaternion.identity;
            worldScale = 1.0;

            if (!TryGetWorldLogicalExactInternal(
                    0,
                    out LogicalPosition3 fixedPosition,
                    out LogicalQuaternion fixedRotation,
                    out LogicalScalar fixedScale))
            {
                return false;
            }

            worldPosition = new double3(
                fixedPosition.Value.X.ToDouble(),
                fixedPosition.Value.Y.ToDouble(),
                fixedPosition.Value.Z.ToDouble());
            worldRotation = new quaternion(
                (float)fixedRotation.X.ToDouble(),
                (float)fixedRotation.Y.ToDouble(),
                (float)fixedRotation.Z.ToDouble(),
                (float)fixedRotation.W.ToDouble());
            worldScale = fixedScale.ToDouble();

            return IsFinite(worldPosition) && IsFinite(worldScale) && worldScale > 0.0;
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
            return TryGetWorldLogicalExactInternal(0, out worldPosition, out worldRotation, out worldScale);
        }

        /// <summary>
        /// ワールド論理値を、論理親を考慮してローカル論理値へ変換して設定します。
        /// </summary>
        public bool SetWorldLogical(
            double3 worldPosition,
            quaternion worldRotation,
            double worldScale)
        {
            if (!IsFinite(worldPosition) ||
                !IsFinite(worldScale) ||
                worldScale <= 0.0 ||
                !TryNormalize(worldRotation, out quaternion worldRotationNormalized))
            {
                return false;
            }

            if (!LogicalScalar.TryFromDouble(worldPosition.x, out LogicalScalar wx) ||
                !LogicalScalar.TryFromDouble(worldPosition.y, out LogicalScalar wy) ||
                !LogicalScalar.TryFromDouble(worldPosition.z, out LogicalScalar wz) ||
                !LogicalScalar.TryFromDouble(worldScale, out LogicalScalar wScale) ||
                wScale.IsZero || wScale.IsNegative ||
                !TryLogicalQuaternionFromNormalizedQuaternion(worldRotationNormalized, out LogicalQuaternion worldRotationFixed))
            {
                return false;
            }

            var worldPositionFixed = new LogicalPosition3(new LogicalVector3(wx, wy, wz));

            LogicalTransform parent = GetLogicalParent();
            if (parent == null)
            {
                ExactPosition = worldPositionFixed;
                ExactRotation = worldRotationFixed;
                ExactUniformScale = wScale;
                return true;
            }

            if (!parent.TryGetWorldLogicalExactInternal(
                    0,
                    out LogicalPosition3 parentPosition,
                    out LogicalQuaternion parentRotation,
                    out LogicalScalar parentScale) ||
                parentScale.IsZero || parentScale.IsNegative)
            {
                return false;
            }

            if (!LogicalQuaternion.TryConjugate(parentRotation, out LogicalQuaternion inverseParentRotation) ||
                !LogicalVector3.TrySubtract(worldPositionFixed.Value, parentPosition.Value, out LogicalVector3 relative) ||
                !LogicalQuaternion.TryRotate(inverseParentRotation, relative, out LogicalVector3 rotatedRelative) ||
                !LogicalScalar.TryReciprocal(parentScale, out LogicalScalar inverseParentScale) ||
                !LogicalVector3.TryScale(rotatedRelative, inverseParentScale, out LogicalVector3 localPositionVec) ||
                !LogicalQuaternion.TryMultiply(inverseParentRotation, worldRotationFixed, out LogicalQuaternion localRotationFixed) ||
                !LogicalScalar.TryDivide(wScale, parentScale, out LogicalScalar localScaleFixed) ||
                localScaleFixed.IsZero || localScaleFixed.IsNegative)
            {
                return false;
            }

            ExactPosition = new LogicalPosition3(localPositionVec);
            ExactRotation = localRotationFixed;
            ExactUniformScale = localScaleFixed;
            return true;
        }

        /// <summary>
        /// ワールド論理位置を指定量だけ移動します。回転とスケールは維持します。
        /// </summary>
        public bool TranslateWorldLogical(double3 worldDelta)
        {
            if (!IsFinite(worldDelta) ||
                !TryGetWorldLogical(
                    out double3 worldPosition,
                    out quaternion worldRotation,
                    out double worldScale))
            {
                return false;
            }

            return SetWorldLogical(
                worldPosition + worldDelta,
                worldRotation,
                worldScale);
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

            Vector3 position = source.position;
            Vector3 lossyScale = source.lossyScale;
            Quaternion rotation = source.rotation;
            // SyncUnityTransform/SyncUnityTransformRadialはワールド論理値からFloat Originを
            // 差し引いてネイティブTransformへ書き出す（renderPos = worldPos - Origin）。
            // 逆方向であるここで足し戻さないと、Originが非ゼロな瞬間に捕捉した論理値が
            // その分だけ永久にズレて保存されてしまう。
            var worldPosition = new double3(position.x, position.y, position.z)
                + LogicalFloatOrigin.Origin;
            var worldRotation = new quaternion(
                rotation.x,
                rotation.y,
                rotation.z,
                rotation.w);
            double worldScale = lossyScale.x;

            if (!IsFinite(worldScale) || worldScale <= 0.0)
            {
                return false;
            }

            return SetWorldLogical(worldPosition, worldRotation, worldScale);
        }

        /// <summary>
        /// 論理ワールド姿勢を、指定された投影カメラを基準としてUnity Transformへ書き出します。
        /// activeCameraがnullの場合は論理値をそのままUnity Transformへコピーします（Editor既定）。
        /// </summary>
        /// <param name="activeCamera">投影基準のLogicalCamera。nullでEditorモード（論理値 = Unity座標）。</param>
        public void SyncUnityTransform(LogicalCamera activeCamera)
        {
            if (!TryGetWorldLogical(out double3 worldPos, out quaternion worldRot, out double worldScale))
            {
                return;
            }

            double3 renderPos;
            quaternion renderRot;
            double renderScale;

            if (activeCamera == null)
            {
                // Float Origin を適用し、論理値をUnity原点近傍へシフト
                renderPos = worldPos - LogicalFloatOrigin.Origin;
                renderRot = worldRot;
                renderScale = worldScale;
            }
            else
            {
                // ActiveCamera基準で投影
                if (!activeCamera.TryProject(worldPos, worldScale, out double3 cameraRelativePos, out renderScale))
                {
                    return;
                }

                // cameraRelativePosはカメラ論理空間の投影後座標。
                // 実カメラのUnity Transformでワールドへ変換する。
                Transform camTransform = activeCamera.transform;
                Vector3 cp = camTransform.position;
                var camWorldPos = new double3(cp.x, cp.y, cp.z);
                Quaternion cq = camTransform.rotation;
                var camWorldRot = new quaternion(cq.x, cq.y, cq.z, cq.w);
                var relativeFloat = new float3((float)cameraRelativePos.x, (float)cameraRelativePos.y, (float)cameraRelativePos.z);
                float3 rotated = math.rotate(camWorldRot, relativeFloat);
                renderPos = camWorldPos + new double3(rotated.x, rotated.y, rotated.z);

                // 回転: 論理回転をカメラ論理空間に変換し、実カメラ回転でワールドへ戻す
                quaternion cameraLocalRot = activeCamera.LogicalRotation;
                var localInCamera = math.mul(math.inverse(cameraLocalRot), worldRot);
                renderRot = math.mul(camWorldRot, localInCamera);
            }

            // Unity Transformへ適用（Unity の AABB 処理が扱える範囲にクランプ）
            const float maxSafe = 1.0e6f;
            transform.SetPositionAndRotation(
                new Vector3(
                    math.clamp((float)renderPos.x, -maxSafe, maxSafe),
                    math.clamp((float)renderPos.y, -maxSafe, maxSafe),
                    math.clamp((float)renderPos.z, -maxSafe, maxSafe)),
                new Quaternion(renderRot.value.x, renderRot.value.y, renderRot.value.z, renderRot.value.w));

            float finalScale = (float)renderScale;
            if (float.IsNaN(finalScale) || float.IsInfinity(finalScale) || finalScale <= 0.0f)
            {
                finalScale = 1.0f;
            }
            transform.localScale = new Vector3(finalScale, finalScale, finalScale);
        }

        /// <summary>
        /// 論理ワールド姿勢を、指定したワープ中心を基準にRadial（対数）ワープして
        /// Unity Transformへ書き出します。SceneViewカメラ自身をワープ中心にする
        /// Editorの編集モードで使用します。
        /// </summary>
        /// <param name="anchorWorld">ワープ中心の論理ワールド位置。</param>
        /// <param name="settings">ワープカーブの設定。</param>
        public bool SyncUnityTransformRadial(double3 anchorWorld, in ScaleSpaceRadialSettings settings)
        {
            if (!IsFinite(anchorWorld) ||
                !TryGetWorldLogical(out double3 worldPos, out quaternion worldRot, out double worldScale))
            {
                return false;
            }

            double3 relative = worldPos - anchorWorld;
            if (!settings.TryProject(relative, out double3 mapped, out double scaleFactor))
            {
                return false;
            }

            // Float Origin を適用し、描画位置をUnity原点近傍へシフトします。
            double3 renderPos = anchorWorld + mapped - LogicalFloatOrigin.Origin;
            double renderScale = worldScale * scaleFactor;

            const float maxSafe = 1.0e6f;
            transform.SetPositionAndRotation(
                new Vector3(
                    math.clamp((float)renderPos.x, -maxSafe, maxSafe),
                    math.clamp((float)renderPos.y, -maxSafe, maxSafe),
                    math.clamp((float)renderPos.z, -maxSafe, maxSafe)),
                new Quaternion(worldRot.value.x, worldRot.value.y, worldRot.value.z, worldRot.value.w));

            float finalScale = (float)renderScale;
            if (float.IsNaN(finalScale) || float.IsInfinity(finalScale) || finalScale <= 0.0f)
            {
                finalScale = 1.0f;
            }

            // ローカルスケールではなくワールドスケールを意図しているため、
            // 論理親がUnity階層上の親でもある場合は親のスケールを打ち消します。
            transform.localScale = new Vector3(finalScale, finalScale, finalScale);
            Transform unityParent = transform.parent;
            if (unityParent != null)
            {
                Vector3 parentLossy = unityParent.lossyScale;
                if (IsUsableScaleComponent(parentLossy.x) &&
                    IsUsableScaleComponent(parentLossy.y) &&
                    IsUsableScaleComponent(parentLossy.z))
                {
                    transform.localScale = new Vector3(
                        finalScale / parentLossy.x,
                        finalScale / parentLossy.y,
                        finalScale / parentLossy.z);
                }
            }

            return true;
        }

        /// <summary>
        /// このLogicalTransformが、指定したカメラの祖先（またはカメラ自身と同じGameObject）かどうかを
        /// 返します。
        /// </summary>
        public bool IsAncestorOfCamera(Camera camera)
        {
            return camera != null && camera.transform.IsChildOf(transform);
        }

        /// <summary>
        /// Unity Transformの現在値をRadialワープの逆写像で論理ワールド姿勢へ読み戻します。
        /// </summary>
        public bool TryReadBackFromUnityTransform(double3 anchorWorld, in ScaleSpaceRadialSettings settings)
        {
            if (!IsFinite(anchorWorld))
            {
                return false;
            }

            Vector3 unityPosition = transform.position;
            Quaternion unityRotation = transform.rotation;
            Vector3 unityScale = transform.lossyScale;
            if (!IsFinite(new float4(unityPosition.x, unityPosition.y, unityPosition.z, 0.0f)) ||
                !IsFinite(new float4(unityScale.x, unityScale.y, unityScale.z, 0.0f)))
            {
                return false;
            }

            // Float Origin を戻してから逆写像します。
            double3 mapped =
                new double3(unityPosition.x, unityPosition.y, unityPosition.z)
                + LogicalFloatOrigin.Origin
                - anchorWorld;

            if (!settings.TryUnmap(mapped, out double3 relative))
            {
                return false;
            }

            double3 worldPosition = anchorWorld + relative;
            double distance = math.length(relative);
            if (!settings.TryGetScaleFactor(distance, out double scaleFactor) || scaleFactor <= 0.0)
            {
                scaleFactor = 1.0;
            }

            // Uniform Scaleのみを扱うため、3成分の平均から論理スケールを復元します。
            double renderScale = ((double)unityScale.x + unityScale.y + unityScale.z) / 3.0;
            double worldScale = renderScale / scaleFactor;
            if (!IsFinite(worldScale) || worldScale <= 0.0)
            {
                return false;
            }

            var worldRotation = new quaternion(
                unityRotation.x, unityRotation.y, unityRotation.z, unityRotation.w);
            return SetWorldLogical(worldPosition, worldRotation, worldScale);
        }

        /// <summary>
        /// このLogicalTransformの論理ワールド姿勢から計算したCanonical Unity Transform
        /// （Camera非依存・論理原点基準の近似値）をUnity Transformへ書き出します。
        /// </summary>
        /// <param name="canonicalViewScale">Canonicalマッピング用の正の有限な放射スケール（特定のLogicalCameraには依存しない）。</param>
        public bool SyncCanonicalUnityTransform(double canonicalViewScale)
        {
            if (!TryGetWorldLogical(out double3 worldPosition, out quaternion worldRotation, out double worldScale))
            {
                return false;
            }

            if (!ScaleProjectionMath.TryComputeCanonicalUnityTransform(
                    worldPosition, worldRotation, worldScale, canonicalViewScale,
                    out double3 canonicalPosition, out quaternion canonicalRotation, out double canonicalScale))
            {
                return false;
            }

            // Float Origin を適用し、正準位置をUnity原点近傍へシフト
            canonicalPosition -= LogicalFloatOrigin.Origin;

            const float maxSafe = 1.0e6f;
            transform.SetPositionAndRotation(
                new Vector3(
                    math.clamp((float)canonicalPosition.x, -maxSafe, maxSafe),
                    math.clamp((float)canonicalPosition.y, -maxSafe, maxSafe),
                    math.clamp((float)canonicalPosition.z, -maxSafe, maxSafe)),
                new Quaternion(
                    canonicalRotation.value.x, canonicalRotation.value.y, canonicalRotation.value.z, canonicalRotation.value.w));

            float finalScale = (float)canonicalScale;
            if (float.IsNaN(finalScale) || float.IsInfinity(finalScale) || finalScale <= 0.0f)
            {
                finalScale = 1.0f;
            }
            transform.localScale = new Vector3(finalScale, finalScale, finalScale);
            return true;
        }

        /// <summary>
        /// 論理ローカル値を、最終描画用にfloatへ変換して取得します。
        /// </summary>
        public void GetUnityLocalPose(
            out Vector3 position,
            out Quaternion rotation,
            out float uniformScale)
        {
            double3 logicalPosition = LogicalLocalPosition;
            position = new Vector3(
                SanitizeFloat((float)logicalPosition.x),
                SanitizeFloat((float)logicalPosition.y),
                SanitizeFloat((float)logicalPosition.z));

            quaternion logicalRotation = LogicalLocalRotation;
            rotation = IsFinite(logicalRotation.value)
                ? new Quaternion(
                    logicalRotation.value.x,
                    logicalRotation.value.y,
                    logicalRotation.value.z,
                    logicalRotation.value.w)
                : Quaternion.identity;

            double scale = UniformScale;
            uniformScale = IsFinite(scale) && scale > 0.0 ? (float)scale : 1.0f;
            if (float.IsNaN(uniformScale) || float.IsInfinity(uniformScale) || uniformScale <= 0.0f)
            {
                uniformScale = 1.0f;
            }
        }

        /// <summary>
        /// このLogicalTransformが仕様上禁止されたUnity Hierarchy配置
        /// （LogicalTransform → 通常Transform → LogicalTransformの再開）にあるかどうかを判定します。
        /// </summary>
        public bool IsInForbiddenHierarchyPlacement()
        {
            return !LogicalTransformHierarchy.IsValid(this, out _);
        }

        private void OnEnable()
        {
            MigrateLegacyFieldsIfNeeded();
            MigrateLogicalPrecisionIfNeeded();
            NotifyCollectionsChanged();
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
            MigrateLogicalPrecisionIfNeeded();
            SanitizeSerializedValues();

            if (IsInForbiddenHierarchyPlacement())
            {
                Debug.LogWarning(
                    $"[Omni]: '{name}' は禁止されたHierarchy配置です" +
                    "（LogicalTransform → 通常Transform → LogicalTransformの再開）。" +
                    "通常TransformをまたいでLogicalTransformを再開しないでください。",
                    this);
            }
        }

        private void OnDestroy()
        {
#if UNITY_EDITOR
            // 再生中やシーンアンロード中はチェックしない
            if (Application.isPlaying || !gameObject.scene.IsValid())
            {
                return;
            }

            // 直接の子にLogicalTransformがあるかチェック
            bool childHasLogicalTransform = false;
            foreach (Transform child in transform)
            {
                if (child.TryGetComponent<LogicalTransform>(out _))
                {
                    childHasLogicalTransform = true;
                    break;
                }
            }

            if (childHasLogicalTransform)
            {
                var go = gameObject;
                UnityEditor.EditorApplication.delayCall += () =>
                {
                    if (go != null && go.TryGetComponent<LogicalTransform>(out _) == false)
                    {
                        go.AddComponent<LogicalTransform>();
                        UnityEditor.EditorUtility.DisplayDialog(
                            "LogicalTransform",
                            "子オブジェクトにLogicalTransformがあるため\n" +
                            "削除できません。\n" +
                            "先に子のLogicalTransformを削除してください。",
                            "OK");
                    }
                };
            }
#endif
        }

#if UNITY_EDITOR
        /// <summary>
        /// <c>Reset</c> の祖先チェック（ダイアログ・自動アタッチ・自己破棄）を一時的に止めます。
        /// </summary>
        internal static bool SuppressResetHierarchyPrompt;

        /// <summary>
        /// 読み込み後にビット構成の変換が実際に走ったかどうかです。
        /// </summary>
        internal bool DidMigrateLogicalPrecision { get; private set; }
#endif

        private void Reset()
        {
            ExactPosition = LogicalPosition3.Zero;
            ExactRotation = LogicalQuaternion.Identity;
            ExactUniformScale = LogicalScalar.One;
            m_HasExactData = true;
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
            // 切り替え処理が祖先の面倒を自分で見ている間は、ここでは何もしない。
            if (SuppressResetHierarchyPrompt)
            {
                return;
            }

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
                    "親オブジェクトにLogicalTransformがありません。\n" +
                    "ルートまでLogicalTransformをアタッチしますか？",
                    "OK（追加する）",
                    "キャンセル");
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
            ExactUniformScale = LogicalScalar.TryFromDouble(scale, out LogicalScalar fScale) &&
                                 !fScale.IsZero && !fScale.IsNegative
                ? fScale
                : LogicalScalar.One;

            m_HasExactData = true;

            // 旧double値から作り直した値は必ず現在の構成なので、刻印も現在に揃える。
            StampCurrentLogicalPrecision();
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
                    $"[Omni] '{name}' の保存済みビット幅 {m_SerializedTotalBits} が不正です。" +
                    "座標を変換できないため、値も刻印もそのままにします。",
                    this);
                return;
            }

            int sourceTotalBits = m_SerializedTotalBits;
            int sourceFractionalBits = m_SerializedFractionalBits;

            // 全部そろって初めて書き戻す。途中でひとつでも失敗したら何も変えない。
            if (!TryConvertScalar(m_ExactPositionX, sourceTotalBits, sourceFractionalBits, out ulong[] positionX) ||
                !TryConvertScalar(m_ExactPositionY, sourceTotalBits, sourceFractionalBits, out ulong[] positionY) ||
                !TryConvertScalar(m_ExactPositionZ, sourceTotalBits, sourceFractionalBits, out ulong[] positionZ) ||
                !TryConvertScalar(m_ExactUniformScale, sourceTotalBits, sourceFractionalBits, out ulong[] scale) ||
                // 回転の小数点位置は総ビット数から導出されるので、位置・スケールとは別経路。
                !TryConvertRotation(m_ExactRotationX, sourceTotalBits, out ulong[] rotationX) ||
                !TryConvertRotation(m_ExactRotationY, sourceTotalBits, out ulong[] rotationY) ||
                !TryConvertRotation(m_ExactRotationZ, sourceTotalBits, out ulong[] rotationZ) ||
                !TryConvertRotation(m_ExactRotationW, sourceTotalBits, out ulong[] rotationW))
            {
                Debug.LogError(
                    $"[Omni] '{name}' の値は Q{LogicalPrecision.IntegerBits}." +
                    $"{LogicalPrecision.FractionalBits}（{LogicalPrecision.TotalBits}bit、範囲 ±2^{LogicalPrecision.IntegerBits}）" +
                    "では表現できません。値を保護するため変換していません。" +
                    "このオブジェクトは論理値を読めない状態です。" +
                    "Project Settings > Omni で整数部を増やすか、" +
                    $"元の構成（{sourceTotalBits}bit / 小数部 {sourceFractionalBits}）へ戻してください。" +
                    "この状態のまま保存しないでください。",
                    this);
                return;
            }

            m_ExactPositionX = positionX;
            m_ExactPositionY = positionY;
            m_ExactPositionZ = positionZ;
            m_ExactUniformScale = scale;
            m_ExactRotationX = rotationX;
            m_ExactRotationY = rotationY;
            m_ExactRotationZ = rotationZ;
            m_ExactRotationW = rotationW;

            // プロパティ経由ではなく limb 配列を直接差し替えたので、明示的に失効させます。
            InvalidateLogicalCaches();

            StampCurrentLogicalPrecision();

#if UNITY_EDITOR
            DidMigrateLogicalPrecision = true;
#endif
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
            LogicalScalar scale = ExactUniformScale;
            if (scale.IsZero || scale.IsNegative)
            {
                ExactUniformScale = LogicalScalar.One;
            }

            LogicalQuaternion rotation = ExactRotation;
            ExactRotation = LogicalQuaternion.TryNormalize(rotation, out LogicalQuaternion normalizedRotation)
                ? normalizedRotation
                : LogicalQuaternion.Identity;
        }

        private bool TryGetWorldLogicalExactInternal(
            int depth,
            out LogicalPosition3 worldPosition,
            out LogicalQuaternion worldRotation,
            out LogicalScalar worldScale)
        {
            worldPosition = LogicalPosition3.Zero;
            worldRotation = LogicalQuaternion.Identity;
            worldScale = LogicalScalar.One;
            if (depth > MaxHierarchyDepth)
            {
                return false;
            }

            // 論理値が誰も変えていなければ前回の合成結果をそのまま返す。
            if (m_WorldCacheGeneration == s_LogicalGeneration)
            {
                worldPosition = m_WorldCachePosition;
                worldRotation = m_WorldCacheRotation;
                worldScale = m_WorldCacheScale;
                return m_WorldCacheSucceeded;
            }

            bool succeeded = ComputeWorldLogicalExact(
                depth, out worldPosition, out worldRotation, out worldScale);

            m_WorldCacheGeneration = s_LogicalGeneration;
            m_WorldCacheSucceeded = succeeded;
            m_WorldCachePosition = worldPosition;
            m_WorldCacheRotation = worldRotation;
            m_WorldCacheScale = worldScale;
            return succeeded;
        }

        private bool ComputeWorldLogicalExact(
            int depth,
            out LogicalPosition3 worldPosition,
            out LogicalQuaternion worldRotation,
            out LogicalScalar worldScale)
        {
            worldPosition = LogicalPosition3.Zero;
            worldRotation = LogicalQuaternion.Identity;
            worldScale = LogicalScalar.One;

            LogicalPosition3 localPosition = ExactPosition;
            LogicalQuaternion localRotation = ExactRotation;
            LogicalScalar localScale = ExactUniformScale;

            LogicalTransform parent = GetLogicalParent();
            if (parent == null)
            {
                worldPosition = localPosition;
                worldRotation = localRotation;
                worldScale = localScale;
                return !worldScale.IsZero && !worldScale.IsNegative;
            }

            if (!parent.TryGetWorldLogicalExactInternal(
                    depth + 1,
                    out LogicalPosition3 parentPosition,
                    out LogicalQuaternion parentRotation,
                    out LogicalScalar parentScale))
            {
                return false;
            }

            if (!LogicalScalar.TryMultiply(parentScale, localScale, out worldScale) ||
                !LogicalQuaternion.TryMultiply(parentRotation, localRotation, out worldRotation) ||
                !LogicalVector3.TryScale(localPosition.Value, parentScale, out LogicalVector3 scaledLocal) ||
                !LogicalQuaternion.TryRotate(parentRotation, scaledLocal, out LogicalVector3 rotatedScaledLocal) ||
                !LogicalPosition3.TryAdd(parentPosition, rotatedScaledLocal, out worldPosition))
            {
                return false;
            }

            return !worldScale.IsZero && !worldScale.IsNegative;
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

        private static float SanitizeFloat(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? 0.0f : value;
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool IsFinite(double3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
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
        /// 親スケールの打ち消しに使えるスケール成分かどうかを判定します。
        /// ゼロ除算と非有限値を避けるための下限を設けます。
        /// </summary>
        private static bool IsUsableScaleComponent(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value) && Math.Abs(value) > 1.0e-9f;
        }
    }
}
