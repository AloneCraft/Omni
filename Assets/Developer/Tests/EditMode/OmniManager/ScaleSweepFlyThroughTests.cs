using System;
using System.Reflection;
using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <c>Assets/Developer/Verification/Integration/Fixtures/Geometry/Scale/Scale.unity</c> の球列がナノメートルからメガメートルまで
    /// 連続していること、および <c>ScaleSweepFlyThrough</c> による連続ズームが
    /// 正しく構成されていることの回帰テストです。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>ScaleSweepFlyThrough</c> と <c>LogicalCreateSphere</c> は Assembly-CSharp
    /// （asmdef 無し）のため、このテストアセンブリからは直接参照できません
    /// （循環参照になるため）。<see cref="CreateSphereTests"/> と同じ実行時解決パターンを
    /// 使います。
    /// </para>
    /// <para>
    /// シーンは<b>追加読み込み</b>します。EditMode テストランナーがアクティブシーンを
    /// 未保存の一時シーンへ差し替える既存の挙動（<c>[[editmode-test-static-leak]]</c>）は
    /// そのままに、Scale.unity だけを追加のシーンとして開き、検証後に必ず閉じます。
    /// </para>
    /// </remarks>
    [TestFixture]
    public sealed class ScaleSweepFlyThroughTests
    {
        private static readonly string ScenePath = "Assets/Developer/Verification/Integration/Fixtures/Geometry/Scale/Scale.unity";
        private const string CameraName = "1_Origin+Logical+Radial:Black:Camera";
        private const int ExpectedSphereCount = 55;
        private static readonly Omni.Logical.Scalar ExpectedGrowthRatio =
            Omni.Logical.ScalarField.FromString("2");
        private static readonly Omni.Logical.Scalar ExpectedStartNear =
            Omni.Logical.ScalarField.FromString("0.0000000004656612873077392578125"); // 2^-31 m
        private static readonly Omni.Logical.Scalar ExpectedEndNear =
            Omni.Logical.ScalarField.FromString("67108864"); // 2^26 m
        private static readonly Omni.Logical.Scalar ExpectedSmallestDiameter =
            Omni.Logical.ScalarField.FromString("0.000000000931322574615478515625"); // 2^-30 m
        private static readonly Omni.Logical.Scalar ExpectedLargestDiameter =
            Omni.Logical.ScalarField.FromString("16777216"); // 2^24 m

        private Scene m_Scene;
        private bool m_SceneLoaded;

        [TearDown]
        public void TearDown()
        {
            if (m_SceneLoaded && m_Scene.IsValid())
            {
                EditorSceneManager.CloseScene(m_Scene, true);
            }

            m_SceneLoaded = false;
        }

        [Test]
        public void SphereChain_IsContinuousFromNanometerToMegameter()
        {
            Transform root = OpenSceneAndFindSphereRoot();

            Assert.That(
                root.childCount, Is.EqualTo(ExpectedSphereCount),
                "球の個数が想定と異なります（Count設定か生成器のRegenerateを確認してください）。");

            Transform smallest = root.GetChild(0);
            Transform largest = root.GetChild(ExpectedSphereCount - 1);

            Assert.That(
                GetTransform(smallest).LocalScale.X,
                Is.EqualTo(ExpectedSmallestDiameter),
                "最小球の論理直径が2^-30mになっていません。");
            Assert.That(
                GetTransform(largest).LocalScale.X,
                Is.EqualTo(ExpectedLargestDiameter),
                "最大球の論理直径が2^24m（既存デモの上限）から変わっています。");

            // 成長率2が全区間で保たれていること（1箇所でも壊れると桁の連続性が崩れる）。
            for (int i = 0; i < root.childCount - 1; i++)
            {
                Omni.Logical.Scalar scaleA = GetTransform(root.GetChild(i)).LocalScale.X;
                Omni.Logical.Scalar scaleB = GetTransform(root.GetChild(i + 1)).LocalScale.X;
                bool multiplied = Omni.Logical.Scalar.TryMultiply(
                    scaleA, ExpectedGrowthRatio, out Omni.Logical.Scalar expectedScaleB);
                Assert.That(
                    multiplied, Is.True,
                    $"index {i} の論理直径に成長率2を適用できません。");
                Assert.That(
                    scaleB, Is.EqualTo(expectedScaleB),
                    $"index {i}→{i + 1} の論理直径比が2倍から外れています（連続性が途切れています）。");
            }

            // 論理距離も単調に伸びていること（隣接球が接する配置を維持）。
            for (int i = 0; i < root.childCount - 1; i++)
            {
                Omni.Logical.Scalar distanceA = GetTransform(root.GetChild(i)).LocalPosition.Z;
                Omni.Logical.Scalar distanceB = GetTransform(root.GetChild(i + 1)).LocalPosition.Z;
                Assert.That(distanceB, Is.GreaterThan(distanceA), $"index {i}→{i + 1} の論理距離");
            }
        }

        [Test]
        public void Camera_HasScaleSweepFlyThroughConfiguredAcrossTheFullRange()
        {
            Transform root = OpenSceneAndFindSphereRoot();
            GameObject cameraObject = root.parent.gameObject;

            Type sweepType = Type.GetType("ScaleSweepFlyThrough, Assembly-CSharp") ??
                throw new TypeLoadException("Assembly-CSharpにScaleSweepFlyThroughが見つかりません。");
            Component sweep = cameraObject.GetComponent(sweepType);
            Assert.That(sweep, Is.Not.Null, "カメラにScaleSweepFlyThroughが付いていません。");

            var driver = cameraObject.GetComponent<RadialCamera>();
            Assert.That(driver, Is.Not.Null, "カメラにRadialCameraが付いていません。");

            Omni.Logical.Scalar startNear = GetPrivateScalar(sweep, "startNear");
            Omni.Logical.Scalar endNear = GetPrivateScalar(sweep, "endNear");

            Assert.That(
                startNear, Is.EqualTo(ExpectedStartNear),
                "開始Nearのraw値が2^-31mから変わっています。");
            Assert.That(
                endNear, Is.EqualTo(ExpectedEndNear),
                "終了Nearのraw値が2^26mから変わっています。");
            Assert.That(
                startNear, Is.LessThan(ExpectedSmallestDiameter),
                "掃引の開始がScale.unityの最小球より奥から始まっています（最小球が見えません）。");
            Assert.That(
                endNear, Is.GreaterThan(ExpectedLargestDiameter),
                "掃引の終了がScale.unityの最大球より手前で終わっています（最大球まで届きません）。");
        }

        /// <summary>
        /// Scale.unity を追加読み込みし、カメラ配下の球列 Root を返します。
        /// </summary>
        private Transform OpenSceneAndFindSphereRoot()
        {
            m_Scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            m_SceneLoaded = m_Scene.IsValid();
            Assert.That(m_SceneLoaded, Is.True, $"{ScenePath} を開けません。");

            GameObject cameraObject = FindByName(m_Scene, CameraName);
            Assert.That(cameraObject, Is.Not.Null, $"カメラ「{CameraName}」が見つかりません。");

            Transform root = cameraObject.transform.Find("Root");
            Assert.That(root, Is.Not.Null, "カメラ配下にRootが見つかりません。");

            Type generatorType = OmniTestContractResolver.ResolveCreateSphereType("LogicalCreateSphere");
            Component generator = root.GetComponent(generatorType);
            Assert.That(generator, Is.Not.Null, "RootにOmni.Logical.CreateSphereが見つかりません。");
            MethodInfo regenerate = generatorType.GetMethod(
                "TryRegenerateNow", BindingFlags.Public | BindingFlags.Instance) ??
                throw new MissingMethodException(generatorType.FullName, "TryRegenerateNow");
            object[] arguments = { null };
            Assert.That(
                (bool)regenerate.Invoke(generator, arguments),
                Is.True,
                arguments[0] as string);
            return root;
        }

        /// <summary>
        /// Scale.unity の球が保持する空間正本を取得します。Unity Transformのfloat値ではなく
        /// LogicalTransformを検証することで、桁をまたぐScale列でもraw値の連続性を確認します。
        /// </summary>
        private static Omni.Logical.Transform GetTransform(Transform target)
        {
            Omni.Logical.Transform logicalTransform = target.GetComponent<Omni.Logical.Transform>();
            if (logicalTransform == null)
            {
                throw new AssertionException($"{target.name}にLogicalTransformがありません。");
            }

            return logicalTransform;
        }

        private static GameObject FindByName(Scene scene, string name)
        {
            foreach (GameObject rootObject in scene.GetRootGameObjects())
            {
                GameObject found = FindByNameRecursive(rootObject.transform, name);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private static GameObject FindByNameRecursive(Transform current, string name)
        {
            if (current.name == name)
            {
                return current.gameObject;
            }

            for (int i = 0; i < current.childCount; i++)
            {
                GameObject found = FindByNameRecursive(current.GetChild(i), name);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private static Omni.Logical.Scalar GetPrivateScalar(Component component, string fieldName)
        {
            FieldInfo field = component.GetType().GetField(
                fieldName, BindingFlags.NonPublic | BindingFlags.Instance) ??
                throw new MissingFieldException(component.GetType().FullName, fieldName);
            Assert.That(
                field.FieldType, Is.EqualTo(typeof(Omni.Logical.ScalarField)),
                $"{fieldName}はLogicalScalarFieldで保持する必要があります。");
            Omni.Logical.ScalarField value = (Omni.Logical.ScalarField)field.GetValue(component);
            return value;
        }
    }
}
