using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Omni.Converter;
using Omni.Editor.Manager;
using Omni.Editor.Manager.Hlsl;
using Omni.VersionedConversion;
using UnityEditor;
using UnityEngine;

namespace Omni.Development.ShaderManufacturing
{
    public static class OmniUrpProfileCandidateBuilder
    {
        private const string GraphPackage = "com.unity.shadergraph";
        private const string RadialRoot = "Assets/Radial/";
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static void Run()
        {
            var args = Environment.GetCommandLineArgs();
            int option = Array.IndexOf(args, "-omniUrpCandidateOutput");
            if (option < 0 || option == args.Length - 1) throw new ArgumentException("Supply -omniUrpCandidateOutput.");
            Build(args[option + 1]);
        }

        public static void Build(string outputPath)
        {
            string output = Path.GetFullPath(outputPath);
            if (Directory.Exists(output) || File.Exists(output))
                throw new IOException("Create the candidate in a new output directory.");
            var current = UrpProfileActivation.ReadStatus();
            if (!string.IsNullOrEmpty(current.activeProfile) || !string.IsNullOrEmpty(current.pendingJournal))
                throw new InvalidOperationException("Manufacture the first local profile using the bundled Legacy converter.");

            var names = new[] { UrpProfileCompatibility.Urp, UrpProfileCompatibility.CoreRp, GraphPackage };
            if (!UnityPackageObservation.TryObserve(names, out string unity, out _, out var packages, out string error))
                throw new InvalidOperationException(error);
            string urp = packages.Single(p => p.Identity.Name == UrpProfileCompatibility.Urp).Identity.Version;
            string id = unity + "-URP" + urp;
            if (!UrpProfileVersion.TryParseId(id, out _, out _)) throw new InvalidDataException("Unsupported profile ID: " + id);

            var converter = CaptureConverter();
            var shaders = CaptureShaders();
            string converterManifest = "Converter/" + id + "/manifest.json";
            string shadersManifest = "Shaders/URP/" + id + "/manifest.json";
            string converterHash = WriteLayer(output, converterManifest, id, "converter", converter);
            string shadersHash = WriteLayer(output, shadersManifest, id, "shaders", shaders);
            var profile = new UrpProfileCompatibility
            {
                schemaVersion = 1, profileId = id, unityVersion = unity,
                converterManifest = converterManifest, shadersManifest = shadersManifest,
                converterResolvedHash = converterHash, shadersResolvedHash = shadersHash,
                runtimeContract = OmniUrpProfiles.RuntimeContract,
                controllerInterfaceVersion = OmniUrpProfiles.InterfaceVersion,
                injectionSha256 = PackageContentDigest.Compute(OmniUrpProfiles.InjectionDirectory),
                dependencyHashSpecification = UrpProfileCompatibility.DigestSpecification,
                dependencies = packages.Select(p => new UrpProfileCompatibility.Dependency
                {
                    name = p.Identity.Name, version = p.Identity.Version, contentSha256 = p.Identity.ContentSha256
                }).ToArray(),
                converterSettings = "Local Legacy generation using the snapshotted Omni working tree. No rendering qualification.",
                verification = Array.Empty<UrpProfileCompatibility.Verification>(),
                features = new[] { "ShaderLab", "Shader Graph", "Terrain", "SSAO", "Screen Space Shadows" }
            };
            Write(output, "Compatibility/" + id + ".json", Utf8.GetBytes(JsonUtility.ToJson(profile, true)));
            Write(output, "UNITY-DERIVED-ASSETS.txt", Utf8.GetBytes(
                "Local validation candidate. The generated URP Shader and HLSL sources derive from Unity Technologies.\n" +
                "Unity Companion License: https://unity.com/legal/licenses/unity-companion-license\n" +
                "Retain the associated package license and third-party notices when preparing a distribution.\n"));
            Debug.Log($"OMNI_URP_LOCAL_CANDIDATE {id} converterFiles={converter.Count} shaderFiles={shaders.Count} output={output}");
        }

        private static Dictionary<string, byte[]> CaptureConverter()
        {
            string root = OmniProductPaths.AbsoluteRoot;
            string manager = Path.Combine(root, "Editor/Manager");
            var payload = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (string folder in new[] { "ShaderLab", "Hlsl", "Radial/6.6.8f1" })
                foreach (string path in Directory.GetFiles(Path.Combine(manager, folder), "*.cs"))
                    AddConverterFile(payload, folder + "/" + Path.GetFileName(path), File.ReadAllText(path));

            string converter = Path.Combine(root, "Converter");
            var graphSources = Directory.GetFiles(converter, "OmniShaderGraphInjector*.cs")
                .Concat(new[] { Path.Combine(converter, "OmniShaderGraphLegacyUpgrader.cs"),
                    Path.Combine(converter, "OmniShaderGraphViewDirection.cs") });
            foreach (string path in graphSources)
                AddConverterFile(payload, "Graph/" + Path.GetFileName(path),
                    "using Omni.Converter;\n" + File.ReadAllText(path).Replace("namespace Omni.Converter", "namespace Omni.ActiveGraph"));

            AddConverterFile(payload, "Omni.ActiveShaderConverter.asmdef",
                "{\"name\":\"Omni.ActiveShaderConverter\",\"includePlatforms\":[\"Editor\"],\"autoReferenced\":false," +
                "\"references\":[\"Omni.VersionedConversion\",\"Radial.Runtime\",\"Omni.Converter\"]}");
            AddConverterFile(payload, "ProfileConverterEntry.cs", @"using Omni.VersionedConversion;
public sealed class ProfileConverterEntry : IVersionedShaderConverter, IVersionedShaderGraphConverter
{
    public ShaderConversionResult Patch(string source, string path, string name, IShaderSourceAccess files) =>
        new Omni.Editor.Manager.Radial.VersionedShaderConverter().Patch(source, path, name, files);
    public byte[] ConvertGraph(byte[] source, string destination, string category)
    {
        var bytes = Omni.ActiveGraph.OmniShaderGraphInjector.CreateInjectedGraphBytes(source, destination);
        return string.IsNullOrEmpty(category) ? bytes : Omni.ActiveGraph.OmniShaderGraphInjector.SetGraphCategory(bytes, category);
    }
    public void WriteGraphFunctions(byte[] source) => Omni.ActiveGraph.OmniShaderGraphInjector.WriteFullscreenFunctionWrappers(source);
}");
            return payload;
        }

        private static void AddConverterFile(Dictionary<string, byte[]> payload, string path, string text)
        {
            payload.Add(path, Utf8.GetBytes(text));
            // 同じ役割のソースは版をまたいで同じmetaを使用します。
            string guid = UrpProfileManifestResolver.FileHash(Utf8.GetBytes("Omni.ActiveShaderConverter/" + path)).Substring(0, 32);
            payload.Add(path + ".meta", Utf8.GetBytes("fileFormatVersion: 2\nguid: " + guid + "\n"));
        }

        private static Dictionary<string, byte[]> CaptureShaders()
        {
            var sources = OmniStandardUrpSources.ModuleSources.Concat(OmniStandardUrpSources.StandardGraphs)
                .Concat(new[] { OmniStandardUrpSources.DecalGraph });
            var outputs = new HashSet<string>(StringComparer.Ordinal);
            foreach (string source in sources)
                AddOutput(outputs, OmniShaderGenerator.Generate(source), source);
            AddOutput(outputs, OmniShaderGenerator.GenerateSsao(), OmniShaderGenerator.SsaoShaderSourcePath);
            AddOutput(outputs, OmniShaderGenerator.GenerateScreenSpaceShadows(), OmniShaderGenerator.ScreenSpaceShadowsShaderSourcePath);
            AssetDatabase.SaveAssets();

            var payload = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            // AssetDatabase reports imported dependencies, but does not report every branch of a Shader's textual includes.
            var dependencies = new Queue<string>(AssetDatabase.GetDependencies(outputs.ToArray(), true).Concat(outputs));
            var visited = new HashSet<string>(StringComparer.Ordinal);
            while (dependencies.Count > 0)
            {
                string path = dependencies.Dequeue();
                if (!visited.Add(path)) continue;
                if (!path.StartsWith(RadialRoot, StringComparison.Ordinal)) continue;
                string extension = Path.GetExtension(path);
                if (extension != ".shader" && extension != ".shadergraph" && extension != ".hlsl") continue;
                UrpProfileDeployment.ValidateDestination(path);
                byte[] source = File.ReadAllBytes(path);
                payload.Add(path.Substring(RadialRoot.Length), source);
                payload.Add(path.Substring(RadialRoot.Length) + ".meta", File.ReadAllBytes(path + ".meta"));
                if (extension == ".shadergraph") continue;
                string text = Utf8.GetString(source);
                var scan = HlslDirectiveScanner.Scan(text, 0, text.Length, string.Empty, Array.Empty<string>());
                foreach (var include in scan.Includes)
                {
                    string raw = include.RawPath.Replace('\\', '/');
                    bool rooted = raw.StartsWith("Assets/", StringComparison.Ordinal) || raw.StartsWith("Packages/", StringComparison.Ordinal);
                    string resolved = HlslIncludeResolver.Normalize(rooted ? raw : HlslIncludeResolver.DirectoryOf(path) + "/" + raw);
                    if (resolved.StartsWith(RadialRoot, StringComparison.Ordinal) && (rooted || File.Exists(resolved)))
                        dependencies.Enqueue(resolved);
                }
            }
            return payload;
        }

        private static void AddOutput(HashSet<string> outputs, string path, string source)
        {
            if (string.IsNullOrEmpty(path) || !AssetDatabase.LoadAllAssetsAtPath(path).OfType<Shader>().Any(shader => !ShaderUtil.ShaderHasError(shader)))
                throw new InvalidDataException("The generated Shader did not pass import: " + source + " → " + path);
            outputs.Add(path);
        }

        private static string WriteLayer(string root, string path, string id, string kind, Dictionary<string, byte[]> payload)
        {
            string prefix = path.Substring(0, path.LastIndexOf('/') + 1);
            var manifest = new UrpProfileManifest
            {
                schemaVersion = 1, profileId = id, kind = kind, mode = "full", deletes = Array.Empty<string>(),
                overrides = payload.OrderBy(p => p.Key, StringComparer.Ordinal)
                    .Select(p => new UrpProfileManifest.Override { path = p.Key, hash = UrpProfileManifestResolver.FileHash(p.Value) }).ToArray(),
                resolvedHash = UrpProfileManifestResolver.ComputeHash(payload)
            };
            foreach (var file in payload) Write(root, prefix + file.Key, file.Value);
            Write(root, path, Utf8.GetBytes(JsonUtility.ToJson(manifest, true)));
            return manifest.resolvedHash;
        }

        private static void Write(string root, string path, byte[] bytes)
        {
            string output = PackageContentDigest.ToLongPath(Path.GetFullPath(Path.Combine(root, path)));
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            using (var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                stream.Write(bytes, 0, bytes.Length);
        }
    }
}
