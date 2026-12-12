using System;
using System.IO;
using System.Linq;
using System.Reflection;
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
            string physicalPath = Path.ChangeExtension(generatedPath, ".OmniPhysical.shader");
            Shader legacy = AssetDatabase.LoadAssetAtPath<Shader>(generatedPath);
            Shader physical = AssetDatabase.LoadAssetAtPath<Shader>(physicalPath);
            bool generated = false;
            string overlayPath = AssetDatabase.GUIDToAssetPath(OverlayRendererGuid);
            string overlayCopyPath = string.IsNullOrEmpty(overlayPath) ? null : RadialMaterialConverter.GetOmniOutputPath(overlayPath);
            Shader GenerateOnce()
            {
                if (!generated)
                {
                    physical = Generate(graph, generatedPath, physicalPath);
                    generated = true;
                }
                return physical;
            }

            bool IsKnownShader(Object shader) => shader != null &&
                (shader == original || shader == legacy || shader == physical);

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

        private static Shader Generate(string graph, string generatedPath, string physicalPath)
        {
            if (OmniShaderGenerator.Generate(graph) != generatedPath)
                throw new InvalidOperationException("Could not generate the FullScreenFog shader graph.");

            var importer = AssetImporter.GetAtPath(generatedPath);
            var emit = importer?.GetType().GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                .SingleOrDefault(method =>
                {
                    var parameters = method.GetParameters();
                    return method.Name == "GetShaderText" && method.ReturnType == typeof(string) &&
                        parameters.Length == 4 && parameters[0].ParameterType == typeof(string) &&
                        parameters[1].IsOut && parameters[2].ParameterType.Name == "AssetCollection" && parameters[3].IsOut;
                });
            if (emit == null) throw new InvalidOperationException("FullScreenFog requires the supported Shader Graph exporter.");
            var collection = Activator.CreateInstance(emit.GetParameters()[2].ParameterType, nonPublic: true);
            string text = (string)emit.Invoke(null, new object[] { generatedPath, null, collection, null });
            const string position = "float3 positionWS = viewDirWS * camearDistance + GetCameraPositionWS();";
            if (string.IsNullOrEmpty(text) || text.Split(new[] { position }, StringSplitOptions.None).Length != 3)
                throw new InvalidDataException("The two FullScreenFog passes did not use the expected world-position reconstruction.");
            int opening = text.IndexOf('"');
            int closing = opening < 0 ? -1 : text.IndexOf('"', opening + 1);
            if (closing < 0) throw new InvalidDataException("The generated FullScreenFog shader has no name.");
            text = text.Substring(0, opening + 1) + "Hidden/Omni/Meryuhi FullScreenFog" + text.Substring(closing);
            string physicalPosition = File.ReadAllText(OmniProductPaths.CombineAbsolute("Editor/Manager/FullScreenFogWorldPosition.hlsl.txt"));
            text = text.Replace(position, position + "\n" + physicalPosition);

            string previous = File.Exists(physicalPath) ? File.ReadAllText(physicalPath) : null;
            if (previous != text)
            {
                File.WriteAllText(physicalPath, text);
                AssetDatabase.ImportAsset(physicalPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            }
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(physicalPath);
            if (shader != null && !ShaderUtil.ShaderHasError(shader)) return shader;
            if (previous != text)
            {
                if (previous == null) AssetDatabase.DeleteAsset(physicalPath);
                else
                {
                    File.WriteAllText(physicalPath, previous);
                    AssetDatabase.ImportAsset(physicalPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                }
            }
            throw new InvalidDataException("Could not compile the physical FullScreenFog shader.");
        }
    }
}
