using System;
using System.IO;
using NUnit.Framework;
using Omni.Editor.Manager.NativeDraw.Grass;
namespace Omni.Editor.Manager.Tests
{
    public sealed class GrassManagerSessionTests
    {
        private static void Clean(string root) { string path=GrassManagerSession.IntentPath(root); if(File.Exists(path)) File.Delete(path); string folder=Path.GetDirectoryName(path); if(Directory.Exists(folder)) Directory.Delete(folder); string omni=Path.GetDirectoryName(folder); if(Directory.Exists(omni)) Directory.Delete(omni); string library=Path.GetDirectoryName(omni); if(Directory.Exists(library)) Directory.Delete(library); string log=Path.Combine(root,"editor.log"); if(File.Exists(log)) File.Delete(log); Directory.Delete(root); }
        [Test]
        public void CreateAndReopenPreserveContextAndRejectOverwrite()
        {
            string root=Path.GetFullPath(Path.Combine("Temp","OmniGrassSession",Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(root); string log=Path.Combine(root,"editor.log"); File.WriteAllText(log,"test");
            try
            {
                Assert.That(GrassManagerSession.Open(root),Is.Null);
                var first=GrassManagerSession.Create(root,"Assets/Grass",GrassSwitchIntent.Scope.ProjectAssets,log);
                var reopened=GrassManagerSession.Open(root);
                Assert.That(reopened.OperationId,Is.EqualTo(first.OperationId));
                Assert.That(reopened.TargetScope,Is.EqualTo(GrassSwitchIntent.Scope.ProjectAssets));
                Assert.That(reopened.Current,Is.EqualTo(GrassSwitchIntent.Phase.Prepared));
                Assert.That(()=>GrassManagerSession.Create(root,"Assets/Other",GrassSwitchIntent.Scope.ProjectAssets,log),Throws.TypeOf<InvalidOperationException>());
                Assert.That(GrassManagerSession.Open(root).OperationId,Is.EqualTo(first.OperationId));
            }
            finally { Clean(root); }
        }
        [Test]
        public void ReopenRejectsDirectoryOccupyingOperationRecord()
        {
            string root=Path.GetFullPath(Path.Combine("Temp","OmniGrassSession",Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(root);
            string active=GrassManagerSession.IntentPath(root);
            Directory.CreateDirectory(active);
            try
            {
                Assert.That(()=>GrassManagerSession.Open(root),Throws.TypeOf<InvalidOperationException>());
                Assert.That(Directory.Exists(active),Is.True);
            }
            finally { Directory.Delete(active); Clean(root); }
        }
        [Test]
        public void JournalPathsRemainStableAndSeparateAcrossSessions()
        {
            string first=Path.GetFullPath(Path.Combine("Temp","OmniGrassSession",Guid.NewGuid().ToString("N")));
            string second=Path.GetFullPath(Path.Combine("Temp","OmniGrassSession",Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(first); Directory.CreateDirectory(second);
            string firstLog=Path.Combine(first,"editor.log"), secondLog=Path.Combine(second,"editor.log");
            File.WriteAllText(firstLog,"test"); File.WriteAllText(secondLog,"test");
            try
            {
                Assert.That(()=>GrassManagerSession.JournalPathForAsset(first,"Assets/Grass/A.asset"),Throws.TypeOf<InvalidOperationException>());
                GrassManagerSession.Create(first,"Assets/Grass",GrassSwitchIntent.Scope.ProjectAssets,firstLog);
                GrassManagerSession.Create(second,"Assets/Grass",GrassSwitchIntent.Scope.ProjectAssets,secondLog);
                string path=GrassManagerSession.JournalPathForAsset(first,"Assets/Grass/A.asset");
                Assert.That(()=>GrassManagerSession.JournalPathForAsset(first,"assets/grass/a.asset"),Throws.TypeOf<InvalidOperationException>());
                Assert.That(GrassManagerSession.JournalPathForAsset(first,"Assets/Grass/a.asset"),Is.EqualTo(path));
                Assert.That(GrassManagerSession.JournalPathForAsset(first,"Assets/Grass/B.asset"),Is.Not.EqualTo(path));
                Assert.That(GrassManagerSession.JournalPathForAsset(second,"Assets/Grass/A.asset"),Is.Not.EqualTo(path));
                Assert.That(Path.GetDirectoryName(path),Is.EqualTo(Path.GetDirectoryName(GrassManagerSession.IntentPath(first))));
                Assert.That(()=>GrassManagerSession.JournalPathForAsset(first,"Assets/../outside.asset"),Throws.TypeOf<InvalidOperationException>());
                Assert.That(File.Exists(path),Is.False);
            }
            finally { Clean(first); Clean(second); }
        }
        [Test]
        public void RejectsInvalidRootsBeforeCreatingOperationRecord()
        {
            string root=Path.GetFullPath(Path.Combine("Temp","OmniGrassSession",Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(root); string log=Path.Combine(root,"editor.log"); File.WriteAllText(log,"test");
            try
            {
                foreach(string value in new[]{"Assets/../Other","Assets//Grass","Packages/Grass","Assets/Grass\\Other"})
                    Assert.That(()=>GrassManagerSession.Create(root,value,GrassSwitchIntent.Scope.ProjectAssets,log),Throws.TypeOf<InvalidOperationException>());
                Assert.That(File.Exists(GrassManagerSession.IntentPath(root)),Is.False);
            }
            finally { Clean(root); }
        }
        [Test]
        public void ReopenRejectsRecordForAnotherProject()
        {
            string first=Path.GetFullPath(Path.Combine("Temp","OmniGrassSession",Guid.NewGuid().ToString("N")));
            string second=Path.GetFullPath(Path.Combine("Temp","OmniGrassSession",Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(first); Directory.CreateDirectory(second); string log=Path.Combine(first,"editor.log");File.WriteAllText(log,"test");
            try
            {
                GrassManagerSession.Create(first,"Assets/Grass",GrassSwitchIntent.Scope.ProjectAssets,log);
                string target=GrassManagerSession.IntentPath(second);Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(GrassManagerSession.IntentPath(first),target);
                Assert.That(()=>GrassManagerSession.Open(second),Throws.TypeOf<InvalidOperationException>());
            }
            finally { Clean(first);Clean(second); }
        }
        [Test]
        public void CompletedSessionCannotArchiveWithoutRestoredEvidence()
        {
            string root=Path.GetFullPath(Path.Combine("Temp","OmniGrassSession",Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(root); string log=Path.Combine(root,"editor.log"); File.WriteAllText(log,"test");
            try
            {
                var intent=GrassManagerSession.Create(root,"Assets/Grass",GrassSwitchIntent.Scope.ProjectAssets,log);
                Assert.That(()=>GrassManagerSession.ArchiveCompleted(root),Throws.TypeOf<InvalidOperationException>());
                string path=GrassManagerSession.IntentPath(root);
                while(intent.Current!=GrassSwitchIntent.Phase.Restored) { var next=intent.Advance(intent.Current,(GrassSwitchIntent.Phase)((int)intent.Current+1)); intent.SaveNext(path,next); intent=next; }
                Assert.That(()=>GrassManagerSession.ArchiveCompleted(root),Throws.Exception);
                Assert.That(GrassManagerSession.Open(root).OperationId,Is.EqualTo(intent.OperationId));
            }
            finally { Clean(root); }
        }        [Test]
        public void PreparedCancellationPreservesRecordAndRejectsEvidence()
        {
            string root=Path.GetFullPath(Path.Combine("Temp","OmniGrassSession",Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(root); string log=Path.Combine(root,"editor.log"); File.WriteAllText(log,"test"); string archive=null;
            try
            {
                var intent=GrassManagerSession.Create(root,"Assets/Grass",GrassSwitchIntent.Scope.ProjectAssets,log);
                string active=GrassManagerSession.IntentPath(root); archive=Path.Combine(Path.GetDirectoryName(active),intent.OperationId+".intent.cancelled");
                File.WriteAllText(intent.ManifestPath,"occupied");
                Assert.That(()=>GrassManagerSession.CancelPrepared(root),Throws.TypeOf<InvalidOperationException>());
                Assert.That(File.Exists(active),Is.True); File.Delete(intent.ManifestPath);
                GrassManagerSession.CancelPrepared(root);
                Assert.That(GrassManagerSession.Open(root),Is.Null); Assert.That(File.Exists(archive),Is.True);
                Assert.That(GrassSwitchIntent.Decode(File.ReadAllBytes(archive)).OperationId,Is.EqualTo(intent.OperationId));
                var next=GrassManagerSession.Create(root,"Assets/Grass",GrassSwitchIntent.Scope.ProjectAssets,log);
                Assert.That(next.OperationId,Is.Not.EqualTo(intent.OperationId));
                var pending=next.Advance(GrassSwitchIntent.Phase.Prepared,GrassSwitchIntent.Phase.ImportRequested); next.SaveNext(active,pending);
                Assert.That(()=>GrassManagerSession.CancelPrepared(root),Throws.TypeOf<InvalidOperationException>()); Assert.That(GrassManagerSession.Open(root).Current,Is.EqualTo(GrassSwitchIntent.Phase.ImportRequested));
            }
            finally { if(archive!=null && File.Exists(archive)) File.Delete(archive); Clean(root); }
        }    }
}