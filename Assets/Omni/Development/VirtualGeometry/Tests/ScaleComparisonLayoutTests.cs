using NUnit.Framework;
using Unity.Mathematics;

namespace VirtualGeometry.Omni.Tests{
    public sealed class ScaleComparisonLayoutTests{
        [Test]
        public void FaceAt(){
            {
                //象限で面が決まる: (−,−) は VG、(+,−) は Standard10Km、(−,+) は Standard100Km、(+,+) は Standard1000Km
                Assert.That(ScaleComparisonLayout.FaceAt(-3,-4,ScaleComparisonFace.Vg),Is.EqualTo(ScaleComparisonFace.Vg));
                Assert.That(ScaleComparisonLayout.FaceAt(3,-4,ScaleComparisonFace.Vg),Is.EqualTo(ScaleComparisonFace.Standard10Km));
                Assert.That(ScaleComparisonLayout.FaceAt(-3,4,ScaleComparisonFace.Vg),Is.EqualTo(ScaleComparisonFace.Standard100Km));
                Assert.That(ScaleComparisonLayout.FaceAt(3,4,ScaleComparisonFace.Vg),Is.EqualTo(ScaleComparisonFace.Standard1000Km));
            }
            {
                //x=0 または z=0 の境界の上では、渡した面(操作している面)になる
                Assert.That(ScaleComparisonLayout.FaceAt(0,5,ScaleComparisonFace.Standard10Km),Is.EqualTo(ScaleComparisonFace.Standard10Km));
                Assert.That(ScaleComparisonLayout.FaceAt(5,0,ScaleComparisonFace.Standard100Km),Is.EqualTo(ScaleComparisonFace.Standard100Km));
                Assert.That(ScaleComparisonLayout.FaceAt(0,0,ScaleComparisonFace.Standard1000Km),Is.EqualTo(ScaleComparisonFace.Standard1000Km));
            }
        }

        [Test]
        public void FaceSize(){
            {
                //既定: VG は 1000 km(10 m × 10^5)、Standard10Km は 10 km(10 m × 10^3)、Standard100Km は 100 km(10 m × 10^4)、Standard1000Km は 1000 km(10 m × 10^5)
                ScaleComparisonLayout layout=ScaleComparisonLayout.Default;
                Assert.That(layout.FaceSize(ScaleComparisonFace.Vg),Is.EqualTo(1e6));
                Assert.That(layout.FaceSize(ScaleComparisonFace.Standard10Km),Is.EqualTo(1e4));
                Assert.That(layout.FaceSize(ScaleComparisonFace.Standard100Km),Is.EqualTo(1e5));
                Assert.That(layout.FaceSize(ScaleComparisonFace.Standard1000Km),Is.EqualTo(1e6));
            }
            {
                //倍率 N を変えれば、大きさが N に比例して変わる(パラメーターで設定できる)
                ScaleComparisonLayout layout=ScaleComparisonLayout.Default;
                layout.ScaleStandard100Km=1e3;
                layout.ScaleVg=1e4;
                Assert.That(layout.FaceSize(ScaleComparisonFace.Standard100Km),Is.EqualTo(1e4));
                Assert.That(layout.FaceSize(ScaleComparisonFace.Vg),Is.EqualTo(1e5));
                Assert.That(layout.StandardScale(ScaleComparisonFace.Standard100Km),Is.EqualTo(1e3));
                Assert.That(layout.StandardScale(ScaleComparisonFace.Vg),Is.EqualTo(0));
            }
        }

        [Test]
        public void VgMaximumLevel(){
            {
                //既定: 一辺 1e6 m。階層 16 では 15.3 m、階層 17 では 7.6 m。目標の 10 m 以下になる最小の階層は 17
                ScaleComparisonLayout layout=ScaleComparisonLayout.Default;
                Assert.That(layout.VgMaximumLevel,Is.EqualTo(17));
                Assert.That(layout.FaceSize(ScaleComparisonFace.Vg)/System.Math.Pow(2,17),Is.LessThanOrEqualTo(ScaleComparisonLayout.TargetCellMeters));
                Assert.That(layout.FaceSize(ScaleComparisonFace.Vg)/System.Math.Pow(2,16),Is.GreaterThan(ScaleComparisonLayout.TargetCellMeters));
            }
            {
                //一辺 1e5 m(倍率 10^4)なら、階層 14(7.6 m)。1e4 m なら階層 10(9.8 m)
                ScaleComparisonLayout layout=ScaleComparisonLayout.Default;
                layout.ScaleVg=1e4;
                Assert.That(layout.VgMaximumLevel,Is.EqualTo(14));
                layout.ScaleVg=1e3;
                Assert.That(layout.VgMaximumLevel,Is.EqualTo(10));
            }
        }

        [Test]
        public void FaceCenter(){
            {
                //4 面は角が原点で接する: VG は (−x,−z)、Standard10Km は (+x,−z)、Standard100Km は (−x,+z)、Standard1000Km は (+x,+z)
                ScaleComparisonLayout layout=ScaleComparisonLayout.Default;
                Assert.That(layout.FaceCenter(ScaleComparisonFace.Vg),Is.EqualTo(new double3(-5e5,0,-5e5)));
                Assert.That(layout.FaceCenter(ScaleComparisonFace.Standard10Km),Is.EqualTo(new double3(5e3,0,-5e3)));
                Assert.That(layout.FaceCenter(ScaleComparisonFace.Standard100Km),Is.EqualTo(new double3(-5e4,0,5e4)));
                Assert.That(layout.FaceCenter(ScaleComparisonFace.Standard1000Km),Is.EqualTo(new double3(5e5,0,5e5)));
            }
            {
                //原点に近い角が (0, 0) に来る: 中心 + 物体座標の角 × 倍率 = 0(Standard と VG は倍率 N)
                ScaleComparisonLayout layout=ScaleComparisonLayout.Default;
                for(int f=0;f<ScaleComparisonLayout.FaceCount;f++){
                    var face=(ScaleComparisonFace)f;
                    double scale=layout.FaceSize(face)/layout.BaseMeters;
                    double3 corner=layout.FaceCenter(face)+layout.CornerInObject(face)*scale;
                    Assert.That(corner.x,Is.EqualTo(0.0).Within(1e-6),face.ToString());
                    Assert.That(corner.z,Is.EqualTo(0.0).Within(1e-6),face.ToString());
                }
            }
        }
    }
}
