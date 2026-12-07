using Omni.Celestial;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.VFX;
using LogicalTransform = Omni.Logical.Transform;

namespace Omni.Verification.Vfx
{
    /// <summary>
    /// 粒子の降着円盤（<c>Generated/VFX/VFX_AccretionDisk.vfx</c>）を駆動します。
    /// <para>
    /// 粒子はケプラー回転しながら内側へ渦を巻いて落ち、出力の段で光線の表（<see cref="SchwarzschildLensTable"/>）を引いて、
    /// 一次像（直接届く光）と二次像（円盤の裏を回って影の上下に見える光）の見かけの位置へ移ります。Radial の写像はその後です。
    /// </para>
    /// <para>
    /// この物体はブラックホールの Logical Transform の子に置き、局所の 1 単位をシュヴァルツシルト半径 Rs にします（親の倍率で与えます）。
    /// 観測者（<see cref="Observer"/> の Camera）の位置は、Logical の差のまま円盤の局所座標へ移して渡すので、原点から遠い
    /// （float で表せない）位置でもレンズの計算が崩れません。原点から遠い VFX の描画位置は、製品がカメラごとの精密な位置の表で決めます。
    /// レンズは観測者の Camera 1つに対して計算します（ほかの Camera にも同じ像が描かれます）。
    /// </para>
    /// <para>
    /// VFX Graph が使えない環境（compute shader が無い、資産が無い、公開プロパティが無い）では Effect を止め、
    /// <see cref="IsReady"/> と <see cref="Reason"/> で理由を返します（Fail Closed）。
    /// </para>
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(VisualEffect))]
    public sealed class AccretionDiskParticles : MonoBehaviour
    {
        public const string ObserverProperty = "Observer";
        public const string LensTableProperty = "LensTable";
        public const string OpacityProperty = "Opacity";
        public const string LensProperty = "Lens";
        public const string InnerRadiusProperty = "InnerRadius";
        public const string OuterRadiusProperty = "OuterRadius";
        public const string InnerPeriodProperty = "InnerPeriod";
        public const string TemperatureProperty = "Temperature";
        public const string BrightnessProperty = "Brightness";

        private static readonly int s_ObserverId = Shader.PropertyToID(ObserverProperty);
        private static readonly int s_LensTableId = Shader.PropertyToID(LensTableProperty);
        private static readonly int s_OpacityId = Shader.PropertyToID(OpacityProperty);
        private static readonly int s_LensId = Shader.PropertyToID(LensProperty);
        private static readonly int s_InnerRadiusId = Shader.PropertyToID(InnerRadiusProperty);
        private static readonly int s_OuterRadiusId = Shader.PropertyToID(OuterRadiusProperty);
        private static readonly int s_InnerPeriodId = Shader.PropertyToID(InnerPeriodProperty);
        private static readonly int s_TemperatureId = Shader.PropertyToID(TemperatureProperty);
        private static readonly int s_BrightnessId = Shader.PropertyToID(BrightnessProperty);

        [SerializeField] private Camera m_Observer;
        [Tooltip("内縁の半径（Rs）。最も内側の安定円軌道は 3 Rs。")]
        [SerializeField, Min(1.05f)] private float m_InnerRadius = 3f;
        [Tooltip("外縁の半径（Rs）。光線の表の範囲（14 Rs）より内側にします。")]
        [SerializeField, Min(1.1f)] private float m_OuterRadius = 8.5f;
        [Tooltip("内縁の公転周期（秒、表示上の時間）。")]
        [SerializeField, Min(0.01f)] private float m_InnerPeriod = 5f;
        [Tooltip("内縁付近の温度（K）。")]
        [SerializeField, Min(1000f)] private float m_Temperature = 9000f;
        [SerializeField, Min(0f)] private float m_Brightness = 1f;
        [SerializeField, Range(0f, 1f)] private float m_Opacity = 1f;
        [Tooltip("光線の表で見かけの位置へ移すか（切ると粒子の実際の位置に描きます。比較用）。")]
        [SerializeField] private bool m_Lens = true;

        private VisualEffect m_Effect;
        private bool m_ParametersDirty;

        /// <summary>レンズを計算する観測者の Camera（未設定なら Camera.main）。</summary>
        public Camera Observer { get => m_Observer; set => m_Observer = value; }

        /// <summary>粒子を描ける状態か。</summary>
        public bool IsReady { get; private set; }

        /// <summary>描けない理由（描けるなら null）。</summary>
        public string Reason { get; private set; }

        /// <summary>直近に渡した観測者の位置（円盤の局所座標、Rs 単位）。</summary>
        public Vector3 LastObserverLocal { get; private set; }

        public bool Lens { get => m_Lens; set => m_Lens = value; }

        public void Configure(Camera observer, float innerRadius, float outerRadius, float innerPeriod, float temperature, float brightness)
        {
            m_Observer = observer;
            m_InnerRadius = innerRadius;
            m_OuterRadius = outerRadius;
            m_InnerPeriod = innerPeriod;
            m_Temperature = temperature;
            m_Brightness = brightness;
            if (isActiveAndEnabled) Apply();
        }

        private void OnEnable() => Apply();

        // Inspector の変更は次の LateUpdate で反映します（OnValidate の中では Effect へ書きません）。
        private void OnValidate() => m_ParametersDirty = true;

        private void Apply()
        {
            m_ParametersDirty = false;
            m_Effect = GetComponent<VisualEffect>();
            Reason = FindUnsupportedReason(m_Effect);
            IsReady = Reason == null;
            if (!IsReady)
            {
                if (m_Effect != null) m_Effect.enabled = false;
                return;
            }
            m_Effect.enabled = true;
            m_Effect.SetTexture(s_LensTableId, SchwarzschildLensTable.Texture);
            m_Effect.SetFloat(s_InnerRadiusId, m_InnerRadius);
            m_Effect.SetFloat(s_OuterRadiusId, Mathf.Max(m_OuterRadius, m_InnerRadius * 1.1f));
            m_Effect.SetFloat(s_InnerPeriodId, m_InnerPeriod);
            m_Effect.SetFloat(s_TemperatureId, m_Temperature);
            m_Effect.SetFloat(s_BrightnessId, m_Brightness);
            m_Effect.SetFloat(s_OpacityId, m_Opacity);
            m_Effect.SetFloat(s_LensId, m_Lens ? 1f : 0f);
            UpdateObserver();
        }

        private static string FindUnsupportedReason(VisualEffect effect)
        {
            if (!SystemInfo.supportsComputeShaders) return "この環境は compute shader を使えないので、VFX Graph の粒子を描けません。";
            if (effect == null) return "VisualEffect がありません。";
            if (effect.visualEffectAsset == null) return "VisualEffect に資産が割り当てられていません。";
            if (!effect.HasVector3(s_ObserverId) || !effect.HasTexture(s_LensTableId) || !effect.HasFloat(s_OpacityId))
            {
                return "VisualEffect の資産が降着円盤の公開プロパティ（Observer、LensTable、Opacity）を持ちません: " +
                    effect.visualEffectAsset.name;
            }
            return null;
        }

        private void LateUpdate()
        {
            if (m_ParametersDirty) Apply();
            if (!IsReady || m_Effect == null) return;
            m_Effect.SetFloat(s_LensId, m_Lens ? 1f : 0f);
            UpdateObserver();
        }

        private void UpdateObserver()
        {
            Camera observer = m_Observer != null ? m_Observer : Camera.main;
            if (observer == null || !TryGetLocalPosition(transform, observer.transform, out Vector3 local)) return;
            LastObserverLocal = local;
            m_Effect.SetVector3(s_ObserverId, local);
        }

        /// <summary>
        /// <paramref name="target"/> の位置を <paramref name="frame"/> の局所座標（倍率で割った単位）で返します。
        /// 両方に Logical Transform があれば、world の差を Logical のまま求めてから float にします（原点から遠くても桁が落ちません）。
        /// </summary>
        public static bool TryGetLocalPosition(Transform frame, Transform target, out Vector3 local)
        {
            local = default;
            if (frame == null || target == null) return false;
            if (!frame.TryGetComponent(out LogicalTransform frameLogical) ||
                !frameLogical.TryGetWorldTrs(out Omni.Logical.Position3 framePosition,
                    out Omni.Logical.Quaternion frameRotation, out Omni.Logical.Vector3 frameScale))
            {
                local = frame.InverseTransformPoint(target.position);
                return IsFinite(local);
            }

            Omni.Logical.Position3 targetPosition;
            if (!target.TryGetComponent(out LogicalTransform targetLogical) ||
                !targetLogical.TryGetWorld(out targetPosition, out _, out _))
            {
                if (!Omni.Logical.Position3.TryFromFloat3(target.position, out targetPosition)) return false;
            }

            if (!Omni.Logical.Position3.TryDifference(targetPosition, framePosition, out Omni.Logical.Vector3 delta) ||
                !Omni.Logical.Quaternion.TryConjugate(frameRotation, out Omni.Logical.Quaternion inverse) ||
                !Omni.Logical.Quaternion.TryRotate(inverse, delta, out Omni.Logical.Vector3 rotated) ||
                !rotated.TryToFloat3(out float3 offset) ||
                !frameScale.TryToFloat3(out float3 scale))
            {
                return false;
            }
            // 差を局所の向きへ回してから float にするので、倍率（例: Rs = 1e9 m）で割っても相対の誤差は float の丸めだけです。
            if (math.any(math.abs(scale) < 1e-30f)) return false;
            local = (Vector3)(offset / scale);
            return IsFinite(local);
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
    }
}
