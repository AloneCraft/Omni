using NUnit.Framework;
using Omni.Editor.SceneViewNavigation;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniSurfaceRaycastMath"/>の純関数群のテストです。
    /// </summary>
    /// <remarks>
    /// 画面中央Rayの交差判定は、結果がそのままNavigation Scaleになります。距離を1桁でも
    /// 取り違えると移動速度が桁で狂うため、通常の当たりだけでなく「当たらないこと」
    /// （裏側・範囲外・平行）と、Omniが実際に扱う極端なスケールでも破綻しないことを
    /// 検証します。
    /// </remarks>
    [TestFixture]
    public class OmniSurfaceRaycastMathTests
    {
        private const double Tolerance=1e-9;

        [Test]
        public void TryIntersectTriangle()
        {
            double3 origin=double3.zero;
            double3 forward=new double3(0.0,0.0,1.0);

            {
                //正面の三角形に当たり、距離と法線が得られる
                double3 a=new double3(-1.0,-1.0,5.0);
                double3 b=new double3(1.0,-1.0,5.0);
                double3 c=new double3(0.0,1.0,5.0);

                bool ok=OmniSurfaceRaycastMath.TryIntersectTriangle(
                    origin,forward,a,b,c,out double distance,out double3 normal);

                Assert.That(ok,Is.True);
                Assert.That(distance,Is.EqualTo(5.0).Within(Tolerance));
                //法線はレイに向かい合う側（-Z）へ揃う
                Assert.That(normal.z,Is.EqualTo(-1.0).Within(Tolerance));
            }

            {
                //巻き順を逆にしても法線はレイ側を向く（裏面も当てる契約）
                double3 a=new double3(-1.0,-1.0,5.0);
                double3 b=new double3(0.0,1.0,5.0);
                double3 c=new double3(1.0,-1.0,5.0);

                bool ok=OmniSurfaceRaycastMath.TryIntersectTriangle(
                    origin,forward,a,b,c,out double distance,out double3 normal);

                Assert.That(ok,Is.True);
                Assert.That(distance,Is.EqualTo(5.0).Within(Tolerance));
                Assert.That(normal.z,Is.EqualTo(-1.0).Within(Tolerance));
            }

            {
                //背後の三角形には当たらない
                double3 a=new double3(-1.0,-1.0,-5.0);
                double3 b=new double3(1.0,-1.0,-5.0);
                double3 c=new double3(0.0,1.0,-5.0);

                bool ok=OmniSurfaceRaycastMath.TryIntersectTriangle(
                    origin,forward,a,b,c,out double _,out double3 _);

                Assert.That(ok,Is.False);
            }

            {
                //三角形の外側を通るレイは当たらない
                double3 a=new double3(10.0,10.0,5.0);
                double3 b=new double3(12.0,10.0,5.0);
                double3 c=new double3(11.0,12.0,5.0);

                bool ok=OmniSurfaceRaycastMath.TryIntersectTriangle(
                    origin,forward,a,b,c,out double _,out double3 _);

                Assert.That(ok,Is.False);
            }

            {
                //レイと平行な三角形には当たらない
                double3 a=new double3(1.0,-1.0,1.0);
                double3 b=new double3(1.0,1.0,1.0);
                double3 c=new double3(1.0,0.0,9.0);

                bool ok=OmniSurfaceRaycastMath.TryIntersectTriangle(
                    origin,forward,a,b,c,out double _,out double3 _);

                Assert.That(ok,Is.False);
            }

            {
                //退化した三角形（面積0）は当たらない
                double3 a=new double3(0.0,0.0,5.0);

                bool ok=OmniSurfaceRaycastMath.TryIntersectTriangle(
                    origin,forward,a,a,a,out double _,out double3 _);

                Assert.That(ok,Is.False);
            }

            {
                //1e20m級でも距離が桁落ちしない（floatなら潰れる領域）
                double far=1.0e20;
                double3 a=new double3(-far,-far,far);
                double3 b=new double3(far,-far,far);
                double3 c=new double3(0.0,far,far);

                bool ok=OmniSurfaceRaycastMath.TryIntersectTriangle(
                    origin,forward,a,b,c,out double distance,out double3 _);

                Assert.That(ok,Is.True);
                Assert.That(distance,Is.EqualTo(far).Within(far*1e-12));
            }

            {
                //1e-30m級の極小三角形でも当たる
                double tiny=1.0e-30;
                double3 a=new double3(-tiny,-tiny,tiny);
                double3 b=new double3(tiny,-tiny,tiny);
                double3 c=new double3(0.0,tiny,tiny);

                bool ok=OmniSurfaceRaycastMath.TryIntersectTriangle(
                    origin,forward,a,b,c,out double distance,out double3 _);

                Assert.That(ok,Is.True);
                Assert.That(distance,Is.EqualTo(tiny).Within(tiny*1e-9));
            }

            {
                //非有限な入力は静かに失敗する
                double3 a=new double3(double.NaN,-1.0,5.0);
                double3 b=new double3(1.0,-1.0,5.0);
                double3 c=new double3(0.0,1.0,5.0);

                bool ok=OmniSurfaceRaycastMath.TryIntersectTriangle(
                    origin,forward,a,b,c,out double _,out double3 _);

                Assert.That(ok,Is.False);
            }
        }

        [Test]
        public void TryIntersectBounds()
        {
            double3 origin=double3.zero;
            double3 forward=new double3(0.0,0.0,1.0);

            {
                //正面のボックスへの進入距離が得られる
                bool ok=OmniSurfaceRaycastMath.TryIntersectBounds(
                    origin,forward,
                    new double3(-1.0,-1.0,4.0),new double3(1.0,1.0,6.0),
                    out double entry);

                Assert.That(ok,Is.True);
                Assert.That(entry,Is.EqualTo(4.0).Within(Tolerance));
            }

            {
                //始点がボックスの内側なら進入距離は0（巨大球へ潜り込んだ状態を棄却しない）
                bool ok=OmniSurfaceRaycastMath.TryIntersectBounds(
                    origin,forward,
                    new double3(-1.0,-1.0,-1.0),new double3(1.0,1.0,1.0),
                    out double entry);

                Assert.That(ok,Is.True);
                Assert.That(entry,Is.EqualTo(0.0).Within(Tolerance));
            }

            {
                //背後のボックスには当たらない
                bool ok=OmniSurfaceRaycastMath.TryIntersectBounds(
                    origin,forward,
                    new double3(-1.0,-1.0,-6.0),new double3(1.0,1.0,-4.0),
                    out double _);

                Assert.That(ok,Is.False);
            }

            {
                //横に外れたボックスには当たらない
                bool ok=OmniSurfaceRaycastMath.TryIntersectBounds(
                    origin,forward,
                    new double3(10.0,-1.0,4.0),new double3(12.0,1.0,6.0),
                    out double _);

                Assert.That(ok,Is.False);
            }

            {
                //進行方向成分が0の軸でも、その軸の範囲内なら当たる
                double3 sideways=new double3(1.0,0.0,0.0);
                bool ok=OmniSurfaceRaycastMath.TryIntersectBounds(
                    origin,sideways,
                    new double3(4.0,-1.0,-1.0),new double3(6.0,1.0,1.0),
                    out double entry);

                Assert.That(ok,Is.True);
                Assert.That(entry,Is.EqualTo(4.0).Within(Tolerance));
            }

            {
                //進行方向成分が0の軸で範囲外なら当たらない
                double3 sideways=new double3(1.0,0.0,0.0);
                bool ok=OmniSurfaceRaycastMath.TryIntersectBounds(
                    origin,sideways,
                    new double3(4.0,10.0,-1.0),new double3(6.0,12.0,1.0),
                    out double _);

                Assert.That(ok,Is.False);
            }

            {
                //最小と最大が逆転した壊れたボックスは静かに失敗する
                bool ok=OmniSurfaceRaycastMath.TryIntersectBounds(
                    origin,forward,
                    new double3(1.0,1.0,6.0),new double3(-1.0,-1.0,4.0),
                    out double _);

                Assert.That(ok,Is.False);
            }
        }

        [Test]
        public void TryTransformLocalBounds()
        {
            {
                //恒等基底では中心の平行移動だけが効く
                var localBounds=new Bounds(Vector3.zero,new Vector3(2.0f,2.0f,2.0f));
                bool ok=OmniSurfaceRaycastMath.TryTransformLocalBounds(
                    double3x3.identity,new double3(10.0,0.0,0.0),localBounds,
                    out double3 minimum,out double3 maximum);

                Assert.That(ok,Is.True);
                Assert.That(minimum.x,Is.EqualTo(9.0).Within(Tolerance));
                Assert.That(maximum.x,Is.EqualTo(11.0).Within(Tolerance));
                Assert.That(minimum.y,Is.EqualTo(-1.0).Within(Tolerance));
                Assert.That(maximum.y,Is.EqualTo(1.0).Within(Tolerance));
            }

            {
                //一様スケールの基底が反映される
                var localBounds=new Bounds(Vector3.zero,new Vector3(2.0f,2.0f,2.0f));
                double3x3 basis=new double3x3(
                    new double3(1000.0,0.0,0.0),
                    new double3(0.0,1000.0,0.0),
                    new double3(0.0,0.0,1000.0));

                bool ok=OmniSurfaceRaycastMath.TryTransformLocalBounds(
                    basis,double3.zero,localBounds,
                    out double3 minimum,out double3 maximum);

                Assert.That(ok,Is.True);
                Assert.That(minimum.x,Is.EqualTo(-1000.0).Within(Tolerance));
                Assert.That(maximum.x,Is.EqualTo(1000.0).Within(Tolerance));
            }

            {
                //45度回転させても8隅を包む（軸平行に戻すので広がる）
                var localBounds=new Bounds(Vector3.zero,new Vector3(2.0f,2.0f,2.0f));
                double cos=System.Math.Cos(System.Math.PI/4.0);
                double sin=System.Math.Sin(System.Math.PI/4.0);
                double3x3 basis=new double3x3(
                    new double3(cos,sin,0.0),
                    new double3(-sin,cos,0.0),
                    new double3(0.0,0.0,1.0));

                bool ok=OmniSurfaceRaycastMath.TryTransformLocalBounds(
                    basis,double3.zero,localBounds,
                    out double3 minimum,out double3 maximum);

                Assert.That(ok,Is.True);
                double expected=System.Math.Sqrt(2.0);
                Assert.That(maximum.x,Is.EqualTo(expected).Within(1e-9));
                Assert.That(minimum.x,Is.EqualTo(-expected).Within(1e-9));
            }

            {
                //非有限な相対位置は静かに失敗する
                var localBounds=new Bounds(Vector3.zero,Vector3.one);
                bool ok=OmniSurfaceRaycastMath.TryTransformLocalBounds(
                    double3x3.identity,new double3(double.NaN,0.0,0.0),localBounds,
                    out double3 _,out double3 _);

                Assert.That(ok,Is.False);
            }
        }

        [Test]
        public void ToCameraRelative()
        {
            {
                //基底と相対中心が両方かかる
                double3x3 basis=new double3x3(
                    new double3(2.0,0.0,0.0),
                    new double3(0.0,2.0,0.0),
                    new double3(0.0,0.0,2.0));

                double3 result=OmniSurfaceRaycastMath.ToCameraRelative(
                    basis,new double3(100.0,0.0,0.0),new Vector3(1.0f,0.0f,0.0f));

                Assert.That(result.x,Is.EqualTo(102.0).Within(Tolerance));
            }
        }

        [Test]
        public void ToCameraRelativeDirection()
        {
            {
                //基底は掛かるが、平行移動に相当するものが無いので原点基準のまま
                double3x3 basis=new double3x3(
                    new double3(2.0,0.0,0.0),
                    new double3(0.0,2.0,0.0),
                    new double3(0.0,0.0,2.0));

                double3 result=OmniSurfaceRaycastMath.ToCameraRelativeDirection(
                    basis,new Vector3(1.0f,0.0f,0.0f));

                Assert.That(result.x,Is.EqualTo(2.0).Within(Tolerance));
                Assert.That(result.y,Is.EqualTo(0.0).Within(Tolerance));
                Assert.That(result.z,Is.EqualTo(0.0).Within(Tolerance));
            }
        }

        [Test]
        public void IsFrontFace()
        {
            double3 direction=new double3(0.0,0.0,1.0);

            {
                //法線がレイ方向と向かい合っている（外側から近づいている）なら前面
                double3 normal=new double3(0.0,0.0,-1.0);

                bool result=OmniSurfaceRaycastMath.IsFrontFace(direction,normal,normal,normal);

                Assert.That(result,Is.True);
            }

            {
                //法線がレイ方向と同じ側を向いている（内側から当たっている）なら背面
                double3 normal=new double3(0.0,0.0,1.0);

                bool result=OmniSurfaceRaycastMath.IsFrontFace(direction,normal,normal,normal);

                Assert.That(result,Is.False);
            }

            {
                //3頂点の法線がわずかに異なっていても合計方向で判定する（球面の1三角形を想定）
                double3 na=new double3(-0.1,0.0,-1.0);
                double3 nb=new double3(0.1,0.1,-1.0);
                double3 nc=new double3(0.0,-0.1,-1.0);

                bool result=OmniSurfaceRaycastMath.IsFrontFace(direction,na,nb,nc);

                Assert.That(result,Is.True);
            }
        }
    }
}
