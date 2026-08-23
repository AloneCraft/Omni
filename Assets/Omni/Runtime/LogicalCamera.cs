using System;
using Omni.Core;
using Omni;
using Omni.Localization;
using Unity.Mathematics;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// Omniの論理カメラを表すRuntimeコンポーネントです。
    /// 論理姿勢（位置・回転）は同じGameObjectの<see cref="LogicalTransform"/>を正本とし、
    /// ワープカーブは同じGameObjectの<see cref="RadialCamera"/>から取り込んで、
    /// 論理位置を描画空間へ投影します。
    /// </summary>
    [DisallowMultipleComponent]
    // 論理姿勢の記憶域は LogicalTransform 側にしか無く、無い場合は LogicalPosition が
    // 0 を返し setter は黙って捨てられます（投影も MPB へのワープ中心も 0 になる）。
    // LogicalTransform を伴わない LogicalCamera は意味を持たないため、Unity に強制させます。
    // ワープカーブの正本は RadialCamera 側にしかありません（RadialSettings 参照）。
    // 無いと既定設定へフォールバックし、対数圧縮が一切効かないまま等倍で描画されます。
    // エラーもログも出ないため「なぜかワープしない」という非常に気づきにくい状態になるので、
    // Unity に組み合わせを強制させます。
    [RequireComponent(typeof(LogicalTransform))]
    [RequireComponent(typeof(RadialCamera))]
    [AddComponentMenu("Omni/Logical Camera")]
    public sealed class LogicalCamera : MonoBehaviour
    {
        [SerializeField] private LogicalTransform m_LogicalTransform;

        /// <summary>
        /// 論理カメラ位置を取得または設定します。実体は同じGameObjectの
        /// <see cref="LogicalTransform"/>のワールド論理位置です。
        /// 非有限値を設定した場合は無視し、直前の有効値を保持します。
        /// </summary>
        public double3 LogicalPosition
        {
            get
            {
                EnsureLogicalTransform();
                return m_LogicalTransform != null &&
                    m_LogicalTransform.TryGetWorldLogicalTrs(
                        out double3 position, out quaternion _, out double3 _)
                    ? position
                    : double3.zero;
            }
            set
            {
                EnsureLogicalTransform();
                if (m_LogicalTransform == null)
                {
                    return;
                }

                if (!m_LogicalTransform.TryGetWorldLogicalTrs(
                        out double3 _, out quaternion rotation, out double3 scale))
                {
                    rotation = quaternion.identity;
                    scale = new double3(1.0);
                }

                m_LogicalTransform.SetWorldLogical(value, rotation, scale);
            }
        }

        /// <summary>
        /// 論理カメラ回転を取得または設定します。実体は同じGameObjectの
        /// <see cref="LogicalTransform"/>のワールド論理回転です。
        /// 設定値は正規化して保持し、ゼロ長や非有限値は無視します。
        /// </summary>
        public quaternion LogicalRotation
        {
            get
            {
                EnsureLogicalTransform();
                return m_LogicalTransform != null &&
                    m_LogicalTransform.TryGetWorldLogicalTrs(
                        out double3 _, out quaternion rotation, out double3 _)
                    ? rotation
                    : quaternion.identity;
            }
            set
            {
                EnsureLogicalTransform();
                if (m_LogicalTransform == null)
                {
                    return;
                }

                if (!m_LogicalTransform.TryGetWorldLogicalTrs(
                        out double3 position, out quaternion _, out double3 scale))
                {
                    position = double3.zero;
                    scale = new double3(1.0);
                }

                m_LogicalTransform.SetWorldLogical(position, value, scale);
            }
        }

        /// <summary>
        /// 論理カメラ姿勢を、固定小数点のまま（doubleへ変換せず）取得します。
        /// カメラ相対差の計算を固定小数点精度のまま行うために使います。
        /// </summary>
        public bool TryGetWorldLogicalExact(
            out LogicalPosition3 worldPosition,
            out LogicalQuaternion worldRotation,
            out LogicalScalar worldScale)
        {
            EnsureLogicalTransform();
            if (m_LogicalTransform == null)
            {
                worldPosition = LogicalPosition3.Zero;
                worldRotation = LogicalQuaternion.Identity;
                worldScale = LogicalScalar.One;
                return false;
            }

            return m_LogicalTransform.TryGetWorldLogicalExact(
                out worldPosition, out worldRotation, out worldScale);
        }

        /// <summary>
        /// このカメラに適用されるワープカーブを返します。
        /// <para>
        /// 曲線の正本は同じ GameObject の <see cref="RadialCamera"/> です。
        /// 付いていない（または無効な）場合は既定のワープ設定を返します。
        /// </para>
        /// </summary>
        public RadialSettings RadialSettings =>
            TryGetComponent(out RadialCamera driver) && driver.enabled
                ? RadialSettings.FromDriver(driver)
                : RadialSettings.Default;

        /// <summary>
        /// 論理位置をカメラ相対空間へ変換します。
        /// </summary>
        public bool TryToCameraSpace(double3 objectLogicalPosition, out double3 cameraSpace)
        {
            return ScaleProjectionMath.TryToCameraSpace(
                objectLogicalPosition,
                LogicalPosition,
                LogicalRotation,
                out cameraSpace);
        }

        /// <summary>
        /// 論理位置と物理スケールを、このカメラのカーブで描画空間へ投影します。
        /// スケールは接線方向の平均圧縮率（写像後距離÷元距離）で近似します。
        /// </summary>
        public bool TryProject(
            double3 objectLogicalPosition,
            double physicalScale,
            out double3 renderPosition,
            out double renderScale)
        {
            renderPosition = double3.zero;
            renderScale = 0.0;
            if (!TryToCameraSpace(objectLogicalPosition, out double3 cameraSpace))
            {
                return false;
            }

            if (!IsFinite(physicalScale) ||
                !RadialSettings.TryProject(cameraSpace, out renderPosition, out double factor))
            {
                renderPosition = double3.zero;
                return false;
            }

            double scaleCandidate = physicalScale * factor;
            if (!IsFinite(scaleCandidate))
            {
                renderPosition = double3.zero;
                return false;
            }

            renderScale = scaleCandidate;
            return true;
        }

        /// <summary>
        /// 対象のUnity Transformの現在のワールド姿勢を、同じGameObjectの
        /// <see cref="LogicalTransform"/>へ論理姿勢として明示的に取り込みます。
        /// </summary>
        public bool CaptureFromTransform(Transform source)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            EnsureLogicalTransform();
            return m_LogicalTransform != null && m_LogicalTransform.CaptureFromTransform(source);
        }

        private void OnValidate()
        {
            if (GetComponent<Camera>() == null)
            {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.delayCall += () =>
                {
                    if (this != null)
                    {
                        bool addCamera = UnityEditor.EditorUtility.DisplayDialog(
                            "LogicalCamera",
                            OmniL10n.Tr("A Camera component is required.\nAdd a Camera?"),
                            OmniL10n.Tr("OK (Add)"),
                            OmniL10n.Tr("Cancel"));
                        if (this != null)
                        {
                            if (addCamera)
                            {
                                gameObject.AddComponent<Camera>();
                            }
                            else
                            {
                                DestroyImmediate(this);
                            }
                        }
                    }
                };
#endif
                return;
            }

            EnsureLogicalTransform();
        }

        private void Reset()
        {
            m_LogicalTransform = GetComponent<LogicalTransform>();
        }

        private void EnsureLogicalTransform()
        {
            if (m_LogicalTransform == null)
            {
                m_LogicalTransform = GetComponent<LogicalTransform>();
            }
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
