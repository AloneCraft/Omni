using System;
using System.Collections.Generic;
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
    internal static class OmniVolumetricFogAdapter
    {
        private const string Source = "Packages/com.cqf.urpvolumetricfog/Shaders/";
        private const string Original = Source + "VolumetricFog.shader";
        private const string FeatureGuid = "d69a19d29ef66464ea0afc7cd84fd6c2";

        internal static void SetRadial(bool enabled)
        {
            var featurePath = AssetDatabase.GUIDToAssetPath(FeatureGuid);
            var featureType = string.IsNullOrEmpty(featurePath) ? null : AssetDatabase.LoadAssetAtPath<MonoScript>(featurePath)?.GetClass();
            if (featureType == null && (enabled || !File.Exists(RadialMaterialConverter.GetOmniOutputPath(Original)))) return;
            Shader generated = null;
            Shader original = null;
            foreach (var guid in AssetDatabase.FindAssets("t:UniversalRendererData", new[] {"Assets"}))
            {
                var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(AssetDatabase.GUIDToAssetPath(guid));
                if (data == null) continue;
                if (!enabled)
                {
                    foreach (var binding in data.rendererFeatures.OfType<OmniVolumetricFogResources>().ToArray())
                    {
                        UpdateFeatureList(data, binding, add: false);
                        Save(data);
                    }
                    continue;
                }

                foreach (var owner in data.rendererFeatures.Where(f => f != null && f.GetType() == featureType).ToArray())
                {
                    if (featureType.GetField("volumetricFogMaterial", BindingFlags.Instance | BindingFlags.NonPublic)?.FieldType != typeof(Material))
                        throw new InvalidDataException("The volumetric fog feature's render-pass material changed.");
                    original = original != null ? original : AssetDatabase.LoadAssetAtPath<Shader>(Original);
                    if (original == null) throw new InvalidDataException(Original);
                    var sourceField = new SerializedObject(owner).FindProperty("volumetricFogShader");
                    if (sourceField == null) throw new InvalidDataException("Missing volumetricFogShader on " + owner.name);
                    if (sourceField.objectReferenceValue != null && sourceField.objectReferenceValue != original) continue;
                    generated = generated != null ? generated : Generate();
                    var binding = data.rendererFeatures.OfType<OmniVolumetricFogResources>().FirstOrDefault(f => f.owner == owner);
                    if (binding != null && binding.original == original && binding.physical == generated) continue;
                    if (binding == null)
                    {
                        binding = ScriptableObject.CreateInstance<OmniVolumetricFogResources>();
                        binding.name = "Omni Volumetric Fog Resources";
                        UpdateFeatureList(data, binding, add: true);
                    }
                    binding.owner = owner;
                    binding.original = original;
                    binding.physical = generated;
                    binding.Create();
                    EditorUtility.SetDirty(binding);
                    Save(data);
                }
            }
        }

        private static void UpdateFeatureList(UniversalRendererData data, OmniVolumetricFogResources binding, bool add)
        {
            var serialized = new SerializedObject(data);
            var features = serialized.FindProperty("m_RendererFeatures");
            var ids = serialized.FindProperty("m_RendererFeatureMap");
            if (features == null || ids == null || ids.arraySize != features.arraySize)
                throw new InvalidDataException("Renderer feature references and local IDs do not match in " + AssetDatabase.GetAssetPath(data));
            if (add)
            {
                AssetDatabase.AddObjectToAsset(binding, data);
                if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(binding, out string _, out long id))
                {
                    Object.DestroyImmediate(binding, true);
                    throw new InvalidDataException("No local ID for the volumetric fog resource binding.");
                }
                int index = features.arraySize;
                features.arraySize++;
                ids.arraySize++;
                features.GetArrayElementAtIndex(index).objectReferenceValue = binding;
                ids.GetArrayElementAtIndex(index).longValue = id;
            }
            else
            {
                int index = data.rendererFeatures.IndexOf(binding);
                features.GetArrayElementAtIndex(index).objectReferenceValue = null;
                features.DeleteArrayElementAtIndex(index);
                ids.DeleteArrayElementAtIndex(index);
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
            if (!add)
            {
                binding.Dispose();
                Object.DestroyImmediate(binding, true);
            }
        }

        private static void Save(UniversalRendererData data)
        {
            data.SetDirty();
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
        }

        private static Shader Generate()
        {
            string destination = RadialMaterialConverter.GetOmniOutputPath(Original);
            string folder = Path.GetDirectoryName(destination).Replace('\\', '/') + "/";
            var names = new[] {"ProjectionUtils.hlsl", "VolumetricFog.hlsl", "DepthAwareGaussianBlur.hlsl", "DepthAwareUpsample.hlsl", "VolumetricFog.shader"};
            var files = new Dictionary<string, string>();
            foreach (string name in names)
            {
                string source = File.ReadAllText(UnityAssetPathResolver.GetFullPath(Source + name)).Replace("\r\n", "\n");
                foreach (string dependency in new[] {"DeclareDownsampledDepthTexture.hlsl", "VolumetricShadows.hlsl"})
                    source = source.Replace("\"./" + dependency + "\"", "\"" + Source + dependency + "\"");
                files.Add(name, source);
            }
            const string projection = "ProjectionUtils.hlsl";
            string include = "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialScreenSpaceShadows.hlsl") + "\"\n";
            string helper = File.ReadAllText(OmniProductPaths.CombineAbsolute("Editor/Manager/VolumetricFogDepth.hlsl.txt"));
            int end = files[projection].LastIndexOf("#endif", StringComparison.Ordinal);
            if (end < 0) throw new InvalidDataException(projection);
            files[projection] = files[projection].Insert(end, include + helper + "\n");
            void Replace(string file, string before, string after, int count)
            {
                if (files[file].Split(new[] {before}, StringSplitOptions.None).Length != count + 1)
                    throw new InvalidDataException("Volumetric fog source contract changed: " + file + ", " + before);
                files[file] = files[file].Replace(before, after);
            }
            const string reconstruct = "ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP)";
            Replace("VolumetricFog.hlsl", reconstruct, "OmniVolumetricFogWorldPosition(uv, depth)", 1);
            Replace("DepthAwareGaussianBlur.hlsl", "LinearEyeDepthConsiderProjection(centerDepth)", "OmniVolumetricFogEyeDepth(uv, centerDepth)", 1);
            Replace("DepthAwareGaussianBlur.hlsl", "LinearEyeDepthConsiderProjection(depth)", "OmniVolumetricFogEyeDepth(uvSample, depth)", 2);
            Replace("DepthAwareUpsample.hlsl", "LinearEyeDepthConsiderProjection(fullResDepth)", "OmniVolumetricFogEyeDepth(uv, fullResDepth)", 1);
            Replace("DepthAwareUpsample.hlsl", "LinearEyeDepthConsiderProjection(downsampledDepths[0])", "OmniVolumetricFogEyeDepth(uvs[0], downsampledDepths[0])", 1);
            Replace("DepthAwareUpsample.hlsl", "LinearEyeDepthConsiderProjection(downsampledDepths[i])", "OmniVolumetricFogEyeDepth(uvs[i], downsampledDepths[i])", 1);
            Replace("VolumetricFog.shader", "Hidden/VolumetricFog", "Hidden/Omni/CQF Volumetric Fog", 4);
            Directory.CreateDirectory(folder);
            using (new AssetDatabase.AssetEditingScope())
            {
                foreach (string name in names)
                {
                    string path = folder + name;
                    if (File.Exists(path) && File.ReadAllText(path) == files[name]) continue;
                    File.WriteAllText(path, files[name]);
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                }
            }
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(destination);
            if (shader == null || ShaderUtil.ShaderHasError(shader)) throw new InvalidDataException("Invalid generated fog shader: " + destination);
            return shader;
        }
    }
}
