using System;
using NUnit.Framework;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem.Tests{
    /// <summary>SMB1 で再現した高eの失敗と、楕円の境界・符号・周回・残差を検査する純CPU契約。</summary>
    public sealed class SolarKeplerHighEccentricityTests{
        [Test] public void PreviouslyDivergentMinorOrbitsConverge(){
            foreach(var sample in new[]{(m:.014658387487248348,e:.998163056157826),(m:.03447760909811404,e:.9960159597736192),(m:6.263186027588381,e:.998163056157826),(m:6.213748526456413,e:.9938089912049228)}){
                double anomaly=KeplerSolver.SolveEccentricAnomaly(sample.m,sample.e);
                Assert.That(Math.Abs(anomaly-sample.e*Math.Sin(anomaly)-sample.m),Is.LessThan(2e-14));
            }
        }
        [Test] public void LowAndHighEccentricitiesHaveFiniteRootsAndSmallResiduals(){
            foreach(double e in new[]{0,.01,.25,.8,.99,.998163056157826,.999999,1-1.1102230246251565e-16}){
                for(int i=-500;i<=500;i++){
                    double m=i*Math.PI/100+.000001;
                    double root=KeplerSolver.SolveEccentricAnomaly(m,e);
                    Assert.That(double.IsNaN(root)||double.IsInfinity(root),Is.False);
                    Assert.That(Math.Abs(root-e*Math.Sin(root)-m),Is.LessThan(6e-14),"e="+e+" M="+m);
                }
            }
        }
        [Test] public void NearParabolicNearZeroAndNegativeMeansRemainSymmetric(){
            foreach(double e in new[]{.999,1-1.1102230246251565e-16}){
                foreach(double m in new[]{1e-12,1e-9,1e-4,.1,Math.PI-1e-12,Math.PI}){
                    double positive=KeplerSolver.SolveEccentricAnomaly(m,e),negative=KeplerSolver.SolveEccentricAnomaly(-m,e);
                    Assert.That(positive,Is.GreaterThan(0));Assert.That(negative,Is.EqualTo(-positive));
                    Assert.That(Math.Abs(positive-e*Math.Sin(positive)-m),Is.LessThan(2e-14));
                }
            }
        }
        [Test] public void CircularZeroAndWrappedMeansPreserveTheirTurn(){
            foreach(double m in new[]{-1000*2*Math.PI-.01,-2*Math.PI,-Math.PI,-0d,0d,Math.PI,2*Math.PI,1000*2*Math.PI+.01}){
                Assert.That(KeplerSolver.SolveEccentricAnomaly(m,0),Is.EqualTo(m));
                double root=KeplerSolver.SolveEccentricAnomaly(m,.999);
                Assert.That(Math.Abs(root-.999*Math.Sin(root)-m),Is.LessThan(4e-12));
                Assert.That(Math.Abs(root-m),Is.LessThanOrEqualTo(1));
            }
            Assert.That(KeplerSolver.SolveEccentricAnomaly(0,.999999),Is.Zero);
        }
        [Test] public void NonEllipticAndNonFiniteInputsRemainRejected(){
            foreach(double e in new[]{-1,-double.Epsilon,1,1.1,double.NaN,double.PositiveInfinity,double.NegativeInfinity}){
                Assert.Throws<ArgumentOutOfRangeException>(()=>KeplerSolver.SolveEccentricAnomaly(.1,e));
            }
            foreach(double m in new[]{double.NaN,double.PositiveInfinity,double.NegativeInfinity}){
                Assert.Throws<ArgumentOutOfRangeException>(()=>KeplerSolver.SolveEccentricAnomaly(m,.9));
            }
        }
        [Test] public void KeplerPositionMatchesFocusDistanceAndInclinedOrbitPlane(){
            foreach(double e in new[]{.1,.9,.9999999999999999}){
                foreach(double m in new[]{-.02,1e-9,.014658387487248348,2d,Math.PI}){
                    double anomaly=KeplerSolver.SolveEccentricAnomaly(m,e),a=1e12;
                    Double3 position=KeplerSolver.Position(a,e,.7,-.4,.2,m);
                    Assert.That(position.IsFinite,Is.True);
                    Assert.That(position.Length,Is.EqualTo(a*(1-e*Math.Cos(anomaly))).Within(a*2e-14));
                    Double3 normal=new Double3(Math.Sin(-.4)*Math.Sin(.7),-Math.Cos(-.4)*Math.Sin(.7),Math.Cos(.7));
                    Assert.That(Math.Abs(Double3.Dot(position,normal)),Is.LessThan(a*2e-15));
                }
            }
        }
    }
}
