using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 自己中心 Radial GPU picker のピクセル ID とクリック投影を検証します。
    /// </summary>
    public sealed class OmniSelfCenteredRadialGpuPickerTests
    {
        [Test]
        public void ScaledPlaneConservativeDefaultAndMpbAreSharedWithPicker()
        {
            Shader shader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Developer/Prototypes/VirtualGeometry/Shaders/RadialScaledPlane.shader");
            Assert.That(shader,Is.Not.Null);
            var owner=new GameObject("plane-depth-optin-test");
            var renderer=owner.AddComponent<MeshRenderer>();
            var material=new Material(shader);
            try
            {
                renderer.sharedMaterial=material;
                Assert.That(OmniSelfCenteredRadialGpuPicker.ResolveConservativeDepth(renderer,material,0),Is.EqualTo(1f),
                    "The plane's existing conservative raster default must reach the generic picker.");
                var block=new MaterialPropertyBlock();block.SetFloat("_OmniRadialConservativeDepth",0f);renderer.SetPropertyBlock(block);
                Assert.That(OmniSelfCenteredRadialGpuPicker.ResolveConservativeDepth(renderer,material,0),Is.Zero);
                block.SetFloat("_OmniRadialConservativeDepth",1f);renderer.SetPropertyBlock(block);
                Assert.That(OmniSelfCenteredRadialGpuPicker.ResolveConservativeDepth(renderer,material,0),Is.EqualTo(1f));
            }
            finally{Object.DestroyImmediate(material);Object.DestroyImmediate(owner);}
        }
        /// <summary>
        /// 候補が 0 件でも、内部の準備不足・失敗（メッシュ／材質、描画姿勢、Picking Pass）で
        /// 落ちた物が 1 件でもあれば、確定の空クリック（Miss）にしません。
        /// 利用者の設定による除外だけなら Miss のままです。
        /// </summary>
        [TestCase(1, 0, 0)]
        [TestCase(0, 1, 0)]
        [TestCase(0, 0, 1)]
        [TestCase(3, 2, 5)]
        public void NoCandidates_WithInternalRejection_IsNotReadyNotMiss(int mesh, int pose, int pass)
        {
            OmniSelfCenteredRadialGpuPicker.PickResult result =
                OmniSelfCenteredRadialGpuPicker.ResolveNoCandidateResult(mesh, pose, pass);

            Assert.That(result.Status, Is.EqualTo(OmniSelfCenteredRadialGpuPicker.PickStatus.NotReady),
                "内部の失敗で候補が 0 件になったとき、空クリックと断定してはいけません。");
            Assert.That(result.Status, Is.Not.EqualTo(OmniSelfCenteredRadialGpuPicker.PickStatus.Miss));
            Assert.That(result.Hit, Is.Null);
        }

        [Test]
        public void NoCandidates_WithOnlyUserExclusions_IsMiss()
        {
            OmniSelfCenteredRadialGpuPicker.PickResult result =
                OmniSelfCenteredRadialGpuPicker.ResolveNoCandidateResult(0, 0, 0);

            Assert.That(result.Status, Is.EqualTo(OmniSelfCenteredRadialGpuPicker.PickStatus.Miss));
            Assert.That(result.FailureStage,
                Is.EqualTo(OmniSelfCenteredRadialGpuPicker.PickFailureStage.NoCandidates));
        }

        [Test]
        public void ConservativeDepthMaterialAndMpb()
        {
            Shader shader = Shader.Find("Omni/SolarSystem/SolarBodyLit");
            Shader other = Shader.Find("Hidden/Omni/RadialGpuPicker");
            Assert.That(shader, Is.Not.Null);Assert.That(other, Is.Not.Null);
            var owner = new GameObject("depth-optin-test");
            var renderer = owner.AddComponent<MeshRenderer>();
            var material = new Material(shader);var untagged = new Material(other);
            try
            {
                renderer.sharedMaterial=material;
                const string name = "_OmniRadialConservativeDepth";
                material.SetFloat(name,0f);
                Assert.That(OmniSelfCenteredRadialGpuPicker.ResolveConservativeDepth(renderer,material,0),Is.Zero);
                material.SetFloat(name,1f);
                Assert.That(OmniSelfCenteredRadialGpuPicker.ResolveConservativeDepth(renderer,material,0),Is.EqualTo(1f));
                var global = new MaterialPropertyBlock();global.SetFloat(name,0f);renderer.SetPropertyBlock(global);
                Assert.That(OmniSelfCenteredRadialGpuPicker.ResolveConservativeDepth(renderer,material,0),Is.Zero);
                var perMaterial = new MaterialPropertyBlock();perMaterial.SetFloat(name,1f);renderer.SetPropertyBlock(perMaterial,0);
                Assert.That(OmniSelfCenteredRadialGpuPicker.ResolveConservativeDepth(renderer,material,0),Is.EqualTo(1f));
                untagged.SetFloat(name,1f);
                Assert.That(OmniSelfCenteredRadialGpuPicker.ResolveConservativeDepth(renderer,untagged,0),Is.Zero,"shader must declare capability");
                foreach(string body in new[]{"Phobos","Deimos","Mimas"}){
                    var asset=AssetDatabase.LoadAssetAtPath<Material>("Assets/Omni/Demos/SolarSystem/Materials/"+body+".mat");
                    Assert.That(asset,Is.Not.Null);Assert.That(asset.GetFloat(name),Is.EqualTo(1f),body);
                }
                var sphere=AssetDatabase.LoadAssetAtPath<Material>("Assets/Omni/Demos/SolarSystem/Materials/Earth.mat");
                Assert.That(sphere,Is.Not.Null);Assert.That(sphere.GetFloat(name),Is.Zero);
            }
            finally{Object.DestroyImmediate(material);Object.DestroyImmediate(untagged);Object.DestroyImmediate(owner);}
        }
        [Test]
        public void DepthConvention_Dx12ReversedZ_UsesShaderLabLessEqualAndFarClear()
        {
            OmniSelfCenteredRadialGpuPicker.ResolveDepthConventionForTesting(
                true, out CompareFunction depthTest, out float clearDepth);

            Assert.That(depthTest, Is.EqualTo(CompareFunction.LessEqual));
            Assert.That(clearDepth, Is.EqualTo(1.0f));
        }

        [Test]
        public void DepthConvention_NormalZ_UsesLessEqualAndOneClear()
        {
            OmniSelfCenteredRadialGpuPicker.ResolveDepthConventionForTesting(
                false, out CompareFunction depthTest, out float clearDepth);

            Assert.That(depthTest, Is.EqualTo(CompareFunction.LessEqual));
            Assert.That(clearDepth, Is.EqualTo(1.0f));
        }
        /// <summary>
        /// BRGが描画を所有する元RendererはLegacyワープ対象外でも、実クリック用のAuthoring候補に残します。
        /// GalaxyのMoonが見えているのにクリック選択できなかった回帰を固定します。
        /// </summary>
        [Test]
        public void IsAuthoringPickCandidate_BrgOwnedWarpExcludedRenderer_ReturnsTrue()
        {
            GameObject owner = CreateRenderer(out MeshRenderer renderer);
            RadialRendererSuppressionLease lease = default;
            try
            {
                RadialGlobalRenderSystem.SetWarpExcluded(renderer, true);
                lease = RadialRendererSuppressionRegistry.AcquirePersistent(renderer);

                Assert.That(
                    OmniSelfCenteredRadialGpuPicker.IsAuthoringPickCandidateForTesting(renderer),
                    Is.True);
            }
            finally
            {
                RadialRendererSuppressionRegistry.ReleasePersistent(lease);
                RadialGlobalRenderSystem.SetWarpExcluded(renderer, false);
                Object.DestroyImmediate(owner);
            }
        }

        /// <summary>BRG所有Rendererが実際のGPU Picker候補列へ再結合されることを確認します。</summary>
        [Test]
        public void CollectAuthoringPickCandidates_BrgOwnedRenderer_IsIncluded()
        {
            GameObject owner = CreateRenderer(out MeshRenderer renderer);
            RadialRendererSuppressionLease lease = default;
            try
            {
                RadialGlobalRenderSystem.SetWarpExcluded(renderer, true);
                lease = RadialRendererSuppressionRegistry.AcquirePersistent(renderer);
                var candidates = new List<Renderer>();

                OmniSelfCenteredRadialGpuPicker.CollectAuthoringPickCandidatesForTesting(candidates);

                Assert.That(candidates, Does.Contain(renderer));
            }
            finally
            {
                RadialRendererSuppressionRegistry.ReleasePersistent(lease);
                RadialGlobalRenderSystem.SetWarpExcluded(renderer, false);
                Object.DestroyImmediate(owner);
            }
        }

        /// <summary>
        /// BRG所有Rendererは元MaterialにScenePickingPassが無くても、専用Radial Pickerで描画します。
        /// 候補判定だけが元Passを要求してS02のMoonを0件へ落としていた回帰です。
        /// </summary>
        [Test]
        public void ResolvePickingPass_BrgOwnedMaterialWithoutScenePickingPass_UsesDedicatedPicker()
        {
            GameObject owner = CreateRenderer(out MeshRenderer renderer);
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            Assert.That(shader, Is.Not.Null);
            var source = new Material(shader);
            RadialRendererSuppressionLease lease = default;
            try
            {
                Assert.That(source.FindPass("ScenePickingPass"), Is.LessThan(0));
                lease = RadialRendererSuppressionRegistry.AcquirePersistent(renderer);

                bool resolved = OmniSelfCenteredRadialGpuPicker.TryResolvePickingPassForTesting(
                    renderer, source, out Material pickingMaterial, out int pass);

                Assert.That(resolved, Is.True);
                Assert.That(pickingMaterial, Is.Not.Null);
                Assert.That(pickingMaterial.shader.name, Is.EqualTo("Hidden/Omni/RadialGpuPicker"));
                Assert.That(pass, Is.EqualTo(0));
            }
            finally
            {
                RadialRendererSuppressionRegistry.ReleasePersistent(lease);
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(owner);
            }
        }

        /// <summary>
        /// 見えている描画が交点方式(面と視線の交点)の SubShader を持つ生成 Lit は、交点方式のピッカーで選ぶ。
        /// 奥行き対数補間の材質は今のピッカーのまま(表示と選択の奥行きを同じ方式にする)。
        /// </summary>
        [Test]
        public void ResolvePickingPass_FacePlaneGeneratedLit_UsesFacePlanePicker()
        {
            GameObject owner = CreateRenderer(out MeshRenderer renderer);
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(
                "Assets/Radial/Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader");
            Assume.That(shader, Is.Not.Null, "Radial 用の Lit がまだ生成されていない");
            var source = new Material(shader) { renderQueue = (int)RenderQueue.Geometry };
            try
            {
                Assert.That(OmniSelfCenteredRadialGpuPicker.UsesFacePlaneDepth(source), Is.True);
                bool resolved = OmniSelfCenteredRadialGpuPicker.TryResolvePickingPassForTesting(
                    renderer, source, out Material pickingMaterial, out int pass);

                Assert.That(resolved, Is.True);
                Assert.That(pickingMaterial.shader.name, Is.EqualTo("Hidden/Omni/RadialGpuPickerFacePlane"));
                Assert.That(pass, Is.EqualTo(0));
            }
            finally
            {
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(owner);
            }
        }

        /// <summary>
        /// LegacyのOpaque Radial MeshもDX12 reversed-Zを実装した専用Pickerへ統一します。
        /// 元ScenePickingPassをDrawしただけで全画素がdepth rejectされたS02回帰です。
        /// </summary>
        [Test]
        public void ResolvePickingPass_LegacyOpaqueRadialMaterial_UsesDedicatedPicker()
        {
            GameObject owner = CreateRenderer(out MeshRenderer renderer);
            Shader shader = Shader.Find("Omni/RadialGlobalLit");
            Assert.That(shader, Is.Not.Null);
            var source = new Material(shader) { renderQueue = (int)RenderQueue.Geometry };
            try
            {
                bool resolved = OmniSelfCenteredRadialGpuPicker.TryResolvePickingPassForTesting(
                    renderer, source, out Material pickingMaterial, out int pass);

                Assert.That(resolved, Is.True);
                Assert.That(pickingMaterial.shader.name, Is.EqualTo("Hidden/Omni/RadialGpuPicker"));
                Assert.That(pass, Is.EqualTo(0));
            }
            finally
            {
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(owner);
            }
        }

        /// <summary>比較表示などが明示除外しただけのRendererはPicking候補へ戻しません。</summary>
        [Test]
        public void IsAuthoringPickCandidate_ExplicitWarpExclusion_ReturnsFalse()
        {
            GameObject owner = CreateRenderer(out MeshRenderer renderer);
            try
            {
                RadialGlobalRenderSystem.SetWarpExcluded(renderer, true);

                Assert.That(
                    OmniSelfCenteredRadialGpuPicker.IsAuthoringPickCandidateForTesting(renderer),
                    Is.False);
            }
            finally
            {
                RadialGlobalRenderSystem.SetWarpExcluded(renderer, false);
                Object.DestroyImmediate(owner);
            }
        }

        private static GameObject CreateRenderer(out MeshRenderer renderer)
        {
            var owner = new GameObject(nameof(OmniSelfCenteredRadialGpuPickerTests));
            renderer = owner.AddComponent<MeshRenderer>();
            return owner;
        }

        /// <summary>24bit RGBへ変換したIDを正しく復元できることを確認します。</summary>
        [Test]
        public void SelectionId_RoundTripsThroughColor32()
        {
            int[] ids = { 1, 255, 256, 65535, 0x123456 };

            for (int i = 0; i < ids.Length; i++)
            {
                Color encoded = OmniSelfCenteredRadialGpuPicker.EncodeSelectionIdForTesting(ids[i]);
                Color32 color = new(
                    (byte)Mathf.RoundToInt(encoded.r * 255.0f),
                    (byte)Mathf.RoundToInt(encoded.g * 255.0f),
                    (byte)Mathf.RoundToInt(encoded.b * 255.0f),
                    255);

                Assert.That(
                    OmniSelfCenteredRadialGpuPicker.DecodeSelectionIdForTesting(color),
                    Is.EqualTo(ids[i]));
            }
        }

        /// <summary>クリック矩形の中心を7x7バッファ中央へ移す投影を確認します。</summary>
        [Test]
        public void BuildPickProjection_ClickRegion_MapsRegionCenterToTargetCenter()
        {
            Matrix4x4 projection =
                OmniSelfCenteredRadialGpuPicker.BuildPickProjectionForTesting(
                    800,
                    600,
                    new Rect(400.0f, 300.0f, 1.0f, 1.0f),
                    7,
                    7);

            Assert.That(projection.m00, Is.EqualTo(800.0f / 7.0f).Within(0.001f));
            Assert.That(projection.m11, Is.EqualTo(600.0f / 7.0f).Within(0.001f));
            Assert.That(projection.m03, Is.EqualTo(0.0f).Within(0.001f));
            Assert.That(projection.m13, Is.EqualTo(0.0f).Within(0.001f));
        }

        /// <summary>矩形選択では矩形中心を基準に投影することを確認します。</summary>
        [Test]
        public void BuildPickProjection_RectangleRegion_UsesRectangleCenter()
        {
            Matrix4x4 projection =
                OmniSelfCenteredRadialGpuPicker.BuildPickProjectionForTesting(
                    1000,
                    800,
                    new Rect(100.0f, 200.0f, 200.0f, 100.0f),
                    200,
                    100);

            Assert.That(projection.m00, Is.EqualTo(5.0f).Within(0.001f));
            Assert.That(projection.m11, Is.EqualTo(8.0f).Within(0.001f));
            Assert.That(projection.m03, Is.EqualTo(3.0f).Within(0.001f));
            Assert.That(projection.m13, Is.EqualTo(-3.0f).Within(0.001f));
        }

        /// <summary>7x7バッファの中心画素が有効なら、そのIDを最優先で返すことを確認します。</summary>
        [Test]
        public void ResolveNearestSelectionId_CenterPixelWins()
        {
            Color32[] pixels = new Color32[49];
            pixels[0] = EncodeId(2);
            pixels[3 * 7 + 3] = EncodeId(1);

            Assert.That(
                OmniSelfCenteredRadialGpuPicker.ResolveNearestSelectionIdForTesting(
                    pixels, 7, 7, 2),
                Is.EqualTo(1));
        }

        /// <summary>中央が空でも最寄りの7x7画素を採用することを確認します。</summary>
        [Test]
        public void ResolveNearestSelectionId_UsesNearestNeighbourWhenCenterIsEmpty()
        {
            Color32[] pixels = new Color32[49];
            pixels[3 * 7 + 4] = EncodeId(2);
            pixels[0] = EncodeId(1);

            Assert.That(
                OmniSelfCenteredRadialGpuPicker.ResolveNearestSelectionIdForTesting(
                    pixels, 7, 7, 2),
                Is.EqualTo(2));
        }

        /// <summary>表面取得は周辺の選択補助画素へ吸着せず、ポインター先端だけを使います。</summary>
        [Test]
        public void ResolveSelectionIdAtPixel_EmptyCenterDoesNotUseNeighbour()
        {
            Color32[] pixels = new Color32[49];
            pixels[3 * 7 + 4] = EncodeId(2);

            Assert.That(
                OmniSelfCenteredRadialGpuPicker.ResolveSelectionIdAtPixelForTesting(
                    pixels, 3 * 7 + 3, 2),
                Is.Zero);
            Assert.That(
                OmniSelfCenteredRadialGpuPicker.ResolveSelectionIdAtPixelForTesting(
                    pixels, 3 * 7 + 4, 2),
                Is.EqualTo(2));
        }

        /// <summary>有効IDが無い場合は空振りID 0を返すことを確認します。</summary>
        [Test]
        public void ResolveNearestSelectionId_ReturnsZeroForEmptyPixels()
        {
            Assert.That(
                OmniSelfCenteredRadialGpuPicker.ResolveNearestSelectionIdForTesting(
                    new Color32[49], 7, 7, 2),
                Is.EqualTo(0));
        }

        [Test]
        public void IsUsableSnapshotForTesting_ReferenceCameraObserver_IsPickable()
        {
            Omni.Logical.Position3 origin = Omni.Logical.Position3.Zero;
            var frustum = new Omni.Rendering.Radial.Frustum(
                in origin, Vector3.forward, Vector3.up, 60.0f, 1.0f, false, 1.0f, true);
            var frame = new Omni.Rendering.Radial.GpuFrame(
                0.0f,
                0.0f,
                Vector4.zero,
                0.0f,
                new Vector4(1.0f, 0.0f, 0.0f, 0.0f),
                new Vector4(0.0f, 1.0f, 0.0f, 0.0f),
                new Vector4(0.0f, 0.0f, 1.0f, 0.0f));
            Omni.Logical.Scalar near = Omni.Logical.Scalar.One;
            var settings = new RadialSettings(0f);
            var snapshot = new Omni.Rendering.Radial.ViewSnapshot(
                default,
                default,
                Omni.Rendering.Radial.ViewKind.SceneView,
                in origin,
                in frustum,
                in near,
                in near,
                0.1f,
                1000.0f,
                in settings,
                in frame,
                true,
                false,
                false);

            Assert.That(
                OmniSelfCenteredRadialGpuPicker.IsUsableSnapshotForTesting(in snapshot),
                Is.True);
        }

        // ── ホバー用の全画面IDフレーム ───────────────────────────────────────────

        /// <summary>
        /// 既存Sceneの描画対象から十分離れた位置です。Sceneに他のRendererがあっても、
        /// ここへ向けたカメラには検証用Cubeだけが映ります。物理安全域（10000m）の内側に置き、
        /// Scene Viewが有限Proxyへ退避しない範囲で比較します。
        /// </summary>
        private const float HoverFixtureOrigin = 3000.0f;

        /// <summary>
        /// ホバー判定はカメラ状態ごとの全画面IDフレームから画素を引きます。ポインターの移動では
        /// 描き直さず、同期Pickingと同じ最前面と確定Missを返し、視点またはSceneが変わったときだけ
        /// 描き直すことを固定します。
        /// </summary>
        [UnityTest]
        public IEnumerator HoverFrame_UnityContract_AgreesWithSynchronousPickAndRebuildsOnlyOnChange()
        {
            using var fixture = new HoverFixture();
            yield return fixture.Prepare();
            // 追加直後のCubeは最初の同期Pickingでtarget収集に載り、描画キャッシュの世代が進みます。
            // その1回を済ませてから、再利用と再描画の回数を数えます。
            OmniPointerSurfaceResolver.TryResolveHoverTarget(
                fixture.View, fixture.State, fixture.Center, out _);
            OmniPointerSurfaceResolver.TryResolveTarget(
                fixture.View, fixture.State, fixture.Center, out _);
            OmniPointerSurfaceResolver.TryResolveHoverTarget(
                fixture.View, fixture.State, fixture.Center, out _);
            int builds = OmniSelfCenteredRadialGpuPicker.HoverFrameBuildCount;

            OmniPointerSurfaceStatus hover = OmniPointerSurfaceResolver.TryResolveHoverTarget(
                fixture.View, fixture.State, fixture.Center, out GameObject hoverTarget);
            OmniPointerSurfaceStatus exact = OmniPointerSurfaceResolver.TryResolveTarget(
                fixture.View, fixture.State, fixture.Center, out GameObject exactTarget);
            string dbg = "exact=" + exact + "; " + OmniSelfCenteredRadialGpuPicker.LastCandidateDiagnostic;
            Assert.That(hover, Is.EqualTo(OmniPointerSurfaceStatus.Hit), dbg);
            Assert.That(exact, Is.EqualTo(OmniPointerSurfaceStatus.Hit));
            Assert.That(hoverTarget, Is.SameAs(fixture.Cube));
            Assert.That(exactTarget, Is.SameAs(fixture.Cube));

            // 背景は、ホバーも同期Pickingも確定Missです（Unavailableではありません）。
            Vector2 background = new(4.0f, 4.0f);
            hover = OmniPointerSurfaceResolver.TryResolveHoverTarget(
                fixture.View, fixture.State, background, out hoverTarget);
            exact = OmniPointerSurfaceResolver.TryResolveTarget(
                fixture.View, fixture.State, background, out exactTarget);
            Assert.That(hover, Is.EqualTo(OmniPointerSurfaceStatus.Miss));
            Assert.That(exact, Is.EqualTo(OmniPointerSurfaceStatus.Miss));
            Assert.That(hoverTarget, Is.Null);

            // ポインターを動かしても同じフレームを使い、描き直しません。
            OmniPointerSurfaceResolver.TryResolveHoverTarget(
                fixture.View, fixture.State, fixture.Center + new Vector2(1.0f, 1.0f), out _);
            Assert.That(
                OmniSelfCenteredRadialGpuPicker.HoverFrameBuildCount - builds,
                Is.EqualTo(0),
                "pointer movement and synchronous picks must reuse the hover ID frame");

            // Sceneの変更通知で描き直し、結果は変わりません。
            OmniSelfCenteredRadialGpuPicker.NotifySceneChangedForTesting();
            hover = OmniPointerSurfaceResolver.TryResolveHoverTarget(
                fixture.View, fixture.State, fixture.Center, out hoverTarget);
            Assert.That(hover, Is.EqualTo(OmniPointerSurfaceStatus.Hit));
            Assert.That(hoverTarget, Is.SameAs(fixture.Cube));
            Assert.That(
                OmniSelfCenteredRadialGpuPicker.HoverFrameBuildCount - builds,
                Is.EqualTo(1),
                "a scene change must rebuild the hover ID frame");

            // 視点が変わると描き直し、Cubeが画面外へ出たので確定Missになります。
            Assert.That(
                Omni.Logical.Vector3.TryFromFloat3(
                    new Unity.Mathematics.float3(
                        HoverFixtureOrigin + 200.0f, HoverFixtureOrigin, HoverFixtureOrigin - 10.0f),
                    out Omni.Logical.Vector3 movedEye),
                Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryMoveCamera(
                    fixture.View, new Omni.Logical.Position3(movedEye), Quaternion.identity),
                Is.True);
            for (int frame = 0; frame < 3; frame++)
            {
                fixture.View.Repaint();
                yield return null;
            }

            hover = OmniPointerSurfaceResolver.TryResolveHoverTarget(
                fixture.View, fixture.State, fixture.Center, out hoverTarget);
            Assert.That(hover, Is.EqualTo(OmniPointerSurfaceStatus.Miss));
            Assert.That(hoverTarget, Is.Null);
            Assert.That(
                OmniSelfCenteredRadialGpuPicker.HoverFrameBuildCount - builds,
                Is.EqualTo(2),
                "a camera change must rebuild the hover ID frame");
        }

        /// <summary>
        /// Edit Mode で、Editor への通知なしに Unity の Transform が動いた物（Timeline・Animation の
        /// プレビューや ExecuteAlways のスクリプトと同じ動かし方）を、ホバー判定が追うこと。
        /// 動かない間は、Editor が何フレーム進んでも描き直しません。
        /// </summary>
        [UnityTest]
        public IEnumerator HoverFrame_FollowsTransformMovedWithoutNotification()
        {
            using var fixture = new HoverFixture();
            yield return fixture.Prepare();
            // 追加直後のCubeがtarget収集と描画キャッシュの世代更新に載るまで済ませます。
            for (int pass = 0; pass < 3; pass++)
            {
                OmniPointerSurfaceResolver.TryResolveHoverTarget(
                    fixture.View, fixture.State, fixture.Center, out _);
                OmniPointerSurfaceResolver.TryResolveTarget(
                    fixture.View, fixture.State, fixture.Center, out _);
            }

            for (int frame = 0; frame < 3; frame++)
            {
                fixture.View.Repaint();
                yield return null;
            }

            OmniPointerSurfaceStatus hover = OmniPointerSurfaceResolver.TryResolveHoverTarget(
                fixture.View, fixture.State, fixture.Center, out GameObject hoverTarget);
            Assert.That(hover, Is.EqualTo(OmniPointerSurfaceStatus.Hit),
                OmniSelfCenteredRadialGpuPicker.LastCandidateDiagnostic);
            Assert.That(hoverTarget, Is.SameAs(fixture.Cube));
            int builds = OmniSelfCenteredRadialGpuPicker.HoverFrameBuildCount;

            // 対照: 何も動かさずに Editor を進めても、同じフレームを使います。
            for (int frame = 0; frame < 3; frame++)
            {
                fixture.View.Repaint();
                yield return null;
            }

            hover = OmniPointerSurfaceResolver.TryResolveHoverTarget(
                fixture.View, fixture.State, fixture.Center, out hoverTarget);
            Assert.That(hover, Is.EqualTo(OmniPointerSurfaceStatus.Hit));
            Assert.That(
                OmniSelfCenteredRadialGpuPicker.HoverFrameBuildCount - builds,
                Is.EqualTo(0),
                "動いた物が無い間は、Editor が進んでも描き直してはいけません。");

            // Undo も変更通知も使わずに、Transform を直接動かして画面の外へ出します。
            fixture.Cube.transform.position += new Vector3(200.0f, 0.0f, 0.0f);
            for (int frame = 0; frame < 3; frame++)
            {
                fixture.View.Repaint();
                yield return null;
            }

            hover = OmniPointerSurfaceResolver.TryResolveHoverTarget(
                fixture.View, fixture.State, fixture.Center, out hoverTarget);
            Assert.That(
                OmniSelfCenteredRadialGpuPicker.HoverFrameBuildCount - builds,
                Is.EqualTo(1),
                "通知なしで動いた物があれば、ホバーの ID 画像を作り直す必要があります。");
            Assert.That(hover, Is.EqualTo(OmniPointerSurfaceStatus.Miss),
                "動く前の位置に、前の画像の物が残っています。");
            Assert.That(hoverTarget, Is.Null);

            // 動いた後の状態が続く間は、作り直した画像を使い回します。
            OmniPointerSurfaceResolver.TryResolveHoverTarget(
                fixture.View, fixture.State, fixture.Center + new Vector2(1.0f, 1.0f), out _);
            Assert.That(
                OmniSelfCenteredRadialGpuPicker.HoverFrameBuildCount - builds,
                Is.EqualTo(1));
        }

        /// <summary>
        /// ホバーも、候補が 0 件で内部の理由（ここではメッシュが無い）の棄却があれば、
        /// 確定の空クリック（Miss）にせず Unavailable にします。判定用のフレームは再利用されるので、
        /// 棄却の有無がフレームに残っていないと、2 回目以降の判定で Miss に戻ります。
        /// </summary>
        [UnityTest]
        public IEnumerator HoverFrame_NoCandidatesWithInternalRejection_IsUnavailableNotMiss()
        {
            // 「候補が 0 件」を確かめるので、前の試験が開いたままの場面の物を候補に入れません。
            UnityEditor.SceneManagement.EditorSceneManager.NewScene(
                UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
            using var fixture = new HoverFixture();
            yield return fixture.Prepare();
            MeshFilter filter = fixture.Cube.GetComponent<MeshFilter>();
            Mesh mesh = filter.sharedMesh;
            try
            {
                filter.sharedMesh = null;
                OmniSelfCenteredRadialGpuPicker.NotifySceneChangedForTesting();
                for (int frame = 0; frame < 3; frame++)
                {
                    fixture.View.Repaint();
                    yield return null;
                }

                OmniPointerSurfaceStatus first = OmniPointerSurfaceResolver.TryResolveHoverTarget(
                    fixture.View, fixture.State, fixture.Center, out GameObject target);
                // 2 回目は、作り済みのフレームを再利用します。
                OmniPointerSurfaceStatus second = OmniPointerSurfaceResolver.TryResolveHoverTarget(
                    fixture.View, fixture.State, fixture.Center + new Vector2(1.0f, 1.0f), out _);
                string diagnostic = OmniSelfCenteredRadialGpuPicker.LastCandidateDiagnostic;

                Assert.That(target, Is.Null);
                Assert.That(first, Is.EqualTo(OmniPointerSurfaceStatus.Unavailable), diagnostic);
                Assert.That(second, Is.EqualTo(OmniPointerSurfaceStatus.Unavailable),
                    "再利用したフレームでも、内部の棄却を空クリックにしてはいけません。");
            }
            finally
            {
                filter.sharedMesh = mesh;
                OmniSelfCenteredRadialGpuPicker.NotifySceneChangedForTesting();
            }
        }

        /// <summary>
        /// ホバー輪郭用マスクは対象単体だけを描きます。手前に別の物体があっても、遮蔽された画素まで
        /// 対象IDで埋まる（遮蔽の境界が輪郭にならない）ことと、状態が同じ間は描き直さないことを固定します。
        /// </summary>
        [UnityTest]
        public IEnumerator HoverOutlineMask_IgnoresOcclusion()
        {
            using var fixture = new HoverFixture();
            yield return fixture.Prepare();
            GameObject occluder = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                occluder.transform.position = new Vector3(
                    HoverFixtureOrigin, HoverFixtureOrigin, HoverFixtureOrigin - 5.0f);
                for (int frame = 0; frame < 3; frame++)
                {
                    fixture.View.Repaint();
                    yield return null;
                }

                // 追加直後の物体はtarget収集と描画キャッシュの世代更新が済むまで候補に載りません。
                for (int pass = 0; pass < 3; pass++)
                {
                    OmniPointerSurfaceResolver.TryResolveHoverTarget(
                        fixture.View, fixture.State, fixture.Center, out _);
                    OmniPointerSurfaceResolver.TryResolveTarget(
                        fixture.View, fixture.State, fixture.Center, out _);
                }

                // 前提: 全画面IDフレームでは、中心は手前の遮蔽物に隠れて対象は見えません。
                OmniPointerSurfaceStatus hover = OmniPointerSurfaceResolver.TryResolveHoverTarget(
                    fixture.View, fixture.State, fixture.Center, out GameObject hoverTarget);
                Assert.That(hover, Is.EqualTo(OmniPointerSurfaceStatus.Hit));
                Assert.That(hoverTarget, Is.SameAs(occluder));

                Omni.Logical.SceneViewRenderContext context =
                    Omni.Logical.SceneViewViewportController.GetLastRenderedContext(
                        fixture.View.camera);
                int builds = OmniSelfCenteredRadialGpuPicker.OutlineMaskBuildCount;
                bool rendered = OmniSelfCenteredRadialGpuPicker.TryRenderHoverMask(
                    fixture.View, in context, radial: false, fixture.Cube,
                    out RenderTexture mask, out Color targetId);
                Assert.That(rendered, Is.True);
                Assert.That(
                    OmniSelfCenteredRadialGpuPicker.OutlineMaskBuildCount - builds, Is.EqualTo(1));

                Camera camera = fixture.View.camera;
                var readback = new Texture2D(
                    camera.pixelWidth, camera.pixelHeight, TextureFormat.RGBA32, false, true);
                RenderTexture previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = mask;
                    readback.ReadPixels(
                        new Rect(0.0f, 0.0f, camera.pixelWidth, camera.pixelHeight), 0, 0, false);
                    Color32 center = readback.GetPixel(
                        camera.pixelWidth / 2, camera.pixelHeight / 2);
                    Color32 expected = new(
                        (byte)Mathf.RoundToInt(targetId.r * 255.0f),
                        (byte)Mathf.RoundToInt(targetId.g * 255.0f),
                        (byte)Mathf.RoundToInt(targetId.b * 255.0f),
                        255);
                    Assert.That(center.r, Is.EqualTo(expected.r));
                    Assert.That(center.g, Is.EqualTo(expected.g));
                    Assert.That(center.b, Is.EqualTo(expected.b));
                    Assert.That(
                        targetId,
                        Is.EqualTo(OmniSelfCenteredRadialGpuPicker.EncodeSelectionIdForTesting(1)),
                        "the outline mask ID must not depend on the full-frame draw order");
                }
                finally
                {
                    RenderTexture.active = previous;
                    Object.DestroyImmediate(readback);
                }

                // 状態が同じ間は描き直しません。
                OmniSelfCenteredRadialGpuPicker.TryRenderHoverMask(
                    fixture.View, in context, radial: false, fixture.Cube, out _, out _);
                Assert.That(
                    OmniSelfCenteredRadialGpuPicker.OutlineMaskBuildCount - builds, Is.EqualTo(1),
                    "an unchanged view and scene must reuse the outline mask");

                // 対象が変わると描き直します。
                OmniSelfCenteredRadialGpuPicker.TryRenderHoverMask(
                    fixture.View, in context, radial: false, occluder, out _, out _);
                Assert.That(
                    OmniSelfCenteredRadialGpuPicker.OutlineMaskBuildCount - builds, Is.EqualTo(2),
                    "a different target must rebuild the outline mask");
            }
            finally
            {
                Object.DestroyImmediate(occluder);
            }

            // 破棄で起きる階層変更通知は次のEditor更新で届くため、後続のホバーテストの
            // 判定回数へ混ざらないよう、ここで消化してから終えます。
            for (int frame = 0; frame < 3; frame++)
            {
                fixture.View.Repaint();
                yield return null;
            }
        }

        /// <summary>
        /// 視点操作の間はホバー判定を行わず、操作が終わった後に
        /// 溜まった更新を1回だけ判定することを固定します。
        /// </summary>
        [UnityTest]
        public IEnumerator SceneHover_DefersWhileNavigationIsActive_ThenRefreshesOnce()
        {
            // 物を作った知らせ(hierarchyChanged)は遅れて届き、hover はそれを受けて正しく判定し直します。
            // 視点操作の分だけを数えるため、知らせが届いてから始めます。
            bool hierarchyNotified = false;
            void OnHierarchyChanged() => hierarchyNotified = true;
            EditorApplication.hierarchyChanged += OnHierarchyChanged;
            using var fixture = new HoverFixture();
            try
            {
                yield return fixture.Prepare();
                double deadline = EditorApplication.timeSinceStartup + 5d;
                while (!hierarchyNotified && EditorApplication.timeSinceStartup < deadline) yield return null;
            }
            finally
            {
                EditorApplication.hierarchyChanged -= OnHierarchyChanged;
            }

            Assert.That(hierarchyNotified, Is.True, "作った物の hierarchyChanged が届きません。");
            bool previousNavigatorVisible =
                OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(fixture.View);
            bool previousNavigation = OmniSceneHover.SetNavigationActiveForTesting(true);
            OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(fixture.View, true);
            try
            {
                OmniSceneHover.Clear(fixture.View);
                int refreshes = OmniSceneHover.RefreshCount;
                OmniSceneHover.TrackPointer(
                    fixture.View, fixture.State, fixture.Center, overSceneCanvas: true);
                for (int frame = 0; frame < 10; frame++)
                {
                    fixture.View.Repaint();
                    yield return null;
                }

                Assert.That(
                    OmniSceneHover.TryGetTarget(fixture.View, out _), Is.False,
                    "hover must not refresh while a navigation operation is active");
                Assert.That(OmniSceneHover.RefreshCount, Is.EqualTo(refreshes));

                OmniSceneHover.SetNavigationActiveForTesting(false);
                GameObject hovered = null;
                for (int frame = 0;
                     frame < 60 && !OmniSceneHover.TryGetTarget(fixture.View, out hovered);
                     frame++)
                {
                    fixture.View.Repaint();
                    yield return null;
                }

                Assert.That(hovered, Is.SameAs(fixture.Cube));
                for (int frame = 0; frame < 5; frame++)
                {
                    fixture.View.Repaint();
                    yield return null;
                }

                Assert.That(
                    OmniSceneHover.RefreshCount - refreshes,
                    Is.EqualTo(1),
                    "deferred hover updates must collapse into one refresh");
            }
            finally
            {
                OmniSceneHover.SetNavigationActiveForTesting(previousNavigation);
                OmniSceneHover.Clear(fixture.View);
                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(
                    fixture.View, previousNavigatorVisible);
            }
        }

        /// <summary>
        /// 標準投影のScene Viewを、既存Sceneから離れた位置にある1個のCubeへ向けるフィクスチャです。
        /// Cubeはアクティブなsceneへ置き、終了時にScene View状態とともに元へ戻します。
        /// </summary>
        private sealed class HoverFixture : System.IDisposable
        {
            private bool m_PreviousOverlayHidden;
            private bool m_PreviousOrthographic;
            private bool m_HasPreviousEye;
            private Omni.Logical.Position3 m_PreviousEye;
            private Quaternion m_PreviousRotation;

            internal SceneView View { get; private set; }

            internal OmniViewState State { get; private set; }

            internal GameObject Cube { get; private set; }

            internal Vector2 Center =>
                new Vector2(View.camera.pixelWidth, View.camera.pixelHeight) /
                (2.0f * Mathf.Max(EditorGUIUtility.pixelsPerPoint, 1e-6f));

            internal IEnumerator Prepare()
            {
                View = SceneViewTestHost.AcquireLastActive();
                Assert.That(View, Is.Not.Null);
                State = OmniViewStateRegistry.GetOrCreate(View);
                m_PreviousOverlayHidden = State.OverlayHidden;
                m_PreviousOrthographic = View.orthographic;
                m_PreviousRotation = View.rotation;
                m_HasPreviousEye = Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    View, out m_PreviousEye);

                Cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Cube.transform.position = new Vector3(
                    HoverFixtureOrigin, HoverFixtureOrigin, HoverFixtureOrigin);

                // Overlay非表示は標準（Unity契約）の投影を使います。
                State.OverlayHidden = true;
                View.orthographic = false;
                // Scene Viewの視点はLogical cameraが正本です。Unityのpivotではなく、
                // Cubeの10m手前へLogical eyeを移します。
                Assert.That(
                    Omni.Logical.Vector3.TryFromFloat3(
                        new Unity.Mathematics.float3(
                            HoverFixtureOrigin, HoverFixtureOrigin, HoverFixtureOrigin - 10.0f),
                        out Omni.Logical.Vector3 eyeOffset),
                    Is.True);
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        View, new Omni.Logical.Position3(eyeOffset), Quaternion.identity),
                    Is.True);
                for (int frame = 0; frame < 3; frame++)
                {
                    View.Repaint();
                    yield return null;
                }

                Assert.That(View.camera.pixelWidth, Is.GreaterThan(0));
                Assert.That(State.IsRadialSceneViewActive, Is.False);
            }

            public void Dispose()
            {
                if (View != null)
                {
                    State.OverlayHidden = m_PreviousOverlayHidden;
                    View.orthographic = m_PreviousOrthographic;
                    if (m_HasPreviousEye)
                    {
                        Omni.Logical.SceneViewViewportController.TryMoveCamera(
                            View, m_PreviousEye, m_PreviousRotation);
                    }
                }

                if (Cube != null)
                {
                    Object.DestroyImmediate(Cube);
                }
            }
        }

        private static Color32 EncodeId(int id)
        {
            Color encoded = OmniSelfCenteredRadialGpuPicker.EncodeSelectionIdForTesting(id);
            return new Color32(
                (byte)Mathf.RoundToInt(encoded.r * 255.0f),
                (byte)Mathf.RoundToInt(encoded.g * 255.0f),
                (byte)Mathf.RoundToInt(encoded.b * 255.0f),
                255);
        }
    }
}
