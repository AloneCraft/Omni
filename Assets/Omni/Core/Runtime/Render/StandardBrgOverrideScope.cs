using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni
{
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
                settings.overrideMaterial != source || settings.overrideMaterialPassIndex != index ||
                passField.GetValue(feature) is not RenderObjectsPass pass ||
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
