using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    /// <summary>保存済み操作と呼出し元の対象が一致する場合だけ Grass 製品 workflow へ渡す。</summary>
    internal sealed class GrassProductWorkflowBridge
    {
        private readonly GrassSwitchDriver driver;
        private readonly GrassSwitchIntent expected;
        private RegistrationLease registration;

        private sealed class RegistrationLease : IDisposable
        {
            private IDisposable inner;
            internal RegistrationLease(IDisposable inner) { this.inner = inner; }
            internal bool Active => inner != null;
            public void Dispose()
            {
                if (inner == null) return;
                inner.Dispose();
                inner = null;
            }
        }

        internal GrassProductWorkflowBridge(string intentPath, GrassSwitchIntent expected)
        {
            driver = new GrassSwitchDriver(intentPath);
            this.expected = expected ?? throw new ArgumentNullException(nameof(expected));
        }

        private GrassSwitchIntent RequireContext()
        {
            var actual = driver.Read();
            if (actual.OperationId != expected.OperationId || actual.TargetScope != expected.TargetScope ||
                actual.SceneSnapshot != expected.SceneSnapshot ||
                !string.Equals(actual.ProjectRoot, expected.ProjectRoot, StringComparison.OrdinalIgnoreCase) ||
                actual.SourceRoot != expected.SourceRoot || actual.OutputRoot != expected.OutputRoot ||
                !string.Equals(actual.ManifestPath, expected.ManifestPath, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(actual.LogPath, expected.LogPath, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(actual.CheckpointPath, expected.CheckpointPath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Grass operation context changed; resume refused.");
            if (actual.TargetScope == GrassSwitchIntent.Scope.LoadedScenes)
                GrassSceneScopeSnapshot.RequireUnchanged(actual.SceneSnapshot);
            return actual;
        }

        internal GrassSwitchIntent.Phase CurrentPhase => RequireContext().Current;

        /// <summary>製品同梱 profile を使う既存入口に、生成を一度だけ要求する。</summary>
        internal void Begin(bool deferRefresh = false)
        {
            var context = RequireContext();
            if (context.Current != GrassSwitchIntent.Phase.Prepared)
                throw new InvalidOperationException("Grass generation is not in the prepared state.");
            // 失敗が確実な検証は要求の永続化より前に行う。生成中断後の再実行は許可しない。
            if (context.TargetScope == GrassSwitchIntent.Scope.LoadedScenes)
                GrassUnitySceneWorkflow.PreflightSceneFromProduct(context.ProjectRoot, context.SourceRoot,
                    context.OutputRoot, context.ManifestPath, context.LogPath, context.CheckpointPath);
            else
                GrassUnitySceneWorkflow.PreflightProjectFromProduct(context.ProjectRoot, context.SourceRoot,
                    context.OutputRoot, context.ManifestPath, context.LogPath, context.CheckpointPath);
            RequireContext();
            driver.RequestImport(() => {
                if (context.TargetScope == GrassSwitchIntent.Scope.LoadedScenes)
                    GrassUnitySceneWorkflow.BeginSceneFromProduct(context.ProjectRoot, context.SourceRoot,
                        context.OutputRoot, context.ManifestPath, context.LogPath, context.CheckpointPath, deferRefresh);
                else
                    GrassUnitySceneWorkflow.BeginProjectFromProduct(context.ProjectRoot, context.SourceRoot,
                        context.OutputRoot, context.ManifestPath, context.LogPath, context.CheckpointPath, deferRefresh);
            });
        }

        /// <summary>checkpoint と生成物・実際にロードされた型を照合して import を確認する。</summary>
        internal void ConfirmImported()
        {
            var context = RequireContext();
            driver.ConfirmImport(() => {
                GrassUnityCompilationCheckpoint.RequireSuccess(context.LogPath, context.ManifestPath, context.CheckpointPath);
                var plan = GrassUnityManifestStore.Load(context.ManifestPath);
                plan.ValidateInstalledState(context.ProjectRoot);
                GrassCompiledSourceEvidence.Require(plan);
                return true;
            });
        }

        /// <summary>既存の参照 journal 処理と検証済み登録を開始し、登録所有権を返す。</summary>
        internal IDisposable Register(Func<string, string> journalPathForAsset)
        {
            if (journalPathForAsset == null) throw new ArgumentNullException(nameof(journalPathForAsset));
            var context = RequireContext();
            var lease = new RegistrationLease(driver.RequestApplyRegistration(() => Resume(context, journalPathForAsset)));
            registration = lease;
            return lease;
        }

        /// <summary>domain reload で失われた登録を、完了済みの操作だけ検証して作り直す。</summary>
        internal IDisposable RebindAfterReload(Func<string, string> journalPathForAsset)
        {
            if (journalPathForAsset == null) throw new ArgumentNullException(nameof(journalPathForAsset));
            var context = RequireContext();
            if (context.Current != GrassSwitchIntent.Phase.Registered && context.Current != GrassSwitchIntent.Phase.Applied)
                throw new InvalidOperationException("Grass operation is not in a confirmed registration state.");
            if ((registration != null && registration.Active) || GrassProviderRegistration.HasActiveRoot(context.SourceRoot))
                throw new InvalidOperationException("Grass registration is already active.");
            var restored = Resume(context, journalPathForAsset);
            if (restored == null) throw new InvalidOperationException("Grass registration is unavailable.");
            registration = new RegistrationLease(restored);
            return registration;
        }

        /// <summary>中断した登録は同じ対象・非登録状態を確認し、既存の journal 検証を経て再確立する。</summary>
        internal IDisposable RecoverInterruptedRegistration(Func<string, string> journalPathForAsset)
        {
            if (journalPathForAsset == null) throw new ArgumentNullException(nameof(journalPathForAsset));
            var context = RequireContext();
            if (context.Current != GrassSwitchIntent.Phase.RegistrationRequested)
                throw new InvalidOperationException("Grass registration is not awaiting recovery.");
            if ((registration != null && registration.Active) || GrassProviderRegistration.HasActiveRoot(context.SourceRoot))
                throw new InvalidOperationException("Grass registration is already active.");
            var recovered = driver.RecoverPendingRegistration(() => Resume(context, journalPathForAsset));
            registration = new RegistrationLease(recovered);
            return registration;
        }

        /// <summary>所有する登録が生きている間だけ Project Material とロード済みカメラを切り替える。</summary>
        internal RadialRenderingSwitch.RadialRenderingSwitchResult ApplyProjectMaterials(IEnumerable<Material> materials,
            bool reapply = false)
        {
            var context = RequireContext();
            RequireProject(context);
            RequireActiveRegistration(context);
            var completeScope = RequireCompleteProjectScope(materials);
            RequireGrassMaterialCoverage(context, completeScope);
            RadialRenderingSwitch.RadialRenderingSwitchResult result = default;
            Apply(reapply, () => {
                result = RadialRenderingSwitch.TrySwitchProjectMaterialsWithoutGrass(
                    RadialRenderingSwitch.RenderingMode.Logarithmic, completeScope);
                if (!result.IsCompleted)
                    throw new InvalidOperationException("Grass Material switch failed: " + result.Reason);
                SwitchProjectCameras(RadialRenderingSwitch.RenderingMode.Logarithmic);
            });
            return result;
        }

        /// <summary>登録済み Grass を含むロード済み Scene を既存経路で切り替える。</summary>
        internal RadialRenderingSwitch.RadialRenderingSwitchResult ApplyScene(bool reapply = false)
        {
            var context = RequireContext();
            if (context.TargetScope != GrassSwitchIntent.Scope.LoadedScenes)
                throw new InvalidOperationException("Scene operation requires Scene scope.");
            RequireActiveRegistration(context);
            var plan = GrassUnityManifestStore.Load(context.ManifestPath);
            var dataRoot = GrassUnitySceneWorkflow.ResolveProductDataRoot();
            var fingerprints = GrassSourceProfileCatalog.Load(Path.Combine(dataRoot, "source-profiles.json"), plan.Data.SourceProfile);
            var binding = new GrassSceneSourceBinding(context.SourceRoot, plan.Data.SourceProfile, fingerprints, plan.Data);
            var bindings = binding.CreateMaterialSource().EnumerateBindings();
            var materials = Omni.Converter.OmniMaterialShaderSwitchService.CollectLoadedSceneMaterials();
            if (bindings == null || bindings.Count == 0 || materials == null)
                throw new InvalidOperationException("Verified Grass Scene materials are unavailable.");
            foreach (var item in bindings)
                if (item == null || item.Material == null || !materials.Contains(item.Material))
                    throw new InvalidOperationException("A verified Grass Material is outside the Scene switch scope.");
            RequireContext();
            RadialRenderingSwitch.RadialRenderingSwitchResult result = default;
            Apply(reapply, () => {
                result = RadialRenderingSwitch.TrySwitchWithoutGrass(
                    RadialRenderingSwitch.RenderingMode.Logarithmic, bakeAfterSwitch: false);
                if (!result.IsCompleted)
                    throw new InvalidOperationException("Grass Scene switch failed: " + result.Reason);
            });
            return result;
        }

        private void Apply(bool reapply, Action apply)
        {
            var context = RequireContext();
            if (!reapply)
            {
                driver.RequestApply(() => registration != null && registration.Active &&
                    GrassProviderRegistration.HasActiveRoot(context.SourceRoot), apply);
                return;
            }

            // 生成済み資産の所有権を保持する。再変換に失敗しても標準復元を実行できる。
            if (context.Current != GrassSwitchIntent.Phase.Applied)
                throw new InvalidOperationException("Grass conversion must already be applied before it can be repeated.");
            RequireActiveRegistration(context);
            apply();
        }

        /// <summary>対象 Scene の材質を標準へ戻し、登録解除後に生成物を復元する。</summary>
        internal void RestoreScene(Func<string, string> journalPathForAsset, Func<bool> externalReferencesClear)
        {
            if (journalPathForAsset == null) throw new ArgumentNullException(nameof(journalPathForAsset));
            if (externalReferencesClear == null) throw new ArgumentNullException(nameof(externalReferencesClear));
            var context = RequireContext();
            if (context.TargetScope != GrassSwitchIntent.Scope.LoadedScenes)
                throw new InvalidOperationException("Scene operation requires Scene scope.");
            RequireActiveRegistration(context);
            var plan = GrassUnityManifestStore.Load(context.ManifestPath);
            var dataRoot = GrassUnitySceneWorkflow.ResolveProductDataRoot();
            var fingerprints = GrassSourceProfileCatalog.Load(Path.Combine(dataRoot, "source-profiles.json"), plan.Data.SourceProfile);
            var bindings = new GrassSceneSourceBinding(context.SourceRoot, plan.Data.SourceProfile, fingerprints, plan.Data)
                .CreateMaterialSource().EnumerateBindings();
            var materials = Omni.Converter.OmniMaterialShaderSwitchService.CollectLoadedSceneMaterials();
            if (bindings == null || bindings.Count == 0 || materials == null)
                throw new InvalidOperationException("Verified Grass Scene materials are unavailable.");
            foreach (var item in bindings)
                if (item == null || item.Material == null || !materials.Contains(item.Material))
                    throw new InvalidOperationException("A verified Grass Material is outside the Scene switch scope.");
            GrassUnitySceneWorkflow.RequireNoSavedExternalComputeReferences(plan);
            RequireContext();
            driver.RequestRestore(() => {
                var result = RadialRenderingSwitch.TrySwitchWithoutGrass(RadialRenderingSwitch.RenderingMode.Standard);
                if (!result.Succeeded)
                    throw new InvalidOperationException("Grass Scene restore failed: " + result.Reason);
                registration.Dispose();
                GrassUnitySceneWorkflow.RestoreAndRetireProjectFromProduct(context.ProjectRoot, context.SourceRoot,
                    context.ManifestPath, context.CheckpointPath,
                    context.ManifestPath + "." + context.OperationId + ".retired",
                    context.CheckpointPath + "." + context.OperationId + ".retired",
                    journalPathForAsset, externalReferencesClear);
            });
        }

        /// <summary>Material を標準へ戻し、登録を解除してから Grass の生成物を復元する。</summary>
        internal void RestoreProjectMaterials(IEnumerable<Material> materials, Func<string, string> journalPathForAsset,
            Func<bool> externalReferencesClear)
        {
            if (journalPathForAsset == null) throw new ArgumentNullException(nameof(journalPathForAsset));
            if (externalReferencesClear == null) throw new ArgumentNullException(nameof(externalReferencesClear));
            var context = RequireContext();
            RequireProject(context);
            RequireActiveRegistration(context);
            var completeScope = RequireCompleteProjectScope(materials);
            RequireGrassMaterialCoverage(context, completeScope);
            GrassUnitySceneWorkflow.RequireNoSavedExternalComputeReferences(GrassUnityManifestStore.Load(context.ManifestPath));
            // Scene の未保存変更などで元の参照に戻せない間は、復元要求を記録しない。
            var preflight = Omni.Converter.OmniMaterialShaderSwitchService.RevertProjectAssets(completeScope, dryRun: true);
            if (!preflight.Succeeded)
                throw new InvalidOperationException("Grass Project restore preflight failed: " + preflight.Reason);
            driver.RequestRestore(() => {
                var result = RadialRenderingSwitch.TrySwitchProjectMaterialsWithoutGrass(
                    RadialRenderingSwitch.RenderingMode.Standard, completeScope);
                if (!result.Succeeded)
                    throw new InvalidOperationException("Grass Material restore failed: " + result.Reason);
                SwitchProjectCameras(RadialRenderingSwitch.RenderingMode.Standard);
                registration.Dispose();
                GrassUnitySceneWorkflow.RestoreAndRetireProjectFromProduct(context.ProjectRoot, context.SourceRoot,
                    context.ManifestPath, context.CheckpointPath,
                    context.ManifestPath + "." + context.OperationId + ".retired",
                    context.CheckpointPath + "." + context.OperationId + ".retired",
                    journalPathForAsset, externalReferencesClear);
            });
        }

        /// <summary>復元要求中の記録を検証し、既存の中断復旧手順で復元・退避を完了する。</summary>
        internal void RecoverInterruptedRestore(Func<string, string> journalPathForAsset, Func<bool> externalReferencesClear)
        {
            if (journalPathForAsset == null) throw new ArgumentNullException(nameof(journalPathForAsset));
            if (externalReferencesClear == null) throw new ArgumentNullException(nameof(externalReferencesClear));
            var context = RequireContext();
            if (context.Current != GrassSwitchIntent.Phase.RestoreRequested)
                throw new InvalidOperationException("Grass restoration is not awaiting recovery.");
            if ((registration != null && registration.Active) || GrassProviderRegistration.HasActiveRoot(context.SourceRoot))
                throw new InvalidOperationException("Grass registration must be released before restore recovery.");
            driver.RecoverPendingRestore(() => GrassUnitySceneWorkflow.RestoreAndRetireProjectFromProduct(
                context.ProjectRoot, context.SourceRoot, context.ManifestPath, context.CheckpointPath,
                context.ManifestPath + "." + context.OperationId + ".retired",
                context.CheckpointPath + "." + context.OperationId + ".retired",
                journalPathForAsset, () => {
                    if (!externalReferencesClear()) return false;
                    if (context.TargetScope == GrassSwitchIntent.Scope.ProjectAssets)
                        SwitchProjectCameras(RadialRenderingSwitch.RenderingMode.Standard);
                    return true;
                }));
        }

        private static void SwitchProjectCameras(RadialRenderingSwitch.RenderingMode mode)
        {
            var result = RadialRenderingSwitch.TrySwitchLoadedSceneCameras(mode);
            if (!result.Succeeded)
                throw new InvalidOperationException("Grass Project camera switch failed: " + result.Reason);
        }
        private static IDisposable Resume(GrassSwitchIntent context, Func<string, string> journalPathForAsset)
        {
            if (context.TargetScope == GrassSwitchIntent.Scope.LoadedScenes)
                return GrassUnitySceneWorkflow.ResumeSceneFromProduct(context.ProjectRoot, context.SourceRoot, context.OutputRoot,
                    context.ManifestPath, context.LogPath, context.CheckpointPath, journalPathForAsset);
            return GrassUnitySceneWorkflow.ResumeProjectFromProduct(context.ProjectRoot, context.SourceRoot, context.OutputRoot,
                context.ManifestPath, context.LogPath, context.CheckpointPath, journalPathForAsset);
        }

        private static void RequireProject(GrassSwitchIntent context)
        {
            if (context.TargetScope != GrassSwitchIntent.Scope.ProjectAssets)
                throw new InvalidOperationException("Project Material operation requires Project scope.");
        }

        private void RequireActiveRegistration(GrassSwitchIntent context)
        {
            if (registration == null || !registration.Active || !GrassProviderRegistration.HasActiveRoot(context.SourceRoot))
                throw new InvalidOperationException("Grass registration is not active.");
        }

        /// <summary>検証済み Settings が参照する全 Material が Project の切替集合に存在することを確認する。</summary>
        private static void RequireGrassMaterialCoverage(GrassSwitchIntent context, IReadOnlyCollection<Material> scope)
        {
            var plan = GrassUnityManifestStore.Load(context.ManifestPath);
            var dataRoot = GrassUnitySceneWorkflow.ResolveProductDataRoot();
            var fingerprints = GrassSourceProfileCatalog.Load(Path.Combine(dataRoot, "source-profiles.json"), plan.Data.SourceProfile);
            var binding = new GrassSceneSourceBinding(context.SourceRoot, plan.Data.SourceProfile, fingerprints, plan.Data);
            var bindings = binding.EnumerateProjectBindings();
            if (bindings == null || bindings.Count == 0)
                throw new InvalidOperationException("No verified Grass Settings are available for Material switching.");
            var targets = new HashSet<Material>(scope);
            foreach (var item in bindings)
                if (item == null || item.Material == null || !targets.Contains(item.Material))
                    throw new InvalidOperationException("A verified Grass Material is outside the Project switch scope.");
        }

        /// <summary>Project 切替の全体判定と同じ Material 範囲を、状態変更前に確認する。</summary>
        private static IReadOnlyCollection<Material> RequireCompleteProjectScope(IEnumerable<Material> materials)
        {
            if (materials == null) throw new InvalidOperationException("Project Material scope is unavailable.");
            var supplied = new HashSet<Material>();
            foreach (var material in materials)
            {
                if (material == null) throw new InvalidOperationException("Project Material scope contains a missing Material.");
                supplied.Add(material);
            }
            var expectedScope = new HashSet<Material>();
            var scan = OmniMaterialScanner.ScanWritableProjectAssets();
            if (scan == null || scan.Entries == null)
                throw new InvalidOperationException("Project Material scan is unavailable.");
            foreach (var entry in scan.Entries)
            {
                if (entry == null)
                    throw new InvalidOperationException("Project Material scan contains an unresolved entry.");
                if (entry.IsExcluded) continue;
                if (entry.SourceMaterial == null)
                    throw new InvalidOperationException("Project Material scan contains an unresolved entry.");
                expectedScope.Add(entry.SourceMaterial);
            }
            if (expectedScope.Count == 0 || !expectedScope.SetEquals(supplied))
                throw new InvalidOperationException("Project Material scope is incomplete or contains unexpected assets.");
            return new List<Material>(supplied).AsReadOnly();
        }
    }
}
