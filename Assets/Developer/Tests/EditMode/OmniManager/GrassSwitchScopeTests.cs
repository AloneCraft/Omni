using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using Omni.Editor.Manager.NativeDraw.Grass;

namespace Omni.Editor.Manager.Tests
{
    public sealed class GrassSwitchScopeTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void ScopePersistsAndCannotCrossWorkflow(bool scene)
        {
            string root = Path.GetFullPath(Path.Combine("Temp", "OmniGrassScopeTests", Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(root);
            string path = Path.Combine(root, "intent.dat"), manifest = Path.Combine(root, "manifest.json");
            string log = Path.Combine(root, "Editor.log"), checkpoint = Path.Combine(root, "checkpoint.json");
            try
            {
                var scope = scene ? GrassSwitchIntent.Scope.LoadedScenes : GrassSwitchIntent.Scope.ProjectAssets;
                var intent = new GrassSwitchIntent(Guid.NewGuid().ToString("N"), root, "Assets/Grass", "Assets/Radial/Grass", manifest, log, checkpoint, GrassSwitchIntent.Phase.Prepared, scope);
                intent.SaveNew(path);
                var saved = GrassSwitchIntent.Decode(File.ReadAllBytes(path));
                Assert.That(saved.TargetScope, Is.EqualTo(scope));
                var altered = new GrassSwitchIntent(intent.OperationId, root, intent.SourceRoot, intent.OutputRoot, manifest, log, checkpoint,
                    GrassSwitchIntent.Phase.ImportRequested, scene ? GrassSwitchIntent.Scope.ProjectAssets : GrassSwitchIntent.Scope.LoadedScenes);
                Assert.That(() => saved.SaveNext(path, altered), Throws.TypeOf<InvalidOperationException>());
                Assert.That(GrassSwitchIntent.Decode(File.ReadAllBytes(path)).Current, Is.EqualTo(GrassSwitchIntent.Phase.Prepared));
                if (!scene)
                {
                    var bridge = new GrassProductWorkflowBridge(path, intent);
                    Assert.That(() => bridge.RestoreScene(_ => Path.Combine(root, "journal"), () => true), Throws.TypeOf<InvalidOperationException>());
                    Assert.That(GrassSwitchIntent.Decode(File.ReadAllBytes(path)).Current, Is.EqualTo(GrassSwitchIntent.Phase.Prepared));
                }
                if (scene)
                {
                    Assert.That(() => new GrassProductWorkflowBridge(path, intent).Begin(), Throws.TypeOf<InvalidOperationException>());
                    Assert.That(File.Exists(manifest), Is.False);
                    Assert.That(File.Exists(checkpoint), Is.False);
                }
                var next = saved.Advance(GrassSwitchIntent.Phase.Prepared, GrassSwitchIntent.Phase.ImportRequested);
                saved.SaveNext(path, next);
                Assert.That(GrassSwitchIntent.Decode(File.ReadAllBytes(path)).TargetScope, Is.EqualTo(scope));
                var bad = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(intent.Encode()).Replace(scope.ToString(), "0"));
                Assert.That(() => GrassSwitchIntent.Decode(bad), Throws.TypeOf<InvalidOperationException>());
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
                if (Directory.Exists(root)) Directory.Delete(root);
            }
        }

        [Test]
        public void LegacyIntentRemainsByteCompatibleAfterReload()
        {
            string root = Path.GetFullPath(Path.Combine("Temp", "OmniGrassScopeLegacy"));
            var intent = new GrassSwitchIntent(Guid.NewGuid().ToString("N"), root, "Assets/Grass", "Assets/Radial/Grass", Path.Combine(root,"manifest"), Path.Combine(root,"log"), Path.Combine(root,"checkpoint"), GrassSwitchIntent.Phase.Prepared);
            byte[] bytes = intent.Encode();
            var restored = GrassSwitchIntent.Decode(bytes);
            Assert.That(Encoding.UTF8.GetString(bytes), Does.StartWith("grass-switch-v3\n"));
            Assert.That(restored.TargetScope, Is.EqualTo(GrassSwitchIntent.Scope.ProjectAssets));
            Assert.That(restored.Encode(), Is.EqualTo(bytes));
        }
    }
}
