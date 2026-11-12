using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Build
{
    /// <summary>
    /// 仮想シャドウマップ（<see cref="OmniVirtualShadowsFeature"/>）を使う Player ビルドの間だけ、画面空間の影を受ける Shader の組合せ
    /// （<c>_MAIN_LIGHT_SHADOWS_SCREEN</c>）を Player に残します。
    /// <para>
    /// 仮想シャドウマップは、結果を URP の画面空間の影のテクスチャへ書き、標準の受け手（URP Lit・Radial Lit）にはこのキーワードで受けさせます。
    /// URP は、ビルドに入る URP 資産の Renderer のどれにも有効な URP の ScreenSpaceShadows Feature が無いと、この組合せを Player から外します
    /// （ShaderBuildPreprocessor・ShaderScriptableStripper）。外れると、仮想シャドウマップが働く間、標準の受け手が正しく描かれません
    /// （2026-11-12、EarthToMoon の Windows Player で施設と乗り物が青一色になった。Editor は組合せをその場で作るので起きない）。
    /// </para>
    /// <para>
    /// そこで、有効な ScreenSpaceShadows Feature だけを持つ Renderer を作り、ビルドの間だけ URP 資産の Renderer の一覧の末尾へ足します。
    /// この Renderer はどのカメラも使わないので、実行時の描画は変わりません（URP の画面空間の影のパスは走りません）。
    /// Dispose で一覧から外し、作った Renderer を消します。仮想シャドウマップの Feature が無い URP 資産と、もともと ScreenSpaceShadows を
    /// 持つ URP 資産は触りません。
    /// </para>
    /// </summary>
    public sealed class OmniVirtualShadowVariantsBuildScope : IDisposable
    {
        private const string ScreenSpaceShadowsTypeName =
            "UnityEngine.Rendering.Universal.ScreenSpaceShadows, Unity.RenderPipelines.Universal.Runtime";
        private const string Folder = "Assets/Radial/VirtualShadows";
        private const string RendererListProperty = "m_RendererDataList";

        private readonly List<string> m_AssetPaths = new List<string>();
        private readonly List<string> m_RendererPaths = new List<string>();
        private bool m_Disposed;

        private OmniVirtualShadowVariantsBuildScope()
        {
        }

        /// <summary>足した URP 資産の数（0 なら何も変えていません）。</summary>
        public int PatchedAssetCount => this.m_AssetPaths.Count;

        /// <summary>ビルド先の品質レベルが参照する URP 資産を対象にします。品質レベルを絞るときは、絞ったあとに呼びます。</summary>
        public static OmniVirtualShadowVariantsBuildScope Begin(BuildTarget target)
        {
            NamedBuildTarget named = NamedBuildTarget.FromBuildTargetGroup(BuildPipeline.GetBuildTargetGroup(target));
            QualitySettings.GetRenderPipelineAssetsForPlatform(
                named.TargetName, out HashSet<UniversalRenderPipelineAsset> assets, out bool allOverridden);
            var list = new List<UniversalRenderPipelineAsset>(assets);
            if ((list.Count == 0 || !allOverridden) &&
                GraphicsSettings.defaultRenderPipeline is UniversalRenderPipelineAsset defaultAsset &&
                !list.Contains(defaultAsset))
            {
                list.Add(defaultAsset);
            }

            return Begin(list);
        }

        internal static OmniVirtualShadowVariantsBuildScope Begin(IReadOnlyList<UniversalRenderPipelineAsset> assets)
        {
            var scope = new OmniVirtualShadowVariantsBuildScope();
            Type featureType = Type.GetType(ScreenSpaceShadowsTypeName);
            try
            {
                foreach (UniversalRenderPipelineAsset asset in assets)
                {
                    if (asset == null || !NeedsVariants(asset, featureType))
                    {
                        continue;
                    }

                    if (featureType == null)
                    {
                        throw new BuildFailedException(
                            "URP の ScreenSpaceShadows Feature の型が見つかりません（" + ScreenSpaceShadowsTypeName +
                            "）。仮想シャドウマップの影を受ける Shader の組合せを Player に残せません。");
                    }

                    scope.Patch(asset, featureType);
                }
            }
            catch
            {
                scope.Dispose();
                throw;
            }

            return scope;
        }

        /// <summary>有効な仮想シャドウマップの Feature があり、有効な ScreenSpaceShadows Feature が無い URP 資産か。</summary>
        internal static bool NeedsVariants(UniversalRenderPipelineAsset asset, Type screenSpaceShadowsType)
        {
            bool usesVirtualShadows = false;
            foreach (ScriptableRendererData data in asset.rendererDataList)
            {
                if (data == null)
                {
                    continue;
                }

                foreach (ScriptableRendererFeature feature in data.rendererFeatures)
                {
                    if (feature == null || !feature.isActive)
                    {
                        continue;
                    }

                    if (feature is OmniVirtualShadowsFeature)
                    {
                        usesVirtualShadows = true;
                    }
                    else if (screenSpaceShadowsType != null && screenSpaceShadowsType.IsInstanceOfType(feature))
                    {
                        return false;
                    }
                }
            }

            return usesVirtualShadows;
        }

        private void Patch(UniversalRenderPipelineAsset asset, Type featureType)
        {
            string assetPath = AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrEmpty(assetPath))
            {
                throw new BuildFailedException("URP 資産 '" + asset.name + "' は保存された資産ではないので、Renderer を足せません。");
            }

            Directory.CreateDirectory(Folder);
            string rendererPath = Folder + "/" + asset.name + "_VirtualShadowVariants_Renderer.asset";
            AssetDatabase.DeleteAsset(rendererPath);
            var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
            // 描き方は、仮想シャドウマップを持つ Renderer と同じにする（Forward の Renderer が増えると、Lit 系に Forward 用の組合せが残る）。
            foreach (ScriptableRendererData data in asset.rendererDataList)
            {
                if (data is UniversalRendererData universal &&
                    universal.rendererFeatures.Exists(f => f is OmniVirtualShadowsFeature && f.isActive))
                {
                    renderer.renderingMode = universal.renderingMode;
                    break;
                }
            }

            AssetDatabase.CreateAsset(renderer, rendererPath);
            var feature = (ScriptableRendererFeature)ScriptableObject.CreateInstance(featureType);
            feature.name = "ScreenSpaceShadows";
            AssetDatabase.AddObjectToAsset(feature, renderer);
            renderer.rendererFeatures.Add(feature);
            renderer.SetDirty();
            EditorUtility.SetDirty(renderer);
            AssetDatabase.SaveAssetIfDirty(renderer);
            this.m_RendererPaths.Add(rendererPath);

            var serialized = new SerializedObject(asset);
            SerializedProperty list = serialized.FindProperty(RendererListProperty);
            if (list == null || !list.isArray)
            {
                throw new BuildFailedException("URP 資産の Renderer の一覧（" + RendererListProperty + "）が見つかりません。");
            }

            int index = list.arraySize;
            list.InsertArrayElementAtIndex(index);
            list.GetArrayElementAtIndex(index).objectReferenceValue = renderer;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
            this.m_AssetPaths.Add(assetPath);
            Debug.Log("[Omni Virtual Shadows] ビルドの間だけ、URP 資産 '" + asset.name +
                      "' に画面空間の影の組合せを残すための Renderer を足しました: " + rendererPath);
        }

        public void Dispose()
        {
            if (this.m_Disposed)
            {
                return;
            }

            this.m_Disposed = true;
            var failures = new List<string>();
            for (int i = 0; i < this.m_AssetPaths.Count; i++)
            {
                var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(this.m_AssetPaths[i]);
                if (asset == null)
                {
                    failures.Add(this.m_AssetPaths[i]);
                    continue;
                }

                var serialized = new SerializedObject(asset);
                SerializedProperty list = serialized.FindProperty(RendererListProperty);
                bool removed = false;
                for (int k = list.arraySize - 1; k >= 0; k--)
                {
                    UnityEngine.Object value = list.GetArrayElementAtIndex(k).objectReferenceValue;
                    if (value != null && this.m_RendererPaths.Contains(AssetDatabase.GetAssetPath(value)))
                    {
                        // 参照を空にしてから要素を消す（参照が入ったままの DeleteArrayElementAtIndex は、空にするだけで要素が残る）。
                        list.GetArrayElementAtIndex(k).objectReferenceValue = null;
                        list.DeleteArrayElementAtIndex(k);
                        removed = true;
                    }
                }

                serialized.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(asset);
                AssetDatabase.SaveAssetIfDirty(asset);
                if (!removed)
                {
                    failures.Add(this.m_AssetPaths[i]);
                }
            }

            foreach (string path in this.m_RendererPaths)
            {
                AssetDatabase.DeleteAsset(path);
            }

            if (failures.Count > 0)
            {
                string message = "[Omni Virtual Shadows] ビルド用に足した Renderer を、URP 資産から外せませんでした: " +
                                 string.Join(", ", failures);
                Debug.LogError(message);
                throw new InvalidOperationException(message);
            }
        }
    }
}
