using System;
using Unity.Hierarchy;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>非GameObject選択を現在のScene Viewへ接続できるかを表します。</summary>
    internal enum OmniNavigationSelectionTargetResolution
    {
        /// <summary>このresolverは選択を所有しません。</summary>
        NotHandled,
        /// <summary>Logicalナビゲーション対象を解決しました。</summary>
        Resolved,
        /// <summary>
        /// 選択は所有しますが、現在の表示はLogical投影と一致しないためUnity標準操作へ委譲します。
        /// </summary>
        DeferToUnity,
    }

    /// <summary>
    /// GameObjectではないUnity選択を、現在のScene Viewに応じたナビゲーション処理へ接続します。
    /// </summary>
    /// <param name="sceneView">
    /// 入力を処理しているScene View。診断など表示文脈を持たない解決ではnullです。
    /// </param>
    /// <param name="selected">現在の<see cref="Selection.activeObject"/>。破棄済みObjectは渡されません。</param>
    /// <param name="target">対象中心のLogical位置と全直径。</param>
    /// <returns>選択を所有するか、および現在の表示空間で解決できるか。</returns>
    internal delegate OmniNavigationSelectionTargetResolution OmniNavigationSelectionTargetResolver(
        SceneView sceneView,
        UnityEngine.Object selected,
        out OmniNavigationTarget target);

    /// <summary>非GameObject選択を標準Hierarchyのnodeへ接続できるかを表します。</summary>
    internal enum OmniHierarchySelectionNodeResolution
    {
        /// <summary>このresolverは選択を所有しません。</summary>
        NotHandled,
        /// <summary>現在のHierarchy Viewに対応するnodeを解決しました。</summary>
        Resolved,
        /// <summary>
        /// 選択は所有しますが、破棄済みWorldや未構築nodeなどのため現在は同期できません。
        /// </summary>
        Unavailable,
    }

    /// <summary>
    /// GameObjectではないUnity選択を、指定Hierarchy Viewのnodeへ解決します。
    /// </summary>
    /// <param name="selected">現在の<see cref="Selection.activeObject"/>。</param>
    /// <param name="view">同期先の標準Hierarchy View。</param>
    /// <param name="node">選択に対応するHierarchy node。</param>
    /// <returns>選択を所有するか、およびnodeを解決できたか。</returns>
    internal delegate OmniHierarchySelectionNodeResolution OmniHierarchySelectionNodeResolver(
        UnityEngine.Object selected,
        HierarchyView view,
        out HierarchyNode node);

    /// <summary>Unityが選択Proxyを作り直しても同じ対象か判定するための識別子を取得します。</summary>
    internal delegate bool OmniNavigationSelectionStableIdentityResolver(
        UnityEngine.Object selected,
        out object identity);

    internal readonly struct OmniNavigationSelectionStableIdentity : IEquatable<OmniNavigationSelectionStableIdentity>
    {
        private readonly object m_Owner;
        private readonly object m_Value;

        internal OmniNavigationSelectionStableIdentity(object owner, object value)
        {
            m_Owner = owner;
            m_Value = value;
        }

        internal bool IsValid => m_Owner != null && m_Value != null;

        public bool Equals(OmniNavigationSelectionStableIdentity other) =>
            ReferenceEquals(m_Owner, other.m_Owner) &&
            Equals(m_Value, other.m_Value);

        public override bool Equals(object obj) =>
            obj is OmniNavigationSelectionStableIdentity other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(m_Owner, m_Value);
    }

    /// <summary>
    /// Editor拡張が独自のUnity選択をLogical焦点と標準Hierarchyへ接続する登録先です。
    /// </summary>
    /// <remarks>
    /// DOTSのEntitySelectionProxyなど、GameObjectを持たないEditor選択だけを対象にします。
    /// GameObjectとComponentは従来のRenderer／Logical.Transform解決が先に処理します。
    /// 登録はDomain Reload前に破棄され、返されたハンドルのDisposeでも明示解除できます。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniNavigationSelectionTargetRegistry
    {
        private sealed class Registration : IDisposable
        {
            internal readonly OmniNavigationSelectionTargetResolver Resolver;
            internal bool Active = true;
            private bool m_ExceptionReported;

            internal Registration(OmniNavigationSelectionTargetResolver resolver)
            {
                Resolver = resolver;
            }

            public void Dispose()
            {
                Unregister(this);
            }

            internal void ReportException(Exception exception)
            {
                if (m_ExceptionReported)
                {
                    return;
                }

                m_ExceptionReported = true;
                Debug.LogException(exception);
            }
        }

        private sealed class HierarchyRegistration : IDisposable
        {
            internal readonly OmniHierarchySelectionNodeResolver Resolver;
            internal bool Active = true;
            private bool m_ExceptionReported;

            internal HierarchyRegistration(OmniHierarchySelectionNodeResolver resolver)
            {
                Resolver = resolver;
            }

            public void Dispose()
            {
                Unregister(this);
            }

            internal void ReportException(Exception exception)
            {
                if (m_ExceptionReported)
                {
                    return;
                }

                m_ExceptionReported = true;
                Debug.LogException(exception);
            }
        }

        private sealed class StableIdentityRegistration : IDisposable
        {
            internal readonly OmniNavigationSelectionStableIdentityResolver Resolver;
            internal bool Active = true;
            private bool m_ExceptionReported;

            internal StableIdentityRegistration(OmniNavigationSelectionStableIdentityResolver resolver)
            {
                Resolver = resolver;
            }

            public void Dispose() => Unregister(this);

            internal void ReportException(Exception exception)
            {
                if (m_ExceptionReported)
                {
                    return;
                }

                m_ExceptionReported = true;
                Debug.LogException(exception);
            }
        }

        private static Registration[] s_Registrations = Array.Empty<Registration>();
        private static HierarchyRegistration[] s_HierarchyRegistrations =
            Array.Empty<HierarchyRegistration>();
        private static StableIdentityRegistration[] s_StableIdentityRegistrations =
            Array.Empty<StableIdentityRegistration>();

        static OmniNavigationSelectionTargetRegistry()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= Clear;
            AssemblyReloadEvents.beforeAssemblyReload += Clear;
            EditorApplication.quitting -= Clear;
            EditorApplication.quitting += Clear;
        }

        /// <summary>
        /// 非GameObject選択を解決するresolverを登録します。後から登録したresolverを先に評価します。
        /// </summary>
        /// <param name="resolver">解決、Unity委譲、未所有のいずれかを返す変換処理。</param>
        /// <returns>登録を解除するためのハンドル。複数回Disposeしても安全です。</returns>
        internal static IDisposable Register(OmniNavigationSelectionTargetResolver resolver)
        {
            if (resolver == null)
            {
                throw new ArgumentNullException(nameof(resolver));
            }

            var registration = new Registration(resolver);
            Registration[] current = s_Registrations;
            var next = new Registration[current.Length + 1];
            Array.Copy(current, next, current.Length);
            next[current.Length] = registration;
            s_Registrations = next;
            return registration;
        }

        /// <summary>
        /// 非GameObject選択を標準Hierarchy nodeへ解決するresolverを登録します。
        /// 後から登録したresolverを先に評価します。
        /// </summary>
        /// <param name="resolver">選択とHierarchy Viewからnodeを解決する処理。</param>
        /// <returns>登録を解除するためのハンドル。複数回Disposeしても安全です。</returns>
        internal static IDisposable RegisterHierarchyNodeResolver(
            OmniHierarchySelectionNodeResolver resolver)
        {
            if (resolver == null)
            {
                throw new ArgumentNullException(nameof(resolver));
            }

            var registration = new HierarchyRegistration(resolver);
            HierarchyRegistration[] current = s_HierarchyRegistrations;
            var next = new HierarchyRegistration[current.Length + 1];
            Array.Copy(current, next, current.Length);
            next[current.Length] = registration;
            s_HierarchyRegistrations = next;
            return registration;
        }

        /// <summary>非GameObject選択の生存中の安定識別子を解決します。</summary>
        internal static IDisposable RegisterStableIdentityResolver(
            OmniNavigationSelectionStableIdentityResolver resolver)
        {
            if (resolver == null)
            {
                throw new ArgumentNullException(nameof(resolver));
            }

            var registration = new StableIdentityRegistration(resolver);
            StableIdentityRegistration[] current = s_StableIdentityRegistrations;
            var next = new StableIdentityRegistration[current.Length + 1];
            Array.Copy(current, next, current.Length);
            next[current.Length] = registration;
            s_StableIdentityRegistrations = next;
            return registration;
        }

        /// <summary>登録元と値の両方を保持し、異なるAdapterの識別子衝突を防ぎます。</summary>
        internal static bool TryResolveStableIdentity(
            UnityEngine.Object selected,
            out OmniNavigationSelectionStableIdentity identity)
        {
            identity = default;
            if (selected == null)
            {
                return false;
            }

            StableIdentityRegistration[] snapshot = s_StableIdentityRegistrations;
            for (int i = snapshot.Length - 1; i >= 0; i--)
            {
                StableIdentityRegistration registration = snapshot[i];
                if (registration == null || !registration.Active)
                {
                    continue;
                }

                try
                {
                    if (registration.Resolver(selected, out object value) && value != null)
                    {
                        identity = new OmniNavigationSelectionStableIdentity(registration, value);
                        return true;
                    }
                }
                catch (Exception exception)
                {
                    registration.ReportException(exception);
                    Unregister(registration);
                }
            }

            return false;
        }

        /// <summary>
        /// 登録済みresolverから選択対象を解決します。resolverの例外は記録・無効化して次候補へ進みます。
        /// </summary>
        /// <param name="selected">GameObjectを持たない現在のUnity選択。</param>
        /// <param name="target">解決されたLogical中心と全直径。</param>
        /// <returns>解決、Unity委譲、または未所有の区分。</returns>
        internal static OmniNavigationSelectionTargetResolution Resolve(
            SceneView sceneView,
            UnityEngine.Object selected,
            out OmniNavigationTarget target)
        {
            target = default;
            if (selected == null)
            {
                return OmniNavigationSelectionTargetResolution.NotHandled;
            }

            Registration[] snapshot = s_Registrations;
            for (int i = snapshot.Length - 1; i >= 0; i--)
            {
                Registration registration = snapshot[i];
                if (registration == null || !registration.Active)
                {
                    continue;
                }

                try
                {
                    OmniNavigationSelectionTargetResolution resolution =
                        registration.Resolver(
                            sceneView, selected, out OmniNavigationTarget candidate);
                    if (resolution == OmniNavigationSelectionTargetResolution.DeferToUnity)
                    {
                        return resolution;
                    }

                    if (resolution == OmniNavigationSelectionTargetResolution.Resolved &&
                        candidate.Diameter >= Omni.Logical.Scalar.Zero)
                    {
                        target = candidate;
                        return resolution;
                    }
                }
                catch (Exception exception)
                {
                    // 外部Editor拡張の不具合でScene Viewナビゲーション全体を停止させません。
                    // 最初の例外を記録した時点で登録を無効化し、ホイールごとの再実行と
                    // Console汚染を避けながら、同じ入力で次のresolverへフォールバックします。
                    registration.ReportException(exception);
                    Unregister(registration);
                }
            }

            return OmniNavigationSelectionTargetResolution.NotHandled;
        }

        /// <summary>
        /// 登録済みresolverから現在のHierarchy Viewに対応するnodeを解決します。
        /// resolverの例外は記録・無効化し、他のEditor拡張へ波及させません。
        /// </summary>
        /// <param name="selected">GameObjectを持たない現在のUnity選択。</param>
        /// <param name="view">同期先の標準Hierarchy View。</param>
        /// <param name="node">解決されたHierarchy node。</param>
        /// <returns>解決、現在利用不能、または未所有の区分。</returns>
        internal static OmniHierarchySelectionNodeResolution ResolveHierarchyNode(
            UnityEngine.Object selected,
            HierarchyView view,
            out HierarchyNode node)
        {
            node = HierarchyNode.Null;
            if (selected == null || view == null)
            {
                return OmniHierarchySelectionNodeResolution.NotHandled;
            }

            HierarchyRegistration[] snapshot = s_HierarchyRegistrations;
            for (int i = snapshot.Length - 1; i >= 0; i--)
            {
                HierarchyRegistration registration = snapshot[i];
                if (registration == null || !registration.Active)
                {
                    continue;
                }

                try
                {
                    OmniHierarchySelectionNodeResolution resolution =
                        registration.Resolver(
                            selected, view, out HierarchyNode candidate);
                    if (resolution == OmniHierarchySelectionNodeResolution.Unavailable)
                    {
                        return resolution;
                    }

                    if (resolution == OmniHierarchySelectionNodeResolution.Resolved)
                    {
                        if (candidate == HierarchyNode.Null)
                        {
                            return OmniHierarchySelectionNodeResolution.Unavailable;
                        }

                        node = candidate;
                        return resolution;
                    }
                }
                catch (Exception exception)
                {
                    // パッケージ固有adapterの不具合で標準Hierarchyを停止させません。
                    // 壊れた登録だけを無効化し、別の選択種別を扱うresolverは維持します。
                    registration.ReportException(exception);
                    Unregister(registration);
                }
            }

            return OmniHierarchySelectionNodeResolution.NotHandled;
        }

        private static void Unregister(Registration registration)
        {
            if (registration == null || !registration.Active)
            {
                return;
            }

            registration.Active = false;
            Registration[] current = s_Registrations;
            int index = Array.IndexOf(current, registration);
            if (index < 0)
            {
                return;
            }

            if (current.Length == 1)
            {
                s_Registrations = Array.Empty<Registration>();
                return;
            }

            var next = new Registration[current.Length - 1];
            if (index > 0)
            {
                Array.Copy(current, 0, next, 0, index);
            }

            if (index < current.Length - 1)
            {
                Array.Copy(current, index + 1, next, index, current.Length - index - 1);
            }

            s_Registrations = next;
        }

        private static void Unregister(HierarchyRegistration registration)
        {
            if (registration == null || !registration.Active)
            {
                return;
            }

            registration.Active = false;
            HierarchyRegistration[] current = s_HierarchyRegistrations;
            int index = Array.IndexOf(current, registration);
            if (index < 0)
            {
                return;
            }

            if (current.Length == 1)
            {
                s_HierarchyRegistrations = Array.Empty<HierarchyRegistration>();
                return;
            }

            var next = new HierarchyRegistration[current.Length - 1];
            if (index > 0)
            {
                Array.Copy(current, 0, next, 0, index);
            }

            if (index < current.Length - 1)
            {
                Array.Copy(current, index + 1, next, index, current.Length - index - 1);
            }

            s_HierarchyRegistrations = next;
        }

        private static void Unregister(StableIdentityRegistration registration)
        {
            if (registration == null || !registration.Active)
            {
                return;
            }

            registration.Active = false;
            StableIdentityRegistration[] current = s_StableIdentityRegistrations;
            int index = Array.IndexOf(current, registration);
            if (index < 0)
            {
                return;
            }

            if (current.Length == 1)
            {
                s_StableIdentityRegistrations = Array.Empty<StableIdentityRegistration>();
                return;
            }

            var next = new StableIdentityRegistration[current.Length - 1];
            if (index > 0)
            {
                Array.Copy(current, 0, next, 0, index);
            }

            if (index < current.Length - 1)
            {
                Array.Copy(current, index + 1, next, index, current.Length - index - 1);
            }

            s_StableIdentityRegistrations = next;
        }

        private static void Clear()
        {
            Registration[] current = s_Registrations;
            s_Registrations = Array.Empty<Registration>();
            for (int i = 0; i < current.Length; i++)
            {
                if (current[i] != null)
                {
                    current[i].Active = false;
                }
            }

            HierarchyRegistration[] hierarchyCurrent = s_HierarchyRegistrations;
            s_HierarchyRegistrations = Array.Empty<HierarchyRegistration>();
            for (int i = 0; i < hierarchyCurrent.Length; i++)
            {
                if (hierarchyCurrent[i] != null)
                {
                    hierarchyCurrent[i].Active = false;
                }
            }

            StableIdentityRegistration[] identityCurrent = s_StableIdentityRegistrations;
            s_StableIdentityRegistrations = Array.Empty<StableIdentityRegistration>();
            for (int i = 0; i < identityCurrent.Length; i++)
            {
                if (identityCurrent[i] != null)
                {
                    identityCurrent[i].Active = false;
                }
            }
        }
    }
}
