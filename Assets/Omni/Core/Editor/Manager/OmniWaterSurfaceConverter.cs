using System;
using System.IO;
using System.Text.RegularExpressions;
using Omni.Converter;
using UnityEditor;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    internal static class OmniWaterSurfaceConverter
    {
        const string Package = "Packages/com.unity.urp-water-system";
        const string Sources = Package + "/Runtime/Shaders/";
        const string Generated = "Assets/Radial/NativeDraw/Water/";
        const string SurfaceName = "Omni/Radial/Boat Attack/Water";
        static readonly Type WaterType = Type.GetType("WaterSystem.Water, WaterSystem");

        internal static void Switch(bool radial)
        {
            if (radial && WaterType == null) return;
            Material converted = null;
            for (int i = 0; i < SceneManager.sceneCount; ++i)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded || !RadialSwitchSceneScope.Includes(scene)) continue;
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (!radial)
                    {
                        foreach (var binding in root.GetComponentsInChildren<RadialWaterSurfaceBinding>(true))
                            Undo.DestroyObjectImmediate(binding);
                        continue;
                    }
                    foreach (MonoBehaviour body in root.GetComponentsInChildren(WaterType, true))
                    {
                        if (!converted) converted = Generate();
                        var binding = body.GetComponent<RadialWaterSurfaceBinding>() ??
                            Undo.AddComponent<RadialWaterSurfaceBinding>(body.gameObject);
                        Undo.RecordObject(binding, "Configure Radial water surface");
                        binding.Configure(body, converted);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(binding);
                        EditorUtility.SetDirty(binding);
                    }
                }
            }
        }

        internal static bool HasSurface(Scene scene)
        {
            if (WaterType == null) return false;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var binding in root.GetComponentsInChildren<RadialWaterSurfaceBinding>(true))
                    if (binding.enabled && binding.IsConfigured) return true;
            return false;
        }

        static Material Generate()
        {
            var package = PackageInfo.FindForAssetPath(Sources + "Water.shader");
            if (package == null || package.version != "3.0.0")
                throw new InvalidOperationException("Unsupported URP Water System surface shader version.");
            var original = AssetDatabase.LoadAssetAtPath<Shader>(Sources + "Water.shader");
            var settings = Resources.Load<ScriptableObject>("WaterSystemSettings");
            var slot = settings ? new SerializedObject(settings).FindProperty("_resources.waterShader") : null;
            if (!original || slot == null || (slot.objectReferenceValue && slot.objectReferenceValue != original))
                throw new InvalidOperationException("Water system does not use the supported surface shader.");
            string directory = Path.Combine(package.resolvedPath, "Runtime/Shaders");
            string common = File.ReadAllText(Path.Combine(directory, "WaterCommon.hlsl")).Replace("\r\n", "\n");
            common = Regex.Replace(common, @"(?m)^(\s*#include\s+"")([^""/:]+\.hlsl)("")", "$1" + Sources + "$2$3");
            common = ReplaceOnce(common, "float2 AdjustedDepth(float2 uvs, float4 additionalData)",
                "#include \"" + OmniProductPaths.Combine("Runtime/Sharders/RadialWaterSurface.hlsl") +
                "\"\nfloat2 AdjustedDepth(float2 uvs, float4 additionalData)");
            common = ReplaceOnce(common, "LinearEyeDepth(rawD, _ZBufferParams)", "OmniWaterEyeDepth(uvs, rawD)");
            common = ReplaceOnce(common, "if(d > _ProjectionParams.z)", "if(d > (OmniWaterPerspective() ? _OmniRadialCamera_AuthoredClipRange.y : _ProjectionParams.z))");
            common = ReplaceOnce(common, "input.positionCS = TransformWorldToHClip(input.positionWS);",
                "input.positionCS = OmniWaterRasterPosition(input.positionWS);");
            common = ReplaceOnce(common, "WaterFragment(Varyings IN) : SV_Target",
                "WaterFragment(Varyings IN, out float fragmentDepth : SV_Depth) : SV_Target");
            common = ReplaceOnce(common, "float2 screenUV = IN.screenPosition.xy / IN.screenPosition.w;",
                "fragmentDepth = OmniWaterAttachmentDepth(IN.positionWS, IN.positionCS.z);\n    float2 screenUV = IN.screenPosition.xy / IN.screenPosition.w;");
            string shader = ReplaceOnce(File.ReadAllText(Path.Combine(directory, "Water.shader")),
                "Shader \"Boat Attack/Water\"", "Shader \"" + SurfaceName + "\"");
            Directory.CreateDirectory(Generated);
            Write(Generated + "WaterCommon.hlsl", common);
            Write(Generated + "Water.shader", shader);
            var result = AssetDatabase.LoadAssetAtPath<Shader>(Generated + "Water.shader");
            if (!result || result.name != SurfaceName || ShaderUtil.ShaderHasError(result))
                throw new InvalidOperationException("Generated water surface shader failed to import.");
            // A Shader reference alone permits the Player build to strip the instanced tile variant.
            const string path = Generated + "Water.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material)
            {
                material = new Material(result) { enableInstancing = true };
                AssetDatabase.CreateAsset(material, path);
            }
            else if (material.shader != result || !material.enableInstancing)
            {
                material.shader = result;
                material.enableInstancing = true;
                EditorUtility.SetDirty(material);
                AssetDatabase.SaveAssetIfDirty(material);
            }
            return material;
        }

        static string ReplaceOnce(string input, string anchor, string replacement)
        {
            int first = input.IndexOf(anchor, StringComparison.Ordinal);
            if (first < 0 || first != input.LastIndexOf(anchor, StringComparison.Ordinal))
                throw new InvalidOperationException("Unexpected water shader source at " + anchor);
            return input.Replace(anchor, replacement);
        }

        static void Write(string path, string contents)
        {
            if (File.Exists(path) && File.ReadAllText(path) == contents) return;
            File.WriteAllText(path, contents);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        }
    }
}
