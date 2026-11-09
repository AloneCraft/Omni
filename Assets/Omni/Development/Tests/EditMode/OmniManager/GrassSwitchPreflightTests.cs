using System;
using System.IO;
using NUnit.Framework;
using Omni.Editor.Manager.NativeDraw.Grass;

namespace Omni.Editor.Manager.Tests
{
    public sealed class GrassSwitchPreflightTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void RejectedStart_PreservesPreparedIntentAndExistingInputs(bool existingCheckpoint)
        {
            string root = Path.GetFullPath(Path.Combine("Temp", "OmniGrassPreflightTests", Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(root);
            string intentPath = Path.Combine(root, "intent.dat"), manifest = Path.Combine(root, "manifest.json");
            string log = Path.Combine(root, "Editor.log"), checkpoint = Path.Combine(root, "checkpoint.json");
            try
            {
                if (existingCheckpoint)
                {
                    File.WriteAllText(log, "test-log");
                    File.WriteAllText(checkpoint, "do-not-overwrite");
                }
                var intent = new GrassSwitchIntent(Guid.NewGuid().ToString("N"), root, "Assets/Grass",
                    "Assets/Radial/GrassIndirect", manifest, log, checkpoint, GrassSwitchIntent.Phase.Prepared);
                intent.SaveNew(intentPath);
                var bridge = new GrassProductWorkflowBridge(intentPath, intent);
                if (existingCheckpoint) Assert.That(() => bridge.Begin(), Throws.TypeOf<InvalidOperationException>());
                else Assert.That(() => bridge.Begin(), Throws.TypeOf<FileNotFoundException>());
                Assert.That(GrassSwitchIntent.Decode(File.ReadAllBytes(intentPath)).Current, Is.EqualTo(GrassSwitchIntent.Phase.Prepared));
                Assert.That(File.Exists(manifest), Is.False);
                Assert.That(File.Exists(checkpoint), Is.EqualTo(existingCheckpoint));
                if (existingCheckpoint) Assert.That(File.ReadAllText(checkpoint), Is.EqualTo("do-not-overwrite"));
            }
            finally
            {
                foreach (string path in new[] { intentPath, log, checkpoint })
                    if (File.Exists(path)) File.Delete(path);
                if (Directory.Exists(root)) Directory.Delete(root);
            }
        }
    }
}
