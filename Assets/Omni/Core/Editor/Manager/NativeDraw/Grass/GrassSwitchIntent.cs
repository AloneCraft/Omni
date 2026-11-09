using System;
using System.IO;
using System.Text;
using Omni.NativeDraw.Generation;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    /// <summary>Grass の切替要求を再読込み後も識別し、未確認の段階を再実行しない。</summary>
    internal sealed class GrassSwitchIntent
    {
        internal enum Phase { Prepared, ImportRequested, Imported, RegistrationRequested, Registered, ApplyRequested, Applied, RestoreRequested, Restored }
        internal enum Scope { ProjectAssets, LoadedScenes }
        internal readonly Scope TargetScope;
        private readonly bool legacyFormat;
        internal readonly string SceneSnapshot;
        internal readonly string OperationId;
        internal readonly string ProjectRoot;
        internal readonly string SourceRoot;
        internal readonly string OutputRoot;
        internal readonly string ManifestPath;
        internal readonly string LogPath;
        internal readonly string CheckpointPath;
        internal readonly Phase Current;

        internal GrassSwitchIntent(string operationId, string projectRoot, string sourceRoot, string outputRoot,
            string manifestPath, string logPath, string checkpointPath, Phase current)
            : this(operationId, projectRoot, sourceRoot, outputRoot, manifestPath, logPath, checkpointPath, current, Scope.ProjectAssets, true, null) { }

        internal GrassSwitchIntent(string operationId, string projectRoot, string sourceRoot, string outputRoot,
            string manifestPath, string logPath, string checkpointPath, Phase current, Scope scope)
            : this(operationId, projectRoot, sourceRoot, outputRoot, manifestPath, logPath, checkpointPath, current, scope, false, null) { }

        internal GrassSwitchIntent(string operationId, string projectRoot, string sourceRoot, string outputRoot,
            string manifestPath, string logPath, string checkpointPath, Phase current, string sceneSnapshot)
            : this(operationId, projectRoot, sourceRoot, outputRoot, manifestPath, logPath, checkpointPath,
                current, Scope.LoadedScenes, false, sceneSnapshot ?? throw new ArgumentNullException(nameof(sceneSnapshot))) { }

        private GrassSwitchIntent(string operationId, string projectRoot, string sourceRoot, string outputRoot,
            string manifestPath, string logPath, string checkpointPath, Phase current, Scope scope, bool legacy, string sceneSnapshot)
        {
            if (!Enum.IsDefined(typeof(Scope), scope) || (legacy && scope != Scope.ProjectAssets))
                throw new InvalidOperationException("Invalid Grass switch scope.");
            if (sceneSnapshot != null && (scope != Scope.LoadedScenes || legacy || sceneSnapshot.Length == 0 || sceneSnapshot.Length > 32768))
                throw new InvalidOperationException("Invalid Grass scene snapshot.");
            SceneSnapshot = sceneSnapshot;
            TargetScope = scope;
            legacyFormat = legacy;
            if (!Guid.TryParseExact(operationId, "N", out _) || string.IsNullOrWhiteSpace(projectRoot) ||
                string.IsNullOrWhiteSpace(sourceRoot) || string.IsNullOrWhiteSpace(outputRoot) ||
                !Path.IsPathRooted(projectRoot) || !Enum.IsDefined(typeof(Phase), current) ||
                sourceRoot.IndexOfAny(new[] { '\n', '\r', '\0' }) >= 0 ||
                outputRoot.IndexOfAny(new[] { '\n', '\r', '\0' }) >= 0 ||
                projectRoot.IndexOfAny(new[] { '\n', '\r', '\0' }) >= 0 ||
                !SafeAbsolute(manifestPath) || !SafeAbsolute(logPath) || !SafeAbsolute(checkpointPath))
                throw new InvalidOperationException("Invalid Grass switch intent.");
            OperationId = operationId;
            ProjectRoot = Path.GetFullPath(projectRoot);
            SourceRoot = sourceRoot;
            OutputRoot = outputRoot;
            ManifestPath = Path.GetFullPath(manifestPath);
            LogPath = Path.GetFullPath(logPath);
            CheckpointPath = Path.GetFullPath(checkpointPath);
            if (string.Equals(ManifestPath, LogPath, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ManifestPath, CheckpointPath, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(LogPath, CheckpointPath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Grass switch evidence paths must be distinct.");
            Current = current;
        }

        private static bool SafeAbsolute(string value) => !string.IsNullOrWhiteSpace(value) &&
            Path.IsPathRooted(value) && value.IndexOfAny(new[] { '\n', '\r', '\0' }) < 0;

        /// <summary>順序を飛ばさず記録する。Request 状態からの再実行は呼出し側の検証を要する。</summary>
        internal GrassSwitchIntent Advance(Phase expected, Phase next)
        {
            if (Current != expected || (int)next != (int)expected + 1)
                throw new InvalidOperationException("Grass switch intent transition is invalid.");
            return new GrassSwitchIntent(OperationId, ProjectRoot, SourceRoot, OutputRoot, ManifestPath, LogPath, CheckpointPath, next, TargetScope, legacyFormat, SceneSnapshot);
        }

        internal byte[] Encode()
        {
            string text = legacyFormat
                ? string.Join("\n", "grass-switch-v3", OperationId, ProjectRoot, SourceRoot, OutputRoot, ManifestPath, LogPath, CheckpointPath, Current.ToString())
                : SceneSnapshot == null
                    ? string.Join("\n", "grass-switch-v4", OperationId, ProjectRoot, SourceRoot, OutputRoot, ManifestPath, LogPath, CheckpointPath, TargetScope.ToString(), Current.ToString())
                    : string.Join("\n", "grass-switch-v5", OperationId, ProjectRoot, SourceRoot, OutputRoot, ManifestPath, LogPath, CheckpointPath,
                        TargetScope.ToString(), Convert.ToBase64String(new UTF8Encoding(false, true).GetBytes(SceneSnapshot)), Current.ToString());
            return new UTF8Encoding(false, true).GetBytes(text);
        }

        internal static GrassSwitchIntent Decode(byte[] bytes)
        {
            var parts = new UTF8Encoding(false, true).GetString(bytes).Split('\n');
            bool legacy = parts.Length == 9 && parts[0] == "grass-switch-v3";
            bool scoped = parts.Length == 10 && parts[0] == "grass-switch-v4";
            bool captured = parts.Length == 11 && parts[0] == "grass-switch-v5";
            Scope scope = Scope.ProjectAssets;
            int phaseIndex = legacy ? 8 : scoped ? 9 : 10;
            if ((!legacy && !scoped && !captured) ||
                (!legacy && (!Enum.TryParse(parts[8], false, out scope) || !Enum.IsDefined(typeof(Scope), scope) || scope.ToString() != parts[8])) ||
                (captured && scope != Scope.LoadedScenes) ||
                !Enum.TryParse(parts[phaseIndex], false, out Phase phase) || !Enum.IsDefined(typeof(Phase), phase) || phase.ToString() != parts[phaseIndex])
                throw new InvalidOperationException("Grass switch intent is malformed.");
            string snapshot = null;
            if (captured)
            {
                try {
                    byte[] decoded = Convert.FromBase64String(parts[9]);
                    if (Convert.ToBase64String(decoded) != parts[9]) throw new InvalidOperationException("Noncanonical snapshot.");
                    snapshot = new UTF8Encoding(false, true).GetString(decoded);
                } catch (FormatException error) { throw new InvalidOperationException("Grass scene snapshot is malformed.", error); }
            }
            return new GrassSwitchIntent(parts[1], parts[2], parts[3], parts[4], parts[5], parts[6], parts[7], phase, scope, legacy, snapshot);
        }

        internal void SaveNew(string path) => GrassManifestPersistence.Save(path, Encode(), true);

        /// <summary>呼出し側の workspace 排他の下で記録を再照合し、原子的に置換する。</summary>
        internal void SaveNext(string path, GrassSwitchIntent next)
        {
            if (next == null || next.OperationId != OperationId || next.ProjectRoot != ProjectRoot ||
                next.SourceRoot != SourceRoot || next.OutputRoot != OutputRoot || next.ManifestPath != ManifestPath ||
                next.LogPath != LogPath || next.CheckpointPath != CheckpointPath ||
                next.TargetScope != TargetScope || next.legacyFormat != legacyFormat || next.SceneSnapshot != SceneSnapshot ||
                (int)next.Current != (int)Current + 1)
                throw new InvalidOperationException("Grass switch intent successor is invalid.");
            byte[] expected = Encode();
            void Check()
            {
                byte[] actual = File.ReadAllBytes(path);
                if (!System.Linq.Enumerable.SequenceEqual(expected, actual))
                    throw new InvalidOperationException("Grass switch intent changed concurrently.");
            }
            Check();
            GrassManifestPersistence.Save(path, next.Encode(), false, Check);
        }
    }
}
