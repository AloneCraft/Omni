namespace Omni.Editor.Manager.NativeDraw.Grass
{
    using System;
    using System.IO;
    using UnityEngine;

    /// <summary>同一 Project の未完了 Grass 操作を、上書きせず再読込後に復元する。</summary>
    internal static class GrassManagerSession
    {
        private const string OutputRoot = "Assets/Radial/GrassIndirect";
        private static string DirectoryFor(string project) => Path.Combine(project,"Library","Omni","GrassSwitch");
        internal static string IntentPath(string projectRoot) => Path.Combine(DirectoryFor(RequireProject(projectRoot)),"active.intent");

        /// <summary>同一操作と Settings の組に固定された復旧 journal の場所を返す。</summary>
        internal static string JournalPathForAsset(string projectRoot, string assetPath)
        {
            string project=RequireProject(projectRoot);
            if (!ValidRoot(assetPath)) throw new InvalidOperationException("Grass Settings asset path is invalid.");
            var intent=Open(project);
            if (intent==null) throw new InvalidOperationException("Grass operation record is unavailable.");
            string key=Omni.NativeDraw.Generation.GrassIndirectPlan.Hash(
                new System.Text.UTF8Encoding(false,true).GetBytes(assetPath.ToUpperInvariant()));
            return Path.Combine(DirectoryFor(project),intent.OperationId+".settings."+key+".journal");
        }

        internal static GrassSwitchIntent Create(string projectRoot, string sourceRoot, GrassSwitchIntent.Scope scope, string logPath)
        {
            string project=RequireProject(projectRoot);
            if (!Enum.IsDefined(typeof(GrassSwitchIntent.Scope),scope) || !ValidRoot(sourceRoot) ||
                string.IsNullOrWhiteSpace(logPath) || !Path.IsPathRooted(logPath) || !File.Exists(logPath))
                throw new InvalidOperationException("Grass operation inputs are unavailable or invalid.");
            string folder=DirectoryFor(project);
            EnsureDirectory(project,folder);
            string active=Path.Combine(folder,"active.intent");
            if (File.Exists(active) || Directory.Exists(active)) throw new InvalidOperationException("A Grass operation already exists.");
            string id=Guid.NewGuid().ToString("N");
            string manifest=Path.Combine(folder,id+".manifest.json"), checkpoint=Path.Combine(folder,id+".checkpoint.json");
            if (File.Exists(manifest) || File.Exists(checkpoint) || Directory.Exists(manifest) || Directory.Exists(checkpoint))
                throw new InvalidOperationException("Grass operation evidence destination is occupied.");
            var intent=scope==GrassSwitchIntent.Scope.LoadedScenes
                ? new GrassSwitchIntent(id,project,sourceRoot,OutputRoot,manifest,logPath,checkpoint,GrassSwitchIntent.Phase.Prepared,GrassSceneScopeSnapshot.Capture())
                : new GrassSwitchIntent(id,project,sourceRoot,OutputRoot,manifest,logPath,checkpoint,GrassSwitchIntent.Phase.Prepared,scope);
            intent.SaveNew(active);
            return intent;
        }

        internal static GrassSwitchIntent Open(string projectRoot)
        {
            string project=RequireProject(projectRoot), folder=DirectoryFor(project), active=Path.Combine(folder,"active.intent");
            CheckExistingPath(project,folder);
            if (Directory.Exists(active)) throw new InvalidOperationException("Grass operation record path is occupied by a directory.");
            if (!File.Exists(active)) return null;
            if ((File.GetAttributes(active)&FileAttributes.ReparsePoint)!=0) throw new InvalidOperationException("Grass operation record is a reparse point.");
            var intent=GrassSwitchIntent.Decode(File.ReadAllBytes(active));
            if (!string.Equals(intent.ProjectRoot,project,StringComparison.OrdinalIgnoreCase) || !ValidRoot(intent.SourceRoot) || intent.OutputRoot!=OutputRoot ||
                !string.Equals(intent.ManifestPath,Path.Combine(folder,intent.OperationId+".manifest.json"),StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(intent.CheckpointPath,Path.Combine(folder,intent.OperationId+".checkpoint.json"),StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Grass operation record does not belong to this project.");
            return intent;
        }

        /// <summary>復元済みの資産と退避記録を照合した後、完了済みの操作だけを退避する。</summary>
        internal static void ArchiveCompleted(string projectRoot)
        {
            string project=RequireProject(projectRoot), folder=DirectoryFor(project), active=Path.Combine(folder,"active.intent");
            var intent=Open(project);
            if (intent==null || intent.Current!=GrassSwitchIntent.Phase.Restored) throw new InvalidOperationException("Grass operation has not completed restoration.");
            string archive=Path.Combine(folder,intent.OperationId+".intent.retired");
            if (File.Exists(archive) || Directory.Exists(archive)) throw new InvalidOperationException("Grass operation archive is occupied.");
            byte[] original=File.ReadAllBytes(active);
            GrassUnityManifestStore.RetireRestoredPair(project,intent.ManifestPath,intent.CheckpointPath,
                intent.ManifestPath+"."+intent.OperationId+".retired",intent.CheckpointPath+"."+intent.OperationId+".retired");
            if (!System.Linq.Enumerable.SequenceEqual(original,File.ReadAllBytes(active))) throw new InvalidOperationException("Grass operation changed during verification.");
            File.Move(active,archive);
        }
        /// <summary>生成要求前で証拠ファイルが存在しない操作だけを取り消し、記録を保全する。</summary>
        internal static void CancelPrepared(string projectRoot)
        {
            string project=RequireProject(projectRoot), folder=DirectoryFor(project), active=Path.Combine(folder,"active.intent");
            var intent=Open(project);
            if (intent==null || intent.Current!=GrassSwitchIntent.Phase.Prepared) throw new InvalidOperationException("Grass operation is not prepared for cancellation.");
            if (File.Exists(intent.ManifestPath) || Directory.Exists(intent.ManifestPath) || File.Exists(intent.CheckpointPath) || Directory.Exists(intent.CheckpointPath))
                throw new InvalidOperationException("Grass operation evidence already exists; cancellation requires recovery.");
            string archive=Path.Combine(folder,intent.OperationId+".intent.cancelled");
            if (File.Exists(archive) || Directory.Exists(archive)) throw new InvalidOperationException("Grass cancellation archive is occupied.");
            byte[] original=File.ReadAllBytes(active);
            if (!System.Linq.Enumerable.SequenceEqual(intent.Encode(),original)) throw new InvalidOperationException("Grass operation changed during cancellation.");
            File.Move(active,archive);
        }
        private static string RequireProject(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || !Path.IsPathRooted(value)) throw new InvalidOperationException("Grass project path is invalid.");
            string path=Path.GetFullPath(value).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            if (!Directory.Exists(path) || (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) throw new InvalidOperationException("Grass project is unavailable or redirected.");
            return path;
        }
        private static bool ValidRoot(string path)
        {
            if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/",StringComparison.Ordinal) || path.IndexOfAny(new[]{'\\','\0','\r','\n'})>=0) return false;
            foreach (string segment in path.Split('/')) if (segment.Length==0 || segment=="." || segment==".." || segment.IndexOf(':')>=0) return false;
            return true;
        }
        private static void EnsureDirectory(string project,string folder)
        {
            string path=project;
            foreach(string part in new[]{"Library","Omni","GrassSwitch"})
            {
                path=Path.Combine(path,part);
                if (File.Exists(path)) throw new InvalidOperationException("Grass operation directory is occupied.");
                if (!Directory.Exists(path)) Directory.CreateDirectory(path);
                if ((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) throw new InvalidOperationException("Grass operation directory is redirected.");
            }
            if (!string.Equals(path,folder,StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Grass operation directory mismatch.");
        }
        private static void CheckExistingPath(string project,string folder)
        {
            string path=project;
            foreach(string part in new[]{"Library","Omni","GrassSwitch"})
            {
                path=Path.Combine(path,part);
                if (File.Exists(path)) throw new InvalidOperationException("Grass operation directory is occupied.");
                if (!Directory.Exists(path)) return;
                if ((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) throw new InvalidOperationException("Grass operation directory is redirected.");
            }
        }
    }
}