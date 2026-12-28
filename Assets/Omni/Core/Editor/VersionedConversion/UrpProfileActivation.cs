using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEditor.Compilation;
using UnityEngine;
using UnityEngine.Assemblies;
using UnityEngine.SceneManagement;
using Assembly = System.Reflection.Assembly;
using Debug = UnityEngine.Debug;

namespace Omni.VersionedConversion
{
    [InitializeOnLoad]
    internal static class UrpProfileActivation
    {
        private const string BrgRoot = "Assets/Radial/BRG/";
        private const string SessionKey = "Omni.UrpProfileActivation.Compilation";
        private const string CompiledDomainKey = SessionKey + ".Domain";
        private const string Writing = "writing";
        private const string Compiling = "compiling";
        private const string Reload = "reload";
        private const string Failed = "failed";
        private const string RecoveryFailed = "recovery-failed";
        private const string OfflineRestored = "offline-restored";
        private static readonly string DomainId = Guid.NewGuid().ToString("N");
        private static bool compilerError;
        private static bool observedCompilation;

        static UrpProfileActivation()
        {
            CompilationPipeline.compilationStarted += OnCompilationStarted;
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyCompiled;
            CompilationPipeline.compilationFinished += OnCompilationFinished;
            EditorApplication.delayCall += Resume;
        }

        private static UrpProfileDeployment Open() => new UrpProfileDeployment(Directory.GetParent(Application.dataPath).FullName);

        private static string cachedConverterMvid;
        private static IVersionedShaderConverter cachedConverter;

        internal static UrpProfileDeployment.State ReadStatus() => Open().ReadState();

        internal static IVersionedShaderConverter ReadActiveConverter()
        {
            var deployment = Open();
            var state = deployment.ReadState();
            if (!string.IsNullOrEmpty(state.pendingJournal))
                throw new InvalidOperationException("The URP profile transition must finish before converting Shaders.");
            if (string.IsNullOrEmpty(state.ConverterProfile) || state.ConverterProfile != state.activeProfile) return null;
            if (cachedConverter != null && cachedConverterMvid == state.activeAssemblyMvid) return cachedConverter;

            var type = FindActiveConverterType();
            string mvid = type.Assembly.ManifestModule.ModuleVersionId.ToString("N");
            if (mvid != state.activeAssemblyMvid)
            {
                string profileId = state.activeProfile;
                string recordedMvid = state.activeAssemblyMvid;
                using (deployment.AcquireLock())
                {
                    state = deployment.ReadState();
                    if (!string.IsNullOrEmpty(state.pendingJournal) || state.activeProfile != profileId ||
                        state.activeAssemblyMvid != recordedMvid)
                        throw new InvalidOperationException("The URP profile changed while checking the Converter.");
                    var compiled = CompilationPipeline.GetAssemblies(AssembliesType.Editor)
                        .SingleOrDefault(assembly => assembly.name == UrpProfileDeployment.ConverterAssembly);
                    if (compiled == null)
                        throw new InvalidDataException("Unity did not report a compilation for the active Converter.");
                    deployment.VerifyConverterInputs(state, compiled.sourceFiles);
                    state.activeAssemblyMvid = mvid;
                    deployment.SaveState(state);
                }
            }
            cachedConverter = (IVersionedShaderConverter)Activator.CreateInstance(type);
            cachedConverterMvid = mvid;
            return cachedConverter;
        }

        /// <summary>有効版が持つファイルかを返します。</summary>
        internal static bool IsOwnedFile(string assetPath)
        {
            var state = ReadStatus();
            return !string.IsNullOrEmpty(state.activeProfile) &&
                Array.Exists(state.activeFiles, file => string.Equals(file.path, assetPath, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>有効版が所有するShaderは、生成器が上書きせず現在の資産を照合します。</summary>
        internal static bool TryUseOwnedShader(string path, out string output, out string reason)
        {
            output = null;
            reason = null;
            var state = ReadStatus();
            if (!string.IsNullOrEmpty(state.pendingJournal))
            {
                reason = "The URP profile transition is pending.";
                return true;
            }
            if (string.IsNullOrEmpty(state.activeProfile)) return false;
            var record = Array.Find(state.activeFiles, file => file.path == path);
            if (record == null) return false;
            string root = Directory.GetParent(Application.dataPath).FullName;
            string absolute = UrpProfileDeployment.SafePath(root, path);
            bool matches = File.Exists(absolute) && UrpProfileManifestResolver.HashesMatch(
                record.hash, UrpProfileManifestResolver.FileHash(File.ReadAllBytes(absolute)));
            if (matches && AssetDatabase.LoadAllAssetsAtPath(path).OfType<Shader>().Any(shader => !ShaderUtil.ShaderHasError(shader)))
                output = path;
            else
                reason = "The active profile Shader is missing, changed, or invalid: " + path;
            return true;
        }

        internal static string Activate(string profileId, ResolvedUrpProfileFiles converter, ResolvedUrpProfileFiles shaders,
            Action stageAdditionalScripts = null)
        {
            RequireIdleEditor();
            var deployment = Open();
            using (deployment.AcquireLock())
            {
                var state = deployment.ReadState();
                var expectedIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var identities = new List<UrpProfileDeployment.ShaderIdentity>();
                var journal = deployment.Prepare(state, profileId, converter, shaders, (path, before, after) =>
                {
                    if (path.EndsWith(".meta", StringComparison.Ordinal) && after != null)
                        VerifyProposedGuid(path, before, after, expectedIds);
                    else if (IsShader(path) && before != null && after != null)
                        CaptureShaderIdentities(path, identities);
                }, identities);
                if (journal != null) Start(deployment, state, journal, false, false, stageAdditionalScripts: stageAdditionalScripts);
                return journal?.id;
            }
        }

        internal static void RestorePrevious()
        {
            RequireIdleEditor();
            var deployment = Open();
            using (deployment.AcquireLock())
            {
                var state = deployment.ReadState();
                if (state.phase == RecoveryFailed)
                {
                    Start(deployment, state, deployment.LoadJournal(state.pendingJournal), true, state.manual);
                    return;
                }
                if (!string.IsNullOrEmpty(state.pendingJournal))
                    throw new InvalidOperationException("A profile transition is already pending.");
                if (string.IsNullOrEmpty(state.previousJournal))
                    throw new InvalidOperationException("No previous profile is available.");
                var journal = deployment.LoadJournal(state.previousJournal);
                // Legacyでも既存のMaterialが参照するRadial資産は同じパスとGUIDで使い続けます。
                if (string.IsNullOrEmpty(journal.previousProfile))
                    deployment.PreserveLegacyShaderAdditions(journal, CaptureShaderIdentities);
                Start(deployment, state, journal, true, true);
            }
        }

        private static void Start(UrpProfileDeployment deployment, UrpProfileDeployment.State state,
            UrpProfileDeployment.Journal journal, bool reverting, bool manual, bool codeAlreadyRestored = false,
            Action stageAdditionalScripts = null)
        {
            // 終わらなかった入れ替えを戻す時は、始める前の状態へ戻るだけなので、新しく切れる参照はありません。
            // 前から切れていた参照が途中の Shader とつながっていても、ここで止めると途中の状態が残ります。
            if (!reverting || manual) ValidateShaderRemovals(deployment, journal, forward: !reverting);
            state.pendingJournal = journal.id;
            state.reverting = reverting;
            state.manual = manual;
            state.phase = Writing;
            deployment.SaveState(state);
            bool changedCode = stageAdditionalScripts != null || (!codeAlreadyRestored && journal.changes.Any(change =>
                change.Modified && UrpProfileDeployment.IsConverterFile(change.path) &&
                !change.path.EndsWith(".meta", StringComparison.Ordinal)));
            try
            {
                EditorApplication.LockReloadAssemblies();
                AssetDatabase.DisallowAutoRefresh();
                try
                {
                    stageAdditionalScripts?.Invoke();
                    deployment.WriteFiles(journal, forward: !reverting);
                    if (changedCode)
                    {
                        state.phase = Compiling;
                        deployment.SaveState(state);
                        SessionState.SetString(SessionKey, journal.id);
                    }
                    if (stageAdditionalScripts != null)
                        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                    else
                    {
                        ImportChanges(deployment, journal, forward: !reverting, codeAlreadyRestored);
                        if (changedCode) CompilationPipeline.RequestScriptCompilation();
                    }
                }
                finally
                {
                    AssetDatabase.AllowAutoRefresh();
                    EditorApplication.UnlockReloadAssemblies();
                }
                if (!changedCode)
                    Finish(deployment, state, journal);
            }
            catch
            {
                RecordFailure(deployment, state);
                throw;
            }
        }

        private static void ImportChanges(UrpProfileDeployment deployment, UrpProfileDeployment.Journal journal,
            bool forward, bool codeAlreadyRestored)
        {
            var changes = journal.changes.Where(c => c.Modified &&
                (!codeAlreadyRestored || !c.path.StartsWith(UrpProfileDeployment.ConverterRoot, StringComparison.Ordinal))).ToArray();
            // Unityの外で行った削除とGUIDの変更を反映するAPIはRefreshです。版切替でどちらかがある場合だけ使用します。
            if (deployment.ShadersWithChangedGuid(journal).Count > 0 || changes.Any(c => !c.path.EndsWith(".meta", StringComparison.Ordinal) &&
                string.IsNullOrEmpty(forward ? c.after : c.before)))
            {
                AssetDatabase.Refresh();
                return;
            }

            AssetDatabase.StartAssetEditing();
            try
            {
                // asmdefより先に個別の.csを取り込まないように、まとめて登録します。
                foreach (string asset in changes.Select(c => UrpProfileDeployment.AssetPath(c.path)).Distinct(StringComparer.Ordinal))
                    AssetDatabase.ImportAsset(asset, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            }
            finally { AssetDatabase.StopAssetEditing(); }
        }

        private static void OnCompilationStarted(object context)
        {
            compilerError = false;
            observedCompilation = true;
        }

        private static void OnAssemblyCompiled(string assemblyPath, CompilerMessage[] messages)
        {
            compilerError |= messages.Any(message => message.type == CompilerMessageType.Error);
        }

        private static void OnCompilationFinished(object context)
        {
            if (!observedCompilation || string.IsNullOrEmpty(SessionState.GetString(SessionKey, ""))) return;
            observedCompilation = false;
            try
            {
                var deployment = Open();
                using (deployment.AcquireLock())
                {
                    var state = deployment.ReadState();
                    if (state.phase != Compiling || SessionState.GetString(SessionKey, "") != state.pendingJournal) return;
                    var journal = deployment.LoadJournal(state.pendingJournal);
                    bool expectActiveAssembly = !string.IsNullOrEmpty(JournalConverterProfile(journal, !state.reverting));
                    bool hasActiveAssembly = CompilationPipeline.GetAssemblies(AssembliesType.Editor)
                        .Any(assembly => assembly.name == UrpProfileDeployment.ConverterAssembly);
                    if (compilerError || expectActiveAssembly != hasActiveAssembly)
                    {
                        RecordFailure(deployment, state);
                        return;
                    }
                    // 更新されたアセンブリがロードされる新しいDomainでのみ確定します。
                    state.phase = Reload;
                    deployment.SaveState(state);
                    SessionState.SetString(CompiledDomainKey, DomainId);
                    // A失敗→Aに復旧した場合、Unityはコンパイル結果をキャッシュから使い、
                    // 既にロードされている旧Domainをそのまま使うことがあります。
                    if (state.reverting && LoadedAssemblyMvid() == (journal.previousAssemblyMvid ?? ""))
                        EditorApplication.delayCall += Resume;
                }
            }
            catch (Exception error) { Debug.LogError("[Omni] URP profile compiler check: " + error.Message); }
        }

        private static void Resume()
        {
            try
            {
                var deployment = Open();
                var state = deployment.ReadState();
                if (string.IsNullOrEmpty(state.pendingJournal) || state.phase == RecoveryFailed) return;
                if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                {
                    EditorApplication.delayCall += Resume;
                    return;
                }
                using (deployment.AcquireLock())
                {
                    state = deployment.ReadState();
                    if (string.IsNullOrEmpty(state.pendingJournal) || state.phase == RecoveryFailed) return;
                    var journal = deployment.LoadJournal(state.pendingJournal);
                    if (state.phase == Reload && SessionState.GetString(SessionKey, "") == journal.id)
                    {
                        if (SessionState.GetString(CompiledDomainKey, "") == DomainId &&
                            (!state.reverting || LoadedAssemblyMvid() != (journal.previousAssemblyMvid ?? "")))
                            return;
                        try { Finish(deployment, state, journal); }
                        catch (Exception error)
                        {
                            RecordFailure(deployment, state);
                            Debug.LogError("[Omni] URP profile validation: " + error.Message);
                        }
                    }
                    else
                    {
                        try
                        {
                            Start(deployment, state, journal, true, state.manual, codeAlreadyRestored: state.phase == OfflineRestored);
                        }
                        catch (Exception error)
                        {
                            state.phase = RecoveryFailed;
                            deployment.SaveState(state);
                            Debug.LogError("[Omni] URP profile recovery retained its journal: " + error.Message);
                        }
                    }
                }
            }
            catch (Exception error) { Debug.LogError("[Omni] URP profile recovery: " + error.Message); }
        }

        private static void RecordFailure(UrpProfileDeployment deployment, UrpProfileDeployment.State state)
        {
            SessionState.EraseString(SessionKey);
            state.phase = state.reverting ? RecoveryFailed : Failed;
            deployment.SaveState(state);
            if (!state.reverting) EditorApplication.delayCall += Resume;
            else Debug.LogError("[Omni] Restoring the previous URP profile failed. The recovery journal was retained.");
        }

        private static void Finish(UrpProfileDeployment deployment, UrpProfileDeployment.State state,
            UrpProfileDeployment.Journal journal)
        {
            bool forward = !state.reverting;
            deployment.VerifyFiles(journal, forward);
            string next = forward ? journal.nextProfile : journal.previousProfile;
            string converterProfile = JournalConverterProfile(journal, forward);
            string loaded = ValidateLoadedConverter(expectAssembly: !string.IsNullOrEmpty(converterProfile));
            if (forward || state.manual || !string.IsNullOrEmpty(next))
                ValidateImportedShaders(deployment, journal, forward);
            state.activeProfile = next;
            state.activeConverterProfile = converterProfile;
            state.activeAssemblyMvid = loaded;
            state.activeFiles = forward ? journal.nextFiles : journal.previousFiles;
            if (forward) state.previousJournal = journal.id;
            else if (state.manual) state.previousJournal = null;
            state.pendingJournal = null;
            state.phase = null;
            state.reverting = false;
            state.manual = false;
            deployment.SaveState(state);
            SessionState.EraseString(SessionKey);
        }

        private static string JournalConverterProfile(UrpProfileDeployment.Journal journal, bool forward) =>
            forward
                ? UrpProfileDeployment.ConverterProfileFor(journal.nextConverterProfile, journal.nextProfile, journal.nextFiles)
                : UrpProfileDeployment.ConverterProfileFor(journal.previousConverterProfile, journal.previousProfile, journal.previousFiles);

        private static Assembly FindLoadedConverterAssembly() => CurrentAssemblies.GetLoadedAssemblies()
            .SingleOrDefault(assembly => assembly.GetName().Name == UrpProfileDeployment.ConverterAssembly);

        private static string LoadedAssemblyMvid() => FindLoadedConverterAssembly()
            ?.ManifestModule.ModuleVersionId.ToString("N") ?? "";

        private static string ValidateLoadedConverter(bool expectAssembly)
        {
            if (!expectAssembly && string.IsNullOrEmpty(LoadedAssemblyMvid())) return "";
            if (expectAssembly) return FindActiveConverterType().Assembly.ManifestModule.ModuleVersionId.ToString("N");
            throw new InvalidDataException("An active Converter assembly remains loaded.");
        }

        private static Type FindActiveConverterType()
        {
            var assembly = FindLoadedConverterAssembly() ??
                throw new InvalidDataException("The active Converter assembly is not loaded.");
            var types = assembly.GetTypes().Where(type =>
                typeof(IVersionedShaderConverter).IsAssignableFrom(type) && type.IsClass && type.IsVisible && !type.IsAbstract &&
                type.GetConstructor(Type.EmptyTypes) != null).ToArray();
            if (types.Length == 1) return types[0];
            throw new InvalidDataException($"The active Converter exposes {types.Length} compatible entry points. Expected one.");
        }

        private static bool IsShader(string path) => UrpProfileDeployment.IsShader(path);

        private static void ValidateImportedShaders(UrpProfileDeployment deployment, UrpProfileDeployment.Journal journal,
            bool forward)
        {
            var renumbered = deployment.ShadersWithChangedGuid(journal);
            foreach (var entry in journal.changes)
            {
                if (!IsShader(entry.path) || string.IsNullOrEmpty(forward ? entry.after : entry.before)) continue;
                var shaders = AssetDatabase.LoadAllAssetsAtPath(entry.path).OfType<Shader>().ToArray();
                var importLog = AssetImporter.GetImportLog(entry.path);
                if (shaders.Length == 0 || shaders.Any(ShaderUtil.ShaderHasError) ||
                    (importLog != null && importLog.logEntries.Any(log => (log.flags & ImportLogFlags.Error) != 0)))
                    throw new InvalidDataException("Profile Shader failed to import or compile: " + entry.path);
                foreach (var old in journal.shaderIdentities ?? Array.Empty<UrpProfileDeployment.ShaderIdentity>())
                {
                    if (old.path == entry.path && !shaders.Any(shader => shader.name == old.name &&
                        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(shader, out string guid, out long localId) &&
                        (guid == old.guid || renumbered.Contains(entry.path)) && localId == old.localId))
                        throw new InvalidDataException("Shader GUID or local file ID changed: " + entry.path);
                }
            }
        }

        private static void CaptureShaderIdentities(string path, List<UrpProfileDeployment.ShaderIdentity> result)
        {
            foreach (Shader shader in AssetDatabase.LoadAllAssetsAtPath(path).OfType<Shader>())
                if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(shader, out string guid, out long localId))
                    result.Add(new UrpProfileDeployment.ShaderIdentity { path = path, name = shader.name, guid = guid, localId = localId });
        }

        private static void VerifyProposedGuid(string path, byte[] before, byte[] after, Dictionary<string, string> guids)
        {
            string next = ReadGuid(after);
            string asset = UrpProfileDeployment.AssetPath(path);
            if (guids.ContainsKey(next) ||
                (before != null && UrpProfileDeployment.IsConverterFile(path) && ReadGuid(before) != next))
                throw new InvalidDataException("Deployment would reuse or replace a GUID: " + path);
            string imported = AssetDatabase.GUIDToAssetPath(next);
            if (!string.IsNullOrEmpty(imported) && imported != asset)
                throw new InvalidDataException("The proposed GUID belongs to " + imported + ".");
            guids.Add(next, asset);
        }

        private static string ReadGuid(byte[] meta) => UrpProfileDeployment.FindGuid(meta) ??
            throw new InvalidDataException("Missing GUID in deployment metadata.");

        private static void ValidateShaderRemovals(UrpProfileDeployment deployment, UrpProfileDeployment.Journal journal,
            bool forward)
        {
            var removed = new HashSet<string>(journal.changes.Where(c => c.Modified && IsShader(c.path) &&
                string.IsNullOrEmpty(forward ? c.after : c.before)).Select(c => c.path), StringComparer.Ordinal);
            var renumbered = deployment.ShadersWithChangedGuid(journal);
            if (removed.Count == 0 && renumbered.Count == 0) return;
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty)
                    throw new InvalidOperationException("Cannot check profile Shader removals while a loaded Scene has unsaved edits.");
            foreach (Material material in Resources.FindObjectsOfTypeAll<Material>())
            {
                string shader = ShaderFileUsedBy(material);
                if (shader == null) continue;
                if (removed.Contains(shader))
                    throw new InvalidOperationException("A Shader to remove is referenced by a loaded Material: " + material.name + ".");
                if (renumbered.Contains(shader)) throw new RenumberedShaderInUseException(material.name);
            }
            foreach (string path in AssetDatabase.GetAllAssetPaths())
            {
                if ((!path.StartsWith("Assets/", StringComparison.Ordinal) && !path.StartsWith("Packages/", StringComparison.Ordinal)) ||
                    removed.Contains(path) || AssetDatabase.IsValidFolder(path))
                    continue;
                string[] dependencies = AssetDatabase.GetDependencies(path, false);
                if (dependencies.Any(removed.Contains))
                    throw new InvalidOperationException("A Shader to remove is referenced by " + path + ".");
                // BRG 用の生成物は、Shader の GUID ごとに作り直すので、前の GUID への参照が残っていてもかまいません。
                if (!renumbered.Contains(path) && !path.StartsWith(BrgRoot, StringComparison.Ordinal) &&
                    dependencies.Any(renumbered.Contains))
                    throw new RenumberedShaderInUseException(path);
            }
        }

        /// <summary>
        /// Material が使う Shader のファイルです。Shader Graph のファイルは、自分の Shader を使う Material を中に持ちます。
        /// それはファイルと一緒に入れ替わるので、null を返します。
        /// </summary>
        internal static string ShaderFileUsedBy(Material material)
        {
            string shader = material.shader != null ? AssetDatabase.GetAssetPath(material.shader) : null;
            return string.IsNullOrEmpty(shader) || AssetDatabase.GetAssetPath(material) == shader ? null : shader;
        }

        private static void RequireIdleEditor()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Close Play Mode and wait for Unity to finish updating before changing the URP profile.");
        }
    }
}
