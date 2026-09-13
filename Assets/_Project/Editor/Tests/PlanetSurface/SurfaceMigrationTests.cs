using System;
using System.Linq;
using NUnit.Framework;

namespace Omni.PlanetSurface.Tests{
    /// <summary>保存済みEarthToMoonが新しい共有地形・材質・接地契約へ配線されていることを検証します。</summary>
    public sealed class SurfaceMigrationTests{
        [Test]
        public void SurfaceInspection_RejectsEditModeAndRestoreIsIdempotent(){
            var type=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("Omni.EarthToMoon.Editor.EarthToMoonAutomation"))
                .FirstOrDefault(t=>t!=null);
            Assert.That(type,Is.Not.Null);
            var method=type.GetMethod("SetSurfaceInspection");Assert.That(method,Is.Not.Null);
            var failure=Assert.Throws<System.Reflection.TargetInvocationException>(()=>method.Invoke(null,new object[]{true}));
            Assert.That(failure.InnerException,Is.TypeOf<InvalidOperationException>());
            Assert.DoesNotThrow(()=>method.Invoke(null,new object[]{false}));
            Assert.DoesNotThrow(()=>method.Invoke(null,new object[]{false}));
        }

        [Test]
        public void StoredEarthToMoon_UsesProceduralSurfaceWithoutLegacyColorArray(){
            var type=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("Omni.EarthToMoon.Editor.EarthToMoonProceduralMigration"))
                .FirstOrDefault(t=>t!=null);
            Assert.That(type,Is.Not.Null,"保存済みシーンの移行検証が必要です。");
            var method=type.GetMethod("ValidateStoredScene");Assert.That(method,Is.Not.Null);
            Assert.DoesNotThrow(()=>method.Invoke(null,null));
        }
    }
}
