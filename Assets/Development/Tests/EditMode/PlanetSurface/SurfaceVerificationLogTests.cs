using System;
using System.Globalization;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omni.PlanetSurface.Tests{
    /// <summary>日付跨ぎ、ミリ秒、文化圏の独立性、Unity通常・エラーログの時刻を検証します。</summary>
    public sealed class SurfaceVerificationLogTests{
        [Test]
        public void Format_PreservesTagsAndUsesJstMillisecondsRegardlessOfInputOffsetOrCulture(){
            var instant=new DateTimeOffset(2026,9,11,22,23,15,123,TimeSpan.Zero);
            const string message="[PlanetSurfaceVerification] api=WebGPU";
            CultureInfo previous=CultureInfo.CurrentCulture;
            try{
                CultureInfo.CurrentCulture=new CultureInfo("ar-SA");
                string expected="[2026-09-12 07:23:15.123 JST] "+message;
                Assert.That(SurfaceVerificationLog.Format(message,instant),Is.EqualTo(expected));
                Assert.That(SurfaceVerificationLog.Format(message,instant.ToOffset(TimeSpan.FromHours(-7))),Is.EqualTo(expected));
                Assert.Throws<ArgumentNullException>(()=>SurfaceVerificationLog.Format(null,instant));
            }finally{CultureInfo.CurrentCulture=previous;}
        }
        [Test]
        public void InfoAndError_BothEmitTimestampedUnityMessages(){
            const string timestamp=@"^\[\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} JST\] ";
            LogAssert.Expect(LogType.Log,new Regex(timestamp+@"\[PlanetSurfaceVerification\] clock-test$"));
            SurfaceVerificationLog.Info("[PlanetSurfaceVerification] clock-test");
            LogAssert.Expect(LogType.Error,new Regex(timestamp+"clock-error$"));
            SurfaceVerificationLog.Error("clock-error");
        }
    }
}
