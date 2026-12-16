using System;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// 交点方式(面と視線の交点)へ渡す「描画の中心を物体座標で表した値」が、Logical で求めた値と一致することを確かめます
    /// (<see cref="Omni.Rendering.Radial.FacePlaneEyeObject"/>)。
    /// 設計: DevelopmentDocs/refactoring-designs/20261113-2000-face-plane-mesh-space-precision.md(段階 A)。
    /// </summary>
    public sealed class FacePlaneEyeObjectTests{
        [Test]
        public void AbsoluteOriginAndRelativeDistance_KeepIndependentFaceCoordinates(){
            var basis = Basis(1, 1, 1, 0);
            var one = Omni.Logical.Scalar.One;
            var zero = Omni.Logical.Scalar.Zero;
            // 最大値の 1 m 手前でも、相対差を float に変換する前に取り出せること。
            Assert.That(Omni.Logical.Scalar.TrySubtract(Omni.Logical.Scalar.MaxValue, one, out var limit), Is.True);
            var distances = new[] {
                S(0.001), S(0.01), S(1), S(10), S(100), S(1000), S(1e5), S(1e6),
                S(6371000), S(384400000), S(149597870700), S(1e13), S(9.4607304725808e15),
                S(9.4607304725808e20), limit
            };
            foreach (var distance in distances){
                Assert.That(Omni.Logical.Scalar.TryAdd(distance, one, out var translated), Is.True);
                Assert.That(Omni.Logical.Scalar.TrySubtract(translated, distance, out var delta), Is.True);
                Assert.That(delta, Is.EqualTo(one));
                foreach (var relative in new[] { delta, distance }){
                    var offset = new Omni.Logical.Vector3(zero, zero, relative);
                    Assert.That(Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(
                        basis, offset, out Vector4 high, out Vector4 low), Is.True);
                    Assert.That(high.w, Is.EqualTo(1f));
                    Assert.That(relative.TryToDouble(out double expected), Is.True);
                    double actual = -((double)high.z + low.z);
                    Assert.That(Math.Abs(actual - expected) / expected, Is.LessThan(1e-12), expected.ToString("R"));
                }
            }
            Assert.That(Omni.Logical.Scalar.TryAdd(Omni.Logical.Scalar.MaxValue, one, out _), Is.False);
        }

        private static Omni.Logical.Scalar S(double value){
            Assert.That(Omni.Logical.Scalar.TryFromDouble(value,out var result),Is.True,value.ToString("R"));
            return result;
        }

        /// <summary>基底 = 回転(z 軸まわり angle 度)× 倍率(width, length, depth)。行優先(matrix * vector)。</summary>
        private static Omni.Logical.Matrix3x3 Basis(double width,double length,double depth,double angle){
            double c=Math.Cos(angle*Math.PI/180.0),s=Math.Sin(angle*Math.PI/180.0);
            return new Omni.Logical.Matrix3x3(
                S(c*width),S(-s*length),S(0.0),
                S(s*width),S(c*length),S(0.0),
                S(0.0),S(0.0),S(depth));
        }

        /// <summary>
        /// 長さ 10³〜10²⁷ m の柱(小さな Mesh × 大きな倍率)の側面の 1〜16 m 横に描画の中心がある場合、
        /// 上位 + 下位が、物体座標の正しい値と一致する。
        /// 軸に沿った柱は 10⁻¹² 以内。30° 傾けた柱は、Logical の逆行列の刻み(2⁻⁹⁶)× 長さの数倍以内
        /// (10¹⁸ m で 10⁻¹¹、10²⁷ m で約 10⁻² の物体座標。側面の近くでの奥行きの誤差の上限になる)。
        /// </summary>
        [Test, Category("Unit")]
        public void TryEncode_柱の側面の近くで物体座標を高い精度で返す(
            [Values(1.0e3,1.0e9,1.0e18,1.0e27)] double length,
            [Values(1.0,16.0)] double sideMeters,
            [Values(0.0,30.0)] double angle){
            const double width=2.0,depth=3.0;
            // 物体座標で見た描画の中心(側面 x = +0.5 の sideMeters 外、長さ方向 0.3、奥行き 0.1)。
            var expected=new double[]{0.5+sideMeters/width,0.3,0.1};
            Omni.Logical.Matrix3x3 basis=Basis(width,length,depth,angle);
            var centerObject=new Omni.Logical.Vector3(S(expected[0]),S(expected[1]),S(expected[2]));
            Assert.That(Omni.Logical.Matrix3x3.TryMultiplyVector(basis,centerObject,out var centerMinusObject),Is.True);
            Assert.That(Omni.Logical.Vector3.TryNegate(centerMinusObject,out var objectMinusCenter),Is.True);

            Assert.That(Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(
                basis,objectMinusCenter,out Vector4 high,out Vector4 low),Is.True);

            Assert.That(high.w,Is.EqualTo(1f));
            double tolerance=angle==0.0?1.0e-12:1.0e-12+length*Math.Pow(2.0,-92);
            for(int axis=0;axis<3;axis++){
                double actual=(double)high[axis]+low[axis];
                Assert.That(Math.Abs(actual-expected[axis]),Is.LessThanOrEqualTo(tolerance),
                    $"axis={axis} actual={actual:R} expected={expected[axis]:R}");
            }
        }

        /// <summary>
        /// 基底の準備(逆行列)を使い回しても、中心ごとに作り直した値とビット単位で同じ。
        /// BRG はカメラが動くたびに全部の物の値を作るので、基底が変わらない間は準備を使い回す(2026-11-21)。
        /// </summary>
        [Test, Category("Unit")]
        public void TryEncode_準備した基底を使い回しても同じ値を返す(
            [Values(1.0e3,1.0e18)] double length,[Values(0.0,30.0)] double angle){
            Omni.Logical.Matrix3x3 basis=Basis(2.0,length,3.0,angle);
            var prepared=Omni.Rendering.Radial.FacePlaneEyeObject.Prepare(basis);
            Assert.That(prepared.Valid,Is.True);
            Assert.That(prepared.Matches(basis),Is.True);
            foreach(double side in new[]{1.0,4.0,16.0,250.0}){
                var objectMinusCenter=new Omni.Logical.Vector3(S(-side),S(0.7*side),S(-0.2));
                Assert.That(Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(basis,objectMinusCenter,out Vector4 freshHigh,out Vector4 freshLow),Is.True);
                Assert.That(Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(in prepared,in objectMinusCenter,out Vector4 reusedHigh,out Vector4 reusedLow),Is.True);
                Assert.That(reusedHigh,Is.EqualTo(freshHigh),$"side={side}");
                Assert.That(reusedLow,Is.EqualTo(freshLow),$"side={side}");
            }
            Assert.That(prepared.Matches(Basis(2.0,length*2.0,3.0,angle)),Is.False,"基底が違えば作り直す");
            Assert.That(default(Omni.Rendering.Radial.FacePlaneEyeObject.PreparedBasis).Matches(basis),Is.False,"まだ準備していない");
        }

        /// <summary>倍率 0 の軸がある(退化した)基底は作れず、両方 0(GPU は最も近い頂点から測る交点方式へ戻る)。</summary>
        [Test, Category("Unit")]
        public void TryEncode_退化した基底は使えない印を返す(){
            Omni.Logical.Matrix3x3 basis=Basis(0.0,1.0e9,1.0,0.0);
            var objectMinusCenter=new Omni.Logical.Vector3(S(1.0),S(2.0),S(3.0));

            Assert.That(Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(
                basis,objectMinusCenter,out Vector4 high,out Vector4 low),Is.False);
            Assert.That(high,Is.EqualTo(Vector4.zero));
            Assert.That(low,Is.EqualTo(Vector4.zero));
            // 準備も「使えない」を覚え、使い回しても同じく両方 0
            var prepared=Omni.Rendering.Radial.FacePlaneEyeObject.Prepare(basis);
            Assert.That(prepared.Valid,Is.False);
            Assert.That(prepared.Matches(basis),Is.True);
            Assert.That(Omni.Rendering.Radial.FacePlaneEyeObject.TryEncode(
                in prepared,in objectMinusCenter,out high,out low),Is.False);
            Assert.That(high,Is.EqualTo(Vector4.zero));
            Assert.That(low,Is.EqualTo(Vector4.zero));
        }
    }
}
