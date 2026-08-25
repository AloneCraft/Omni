using System;
using System.Reflection;
using NUnit.Framework;
using Omni;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <c>Assets/Scenes/Scale/Scale.unity</c> の球列がナノメートルからメガメートルまで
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
        private const string ScenePath = "Assets/Scenes/Scale/Scale.unity";
        private const string CameraName = "1_Origin+Logical+Radial:Black:Camera";
        private const int ExpectedSphereCount = 55;
        private const float ExpectedSmallestDiameter = 1f / (1 << 30); // 2^-30 m
        private const float ExpectedLargestDiameter = 1 << 24; // 2^24 m = 16,777,216 m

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
                smallest.localScale.x,
                Is.EqualTo(ExpectedSmallestDiameter).Within(ExpectedSmallestDiameter * 1.0e-5f),
                "最小球の直径が2^-30mになっていません。");
            Assert.That(
                largest.localScale.x,
                Is.EqualTo(ExpectedLargestDiameter).Within(ExpectedLargestDiameter * 1.0e-5f),
                "最大球の直径が2^24m（既存デモの上限）から変わっています。");

            // 成長率2が全区間で保たれていること（1箇所でも壊れると桁の連続性が崩れる）。
            for (int i = 0; i < root.childCount - 1; i++)
            {
                float ratio = root.GetChild(i + 1).localScale.x / root.GetChild(i).localScale.x;
                Assert.That(
                    ratio, Is.EqualTo(2f).Within(2f * 1.0e-4f),
                    $"index {i}→{i + 1} の直径比が2倍から外れています（連続性が途切れています）。");
            }

            // 距離も同じ比率で単調に伸びていること（隣接球が接する配置を維持）。
            for (int i = 0; i < root.childCount - 1; i++)
            {
                float distanceA = root.GetChild(i).localPosition.z;
                float distanceB = root.GetChild(i + 1).localPosition.z;
                Assert.That(distanceB, Is.GreaterThan(distanceA), $"index {i}→{i + 1} の距離");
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

            double startNear = GetPrivateDouble(sweep, "startLogicalNear");
            double endNear = GetPrivateDouble(sweep, "endLogicalNear");

            Assert.That(
                startNear, Is.LessThan((double)ExpectedSmallestDiameter),
                "掃引の開始がScale.unityの最小球より奥から始まっています（最小球が見えません）。");
            Assert.That(
                endNear, Is.GreaterThan((double)ExpectedLargestDiameter),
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
            return root;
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

        private static double GetPrivateDouble(Component component, string fieldName)
        {
            FieldInfo field = component.GetType().GetField(
                fieldName, BindingFlags.NonPublic | BindingFlags.Instance) ??
                throw new MissingFieldException(component.GetType().FullName, fieldName);
            return (double)field.GetValue(component);
        }
    }
}
