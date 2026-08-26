using System.Reflection;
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

            //キャッシュ経由（2回目、自身のlocal revisionと親world revisionが変化していないため
            //メモ化パスを通る）の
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

        [Test]
        public void RawLimbCopy_ReusesDestinationAndPreservesBits(){
            // LogicalIntRawはUnityのSerializeField配列へ直接書き戻せる必要があります。
            // この経路で毎回配列を作ると、Galaxyの毎フレーム更新がGCを発生させるため、
            // 同じ配列を再利用しつつrawビット列が変わらないことを確認します。
            Assert.That(LogicalScalar.TryParse("-12345678901234567890",out LogicalScalar source),Is.True);
            var destination=new ulong[LogicalPrecision.LimbCount];

            Assert.That(source.Raw.TryCopyTo(destination),Is.True);
            Assert.That(LogicalIntRaw.FromLimbArray(destination),Is.EqualTo(source.Raw));
            Assert.That(source.Raw.TryCopyTo(null),Is.False);
            Assert.That(source.Raw.TryCopyTo(new ulong[LogicalPrecision.LimbCount-1]),Is.False);
        }

        [Test]
        public void LocalSetters_ReuseSerializedRawArraysAndPreserveValues(){
            // 実行中のLocal TRS更新では、Unityシリアライズ用limb配列を置き換えずに
            // rawビットを上書きします。配列参照が同じであることは、setter内の
            // ulong[]確保を回避できている直接の証拠です。
            this.m_Root=new GameObject("Logical raw array reuse");
            LogicalTransform logical=this.m_Root.AddComponent<LogicalTransform>();

            LogicalVector3 firstPosition=Vector("1","2","3");
            LogicalQuaternion firstRotation=RotationX180();
            LogicalVector3 firstScale=Vector("2","4","8");
            logical.LocalPosition=firstPosition;
            logical.LocalRotation=firstRotation;
            logical.LocalScale=firstScale;

            ulong[] positionX=GetSerializedRawArray(logical,"m_PositionX");
            ulong[] rotationW=GetSerializedRawArray(logical,"m_RotationW");
            ulong[] scaleZ=GetSerializedRawArray(logical,"m_ScaleZ");

            LogicalVector3 secondPosition=Vector("-11","22","-33");
            LogicalQuaternion secondRotation=LogicalQuaternion.Identity;
            LogicalVector3 secondScale=Vector("16","8","4");
            logical.LocalPosition=secondPosition;
            logical.LocalRotation=secondRotation;
            logical.LocalScale=secondScale;

            Assert.That(object.ReferenceEquals(positionX,GetSerializedRawArray(logical,"m_PositionX")),Is.True);
            Assert.That(object.ReferenceEquals(rotationW,GetSerializedRawArray(logical,"m_RotationW")),Is.True);
            Assert.That(object.ReferenceEquals(scaleZ,GetSerializedRawArray(logical,"m_ScaleZ")),Is.True);
            Assert.That(LogicalIntRaw.FromLimbArray(positionX),Is.EqualTo(secondPosition.X.Raw));
            Assert.That(LogicalIntRaw.FromLimbArray(rotationW),Is.EqualTo(secondRotation.W.Raw));
            Assert.That(LogicalIntRaw.FromLimbArray(scaleZ),Is.EqualTo(secondScale.Z.Raw));
        }

        [Test]
        public void WorldCache_UnrelatedTreeChangeDoesNotRecompute(){
            // 兄弟でも祖先でもないツリーの変更は、この子のワールドTRSへ影響しません。
            // 全体世代番号に依存するとここでも再合成されるため、ワールドrevisionが
            // 維持されることを検証します。
            this.m_Root=new GameObject("Cached tree root");
            LogicalTransform parent=this.m_Root.AddComponent<LogicalTransform>();
            parent.LocalPosition=Vector("10","0","0");

            var childObject=new GameObject("Cached tree child");
            childObject.transform.SetParent(this.m_Root.transform,false);
            LogicalTransform child=childObject.AddComponent<LogicalTransform>();
            child.LocalPosition=Vector("3","0","0");

            Assert.That(child.TryGetWorldLogicalTrs(
                    out LogicalPosition3 worldBefore,
                    out LogicalQuaternion _,
                    out LogicalVector3 _),Is.True);
            ulong revisionBefore=GetWorldCoreRevision(child);

            var unrelatedObject=new GameObject("Unrelated logical tree");
            try{
                LogicalTransform unrelated=unrelatedObject.AddComponent<LogicalTransform>();
                unrelated.LocalPosition=Vector("999","0","0");

                Assert.That(child.TryGetWorldLogicalTrs(
                        out LogicalPosition3 worldAfter,
                        out LogicalQuaternion _,
                        out LogicalVector3 _),Is.True);
                Assert.That(worldAfter,Is.EqualTo(worldBefore));
                Assert.That(GetWorldCoreRevision(child),Is.EqualTo(revisionBefore));
            }finally{
                Object.DestroyImmediate(unrelatedObject);
            }
        }

        [Test]
        public void WorldCache_ParentChangeRecomputesChildAndMaintainsTrs(){
            // 親のworld revisionは子キャッシュの依存関係です。親の位置・回転・Scaleを
            // 合成した基本TRSが正しく、親の更新後にだけ子を再合成することを確認します。
            this.m_Root=new GameObject("Revision parent");
            LogicalTransform parent=this.m_Root.AddComponent<LogicalTransform>();
            parent.LocalPosition=Vector("10","20","30");
            parent.LocalRotation=RotationZ180();
            parent.LocalScale=Vector("2","4","8");

            var childObject=new GameObject("Revision child");
            childObject.transform.SetParent(this.m_Root.transform,false);
            LogicalTransform child=childObject.AddComponent<LogicalTransform>();
            child.LocalPosition=Vector("1","2","3");
            child.LocalRotation=LogicalQuaternion.Identity;
            child.LocalScale=LogicalVector3.One;

            Assert.That(child.TryGetWorldLogicalTrs(
                    out LogicalPosition3 firstPosition,
                    out LogicalQuaternion firstRotation,
                    out LogicalVector3 firstScale),Is.True);
            Assert.That(firstPosition.Value,Is.EqualTo(Vector("8","12","54")));
            Assert.That(firstRotation,Is.EqualTo(RotationZ180()));
            Assert.That(firstScale,Is.EqualTo(Vector("2","4","8")));
            ulong revisionBefore=GetWorldCoreRevision(child);

            parent.LocalPosition=Vector("20","30","40");

            Assert.That(child.TryGetWorldLogicalTrs(
                    out LogicalPosition3 secondPosition,
                    out LogicalQuaternion secondRotation,
                    out LogicalVector3 secondScale),Is.True);
            Assert.That(secondPosition.Value,Is.EqualTo(Vector("18","22","64")));
            Assert.That(secondRotation,Is.EqualTo(RotationZ180()));
            Assert.That(secondScale,Is.EqualTo(Vector("2","4","8")));
            Assert.That(GetWorldCoreRevision(child),Is.GreaterThan(revisionBefore));
        }

        [Test]
        public void WorldCache_FailureResultTracksParentRevision(){
            // 親位置と子位置の加算を意図的にoverflowさせ、失敗結果もworld cacheとして
            // 保持されることを確認します。同じ失敗を再照会してもrevisionは増えず、
            // 親を正常値へ戻した時だけ子が再合成されなければなりません。
            this.m_Root=new GameObject("Failure cache parent");
            LogicalTransform parent=this.m_Root.AddComponent<LogicalTransform>();

            var childObject=new GameObject("Failure cache child");
            childObject.transform.SetParent(this.m_Root.transform,false);
            LogicalTransform child=childObject.AddComponent<LogicalTransform>();
            child.LocalPosition=Vector("1","0","0");

            Assert.That(child.TryGetWorldLogicalAffine(
                    out LogicalPosition3 _,
                    out LogicalMatrix3x3 _),Is.True);
            ulong successRevision=GetWorldCoreRevision(child);

            parent.LocalPosition=new LogicalVector3(
                LogicalScalar.MaxValue,LogicalScalar.Zero,LogicalScalar.Zero);

            Assert.That(child.TryGetWorldLogicalAffine(
                    out LogicalPosition3 _,
                    out LogicalMatrix3x3 _),Is.False);
            ulong failureRevision=GetWorldCoreRevision(child);
            Assert.That(failureRevision,Is.GreaterThan(successRevision));

            Assert.That(child.TryGetWorldLogicalAffine(
                    out LogicalPosition3 _,
                    out LogicalMatrix3x3 _),Is.False);
            Assert.That(GetWorldCoreRevision(child),Is.EqualTo(failureRevision));

            parent.LocalPosition=LogicalVector3.Zero;

            Assert.That(child.TryGetWorldLogicalAffine(
                    out LogicalPosition3 recoveredPosition,
                    out LogicalMatrix3x3 _),Is.True);
            Assert.That(recoveredPosition.Value,Is.EqualTo(Vector("1","0","0")));
            Assert.That(GetWorldCoreRevision(child),Is.GreaterThan(failureRevision));
        }

        private static LogicalScalar MakeScalar(string value){
            Assert.That(LogicalScalar.TryParse(value,out LogicalScalar result),Is.True);
            return result;
        }

        private static LogicalVector3 Vector(string x,string y,string z){
            return new LogicalVector3(MakeScalar(x),MakeScalar(y),MakeScalar(z));
        }

        private static LogicalQuaternion RotationX180(){
            return new LogicalQuaternion(
                LogicalRotationScalar.One,
                LogicalRotationScalar.Zero,
                LogicalRotationScalar.Zero,
                LogicalRotationScalar.Zero);
        }

        private static LogicalQuaternion RotationZ180(){
            return new LogicalQuaternion(
                LogicalRotationScalar.Zero,
                LogicalRotationScalar.Zero,
                LogicalRotationScalar.One,
                LogicalRotationScalar.Zero);
        }

        private static ulong[] GetSerializedRawArray(LogicalTransform logical,string fieldName){
            FieldInfo field=typeof(LogicalTransform).GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field,Is.Not.Null,$"シリアライズraw字段が見つかりません: {fieldName}");
            return (ulong[])field.GetValue(logical);
        }

        private static ulong GetWorldCoreRevision(LogicalTransform logical){
            FieldInfo field=typeof(LogicalTransform).GetField(
                "m_WorldCoreRevision",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field,Is.Not.Null,"局所world revisionが見つかりません。");
            return (ulong)field.GetValue(logical);
        }
    }
}
