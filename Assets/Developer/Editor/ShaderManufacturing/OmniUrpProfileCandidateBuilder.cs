using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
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
        private const string UrpConfigPackage = "com.unity.render-pipelines.universal-config";
        private const string RadialRoot = "Assets/Radial/";
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private static readonly Regex MetaGuid = new Regex(@"(?m)^guid: ([0-9a-fA-F]{32})[ \t]*\r?$",
            RegexOptions.CultureInvariant);

        public static void Run()
        {
            var args = Environment.GetCommandLineArgs();
            int option = Array.IndexOf(args, "-omniUrpCandidateOutput");
            if (option < 0 || option == args.Length - 1) throw new ArgumentException("Supply -omniUrpCandidateOutput.");
            int metadata = Array.IndexOf(args, "-omniUrpPublishedShaderMetadata");
            if (metadata == args.Length - 1) throw new ArgumentException("Supply -omniUrpPublishedShaderMetadata.");
            int target = Array.IndexOf(args, "-omniUrpTargetUnity");
            if (target == args.Length - 1) throw new ArgumentException("Supply -omniUrpTargetUnity.");
            int dependencies = Array.IndexOf(args, "-omniUrpTargetDependencies");
            if (dependencies == args.Length - 1 || (target < 0) != (dependencies < 0))
                throw new ArgumentException("Supply -omniUrpTargetUnity and -omniUrpTargetDependencies together.");
            Build(args[option + 1], Array.IndexOf(args, "-omniUrpCandidateForDistribution") >= 0,
                metadata < 0 ? null : args[metadata + 1], target < 0 ? null : args[target + 1],
                dependencies < 0 ? null : args[dependencies + 1]);
        }

        public static void Build(string outputPath) => Build(outputPath, forDistribution: false);

        private static void Build(string outputPath, bool forDistribution, string metadataRoot = null, string targetUnity = null,
            string targetDependenciesPath = null)
        {
            string output = Path.GetFullPath(outputPath);
            if (Directory.Exists(output) || File.Exists(output))
                throw new IOException("Create the candidate in a new output directory.");
            var current = UrpProfileActivation.ReadStatus();
            if (!string.IsNullOrEmpty(current.activeProfile) || !string.IsNullOrEmpty(current.pendingJournal))
                throw new InvalidOperationException("Manufacture the first local profile using the bundled Legacy converter.");

            var names = new[] { UrpProfileCompatibility.Urp, UrpProfileCompatibility.CoreRp, UrpConfigPackage, GraphPackage };
            if (!UnityPackageObservation.TryObserve(names, out string editorUnity, out _, out var packages, out string error))
                throw new InvalidOperationException(error);
            if (forDistribution && editorUnity == "6000.7.1f1")
                throw new InvalidOperationException("Use 6000.6.12f1 to manufacture the 6000.7.1f1 distribution candidate.");
            var dependencies = packages.Select(p => new UrpProfileCompatibility.Dependency
            {
                name = p.Identity.Name, version = p.Identity.Version, contentSha256 = p.Identity.ContentSha256
            }).ToArray();
            if (targetUnity != null)
            {
                if (!forDistribution || editorUnity != "6000.6.12f1" || targetUnity != "6000.7.1f1" ||
                    packages.Any(p => p.Identity.Version != "17.6.0" || p.Source != "Embedded"))
                    throw new InvalidOperationException("The 6000.7.1f1 candidate requires shader inputs staged in embedded 17.6.0 host render packages.");
                dependencies = JsonUtility.FromJson<UrpProfileCompatibility>(File.ReadAllText(targetDependenciesPath))?.dependencies;
                if (dependencies == null || dependencies.Any(d => d == null || d.version != "17.7.0" ||
                    !Regex.IsMatch(d.contentSha256 ?? string.Empty, @"\A[0-9a-f]{64}\z")) ||
                    !dependencies.Select(d => d.name).OrderBy(n => n, StringComparer.Ordinal)
                        .SequenceEqual(names.OrderBy(n => n, StringComparer.Ordinal)))
                    throw new InvalidDataException("Invalid target render package identities.");
            }
            string unity = targetUnity ?? editorUnity;
            string urp = dependencies.Single(p => p.name == UrpProfileCompatibility.Urp).version;
            string id = unity + "-URP" + urp;
            if (!UrpProfileVersion.TryParseId(id, out _, out _)) throw new InvalidDataException("Unsupported profile ID: " + id);

            var converter = CaptureConverter(unity, urp, forDistribution);
            var shaders = CaptureShaders(forDistribution);
            if (forDistribution)
                PreservePublishedShaderGuids(shaders, metadataRoot == null
                    ? ReadPublishedShaderMetadata() : ReadShaderMetadataSnapshot(metadataRoot));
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
                dependencies = dependencies,
                converterSettings = forDistribution
                    ? "Generated with the development converter. Shader paths target the Omni UPM package. No rendering qualification."
                    : "Local Legacy generation using the snapshotted Omni working tree. No rendering qualification.",
                verification = Array.Empty<UrpProfileCompatibility.Verification>(),
                features = new[] { "ShaderLab", "Shader Graph", "Terrain", "SSAO", "Screen Space Shadows" }
            };
            Write(output, "Compatibility/" + id + ".json", Utf8.GetBytes(JsonUtility.ToJson(profile, true)));
            Write(output, "UNITY-DERIVED-ASSETS.txt", Utf8.GetBytes(
                "Local validation candidate. The generated URP Shader and HLSL sources derive from Unity Technologies.\n" +
                "Unity Companion License: https://unity.com/legal/licenses/unity-companion-license\n" +
                "Retain the associated package license and third-party notices when preparing a distribution.\n"));
            Debug.Log($"OMNI_URP_LOCAL_CANDIDATE {id} manufacturingEditor={editorUnity} converterFiles={converter.Count} shaderFiles={shaders.Count} output={output}");
        }

        private static Dictionary<string, byte[]> CaptureConverter(string unity, string urp, bool forDistribution)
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

            AddConverterFile(payload, "Omni.ActiveShaderConverter.asmdef", CreateConverterAssemblyDefinition(unity, urp, forDistribution));
            AddConverterFile(payload, "ProfileConverterEntry.cs", @"using Omni.VersionedConversion;
public sealed class ProfileConverterEntry : IVersionedShaderConverter, IVersionedShaderGraphConverter, IStandardBrgShaderConverter
{
    public bool TryBuildStandardBrgShader(string source, string generatedName, out string text, out string reason) =>
        new Omni.Editor.Manager.Radial.VersionedShaderConverter().TryBuildStandardBrgShader(source, generatedName, out text, out reason);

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

        internal static string CreateConverterAssemblyDefinition(string unity, string urp, bool forDistribution)
        {
            const string common = "{\"name\":\"Omni.ActiveShaderConverter\",\"includePlatforms\":[\"Editor\"],\"autoReferenced\":false," +
                "\"references\":[\"Omni.VersionedConversion\",\"Radial.Runtime\",\"Omni.Converter\"]";
            if (!forDistribution)
                return common + "}";

            return common +
                ",\"defineConstraints\":[\"OMNI_PROFILE_UNITY\",\"OMNI_PROFILE_URP\"],\"versionDefines\":[" +
                "{\"name\":\"Unity\",\"expression\":\"[" + unity + "]\",\"define\":\"OMNI_PROFILE_UNITY\"}," +
                "{\"name\":\"" + UrpProfileCompatibility.Urp + "\",\"expression\":\"[" + urp + "]\",\"define\":\"OMNI_PROFILE_URP\"}]}";
        }

        private static void AddConverterFile(Dictionary<string, byte[]> payload, string path, string text)
        {
            payload.Add(path, Utf8.GetBytes(text));
            // 同じ役割のソースは版をまたいで同じmetaを使用します。
            string guid = UrpProfileManifestResolver.FileHash(Utf8.GetBytes("Omni.ActiveShaderConverter/" + path)).Substring(0, 32);
            payload.Add(path + ".meta", Utf8.GetBytes("fileFormatVersion: 2\nguid: " + guid + "\n"));
        }

        internal static byte[] RewriteShaderForDistribution(byte[] source)
        {
            string text = Utf8.GetString(source);
            string rewritten = text.Replace(OmniDistributionPackageBuilder.DevelopmentSourceRoot + "/",
                OmniDistributionPackageBuilder.PackageAssetRoot + "/");
            return ReferenceEquals(text, rewritten) ? source : Utf8.GetBytes(rewritten);
        }

        private static IEnumerable<KeyValuePair<string, byte[]>> ReadPublishedShaderMetadata()
        {
            var store = new UrpProfileStore(Path.Combine(OmniProductPaths.AbsoluteRoot, "VersionedUrp~"));
            foreach (var candidate in store.ReadCandidates())
            {
                if (candidate.IntegrityError != null)
                    throw new InvalidDataException(candidate.IntegrityError);
                var files = store.Resolve(candidate.Profile.shadersManifest, "shaders");
                if (!UrpProfileManifestResolver.HashesMatch(files.Hash, candidate.Profile.shadersResolvedHash))
                    throw new InvalidDataException("Published shader manifest differs from its profile: " + candidate.Profile.profileId);
                foreach (string path in files.Paths.Where(path => path.EndsWith(".meta", StringComparison.Ordinal)))
                    yield return new KeyValuePair<string, byte[]>(path, files.ReadFile(path));
            }
        }

        private static IEnumerable<KeyValuePair<string, byte[]>> ReadShaderMetadataSnapshot(string source)
        {
            string root = PackageContentDigest.ToLongPath(Path.GetFullPath(source)).TrimEnd(Path.DirectorySeparatorChar);
            _ = PackageContentDigest.Compute(root);
            foreach (string path in Directory.EnumerateFiles(root, "*.meta", SearchOption.AllDirectories))
            {
                string relative = path.Substring(root.Length + 1).Replace('\\', '/');
                UrpProfileManifestResolver.ValidatePath(relative);
                yield return new KeyValuePair<string, byte[]>(relative, File.ReadAllBytes(path));
            }
        }

        internal static void PreservePublishedShaderGuids(Dictionary<string, byte[]> shaders,
            IEnumerable<KeyValuePair<string, byte[]>> publishedMetadata)
        {
            var published = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var file in publishedMetadata)
            {
                string guid = GuidField(Utf8.GetString(file.Value), file.Key).Value.ToLowerInvariant();
                if (published.TryGetValue(file.Key, out string other) && other != guid)
                    throw new InvalidDataException("Published profiles disagree on the GUID for " + file.Key);
                published[file.Key] = guid;
            }

            var retainedGuids = new HashSet<string>(StringComparer.Ordinal);
            foreach (string path in shaders.Keys.Where(path => path.EndsWith(".meta", StringComparison.Ordinal)).ToArray())
            {
                string text = Utf8.GetString(shaders[path]);
                Group field = GuidField(text, path);
                string imported = field.Value.ToLowerInvariant();
                string intended = published.TryGetValue(path, out string prior) ? prior : imported;
                if (!retainedGuids.Add(intended))
                    throw new InvalidDataException("Distribution would reuse a Shader GUID: " + path);
                if (intended == imported)
                    continue;

                // Rewriting a mixed asset graph needs proof of how the old GUID is referenced.
                if (shaders.Any(file => file.Key != path &&
                    Utf8.GetString(file.Value).IndexOf(imported, StringComparison.OrdinalIgnoreCase) >= 0))
                    throw new InvalidDataException("A generated file references the Shader GUID being changed: " + path);
                shaders[path] = Utf8.GetBytes(text.Remove(field.Index, field.Length).Insert(field.Index, intended));
            }
        }

        private static Group GuidField(string metadata, string path)
        {
            var matches = MetaGuid.Matches(metadata);
            if (matches.Count != 1)
                throw new InvalidDataException("Expected exactly one Shader GUID in " + path);
            return matches[0].Groups[1];
        }

        private static Dictionary<string, byte[]> CaptureShaders(bool forDistribution)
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
                payload.Add(path.Substring(RadialRoot.Length), forDistribution ? RewriteShaderForDistribution(source) : source);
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
