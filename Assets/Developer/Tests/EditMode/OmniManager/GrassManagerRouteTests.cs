using System;
using System.IO;
using NUnit.Framework;
using Omni.Editor.Manager.NativeDraw.Grass;
namespace Omni.Editor.Manager.Tests
{
    public sealed class GrassManagerRouteTests
    {
        private static GrassSwitchIntent Intent(GrassSwitchIntent.Phase phase, GrassSwitchIntent.Scope scope=GrassSwitchIntent.Scope.ProjectAssets)
        {
            string root=Path.GetFullPath(Path.Combine("Temp","GrassRoute"));
            return new GrassSwitchIntent(Guid.NewGuid().ToString("N"),root,"Assets/Grass","Assets/Radial/Grass",Path.Combine(root,"manifest"),Path.Combine(root,"log"),Path.Combine(root,"checkpoint"),phase,scope);
        }
        [Test] public void NewOperationsOnlyStartForOneRecognizedRoot()
        {
            var scope=GrassSwitchIntent.Scope.ProjectAssets;
            Assert.That(GrassManagerRoute.Decide(true,scope,Array.Empty<string>(),null),Is.EqualTo(GrassManagerRoute.Decision.ExistingSwitch));
            Assert.That(GrassManagerRoute.Decide(true,scope,new[]{"Assets/Grass"},null),Is.EqualTo(GrassManagerRoute.Decision.BeginGrass));
            Assert.That(GrassManagerRoute.Decide(false,scope,new[]{"Assets/Grass"},null),Is.EqualTo(GrassManagerRoute.Decision.ExistingSwitch));
            Assert.That(GrassManagerRoute.Decide(true,scope,new[]{"Assets/A","Assets/B"},null),Is.EqualTo(GrassManagerRoute.Decision.Refuse));
        }
        [Test] public void ExistingOperationRequiresMatchingScopeAndRoot()
        {
            var intent=Intent(GrassSwitchIntent.Phase.Applied); var scope=GrassSwitchIntent.Scope.ProjectAssets;
            Assert.That(GrassManagerRoute.Decide(true,scope,new[]{"Assets/Other"},intent),Is.EqualTo(GrassManagerRoute.Decision.Refuse));
            Assert.That(GrassManagerRoute.Decide(true,GrassSwitchIntent.Scope.LoadedScenes,new[]{"Assets/Grass"},intent),Is.EqualTo(GrassManagerRoute.Decision.Refuse));
            Assert.That(GrassManagerRoute.Decide(false,scope,Array.Empty<string>(),intent),Is.EqualTo(GrassManagerRoute.Decision.Refuse));
            Assert.That(GrassManagerRoute.Decide(false,scope,new[]{"Assets/Grass"},intent),Is.EqualTo(GrassManagerRoute.Decision.RestoreGrass));
        }
        [Test] public void IncompleteOperationsDoNotCrossDirections()
        {
            var scope=GrassSwitchIntent.Scope.ProjectAssets; var roots=new[]{"Assets/Grass"};
            foreach(var phase in new[]{GrassSwitchIntent.Phase.Prepared,GrassSwitchIntent.Phase.ImportRequested,GrassSwitchIntent.Phase.Imported,GrassSwitchIntent.Phase.RegistrationRequested,GrassSwitchIntent.Phase.Registered})
            { Assert.That(GrassManagerRoute.Decide(true,scope,roots,Intent(phase)),Is.EqualTo(GrassManagerRoute.Decision.AdvanceGrass)); Assert.That(GrassManagerRoute.Decide(false,scope,roots,Intent(phase)),Is.EqualTo(GrassManagerRoute.Decision.Refuse)); }
            Assert.That(GrassManagerRoute.Decide(true,scope,roots,Intent(GrassSwitchIntent.Phase.ApplyRequested)),Is.EqualTo(GrassManagerRoute.Decision.Refuse));
            Assert.That(GrassManagerRoute.Decide(false,scope,roots,Intent(GrassSwitchIntent.Phase.RestoreRequested)),Is.EqualTo(GrassManagerRoute.Decision.RecoverRestore));
            Assert.That(GrassManagerRoute.Decide(true,scope,roots,Intent(GrassSwitchIntent.Phase.RestoreRequested)),Is.EqualTo(GrassManagerRoute.Decision.Refuse));
            Assert.That(GrassManagerRoute.Decide(true,scope,roots,Intent(GrassSwitchIntent.Phase.Applied)),Is.EqualTo(GrassManagerRoute.Decision.AlreadyApplied));
        }
    }
}