using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 空のブラックホール（Runtime/Sky、Shaders/Common/AsteriaBlackHole.hlsl）の試験。
    /// 基準値は Python の基準実装（仕様/Asteria/blackhole/lens.py・imaging.py・scene.py・blackbody.py。git の外）が出した数値で、
    /// 出所と作り方は export_test_vectors.py。Python の基準実装自体は、Schwarzschild の零測地線の 3 次元の直接積分（check_geometry.py）、
    /// 全偏向角の求積（check_lens.py）、HLSL を WARP で実行した画素ごとの照合（check_hlsl.py）で検証済み。Python はこのリポジトリから再現できない（git の外）ので、
    /// 基準値は埋め込んだ数値として扱う。像の式の CPU 版は試験側の基準モデル（AsteriaBlackHoleReference）で、HLSL そのものとの一致は
    /// AsteriaBlackHoleShaderContractTests（GPU で HLSL を評価して基準モデルと比べる。Unity が必要）が確かめる。ここは Unity なしで動く試験が中心。
    /// </summary>
    public sealed class AsteriaBlackHoleTests{
        private static AsteriaBlackHoleTables s_Tables;

        [OneTimeSetUp]
        public void BuildTables(){
            s_Tables=AsteriaBlackHoleTables.BuildAll();
        }

        private static double RelativeDifference(double actual,double expected)=>Math.Abs(actual-expected)/Math.Max(Math.Abs(expected),1e-300);

        // ── 重力レンズの数値 ──

        [Test]
        public void CriticalImpactParameterIsTheEdgeOfTheShadow(){
            double bisected=AsteriaBlackHoleLens.FindCriticalImpactParameter();
            Assert.That(bisected,Is.EqualTo(1.5*Math.Sqrt(3.0)).Within(1e-5),"光線が逃げる・呑まれるの境の二分法");
            Assert.That(AsteriaBlackHoleLens.CriticalImpactParameter,Is.EqualTo(2.598076211353316).Within(1e-12));
            // 影の角半径 約 1.31°（直径 2.6°）
            double shadowDegrees=AsteriaBlackHoleLens.AngleFromImpact(AsteriaBlackHoleLens.CriticalImpactParameter,AsteriaBlackHoleLens.ObserverDistance)*180.0/Math.PI;
            Assert.That(shadowDegrees,Is.EqualTo(1.3067).Within(0.001));
            // 円盤の外縁 20 Rs が距離 113.4 Rs で視直径 20°
            Assert.That(AsteriaBlackHoleLens.ObserverDistance,Is.EqualTo(113.4).Within(0.05));
            double discDegrees=2.0*Math.Atan(AsteriaBlackHoleLens.DiscOuterRadius/AsteriaBlackHoleLens.ObserverDistance)*180.0/Math.PI;
            Assert.That(discDegrees,Is.EqualTo(20.0).Within(1e-9));
        }

        [Test]
        public void InfinityDeflectionMatchesTheReferenceAndTheWeakField(){
            // Python（ODE）の値。求積（Gauss-Legendre）とも 1e-6 で一致を確認済み
            double[][] reference={
                new[]{3.0,1.719388310172},new[]{5.0,0.590395787691},new[]{20.0,0.108104076759},new[]{50.0,0.041222539992},new[]{100.0,0.020299966492},
            };
            foreach(double[] row in reference){
                Assert.That(AsteriaBlackHoleLens.InfinityDeflection(row[0]),Is.EqualTo(row[1]).Within(1e-9),"b="+row[0]);
            }
            // 弱場: α = 2/b + (15π/16)/b² + (16/3)/b³。b ≥ 50 で 1e-3（相対）以内
            foreach(double b in new[]{50.0,100.0,300.0}){
                double alpha=AsteriaBlackHoleLens.InfinityDeflection(b);
                Assert.That(RelativeDifference(alpha,AsteriaBlackHoleLens.WeakFieldDeflection(b)),Is.LessThan(1e-3),"b="+b);
                // 2/b だけとの相対差は 約 (15π/32)/b: b = 150 で 1%、b = 50 で 3%（b ≥ 50 で 1% 以内ではない）
                double leading=alpha*b/2.0-1.0;
                Assert.That(leading,Is.EqualTo(15.0*Math.PI/32.0/b).Within(0.1*15.0*Math.PI/32.0/b));
            }
            Assert.That(AsteriaBlackHoleLens.InfinityDeflection(150.0)*150.0/2.0-1.0,Is.LessThan(0.011));
        }

        [Test]
        public void DeflectionGrowsWithoutBoundTowardTheCriticalImpactParameter(){
            double critical=AsteriaBlackHoleLens.CriticalImpactParameter;
            double previous=double.PositiveInfinity;
            foreach(double offset in new[]{1e-6,1e-4,1e-3,1e-2,0.1,1.0,10.0}){
                double alpha=AsteriaBlackHoleLens.InfinityDeflection(critical+offset);
                Assert.That(alpha,Is.LessThan(previous),"b を b_c から遠ざけると α は単調に減る: offset="+offset);
                previous=alpha;
            }
            Assert.That(AsteriaBlackHoleLens.InfinityDeflection(critical+1e-3),Is.GreaterThan(5.0));
            Assert.That(AsteriaBlackHoleLens.InfinityDeflection(critical*(1.0+1e-6)),Is.GreaterThan(2.0*Math.PI),"光子球のまわりを 1 周以上する");
            // b < b_c の光線は呑み込まれる
            Assert.That(double.IsNaN(AsteriaBlackHoleLens.InfinityDeflection(critical-1e-3)));
        }

        [Test]
        public void ObserverSweepMatchesTheReference(){
            // 観測者（距離 113.43）から無限遠までの面内角 Φ(b)
            double[][] reference={
                new[]{3.0,4.834528852333},new[]{5.0,3.687892501578},new[]{10.0,3.289451305663},new[]{20.0,3.072449255606},new[]{50.0,2.726422734772},
            };
            foreach(double[] row in reference){
                Assert.That(AsteriaBlackHoleLens.SweepToInfinity(row[0],AsteriaBlackHoleLens.ObserverDistance),Is.EqualTo(row[1]).Within(1e-9),"b="+row[0]);
            }
        }

        [Test]
        public void InverseRadiusMatchesTheHighResolutionIntegration(){
            // (b, φ, u, 状態)。Python の trace_u_scalar（steps_per_unit = 400）の値。状態 −1 は φ までに逃げ去った光線
            double[][] reference={
                new[]{3.2,1.5,0.360431744500,0},new[]{5.0,2.8,0.157897786103,0},new[]{10.0,1.0,0.090031992315,0},
                new[]{4.0,4.0,-0.000612496836,-1},new[]{20.0,3.0,0.003619303216,0},new[]{2.7,6.0,0.013768199381,0},
            };
            foreach(double[] row in reference){
                double u=AsteriaBlackHoleLens.TraceInverseRadius(row[0],row[1],out int state);
                Assert.That(state,Is.EqualTo((int)row[3]));
                Assert.That(u,Is.EqualTo(row[2]).Within(1e-9),"b="+row[0]+" phi="+row[1]);
                // 表の双線形補間は、円盤の範囲（r = 3〜22）で r の相対誤差 1% 以内（Python の 3000 点の検査で最大 0.5%）
                if(state==0&&u>0.045&&u<0.34){
                    double tb=AsteriaBlackHoleLens.ImpactToCoordinate(row[0]);
                    double table=AsteriaBlackHoleReference.SampleInverseRadius(s_Tables.InverseRadius,tb,row[1]);
                    Assert.That(RelativeDifference(1.0/table,1.0/u),Is.LessThan(0.01),"表の補間: b="+row[0]+" phi="+row[1]);
                }
            }
        }

        [Test]
        public void TableGridPointsMatchTheReference(){
            // (行 = φ の index, 列 = b の index, u)。Python の表（float64）の格子点。C# は float。
            double[][] reference={
                new[]{0,100,0.008816349},new[]{30,200,0.360034222},new[]{100,150,0.632891473},new[]{200,50,2.680097074},new[]{255,300,-0.518337209},new[]{180,120,0.852545546},
            };
            foreach(double[] row in reference){
                int r=(int)row[0],c=(int)row[1];
                Assert.That(s_Tables.InverseRadius[r*AsteriaBlackHoleLens.ImpactCount+c],Is.EqualTo(row[2]).Within(2e-6),"row="+r+" col="+c);
            }
            // 全偏向角の表 α_obs[index]
            double[][] deflection={
                new[]{0,8.156030985},new[]{60,3.570278245},new[]{130,1.256272458},new[]{200,0.168578358},new[]{255,0.018244913},
            };
            foreach(double[] row in deflection){
                Assert.That(s_Tables.Deflection[(int)row[0]],Is.EqualTo(row[1]).Within(1e-5),"index="+row[0]);
            }
            // 表の値の範囲（半精度に収める）
            foreach(float u in s_Tables.InverseRadius){
                Assert.That(u,Is.InRange((float)AsteriaBlackHoleLens.InverseRadiusMin,(float)AsteriaBlackHoleLens.InverseRadiusMax));
            }
            // 観測者の位置（φ = 0）は u = 1/r_o
            for(int c=0;c<AsteriaBlackHoleLens.ImpactCount;c+=40){
                Assert.That(s_Tables.InverseRadius[c],Is.EqualTo((float)(1.0/AsteriaBlackHoleLens.ObserverDistance)).Within(1e-7f));
            }
        }

        [Test]
        public void TablesAreDeterministicSmallAndFast(){
            var watch=Stopwatch.StartNew();
            AsteriaBlackHoleTables again=AsteriaBlackHoleTables.BuildAll();
            watch.Stop();
            Assert.That(again.InverseRadius,Is.EqualTo(s_Tables.InverseRadius),"同じ入力で同じ表");
            Assert.That(again.Deflection,Is.EqualTo(s_Tables.Deflection));
            Assert.That(again.Chroma,Is.EqualTo(s_Tables.Chroma));
            // 1 フレームの予算で分けて作っても同じ（1 単位ずつ進める）
            var sliced=new AsteriaBlackHoleTables();
            int steps=0;
            while(!sliced.IsComplete){sliced.Advance(0.0);steps++;}
            Assert.That(steps,Is.EqualTo(AsteriaBlackHoleLens.ImpactCount+AsteriaBlackHoleLens.DeflectionCount+AsteriaBlackHoleColor.Count));
            Assert.That(sliced.InverseRadius,Is.EqualTo(s_Tables.InverseRadius));
            Assert.That(sliced.Progress,Is.EqualTo(1.0).Within(1e-12));
            // 生成の時間（目標 50 ms 以下。CI の揺らぎを見て 1 秒を上限）と、GPU へ上げる大きさ（半精度）
            Assert.That(watch.Elapsed.TotalMilliseconds,Is.LessThan(1000.0),"表の生成 "+watch.Elapsed.TotalMilliseconds.ToString("0.0")+" ms");
            int bytes=2*(s_Tables.InverseRadius.Length+s_Tables.Deflection.Length+s_Tables.Chroma.Length/3*4);
            Assert.That(bytes,Is.LessThan(256*1024),"GPU の表の合計（半精度）");
        }

        // ── 像（円盤・コロナ・影） ──

        [Test]
        public void FaceOnPrimaryImageRadiusIsMonotonicInImpactParameter(){
            // 仰角 90°（真上から見る）の一次像: 画素の衝突径数 b が大きいほど、横切る半径 r が大きい
            var radii=new double[3];
            var phis=new double[3];
            double previous=0.0;
            for(double b=0.5;b<=24.0;b+=0.25){
                AsteriaBlackHoleReference.CrossingRadii(b,0.0,Math.PI/2.0,s_Tables.InverseRadius,radii,phis);
                Assert.That(radii[0],Is.GreaterThan(previous),"b="+b);
                Assert.That(phis[0],Is.EqualTo(Math.PI/2.0).Within(1e-9),"真上からの一次像は φ = π/2");
                previous=radii[0];
            }
        }

        [Test]
        public void ImageMatchesTheReference(){
            // (ψ°, α°, el°, r1, r2, r3, I_shape)。Python の imaging.crossing_radii と scene.shade_full(模様なし)。r = 1e4 は横切らない
            double[][] reference={
                new[]{3.0,200.0,6.0,36.521961930,20.653269077,10000.0,1.008721981e-02},
                new[]{1.9,20.0,6.0,4.227164981,10000.0,10000.0,6.435571945e-01},
                new[]{1.7,30.0,6.0,3.207960608,10000.0,10000.0,2.676426419e-01},
                new[]{2.0,-45.0,6.0,4.643778237,10000.0,10000.0,2.081003343e-01},
                new[]{2.6,150.0,6.0,31.211777376,13.406856168,10000.0,9.558899493e-02},
                new[]{2.2,180.0,6.0,30.627456464,7.821482119,10000.0,2.476814773e-01},
                new[]{4.0,60.0,8.0,16.059141956,10000.0,10000.0,7.331731639e-02},
                new[]{1.45,90.0,0.0,2.402597096,7.276073372,10000.0,4.326577760e-01},
                new[]{2.2,180.0,0.0,78.122661114,6.922666835,10000.0,3.011938512e-01},
                new[]{1.8,100.0,0.5,27.244655338,4.298250018,10000.0,1.554181889e+00},
                new[]{2.4,-120.0,-6.0,6.559586216,10000.0,10000.0,1.718130304e-01},
                new[]{0.9,40.0,6.0,0.664872087,0.305043469,0.197925977,0.0},
            };
            var radii=new double[3];
            var phis=new double[3];
            foreach(double[] row in reference){
                double psi=row[0]*Math.PI/180.0,alpha=row[1]*Math.PI/180.0,el=row[2]*Math.PI/180.0;
                double b=AsteriaBlackHoleLens.ImpactFromAngle(psi,AsteriaBlackHoleLens.ObserverDistance);
                AsteriaBlackHoleReference.CrossingRadii(b,alpha,el,s_Tables.InverseRadius,radii,phis);
                string label="psi="+row[0]+" alpha="+row[1]+" el="+row[2];
                for(int k=0;k<3;k++){
                    Assert.That(RelativeDifference(radii[k],row[3+k]),Is.LessThan(1e-4),label+" r"+(k+1));
                }
                double intensity=AsteriaBlackHoleReference.ShapeIntensity(psi,alpha,el,s_Tables.InverseRadius);
                Assert.That(Math.Abs(intensity-row[6]),Is.LessThan(1e-3*row[6]+1e-7),label+" I_shape="+intensity+" 基準="+row[6]);
            }
        }

        [Test]
        public void ShadowIsDarkAndDiscCrossesInFront(){
            // 影の中心（ψ = 0.2°、仰角 6°）はコロナも円盤もなく 0
            Assert.That(AsteriaBlackHoleReference.ShapeIntensity(0.2*Math.PI/180.0,1.0,6.0*Math.PI/180.0,s_Tables.InverseRadius),Is.EqualTo(0.0));
            // 影の下側: 手前の円盤（前に横切る）が影を横切る。ψ = 1.0°、α = 180°（真下）
            Assert.That(AsteriaBlackHoleReference.ShapeIntensity(1.2*Math.PI/180.0,Math.PI,6.0*Math.PI/180.0,s_Tables.InverseRadius),Is.GreaterThan(0.0));
            // 表の範囲（b ≥ 25）の外は 0
            double psiOutside=AsteriaBlackHoleLens.AngleFromImpact(26.0,AsteriaBlackHoleLens.ObserverDistance);
            Assert.That(AsteriaBlackHoleReference.ShapeIntensity(psiOutside,0.3,6.0*Math.PI/180.0,s_Tables.InverseRadius),Is.EqualTo(0.0));
        }

        [Test]
        public void EdgeOnDiscKeepsAMinimumThickness(){
            // 仰角の大きさは 1° 以上に収める（|el| < 1° は 1° の像）。厚み 0 の円盤を真横から見ても、一次像が消えない
            double minimum=1.0*Math.PI/180.0;
            Assert.That(AsteriaBlackHoleImage.EffectiveElevation(0.0),Is.EqualTo(minimum).Within(1e-15));
            Assert.That(AsteriaBlackHoleImage.EffectiveElevation(-0.2*Math.PI/180.0),Is.EqualTo(-minimum).Within(1e-15));
            Assert.That(AsteriaBlackHoleImage.EffectiveElevation(6.0*Math.PI/180.0),Is.EqualTo(6.0*Math.PI/180.0).Within(1e-15));
            double psi=0.1*Math.PI/180.0,alpha=Math.PI;
            double atMinimum=AsteriaBlackHoleReference.ShapeIntensity(psi,alpha,minimum,s_Tables.InverseRadius);
            Assert.That(atMinimum,Is.GreaterThan(0.1),"影の直下の手前の円盤（一次像）が見える");
            foreach(double el in new[]{0.0,0.3,0.99}){
                Assert.That(AsteriaBlackHoleReference.ShapeIntensity(psi,alpha,el*Math.PI/180.0,s_Tables.InverseRadius),Is.EqualTo(atMinimum).Within(1e-12),"el="+el);
            }
            // 明るさの倍率も 1° の像の積分（0° の J は 1° の J）
            Assert.That(AsteriaBlackHoleImage.FluxIntegral(0.0),Is.EqualTo(AsteriaBlackHoleImage.FluxIntegral(1.0)));
            Assert.That(AsteriaBlackHoleImage.FluxIntegral(2.0),Is.GreaterThan(AsteriaBlackHoleImage.FluxIntegral(1.0)));
        }

        [Test]
        public void BelowThePlaneIsTheMirrorImage(){
            // 観測者が円盤面の反対側（仰角 −el）にいる像は、上下（α → π − α）を反転した像
            double el=6.0*Math.PI/180.0;
            for(double psiDeg=1.0;psiDeg<7.0;psiDeg+=0.37){
                for(double alpha=-3.0;alpha<3.2;alpha+=0.61){
                    double below=AsteriaBlackHoleReference.ShapeIntensity(psiDeg*Math.PI/180.0,alpha,-el,s_Tables.InverseRadius);
                    double above=AsteriaBlackHoleReference.ShapeIntensity(psiDeg*Math.PI/180.0,Math.PI-alpha,el,s_Tables.InverseRadius);
                    Assert.That(below,Is.EqualTo(above).Within(1e-12));
                }
            }
        }

        [Test]
        public void ApproachingSideIsBlueAndBright(){
            // 参照値: Python の lens.redshift_g（r, b, el°, sin α, g）
            double[][] reference={
                new[]{5.0,5.0,6.0,1.0,1.220502491},new[]{5.0,5.0,6.0,-1.0,0.636487585},new[]{10.0,12.0,6.0,0.5,1.063911170},new[]{3.5,4.0,10.0,0.9,1.224885114},
            };
            foreach(double[] row in reference){
                Assert.That(AsteriaBlackHoleReference.Redshift(row[0],row[1],Math.Cos(row[2]*Math.PI/180.0),row[3],1.0),Is.EqualTo(row[4]).Within(1e-8));
            }
            // spin = +1: 像の右（sin α > 0）が近づく側。逆向きなら左右が入れ替わる
            double cosEl=Math.Cos(6.0*Math.PI/180.0);
            Assert.That(AsteriaBlackHoleReference.Redshift(5.0,5.0,cosEl,1.0,1.0),Is.GreaterThan(AsteriaBlackHoleReference.Redshift(5.0,5.0,cosEl,-1.0,1.0)));
            Assert.That(AsteriaBlackHoleReference.Redshift(5.0,5.0,cosEl,1.0,-1.0),Is.EqualTo(AsteriaBlackHoleReference.Redshift(5.0,5.0,cosEl,-1.0,1.0)).Within(1e-12));
            // 重力赤方偏移だけ（b = 0）: ISCO（r = 3）で √(1 − 1/2) = 0.707
            Assert.That(AsteriaBlackHoleReference.Redshift(3.0,0.0,cosEl,0.0,1.0),Is.EqualTo(Math.Sqrt(0.5)).Within(1e-12));
            // 近づく側は数倍明るい（g^4）: r = 5、b = 5 で (1.22/0.64)^4 = 13
            double ratio=Math.Pow(AsteriaBlackHoleReference.Redshift(5.0,5.0,cosEl,1.0,1.0)/AsteriaBlackHoleReference.Redshift(5.0,5.0,cosEl,-1.0,1.0),4.0);
            Assert.That(ratio,Is.InRange(3.0,20.0));
        }

        [Test]
        public void DiscTemperatureAndOpacityFollowTheDesign(){
            // 面放射は r = 49/12 で最大（1）、ISCO（r = 3）で 0、外へ r^-3
            Assert.That(AsteriaBlackHoleReference.FluxShape(49.0/12.0),Is.EqualTo(1.0).Within(1e-12));
            Assert.That(AsteriaBlackHoleReference.FluxShape(3.0),Is.EqualTo(0.0).Within(1e-12));
            Assert.That(AsteriaBlackHoleReference.FluxShape(20.0),Is.EqualTo(0.0367).Within(0.0005));
            // 温度 T ∝ F^(1/4): 内側（≲ 10 Rs）は外側（≳ 15 Rs）より高い
            Assert.That(Math.Pow(AsteriaBlackHoleReference.FluxShape(5.0),0.25),Is.GreaterThan(Math.Pow(AsteriaBlackHoleReference.FluxShape(15.0),0.25)*1.5));
            // 不透明度: 内縁・外縁の外は 0、中は 1
            Assert.That(AsteriaBlackHoleReference.DiscOpacity(2.9),Is.EqualTo(0.0));
            Assert.That(AsteriaBlackHoleReference.DiscOpacity(10.0),Is.EqualTo(1.0));
            Assert.That(AsteriaBlackHoleReference.DiscOpacity(21.5),Is.EqualTo(0.0));
        }

        // ── 色 ──

        [Test]
        public void BlackbodyColorTableMatchesTheReference(){
            // (index, T, R, G, B)。Python の blackbody.chroma_lut（5,013 K の R で正規化した可視光の線形 sRGB）
            double[][] reference={
                new[]{0,1000.0,0.000006579,0.000000189,0.0},new[]{20,1787.692886,0.016121702,0.003473043,0.0},new[]{64,6417.078004,1.013283416,0.949989597,0.986492975},
                new[]{100,18258.477476,0.203447548,0.264460614,0.482137333},new[]{127,40000.0,0.028365817,0.039524142,0.082321512},
            };
            foreach(double[] row in reference){
                int i=(int)row[0];
                Assert.That(AsteriaBlackHoleColor.TemperatureAt(i),Is.EqualTo(row[1]).Within(1e-3));
                for(int c=0;c<3;c++){
                    Assert.That(s_Tables.Chroma[i*3+c],Is.EqualTo(row[2+c]).Within(1e-6+1e-5*row[2+c]),"index="+i+" c="+c);
                }
            }
            // 5,013 K（主星の有効温度）は R = 1 で、主星の色（AsteriaShading の 1.0, 0.80, 0.65）に近い
            AsteriaBlackHoleColor.RgbPerBolometric(AsteriaBlackHoleColor.ReferenceTemperature,out double r,out double g,out double b,out double efficacy);
            Assert.That(g/r,Is.EqualTo(0.80).Within(0.01));
            Assert.That(b/r,Is.EqualTo(0.65).Within(0.025));
            // 黒体の視感効果度（lm/W）は 5,000 K で約 82、6,500 K で約 95（最大）、3,000 K で約 21
            Assert.That(efficacy,Is.EqualTo(81.69).Within(0.1));
            Assert.That(AsteriaBlackHoleColor.LuminousEfficacy(6500.0),Is.EqualTo(95.39).Within(0.1));
            Assert.That(AsteriaBlackHoleColor.LuminousEfficacy(3000.0),Is.EqualTo(20.70).Within(0.1));
            // 低温は赤く、高温は青い
            Assert.That(s_Tables.Chroma[40*3],Is.GreaterThan(s_Tables.Chroma[40*3+2]),"低温は R > B");
            Assert.That(s_Tables.Chroma[100*3],Is.LessThan(s_Tables.Chroma[100*3+2]),"高温は R < B");
        }

        // ── 明るさの換算 ──

        [Test]
        public void EddingtonFractionGivesTheDesignIrradiance(){
            // 設計書 §7 の表: f → 観測者での全放射の放射照度（W/m²）
            double[][] reference={
                new[]{1e-10,0.4468},new[]{1e-9,4.4677},new[]{3e-9,13.4030},new[]{1e-8,44.6767},new[]{1e-7,446.7674},new[]{1e-6,4467.6745},new[]{1e-5,44676.7449},
            };
            foreach(double[] row in reference){
                Assert.That(RelativeDifference(AsteriaBlackHolePhysics.IrradianceWattPerSquareMeter(row[0]),row[1]),Is.LessThan(1e-3),"f="+row[0]);
            }
            // f = 3e-9 で太陽定数の約 1%（0.985%）
            Assert.That(AsteriaBlackHolePhysics.SolarConstantRatio(3e-9),Is.EqualTo(0.01).Within(2e-4));
            Assert.That(AsteriaBlackHolePhysics.SolarConstantRatio(3e-9)*100.0,Is.EqualTo(0.985).Within(0.005));
            // 静穏 0.33%（4.5 W/m²）、フレア 3.3 倍
            Assert.That(AsteriaBlackHolePhysics.SolarConstantRatio(1e-9),Is.EqualTo(0.0033).Within(0.0001));
            Assert.That(AsteriaBlackHolePhysics.SolarConstantRatio(1e-6),Is.EqualTo(3.3).Within(0.1));
            // 設計書の質量 2e9 太陽質量: Rs = 5.9e12 m、観測者までの距離 6.7e14 m（光で 25.9 日）
            Assert.That(AsteriaBlackHolePhysics.SchwarzschildRadiusMeters,Is.EqualTo(5.906e12).Within(0.01e12));
            Assert.That(AsteriaBlackHolePhysics.ObserverDistanceMeters/AsteriaBlackHolePhysics.LightSpeed/86400.0,Is.EqualTo(25.9).Within(0.1));
            // 状態の並び
            double previous=0.0;
            foreach(AsteriaBlackHoleState state in Enum.GetValues(typeof(AsteriaBlackHoleState))){
                double f=AsteriaBlackHolePhysics.EddingtonFraction(state);
                Assert.That(f,Is.GreaterThan(previous),state.ToString());
                previous=f;
            }
            Assert.That(AsteriaBlackHolePhysics.EddingtonFraction(AsteriaBlackHoleState.Operating),Is.EqualTo(3e-9));
        }

        [Test]
        public void PixelScaleReproducesTheIrradianceFromTheImage(){
            // 像の立体角積分 J(el) を像から数値積分し（C# の CPU 版）、表（Python の積分）と 1.5% 以内で合うこと
            foreach(double el in new[]{3.0,6.0,10.0}){
                double numeric=AsteriaBlackHoleReference.FluxIntegralNumeric(el,s_Tables.InverseRadius,500,160);
                Assert.That(RelativeDifference(numeric,AsteriaBlackHoleImage.FluxIntegral(el)),Is.LessThan(0.015),"el="+el+" J="+numeric);
            }
            // 画素値の倍率 scale = π F / (S0 J): 像を立体角で積分した全放射が F に戻る（∫ I_b dΩ = F、I_b = S0 scale I_shape / π）
            foreach(double el in new[]{0.0,0.5,2.0,6.0,10.0}){
                foreach(double f in new[]{1e-9,3e-9,1e-6}){
                    double scale=AsteriaBlackHolePhysics.PixelScale(f,el);
                    double flux=AsteriaBlackHolePhysics.SolarConstant*scale*AsteriaBlackHoleImage.FluxIntegral(el)/Math.PI;
                    Assert.That(RelativeDifference(flux,AsteriaBlackHolePhysics.IrradianceWattPerSquareMeter(f)),Is.LessThan(1e-12));
                }
            }
            // f = 3e-9、仰角 6° の倍率は約 8.8（円盤の範囲の平均の画素値は約 0.3）
            Assert.That(AsteriaBlackHolePhysics.PixelScale(3e-9,6.0),Is.EqualTo(8.84).Within(0.05));
            // 仰角の符号は無視（円盤面の反対側から見ても同じ明るさ）。範囲外は 10° に収める
            Assert.That(AsteriaBlackHoleImage.FluxIntegral(-6.0),Is.EqualTo(AsteriaBlackHoleImage.FluxIntegral(6.0)));
            Assert.That(AsteriaBlackHoleImage.FluxIntegral(30.0),Is.EqualTo(AsteriaBlackHoleImage.FluxIntegral(10.0)));
        }

        // ── 空の中の位置・シェーダーとの一致・設定 ──

        [Test]
        public void SkyDirectionFollowsTheLocalHorizonConvention(){
            var world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            AsteriaNode hero=world.Node("landmarks","heroTower");
            double lat=hero.Number("latitudeDeg"),lon=hero.Number("longitudeDeg");
            AsteriaShading.DirectionFor(lat,lon,AsteriaBlackHoleSettings.DefaultSkyElevationDegrees,AsteriaBlackHoleSettings.DefaultSkyAzimuthDegrees,out double x,out double y,out double z);
            Assert.That(Math.Sqrt(x*x+y*y+z*z),Is.EqualTo(1.0).Within(1e-12));
            // 局所の天頂・東・北（天体座標）から、高度 20°・方位 95° を読み返す
            AsteriaFrames.BodyFromLatLon(lat,lon,out double ux,out double uy,out double uz);
            double la=lat*Math.PI/180.0,lo=lon*Math.PI/180.0;
            double ex=Math.Cos(lo),ey=-Math.Sin(lo),ez=0;
            double nx=-Math.Sin(la)*Math.Sin(lo),ny=-Math.Sin(la)*Math.Cos(lo),nz=Math.Cos(la);
            Assert.That(Math.Asin(x*ux+y*uy+z*uz)*180.0/Math.PI,Is.EqualTo(20.0).Within(1e-9),"高度");
            double east=x*ex+y*ey+z*ez,north=x*nx+y*ny+z*nz;
            Assert.That(Math.Atan2(east,north)*180.0/Math.PI,Is.EqualTo(95.0).Within(1e-9),"方位（北 0°、東 90°）");
            // 主星の置き方（SubsolarFor）と同じ約束
            AsteriaShading.SubsolarFor(lat,lon,20.0,95.0,out double sLat,out double sLon);
            AsteriaFrames.BodyFromLatLon(sLat,sLon,out double bx,out double by,out double bz);
            Assert.That(Math.Abs(bx-x)+Math.Abs(by-y)+Math.Abs(bz-z),Is.LessThan(1e-12));
            // 名所の塔は赤道の近く（緯度 0.259°）。東寄りの方位 95° のブラックホールは、地平線の上 20°
            Assert.That(Math.Abs(lat),Is.LessThan(1.0));
        }

        [Test]
        public void ImageUpIsTheProjectedZenith(){
            var world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            AsteriaNode hero=world.Node("landmarks","heroTower");
            double lat=hero.Number("latitudeDeg"),lon=hero.Number("longitudeDeg");
            AsteriaShading.DirectionFor(lat,lon,20.0,95.0,out double nx,out double ny,out double nz);
            AsteriaFrames.BodyFromLatLon(lat,lon,out double zx,out double zy,out double zz);
            AsteriaBlackHoleSky.ImageUp(nx,ny,nz,zx,zy,zz,out double ux,out double uy,out double uz);
            Assert.That(Math.Sqrt(ux*ux+uy*uy+uz*uz),Is.EqualTo(1.0).Within(1e-12));
            Assert.That(ux*nx+uy*ny+uz*nz,Is.EqualTo(0.0).Within(1e-12),"up は n に垂直");
            Assert.That(ux*zx+uy*zy+uz*zz,Is.GreaterThan(0.9),"up は天頂の側（円盤の軸が上を向く）");
            // right = cross(up, n) は水平（天頂に垂直）: 基準の時刻に円盤が地平線に平行な帯として見える
            double rx=uy*nz-uz*ny,ry=uz*nx-ux*nz,rz=ux*ny-uy*nx;
            Assert.That(rx*zx+ry*zy+rz*zz,Is.EqualTo(0.0).Within(1e-12));
            // 天頂が n と平行なら北極、n が北極なら +X で代える（数値が壊れない）
            AsteriaBlackHoleSky.ImageUp(1.0,0.0,0.0,1.0,0.0,0.0,out double fx,out double fy,out double fz);
            Assert.That(fx*1.0,Is.EqualTo(0.0).Within(1e-12));
            Assert.That(Math.Sqrt(fx*fx+fy*fy+fz*fz),Is.EqualTo(1.0).Within(1e-12));
            Assert.That(fz,Is.EqualTo(1.0).Within(1e-12),"北極で代える");
            AsteriaBlackHoleSky.ImageUp(0.0,0.0,1.0,0.0,0.0,1.0,out double gx,out double gy,out double gz);
            Assert.That(double.IsFinite(gx)&&double.IsFinite(gy)&&double.IsFinite(gz),Is.True);
            Assert.That(Math.Sqrt(gx*gx+gy*gy+gz*gz),Is.EqualTo(1.0).Within(1e-12));
            Assert.That(gz,Is.EqualTo(0.0).Within(1e-12));
        }

        [Test]
        public void ShaderConstantsMatchTheCSharpSide(){
            string text=File.ReadAllText("Assets/Omni/Demo/Asteria/Shaders/Common/AsteriaBlackHole.hlsl");
            double Constant(string name){
                Match m=Regex.Match(text,@"static const float "+name+@"\s*=\s*([-0-9.eE+]+);");
                Assert.That(m.Success,Is.True,"HLSL に "+name+" がありません");
                return double.Parse(m.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture);
            }
            Assert.That(Constant("AsteriaBhCritical"),Is.EqualTo(AsteriaBlackHoleLens.CriticalImpactParameter).Within(1e-6));
            Assert.That(Constant("AsteriaBhDiscIn"),Is.EqualTo(AsteriaBlackHoleLens.DiscInnerRadius));
            Assert.That(Constant("AsteriaBhDiscOut"),Is.EqualTo(AsteriaBlackHoleLens.DiscOuterRadius));
            Assert.That(RelativeDifference(Constant("AsteriaBhFluxPeakInverse"),AsteriaBlackHoleReference.FluxPeakInverse),Is.LessThan(1e-7));
            Assert.That(Constant("AsteriaBhTimeScale"),Is.EqualTo(AsteriaBlackHoleReference.TimeScale));
            Assert.That(Constant("AsteriaBhPatternRadius"),Is.EqualTo(AsteriaBlackHoleReference.PatternRadius));
            Assert.That(Constant("AsteriaBhCoronaGain"),Is.EqualTo(AsteriaBlackHoleReference.CoronaGain));
            Assert.That(Constant("AsteriaBhCoronaScale"),Is.EqualTo(AsteriaBlackHoleReference.CoronaScale));
            Assert.That(Constant("AsteriaBhCoronaTemperature"),Is.EqualTo(AsteriaBlackHoleReference.CoronaTemperature));
            // 背景の星をずらす範囲（25° から 45° で消す）。float2(25°, 45°) の rad
            Match fade=Regex.Match(text,@"AsteriaBhLensFade\s*=\s*float2\(([-0-9.eE+]+),\s*([-0-9.eE+]+)\)");
            Assert.That(fade.Success,Is.True);
            Assert.That(double.Parse(fade.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture),Is.EqualTo(25.0*Math.PI/180.0).Within(1e-7));
            Assert.That(double.Parse(fade.Groups[2].Value,System.Globalization.CultureInfo.InvariantCulture),Is.EqualTo(45.0*Math.PI/180.0).Within(1e-7));
            // 表の寸法は C# が global で書く（HLSL に直書きしない）
            Assert.That(text.Contains("_AsteriaBlackHoleLens2"),Is.True);
            // フレアのホットスポット（半径 Rs、初期の方位 rad、ln r の幅、方位の幅 rad）・強さの係数・放射の上限
            Assert.That(Constant("AsteriaBhFlareGain"),Is.EqualTo(AsteriaBlackHoleReference.FlareGain));
            Assert.That(Constant("AsteriaBhOutputLimit"),Is.EqualTo(AsteriaBlackHoleReference.OutputLimit));
            Match spots=Regex.Match(text,@"AsteriaBhSpots\[2\]\s*=\s*\{\s*float4\(([^)]*)\)\s*,\s*float4\(([^)]*)\)\s*\}");
            Assert.That(spots.Success,Is.True,"AsteriaBhSpots");
            for(int k=0;k<2;k++){
                string[] parts=spots.Groups[1+k].Value.Split(',');
                Assert.That(parts.Length,Is.EqualTo(4));
                for(int c=0;c<4;c++){
                    Assert.That(double.Parse(parts[c],System.Globalization.CultureInfo.InvariantCulture),Is.EqualTo(AsteriaBlackHoleReference.FlareSpots[k][c]).Within(1e-9),"spot "+k+" "+c);
                }
            }
        }

        [Test]
        public void SettingsDefaultsFollowTheDesign(){
            var settings=new AsteriaBlackHoleSettings();
            Assert.That(settings.Enabled,Is.True);
            Assert.That(settings.ElevationDegrees,Is.EqualTo(6f));
            Assert.That(settings.EddingtonFraction,Is.EqualTo(3e-9f));
            Assert.That(settings.SkyAzimuthDegrees,Is.EqualTo(95f));
            Assert.That(settings.SkyElevationDegrees,Is.EqualTo(20f));
            Assert.That(settings.ReverseRotation,Is.False);
            // 仰角は ±10° に収める。f は 1e-12〜1e-3
            settings.ElevationDegrees=40f;
            Assert.That(settings.ElevationDegrees,Is.EqualTo(10f));
            settings.ElevationDegrees=-40f;
            Assert.That(settings.ElevationDegrees,Is.EqualTo(-10f));
            settings.SetState(AsteriaBlackHoleState.Flare);
            Assert.That(settings.EddingtonFraction,Is.EqualTo(1e-6f).Within(1e-12f));
            settings.EddingtonFraction=1.0f;
            Assert.That(settings.EddingtonFraction,Is.EqualTo(1e-3f));
        }

        [Test]
        public void SkyDoesNotDrawUntilTheTablesAreReady(){
            var sky=new AsteriaBlackHoleSky();
            Assert.That(sky.IsReady,Is.False);
            Shader.SetGlobalVector("_AsteriaBlackHole0",new Vector4(1,2,3,4));
            sky.Apply(new AsteriaBlackHoleSettings(),Vector3.forward,Vector3.up,0f);
            Assert.That(Shader.GetGlobalVector("_AsteriaBlackHole0").w,Is.EqualTo(0f),"表が未完成なら w = 0（描かない）");
            sky.Release();
        }

        [Test]
        public void SkyUploadsTexturesAndWritesTheDesignValues(){
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null){Assert.Ignore("グラフィックス装置がない（-nographics）ので、テクスチャを作る試験は行わない。");}
            var sky=new AsteriaBlackHoleSky();
            try{
                sky.Advance(double.PositiveInfinity);
                if(sky.IsUnsupported){Assert.Ignore("RHalf・RGBAHalf を使えない環境。");}
                Assert.That(sky.IsReady,Is.True);
                var settings=new AsteriaBlackHoleSettings();
                sky.Apply(settings,new Vector3(0,0,1),new Vector3(0,1,0),12.5f);
                Assert.That(Shader.GetGlobalVector("_AsteriaBlackHole0").w,Is.EqualTo((float)AsteriaBlackHoleLens.ObserverDistance).Within(1e-4f));
                Vector4 v2=Shader.GetGlobalVector("_AsteriaBlackHole2");
                Assert.That(v2.x,Is.EqualTo((float)Math.Sin(6.0*Math.PI/180.0)).Within(1e-6f));
                Assert.That(v2.y,Is.EqualTo((float)Math.Cos(6.0*Math.PI/180.0)).Within(1e-6f));
                Assert.That(v2.z,Is.EqualTo((float)AsteriaBlackHolePhysics.PixelScale(3e-9,6.0)).Within(1e-4f));
                Assert.That(v2.w,Is.EqualTo(8000f));
                Assert.That(Shader.GetGlobalVector("_AsteriaBlackHole1").w,Is.EqualTo(1f));
                Vector4 v3=Shader.GetGlobalVector("_AsteriaBlackHole3");
                Assert.That(v3.y,Is.EqualTo(12.5f));
                Assert.That(v3.z,Is.EqualTo(1f));
                Assert.That(Shader.GetGlobalTexture("_AsteriaBhLens"),Is.Not.Null);
                settings.Enabled=false;
                sky.Apply(settings,new Vector3(0,0,1),new Vector3(0,1,0),0f);
                Assert.That(Shader.GetGlobalVector("_AsteriaBlackHole0").w,Is.EqualTo(0f));
            }finally{
                sky.Release();
            }
        }
    }
}
