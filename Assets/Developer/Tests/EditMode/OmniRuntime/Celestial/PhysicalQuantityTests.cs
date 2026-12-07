using NUnit.Framework;

namespace Omni.Units.Tests{
    /// <summary>
    /// 座標とは桁域が異なる物理量の固定精度契約を検証します。
    /// </summary>
    public sealed class PhysicalQuantityTests{
        [Test,Category("Unit")]
        public void Mass_電子質量から銀河級まで同じ型で保持できる(){
            Assert.IsTrue(Mass.TryFromKilograms("9.1093837139e-31",out Mass electron));
            Assert.IsTrue(Mass.TryFromKilograms("1988500000000000000000000000000",out Mass sun));
            Assert.IsTrue(Mass.TryFromKilograms("1e42",out Mass galaxy));

            Assert.AreEqual("91093837139e-41",electron.ToString());
            Assert.AreEqual("19885e26",sun.ToString());
            Assert.AreEqual("1e42",galaxy.ToString());
            Assert.IsTrue(electron<sun);
            Assert.IsTrue(sun<galaxy);
        }

        [Test,Category("Unit")]
        public void Mass_グラムとキログラムは同じSI正規値になる(){
            Assert.IsTrue(Mass.TryFromGrams("1000",out Mass grams));
            Assert.IsTrue(Mass.TryFromKilograms("1",out Mass kilograms));

            Assert.AreEqual(kilograms,grams);
        }

        [Test,Category("Unit")]
        public void Energy_電子ボルトを正確なSI定義でジュールへ変換する(){
            Assert.IsTrue(Energy.TryFromElectronVolts("1",out Energy electronVolt));
            Assert.IsTrue(Energy.TryFromJoules("1.602176634e-19",out Energy expected));

            Assert.AreEqual(expected,electronVolt);
        }

        [Test,Category("Unit")]
        public void Energy_対消滅級と宇宙級の値を保持できる(){
            Assert.IsTrue(Energy.TryFromMegaElectronVolts("1.022",out Energy pairAnnihilation));
            Assert.IsTrue(Energy.TryFromJoules("1.637424519948e-13",out Energy expectedPair));
            Assert.IsTrue(Energy.TryFromJoules("1e70",out Energy universeScale));

            Assert.AreEqual(expectedPair,pairAnnihilation);
            Assert.AreEqual("1e70",universeScale.ToString());
        }

        [Test,Category("Unit")]
        public void Energy_質量エネルギー等価は正確な光速定義を使う(){
            Assert.IsTrue(Mass.TryFromKilograms("1",out Mass oneKilogram));
            Assert.IsTrue(Energy.TryFromRestMass(oneKilogram,out Energy restEnergy));
            Assert.IsTrue(Energy.TryFromJoules("89875517873681764",out Energy expected));

            Assert.AreEqual(expected,restEnergy);
        }

        [Test,Category("Unit")]
        public void PhysicalQuantity_負数と非数値を拒否する(){
            Assert.IsFalse(Mass.TryFromKilograms("-1",out _));
            Assert.IsFalse(Mass.TryFromKilograms("not-a-number",out _));
            Assert.IsFalse(Energy.TryFromJoules("-1",out _));
            Assert.IsFalse(Energy.TryFromElectronVolts("NaN",out _));
        }
        [Test,Category("Unit")]
        public void Duration_Q63_64でサブ秒と長期時刻を保持できる(){
            Assert.IsTrue(Duration.TryFromSeconds("0.000000000001",out Duration subSecond));
            Assert.IsTrue(Duration.TryFromSeconds("315576000000000000",out Duration longTerm));

            Assert.IsFalse(subSecond.IsZero);
            Assert.AreEqual("315576000000000000",longTerm.ToString());
            Assert.IsTrue(subSecond<longTerm);
        }

        [Test,Category("Unit")]
        public void AngularVelocity_rad毎秒をturn内部値で往復できる(){
            Assert.IsTrue(AngularVelocity.TryFromRadiansPerSecond(
                "0.000325",
                out AngularVelocity velocity));
            Assert.IsTrue(velocity.TryToRadiansPerSecond(out double actual));

            Assert.AreEqual(0.000325,actual,1e-15);
        }

        [Test,Category("Unit")]
        public void Angle_Q0_64は一回転で循環する(){
            Angle first=Angle.FromSector(0,0U,4);
            Angle quarter=Angle.FromSector(1,0U,4);
            Angle wrapped=Angle.Add(quarter,Angle.FromSector(3,0U,4));

            Assert.AreEqual(0.0,first.ToTurns(),0.0);
            Assert.AreEqual(0.25,quarter.ToTurns(),0.0);
            Assert.AreEqual(Angle.Zero,wrapped);
        }

        [Test,Category("Unit")]
        public void GravitationalParameter_10進科学表記を保持してScalar境界へ変換できる(){
            Assert.IsTrue(GravitationalParameter.TryFromMetersCubedPerSecondSquared(
                "3.7931187e16",
                out GravitationalParameter parameter));
            Assert.AreEqual("37931187e9",parameter.ToString());
            Assert.IsTrue(parameter.TryToLogicalScalar(out Omni.Logical.Scalar scalar));
            Assert.AreEqual("37931187000000000",scalar.ToString());
        }
    }
}
