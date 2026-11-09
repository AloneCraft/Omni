using System;
using System.Collections.Generic;

namespace Omni.VersionedConversion
{
    /// <summary>版別実装を登録し、適合するものが一つだけの場合に取得します。</summary>
    /// <typeparam name="T">版別実装が共通入口へ提供する契約。</typeparam>
    public sealed class VersionedConverterCatalog<T> where T : class
    {
        private sealed class Entry
        {
            internal ConverterCandidate Candidate;
            internal T Converter;
        }

        private sealed class Registration : IDisposable
        {
            private VersionedConverterCatalog<T> owner;
            private readonly Entry entry;

            internal Registration(VersionedConverterCatalog<T> owner, Entry entry)
            {
                this.owner = owner;
                this.entry = entry;
            }

            public void Dispose()
            {
                VersionedConverterCatalog<T> current = owner;
                if (current == null) return;
                lock (current.sync)
                {
                    if (owner == null) return;
                    current.entries.Remove(entry);
                    owner = null;
                }
            }
        }

        private readonly object sync = new object();
        private readonly List<Entry> entries = new List<Entry>();

        /// <summary>登録の寿命は返されたハンドルが所有し、重複登録は選択時に拒否します。</summary>
        public IDisposable Register(ConverterCandidate candidate, T converter)
        {
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            if (converter == null) throw new ArgumentNullException(nameof(converter));
            var entry = new Entry { Candidate = candidate, Converter = converter };
            lock (sync) entries.Add(entry);
            return new Registration(this, entry);
        }

        /// <summary>登録内容と現在の環境を毎回照合し、過去の選択をキャッシュしません。</summary>
        public bool TryResolve(string editorVersion, string editorRevision, IEnumerable<PackageIdentity> installedPackages,
            string requestedId, out T converter, out string reason)
        {
            converter = null;
            lock (sync)
            {
                var candidates = new List<ConverterCandidate>(entries.Count);
                foreach (Entry entry in entries) candidates.Add(entry.Candidate);
                if (!VersionedConverterSelection.TrySelect(candidates, editorVersion, editorRevision, installedPackages,
                        requestedId, out ConverterCandidate selected, out reason)) return false;
                foreach (Entry entry in entries)
                {
                    if (!ReferenceEquals(entry.Candidate, selected)) continue;
                    converter = entry.Converter;
                    return true;
                }
                reason = "Selected converter is no longer registered.";
                return false;
            }
        }
    }
}
