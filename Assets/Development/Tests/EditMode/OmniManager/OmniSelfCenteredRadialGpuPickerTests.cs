using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Editor.Overlay;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 自己中心 Radial GPU picker のピクセル ID とクリック投影を検証します。
    /// </summary>
    public sealed class OmniSelfCenteredRadialGpuPickerTests
    {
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
                10.0f,
                0.0f,
                10.0f,
                0.0f,
                Vector4.zero,
                0.0f,
                new Vector4(1.0f, 0.0f, 0.0f, 0.0f),
                new Vector4(0.0f, 1.0f, 0.0f, 0.0f),
                new Vector4(0.0f, 0.0f, 1.0f, 0.0f));
            Omni.Logical.Scalar near = Omni.Logical.Scalar.One;
            var settings = new RadialSettings(RadialMode.ThresholdLinearLog, 10.0f, 10.0f);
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
