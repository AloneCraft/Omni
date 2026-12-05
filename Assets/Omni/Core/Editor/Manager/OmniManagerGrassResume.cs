using System;
using System.Linq;
using Omni.Editor.Manager.NativeDraw.Grass;
using Omni.Localization;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    public sealed partial class OmniManagerWindow
    {
        private const string PendingGrassResumeKey = "Omni.Manager.GrassResume";
        private static readonly string GrassResumeDomain = Guid.NewGuid().ToString("N");
        [SerializeField] private MaterialScanScope m_GrassScopeBeforeReload;

        private static bool IsGrassResumePending =>
            !string.IsNullOrEmpty(SessionState.GetString(PendingGrassResumeKey, ""));

        [Serializable]
        internal sealed class PendingGrassRenderingSwitch
        {
            internal enum Mismatch { None, OperationChanged, ScopeChanged, SceneChanged, ConverterChanged }

            public string operation;
            public MaterialScanScope scope;
            public string scene;
            public string converter;
            public string domain;
            public bool requireConverter;

            internal bool IsWaitingForReload(string currentDomain) => domain == currentDomain;

            internal Mismatch Check(string currentOperation, MaterialScanScope currentScope, string currentScene,
                string currentConverter, GrassSwitchIntent.Phase? phase)
            {
                if (string.IsNullOrEmpty(operation) || operation != currentOperation ||
                    phase != GrassSwitchIntent.Phase.ImportRequested)
                    return Mismatch.OperationChanged;
                if (scope != currentScope) return Mismatch.ScopeChanged;
                if (string.IsNullOrEmpty(scene) || scene != currentScene) return Mismatch.SceneChanged;
                if (string.IsNullOrEmpty(converter) || converter != currentConverter) return Mismatch.ConverterChanged;
                return Mismatch.None;
            }
        }

        private static string GrassResumeScene() => GrassSceneScopeSnapshot.Capture() + "\n" +
            SceneManager.GetActiveScene().handle.GetRawData();

        private void AttachGrassResume()
        {
            if (IsGrassResumePending)
                MaterialsTabForTesting?.SetScanScope(m_GrassScopeBeforeReload);
            EditorApplication.update += ContinueGrassSwitch;
            CompilationPipeline.assemblyCompilationFinished += OnGrassAssemblyCompiled;
        }

        private void DetachGrassResume()
        {
            EditorApplication.update -= ContinueGrassSwitch;
            CompilationPipeline.assemblyCompilationFinished -= OnGrassAssemblyCompiled;
        }

        private void SetGrassAwareScanScope(MaterialsTab materials, MaterialScanScope scope)
        {
            if (materials == null || materials.ScanScope == scope) return;
            materials.SetScanScope(scope);
            if (IsGrassResumePending)
                StopGrassResume(OmniL10n.Tr("The Grass switch scope changed. Review the changes before continuing."));
            if (!string.IsNullOrEmpty(SessionState.GetString(PendingProfileKey, "")))
            {
                SessionState.EraseString(PendingProfileKey);
                m_SwitchFailureReason = OmniL10n.Tr("The switch scope changed. Review the changes before continuing.");
            }
        }

        private PendingGrassRenderingSwitch CaptureGrassResume(MaterialScanScope scope, string scene, string converter,
            bool requireConverter)
        {
            var intent = GrassManagerSession.Open(GrassProjectRoot);
            if (intent?.Current != GrassSwitchIntent.Phase.ImportRequested || intent.TargetScope != GrassScope(scope))
                throw new InvalidOperationException(OmniL10n.Tr("Grass conversion was interrupted. Inspect the switch log before recovering."));

            m_GrassScopeBeforeReload = scope;
            return new PendingGrassRenderingSwitch
            {
                operation = intent.OperationId,
                scope = scope,
                scene = scene,
                converter = converter,
                domain = GrassResumeDomain,
                requireConverter = requireConverter,
            };
        }

        private void OnGrassAssemblyCompiled(string path, CompilerMessage[] messages)
        {
            if (IsGrassResumePending && messages.Any(message => message.type == CompilerMessageType.Error))
                StopGrassResume(OmniL10n.Tr("Grass conversion paused because compilation failed. Check the Console, then review the changes before continuing."));
        }

        private void ContinueGrassSwitch()
        {
            string serialized = SessionState.GetString(PendingGrassResumeKey, "");
            var materials = MaterialsTabForTesting;
            if (string.IsNullOrEmpty(serialized) || !CanReviewSwitch(materials, allowGrassResume: true)) return;

            try
            {
                var pending = JsonUtility.FromJson<PendingGrassRenderingSwitch>(serialized);
                if (pending == null || string.IsNullOrEmpty(pending.domain))
                    throw new InvalidOperationException(OmniL10n.Tr("Grass conversion was interrupted. Inspect the switch log before recovering."));
                if (pending.IsWaitingForReload(GrassResumeDomain)) return;

                RequireMatchingGrassResume(pending, materials.ScanScope, RequireApprovedRenderingProfile(pending.requireConverter));
                // Consume the request before queuing the switch so another Editor window cannot resume it.
                SessionState.EraseString(PendingGrassResumeKey);
                RequestSwitch(RadialRenderingSwitch.RenderingMode.Logarithmic, pending.scope,
                    grassResume: pending, requireConverter: pending.requireConverter);
            }
            catch (Exception error)
            {
                StopGrassResume(error.Message);
            }
        }

        private static void RequireMatchingGrassResume(PendingGrassRenderingSwitch pending, MaterialScanScope scope,
            string converter)
        {
            var intent = GrassManagerSession.Open(GrassProjectRoot);
            switch (pending.Check(intent?.OperationId, scope, GrassResumeScene(), converter, intent?.Current))
            {
                case PendingGrassRenderingSwitch.Mismatch.ScopeChanged:
                    throw new InvalidOperationException(OmniL10n.Tr("The Grass switch scope changed. Review the changes before continuing."));
                case PendingGrassRenderingSwitch.Mismatch.SceneChanged:
                    throw new InvalidOperationException(OmniL10n.Tr("The Scenes changed while Grass was compiling. Review the changes before continuing."));
                case PendingGrassRenderingSwitch.Mismatch.ConverterChanged:
                    throw new InvalidOperationException(OmniL10n.Tr("The Omni converter changed while Grass was compiling. Review the changes before continuing."));
                case PendingGrassRenderingSwitch.Mismatch.OperationChanged:
                    throw new InvalidOperationException(OmniL10n.Tr("Grass conversion was interrupted. Inspect the switch log before recovering."));
            }
        }

        private void StopGrassResume(string reason)
        {
            SessionState.EraseString(PendingGrassResumeKey);
            m_SwitchFailureReason = reason;
            Repaint();
        }
    }
}
