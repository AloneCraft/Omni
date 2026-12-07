using System;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// ブラックホールを第 2 の光源にする値（AsteriaBlackHoleLight）と、照明の単位・主星の見かけ・夜の明るさの目安。Unity を要しない。
    /// 基準値は Python の基準実装（光線追跡の像の画素ごとに、輝度温度の黒体の可視の色を足した直接の和。scratchpad bhredesign/r4/bake_bh_light.py の出力）。
    /// </summary>
    public sealed class AsteriaBlackHoleLightTests{
        /// <summary>(f, 仰角°, R, G, B): 像の画素ごとの直接の和（照明の単位）。</summary>
        private static readonly double[][] Reference={
            new[]{1.5e-7,1,1.958492e-03,3.154652e-04,0.0},
            new[]{4.5e-7,1,6.700958e-02,1.775524e-02,1.145637e-03},
            new[]{4.5e-7,3,5.572935e-02,1.454530e-02,8.724574e-04},
            new[]{1.5e-7,6,9.978075e-04,1.383385e-04,0.0},
            new[]{4.5e-7,6,4.060895e-02,9.876795e-03,3.639032e-04},
            new[]{9e-7,6,2.779588e-01,8.811614e-02,1.115647e-02},
            new[]{1e-5,6,3.849160e+01,2.264233e+01,1.178163e+01},
            new[]{1e-4,6,8.616425e+02,7.089198e+02,6.419680e+02},
            new[]{4.5e-7,10,2.588947e-02,5.631485e-03,6.635458e-05},
            new[]{1e-5,10,3.369637e+01,1.910581e+01,9.255537e+00},
        };

        [Test]
        public void VisibleIrradianceMatchesTheRayTracedImage(){
            foreach(double[] row in Reference){
                AsteriaBlackHoleLight.Irradiance(row[0],row[1],out double r,out double g,out double b);
                string where=FormattableString.Invariant($"f={row[0]:g} el={row[1]}");
                // 表（96 区間）の誤差は −1.2〜0%、等色関数の積分（5 nm の Simpson と 1 nm の台形）の差は 0.4% 以下
                Assert.That(r/row[2]-1,Is.InRange(-0.02,0.01),"R "+where);
                Assert.That(g/row[3]-1,Is.InRange(-0.025,0.01),"G "+where);
                // B は R の 1% 以上のときだけ割合で比べる（それ未満は色にほぼ効かず、表の区間の粗さで最大 −8%）
                if(row[4]>1e-2*row[2]){Assert.That(b/row[4]-1,Is.InRange(-0.05,0.02),"B "+where);}
                else{Assert.That(b,Is.LessThanOrEqualTo(Math.Max(1.02*row[4],1e-12)).And.LessThan(1e-2*r+1e-12),"B "+where);}
            }
        }

        [Test]
        public void OperatingLightIsARedTwilightAboutTwoPercentOfTheStar(){
            AsteriaBlackHoleLight.Irradiance(AsteriaBlackHolePhysics.DefaultEddingtonFraction,AsteriaBlackHoleSettings.DefaultElevationDegrees,out double r,out double g,out double b);
            double y=AsteriaBlackHoleLight.Luminance(r,g,b);
            // 設計書 §7: 法線入射の可視の照度 約 310 lx、主星の 1.9%（全放射では主星の 4.7 倍）
            Assert.That(AsteriaBlackHoleLight.Lux(r,g,b),Is.EqualTo(309.0).Within(3).Percent);
            Assert.That(y/AsteriaBlackHoleLight.UnitLuminance,Is.EqualTo(0.019).Within(0.001));
            Assert.That(AsteriaBlackHolePhysics.StarIrradianceRatio(AsteriaBlackHolePhysics.DefaultEddingtonFraction),Is.EqualTo(4.71).Within(0.01));
            // 赤橙: G は R の 1/4、B はほぼ 0
            Assert.That(g/r,Is.InRange(0.2,0.3));
            Assert.That(b/r,Is.LessThan(0.02));
            // 照明の単位 1 は主星の白い面の照度 約 16,230 lx（主星の黒体の視感効果度 81.6 lm/W × 198.86 W/m²）
            Assert.That(AsteriaBlackHoleLight.UnitIlluminanceLux,Is.EqualTo(16234.0).Within(0.2).Percent);
        }

        [Test]
        public void IrradianceGrowsWithFeedingAndFallsWithElevation(){
            double[] fractions={1e-9,1e-8,1.5e-7,3e-7,4.5e-7,9e-7,3e-6,1e-5,1e-4};
            double[] elevations={0.0,1.0,2.5,4.0,6.0,7.3,9.0,10.0,-6.0};
            foreach(double el in elevations){
                double previous=-1;
                foreach(double f in fractions){
                    AsteriaBlackHoleLight.Irradiance(f,el,out double r,out double g,out double b);
                    double y=AsteriaBlackHoleLight.Luminance(r,g,b);
                    Assert.That(y,Is.GreaterThan(previous),FormattableString.Invariant($"f={f:g} el={el}"));
                    Assert.That(double.IsFinite(r)&&double.IsFinite(g)&&double.IsFinite(b),Is.True);
                    previous=y;
                }
            }
            // 同じ f（全放射が同じ）なら、仰角が大きいほど像が広がって温度が下がり、可視は減る
            foreach(double f in new[]{1.5e-7,4.5e-7,1e-5}){
                double previous=double.MaxValue;
                for(double el=1.0;el<=10.0;el+=0.5){
                    AsteriaBlackHoleLight.Irradiance(f,el,out double r,out double g,out double b);
                    double y=AsteriaBlackHoleLight.Luminance(r,g,b);
                    Assert.That(y,Is.LessThan(previous),FormattableString.Invariant($"f={f:g} el={el}"));
                    previous=y;
                }
                // 仰角の符号と 1° 未満は 1° と同じ（像の約束）
                AsteriaBlackHoleLight.Irradiance(f,-6.0,out double rn,out _,out _);
                AsteriaBlackHoleLight.Irradiance(f,6.0,out double rp,out _,out _);
                Assert.That(rn,Is.EqualTo(rp));
                AsteriaBlackHoleLight.Irradiance(f,0.3,out double r0,out _,out _);
                AsteriaBlackHoleLight.Irradiance(f,1.0,out double r1,out _,out _);
                Assert.That(r0,Is.EqualTo(r1));
            }
            // 静穏（f = 1e-9）は見えない
            AsteriaBlackHoleLight.Irradiance(1e-9,6.0,out double rq,out _,out _);
            Assert.That(rq,Is.LessThan(1e-15));
        }

        // ── 夜の明るさの目安（設計書 §13: D1 19:30 で地上 約 62 lx、真夜中 約 260 lx）──
        // 大気の透過率は、シェーダーの大気（AsteriaAtmosphere.hlsl）と同じ係数（地球の海面の Rayleigh・Mie・オゾン × 地表の密度の比、寸法表のスケールハイト）で、
        // 球の大気を斜めに通る光路を直接積分します（シェーダーの LUT とは独立な計算）。設計書の値はエアロゾル 0.10 を仮定した見積りで、こちらは Mie が薄い分だけ明るい。

        private static readonly double[] Rayleigh={5.802e-3,13.558e-3,33.1e-3};
        private static readonly double[] Ozone={0.650e-3,1.881e-3,0.085e-3};
        private const double MieExtinction=2.0e-3+0.22e-3;

        private static double[] Transmittance(AsteriaAtmosphereParameters p,double elevationDeg){
            double rg=p.GroundRadiusKm,rt=p.TopRadiusKm,e=elevationDeg*Math.PI/180.0;
            double r0=rg+0.001;
            double b=r0*Math.Sin(e);
            double length=-b+Math.Sqrt(b*b-(r0*r0-rt*rt));
            const int steps=4000;
            double[] depth=new double[3];
            for(int i=0;i<steps;i++){
                double t=(i+0.5)/steps*length;
                double x=t*Math.Cos(e),y=r0+t*Math.Sin(e);
                double h=Math.Max(Math.Sqrt(x*x+y*y)-rg,0.0);
                double ray=p.DensityScale*Math.Exp(-h/p.RayleighScaleHeightKm);
                double mie=p.DensityScale*Math.Exp(-h/p.MieScaleHeightKm);
                double oz=p.DensityScale*Math.Max(0.0,1.0-Math.Abs(h-25.0)/15.0);
                for(int c=0;c<3;c++){depth[c]+=(Rayleigh[c]*ray+MieExtinction*mie+Ozone[c]*oz)*length/steps;}
            }
            return new[]{Math.Exp(-depth[0]),Math.Exp(-depth[1]),Math.Exp(-depth[2])};
        }

        private static double GroundLux(AsteriaAtmosphereParameters p,double elevationDeg){
            AsteriaBlackHoleLight.Irradiance(AsteriaBlackHolePhysics.DefaultEddingtonFraction,AsteriaBlackHoleSettings.DefaultElevationDegrees,out double r,out double g,out double b);
            double[] t=Transmittance(p,elevationDeg);
            double s=Math.Sin(elevationDeg*Math.PI/180.0);
            return AsteriaBlackHoleLight.Lux(r*t[0]*s,g*t[1]*s,b*t[2]*s);
        }

        [Test]
        public void NightGroundIlluminanceIsARedTwilight(){
            var world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            var p=new AsteriaAtmosphereParameters(world);
            // デモの日の 19:30 のブラックホールの中心の高度（AsteriaSkyClockTests で 20° ± 1°）
            var sky=new AsteriaCelestial(world);
            AsteriaNode hero=world.Node("landmarks","heroTower");
            sky.SubsolarAtLocalTime(19.5,out _,out double sLon);
            sky.BlackHoleInertial(out double ix,out double iy,out double iz);
            AsteriaCelestial.BodyFromInertial(sky.RotationDegrees(sLon),ix,iy,iz,out double bx,out double by,out double bz);
            AsteriaCelestial.Horizontal(hero.Number("latitudeDeg"),hero.Number("longitudeDeg"),bx,by,bz,out double elevation,out _);
            double evening=GroundLux(p,elevation);
            double midnight=GroundLux(p,84.0);
            // 設計書 62 lx・260 lx（計画の目安 65〜80 lx）
            Assert.That(evening,Is.InRange(50.0,95.0),"19:30 の地上の水平面（lx）");
            Assert.That(midnight,Is.InRange(220.0,300.0),"真夜中の地上の水平面（lx）");
            // 照明の値: 白い地面（反射率 1）の画素値の輝度は 19:30 で約 0.004（主星の昼の約 1/250）
            double unitY=AsteriaBlackHoleLight.UnitLuminance;
            Assert.That(evening/AsteriaBlackHoleLight.UnitIlluminanceLux*unitY,Is.InRange(0.002,0.006));
            // 星明かりは実際の夜空の桁（0.001〜0.003 lx）で、ブラックホールの夜の 1e-4 未満（以前の環境光 0.02 は約 325 lx 相当だった）
            Assert.That(AsteriaBlackHoleLight.StarlightLux,Is.InRange(0.001,0.003));
            Assert.That(AsteriaBlackHoleLight.StarlightLux/evening,Is.LessThan(1e-4));
            Assert.That(0.02*AsteriaBlackHoleLight.UnitIlluminanceLux,Is.GreaterThan(300.0));
        }

        // ── 主星の見かけ（寸法表から）と、シェーダーの角半径 ──

        [Test]
        public void StarDiscAngularRadiusFollowsTheWorld(){
            var world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            AsteriaNode constants=world.Node("constants");
            double radius=world.Node("star").Number("radiusSolar")*constants.Number("solarRadius");
            double distance=world.Node("planet","orbit").Number("semiMajorAxisAU")*constants.Number("astronomicalUnit");
            double angular=Math.Asin(radius/distance);
            Assert.That(angular,Is.EqualTo(0.00236).Within(0.5).Percent,"主星の角半径（rad）。視直径 0.27°");
            string sky=File.ReadAllText("Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaSky.hlsl");
            Match disc=Regex.Match(sky,@"float radius = ([0-9.eE+-]+);");
            Assert.That(disc.Success,Is.True,"AsteriaSunDisc の角半径");
            Assert.That(double.Parse(disc.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture),Is.EqualTo(angular).Within(1).Percent);
            string structure=File.ReadAllText("Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaStructurePass.hlsl");
            Match penumbra=Regex.Match(structure,@"float penumbra = max\(-s \* ([0-9.eE+-]+), 1000\.0\);");
            Assert.That(penumbra.Success,Is.True,"AsteriaPlanetShadow の半影");
            Assert.That(double.Parse(penumbra.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture),Is.EqualTo(angular).Within(1).Percent);
            // 古い主星（0.5657 AU、視直径 0.71°）の角半径 0.0062 は残っていない
            Assert.That(sky.Contains("0.0062"),Is.False);
            Assert.That(structure.Contains("0.0062"),Is.False);
        }
    }
}
