using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 暗さへの目の順応（自動露出。AsteriaAdaptation と AsteriaPostProcess の露出の判定）の振る舞い。Scene を要しない。
    /// 期待値は実装の式ではなく、設計の目安から取る: 設計書 AsteriaBlackHole.md §13・§17（ブラックホールの地上の照度。法線 309 lx、中心の高度 20° で 62〜74 lx、真夜中 259〜270 lx、
    /// 高度 5° で 3.9 lx、10 lx になるのは高度 7.4°）と、露出の目安（主星の高い昼と宇宙は 0 EV、午後は部分的な順応で +1 EV 以下、19:30 で +4〜+5 EV、真夜中 +3〜+4 EV、闇で上限）。
    /// </summary>
    public sealed class AsteriaAdaptationTests{
        private const double HoleNormalLux=309.0;
        private static readonly double Starlight=AsteriaBlackHoleLight.StarlightLux;

        private static double Sin(double degrees)=>Math.Sin(degrees*(Math.PI/180));

        /// <summary>主星が深く沈んだ夜（薄明の寄与が無視できる）で、ブラックホールが高度 holeElevation の地上の照度。</summary>
        private static double NightLux(double holeElevation)=>AsteriaAdaptation.SceneIlluminance(Sin(-30),Sin(holeElevation),HoleNormalLux,Starlight);

        private static double DefaultEv(double lux){
            return AsteriaAdaptation.TargetEv(lux,AsteriaAdaptationSettings.DefaultReferenceLux,AsteriaAdaptationSettings.DefaultStrength,AsteriaAdaptationSettings.DefaultMaxExposureEv);
        }

        // ─────────────────────────── 地上の照度の見積り ───────────────────────────

        [Test]
        public void BlackHoleNightsMatchTheDesignedGroundIlluminance(){
            // 19:30（中心の高度 約 20°）: §13 の 62 lx、シェーダーの積分で 74 lx
            Assert.That(NightLux(19.9),Is.InRange(55.0,85.0),"19:30");
            // 真夜中（高度 85°）: 259〜270 lx
            Assert.That(NightLux(85),Is.InRange(240.0,300.0),"midnight");
            // 高度 45°: 170 lx（点光源の見積り）
            Assert.That(NightLux(45),Is.InRange(140.0,200.0),"45 deg");
            // 高度 5°: 3.9 lx（点光源。広がった光源の半影を含むのでやや大きい）
            Assert.That(NightLux(5),Is.InRange(2.0,8.0),"5 deg");
        }

        [Test]
        public void DarknessIsStarlightOnly(){
            // ブラックホールも主星も地平線のずっと下: 星明かり 0.002 lx に、残る薄明の寄与（1e-4 lx 未満）が足されるだけ
            double lux=AsteriaAdaptation.SceneIlluminance(Sin(-40),Sin(-40),HoleNormalLux,Starlight);
            Assert.That(lux,Is.InRange(Starlight,Starlight*1.1));
        }

        [Test]
        public void TheDaySunGivesTheReferenceDayIlluminance(){
            // 主星の高度 55°・ブラックホールなし: 大気の外 16,230 lx の sin55° 倍に大気の透過 0.7〜0.9
            double day=AsteriaAdaptation.SceneIlluminance(Sin(55),Sin(-40),0.0,Starlight);
            Assert.That(day,Is.InRange(8000.0,14000.0));
            // 主星の高度 3°（夕暮れ）: 大気の外の水平面（約 850 lx）が空気塊 約 15 の道のりで 1/10 以下に弱まる。薄明の 30 lx より明るく、400 lx より暗い
            double dusk=AsteriaAdaptation.SceneIlluminance(Sin(3),Sin(-40),0.0,Starlight);
            Assert.That(dusk,Is.InRange(30.0,400.0));
        }

        [Test]
        public void IlluminanceNeverDecreasesAsALightRises(){
            double previous=-1;
            for(double el=-40;el<=90;el+=0.5){
                double sun=AsteriaAdaptation.SceneIlluminance(Sin(el),Sin(-40),0.0,Starlight);
                Assert.That(sun,Is.GreaterThanOrEqualTo(previous),"sun el="+el);
                previous=sun;
            }
            previous=-1;
            for(double el=-40;el<=90;el+=0.5){
                double hole=AsteriaAdaptation.SceneIlluminance(Sin(-40),Sin(el),HoleNormalLux,Starlight);
                Assert.That(hole,Is.GreaterThanOrEqualTo(previous),"hole el="+el);
                previous=hole;
            }
        }

        [Test]
        public void TheSunAndTheHoleAdd(){
            double sun=AsteriaAdaptation.SceneIlluminance(Sin(30),Sin(-40),0.0,Starlight);
            double hole=AsteriaAdaptation.SceneIlluminance(Sin(-40),Sin(30),HoleNormalLux,Starlight);
            double both=AsteriaAdaptation.SceneIlluminance(Sin(30),Sin(30),HoleNormalLux,Starlight);
            Assert.That(both,Is.EqualTo(sun+hole-Starlight).Within(1e-6*both));
        }

        // ─────────────────────────── 目標の露出 ───────────────────────────

        [Test]
        public void ExposureTargetsFollowTheDesignGuide(){
            double day=AsteriaAdaptation.SceneIlluminance(Sin(55),Sin(-40),0.0,Starlight);
            Assert.That(DefaultEv(day),Is.EqualTo(0.0),"day");
            Assert.That(DefaultEv(70.0),Is.InRange(4.0,5.0),"19:30 (about 70 lx)");
            Assert.That(DefaultEv(NightLux(19.9)),Is.InRange(4.0,5.0),"19:30 from the model");
            Assert.That(DefaultEv(260.0),Is.InRange(3.0,4.0),"midnight (about 260 lx)");
            Assert.That(DefaultEv(NightLux(85)),Is.InRange(3.0,4.0),"midnight from the model");
            Assert.That(DefaultEv(Starlight),Is.EqualTo(AsteriaAdaptationSettings.DefaultMaxExposureEv),"darkness");
        }

        [Test]
        public void TheAfternoonSunAdaptsOnlyPartially(){
            // 主星が高い昼（55° 以上）は 0 EV。低くなるほど部分的に順応して明るくなるが、地面の暗さ（20° で 55° の約 1/3）を補い切らず、+1.1 EV を超えない
            double SunEv(double elevation)=>DefaultEv(AsteriaAdaptation.SceneIlluminance(Sin(elevation),Sin(-40),0.0,Starlight));
            Assert.That(SunEv(55),Is.EqualTo(0.0),"55 deg");
            Assert.That(SunEv(80),Is.EqualTo(0.0),"80 deg");
            Assert.That(SunEv(49),Is.InRange(0.0,0.1),"49 deg (the default 14:43 at the hero tower)");
            Assert.That(SunEv(40),Is.InRange(0.1,0.35),"40 deg");
            Assert.That(SunEv(30),Is.InRange(0.35,0.7),"30 deg");
            Assert.That(SunEv(20),Is.InRange(0.8,1.1),"20 deg");
            for(double el=20;el<=90;el+=1){
                double ev=SunEv(el);
                double darker=AsteriaAdaptation.SceneIlluminance(Sin(55),Sin(-40),0.0,Starlight)/AsteriaAdaptation.SceneIlluminance(Sin(el),Sin(-40),0.0,Starlight);
                Assert.That(Math.Pow(2.0,ev),Is.LessThanOrEqualTo(Math.Max(darker,1.0)+1e-9),"partial: never brighter than the 55 deg day, el="+el);
            }
        }

        [Test]
        public void MoonsHaveNoAtmosphere(){
            // 衛星の地面: 消散も薄明も無く、主星の直射は法線照度 × sin（高度 30° で約 8,100 lx）
            double moonDay=AsteriaAdaptation.SceneIlluminance(Sin(30),Sin(-40),0.0,Starlight,false);
            Assert.That(moonDay,Is.EqualTo(AsteriaAdaptation.SunNormalLux*0.5+Starlight).Within(1e-9*moonDay));
            Assert.That(moonDay,Is.GreaterThan(AsteriaAdaptation.SceneIlluminance(Sin(30),Sin(-40),0.0,Starlight)),"no extinction on a moon");
            // 主星が地平線の 3° 下: 惑星には薄明の空の光が残るが、衛星は星明かりだけ
            double moonDusk=AsteriaAdaptation.SceneIlluminance(Sin(-3),Sin(-40),HoleNormalLux,Starlight,false);
            Assert.That(moonDusk,Is.EqualTo(Starlight).Within(1e-12));
            Assert.That(AsteriaAdaptation.SceneIlluminance(Sin(-3),Sin(-40),HoleNormalLux,Starlight),Is.GreaterThan(1.0),"twilight on the planet");
            // ブラックホールの夜: 衛星では法線 309 lx の sin だけ
            double moonNight=AsteriaAdaptation.SceneIlluminance(Sin(-40),Sin(30),HoleNormalLux,Starlight,false);
            Assert.That(moonNight,Is.EqualTo(HoleNormalLux*0.5+Starlight).Within(1e-9*moonNight));
        }

        [Test]
        public void SpaceAdaptsToSunlight(){
            const double top=1e5,end=1e6;
            double night=NightLux(19.9);
            // 地面と大気の中は地面の照度のまま
            Assert.That(AsteriaAdaptation.ViewIlluminance(night,0.0,top,end),Is.EqualTo(night));
            Assert.That(AsteriaAdaptation.ViewIlluminance(night,top,top,end),Is.EqualTo(night));
            Assert.That(AsteriaAdaptation.ViewIlluminance(night,double.NaN,top,end),Is.EqualTo(night),"unknown altitude keeps the ground");
            // 大気の上端の 10 倍より上（標準ショットの 1,000〜100 万 km）は宇宙: 夜側の上空でも 0 EV（日の当たるリング・衛星・惑星の縁を白く飛ばさない）
            foreach(double altitude in new[]{end,1e7,1e8,1e9}){
                double lux=AsteriaAdaptation.ViewIlluminance(night,altitude,top,end);
                Assert.That(lux,Is.EqualTo(AsteriaAdaptation.SpaceLux),"altitude="+altitude);
                Assert.That(DefaultEv(lux),Is.EqualTo(0.0),"altitude="+altitude);
            }
            Assert.That(DefaultEv(AsteriaAdaptation.ViewIlluminance(Starlight,1e9,top,end)),Is.EqualTo(0.0),"darkest ground, deep space");
            // その間は高度とともに EV が単調に減る
            double previous=double.PositiveInfinity;
            for(double altitude=top;altitude<=end;altitude*=1.05){
                double ev=DefaultEv(AsteriaAdaptation.ViewIlluminance(night,altitude,top,end));
                Assert.That(ev,Is.LessThanOrEqualTo(previous+1e-12),"altitude="+altitude);
                previous=ev;
            }
            Assert.That(DefaultEv(AsteriaAdaptation.ViewIlluminance(night,Math.Sqrt(top*end),top,end)),Is.InRange(1.0,3.5),"halfway in log altitude");
            Assert.That(AsteriaAdaptation.ViewIlluminance(double.NaN,1e9,top,end),Is.NaN);
        }

        [Test]
        public void ExposureTargetIsMonotonicAndBounded(){
            double previous=double.PositiveInfinity;
            for(double lux=1e-4;lux<=1e6;lux*=1.1){
                double ev=DefaultEv(lux);
                Assert.That(ev,Is.InRange(0.0,AsteriaAdaptationSettings.DefaultMaxExposureEv),"lux="+lux);
                Assert.That(ev,Is.LessThanOrEqualTo(previous),"lux="+lux);
                previous=ev;
            }
            Assert.That(AsteriaAdaptation.TargetEv(0.0,10000,0.6,6.0),Is.EqualTo(6.0),"zero lux does not diverge");
            Assert.That(AsteriaAdaptation.TargetEv(double.NaN,10000,0.6,6.0),Is.EqualTo(0.0),"an unknown brightness does not adapt");
        }

        [Test]
        public void StrengthAndLimitScaleTheTarget(){
            Assert.That(AsteriaAdaptation.TargetEv(100,10000,0.0,6.0),Is.EqualTo(0.0),"strength 0");
            Assert.That(AsteriaAdaptation.TargetEv(100,10000,0.5,6.0),Is.EqualTo(0.5*Math.Log(100.0)/Math.Log(2.0)).Within(1e-9),"k = 0.5, 100x darker");
            Assert.That(AsteriaAdaptation.TargetEv(100,10000,1.0,12.0),Is.EqualTo(Math.Log(100.0)/Math.Log(2.0)).Within(1e-9),"full adaptation of a 100x darker scene");
            Assert.That(AsteriaAdaptation.TargetEv(100,10000,1.0,3.0),Is.EqualTo(3.0),"limit");
            Assert.That(AsteriaAdaptation.TargetEv(100,10000,1.0,0.0),Is.EqualTo(0.0),"limit 0");
        }

        // ─────────────────────────── 時間の追従 ───────────────────────────

        [Test]
        public void DarkAdaptationIsSlowerThanLightAdaptation(){
            double toDark=AsteriaAdaptation.Step(0.0,4.0,1.0,6.0,1.2);
            double toLight=AsteriaAdaptation.Step(4.0,0.0,1.0,6.0,1.2);
            Assert.That(toDark,Is.GreaterThan(0.0).And.LessThan(4.0));
            Assert.That(toLight,Is.GreaterThan(0.0).And.LessThan(4.0));
            double darkProgress=toDark/4.0;
            double lightProgress=(4.0-toLight)/4.0;
            Assert.That(darkProgress,Is.LessThan(lightProgress));
        }

        [Test]
        public void StepConvergesWithoutOvershootAndIgnoresNonPositiveTime(){
            double ev=0.0;
            for(int i=0;i<2000;i++){
                ev=AsteriaAdaptation.Step(ev,4.0,0.05,6.0,1.2);
                Assert.That(ev,Is.LessThanOrEqualTo(4.0));
            }
            Assert.That(ev,Is.EqualTo(4.0).Within(1e-3));
            Assert.That(AsteriaAdaptation.Step(1.0,4.0,0.0,6.0,1.2),Is.EqualTo(1.0));
            Assert.That(AsteriaAdaptation.Step(1.0,4.0,-1.0,6.0,1.2),Is.EqualTo(1.0));
            Assert.That(AsteriaAdaptation.Step(1.0,4.0,1e6,6.0,1.2),Is.EqualTo(4.0).Within(1e-9));
            Assert.That(AsteriaAdaptation.Step(1.0,4.0,0.01,0.0,1.2),Is.EqualTo(4.0));
        }

        [Test]
        public void FirstUpdateAndJumpsConvergeAtOnce(){
            var settings=new AsteriaAdaptationSettings();
            var state=new AsteriaAdaptationState();
            double nightEv=state.Advance(settings,70.0,0.016,false);
            Assert.That(nightEv,Is.InRange(4.0,5.0),"first update snaps to the target");
            Assert.That(state.Snapped);
            // 時刻の飛び（jump）: 夜から昼へ、1 フレームで明順応
            double dayEv=state.Advance(settings,12000.0,0.016,true);
            Assert.That(dayEv,Is.EqualTo(0.0));
            Assert.That(state.Settled);
            // 飛びの印が無くても、目標が 1 回で大きく動けば（瞬間移動）即座に追いつく
            double teleported=state.Advance(settings,70.0,0.016,false);
            Assert.That(teleported,Is.InRange(4.0,5.0));
            Assert.That(state.Snapped);
        }

        [Test]
        public void SlowChangesAreFollowedWithTheTimeConstant(){
            var settings=new AsteriaAdaptationSettings();
            var state=new AsteriaAdaptationState();
            state.Advance(settings,12000.0,0.016,true);
            // 日没をゆっくり進める: 目標は少しずつ上がり、いまの EV は目標より遅れる
            double lux=12000.0;
            for(int i=0;i<120;i++){
                lux*=0.95;
                state.Advance(settings,lux,0.016,false);
                Assert.That(state.Snapped,Is.False,"frame "+i);
            }
            Assert.That(state.CurrentEv,Is.GreaterThan(0.0));
            Assert.That(state.CurrentEv,Is.LessThan(state.TargetEv),"dark adaptation lags behind");
            // 明るさを止めて待てば追いつく
            for(int i=0;i<6000;i++){state.Advance(settings,lux,0.016,false);}
            Assert.That(state.Settled);
        }

        // ─────────────────────────── 切り替え ───────────────────────────

        [Test]
        public void DisabledAutoExposureKeepsTheFixedLook(){
            var settings=new AsteriaAdaptationSettings{AutoExposure=false};
            var state=new AsteriaAdaptationState();
            foreach(double lux in new[]{Starlight,5.0,70.0,260.0,12000.0}){
                Assert.That(state.Advance(settings,lux,0.016,false),Is.EqualTo(0.0),"lux="+lux);
                Assert.That(state.TargetEv,Is.EqualTo(0.0));
            }
        }

        [Test]
        public void FixedEvOverridesTheScene(){
            var settings=new AsteriaAdaptationSettings{UseFixedEv=true,FixedEv=4f};
            var state=new AsteriaAdaptationState();
            Assert.That(state.Advance(settings,12000.0,0.016,false),Is.EqualTo(4.0));
            Assert.That(state.Advance(settings,0.002,0.016,false),Is.EqualTo(4.0));
            settings.AutoExposure=false;
            Assert.That(state.Advance(settings,70.0,0.016,false),Is.EqualTo(4.0),"fixed wins over off");
            settings.UseFixedEv=false;
            Assert.That(state.Advance(settings,70.0,0.016,false),Is.EqualTo(0.0),"off is EV 0");
        }

        // ─────────────────────────── 後処理 ───────────────────────────

        [Test]
        public void ZeroEvRestoresTheUnexposedLook(){
            // EV ≈ 0 では Color Adjustments を無効にし、灯りも Bloom のしきい値も元のまま（画素まで露出を使わない見た目と同じ）
            foreach(float ev in new[]{0f,1e-4f,-1e-4f,float.NaN}){
                Assert.That(AsteriaPostProcess.IsExposureActive(ev),Is.False,"ev="+ev);
                Assert.That(AsteriaPostProcess.LightsScale(ev,0.75f),Is.EqualTo(1f),"ev="+ev);
            }
            Assert.That(AsteriaPostProcess.IsExposureActive(0.5f),Is.True);
            Assert.That(AsteriaPostProcess.BloomThreshold(1.5f,1f),Is.EqualTo(1.5f),"scale 1 keeps the threshold");
        }

        [Test]
        public void ArtificialLightsAndTheirGlowFollowTheCompensation(){
            // 灯りの倍率は 2^(−補償 × EV)（補償 1 で EV 0 と同じ見え方、0 で 2^EV 倍のまま、補償は 0〜1 に切る）
            Assert.That(AsteriaPostProcess.LightsScale(4f,1f),Is.EqualTo(1f/16f).Within(1e-6f));
            Assert.That(AsteriaPostProcess.LightsScale(4f,0.5f),Is.EqualTo(0.25f).Within(1e-6f));
            Assert.That(AsteriaPostProcess.LightsScale(4f,0f),Is.EqualTo(1f));
            Assert.That(AsteriaPostProcess.LightsScale(4f,2f),Is.EqualTo(1f/16f).Within(1e-6f));
            Assert.That(AsteriaPostProcess.LightsScale(-1f,1f),Is.EqualTo(2f).Within(1e-6f));
            // 既定の補償で、夜 19:30（約 +4.4 EV）の灯りの見え方は EV 0 の 2〜3 倍（白く飛ばない）
            double ev=DefaultEv(NightLux(19.9));
            double shown=Math.Pow(2.0,ev)*AsteriaPostProcess.LightsScale((float)ev,AsteriaAdaptationSettings.DefaultLightsCompensation);
            Assert.That(shown,Is.InRange(1.8,3.0),"lights at 19:30 relative to EV 0");
            // Bloom のしきい値（ガンマ空間の設定値）は、URP が線形へ直した値が灯りと同じ倍率になる
            foreach(float scale in new[]{0.5f,0.1f,0.0156f}){
                float threshold=AsteriaPostProcess.BloomThreshold(1.5f,scale);
                Assert.That(Mathf.GammaToLinearSpace(threshold),Is.EqualTo(Mathf.GammaToLinearSpace(1.5f)*scale).Within(1e-3f*Mathf.GammaToLinearSpace(1.5f)*scale),"scale="+scale);
                Assert.That(threshold,Is.LessThan(1.5f));
            }
        }

        [Test]
        public void TheExposureOverridesOnlyPostExposure(){
            // 全項目を上書きしていた古い資産からでも、Post Exposure だけの上書きにそろえる（Web の Mobile High の既定の色調整 contrast 50・colorFilter 0.82・saturation −10 を消さない）
            var color=ScriptableObject.CreateInstance<ColorAdjustments>();
            try{
                color.SetAllOverridesTo(true);
                color.active=true;
                AsteriaPostProcess.ConfigureExposureOverride(color);
                Assert.That(color.active,Is.False);
                Assert.That(color.postExposure.overrideState,Is.True);
                Assert.That(color.postExposure.value,Is.EqualTo(0f));
                Assert.That(color.contrast.overrideState,Is.False,"contrast");
                Assert.That(color.colorFilter.overrideState,Is.False,"colorFilter");
                Assert.That(color.hueShift.overrideState,Is.False,"hueShift");
                Assert.That(color.saturation.overrideState,Is.False,"saturation");
            }finally{
                UnityEngine.Object.DestroyImmediate(color);
            }
        }

        [Test]
        public void DefaultsAreAutoWithPartialAdaptation(){
            var settings=new AsteriaAdaptationSettings();
            Assert.That(settings.AutoExposure,Is.True);
            Assert.That(settings.UseFixedEv,Is.False);
            Assert.That(settings.AdaptationStrength,Is.InRange(0.5f,0.6f));
            Assert.That(settings.MaxExposureEv,Is.InRange(5f,7f));
            Assert.That(settings.DarkAdaptationSeconds,Is.GreaterThan(settings.LightAdaptationSeconds));
            Assert.That(settings.LightsCompensation,Is.InRange(0.5f,1f));
        }
    }
}
