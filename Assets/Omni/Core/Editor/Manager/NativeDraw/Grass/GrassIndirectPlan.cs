using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Omni.NativeDraw.Generation
{
    // The planner has no Unity dependency. Asset import and the external-edit batch belong to its caller.
    public sealed class GrassIndirectPlan
    {
        public const string Schema = "grass-indirect-explicit-resources-v1";
        public const string BridgeType = "global::Omni.Generated.GrassIndirect.DrawResources";
        public const string CompilationField = "OmniGrassGeneratedFingerprint";
        private static readonly HashSet<string> LiveSerializedTransactions = new HashSet<string>();

        [Serializable]
        public sealed class Change
        {
            public string Path;
            public string OriginalBase64;
            public string GeneratedBase64;
            public string OriginalSha256;
            public string GeneratedSha256;
            public bool Existed;
        }

        [Serializable]
        public sealed class Manifest
        {
            public string SchemaVersion;
            public string SourceProfile;
            public string DependencyHash;
            public string SourceIdentity;
            public bool Applied;
            public string[] CreatedDirectories = Array.Empty<string>();
            public string[] RetainedDirectoryMetadata = Array.Empty<string>();
            public Change[] Changes;
        }

        public Manifest Data { get; private set; }

        /// <summary>Grass の source 全体を列挙し、未知のコードを計画前の照合に含める。</summary>
        public static Dictionary<string, byte[]> ReadSourceInventory(string projectRoot, string sourceRoot)
        {
            string fullRoot = ResolveDirectory(projectRoot, sourceRoot);
            var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (string directory in new[] { "Scripts", "Shaders" })
            {
                var pending = new Stack<string>();
                pending.Push(Path.Combine(fullRoot, directory));
                while (pending.Count != 0)
                {
                    string folder = pending.Pop();
                    if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidOperationException("Grass source contains a reparse point: " + folder);
                    foreach (string path in Directory.EnumerateFileSystemEntries(folder))
                    {
                        FileAttributes attributes = File.GetAttributes(path);
                        if ((attributes & FileAttributes.ReparsePoint) != 0)
                            throw new InvalidOperationException("Grass source contains a reparse point: " + path);
                        if ((attributes & FileAttributes.Directory) != 0) { pending.Push(path); continue; }
                        string extension = Path.GetExtension(path);
                        if (!string.Equals(extension, ".cs", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(extension, ".shader", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(extension, ".hlsl", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(extension, ".compute", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(extension, ".cginc", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(extension, ".hlsli", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(extension, ".asmdef", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(extension, ".asmref", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(extension, ".dll", StringComparison.OrdinalIgnoreCase)) continue;
                        result.Add(path.Substring(fullRoot.Length + 1).Replace('\\', '/'), File.ReadAllBytes(path));
                    }
                }
            }
            return result;
        }

        public static GrassIndirectPlan Build(
            string sourceRoot, string outputRoot, string sourceProfile,
            IReadOnlyDictionary<string, string> fingerprints,
            IReadOnlyDictionary<string, byte[]> inputs,
            IReadOnlyDictionary<string, string> templates)
        {
            ValidateAssetPath(sourceRoot + "/source");
            ValidateAssetPath(outputRoot + "/output");
            if (fingerprints == null || inputs == null || fingerprints.Count == 0 ||
                inputs.Count != fingerprints.Count || inputs.Keys.Any(path => !fingerprints.ContainsKey(path)))
                throw new InvalidOperationException("Grass source file inventory differs from the selected profile.");
            foreach (var source in fingerprints)
            {
                if (!inputs.TryGetValue(source.Key, out var bytes) || Hash(bytes) != source.Value)
                    throw new InvalidOperationException("Unrecognized Grass source content: " + source.Key);
            }
            foreach (string name in new[] { "DrawResources.cs", "GrassWorldClip.hlsl", "GrassPhysicalDepth.hlsl" })
                if (!templates.ContainsKey(name)) throw new InvalidOperationException("Missing adapter template: " + name);

            var changes = new List<Change>();
            foreach (var source in fingerprints.Where(x => x.Key.StartsWith("Shaders/", StringComparison.Ordinal)))
            {
                string relative = source.Key.Substring("Shaders/".Length);
                string text = Decode(inputs[source.Key]);
                if (relative == "GrassBillboardIndirect.shader")
                {
                    text = ReplaceOnce(text, "Shader \"Unlit/GrassBlillboardIndirect\"",
                        "Shader \"Omni/Radial/External/GrassBillboardIndirect\"");
                    text = ReplaceOnce(text, "Properties\n    {", "Properties\n    {\n" +
                        "        [HideInInspector] _RadialGlobal_UseRadialTransform (\"Omni transform contract\", Float) = 0\n" +
                        "        [HideInInspector] _OmniGrass_AnchorEnabled (\"Omni native draw anchor\", Float) = 1");
                }
                else if (relative == "GrassBillboardPass.hlsl")
                {
                    text = ReplaceOnce(text, "#include \"GrassDefines.hlsl\"",
                        "#include \"GrassDefines.hlsl\"\n#if !defined(SHADOW_CASTER_PASS)\n#include \"GrassWorldClip.hlsl\"\n#endif");
                    text = ReplaceOnce(text, "    float textureNoise: TEXCOORD7;",
                        "    float textureNoise: TEXCOORD7;\n#if !defined(SHADOW_CASTER_PASS)\n" +
                        "    float3 omniEyeRelative : TEXCOORD8;\n#endif");
                    text = ReplaceOnce(text, "output.vertex = mul(UNITY_MATRIX_VP, float4(dynamicWorldPos, 1));",
                        "#if defined(SHADOW_CASTER_PASS)\n" +
                        "    output.vertex = mul(UNITY_MATRIX_VP, float4(dynamicWorldPos, 1));\n#else\n" +
                        "    output.vertex = OmniGrassWorldClip(dynamicWorldPos, output.omniEyeRelative);\n#endif");
                    text = ReplaceOnce(text, "float4 frag (VertexOutput input) : SV_Target",
                        "float4 frag (VertexOutput input\n#if !defined(SHADOW_CASTER_PASS)\n" +
                        "    , out float omniDepth : SV_Depth\n#endif\n) : SV_Target");
                    // 透過判定を通った面だけでカメラ相対位置から奥行きを求めます。
                    const string visibleSurface = "    // combining noise with color";
                    text = ReplaceOnce(text, visibleSurface,
                        "#if !defined(SHADOW_CASTER_PASS)\n" +
                        "    omniDepth = OmniGrassFragmentDepth(input.omniEyeRelative, input.vertex.z);\n#endif\n" +
                        visibleSurface);
                }
                else if (relative == "GrassRenderer.compute")
                {
                    text = ReplaceOnce(text, "bool isChunkOccluded(",
                        "#include \"GrassPhysicalDepth.hlsl\"\n\nbool isChunkOccluded(");
                    const string sample = "float sceneDepth = _DepthTexture.SampleLevel(sampler_DepthTexture, projectedUV, 0).r;";
                    text = ReplaceOnce(text, sample, sample + "\n        sceneDepth = OmniGrassPhysicalSceneDepth(sceneDepth, chunkCorners[i]);");
                }
                Add(changes, outputRoot + "/" + relative, null, Encode(text));
            }
            if (templates.Count != 3) throw new InvalidOperationException("Unexpected adapter template.");
            foreach (string name in templates.Keys.OrderBy(x => x, StringComparer.Ordinal))
            {
                string content = templates[name];
                if (name == "DrawResources.cs")
                    content = StampCompilationIdentity(content, "public static class DrawResources\n    {", "DrawResources");
                Add(changes, outputRoot + "/" + name, null, Encode(content));
            }

            string instancer = Decode(inputs["Scripts/GrassInstancer.cs"]);
            instancer = ReplaceOnce(instancer, "        private int _subMeshIndex = 0;",
                "        private IDisposable m_OmniDrawBinding;\n        private int _subMeshIndex = 0;");
            // Fully qualified IDisposable avoids changing the vendor's using/namespace structure.
            instancer = instancer.Replace("private IDisposable m_OmniDrawBinding;", "private System.IDisposable m_OmniDrawBinding;");
            // The controller can bind depth before this clone initializes its visible chunks.
            const string chunkRenderKernel = "            _kernelChunkRender = _grassComputeShader.FindKernel(\"ChunkRender\");";
            const string computeClone = "            _grassComputeShader = GameObject.Instantiate(_settings.GrassComputeShader);";
            instancer = ReplaceOnce(instancer, chunkRenderKernel + "\n", "");
            instancer = ReplaceOnce(instancer, computeClone, computeClone + "\n" + chunkRenderKernel);
            instancer = ReplaceOnce(instancer, "            CreateColliderObject();",
                "            CreateColliderObject();\n            m_OmniDrawBinding = " + BridgeType + ".Register(_parent, _material, _grassComputeShader);");
            instancer = ReplaceOnce(instancer, "            ChangeState(InstancerState.IDLE);",
                "            m_OmniDrawBinding?.Dispose();\n            ChangeState(InstancerState.IDLE);");
            instancer = StampCompilationIdentity(instancer, "public class GrassInstancer\n    {", "GrassInstancer");
            Add(changes, sourceRoot + "/Scripts/GrassInstancer.cs", inputs["Scripts/GrassInstancer.cs"], Encode(instancer));

            string controller = Decode(inputs["Scripts/GrassInstancerController.cs"]);
            controller = ReplaceOnce(controller, "_cameraDepthTexture = Shader.GetGlobalTexture(\"_CameraDepthTexture\");",
                "Camera currentCamera = Camera.current;\n            if (!" + BridgeType +
                ".AcceptsDepth(transform, _cam, currentCamera)) return;\n            " +
                "Texture depthTexture = Shader.GetGlobalTexture(\"_CameraDepthTexture\");");
            controller = ReplaceOnce(controller, "if (_cameraDepthTexture.width == 4 && _cameraDepthTexture.height == 4)\n" +
                "            {\n                return;",
                "if (depthTexture == null || (depthTexture.width == 4 && depthTexture.height == 4))\n" +
                "            {\n                _cameraDepthTexture = null;\n                return;");
            controller = ReplaceOnce(controller, "instancer.SetCameraDepthTexture(_cameraDepthTexture);",
                "instancer.SetCameraDepthTexture(depthTexture);");
            const string depthBinding = "            foreach (GrassInstancer instancer in _instancers)\n" +
                "            {\n                instancer.SetCameraDepthTexture(depthTexture);";
            controller = ReplaceOnce(controller, depthBinding,
                "            " + BridgeType + ".Apply(transform, _cam, currentCamera);\n" + depthBinding);
            controller = ReplaceOnce(controller, "Vector3 cameraPosition = _cam.transform.position;",
                "Vector3 cameraPosition = " + BridgeType + ".NativeCameraPosition(transform, _cam);");
            controller = ReplaceOnce(controller,
                "return GL.GetGPUProjectionMatrix(_cam.projectionMatrix, false) * _cam.worldToCameraMatrix;",
                "return GL.GetGPUProjectionMatrix(_cam.projectionMatrix, false) * " + BridgeType + ".NativeCameraView(transform, _cam);");
            controller = ReplaceOnce(controller, "Plane[] planes = GeometryUtility.CalculateFrustumPlanes(_cam);",
                "Plane[] planes = " + BridgeType + ".NativeFrustumPlanes(transform, _cam);");
            const string renderEnd = "            }\n        }\n\n        void Update()";
            controller = ReplaceOnce(controller, renderEnd,
                "            }\n            _cameraDepthTexture = depthTexture;\n        }\n\n        void Update()");
            controller = StampCompilationIdentity(controller, "public class GrassInstancerController : MonoBehaviour\n    {", "GrassInstancerController");
            Add(changes, sourceRoot + "/Scripts/GrassInstancerController.cs", inputs["Scripts/GrassInstancerController.cs"], Encode(controller));

            var ordered = changes.OrderBy(x => x.Path, StringComparer.Ordinal).ToArray();
            var data = new Manifest {
                SchemaVersion = Schema, SourceProfile = sourceProfile,
                SourceIdentity = string.Join("\n", fingerprints.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + ":" + x.Value)),
                Changes = ordered };
            data.DependencyHash = DependencyIdentity(data);
            return FromManifest(data);
        }

        public static GrassIndirectPlan FromManifest(Manifest manifest)
        {
            if (manifest == null || manifest.SchemaVersion != Schema || manifest.Changes == null)
                throw new InvalidOperationException("Unsupported Grass manifest.");
            if (string.IsNullOrEmpty(manifest.SourceProfile) || string.IsNullOrEmpty(manifest.SourceIdentity) ||
                manifest.Changes.Length == 0 ||
                manifest.Changes.Select(x => x.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != manifest.Changes.Length)
                throw new InvalidOperationException("Incomplete or ambiguous Grass manifest.");
            foreach (var item in manifest.Changes)
            {
                ValidateAssetPath(item.Path);
                // Unity JsonUtility materializes null string fields as empty strings. An absent original
                // is distinct from an existing zero-byte file (whose SHA-256 is present).
                if (!item.Existed && string.IsNullOrEmpty(item.OriginalBase64) && string.IsNullOrEmpty(item.OriginalSha256))
                {
                    item.OriginalBase64 = null;
                    item.OriginalSha256 = null;
                }
                if (item.Existed != (item.OriginalBase64 != null && item.OriginalSha256 != null))
                    throw new InvalidOperationException("Invalid Grass original ownership: " + item.Path);
                if (Hash(Convert.FromBase64String(item.GeneratedBase64)) != item.GeneratedSha256 ||
                    (item.Existed && Hash(Convert.FromBase64String(item.OriginalBase64)) != item.OriginalSha256))
                    throw new InvalidOperationException("Corrupt Grass manifest content: " + item.Path);
            }
            if (manifest.CreatedDirectories == null) throw new InvalidOperationException("Missing Grass directory ownership.");
            foreach (string directory in manifest.CreatedDirectories)
            {
                ValidateAssetPath(directory);
                if (!manifest.Changes.Any(x => !x.Existed && x.Path.StartsWith(directory + "/", StringComparison.Ordinal)))
                    throw new InvalidOperationException("Grass directory has no owned output: " + directory);
            }
            if (manifest.DependencyHash != DependencyIdentity(manifest))
                throw new InvalidOperationException("Grass manifest dependency identity changed.");
            return new GrassIndirectPlan { Data = manifest };
        }

        private static string DependencyIdentity(Manifest data) => Hash(Encode(
            Schema + "\n" + data.SourceProfile + "\n" + data.SourceIdentity + "\n" +
            string.Join("\n", data.Changes.OrderBy(x => x.Path, StringComparer.Ordinal).Select(x =>
                x.Path + ":" + x.Existed + ":" + x.OriginalSha256 + ":" + x.GeneratedSha256))));

        /// <summary>記録済みの導入資産を変更せず、生成後の内容と一致するか確認する。</summary>
        public void ValidateInstalledState(string projectRoot)
        {
            FromManifest(Data);
            if (!Data.Applied) throw new InvalidOperationException("Grass installation is not applied.");
            foreach (var item in Data.Changes)
                if (!Matches(Resolve(projectRoot, item.Path), item.GeneratedSha256, true))
                    throw new InvalidOperationException("Grass installed asset differs from the recorded content: " + item.Path);
        }

        /// <summary>元資産と削除対象が復元済みであることを、実ファイルから確認する。</summary>
        public void ValidateRestoredState(string projectRoot)
        {
            FromManifest(Data);
            if (Data.Applied) throw new InvalidOperationException("Grass installation is still applied.");
            var retained = new HashSet<string>(Data.RetainedDirectoryMetadata ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            foreach (string path in retained)
                if (!Data.CreatedDirectories.Any(directory => string.Equals(directory + ".meta", path, StringComparison.OrdinalIgnoreCase)) ||
                    !Data.Changes.Any(change => !change.Existed && string.Equals(change.Path, path, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("Grass retained metadata is not owned by the manifest: " + path);
            foreach (var item in Data.Changes)
            {
                string path = Resolve(projectRoot, item.Path);
                bool valid = retained.Contains(item.Path) ? Matches(path, item.GeneratedSha256, true) :
                    Matches(path, item.OriginalSha256, item.Existed);
                if (!valid) throw new InvalidOperationException("Grass restored asset differs from the recorded state: " + item.Path);
            }
        }

        /// <summary>資産を変更せず、Apply と同じ入力・出力衝突を確認する。</summary>
        public void ValidateApplicableState(string projectRoot) => ValidateApplyInputs(projectRoot);

        private HashSet<string> ValidateApplyInputs(string projectRoot)
        {
            FromManifest(Data);
            var created = new HashSet<string>(Data.CreatedDirectories, StringComparer.OrdinalIgnoreCase);
            foreach (var item in Data.Changes)
            {
                string path = Resolve(projectRoot, item.Path);
                if (!Data.Applied && !item.Existed && (File.Exists(path) || File.Exists(path + ".meta")))
                    throw new InvalidOperationException("Grass output is not owned by this installation: " + item.Path);
                if (!Matches(path, item.GeneratedSha256, true) && !Matches(path, item.OriginalSha256, item.Existed))
                    throw new InvalidOperationException("Grass input changed since planning: " + item.Path);
                for (string part = Path.GetDirectoryName(path); !Directory.Exists(part); part = Path.GetDirectoryName(part))
                {
                    string relative = part.Substring(Path.GetFullPath(projectRoot).TrimEnd(Path.DirectorySeparatorChar).Length + 1).Replace('\\', '/');
                    ValidateAssetPath(relative);
                    if (!Data.Applied && File.Exists(part + ".meta"))
                        throw new InvalidOperationException("Grass output directory metadata already exists: " + relative);
                    created.Add(relative);
                }
            }
            return created;
        }

        // Apply/revert validate the entire set before the first write. The caller holds its workspace lease.
        public void Apply(string projectRoot, Action<int> afterWrite = null, Action<Manifest> beforeWrite = null)
        {
            var created = ValidateApplyInputs(projectRoot);
            Data.CreatedDirectories = created.OrderBy(x => x, StringComparer.Ordinal).ToArray();
            // 原本と作成予定ディレクトリーを記録してから初めて asset を書く。
            // 呼出し側がこの callback で永続保存できなければ、何も変更しない。
            beforeWrite?.Invoke(Data);
            var written = new List<Change>();
            try
            {
                foreach (var item in Data.Changes)
                {
                    string path = Resolve(projectRoot, item.Path);
                    if (Matches(path, item.GeneratedSha256, true)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    WriteAtomically(path, Convert.FromBase64String(item.GeneratedBase64));
                    written.Add(item);
                    afterWrite?.Invoke(written.Count);
                }
                Data.Applied = true;
            }
            catch (Exception original)
            {
                var rollbackErrors = new List<Exception>();
                foreach (var item in written.AsEnumerable().Reverse())
                {
                    try { RestoreOne(projectRoot, item); }
                    catch (Exception failure) { rollbackErrors.Add(failure); }
                }
                if (rollbackErrors.Count != 0)
                    throw new AggregateException("Grass generation failed and rollback conflicted.", new[] { original }.Concat(rollbackErrors));
                CleanupDirectories(projectRoot);
                throw;
            }
        }

        // Call after synchronous Unity import, while the caller still owns the workspace/edit batch.
        // Unity creates metadata; this method records ownership instead of manufacturing GUIDs.
        public void CaptureCreatedMetadata(string projectRoot)
        {
            FromManifest(Data);
            if (!Data.Applied) throw new InvalidOperationException("Grass metadata can only be captured for an applied installation.");
            var changes = new List<Change>(Data.Changes);
            var paths = Data.Changes.Where(x => !x.Existed && !x.Path.EndsWith(".meta", StringComparison.Ordinal)).Select(x => x.Path)
                .Concat(Data.CreatedDirectories).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (string asset in paths)
            {
                string metadata = asset + ".meta";
                if (changes.Any(x => string.Equals(x.Path, metadata, StringComparison.OrdinalIgnoreCase))) continue;
                string fullPath = Resolve(projectRoot, metadata);
                if (File.Exists(fullPath)) Add(changes, metadata, null, File.ReadAllBytes(fullPath));
            }
            Data.Changes = changes.OrderBy(x => x.Path, StringComparer.Ordinal).ToArray();
            Data.DependencyHash = DependencyIdentity(Data);
        }

        // The Unity caller journals original bytes before editing references and saves this manifest afterwards.
        public void RecordSerializedAssetChange(string projectRoot, string assetPath, byte[] original)
        {
            FromManifest(Data);
            if (!Data.Applied || original == null || Data.Changes.Any(x => string.Equals(x.Path, assetPath, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Grass serialized asset is missing its original snapshot or already owned: " + assetPath);
            string path = Resolve(projectRoot, assetPath);
            byte[] current = File.ReadAllBytes(path);
            if (Hash(original) == Hash(current)) return;
            var changes = new List<Change>(Data.Changes);
            Add(changes, assetPath, original, current);
            Data.Changes = changes.OrderBy(x => x.Path, StringComparer.Ordinal).ToArray();
            Data.DependencyHash = DependencyIdentity(Data);
        }

        // Persist the exact original before Unity saves a modified reference. The caller owns the
        // journal location and workspace lease; an existing journal is never overwritten.
        public string BeginSerializedAssetChange(string projectRoot, string assetPath, string journalPath)
        {
            FromManifest(Data);
            if (!Data.Applied || Data.Changes.Any(x => string.Equals(x.Path, assetPath, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Grass serialized asset is already owned or installation is not applied: " + assetPath);
            byte[] original = File.ReadAllBytes(Resolve(projectRoot, assetPath));
            string transaction = Guid.NewGuid().ToString("N");
            using (var file = new FileStream(journalPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new BinaryWriter(file, Encoding.UTF8))
            {
                writer.Write("Omni.Grass.SerializedOriginal.v1");
                writer.Write(transaction);
                writer.Write(Path.GetFullPath(projectRoot));
                writer.Write(assetPath);
                writer.Write(Hash(original));
                writer.Write(original.Length);
                writer.Write(original);
                writer.Flush();
                file.Flush(true);
            }
            lock (LiveSerializedTransactions) LiveSerializedTransactions.Add(transaction);
            return transaction;
        }

        // Do not delete the durable snapshot until the caller has persisted the updated manifest.
        // A crash before this call leaves an ambiguous current file: recovery must not overwrite it.
        public void CompleteSerializedAssetChange(string projectRoot, string assetPath, string journalPath, string transaction, Action<Manifest> persistManifest)
        {
            if (persistManifest == null) throw new ArgumentNullException(nameof(persistManifest));
            lock (LiveSerializedTransactions)
                if (string.IsNullOrEmpty(transaction) || !LiveSerializedTransactions.Remove(transaction))
                    throw new InvalidOperationException("Grass serialized transaction cannot be resumed without its live token.");
            byte[] original;
            using (var file = new FileStream(journalPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var reader = new BinaryReader(file, Encoding.UTF8))
            {
                if (reader.ReadString() != "Omni.Grass.SerializedOriginal.v1" ||
                    reader.ReadString() != transaction ||
                    !string.Equals(reader.ReadString(), Path.GetFullPath(projectRoot), StringComparison.OrdinalIgnoreCase) ||
                    reader.ReadString() != assetPath)
                    throw new InvalidOperationException("Grass serialized journal belongs to another asset or project.");
                string hash = reader.ReadString();
                int length = reader.ReadInt32();
                if (length < 0 || length != file.Length - file.Position)
                    throw new InvalidOperationException("Grass serialized journal is incomplete.");
                original = reader.ReadBytes(length);
                if (Hash(original) != hash) throw new InvalidOperationException("Grass serialized journal is corrupt.");
            }
            RecordSerializedAssetChange(projectRoot, assetPath, original);
            persistManifest(Data);
            File.Delete(journalPath);
        }

        /// <summary>排他を保持した呼出し側が、中断 journal の安全な完了状態だけを解消する。</summary>
        public void RecoverSerializedAssetJournal(string projectRoot, string assetPath, string journalPath, Action verifyManifest)
        {
            ValidateSerializedAssetJournal(projectRoot, assetPath, journalPath, verifyManifest);
            File.Delete(journalPath);
        }

        /// <summary>中断 journal を変更せず、解消可能な状態だけを検証する。</summary>
        public void ValidateSerializedAssetJournal(string projectRoot, string assetPath, string journalPath, Action verifyManifest)
        {
            if (verifyManifest == null) throw new ArgumentNullException(nameof(verifyManifest));
            FromManifest(Data);
            if (!Data.Applied) throw new InvalidOperationException("Grass installation is not applied.");
            string asset = Resolve(projectRoot, assetPath);
            if ((File.GetAttributes(journalPath) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Grass serialized journal is unsafe.");
            string transaction, originalHash;
            using (var file = new FileStream(journalPath, FileMode.Open, FileAccess.Read, FileShare.None))
            using (var reader = new BinaryReader(file, Encoding.UTF8))
            {
                if (reader.ReadString() != "Omni.Grass.SerializedOriginal.v1")
                    throw new InvalidOperationException("Grass serialized journal format is invalid.");
                transaction = reader.ReadString();
                if (!Guid.TryParseExact(transaction, "N", out _) ||
                    !string.Equals(reader.ReadString(), Path.GetFullPath(projectRoot), StringComparison.OrdinalIgnoreCase) ||
                    reader.ReadString() != assetPath)
                    throw new InvalidOperationException("Grass serialized journal belongs to another asset or project.");
                originalHash = reader.ReadString();
                int length = reader.ReadInt32();
                if (length < 0 || length != file.Length - file.Position || Hash(reader.ReadBytes(length)) != originalHash)
                    throw new InvalidOperationException("Grass serialized journal is incomplete or corrupt.");
            }
            lock (LiveSerializedTransactions)
                if (LiveSerializedTransactions.Contains(transaction))
                    throw new InvalidOperationException("Grass serialized transaction is still active.");
            var recorded = Data.Changes.SingleOrDefault(change => string.Equals(change.Path, assetPath, StringComparison.OrdinalIgnoreCase));
            string currentHash = Hash(File.ReadAllBytes(asset));
            if (recorded == null ? currentHash != originalHash :
                !recorded.Existed || recorded.OriginalSha256 != originalHash || recorded.GeneratedSha256 != currentHash)
                throw new InvalidOperationException("Grass serialized journal has an ambiguous current asset; recovery refused.");
            // 元のまま、または永続 manifest に記録済みの状態だけ受理する。
            verifyManifest();
        }

        public void Restore(string projectRoot, Action<int> afterRestore = null)
        {
            FromManifest(Data);
            foreach (var item in Data.Changes)
            {
                string path = Resolve(projectRoot, item.Path);
                if (!Matches(path, item.GeneratedSha256, true) && !Matches(path, item.OriginalSha256, item.Existed))
                    throw new InvalidOperationException("Grass generated/source asset was edited; refusing overwrite: " + item.Path);
            }
            var retained = new HashSet<string>(Data.CreatedDirectories.Where(x => DirectoryHasUnownedContent(projectRoot, x))
                .Select(x => x + ".meta"), StringComparer.OrdinalIgnoreCase);
            var restored = new List<Change>();
            try
            {
                foreach (var item in Data.Changes.Reverse())
                {
                    if (retained.Contains(item.Path)) continue;
                    if (Matches(Resolve(projectRoot, item.Path), item.OriginalSha256, item.Existed)) continue;
                    RestoreOne(projectRoot, item);
                    restored.Add(item);
                    afterRestore?.Invoke(restored.Count);
                }
            }
            catch (Exception original)
            {
                var rollbackErrors = new List<Exception>();
                foreach (var item in restored.AsEnumerable().Reverse())
                {
                    try
                    {
                        string path = Resolve(projectRoot, item.Path);
                        if (!Matches(path, item.OriginalSha256, item.Existed))
                            throw new InvalidOperationException("Concurrent edit during Grass restore rollback: " + item.Path);
                        WriteAtomically(path, Convert.FromBase64String(item.GeneratedBase64));
                    }
                    catch (Exception failure) { rollbackErrors.Add(failure); }
                }
                if (rollbackErrors.Count != 0)
                    throw new AggregateException("Grass restoration failed and rollback conflicted.", new[] { original }.Concat(rollbackErrors));
                throw;
            }
            Data.Applied = false;
            Data.RetainedDirectoryMetadata = retained.OrderBy(x => x, StringComparer.Ordinal).ToArray();
            CleanupDirectories(projectRoot);
        }

        private bool DirectoryHasUnownedContent(string projectRoot, string directory)
        {
            string path = ResolveDirectory(projectRoot, directory);
            if (!Directory.Exists(path)) return false;
            string prefix = Path.GetFullPath(projectRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var owned = new HashSet<string>(Data.Changes.Select(x => x.Path), StringComparer.OrdinalIgnoreCase);
            var ownedDirectories = new HashSet<string>(Data.CreatedDirectories, StringComparer.OrdinalIgnoreCase);
            var pending = new Stack<string>(); pending.Push(path);
            while (pending.Count > 0)
            {
                foreach (string child in Directory.EnumerateFileSystemEntries(pending.Pop()))
                {
                    FileAttributes attributes = File.GetAttributes(child);
                    if ((attributes & FileAttributes.ReparsePoint) != 0) return true;
                    string relative = child.Substring(prefix.Length).Replace('\\', '/');
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        if (!ownedDirectories.Contains(relative)) return true;
                        pending.Push(child);
                    }
                    else if (!owned.Contains(relative)) return true;
                }
            }
            return false;
        }

        private void CleanupDirectories(string projectRoot)
        {
            foreach (string directory in Data.CreatedDirectories.OrderByDescending(x => x.Length))
            {
                string path = ResolveDirectory(projectRoot, directory);
                if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
            }
        }

        private static void RestoreOne(string root, Change item)
        {
            string path = Resolve(root, item.Path);
            if (Matches(path, item.OriginalSha256, item.Existed)) return;
            if (!Matches(path, item.GeneratedSha256, true)) throw new InvalidOperationException("Concurrent Grass edit: " + item.Path);
            if (item.Existed) WriteAtomically(path, Convert.FromBase64String(item.OriginalBase64));
            else File.Delete(path);
        }

        private static void WriteAtomically(string path, byte[] bytes)
        {
            string staging = path + ".omni-" + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(staging, bytes);
                if (File.Exists(path)) File.Replace(staging, path, null);
                else File.Move(staging, path);
            }
            finally { if (File.Exists(staging)) File.Delete(staging); }
        }

        private static void Add(List<Change> list, string path, byte[] original, byte[] generated)
        {
            ValidateAssetPath(path);
            if (list.Any(x => x.Path == path)) throw new InvalidOperationException("Duplicate Grass output path: " + path);
            list.Add(new Change { Path = path, Existed = original != null,
                OriginalBase64 = original == null ? null : Convert.ToBase64String(original),
                GeneratedBase64 = Convert.ToBase64String(generated),
                OriginalSha256 = original == null ? null : Hash(original), GeneratedSha256 = Hash(generated) });
        }

        public static string Hash(byte[] bytes)
        {
            using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        internal static string CompilationFingerprint(string name, string unstampedSource) =>
            Hash(Encode("omni-grass-compiled-source-v1\n" + name + "\n" + unstampedSource));

        private static string StampCompilationIdentity(string source, string classOpening, string name)
        {
            source = source.Replace("\r\n", "\n");
            if (source.Contains(CompilationField)) throw new InvalidOperationException("Grass compilation marker already exists.");
            string marker = "\n        internal const string " + CompilationField + " = \"" + CompilationFingerprint(name, source) + "\";";
            return ReplaceOnce(source, classOpening, classOpening + marker);
        }

        private static bool Matches(string path, string expected, bool exists) =>
            exists ? File.Exists(path) && Hash(File.ReadAllBytes(path)) == expected : !File.Exists(path);
        private static string Decode(byte[] bytes) => Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').Replace("\r\n", "\n");
        private static byte[] Encode(string text) => new UTF8Encoding(false).GetBytes(text.Replace("\r\n", "\n"));
        private static string ReplaceOnce(string text, string source, string target)
        {
            int index = text.IndexOf(source, StringComparison.Ordinal);
            if (index < 0 || text.IndexOf(source, index + source.Length, StringComparison.Ordinal) >= 0)
                throw new InvalidOperationException("Verified Grass source hook is absent or ambiguous: " + source);
            return text.Substring(0, index) + target + text.Substring(index + source.Length);
        }

        private static void ValidateAssetPath(string path)
        {
            if (!path.StartsWith("Assets/", StringComparison.Ordinal) || path.Contains('\\') || path.Contains(':') ||
                path.Split('/').Any(x => x == ".." || x == "." || x.Length == 0))
                throw new InvalidOperationException("Unsafe Grass asset path: " + path);
        }

        private static string Resolve(string projectRoot, string assetPath)
        {
            ValidateAssetPath(assetPath);
            string root = Path.GetFullPath(projectRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string path = Path.GetFullPath(Path.Combine(root, assetPath));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Grass path escaped project.");
            if (Directory.Exists(path)) throw new InvalidOperationException("Grass asset path is a directory: " + assetPath);
            // Do not follow a junction/symlink when replacing or deleting assets in a project copy.
            for (string part = Path.GetDirectoryName(path); part != null && part.Length >= root.Length - 1; part = Path.GetDirectoryName(part))
                if (Directory.Exists(part) && (File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Grass output path crosses a reparse point: " + part);
            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Grass asset is a reparse point: " + assetPath);
            return path;
        }

        private static string ResolveDirectory(string projectRoot, string directory)
        {
            // Resolve a fictitious child so the same junction/containment validation covers the directory itself.
            return Path.GetDirectoryName(Resolve(projectRoot, directory + "/.omni-directory-check"));
        }
    }
}
