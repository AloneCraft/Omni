using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Omni.Converter;
using Omni.Editor.Build;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.BatchRendering
{
    internal interface IStandardBrgShaderGenerator
    {
        bool TryGenerate(string source, string name, out string text, out string reason);
    }

    public static partial class RadialSceneBrgEditorIntegration
    {
        // 対数用の元 Shader 逆引きと混在させない。同じ元資産では変更後もパスと meta を保つ。
        private const string StandardRoot = GeneratedRoot + "/StandardOverrides";

        private static bool TryPrepareEditorOverrides(Omni.BatchRendering.RadialBrgMaterialManifest manifest,
            bool requireRadial, out string reason)
        {
            var plan = requireRadial ? null : new StandardBrgOverridePlan(
                UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset);
            if (!OmniRenderObjectsBrgCompatibilityValidator.TryValidateActiveRendererData(requireRadial, plan, out reason))
                return false;

            if (plan?.Count == 0) plan = null;
            if (manifest == null && plan != null)
            {
                reason = "The standard BRG override plan requires a prepared material manifest.";
                return false;
            }
            if (manifest != null && (plan != null || manifest.StandardOverrides != null) &&
                plan?.Matches(manifest.StandardOverrides) != true)
            {
                manifest.StandardOverrides = plan;
                Omni.BatchRendering.RadialSceneBatchRendererService.RequestRebuild();
            }
            RenderObjectsValidatedWithoutRadial = !requireRadial;
            return true;
        }

        internal static bool TryPrepareStandardOverride(Shader source, int passIndex,
            out Shader generated, out string reason)
        {
            generated = null;
            string path = source != null ? AssetDatabase.GetAssetPath(source) : string.Empty;
            if (source == null || !path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(GeneratedRoot + "/", StringComparison.OrdinalIgnoreCase) ||
                !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string guid, out long localId) ||
                string.IsNullOrEmpty(guid) || ShaderUtil.ShaderHasError(source) ||
                passIndex < 0 || passIndex >= OmniUrpSubshader.PassNames(source).Length)
            {
                reason = $"A valid source Shader and URP pass are required ({path}, pass {passIndex}).";
                return false;
            }

            // Editor から Manager への循環参照を避け、Domain Reload の前の delegate を保持しない。
            var types = TypeCache.GetTypesDerivedFrom<IStandardBrgShaderGenerator>();
            var urp = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(RenderObjects).Assembly);
            if (types.Count != 1 || string.IsNullOrEmpty(urp?.version))
            {
                reason = "Standard BRG conversion requires an active converter and a resolved URP version.";
                return false;
            }

            string id = guid + "_" + localId.ToString(CultureInfo.InvariantCulture);
            string destination = StandardRoot + "/" + id + ".shader";
            string name = "Hidden/Omni/StandardBRG/" + id;
            try
            {
                string input = File.ReadAllText(UnityAssetPathResolver.GetFullPath(path));
                var generator = (IStandardBrgShaderGenerator)Activator.CreateInstance(types[0]);
                if (!generator.TryGenerate(input, name, out string body, out reason)) return false;
                string profile = Application.unityVersion + "/" + urp.version;
                string text = StandardOverrideSource.Build(id, profile, body);
                string previous = File.Exists(destination) ? File.ReadAllText(destination) : null;
                if (previous == null ? File.Exists(destination + ".meta") : !StandardOverrideSource.Owns(id, previous))
                {
                    reason = "Refusing to replace an unknown or edited standard BRG shader: " + destination;
                    return false;
                }

                bool changed = previous?.Replace("\r\n", "\n") != text;
                if (changed && EditorApplication.isPlaying)
                {
                    reason = "Standard BRG override needs regeneration in Edit Mode: " + destination;
                    return false;
                }
                if (changed)
                {
                    EnsureFolder(GeneratedRoot, "StandardOverrides");
                    StandardOverrideSource.Publish(destination, previous, text);
                }
                try
                {
                    if (changed)
                        AssetDatabase.ImportAsset(destination, ImportAssetOptions.ForceSynchronousImport);
                    var candidate = AssetDatabase.LoadAssetAtPath<Shader>(destination);
                    if (candidate == null || candidate.name != name || !candidate.isSupported ||
                        !OmniUrpSubshader.PassNames(source).SequenceEqual(OmniUrpSubshader.PassNames(candidate)))
                        throw new InvalidOperationException("The imported Shader does not preserve the URP pass layout.");
                    if (OmniRenderObjectsBrgCompatibilityValidator.ValidateShader(
                            candidate, passIndex, false, out reason) != OmniBrgOverrideCompatibility.Compatible)
                        throw new InvalidOperationException(reason);
                    generated = candidate;
                    return true;
                }
                catch (Exception failure) when (changed)
                {
                    try
                    {
                        if (File.ReadAllText(destination) != text)
                            throw new IOException("Generated file changed during import.");
                        if (previous == null)
                        {
                            if (!AssetDatabase.DeleteAsset(destination))
                                throw new IOException("Unable to remove failed Shader import.");
                        }
                        else
                        {
                            StandardOverrideSource.Publish(destination, text, previous);
                            AssetDatabase.ImportAsset(destination, ImportAssetOptions.ForceSynchronousImport);
                        }
                    }
                    catch (Exception rollback)
                    {
                        throw new AggregateException(failure, rollback);
                    }
                    throw;
                }
            }
            catch (Exception error)
            {
                reason = $"Standard BRG conversion failed ({path} -> {destination}): {error.Message}";
                return false;
            }
        }
    }

    internal static class StandardOverrideSource
    {
        private static string Digest(string value)
        {
            using var algorithm = SHA256.Create();
            return BitConverter.ToString(algorithm.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "");
        }

        internal static string Build(string id, string profile, string body)
        {
            string payload = "// Unity/URP " + profile + "\n" + body.Replace("\r\n", "\n");
            return "// Omni Standard BRG v1 " + id + " " + Digest(payload) + "\n" + payload;
        }

        internal static bool Owns(string id, string text)
        {
            string normalized = text.Replace("\r\n", "\n");
            int end = normalized.IndexOf('\n');
            return end > 0 && normalized.Substring(0, end) ==
                "// Omni Standard BRG v1 " + id + " " + Digest(normalized.Substring(end + 1));
        }

        internal static void Publish(string path, string expected, string text)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + "~";
            try
            {
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                if (expected == null)
                    File.Move(temp, path);
                else
                {
                    if (File.ReadAllText(path) != expected)
                        throw new IOException("Standard BRG destination changed during preparation.");
                    File.Replace(temp, path, null);
                }
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
    }
}
