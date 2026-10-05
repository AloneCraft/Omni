using Omni.Editor.Viewport;
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewNavigation;
using UnityEditor;
using Unity.Mathematics;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 自前の選択輪郭（<see cref="OmniSelectionOutline"/>）のテストです。
    /// <para>
    /// この機能の存在理由は「Unity標準のオレンジ輪郭が一定距離で消える」ことでした。
    /// したがって固定すべき性質は見た目ではなく、<b>クリップ面に依存しないこと</b>と
    /// <b>巨大・遠方でも形が潰れないこと</b>の2点です。
    /// </para>
    /// </summary>
    [TestFixture]
    public sealed class OmniSelectionOutlineTests
    {
        private readonly List<GameObject> m_CreatedObjects = new();
        private readonly List<float3> m_Mapped = new();
        private readonly List<bool> m_Valid = new();

        [Test]
        public void HoverState_PinsDuringPanAndClearsAfterRelease()
        {
            SceneView view = ScriptableObject.CreateInstance<SceneView>();
            GameObject first = new("Hover first");
            GameObject second = new("Hover second");
            m_CreatedObjects.Add(first);
            m_CreatedObjects.Add(second);
            try
            {
                OmniSceneHover.Pin(view, first);
                OmniSceneHover.Clear(view);
                Assert.That(OmniSceneHover.TryGetTarget(view, out GameObject pinned), Is.True);
                Assert.That(pinned, Is.SameAs(first));

                OmniSceneHover.Pin(view, second);
                Assert.That(OmniSceneHover.TryGetTarget(view, out pinned), Is.True);
                Assert.That(pinned, Is.SameAs(second));

                OmniSceneHover.Unpin(view);
                OmniSceneHover.Clear(view);
                Assert.That(OmniSceneHover.TryGetTarget(view, out _), Is.False);
                Assert.That(
                    OmniSelectionOutline.HoverOutlineColor,
                    Is.EqualTo(new Color(0f, 1f, 1f, 1f)));
            }
            finally
            {
                OmniSceneHover.Remove(view);
                Object.DestroyImmediate(view);
            }
        }

        [Test]
        public void HoverDiagnosticOverride_IsExplicitAndRestorable()
        {
            bool initial=OmniSceneHover.IsRefreshSuppressedForDiagnostics;
            try
            {
                bool previous=OmniSceneHover.SetRefreshSuppressedForDiagnostics(true);
                Assert.That(previous,Is.EqualTo(initial));
                Assert.That(OmniSceneHover.IsRefreshSuppressedForDiagnostics,Is.True);
                previous=OmniSceneHover.SetRefreshSuppressedForDiagnostics(false);
                Assert.That(previous,Is.True);
                Assert.That(OmniSceneHover.IsRefreshSuppressedForDiagnostics,Is.False);
            }
            finally
            {
                OmniSceneHover.SetRefreshSuppressedForDiagnostics(initial);
            }
        }

        [Test]
        public void HoverComposite_FollowsVisibleMaskInsteadOfBoundingBox()
        {
            const int Size = 16;
            Color id = new(0.25f, 0f, 0f, 1f);
            Texture2D source = new(Size, Size, TextureFormat.RGBA32, false, true)
            {
                filterMode = FilterMode.Point,
            };
            Color[] pixels = new Color[Size * Size];
            for (int y = 4; y <= 11; y++)
            {
                for (int x = 4; x <= 6; x++)
                {
                    pixels[(y * Size) + x] = id;
                }
            }
            for (int y = 4; y <= 6; y++)
            {
                for (int x = 4; x <= 11; x++)
                {
                    pixels[(y * Size) + x] = id;
                }
            }
            source.SetPixels(pixels);
            source.Apply(false, false);

            Shader shader = Shader.Find("Hidden/Omni/HoverOutlineComposite");
            Assert.That(shader, Is.Not.Null);
            Material material = new(shader);
            RenderTexture output = RenderTexture.GetTemporary(
                Size, Size, 0, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.Linear);
            Texture2D readback = new(Size, Size, TextureFormat.RGBA32, false, true);
            RenderTexture previous = RenderTexture.active;
            try
            {
                material.SetVector("_OmniHoverTargetId", id);
                material.SetColor("_OmniHoverColor", Color.cyan);
                material.SetFloat("_OmniHoverRadiusPixels", 2f);
                RenderTexture.active = output;
                GL.Clear(false, true, Color.clear);
                Graphics.Blit(source, output, material);
                RenderTexture.active = output;
                readback.ReadPixels(new Rect(0, 0, Size, Size), 0, 0, false);
                readback.Apply(false, false);

                Color edge = readback.GetPixel(3, 9);
                Assert.That(edge.g, Is.GreaterThan(0.9f));
                Assert.That(edge.b, Is.GreaterThan(0.9f));
                Assert.That(edge.a, Is.GreaterThan(0.9f));
                Assert.That(readback.GetPixel(5, 9).a, Is.LessThan(0.1f));
                Assert.That(
                    readback.GetPixel(10, 10).a,
                    Is.LessThan(0.1f),
                    "L字マスクの凹部を境界ボックスとして囲んではいけません。");
                Assert.That(readback.GetPixel(15, 15).a, Is.LessThan(0.1f));
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(output);
                Object.DestroyImmediate(readback);
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(source);
            }
        }

        [TearDown]
        public void TearDown()
        {
            Selection.objects = Array.Empty<Object>();
            OmniSelectionOutline.RefreshSelectionCacheForTesting();
            for (int i = m_CreatedObjects.Count - 1; i >= 0; i--)
            {
                if (m_CreatedObjects[i] != null)
                {
                    Object.DestroyImmediate(m_CreatedObjects[i]);
                }
            }

            m_CreatedObjects.Clear();
            MeshSilhouetteEdgeCache.Clear();
        }

        /// <summary>選択が無い場合は標準設定を復元できるNone経路になります。</summary>
        [Test]
        public void SelectionOutlineOwnership_NoSelection_UsesNone()
        {
            Assert.That(
                OmniSelectionOutlineOwnership.ResolveRoute(
                    null, null, Array.Empty<Object>()),
                Is.EqualTo(OmniSelectionOutlineRoute.None));
        }

        /// <summary>通常MeshRendererを持つ純粋なGameObject／Component選択だけ自前輪郭にします。</summary>
        [Test]
        public void SelectionOutlineOwnership_PureGameObjectAndComponent_UsesOmniCustom()
        {
            var gameObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            gameObject.name = "OmniSelectionOutline ownership";
            m_CreatedObjects.Add(gameObject);
            Transform component = gameObject.transform;

            Assert.That(
                OmniSelectionOutlineOwnership.ResolveRoute(
                    gameObject, null, new Object[] { gameObject }),
                Is.EqualTo(OmniSelectionOutlineRoute.OmniCustom));
            Assert.That(
                OmniSelectionOutlineOwnership.ResolveRoute(
                    component, gameObject, new Object[] { component }),
                Is.EqualTo(OmniSelectionOutlineRoute.OmniCustom));
        }

        /// <summary>自前輪郭が描けない空ObjectやSpriteは標準輪郭を抑止しません。</summary>
        [Test]
        public void SelectionOutlineOwnership_UnsupportedRendererOrEmptyObject_UsesUnityNative()
        {
            var empty = new GameObject("Empty outline selection");
            var sprite = new GameObject("Sprite outline selection");
            sprite.AddComponent<SpriteRenderer>();
            m_CreatedObjects.Add(empty);
            m_CreatedObjects.Add(sprite);

            Assert.That(
                OmniSelectionOutlineOwnership.ResolveRoute(
                    empty, null, new Object[] { empty }),
                Is.EqualTo(OmniSelectionOutlineRoute.UnityNative));
            Assert.That(
                OmniSelectionOutlineOwnership.ResolveRoute(
                    sprite, null, new Object[] { sprite }),
                Is.EqualTo(OmniSelectionOutlineRoute.UnityNative));
        }

        /// <summary>Meshと未対応Rendererの混在選択はUnity標準へ一括で委ねます。</summary>
        [Test]
        public void SelectionOutlineOwnership_MeshWithSpriteChild_UsesUnityNative()
        {
            var root = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var sprite = new GameObject("Sprite child");
            sprite.transform.SetParent(root.transform);
            sprite.AddComponent<SpriteRenderer>();
            m_CreatedObjects.Add(root);

            Assert.That(
                OmniSelectionOutlineOwnership.ResolveRoute(
                    root, null, new Object[] { root }),
                Is.EqualTo(OmniSelectionOutlineRoute.UnityNative));
        }

        /// <summary>CPU輪郭が頂点を読めないMeshは標準Selection Passへ委ねます。</summary>
        [Test]
        public void SelectionOutlineOwnership_UnreadableMesh_UsesUnityNative()
        {
            var gameObject = new GameObject("Unreadable outline mesh");
            m_CreatedObjects.Add(gameObject);
            MeshFilter filter = gameObject.AddComponent<MeshFilter>();
            gameObject.AddComponent<MeshRenderer>();
            var mesh = new Mesh
            {
                vertices = new[]
                {
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up,
                },
                triangles = new[] { 0, 1, 2 },
            };
            filter.sharedMesh = mesh;
            try
            {
                mesh.UploadMeshData(true);
                Assert.That(mesh.isReadable, Is.False);
                Assert.That(
                    OmniSelectionOutlineOwnership.ResolveRoute(
                        gameObject, null, new Object[] { gameObject }),
                    Is.EqualTo(OmniSelectionOutlineRoute.UnityNative));
            }
            finally
            {
                filter.sharedMesh = null;
                Object.DestroyImmediate(mesh);
            }
        }

        /// <summary>Entity Proxy相当の非GameObject選択はUnity標準輪郭へ委ねます。</summary>
        [Test]
        public void SelectionOutlineOwnership_NonGameObjectActiveObjectOrContext_UsesUnityNative()
        {
            var gameObject = new GameObject("OmniSelectionOutline ownership context");
            m_CreatedObjects.Add(gameObject);
            SelectionOutlineProxyForTests proxy =
                ScriptableObject.CreateInstance<SelectionOutlineProxyForTests>();
            try
            {
                Assert.That(
                    OmniSelectionOutlineOwnership.ResolveRoute(
                        proxy, null, new Object[] { proxy }),
                    Is.EqualTo(OmniSelectionOutlineRoute.UnityNative));
                Assert.That(
                    OmniSelectionOutlineOwnership.ResolveRoute(
                        gameObject, proxy, new Object[] { gameObject }),
                    Is.EqualTo(OmniSelectionOutlineRoute.UnityNative));
            }
            finally
            {
                Object.DestroyImmediate(proxy);
            }
        }

        /// <summary>GameObjectと非GameObjectの混合選択では描画経路を混在させません。</summary>
        [Test]
        public void SelectionOutlineOwnership_MixedSelection_UsesUnityNative()
        {
            var gameObject = new GameObject("OmniSelectionOutline ownership mixed");
            m_CreatedObjects.Add(gameObject);
            SelectionOutlineProxyForTests proxy =
                ScriptableObject.CreateInstance<SelectionOutlineProxyForTests>();
            try
            {
                Assert.That(
                    OmniSelectionOutlineOwnership.ResolveRoute(
                        gameObject, null, new Object[] { gameObject, proxy }),
                    Is.EqualTo(OmniSelectionOutlineRoute.UnityNative));
            }
            finally
            {
                Object.DestroyImmediate(proxy);
            }
        }

        /// <summary>Omniが退避した標準輪郭設定はtrue／falseのどちらもそのまま復元します。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void SelectionOutlineSuppression_RestoresOriginalUserSetting(bool originalSetting)
        {
            Selection.objects = Array.Empty<Object>();
            OmniSelectionOutline.RefreshSelectionCacheForTesting();
            Assert.That(
                Omni.Logical.SceneViewViewportController
                    .TryGetSelectionOutlineSettingForTesting(out bool settingBeforeTest),
                Is.True,
                "Unity 6.6のAnnotationUtility.showSelectionOutline契約を確認できません。");
            try
            {
                Assert.That(
                    Omni.Logical.SceneViewViewportController
                        .TrySetSelectionOutlineSettingForTesting(originalSetting),
                    Is.True);
                Omni.Logical.SceneViewViewportController
                    .SetSelectionOutlineSuppressedForTesting(true);
                Assert.That(
                    Omni.Logical.SceneViewViewportController
                        .TryGetSelectionOutlineSettingForTesting(out bool suppressed),
                    Is.True);
                Assert.That(suppressed, Is.False);

                Omni.Logical.SceneViewViewportController
                    .SetSelectionOutlineSuppressedForTesting(false);
                Assert.That(
                    Omni.Logical.SceneViewViewportController
                        .TryGetSelectionOutlineSettingForTesting(out bool restoredAfterSelection),
                    Is.True);
                Assert.That(restoredAfterSelection, Is.EqualTo(originalSetting),
                    "Entity選択または選択解除へ切り替えた際に元設定を復元する必要があります。");

                Omni.Logical.SceneViewViewportController
                    .SetSelectionOutlineSuppressedForTesting(true);
                Omni.Logical.SceneViewViewportController.RestoreSelectionOutlineForTesting();
                Assert.That(
                    Omni.Logical.SceneViewViewportController
                        .TryGetSelectionOutlineSettingForTesting(out bool restoredForReload),
                    Is.True);
                Assert.That(restoredForReload, Is.EqualTo(originalSetting),
                    "Scene／Domain Reloadの終了処理でも元設定を復元する必要があります。");
            }
            finally
            {
                Omni.Logical.SceneViewViewportController.RestoreSelectionOutlineForTesting();
                Omni.Logical.SceneViewViewportController
                    .TrySetSelectionOutlineSettingForTesting(settingBeforeTest);
            }
        }

        /// <summary>Unity標準経路ではGameObjectが含まれていても自前描画キャッシュを空にします。</summary>
        [Test]
        public void SelectionOutlineOwnership_UnityNativeRoute_AbstainsFromCustomCache()
        {
            var gameObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            gameObject.name = "OmniSelectionOutline ownership cache";
            m_CreatedObjects.Add(gameObject);
            SelectionOutlineProxyForTests proxy =
                ScriptableObject.CreateInstance<SelectionOutlineProxyForTests>();
            try
            {
                Selection.objects = new Object[] { gameObject, proxy };
                OmniSelectionOutline.RefreshSelectionCacheForTesting();

                Assert.That(
                    OmniSelectionOutline.CurrentRoute,
                    Is.EqualTo(OmniSelectionOutlineRoute.UnityNative));
                Assert.That(
                    OmniSelectionOutlineOwnership.ShouldDrawCustomOutline,
                    Is.False);
                Assert.That(
                    OmniSelectionOutlineOwnership.ShouldSuppressNativeOutline,
                    Is.False);
                Assert.That(
                    OmniSelectionOutline.SelectedMeshFiltersForDrawing,
                    Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(proxy);
            }
        }

        /// <summary>比較表示もグローバル所有権に従い、混合選択では自前ハイライトを描きません。</summary>
        [Test]
        public void SelectionOutlineOwnership_ComparisonHighlight_AbstainsForMixedSelection()
        {
            var gameObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            gameObject.name = "OmniSelectionOutline comparison owner";
            m_CreatedObjects.Add(gameObject);
            SelectionOutlineProxyForTests proxy =
                ScriptableObject.CreateInstance<SelectionOutlineProxyForTests>();
            try
            {
                Selection.objects = new Object[] { gameObject };
                OmniSelectionOutline.RefreshSelectionCacheForTesting();
                Assert.That(
                    Omni.Logical.LinearReferenceMeshRenderer
                        .RefreshSelectedHighlightOwnersForTesting(),
                    Is.EqualTo(1),
                    "純粋なGameObject選択では従来の比較ハイライトを維持します。");

                Selection.objects = new Object[] { gameObject, proxy };
                OmniSelectionOutline.RefreshSelectionCacheForTesting();
                Assert.That(
                    Omni.Logical.LinearReferenceMeshRenderer
                        .RefreshSelectedHighlightOwnersForTesting(),
                    Is.Zero,
                    "混合選択ではUnity標準輪郭だけを描き、比較ハイライトを重ねません。");
            }
            finally
            {
                Object.DestroyImmediate(proxy);
            }
        }

        /// <summary>
        /// 論理1e28mの対象を、そこから1e12m離れて見たとき、Logical差分から得る
        /// float描画頂点が対象の広がりを保つことを固定します。
        /// </summary>
        [Test]
        public void CameraRelativeVertices_AtExtremeDistance_KeepObjectExtent()
        {
            Omni.Logical.Scalar objectX = Parse("1e28");
            Omni.Logical.Scalar diameter = Parse("5e11");
            Omni.Logical.Scalar viewingDistance = Parse("1e12");
            Omni.Logical.Position3 objectPosition = new Omni.Logical.Position3(
                new Omni.Logical.Vector3(objectX, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero));
            GameObject target = CreateCube(objectPosition, diameter);
            Omni.Logical.Position3 cameraPosition = CreateOffsetPosition(objectX, viewingDistance);

            Omni.Logical.Scalar half = Parse("0.5");
            Assert.That(Omni.Logical.Scalar.TryMultiply(diameter, half, out Omni.Logical.Scalar halfDiameter), Is.True);
            Assert.That(
                Omni.Logical.Scalar.TrySubtract(objectX, cameraPosition.Value.X, out Omni.Logical.Scalar centerRelativeX),
                Is.True);
            Assert.That(Omni.Logical.Scalar.TrySubtract(centerRelativeX, halfDiameter, out Omni.Logical.Scalar expectedMinimum), Is.True);
            Assert.That(Omni.Logical.Scalar.TryAdd(centerRelativeX, halfDiameter, out Omni.Logical.Scalar expectedMaximum), Is.True);
            Assert.That(expectedMinimum.TryToFloat(out float displayMinimum), Is.True);
            Assert.That(expectedMaximum.TryToFloat(out float displayMaximum), Is.True);
            Assert.That(diameter.TryToFloat(out float displayDiameter), Is.True);
            Assert.That(viewingDistance.TryToFloat(out float displayDistance), Is.True);
            Assert.That(
                OmniSelectionOutline.TryFillCameraRelativeVertices(
                    target, cameraPosition, RadialSettings.Default, false,
                    UnitCubeVertices(), m_Mapped, m_Valid),
                Is.True);

            float minX = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;
            for (int i = 0; i < m_Mapped.Count; i++)
            {
                Assert.That(m_Valid[i], Is.True, $"頂点 {i} が無効になりました。");
                Assert.That(math.all(math.isfinite(m_Mapped[i])), Is.True);
                minX = math.min(minX, m_Mapped[i].x);
                maxX = math.max(maxX, m_Mapped[i].x);
            }

            Assert.That(minX, Is.EqualTo(displayMinimum).Within(math.abs(displayMinimum) * 1.0e-5f));
            Assert.That(maxX, Is.EqualTo(displayMaximum).Within(math.abs(displayMaximum) * 1.0e-5f));
            Assert.That(maxX - minX, Is.EqualTo(displayDiameter).Within(displayDiameter * 1.0e-5f),
                "対象の広がりが失われています。Logical差分から描画座標を組めていません。");
            Assert.That(
                math.abs((minX + maxX) * 0.5f), Is.EqualTo(displayDistance)
                    .Within(displayDistance * 1.0e-5f));

            // 対照: 同じ量を絶対float座標へ戻すと、直径ぶんの差が完全に消えます。
            float objectXFloat = 1.0e29f;
            Assert.That(
                objectXFloat + (displayDiameter * 0.5f),
                Is.EqualTo(objectXFloat - (displayDiameter * 0.5f)));
        }

        /// <summary>
        /// Logical（Q95.96）の1～8量子しかない球でも、輪郭頂点がGPU本体と同じ
        /// mantissa/exponent経路を通ることを固定します。
        /// </summary>
        [TestCase("0.000000000000000000000000000012621774483536188886587657044524579674771302961744368076324462890625", "0.00000000000000000000000000002524354896707237777317531408904915934954260592348873615264892578125")]
        [TestCase("0.00000000000000000000000000002524354896707237777317531408904915934954260592348873615264892578125", "0.0000000000000000000000000000504870979341447555463506281780983186990852118469774723052978515625")]
        [TestCase("0.0000000000000000000000000000504870979341447555463506281780983186990852118469774723052978515625", "0.000000000000000000000000000088352421384753322206113599311672057723399120732210576534271240234375")]
        [TestCase("0.000000000000000000000000000100974195868289511092701256356196637398170423693954944610595703125", "0.000000000000000000000000000164083068285970455525639541578819535772026938502676784992218017578125")]
        public void MinimumQuantumSphereRadialVertices_MatchGpuMantissaExponentPath(
            string diameterText,
            string distanceText)
        {
            Omni.Logical.Scalar diameter = Parse(diameterText);
            Omni.Logical.Scalar distance = Parse(distanceText);
            Omni.Logical.Position3 objectPosition = new(
                new Omni.Logical.Vector3(
                    Omni.Logical.Scalar.Zero,
                    Omni.Logical.Scalar.Zero,
                    distance));
            GameObject target = CreateSphere(objectPosition, diameter);
            Vector3[] vertices = target.GetComponent<MeshFilter>().sharedMesh.vertices;
            Omni.Logical.Position3 cameraPosition = Omni.Logical.Position3.Zero;
            // Q95.32（量子 2^-32）のころの log2(M) = 25 と同じ写像の位置になるよう、量子が 2^-64 倍になった分だけ M を 2^64 倍にします。
            var curve = new RadialSettings(25.0f + 64.0f);

            Assert.That(
                OmniSelectionOutline.TryFillCameraRelativeVertices(
                    target, cameraPosition, curve, true,
                    vertices, m_Mapped, m_Valid),
                Is.True);
            Assert.That(
                Omni.Logical.RenderPose.TryResolve(
                    target.transform, out Omni.Logical.RenderPose pose),
                Is.True);
            Assert.That(
                Omni.Rendering.Radial.DrawTransform.TryCreate(
                    cameraPosition, in pose,
                    out Omni.Rendering.Radial.DrawTransform gpu),
                Is.True);

            AssertVerticesMatchGpuPacket(vertices, in gpu);
        }

        /// <summary>
        /// far clip plane を大きく超える距離の点でも投影が成功することを固定します。
        /// </summary>
        /// <remarks>
        /// これが「距離無制限」の実体です。3Dの <c>Handles</c> で描くとカメラのクリップ面で
        /// 切られますが、GUI座標へ落とす経路は同次座標wだけを見てz範囲を見ません。
        /// </remarks>
        [Test]
        public void Projection_IgnoresFarClipPlane()
        {
            Camera camera = CreateCamera();
            var guiRect = new Rect(0.0f, 0.0f, 800.0f, 600.0f);

            Assert.That(camera.farClipPlane, Is.EqualTo(10000f));
            Assert.That(
                OmniEditorSpatialBoundary.TryProjectCameraRelativePoint(
                    camera, guiRect, new float3(0f, 0f, 1.0e12f), out Vector2 gui,
                    out float depth),
                Is.True,
                "far clip plane の外側で投影が失敗しました。");

            Assert.That(gui.x, Is.EqualTo(400.0f).Within(0.5f));
            Assert.That(gui.y, Is.EqualTo(300.0f).Within(0.5f));
            Assert.That(depth, Is.EqualTo(1.0e12f).Within(1.0e6f));
        }

        [Test]
        public void Projection_RejectsPointsBehindCamera()
        {
            Camera camera = CreateCamera();
            var guiRect = new Rect(0.0f, 0.0f, 800.0f, 600.0f);

            Assert.That(
                OmniEditorSpatialBoundary.TryProjectCameraRelativePoint(
                    camera, guiRect, new float3(0f, 0f, -100f), out Vector2 _, out float _),
                Is.False);
        }

        /// <summary>対数表示の頂点が <see cref="RadialSettings.TryMap"/> の出力と一致することを固定します。</summary>
        [Test]
        public void RadialVertices_MatchCurveTryMap()
        {
            var curve = new RadialSettings(0f);
            Omni.Logical.Scalar centerX = Parse("1000");
            Omni.Logical.Scalar scale = Parse("2");
            GameObject target = CreateCube(
                new Omni.Logical.Position3(new Omni.Logical.Vector3(centerX, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero)),
                scale);
            Omni.Logical.Position3 cameraPosition = CreatePosition("0", "0", "0");
            Vector3[] localVertices = UnitCubeVertices();

            Assert.That(
                OmniSelectionOutline.TryFillCameraRelativeVertices(
                    target, cameraPosition, curve, true, localVertices, m_Mapped, m_Valid),
                Is.True);

            for (int i = 0; i < localVertices.Length; i++)
            {
                Vector3 local = localVertices[i];
                Assert.That(
                    Omni.Logical.Vector3.TryFromFloat3(
                        new float3(local.x, local.y, local.z), out Omni.Logical.Vector3 localValue),
                    Is.True);
                Assert.That(Omni.Logical.Vector3.TryScale(localValue, scale, out Omni.Logical.Vector3 scaled), Is.True);
                Assert.That(Omni.Logical.Scalar.TryAdd(centerX, scaled.X, out Omni.Logical.Scalar x), Is.True);
                Omni.Logical.Vector3 relative = new Omni.Logical.Vector3(x, scaled.Y, scaled.Z);
                Assert.That(curve.TryMap(relative, out float3 expected), Is.True);
                Assert.That(m_Valid[i], Is.True);
                Assert.That(m_Mapped[i].x, Is.EqualTo(expected.x).Within(1.0e-4f));
                Assert.That(m_Mapped[i].y, Is.EqualTo(expected.y).Within(1.0e-4f));
                Assert.That(m_Mapped[i].z, Is.EqualTo(expected.z).Within(1.0e-4f));
            }
        }
        /// <summary>
        /// 通常Transform対象でもGPU本体と独自輪郭が同じカメラ相対変換を使うことを、
        /// mantissa/exponentをfloat境界で復元して固定します。
        /// </summary>
        [Test]
        public void TransformOnly_RadialTransformAndOutlineUseSameCameraRelativeTransform()
        {
            var target = new GameObject("OmniSelectionOutlineTests TransformOnly");
            m_CreatedObjects.Add(target);
            target.transform.position = new Vector3(120.0f, 30.0f, -4.0f);
            target.transform.rotation = Quaternion.Euler(10.0f, 25.0f, 40.0f);
            target.transform.localScale = new Vector3(2.0f, 3.0f, 4.0f);

            Assert.That(
                Omni.Logical.Position3.TryFromFloat3(
                    new float3(20f, 5f, -1f), out Omni.Logical.Position3 cameraPosition),
                Is.True);
            Vector3[] vertices = { new Vector3(0.25f, -0.5f, 0.75f) };

            Assert.That(
                OmniSelectionOutline.TryFillCameraRelativeVertices(
                    target, cameraPosition, RadialSettings.Default, false,
                    vertices, m_Mapped, m_Valid),
                Is.True);
            Assert.That(
                Omni.Logical.RenderPose.TryResolve(target.transform, out Omni.Logical.RenderPose pose),
                Is.True);
            Assert.That(
                Omni.Rendering.Radial.DrawTransform.TryCreate(cameraPosition, in pose, out Omni.Rendering.Radial.DrawTransform gpu),
                Is.True);

            float positionScale = Mathf.Pow(2f, gpu.RelativePositionExponent);
            float basisScale = Mathf.Pow(2f, gpu.BasisExponent);
            Vector3 local = vertices[0];
            float3 localValue = new float3(local.x, local.y, local.z);
            float3 positionMantissa = new float3(
                gpu.RelativePositionMantissa.x,
                gpu.RelativePositionMantissa.y,
                gpu.RelativePositionMantissa.z);
            float3 expected = positionMantissa * positionScale +
                new float3(
                    math.dot(new float3(gpu.BasisRow0.x, gpu.BasisRow0.y, gpu.BasisRow0.z), localValue),
                    math.dot(new float3(gpu.BasisRow1.x, gpu.BasisRow1.y, gpu.BasisRow1.z), localValue),
                    math.dot(new float3(gpu.BasisRow2.x, gpu.BasisRow2.y, gpu.BasisRow2.z), localValue)) *
                basisScale;

            Assert.That(m_Valid[0], Is.True);
            Assert.That(m_Mapped[0].x, Is.EqualTo(expected.x).Within(1.0e-4f));
            Assert.That(m_Mapped[0].y, Is.EqualTo(expected.y).Within(1.0e-4f));
            Assert.That(m_Mapped[0].z, Is.EqualTo(expected.z).Within(1.0e-4f));
            Assert.That(target.GetComponent<Omni.Logical.Transform>(), Is.Null);
        }

        /// <summary>親を選択した場合は有効な子の通常MeshFilterも輪郭対象に含めます。</summary>
        [Test]
        public void GetSelectionMeshFilters_IncludesActiveTransformOnlyChild()
        {
            var parent=new GameObject("OmniSelectionOutlineTests Parent");
            m_CreatedObjects.Add(parent);
            var child=new GameObject("OmniSelectionOutlineTests Child");
            child.transform.SetParent(parent.transform,false);
            MeshFilter expected=child.AddComponent<MeshFilter>();
            var inactive=new GameObject("OmniSelectionOutlineTests InactiveChild");
            inactive.transform.SetParent(parent.transform,false);
            inactive.AddComponent<MeshFilter>();
            inactive.SetActive(false);

            MeshFilter[] filters=OmniSelectionOutline.GetSelectionMeshFilters(parent);

            Assert.That(filters,Has.Length.EqualTo(1));
            Assert.That(filters[0],Is.SameAs(expected));
            Assert.That(parent.GetComponent<Omni.Logical.Transform>(),Is.Null);
            Assert.That(child.GetComponent<Omni.Logical.Transform>(),Is.Null);
        }

        /// <summary>
        /// Scene ViewのRepaint側が選択対象を読むだけでは、Hierarchyの再走査を行わないことを
        /// 固定します。約4,000 RendererのSceneでこれが毎Repaintへ戻ると、選択操作と描画の
        /// 両方が再び重くなるためです。
        /// </summary>
        [Test]
        public void SelectedMeshFilterCache_OneHundredDrawReads_DoNotRescanHierarchy()
        {
            var parent = new GameObject("OmniSelectionOutlineTests CachedParent");
            m_CreatedObjects.Add(parent);
            var child = GameObject.CreatePrimitive(PrimitiveType.Cube);
            child.name = "OmniSelectionOutlineTests CachedChild";
            child.transform.SetParent(parent.transform, false);
            MeshFilter expected = child.GetComponent<MeshFilter>();

            // selectionChangedの購読を持つ静的コンストラクタを先に確実に実行します。
            // 未初期化の型へSelection変更を先行させると、その最初の通知だけは購読前なので
            // テストがEditorの起動順に依存してしまいます。
            _ = OmniSelectionOutline.SelectionCacheRevisionForTesting;
            Selection.activeGameObject = parent;
            // EditMode Test RunnerではselectionChangedの同期発火が保証されないため、ここでは
            // 通知先と同じ更新入口を明示的に呼び、Repaint側の不変条件だけを測定します。
            OmniSelectionOutline.RefreshSelectionCacheForTesting();
            int revisionAfterSelection = OmniSelectionOutline.SelectionCacheRevisionForTesting;

            for (int i = 0; i < 100; i++)
            {
                IReadOnlyList<MeshFilter> cached =
                    OmniSelectionOutline.SelectedMeshFiltersForDrawing;
                Assert.That(cached, Has.Count.EqualTo(1));
                Assert.That(cached[0], Is.SameAs(expected));
            }

            Assert.That(
                OmniSelectionOutline.SelectionCacheRevisionForTesting,
                Is.EqualTo(revisionAfterSelection),
                "Repaint側の参照だけで選択Hierarchyが再走査されました。");

            Selection.objects = Array.Empty<Object>();
            OmniSelectionOutline.RefreshSelectionCacheForTesting();
            Assert.That(
                OmniSelectionOutline.SelectionCacheRevisionForTesting,
                Is.GreaterThan(revisionAfterSelection),
                "実際の選択変更ではキャッシュが無効化される必要があります。");
        }

        /// <summary>
        /// 辺トポロジーの抽出（<see cref="MeshSilhouetteEdgeCache"/>）の回帰です。
        /// </summary>
        [Test]
        public void HighDensityOutline_ProjectsSegmentsForDenseMesh()
        {
            const int columns = 201;
            const int rows = 101;
            var vertices = new Vector3[columns * rows];
            for (int y = 0; y < rows; y++)
            {
                float v = (float)y / (rows - 1);
                for (int x = 0; x < columns; x++)
                {
                    float u = (float)x / (columns - 1);
                    vertices[y * columns + x] = new Vector3(
                        (u - 0.5f) * 2.0f, (v - 0.5f) * 2.0f, 5.0f);
                }
            }

            var triangles = new int[(columns - 1) * (rows - 1) * 6];
            Assert.That(vertices.Length, Is.GreaterThan(20000));
            int triangleIndex = 0;
            for (int y = 0; y < rows - 1; y++)
            {
                for (int x = 0; x < columns - 1; x++)
                {
                    int current = y * columns + x;
                    int next = current + columns;
                    triangles[triangleIndex++] = current;
                    triangles[triangleIndex++] = next;
                    triangles[triangleIndex++] = current + 1;
                    triangles[triangleIndex++] = current + 1;
                    triangles[triangleIndex++] = next;
                    triangles[triangleIndex++] = next + 1;
                }
            }

            Mesh mesh = new Mesh();
            mesh.vertices = vertices;
            mesh.triangles = triangles;
            var owner = new GameObject();
            m_CreatedObjects.Add(owner);
            Camera camera = CreateCamera();
            Omni.Logical.Position3 cameraPosition = Omni.Logical.Position3.Zero;
            Assert.That(Omni.Logical.RenderPose.TryResolve(owner.transform, out Omni.Logical.RenderPose pose), Is.True);
            try
            {
                Assert.That(
                    HighDensitySelectionOutline.TryBuildProjectedOutlineStatsForTesting(
                        mesh, 1024, camera, new Rect(0.0f, 0.0f, 800.0f, 600.0f),
                        in pose, in cameraPosition, RadialSettings.Default, true,
                        out int segmentCount, out Rect bounds),
                    Is.True);
                Assert.That(segmentCount, Is.GreaterThan(0));
                Assert.That(bounds.width, Is.GreaterThan(0.0f));
                Assert.That(bounds.height, Is.GreaterThan(0.0f));
                Assert.That(bounds.Overlaps(new Rect(0.0f, 0.0f, 800.0f, 600.0f)), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void BrgOwnedRenderer_RemainsEligibleForSelectionOutline()
        {
            var target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            RadialRendererSuppressionLease lease = default;
            try
            {
                MeshFilter filter = target.GetComponent<MeshFilter>();
                Renderer renderer = target.GetComponent<Renderer>();
                lease = RadialRendererSuppressionRegistry.AcquirePersistent(renderer);

                Assert.That(renderer.forceRenderingOff, Is.True);
                Assert.That(OmniSelectionOutline.IsVisibleForTesting(filter), Is.True);
            }
            finally
            {
                RadialRendererSuppressionRegistry.ReleasePersistent(in lease);
                Object.DestroyImmediate(target);
            }
        }

        /// <summary>辺トポロジーの抽出（MeshSilhouetteEdgeCache）の回帰です。</summary>
        [Test]
        public void MeshSilhouetteEdgeCache_GetOrCache()
        {
            {
                // 三角形2つが1辺を共有する四角形。辺は 3+3-1 = 5 本になります。
                Vector3[] vertices =
                {
                    new(0.0f, 0.0f, 0.0f),
                    new(1.0f, 0.0f, 0.0f),
                    new(1.0f, 1.0f, 0.0f),
                    new(0.0f, 1.0f, 0.0f),
                };
                int[] triangles = { 0, 1, 2, 0, 2, 3 };
                var mesh = new Mesh { vertices = vertices };
                mesh.triangles = triangles;

                SilhouetteEdge[] edges =
                    MeshSilhouetteEdgeCache.GetOrCache(mesh, vertices, triangles);
                Assert.That(edges.Length, Is.EqualTo(5));

                int shared = 0;
                for (int i = 0; i < edges.Length; i++)
                {
                    if (edges[i].TriangleB >= 0)
                    {
                        shared++;
                        // 共有辺は 0-2。両側の三角形が別であることまで見ます。
                        Assert.That(edges[i].VertexA, Is.EqualTo(0));
                        Assert.That(edges[i].VertexB, Is.EqualTo(2));
                        Assert.That(edges[i].TriangleA, Is.Not.EqualTo(edges[i].TriangleB));
                    }
                }

                Assert.That(shared, Is.EqualTo(1), "共有辺は1本だけのはずです。");
                Object.DestroyImmediate(mesh);
            }
            {
                // UV継ぎ目の再現。位置は同じでインデックスだけ別の頂点で辺を共有させます。
                // インデックスで同一視すると継ぎ目が境界辺（＝無条件に描く辺）になり、
                // 球の内側に偽の線が大量に出て「輪郭ではなくワイヤーフレーム」に見えます。
                Vector3[] vertices =
                {
                    new(0.0f, 0.0f, 0.0f),
                    new(1.0f, 0.0f, 0.0f),
                    new(1.0f, 1.0f, 0.0f),
                    new(0.0f, 0.0f, 0.0f),   // 頂点0の複製（継ぎ目）
                    new(1.0f, 1.0f, 0.0f),   // 頂点2の複製（継ぎ目）
                    new(0.0f, 1.0f, 0.0f),
                };
                int[] triangles = { 0, 1, 2, 3, 4, 5 };
                var mesh = new Mesh { vertices = vertices };
                mesh.triangles = triangles;

                SilhouetteEdge[] edges =
                    MeshSilhouetteEdgeCache.GetOrCache(mesh, vertices, triangles);

                int boundary = 0;
                int shared = 0;
                for (int i = 0; i < edges.Length; i++)
                {
                    if (edges[i].TriangleB < 0)
                    {
                        boundary++;
                    }
                    else
                    {
                        shared++;
                    }
                }

                Assert.That(shared, Is.EqualTo(1),
                    "位置が同じ継ぎ目の辺が共有辺として認識されていません。");
                Assert.That(boundary, Is.EqualTo(4), "外周4辺だけが境界辺のはずです。");
                Object.DestroyImmediate(mesh);
            }
            {
                // 同じMeshを2回問い合わせたら同じ配列が返る（キャッシュが効いている）。
                Vector3[] vertices = UnitCubeVertices();
                int[] triangles = { 0, 1, 2 };
                var mesh = new Mesh { vertices = vertices };
                mesh.triangles = triangles;

                SilhouetteEdge[] first =
                    MeshSilhouetteEdgeCache.GetOrCache(mesh, vertices, triangles);
                SilhouetteEdge[] second =
                    MeshSilhouetteEdgeCache.GetOrCache(mesh, vertices, triangles);
                Assert.That(second, Is.SameAs(first));
                Object.DestroyImmediate(mesh);
            }
            {
                // nullは空配列。呼び出し側でnullチェックを重ねなくて済むようにします。
                Assert.That(MeshSilhouetteEdgeCache.GetOrCache(null, null, null), Is.Empty);
            }
        }

        /// <summary>
        /// 閉じたメッシュ（Unity標準のSphere）に境界辺が1本も無いことを固定します。
        /// </summary>
        /// <remarks>
        /// これが崩れると、境界辺は無条件に描かれる規則のせいで内側に線が大量に出ます。
        /// 実測では Unity の Sphere（515頂点・768三角形）で偽の境界辺が252本生まれ、
        /// 本来のシルエット35本を埋もれさせていました。
        /// </remarks>
        [Test]
        public void MeshSilhouetteEdgeCache_ClosedMesh_HasNoBoundaryEdges()
        {
            GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            m_CreatedObjects.Add(sphere);

            Mesh mesh = sphere.GetComponent<MeshFilter>().sharedMesh;
            Vector3[] vertices = mesh.vertices;
            int[] triangles = mesh.triangles;

            SilhouetteEdge[] edges = MeshSilhouetteEdgeCache.GetOrCache(mesh, vertices, triangles);

            int boundary = 0;
            for (int i = 0; i < edges.Length; i++)
            {
                if (edges[i].TriangleB < 0)
                {
                    boundary++;
                }
            }

            Assert.That(boundary, Is.EqualTo(0),
                $"閉じた球に境界辺が {boundary} 本あります（UV継ぎ目が溶接されていません）。");

            // 溶接後の辺数はオイラーの多面体定理どおり 3F/2 になります。
            Assert.That(edges.Length, Is.EqualTo(triangles.Length / 2));
        }

        /// <summary>
        /// 環境設定の選択色が「アルファ0」でも、線として見える色になることを固定します。
        /// </summary>
        /// <remarks>
        /// <c>SceneView.selectedOutlineColor</c> の既定値は <c>RGBA(1, 0.4, 0, 0)</c> です。
        /// アルファは Unity 内部では輪郭の内側を塗る不透明度として使われ、線は不透明に
        /// 描かれます。これを線色へそのまま渡すと完全に透明になり、投影も辺の抽出も
        /// 正しく動いているのに 1 ピクセルも表示されません（実際にこの状態になりました）。
        /// </remarks>
        [Test]
        public void ResolveOutlineColor()
        {
            {
                // Unity既定（アルファ0）。色相は保ったまま不透明にする。
                Color resolved = OmniSelectionOutline.ResolveOutlineColor(
                    new Color(1.0f, 0.4f, 0.0f, 0.0f));
                Assert.That(resolved.a, Is.EqualTo(1.0f));
                Assert.That(resolved.r, Is.EqualTo(1.0f));
                Assert.That(resolved.g, Is.EqualTo(0.4f));
                Assert.That(resolved.b, Is.EqualTo(0.0f));
            }
            {
                // ユーザーが不透明度を設定していればそれを尊重する。
                Color resolved = OmniSelectionOutline.ResolveOutlineColor(
                    new Color(0.2f, 0.6f, 1.0f, 0.5f));
                Assert.That(resolved.a, Is.EqualTo(0.5f));
                Assert.That(resolved.r, Is.EqualTo(0.2f));
            }
            {
                // 色が実質未設定なら既定のオレンジへ落とす（黒い線は背景に溶けるため）。
                Color resolved = OmniSelectionOutline.ResolveOutlineColor(
                    new Color(0.0f, 0.0f, 0.0f, 0.0f));
                Assert.That(resolved.a, Is.EqualTo(1.0f));
                Assert.That(resolved.r, Is.GreaterThan(0.0f));
            }
        }

        [Test]
        public void ProjectedBoundsFallback_IgnoresInvalidPointsAndPreservesExtent()
        {
            var projected = new List<Vector2>
            {
                new(10.0f, 20.0f),
                new(70.0f, 80.0f),
                new(float.NaN, 50.0f),
                new(-500.0f, -500.0f),
            };
            var valid = new List<bool> { true, true, true, false };

            Assert.That(
                OmniSelectionOutline.TryGetProjectedBounds(
                    projected, valid, out Rect bounds),
                Is.True);
            Assert.That(bounds.xMin, Is.EqualTo(10.0f));
            Assert.That(bounds.yMin, Is.EqualTo(20.0f));
            Assert.That(bounds.xMax, Is.EqualTo(70.0f));
            Assert.That(bounds.yMax, Is.EqualTo(80.0f));
        }

        [Test]
        public void ProjectedBoundsFallback_RejectsPointAndLineDegeneracy()
        {
            Assert.That(
                OmniSelectionOutline.TryGetProjectedBounds(
                    new[] { new Vector2(10.0f, 20.0f) },
                    new[] { true },
                    out _),
                Is.False);
            Assert.That(
                OmniSelectionOutline.TryGetProjectedBounds(
                    new[]
                    {
                        new Vector2(10.0f, 20.0f),
                        new Vector2(10.0f, 80.0f),
                    },
                    new[] { true, true },
                    out _),
                Is.False);
        }

        /// <summary>
        /// 純粋なGameObject選択では表示方式を問わず標準輪郭を抑制し、非GameObject選択では
        /// Unity標準Selection Passへ戻すことを固定します。
        /// </summary>
        [Test]
        public void ShouldSuppressSelectionOutline()
        {
            var selected = GameObject.CreatePrimitive(PrimitiveType.Cube);
            selected.name = "OmniSelectionOutline suppression owner";
            m_CreatedObjects.Add(selected);
            Selection.activeGameObject = selected;
            OmniSelectionOutline.RefreshSelectionCacheForTesting();

            // Perspective は標準モードでも抑制する（自前輪郭と二重にしないため）。
            Camera camera = CreateCamera();
            Assert.That(
                Omni.Logical.SceneViewViewportController.ShouldSuppressSelectionOutline(camera),
                Is.True);

            // Orthographic も自前輪郭を描くため、Unity標準は二重表示を避けて抑制する。
            camera = CreateCamera();
            camera.orthographic = true;
            Assert.That(
                Omni.Logical.SceneViewViewportController.ShouldSuppressSelectionOutline(camera),
                Is.True);

            SelectionOutlineProxyForTests proxy =
                ScriptableObject.CreateInstance<SelectionOutlineProxyForTests>();
            try
            {
                Selection.activeObject = proxy;
                OmniSelectionOutline.RefreshSelectionCacheForTesting();
                Assert.That(
                    Omni.Logical.SceneViewViewportController.ShouldSuppressSelectionOutline(camera),
                    Is.False,
                    "非GameObject選択ではUnity標準輪郭が所有者です。");
                Assert.That(
                    Omni.Logical.SceneViewViewportController.ShouldSuppressSelectionOutline(
                        (Camera)null),
                    Is.False);
            }
            finally
            {
                Object.DestroyImmediate(proxy);
            }
        }

        /// <summary>
        /// Repaintイベント処理中にカメラ文脈が未生成でも、次の再描画を一度だけ
        /// 許可し、失敗のたびに再描画を連鎖させないことを固定します。
        /// </summary>
        [TestCase(false, false, true)]
        [TestCase(false, true, false)]
        [TestCase(true, false, false)]
        [TestCase(true, true, false)]
        public void HighDensitySelectionOutline_CameraContextRepaint_IsOneShot(
            bool cameraContextResolved,
            bool repaintAlreadyRequested,
            bool expected)
        {
            Assert.That(
                HighDensitySelectionOutline.ShouldRequestCameraContextRepaint(
                    cameraContextResolved, repaintAlreadyRequested),
                Is.EqualTo(expected));
        }

        /// <summary>
        /// TextMeshProのラベル（実体側の<c>SphereLabelBillboard</c>付き）は輪郭描画から除外され、
        /// 通常のメッシュは除外されないことを固定します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// TextMeshProのメッシュは文字ごとに独立した四角ポリゴンで頂点を共有しないため、
        /// 境界辺の判定（隣接三角形が1つしかない辺は輪郭）が全文字の全辺に当たり、
        /// 文字数ぶんのバラバラな四角として描かれてしまいます（実機確認で判明）。
        /// </para>
        /// <para>
        /// 実体の<c>SphereLabelBillboard</c>は<c>Assets/Development/Tests/Harness/LegacyRuntime/</c>（既定Assembly-CSharp）側の
        /// 型で、asmdef側の本テストアセンブリからは参照できません。
        /// <see cref="OmniSelectionOutline.ShouldSkipTarget"/>自体も型名の文字列一致だけで
        /// 判定する設計（コンパイル時依存を作らない）なので、ここではテストアセンブリ内に
        /// 同名のダミー型を定義して同じ判定を検証します。
        /// </para>
        /// </remarks>
        [Test]
        public void ShouldSkipTarget()
        {
            {
                var gameObject = new GameObject("OmniSelectionOutlineTests Label");
                m_CreatedObjects.Add(gameObject);
                gameObject.AddComponent<SphereLabelBillboard>();
                MeshFilter filter = gameObject.AddComponent<MeshFilter>();

                Assert.That(OmniSelectionOutline.ShouldSkipTarget(filter), Is.True);
            }
            {
                var gameObject = new GameObject("OmniSelectionOutlineTests NormalMesh");
                m_CreatedObjects.Add(gameObject);
                MeshFilter filter = gameObject.AddComponent<MeshFilter>();

                Assert.That(OmniSelectionOutline.ShouldSkipTarget(filter), Is.False);
            }
            {
                Assert.That(OmniSelectionOutline.ShouldSkipTarget(null), Is.False);
            }
        }

        // ── ヘルパー ──────────────────────────────────────────────────────

        private Camera CreateCamera()
        {
            var gameObject = new GameObject("OmniSelectionOutlineTests Camera");
            m_CreatedObjects.Add(gameObject);
            gameObject.transform.position = Vector3.zero;
            gameObject.transform.rotation = Quaternion.identity;

            Camera camera = gameObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.fieldOfView = 60.0f;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 10000.0f;
            camera.aspect = 800.0f / 600.0f;
            return camera;
        }

        private void AssertVerticesMatchGpuPacket(
            Vector3[] vertices,
            in Omni.Rendering.Radial.DrawTransform gpu)
        {
            // 写像は Smooth Log（S = 1）: 方向はそのまま、距離 d を log2(1 + d·M) へ。M = 2^(25 + 64)（呼び出し側の曲線）。
            const float log2ViewScale = 25.0f + 64.0f;
            float exponent = Mathf.Max(
                gpu.RelativePositionExponent, gpu.BasisExponent);
            float centerShift = Mathf.Pow(2.0f, gpu.RelativePositionExponent - exponent);
            float localShift = Mathf.Pow(2.0f, gpu.BasisExponent - exponent);
            float3 center = new(
                gpu.RelativePositionMantissa.x,
                gpu.RelativePositionMantissa.y,
                gpu.RelativePositionMantissa.z);
            float3 row0 = new(gpu.BasisRow0.x, gpu.BasisRow0.y, gpu.BasisRow0.z);
            float3 row1 = new(gpu.BasisRow1.x, gpu.BasisRow1.y, gpu.BasisRow1.z);
            float3 row2 = new(gpu.BasisRow2.x, gpu.BasisRow2.y, gpu.BasisRow2.z);

            Assert.That(m_Mapped, Has.Count.EqualTo(vertices.Length));
            for (int i = 0; i < vertices.Length; i++)
            {
                float3 local = vertices[i];
                float3 offset = new(
                    math.dot(row0, local),
                    math.dot(row1, local),
                    math.dot(row2, local));
                float3 relative = center * centerShift + offset * localShift;
                float relativeLength = math.length(relative);
                float scaledLog2 = Mathf.Log(relativeLength, 2.0f) + exponent + log2ViewScale;
                float mappedDistance = Mathf.Max(scaledLog2, 0.0f) +
                    Mathf.Log(1.0f + Mathf.Pow(2.0f, -Mathf.Abs(scaledLog2)), 2.0f);
                float3 expected = relative / relativeLength * mappedDistance;
                Assert.That(m_Valid[i], Is.True, $"頂点{i}が無効です。");
                string detail = $"頂点{i}: relative={relative} exponent={exponent} relExp={gpu.RelativePositionExponent} basisExp={gpu.BasisExponent} center={center} offset={offset} mapped={m_Mapped[i]}";
                Assert.That(m_Mapped[i].x, Is.EqualTo(expected.x).Within(1.0e-6f), detail);
                Assert.That(m_Mapped[i].y, Is.EqualTo(expected.y).Within(1.0e-6f));
                Assert.That(m_Mapped[i].z, Is.EqualTo(expected.z).Within(1.0e-6f));
            }
        }

        private GameObject CreateCube(
            in Omni.Logical.Position3 worldPosition,
            in Omni.Logical.Scalar uniformScale)
        {
            var gameObject = new GameObject("OmniSelectionOutlineTests Cube");
            m_CreatedObjects.Add(gameObject);

            Omni.Logical.Transform logical = gameObject.AddComponent<Omni.Logical.Transform>();
            Assert.That(
                logical.SetWorld(
                    worldPosition,
                    Omni.Logical.Quaternion.Identity,
                    new Omni.Logical.Vector3(uniformScale, uniformScale, uniformScale)),
                Is.True);
            return gameObject;
        }

        private GameObject CreateSphere(
            in Omni.Logical.Position3 worldPosition,
            in Omni.Logical.Scalar uniformScale)
        {
            GameObject gameObject = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            gameObject.name = "OmniSelectionOutlineTests Sphere";
            m_CreatedObjects.Add(gameObject);

            Omni.Logical.Transform logical = gameObject.AddComponent<Omni.Logical.Transform>();
            Assert.That(
                logical.SetWorld(
                    worldPosition,
                    Omni.Logical.Quaternion.Identity,
                    new Omni.Logical.Vector3(
                        uniformScale, uniformScale, uniformScale)),
                Is.True);
            return gameObject;
        }

        /// <summary>1辺1の立方体の頂点（±0.5）です。スケールを掛ければ直径になります。</summary>
        private static Vector3[] UnitCubeVertices()
        {
            return new[]
            {
                new Vector3(-0.5f, -0.5f, -0.5f),
                new Vector3(0.5f, -0.5f, -0.5f),
                new Vector3(0.5f, 0.5f, -0.5f),
                new Vector3(-0.5f, 0.5f, -0.5f),
                new Vector3(-0.5f, -0.5f, 0.5f),
                new Vector3(0.5f, -0.5f, 0.5f),
                new Vector3(0.5f, 0.5f, 0.5f),
                new Vector3(-0.5f, 0.5f, 0.5f),
            };
        }

        /// <summary>X座標だけ、固定小数点のまま <paramref name="offset"/> だけずらした位置を作ります。</summary>
        private static Omni.Logical.Position3 CreateOffsetPosition(
            in Omni.Logical.Scalar baseX,
            in Omni.Logical.Scalar offset)
        {
            Assert.That(Omni.Logical.Scalar.TryAdd(baseX, offset, out Omni.Logical.Scalar sum), Is.True);
            return new Omni.Logical.Position3(
                new Omni.Logical.Vector3(sum, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero));
        }

        private static Omni.Logical.Position3 CreatePosition(string x, string y, string z)
        {
            Omni.Logical.Scalar sx = Parse(x);
            Omni.Logical.Scalar sy = Parse(y);
            Omni.Logical.Scalar sz = Parse(z);
            return new Omni.Logical.Position3(new Omni.Logical.Vector3(sx, sy, sz));
        }

        private static Omni.Logical.Scalar Parse(string value)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(value, out Omni.Logical.Scalar result), Is.True,
                "LogicalScalarとして解析できません: " + value);
            return result;
        }
    }

    /// <summary>
    /// <c>Assets/Development/Tests/Harness/LegacyRuntime/SphereLabelBillboard.cs</c>（既定Assembly-CSharp側、本テスト
    /// アセンブリからは参照できない）と同じクラス名だけを持つダミーです。
    /// <see cref="OmniSelectionOutline.ShouldSkipTarget"/>は型名の文字列一致だけで
    /// 判定するため、これで実体と同じ判定結果を再現できます。
    /// </summary>
    internal sealed class SphereLabelBillboard : MonoBehaviour
    {
    }

    /// <summary>Unity.Entitiesへの参照なしでEntitySelectionProxy相当を再現するテスト用Objectです。</summary>
    internal sealed class SelectionOutlineProxyForTests : ScriptableObject
    {
    }
}
