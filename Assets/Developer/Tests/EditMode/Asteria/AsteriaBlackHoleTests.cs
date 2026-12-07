using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 空のブラックホール（Runtime/Sky、Shaders/Common/AsteriaBlackHole.hlsl）の試験。
    /// 基準値は Python の基準実装（仕様/Asteria/blackhole/lens.py・imaging.py・scene.py・blackbody.py。git の外）が出した数値で、
    /// 出所と作り方は export_test_vectors.py（観測者の距離 r_o = 78.322 Rs・全偏向角の表の上限 b = 60 の値は、R_O と B_DEFLECTION_MAX だけを変えた複製で、同じ関数・刻みのまま出した）。Python の基準実装自体は、Schwarzschild の零測地線の 3 次元の直接積分（check_geometry.py）、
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
            // 影の角半径 約 1.89°（直径 3.78°。Python の lens.psi_of_b(b_c)）
            double shadowDegrees=AsteriaBlackHoleLens.AngleFromImpact(AsteriaBlackHoleLens.CriticalImpactParameter,AsteriaBlackHoleLens.ObserverDistance)*180.0/Math.PI;
            Assert.That(shadowDegrees,Is.EqualTo(1.888770).Within(1e-5));
            // 観測者は 78.322 Rs（寸法表 blackHole.starOrbitRadiusRs）。円盤の外縁 20 Rs は平坦な幾何で視直径 28.65°
            Assert.That(AsteriaBlackHoleLens.ObserverDistance,Is.EqualTo(78.322));
            double discDegrees=2.0*Math.Atan(AsteriaBlackHoleLens.DiscOuterRadius/AsteriaBlackHoleLens.ObserverDistance)*180.0/Math.PI;
            Assert.That(discDegrees,Is.EqualTo(28.649414).Within(1e-5));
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
            // 観測者（距離 78.322）から無限遠までの面内角 Φ(b)
            double[][] reference={
                new[]{3.0,4.822668267137},new[]{5.0,3.668106393146},new[]{10.0,3.249704514378},new[]{20.0,2.991509149903},new[]{50.0,2.491096620305},
            };
            foreach(double[] row in reference){
                Assert.That(AsteriaBlackHoleLens.SweepToInfinity(row[0],AsteriaBlackHoleLens.ObserverDistance),Is.EqualTo(row[1]).Within(1e-9),"b="+row[0]);
            }
        }

        [Test]
        public void InverseRadiusMatchesTheHighResolutionIntegration(){
            // (b, φ, u, 状態)。Python の trace_u_scalar（steps_per_unit = 400）の値。状態 −1 は φ までに逃げ去った光線
            double[][] reference={
                new[]{3.2,1.5,0.361945658307,0},new[]{5.0,2.8,0.155146611067,0},new[]{10.0,1.0,0.092006131436,0},
                new[]{4.0,4.0,-0.000192640317,-1},new[]{20.0,3.0,-0.000049542507,-1},new[]{2.7,6.0,0.009817063900,0},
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
                new[]{0,100,0.012767805},new[]{30,200,0.362520839},new[]{100,150,0.633074258},new[]{200,50,2.665976834},new[]{255,300,-0.522256703},new[]{180,120,0.854653674},
            };
            foreach(double[] row in reference){
                int r=(int)row[0],c=(int)row[1];
                Assert.That(s_Tables.InverseRadius[r*AsteriaBlackHoleLens.ImpactCount+c],Is.EqualTo(row[2]).Within(2e-6),"row="+r+" col="+c);
            }
            // 全偏向角の表 α_obs[index]
            double[][] deflection={
                new[]{0,8.155919675},new[]{60,3.667366595},new[]{130,1.409393962},new[]{200,0.226542575},new[]{255,0.028220896},
            };
            foreach(double[] row in deflection){
                Assert.That(s_Tables.Deflection[(int)row[0]],Is.EqualTo(row[1]).Within(1e-5),"index="+row[0]);
            }
            // 全偏向角の表の b の上限は、観測者から見える b の上限 r_o/√(1 − 1/r_o)（ψ = 90°）より内側で（外側では ψ = asin(...) が NaN）、背景のずらしが 0 になる ψ = 45° を覆う。表に NaN が無い
            double observableImpact=AsteriaBlackHoleLens.ObserverDistance/Math.Sqrt(1.0-1.0/AsteriaBlackHoleLens.ObserverDistance);
            Assert.That(AsteriaBlackHoleLens.DeflectionImpactMax,Is.LessThan(observableImpact));
            Assert.That(AsteriaBlackHoleLens.ImpactFromAngle(AsteriaBlackHoleReference.LensFadeEnd,AsteriaBlackHoleLens.ObserverDistance),Is.LessThan(AsteriaBlackHoleLens.DeflectionImpactMax));
            Assert.That(AsteriaBlackHoleLens.AngleFromImpact(AsteriaBlackHoleLens.DeflectionImpactMax,AsteriaBlackHoleLens.ObserverDistance)*180.0/Math.PI,Is.EqualTo(49.567).Within(0.001));
            foreach(float alpha in s_Tables.Deflection){
                Assert.That(float.IsFinite(alpha),Is.True,"全偏向角の表に NaN・∞ が無い");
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
            Assert.That(again.ChromaPhysical,Is.EqualTo(s_Tables.ChromaPhysical));
            // 1 フレームの予算で分けて作っても同じ（1 単位ずつ進める）
            var sliced=new AsteriaBlackHoleTables();
            int steps=0;
            while(!sliced.IsComplete){sliced.Advance(0.0);steps++;}
            Assert.That(steps,Is.EqualTo(AsteriaBlackHoleLens.ImpactCount+AsteriaBlackHoleLens.DeflectionCount+AsteriaBlackHoleColor.Count+AsteriaBlackHoleColor.PhysicalCount));
            Assert.That(sliced.InverseRadius,Is.EqualTo(s_Tables.InverseRadius));
            Assert.That(sliced.ChromaPhysical,Is.EqualTo(s_Tables.ChromaPhysical));
            Assert.That(sliced.Progress,Is.EqualTo(1.0).Within(1e-12));
            // 生成の時間（目標 50 ms 以下。CI の揺らぎを見て 1 秒を上限）と、GPU へ上げる大きさ（半精度）
            Assert.That(watch.Elapsed.TotalMilliseconds,Is.LessThan(1000.0),"表の生成 "+watch.Elapsed.TotalMilliseconds.ToString("0.0")+" ms");
            int bytes=2*(s_Tables.InverseRadius.Length+s_Tables.Deflection.Length+s_Tables.Chroma.Length/3*4+s_Tables.ChromaPhysical.Length/3*4);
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
            // (ψ°, α°, el°, r1, r2, r3, I_shape)。Python の imaging.crossing_radii と scene.shade_full(模様なし)。r = 1e4 は横切らない。
            // ψ は、r_o = 113.43 のときの点と同じ衝突径数 b になる角（小数 2 桁）: 奥の円盤の一次・二次像、内縁、光子リングの近く、真横（0°・0.5°）、円盤面の反対側、影の内側
            double[][] reference={
                new[]{4.34,200.0,6.0,31.976622226,22.454000296,10000.0,7.412578534e-03},
                new[]{2.75,20.0,6.0,4.284944642,10000.0,10000.0,6.440328988e-01},
                new[]{2.46,30.0,6.0,3.236499026,10000.0,10000.0,3.342445584e-01},
                new[]{2.89,-45.0,6.0,4.695682133,10000.0,10000.0,2.103659794e-01},
                new[]{3.76,150.0,6.0,27.830428472,14.114429395,10000.0,8.389102355e-02},
                new[]{3.18,180.0,6.0,27.347897465,8.030325939,10000.0,2.366223896e-01},
                new[]{5.79,60.0,8.0,17.038920051,10000.0,10000.0,6.178544361e-02},
                new[]{2.10,90.0,0.0,2.399082594,7.801803593,10000.0,3.687238581e-01},
                new[]{3.18,180.0,0.0,59.708368636,7.077594018,10000.0,2.913163443e-01},
                new[]{2.60,100.0,0.5,24.604298365,4.338876646,10000.0,1.527159327e+00},
                new[]{3.47,-120.0,-6.0,6.690080743,10000.0,10000.0,1.700842739e-01},
                new[]{1.30,40.0,6.0,0.663696891,0.305554360,0.198461201,0.0},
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
            // 影の中心（ψ = 0.3°、仰角 6°。影の角半径は 1.89°）はコロナも円盤もなく 0
            Assert.That(AsteriaBlackHoleReference.ShapeIntensity(0.3*Math.PI/180.0,1.0,6.0*Math.PI/180.0,s_Tables.InverseRadius),Is.EqualTo(0.0));
            // 影の下側: 手前の円盤（前に横切る）が影を横切る。ψ = 1.74°、α = 180°（真下）
            Assert.That(AsteriaBlackHoleReference.ShapeIntensity(1.74*Math.PI/180.0,Math.PI,6.0*Math.PI/180.0,s_Tables.InverseRadius),Is.GreaterThan(0.0));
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
            double psi=0.15*Math.PI/180.0,alpha=Math.PI;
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
            for(double psiDeg=1.45;psiDeg<10.1;psiDeg+=0.54){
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
            // 設計書 §7 の表（運転の状態）: f → 観測者での全放射の放射照度（W/m²）。Python の imaging.irradiance_from_f（M = 9e9、r_o = 78.322）
            double[][] reference={
                new[]{1e-10,0.2082},new[]{1e-9,2.0822},new[]{1.5e-7,312.3311},new[]{4.5e-7,936.9932},new[]{9e-7,1873.9864},new[]{1e-5,20822.0709},new[]{1e-4,208220.7088},
            };
            AsteriaBlackHoleState[] states=(AsteriaBlackHoleState[])Enum.GetValues(typeof(AsteriaBlackHoleState));
            Assert.That(states.Length,Is.EqualTo(reference.Length));
            for(int i=0;i<reference.Length;i++){
                Assert.That(AsteriaBlackHolePhysics.EddingtonFraction(states[i]),Is.EqualTo(reference[i][0]),states[i].ToString());
                Assert.That(RelativeDifference(AsteriaBlackHolePhysics.IrradianceWattPerSquareMeter(reference[i][0]),reference[i][1]),Is.LessThan(1e-4),"f="+reference[i][0]);
            }
            // 通常運転（f = 4.5e-7）は 937 W/m²（寸法表 blackHole.irradianceAtPlanet）で、照明の単位（主星の放射照度 198.86 W/m²）の 4.71 倍
            Assert.That(AsteriaBlackHolePhysics.DefaultEddingtonFraction,Is.EqualTo(4.5e-7));
            Assert.That(AsteriaBlackHolePhysics.EddingtonFraction(AsteriaBlackHoleState.Operating),Is.EqualTo(AsteriaBlackHolePhysics.DefaultEddingtonFraction));
            Assert.That(AsteriaBlackHolePhysics.IrradianceWattPerSquareMeter(4.5e-7),Is.EqualTo(937.0).Within(0.05));
            Assert.That(AsteriaBlackHolePhysics.StarIrradianceRatio(4.5e-7),Is.EqualTo(4.712).Within(0.001));
            Assert.That(AsteriaBlackHolePhysics.StarIrradianceRatio(1e-9),Is.EqualTo(0.01047).Within(0.00001));
            // 質量 9e9 太陽質量: Rs = 2.658e13 m（時間の基準 Rs/c = 24.6 時間）、観測者までの距離 78.322 Rs = 13,916 AU（光で 80.4 日）
            double rs=AsteriaBlackHolePhysics.SchwarzschildRadiusMeters;
            Assert.That(rs,Is.EqualTo(2.6580e13).Within(0.0001e13));
            Assert.That(rs/AsteriaBlackHolePhysics.LightSpeed/3600.0,Is.EqualTo(24.63).Within(0.01));
            double distance=AsteriaBlackHolePhysics.ObserverDistanceMeters;
            Assert.That(distance/1.495978707e11,Is.EqualTo(13916.0).Within(1.0));
            Assert.That(distance/AsteriaBlackHolePhysics.LightSpeed/86400.0,Is.EqualTo(80.37).Within(0.01));
            // 系の公転（主星とアステリアがブラックホールを回る）は 17.30 年、速さ 0.0799 c（ニュートンの円軌道）
            double gm=AsteriaBlackHolePhysics.GravitationalConstant*AsteriaBlackHolePhysics.MassSolar*AsteriaBlackHolePhysics.SolarMassKilograms;
            double period=2.0*Math.PI*Math.Sqrt(distance*distance*distance/gm);
            Assert.That(period/31557600.0,Is.EqualTo(17.30).Within(0.01));
            Assert.That(2.0*Math.PI*distance/period/AsteriaBlackHolePhysics.LightSpeed,Is.EqualTo(0.0799).Within(0.0001));
        }

        [Test]
        public void PhysicsMatchesTheWorldTable(){
            // ブラックホールの定数と照明の単位は、寸法表（AsteriaWorld.json）の値と同じ（寸法表を直したらここも直す）
            var world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            AsteriaNode hole=world.Node("blackHole");
            AsteriaNode constants=world.Node("constants");
            Assert.That(hole.Number("massSolar"),Is.EqualTo(AsteriaBlackHolePhysics.MassSolar));
            Assert.That(hole.Number("eddingtonFraction"),Is.EqualTo(AsteriaBlackHolePhysics.DefaultEddingtonFraction));
            Assert.That(hole.Number("starOrbitRadiusRs"),Is.EqualTo(AsteriaBlackHoleLens.ObserverDistance));
            Assert.That(hole.Number("discInnerRs"),Is.EqualTo(AsteriaBlackHoleLens.DiscInnerRadius));
            Assert.That(hole.Number("discOuterRs"),Is.EqualTo(AsteriaBlackHoleLens.DiscOuterRadius));
            Assert.That(RelativeDifference(AsteriaBlackHolePhysics.IrradianceWattPerSquareMeter(AsteriaBlackHolePhysics.DefaultEddingtonFraction),hole.Number("irradianceAtPlanet")),Is.LessThan(1e-5));
            Assert.That(constants.Number("eddingtonLuminosityPerSolarMass"),Is.EqualTo(AsteriaBlackHolePhysics.EddingtonLuminosityPerSolarMass));
            Assert.That(constants.Number("solarMass"),Is.EqualTo(AsteriaBlackHolePhysics.SolarMassKilograms));
            Assert.That(constants.Number("gravitationalConstant"),Is.EqualTo(AsteriaBlackHolePhysics.GravitationalConstant));
            Assert.That(constants.Number("speedOfLight"),Is.EqualTo(AsteriaBlackHolePhysics.LightSpeed));
            Assert.That(constants.Number("stefanBoltzmann"),Is.EqualTo(AsteriaBlackHolePhysics.StefanBoltzmann));
            // 照明の単位 1 = 主星（0.32 L☉）が 1.48 AU で真上から当たる放射照度
            double a=world.Node("planet","orbit").Number("semiMajorAxisAU")*constants.Number("astronomicalUnit");
            double star=world.Node("star").Number("luminositySolar")*constants.Number("solarLuminosity")/(4.0*Math.PI*a*a);
            Assert.That(RelativeDifference(AsteriaBlackHolePhysics.StarIrradiance,star),Is.LessThan(1e-4),"主星の放射照度 "+star);
        }

        [Test]
        public void PixelScaleReproducesTheIrradianceFromTheImage(){
            // 像の立体角積分 J(el) を像から数値積分し（C# の CPU 版）、表（Python の積分）と 1.5% 以内で合うこと
            foreach(double el in new[]{3.0,6.0,10.0}){
                double numeric=AsteriaBlackHoleReference.FluxIntegralNumeric(el,s_Tables.InverseRadius,500,160);
                Assert.That(RelativeDifference(numeric,AsteriaBlackHoleImage.FluxIntegral(el)),Is.LessThan(0.015),"el="+el+" J="+numeric);
            }
            // 画素値の倍率 scale = π F / (E★ J): 像を立体角で積分した全放射が F に戻る（∫ I_b dΩ = F、I_b = E★ scale I_shape / π。E★ は照明の単位の放射照度）
            foreach(double el in new[]{0.0,0.5,2.0,6.0,10.0}){
                foreach(double f in new[]{1e-9,4.5e-7,1e-5}){
                    double scale=AsteriaBlackHolePhysics.PixelScale(f,el);
                    double flux=AsteriaBlackHolePhysics.StarIrradiance*scale*AsteriaBlackHoleImage.FluxIntegral(el)/Math.PI;
                    Assert.That(RelativeDifference(flux,AsteriaBlackHolePhysics.IrradianceWattPerSquareMeter(f)),Is.LessThan(1e-12));
                }
            }
            // f = 4.5e-7、仰角 6° の倍率は約 2,063（= π × 4.712 / J(6°)、J(6°) = 7.17e-3 sr）
            Assert.That(AsteriaBlackHolePhysics.PixelScale(4.5e-7,6.0),Is.EqualTo(2063.5).Within(0.5));
            // 仰角の符号は無視（円盤面の反対側から見ても同じ明るさ）。範囲外は 10° に収める
            Assert.That(AsteriaBlackHoleImage.FluxIntegral(-6.0),Is.EqualTo(AsteriaBlackHoleImage.FluxIntegral(6.0)));
            Assert.That(AsteriaBlackHoleImage.FluxIntegral(30.0),Is.EqualTo(AsteriaBlackHoleImage.FluxIntegral(10.0)));
        }

        // ── 物理の色（PhysicalColor）: 円盤を光学的に厚い熱放射とみなし、色温度を局所の全放射輝度の輝度温度にする ──

        private static readonly Vector3 s_SkyDirection=new Vector3(0.3f,-0.5f,0.8f).normalized;

        private static Vector3 SkyUp(){
            AsteriaBlackHoleSky.ImageUp(s_SkyDirection.x,s_SkyDirection.y,s_SkyDirection.z,0.0,0.0,1.0,out double ux,out double uy,out double uz);
            return new Vector3((float)ux,(float)uy,(float)uz);
        }

        /// <summary>設定 → global（FrameVectors）→ 基準モデルの条件（契約試験と同じ受け渡し）。</summary>
        private static AsteriaBlackHoleReference.SkyConditions ConditionsFor(AsteriaBlackHoleSettings settings,float time){
            AsteriaBlackHoleSky.FrameVectors(settings,s_SkyDirection,SkyUp(),time,out _,out Vector4 h1,out Vector4 h2,out Vector4 h3);
            return new AsteriaBlackHoleReference.SkyConditions{
                ElevationRadians=settings.ElevationDegrees*Math.PI/180.0,
                Spin=h1.w,TimeSeconds=time,Flare=settings.FlareStrength,Scale=h2.z,PeakTemperature=h2.w,Pattern=true,PhysicalColor=h3.w>0.5f,VisibleBand=h3.w>1.5f,
                InverseRadius=s_Tables.InverseRadius,Deflection=s_Tables.Deflection,Chroma=s_Tables.Chroma,ChromaPhysical=s_Tables.ChromaPhysical,
            };
        }

        /// <summary>像の全体（ψ 0.2°〜18.4° を 0.1° 刻み、α を 6° 刻み。表の範囲 b &lt; 25 は ψ &lt; 18.49°）で、輝度（0.2126 R + 0.7152 G + 0.0722 B）が最大の画素と、成分の最大値。</summary>
        private static AsteriaBlackHoleReference.SkyResult BrightestPixel(AsteriaBlackHoleReference.SkyConditions conditions,out double maximumChannel){
            AsteriaBlackHoleReference.SkyResult brightest=default;
            double maximumLuminance=-1.0;
            maximumChannel=0.0;
            for(double psiDegrees=0.2;psiDegrees<18.45;psiDegrees+=0.1){
                for(double alphaDegrees=0.0;alphaDegrees<360.0;alphaDegrees+=6.0){
                    AsteriaBlackHoleReference.SkyResult pixel=AsteriaBlackHoleReference.Sky(psiDegrees*Math.PI/180.0,alphaDegrees*Math.PI/180.0,0.02,conditions);
                    double luminance=Luminance(pixel);
                    if(luminance>maximumLuminance){maximumLuminance=luminance;brightest=pixel;}
                    maximumChannel=Math.Max(maximumChannel,Math.Max(pixel.Red,Math.Max(pixel.Green,pixel.Blue)));
                }
            }
            return brightest;
        }

        private static double Luminance(AsteriaBlackHoleReference.SkyResult pixel)=>0.2126*pixel.Red+0.7152*pixel.Green+0.0722*pixel.Blue;

        [Test]
        public void PeakTemperatureFollowsTheEddingtonFraction(){
            // 設計の表（運転の状態、仰角 6°）: f → 円盤の基準の輝度温度 T_peak = (π F / (σ J(el)))^(1/4)（K）。±1%。Python（image.py、J の積分と F_rec から）の通常運転は 1,640.2 K
            double[][] reference={
                new[]{1e-10,200.3},new[]{1e-9,356.1},new[]{1.5e-7,1246.2},new[]{4.5e-7,1640.2},new[]{9e-7,1950.5},new[]{1e-5,3561.0},new[]{1e-4,6332.5},
            };
            foreach(double[] row in reference){
                double peak=AsteriaBlackHolePhysics.PeakTemperature(row[0],6.0);
                Assert.That(RelativeDifference(peak,row[1]),Is.LessThan(0.01),"f="+row[0]+" T_peak="+peak);
                double expected=Math.Pow(Math.PI*AsteriaBlackHolePhysics.IrradianceWattPerSquareMeter(row[0])/(AsteriaBlackHolePhysics.StefanBoltzmann*AsteriaBlackHoleImage.FluxIntegral(6.0)),0.25);
                Assert.That(peak,Is.EqualTo(expected).Within(1e-9*expected));
            }
            // f = 4.5e-7 の通常運転は約 1,640 K（赤橙。仰角 1° で 1,849 K、10° で 1,540 K）。T ∝ F^(1/4)（f が 100 倍で 3.162 倍）
            Assert.That(AsteriaBlackHolePhysics.PeakTemperature(4.5e-7,6.0),Is.EqualTo(1640.2).Within(0.5));
            Assert.That(AsteriaBlackHolePhysics.PeakTemperature(4.5e-7,1.0),Is.EqualTo(1848.8).Within(0.5));
            Assert.That(AsteriaBlackHolePhysics.PeakTemperature(4.5e-7,10.0),Is.EqualTo(1539.8).Within(0.5));
            Assert.That(AsteriaBlackHolePhysics.PeakTemperature(1e-4,6.0)/AsteriaBlackHolePhysics.PeakTemperature(1e-6,6.0),Is.EqualTo(Math.Pow(100.0,0.25)).Within(1e-9));
            // 仰角が大きいほど像が広く（J が大きく）、同じ F の最高温度は下がる。仰角の符号は無視し、1°〜10° に収める（J と同じ）
            Assert.That(AsteriaBlackHolePhysics.PeakTemperature(1e-7,1.0),Is.GreaterThan(AsteriaBlackHolePhysics.PeakTemperature(1e-7,6.0)));
            Assert.That(AsteriaBlackHolePhysics.PeakTemperature(1e-7,6.0),Is.GreaterThan(AsteriaBlackHolePhysics.PeakTemperature(1e-7,10.0)));
            Assert.That(AsteriaBlackHolePhysics.PeakTemperature(1e-7,-6.0),Is.EqualTo(AsteriaBlackHolePhysics.PeakTemperature(1e-7,6.0)));
            Assert.That(AsteriaBlackHolePhysics.PeakTemperature(1e-7,0.0),Is.EqualTo(AsteriaBlackHolePhysics.PeakTemperature(1e-7,1.0)));
            // σ は黒体の全放射輝度 σT⁴/π（色の表の基準 AsteriaBlackHoleColor.BolometricRadiance）の σ
            foreach(double t in new[]{500.0,2000.0,5013.0,20000.0}){
                Assert.That(RelativeDifference(AsteriaBlackHolePhysics.StefanBoltzmann*Math.Pow(t,4)/Math.PI,AsteriaBlackHoleColor.BolometricRadiance(t)),Is.LessThan(1e-9),"T="+t);
            }
            // 設定 → global: 物理の色（可視の帯を外した状態）は hole2.w = T_peak(f, 仰角)・hole3.w = 1、演出の色は hole2.w = PeakTemperature・hole3.w = 0（可視の帯は PeakTemperatureAndScaleDoNotDependOnTheBand）
            var settings=new AsteriaBlackHoleSettings{VisibleBand=false};
            Assert.That(settings.PhysicalColor,Is.True);
            AsteriaBlackHoleSky.FrameVectors(settings,s_SkyDirection,SkyUp(),0f,out _,out _,out Vector4 physical2,out Vector4 physical3);
            Assert.That(physical2.w,Is.EqualTo((float)AsteriaBlackHolePhysics.PeakTemperature(settings.EddingtonFraction,6.0)).Within(1e-3f));
            Assert.That(physical2.w,Is.EqualTo(settings.EffectivePeakTemperature));
            Assert.That(physical3.w,Is.EqualTo(1f));
            settings.PhysicalColor=false;
            AsteriaBlackHoleSky.FrameVectors(settings,s_SkyDirection,SkyUp(),0f,out _,out _,out Vector4 style2,out Vector4 style3);
            Assert.That(style2.w,Is.EqualTo(AsteriaBlackHoleSettings.DefaultPeakTemperature));
            Assert.That(style3.w,Is.EqualTo(0f));
            // 運転の状態で f が変わると T_peak も変わる（演出の色は変わらない）
            settings.SetState(AsteriaBlackHoleState.Reduced);
            Assert.That(settings.EffectivePeakTemperature,Is.EqualTo(8000f));
            settings.PhysicalColor=true;
            Assert.That(settings.EffectivePeakTemperature,Is.EqualTo(1246.2f).Within(1.0f));
            // 画素値の倍率（scale = π F / (E★ J)）は色の方式によらない
            AsteriaBlackHoleSky.FrameVectors(settings,s_SkyDirection,SkyUp(),0f,out _,out _,out Vector4 a2,out _);
            settings.PhysicalColor=false;
            AsteriaBlackHoleSky.FrameVectors(settings,s_SkyDirection,SkyUp(),0f,out _,out _,out Vector4 b2,out _);
            Assert.That(a2.z,Is.EqualTo(b2.z));
        }

        [Test]
        public void LocalBrightnessTemperatureEqualsTheColorTemperature(){
            // 画素の全放射輝度 I_b = (F / J) × g⁴ F(r)/F_peak × 模様（W/m²/sr）の輝度温度 (π I_b / σ)^(1/4) は、色の表を引く温度 T_peak × g × (F(r)/F_peak × 模様)^(1/4) に等しい
            // （g は色温度に g 倍、全放射輝度に g⁴ 倍で効くので、輝度温度も g 倍）。HLSL・基準モデルが使う式と、輝度温度の定義が合っていること
            foreach(double f in new[]{1.5e-7,4.5e-7,1e-5}){
                foreach(double elevation in new[]{1.0,6.0,10.0}){
                    double irradiance=AsteriaBlackHolePhysics.IrradianceWattPerSquareMeter(f);
                    double fluxIntegral=AsteriaBlackHoleImage.FluxIntegral(elevation);
                    foreach(double r in new[]{3.5,4.083,6.0,12.0,19.0}){
                        foreach(double sinAlpha in new[]{-0.9,0.0,0.7}){
                            double g=AsteriaBlackHoleReference.Redshift(r,4.0,Math.Cos(elevation*Math.PI/180.0),sinAlpha,1.0);
                            double flux=AsteriaBlackHoleReference.FluxShape(r);
                            double pattern=1.3;
                            double radiance=irradiance/fluxIntegral*Math.Pow(g,4)*flux*pattern;
                            double brightness=Math.Pow(Math.PI*radiance/AsteriaBlackHolePhysics.StefanBoltzmann,0.25);
                            double color=AsteriaBlackHolePhysics.PeakTemperature(f,elevation)*g*Math.Pow(flux*pattern,0.25);
                            Assert.That(RelativeDifference(brightness,color),Is.LessThan(1e-12),"f="+f+" el="+elevation+" r="+r+" sinA="+sinAlpha);
                        }
                    }
                }
            }
        }

        [Test]
        public void PixelUnitConvertsToCandelaPerSquareMeter(){
            // 画素の可視の輝度 Y（0.2126 R + 0.7152 G + 0.0722 B）は、全放射輝度 I_b の黒体が出す輝度 I_b × 視感効果度 K(T)（cd/m²）に比例する。
            // 比例係数は T によらず 683 E★ R_ref / π（E★ = 198.86 W/m² は照明の単位の放射照度、R_ref = 5,013 K の黒体の R 成分 0.1448。標準の CIE 1931 で約 6.26×10³ cd/m²。
            // 主星の色 (1, 0.79, 0.63) の輝度 0.825 を掛けると 5.16×10³ cd/m²: 照明の値 1 の白い面の輝度で、主星の照度は 0.825 × π × 6.26×10³ = 1.62×10⁴ lx）。
            // 低温（< 約 1,900 K）は B が色域の外で 0 に切られ、輝度が少し食い違うので、色域の中（3,000 K 以上）で確かめる。物理の色の表は標準の CIE 1931 で作るので、輝度も標準の視感効果度と比べる。
            double referenceRed=AsteriaBlackHoleColor.ReferenceRedStandard;
            double candelaPerPixelUnit=683.0*AsteriaBlackHolePhysics.StarIrradiance*referenceRed/Math.PI;
            Assert.That(candelaPerPixelUnit,Is.EqualTo(6.26e3).Within(0.01e3));
            // 主星（5,013 K の黒体、198.86 W/m²）の照度は E★ × K(5,013 K) = 1.62×10⁴ lx（地球の太陽の約 0.13 倍）で、画素の換算と同じ値
            AsteriaBlackHoleColor.ReferenceChroma(AsteriaBlackHoleColor.ReferenceTemperature,out double sr,out double sg,out double sb);
            double starLux=AsteriaBlackHolePhysics.StarIrradiance*AsteriaBlackHoleColor.LuminousEfficacyCie(AsteriaBlackHoleColor.ReferenceTemperature);
            Assert.That(starLux,Is.EqualTo(1.62e4).Within(0.01e4));
            Assert.That(RelativeDifference(Math.PI*candelaPerPixelUnit*(0.2126*sr+0.7152*sg+0.0722*sb),starLux),Is.LessThan(5e-3));
            foreach(double t in new[]{3000.0,5013.0,8000.0,12000.0,20000.0}){
                double radiance=2.5;
                AsteriaBlackHoleColor.ReferenceChroma(t,out double r,out double g,out double b);
                double pixelLuminance=Math.PI*radiance/AsteriaBlackHolePhysics.StarIrradiance*(0.2126*r+0.7152*g+0.0722*b);
                double candela=radiance*AsteriaBlackHoleColor.LuminousEfficacyCie(t);
                Assert.That(RelativeDifference(pixelLuminance*candelaPerPixelUnit,candela),Is.LessThan(5e-3),"T="+t);
            }
        }

        [Test]
        public void PhysicalPixelBrightnessGrowsWithTheEddingtonFraction(){
            // 運転の状態（f = 1e-10 … 1e-4。仰角 6°）が上がるほど、像の最も明るい画素の輝度が単調に増える（演出の色は f に比例するだけだが、物理の色は T_peak も上がるので桁で増える）。
            // 放射の上限（AsteriaBhOutputLimit = 30,000）に当たった後の状態は、上限のまま（フレア・事故 f = 1e-5 で当たり、大事故 f = 1e-4 も上限）
            double previous=0.0;
            bool saturated=false;
            foreach(AsteriaBlackHoleState state in Enum.GetValues(typeof(AsteriaBlackHoleState))){
                var settings=new AsteriaBlackHoleSettings{VisibleBand=false};
                settings.SetState(state);
                AsteriaBlackHoleReference.SkyResult brightest=BrightestPixel(ConditionsFor(settings,0f),out double maximumChannel);
                double luminance=Luminance(brightest);
                if(saturated){
                    Assert.That(luminance,Is.EqualTo(AsteriaBlackHoleReference.OutputLimit).Within(1.0),state+" は上限のまま");
                }else{
                    Assert.That(luminance,Is.GreaterThan(previous*1.5),state+" 輝度="+luminance+" 前の状態="+previous);
                }
                Assert.That(maximumChannel,Is.GreaterThan(0.0),state.ToString());
                saturated=luminance>=AsteriaBlackHoleReference.OutputLimit-1.0;
                if(state==AsteriaBlackHoleState.Boosted){Assert.That(saturated,Is.False,"増給餌（f = 9e-7）はまだ上限に当たらない");}
                previous=luminance;
            }
            // 最大の状態（f = 1e-4）は上限に当たる
            Assert.That(saturated,Is.True);
            Assert.That(previous,Is.EqualTo(AsteriaBlackHoleReference.OutputLimit).Within(1.0));
        }

        [Test]
        public void PhysicalDiscIsInvisibleWhenQuiet(){
            // 静穏（f = 1e-9、仰角 6°。T_peak 約 356 K、像の最高の輝度温度は約 470 K）: 円盤は赤外の光源で、可視の画素値は極めて小さい（実測 最大 7.7e-14。画素値 1 の輝度は約 6.3×10³ cd/m²）。
            // 0 ではない（描かれている）。G・B は色域の外（赤外の黒体）で 0。可視の帯（偽色）を外した物理の色
            var settings=new AsteriaBlackHoleSettings{VisibleBand=false};
            settings.SetState(AsteriaBlackHoleState.Quiet);
            AsteriaBlackHoleReference.SkyResult brightest=BrightestPixel(ConditionsFor(settings,0f),out double maximumChannel);
            Assert.That(maximumChannel,Is.LessThan(1e-11),"物理の色の静穏の円盤の最大の画素値");
            Assert.That(maximumChannel,Is.GreaterThan(1e-16));
            Assert.That(brightest.Green,Is.LessThanOrEqualTo(1e-3*brightest.Red));
            Assert.That(brightest.Blue,Is.LessThanOrEqualTo(1e-3*brightest.Red));
            // 演出の色（従来の見え方）の同じ像は明るい（最大の画素値は 1 を超える。実測 約 15）
            settings.PhysicalColor=false;
            BrightestPixel(ConditionsFor(settings,0f),out double styleMaximum);
            Assert.That(styleMaximum,Is.GreaterThan(1.0));
        }

        [Test]
        public void PhysicalColorKeepsTheOcclusionOfTheLegacyImage(){
            // 色の方式は、背景を隠す割合（影・手前の像が奥の像と背景を隠す・コロナの透過）を変えない（暗くても影と円盤の暗い帯は星を隠す）
            var physical=new AsteriaBlackHoleSettings{VisibleBand=false};
            var style=new AsteriaBlackHoleSettings{PhysicalColor=false};
            AsteriaBlackHoleReference.SkyConditions a=ConditionsFor(physical,0f),b=ConditionsFor(style,0f);
            // 可視の帯（偽色）も背景を隠す割合・全放射の形状は同じ
            AsteriaBlackHoleReference.SkyConditions band=ConditionsFor(new AsteriaBlackHoleSettings(),0f);
            Assert.That(band.VisibleBand,Is.True);
            int hidden=0;
            for(double psiDegrees=0.43;psiDegrees<17.4;psiDegrees+=0.54){
                for(double alphaDegrees=-170.0;alphaDegrees<180.0;alphaDegrees+=23.0){
                    AsteriaBlackHoleReference.SkyResult x=AsteriaBlackHoleReference.Sky(psiDegrees*Math.PI/180.0,alphaDegrees*Math.PI/180.0,0.02,a);
                    AsteriaBlackHoleReference.SkyResult y=AsteriaBlackHoleReference.Sky(psiDegrees*Math.PI/180.0,alphaDegrees*Math.PI/180.0,0.02,b);
                    Assert.That(x.Mask,Is.EqualTo(y.Mask),"ψ="+psiDegrees+" α="+alphaDegrees);
                    Assert.That(x.Shape,Is.EqualTo(y.Shape),"全放射の形状は色によらない");
                    AsteriaBlackHoleReference.SkyResult z=AsteriaBlackHoleReference.Sky(psiDegrees*Math.PI/180.0,alphaDegrees*Math.PI/180.0,0.02,band);
                    Assert.That(z.Mask,Is.EqualTo(y.Mask),"可視の帯 ψ="+psiDegrees+" α="+alphaDegrees);
                    Assert.That(z.Shape,Is.EqualTo(y.Shape),"可視の帯の全放射の形状は色によらない");
                    if(x.Mask<0.5){hidden++;}
                }
            }
            Assert.That(hidden,Is.GreaterThan(20),"影と円盤が背景を隠す画素がある");
        }

        [Test]
        public void PhysicalBandIsRedOrangeWhenOperating(){
            // 物理の色（可視の帯を外した状態）。通常運転（既定。f = 4.5e-7、T_peak 約 1,640 K）: 帯は赤橙（R > G > B）。近づく側（像の右、α = +90°）の ψ = 2.9°〜7.2° の画素で、輝度は 0.1〜1,000（実測 0.29〜211）
            var settings=new AsteriaBlackHoleSettings{VisibleBand=false};
            Assert.That(settings.EddingtonFraction,Is.EqualTo(4.5e-7f));
            AsteriaBlackHoleReference.SkyConditions conditions=ConditionsFor(settings,0f);
            foreach(double psiDegrees in new[]{2.9,3.6,4.3,5.8,7.2}){
                AsteriaBlackHoleReference.SkyResult pixel=AsteriaBlackHoleReference.Sky(psiDegrees*Math.PI/180.0,Math.PI/2.0,0.02,conditions);
                Assert.That(pixel.Red,Is.GreaterThan(pixel.Green),"R > G: ψ="+psiDegrees);
                Assert.That(pixel.Green,Is.GreaterThan(pixel.Blue),"G > B: ψ="+psiDegrees);
                Assert.That(pixel.Blue,Is.GreaterThanOrEqualTo(0.0));
                Assert.That(Luminance(pixel),Is.InRange(0.1,1000.0),"ψ="+psiDegrees);
            }
            // 近づく側の最も明るい画素（ドップラーで色温度が g 倍に上がり、可視の割合が桁で増える）の値は 100〜3,000（実測 約 540。画素値 1 = 6.3×10³ cd/m²）。
            // 遠ざかる側の帯（α = −90°）は 1e-3 未満で、左右の差は 10⁴ 倍以上（実測 5.5×10⁵ 倍）
            AsteriaBlackHoleReference.SkyResult brightest=BrightestPixel(conditions,out double maximumChannel);
            Assert.That(maximumChannel,Is.InRange(100.0,3000.0));
            AsteriaBlackHoleReference.SkyResult approaching=AsteriaBlackHoleReference.Sky(3.6*Math.PI/180.0,Math.PI/2.0,0.02,conditions);
            AsteriaBlackHoleReference.SkyResult receding=AsteriaBlackHoleReference.Sky(3.6*Math.PI/180.0,-Math.PI/2.0,0.02,conditions);
            Assert.That(Luminance(receding),Is.LessThan(1e-3));
            Assert.That(Luminance(approaching),Is.GreaterThan(1e4*Luminance(receding)));
            // 青白はまだ出ない（最も明るい画素も B/R < 0.1。実測 0.029）
            Assert.That(brightest.Blue,Is.LessThan(0.1*brightest.Red));
            // 減給餌（f = 1.5e-7、T_peak 約 1,250 K）は暗い赤: 最も明るい画素でも B = 0、R は G の 4 倍以上（実測 5.6 倍）、値は通常運転の 1/10 未満
            settings.SetState(AsteriaBlackHoleState.Reduced);
            AsteriaBlackHoleReference.SkyResult reduced=BrightestPixel(ConditionsFor(settings,0f),out double reducedMaximum);
            Assert.That(reduced.Red,Is.GreaterThan(4.0*reduced.Green));
            Assert.That(reduced.Blue,Is.LessThan(1e-3*reduced.Red));
            Assert.That(reducedMaximum,Is.LessThan(0.1*maximumChannel));
        }

        // ── 可視の帯（偽色。VisibleBand）: 円盤全体を赤橙の帯として見せる表示 ──

        /// <summary>衝突径数 b（Rs）の画素（像の方位 α°。側面は ±90°）。画素の角度 0.02 rad（乱流の筋は平均へ落ちる）。</summary>
        private static AsteriaBlackHoleReference.SkyResult ImpactPixel(double impact,double alphaDegrees,AsteriaBlackHoleReference.SkyConditions conditions){
            return AsteriaBlackHoleReference.Sky(AsteriaBlackHoleLens.AngleFromImpact(impact,AsteriaBlackHoleLens.ObserverDistance),alphaDegrees*Math.PI/180.0,0.02,conditions);
        }

        [Test]
        public void PeakTemperatureAndScaleDoNotDependOnTheBand(){
            // 可視の帯（偽色）は物理の色の上に重ねる表示: hole2.x・y・w（仰角・最高温度）と hole3.x・y・z は物理の色と同じで、印（hole3.w）だけ 2。
            // Exposure は、物理の色では scale に掛かり、可視の帯では出力を Exposure 倍にするため scale に Exposure^(1/γ) が掛かる。演出の色では可視の帯は効かない（印 0）
            var physical=new AsteriaBlackHoleSettings{VisibleBand=false,Exposure=0.5f,ElevationDegrees=-4f,FlareStrength=0.7f,ReverseRotation=true};
            var band=new AsteriaBlackHoleSettings{VisibleBand=true,Exposure=0.5f,ElevationDegrees=-4f,FlareStrength=0.7f,ReverseRotation=true};
            AsteriaBlackHoleSky.FrameVectors(physical,s_SkyDirection,SkyUp(),9f,out Vector4 p0,out Vector4 p1,out Vector4 p2,out Vector4 p3);
            AsteriaBlackHoleSky.FrameVectors(band,s_SkyDirection,SkyUp(),9f,out Vector4 b0,out Vector4 b1,out Vector4 b2,out Vector4 b3);
            Assert.That(b0,Is.EqualTo(p0));
            Assert.That(b1,Is.EqualTo(p1));
            Assert.That(b2.x,Is.EqualTo(p2.x));
            Assert.That(b2.y,Is.EqualTo(p2.y));
            Assert.That(b2.w,Is.EqualTo(p2.w),"最高温度は帯でも物理の T_peak");
            Assert.That(b3.x,Is.EqualTo(p3.x));
            Assert.That(b3.y,Is.EqualTo(p3.y));
            Assert.That(b3.z,Is.EqualTo(p3.z));
            Assert.That(p3.w,Is.EqualTo(1f));
            Assert.That(b3.w,Is.EqualTo(2f));
            Assert.That(b2.z/p2.z,Is.EqualTo((float)(Math.Pow(0.5,1.0/AsteriaBlackHoleColor.BandExponent)/0.5)).Within(1e-4f),"可視の帯の scale は Exposure^(1/γ)");
            var style=new AsteriaBlackHoleSettings{PhysicalColor=false,VisibleBand=true};
            AsteriaBlackHoleSky.FrameVectors(style,s_SkyDirection,SkyUp(),0f,out _,out _,out Vector4 s2,out Vector4 s3);
            Assert.That(s3.w,Is.EqualTo(0f),"演出の色では可視の帯は効かない");
            Assert.That(s2.w,Is.EqualTo(8000f));
        }

        [Test]
        public void VisibleBandShowsTheWholeDiscAsARedOrangeBand(){
            // 通常運転（既定。f = 4.5e-7、仰角 6°）: 円盤の外縁（一次像の側面、b = 14〜19 Rs）まで、露出 1 の暗い夜空に対してはっきり見える暗い赤（輝度 0.01 以上）で、
            // 近づく側（像の右）が遠ざかる側より明るく、内側ほど明るく黄へ寄り、外縁は赤（R > G > B）。
            AsteriaBlackHoleReference.SkyConditions conditions=ConditionsFor(new AsteriaBlackHoleSettings(),0f);
            Assert.That(conditions.VisibleBand,Is.True);
            foreach(double impact in new[]{14.0,16.0,18.0,19.0}){
                AsteriaBlackHoleReference.SkyResult approaching=ImpactPixel(impact,90.0,conditions),receding=ImpactPixel(impact,-90.0,conditions);
                Assert.That(Luminance(approaching),Is.GreaterThan(0.01),"近づく側 b="+impact);
                Assert.That(Luminance(receding),Is.GreaterThan(0.01),"遠ざかる側 b="+impact);
                Assert.That(Luminance(approaching),Is.GreaterThan(1.5*Luminance(receding)),"近づく側が明るい b="+impact);
                Assert.That(Luminance(approaching),Is.LessThan(8.0*Luminance(receding)),"b="+impact);
                Assert.That(receding.Red,Is.GreaterThan(3.0*receding.Green),"外縁の遠ざかる側は暗い赤 b="+impact);
                Assert.That(approaching.Red,Is.GreaterThan(approaching.Green));
                Assert.That(approaching.Green,Is.GreaterThan(approaching.Blue));
            }
            // 内側ほど明るく、色が黄へ寄る（G/R が増える）。近づく側の b = 4（内側）> 8 > 12 > 18
            double previousLuminance=double.PositiveInfinity,previousRatio=double.PositiveInfinity;
            foreach(double impact in new[]{4.0,8.0,12.0,18.0}){
                AsteriaBlackHoleReference.SkyResult pixel=ImpactPixel(impact,90.0,conditions);
                Assert.That(Luminance(pixel),Is.LessThan(previousLuminance),"内側ほど明るい b="+impact);
                Assert.That(pixel.Green/pixel.Red,Is.LessThan(previousRatio),"内側ほど黄 b="+impact);
                previousLuminance=Luminance(pixel);
                previousRatio=pixel.Green/pixel.Red;
            }
            // 像の全体: 内側の三日月は 1 を超えて飽和してよいが、白一色には潰さない（全成分が 1 以上の画素は円盤の画素の 1% 未満）。成分の最大値は 10 以下
            int lit=0,saturated=0,white=0;
            double maximum=0.0;
            for(double psiDegrees=0.2;psiDegrees<18.45;psiDegrees+=0.1){
                for(double alphaDegrees=0.0;alphaDegrees<360.0;alphaDegrees+=3.0){
                    AsteriaBlackHoleReference.SkyResult pixel=AsteriaBlackHoleReference.Sky(psiDegrees*Math.PI/180.0,alphaDegrees*Math.PI/180.0,0.02,conditions);
                    double brightest=Math.Max(pixel.Red,Math.Max(pixel.Green,pixel.Blue));
                    if(Luminance(pixel)<1e-3){continue;}
                    lit++;
                    maximum=Math.Max(maximum,brightest);
                    if(brightest>1.0){saturated++;}
                    if(Math.Min(pixel.Red,Math.Min(pixel.Green,pixel.Blue))>=1.0){white++;}
                }
            }
            Assert.That(lit,Is.GreaterThan(5000));
            Assert.That(saturated,Is.GreaterThan(0),"内側の三日月は飽和する");
            Assert.That(white,Is.LessThan(lit/100),"白一色に潰れた画素 "+white+" / "+lit);
            Assert.That(maximum,Is.InRange(1.0,10.0),"成分の最大値 "+maximum);
        }

        [Test]
        public void VisibleBandLuminanceFollowsThePowerLawOfTheBolometricRadiance(){
            // 円盤が不透明な内側の画素（背景の見える割合が 0。他の像・コロナは隠れる）の輝度は、色を輝度 1 に正規化してあるので L = L_ref (B / B_ref)^γ そのもの。
            // B = scale × g⁴ F(r)/F_peak × 模様 ∝ f なので、f を 2 倍にすると輝度は 2^γ 倍、Exposure を 0.5 にすると正確に 0.5 倍（scale に Exposure^(1/γ) を掛けてある）。色温度（色の黄さ）は f と共に上がる
            double gamma=AsteriaBlackHoleColor.BandExponent;
            foreach(double impact in new[]{6.0,9.0,13.0}){
                foreach(double alphaDegrees in new[]{90.0,-90.0,84.0}){
                    var one=new AsteriaBlackHoleSettings{EddingtonFraction=4.5e-7f};
                    var two=new AsteriaBlackHoleSettings{EddingtonFraction=9e-7f};
                    var half=new AsteriaBlackHoleSettings{EddingtonFraction=4.5e-7f,Exposure=0.5f};
                    AsteriaBlackHoleReference.SkyResult a=ImpactPixel(impact,alphaDegrees,ConditionsFor(one,0f));
                    AsteriaBlackHoleReference.SkyResult b=ImpactPixel(impact,alphaDegrees,ConditionsFor(two,0f));
                    AsteriaBlackHoleReference.SkyResult c=ImpactPixel(impact,alphaDegrees,ConditionsFor(half,0f));
                    string label="b="+impact+" α="+alphaDegrees;
                    Assert.That(a.Mask,Is.LessThan(1e-9),label+" 円盤が不透明な画素");
                    Assert.That(RelativeDifference(Luminance(b)/Luminance(a),Math.Pow(2.0,gamma)),Is.LessThan(1e-5),label+" f ×2");
                    Assert.That(RelativeDifference(Luminance(c)/Luminance(a),0.5),Is.LessThan(1e-5),label+" Exposure 0.5");
                    Assert.That(b.Green/b.Red,Is.GreaterThanOrEqualTo(a.Green/a.Red),label+" f が大きいほど黄");
                }
            }
        }

        [Test]
        public void VisibleBandColorIsTheBlackbodyOfTheScaledBrightnessTemperature(){
            // 不透明な内側の画素の色（R:G:B）は、局所の輝度温度の m 倍の黒体の色。輝度温度は輝度から独立に求める: 輝度 L から B = B_ref (L / L_ref)^(1/γ)（画素値の単位の全放射輝度）、
            // 画素値 B は放射輝度 I_b = B E★ / π に当たるので T_loc = (π I_b / σ)^(1/4) = (B E★ / σ)^(1/4)。色は chroma(clamp(m T_loc, 範囲)) を輝度 1 に正規化したもの
            double gamma=AsteriaBlackHoleColor.BandExponent;
            double[] weights=AsteriaBlackHoleColor.BandLuminanceWeights;
            foreach(double fraction in new[]{1.5e-7,4.5e-7,9e-7,1e-5}){
                var settings=new AsteriaBlackHoleSettings{EddingtonFraction=(float)fraction,FlareStrength=0f};
                AsteriaBlackHoleReference.SkyConditions conditions=ConditionsFor(settings,0f);
                foreach(double impact in new[]{5.0,9.0,14.0}){
                    foreach(double alphaDegrees in new[]{90.0,-90.0}){
                        AsteriaBlackHoleReference.SkyResult pixel=ImpactPixel(impact,alphaDegrees,conditions);
                        double luminance=Luminance(pixel);
                        double radiance=AsteriaBlackHoleColor.BandReference*Math.Pow(luminance/AsteriaBlackHoleColor.BandLuminance,1.0/gamma);
                        double temperature=Math.Pow(radiance*AsteriaBlackHolePhysics.StarIrradiance/AsteriaBlackHolePhysics.StefanBoltzmann,0.25);
                        double display=Math.Clamp(AsteriaBlackHoleColor.BandTemperatureGain*temperature,AsteriaBlackHoleColor.BandTemperatureMin,AsteriaBlackHoleColor.BandTemperatureMax);
                        AsteriaBlackHoleColor.ReferenceChroma(display,out double cr,out double cg,out double cb);
                        double y=weights[0]*cr+weights[1]*cg+weights[2]*cb;
                        string label="f="+fraction+" b="+impact+" α="+alphaDegrees+" T_disp="+display;
                        // 表の補間・半精度の丸め（0.4%）を見込む（最も明るい成分 R に対する相対）
                        Assert.That(pixel.Red/luminance,Is.EqualTo(cr/y).Within(0.012*cr/y),label+" R");
                        Assert.That(pixel.Green/luminance,Is.EqualTo(cg/y).Within(0.012*cr/y),label+" G");
                        Assert.That(pixel.Blue/luminance,Is.EqualTo(cb/y).Within(0.012*cr/y),label+" B");
                    }
                }
            }
        }

        // 演出の色（PhysicalColor = false）の画素: 物理の色を足す前（git 02649050）の Runtime/Sky と基準モデルの値。新しい世界の定数（M = 9e9、照明の単位 198.86 W/m²、r_o = 78.322、
        // 全偏向角の表の上限 60、J(el) の表、既定の f = 4.5e-7）だけを差し替えてコンパイルし直した版で出した（物理の色の追加の前後で演出の色が変わらないことの基準）。
        // (ψ°, α°, R, G, B, 背景の見える割合)。画素の角度 0.02 rad、模様あり（乱流の筋を除く）。ψ は r_o = 113.43 のときの点と同じ衝突径数 b になる角
        private static readonly double[][][] s_LegacyPixels={
            new[]{
                new[]{2.1,90,774.1725859076278,713.0604911772024,719.180369725912,0},
                new[]{2.46,60,378.9572679816256,372.01706769210534,418.3240903152855,0.6699342882375766},
                new[]{2.75,20,1136.280355702181,1111.54347243505,1238.2324235404021,0},
                new[]{3.18,180,515.8605432988653,445.05274671945375,403.1133774802727,0},
                new[]{3.76,150,173.39067155614137,125.01574053230176,83.93142698693295,0},
                new[]{4.34,-160,7.362251697286171,8.830671102995097,13.909740228124676,1},
                new[]{5.21,150,5.049354638728875,6.056460975578101,9.5399090159176,1},
                new[]{5.79,60,56.1121082209929,33.668545955171346,16.391604224339165,0.007376048413510028},
                new[]{7.96,-100,40.938197533453256,23.296328743151562,10.265594586582685,0},
                new[]{11.6,30,0.5921938909187802,0.7103084348276708,1.1188510697615792,1},
                new[]{15.27,-45,0.10586258635455446,0.1269771424079513,0.2000096080132741,1},
                new[]{17.49,0,0.008685796594462015,0.010418200320627746,0.016410356406020662,1},
            },
            new[]{
                new[]{2.1,90,48.5567023032554,34.091491895394526,21.871372152049197,0},
                new[]{2.46,60,21.423041071983892,13.147854512616341,6.659157152954261,0},
                new[]{2.75,20,181.54120969315966,158.3559452686789,146.03753668775371,0},
                new[]{3.18,180,410.9562428061466,407.92972432773877,465.5549185068185,0},
                new[]{3.76,150,31.409994289847795,20.52875544415155,11.633048671222898,0},
                new[]{4.34,-160,11.19324324658907,6.1817605597130925,2.5733018949062445,0},
                new[]{5.21,150,0.723582157054101,0.8679024173128786,1.3670871700893763,1},
                new[]{5.79,60,0.5666966916280695,0.6797257557450225,1.070678386557982,1},
                new[]{7.96,-100,0.24956549145350584,0.2993419492158367,0.47151215399252644,1},
                new[]{11.6,30,0.08486251484469763,0.10178855442320732,0.1603334937639032,1},
                new[]{15.27,-45,0.015170310676581419,0.01819606685880171,0.028661758571630603,1},
                new[]{17.49,0,0.001244691229914512,0.0014929479903830394,0.0023516353941984633,1},
            },
            new[]{
                new[]{2.1,90,1360.9681387499731,1257.1479946641946,1274.002190560637,0},
                new[]{2.46,60,26.18135213329805,31.40328791069141,49.46527529471371,0.9999895365197305},
                new[]{2.75,20,2346.693085522598,2359.3236721238313,2750.2386760849586,0},
                new[]{3.18,180,74.8869561446801,42.99712918694907,19.259118106675423,0},
                new[]{3.76,150,83.34725770760525,48.7277210156353,22.586425134408035,0},
                new[]{4.34,-160,12.71020219552517,15.245283624658208,24.01379605805441,1},
                new[]{5.21,150,8.717213300220907,10.455883166461259,16.469713004232418,1},
                new[]{5.79,60,220.4237178776425,151.09546876646084,93.02598846295945,0},
                new[]{7.96,-100,98.4602867417536,59.139062437282746,28.806625281273416,0},
                new[]{11.6,30,1.0223644072515201,1.2262775301711861,1.9315861380549246,1},
                new[]{15.27,-45,0.18276132531622277,0.21921352604801092,0.3452968824515361,1},
                new[]{17.49,0,0.01499517205931855,0.01798599640888055,0.02833086351802391,1},
            },
        };

        // 演出の色の設定 3 通り（物理の色を足す前の FrameVectors の値と比べる）。設定 0 は既定の f（4.5e-7）
        private static AsteriaBlackHoleSettings[] LegacySettings(){
            return new[]{
                new AsteriaBlackHoleSettings{PhysicalColor=false,ElevationDegrees=6f,FlareStrength=0.25f,ReverseRotation=false,PeakTemperature=8000f,Exposure=1f},
                new AsteriaBlackHoleSettings{PhysicalColor=false,ElevationDegrees=-3f,FlareStrength=1f,ReverseRotation=true,PeakTemperature=6500f,Exposure=0.5f,EddingtonFraction=1e-7f},
                new AsteriaBlackHoleSettings{PhysicalColor=false,ElevationDegrees=10f,FlareStrength=1.5f,ReverseRotation=false,PeakTemperature=8000f,Exposure=1f,EddingtonFraction=1e-6f},
            };
        }

        private static readonly float[] s_LegacyTimes={0f,137.5f,300f};
        // 物理の色を足す前の FrameVectors の hole2（x, y, z, w）と hole3（x, y, z, w）
        private static readonly double[][] s_LegacyGlobals={
            new[]{0.10452846437692642,0.9945219159126282,2063.476806640625,8000,0.25,0,1,0},
            new[]{0.0523359552025795,0.9986295104026794,295.7001647949219,6500,1,137.5,-1,0},
            new[]{0.1736481785774231,0.9848077297210693,3562.389404296875,8000,1.5,300,1,0},
        };

        [Test]
        public void PhysicalColorOffKeepsTheLegacyPixels(){
            // PhysicalColor = false（A への後戻り）の画素は、物理の色を足す前の値と同一（global の値も、基準モデルの画素も）。
            // HLSL そのものは、この試験が見ない。演出の色の表を引く経路（AsteriaBhColor）は契約試験 ShaderTableLookupsMatchTheCpuTables の「描画の色の選択」が守り、
            // 物理の色の追加の前後の HLSL を WARP で実行して出力を比べた 1 回限りの確認は設計書 §17.5（リポジトリの試験ではない）
            AsteriaBlackHoleSettings[] settings=LegacySettings();
            for(int c=0;c<settings.Length;c++){
                AsteriaBlackHoleSky.FrameVectors(settings[c],s_SkyDirection,SkyUp(),s_LegacyTimes[c],out _,out _,out Vector4 h2,out Vector4 h3);
                double[] expectedGlobals=s_LegacyGlobals[c];
                Assert.That(h2.x,Is.EqualTo((float)expectedGlobals[0]),"config "+c+" hole2.x");
                Assert.That(h2.y,Is.EqualTo((float)expectedGlobals[1]),"config "+c+" hole2.y");
                Assert.That(h2.z,Is.EqualTo((float)expectedGlobals[2]),"config "+c+" hole2.z（scale）");
                Assert.That(h2.w,Is.EqualTo((float)expectedGlobals[3]),"config "+c+" hole2.w（最高温度）");
                Assert.That(h3.x,Is.EqualTo((float)expectedGlobals[4]),"config "+c+" hole3.x");
                Assert.That(h3.y,Is.EqualTo((float)expectedGlobals[5]),"config "+c+" hole3.y");
                Assert.That(h3.z,Is.EqualTo((float)expectedGlobals[6]),"config "+c+" hole3.z");
                Assert.That(h3.w,Is.EqualTo((float)expectedGlobals[7]),"config "+c+" hole3.w（物理の色の印）");
                AsteriaBlackHoleReference.SkyConditions conditions=ConditionsFor(settings[c],s_LegacyTimes[c]);
                Assert.That(conditions.PhysicalColor,Is.False);
                foreach(double[] row in s_LegacyPixels[c]){
                    AsteriaBlackHoleReference.SkyResult pixel=AsteriaBlackHoleReference.Sky(row[0]*Math.PI/180.0,row[1]*Math.PI/180.0,0.02,conditions);
                    string label="config "+c+" ψ="+row[0]+" α="+row[1];
                    Assert.That(RelativeDifference(pixel.Red,row[2]),Is.LessThan(1e-12),label+" R");
                    Assert.That(RelativeDifference(pixel.Green,row[3]),Is.LessThan(1e-12),label+" G");
                    Assert.That(RelativeDifference(pixel.Blue,row[4]),Is.LessThan(1e-12),label+" B");
                    Assert.That(pixel.Mask,Is.EqualTo(row[5]).Within(1e-12),label+" 背景の見える割合");
                }
            }
        }

        [Test]
        public void PhysicalChromaTableMatchesThePlanckIntegral(){
            // 物理の色の表（300〜40,000 K、512 点、色の 1/8 乗を半精度で格納）を、Planck と標準の CIE 1931 の数値積分（AsteriaBlackHoleColor.ReferenceChroma。360〜830 nm、5 nm 刻みの Simpson 則）と比べる。
            // 半精度は出荷するビット列（AsteriaBlackHoleColor.FloatToHalfBits）。表の格子点の間（補間）と、低温側（R が 1e-26 まで下がる）を含めた範囲全体で、最も明るい成分に対して 1% 以内
            float[] shipped=new float[s_Tables.ChromaPhysical.Length];
            for(int i=0;i<shipped.Length;i++){
                shipped[i]=AsteriaBlackHoleColor.HalfBitsToFloat(AsteriaBlackHoleColor.FloatToHalfBits(s_Tables.ChromaPhysical[i]));
            }
            double worstBrightest=0.0,worstRed=0.0,worstNode=0.0,worstBrightestTemperature=0.0;
            double lnMin=Math.Log(AsteriaBlackHoleColor.PhysicalTemperatureMin),lnMax=Math.Log(AsteriaBlackHoleColor.PhysicalTemperatureMax);
            // 範囲全体を対数で等分した 3,000 点と、格子点の中間（補間の誤差が最大になる所）
            var temperatures=new List<double>();
            for(int i=0;i<=3000;i++){temperatures.Add(Math.Exp(lnMin+(lnMax-lnMin)*i/3000.0));}
            for(int i=0;i<AsteriaBlackHoleColor.PhysicalCount-1;i++){
                temperatures.Add(Math.Sqrt(AsteriaBlackHoleColor.PhysicalTemperatureAt(i)*AsteriaBlackHoleColor.PhysicalTemperatureAt(i+1)));
            }
            foreach(double t in temperatures){
                AsteriaBlackHoleColor.ReferenceChroma(t,out double er,out double eg,out double eb);
                AsteriaBlackHoleReference.SampleChromaPhysical(shipped,t,out double r,out double g,out double b);
                double brightest=Math.Max(er,Math.Max(eg,eb));
                double difference=Math.Max(Math.Abs(r-er),Math.Max(Math.Abs(g-eg),Math.Abs(b-eb)))/brightest;
                if(difference>worstBrightest){worstBrightest=difference;worstBrightestTemperature=t;}
                if(er>1e-15){worstRed=Math.Max(worstRed,Math.Abs(r/er-1.0));}
            }
            for(int i=0;i<AsteriaBlackHoleColor.PhysicalCount;i++){
                double t=AsteriaBlackHoleColor.PhysicalTemperatureAt(i);
                AsteriaBlackHoleColor.ReferenceChroma(t,out double er,out double eg,out double eb);
                AsteriaBlackHoleReference.SampleChromaPhysical(shipped,t,out double r,out double g,out double b);
                double brightest=Math.Max(er,Math.Max(eg,eb));
                worstNode=Math.Max(worstNode,Math.Max(Math.Abs(r-er),Math.Max(Math.Abs(g-eg),Math.Abs(b-eb)))/brightest);
            }
            Assert.That(temperatures.Count,Is.GreaterThan(3000));
            Assert.That(worstBrightest,Is.LessThan(0.01),"最も明るい成分に対する最大の誤差 T="+worstBrightestTemperature);
            Assert.That(worstRed,Is.LessThan(0.01),"R の相対誤差（R > 1e-15）");
            // 格子点の上は半精度の丸めだけ（値で相対 8 × 2⁻¹¹ = 0.39% 以下）
            Assert.That(worstNode,Is.LessThan(0.0041),"格子点の誤差");
            // 範囲の外は端の値に収める（HLSL の saturate）。下端 300 K の R は 5.3e-25、上端 40,000 K は ReferenceChroma と半精度の丸めの範囲で一致
            AsteriaBlackHoleReference.SampleChromaPhysical(shipped,100.0,out double lowR,out _,out _);
            AsteriaBlackHoleReference.SampleChromaPhysical(shipped,300.0,out double atMinimumR,out _,out _);
            Assert.That(lowR,Is.EqualTo(atMinimumR));
            Assert.That(atMinimumR,Is.EqualTo(5.28e-25).Within(0.05e-25));
            AsteriaBlackHoleReference.SampleChromaPhysical(shipped,1e6,out double highR,out _,out _);
            AsteriaBlackHoleReference.SampleChromaPhysical(shipped,40000.0,out double atMaximumR,out _,out _);
            Assert.That(highR,Is.EqualTo(atMaximumR));
            AsteriaBlackHoleColor.ReferenceChroma(40000.0,out double r40,out _,out _);
            Assert.That(atMaximumR,Is.EqualTo(r40).Within(0.0041*r40));
            // 色温度が 0 でも有限（HLSL は max(T, 1) で受ける）
            AsteriaBlackHoleReference.SampleChromaPhysical(shipped,0.0,out double zeroR,out _,out _);
            Assert.That(zeroR,Is.EqualTo(atMinimumR));
            // 低温は赤く（R > G > B）、高温は青い
            AsteriaBlackHoleReference.SampleChromaPhysical(shipped,1500.0,out double lr,out double lg,out double lb);
            Assert.That(lr,Is.GreaterThan(lg));
            Assert.That(lg,Is.GreaterThan(lb));
            AsteriaBlackHoleReference.SampleChromaPhysical(shipped,15000.0,out double hr,out _,out double hb);
            Assert.That(hr,Is.LessThan(hb));
        }

        // 標準の CIE 1931 2° 等色関数（360〜830 nm、1 nm 刻み、colour 0.4.7）で黒体の可視光を積分し、5,013 K の R 成分で割った線形 sRGB（負は 0）。(T, R, G, B)。
        // 物理の色の表の独立な基準（表の作り方の Simpson 則・半精度・補間をすべて通した後の値と比べる）。
        private static readonly double[][] s_StandardCieChroma={
            new[]{300.0,5.28203292e-25,0.0,0.0},
            new[]{400.0,2.08966378e-18,0.0,0.0},
            new[]{500.0,2.88601696e-14,0.0,0.0},
            new[]{600.0,1.85665063e-11,0.0,0.0},
            new[]{680.0,8.40196117e-10,0.0,0.0},
            new[]{800.0,5.98204703e-08,0.0,0.0},
            new[]{917.0,1.25844009e-06,0.0,0.0},
            new[]{1000.0,6.92423494e-06,6.03385773e-08,0.0},
            new[]{1207.0,0.000162882877,9.67249829e-06,0.0},
            new[]{1500.0,0.00279608917,0.000372151464,0.0},
            new[]{1631.0,0.00685291891,0.00113778788,0.0},
            new[]{2146.0,0.0674972328,0.0196766088,0.00150655787},
            new[]{2900.0,0.325909541,0.148889228,0.0438847562},
            new[]{5013.0,1.0,0.793291464,0.631644441},
            new[]{5156.0,1.01359861,0.821279115,0.676776478},
            new[]{8000.0,0.861188904,0.901885113,1.12520218},
            new[]{15000.0,0.310141821,0.392118231,0.673790638},
            new[]{40000.0,0.0281509567,0.0394787496,0.0821815845},
        };

        [Test]
        public void PhysicalChromaTableMatchesTheStandardCie1931(){
            // 出荷する物理の色の表（半精度・補間を含む）と、表の作り方（ReferenceChroma）が、標準の CIE 1931 の 1 nm 刻みの積分に、最も明るい成分に対して 1% 以内で合う。
            // 表の基準 ReferenceChroma が同じ等色関数の実装なので、自分自身との一致ではない独立な値（Python の colour）で確かめる
            float[] shipped=new float[s_Tables.ChromaPhysical.Length];
            for(int i=0;i<shipped.Length;i++){
                shipped[i]=AsteriaBlackHoleColor.HalfBitsToFloat(AsteriaBlackHoleColor.FloatToHalfBits(s_Tables.ChromaPhysical[i]));
            }
            foreach(double[] row in s_StandardCieChroma){
                double brightest=Math.Max(row[1],Math.Max(row[2],row[3]));
                AsteriaBlackHoleReference.SampleChromaPhysical(shipped,row[0],out double r,out double g,out double b);
                string label="T="+row[0];
                Assert.That(Math.Abs(r-row[1])/brightest,Is.LessThan(0.01),label+" 表 R");
                Assert.That(Math.Abs(g-row[2])/brightest,Is.LessThan(0.01),label+" 表 G");
                Assert.That(Math.Abs(b-row[3])/brightest,Is.LessThan(0.01),label+" 表 B");
                AsteriaBlackHoleColor.ReferenceChroma(row[0],out double er,out double eg,out double eb);
                Assert.That(Math.Abs(er-row[1])/brightest,Is.LessThan(0.005),label+" 積分 R（Simpson 則 5 nm。300 K で最大 0.4%）");
                Assert.That(Math.Abs(eg-row[2])/brightest,Is.LessThan(0.005),label+" 積分 G");
                Assert.That(Math.Abs(eb-row[3])/brightest,Is.LessThan(0.005),label+" 積分 B");
            }
            // 5,013 K（主星 K2V）の色は、主星の色 (1.0, 0.80, 0.65) に近い
            AsteriaBlackHoleColor.ReferenceChroma(AsteriaBlackHoleColor.ReferenceTemperature,out double rr,out double rg,out double rb);
            Assert.That(rr,Is.EqualTo(1.0).Within(1e-12));
            Assert.That(rg,Is.EqualTo(0.793).Within(0.002));
            Assert.That(rb,Is.EqualTo(0.632).Within(0.003));
        }

        [Test]
        public void LegacyColorApproximationUnderestimatesTheLowTemperatureRed(){
            // 演出の色の表の等色関数（Wyman の解析近似）は、1,000 K 未満の R を標準の CIE 1931 より小さく見積もる。物理の色には標準の表を使う理由
            // （R の近似/標準: 1,000 K で 0.95、680 K で 0.86、500 K で 0.67。1,500 K 以上は 0.98 以上）
            foreach(double[] expected in new[]{new[]{1000.0,0.95},new[]{680.0,0.86},new[]{500.0,0.67}}){
                AsteriaBlackHoleColor.ReferenceChromaLegacy(expected[0],out double legacyR,out _,out _);
                AsteriaBlackHoleColor.ReferenceChroma(expected[0],out double standardR,out _,out _);
                Assert.That(legacyR/standardR,Is.EqualTo(expected[1]).Within(0.01),"T="+expected[0]);
            }
            AsteriaBlackHoleColor.ReferenceChromaLegacy(1500.0,out double legacy1500,out _,out _);
            AsteriaBlackHoleColor.ReferenceChroma(1500.0,out double standard1500,out _,out _);
            Assert.That(legacy1500/standard1500,Is.GreaterThan(0.97));
        }

        [Test]
        public void PhysicalChromaTableCoversWhatTheLegacyTableCannot(){
            // 演出の色の表（1,000 K 以上。値を線形補間し、半精度）は、1,000〜1,300 K で補間だけで R が最大 3.4%、G が最大 6.3% ずれ（同じ近似の積分 ReferenceChromaLegacy との差。0.25 K 刻みで測る）、
            // 1,000 K 未満は持たない。物理の色の表を足した理由（物理の円盤は数百〜千数百 K の範囲が主）。
            double worstLegacyRed=0.0,worstLegacyGreen=0.0;
            for(double t=1000.0;t<1300.0;t+=0.25){
                AsteriaBlackHoleReference.SampleChroma(s_Tables.Chroma,t,out double legacyR,out double legacyG,out _);
                AsteriaBlackHoleColor.ReferenceChromaLegacy(t,out double exactR,out double exactG,out _);
                worstLegacyRed=Math.Max(worstLegacyRed,Math.Abs(legacyR/exactR-1.0));
                if(exactG>0.0){worstLegacyGreen=Math.Max(worstLegacyGreen,Math.Abs(legacyG/exactG-1.0));}
            }
            Assert.That(worstLegacyRed,Is.InRange(0.030,0.040),"演出の表の 1,000〜1,300 K の誤差（R。補間だけ）");
            Assert.That(worstLegacyGreen,Is.InRange(0.055,0.070),"演出の表の 1,000〜1,300 K の誤差（G。補間だけ）");
            // 700 K（静穏と減給餌の間、f = 1.5e-8 の T_peak のあたり）は演出の表の範囲の外で、1,000 K の値（6.6e-6）に収められる。実際の R は 1.9e-9（桁で 3,000 倍以上小さい）
            AsteriaBlackHoleReference.SampleChroma(s_Tables.Chroma,700.0,out double clampedR,out _,out _);
            AsteriaBlackHoleColor.ReferenceChroma(700.0,out double actualR,out _,out _);
            Assert.That(clampedR/actualR,Is.GreaterThan(3000.0));
            AsteriaBlackHoleReference.SampleChromaPhysical(s_Tables.ChromaPhysical,700.0,out double physicalR,out _,out _);
            Assert.That(RelativeDifference(physicalR,actualR),Is.LessThan(0.01));
        }

        [Test]
        public void HalfPrecisionConversionIsExact(){
            // 物理の色の表の格納（FloatToHalfBits）は、最近接偶数丸め・非正規数・範囲外を IEEE 754 binary16 どおりに扱う
            Assert.That(AsteriaBlackHoleColor.FloatToHalfBits(1f),Is.EqualTo((ushort)0x3C00));
            Assert.That(AsteriaBlackHoleColor.FloatToHalfBits(-2f),Is.EqualTo((ushort)0xC000));
            Assert.That(AsteriaBlackHoleColor.FloatToHalfBits(65504f),Is.EqualTo((ushort)0x7BFF),"最大の有限値");
            Assert.That(AsteriaBlackHoleColor.FloatToHalfBits(65520f),Is.EqualTo((ushort)0x7C00),"65520 以上は ∞");
            Assert.That(AsteriaBlackHoleColor.FloatToHalfBits(6.103515625e-05f),Is.EqualTo((ushort)0x0400),"最小の通常の数 2⁻¹⁴");
            Assert.That(AsteriaBlackHoleColor.FloatToHalfBits(5.9604645e-08f),Is.EqualTo((ushort)0x0001),"最小の非正規数 2⁻²⁴");
            Assert.That(AsteriaBlackHoleColor.FloatToHalfBits(2.9802322e-08f),Is.EqualTo((ushort)0x0000),"2⁻²⁵ はちょうど中間（偶数の 0 へ）");
            Assert.That(AsteriaBlackHoleColor.FloatToHalfBits(1.00048828125f),Is.EqualTo((ushort)0x3C00),"1 + 2⁻¹¹ はちょうど中間（偶数の 1 へ）");
            Assert.That(AsteriaBlackHoleColor.FloatToHalfBits(1.00146484375f),Is.EqualTo((ushort)0x3C02),"1 + 3·2⁻¹¹ はちょうど中間（偶数の 1 + 2⁻⁹ へ）");
            Assert.That(AsteriaBlackHoleColor.FloatToHalfBits(1.0005f),Is.EqualTo((ushort)0x3C01));
            Assert.That(AsteriaBlackHoleColor.FloatToHalfBits(0f),Is.EqualTo((ushort)0x0000));
            Assert.That(AsteriaBlackHoleColor.FloatToHalfBits(float.PositiveInfinity),Is.EqualTo((ushort)0x7C00));
            // 全 65,536 のビット列が往復で変わらない（NaN を除く）
            for(int i=0;i<65536;i++){
                if((i&0x7C00)==0x7C00&&(i&0x3FF)!=0){continue;}
                float value=AsteriaBlackHoleColor.HalfBitsToFloat((ushort)i);
                Assert.That(AsteriaBlackHoleColor.FloatToHalfBits(value),Is.EqualTo((ushort)i),"bits=0x"+i.ToString("X4"));
            }
        }

        // ── 空の中の位置・シェーダーとの一致・設定 ──

        [Test]
        public void SkyDirectionFollowsTheLocalHorizonConvention(){
            var world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            AsteriaNode hero=world.Node("landmarks","heroTower");
            double lat=hero.Number("latitudeDeg"),lon=hero.Number("longitudeDeg");
            AsteriaShading.DirectionFor(lat,lon,20.0,95.0,out double x,out double y,out double z);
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
            // 名所の塔は赤道の近く（緯度 0.259°）。ブラックホールの向き（黄道の上、デモの日の 19:30 に方位 約 96°・高度 約 20°）は AsteriaSkyClockTests が確かめる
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
            string text=File.ReadAllText("Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaBlackHole.hlsl");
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
            Assert.That(text.Contains("_AsteriaBlackHoleChromaPhysical"),Is.True);
            Assert.That(text.Contains("TEXTURE2D(_AsteriaBhChromaPhysical)"),Is.True);
            // フレアのホットスポット（半径 Rs、初期の方位 rad、ln r の幅、方位の幅 rad）・強さの係数・放射の上限
            Assert.That(Constant("AsteriaBhFlareGain"),Is.EqualTo(AsteriaBlackHoleReference.FlareGain));
            Assert.That(Constant("AsteriaBhOutputLimit"),Is.EqualTo(AsteriaBlackHoleReference.OutputLimit));
            // 可視の帯（偽色）の定数
            Assert.That(Constant("AsteriaBhBandTemperatureGain"),Is.EqualTo(AsteriaBlackHoleColor.BandTemperatureGain));
            Assert.That(Constant("AsteriaBhBandReference"),Is.EqualTo(AsteriaBlackHoleColor.BandReference));
            Assert.That(Constant("AsteriaBhBandLuminance"),Is.EqualTo(AsteriaBlackHoleColor.BandLuminance));
            Assert.That(Constant("AsteriaBhBandExponent"),Is.EqualTo(AsteriaBlackHoleColor.BandExponent));
            Assert.That(Constant("AsteriaBhBandCorona"),Is.EqualTo(AsteriaBlackHoleColor.BandCorona));
            Match bandRange=Regex.Match(text,@"AsteriaBhBandTemperatureRange\s*=\s*float2\(([-0-9.eE+]+),\s*([-0-9.eE+]+)\)");
            Assert.That(bandRange.Success,Is.True,"AsteriaBhBandTemperatureRange");
            Assert.That(double.Parse(bandRange.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture),Is.EqualTo(AsteriaBlackHoleColor.BandTemperatureMin));
            Assert.That(double.Parse(bandRange.Groups[2].Value,System.Globalization.CultureInfo.InvariantCulture),Is.EqualTo(AsteriaBlackHoleColor.BandTemperatureMax));
            Match weights=Regex.Match(text,@"AsteriaBhLuminanceWeights\s*=\s*float3\(([-0-9.eE+]+),\s*([-0-9.eE+]+),\s*([-0-9.eE+]+)\)");
            Assert.That(weights.Success,Is.True,"AsteriaBhLuminanceWeights");
            for(int c=0;c<3;c++){
                Assert.That(double.Parse(weights.Groups[1+c].Value,System.Globalization.CultureInfo.InvariantCulture),Is.EqualTo(AsteriaBlackHoleColor.BandLuminanceWeights[c]));
            }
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
            Assert.That(settings.EddingtonFraction,Is.EqualTo(4.5e-7f));
            Assert.That(settings.ReverseRotation,Is.False);
            // 色は物理（既定）。最高温度は f と仰角から決まる T_peak（f = 4.5e-7、仰角 6° で約 1,640 K）。PeakTemperature（8,000 K）は演出の色（PhysicalColor = false）だけが使う
            Assert.That(AsteriaBlackHoleSettings.DefaultPhysicalColor,Is.True);
            Assert.That(settings.PhysicalColor,Is.True);
            // 可視の帯（偽色）は既定で有効（物理の色のときだけ効く）
            Assert.That(AsteriaBlackHoleSettings.DefaultVisibleBand,Is.True);
            Assert.That(settings.VisibleBand,Is.True);
            Assert.That(settings.EffectiveVisibleBand,Is.True);
            settings.PhysicalColor=false;
            Assert.That(settings.EffectiveVisibleBand,Is.False,"演出の色では可視の帯は効かない");
            settings.PhysicalColor=true;
            settings.VisibleBand=false;
            Assert.That(settings.EffectiveVisibleBand,Is.False);
            settings.VisibleBand=true;
            Assert.That(settings.PeakTemperature,Is.EqualTo(8000f));
            Assert.That(settings.EffectivePeakTemperature,Is.EqualTo(1640.2f).Within(0.5f));
            settings.PhysicalColor=false;
            Assert.That(settings.EffectivePeakTemperature,Is.EqualTo(8000f));
            settings.PhysicalColor=true;
            // 仰角は ±10° に収める。f は 1e-12〜1e-3
            settings.ElevationDegrees=40f;
            Assert.That(settings.ElevationDegrees,Is.EqualTo(10f));
            settings.ElevationDegrees=-40f;
            Assert.That(settings.ElevationDegrees,Is.EqualTo(-10f));
            settings.SetState(AsteriaBlackHoleState.Flare);
            Assert.That(settings.EddingtonFraction,Is.EqualTo(1e-5f).Within(1e-12f));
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
                Assert.That(v2.z,Is.EqualTo((float)AsteriaBlackHolePhysics.PixelScale(4.5e-7,6.0)).Within(1e-2f));
                // 既定は物理の色の可視の帯（偽色）: 最高温度は f と仰角から決まる T_peak、色の種類の印（hole3.w）は 2（物理の色だけなら 1）
                Assert.That(v2.w,Is.EqualTo((float)AsteriaBlackHolePhysics.PeakTemperature(settings.EddingtonFraction,6.0)).Within(1e-3f));
                Assert.That(Shader.GetGlobalVector("_AsteriaBlackHole1").w,Is.EqualTo(1f));
                Vector4 v3=Shader.GetGlobalVector("_AsteriaBlackHole3");
                Assert.That(v3.y,Is.EqualTo(12.5f));
                Assert.That(v3.z,Is.EqualTo(1f));
                Assert.That(v3.w,Is.EqualTo(2f));
                Assert.That(Shader.GetGlobalTexture("_AsteriaBhLens"),Is.Not.Null);
                Assert.That(Shader.GetGlobalTexture("_AsteriaBhChromaPhysical"),Is.Not.Null);
                Vector4 chromaPhysical=Shader.GetGlobalVector("_AsteriaBlackHoleChromaPhysical");
                Assert.That(chromaPhysical.z,Is.EqualTo((float)AsteriaBlackHoleColor.PhysicalCount));
                Assert.That(chromaPhysical.x,Is.EqualTo((float)Math.Log(AsteriaBlackHoleColor.PhysicalTemperatureMin)).Within(1e-6f));
                // 可視の帯を外すと物理の色の印 1
                settings.VisibleBand=false;
                sky.Apply(settings,new Vector3(0,0,1),new Vector3(0,1,0),12.5f);
                Assert.That(Shader.GetGlobalVector("_AsteriaBlackHole3").w,Is.EqualTo(1f));
                settings.VisibleBand=true;
                // 演出の色（PhysicalColor = false）は従来どおり最高温度 8,000 K・印 0（可視の帯は効かない）
                settings.PhysicalColor=false;
                sky.Apply(settings,new Vector3(0,0,1),new Vector3(0,1,0),12.5f);
                Assert.That(Shader.GetGlobalVector("_AsteriaBlackHole2").w,Is.EqualTo(8000f));
                Assert.That(Shader.GetGlobalVector("_AsteriaBlackHole3").w,Is.EqualTo(0f));
                settings.PhysicalColor=true;
                settings.Enabled=false;
                sky.Apply(settings,new Vector3(0,0,1),new Vector3(0,1,0),0f);
                Assert.That(Shader.GetGlobalVector("_AsteriaBlackHole0").w,Is.EqualTo(0f));
            }finally{
                sky.Release();
            }
        }
    }
}
