using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni
{
    /// <summary>有効な URP の検査結果。実行用の複製は backend 側だけで所有します。</summary>
    [Serializable]
    internal sealed class StandardBrgOverridePlan
    {
        // Player の Scene に検査した参照をそのまま渡す。実行用 Material は保存しない。
        [Serializable]
        private struct Entry : IEquatable<Entry>
        {
            public RenderObjects Feature;
            public Material Source;
            public Shader Original;
            public Shader Generated;
            public int Index;
            public int MaterialCrc;
            public Hash128 Dependency;

            public bool Equals(Entry other) =>
                Feature == other.Feature && Source == other.Source && Original == other.Original &&
                Generated == other.Generated && Index == other.Index && MaterialCrc == other.MaterialCrc &&
                Dependency.Equals(other.Dependency);
        }

        [SerializeField] private UniversalRenderPipelineAsset pipeline;
        [SerializeField] private List<Entry> entries = new();

        internal StandardBrgOverridePlan(UniversalRenderPipelineAsset pipeline) => this.pipeline = pipeline;

        internal int Count => entries.Count;

        internal bool IsCurrentPipeline =>
            pipeline != null && UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline == pipeline;

        internal void Add(RenderObjects feature, Material source, Shader generated, int index, Hash128 dependency) =>
            entries.Add(new Entry
            {
                Feature = feature, Source = source, Original = source.shader, Generated = generated,
                Index = index, MaterialCrc = source.ComputeCRC(), Dependency = dependency
            });

        internal static bool TrySelect(IReadOnlyList<StandardBrgOverridePlan> plans,
            out StandardBrgOverridePlan selected, out string reason)
        {
            selected = null;
            reason = string.Empty;
            if (plans == null)
            {
                reason = "Missing standard BRG pipeline manifest.";
                return false;
            }
            foreach (var candidate in plans)
            {
                if (candidate == null || candidate.pipeline == null || candidate.entries == null)
                {
                    reason = "Incomplete standard BRG pipeline manifest.";
                    return false;
                }
                if (!candidate.IsCurrentPipeline) continue;
                foreach (var entry in candidate.entries)
                {
                    if (entry.Feature == null || entry.Source == null || entry.Original == null ||
                        entry.Generated == null || entry.Index < 0)
                    {
                        reason = "Incomplete standard BRG override in the active URP asset.";
                        return false;
                    }
                }
                if (selected != null)
                {
                    reason = "Duplicate standard BRG plans for the active URP asset.";
                    return false;
                }
                selected = candidate;
            }
            if (selected != null) return true;
            reason = "No standard BRG plan for the active URP asset.";
            return false;
        }

        internal bool Matches(StandardBrgOverridePlan other)
        {
            if (other == null || pipeline != other.pipeline || Count != other.Count) return false;
            for (int i = 0; i < Count; i++)
                if (!entries[i].Equals(other.entries[i])) return false;
            return true;
        }

        internal bool TryApply(StandardBrgOverrideScope scope, bool initial, out string reason)
        {
            reason = string.Empty;
            if (!IsCurrentPipeline)
            {
                reason = "The active URP asset changed after standard BRG validation.";
                return false;
            }

            try
            {
                if (initial) WarmGeneratedVariants();
                foreach (var entry in entries)
                {
                    if (!initial && scope.IsCurrent(entry.Feature, entry.Source, entry.Original, entry.Generated, entry.Index))
                        continue;
                    if (!scope.TryBind(entry.Feature, entry.Source, entry.Original, entry.Generated, entry.Index, out _))
                    {
                        reason = $"The verified Render Objects override changed or is unavailable (pass {entry.Index}).";
                        return false;
                    }
                }
                return true;
            }
            catch (Exception error)
            {
                reason = "Standard BRG override preparation failed: " + error.Message;
                return false;
            }
        }

        private void WarmGeneratedVariants()
        {
            var variants = new ShaderVariantCollection();
            try
            {
                foreach (var entry in entries)
                {
                    var variant = new ShaderVariantCollection.ShaderVariant(
                        entry.Generated, UnityEngine.Rendering.PassType.Normal, "DOTS_INSTANCING_ON");
                    if (!variants.Contains(variant) && !variants.Add(variant))
                        throw new InvalidOperationException("Missing DOTS variant: " + entry.Generated.name);
                }
#if UNITY_EDITOR
                // 非同期のままでは isWarmedUp が true でも初回のステンシル描画に間に合わない。
                // 上書き用 DOTS バリアントの準備中だけ同期し、描画前に元の設定に戻す。
                bool previousAsync = UnityEditor.ShaderUtil.allowAsyncCompilation;
                try
                {
                    UnityEditor.ShaderUtil.allowAsyncCompilation = false;
                    variants.WarmUp();
                }
                finally
                {
                    UnityEditor.ShaderUtil.allowAsyncCompilation = previousAsync;
                }
#else
                variants.WarmUp();
#endif
                if (!variants.isWarmedUp)
                    throw new InvalidOperationException("Standard BRG variant warmup did not complete.");
            }
            finally
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(variants);
                else UnityEngine.Object.DestroyImmediate(variants);
            }
        }
    }

    /// <summary>
    /// 検査済みの標準 BRG 用 Shader を Render Objects の実行用 Pass だけに適用します。
    /// 同じ準備単位で使う Renderer Data を一緒に扱い、解除時は複製を破棄する前に参照を戻します。
    /// </summary>
    internal sealed class StandardBrgOverrideScope : IDisposable
    {
        // URP 17.6 / 17.7 は Create 時に設定を非公開の Pass へコピーする。
        // 未知のレイアウトでは保存対象の設定を代わりに変更しない。
        private readonly FieldInfo passField = typeof(RenderObjects).GetField(
            "renderObjectsPass", BindingFlags.Instance | BindingFlags.NonPublic);
        private readonly Dictionary<Material, Material> copies = new();
        private readonly Dictionary<RenderObjects, Binding> bindings = new();
        private bool disposed;

        private readonly struct Binding
        {
            internal readonly RenderObjectsPass Pass;
            internal readonly Material Source;
            internal readonly Material Copy;
            internal readonly int Index;

            internal Binding(RenderObjectsPass pass, Material source, Material copy, int index)
            {
                Pass = pass;
                Source = source;
                Copy = copy;
                Index = index;
            }

            internal void Restore()
            {
                if (ReferenceEquals(Pass.overrideMaterial, Copy))
                    Pass.overrideMaterial = Source;
            }
        }

        internal bool TryBind(RenderObjects feature, Material source, Shader expectedSource,
            Shader verifiedStandard, int index, out Material effective)
        {
            if (disposed) throw new ObjectDisposedException(nameof(StandardBrgOverrideScope));
            effective = null;
            if (feature == null || !feature.isActive || source == null || expectedSource == null ||
                source.shader != expectedSource || verifiedStandard == null || verifiedStandard == expectedSource ||
                !verifiedStandard.isSupported || index < 0 || index >= source.passCount ||
                passField?.FieldType != typeof(RenderObjectsPass))
                return false;

            var settings = feature.settings;
            if (settings == null || settings.overrideMode != RenderObjects.RenderObjectsSettings.OverrideMaterialMode.Material ||
                settings.overrideMaterial != source || settings.overrideMaterialPassIndex != index)
                return false;

            // 未使用の Renderer Data では URP がまだ Create を呼んでいない場合がある。
            // Create が Event を補正する入力や独自派生型には触れない。
            if (passField.GetValue(feature) == null && feature.GetType() == typeof(RenderObjects) &&
                settings.Event >= RenderPassEvent.BeforeRenderingPrePasses)
                feature.Create();
            if (passField.GetValue(feature) is not RenderObjectsPass pass ||
                pass.overrideMaterialPassIndex != index || pass.overrideShader != null)
                return false;

            bool bound = bindings.TryGetValue(feature, out var previous);
            if (bound && (previous.Source != source || previous.Index != index))
                return false;
            bool samePass = bound && ReferenceEquals(previous.Pass, pass);
            if (pass.overrideMaterial != (samePass ? previous.Copy : source))
                return false;

            if (!copies.TryGetValue(source, out Material copy))
            {
                copy = new Material(source) { shader = verifiedStandard, hideFlags = HideFlags.HideAndDontSave };
                copies.Add(source, copy);
            }
            if (copy == null || copy.shader != verifiedStandard || copy.passCount != source.passCount)
                return false;

            // プロパティ変更は準備・再適用の境界で同期する。通常 Renderer もこの Pass を使うため
            // DOTS キーワードは固定せず、描画コマンドごとに Unity に選択させる。
            copy.CopyPropertiesFromMaterial(source);
            copy.enableInstancing = true;
            copy.renderQueue = source.rawRenderQueue;
            copy.shaderKeywords = source.shaderKeywords;
            copy.globalIlluminationFlags = source.globalIlluminationFlags;
            copy.doubleSidedGI = source.doubleSidedGI;
            for (int i = 0; i < source.passCount; i++)
            {
                string name = source.GetPassName(i);
                if (name != copy.GetPassName(i)) return false;
                if (!string.IsNullOrEmpty(name))
                    copy.SetShaderPassEnabled(name, source.GetShaderPassEnabled(name));
            }

            if (bound && !samePass) previous.Restore();
            bindings[feature] = new Binding(pass, source, copy, index);
            pass.overrideMaterial = copy;
            effective = copy;
            return true;
        }

        internal bool IsCurrent(RenderObjects feature, Material source, Shader original, Shader generated, int index)
        {
            if (disposed || feature == null || !feature.isActive || source == null || original == null ||
                source.shader != original || generated == null || !bindings.TryGetValue(feature, out var binding))
                return false;
            var settings = feature.settings;
            return settings != null && settings.overrideMode == RenderObjects.RenderObjectsSettings.OverrideMaterialMode.Material &&
                settings.overrideMaterial == source && settings.overrideMaterialPassIndex == index &&
                binding.Source == source && binding.Copy != null && binding.Copy.shader == generated &&
                ReferenceEquals(passField.GetValue(feature), binding.Pass) &&
                binding.Pass.overrideMaterial == binding.Copy && binding.Pass.overrideMaterialPassIndex == index &&
                binding.Pass.overrideShader == null;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (var binding in bindings.Values) binding.Restore();
            bindings.Clear();
            foreach (var copy in copies.Values)
            {
                if (copy == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(copy);
                else UnityEngine.Object.DestroyImmediate(copy);
            }
            copies.Clear();
        }
    }
}
