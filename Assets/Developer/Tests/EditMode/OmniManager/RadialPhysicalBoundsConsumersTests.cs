using System.Collections.Generic;
using NUnit.Framework;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.Viewport;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Radialは描画Cameraごとに <see cref="Renderer.bounds"/> を保守Boundsへ書き換えます。物理の位置関係を使う2つの機能
    /// （Scene Viewの視点復帰、選択輪郭の詳細度）が、その書き換えに左右されないことを、
    /// 範囲を物理から離した状態で検証します。
    /// </summary>
    public sealed class RadialPhysicalBoundsConsumersTests
    {
        private static readonly Bounds FarAway = new Bounds(new Vector3(0f, 800f, 0f), new Vector3(40f, 1f, 40f));

        private GameObject m_Camera;
        private GameObject m_Cube;
        private Scene m_Scene;

        [SetUp]
        public void SetUp()
        {
            // 保存済みSceneを持たない試験の実行では、追加の新規Sceneを作れないので、現在のSceneへ置いて後で消します。
            m_Scene = SceneManager.GetActiveScene();
            m_Camera = new GameObject("Test Camera", typeof(Camera));
            m_Camera.transform.position = new Vector3(0f, 0f, -20f);
            m_Camera.transform.rotation = Quaternion.identity;
            m_Cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            m_Cube.transform.position = new Vector3(3f, 0f, 0f);
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Camera != null) Object.DestroyImmediate(m_Camera);
            if (m_Cube != null) Object.DestroyImmediate(m_Cube);
        }

        [Test]
        public void SceneRecovery_SceneBoundsAreThePhysicalRangeEvenWhenRendererBoundsAreOverwritten()
        {
            m_Cube.GetComponent<MeshRenderer>().bounds = FarAway;

            Assert.That(OmniSceneViewSceneRecovery.TryBuildSceneBounds(
                m_Scene, out Bounds bounds, out List<Renderer> renderers), Is.True);
            Assert.That(renderers, Has.Count.GreaterThanOrEqualTo(1));
            Assert.That(bounds.center.y, Is.EqualTo(0f).Within(1e-3f),
                "The scene bounds must come from the Mesh, not from the overwritten Renderer.bounds.");
            Assert.That(bounds.center.x, Is.EqualTo(3f).Within(1e-3f));
        }

        [Test]
        public void SceneRecovery_VisibleWhenThePhysicalCubeIsInViewDespiteFarRendererBounds()
        {
            var renderer = m_Cube.GetComponent<MeshRenderer>();
            renderer.bounds = FarAway;

            Assert.That(OmniSceneViewSceneRecovery.HasVisibleSceneBounds(
                m_Camera.GetComponent<Camera>(), new List<Renderer> { renderer }), Is.True);
        }

        [Test]
        public void SceneRecovery_NotVisibleWhenThePhysicalCubeIsBehindDespiteBoundsCoveringTheCamera()
        {
            m_Cube.transform.position = new Vector3(0f, 0f, -200f); // 視点の真後ろ。
            var renderer = m_Cube.GetComponent<MeshRenderer>();
            renderer.bounds = new Bounds(m_Camera.transform.position + new Vector3(0f, 0f, 15f), Vector3.one * 60f);

            Assert.That(OmniSceneViewSceneRecovery.HasVisibleSceneBounds(
                m_Camera.GetComponent<Camera>(), new List<Renderer> { renderer }), Is.False,
                "A conservative Renderer.bounds that covers the view must not make a cube behind the camera visible.");
        }

        [Test]
        public void SelectionOutlineLod_DoesNotDependOnOverwrittenRendererBounds()
        {
            var renderer = m_Cube.GetComponent<MeshRenderer>();
            var camera = m_Camera.GetComponent<Camera>();
            int physical = HighDensitySelectionOutline.ResolveLodVertexLimit(camera, renderer);

            renderer.bounds = new Bounds(m_Cube.transform.position, Vector3.one * 5000f);
            int overwrittenHuge = HighDensitySelectionOutline.ResolveLodVertexLimit(camera, renderer);
            renderer.bounds = new Bounds(m_Cube.transform.position, Vector3.one * 0.0001f);
            int overwrittenTiny = HighDensitySelectionOutline.ResolveLodVertexLimit(camera, renderer);

            Assert.That(overwrittenHuge, Is.EqualTo(physical));
            Assert.That(overwrittenTiny, Is.EqualTo(physical));
        }
    }
}
