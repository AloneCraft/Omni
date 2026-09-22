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
    /// URP 17.6のSSAO core resourceを、Omniが生成したRadial/Standard両対応shaderへ
    /// 接続します。内部APIの版、型、field/property形状が変わった場合はFail Closedします。
    /// </summary>
    [InitializeOnLoad]
    internal static class OmniSsaoResourceAdapter
    {
        internal const string SupportedUnityVersion = "6000.6.0f1";
        internal const string SupportedUrpVersion = "17.6.0";
        internal const string SourceShaderPath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Utils/ScreenSpaceAmbientOcclusion.shader";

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
            EditorApplication.delayCall += SynchronizeInstalledFeatures;
            EditorApplication.projectChanged += MarkBindingDirty;
            RenderPipelineManager.activeRenderPipelineTypeChanged += MarkBindingDirty;
            RenderPipelineManager.beginContextRendering += (_, _) => SynchronizeInstalledFeatures();
        }

        private static void MarkBindingDirty() => s_BindingDirty = true;

        private static void SynchronizeInstalledFeatures()
        {
            if (!s_BindingDirty || EditorApplication.isCompiling || EditorApplication.isUpdating)
                return;
            if (!TryGetResources(out object resources, out _)) return;
            Shader expected = s_Field.GetValue(resources) as Shader;
            // 未導入のプロジェクトや、別所有者のresourceへ自動インストールしない。
            if (expected == null || AssetDatabase.GetAssetPath(expected) != ProductShaderPath)
                return;
            s_BindingDirty = false;
            foreach (ScreenSpaceAmbientOcclusion feature in Resources.FindObjectsOfTypeAll<ScreenSpaceAmbientOcclusion>())
            {
                if (!EditorUtility.IsPersistent(feature)) continue;
                if (!TrySynchronizeFeature(feature, expected, out string error))
                    Debug.LogError("[Omni SSAO] " + error, feature);
            }
        }

        internal const string ProductShaderPath =
            "Assets/Omni/Radial/Universal Render Pipeline/Shaders/Utils/" +
            "ScreenSpaceAmbientOcclusion.shader";

        internal static bool TryValidateContract(out string error)
        {
            if (Application.unityVersion != SupportedUnityVersion)
            {
                error = $"SSAO adapter requires Unity {SupportedUnityVersion}; " +
                    $"current={Application.unityVersion}.";
                return false;
            }

            UnityEditor.PackageManager.PackageInfo package =
                UnityEditor.PackageManager.PackageInfo.FindForAssetPath(
                "Packages/com.unity.render-pipelines.universal/package.json");
            if (package == null || package.version != SupportedUrpVersion)
            {
                error = $"SSAO adapter requires URP {SupportedUrpVersion}; " +
                    $"current={package?.version ?? "<missing>"}.";
                return false;
            }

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

            Shader product = AssetDatabase.LoadAssetAtPath<Shader>(ProductShaderPath);
            if (product == null || ShaderUtil.ShaderHasError(product))
            {
                error = "Omni SSAO shader is missing or invalid: " + ProductShaderPath;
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

            Shader expected = AssetDatabase.LoadAssetAtPath<Shader>(ProductShaderPath);
            Shader actual = (Shader)s_Field.GetValue(resources);
            if (expected == null || ShaderUtil.ShaderHasError(expected) ||
                actual != expected)
            {
                error =
                    "Omni SSAO resource is not connected. " +
                    $"Expected={ProductShaderPath}, " +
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
            Shader product = AssetDatabase.LoadAssetAtPath<Shader>(ProductShaderPath);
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
            if ((expectedPath != SourceShaderPath && expectedPath != ProductShaderPath) ||
                (current != null && currentPath != SourceShaderPath && currentPath != ProductShaderPath))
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
