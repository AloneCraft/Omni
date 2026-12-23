using Omni.Editor.Manager.Tests;
using System.Reflection;
using NUnit.Framework;
using Omni.Core;
using UnityEngine;

namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "LogicalTransformCompositionTests")]
    /// <summary>
    /// SetWorldLogical/TryGetWorldLogicalTrsが厳密な
    /// <see cref="Omni.Logical.AffineMath.TryDecomposeBasis"/>経由で親子合成することの回帰テストです。
    /// </summary>
    public sealed class TransformCompositionTests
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
            Omni.Logical.Transform logical = m_Root.AddComponent<Omni.Logical.Transform>();

            const string text =
                "1234567890123456789012345678";
            Assert.That(Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar huge), Is.True);
            var hugeScale = new Omni.Logical.Vector3(huge, Omni.Logical.Scalar.One, Omni.Logical.Scalar.One);

            logical.LocalScale = hugeScale;

            Assert.That(logical.LocalScale, Is.EqualTo(hugeScale));
            Assert.That(logical.LocalScale.X.ToString(), Is.EqualTo(text));
        }

        [Test]
        public void SetWorld()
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
            Omni.Logical.Transform parent = m_Root.AddComponent<Omni.Logical.Transform>();

            var childObject = new GameObject("Logical composition child");
            childObject.transform.SetParent(m_Root.transform, false);
            Omni.Logical.Transform child = childObject.AddComponent<Omni.Logical.Transform>();

            Omni.Logical.RotationScalar zero = Omni.Logical.RotationScalar.Zero;
            Omni.Logical.RotationScalar one = Omni.Logical.RotationScalar.One;

            parent.LocalRotation = new Omni.Logical.Quaternion(one, zero, zero, zero);
            parent.LocalScale = new Omni.Logical.Vector3(MakeScalar("4"), MakeScalar("2"), MakeScalar("16"));
            Assert.That(parent.TryGetWorldTrs(
                    out Omni.Logical.Position3 parentPositionBefore,
                    out Omni.Logical.Quaternion parentRotationBefore,
                    out Omni.Logical.Vector3 parentScaleBefore),
                Is.True);

            //浮動小数の仮数を超える桁数の整数位置（整数は2進で厳密に表現できるため
            //丸めの余地がない）。
            const string text =
                "9876543210987654321098765432";
            Assert.That(Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar hugeX), Is.True);
            var worldPosition = new Omni.Logical.Position3(
                new Omni.Logical.Vector3(hugeX, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero));

            //180度回転(Z軸)＋Scale(2,4,8)は、LogicalAffineMathTests.TryDecomposeBasisで
            //ビット単位の往復が既に証明済みの組み合わせです（基底の全成分が0/±2^kのみで
            //構成され、Gram-Schmidtのsqrt/reciprocalが丸めなく厳密に戻るため）。
            var worldRotation = new Omni.Logical.Quaternion(zero, zero, one, zero);
            var worldScale = new Omni.Logical.Vector3(MakeScalar("2"), MakeScalar("4"), MakeScalar("8"));

            Assert.That(child.SetWorld(worldPosition, worldRotation, worldScale), Is.True);
            Assert.That(child.TryGetWorldTrs(
                    out Omni.Logical.Position3 readPosition,
                    out Omni.Logical.Quaternion readRotation,
                    out Omni.Logical.Vector3 readScale),
                Is.True);

            Assert.That(readPosition, Is.EqualTo(worldPosition));
            Assert.That(readRotation, Is.EqualTo(worldRotation));
            Assert.That(readScale, Is.EqualTo(worldScale));

            //正本の純度: 子の書き込み・読み出しが親自身の正本を一切変化させないこと。
            Assert.That(parent.TryGetWorldTrs(
                    out Omni.Logical.Position3 parentPositionAfter,
                    out Omni.Logical.Quaternion parentRotationAfter,
                    out Omni.Logical.Vector3 parentScaleAfter),
                Is.True);
            Assert.That(parentPositionAfter, Is.EqualTo(parentPositionBefore));
            Assert.That(parentRotationAfter, Is.EqualTo(parentRotationBefore));
            Assert.That(parentScaleAfter, Is.EqualTo(parentScaleBefore));

            //キャッシュ経由（2回目、自身のlocal revisionと親world revisionが変化していないため
            //メモ化パスを通る）の
            //読み出しも同じくビット単位で一致すること。
            Assert.That(child.TryGetWorldTrs(
                    out Omni.Logical.Position3 readPositionAgain,
                    out Omni.Logical.Quaternion readRotationAgain,
                    out Omni.Logical.Vector3 readScaleAgain),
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
            Assert.That(Omni.Logical.Scalar.TryParse("-12345678901234567890",out Omni.Logical.Scalar source),Is.True);
            var destination=new ulong[Omni.Logical.Precision.LimbCount];

            Assert.That(source.Raw.TryCopyTo(destination),Is.True);
            Assert.That(Omni.Logical.IntRaw.FromLimbArray(destination),Is.EqualTo(source.Raw));
            Assert.That(source.Raw.TryCopyTo(null),Is.False);
            Assert.That(source.Raw.TryCopyTo(new ulong[Omni.Logical.Precision.LimbCount-1]),Is.False);
        }

        [Test]
        public void LocalSetters_ReuseSerializedRawArraysAndPreserveValues(){
            // 実行中のLocal TRS更新では、Unityシリアライズ用limb配列を置き換えずに
            // rawビットを上書きします。配列参照が同じであることは、setter内の
            // ulong[]確保を回避できている直接の証拠です。
            this.m_Root=new GameObject("Logical raw array reuse");
            Omni.Logical.Transform logical=this.m_Root.AddComponent<Omni.Logical.Transform>();

            Omni.Logical.Vector3 firstPosition=Vector("1","2","3");
            Omni.Logical.Quaternion firstRotation=RotationX180();
            Omni.Logical.Vector3 firstScale=Vector("2","4","8");
            logical.LocalPosition=firstPosition;
            logical.LocalRotation=firstRotation;
            logical.LocalScale=firstScale;

            ulong[] positionX=GetSerializedRawArray(logical,"m_PositionX");
            ulong[] rotationW=GetSerializedRawArray(logical,"m_RotationW");
            ulong[] scaleZ=GetSerializedRawArray(logical,"m_ScaleZ");

            Omni.Logical.Vector3 secondPosition=Vector("-11","22","-33");
            Omni.Logical.Quaternion secondRotation=Omni.Logical.Quaternion.Identity;
            Omni.Logical.Vector3 secondScale=Vector("16","8","4");
            logical.LocalPosition=secondPosition;
            logical.LocalRotation=secondRotation;
            logical.LocalScale=secondScale;

            Assert.That(object.ReferenceEquals(positionX,GetSerializedRawArray(logical,"m_PositionX")),Is.True);
            Assert.That(object.ReferenceEquals(rotationW,GetSerializedRawArray(logical,"m_RotationW")),Is.True);
            Assert.That(object.ReferenceEquals(scaleZ,GetSerializedRawArray(logical,"m_ScaleZ")),Is.True);
            Assert.That(Omni.Logical.IntRaw.FromLimbArray(positionX),Is.EqualTo(secondPosition.X.Raw));
            Assert.That(Omni.Logical.IntRaw128.FromLimbArray(rotationW),Is.EqualTo(secondRotation.W.Raw));
            Assert.That(Omni.Logical.IntRaw.FromLimbArray(scaleZ),Is.EqualTo(secondScale.Z.Raw));
        }

        [Test]
        public void WorldCache_UnrelatedTreeChangeDoesNotRecompute(){
            // 兄弟でも祖先でもないツリーの変更は、この子のワールドTRSへ影響しません。
            // 全体世代番号に依存するとここでも再合成されるため、ワールドrevisionが
            // 維持されることを検証します。
            this.m_Root=new GameObject("Cached tree root");
            Omni.Logical.Transform parent=this.m_Root.AddComponent<Omni.Logical.Transform>();
            parent.LocalPosition=Vector("10","0","0");

            var childObject=new GameObject("Cached tree child");
            childObject.transform.SetParent(this.m_Root.transform,false);
            Omni.Logical.Transform child=childObject.AddComponent<Omni.Logical.Transform>();
            child.LocalPosition=Vector("3","0","0");

            Assert.That(child.TryGetWorldTrs(
                    out Omni.Logical.Position3 worldBefore,
                    out Omni.Logical.Quaternion _,
                    out Omni.Logical.Vector3 _),Is.True);
            ulong revisionBefore=GetWorldCoreRevision(child);

            var unrelatedObject=new GameObject("Unrelated logical tree");
            try{
                Omni.Logical.Transform unrelated=unrelatedObject.AddComponent<Omni.Logical.Transform>();
                unrelated.LocalPosition=Vector("999","0","0");

                Assert.That(child.TryGetWorldTrs(
                        out Omni.Logical.Position3 worldAfter,
                        out Omni.Logical.Quaternion _,
                        out Omni.Logical.Vector3 _),Is.True);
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
            Omni.Logical.Transform parent=this.m_Root.AddComponent<Omni.Logical.Transform>();
            parent.LocalPosition=Vector("10","20","30");
            parent.LocalRotation=RotationZ180();
            parent.LocalScale=Vector("2","4","8");

            var childObject=new GameObject("Revision child");
            childObject.transform.SetParent(this.m_Root.transform,false);
            Omni.Logical.Transform child=childObject.AddComponent<Omni.Logical.Transform>();
            child.LocalPosition=Vector("1","2","3");
            child.LocalRotation=Omni.Logical.Quaternion.Identity;
            child.LocalScale=Omni.Logical.Vector3.One;

            Assert.That(child.TryGetWorldTrs(
                    out Omni.Logical.Position3 firstPosition,
                    out Omni.Logical.Quaternion firstRotation,
                    out Omni.Logical.Vector3 firstScale),Is.True);
            Assert.That(firstPosition.Value,Is.EqualTo(Vector("8","12","54")));
            Assert.That(firstRotation,Is.EqualTo(RotationZ180()));
            Assert.That(firstScale,Is.EqualTo(Vector("2","4","8")));
            ulong revisionBefore=GetWorldCoreRevision(child);

            parent.LocalPosition=Vector("20","30","40");

            Assert.That(child.TryGetWorldTrs(
                    out Omni.Logical.Position3 secondPosition,
                    out Omni.Logical.Quaternion secondRotation,
                    out Omni.Logical.Vector3 secondScale),Is.True);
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
            Omni.Logical.Transform parent=this.m_Root.AddComponent<Omni.Logical.Transform>();

            var childObject=new GameObject("Failure cache child");
            childObject.transform.SetParent(this.m_Root.transform,false);
            Omni.Logical.Transform child=childObject.AddComponent<Omni.Logical.Transform>();
            child.LocalPosition=Vector("1","0","0");

            Assert.That(child.TryGetWorldAffine(
                    out Omni.Logical.Position3 _,
                    out Omni.Logical.Matrix3x3 _),Is.True);
            ulong successRevision=GetWorldCoreRevision(child);

            parent.LocalPosition=new Omni.Logical.Vector3(
                Omni.Logical.Scalar.MaxValue,Omni.Logical.Scalar.Zero,Omni.Logical.Scalar.Zero);

            Assert.That(child.TryGetWorldAffine(
                    out Omni.Logical.Position3 _,
                    out Omni.Logical.Matrix3x3 _),Is.False);
            ulong failureRevision=GetWorldCoreRevision(child);
            Assert.That(failureRevision,Is.GreaterThan(successRevision));

            Assert.That(child.TryGetWorldAffine(
                    out Omni.Logical.Position3 _,
                    out Omni.Logical.Matrix3x3 _),Is.False);
            Assert.That(GetWorldCoreRevision(child),Is.EqualTo(failureRevision));

            parent.LocalPosition=Omni.Logical.Vector3.Zero;

            Assert.That(child.TryGetWorldAffine(
                    out Omni.Logical.Position3 recoveredPosition,
                    out Omni.Logical.Matrix3x3 _),Is.True);
            Assert.That(recoveredPosition.Value,Is.EqualTo(Vector("1","0","0")));
            Assert.That(GetWorldCoreRevision(child),Is.GreaterThan(failureRevision));
        }

        [Test]
        public void WorldCache_TranslationAfterBasisOrHierarchyChangeUsesLatestPose(){
            m_Root=new GameObject("Root");
            var root=Omni.Logical.Transform.AddTo(m_Root);
            root.LocalPosition=Vector("100","0","0");
            root.LocalScale=Vector("2","3","4");
            var pivot=new GameObject("Pivot");
            pivot.transform.SetParent(m_Root.transform,false);
            var parent=Omni.Logical.Transform.AddTo(pivot);
            parent.LocalPosition=Vector("1","2","3");
            parent.LocalRotation=RotationZ180();
            parent.LocalScale=Vector("2","1","2");
            var leaf=new GameObject("Leaf");
            leaf.transform.SetParent(pivot.transform,false);
            var child=Omni.Logical.Transform.AddTo(leaf);
            AssertPose(Vector("102","6","12"),Vector("-4","-3","8"));
            child.LocalPosition=Vector("3","4","5");
            AssertPose(Vector("90","-6","52"),Vector("-4","-3","8"));

            // 読み取り前の最後の変更が位置でも、それ以前の回転や拡縮を反映する。
            child.LocalRotation=RotationX180();
            child.LocalScale=Vector("2","4","1");
            child.LocalPosition=Vector("2","2","3");
            AssertPose(Vector("94","0","36"),Vector("-8","12","-8"));
            root.LocalScale=Vector("1","2","4");
            root.LocalPosition=Vector("200","0","0");
            parent.LocalRotation=Omni.Logical.Quaternion.Identity;
            AssertPose(Vector("205","8","36"),Vector("4","-8","-8"));
            leaf.transform.SetParent(m_Root.transform,false);
            child.LocalPosition=Vector("1","2","3");
            AssertPose(Vector("201","4","12"),Vector("2","-8","-4"));
            Assert.That(child.TryGetWorldTrs(out _,out var rotation,out var scale),Is.True);
            Assert.That(rotation,Is.EqualTo(RotationX180()));
            Assert.That(scale,Is.EqualTo(Vector("2","8","4")));

            void AssertPose(Omni.Logical.Vector3 expected,Omni.Logical.Vector3 diagonal){
                Assert.That(child.TryGetWorldAffine(out var position,out var basis),Is.True);
                Assert.That(position.Value,Is.EqualTo(expected));
                var zero=Scalar.Zero;
                Assert.That(basis,Is.EqualTo(new Matrix3x3(
                    diagonal.X,zero,zero,zero,diagonal.Y,zero,zero,zero,diagonal.Z)));
            }
        }

        [Test]
        public void WorldCache_PositionOnlyPreservesLastBitAndRecoversFromOverflow(){
            m_Root=new GameObject("Limit parent");
            var parent=Omni.Logical.Transform.AddTo(m_Root);
            var leaf=new GameObject("Limit child");
            leaf.transform.SetParent(m_Root.transform,false);
            var child=Omni.Logical.Transform.AddTo(leaf);
            var zero=Omni.Logical.Vector3.Zero;
            var limit=new Omni.Logical.Vector3(Scalar.MaxValue,Scalar.Zero,Scalar.Zero);
            Assert.That(Scalar.TryFromDouble(System.Math.Pow(2,-96),out var unit),Is.True);
            Assert.That(unit,Is.Not.EqualTo(Scalar.Zero));
            var step=new Omni.Logical.Vector3(unit,Scalar.Zero,Scalar.Zero);

            parent.LocalPosition=limit;
            Assert.That(child.TryGetWorldAffine(out var position,out _),Is.True);
            Assert.That(position.Value,Is.EqualTo(limit));
            child.LocalPosition=step;
            Assert.That(child.TryGetWorldAffine(out _,out _),Is.False);
            Assert.That(child.TryGetWorldAffine(out _,out _),Is.False);
            child.LocalPosition=zero;
            Assert.That(child.TryGetWorldAffine(out position,out _),Is.True);
            Assert.That(position.Value,Is.EqualTo(limit));

            parent.LocalPosition=zero;
            parent.LocalScale=Vector("2","1","1");
            Assert.That(child.TryGetWorldAffine(out _,out _),Is.True);
            child.LocalPosition=limit;
            Assert.That(child.TryGetWorldAffine(out _,out _),Is.False);
            child.LocalPosition=step;
            Assert.That(child.TryGetWorldAffine(out position,out _),Is.True);
            Assert.That(Scalar.TryFromDouble(System.Math.Pow(2,-95),out var twice),Is.True);
            Assert.That(position.Value,Is.EqualTo(new Omni.Logical.Vector3(twice,Scalar.Zero,Scalar.Zero)));
        }

        private static Omni.Logical.Scalar MakeScalar(string value){
            Assert.That(Omni.Logical.Scalar.TryParse(value,out Omni.Logical.Scalar result),Is.True);
            return result;
        }

        private static Omni.Logical.Vector3 Vector(string x,string y,string z) => Omni.Editor.Manager.Tests.LogicalTestValues.Vector(x, y, z);

        private static Omni.Logical.Quaternion RotationX180(){
            return new Omni.Logical.Quaternion(
                Omni.Logical.RotationScalar.One,
                Omni.Logical.RotationScalar.Zero,
                Omni.Logical.RotationScalar.Zero,
                Omni.Logical.RotationScalar.Zero);
        }

        private static Omni.Logical.Quaternion RotationZ180(){
            return new Omni.Logical.Quaternion(
                Omni.Logical.RotationScalar.Zero,
                Omni.Logical.RotationScalar.Zero,
                Omni.Logical.RotationScalar.One,
                Omni.Logical.RotationScalar.Zero);
        }

        private static ulong[] GetSerializedRawArray(Omni.Logical.Transform logical,string fieldName){
            FieldInfo field=typeof(Omni.Logical.Transform).GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field,Is.Not.Null,$"シリアライズraw字段が見つかりません: {fieldName}");
            return (ulong[])field.GetValue(logical);
        }

        private static ulong GetWorldCoreRevision(Omni.Logical.Transform logical){
            FieldInfo field=typeof(Omni.Logical.Transform).GetField(
                "m_WorldCoreRevision",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field,Is.Not.Null,"局所world revisionが見つかりません。");
            return (ulong)field.GetValue(logical);
        }
    }
}
