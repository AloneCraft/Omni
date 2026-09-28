using System.Collections;
using NUnit.Framework;
using Omni.Development.DotsRadial.Editor;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Rendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Unity.Transforms;

namespace Omni.Development.DotsRadial.Tests
{
    /// <summary>
    /// Research Baseと2D Laboratoryを編集時に直接開く操作で、Galleryだけが
    /// Editor Worldへ構築され、Scene切替時に前SceneのEntityが残らないことを確認します。
    /// </summary>
    public sealed class DotsRadialEditorPreviewLifetimeTests
    {
        private SceneSetup[] m_PreviousSceneSetup;
        private bool m_ChangedScene;

        [SetUp]
        public void SetUp()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            m_PreviousSceneSetup = EditorSceneManager.GetSceneManagerSetup();
            m_ChangedScene = false;
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Assert.That(SceneManager.GetSceneAt(index).isDirty, Is.False,
                    "編集中のSceneを差し替えるテストではdirtyなSceneを保存せず保護します。");
            }
        }

        [UnityTest]
        public IEnumerator DirectSceneOpen_BuildsBoundedEditorPreviewAndReleasesPriorScene()
        {
            DefaultWorldInitialization.DefaultLazyEditModeInitialize();
            m_ChangedScene = true;
            EditorSceneManager.OpenScene(
                DotsRadialSampleBuilder.ThreeDimensionalScenePath, OpenSceneMode.Single);
            DotsRadialBootstrap threeDimensional = null;
            for (int update = 0; update < 12; update++)
            {
                threeDimensional = FindInActiveScene<DotsRadialBootstrap>();
                if (threeDimensional != null && threeDimensional.EntityCount == 21)
                {
                    break;
                }
                yield return null;
            }

            Assert.That(threeDimensional, Is.Not.Null);
            Assert.That(threeDimensional.EntityCount, Is.EqualTo(21));
            Assert.That(threeDimensional.LoadEntityCount, Is.Zero);
            Assert.That(CountSampleLogicalPoseEntities(), Is.EqualTo(21),
                "Prefab prototypeを除き、3D Gallery 21件だけが実展示です。");
            AssertGalleryCullingProxiesReady();
            Assert.That(CountSceneGeometry(), Is.Zero);

            EditorSceneManager.OpenScene(
                DotsRadialSampleBuilder.TwoDimensionalScenePath, OpenSceneMode.Single);
            DotsRadial2DBootstrap twoDimensional = null;
            for (int update = 0; update < 12; update++)
            {
                twoDimensional = FindInActiveScene<DotsRadial2DBootstrap>();
                if (twoDimensional != null && twoDimensional.EntityCount == 5)
                {
                    break;
                }
                yield return null;
            }

            Assert.That(twoDimensional, Is.Not.Null);
            Assert.That(twoDimensional.EntityCount, Is.EqualTo(5));
            Assert.That(CountSampleLogicalPoseEntities(), Is.EqualTo(5),
                "Scene切替後は旧3D Galleryとprototypeを残しません。");
            Assert.That(CountSceneGeometry(), Is.Zero);
        }

        [UnityTest]
        public IEnumerator ResearchBase_EntitiesGraphicsContentBlocksLogarithmicSwitch()
        {
            // Omni 0.1 はEntities Graphicsの描画を対数レンダリングの対象にしません。
            // 実Entities検出器がEditor Worldの描画Entityを数え、切替前に拒否することを確認します。
            DefaultWorldInitialization.DefaultLazyEditModeInitialize();
            m_ChangedScene = true;
            EditorSceneManager.OpenScene(
                DotsRadialSampleBuilder.ThreeDimensionalScenePath, OpenSceneMode.Single);
            DotsRadialBootstrap bootstrap = null;
            for (int update = 0; update < 12; update++)
            {
                bootstrap = FindInActiveScene<DotsRadialBootstrap>();
                if (bootstrap != null && bootstrap.EntityCount == 21)
                {
                    break;
                }
                yield return null;
            }

            Assert.That(bootstrap, Is.Not.Null);
            Assert.That(bootstrap.EntitiesGraphicsShaderEntityCount, Is.GreaterThan(0));
            Assert.That(
                Omni.Editor.Build.OmniDotsRadialGuard.TryValidateLoadedScenesForRadial(
                    out string reason),
                Is.False);
            Assert.That(reason, Does.Contain("Entities Graphics"));
        }

        [Test]
        public void ExplicitEnsureAndRelease_BuildsOnlyBoundedPreviewAfterConfiguration()
        {
            DotsRadialCatalogAsset catalog =
                AssetDatabase.LoadAssetAtPath<DotsRadialCatalogAsset>(
                    DotsRadialSampleBuilder.CatalogPath);
            Assert.That(catalog, Is.Not.Null);

            m_ChangedScene = true;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            // Scene切替でEdit Mode Worldが再生成され得るため、Ownerを有効にする直前に確保します。
            DefaultWorldInitialization.DefaultLazyEditModeInitialize();
            Camera camera = new GameObject("Editor preview test camera").AddComponent<Camera>();

            GameObject threeDimensionalOwner = new("3D editor preview lifecycle test");
            DotsRadialBootstrap threeDimensional =
                threeDimensionalOwner.AddComponent<DotsRadialBootstrap>();
            Assert.That(threeDimensional.EntityCount, Is.Zero,
                "AddComponent時はカタログとCameraがまだ未設定です。");
            Assert.That(threeDimensional.ExplanationRevision, Is.Zero);
            Assert.That(threeDimensional.LastError, Is.Empty);

            // Untitled SceneはEditorWorldLifetimeの自動対象外です。保存サンプルSceneと
            // 同じEnsure経路を明示的に呼び、Stress初期値でもEdit中は負荷を作らないことを確認します。
            threeDimensional.Configure(catalog, camera, DotsRadialLoadPreset.SurveyStress);
            threeDimensional.EnsureEditorPreview();
            AssertGalleryPreview(threeDimensional, 1);
            AssertGalleryCullingProxiesReady();
            Assert.That(CountSampleLogicalPoseEntities(), Is.EqualTo(21));

            threeDimensional.ReleaseEditorPreview();
            Assert.That(threeDimensional.EntityCount, Is.Zero);
            Assert.That(CountSampleLogicalPoseEntities(), Is.Zero);
            threeDimensional.EnsureEditorPreview();
            AssertGalleryPreview(threeDimensional, 2);
            AssertGalleryCullingProxiesReady();
            Assert.That(CountSampleLogicalPoseEntities(), Is.EqualTo(21));

            threeDimensional.ReleaseEditorPreview();
            GameObject twoDimensionalOwner = new("2D editor preview lifecycle test");
            DotsRadial2DBootstrap twoDimensional =
                twoDimensionalOwner.AddComponent<DotsRadial2DBootstrap>();
            Assert.That(twoDimensional.EntityCount, Is.Zero);
            Assert.That(twoDimensional.ExplanationRevision, Is.Zero);
            Assert.That(twoDimensional.LastError, Is.Empty);

            twoDimensional.Configure(catalog, camera);
            twoDimensional.EnsureEditorPreview();
            AssertTwoDimensionalPreview(twoDimensional, 1);
            Assert.That(CountSampleLogicalPoseEntities(), Is.EqualTo(5));

            twoDimensional.ReleaseEditorPreview();
            Assert.That(twoDimensional.EntityCount, Is.Zero);
            Assert.That(CountSampleLogicalPoseEntities(), Is.Zero);
            twoDimensional.EnsureEditorPreview();
            AssertTwoDimensionalPreview(twoDimensional, 2);
            Assert.That(CountSampleLogicalPoseEntities(), Is.EqualTo(5));
        }

        [TestCase(false, false, false, true)]
        [TestCase(true, false, false, false)]
        [TestCase(false, true, false, false)]
        [TestCase(false, false, true, false)]
        public void InitialFrame_OnlyWhenNoExhibitVisibleAndNoInputOrManualMove(
            bool visible,
            bool navigationActive,
            bool viewChanged,
            bool expected)
        {
            Assert.That(
                DotsRadialSceneViewInitialFramer.ShouldFrameForTests(
                    visible, navigationActive, viewChanged),
                Is.EqualTo(expected));
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (m_ChangedScene && !EditorApplication.isPlayingOrWillChangePlaymode)
            {
                if (m_PreviousSceneSetup != null && m_PreviousSceneSetup.Length > 0 &&
                    !string.IsNullOrEmpty(m_PreviousSceneSetup[0].path))
                {
                    EditorSceneManager.RestoreSceneManagerSetup(m_PreviousSceneSetup);
                }
                else
                {
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                }
            }

            m_ChangedScene = false;
            yield return null;
        }

        private static T FindInActiveScene<T>() where T : Component
        {
            Scene scene = SceneManager.GetActiveScene();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                T result = root.GetComponentInChildren<T>(true);
                if (result != null)
                {
                    return result;
                }
            }

            return null;
        }

        private static int CountSampleLogicalPoseEntities()
        {
            World world = World.DefaultGameObjectInjectionWorld;
            Assert.That(world, Is.Not.Null);
            Assert.That(world.IsCreated, Is.True);
            using EntityQuery query = world.EntityManager.CreateEntityQuery(
                ComponentType.ReadOnly<DotsRadialLogicalPose>());
            return query.CalculateEntityCount();
        }

        private static void AssertGalleryPreview(DotsRadialBootstrap bootstrap, int revision)
        {
            Assert.That(bootstrap.EntityCount, Is.EqualTo(21));
            Assert.That(bootstrap.LoadEntityCount, Is.Zero);
            Assert.That(bootstrap.CurrentPreset, Is.EqualTo(DotsRadialLoadPreset.Gallery));
            Assert.That(bootstrap.ExplanationRevision, Is.EqualTo(revision),
                "Edit中にStressを作ってからGalleryへ戻す経路を許しません。");
            Assert.That(bootstrap.LastError, Is.Empty);
        }

        private static void AssertGalleryCullingProxiesReady()
        {
            World world = World.DefaultGameObjectInjectionWorld;
            Assert.That(world, Is.Not.Null);
            using EntityQuery query = world.EntityManager.CreateEntityQuery(
                ComponentType.ReadOnly<DotsRadialGalleryExhibit>(),
                ComponentType.ReadOnly<LocalToWorld>(),
                ComponentType.ReadOnly<RenderBounds>());
            using NativeArray<LocalToWorld> transforms =
                query.ToComponentDataArray<LocalToWorld>(Allocator.Temp);
            using NativeArray<RenderBounds> bounds =
                query.ToComponentDataArray<RenderBounds>(Allocator.Temp);
            Assert.That(transforms.Length, Is.EqualTo(9));

            for (int index = 0; index < transforms.Length; index++)
            {
                AABB worldBounds = AABB.Transform(
                    transforms[index].Value, bounds[index].Value);
                Assert.That(math.all(math.isfinite(transforms[index].Position)), Is.True);
                Assert.That(math.lengthsq(transforms[index].Position), Is.GreaterThan(1f),
                    "Edit ModeのGallery proxyが全件原点に留まるとEGがScene Viewで消えます。");
                Assert.That(math.all(math.isfinite(worldBounds.Extents)), Is.True);
                Assert.That(math.cmin(worldBounds.Extents),
                    Is.GreaterThanOrEqualTo(
                        DotsRadialPacketUtility.GalleryObservationWorldExtent - 1f));
            }
        }

        private static void AssertTwoDimensionalPreview(
            DotsRadial2DBootstrap bootstrap, int revision)
        {
            Assert.That(bootstrap.EntityCount, Is.EqualTo(5));
            Assert.That(bootstrap.ExplanationRevision, Is.EqualTo(revision));
            Assert.That(bootstrap.LastError, Is.Empty);
        }

        private static int CountSceneGeometry()
        {
            int count = 0;
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                count += root.GetComponentsInChildren<MeshRenderer>(true).Length;
                count += root.GetComponentsInChildren<SpriteRenderer>(true).Length;
                count += root.GetComponentsInChildren<Terrain>(true).Length;
            }

            return count;
        }
    }
}
