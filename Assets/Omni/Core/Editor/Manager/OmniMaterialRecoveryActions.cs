using System;
using System.Collections.Generic;
using Omni.Converter;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>中断記録を順に復旧し、照合できない対象と後続を保護する。</summary>
    internal static class OmniMaterialRecoveryActions
    {
        internal readonly struct Outcome
        {
            internal Outcome(int recovered, int remaining, string reason) { Recovered = recovered; Remaining = remaining; Reason = reason ?? string.Empty; }
            internal int Recovered { get; }
            internal int Remaining { get; }
            internal string Reason { get; }
        }

        internal static int CountPending(OmniMaterialShaderMappingStore store)
        {
            if (store == null) return 0;
            int count = 0;
            foreach (var entry in store.Entries) if (entry != null && entry.RestorePending) count++;
            return count;
        }

        internal static Outcome Recover(OmniMaterialShaderMappingStore store, Func<Material, OmniMaterialShaderSwitchService.Result> recover)
        {
            if (recover == null) throw new ArgumentNullException(nameof(recover));
            if (store == null) return new Outcome(0, 0, string.Empty);
            var pending = new List<OmniMaterialShaderMappingStore.Entry>();
            foreach (var entry in store.Entries) if (entry != null && entry.RestorePending) pending.Add(entry);
            int done = 0;
            foreach (var entry in pending)
            {
                if (entry.Material == null) return new Outcome(done, CountPending(store), "A pending Material is missing; its record was preserved.");
                var result = recover(entry.Material);
                if (!result.Succeeded) return new Outcome(done, CountPending(store), result.Reason);
                var remaining = store.Find(entry.Material);
                if (remaining != null && remaining.RestorePending)
                    return new Outcome(done, CountPending(store), "The Material recovery record was not cleared.");
                done++;
            }
            return new Outcome(done, CountPending(store), string.Empty);
        }
    }
}
