using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Build
{
    /// <summary>
    /// URPのSSAO core resourceを、Omniが利用者の環境に生成したRadial/Standard両対応shaderへ
    /// 接続します。内部APIの型、field/property形状が変わった場合はFail Closedします（Unity／URPの版の一致は求めません）。
    /// 生成物（<c>Assets/Radial</c>）は追跡しないため、無い環境ではURP原本のまま使い、対数への切替で生成して接続します。
    /// 接続後に生成物が失われても、起動時と切替の前にURP原本へ戻します（自己修復）。
    /// </summary>
    [InitializeOnLoad]
    internal static class OmniSsaoResourceAdapter
    {
        internal const string SourceShaderPath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Utils/ScreenSpaceAmbientOcclusion.shader";

        private static System.Func<string> s_Generator;

        /// <summary>SSAO shaderの生成器を登録します（Managerが登録。Editor assemblyはManagerを参照しません）。</summary>
        internal static void RegisterGenerator(System.Func<string> generator) => s_Generator = generator;

        private const string ResourceTypeName =
            "UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusionCoreResources";
        private const string FieldName = "m_RasterizationShader";
        private const string PropertyName = "RasterizationShader";

        private static Type s_Type;
        private static FieldInfo s_Field;
        private static PropertyInfo s_Property;
        private static MethodInfo s_Getter;
        private static FieldInfo s_FeatureShader;
        private static FieldInfo s_FeaturePass;
        private static FieldInfo s_PassMaterial;
        private static bool s_BindingDirty = true;

        static OmniSsaoResourceAdapter()
        {
            EditorApplication.delayCall += () =>
            {
                TryHealMissingGenerated(out _);
                SynchronizeInstalledFeatures();
            };
            EditorApplication.projectChanged += MarkBindingDirty;
            RenderPipelineManager.activeRenderPipelineTypeChanged += MarkBindingDirty;
            RenderPipelineManager.beginContextRendering += (_, _) => SynchronizeInstalledFeatures();
        }

        private static void MarkBindingDirty() => s_BindingDirty = true;

        /// <summary>
        /// プロジェクトの全RendererDataを読み込んで保持し、SSAO featureのshader cacheを共有resourceへ今すぐ揃えます
        /// （ビルドの準備から呼びます）。通常の同期は描画の直前に行うため、描画の起きない背面のEditorやbatchmodeでは
        /// featureが古いshaderを持ち続けます。また、同期の後に初めて読み込まれたfeatureはcacheが空のままです。どちらも
        /// ビルドの検査（<see cref="OmniForwardRenderingPathValidator"/>）が「SSAO runtime shader cache is stale」で止まります。
        /// </summary>
        internal static void SynchronizeLoadedFeatures()
        {
            // 検査は読み込み済みの全featureを見るので、同期の後に読み込まれ直して未同期のものが出ないよう、参照を持ち続ける。
            s_HeldRenderers.Clear();
            foreach (string guid in AssetDatabase.FindAssets("t:UniversalRendererData"))
            {
                var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(AssetDatabase.GUIDToAssetPath(guid));
                if (data != null) s_HeldRenderers.Add(data);
            }
            MarkBindingDirty();
            if (!EditorApplication.isCompiling)
                SynchronizeDirtyFeatures();
        }

        private static readonly System.Collections.Generic.List<UniversalRendererData> s_HeldRenderers = new();

        private static void SynchronizeInstalledFeatures()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return;
            SynchronizeDirtyFeatures();
        }

        private static void SynchronizeDirtyFeatures()
        {
            if (!s_BindingDirty) return;
            if (!TryGetResources(out object resources, out _)) return;
            Shader expected = s_Field.GetValue(resources) as Shader;
            // 未導入のプロジェクトや、別所有者のresourceへ自動インストールしない。
            if (expected == null || AssetDatabase.GetAssetPath(expected) != GeneratedShaderPath)
                return;
            s_BindingDirty = false;
            foreach (ScreenSpaceAmbientOcclusion feature in Resources.FindObjectsOfTypeAll<ScreenSpaceAmbientOcclusion>())
            {
                if (!EditorUtility.IsPersistent(feature)) continue;
                if (!TrySynchronizeFeature(feature, expected, out string error))
                    Debug.LogError("[Omni SSAO] " + error, feature);
            }
        }

        /// <summary>利用者の環境に生成したSSAO shaderの資産パスです。</summary>
        internal static string GeneratedShaderPath =>
            Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(SourceShaderPath);

        /// <summary>
        /// 共有resourceが、失われた生成物を指している（参照が解決できない）ときだけ、URP原本へ戻します。
        /// 他の所有者が設定した値は上書きしません。
        /// </summary>
        internal static bool TryHealMissingGenerated(out string message)
        {
            message = string.Empty;
            if (!TryGetResources(out object resources, out _))
                return false;
            if (s_Field.GetValue(resources) is Shader current && current != null)
                return false;
            Shader source = AssetDatabase.LoadAssetAtPath<Shader>(SourceShaderPath);
            if (source == null)
                return false;
            s_Property.SetValue(resources, source);
            SaveAndReinitialize();
            message = "The Omni SSAO shader was missing (Assets/Radial is not tracked); restored the URP SSAO shader.";
            Debug.LogWarning("[Omni SSAO] " + message);
            return true;
        }

        internal static bool TryValidateContract(out string error)
        {
            s_Type ??= typeof(UniversalRenderPipelineAsset).Assembly.GetType(
                ResourceTypeName, false);
            if (s_Type == null)
            {
                error = ResourceTypeName + " is unavailable.";
                return false;
            }

            s_Field ??= s_Type.GetField(
                FieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            s_Property ??= s_Type.GetProperty(
                PropertyName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (s_Field == null || s_Field.FieldType != typeof(Shader) ||
                s_Property == null || s_Property.PropertyType != typeof(Shader) ||
                s_Property.SetMethod == null)
            {
                error =
                    $"URP 17.6 SSAO resource contract changed at {FieldName}/{PropertyName}.";
                return false;
            }

            s_FeatureShader ??= typeof(ScreenSpaceAmbientOcclusion).GetField(
                FieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            s_FeaturePass ??= typeof(ScreenSpaceAmbientOcclusion).GetField(
                "m_AAOPass", BindingFlags.Instance | BindingFlags.NonPublic);
            s_PassMaterial ??= s_FeaturePass?.FieldType.GetField(
                "m_Material", BindingFlags.Instance | BindingFlags.NonPublic);
            if (s_FeatureShader?.FieldType != typeof(Shader) ||
                s_PassMaterial?.FieldType != typeof(Material))
            {
                error = "URP 17.6 SSAO feature/pass cache contract changed.";
                return false;
            }

            if (s_Getter == null)
            {
                MethodInfo definition = typeof(GraphicsSettings).GetMethods(
                        BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(method =>
                        method.Name == "TryGetRenderPipelineSettings" &&
                        method.IsGenericMethodDefinition &&
                        method.GetGenericArguments().Length == 1 &&
                        method.GetParameters().Length == 1);
                if (definition == null)
                {
                    error =
                        "GraphicsSettings.TryGetRenderPipelineSettings<T> is unavailable.";
                    return false;
                }
                s_Getter = definition.MakeGenericMethod(s_Type);
            }

            error = string.Empty;
            return true;
        }

        internal static bool TryInstall(out string error)
        {
            if (!TryGetResources(out object resources, out error))
                return false;

            TryHealMissingGenerated(out _);
            Shader product = AssetDatabase.LoadAssetAtPath<Shader>(GeneratedShaderPath);
            if (product == null && s_Generator != null)
            {
                s_Generator();
                product = AssetDatabase.LoadAssetAtPath<Shader>(GeneratedShaderPath);
            }

            if (product == null || ShaderUtil.ShaderHasError(product))
            {
                error = "Omni SSAO shader is missing or invalid: " + GeneratedShaderPath;
                return false;
            }

            Shader source = AssetDatabase.LoadAssetAtPath<Shader>(SourceShaderPath);
            Shader current = (Shader)s_Field.GetValue(resources);
            if (current != source && current != product)
            {
                error =
                    "URP SSAO resource was customized by another owner; Omni did not " +
                    $"overwrite it. Current={AssetDatabase.GetAssetPath(current)}.";
                return false;
            }

            s_Property.SetValue(resources, product);
            SaveAndReinitialize();
            return TryValidateInstalled(out error);
        }

        internal static bool TryValidateInstalled(out string error)
        {
            if (!TryGetResources(out object resources, out error))
                return false;

            Shader expected = AssetDatabase.LoadAssetAtPath<Shader>(GeneratedShaderPath);
            Shader actual = (Shader)s_Field.GetValue(resources);
            if (expected == null || ShaderUtil.ShaderHasError(expected) ||
                actual != expected)
            {
                error =
                    "Omni SSAO resource is not connected. " +
                    $"Expected={GeneratedShaderPath}, " +
                    $"Actual={AssetDatabase.GetAssetPath(actual)}.";
                return false;
            }

            foreach (ScreenSpaceAmbientOcclusion feature in Resources.FindObjectsOfTypeAll<ScreenSpaceAmbientOcclusion>())
            {
                if (!EditorUtility.IsPersistent(feature) || !feature.isActive) continue;
                object pass = s_FeaturePass.GetValue(feature);
                Material material = pass == null ? null : s_PassMaterial.GetValue(pass) as Material;
                if (s_FeatureShader.GetValue(feature) as Shader != expected ||
                    (pass != null && (material == null || material.shader != expected)))
                {
                    error = "SSAO runtime shader cache is stale: " + AssetDatabase.GetAssetPath(feature);
                    return false;
                }
            }

            error = string.Empty;
            return true;
        }

        internal static bool TryRestore(out string error)
        {
            if (!TryGetResources(out object resources, out error))
                return false;

            Shader source = AssetDatabase.LoadAssetAtPath<Shader>(SourceShaderPath);
            Shader product = AssetDatabase.LoadAssetAtPath<Shader>(GeneratedShaderPath);
            Shader current = (Shader)s_Field.GetValue(resources);
            if (current != product && current != source)
            {
                error =
                    "URP SSAO resource changed after Omni connected it; restore did not " +
                    "overwrite the current value.";
                return false;
            }

            if (source == null)
            {
                error = "Standard URP SSAO shader is missing: " + SourceShaderPath;
                return false;
            }
            s_Property.SetValue(resources, source);
            SaveAndReinitialize();
            foreach (ScreenSpaceAmbientOcclusion feature in Resources.FindObjectsOfTypeAll<ScreenSpaceAmbientOcclusion>())
            {
                if (EditorUtility.IsPersistent(feature) &&
                    !TrySynchronizeFeature(feature, source, out error)) return false;
            }
            error = string.Empty;
            return true;
        }

        /// <summary>共有resourceとFeature内部のshader/Materialを揃え、設定と有効状態は保持する。</summary>
        internal static bool TrySynchronizeFeature(ScreenSpaceAmbientOcclusion feature, Shader expected, out string error)
        {
            if (!TryValidateContract(out error)) return false;
            if (feature == null || expected == null)
            {
                error = "SSAO feature or expected shader is missing.";
                return false;
            }
            Shader current = s_FeatureShader.GetValue(feature) as Shader;
            string currentPath = AssetDatabase.GetAssetPath(current);
            string expectedPath = AssetDatabase.GetAssetPath(expected);
            if ((expectedPath != SourceShaderPath && expectedPath != GeneratedShaderPath) ||
                (current != null && currentPath != SourceShaderPath && currentPath != GeneratedShaderPath))
            {
                error = "SSAO feature shader belongs to another owner; cache was not replaced.";
                return false;
            }
            object pass = s_FeaturePass.GetValue(feature);
            Material material = pass == null ? null : s_PassMaterial.GetValue(pass) as Material;
            if (current == expected && material != null && material.shader == expected)
            {
                error = string.Empty;
                return true;
            }
            // URP Create()はshaderが非nullなら共有resourceを再取得しない。
            // Rendererを破棄するだけではこのFeatureの非serialized cacheが残る。
            feature.Dispose();
            s_FeatureShader.SetValue(feature, expected);
            feature.Create();
            pass = s_FeaturePass.GetValue(feature);
            material = pass == null ? null : s_PassMaterial.GetValue(pass) as Material;
            if (material == null || material.shader != expected)
            {
                error = "SSAO pass did not bind the requested shader.";
                return false;
            }
            error = string.Empty;
            return true;
        }

        private static bool TryGetResources(out object resources, out string error)
        {
            resources = null;
            if (!TryValidateContract(out error))
                return false;
            object[] arguments = { null };
            try
            {
                bool found = (bool)s_Getter.Invoke(null, arguments);
                resources = arguments[0];
                if (!found || resources == null)
                {
                    error =
                        "ScreenSpaceAmbientOcclusionCoreResources is unavailable in " +
                        "GraphicsSettings.";
                    return false;
                }
                return true;
            }
            catch (Exception exception)
            {
                error = "Could not query SSAO core resources: " +
                    (exception.InnerException ?? exception).Message;
                return false;
            }
        }

        private static void SaveAndReinitialize()
        {
            RenderPipelineGlobalSettings settings =
                GraphicsSettings.GetSettingsForRenderPipeline(
                    typeof(UniversalRenderPipeline));
            if (settings != null)
            {
                EditorUtility.SetDirty(settings);
                AssetDatabase.SaveAssetIfDirty(settings);
            }
            MarkBindingDirty();
            SynchronizeInstalledFeatures();
        }
    }
}
