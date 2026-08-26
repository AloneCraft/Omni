using NUnit.Framework;
using Omni.Core;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// SetWorldLogical/TryGetWorldLogicalTrsが厳密な
    /// <see cref="LogicalAffineMath.TryDecomposeBasis"/>経由で親子合成することの回帰テストです。
    /// </summary>
    public sealed class LogicalTransformCompositionTests
    {
        private GameObject m_Root;

        [TearDown]
        public void TearDown()
        {
            if (m_Root != null)
            {
                Object.DestroyImmediate(m_Root);
            }
        }

        [Test]
        public void LocalScale()
        {
            //浮動小数の仮数を超える桁数の整数は浮動小数精度の中間経路を一切経由せず
            //ビット単位で往復する（整数はどんな桁数でも2進で厳密に表現できるため、
            //丸めの余地なく往復を証明できる）。
            m_Root = new GameObject("Logical scale round trip");
            LogicalTransform logical = m_Root.AddComponent<LogicalTransform>();

            const string text =
                "123456789012345678901234567890123456789012345678901234567890";
            Assert.That(LogicalScalar.TryParse(text, out LogicalScalar huge), Is.True);
            var hugeScale = new LogicalVector3(huge, LogicalScalar.One, LogicalScalar.One);

            logical.LocalScale = hugeScale;

            Assert.That(logical.LocalScale, Is.EqualTo(hugeScale));
            Assert.That(logical.LocalScale.X.ToString(), Is.EqualTo(text));
        }

        [Test]
        public void SetWorldLogical()
        {
            //この作業(移行手順3)の成否を決めるテストです。親を持たせるのが要点——
            //親が無いとComputeWorldLogicalの厳密パススルーを通ってしまい、
            //TryDecomposeBasisを経由しないため、正本を汚す経路の修正を
            //検証できません。さらに親を恒等姿勢のままにすると、逆行列・乗算順序・
            //クォータニオン共役といった「親を介する合成」特有の演算が恒等元との演算に
            //潰れてバグを検出できなくなるため、親にも180度X回転＋Scale(4,2,16)という
            //非自明かつビット厳密往復可能な姿勢を与えます
            //（子の180度Z回転＋Scale(2,4,8)とは異なる軸・異なる値にして、
            //軸の取り違えも検出できるようにしています）。
            m_Root = new GameObject("Logical composition parent");
            LogicalTransform parent = m_Root.AddComponent<LogicalTransform>();

            var childObject = new GameObject("Logical composition child");
            childObject.transform.SetParent(m_Root.transform, false);
            LogicalTransform child = childObject.AddComponent<LogicalTransform>();

            LogicalRotationScalar zero = LogicalRotationScalar.Zero;
            LogicalRotationScalar one = LogicalRotationScalar.One;

            parent.LocalRotation = new LogicalQuaternion(one, zero, zero, zero);
            parent.LocalScale = new LogicalVector3(MakeScalar("4"), MakeScalar("2"), MakeScalar("16"));
            Assert.That(parent.TryGetWorldLogicalTrs(
                    out LogicalPosition3 parentPositionBefore,
                    out LogicalQuaternion parentRotationBefore,
                    out LogicalVector3 parentScaleBefore),
                Is.True);

            //浮動小数の仮数を超える桁数の整数位置（整数は2進で厳密に表現できるため
            //丸めの余地がない）。
            const string text =
                "987654321098765432109876543210987654321098765432109876543210";
            Assert.That(LogicalScalar.TryParse(text, out LogicalScalar hugeX), Is.True);
            var worldPosition = new LogicalPosition3(
                new LogicalVector3(hugeX, LogicalScalar.Zero, LogicalScalar.Zero));

            //180度回転(Z軸)＋Scale(2,4,8)は、LogicalAffineMathTests.TryDecomposeBasisで
            //ビット単位の往復が既に証明済みの組み合わせです（基底の全成分が0/±2^kのみで
            //構成され、Gram-Schmidtのsqrt/reciprocalが丸めなく厳密に戻るため）。
            var worldRotation = new LogicalQuaternion(zero, zero, one, zero);
            var worldScale = new LogicalVector3(MakeScalar("2"), MakeScalar("4"), MakeScalar("8"));

            Assert.That(child.SetWorldLogical(worldPosition, worldRotation, worldScale), Is.True);
            Assert.That(child.TryGetWorldLogicalTrs(
                    out LogicalPosition3 readPosition,
                    out LogicalQuaternion readRotation,
                    out LogicalVector3 readScale),
                Is.True);

            Assert.That(readPosition, Is.EqualTo(worldPosition));
            Assert.That(readRotation, Is.EqualTo(worldRotation));
            Assert.That(readScale, Is.EqualTo(worldScale));

            //正本の純度: 子の書き込み・読み出しが親自身の正本を一切変化させないこと。
            Assert.That(parent.TryGetWorldLogicalTrs(
                    out LogicalPosition3 parentPositionAfter,
                    out LogicalQuaternion parentRotationAfter,
                    out LogicalVector3 parentScaleAfter),
                Is.True);
            Assert.That(parentPositionAfter, Is.EqualTo(parentPositionBefore));
            Assert.That(parentRotationAfter, Is.EqualTo(parentRotationBefore));
            Assert.That(parentScaleAfter, Is.EqualTo(parentScaleBefore));

            //キャッシュ経由(2回目、s_LogicalGenerationが変化していないためメモ化パスを通る)の
            //読み出しも同じくビット単位で一致すること。
            Assert.That(child.TryGetWorldLogicalTrs(
                    out LogicalPosition3 readPositionAgain,
                    out LogicalQuaternion readRotationAgain,
                    out LogicalVector3 readScaleAgain),
                Is.True);
            Assert.That(readPositionAgain, Is.EqualTo(readPosition));
            Assert.That(readRotationAgain, Is.EqualTo(readRotation));
            Assert.That(readScaleAgain, Is.EqualTo(readScale));
        }

        private static LogicalScalar MakeScalar(string value)
        {
            Assert.That(LogicalScalar.TryParse(value, out LogicalScalar result), Is.True);
            return result;
        }
    }
}
