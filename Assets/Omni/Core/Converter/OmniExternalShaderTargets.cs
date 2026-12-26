using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>外部描画用に準備済みの Shader 対応を、所有ハンドルの存続中だけ公開する。</summary>
    internal static class OmniExternalShaderTargets
    {
        private sealed class Entry { internal Shader Source; internal Shader Target; }
        private static readonly Dictionary<Material, Entry> Targets = new Dictionary<Material, Entry>();

        internal static IDisposable Register(Material material, Shader source, Shader target)
        {
            if (material == null || source == null || target == null || source == target)
                throw new ArgumentException("An external Shader mapping requires a Material and distinct Shader assets.");
            if (Targets.ContainsKey(material)) throw new InvalidOperationException("External Material is already registered.");
            var entry = new Entry { Source = source, Target = target };
            Targets.Add(material, entry);
            return new Registration(material, entry);
        }

        internal static bool TryResolve(Material material, out Shader target)
        {
            target = null;
            if (material == null || !Targets.TryGetValue(material, out var entry)) return false;
            if (material.shader == entry.Source || material.shader == entry.Target) target = entry.Target;
            return true;
        }

        /// <summary>登録した Material が対数用シェーダーに切り替わっていれば、元のシェーダーを返す。</summary>
        internal static bool TryResolveSource(Material material, out Shader source)
        {
            source = null;
            if (material == null || !Targets.TryGetValue(material, out var entry) || material.shader != entry.Target) return false;
            source = entry.Source;
            return true;
        }

        private sealed class Registration : IDisposable
        {
            private Material material;
            private readonly Entry entry;
            internal Registration(Material material, Entry entry) { this.material = material; this.entry = entry; }
            public void Dispose()
            {
                if (ReferenceEquals(material, null)) return;
                if (Targets.TryGetValue(material, out var current) && ReferenceEquals(current, entry)) Targets.Remove(material);
                material = null;
            }
        }
    }
}
