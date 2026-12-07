using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.SolarSystem.Ephemeris;
using static Omni.SolarSystem.Tests.SolarTestFrames;

namespace Omni.SolarSystem.Tests{
    /// <summary>
    /// 天体の照明と影（SolarShadingModel、Shaders/SolarBodyLit.shader、SolarRing.shader）の検査。
    /// 影の式は円板の重なり面積（太陽円板のうち掩蔽体に隠されない割合）で、皆既日食・皆既月食は暦から予測した時刻の CPU 参照で確かめます。
    /// シェーダーは静的な約束（keyword を使わない、全パスで UnityPerMaterial が同一、深度を書くパスは不変関数を通す）を検査します。
    /// </summary>
    public sealed class SolarSystemShadingTests{
        private const string BodyShader="Assets/Omni/Demos/SolarSystem/Shaders/SolarBodyLit.shader";
        private const string RingShader="Assets/Omni/Demos/SolarSystem/Shaders/SolarRing.shader";

        [Test]
        public void DiscVisibleFractionHasTheExpectedAnalyticCases(){
            const double sun=0.00465;
            Assert.That(SolarShadingModel.DiscVisibleFraction(sun,0.004,0.02),Is.EqualTo(1.0));                    // 分離
            Assert.That(SolarShadingModel.DiscVisibleFraction(sun,0.006,0.0005),Is.EqualTo(0.0));                  // 皆既（掩蔽体が大きく、中心がほぼ重なる）
            Assert.That(SolarShadingModel.DiscVisibleFraction(sun,0.0045,0.0),Is.EqualTo(1-(0.0045*0.0045)/(sun*sun)).Within(1e-12)); // 金環
            Assert.That(SolarShadingModel.DiscVisibleFraction(sun,0.0044,sun+0.0044),Is.EqualTo(1.0).Within(1e-12));                   // 外接
            Assert.That(SolarShadingModel.DiscVisibleFraction(sun,sun,sun),Is.EqualTo(0.608).Within(0.002));     // 同じ大きさの 2 円が半径だけ離れる: 重なり 39.1%
            double previous=0;
            for(int i=0;i<=40;i++){
                double separation=i*(sun+0.0044)/40;
                double visible=SolarShadingModel.DiscVisibleFraction(sun,0.0044,separation);
                Assert.That(visible,Is.InRange(0,1));
                Assert.That(visible,Is.GreaterThanOrEqualTo(previous-1e-12),$"半影は離れるほど明るくなる（{separation}）");
                previous=visible;
            }
        }

        [Test]
        public void IrradianceFollowsTheCompressedInverseSquareLaw(){
            SolarShadingData data=ShadingAt(new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc));
            double earthDistance=0;
            var frame=new SolarSystemFrame();
            SolarSystemEphemeris.Evaluate(SolarTime.UtcToTtSeconds(new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc)),SolarSystemEphemeris.DefaultMoonMassFraction,frame);
            earthDistance=frame.UnityPosition(SolarBody.Earth).Length;
            double expected=SolarSystemLighting.IntensityFor(earthDistance,SolarSystemLighting.DefaultIntensityAt1Au,SolarSystemLighting.DefaultExposureCompensation);
            Assert.That(data.Sun[(int)SolarBody.Earth].w,Is.EqualTo((float)expected).Within(1e-5));
            Assert.That(data.Sun[(int)SolarBody.Earth].w,Is.InRange(1.9f,2.1f));
            Assert.That(data.Sun[(int)SolarBody.Neptune].w,Is.InRange(0.3f,0.4f),"海王星では地球の約0.18倍");
            var direction=new Double3(data.Sun[(int)SolarBody.Earth].x,data.Sun[(int)SolarBody.Earth].y,data.Sun[(int)SolarBody.Earth].z);
            Assert.That(direction.Length,Is.EqualTo(1.0).Within(1e-6),"天体固定座標の太陽方向は単位ベクトル");
            Assert.That(data.SunWorld[(int)SolarBody.Earth].w,Is.EqualTo(0.00465).Within(0.0001),"太陽の角半径（1AU で約0.267°）");
        }

        [Test]
        public void NoOcclusionOutsideEclipses(){
            SolarShadingData data=ShadingAt(new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc));
            Assert.That(SolarShadingModel.SunVisibility(data,SolarBody.Moon,Double3.Zero),Is.EqualTo(1.0));
            Assert.That(SolarShadingModel.SunVisibility(data,SolarBody.Earth,new Double3(6371e3,0,0)),Is.EqualTo(1.0));
        }

        /// <summary>2027-08-02 の皆既日食（最大 10:07 UTC、エジプト付近）: 地表のどこかで太陽円板が全て隠れ、周囲は半影になる。</summary>
        [Test]
        public void TotalSolarEclipseOf2027DarkensAPartOfTheEarthAndPenumbraSurroundsIt(){
            SolarShadingData data=ShadingAt(new DateTime(2027,8,2,10,7,50,DateTimeKind.Utc));
            Double3 radii=SolarSystemEphemeris.RadiiMeters(SolarBody.Earth);
            double minimum=1.0;int partial=0,total=0;
            for(double latitude=-90;latitude<=90;latitude+=0.5){
                for(double longitude=-180;longitude<180;longitude+=0.5){
                    double phi=latitude*Math.PI/180,lambda=longitude*Math.PI/180;
                    // Mesh ローカル: X=本初子午線、Y=北極、Z=東経90°。
                    var point=new Double3(radii.X*Math.Cos(phi)*Math.Cos(lambda),radii.Z*Math.Sin(phi),radii.Y*Math.Cos(phi)*Math.Sin(lambda));
                    var sun=new Double3(data.Sun[(int)SolarBody.Earth].x,data.Sun[(int)SolarBody.Earth].y,data.Sun[(int)SolarBody.Earth].z);
                    var normal=new Double3(point.X/(radii.X*radii.X),point.Y/(radii.Z*radii.Z),point.Z/(radii.Y*radii.Y)).Normalized;
                    if(Double3.Dot(normal,sun)<0.05){continue;}// 夜側は照明しない（影の検査対象外）
                    double visible=SolarShadingModel.SunVisibility(data,SolarBody.Earth,point);
                    minimum=Math.Min(minimum,visible);
                    if(visible<0.001){total++;}else if(visible<0.999){partial++;}
                }
            }
            TestContext.WriteLine($"minimum visible fraction {minimum:0.0000}; total cells {total}; partial cells {partial}");
            Assert.That(minimum,Is.LessThan(0.01),"皆既日食の本影が地表に届く");
            Assert.That(partial,Is.GreaterThan(total*5),"本影のまわりに広い半影がある");
        }

        /// <summary>2028-12-31 の皆既月食（最大 16:52 UTC）: 月の中心は地球の本影の中にあり、太陽円板が全て隠れる。</summary>
        [Test]
        public void TotalLunarEclipseOf2028PutsTheMoonInTheEarthUmbra(){
            SolarShadingData data=ShadingAt(new DateTime(2028,12,31,16,52,0,DateTimeKind.Utc));
            double center=SolarShadingModel.SunVisibility(data,SolarBody.Moon,Double3.Zero);
            TestContext.WriteLine($"Moon centre visible fraction {center:0.0000}");
            Assert.That(center,Is.LessThan(0.01));
            // 半日後は本影の外へ出ている。
            SolarShadingData after=ShadingAt(new DateTime(2028,12,31,22,52,0,DateTimeKind.Utc));
            Assert.That(SolarShadingModel.SunVisibility(after,SolarBody.Moon,Double3.Zero),Is.EqualTo(1.0));
        }

        [Test]
        public void RefractedLightReachesOnlyTheUmbraAndFadesTowardsTheCentre(){
            SolarShadingData data=ShadingAt(new DateTime(2028,12,31,16,52,0,DateTimeKind.Utc));
            double center=SolarShadingModel.RefractedWeight(data,SolarBody.Moon,Double3.Zero);
            Assert.That(center,Is.InRange(0.25,0.6),"本影の中心では弱いが 0 ではない");
            double effective=SolarShadingModel.EffectiveSunFraction(data,SolarBody.Moon,Double3.Zero);
            Assert.That(effective,Is.InRange(0.004,0.03),"皆既中の月は太陽が見えるときの 1% 程度の明るさ（屈折光だけ）");
            SolarShadingData after=ShadingAt(new DateTime(2028,12,31,22,52,0,DateTimeKind.Utc));
            Assert.That(SolarShadingModel.RefractedWeight(after,SolarBody.Moon,Double3.Zero),Is.EqualTo(0.0));
            Assert.That(SolarShadingModel.EffectiveSunFraction(after,SolarBody.Moon,Double3.Zero),Is.EqualTo(1.0));
            // 月以外は屈折光を受けない。
            Assert.That(SolarShadingModel.ReceivesRefractedLight(SolarBody.Earth),Is.False);
            Assert.That(SolarShadingModel.ReceivesRefractedLight(SolarBody.Moon),Is.True);
        }

        [Test]
        public void RingShadowCoordinateFollowsTheRayThroughTheRingPlane(){
            double radius=1.0;
            // 太陽が環の面から 45° 北にあるとき、赤道面の真下（南半球）の点から太陽へ向かう光線は、点の真上ではなく太陽側へずれた位置で環の面を通る。
            var sun=new Double3(Math.Sqrt(0.5),Math.Sqrt(0.5),0);
            // 点 (0,-0.8,0) → t = 0.8/sin45 → 水平方向のずれ = 0.8（太陽側 +X）→ 環の半径 0.8（土星の半径より内側なので環の外）。
            Assert.That(SolarShadingModel.RingCoordinate(new Double3(0,-0.8,0),sun,radius,1.2,2.3),Is.EqualTo(-1.0));
            // 点 (0.9,-0.7,0): ずれ 0.7 → x=1.6 → 内縁 1.2、外縁 2.3 の間 → u=(1.6-1.2)/1.1。
            Assert.That(SolarShadingModel.RingCoordinate(new Double3(0.9,-0.7,0),sun,radius,1.2,2.3),Is.EqualTo(0.4/1.1).Within(1e-9));
            // 北半球の点は太陽側（北）へ向かうので環の面を通らない。
            Assert.That(SolarShadingModel.RingCoordinate(new Double3(0.9,0.7,0),sun,radius,1.2,2.3),Is.EqualTo(-1.0));
            // 太陽が環の面の真横にあれば影は落ちない。
            Assert.That(SolarShadingModel.RingCoordinate(new Double3(0.9,-0.7,0),new Double3(1,0,0),radius,1.2,2.3),Is.EqualTo(-1.0));
        }

        [Test]
        public void ShadowCheckFindsTheNearSideOfAnEllipsoidAndRejectsMisses(){
            var radii=new Double3(2,1,2);
            Assert.That(SolarSystemShadowCheck.Intersect(new Double3(10,0,0),new Double3(-1,0,0),radii,out Double3 hit),Is.True);
            Assert.That(hit.X,Is.EqualTo(2.0).Within(1e-9));
            Assert.That(SolarSystemShadowCheck.Intersect(new Double3(0,10,0),new Double3(0,-1,0),radii,out hit),Is.True);
            Assert.That(hit.Y,Is.EqualTo(1.0).Within(1e-9));
            Assert.That(SolarSystemShadowCheck.Intersect(new Double3(10,3,0),new Double3(-1,0,0),radii,out _),Is.False);
            Assert.That(SolarSystemShadowCheck.Intersect(new Double3(10,0,0),new Double3(1,0,0),radii,out _),Is.False,"背後");
        }

        [Test]
        public void ShadowShotsAreDefinedWithTheirKinds(){
            Assert.That(SolarSystemShots.Resolve("E1").Shadow,Is.EqualTo(SolarShadowKind.Occultation));
            Assert.That(SolarSystemShots.Resolve("E2").ExpectRed,Is.True);
            Assert.That(SolarSystemShots.Resolve("E3").Body,Is.EqualTo(SolarBody.Jupiter));
            Assert.That(SolarSystemShots.Resolve("R2").Shadow,Is.EqualTo(SolarShadowKind.RingShadow));
        }

        [Test]
        public void OccludersAreChosenOnlyWhenTheyOverlapTheSunDisc(){
            SolarShadingData data=ShadingAt(new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc));
            foreach(SolarBody primary in SolarBodies.Primary){int i=(int)primary;
                for(int k=0;k<SolarShadingData.OccludersPerBody;k++){
                    float radius=data.Occluders[i*SolarShadingData.OccludersPerBody+k].w;
                    if(radius>0){Assert.Fail($"{(SolarBody)i} に掩蔽体が選ばれています（日食でない時刻）");}
                }
            }
        }

        [Test]
        public void ExposureKeepsTheEarthReferenceAndLiftsDimBodiesWithinLimits(){
            Assert.That(SolarSystemExposure.EvFor(2f,SolarSystemExposure.MeanAlbedo(SolarBody.Earth),1f),Is.EqualTo(SolarSystemExposure.EarthEv).Within(1e-5));
            float moon=SolarSystemExposure.EvFor(2f,SolarSystemExposure.MeanAlbedo(SolarBody.Moon),1f);
            float neptune=SolarSystemExposure.EvFor(0.37f,SolarSystemExposure.MeanAlbedo(SolarBody.Neptune),1f);
            Assert.That(moon,Is.GreaterThan(SolarSystemExposure.EarthEv+1f),"反射率の低い月は持ち上げる");
            Assert.That(neptune,Is.GreaterThan(SolarSystemExposure.EarthEv+1f),"太陽から遠い惑星は持ち上げる");
            // 食で太陽円板が全て隠れても無限には持ち上げない。
            Assert.That(SolarSystemExposure.EvFor(2f,0.12f,0f),Is.EqualTo(SolarSystemExposure.MaxEv));
            Assert.That(SolarSystemExposure.EvFor(1000f,1f,1f),Is.EqualTo(SolarSystemExposure.MinEv));
            Assert.That(SolarSystemExposure.Step(0f,1f,0.1f),Is.EqualTo(0.1f).Within(1e-6));
            Assert.That(SolarSystemExposure.Step(0f,0.05f,0.1f),Is.EqualTo(0.05f).Within(1e-6));
            Assert.That(SolarSystemExposure.Step(0f,-1f,0.1f),Is.EqualTo(-0.1f).Within(1e-6));
        }

        /// <summary>時計を速めても露出は 1 フレームに MaxStepEv ずつ変わり、時刻を飛ばす操作（SetUtc）のときだけ目標へ一気に合わせる。</summary>
        [Test]
        public void ExposureStepsGraduallyWhileTheClockRunsFastAndSnapsOnlyWhenTimeJumps(){
            var go=new UnityEngine.GameObject("SolarSystemExposure smoothing test");
            try{
                var exposure=go.AddComponent<SolarSystemExposure>();
                var clock=new SolarSystemClock(new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc));
                clock.SetScale(SolarSystemClock.Steps[SolarSystemClock.Steps.Length-1]);
                exposure.AdvanceFrame(0f,clock);
                Assert.That(exposure.CurrentEv,Is.EqualTo(0f),"最初のフレームは目標へ合わせる");
                // 1 年/秒・60 fps では 1 フレームに暦の秒が約 52 万秒進むが、時刻を飛ばしたのではない。
                for(int frame=1;frame<=5;frame++){
                    clock.Advance(1.0/60);exposure.AdvanceFrame(3f,clock);
                    Assert.That(exposure.CurrentEv,Is.EqualTo(frame*SolarSystemExposure.MaxStepEv).Within(1e-5),$"速い時計の {frame} フレーム目");
                }
                // 逆行へ切り替えても、時刻は続いている。
                clock.ToggleReverse();clock.Advance(1.0/60);exposure.AdvanceFrame(3f,clock);
                Assert.That(exposure.CurrentEv,Is.EqualTo(6*SolarSystemExposure.MaxStepEv).Within(1e-5),"逆行の切替では合わせ直さない");
                // 日付の指定（現在へ戻す・時刻の指定）は時刻を飛ばすので、一気に合わせる。
                clock.SetUtc(new DateTime(2030,1,1,0,0,0,DateTimeKind.Utc));exposure.AdvanceFrame(3f,clock);
                Assert.That(exposure.CurrentEv,Is.EqualTo(3f),"時刻を飛ばしたら目標へ合わせる");
                clock.Advance(1.0/60);exposure.AdvanceFrame(-1f,clock);
                Assert.That(exposure.CurrentEv,Is.EqualTo(3f-SolarSystemExposure.MaxStepEv).Within(1e-5),"飛ばした後はまた少しずつ");
            }finally{UnityEngine.Object.DestroyImmediate(go);}
        }

        // ---- シェーダーの静的な約束 ----

        private static string[] PassBlocks(string text)=>Regex.Split(text,@"\n\s*Pass\s*\n").Skip(1).ToArray();

        [TestCase(BodyShader)]
        [TestCase(RingShader)]
        public void ShadersUseNoKeywordsAndNoUsePass(string path){
            string text=File.ReadAllText(path);
            Assert.That(text,Does.Not.Contain("multi_compile"),path);
            Assert.That(text,Does.Not.Contain("shader_feature"),path);
            Assert.That(text,Does.Not.Contain("UsePass"),path);
            Assert.That(text,Does.Not.Contain("DOTS_INSTANCING"),path);
            Assert.That(Regex.Matches(text,@"\bHLSL(?:PROGRAM|INCLUDE)\b").Count,Is.EqualTo(Regex.Matches(text,@"\bENDHLSL\b").Count),path);
        }

        [TestCase(BodyShader)]
        [TestCase(RingShader)]
        public void ShadersDeclareTheSameUnityPerMaterialInEveryPass(string path){
            string text=File.ReadAllText(path);
            var blocks=Regex.Matches(text,@"CBUFFER_START\(UnityPerMaterial\)(.*?)CBUFFER_END",RegexOptions.Singleline)
                .Cast<Match>().Select(m=>Regex.Replace(m.Groups[1].Value,@"\s+"," ").Trim()).ToArray();
            int passesWithMaterial=PassBlocks(text).Count(p=>p.Contains("UnityPerMaterial"));
            Assert.That(blocks.Length,Is.EqualTo(passesWithMaterial),"UnityPerMaterial を宣言するパスの数");
            Assert.That(blocks.Distinct().Count(),Is.EqualTo(1),"全パスで UnityPerMaterial が同一であること（SRP Batcher / BRG のレイアウト）: "+path);
        }

        [TestCase(BodyShader)]
        [TestCase(RingShader)]
        public void DepthWritingPassesGoThroughTheInvariantFunctions(string path){
            string text=File.ReadAllText(path);
            foreach(string pass in PassBlocks(text)){
                bool picking=pass.Contains("OmniPicking");
                if(picking){continue;}
                Assert.That(pass,Does.Contain("OmniRadialResolveFragmentDepth("),"SV_Depth は OmniRadialResolveFragmentDepth を通す: "+path);
                Assert.That(pass,Does.Contain("OmniRadialInvariantDepthPosition("),path);
                Assert.That(pass,Does.Contain("OmniRadialInvariantLogicalClip("),path);
                // 頂点関数は 1 引数（BRG 版の自動生成が instance ID を受け渡すため）。
                foreach(Match vertex in Regex.Matches(pass,@"Varyings\s+\w+\(([^)]*)\)")){
                    Assert.That(vertex.Groups[1].Value.Contains(","),Is.False,"頂点関数は 1 引数: "+vertex.Value);
                }
            }
        }

        [Test]
        public void ShaderPropertiesCoverTheRadialGlobals(){
            foreach(string path in new[]{BodyShader,RingShader}){
                string text=File.ReadAllText(path);
                foreach(string name in new[]{"_RadialGlobal_Mode","_RadialGlobal_UseRadialTransform","_RadialGlobal_RadialTransformRelative","_RadialGlobal_UseRigidAnchor"}){
                    Assert.That(text,Does.Contain(name),path+" "+name);
                }
            }
        }
    }
}
