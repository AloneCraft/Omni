using Omni;
using System;
using System.Collections.Generic;
using Omni.Diagnostics;
using Omni.Localization;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>
    /// Logical位置・回転・符号付きXYZ Scaleを固定小数点で保持するRuntimeコンポーネントです。
    /// Unity Transformは描画・編集境界の有限プロキシであり、空間の正本にはなりません。
    /// 親子合成、Bounds、距離判定はすべてLogical型で行います。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [AddComponentMenu("Omni/Logical Transform")]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni", sourceAssembly: null, sourceClassName: "LogicalTransform")]
    public sealed class Transform : MonoBehaviour, Omni.Logical.ISceneViewPositionProvider,
        ISerializationCallbackReceiver
    {
        /// <summary>
        /// 論理親をたどる際の最大深度です。循環参照を検出するために使用します。
        /// </summary>
        private const int MaxHierarchyDepth = 256;

        /// <summary>
        /// UnityのTransformへ直接書き出せるワールド姿勢の上限です。
        /// <para>
        /// <see cref="Omni.Logical.PhysicalSafety.Limit"/>は、Unityの通常カリング・編集空間を
        /// 正本として扱える範囲であって、有限floatを保持できるかどうかの上限ではありません。
        /// 安全域を超えてもここに収まる間は、論理値をfloatへ狭小化した実値を維持します。
        /// </para>
        /// </summary>
        private const float WorldPoseNativeLimit = 1.0e18f;

        // 論理値の正本です。各成分の固定小数点の2の補数rawを、Limb0（最下位）から順に
        // ulong配列として保存します。
        [SerializeField] private ulong[] m_PositionX = new ulong[Omni.Logical.Precision.LimbCount];
        [SerializeField] private ulong[] m_PositionY = new ulong[Omni.Logical.Precision.LimbCount];
        [SerializeField] private ulong[] m_PositionZ = new ulong[Omni.Logical.Precision.LimbCount];
        // 回転成分は128ビット（Omni.Logical.IntRaw128）で、位置・拡大率とlimb数が異なります。
        [SerializeField] private ulong[] m_RotationX = new ulong[Omni.Logical.IntRaw128.LimbCount];
        [SerializeField] private ulong[] m_RotationY = new ulong[Omni.Logical.IntRaw128.LimbCount];
        [SerializeField] private ulong[] m_RotationZ = new ulong[Omni.Logical.IntRaw128.LimbCount];
        [SerializeField] private ulong[] m_RotationW = new ulong[Omni.Logical.IntRaw128.LimbCount];
        [SerializeField] private ulong[] m_ScaleX = new ulong[Omni.Logical.Precision.LimbCount];
        [SerializeField] private ulong[] m_ScaleY = new ulong[Omni.Logical.Precision.LimbCount];
        [SerializeField] private ulong[] m_ScaleZ = new ulong[Omni.Logical.Precision.LimbCount];
        // 新規個体の初回だけUnity側を取り込む。再有効化でfloatの表示姿勢を読み戻すと、
        // 1 ULP未満の論理位置や、安全域外で代理姿勢を使う物体の位置が失われる。
        [NonSerialized] private bool m_HasInitialPose;
        [NonSerialized] private bool m_PendingDeserialization;
        [NonSerialized] private bool m_DetachPrepared;
        private static bool s_ApplicationQuitting;
        private static readonly List<PendingDirectRemoval> s_PendingDirectRemovals = new();
        private static DirectRemovalFallbackDispatcher s_DirectRemovalDispatcher;

        private readonly struct PendingDirectRemoval
        {
            internal readonly GameObject Owner;
            internal readonly global::UnityEngine.Vector3 LocalPosition;
            internal readonly global::UnityEngine.Quaternion LocalRotation;
            internal readonly global::UnityEngine.Vector3 LocalScale;
            internal readonly bool WasClamped;
            internal readonly string ObjectName;

            internal PendingDirectRemoval(
                GameObject owner,
                global::UnityEngine.Vector3 localPosition,
                global::UnityEngine.Quaternion localRotation,
                global::UnityEngine.Vector3 localScale,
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

        // limb配列の長さ不一致（保存時と現在のビット幅が食い違う状態）の警告も
        // 1 インスタンスにつき 1 度だけ出します。
        private bool m_LimbLengthWarningShown;


        // 安全域(PhysicalSafety.Limit)を超えたためUnity Transformが論理値の正本ではなく
        // なっている（精度を落とした写しか、表現不能なプレースホルダのいずれか）かどうかです。
        // どちらの場合も CaptureFromTransform で取り込んではいけません（取り込むと真の姿勢が
        // 消えるか、精度が落ちた値で正本を上書きしてしまいます）。
        private bool m_PoseNeutralizedForFiniteProxy;

        // 上記のうち、実際にUnity Transformへ中立値（localPosition=0 / localScale=1）の
        // Unity安全域外のため有限プレースホルダを書き込んだ
        // かどうかです。m_PoseNeutralizedForFiniteProxyがtrueでもこちらがfalseなら、
        // Transformには精度を落とした実値が入っています。
        private bool m_TransformIsPlaceholder;

        // 描画系が指定する代理の world 位置（原点から遠い VFX の精密な経路の表の番号。RadialVfxAnchorTable）。
        // 安全域外（m_PoseNeutralizedForFiniteProxy）の間だけ、代理の位置と倍率をこの world 位置・world 倍率 1 にします。
        // 回転は論理姿勢のままです（VFX のカメラ正対の計算が使うため）。シリアライズしません。
        [NonSerialized] private bool m_HasPresentationPlaceholder;
        [NonSerialized] private global::UnityEngine.Vector3 m_PresentationPlaceholderWorldPosition;
        [NonSerialized] private object m_PresentationPlaceholderOwner;

        // 正本ではない Transform への外部書き込みを検出した警告も 1 度だけ出します。
        private bool m_NeutralizedPoseWriteWarningShown;

#if UNITY_EDITOR || UNITY_ENABLE_CHECKS
        // 「1つのTransformには書き手が1人だけ」という不変条件のウォッチドッグです。
        // SyncUnityTransformが書いた姿勢を記録しておき、次回呼び出し時の書き込み前の
        // 実際の値と比較します。差があれば、定義上SyncUnityTransform以外の何かが
        // このTransformを書き換えたことになるため、誤検出は原理的に起こりません。
        private bool m_HasLastWrittenPose;
        private global::UnityEngine.Vector3 m_LastWrittenPosition;
        private global::UnityEngine.Quaternion m_LastWrittenRotation;
        private global::UnityEngine.Vector3 m_LastWrittenScale;
        private bool m_OtherWriterWarningShown;

        /// <summary>
        /// <see cref="CheckSingleWriterInvariant"/>が、このインスタンスについて
        /// 単一書き手の不変条件違反を検出済みならtrueです。Inspector等の診断表示から、
        /// Consoleを見ずにこの状態を確認できるようにするためのものです。
        /// </summary>
        public bool HasDetectedConflictingWriter => m_OtherWriterWarningShown;
#endif

        /// <summary>
        /// 論理親（合成の基準となる祖先の <see cref="Omni.Logical.Transform"/>）を返します。
        /// <para>
        /// 祖先を遡って最初に見つかったものを返すため、間に素の Transform が挟まっていると
        /// <b>その Transform のローカル変換が合成から抜け落ちます</b>。これは
        /// <see cref="Omni.Logical.TransformHierarchy"/> の規則で禁止されている構成です。
        /// 検出したら警告し、壊れた結果を出さないよう <c>null</c> を返して合成を打ち切ります。
        /// </para>
        /// </summary>
        private Omni.Logical.Transform GetParent()
        {
            // 階層が変わっていなければ前回の解決結果をそのまま使う。
            if (m_HasParentCache && m_ParentCacheGeneration == s_HierarchyGeneration)
            {
                return m_CachedParent;
            }

            m_ParentCacheGeneration = s_HierarchyGeneration;
            m_HasParentCache = true;
            m_CachedParent = ResolveParent();
            return m_CachedParent;
        }

        private Omni.Logical.Transform ResolveParent()
        {
            // 規則判定は LogicalTransformHierarchy に一本化する（ここで別実装を書くと
            // Editor 側の検証と食い違い、片方だけが違反を見逃すため）。
            if (!Omni.Logical.TransformHierarchy.IsValid(this, out Omni.Logical.Transform offendingAncestor))
            {
                WarnInvalidHierarchyOnce(offendingAncestor);
                return null;
            }

            // 直った後に再び壊された場合も再警告できるよう、有効と判定できた時点でリセットする。
            m_HierarchyWarningShown = false;

            // 規則を満たす場合、論理親は「直接の親にある LogicalTransform」のみ。
            global::UnityEngine.Transform parent = transform.parent;
            return parent != null ? parent.GetComponent<Omni.Logical.Transform>() : null;
        }

        private void WarnInvalidHierarchyOnce(Omni.Logical.Transform offendingAncestor)
        {
            if (m_HierarchyWarningShown)
            {
                return;
            }

            m_HierarchyWarningShown = true;
            Debug.LogError(
                $"[Omni] {(Omni.Logical.TransformHierarchy.DescribeViolation(this, offendingAncestor))}",
                this);
        }

        private static ulong s_Generation;

        /// <summary>
        /// ローカル論理姿勢が変化した対象を、常駐描画backendへ通知します。
        /// Scene全体の再走査を避ける内部イベントであり、通知は同一更新内で受信側が集約します。
        /// </summary>
        internal static event Action<Omni.Logical.Transform> RenderPoseChanged;

        /// <summary>
        /// 論理親子関係の変更を、常駐描画backendへ通知します。
        /// 変更された枝の起点を渡し、無関係な枝の描画姿勢は失効させません。
        /// 受信側は対象の子孫と、変更前の依存関係を必要に応じて更新します。
        /// </summary>
        internal static event Action<Omni.Logical.Transform> RenderHierarchyChanged;

        /// <summary>
        /// 階層やproxy分類の変更による収集結果の失効を通知します。
        /// 階層変更では枝通知の完了後、proxy分類変更ではnative姿勢の書込み前に配送します。
        /// Domain ReloadなしのPlay再入でも、受信側の購読寿命とともに保持します。
        /// </summary>
        internal static event Action CollectionsChanged;

        /// <summary>
        /// 論理値の変更を数える通し番号です。
        /// </summary>
        internal static ulong Generation => s_Generation;

        /// <summary>
        /// 階層（親子関係・コンポーネントの付け外し）が変わるたびに進む世代番号です。
        /// </summary>
        private static ulong s_HierarchyGeneration;

        // メモ化したワールド変換のうち、位置・回転・基底（Scaleは含まない）。
        // 姿勢全体はローカル版、親の参照とワールド版が一致する間だけ有効です。
        // 位置だけを書き換えた場合は、親が同じなら直前に成功した回転と基底を使えます。
        // これにより無関係なツリーの更新で、全LogicalTransformを再合成しません。基底からScaleを取り出す
        // 厳密分解（TryDecomposeBasis、Gram-Schmidt）には一切依存しないため、
        // Scaleを必要としない読み取り（TryGetWorldLogicalAffine等、毎フレーム描画から
        // 呼ばれる経路を含む）はこちらだけで完結し、分解の成否に描画可否が左右されません。
        // ulongには「未計算」を表すセンチネル値が無いため、専用のboolフラグで持ちます。
        // LogicalGenerationは既存の診断値として維持し、キャッシュの正当性には使いません。
        private ulong m_LocalRevision;
        private ulong m_WorldCoreRevision;
        private bool m_HasWorldCoreCache;
        private ulong m_WorldCoreCacheLocalRevision;
        private Omni.Logical.Transform m_WorldCoreCacheParent;
        private ulong m_WorldCoreCacheParentRevision;
        private bool m_WorldCoreCacheSucceeded;
        private Omni.Logical.Position3 m_WorldCoreCachePosition;
        private Omni.Logical.Quaternion m_WorldCoreCacheRotation;
        private Omni.Logical.Matrix3x3 m_WorldCoreCacheBasis;

        // メモ化したワールドScale。呼び出し側が実際にScaleを要求したときだけ、
        // 上記の基底を厳密分解して求めます。祖先へは再帰しません
        // （祖先の寄与は上記の基底へ既に合成済みのため）。
        private bool m_HasWorldScaleCache;
        private ulong m_WorldScaleCacheCoreRevision;
        private bool m_WorldScaleCacheSucceeded;
        private Omni.Logical.Vector3 m_WorldScaleCacheValue;

        // メモ化した論理親。s_HierarchyGeneration と一致する間だけ有効です。
        private bool m_HasParentCache;
        private ulong m_ParentCacheGeneration;
        private Omni.Logical.Transform m_CachedParent;

        /// <summary>
        /// 自身のローカル論理値が変わったことを記録します。
        /// 子は次回のワールド読み取りで親のworld revisionを比較して再計算するため、
        /// 無関係なツリーのキャッシュまで失効させる必要はありません。
        /// </summary>
        private void InvalidateCaches(bool positionOnly=false){
            // 同じ読み取りまでに回転・拡縮・復元が先行していれば、位置の変更でも無効のままにする。
            if(!positionOnly) this.m_HasWorldCoreCache=false;
            this.m_LocalRevision++;
            s_Generation++;
            RenderPoseChanged?.Invoke(this);
        }

        /// <summary>
        /// 階層の変更を知らせます。論理親の解決キャッシュを全体で失効させ、
        /// LogicalGenerationも既存の診断値として進めます。world cacheの正当性は
        /// 親参照と親world revisionの比較で判定します。
        /// </summary>
        private void InvalidateHierarchyCaches()
        {
            s_HierarchyGeneration++;
            s_Generation++;
            RenderHierarchyChanged?.Invoke(this);
        }

        /// <summary>
        /// <see cref="Omni.Logical.IntRaw.FromLimbArray"/>は長さ不一致を無言でゼロへ落とします
        /// （壊れたデータに対する安全側フォールバックとしては正しい挙動です）。しかしこの
        /// 呼び出し元まで無言のままだと、「移行し忘れた巨大な値が突然ゼロになった」という
        /// 事故に誰も気付けません。ここで長さだけ検査し、1インスタンスにつき1度だけ知らせます。
        /// </summary>
        private void WarnIfLimbLengthMismatch(string fieldName, ulong[] limbs)
        {
            // 位置・拡大率の旧形式（Q95.32の2 limb）は同じ数値として読めるので、警告しません。
            if (limbs != null && limbs.Length == Omni.Logical.IntRaw.LegacyLimbCount)
            {
                return;
            }

            WarnIfLimbLengthMismatch(fieldName, limbs, Omni.Logical.Precision.LimbCount);
        }

        private void WarnIfLimbLengthMismatch(string fieldName, ulong[] limbs, int expectedLimbCount)
        {
            if (m_LimbLengthWarningShown || limbs == null ||
                limbs.Length == expectedLimbCount)
            {
                return;
            }

            m_LimbLengthWarningShown = true;
            Debug.LogWarning(
                OmniL10n.Tr(
                    "[Omni] '{0}''s '{1}' has {2} limbs but the current configuration expects {3}. " +
                    "It was read as zero because incompatible raw limb data is not converted. Verify " +
                    "that the saved asset and current bit width use the same configuration.",
                    name, fieldName, limbs.Length, expectedLimbCount),
                this);
        }

        /// <summary>
        /// UnityのSerializeFieldが保持するraw limb配列を、必要な場合だけ生成して更新します。
        /// 実行時の通常経路では既存配列へ書き込むため、Local TRS更新で配列割り当てを発生させません。
        /// </summary>
        private static bool CopySerializedRaw(
            ref ulong[] destination,
            in Omni.Logical.IntRaw source){
            if(destination==null||destination.Length!=Omni.Logical.Precision.LimbCount){
                destination=new ulong[Omni.Logical.Precision.LimbCount];
                source.TryCopyTo(destination);
                return true;
            }

            for(int i=0;i<destination.Length;i++){
                if(destination[i]!=source.GetLimb(i)){
                    source.TryCopyTo(destination);
                    return true;
                }
            }

            return false;
        }

        /// <summary>回転成分（128ビット）のraw limb配列を、必要な場合だけ生成して更新します。</summary>
        private static bool CopySerializedRaw(
            ref ulong[] destination,
            in Omni.Logical.IntRaw128 source){
            if(destination==null||destination.Length!=Omni.Logical.IntRaw128.LimbCount){
                destination=new ulong[Omni.Logical.IntRaw128.LimbCount];
                source.TryCopyTo(destination);
                return true;
            }

            for(int i=0;i<destination.Length;i++){
                if(destination[i]!=source.GetLimb(i)){
                    source.TryCopyTo(destination);
                    return true;
                }
            }

            return false;
        }

        private Omni.Logical.Position3 Position
        {
            get
            {
                WarnIfLimbLengthMismatch(nameof(m_PositionX), m_PositionX);
                WarnIfLimbLengthMismatch(nameof(m_PositionY), m_PositionY);
                WarnIfLimbLengthMismatch(nameof(m_PositionZ), m_PositionZ);
                return new Omni.Logical.Position3(new Omni.Logical.Vector3(
                    new Omni.Logical.Scalar(Omni.Logical.IntRaw.FromSerializedLimbs(m_PositionX)),
                    new Omni.Logical.Scalar(Omni.Logical.IntRaw.FromSerializedLimbs(m_PositionY)),
                    new Omni.Logical.Scalar(Omni.Logical.IntRaw.FromSerializedLimbs(m_PositionZ))));
            }
            set
            {
                Omni.Logical.Vector3 position=value.Value;
                bool changed=CopySerializedRaw(ref this.m_PositionX,position.X.Raw);
                changed|=CopySerializedRaw(ref this.m_PositionY,position.Y.Raw);
                changed|=CopySerializedRaw(ref this.m_PositionZ,position.Z.Raw);
                if(changed){
                    this.InvalidateCaches(positionOnly:true);
                }
            }
        }

        private Omni.Logical.Quaternion Rotation
        {
            get
            {
                WarnIfLimbLengthMismatch(nameof(m_RotationX), m_RotationX, Omni.Logical.IntRaw128.LimbCount);
                WarnIfLimbLengthMismatch(nameof(m_RotationY), m_RotationY, Omni.Logical.IntRaw128.LimbCount);
                WarnIfLimbLengthMismatch(nameof(m_RotationZ), m_RotationZ, Omni.Logical.IntRaw128.LimbCount);
                WarnIfLimbLengthMismatch(nameof(m_RotationW), m_RotationW, Omni.Logical.IntRaw128.LimbCount);
                return new Omni.Logical.Quaternion(
                    new Omni.Logical.RotationScalar(Omni.Logical.IntRaw128.FromLimbArray(m_RotationX)),
                    new Omni.Logical.RotationScalar(Omni.Logical.IntRaw128.FromLimbArray(m_RotationY)),
                    new Omni.Logical.RotationScalar(Omni.Logical.IntRaw128.FromLimbArray(m_RotationZ)),
                    new Omni.Logical.RotationScalar(Omni.Logical.IntRaw128.FromLimbArray(m_RotationW)));
            }
            set
            {
                bool changed=CopySerializedRaw(ref this.m_RotationX,value.X.Raw);
                changed|=CopySerializedRaw(ref this.m_RotationY,value.Y.Raw);
                changed|=CopySerializedRaw(ref this.m_RotationZ,value.Z.Raw);
                changed|=CopySerializedRaw(ref this.m_RotationW,value.W.Raw);
                if(changed){
                    this.InvalidateCaches();
                }
            }
        }

        private Omni.Logical.Vector3 Scale
        {
            get
            {
                WarnIfLimbLengthMismatch(nameof(m_ScaleX), m_ScaleX);
                WarnIfLimbLengthMismatch(nameof(m_ScaleY), m_ScaleY);
                WarnIfLimbLengthMismatch(nameof(m_ScaleZ), m_ScaleZ);
                return new Omni.Logical.Vector3(
                    new Omni.Logical.Scalar(Omni.Logical.IntRaw.FromSerializedLimbs(m_ScaleX)),
                    new Omni.Logical.Scalar(Omni.Logical.IntRaw.FromSerializedLimbs(m_ScaleY)),
                    new Omni.Logical.Scalar(Omni.Logical.IntRaw.FromSerializedLimbs(m_ScaleZ)));
            }
            set
            {
                bool changed=CopySerializedRaw(ref this.m_ScaleX,value.X.Raw);
                changed|=CopySerializedRaw(ref this.m_ScaleY,value.Y.Raw);
                changed|=CopySerializedRaw(ref this.m_ScaleZ,value.Z.Raw);
                if(changed){
                    this.InvalidateCaches();
                }
            }
        }

        /// <summary>
        /// 論理ローカル位置を、浮動小数へ変換せず固定小数点のまま取得・設定します。
        /// <see cref="LocalPosition"/> 自体が固定小数点の正本です。旧floatビューは存在せず、
        /// Inspector等でもこのAPIを使ってフル精度で編集・表示します。
        /// </summary>
        public Omni.Logical.Vector3 LocalPosition
        {
            get => Position.Value;
            set => Position = new Omni.Logical.Position3(value);
        }

        /// <summary>
        /// 論理ローカル回転を、浮動小数へ変換せず固定小数点のまま取得・設定します。
        /// 設定値は正規化して保持します。
        /// </summary>
        public Omni.Logical.Quaternion LocalRotation
        {
            get => Rotation;
            set => Rotation = Omni.Logical.Quaternion.TryNormalize(value, out Omni.Logical.Quaternion normalized)
                ? normalized
                : Omni.Logical.Quaternion.Identity;
        }

        /// <summary>
        /// 符号付きXYZ Scaleを、浮動小数へ変換せず固定小数点のまま取得・設定します。
        /// </summary>
        public Omni.Logical.Vector3 LocalScale
        {
            get => Scale;
            set => Scale = value;
        }

        /// <summary>
        /// ローカル論理姿勢をraw limbのまま保持する、Editor限定用途の退避値です。
        /// <para>
        /// 静止画撮影のように一時的な評価が複数回走る処理は、回転をfloatへ出して
        /// 再正規化すると保存済みrawの最下位bitを変え得ます。この値は正規化も
        /// float変換もせず、撮影前の正本をそのまま戻すために使います。
        /// </para>
        /// </summary>
        internal readonly struct RawLocalPose
        {
            internal readonly Omni.Logical.Vector3 Position;
            internal readonly Omni.Logical.Quaternion Rotation;
            internal readonly Omni.Logical.Vector3 Scale;

            internal RawLocalPose(
                in Omni.Logical.Vector3 position,
                in Omni.Logical.Quaternion rotation,
                in Omni.Logical.Vector3 scale)
            {
                Position = position;
                Rotation = rotation;
                Scale = scale;
            }
        }

        /// <summary>
        /// 現在のローカル論理姿勢をraw limbのまま退避します。
        /// GalaxyのEdit Mode静止画撮影が、撮影前のSceneデータを失わないために使用します。
        /// </summary>
        internal RawLocalPose CaptureRawLocalPose()
        {
            return new RawLocalPose(Position.Value, Rotation, Scale);
        }

        /// <summary>
        /// raw limbを正規化・float変換せずにローカル論理姿勢へ戻します。
        /// GalaxyのEdit Mode静止画撮影後、撮影前のSceneデータを完全に復元するために使用します。
        /// </summary>
        internal void RestoreRawLocalPose(in RawLocalPose pose)
        {
            bool changed = CopySerializedRaw(ref m_PositionX, pose.Position.X.Raw);
            changed |= CopySerializedRaw(ref m_PositionY, pose.Position.Y.Raw);
            changed |= CopySerializedRaw(ref m_PositionZ, pose.Position.Z.Raw);
            changed |= CopySerializedRaw(ref m_RotationX, pose.Rotation.X.Raw);
            changed |= CopySerializedRaw(ref m_RotationY, pose.Rotation.Y.Raw);
            changed |= CopySerializedRaw(ref m_RotationZ, pose.Rotation.Z.Raw);
            changed |= CopySerializedRaw(ref m_RotationW, pose.Rotation.W.Raw);
            changed |= CopySerializedRaw(ref m_ScaleX, pose.Scale.X.Raw);
            changed |= CopySerializedRaw(ref m_ScaleY, pose.Scale.Y.Raw);
            changed |= CopySerializedRaw(ref m_ScaleZ, pose.Scale.Z.Raw);
            if (changed)
            {
                InvalidateCaches();
            }

            // 撮影中に書いた有限proxyも、復元後の正本から同期し直します。
            SyncUnityTransform(checkInvariant: false);
        }

        /// <summary>
        /// 論理親を考慮したワールド論理値を、固定小数点のまま（浮動小数へ変換せず）取得します。
        /// カメラ相対差の計算を固定小数点精度のまま行うために使います。
        /// </summary>
        public bool TryGetWorld(
            out Omni.Logical.Position3 worldPosition,
            out Omni.Logical.Quaternion worldRotation,
            out Omni.Logical.Scalar worldScale)
        {
            worldScale = Omni.Logical.Scalar.One;
            if (!TryGetWorldTrs(
                    out worldPosition, out worldRotation, out Omni.Logical.Vector3 scale))
            {
                return false;
            }

            worldScale = MaxAbsolute(scale.X, MaxAbsolute(scale.Y, scale.Z));
            return true;
        }

        /// <summary>符号付きXYZ Scaleを含むワールド論理TRSを固定小数点のまま返します。</summary>
        public bool TryGetWorldTrs(
            out Omni.Logical.Position3 worldPosition,
            out Omni.Logical.Quaternion worldRotation,
            out Omni.Logical.Vector3 worldScale)
        {
            return TryGetWorldTrsInternal(
                0, out worldPosition, out worldRotation,
                out worldScale, out Omni.Logical.Matrix3x3 _);
        }

        /// <summary>
        /// 論理親を含むワールド位置と、回転・非均一Scale・Shearを保持する基底を返します。
        /// </summary>
        public bool TryGetWorldAffine(
            out Omni.Logical.Position3 worldPosition,
            out Omni.Logical.Matrix3x3 worldBasis)
        {
            return TryGetWorldCoreInternal(
                0, out worldPosition, out Omni.Logical.Quaternion _, out worldBasis);
        }

        /// <summary>
        /// ワールド論理TRSを固定小数点のまま設定します。
        /// 親のゼロScaleなどで逆変換できない場合は何も変更せず失敗します。
        /// </summary>
        public bool SetWorld(
            in Omni.Logical.Position3 worldPositionFixed,
            in Omni.Logical.Quaternion worldRotation,
            in Omni.Logical.Vector3 worldScaleFixed)
        {
            if (!Omni.Logical.Quaternion.TryNormalize(
                    worldRotation, out Omni.Logical.Quaternion worldRotationFixed))
            {
                return false;
            }

            if (!Omni.Logical.AffineMath.TryCreateBasis(
                    worldRotationFixed, worldScaleFixed, out Omni.Logical.Matrix3x3 worldBasis))
            {
                return false;
            }

            Omni.Logical.Transform parent = GetParent();
            if (parent == null)
            {
                Position = worldPositionFixed;
                Rotation = worldRotationFixed;
                Scale = worldScaleFixed;
                return true;
            }

            if (!parent.TryGetWorldCoreInternal(
                    0,
                    out Omni.Logical.Position3 parentPosition,
                    out Omni.Logical.Quaternion parentRotation,
                    out Omni.Logical.Matrix3x3 parentBasis) ||
                !parentBasis.TryInverse(out Omni.Logical.Matrix3x3 inverseParentBasis))
            {
                return false;
            }

            if (!Omni.Logical.Quaternion.TryConjugate(parentRotation, out Omni.Logical.Quaternion inverseParentRotation) ||
                !Omni.Logical.Vector3.TrySubtract(worldPositionFixed.Value, parentPosition.Value, out Omni.Logical.Vector3 relative) ||
                !Omni.Logical.Matrix3x3.TryMultiplyVector(inverseParentBasis, relative, out Omni.Logical.Vector3 localPositionVec) ||
                !Omni.Logical.Quaternion.TryMultiply(inverseParentRotation, worldRotationFixed, out Omni.Logical.Quaternion localRotationFixed) ||
                !Omni.Logical.Matrix3x3.TryMultiply(
                    inverseParentBasis, worldBasis, out Omni.Logical.Matrix3x3 localBasis) ||
                !Omni.Logical.AffineMath.TryDecomposeBasis(
                    localBasis, localRotationFixed, out localRotationFixed, out Omni.Logical.Vector3 localScaleFixed))
            {
                return false;
            }

            Position = new Omni.Logical.Position3(localPositionVec);
            Rotation = localRotationFixed;
            Scale = localScaleFixed;
            return true;
        }

        /// <summary>
        /// 固定小数点のワールド差分をローカル論理位置へ変換して加算します。
        /// 巨大な絶対位置を浮動小数へ出さないため、Radialギズモの微小移動に使用します。
        /// </summary>
        public bool TranslateWorld(in Omni.Logical.Vector3 worldDelta)
        {
            Omni.Logical.Vector3 localDelta = worldDelta;
            Omni.Logical.Transform parent = GetParent();
            if (parent != null)
            {
                if (!parent.TryGetWorldAffine(
                        out Omni.Logical.Position3 _, out Omni.Logical.Matrix3x3 parentBasis) ||
                    !parentBasis.TryInverse(out Omni.Logical.Matrix3x3 inverseParentBasis) ||
                    !Omni.Logical.Matrix3x3.TryMultiplyVector(
                        inverseParentBasis, worldDelta, out localDelta))
                {
                    return false;
                }
            }

            if (!Omni.Logical.Vector3.TryAdd(
                    Position.Value, localDelta, out Omni.Logical.Vector3 moved))
            {
                return false;
            }

            Position = new Omni.Logical.Position3(moved);
            return true;
        }

        /// <summary>
        /// Unity Transformのローカル姿勢全体を論理値へ取り込みます。
        /// </summary>
        public bool CaptureFromTransform(global::UnityEngine.Transform source)
            => CaptureLocalPose(source, changedOnly: false);

        private bool CaptureLocalPose(global::UnityEngine.Transform source, bool changedOnly)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            global::UnityEngine.Vector3 position = source.localPosition;
            global::UnityEngine.Vector3 scale = source.localScale;
            global::UnityEngine.Quaternion rotation = source.localRotation;
            if (!Omni.Logical.Scalar.TryFromFloat(position.x, out Omni.Logical.Scalar px) ||
                !Omni.Logical.Scalar.TryFromFloat(position.y, out Omni.Logical.Scalar py) ||
                !Omni.Logical.Scalar.TryFromFloat(position.z, out Omni.Logical.Scalar pz) ||
                !Omni.Logical.Scalar.TryFromFloat(scale.x, out Omni.Logical.Scalar sx) ||
                !Omni.Logical.Scalar.TryFromFloat(scale.y, out Omni.Logical.Scalar sy) ||
                !Omni.Logical.Scalar.TryFromFloat(scale.z, out Omni.Logical.Scalar sz) ||
                !TryNormalize(rotation, out global::UnityEngine.Quaternion normalized) ||
                !TryQuaternionFromNormalizedQuaternion(normalized, out Omni.Logical.Quaternion logicalRotation))
            {
                return false;
            }

#if UNITY_EDITOR
            // 直前に Unity へ書いた float と同じ軸は、編集前の固定小数点値を保つ。
            if (changedOnly)
            {
                var previous = CaptureRawLocalPose();
                if (position.x == m_LastWrittenPosition.x) px = previous.Position.X;
                if (position.y == m_LastWrittenPosition.y) py = previous.Position.Y;
                if (position.z == m_LastWrittenPosition.z) pz = previous.Position.Z;
                if (scale.x == m_LastWrittenScale.x) sx = previous.Scale.X;
                if (scale.y == m_LastWrittenScale.y) sy = previous.Scale.Y;
                if (scale.z == m_LastWrittenScale.z) sz = previous.Scale.Z;
                if (rotation.Equals(m_LastWrittenRotation)) logicalRotation = previous.Rotation;
            }
#endif
            Position = new Omni.Logical.Position3(new Omni.Logical.Vector3(px, py, pz));
            Rotation = logicalRotation;
            Scale = new Omni.Logical.Vector3(sx, sy, sz);
            return true;
        }

        /// <summary>
        /// ローカル論理姿勢（<see cref="LocalPosition"/>・<see cref="LocalScale"/>、
        /// camera-relative Radialの減算は行いません——ローカル値はそもそもOrigin非依存です）をUnity
        /// Transformへ書き出します。安全域（<see cref="Omni.Logical.PhysicalSafety.Limit"/>）を超える
        /// 対象は、Unityネイティブが破綻する限界（<see cref="WorldPoseNativeLimit"/>）までは
        /// 精度を落とした実値を、それを超える場合は有限な代理値（プレースホルダ）を書きます。
        /// ただしRadial Cameraは、論理位置が安全域外ならcamera-relative描画の正本を
        /// <see cref="RadialCamera"/>へ残し、Unity native Cameraの位置だけを原点へ固定します。
        /// 巨大なnative Camera位置をUnityのmouse ray・UI・cullingへ渡さないためです。
        /// このLogicalTransformの唯一の正当な書き手です
        /// （他に書き手がいないことをOnEnableのチェックとウォッチドッグで検査しています）。
        /// </summary>
        public void SyncUnityTransform()
        {
            SyncUnityTransform(checkInvariant: true);
        }

        /// <summary>
        /// <paramref name="checkInvariant"/>にfalseを渡すと、<see cref="CheckSingleWriterInvariant"/>を
        /// スキップします。Edit Modeでのドラッグによるローカル姿勢の変更を
        /// 取り込んだ直後の呼び出しなど、差分があることを承知の上で意図的に同期する場合に使います。
        /// </summary>
        private void SyncUnityTransform(bool checkInvariant)
        {
            bool wrote = false;
            if(!TryGetUnityLocalPose(
                    clampToFinite: true,
                    out global::UnityEngine.Vector3 localPosition,
                    out global::UnityEngine.Quaternion localRotation,
                    out global::UnityEngine.Vector3 localScale,
                    out bool wasClamped))
            {
                return;
            }

            bool requiresProxy = !IsWithinPhysicalSafety(localPosition) ||
                !IsWithinPhysicalSafety(localScale);
            bool requiresPlaceholder=wasClamped;
            // 親子合成を一度だけ解決し、二つの安全上限の判定と、代理の祖先の補正で同じワールド姿勢を再利用します。
            bool hasWorldPose=false;
            Omni.Logical.Position3 worldPosition=default;
            Omni.Logical.Matrix3x3 worldBasis=default;
            if(!requiresProxy||!requiresPlaceholder)
            {
                hasWorldPose=TryGetWorldAffine(out worldPosition,out worldBasis);
                if(!requiresProxy)
                {
                    requiresProxy=!hasWorldPose||
                        !IsWorldPoseWithinPhysicalSafety(worldPosition,worldBasis);
                }

                if(!requiresPlaceholder)
                {
                    requiresPlaceholder=!hasWorldPose||
                        !IsWorldPoseWithinNativeLimit(worldPosition,worldBasis);
                }
            }
            bool proxyClassificationChanged=
                m_PoseNeutralizedForFiniteProxy!=requiresProxy||
                m_TransformIsPlaceholder!=requiresPlaceholder;
            m_PoseNeutralizedForFiniteProxy = requiresProxy;
            m_TransformIsPlaceholder = requiresPlaceholder;
            if (requiresProxy && m_HasPresentationPlaceholder &&
                TryGetPresentationPlaceholderLocal(
                    out global::UnityEngine.Vector3 placeholderPosition,
                    out global::UnityEngine.Vector3 placeholderScale))
            {
                // 描画系が代理の値で対象を識別する場合（原点から遠い VFX）。Unity Transform は正本ではないので、
                // 位置と倍率は描画系の指定に従い、回転だけ論理姿勢を保ちます。
                localPosition = placeholderPosition;
                localScale = placeholderScale;
            }
            else if (requiresPlaceholder)
            {
                // Unity Transformが有限な姿勢すら保てない場合だけ、中立の有限代理値を使います。
                // 物理安全域を超えただけの対象は、上のrequiresProxyで正本から外しつつ、
                // ここではfloatへ狭小化した実値を維持します。
                localPosition = global::UnityEngine.Vector3.zero;
                localScale = global::UnityEngine.Vector3.one;
            }
            else if (requiresProxy &&
                     TryGetComponent(out Camera _) &&
                     TryGetComponent(out RadialCamera _))
            {
                // Radial描画はLogicalTransformの論理Camera位置からcamera-relative座標を
                // 構築します。native Cameraの巨大な平行移動は描画に不要で、Unity内部の
                // Camera.ScreenPointToRayを破綻させるため原点proxyへ分離します。
                // rotationはnative view行列にも必要なのでlocalRotationは維持します。
                localPosition = global::UnityEngine.Vector3.zero;
            }
            else if (hasWorldPose && HasPlaceholderAncestor() &&
                     TryGetUnityLocalFromWorld(worldPosition, worldBasis,
                         out global::UnityEngine.Vector3 compensatedPosition,
                         out global::UnityEngine.Vector3 compensatedScale))
            {
                // 祖先が中立の代理値(原点・倍率 1)に置き換わっていると、論理ローカル値をそのまま書くと、
                // Unity のワールド姿勢が論理のワールド姿勢から祖先の分だけずれます(祖先が原点から遠いほど大きくずれ、
                // Unity の境界の上限を超えて Invalid worldAABB になる)。自分のワールド姿勢が有限で上限に収まる間は、
                // 実際の Unity の親に対して論理のワールド姿勢になる局所値を書きます(回転は祖先も論理値のまま)。
                localPosition = compensatedPosition;
                localScale = compensatedScale;
            }

            if (proxyClassificationChanged)
            {
                // 収集結果は「proxyが必要か」「native placeholderが必要か」が
                // 遷移したときだけ変わります。安全域外の位置・回転が毎frame変わっても、
                // Logical revisionとBRG instance dataが追従するため全Renderer再収集は不要です。
                CollectionsChanged?.Invoke();
            }
#if UNITY_EDITOR || UNITY_ENABLE_CHECKS
            if (checkInvariant)
            {
                CheckSingleWriterInvariant();
            }
#endif

            // 値が既に一致していれば書きません。Transformはネイティブオブジェクトなので、
            // 同じ値を書いてもシーンがdirtyになります。OnValidateとOnEnableはUndo/Redoの直後にも
            // 呼ばれるため、無条件に書くとUndoがせっかく戻した未保存フラグを立て直してしまいます。
            if (!HasExactUnityLocalPose(
                    transform,
                    localPosition,
                    localRotation,
                    localScale))
            {
                transform.SetLocalPositionAndRotation(localPosition, localRotation);
                transform.localScale = localScale;
                wrote = true;
            }

#if UNITY_EDITOR || UNITY_ENABLE_CHECKS
            // 書き込みを省いた場合も必ず記録します。m_LastWritten*は非シリアライズのためUndoでは
            // 巻き戻らず、古いままだとUpdate()の監視が「Sceneビューでドラッグされた」と誤認して
            // 編集していない軸までfloat精度で取り込んでしまいます。
            RecordWrittenPose();
#endif

            // 代理値の祖先の下では、子の Unity の局所値は親の実際の Unity 姿勢に対して補正した値です。
            // 自分の Unity 姿勢か代理値の分類が変わったら、子を書き直して論理のワールド姿勢に合わせます(同期の順番によらない。値が変わらなければ止まる)。
            if (proxyClassificationChanged || (wrote && (m_TransformIsPlaceholder || m_HasPresentationPlaceholder || HasPlaceholderAncestor())))
            {
                for (int i = 0; i < transform.childCount; i++)
                {
                    if (transform.GetChild(i).TryGetComponent(out Omni.Logical.Transform child))
                    {
                        child.SyncUnityTransform(checkInvariant: false);
                    }
                }
            }
        }

        /// <summary>
        /// 直近の<see cref="SyncUnityTransform()"/>が、安全域(<see cref="Omni.Logical.PhysicalSafety.Limit"/>)を
        /// 超えたためUnity Transformを論理姿勢の正本として扱えない状態にした場合にtrueです。
        /// <para>
        /// この状態では Unity Transform の値は精度を落とした写し、Radial Camera用の
        /// camera-relative原点proxy、または表現不能なプレースホルダのいずれかであり、
        /// どの場合も論理姿勢の正本ではありません。位置しきい値の判定や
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
        /// Transformには安全域(<see cref="Omni.Logical.PhysicalSafety.Limit"/>)は超えているものの
        /// <see cref="WorldPoseNativeLimit"/>には収まる、精度を落とした実値または
        /// Radial Camera用のcamera-relative原点proxyが入っています。
        /// </para>
        /// </summary>
        public bool IsUnityTransformPlaceholder => m_TransformIsPlaceholder;

        /// <summary>描画系が代理の world 位置を指定しているか（<see cref="SetPresentationPlaceholder"/>）。</summary>
        internal bool HasPresentationPlaceholder => m_HasPresentationPlaceholder;

        /// <summary>
        /// 安全域外の間、代理の Unity Transform の world 位置を <paramref name="worldPosition"/>、world 倍率を 1 にします
        /// （回転は論理姿勢のまま）。描画系が代理の値で対象を識別するための入口で、論理姿勢は変えません。
        /// 安全域内の対象には効きません（通常どおり実値を書きます）。
        /// </summary>
        internal void SetPresentationPlaceholder(global::UnityEngine.Vector3 worldPosition)
        {
            // 既存VFX等のlegacy writerを優先します。opt-in ownerは失効を観測して退きます。
            m_PresentationPlaceholderOwner = null;
            if (m_HasPresentationPlaceholder && m_PresentationPlaceholderWorldPosition == worldPosition &&
                IsPresentationPlaceholderApplied())
            {
                return;
            }
            m_HasPresentationPlaceholder = true;
            m_PresentationPlaceholderWorldPosition = worldPosition;
            SyncUnityTransform(checkInvariant: false);
        }

        /// <summary>他のpresentation ownerを奪わず、専用表示rootの所有権を取得または維持します。</summary>
        internal bool TryAcquirePresentationPlaceholder(object owner, global::UnityEngine.Vector3 worldPosition)
        {
            if (owner == null || m_HasPresentationPlaceholder &&
                !ReferenceEquals(m_PresentationPlaceholderOwner, owner)) return false;
            SetPresentationPlaceholder(worldPosition);
            m_PresentationPlaceholderOwner = owner;
            return true;
        }

        /// <summary>指定ownerが現在のpresentationを所有しているかを返します。</summary>
        internal bool IsPresentationPlaceholderOwnedBy(object owner) =>
            owner != null && m_HasPresentationPlaceholder && ReferenceEquals(m_PresentationPlaceholderOwner, owner);

        /// <summary>取得したownerだけがpresentationを解放します。後から来たlegacy writerには作用しません。</summary>
        internal bool TryReleasePresentationPlaceholder(object owner)
        {
            if (!IsPresentationPlaceholderOwnedBy(owner)) return false;
            ClearPresentationPlaceholder();
            return true;
        }

        /// <summary><see cref="SetPresentationPlaceholder"/> を解除し、通常の代理値へ戻します。</summary>
        internal void ClearPresentationPlaceholder()
        {
            m_PresentationPlaceholderOwner = null;
            if (!m_HasPresentationPlaceholder)
            {
                return;
            }
            m_HasPresentationPlaceholder = false;
            if (this != null)
            {
                SyncUnityTransform(checkInvariant: false);
            }
        }

        /// <summary>
        /// 指定した代理の world 位置が今の Unity Transform に入っているか。親の Unity Transform が後から動くと
        /// 外れるので、描画系は使う前にこれで確かめ、外れていれば <see cref="SetPresentationPlaceholder"/> で書き直します。
        /// </summary>
        internal bool IsPresentationPlaceholderApplied()
        {
            if (!m_HasPresentationPlaceholder || !m_PoseNeutralizedForFiniteProxy)
            {
                return false;
            }
            global::UnityEngine.Vector3 delta = transform.position - m_PresentationPlaceholderWorldPosition;
            global::UnityEngine.Vector3 scale = transform.lossyScale;
            return delta.sqrMagnitude <= PresentationPlaceholderTolerance * PresentationPlaceholderTolerance &&
                Mathf.Abs(scale.x - 1.0f) <= 1e-3f && Mathf.Abs(scale.y - 1.0f) <= 1e-3f &&
                Mathf.Abs(scale.z - 1.0f) <= 1e-3f;
        }

        /// <summary>代理の world 位置の許容差（m）。描画系は、これより十分大きい間隔で値を割り当てます。</summary>
        internal const float PresentationPlaceholderTolerance = 0.001f;

        /// <summary>論理の祖先のどれかが、Unity Transform を中立の代理値または描画系の代理値に置き換えているか。</summary>
        private bool HasPlaceholderAncestor()
        {
            int depth = 0;
            for (Omni.Logical.Transform ancestor = GetParent(); ancestor != null && depth < MaxHierarchyDepth;
                 ancestor = ancestor.GetParent(), depth++)
            {
                if (ancestor.m_TransformIsPlaceholder || ancestor.m_HasPresentationPlaceholder)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 論理のワールド姿勢(位置と各軸の倍率)を、実際の Unity の親に対する局所値へ変換します。
        /// 親の Unity の回転は論理の回転と同じ(代理値は位置と倍率だけを置き換える)ことを前提にします。
        /// </summary>
        private bool TryGetUnityLocalFromWorld(
            in Omni.Logical.Position3 worldPosition, in Omni.Logical.Matrix3x3 worldBasis,
            out global::UnityEngine.Vector3 localPosition, out global::UnityEngine.Vector3 localScale)
        {
            localPosition = global::UnityEngine.Vector3.zero;
            localScale = global::UnityEngine.Vector3.one;
            if (!worldPosition.Value.X.TryToFloat(out float wx) || !worldPosition.Value.Y.TryToFloat(out float wy) ||
                !worldPosition.Value.Z.TryToFloat(out float wz) ||
                !TryColumnLength(worldBasis.M00, worldBasis.M10, worldBasis.M20, out float sx) ||
                !TryColumnLength(worldBasis.M01, worldBasis.M11, worldBasis.M21, out float sy) ||
                !TryColumnLength(worldBasis.M02, worldBasis.M12, worldBasis.M22, out float sz))
            {
                return false;
            }

            global::UnityEngine.Vector3 world = new global::UnityEngine.Vector3(wx, wy, wz);
            global::UnityEngine.Transform parent = transform.parent;
            if (parent == null)
            {
                localPosition = world;
                localScale = new global::UnityEngine.Vector3(sx, sy, sz);
            }
            else
            {
                global::UnityEngine.Vector3 parentScale = parent.lossyScale;
                localPosition = parent.InverseTransformPoint(world);
                localScale = new global::UnityEngine.Vector3(sx / parentScale.x, sy / parentScale.y, sz / parentScale.z);
            }
            return IsFinite(localPosition) && IsFinite(localScale);
        }

        private static bool TryColumnLength(
            in Omni.Logical.Scalar x, in Omni.Logical.Scalar y, in Omni.Logical.Scalar z, out float length)
        {
            length = 0.0f;
            if (!x.TryToFloat(out float fx) || !y.TryToFloat(out float fy) || !z.TryToFloat(out float fz))
            {
                return false;
            }
            double value = System.Math.Sqrt((double)fx * fx + (double)fy * fy + (double)fz * fz);
            length = (float)value;
            return double.IsFinite(value) && length > 0.0f;
        }

        private bool TryGetPresentationPlaceholderLocal(
            out global::UnityEngine.Vector3 localPosition,
            out global::UnityEngine.Vector3 localScale)
        {
            global::UnityEngine.Transform parent = transform.parent;
            if (parent == null)
            {
                localPosition = m_PresentationPlaceholderWorldPosition;
                localScale = global::UnityEngine.Vector3.one;
                return true;
            }

            global::UnityEngine.Vector3 parentScale = parent.lossyScale;
            localPosition = parent.InverseTransformPoint(m_PresentationPlaceholderWorldPosition);
            localScale = new global::UnityEngine.Vector3(
                1.0f / parentScale.x, 1.0f / parentScale.y, 1.0f / parentScale.z);
            return float.IsFinite(localPosition.x) && float.IsFinite(localPosition.y) &&
                float.IsFinite(localPosition.z) && float.IsFinite(localScale.x) &&
                float.IsFinite(localScale.y) && float.IsFinite(localScale.z);
        }

        private static bool IsWithinPhysicalSafety(global::UnityEngine.Vector3 value)
        {
            float limit=Omni.Logical.PhysicalSafety.Limit;
            return float.IsFinite(value.x)&&float.IsFinite(value.y)&&float.IsFinite(value.z)&&
                Mathf.Abs(value.x)<=limit&&Mathf.Abs(value.y)<=limit&&Mathf.Abs(value.z)<=limit;
        }

        /// <summary>
        /// Unityの通常Transformへ置ける範囲かをLogical値だけで判定します。
        /// 解決不能や境界不明は安全側として有限プロキシへ倒します。
        /// </summary>
        private bool IsWorldPoseWithinPhysicalSafety()
        {
            return IsWorldPoseWithinLimit(Omni.Logical.PhysicalSafety.Limit);
        }

        private static bool IsWorldPoseWithinPhysicalSafety(
            in Omni.Logical.Position3 position,in Omni.Logical.Matrix3x3 basis)
        {
            return IsWorldPoseWithinLimit(position,basis,Omni.Logical.PhysicalSafety.Limit);
        }

        /// <summary>
        /// Logicalワールド姿勢が指定した有限上限へ収まるかをLogical比較だけで判定します。
        /// </summary>
        private bool IsWorldPoseWithinNativeLimit()
        {
            return IsWorldPoseWithinLimit(WorldPoseNativeLimit);
        }

        private static bool IsWorldPoseWithinNativeLimit(
            in Omni.Logical.Position3 position,in Omni.Logical.Matrix3x3 basis)
        {
            return IsWorldPoseWithinLimit(position,basis,WorldPoseNativeLimit);
        }

        private bool IsWorldPoseWithinLimit(float limitValue)
        {
            if(!TryGetWorldAffine(
                    out Omni.Logical.Position3 position,out Omni.Logical.Matrix3x3 basis))
            {
                return false;
            }

            return IsWorldPoseWithinLimit(position,basis,limitValue);
        }

        /// <summary>
        /// 解決済みのLogicalワールド姿勢を指定上限と比較します。解決の失敗は呼び出し側で
        /// 安全側へ倒すため、このメソッドではLogical比較だけを行います。
        /// </summary>
        private static bool IsWorldPoseWithinLimit(
            in Omni.Logical.Position3 position,in Omni.Logical.Matrix3x3 basis,float limitValue)
        {
            if(!Omni.Logical.Scalar.TryFromFloat(limitValue,out Omni.Logical.Scalar limit))
            {
                return false;
            }

            return IsWithinSafety(position.Value.X,limit)&&
                IsWithinSafety(position.Value.Y,limit)&&
                IsWithinSafety(position.Value.Z,limit)&&
                IsWithinSafety(basis.M00,limit)&&IsWithinSafety(basis.M01,limit)&&
                IsWithinSafety(basis.M02,limit)&&IsWithinSafety(basis.M10,limit)&&
                IsWithinSafety(basis.M11,limit)&&IsWithinSafety(basis.M12,limit)&&
                IsWithinSafety(basis.M20,limit)&&IsWithinSafety(basis.M21,limit)&&
                IsWithinSafety(basis.M22,limit);
        }

        private static bool IsWithinSafety(in Omni.Logical.Scalar value, in Omni.Logical.Scalar limit)
        {
            return Absolute(value) <= limit;
        }

#if UNITY_EDITOR || UNITY_ENABLE_CHECKS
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

            if (!HasExactUnityLocalPose(
                    transform,
                    m_LastWrittenPosition,
                    m_LastWrittenRotation,
                    m_LastWrittenScale))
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
            out global::UnityEngine.Vector3 position,
            out global::UnityEngine.Quaternion rotation,
            out global::UnityEngine.Vector3 scale,
            out bool wasClamped)
        {
            // 正本(Local*)からこのメソッド内だけでUnity境界(float)へ狭小化します。
            // 狭小化はこのUnity境界だけで行い、旧floatビューは使用しません。
            Omni.Logical.Vector3 logicalPosition = LocalPosition;
            Omni.Logical.Vector3 logicalScale = LocalScale;
            position = global::UnityEngine.Vector3.zero;
            rotation = global::UnityEngine.Quaternion.identity;
            scale = global::UnityEngine.Vector3.one;
            wasClamped = false;

            if (!TryConvertToFloat(logicalPosition.X, clampToFinite, ref wasClamped, out float px) ||
                !TryConvertToFloat(logicalPosition.Y, clampToFinite, ref wasClamped, out float py) ||
                !TryConvertToFloat(logicalPosition.Z, clampToFinite, ref wasClamped, out float pz) ||
                !TryConvertToFloat(logicalScale.X, clampToFinite, ref wasClamped, out float sx) ||
                !TryConvertToFloat(logicalScale.Y, clampToFinite, ref wasClamped, out float sy) ||
                !TryConvertToFloat(logicalScale.Z, clampToFinite, ref wasClamped, out float sz))
            {
                return false;
            }

            position = new global::UnityEngine.Vector3(px, py, pz);
            scale = new global::UnityEngine.Vector3(sx, sy, sz);

            Omni.Logical.Quaternion logicalRotation = LocalRotation;
            if (!logicalRotation.X.TryToFloat(out float rx) || !logicalRotation.Y.TryToFloat(out float ry) ||
                !logicalRotation.Z.TryToFloat(out float rz) || !logicalRotation.W.TryToFloat(out float rw))
            {
                return false;
            }

            rotation = new global::UnityEngine.Quaternion(rx, ry, rz, rw);
            return IsFinite(position) && IsFinite(scale);
        }

        /// <summary>
        /// このLogicalTransformが仕様上禁止されたUnity Hierarchy配置
        /// （LogicalTransform → 通常Transform → LogicalTransformの再開）にあるかどうかを判定します。
        /// </summary>
        public bool IsInForbiddenHierarchyPlacement()
        {
            return !Omni.Logical.TransformHierarchy.IsValid(this, out _);
        }

        /// <summary>
        /// 現在の論理ローカルTRSを有限なUnity Transformへlossy Bakeします。
        /// float範囲外なら何も変更せず失敗します。
        /// </summary>
        public bool TryBakeToUnityTransformLossy(out Omni.Logical.DetachResult result)
        {
            if (!TryGetUnityLocalPose(
                    clampToFinite: false,
                    out global::UnityEngine.Vector3 localPosition,
                    out global::UnityEngine.Quaternion localRotation,
                    out global::UnityEngine.Vector3 localScale,
                    out bool _))
            {
                result = new Omni.Logical.DetachResult(
                    Omni.Logical.DetachStatus.FloatRangeExceeded, string.Empty);
                return false;
            }

            transform.SetLocalPositionAndRotation(localPosition, localRotation);
            transform.localScale = localScale;
#if UNITY_EDITOR || UNITY_ENABLE_CHECKS
            RecordWrittenPose();
#endif
            result = new Omni.Logical.DetachResult(Omni.Logical.DetachStatus.Success, string.Empty);
            return true;
        }

        /// <summary>
        /// LogicalTransformを通常Unity TransformへBakeしてから削除します。
        /// 直接のLogical子は1段上へ昇格し、現在のワールド論理姿勢を維持します。
        /// </summary>
        public bool TryDetach(out Omni.Logical.DetachResult result)
        {
            if (this == null)
            {
                result = new Omni.Logical.DetachResult(
                    Omni.Logical.DetachStatus.AlreadyDetached, string.Empty);
                return false;
            }

            if (IsInForbiddenHierarchyPlacement())
            {
                result = new Omni.Logical.DetachResult(
                    Omni.Logical.DetachStatus.InvalidHierarchy, string.Empty);
                return false;
            }

            if (!TryCaptureDirectChildren(out DirectChildSnapshot[] children))
            {
                result = new Omni.Logical.DetachResult(
                    Omni.Logical.DetachStatus.ConversionFailed, string.Empty);
                return false;
            }

            global::UnityEngine.Vector3 previousLocalPosition = transform.localPosition;
            global::UnityEngine.Quaternion previousLocalRotation = transform.localRotation;
            global::UnityEngine.Vector3 previousLocalScale = transform.localScale;
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                UnityEditor.Undo.RecordObject(transform, "Detach Logical global::UnityEngine.Transform");
            }
#endif
            if (!TryBakeToUnityTransformLossy(out result))
            {
                return false;
            }

            if (!TryPromoteDirectChildren(children))
            {
                transform.SetLocalPositionAndRotation(previousLocalPosition, previousLocalRotation);
                transform.localScale = previousLocalScale;
                result = new Omni.Logical.DetachResult(
                    Omni.Logical.DetachStatus.SingularParent, string.Empty);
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
            result = new Omni.Logical.DetachResult(Omni.Logical.DetachStatus.Success, string.Empty);
            return true;
        }

        private readonly struct DirectChildSnapshot
        {
            internal readonly Omni.Logical.Transform Child;
            internal readonly Omni.Logical.Position3 Position;
            internal readonly Omni.Logical.Quaternion Rotation;
            internal readonly Omni.Logical.Vector3 Scale;
            internal readonly Omni.Logical.Vector3 LocalPosition;
            internal readonly Omni.Logical.Quaternion LocalRotation;
            internal readonly Omni.Logical.Vector3 LocalScale;

            internal DirectChildSnapshot(
                Omni.Logical.Transform child,
                in Omni.Logical.Position3 position,
                in Omni.Logical.Quaternion rotation,
                in Omni.Logical.Vector3 scale)
            {
                Child = child;
                Position = position;
                Rotation = rotation;
                Scale = scale;
                LocalPosition = child.LocalPosition;
                LocalRotation = child.LocalRotation;
                LocalScale = child.LocalScale;
            }
        }

        private bool TryCaptureDirectChildren(out DirectChildSnapshot[] snapshots)
        {
            var children = new System.Collections.Generic.List<DirectChildSnapshot>();
            foreach (global::UnityEngine.Transform childTransform in transform)
            {
                if (!childTransform.TryGetComponent(out Omni.Logical.Transform child))
                {
                    continue;
                }

                if (!child.TryGetWorldTrs(
                        out Omni.Logical.Position3 position,
                        out Omni.Logical.Quaternion rotation,
                        out Omni.Logical.Vector3 scale))
                {
                    snapshots = Array.Empty<DirectChildSnapshot>();
                    return false;
                }

                children.Add(new DirectChildSnapshot(child, position, rotation, scale));
            }

            snapshots = children.ToArray();
            return true;
        }

        private bool TryPromoteDirectChildren(DirectChildSnapshot[] snapshots)
        {
            global::UnityEngine.Transform newParent = transform.parent;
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
                        snapshot.Child.transform, newParent, "Detach Logical global::UnityEngine.Transform");
                    UnityEditor.Undo.RecordObject(snapshot.Child, "Detach Logical global::UnityEngine.Transform");
                }
                else
#endif
                {
                    snapshot.Child.transform.SetParent(newParent, false);
                }
                NotifyCollectionsChanged();
                if (!snapshot.Child.SetWorld(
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
            snapshot.Child.LocalPosition = snapshot.LocalPosition;
            snapshot.Child.LocalRotation = snapshot.LocalRotation;
            snapshot.Child.LocalScale = snapshot.LocalScale;
            snapshot.Child.SyncUnityTransform();
            NotifyCollectionsChanged();
        }

        private void InitializeFromTransform()
        {
            Position = Omni.Logical.Position3.Zero;
            Rotation = Omni.Logical.Quaternion.Identity;
            Scale = Omni.Logical.Vector3.One;
            CaptureFromTransform(transform);
            m_HasInitialPose = true;
        }

        /// <inheritdoc/>
        public void OnBeforeSerialize()
        {
        }

        /// <inheritdoc/>
        public void OnAfterDeserialize()
        {
            m_HasInitialPose = true;
            m_PendingDeserialization = true;
            // Hot Reloadはprivateな有効フラグも復元しますが、readonlyなLogical値の
            // 派生キャッシュは復元しません。再計算前の値を安全域判定へ渡さないよう、
            // serialization callbackではUnity APIや通知を呼ばず有効性だけを落とします。
            m_HasWorldCoreCache = false;
            m_HasWorldScaleCache = false;
            m_HasParentCache = false;
        }

        private void OnEnable()
        {
            if (!m_HasInitialPose)
            {
                InitializeFromTransform();
            }
            else if (m_PendingDeserialization)
            {
                SanitizeSerializedValues();
                m_PendingDeserialization = false;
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

        // 上の名前を持つ部品の型(読み込まれているアセンブリから、最初に使うときに 1 回だけ探す)。
        // Domain Reload で static は作り直されるので、読み込むアセンブリが変わっても探し直される。
        private static Type[] s_ConflictingCinemachineTypes;

        private static Type[] ResolveConflictingCinemachineTypes()
        {
            if (s_ConflictingCinemachineTypes != null)
            {
                return s_ConflictingCinemachineTypes;
            }

            var found = new List<Type>();
            foreach (System.Reflection.Assembly assembly in UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies())
            {
                // 全アセンブリの型を調べると最初の 1 回が重いので、Cinemachine のアセンブリ(Unity.Cinemachine など)だけを調べる。
                if (assembly.GetName().Name.IndexOf("Cinemachine", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                Type[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (System.Reflection.ReflectionTypeLoadException exception)
                {
                    types = exception.Types;
                }

                foreach (Type type in types)
                {
                    if (type == null || !typeof(Component).IsAssignableFrom(type) ||
                        Array.IndexOf(s_ConflictingCinemachineComponentNames, type.Name) < 0)
                    {
                        continue;
                    }

                    found.Add(type);
                }
            }

            s_ConflictingCinemachineTypes = found.ToArray();
            return s_ConflictingCinemachineTypes;
        }

        /// <summary>
        /// 同じGameObjectに、Transformを独自に書き換える既知のコンポーネント
        /// （CinemachineBrain/vcam・CharacterController・非kinematic Rigidbody）が
        /// 同居していないかを確認します。「1つのTransformには書き手が1人だけ」という
        /// 不変条件が壊れる代表的な構成を、症状が出る前に検出するためのものです。
        /// </summary>
        private void WarnIfConflictingWriterPresent()
        {
            // 型参照ではなく名前で調べています。このアセンブリ(Radial.Runtime)は
            // Cinemachineに依存させない設計方針のためです。名前から型を探すのは最初の 1 回だけにします
            // (GetComponent(string) は呼ぶたびに名前から型を探し直し、森の木を作るフレームで有効化が 1 本約 0.1 ms かかった。2026-11-22)。
            Type[] conflictingTypes = ResolveConflictingCinemachineTypes();
            for (int index = 0; index < conflictingTypes.Length; index++)
            {
                string componentName = conflictingTypes[index].Name;
                if (GetComponent(conflictingTypes[index]) != null)
                {
                    Debug.LogError(
                        OmniL10n.Tr(
                            "[Omni] '{0}' has both LogicalTransform and {1}. Both try to become the " +
                            "writer of the Transform, so they conflict. Do not attach LogicalTransform " +
                            "to a camera whose Transform is written by {1}.",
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
            // 有効/無効の変更に伴い、階層キャッシュと収集結果の再評価を要求します。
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
            GetParent();
        }

        /// <summary>
        /// この <see cref="Omni.Logical.Transform"/> を収集しているシステムへ、一覧の作り直しを促します。
        /// </summary>
        private void NotifyCollectionsChanged()
        {
            // 有効・無効・親替えはいずれも論理親の解決結果を変えうるので、
            // 階層キャッシュもここで失効させます。
            InvalidateHierarchyCaches();

            CollectionsChanged?.Invoke();
        }

        private void OnValidate()
        {
            // Inspector 編集・Undo/Redo・プレハブ適用は limb 配列を setter を通さず
            // 直接書き換えます。ここで失効させないと、メモ化が巻き戻る前の値を返し続け
            // 「Undo したのに描画が戻らない」という無言の不具合になります。
            InvalidateCaches();

            SanitizeSerializedValues();

            // Behaviourを明示的に無効化した時点で、このComponentはUnity Transformの
            // 書き手ではありません。OnValidateは無効Componentにも配送されるため、ここで
            // 戻さないとEditor専用の有限proxyや診断姿勢を論理実値で上書きしてしまいます。
            if (!isActiveAndEnabled)
            {
                return;
            }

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
                    out global::UnityEngine.Vector3 localPosition,
                    out global::UnityEngine.Quaternion localRotation,
                    out global::UnityEngine.Vector3 localScale,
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
                pending.Owner.TryGetComponent<Omni.Logical.Transform>(out _))
            {
                return;
            }

            global::UnityEngine.Transform ownerTransform = pending.Owner.transform;
            ownerTransform.SetLocalPositionAndRotation(
                pending.LocalPosition, pending.LocalRotation);
            ownerTransform.localScale = pending.LocalScale;

            if (pending.WasClamped)
            {
                Debug.LogError(
                    OmniL10n.Tr(
                        "[Omni] '{0}''s {1} was removed without going through the official Detach API, " +
                        "and the logical value was outside float range, so the Transform was clamped to " +
                        "a finite ±float.MaxValue.", pending.ObjectName, nameof(Omni.Logical.Transform)),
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
            InitializeFromTransform();

#if UNITY_EDITOR
            // 子オブジェクトにアタッチされた場合、ルートまでの親に
            // LogicalTransformが必要かチェックする。
            if (HasAncestorWithoutTransform(transform))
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
                    "Omni.Logical.Transform",
                    OmniL10n.Tr(
                        "The parent object has no LogicalTransform.\n" +
                        "Attach LogicalTransform up to the root?"),
                    OmniL10n.Tr("OK (Add)"),
                    OmniL10n.Tr("Cancel"));
                if (attach)
                {
                    AttachTransformToAncestors(transform);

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
        /// <paramref name="start"/> の祖先に <see cref="Omni.Logical.Transform"/> を持たないものが
        /// あるかどうかを判定します。
        /// </summary>
        internal static bool HasAncestorWithoutTransform(global::UnityEngine.Transform start)
        {
            for (global::UnityEngine.Transform t = start != null ? start.parent : null; t != null; t = t.parent)
            {
                if (!t.TryGetComponent<Omni.Logical.Transform>(out _))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// コード(AI・スクリプト・シーン構築・試験)から <see cref="Omni.Logical.Transform"/> を足す専用の入口です。
        /// 親に <see cref="Omni.Logical.Transform"/> が無ければ、ルートから順に黙って付けてから、<paramref name="target"/> に付けます。
        /// <c>AddComponent</c> を直接呼ぶと、親に無いとき Editor が「親オブジェクトに LogicalTransform がありません」の
        /// 確認の画面を出して止まるので、コードからはこちらを使います(<c>AGENTS.md</c>「LogicalTransform をコードから足すとき」)。
        /// すでに付いていれば、それを返します。
        /// </summary>
        /// <param name="target">足す先の GameObject。</param>
        /// <returns>付けた(または、すでに付いていた)Component。</returns>
        public static Omni.Logical.Transform AddTo(global::UnityEngine.GameObject target)
        {
            if (target == null)
            {
                throw new System.ArgumentNullException(nameof(target));
            }

            if (target.TryGetComponent<Omni.Logical.Transform>(out Omni.Logical.Transform existing))
            {
                return existing;
            }

            // 祖先に先に付ける(ルートから順)。付いたあとの Reset は、祖先が揃っているので画面を出さない。
            AttachTransformToAncestors(target.transform);
            var created = target.AddComponent<Omni.Logical.Transform>();
            // 非アクティブな物体では、初回OnEnableより先に呼出側が論理値を書き込める。
            if (!created.m_HasInitialPose) created.InitializeFromTransform();
            return created;
        }

        /// <summary>
        /// <paramref name="start"/> の祖先のうち <see cref="Omni.Logical.Transform"/> を持たないものすべてに
        /// ルートまで付与します。
        /// </summary>
        internal static void AttachTransformToAncestors(global::UnityEngine.Transform start)
        {
            if (start == null)
            {
                return;
            }

            var missingParents = new System.Collections.Generic.List<global::UnityEngine.Transform>();
            for (global::UnityEngine.Transform t = start.parent; t != null; t = t.parent)
            {
                if (!t.TryGetComponent<Omni.Logical.Transform>(out _))
                {
                    missingParents.Add(t);
                }
            }

            // ルートから順に追加する。子から追加すると各親のResetが
            // さらにダイアログを連鎖させるため、この順序は変えないこと。
            missingParents.Reverse();
            foreach (global::UnityEngine.Transform t in missingParents)
            {
                if (t != null && !t.TryGetComponent<Omni.Logical.Transform>(out _))
                {
                    t.gameObject.AddComponent<Omni.Logical.Transform>();
                }
            }
        }

        private void SanitizeSerializedValues()
        {
            Omni.Logical.Quaternion rotation = Rotation;
            Omni.Logical.Quaternion sanitized =
                Omni.Logical.Quaternion.TryNormalize(rotation, out Omni.Logical.Quaternion normalizedRotation)
                    ? normalizedRotation
                    : Omni.Logical.Quaternion.Identity;

            // 既に正規化済みなら書きません。setterはlimb配列を毎回作り直してキャッシュも失効させるため、
            // OnValidate（Undo/Redoでも呼ばれます）のたびに、Undoが復元したばかりの配列を
            // 無意味に置き換えてしまいます。
            if (!sanitized.Equals(rotation))
            {
                Rotation = sanitized;
            }
        }

        private bool TryGetWorldTrsInternal(
            int depth,
            out Omni.Logical.Position3 worldPosition,
            out Omni.Logical.Quaternion worldRotation,
            out Omni.Logical.Vector3 worldScale,
            out Omni.Logical.Matrix3x3 worldBasis)
        {
            worldScale = Omni.Logical.Vector3.One;
            if (!TryGetWorldCoreInternal(
                    depth, out worldPosition, out worldRotation, out worldBasis))
            {
                return false;
            }

            return TryGetWorldScaleInternal(worldBasis, worldRotation, out worldScale);
        }

        /// <summary>
        /// 論理親を考慮したワールド位置・回転・基底を、Scaleの分解を一切行わずに計算します。
        /// </summary>
        /// <remarks>
        /// 基底からScaleを取り出す厳密分解（<see cref="Omni.Logical.AffineMath.TryDecomposeBasis"/>、
        /// Gram-Schmidt）が必要なのはScaleを実際に要求する呼び出し側だけなので、階層をさかのぼる
        /// 再帰も含めてこのメソッドは分解を一切経由しません。祖先のいずれかでScale分解が
        /// 失敗しうる状態でも、位置・回転・基底だけを必要とする読み取り
        /// （<see cref="TryGetWorldAffine"/>など、毎フレーム描画から呼ばれる経路を含む）は
        /// 道連れにされません。
        /// </remarks>
        private bool TryGetWorldCoreInternal(
            int depth,
            out Omni.Logical.Position3 worldPosition,
            out Omni.Logical.Quaternion worldRotation,
            out Omni.Logical.Matrix3x3 worldBasis){
            using(OmniPerformanceMarkers.TransformWorld.Auto()){
                worldPosition=Omni.Logical.Position3.Zero;
                worldRotation=Omni.Logical.Quaternion.Identity;
                worldBasis=Omni.Logical.Matrix3x3.Identity;
                if(depth>MaxHierarchyDepth){
                    return false;
                }

                // 先に親を最新のworld revisionへ進めます。これにより、子は全体世代番号ではなく
                // 自身のローカル値と直接の親だけを依存先として、正確かつ局所的に再計算できます。
                Omni.Logical.Transform resolvedParent=this.GetParent();
                Omni.Logical.Transform parent;
                if(resolvedParent!=null){
                    parent=resolvedParent;
                }else{
                    parent=null;
                }

                Omni.Logical.Position3 parentPosition=Omni.Logical.Position3.Zero;
                Omni.Logical.Quaternion parentRotation=Omni.Logical.Quaternion.Identity;
                Omni.Logical.Matrix3x3 parentBasis=Omni.Logical.Matrix3x3.Identity;
                bool parentSucceeded=true;
                ulong parentWorldRevision=0UL;
                if(parent!=null){
                    parentSucceeded=parent.TryGetWorldCoreInternal(
                        depth+1,
                        out parentPosition,
                        out parentRotation,
                        out parentBasis);
                    parentWorldRevision=parent.m_WorldCoreRevision;
                }

                bool sameParent=this.m_HasWorldCoreCache&&
                    object.ReferenceEquals(this.m_WorldCoreCacheParent,parent)&&
                    this.m_WorldCoreCacheParentRevision==parentWorldRevision;
                if(sameParent&&this.m_WorldCoreCacheLocalRevision==this.m_LocalRevision){
                    worldPosition=this.m_WorldCoreCachePosition;
                    worldRotation=this.m_WorldCoreCacheRotation;
                    worldBasis=this.m_WorldCoreCacheBasis;
                    return this.m_WorldCoreCacheSucceeded;
                }

                bool succeeded=parentSucceeded&&this.ComputeWorldCore(
                    parent,
                    parentPosition,
                    parentRotation,
                    parentBasis,
                    sameParent&&this.m_WorldCoreCacheSucceeded,
                    out worldPosition,
                    out worldRotation,
                    out worldBasis);

                this.m_WorldCoreCacheLocalRevision=this.m_LocalRevision;
                this.m_WorldCoreCacheParent=parent;
                this.m_WorldCoreCacheParentRevision=parentWorldRevision;
                this.m_HasWorldCoreCache=true;
                this.m_WorldCoreCacheSucceeded=succeeded;
                this.m_WorldCoreCachePosition=worldPosition;
                this.m_WorldCoreCacheRotation=worldRotation;
                this.m_WorldCoreCacheBasis=worldBasis;
                this.m_WorldCoreRevision++;
                return succeeded;
            }
        }

        /// <summary>
        /// 自身のワールド基底からScale（符号付きXYZ）を厳密に抽出します。
        /// </summary>
        /// <remarks>
        /// 祖先へは再帰しません。祖先の寄与は<see cref="TryGetWorldCoreInternal"/>が
        /// 既に合成済みのworldBasis/worldRotationへ織り込み済みのため、分解はこのオブジェクト
        /// 自身について1回行えば足ります。
        /// </remarks>
        private bool TryGetWorldScaleInternal(
            in Omni.Logical.Matrix3x3 worldBasis,
            in Omni.Logical.Quaternion worldRotation,
            out Omni.Logical.Vector3 worldScale){
            worldScale=Omni.Logical.Vector3.One;

            if(this.m_HasWorldScaleCache&&this.m_WorldScaleCacheCoreRevision==this.m_WorldCoreRevision){
                worldScale=this.m_WorldScaleCacheValue;
                return this.m_WorldScaleCacheSucceeded;
            }

            bool succeeded=Omni.Logical.AffineMath.TryDecomposeBasis(
                worldBasis,worldRotation,out Omni.Logical.Quaternion _,out worldScale);

            this.m_WorldScaleCacheCoreRevision=this.m_WorldCoreRevision;
            this.m_HasWorldScaleCache=true;
            this.m_WorldScaleCacheSucceeded=succeeded;
            this.m_WorldScaleCacheValue=worldScale;
            return succeeded;
        }

        private bool ComputeWorldCore(
            Omni.Logical.Transform parent,
            in Omni.Logical.Position3 parentPosition,
            in Omni.Logical.Quaternion parentRotation,
            in Omni.Logical.Matrix3x3 parentBasis,
            bool reuseBasis,
            out Omni.Logical.Position3 worldPosition,
            out Omni.Logical.Quaternion worldRotation,
            out Omni.Logical.Matrix3x3 worldBasis){
            worldPosition=Omni.Logical.Position3.Zero;
            worldRotation=Omni.Logical.Quaternion.Identity;
            worldBasis=Omni.Logical.Matrix3x3.Identity;

            Omni.Logical.Position3 localPosition=this.Position;
            if(reuseBasis){
                worldRotation=this.m_WorldCoreCacheRotation;
                if(parent==null){
                    worldPosition=localPosition;
                }else if(!TryComposePosition(parentPosition,parentBasis,localPosition,out worldPosition)){
                    // 通常の合成と同じく、位置が範囲外なら基底を設定する前に失敗する。
                    return false;
                }
                worldBasis=this.m_WorldCoreCacheBasis;
                return true;
            }

            Omni.Logical.Quaternion localRotation=this.Rotation;
            Omni.Logical.Vector3 localScale=this.Scale;
            if(!Omni.Logical.AffineMath.TryCreateBasis(
                    localRotation,localScale,out Omni.Logical.Matrix3x3 localBasis)){
                return false;
            }

            if(parent==null){
                worldPosition=localPosition;
                worldRotation=localRotation;
                worldBasis=localBasis;
                return true;
            }

            if(!Omni.Logical.Quaternion.TryMultiply(parentRotation,localRotation,out worldRotation)||
                !TryComposePosition(parentPosition,parentBasis,localPosition,out worldPosition)||
                !Omni.Logical.Matrix3x3.TryMultiply(parentBasis,localBasis,out worldBasis)){
                return false;
            }

            return true;
        }

        private static bool TryComposePosition(
            in Omni.Logical.Position3 parentPosition,
            in Omni.Logical.Matrix3x3 parentBasis,
            in Omni.Logical.Position3 localPosition,
            out Omni.Logical.Position3 worldPosition){
            worldPosition=Omni.Logical.Position3.Zero;
            return Omni.Logical.Matrix3x3.TryMultiplyVector(parentBasis,localPosition.Value,out var offset)&&
                Omni.Logical.Position3.TryAdd(parentPosition,offset,out worldPosition);
        }

        /// <summary>Unityのfloat回転をLogical正本へ無損失に取り込みます。</summary>
        private static bool TryQuaternionFromNormalizedQuaternion(global::UnityEngine.Quaternion normalized, out Omni.Logical.Quaternion result)
        {
            result = Omni.Logical.Quaternion.Identity;
            if (!Omni.Logical.RotationScalar.TryFromFloat(normalized.x, out Omni.Logical.RotationScalar x) || !Omni.Logical.RotationScalar.TryFromFloat(normalized.y, out Omni.Logical.RotationScalar y) ||
                !Omni.Logical.RotationScalar.TryFromFloat(normalized.z, out Omni.Logical.RotationScalar z) || !Omni.Logical.RotationScalar.TryFromFloat(normalized.w, out Omni.Logical.RotationScalar w))
            {
                return false;
            }

            return Omni.Logical.Quaternion.TryNormalize(new Omni.Logical.Quaternion(x, y, z, w), out result);
        }

        /// <summary>有限かつ正規化可能なUnity回転だけを受け入れます。</summary>
        private static bool TryNormalize(global::UnityEngine.Quaternion value, out global::UnityEngine.Quaternion normalized)
        {
            normalized = global::UnityEngine.Quaternion.identity;
            float squaredLength = value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w;
            if (!float.IsFinite(value.x) || !float.IsFinite(value.y) || !float.IsFinite(value.z) || !float.IsFinite(value.w) ||
                !float.IsFinite(squaredLength) || squaredLength <= 0.0f)
            {
                return false;
            }

            normalized = global::UnityEngine.Quaternion.Normalize(value);
            return float.IsFinite(normalized.x) && float.IsFinite(normalized.y) && float.IsFinite(normalized.z) && float.IsFinite(normalized.w);
        }
        private static Omni.Logical.Scalar MaxAbsolute(Omni.Logical.Scalar left, Omni.Logical.Scalar right)
        {
            Omni.Logical.Scalar absLeft = Absolute(left);
            Omni.Logical.Scalar absRight = Absolute(right);
            return absLeft >= absRight ? absLeft : absRight;
        }

        private static Omni.Logical.Scalar Absolute(Omni.Logical.Scalar value)
        {
            if (!value.IsNegative)
            {
                return value;
            }

            return Omni.Logical.Scalar.TryNegate(value, out Omni.Logical.Scalar absolute)
                ? absolute
                : Omni.Logical.Scalar.MaxValue;
        }

        /// <summary>Logical値をUnity/GPU境界のfloatへ狭小化します。</summary>
        private static bool TryConvertToFloat(in Omni.Logical.Scalar value, bool clampToFinite, ref bool wasClamped, out float result)
        {
            if (value.TryToFloat(out result))
            {
                return true;
            }

            result = 0.0f;
            if (!clampToFinite)
            {
                return false;
            }

            result = value.IsNegative ? -float.MaxValue : float.MaxValue;
            wasClamped = true;
            return true;
        }

        /// <summary>
        /// Unityの近似Quaternion比較を使わず、Transformに保持されるfloat成分が完全に一致するかを判定します。
        /// 原点proxyのRadial Cameraでは位置とScaleが常に同じため、微小な回転差でも書き込みを省略すると
        /// 視線が数フレーム停止してから跳躍します。この境界では描画姿勢を毎フレーム正確に反映します。
        /// </summary>
        private static bool HasExactUnityLocalPose(
            global::UnityEngine.Transform target,
            global::UnityEngine.Vector3 position,
            global::UnityEngine.Quaternion rotation,
            global::UnityEngine.Vector3 scale)
        {
            return target.localPosition.x == position.x &&
                target.localPosition.y == position.y &&
                target.localPosition.z == position.z &&
                target.localRotation.x == rotation.x &&
                target.localRotation.y == rotation.y &&
                target.localRotation.z == rotation.z &&
                target.localRotation.w == rotation.w &&
                target.localScale.x == scale.x &&
                target.localScale.y == scale.y &&
                target.localScale.z == scale.z;
        }
        private static bool IsFinite(global::UnityEngine.Vector3 value)
        {
            return
                !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
                !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
                !float.IsNaN(value.z) && !float.IsInfinity(value.z);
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

            if (HasExactUnityLocalPose(
                    transform,
                    m_LastWrittenPosition,
                    m_LastWrittenRotation,
                    m_LastWrittenScale))
            {
                return;
            }

            // 安全域外にある間は、Unity Transformのローカル値は論理姿勢の正本ではありません
            // （プレースホルダ、または精度を落とした写しのいずれか）。取り込むと真の姿勢が
            // 消えるか精度が落ちた値で正本を上書きしてしまうため、取り込まずに論理値から
            // 書き戻して外部の変更を打ち消します。祖先が代理値のときも、Unity の局所値は祖先の分を補正した値で
            // 論理ローカル値ではないので、同じく取り込みません。
            if (m_PoseNeutralizedForFiniteProxy || HasPlaceholderAncestor())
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

            CaptureLocalPose(transform, changedOnly: true);
            SyncUnityTransform(checkInvariant: false);
#endif
        }
    }
}
