using System;
using System.Reflection;
using NUnit.Framework;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;
using V=UnityEngine.Vector3;

namespace Omni.SolarSystem.Tests{
    /// <summary>
    /// SolarSystem デモの Runtime（Logical 変換・時計・カメラ・照明・ラベル投影・画像検査・起動引数）の振る舞いを確かめます。
    /// カメラと照明は天体位置を差し替えられる <see cref="FakeBodies"/> で、Scene を使わずに検査します。
    /// </summary>
    public sealed class SolarSystemRuntimeTests{
        /// <summary>天体位置と半径を直接与える参照。既定は全天体が遠方に一直線に並びます。</summary>
        private sealed class FakeBodies:SolarSystemCameraController.IBodyState{
            public readonly L.Vector3[] Positions=new L.Vector3[SolarBodies.Count];
            public readonly double[] Radii=new double[SolarBodies.Count];
            public FakeBodies(){
                foreach(SolarBody body in SolarBodies.All){
                    this.Positions[(int)body]=SolarSystemMath.Vector(1e11*(int)body,0,0);
                    this.Radii[(int)body]=1e6;
                }
                this.Positions[(int)SolarBody.Sun]=L.Vector3.Zero;this.Radii[(int)SolarBody.Sun]=7e8;
            }
            public L.Vector3 Position(SolarBody body)=>this.Positions[(int)body];
            public double Radius(SolarBody body)=>this.Radii[(int)body];
        }

        [Test]
        public void ScalarConversionMatchesRadialRuntime(){
            MethodInfo fromDouble=typeof(L.Scalar).GetMethod("TryFromDouble",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic,null,new[]{typeof(double),typeof(L.Scalar).MakeByRefType()},null);
            Assert.That(fromDouble,Is.Not.Null);
            var random=new System.Random(20260926);
            for(int i=0;i<20000;i++){
                double value=i<4?new[]{0.0,2.3283064365386963e-10,-1.1641532182693481e-10,4.5e12}[i]:(random.NextDouble()*2-1)*Math.Pow(10,random.Next(-9,16));
                object[] args={value,null};
                bool expectedOk=(bool)fromDouble.Invoke(null,args);
                bool ok=SolarSystemScalarConversion.TryFromDouble(value,out L.Scalar actual);
                Assert.That(ok,Is.EqualTo(expectedOk),value.ToString("R"));
                if(ok){Assert.That(actual.Raw,Is.EqualTo(((L.Scalar)args[1]).Raw),value.ToString("R"));}
            }
            Assert.That(SolarSystemScalarConversion.TryFromDouble(double.NaN,out _),Is.False);
            Assert.That(SolarSystemScalarConversion.TryFromDouble(1e40,out _),Is.False);
            Assert.That(SolarSystemScalarConversion.TryRotationFromDouble(2.5,out _),Is.False);
        }

        [Test]
        public void MatrixRotationMatchesLogicalQuaternion(){
            var random=new System.Random(7);
            for(int i=0;i<200;i++){
                Matrix3 m=Matrix3.RotationZ(random.NextDouble()*7)*Matrix3.RotationX(random.NextDouble()*7-3)*Matrix3.RotationZ(random.NextDouble()*7);
                L.Quaternion q=SolarSystemMath.Rotation(m);
                Double3 v=new Double3(random.NextDouble()-0.5,random.NextDouble()-0.5,random.NextDouble()-0.5);
                Assert.That(L.Quaternion.TryRotate(q,SolarSystemMath.Vector(v),out L.Vector3 rotated),Is.True);
                Double3 expected=m*v;
                Assert.That((SolarSystemMath.Read(rotated)-expected).Length,Is.LessThan(1e-8),i.ToString());
            }
            // 黄道の回転を y と z の入れ替えで挟んだ Unity 側の回転も真の回転（行列式 +1）です。
            Matrix3 ecliptic=Matrix3.RotationX(0.4)*Matrix3.RotationZ(1.1);
            Assert.That(ecliptic.SwapYZConjugated.Determinant,Is.EqualTo(1).Within(1e-12));
        }

        [Test]
        public void ClockStartsAtOneEarthDayPerRealHour(){
            var clock=new SolarSystemClock(new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc));
            Assert.That(clock.Scale,Is.EqualTo(24));
            Assert.That(clock.ScaleLabel,Is.EqualTo("1 day/h"));
            double start=clock.TtSeconds;
            for(int i=0;i<3600;i++){clock.Advance(1);}
            Assert.That(clock.TtSeconds-start,Is.EqualTo(86400).Within(1e-6));
            clock.SetScale(86400);clock.SetScale(24);
            Assert.That(clock.StepIndex,Is.EqualTo(SolarSystemClock.DefaultStepIndex));
        }

        [Test]
        public void OverviewFramesTheSunAndEachOrbit(){
            const double fov=60,aspect=16.0/9.0;
            double t=0.2667;// 2026 年ごろ（J2000 からのユリウス世紀）
            Assert.That(PlanetEphemeris.AphelionDistance(SolarBody.Earth,t)/PlanetEphemeris.AstronomicalUnitMeters,Is.EqualTo(1.0167).Within(0.001));
            Assert.That(PlanetEphemeris.AphelionDistance(SolarBody.Neptune,t)/PlanetEphemeris.AstronomicalUnitMeters,Is.EqualTo(30.3).Within(0.2));
            Assert.Throws<ArgumentOutOfRangeException>(()=>PlanetEphemeris.AphelionDistance(SolarBody.Moon,t));
            foreach(double extent in new[]{6.957e8,PlanetEphemeris.AphelionDistance(SolarBody.Neptune,t)}){
                Double3 offset=SolarSystemCameraController.OverviewOffset(extent,fov,aspect,new Double3(1e11,5e10,-3e11));
                // 球の見かけの半径 asin(extent/距離) が縦の半画角に余白を持って収まり、仰角が既定値。
                double angular=Math.Asin(extent/offset.Length)*180/Math.PI;
                Assert.That(angular,Is.LessThan(fov/2).And.GreaterThan(fov/2/SolarSystemCameraController.OverviewMargin*0.9));
                Assert.That(Math.Asin(offset.Y/offset.Length)*180/Math.PI,Is.EqualTo(SolarSystemCameraController.OverviewElevationDegrees).Within(1e-9));
                // 方位は今のカメラの方向を保つ。
                Assert.That(Math.Atan2(offset.Z,offset.X),Is.EqualTo(Math.Atan2(-3e11,1e11)).Within(1e-12));
            }
            // 下端を HUD が覆うと、残りの高さに収まるよう遠ざかる。
            double full=SolarSystemCameraController.OverviewOffset(1,fov,aspect,Double3.Zero).Length;
            double covered=SolarSystemCameraController.OverviewOffset(1,fov,aspect,Double3.Zero,0.6).Length;
            Assert.That(Math.Tan(Math.Asin(1/covered)),Is.LessThan(Math.Tan(fov/2*Math.PI/180)*0.6));
            Assert.That(covered,Is.GreaterThan(full));
            // 縦長の画面では横の画角で決まる。
            Assert.That(SolarSystemCameraController.OverviewOffset(1,fov,0.5,Double3.Zero).Length,
                Is.GreaterThan(SolarSystemCameraController.OverviewOffset(1,fov,aspect,Double3.Zero).Length));
        }

        [Test]
        public void ClockAccumulatesExactlyAndStopsAtTheValidRange(){
            var clock=new SolarSystemClock(new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc));
            clock.SetScale(86400);
            Assert.That(clock.ScaleLabel,Is.EqualTo("1 day/s"));
            double start=clock.TtSeconds;
            for(int i=0;i<600;i++){clock.Advance(1.0/60);}
            Assert.That(clock.TtSeconds-start,Is.EqualTo(10*86400).Within(1e-6));
            clock.ToggleReverse();clock.Advance(1);
            Assert.That(clock.TtSeconds-start,Is.EqualTo(9*86400).Within(1e-6));
            clock.TogglePause();double paused=clock.TtSeconds;clock.Advance(1);
            Assert.That(clock.TtSeconds,Is.EqualTo(paused));
            clock.SetScale(3e7);Assert.That(clock.ScaleLabel,Is.EqualTo("1 year/s"));
            clock.SetUtc(new DateTime(2050,12,30,0,0,0,DateTimeKind.Utc));clock.Advance(1);
            Assert.That(clock.RangeLimited,Is.True);Assert.That(clock.Paused,Is.True);
            Assert.That(clock.Utc,Is.EqualTo(SolarTime.ValidToUtc).Within(TimeSpan.FromMilliseconds(1)));
            clock.ToggleReverse();
            Assert.That(clock.RangeLimited,Is.False);Assert.That(clock.Paused,Is.False);
            clock.SetUtc(new DateTime(1700,1,1,0,0,0,DateTimeKind.Utc));
            Assert.That(clock.RangeLimited,Is.True);Assert.That(clock.Utc,Is.EqualTo(SolarTime.ValidFromUtc).Within(TimeSpan.FromMilliseconds(1)));
        }

        /// <summary>範囲の端で止まった後、Space・逆行・倍率の変更のどれで再開しても、内向きなら範囲の警告が消え、外向きなら次の進みで端に止まり直す。</summary>
        [TestCase("Space",true)][TestCase("Reverse",true)][TestCase("Faster",true)][TestCase("Slower",true)]
        [TestCase("Space",false)][TestCase("Faster",false)][TestCase("Slower",false)]
        public void ResumingFromTheRangeLimitClearsTheWarningOnlyWhenMovingInward(string resume,bool inward){
            var clock=new SolarSystemClock(new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc));
            clock.SetScale(86400*7);
            // 最大側の端で止める。内向きの再開は逆行、外向きの再開は順行。Reverse の再開だけは操作そのものが向きを変える。
            if(inward&&resume!="Reverse"){clock.ToggleReverse();}
            clock.SetUtc(new DateTime(2100,1,1,0,0,0,DateTimeKind.Utc));
            Assert.That(clock.RangeLimited,Is.True);Assert.That(clock.Paused,Is.True);
            switch(resume){
                case "Space":clock.TogglePause();break;
                case "Reverse":clock.ToggleReverse();break;
                case "Faster":clock.Faster();break;
                default:clock.Slower();break;
            }
            Assert.That(clock.Paused,Is.False);
            Assert.That(clock.RangeLimited,Is.Not.EqualTo(inward),"内向きの再開では警告が消え、外向きの再開ではまだ端に居る。");
            double before=clock.TtSeconds;clock.Advance(1);
            if(inward){Assert.That(clock.TtSeconds,Is.LessThan(before));Assert.That(clock.RangeLimited,Is.False);}
            else{Assert.That(clock.RangeLimited,Is.True);Assert.That(clock.Paused,Is.True);Assert.That(clock.TtSeconds,Is.EqualTo(before));}
        }

        /// <summary>追従中は天体が 1e12 m 動いても、カメラと天体の Logical の差（オフセット）が raw 値のまま保たれること。</summary>
        [Test]
        public void FollowKeepsTheLogicalOffsetExactWhileTheBodyMoves(){
            var bodies=new FakeBodies();
            var camera=new SolarSystemCameraController();
            Double3 offset=new Double3(4e6,1e6,-3e6);
            camera.PlaceRelative(SolarBody.Jupiter,offset,bodies);
            L.Vector3 before=SolarSystemMath.Subtract(camera.Position,bodies.Position(SolarBody.Jupiter));
            for(int step=1;step<=50;step++){
                bodies.Positions[(int)SolarBody.Jupiter]=SolarSystemMath.Add(bodies.Positions[(int)SolarBody.Jupiter],SolarSystemMath.Vector(2e10,-3e10,1.234567e10));
                camera.Update(new SolarSystemInputSnapshot{DeltaTime=1f/60},bodies);
                L.Vector3 after=SolarSystemMath.Subtract(camera.Position,bodies.Position(SolarBody.Jupiter));
                Assert.That(after,Is.EqualTo(before),"step "+step);
            }
            Assert.That(camera.CurrentMode,Is.EqualTo(SolarSystemCameraController.Mode.Follow));
        }

        [Test]
        public void CameraNeverEntersABody(){
            var bodies=new FakeBodies();
            var camera=new SolarSystemCameraController{MinimumAltitudeFraction=0.02};
            camera.Place(bodies.Position(SolarBody.Mars),Q.identity);
            camera.Update(new SolarSystemInputSnapshot{DeltaTime=0.016f,Move=V.forward},bodies);
            double distance=SolarSystemMath.Difference(camera.Position,bodies.Position(SolarBody.Mars)).Length;
            Assert.That(distance,Is.GreaterThanOrEqualTo(1e6*1.02-1e-3));
            // 追従中に前進し続けても表面の手前で止まります。
            camera.PlaceRelative(SolarBody.Mars,new Double3(0,0,-3e6),bodies);
            for(int i=0;i<600;i++){camera.Update(new SolarSystemInputSnapshot{DeltaTime=0.1f,Move=V.forward,Boost=true},bodies);}
            distance=SolarSystemMath.Difference(camera.Position,bodies.Position(SolarBody.Mars)).Length;
            Assert.That(distance,Is.GreaterThanOrEqualTo(1e6*1.02-1e-3));
        }

        [Test]
        public void JumpArrivesAtTheArrivalOffsetAndFollows(){
            var bodies=new FakeBodies();
            var camera=new SolarSystemCameraController();
            camera.Place(SolarSystemMath.Vector(5e11,2e11,0),Q.identity);
            camera.Update(new SolarSystemInputSnapshot{DeltaTime=0,Jump=SolarBody.Saturn},bodies);
            Assert.That(camera.CurrentMode,Is.EqualTo(SolarSystemCameraController.Mode.Travel));
            for(int i=0;i<200;i++){camera.Update(new SolarSystemInputSnapshot{DeltaTime=0.02f},bodies);}
            Assert.That(camera.CurrentMode,Is.EqualTo(SolarSystemCameraController.Mode.Follow));
            Double3 offset=SolarSystemMath.Difference(camera.Position,bodies.Position(SolarBody.Saturn));
            Double3 expected=SolarSystemCameraController.ArrivalOffset(SolarBody.Saturn,bodies);
            Assert.That((offset-expected).Length,Is.LessThan(1));
            Assert.That(offset.Length,Is.EqualTo(7e6).Within(1));
            // 到着後のカメラは天体を向いています。
            V forward=camera.Rotation*V.forward;
            Assert.That(V.Dot(forward,SolarSystemMath.ToVector3((-offset).Normalized)),Is.GreaterThan(0.9999f));
            camera.Update(new SolarSystemInputSnapshot{DeltaTime=0.02f,Release=true},bodies);
            Assert.That(camera.CurrentMode,Is.EqualTo(SolarSystemCameraController.Mode.Free));
        }

        [Test]
        public void LightingTargetsTheLargestApparentBodyWithHysteresis(){
            var bodies=new FakeBodies();
            L.Vector3 camera=SolarSystemMath.Add(bodies.Position(SolarBody.Mars),SolarSystemMath.Vector(0,5e6,0));
            Assert.That(SolarSystemLighting.SelectTarget(camera,bodies,null),Is.EqualTo(SolarBody.Mars));
            // 木星が火星よりわずかに大きく見えても、比が 1.1 未満なら切り替えません。
            bodies.Radii[(int)SolarBody.Jupiter]=1e6;
            bodies.Positions[(int)SolarBody.Jupiter]=SolarSystemMath.Add(camera,SolarSystemMath.Vector(0,0,4.8e6));
            Assert.That(SolarSystemLighting.SelectTarget(camera,bodies,SolarBody.Mars),Is.EqualTo(SolarBody.Mars));
            bodies.Positions[(int)SolarBody.Jupiter]=SolarSystemMath.Add(camera,SolarSystemMath.Vector(0,0,3e6));
            Assert.That(SolarSystemLighting.SelectTarget(camera,bodies,SolarBody.Mars),Is.EqualTo(SolarBody.Jupiter));
            double au=PlanetEphemeris.AstronomicalUnitMeters;
            Assert.That(SolarSystemLighting.IntensityFor(au,2,0.75),Is.EqualTo(2).Within(1e-12));
            Assert.That(SolarSystemLighting.IntensityFor(4*au,2,0.75),Is.EqualTo(1).Within(1e-12));
            Assert.That(SolarSystemLighting.IntensityFor(4*au,2,0),Is.EqualTo(2.0/16).Within(1e-12));
            Assert.That(SolarSystemLighting.IntensityFor(4*au,2,1),Is.EqualTo(2).Within(1e-12));
            var lighting=new SolarSystemLighting();
            lighting.Update(camera,bodies,1);
            Double3 expected=SolarSystemMath.Difference(bodies.Position(lighting.Target),bodies.Position(SolarBody.Sun)).Normalized;
            Assert.That((lighting.Direction-expected).Length,Is.LessThan(1e-9));
        }

        [Test]
        public void LabelProjectionMatchesPinholeAndHidesOccludedBodies(){
            var bodies=new FakeBodies();
            L.Vector3 camera=SolarSystemMath.Vector(-1e10,0,0);
            Q rotation=Q.LookRotation(V.right,V.up);
            var placements=new SolarSystemLabelPlacement[SolarBodies.Count];
            SolarSystemLabelProjection.Project(camera,rotation,50,1920,1080,bodies,placements);
            // 全天体が +X の一直線上なので、画面中央に重なり、最も手前の太陽の円板に後ろの天体は隠れます。
            Assert.That(placements[(int)SolarBody.Sun].Visible,Is.True);
            Assert.That(placements[(int)SolarBody.Sun].X,Is.EqualTo(960).Within(1e-3));
            Assert.That(placements[(int)SolarBody.Sun].Y,Is.EqualTo(540).Within(1e-3));
            Assert.That(placements[(int)SolarBody.Mercury].Visible,Is.False);
            // 視線の後ろは表示しません。
            SolarSystemLabelProjection.Project(camera,Q.LookRotation(V.left,V.up),50,1920,1080,bodies,placements);
            Assert.That(placements[(int)SolarBody.Sun].Visible,Is.False);
            // 上へ 10° ずらした天体は、投影面の高さ tan(10°)/tan(25°) だけ上に出ます。
            bodies.Positions[(int)SolarBody.Neptune]=SolarSystemMath.Add(camera,SolarSystemMath.Vector(1e12,1e12*Math.Tan(10*Math.PI/180),0));
            SolarSystemLabelProjection.Project(camera,rotation,50,1920,1080,bodies,placements);
            double expectedY=540-Math.Tan(10*Math.PI/180)/Math.Tan(25*Math.PI/180)*540;
            Assert.That(placements[(int)SolarBody.Neptune].Visible,Is.True);
            Assert.That(placements[(int)SolarBody.Neptune].Y,Is.EqualTo(expectedY).Within(0.05));
        }

        [Test]
        public void OrbitEllipsePassesThroughEachBody(){
            var frame=new SolarSystemFrame();
            foreach(double tt in new[]{-3e9,0.0,8.4e8,1.5e9}){
                SolarSystemEphemeris.Evaluate(tt,SolarSystemEphemeris.DefaultMoonMassFraction,frame);
                foreach(SolarBody body in SolarBodies.All){
                    if(body==SolarBody.Sun){continue;}
                    OrbitEllipse orbit=SolarSystemEphemeris.Orbit(body,tt);
                    // 軌道線は、惑星は日心（地球は地球月系の重心、冥王星は冥王星系の重心）、衛星（月を含む）は親の天体の中心から見た位置を通る。
                    Double3 expected=SolarBodies.IsSatellite(body)?frame.ParentRelativeEclipticMeters[(int)body]:
                        body==SolarBody.Earth?frame.EarthMoonBarycenterMeters:
                        body==SolarBody.Pluto?frame.EclipticPositionMeters[(int)body]+frame.ParentRelativeEclipticMeters[(int)SolarBody.Charon]*DwarfEphemeris.CharonMassFraction:frame.EclipticPositionMeters[(int)body];
                    // 冥王星の位置は重心から μ·r を引いた和（6e12 m の倍精度の刻みは約 1 mm）なので、許容を少し広げる。
                    Assert.That((orbit.Point(orbit.CurrentEccentricAnomaly)-expected).Length,Is.LessThan(body==SolarBody.Pluto?5e-3:1e-3),body.ToString());
                }
            }
        }

        private static int CountPolylines(System.Collections.Generic.List<Vector2> line){
            int count=0;bool open=false;
            foreach(Vector2 point in line){if(float.IsNaN(point.x)){open=false;}else if(!open){open=true;count++;}}
            return count;
        }

        [Test]
        public void OrbitProjectionFollowsTheEllipseAndCutsHiddenParts(){
            var bodies=new FakeBodies();
            foreach(SolarBody body in SolarBodies.All){if(body!=SolarBody.Sun){bodies.Positions[(int)body]=SolarSystemMath.Vector(0,-1e13,0);}}
            var circle=new OrbitEllipse(1e11,0,0,0,0,0);
            var line=new System.Collections.Generic.List<Vector2>();
            // 太陽の真上 3e11 m から見下ろすと、円は画面中央を中心とする半径 tan(atan(1/3))/tan(25°)×540 画素の 1 本の閉じた線。
            L.Vector3 above=SolarSystemMath.Vector(0,3e11,0);
            SolarSystemOrbitProjection.Project(above,Q.LookRotation(V.down,V.forward),50,1920,1080,bodies,L.Vector3.Zero,circle,line);
            Assert.That(CountPolylines(line),Is.EqualTo(1));
            double expected=(1.0/3.0)/Math.Tan(25*Math.PI/180)*540;
            int points=0;
            foreach(Vector2 point in line){
                if(float.IsNaN(point.x)){continue;}
                points++;
                Assert.That(Math.Sqrt((point.x-960)*(point.x-960)+(point.y-540)*(point.y-540)),Is.EqualTo(expected).Within(0.05));
            }
            Assert.That(points,Is.EqualTo(SolarSystemOrbitProjection.Offsets.Count));
            // 現在位置の前後は一様な刻みより細かく、1e-12 rad 未満まで点がある（天体の近くでも弦が天体から外れない）。
            double finest=double.MaxValue;
            foreach(double offset in SolarSystemOrbitProjection.Offsets){if(offset!=0){finest=Math.Min(finest,Math.Abs(offset));}}
            Assert.That(finest,Is.LessThan(1e-12));
            // 黄道面上から太陽を見ると、太陽の後ろの部分とカメラの後ろの部分で線が切れる。
            L.Vector3 side=SolarSystemMath.Vector(-2e10,0,0);
            SolarSystemOrbitProjection.Project(side,Q.LookRotation(V.right,V.up),50,1920,1080,bodies,L.Vector3.Zero,circle,line);
            Assert.That(CountPolylines(line),Is.GreaterThanOrEqualTo(2));
            foreach(Vector2 point in line){
                if(float.IsNaN(point.x)){continue;}
                Assert.That(point.x,Is.InRange(-1920f,3840f));Assert.That(point.y,Is.InRange(-1080f,2160f));
                // 太陽の円板（半径 atan(7e8/2e10) 相当）の内側には線を引かない。
                double sunPixels=(7e8/2e10)/Math.Tan(25*Math.PI/180)*540;
                Assert.That(Math.Sqrt((point.x-960)*(point.x-960)+(point.y-540)*(point.y-540)),Is.GreaterThan(sunPixels*0.98));
            }
        }

        [Test]
        public void ImageAnalysisAcceptsTheExpectedDiskOnly(){
            const int width=320,height=200;
            float[] image=new float[width*height*3];
            double cx=150.5,cy=90.5,r=40;
            for(int y=0;y<height;y++){
                for(int x=0;x<width;x++){
                    double dx=x+0.5-cx,dy=(height-1-y)+0.5-cy;
                    if(dx*dx+dy*dy<=r*r){int i=(y*width+x)*3;image[i]=0.3f;image[i+1]=0.3f;image[i+2]=0.3f;}
                }
            }
            var expected=new SolarSystemLabelPlacement{Visible=true,X=(float)cx,Y=(float)cy,RadiusPixels=(float)r};
            Assert.That(SolarSystemImageAnalysis.Measure(image,width,height,expected,1,true).DiskPassed,Is.True);
            var shifted=expected;shifted.X+=10;
            Assert.That(SolarSystemImageAnalysis.Measure(image,width,height,shifted,1,true).DiskPassed,Is.False);
            var larger=expected;larger.RadiusPixels=60;
            Assert.That(SolarSystemImageAnalysis.Measure(image,width,height,larger,1,true).DiskPassed,Is.False);
            // 背景だけ（何も描かれていない）画像は合格にしません。
            Assert.That(SolarSystemImageAnalysis.Measure(new float[width*height*3],width,height,expected,1,true).DiskPassed,Is.False);
            image[0]=float.NaN;
            Assert.That(SolarSystemImageAnalysis.Measure(image,width,height,expected,1,true).DiskPassed,Is.False);
        }

        /// <summary>解析的に描いた三軸楕円体では輪郭のずれがほぼ 0 で、5% 大きく描くと正のずれとして検出されること。</summary>
        [Test]
        public void SilhouetteMeasurementDetectsOversizedDrawing(){
            const int width=480,height=270;const float fov=50;
            Q camera=Q.LookRotation(new V(0.15f,0.08f,1f).normalized,V.up);
            Matrix3 bodyRotation=Matrix3.RotationX(0.3)*Matrix3.RotationZ(0.2);
            Double3 radii=new Double3(1.0,0.9,0.97),bodyFromCamera=new Double3(0.4,0.2,4.0);
            float[] Render(Double3 drawn){
                var image=new float[width*height*3];
                double tanHalf=Math.Tan(fov*Math.PI/360),aspect=(double)width/height;
                Matrix3 toLocal=bodyRotation.Transposed;
                Double3 origin=toLocal*(-bodyFromCamera);
                Double3 p=new Double3(origin.X/drawn.X,origin.Y/drawn.Y,origin.Z/drawn.Z);
                for(int y=0;y<height;y++){
                    for(int x=0;x<width;x++){
                        V view=new V((float)(((x+0.5)/width*2-1)*tanHalf*aspect),(float)(((y+0.5)/height*2-1)*tanHalf),1f).normalized;
                        V world=camera*view;
                        Double3 local=toLocal*new Double3(world.x,world.y,world.z);
                        Double3 q=new Double3(local.X/drawn.X,local.Y/drawn.Y,local.Z/drawn.Z);
                        double a=Double3.Dot(q,q),b=2*Double3.Dot(p,q),c=Double3.Dot(p,p)-1;
                        if(b*b-4*a*c>=0){int i=(y*width+x)*3;image[i]=0.2f;image[i+1]=0.2f;image[i+2]=0.2f;}
                    }
                }
                return image;
            }
            SolarSystemImageAnalysis.MeasureSilhouette(Render(radii),width,height,fov,camera,bodyFromCamera,bodyRotation,radii,out int edges,out double max,out _,out double mean);
            Assert.That(edges,Is.GreaterThan(200));
            Assert.That(max,Is.LessThan(1.2));
            Assert.That(Math.Abs(mean),Is.LessThan(0.6));
            SolarSystemImageAnalysis.MeasureSilhouette(Render(radii*1.05),width,height,fov,camera,bodyFromCamera,bodyRotation,radii,out _,out _,out _,out double oversized);
            Assert.That(oversized,Is.GreaterThan(2));
        }

        [Test]
        public void EpochAndTimeScaleArgumentsOverrideTheScene(){
            DateTime epoch=SolarSystemDirector.ResolveEpoch("2030-01-01T00:00:00Z",new[]{"Player.exe","-solar-epoch=2017-10-15T12:00:00Z"},null);
            Assert.That(epoch,Is.EqualTo(new DateTime(2017,10,15,12,0,0,DateTimeKind.Utc)));
            Assert.That(epoch.Kind,Is.EqualTo(DateTimeKind.Utc));
            epoch=SolarSystemDirector.ResolveEpoch("2030-01-01T00:00:00Z",new string[0],"https://example.test/index.html?solar-acceptance=shots&solar-epoch=2020-02-29T06%3A00%3A00Z");
            Assert.That(epoch,Is.EqualTo(new DateTime(2020,2,29,6,0,0,DateTimeKind.Utc)));
            epoch=SolarSystemDirector.ResolveEpoch("2030-01-01T00:00:00Z",null,null);
            Assert.That(epoch,Is.EqualTo(new DateTime(2030,1,1,0,0,0,DateTimeKind.Utc)));
            Assert.That(SolarSystemDirector.ResolveTimeScale(86400,new[]{"--solar-timescale=0"},null),Is.EqualTo(0));
            Assert.That(SolarSystemDirector.ResolveTimeScale(86400,new[]{"--solar-timescale=abc"},null),Is.EqualTo(86400));
        }

        [Test]
        public void SimulationPlacesTheMoonRelativeToEarthInLogicalSpace(){
            var simulation=new SolarSystemSimulation(SolarSystemEphemeris.DefaultMoonMassFraction);
            simulation.Evaluate(SolarTime.UtcToTtSeconds(new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc)));
            L.Vector3 relative=SolarSystemMath.Subtract(simulation.Position(SolarBody.Moon),simulation.Position(SolarBody.Earth));
            Double3 expected=simulation.Frame.MoonGeocentricMeters.SwapYZ;
            Assert.That(relative,Is.EqualTo(SolarSystemMath.Vector(expected)));
            double earthDistance=SolarSystemMath.Read(simulation.Position(SolarBody.Earth)).Length/PlanetEphemeris.AstronomicalUnitMeters;
            Assert.That(earthDistance,Is.InRange(0.98,1.02));
        }
    }
}

namespace Omni.SolarSystem.Tests{
    /// <summary>地形待ちの速度連続性と、連続探索の境界条件を保護する。</summary>
    public sealed class SolarContinuousExplorationTests{
        [Test]
        public void ReadinessChangesDoNotInstantlyReplaceTheVelocity(){
            var clock=new SolarLandingProgress();clock.Advance(.01,false);
            Assert.That(clock.Rate,Is.InRange(.95,1));clock.Advance(10,false);
            clock.Advance(.01,true);Assert.That(clock.Rate,Is.InRange(0,.02));
        }
        private static double Progress(int fps){
            var clock=new SolarLandingProgress();
            for(int i=0;i<fps*8;i++){clock.Advance(1.0/fps,i<fps||i>=3*fps&&i<4*fps||i>=5*fps);}
            return clock.Elapsed;
        }
        [Test]
        public void TheSameReadyScheduleHasTheSameProgressAt30And120Fps(){Assert.That(Progress(30),Is.EqualTo(Progress(120)).Within(1e-10));}
        [Test]
        public void InvalidFrameTimesFailClosed(){Assert.Throws<ArgumentOutOfRangeException>(()=>new SolarLandingProgress().Advance(double.NaN,true));}
        [Test]
        public void ContinuousTravelHasStationaryEndpoints(){
            Assert.That(SolarSystemDirector.ExplorationEase(0),Is.EqualTo(0));Assert.That(SolarSystemDirector.ExplorationEase(1),Is.EqualTo(1));
            double epsilon=1e-4;
            Assert.That(SolarSystemDirector.ExplorationEase(epsilon)/epsilon,Is.LessThan(1e-6));
            Assert.That((1-SolarSystemDirector.ExplorationEase(1-epsilon))/epsilon,Is.LessThan(1e-6));
        }
        [Test]
        public void InterplanetaryWeightsReserveTimeAtBothEnds(){
            double d=4e12,t=1.0/180;
            Assert.That(SolarSystemDirector.ExplorationTransferWeight(0,d),Is.EqualTo(0));
            Assert.That(SolarSystemDirector.ExplorationTransferWeight(1,d),Is.EqualTo(1));
            Assert.That(d*SolarSystemDirector.ExplorationTransferWeight(t,d),Is.LessThan(1000));
            Assert.That(d*(1-SolarSystemDirector.ExplorationTransferWeight(1-t,d)),Is.LessThan(1000));
            double previous=0;for(int i=1;i<=180;i++){double w=SolarSystemDirector.ExplorationTransferWeight(i/180.0,d);Assert.That(w,Is.GreaterThanOrEqualTo(previous));previous=w;}
        }

        [Test]
        public void CloudExplorationDoesNotDeclareASolidSurface(){
            foreach(var body in new[]{SolarBody.Jupiter,SolarBody.Saturn,SolarBody.Uranus,SolarBody.Neptune}){
                Assert.That(Omni.SolarSystem.Surface.SolarSurfaceCatalog.TryGet(body,out _),Is.False);
            }
        }
    }
}
