using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Omni.Converter;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Build
{
    /// <summary>
    /// URP 17.6の内部Renderer2DResourcesへのアクセスを一箇所へ隔離します。
    /// 型・フィールド契約を最初に検証し、差異があれば書込み前にFail Closedします。
    /// </summary>
    internal static class OmniRenderer2DResourceAdapter
    {
        internal const string SupportedUnityVersion = "6000.6.0f1";
        internal const string SupportedUrpVersion = "17.6.0";
        internal const string LedgerPath =
            OmniGeneratedAssetPaths.UserDataRoot + "/Mappings/Renderer2DResourceLedger.asset";
        private const string ResourceTypeName =
            "UnityEngine.Rendering.Universal.Renderer2DResources";

        private sealed class Slot
        {
            internal readonly string Field;
            internal readonly string Property;
            internal readonly string Source;
            internal Slot(string field, string property, string source)
            {
                Field = field;
                Property = property;
                Source = source;
            }
            internal string Product =>
                OmniGeneratedAssetPaths.ProductUniversalRenderPipelineRoot + "/" +
                Source.Substring(
                    "Packages/com.unity.render-pipelines.universal/".Length);
        }

        private static readonly Slot[] Slots =
        {
            new Slot("m_LightShader", "lightShader",
                "Packages/com.unity.render-pipelines.universal/Shaders/2D/Light2D.shader"),
            new Slot("m_RenderingLayerMaskShader", "renderingLayerMaskShader",
                "Packages/com.unity.render-pipelines.universal/Shaders/2D/RenderingLayerMask.shader"),
            new Slot("m_ProjectedShadowShader", "projectedShadowShader",
                "Packages/com.unity.render-pipelines.universal/Shaders/2D/Shadow2D-Projected.shader"),
            new Slot("m_SpriteShadowShader", "spriteShadowShader",
                "Packages/com.unity.render-pipelines.universal/Shaders/2D/Shadow2D-Shadow-Sprite.shader"),
            new Slot("m_SpriteUnshadowShader", "spriteUnshadowShader",
                "Packages/com.unity.render-pipelines.universal/Shaders/2D/Shadow2D-Unshadow-Sprite.shader"),
            new Slot("m_GeometryShadowShader", "geometryShadowShader",
                "Packages/com.unity.render-pipelines.universal/Shaders/2D/Shadow2D-Shadow-Geometry.shader"),
            new Slot("m_GeometryUnshadowShader", "geometryUnshadowShader",
                "Packages/com.unity.render-pipelines.universal/Shaders/2D/Shadow2D-Unshadow-Geometry.shader"),
        };

        private static Type s_Type;
        private static MethodInfo s_Getter;
        private static Dictionary<string, FieldInfo> s_Fields;
        private static Dictionary<string, PropertyInfo> s_Properties;

        internal static bool TryValidateContract(out string error)
        {
            error = string.Empty;
            if (Application.unityVersion != SupportedUnityVersion)
            {
                error = $"Renderer2D adapter requires Unity {SupportedUnityVersion}; " +
                    $"current={Application.unityVersion}.";
                return false;
            }
            UnityEditor.PackageManager.PackageInfo package =
                UnityEditor.PackageManager.PackageInfo.FindForAssembly(
                typeof(UniversalRenderPipelineAsset).Assembly);
            if (package == null || package.version != SupportedUrpVersion)
            {
                error = $"Renderer2D adapter requires URP {SupportedUrpVersion}; " +
                    $"current={package?.version ?? "(unknown)"}.";
                return false;
            }

            s_Type ??= typeof(UniversalRenderPipelineAsset).Assembly.GetType(
                ResourceTypeName, false);
            if (s_Type == null)
            {
                error = "URP internal type is missing: " + ResourceTypeName;
                return false;
            }
            s_Fields ??= new Dictionary<string, FieldInfo>(StringComparer.Ordinal);
            s_Properties ??= new Dictionary<string, PropertyInfo>(StringComparer.Ordinal);
            foreach (Slot slot in Slots)
            {
                FieldInfo field = s_Type.GetField(
                    slot.Field, BindingFlags.Instance | BindingFlags.NonPublic);
                PropertyInfo property = s_Type.GetProperty(
                    slot.Property,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (field == null || field.FieldType != typeof(Shader) ||
                    property == null || property.PropertyType != typeof(Shader) ||
                    property.SetMethod == null)
                {
                    error = $"URP 17.6 Renderer2D contract changed at " +
                        $"{slot.Field}/{slot.Property}.";
                    return false;
                }
                s_Fields[slot.Field] = field;
                s_Properties[slot.Property] = property;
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
                    error = "GraphicsSettings.TryGetRenderPipelineSettings<T> is unavailable.";
                    return false;
                }
                s_Getter = definition.MakeGenericMethod(s_Type);
            }
            return true;
        }

        internal static bool IsRenderer2DData(ScriptableRendererData rendererData)
        {
            return rendererData != null &&
                rendererData.GetType().FullName ==
                "UnityEngine.Rendering.Universal.Renderer2DData";
        }

        internal static bool TryInstall(out string error)
        {
            if (!TryGetResources(out object resources, out error))
            {
                return false;
            }
            var replacements = new Dictionary<Slot, Shader>();
            foreach (Slot slot in Slots)
            {
                Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(slot.Product);
                if (shader == null || ShaderUtil.ShaderHasError(shader))
                {
                    error = "Omni Renderer2D Shader is missing or invalid: " + slot.Product;
                    return false;
                }
                replacements.Add(slot, shader);
            }

            OmniRenderer2DResourceLedger ledger = LoadOrCreateLedger();
            foreach (KeyValuePair<Slot, Shader> item in replacements)
            {
                Shader current = (Shader)s_Fields[item.Key.Field].GetValue(resources);
                OmniRenderer2DResourceLedger.Entry entry =
                    ledger.GetOrCreate(item.Key.Field);
                if (entry.Installed != null && current != entry.Original &&
                    current != entry.Installed)
                {
                    error = $"Renderer2D resource '{item.Key.Field}' changed after " +
                        $"Omni connected it. Current={AssetDatabase.GetAssetPath(current)}.";
                    return false;
                }
                // If an older interrupted Omni connection already left the product
                // shader in the shared URP slot but no readable ledger survived,
                // reconstruct the standard package reference instead of recording
                // the product shader as its own restore target.
                if (entry.Original == null || entry.Original == item.Value)
                {
                    entry.Original = current == item.Value
                        ? AssetDatabase.LoadAssetAtPath<Shader>(item.Key.Source)
                        : current;
                }
                entry.Installed = item.Value;
            }
            foreach (KeyValuePair<Slot, Shader> item in replacements)
            {
                s_Properties[item.Key.Property].SetValue(resources, item.Value);
            }
            EditorUtility.SetDirty(ledger);
            SaveAndReinitialize();
            return TryValidateInstalled(out error);
        }

        internal static bool TryValidateInstalled(out string error)
        {
            if (!TryGetResources(out object resources, out error))
            {
                return false;
            }
            OmniRenderer2DResourceLedger ledger =
                AssetDatabase.LoadAssetAtPath<OmniRenderer2DResourceLedger>(LedgerPath);
            if (ledger == null)
            {
                error = "Renderer2D resource ledger is missing: " + LedgerPath;
                return false;
            }
            foreach (Slot slot in Slots)
            {
                Shader expected = AssetDatabase.LoadAssetAtPath<Shader>(slot.Product);
                Shader actual = (Shader)s_Fields[slot.Field].GetValue(resources);
                OmniRenderer2DResourceLedger.Entry entry = ledger.Find(slot.Field);
                if (expected == null || actual != expected || entry == null ||
                    entry.Installed != expected)
                {
                    error = $"Renderer2D resource '{slot.Field}' is not connected. " +
                        $"Expected={slot.Product}, Actual={AssetDatabase.GetAssetPath(actual)}.";
                    return false;
                }
            }
            error = string.Empty;
            return true;
        }

        internal static bool TryValidateAcceptance(out string error)
        {
            if (!TryValidateInstalled(out error))
            {
                return false;
            }

            error =
                "Renderer2D product resources are connected, but the full Renderer2D " +
                "acceptance gate is not certified yet. Required evidence: Light2D, " +
                "shadows, normals, SpriteMask, conservative culling, Scene/Game View, " +
                "and Windows Mono/IL2CPP Player on Unity 6000.6.0f1 / URP 17.6.0.";
            return false;
        }

        internal static bool TryRestore(out string error)
        {
            if (!TryGetResources(out object resources, out error))
            {
                return false;
            }
            OmniRenderer2DResourceLedger ledger =
                AssetDatabase.LoadAssetAtPath<OmniRenderer2DResourceLedger>(LedgerPath);
            if (ledger == null)
            {
                error = string.Empty;
                return true;
            }
            foreach (Slot slot in Slots)
            {
                OmniRenderer2DResourceLedger.Entry entry = ledger.Find(slot.Field);
                if (entry == null)
                {
                    continue;
                }
                Shader current = (Shader)s_Fields[slot.Field].GetValue(resources);
                if (current != entry.Installed)
                {
                    error = $"Renderer2D resource '{slot.Field}' was modified after " +
                        "Omni connected it; restore did not overwrite the user value.";
                    return false;
                }
            }
            foreach (Slot slot in Slots)
            {
                OmniRenderer2DResourceLedger.Entry entry = ledger.Find(slot.Field);
                if (entry != null)
                {
                    s_Properties[slot.Property].SetValue(resources, entry.Original);
                }
            }
            SaveAndReinitialize();
            AssetDatabase.DeleteAsset(LedgerPath);
            error = string.Empty;
            return true;
        }

        private static bool TryGetResources(out object resources, out string error)
        {
            resources = null;
            if (!TryValidateContract(out error))
            {
                return false;
            }
            object[] arguments = { null };
            try
            {
                bool found = (bool)s_Getter.Invoke(null, arguments);
                resources = arguments[0];
                if (!found || resources == null)
                {
                    error = "URP Renderer2DResources is unavailable in GraphicsSettings.";
                    return false;
                }
                return true;
            }
            catch (Exception exception)
            {
                error = "Could not query Renderer2DResources: " +
                    (exception.InnerException ?? exception).Message;
                return false;
            }
        }

        private static OmniRenderer2DResourceLedger LoadOrCreateLedger()
        {
            OmniRenderer2DResourceLedger ledger =
                AssetDatabase.LoadAssetAtPath<OmniRenderer2DResourceLedger>(LedgerPath);
            if (ledger != null)
            {
                return ledger;
            }
            if (System.IO.File.Exists(LedgerPath))
            {
                // Older development builds serialized this type from a differently named
                // source file. Such a ledger cannot survive Domain Reload, so recreate
                // only this Omni-owned asset before recording any new connection.
                AssetDatabase.DeleteAsset(LedgerPath);
            }
            EnsureParentFolder(LedgerPath);
            ledger = ScriptableObject.CreateInstance<OmniRenderer2DResourceLedger>();
            AssetDatabase.CreateAsset(ledger, LedgerPath);
            AssetDatabase.ImportAsset(
                LedgerPath, ImportAssetOptions.ForceSynchronousImport);
            return ledger;
        }

        private static void SaveAndReinitialize()
        {
            RenderPipelineGlobalSettings settings =
                GraphicsSettings.GetSettingsForRenderPipeline(typeof(UniversalRenderPipeline));
            if (settings != null)
            {
                EditorUtility.SetDirty(settings);
            }
            AssetDatabase.SaveAssets();

            MethodInfo destroy = typeof(UniversalRenderPipelineAsset).GetMethod(
                "DestroyRenderers", BindingFlags.Instance | BindingFlags.NonPublic);
            foreach (string guid in AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset"))
            {
                UniversalRenderPipelineAsset asset =
                    AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                        AssetDatabase.GUIDToAssetPath(guid));
                if (asset != null)
                {
                    destroy?.Invoke(asset, null);
                }
            }
        }

        private static void EnsureParentFolder(string assetPath)
        {
            string parent = System.IO.Path.GetDirectoryName(assetPath)?.Replace((char)92, '/');
            if (string.IsNullOrEmpty(parent) || AssetDatabase.IsValidFolder(parent))
            {
                return;
            }
            string[] segments = parent.Split('/');
            string current = segments[0];
            for (int index = 1; index < segments.Length; index++)
            {
                string next = current + "/" + segments[index];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, segments[index]);
                }
                current = next;
            }
        }
    }

}
