using System;
using System.Collections.Generic;
using Omni.Converter;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 検証カメラの対数描画要求中だけ、MeshRenderer の素材スロットを事前生成済みの対数版へ切り替えます。
    /// </summary>
    internal sealed class RenderComparisonMaterialScope : IDisposable
    {
        private readonly Dictionary<Material, Material> m_Temporary = new();
        private readonly List<(MeshRenderer Renderer, Material[] Original, Material[] Replacement)> m_Slots = new();
        private int m_Applied;
        private bool m_Disposed;

        /// <summary>全スロットの変換先を確認してから変更します。途中で失敗した場合も元に戻します。</summary>
        internal static RenderComparisonMaterialScope Apply(IEnumerable<MeshRenderer> renderers)
        {
            var scope = new RenderComparisonMaterialScope();
            try
            {
                var visited = new HashSet<MeshRenderer>();
                foreach (MeshRenderer renderer in renderers)
                {
                    if (renderer == null || !visited.Add(renderer))
                    {
                        throw new InvalidOperationException("比較対象の Renderer が消失したか重複しています。");
                    }

                    Material[] original = renderer.sharedMaterials;
                    var replacement = new Material[original.Length];
                    for (int index = 0; index < original.Length; index++)
                    {
                        if (original[index] != null)
                        {
                            replacement[index] = scope.GetTemporary(original[index]);
                        }
                    }
                    scope.m_Slots.Add((renderer, original, replacement));
                }
                if (scope.m_Temporary.Count == 0)
                {
                    throw new InvalidOperationException("比較対象の素材がありません。");
                }

                foreach (var slots in scope.m_Slots)
                {
                    scope.m_Applied++;
                    slots.Renderer.sharedMaterials = slots.Replacement;
                }
                RadialGlobalRenderSystem.MarkDirty();
                return scope;
            }
            catch
            {
                scope.Dispose();
                throw;
            }
        }

        private Material GetTemporary(Material source)
        {
            if (m_Temporary.TryGetValue(source, out Material temporary))
            {
                return temporary;
            }
            if (!EditorUtility.IsPersistent(source) || RadialMaterialContract.DeclaresRadialTransform(source))
            {
                throw new InvalidOperationException("変換前の永続素材が必要です。 " + source.name);
            }
            if (!RadialMaterialPreparationService.TryResolveRadialShader(
                    source.shader, false, out Shader expected, out bool changed, out string reason) ||
                changed || expected == null || expected == source.shader || !expected.isSupported)
            {
                throw new InvalidOperationException("事前生成した対数シェーダーを確認できません。 " + source.name + " " + reason);
            }

            string path = RadialMaterialConverter.GetOmniMaterialOutputPath(source);
            Material generated = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<Material>(path);
            if (generated == null || generated.shader != expected || !RadialMaterialContract.DeclaresRadialTransform(generated))
            {
                throw new InvalidOperationException("既存変換器の生成素材を確認できません。 " + source.name);
            }

            temporary = new Material(generated) { hideFlags = HideFlags.HideAndDontSave };
            m_Temporary.Add(source, temporary);
            // 生成素材の Shader を使い、撮影時点の元素材の値とキーワードを変換器と同じ順序で転写します。
            temporary.CopyPropertiesFromMaterial(source);
            temporary.shader = expected;
            temporary.shaderKeywords = source.shaderKeywords;
            return temporary;
        }

        /// <summary>元の全スロットを戻してから、この要求で作った素材だけを破棄します。</summary>
        public void Dispose()
        {
            if (m_Disposed)
            {
                return;
            }
            m_Disposed = true;

            for (int index = m_Applied - 1; index >= 0; index--)
            {
                var slots = m_Slots[index];
                if (slots.Renderer != null)
                {
                    slots.Renderer.sharedMaterials = slots.Original;
                }
            }
            foreach (Material temporary in m_Temporary.Values)
            {
                Object.DestroyImmediate(temporary);
            }
            if (m_Applied != 0)
            {
                RadialGlobalRenderSystem.MarkDirty();
            }
        }
    }
}
