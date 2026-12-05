using System;
using System.IO;
using System.Runtime.ExceptionServices;
using Omni.NativeDraw.Generation;
using UnityEditor;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    /// <summary>生成を一括 import と分離し、再コンパイル後に metadata を記録する。</summary>
    internal static class GrassUnityImportLifecycle
    {
        internal static void Begin(string projectRoot, GrassIndirectPlan plan, string manifestPath, string logPath, string checkpointPath,
            GrassUnityEnvironment.Observation plannedEnvironment, bool deferRefresh = false)
        {
            ValidateStart(manifestPath, logPath, checkpointPath);
            GrassUnityEnvironment.RequireSame(plannedEnvironment, GrassUnityEnvironment.Observe());
            Exception checkpointFailure = null;
            AssetDatabase.StartAssetEditing();
            try
            {
                GrassUnityManifestStore.Apply(projectRoot, plan, manifestPath);
                try { GrassUnityCompilationCheckpoint.Save(logPath, manifestPath, checkpointPath, plannedEnvironment); }
                catch (Exception error)
                {
                    // 記録がない適用状態を放置しない。復元失敗時も両方の原因を残す。
                    try { GrassUnityManifestStore.Restore(projectRoot, plan, manifestPath); checkpointFailure = error; }
                    catch (Exception restoreError) { checkpointFailure = new AggregateException("Grass checkpoint and rollback failed.", error, restoreError); }
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }
            // C# の import と domain reload は後続工程。ここでコンパイル成功とは判定しない。
            if (!deferRefresh) AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            if (checkpointFailure != null) ExceptionDispatchInfo.Capture(checkpointFailure).Throw();
        }

        /// <summary>開始前の予測可能な失敗は、要求の記録や asset 変更より前に拒否する。</summary>
        internal static void ValidateStart(string manifestPath, string logPath, string checkpointPath)
        {
            RequireIdle();
            if (string.IsNullOrWhiteSpace(checkpointPath) || string.IsNullOrWhiteSpace(manifestPath) ||
                string.IsNullOrWhiteSpace(logPath) ||
                string.Equals(Path.GetFullPath(checkpointPath), Path.GetFullPath(manifestPath), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Path.GetFullPath(checkpointPath), Path.GetFullPath(logPath), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Path.GetFullPath(logPath), Path.GetFullPath(manifestPath), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Grass checkpoint, manifest and log paths must be distinct.");
            if (File.Exists(checkpointPath) || Directory.Exists(checkpointPath) ||
                File.Exists(manifestPath) || Directory.Exists(manifestPath))
                throw new InvalidOperationException("Grass checkpoint or manifest already exists.");
            // 読めない Editor log を、生成後に初めて発見しない。
            using (new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { }
        }

        internal static GrassIndirectPlan CaptureAfterImport(string projectRoot, string manifestPath, string logPath, string checkpointPath)
        {
            RequireIdle();
            // idle だけでは成功しないため、今回の manifest とログの最新結果を照合する。
            GrassUnityCompilationCheckpoint.RequireSuccess(logPath, manifestPath, checkpointPath);
            var plan = GrassUnityManifestStore.Load(manifestPath);
            plan.ValidateInstalledState(projectRoot);
            // 別アセンブリだけの成功を Grass のコンパイル成功と扱わない。
            GrassCompiledSourceEvidence.Require(plan);
            if (!GrassUnityManifestStore.HasImportedMetadata(plan))
                GrassUnityManifestStore.CaptureImportedMetadata(projectRoot, plan, manifestPath);
            return plan;
        }

        private static void RequireIdle()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Grass import requires an idle Editor outside Play mode.");
        }
    }
}
