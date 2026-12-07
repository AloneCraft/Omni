using System;
using System.IO;
using NUnit.Framework;
using Omni.Converter;
using UnityEngine;
using Omni.Editor.Manager.NativeDraw.Grass;
namespace Omni.Editor.Manager.Tests
{
    public sealed class GrassManagerOperationTests
    {
        [Test]
        public void ConverterPreparationOnlyResumesAnUnchangedReviewWithoutNewDiagnostics()
        {
            var before = new[] {"grass", "terrain"};
            Assert.That(OmniManagerWindow.CanResumePreparedReview("review", "review", before, Array.Empty<string>()), Is.True);
            Assert.That(OmniManagerWindow.CanResumePreparedReview("review", "review", before, new[] {"terrain"}), Is.True);
            Assert.That(OmniManagerWindow.CanResumePreparedReview("review", "changed", before, Array.Empty<string>()), Is.False);
            Assert.That(OmniManagerWindow.CanResumePreparedReview("review", "review", before, new[] {"other"}), Is.False);
        }

        [TestCase("different", MaterialScanScope.LoadedScenes, "scene", "converter", "ImportRequested", "OperationChanged")]
        [TestCase("operation", MaterialScanScope.ProjectAssets, "scene", "converter", "ImportRequested", "ScopeChanged")]
        [TestCase("operation", MaterialScanScope.LoadedScenes, "different", "converter", "ImportRequested", "SceneChanged")]
        [TestCase("operation", MaterialScanScope.LoadedScenes, "scene", "different", "ImportRequested", "ConverterChanged")]
        [TestCase("operation", MaterialScanScope.LoadedScenes, "scene", "converter", "ApplyRequested", "OperationChanged")]
        [TestCase("operation", MaterialScanScope.LoadedScenes, "scene", "converter", "ImportRequested", "None")]
        public void GrassContinuationRequiresTheOriginalRequestAfterCompilation(
            string operation, MaterialScanScope scope, string scene, string converter,
            string phase, string expected)
        {
            var pending = new OmniManagerWindow.PendingGrassRenderingSwitch
            {
                operation = "operation",
                scope = MaterialScanScope.LoadedScenes,
                scene = "scene",
                converter = "converter",
                domain = "original",
            };
            var reloaded = JsonUtility.FromJson<OmniManagerWindow.PendingGrassRenderingSwitch>(
                JsonUtility.ToJson(pending));
            Assert.That(reloaded.IsWaitingForReload("original"), Is.True);
            Assert.That(reloaded.IsWaitingForReload("reloaded"), Is.False);
            Assert.That(reloaded.Check(operation, scope, scene, converter,
                Enum.Parse<GrassSwitchIntent.Phase>(phase)).ToString(), Is.EqualTo(expected));
        }

        private static void Clean(string root)
        {
            string active=GrassManagerSession.IntentPath(root), folder=Path.GetDirectoryName(active);
            if(File.Exists(active))File.Delete(active);
            if(Directory.Exists(folder)) { foreach(string file in Directory.GetFiles(folder,"*.intent.cancelled"))File.Delete(file); Directory.Delete(folder); }
            string omni=Path.GetDirectoryName(folder); if(Directory.Exists(omni))Directory.Delete(omni);
            string library=Path.GetDirectoryName(omni); if(Directory.Exists(library))Directory.Delete(library);
            string log=Path.Combine(root,"editor.log");if(File.Exists(log))File.Delete(log);Directory.Delete(root);
        }
        private static string NewRoot() { string path=Path.GetFullPath(Path.Combine("Temp","OmniGrassOperation",Guid.NewGuid().ToString("N")));Directory.CreateDirectory(path);File.WriteAllText(Path.Combine(path,"editor.log"),"test");return path; }
        private static GrassManagerOperation Create(string root)=>new GrassManagerOperation(root,Path.Combine(root,"editor.log"),_=>Path.Combine(root,"journal"));
        [Test] public void AdvanceStopsForCompilationAndProcessesReadyStagesOnce()
        {
            int calls=0;
            Assert.That(GrassManagerOperation.DriveAdvance(()=>{ calls++; return GrassManagerOperation.Result.AwaitingCompilation; }),Is.EqualTo(GrassManagerOperation.Result.AwaitingCompilation));
            Assert.That(calls,Is.EqualTo(1));
            var stages=new System.Collections.Generic.Queue<GrassManagerOperation.Result>(new[]{GrassManagerOperation.Result.ReadyToRegister,GrassManagerOperation.Result.ReadyToApply,GrassManagerOperation.Result.Applied});
            Assert.That(GrassManagerOperation.DriveAdvance(()=>stages.Dequeue()),Is.EqualTo(GrassManagerOperation.Result.Applied));
            Assert.That(stages,Is.Empty);
            Assert.That(GrassManagerOperation.DriveAdvance(()=>GrassManagerOperation.Result.ExistingSwitch),Is.EqualTo(GrassManagerOperation.Result.ExistingSwitch));
        }
        [Test] public void AdvanceRejectsRepeatedOrUnexpectedStages()
        {
            int calls=0;
            Assert.That(()=>GrassManagerOperation.DriveAdvance(()=>{ calls++; return GrassManagerOperation.Result.ReadyToRegister; }),Throws.TypeOf<InvalidOperationException>());
            Assert.That(calls,Is.EqualTo(2));
            Assert.That(()=>GrassManagerOperation.DriveAdvance(()=>GrassManagerOperation.Result.Restored),Throws.TypeOf<InvalidOperationException>());
            Assert.That(()=>GrassManagerOperation.DriveAdvance(null),Throws.TypeOf<ArgumentNullException>());
        }
        [Test] public void NoGrassUsesExistingRouteAndAmbiguousRootsRefuse()
        {
            string root=NewRoot(); try { using(var op=Create(root)) {
                Assert.That(op.Step(true,GrassSwitchIntent.Scope.ProjectAssets,Array.Empty<string>(),null,null),Is.EqualTo(GrassManagerOperation.Result.ExistingSwitch));
                Assert.That(()=>op.Step(true,GrassSwitchIntent.Scope.ProjectAssets,new[]{"Assets/A","Assets/B"},null,null),Throws.TypeOf<InvalidOperationException>());
                Assert.That(GrassManagerSession.Open(root),Is.Null);
            }} finally { Clean(root); }
        }
        [Test] public void FailedPreflightArchivesPreparedRecordAndAllowsAnotherRequest()
        {
            string root=NewRoot(); try { using(var op=Create(root)) {
                Assert.That(()=>op.Step(true,GrassSwitchIntent.Scope.ProjectAssets,new[]{"Assets/NotInstalled"},null,null),Throws.TypeOf<InvalidOperationException>());
                Assert.That(GrassManagerSession.Open(root),Is.Null);
                string folder=Path.GetDirectoryName(GrassManagerSession.IntentPath(root)); Assert.That(Directory.GetFiles(folder,"*.intent.cancelled").Length,Is.EqualTo(1));
                Assert.That(()=>op.Step(true,GrassSwitchIntent.Scope.ProjectAssets,new[]{"Assets/NotInstalled"},null,null),Throws.TypeOf<InvalidOperationException>());
                Assert.That(GrassManagerSession.Open(root),Is.Null); Assert.That(Directory.GetFiles(folder,"*.intent.cancelled").Length,Is.EqualTo(2));
            }} finally { Clean(root); }
        }
        private sealed class RegistrationProbe : IDisposable
        {
            internal int Disposals;
            public void Dispose() { Disposals++; }
        }
        [Test] public void AppliedRegistrationSurvivesOwnerHandoff()
        {
            string root=NewRoot(); GrassManagerOperation previous=null, next=null;
            var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
            var ownerField=typeof(GrassAppliedRegistrationRecovery).GetField("owner",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
            try
            {
                Assert.That(ownerField.GetValue(null),Is.Null);
                var intent=GrassManagerSession.Create(root,"Assets/Grass",GrassSwitchIntent.Scope.ProjectAssets,Path.Combine(root,"editor.log"));
                string path=GrassManagerSession.IntentPath(root);
                while(intent.Current!=GrassSwitchIntent.Phase.Applied) { var successor=intent.Advance(intent.Current,(GrassSwitchIntent.Phase)((int)intent.Current+1)); intent.SaveNext(path,successor); intent=successor; }
                var lease=new RegistrationProbe();
                var coordinator=new GrassSwitchCoordinator(path,intent,_=>Path.Combine(root,"journal"));
                typeof(GrassSwitchCoordinator).GetField("registration",flags).SetValue(coordinator,lease);
                previous=Create(root); next=Create(root);
                typeof(GrassManagerOperation).GetField("coordinator",flags).SetValue(previous,coordinator);
                typeof(GrassManagerOperation).GetField("operationId",flags).SetValue(previous,intent.OperationId);
                Assert.That(()=>GrassAppliedRegistrationRecovery.RetainApplied(null),Throws.TypeOf<ArgumentNullException>());
                Assert.That(()=>GrassAppliedRegistrationRecovery.RetainApplied(next),Throws.TypeOf<InvalidOperationException>());
                var emptyCoordinator=new GrassSwitchCoordinator(path,intent,_=>Path.Combine(root,"journal"));
                typeof(GrassManagerOperation).GetField("coordinator",flags).SetValue(next,emptyCoordinator);
                typeof(GrassManagerOperation).GetField("operationId",flags).SetValue(next,intent.OperationId);
                Assert.That(()=>GrassAppliedRegistrationRecovery.RetainApplied(next),Throws.TypeOf<InvalidOperationException>());
                next.Dispose();
                GrassAppliedRegistrationRecovery.RetainApplied(previous);
                GrassAppliedRegistrationRecovery.RetainApplied(previous);
                Assert.That(()=>next.Step(false,GrassSwitchIntent.Scope.ProjectAssets,new[]{"Assets/Grass"},null,null),Throws.TypeOf<InvalidOperationException>());
                Assert.That(lease.Disposals,Is.Zero);
                Assert.That(() => next.Step(false, GrassSwitchIntent.Scope.ProjectAssets, new[] { "Assets/Grass" }, null, () => true),
                    Throws.TypeOf<InvalidOperationException>());
                Assert.That(GrassManagerSession.Open(root).Current, Is.EqualTo(GrassSwitchIntent.Phase.Applied));
                Assert.That(ownerField.GetValue(null), Is.SameAs(previous));
                next.Dispose();
                Assert.That(lease.Disposals, Is.Zero, "A rejected restore must leave the applied registration alive.");
                Assert.That(next.Step(true,GrassSwitchIntent.Scope.ProjectAssets,new[]{"Assets/Grass"},null,null),Is.EqualTo(GrassManagerOperation.Result.Applied));
                Assert.That(ownerField.GetValue(null),Is.Null);
                previous.Dispose(); Assert.That(lease.Disposals,Is.Zero);
                next.Dispose(); Assert.That(lease.Disposals,Is.EqualTo(1));
            }
            finally { ownerField.SetValue(null,null); previous?.Dispose(); next?.Dispose(); Clean(root); }
        }
        [Test] public void MissingVerifierAndWrongScopePreserveAppliedIntent()
        {
            string root=NewRoot(); try {
                var intent=GrassManagerSession.Create(root,"Assets/Grass",GrassSwitchIntent.Scope.ProjectAssets,Path.Combine(root,"editor.log"));
                string path=GrassManagerSession.IntentPath(root);
                while(intent.Current!=GrassSwitchIntent.Phase.Applied) { var next=intent.Advance(intent.Current,(GrassSwitchIntent.Phase)((int)intent.Current+1));intent.SaveNext(path,next);intent=next; }
                using(var op=Create(root)) {
                    Assert.That(()=>op.Step(false,GrassSwitchIntent.Scope.ProjectAssets,new[]{"Assets/Grass"},null,null),Throws.TypeOf<InvalidOperationException>());
                    Assert.That(()=>op.Step(false,GrassSwitchIntent.Scope.LoadedScenes,new[]{"Assets/Grass"},null,()=>true),Throws.TypeOf<InvalidOperationException>());
                    Assert.That(GrassManagerSession.Open(root).Current,Is.EqualTo(GrassSwitchIntent.Phase.Applied));
                }
            } finally { Clean(root); }
        }
    }
}
