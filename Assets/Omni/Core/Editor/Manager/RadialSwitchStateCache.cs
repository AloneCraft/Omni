using System;
using System.Collections.Generic;
using Omni.Converter;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Omni Manager の描画からシーン走査を分離し、最後の信頼可能な状態を保持します。
    /// </summary>
    internal sealed class RadialSwitchStateCache : IDisposable
    {
        private const int MaximumDelayedRetries = 2;

        private readonly Func<RadialRenderingSwitch.State> m_Scan;
        private readonly Action<Action> m_ScheduleDelay;
        private readonly Action m_RequestRepaint;

        private RadialRenderingSwitch.State m_State;
        private RadialRenderingSwitch.State m_UnreliableState;
        private RadialRenderingSwitch.State m_PublishedUnreliableState;
        private bool m_HasReliableState;
        private bool m_HasUnreliableWarning;
        private bool m_HasPendingRefresh;
        private bool m_Disposed;
        private int m_DelayedRetryCount;
        private int m_ScheduleVersion;
        private OmniRenderCacheStamp m_SourceStamp;
        private bool m_HasSourceStamp;

        private const OmniRenderCacheDomain SourceDependencies =
            OmniRenderCacheDomain.SceneTopology |
            OmniRenderCacheDomain.RendererCompatibility |
            OmniRenderCacheDomain.RendererState |
            OmniRenderCacheDomain.BackendOwnership;

        internal RadialSwitchStateCache(
            Func<RadialRenderingSwitch.State> scan,
            Action<Action> scheduleDelay,
            Action requestRepaint)
        {
            m_Scan = scan ?? throw new ArgumentNullException(nameof(scan));
            m_ScheduleDelay = scheduleDelay ?? throw new ArgumentNullException(nameof(scheduleDelay));
            m_RequestRepaint = requestRepaint ?? throw new ArgumentNullException(nameof(requestRepaint));
        }

        internal RadialRenderingSwitch.State State
        {
            get
            {
                InvalidateIfSourceGenerationChanged();
                return m_State;
            }
        }
        internal RadialRenderingSwitch.State UnreliableState => m_UnreliableState;
        internal bool HasReliableState => m_HasReliableState;
        internal bool HasUnreliableWarning => m_HasUnreliableWarning;
        internal bool HasPendingRefresh => m_HasPendingRefresh;

        /// <summary>通知を同一 Editor 更新内の一回の走査へ集約します。</summary>
        internal void Invalidate()
        {
            if (m_Disposed || m_HasPendingRefresh)
            {
                return;
            }

            Schedule(ScanAfterInvalidation);
        }

        /// <summary>
        /// クリックや手動再スキャン直前に一度だけ実測します。不確定なら切替を許可せず、
        /// 最後の安定状態を保持したまま遅延再確認へ移ります。
        /// </summary>
        internal bool TryRefreshImmediately(out RadialRenderingSwitch.State reliableState)
        {
            CancelPendingCallback();
            return ProcessImmediateCandidate(m_Scan(), out reliableState);
        }

        /// <summary>既にMaterialsタブが取得した状態を再利用して二重走査を防ぎます。</summary>
        internal bool TrySetImmediately(
            in RadialRenderingSwitch.State candidate,
            out RadialRenderingSwitch.State reliableState)
        {
            CancelPendingCallback();
            return ProcessImmediateCandidate(candidate, out reliableState);
        }

        public void Dispose()
        {
            m_Disposed = true;
            CancelPendingCallback();
        }

        private bool ProcessImmediateCandidate(
            in RadialRenderingSwitch.State candidate,
            out RadialRenderingSwitch.State reliableState)
        {
            if (!candidate.Materials.Unreliable)
            {
                ApplyReliableState(in candidate);
                reliableState = candidate;
                return true;
            }

            BeginUnreliableRetry(in candidate);
            reliableState = m_State;
            return false;
        }

        private void ScanAfterInvalidation()
        {
            RadialRenderingSwitch.State candidate = m_Scan();
            if (!candidate.Materials.Unreliable)
            {
                ApplyReliableState(in candidate);
                return;
            }

            BeginUnreliableRetry(in candidate);
        }

        private void BeginUnreliableRetry(in RadialRenderingSwitch.State candidate)
        {
            m_UnreliableState = candidate;
            m_DelayedRetryCount = 0;
            Schedule(ScanUnreliableRetry);
        }

        private void ScanUnreliableRetry()
        {
            RadialRenderingSwitch.State candidate = m_Scan();
            if (!candidate.Materials.Unreliable)
            {
                ApplyReliableState(in candidate);
                return;
            }

            m_UnreliableState = candidate;
            m_DelayedRetryCount++;
            if (m_DelayedRetryCount < MaximumDelayedRetries)
            {
                Schedule(ScanUnreliableRetry);
                return;
            }

            bool stateChanged = false;
            if (!m_HasReliableState)
            {
                stateChanged = !StatesEqual(in m_State, in candidate);
                m_State = candidate;
            }

            bool warningChanged = !m_HasUnreliableWarning ||
                !StatesEqual(in m_PublishedUnreliableState, in candidate);
            m_PublishedUnreliableState = candidate;
            m_HasUnreliableWarning = true;
            CaptureSourceStamp();
            if (warningChanged || stateChanged)
            {
                m_RequestRepaint();
            }
        }

        private void ApplyReliableState(in RadialRenderingSwitch.State candidate)
        {
            bool changed = !m_HasReliableState ||
                !StatesEqual(in m_State, in candidate) ||
                m_HasUnreliableWarning;

            m_State = candidate;
            m_HasReliableState = true;
            m_HasUnreliableWarning = false;
            m_DelayedRetryCount = 0;
            CaptureSourceStamp();

            if (changed)
            {
                m_RequestRepaint();
            }
        }

        private void Schedule(Action callback)
        {
            m_HasPendingRefresh = true;
            int version = ++m_ScheduleVersion;
            m_ScheduleDelay(() =>
            {
                if (m_Disposed || version != m_ScheduleVersion)
                {
                    return;
                }

                m_HasPendingRefresh = false;
                callback();
            });
        }

        private void CancelPendingCallback()
        {
            m_ScheduleVersion++;
            m_HasPendingRefresh = false;
        }

        private void InvalidateIfSourceGenerationChanged()
        {
            if (!m_Disposed && m_HasSourceStamp &&
                !OmniRenderCacheCoherency.IsCurrent(
                    m_SourceStamp,
                    SourceDependencies))
            {
                Invalidate();
            }
        }

        private void CaptureSourceStamp()
        {
            m_SourceStamp = OmniRenderCacheCoherency.Capture();
            m_HasSourceStamp = true;
        }

        private static bool StatesEqual(
            in RadialRenderingSwitch.State left,
            in RadialRenderingSwitch.State right)
        {
            RadialSceneState leftMaterials = left.Materials;
            RadialSceneState rightMaterials = right.Materials;
            RadialVfxSceneState leftVfx = leftMaterials.Vfx;
            RadialVfxSceneState rightVfx = rightMaterials.Vfx;

            return left.CamerasTotal == right.CamerasTotal &&
                left.CamerasWithRadialEnabled == right.CamerasWithRadialEnabled &&
                left.CamerasWithRadialDisabled == right.CamerasWithRadialDisabled &&
                left.CamerasWithoutRadial == right.CamerasWithoutRadial &&
                leftMaterials.AppliedSlots == rightMaterials.AppliedSlots &&
                leftMaterials.UnwarpedSlots == rightMaterials.UnwarpedSlots &&
                leftMaterials.RevertibleSlots == rightMaterials.RevertibleSlots &&
                leftMaterials.ApplicableSlots == rightMaterials.ApplicableSlots &&
                leftMaterials.NativeRadialSlots == rightMaterials.NativeRadialSlots &&
                leftMaterials.Unreliable == rightMaterials.Unreliable &&
                leftMaterials.ManagedVfxRuntimeSlots == rightMaterials.ManagedVfxRuntimeSlots &&
                leftMaterials.UnknownRuntimeSlots == rightMaterials.UnknownRuntimeSlots &&
                ListsEqual(leftMaterials.Unresolved, rightMaterials.Unresolved) &&
                leftVfx.Backend == rightVfx.Backend &&
                leftVfx.RequiredAssets == rightVfx.RequiredAssets &&
                leftVfx.ReadyAssets == rightVfx.ReadyAssets &&
                leftVfx.StaleAssets == rightVfx.StaleAssets &&
                leftVfx.FaultedAssets == rightVfx.FaultedAssets &&
                leftVfx.ManagedRuntimeMaterials == rightVfx.ManagedRuntimeMaterials &&
                string.Equals(leftVfx.LastError, rightVfx.LastError, StringComparison.Ordinal);
        }

        private static bool ListsEqual(IReadOnlyList<string> left, IReadOnlyList<string> right)
        {
            if (ReferenceEquals(left, right))
            {
                return true;
            }

            if (left == null || right == null || left.Count != right.Count)
            {
                return false;
            }

            for (int i = 0; i < left.Count; i++)
            {
                if (!string.Equals(left[i], right[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
