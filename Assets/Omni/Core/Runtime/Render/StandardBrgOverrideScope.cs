using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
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
    /// <remarks>
    /// 実行用 Pass は公開されておらず、公開の <see cref="RenderObjects.Create"/> が設定から作ります。設定の材質を作る間だけ
    /// 複製へ替え、すぐ元へ戻すので、保存対象の設定は変わりません。後から Pass が作り直されると元の材質へ戻るため、
    /// 作り直しの原因になる描画器の実体と設定の値を、カメラごとに見比べます。設定を変えずに外部が
    /// <see cref="RenderObjects.Create"/> だけを呼んだ場合は見つけられません。
    /// </remarks>
    internal sealed class StandardBrgOverrideScope : IDisposable
    {
        private readonly Dictionary<Material, Material> copies = new();
        private readonly Dictionary<RenderObjects, Binding> bindings = new();
        private bool disposed;

        private sealed class Binding
        {
            internal Material Source;
            internal Material Copy;
            internal int Index;
            internal PassInputs Inputs;
            internal readonly List<(int Index, ScriptableRenderer Renderer)> Renderers = new();

            /// <summary>この機能を使う描画器を作り、実体を控えます。描画器は作られる時に機能の Create を呼びます。</summary>
            internal void CaptureRenderers(RenderObjects feature)
            {
                Renderers.Clear();
                if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset pipeline) return;
                for (int i = 0; i < pipeline.rendererDataList.Length; i++)
                {
                    ScriptableRendererData data = pipeline.rendererDataList[i];
                    if (data != null && data.rendererFeatures.Contains(feature))
                        Renderers.Add((i, pipeline.GetRenderer(i)));
                }
            }

            internal bool HasSameRenderers()
            {
                if (Renderers.Count == 0) return true;
                if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset pipeline) return false;
                for (int i = 0; i < Renderers.Count; i++)
                {
                    (int index, ScriptableRenderer renderer) = Renderers[i];
                    if (index >= pipeline.rendererDataList.Length || pipeline.rendererDataList[index] == null ||
                        !ReferenceEquals(pipeline.GetRenderer(index), renderer)) return false;
                }
                return true;
            }
        }

        /// <summary>Create が Pass へ写す設定の値です。材質と番号は別に確かめます。</summary>
        private readonly struct PassInputs
        {
            private readonly RenderObjects.RenderObjectsSettings settings;
            private readonly string passTag;
            private readonly RenderPassEvent passEvent;
            private readonly RenderQueueType queue;
            private readonly int layers;
            private readonly string[] passNames;
            private readonly RenderObjects.CustomCameraSettings camera;
            private readonly (bool Override, bool Write, CompareFunction Compare) depth;
            private readonly (bool Override, int Reference, CompareFunction Compare) stencil;
            private readonly (StencilOp Pass, StencilOp Fail, StencilOp DepthFail) stencilOperations;
            private readonly (int Read, int Write) stencilMasks;

            internal PassInputs(RenderObjects.RenderObjectsSettings source)
            {
                settings = source;
                passTag = source.passTag;
                passEvent = source.Event;
                queue = source.filterSettings.RenderQueueType;
                layers = source.filterSettings.LayerMask;
                passNames = source.filterSettings.PassNames;
                camera = source.cameraSettings;
                depth = (source.overrideDepthState, source.enableWrite, source.depthCompareFunction);
                StencilStateData state = source.stencilSettings;
                stencil = (state.overrideStencilState, state.stencilReference, state.stencilCompareFunction);
                stencilOperations = (state.passOperation, state.failOperation, state.zFailOperation);
#if UNITY_6000_7_OR_NEWER
                stencilMasks = (state.stencilReadMask, state.stencilWriteMask);
#else
                stencilMasks = default;
#endif
            }

            internal bool Matches(in PassInputs other) =>
                ReferenceEquals(settings, other.settings) && passTag == other.passTag &&
                passEvent == other.passEvent && queue == other.queue && layers == other.layers &&
                ReferenceEquals(passNames, other.passNames) && ReferenceEquals(camera, other.camera) &&
                depth == other.depth && stencil == other.stencil &&
                stencilOperations == other.stencilOperations && stencilMasks == other.stencilMasks;
        }

        internal bool TryBind(RenderObjects feature, Material source, Shader expectedSource,
            Shader verifiedStandard, int index, out Material effective)
        {
            if (disposed) throw new ObjectDisposedException(nameof(StandardBrgOverrideScope));
            effective = null;
            if (feature == null || !feature.isActive || source == null || expectedSource == null ||
                source.shader != expectedSource || verifiedStandard == null || verifiedStandard == expectedSource ||
                !verifiedStandard.isSupported || index < 0 || index >= source.passCount)
                return false;

            // Create は早すぎる Event を補正して設定へ書き戻す。保存対象の設定は変えない。
            var settings = feature.settings;
            if (settings == null || settings.overrideMode != RenderObjects.RenderObjectsSettings.OverrideMaterialMode.Material ||
                settings.overrideMaterial != source || settings.overrideMaterialPassIndex != index ||
                settings.Event < RenderPassEvent.BeforeRenderingPrePasses)
                return false;

            if (bindings.TryGetValue(feature, out var binding) &&
                (binding.Source != source || binding.Index != index))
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

            if (binding == null)
            {
                binding = new Binding { Source = source, Copy = copy, Index = index };
                bindings.Add(feature, binding);
            }
            // 描画器が後から作られると Pass が元の材質へ戻るので、先に作ってから差し替える。
            binding.CaptureRenderers(feature);
            settings.overrideMaterial = copy;
            try
            {
                feature.Create();
            }
            finally
            {
                settings.overrideMaterial = source;
            }
            binding.Inputs = new PassInputs(settings);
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
                binding.Inputs.Matches(new PassInputs(settings)) && binding.HasSameRenderers();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            // 今の設定から Pass を作り直し、破棄する複製への参照を残さない。
            foreach (var feature in bindings.Keys)
                if (feature != null && feature.settings != null) feature.Create();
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
