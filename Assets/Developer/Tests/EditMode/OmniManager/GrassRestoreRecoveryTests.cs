using System;
using System.IO;
using NUnit.Framework;
using Omni.Editor.Manager.NativeDraw.Grass;
namespace Omni.Editor.Manager.Tests
{
    public sealed class GrassRestoreRecoveryTests
    {
        [Test]
        public void RefusedRestoreLeavesPendingAndOrdinaryRetryIsRejected()
        {
            string root=Path.GetFullPath(Path.Combine("Temp","OmniGrassRecovery",Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(root);
            string path=Path.Combine(root,"intent.dat");
            try
            {
                var intent=new GrassSwitchIntent(Guid.NewGuid().ToString("N"),root,"Assets/Grass","Assets/Radial/Grass",Path.Combine(root,"manifest"),Path.Combine(root,"log"),Path.Combine(root,"checkpoint"),GrassSwitchIntent.Phase.Applied);
                intent.SaveNew(path); var driver=new GrassSwitchDriver(path); int calls=0;
                Assert.That(()=>driver.RequestRestore(()=>{calls++; throw new InvalidOperationException("external reference");}),Throws.TypeOf<InvalidOperationException>());
                Assert.That(driver.Read().Current,Is.EqualTo(GrassSwitchIntent.Phase.RestoreRequested));
                Assert.That(()=>driver.RequestRestore(()=>calls++),Throws.TypeOf<InvalidOperationException>());
                Assert.That(calls,Is.EqualTo(1));
            }
            finally { if(File.Exists(path))File.Delete(path); if(Directory.Exists(root))Directory.Delete(root); }
        }
        [Test]
        public void PendingRestoreOnlyCompletesAfterSuccessfulRecovery()
        {
            string root=Path.GetFullPath(Path.Combine("Temp","OmniGrassRecovery",Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(root); string path=Path.Combine(root,"intent.dat");
            try
            {
                var intent=new GrassSwitchIntent(Guid.NewGuid().ToString("N"),root,"Assets/Grass","Assets/Radial/Grass",Path.Combine(root,"manifest"),Path.Combine(root,"log"),Path.Combine(root,"checkpoint"),GrassSwitchIntent.Phase.RestoreRequested);
                intent.SaveNew(path); var driver=new GrassSwitchDriver(path); int calls=0;
                Assert.That(()=>driver.RecoverPendingRestore(()=>{calls++;throw new InvalidOperationException("not safe");}),Throws.TypeOf<InvalidOperationException>());
                Assert.That(driver.Read().Current,Is.EqualTo(GrassSwitchIntent.Phase.RestoreRequested));
                driver.RecoverPendingRestore(()=>calls++);
                Assert.That(driver.Read().Current,Is.EqualTo(GrassSwitchIntent.Phase.Restored));
                Assert.That(()=>driver.RecoverPendingRestore(()=>calls++),Throws.TypeOf<InvalidOperationException>());
                Assert.That(calls,Is.EqualTo(2));
            }
            finally { if(File.Exists(path))File.Delete(path); if(Directory.Exists(root))Directory.Delete(root); }
        }    }
}