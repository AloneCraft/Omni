namespace Omni.Editor.Manager.NativeDraw.Grass
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using UnityEditor;
    using UnityEngine;

    /// <summary>domain reload で消えた、適用済み Grass の登録だけを再確立する。</summary>
    [UnityEditor.InitializeOnLoad]
    internal static class GrassAppliedRegistrationRecovery
    {
        private static GrassManagerOperation owner;

        static GrassAppliedRegistrationRecovery()
        {
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += Release;
            UnityEditor.EditorApplication.update += RecoverWhenIdle;
        }

        private static void RecoverWhenIdle()
        {
            if (UnityEditor.EditorApplication.isCompiling || UnityEditor.EditorApplication.isUpdating ||
                UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) return;
            UnityEditor.EditorApplication.update -= RecoverWhenIdle;
            try
            {
                string project = Directory.GetParent(Application.dataPath).FullName;
                var intent = GrassManagerSession.Open(project);
                // 要求途中の段階は自動実行せず、明示的な復旧に残す。
                if (intent == null || intent.Current != GrassSwitchIntent.Phase.Applied ||
                    GrassProviderRegistration.HasActiveRoot(intent.SourceRoot)) return;
                var roots = intent.TargetScope == GrassSwitchIntent.Scope.LoadedScenes
                    ? GrassSceneProviderBatch.DiscoverRoots() : GrassSceneProviderBatch.DiscoverProjectRoots();
                var candidate = new GrassManagerOperation(project, intent.LogPath,
                    asset => GrassManagerSession.JournalPathForAsset(project, asset));
                try
                {
                    if (candidate.Step(true, intent.TargetScope, roots, null, null) != GrassManagerOperation.Result.Applied)
                        throw new InvalidOperationException("Grass registration recovery did not reach the applied state.");
                    RetainApplied(candidate);
                }
                catch { candidate.Dispose(); throw; }
            }
            catch (Exception error)
            {
                Debug.LogError("[Omni] Grass registration recovery failed; no interrupted operation was resumed: " + error);
            }
        }

        /// <summary>適用済み操作を保持し、次の切替または再読込みまで登録を維持する。</summary>
        internal static void RetainApplied(GrassManagerOperation candidate)
        {
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            candidate.RequireAppliedOwnership();
            if (owner != null && !ReferenceEquals(owner, candidate))
                throw new InvalidOperationException("Another Grass operation already owns the registration.");
            owner = candidate;
        }

        /// <summary>同一操作の登録所有権を、新しい Manager 操作へ解放せず移す。</summary>
        internal static GrassManagerOperation TransferTo(GrassManagerOperation target, GrassSwitchIntent intent)
        {
            var previous = owner;
            if (previous == null || ReferenceEquals(previous, target)) return null;
            target.AdoptRegistration(previous, intent);
            owner = null;
            return previous;
        }

        /// <summary>通常切替が引き継ぐ前と domain reload 前に所有登録を解放する。</summary>
        internal static void Release()
        {
            if (owner == null) return;
            owner.Dispose();
            owner = null;
        }
    }

    /// <summary>Manager の要求を永続記録と既存 Grass workflow の一段階に結び付ける。</summary>
    internal sealed class GrassManagerOperation : IDisposable
    {
        internal enum Result { ExistingSwitch, AwaitingCompilation, ReadyToRegister, ReadyToApply, Applied, Restored, AppliedWithConversionErrors }
        private readonly string projectRoot, logPath;
        private readonly Func<string,string> journalPathForAsset;
        private GrassSwitchCoordinator coordinator;
        private string operationId;

        internal GrassManagerOperation(string projectRoot, string logPath, Func<string,string> journalPathForAsset)
        {
            this.projectRoot=Path.GetFullPath(projectRoot ?? throw new ArgumentNullException(nameof(projectRoot)));
            this.logPath=logPath ?? throw new ArgumentNullException(nameof(logPath));
            this.journalPathForAsset=journalPathForAsset ?? throw new ArgumentNullException(nameof(journalPathForAsset));
        }

        /// <summary>Manager と受入で共有する切替入口。再コンパイル待ちでは同じ Editor セッションから呼び直す。</summary>
        internal static Result SwitchRendering(bool radial, MaterialScanScope scope)
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Grass switching requires an idle Editor outside Play Mode.");
            var target = scope switch
            {
                MaterialScanScope.ProjectAssets => GrassSwitchIntent.Scope.ProjectAssets,
                MaterialScanScope.LoadedScenes => GrassSwitchIntent.Scope.LoadedScenes,
                _ => throw new ArgumentOutOfRangeException(nameof(scope))
            };
            string project = Path.GetDirectoryName(Application.dataPath);
            var intent = GrassManagerSession.Open(project);
            bool active = intent != null && intent.Current != GrassSwitchIntent.Phase.Restored;
            if (!radial && !active) return Result.ExistingSwitch;
            var roots = FindRoots(target);
            if (GrassManagerRoute.Decide(radial, target, roots, intent) == GrassManagerRoute.Decision.ExistingSwitch)
                return Result.ExistingSwitch;

            var operation = new GrassManagerOperation(project, active ? intent.LogPath : Application.consoleLogPath,
                asset => GrassManagerSession.JournalPathForAsset(project, asset));
            bool retained = false;
            try
            {
                var targets = target == GrassSwitchIntent.Scope.ProjectAssets ? EnumerateProjectMaterials() : null;
                // 保存済み・ロード済みの参照検査は製品の復元経路で実行する。
                var result = radial ? operation.AdvanceUntilWait(target, roots, targets)
                    : operation.Step(false, target, roots, targets, () => true);
                if (result != Result.Applied && result != Result.AppliedWithConversionErrors) return result;
                GrassAppliedRegistrationRecovery.RetainApplied(operation);
                retained = true;
                return radial && intent?.Current == GrassSwitchIntent.Phase.Applied ? operation.Reapply(targets) : result;
            }
            finally
            {
                if (!retained) operation.Dispose();
            }
        }

        internal static bool NeedsPreparation(MaterialScanScope scope)
        {
            var target = scope == MaterialScanScope.ProjectAssets
                ? GrassSwitchIntent.Scope.ProjectAssets : GrassSwitchIntent.Scope.LoadedScenes;
            return GrassManagerRoute.Decide(true, target, FindRoots(target),
                GrassManagerSession.Open(Path.GetDirectoryName(Application.dataPath))) == GrassManagerRoute.Decision.BeginGrass;
        }

        internal static void StagePreparation(MaterialScanScope scope)
        {
            var target = scope == MaterialScanScope.ProjectAssets
                ? GrassSwitchIntent.Scope.ProjectAssets : GrassSwitchIntent.Scope.LoadedScenes;
            string project = Path.GetDirectoryName(Application.dataPath);
            using var operation = new GrassManagerOperation(project, Application.consoleLogPath,
                asset => GrassManagerSession.JournalPathForAsset(project, asset));
            if (operation.Step(true, target, FindRoots(target), null, null, deferRefresh: true) != Result.AwaitingCompilation)
                throw new InvalidOperationException("Grass preparation changed before import.");
        }

        private static IReadOnlyList<string> FindRoots(GrassSwitchIntent.Scope scope) =>
            scope == GrassSwitchIntent.Scope.ProjectAssets
                ? GrassSceneProviderBatch.DiscoverProjectRoots() : GrassSceneProviderBatch.DiscoverRoots();

        private static IEnumerable<Material> EnumerateProjectMaterials()
        {
            // 登録後に列挙することで Grass が追加した Material も対象に含める。
            var seen = new HashSet<Material>();
            foreach (var entry in OmniMaterialScanner.ScanWritableProjectAssets().Entries)
                if (entry != null && !entry.IsExcluded && entry.SourceMaterial != null && seen.Add(entry.SourceMaterial))
                    yield return entry.SourceMaterial;
        }

        internal Result Step(bool radial, GrassSwitchIntent.Scope scope, IReadOnlyList<string> roots,
            IEnumerable<Material> projectMaterials, Func<bool> externalReferencesClear, bool deferRefresh = false)
        {
            var intent=GrassManagerSession.Open(projectRoot);
            var route=GrassManagerRoute.Decide(radial,scope,roots,intent);
            if (deferRefresh && route != GrassManagerRoute.Decision.BeginGrass)
                throw new InvalidOperationException("Grass preparation may only be staged before the first import.");
            if (route==GrassManagerRoute.Decision.ExistingSwitch) return Result.ExistingSwitch;
            if (route==GrassManagerRoute.Decision.Refuse) throw new InvalidOperationException("Grass operation scope or phase does not permit this request.");
            if (route==GrassManagerRoute.Decision.BeginGrass)
            {
                if (intent!=null) GrassManagerSession.ArchiveCompleted(projectRoot);
                intent=GrassManagerSession.Create(projectRoot,roots[0],scope,logPath);
                try { return Convert(Use(intent).Advance(projectMaterials, deferRefresh)); }
                catch (Exception original)
                {
                    try { var current=GrassManagerSession.Open(projectRoot); if (current!=null && current.OperationId==intent.OperationId && current.Current==GrassSwitchIntent.Phase.Prepared) { GrassManagerSession.CancelPrepared(projectRoot); Dispose(); } }
                    catch (Exception cleanup) { throw new AggregateException("Grass preparation and cleanup failed.",original,cleanup); }
                    throw;
                }
            }
            if ((route==GrassManagerRoute.Decision.RestoreGrass || route==GrassManagerRoute.Decision.RecoverRestore) && externalReferencesClear==null)
                throw new InvalidOperationException("External reference verification is unavailable.");
            switch(route)
            {
                case GrassManagerRoute.Decision.AdvanceGrass:
                    return Convert(Use(intent).Advance(projectMaterials));
                case GrassManagerRoute.Decision.AlreadyApplied:
                    GrassAppliedRegistrationRecovery.TransferTo(this, intent);
                    return Convert(Use(intent).Advance(projectMaterials));
                case GrassManagerRoute.Decision.RestoreGrass:
                    return Restore(intent, projectMaterials, externalReferencesClear);
                case GrassManagerRoute.Decision.RecoverRestore:
                    var recovered=Convert(Use(intent).RecoverInterruptedRestore(externalReferencesClear)); Dispose(); return recovered;
                default: throw new InvalidOperationException("Grass operation decision is invalid.");
            }
        }

        private Result Restore(GrassSwitchIntent intent, IEnumerable<Material> projectMaterials, Func<bool> externalReferencesClear)
        {
            var previous = GrassAppliedRegistrationRecovery.TransferTo(this, intent);
            try
            {
                var result = Convert(Use(intent).Restore(projectMaterials, externalReferencesClear));
                Dispose();
                return result;
            }
            catch (Exception error)
            {
                if (previous != null)
                {
                    try
                    {
                        var current = GrassManagerSession.Open(projectRoot);
                        // 復元要求の記録後は、部分変更の可能性があるため中断復旧に残す。
                        if (current != null && current.OperationId == intent.OperationId &&
                            current.Current == GrassSwitchIntent.Phase.Applied)
                        {
                            previous.AdoptRegistration(this, current);
                            GrassAppliedRegistrationRecovery.RetainApplied(previous);
                        }
                    }
                    catch (Exception ownershipError)
                    {
                        throw new AggregateException("Grass restore and registration handoff failed.", error, ownershipError);
                    }
                }
                throw;
            }
        }
        /// <summary>コンパイル待ちまたは完了まで、検証済みの段階を順に進める。</summary>
        internal Result AdvanceUntilWait(GrassSwitchIntent.Scope scope, IReadOnlyList<string> roots,
            IEnumerable<Material> projectMaterials) =>
            DriveAdvance(() => Step(true, scope, roots, projectMaterials, null));

        internal static Result DriveAdvance(Func<Result> advance)
        {
            if (advance == null) throw new ArgumentNullException(nameof(advance));
            int previous = -1;
            while (true)
            {
                Result current = advance();
                if (current == Result.Applied || current == Result.AppliedWithConversionErrors) return current;
                if ((current == Result.ExistingSwitch || current == Result.AwaitingCompilation) && previous < 0)
                    return current;
                int stage = current == Result.ReadyToRegister ? 0 : current == Result.ReadyToApply ? 1 : -1;
                if (stage < 0 || stage <= previous)
                    throw new InvalidOperationException("Grass operation did not advance in the expected order.");
                previous = stage;
            }
        }

        /// <summary>保持対象が現在の適用済み操作と一致していることを確認する。</summary>
        internal void RequireAppliedOwnership()
        {
            var intent = GrassManagerSession.Open(projectRoot);
            if (intent == null || intent.Current != GrassSwitchIntent.Phase.Applied || coordinator == null || !coordinator.HasRegistration ||
                operationId != intent.OperationId)
                throw new InvalidOperationException("Grass operation does not own an applied registration.");
        }

        internal Result Reapply(IEnumerable<Material> projectMaterials)
        {
            RequireAppliedOwnership();
            return Convert(coordinator.Reapply(projectMaterials));
        }

        internal void AdoptRegistration(GrassManagerOperation previous, GrassSwitchIntent intent)
        {
            if (previous==null || intent==null || coordinator!=null || previous.coordinator==null ||
                !string.Equals(projectRoot,previous.projectRoot,StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(projectRoot,intent.ProjectRoot,StringComparison.OrdinalIgnoreCase) ||
                previous.operationId!=intent.OperationId)
                throw new InvalidOperationException("Grass registration ownership does not match this operation.");
            coordinator=previous.coordinator;
            operationId=previous.operationId;
            previous.coordinator=null;
            previous.operationId=null;
        }
        private GrassSwitchCoordinator Use(GrassSwitchIntent intent)
        {
            if (intent==null) throw new InvalidOperationException("Grass operation record is unavailable.");
            if (coordinator!=null && operationId!=intent.OperationId) throw new InvalidOperationException("A different Grass operation remains active.");
            if (coordinator==null) { coordinator=new GrassSwitchCoordinator(GrassManagerSession.IntentPath(projectRoot),intent,journalPathForAsset); operationId=intent.OperationId; }
            return coordinator;
        }
        private static Result Convert(GrassSwitchCoordinator.StepResult result)
        {
            switch(result)
            {
                case GrassSwitchCoordinator.StepResult.AwaitingCompilation: return Result.AwaitingCompilation;
                case GrassSwitchCoordinator.StepResult.ReadyToRegister: return Result.ReadyToRegister;
                case GrassSwitchCoordinator.StepResult.ReadyToApply: return Result.ReadyToApply;
                case GrassSwitchCoordinator.StepResult.Applied: return Result.Applied;
                case GrassSwitchCoordinator.StepResult.AppliedWithConversionErrors: return Result.AppliedWithConversionErrors;
                case GrassSwitchCoordinator.StepResult.Restored: return Result.Restored;
                default: throw new InvalidOperationException("Grass operation result is invalid.");
            }
        }
        public void Dispose() { if (coordinator!=null) coordinator.Dispose(); coordinator=null; operationId=null; }
    }
}
