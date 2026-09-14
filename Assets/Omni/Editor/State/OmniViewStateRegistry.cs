using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.State
{
    /// <summary>
    /// Scene ViewごとのOmni表示状態を管理します。
    /// InstanceIDと弱参照を使用し、破棄済みEditorオブジェクトを保持しません。
    /// </summary>
    [InitializeOnLoad]
    public static class OmniViewStateRegistry
    {
        private static readonly Dictionary<EntityId, Entry> States = new();

        static OmniViewStateRegistry()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= ClearTransientStates;
            AssemblyReloadEvents.beforeAssemblyReload += ClearTransientStates;
            EditorApplication.quitting -= ClearTransientStates;
            EditorApplication.quitting += ClearTransientStates;
        }

        internal static int Count => States.Count;

        /// <summary>
        /// 指定したScene Viewの状態を取得し、未登録なら新規作成します。
        /// </summary>
        /// <param name="owner">状態を所有するEditorオブジェクト。nullは指定できません。</param>
        /// <returns>ownerに対応する一時的な表示状態。</returns>
        public static OmniViewState GetOrCreate(UnityEngine.Object owner)
        {
            if (owner == null)
            {
                throw new ArgumentNullException(nameof(owner));
            }

            PruneDestroyedOwners();

            EntityId ownerId = owner.GetEntityId();
            if (States.TryGetValue(ownerId, out Entry existing) &&
                existing.TryGetOwner(out UnityEngine.Object registeredOwner) &&
                registeredOwner == owner)
            {
                return existing.State;
            }

            var state = new OmniViewState(owner);
            States[ownerId] = new Entry(owner, state);
            return state;
        }

        /// <summary>破棄済みのScene Viewに属する状態を削除します。</summary>
        /// <returns>削除した状態数。</returns>
        public static int PruneDestroyedOwners()
        {
            if (States.Count == 0)
            {
                return 0;
            }

            List<EntityId> staleIds = null;
            foreach (KeyValuePair<EntityId, Entry> pair in States)
            {
                if (!pair.Value.TryGetOwner(out UnityEngine.Object owner) || owner == null)
                {
                    (staleIds ??= new List<EntityId>()).Add(pair.Key);
                }
            }

            if (staleIds == null)
            {
                return 0;
            }

            foreach (EntityId staleId in staleIds)
            {
                States.Remove(staleId);
            }

            return staleIds.Count;
        }

        /// <summary>Domain Reload、Assembly Reload、Editor終了時に一時状態を破棄します。</summary>
        public static void ClearTransientStates()
        {
            States.Clear();
        }

        private sealed class Entry
        {
            private readonly WeakReference<UnityEngine.Object> m_Owner;

            internal Entry(UnityEngine.Object owner, OmniViewState state)
            {
                m_Owner = new WeakReference<UnityEngine.Object>(owner);
                State = state;
            }

            internal OmniViewState State { get; }

            internal bool TryGetOwner(out UnityEngine.Object owner)
            {
                return m_Owner.TryGetTarget(out owner);
            }
        }
    }
}
