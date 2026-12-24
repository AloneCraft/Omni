using System;
using System.IO;
using Omni.Converter;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager
{
    internal static class OmniFullScreenFogAdapter
    {
        // The Meryuhi feature owns a Shader Graph reference directly and creates its material at runtime.
        private const string FeatureGuid = "7a8a626e4a363604d8b1a959cc4ab28f";
        private const string GraphGuid = "a1b07ed697d67f145899e797afa7e6d3";
        private const string OverlayRendererGuid = "c346663c6ff58ee4db6ca42d93fdb7be";

        internal static void SetRadial(bool enabled)
        {
            string script = AssetDatabase.GUIDToAssetPath(FeatureGuid);
            if (string.IsNullOrEmpty(script)) return;
            var featureType = AssetDatabase.LoadAssetAtPath<MonoScript>(script)?.GetClass();
            string graph = AssetDatabase.GUIDToAssetPath(GraphGuid);
            if (featureType == null || string.IsNullOrEmpty(graph)) return;
            var original = AssetDatabase.LoadAssetAtPath<Shader>(graph);
            if (original == null) return;
            string generatedPath = RadialMaterialConverter.GetOmniOutputPath(graph);
            Shader converted = AssetDatabase.LoadAssetAtPath<Shader>(generatedPath);
            // Projects converted by earlier development versions still reference this shader.
            Shader previous = AssetDatabase.LoadAssetAtPath<Shader>(Path.ChangeExtension(generatedPath, ".OmniPhysical.shader"));
            bool generated = false;
            string overlayPath = AssetDatabase.GUIDToAssetPath(OverlayRendererGuid);
            string overlayCopyPath = string.IsNullOrEmpty(overlayPath) ? null : RadialMaterialConverter.GetOmniOutputPath(overlayPath);
            Shader GenerateOnce()
            {
                if (!generated)
                {
                    converted = Generate(graph, generatedPath);
                    generated = true;
                }
                return converted;
            }

            bool IsKnownShader(Object shader) => shader != null &&
                (shader == original || shader == converted || shader == previous);

            foreach (var guid in AssetDatabase.FindAssets("t:UniversalRendererData", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (path == overlayCopyPath) continue;
                var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
                if (data == null) continue;
                BindShader(data, featureType, IsKnownShader, enabled ? GenerateOnce : () => original);
            }
            if (overlayCopyPath != null)
                ConnectOverlayRenderer(enabled, overlayPath, overlayCopyPath, featureType, IsKnownShader, GenerateOnce);
        }

        private static bool BindShader(UniversalRendererData data, Type featureType,
            Func<Object, bool> ownsShader, Func<Shader> shader)
        {
            bool matches = false;
            foreach (var feature in data.rendererFeatures)
            {
                if (feature == null || feature.GetType() != featureType) continue;
                var serialized = new SerializedObject(feature);
                var field = serialized.FindProperty("_shader");
                if (field == null) throw new InvalidOperationException("The FullScreenFog shader reference is unavailable.");
                var assigned = field.objectReferenceValue;
                if (!ownsShader(assigned)) continue;
                matches = true;
                Shader next = shader();
                if (assigned == next) continue;
                field.objectReferenceValue = next;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                feature.Dispose();
                feature.Create();
                data.SetDirty();
                EditorUtility.SetDirty(feature);
                AssetDatabase.SaveAssetIfDirty(feature);
            }
            return matches;
        }

        private static void ConnectOverlayRenderer(bool enabled, string sourcePath, string copyPath, Type featureType,
            Func<Object, bool> ownsShader, Func<Shader> shader)
        {
            var source = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(sourcePath);
            var copy = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(copyPath);
            if (source == null || (!enabled && copy == null)) return;
            foreach (var guid in AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset", new[] { "Assets" }))
            {
                var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(AssetDatabase.GUIDToAssetPath(guid));
                if (pipeline == null) continue;
                var serialized = new SerializedObject(pipeline);
                var renderers = serialized.FindProperty("m_RendererDataList");
                bool changed = false;
                for (int i = 0; i < renderers.arraySize; i++)
                {
                    var field = renderers.GetArrayElementAtIndex(i);
                    var assigned = field.objectReferenceValue;
                    bool usesCopy = copy != null && assigned == copy;
                    if (!usesCopy && (!enabled || assigned != source)) continue;
                    if (enabled && copy == null)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(copyPath));
                        if (!AssetDatabase.CopyAsset(sourcePath, copyPath) ||
                            (copy = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(copyPath)) == null)
                            throw new InvalidDataException("Could not copy the packaged FullScreenFog overlay renderer.");
                    }
                    if (enabled && !BindShader(copy, featureType, ownsShader, shader))
                        throw new InvalidDataException("The FullScreenFog overlay copy has no recognized fog shader.");
                    var next = enabled ? copy : source;
                    if (assigned == next) continue;
                    field.objectReferenceValue = next;
                    changed = true;
                }
                if (changed)
                {
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(pipeline);
                    AssetDatabase.SaveAssetIfDirty(pipeline);
                }
            }
        }

        private static Shader Generate(string graph, string generatedPath)
        {
            // The converter already restores the physical scene depth and the empty-pixel position of fullscreen graphs.
            if (OmniShaderGenerator.Generate(graph) != generatedPath)
                throw new InvalidOperationException("Could not generate the FullScreenFog shader graph.");
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(generatedPath);
            if (shader == null || ShaderUtil.ShaderHasError(shader))
                throw new InvalidDataException("Could not compile the generated FullScreenFog shader graph.");
            return shader;
        }
    }
}
