using System;
using System.IO;
using System.Linq;
using System.Reflection;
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
        public void ScreenshotCompletion_RequiresCompletePngEndChunk(){
            var type=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("Omni.EarthToMoon.Editor.EarthToMoonAutomation"))
                .FirstOrDefault(t=>t!=null);
            Assert.That(type,Is.Not.Null);
            var method=type.GetMethod("IsCompletePngFile",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
            Assert.That(method,Is.Not.Null,"非同期ScreenCaptureの書込み完了を検証する接合点が必要です。");

            string directory=Path.Combine(Path.GetTempPath(),"Omni-EarthToMoon-Capture-"+Guid.NewGuid().ToString("N"));
            string path=Path.Combine(directory,"capture.png");
            Directory.CreateDirectory(directory);
            try{
                Assert.That((bool)method.Invoke(null,new object[]{path}),Is.False,"未生成ファイルを完了扱いしてはいけません。");
                File.WriteAllBytes(path,new byte[]{137,80,78,71,13,10,26,10,0,0,0,0});
                Assert.That((bool)method.Invoke(null,new object[]{path}),Is.False,"PNG終端が未書込みのファイルを完了扱いしてはいけません。");
                File.WriteAllBytes(path,new byte[]{137,80,78,71,13,10,26,10,0,0,0,0,73,69,78,68,174,66,96,130});
                Assert.That((bool)method.Invoke(null,new object[]{path}),Is.True,"IENDまで書かれたPNGを完了として認識できません。");
            }finally{
                if(Directory.Exists(directory)){Directory.Delete(directory,true);}
            }
        }

        [Test]
        public void AcceptanceCaptureCommand_BuildsUniqueConditionPathAndRejectsTraversal(){
            var type=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("Omni.EarthToMoon.Editor.EarthToMoonAutomation"))
                .FirstOrDefault(t=>t!=null);
            Assert.That(type,Is.Not.Null);
            var method=type.GetMethod("BuildAcceptanceCaptureRelativePath",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
            Assert.That(method,Is.Not.Null,"受入画像名をコマンド条件から一意に決める接合点が必要です。");

            string first=(string)method.Invoke(null,new object[]{"acceptance-capture:radial-foundation-01:12:first:foundation-on:shadows-off"});
            string settled=(string)method.Invoke(null,new object[]{"acceptance-capture:radial-foundation-01:12:settled:foundation-on:shadows-off"});
            Assert.That(first,Is.EqualTo("Logs/EarthToMoon/Acceptance/radial-foundation-01/t12-first-foundation-on-shadows-off.png"));
            Assert.That(settled,Is.Not.EqualTo(first));

            var traversal=Assert.Throws<TargetInvocationException>(()=>method.Invoke(null,
                new object[]{"acceptance-capture:../outside:12:first:foundation-on:shadows-on"}));
            Assert.That(traversal.InnerException,Is.TypeOf<ArgumentException>());

            var standardMethod=type.GetMethod("BuildStandardAcceptanceCaptureRelativePath",
                BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
            Assert.That(standardMethod,Is.Not.Null,"Standard比較画像にも一意な受入パスが必要です。");
            string standard=(string)standardMethod.Invoke(null,
                new object[]{"standard-acceptance-capture:standard-foundation-01:12"});
            Assert.That(standard,Is.EqualTo(
                "Logs/EarthToMoon/Acceptance/standard-foundation-01/standard-t12.png"));
            var invalidStandard=Assert.Throws<TargetInvocationException>(()=>standardMethod.Invoke(null,
                new object[]{"standard-acceptance-capture:standard-foundation-01:15"}));
            Assert.That(invalidStandard.InnerException,Is.TypeOf<ArgumentException>());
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
