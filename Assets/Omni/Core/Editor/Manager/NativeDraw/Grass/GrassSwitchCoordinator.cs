using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    /// <summary>呼出し元が Editor idle と排他を確保し、操作段階ごとに一度ずつ進める。</summary>
    internal sealed class GrassSwitchCoordinator : IDisposable
    {
        internal enum StepResult { AwaitingCompilation, ReadyToRegister, ReadyToApply, Applied, Restored, AppliedWithConversionErrors }
        private readonly GrassProductWorkflowBridge bridge;
        private readonly GrassSwitchIntent.Scope scope;
        private readonly Func<string, string> journalPathForAsset;
        private IDisposable registration;
        internal bool HasRegistration => registration != null;

        internal GrassSwitchCoordinator(string intentPath, GrassSwitchIntent expected, Func<string, string> journalPathForAsset)
        {
            bridge = new GrassProductWorkflowBridge(intentPath, expected);
            scope = expected.TargetScope;
            this.journalPathForAsset = journalPathForAsset ?? throw new ArgumentNullException(nameof(journalPathForAsset));
        }

        /// <summary>生成後は戻り値を受けて、コンパイル終了・再読込み後に改めて呼び出す。</summary>
        internal StepResult Advance(IEnumerable<Material> projectMaterials, bool deferRefresh = false)
        {
            switch (bridge.CurrentPhase)
            {
                case GrassSwitchIntent.Phase.Prepared:
                    bridge.Begin(deferRefresh);
                    return StepResult.AwaitingCompilation;
                case GrassSwitchIntent.Phase.ImportRequested:
                    bridge.ConfirmImported();
                    return StepResult.ReadyToRegister;
                case GrassSwitchIntent.Phase.Imported:
                    registration = bridge.Register(journalPathForAsset);
                    return StepResult.ReadyToApply;
                case GrassSwitchIntent.Phase.RegistrationRequested:
                    registration = bridge.RecoverInterruptedRegistration(journalPathForAsset);
                    return StepResult.ReadyToApply;
                case GrassSwitchIntent.Phase.Registered:
                    EnsureRegistration();
                    return Apply(projectMaterials, reapply: false);
                case GrassSwitchIntent.Phase.Applied:
                    EnsureRegistration();
                    return StepResult.Applied;
                case GrassSwitchIntent.Phase.Restored:
                    return StepResult.Restored;
                default:
                    throw new InvalidOperationException("Grass switch has an interrupted operation requiring explicit recovery.");
            }
        }

        internal StepResult Reapply(IEnumerable<Material> projectMaterials) => Apply(projectMaterials, reapply: true);

        private StepResult Apply(IEnumerable<Material> projectMaterials, bool reapply)
        {
            var result = scope == GrassSwitchIntent.Scope.LoadedScenes
                ? bridge.ApplyScene(reapply) : bridge.ApplyProjectMaterials(projectMaterials, reapply);
            if (result.Succeeded) return StepResult.Applied;
            // 診断表示を適用した操作も復元できるが、変換の合格には数えない。
            Debug.LogWarning("[Omni] Grass switch completed with conversion errors: " + result.Reason);
            return StepResult.AppliedWithConversionErrors;
        }

        internal StepResult Restore(IEnumerable<Material> projectMaterials, Func<bool> externalReferencesClear)
        {
            if (bridge.CurrentPhase != GrassSwitchIntent.Phase.Applied)
                throw new InvalidOperationException("Grass switch is not in the applied state.");
            EnsureRegistration();
            if (scope == GrassSwitchIntent.Scope.LoadedScenes)
                bridge.RestoreScene(journalPathForAsset, externalReferencesClear);
            else
                bridge.RestoreProjectMaterials(projectMaterials, journalPathForAsset, externalReferencesClear);
            registration = null; // bridge は標準切替後に所有登録を解除する。
            return StepResult.Restored;
        }

        internal StepResult RecoverInterruptedRestore(Func<bool> externalReferencesClear)
        {
            if (externalReferencesClear == null) throw new ArgumentNullException(nameof(externalReferencesClear));
            if (bridge.CurrentPhase != GrassSwitchIntent.Phase.RestoreRequested) throw new InvalidOperationException("Grass restoration is not awaiting recovery.");
            if (registration != null) { registration.Dispose(); registration = null; }
            bridge.RecoverInterruptedRestore(journalPathForAsset, externalReferencesClear);
            return StepResult.Restored;
        }
        private void EnsureRegistration()
        {
            if (registration == null) registration = bridge.RebindAfterReload(journalPathForAsset);
        }

        public void Dispose()
        {
            if (registration == null) return;
            registration.Dispose();
            registration = null;
        }
    }
}
