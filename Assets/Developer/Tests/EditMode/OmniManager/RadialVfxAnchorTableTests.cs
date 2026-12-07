using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using UnityEditor;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 原点から遠い Logical の VFX を、カメラごとの精密な位置の表（<see cref="RadialVfxAnchorTable"/>）で描く経路の性質:
    /// 代理の Transform の印が番号を表してカメラの物理原点を切り替えても復号できること、
    /// 親が回っていても印の world 位置が保たれること、
    /// カメラの描画の直前に配られる表が Logical 精度の (対象 − 写像の中心) を持つこと、安全域へ戻ると外れること。
    /// </summary>
    [TestFixture]
    public sealed class RadialVfxAnchorTableTests
    {
        private const string QuadFixturePath = "Assets/Developer/Verification/Core/Generated/VFX/VFX_Quad.vfx";
        private readonly List<GameObject> m_Objects = new();
        private bool m_WarpEnabledSaved;
        private bool m_HasWarpEnabled;
        private System.Func<Camera, RadialWarpSource> m_DriverProvider;
        private System.Func<Camera, Omni.Logical.SceneViewRenderContext> m_ContextProvider;

        [SetUp]
        public void SetUp()
        {
            m_DriverProvider = RadialGlobalRenderSystem.SceneViewDriverProvider;
            m_ContextProvider = RadialGlobalRenderSystem.SceneViewContextProvider;
            m_WarpEnabledSaved = RadialGlobalRenderSystem.WarpEnabled;
            m_HasWarpEnabled = true;
            RadialGlobalRenderSystem.WarpEnabled = true;
        }

        [TearDown]
        public void TearDown()
        {
            RadialGlobalRenderSystem.SceneViewDriverProvider = m_DriverProvider;
            RadialGlobalRenderSystem.SceneViewContextProvider = m_ContextProvider;
            RadialGlobalRenderSystem.RestoreAllCameraOverrides();
            for (int i = m_Objects.Count - 1; i >= 0; i--)
            {
                if (m_Objects[i] != null)
                {
                    Object.DestroyImmediate(m_Objects[i]);
                }
            }
            m_Objects.Clear();
            RadialGlobalRenderSystem.MarkDirty();
            if (m_HasWarpEnabled)
            {
                RadialGlobalRenderSystem.WarpEnabled = m_WarpEnabledSaved;
            }
        }

        [Test]
        public void PlaceholderTagDecodesOnlyItsOwnSlot()
        {
            for (int slot = 0; slot < RadialVfxAnchorTable.Capacity; slot++)
            {
                Vector3 tag = RadialVfxAnchorTable.PlaceholderPosition(slot);
                Assert.That(RadialVfxAnchorTable.TryDecodeSlot(tag, out int decoded), Is.True);
                Assert.That(decoded, Is.EqualTo(slot));
                Assert.That(tag.magnitude, Is.LessThan(0.6f), "印は原点の近くに置きます。");
                Assert.That(RadialVfxAnchorTable.TryDecodeSlot(tag + new Vector3(0.001f, -0.001f, 0.001f), out decoded), Is.True,
                    "親の回転の丸め程度のずれは同じ番号として読みます。");
                Assert.That(decoded, Is.EqualTo(slot));
                Assert.That(RadialVfxAnchorTable.TryDecodeSlot(
                    tag + new Vector3(RadialVfxAnchorTable.TagSpacing * 0.5f, 0f, 0f), out _), Is.False);
                Assert.That(RadialVfxAnchorTable.TryDecodeSlot(tag + new Vector3(0f, 0.01f, 0f), out _), Is.False);
            }
            Assert.That(RadialVfxAnchorTable.TryDecodeSlot(Vector3.zero, out _), Is.False,
                "通常の代理（原点）は印ではありません。");
            Assert.That(RadialVfxAnchorTable.TryDecodeSlot(
                RadialVfxAnchorTable.PlaceholderPosition(RadialVfxAnchorTable.Capacity), out _), Is.False);
            Assert.That(RadialVfxAnchorTable.TryDecodeSlot(RadialVfxAnchorTable.PlaceholderPosition(-1), out _), Is.False);
        }

        [Test]
        public void PlaceholderTagsRoundTripAtFarCamerasFiniteOrigin()
        {
            var frame = new Vector4(-32765.9375f, -31224.75f, 32760.1875f, 4);
            for (int slot = 0; slot < RadialVfxAnchorTable.Capacity; slot++)
            {
                Vector3 tag = RadialVfxAnchorTable.PlaceholderPosition(slot, frame);
                // 大きな物理位置では、親子の Transform を往復すると float が1段階ずれることがあります。
                tag += new Vector3(-0.00390625f, 0.00390625f, 0.00390625f);
                Assert.That(RadialVfxAnchorTable.TryDecodeSlot(tag, frame, out int decoded), Is.True);
                Assert.That(decoded, Is.EqualTo(slot));
                Assert.That(RadialVfxAnchorTable.TryDecodeSlot(tag, out _), Is.False);
            }
        }

        [Test]
        public void PresentationPlaceholderKeepsWorldTagUnderRotatedFarParent()
        {
            GameObject parentObject = Create("Far parent");
            Omni.Logical.Transform parent = parentObject.AddComponent<Omni.Logical.Transform>();
            parent.LocalPosition = Vector("2e18", "0", "0");
            parent.LocalRotation = Rotation(Quaternion.Euler(40f, 0f, 0f));
            parent.SyncUnityTransform();
            Assert.That(parent.IsUnityTransformPlaceholder, Is.True);

            GameObject childObject = Create("Far child");
            childObject.transform.SetParent(parentObject.transform, false);
            Omni.Logical.Transform child = childObject.AddComponent<Omni.Logical.Transform>();
            child.LocalPosition = Vector("1000", "0", "0");
            Quaternion childRotation = Quaternion.Euler(0f, 20f, 0f);
            child.LocalRotation = Rotation(childRotation);
            child.SyncUnityTransform();
            Assert.That(child.IsPoseNeutralizedForFiniteProxy, Is.True);

            Vector3 tag = RadialVfxAnchorTable.PlaceholderPosition(3);
            child.SetPresentationPlaceholder(tag);
            Assert.That(child.IsPresentationPlaceholderApplied(), Is.True);
            Assert.That(Vector3.Distance(childObject.transform.position, tag), Is.LessThan(0.001f));
            Assert.That(Vector3.Distance(childObject.transform.lossyScale, Vector3.one), Is.LessThan(1e-3f));
            Assert.That(Quaternion.Angle(childObject.transform.rotation, Quaternion.Euler(40f, 0f, 0f) * childRotation),
                Is.LessThan(0.01f), "回転は論理姿勢のまま（VFX のカメラ正対の計算が使う）。");
            Assert.That(child.LocalPosition, Is.EqualTo(Vector("1000", "0", "0")), "論理姿勢は変えません。");

            child.ClearPresentationPlaceholder();
            Assert.That(child.HasPresentationPlaceholder, Is.False);
            Assert.That(childObject.transform.localPosition, Is.EqualTo(Vector3.zero),
                "外すと通常の代理（float で表せない world 姿勢は原点）へ戻ります。");
        }

        /// <summary>
        /// VFX の生成・破棄や Camera の入れ替えを繰り返しても、(Renderer, Camera) ごとの履歴が
        /// 増え続けないこと。Release した Renderer の履歴は消えます。
        /// </summary>
        [Test]
        public void ReleaseDropsTheRendererHistories_AndTheCountDoesNotGrow()
        {
            RadialVfxAnchorTable.Clear();
            Assert.That(RadialVfxAnchorTable.HistoryCount, Is.Zero);
            try
            {
                for (int round = 0; round < 5; round++)
                {
                    GameObject owner = Create("History renderer " + round);
                    var renderer = owner.AddComponent<MeshRenderer>();
                    RadialVfxAnchorTable.BeginRefresh();
                    Assert.That(RadialVfxAnchorTable.AssignSlotForTesting(renderer), Is.True);
                    for (ulong camera = 1; camera <= 3; camera++)
                    {
                        RadialVfxAnchorTable.RecordHistoryForTesting(renderer, camera + (ulong)round * 10, Time.frameCount);
                    }
                    Assert.That(RadialVfxAnchorTable.HistoryCount, Is.EqualTo(3));

                    // 今回の収集で再登録されない = 割り当てが外れる。履歴も同時に消えること。
                    RadialVfxAnchorTable.EndRefresh();
                    Assert.That(RadialVfxAnchorTable.TryGetSlot(renderer, out _), Is.False);
                    Assert.That(RadialVfxAnchorTable.HistoryCount, Is.Zero,
                        "Release した Renderer の履歴が残っています（round " + round + "）。");
                }
            }
            finally
            {
                RadialVfxAnchorTable.Clear();
            }
        }

        /// <summary>Camera が入れ替わって使われなくなった履歴は、一定フレーム後に捨てられます。</summary>
        [Test]
        public void StaleHistories_OfReplacedCameras_ArePruned()
        {
            RadialVfxAnchorTable.Clear();
            GameObject owner = Create("Stale history renderer");
            var renderer = owner.AddComponent<MeshRenderer>();
            try
            {
                int now = Time.frameCount;
                RadialVfxAnchorTable.RecordHistoryForTesting(renderer, 1, now - RadialVfxAnchorTable.HistoryStaleFrames - 1);
                RadialVfxAnchorTable.RecordHistoryForTesting(renderer, 2, now - RadialVfxAnchorTable.HistoryStaleFrames);
                RadialVfxAnchorTable.RecordHistoryForTesting(renderer, 3, now);
                Assert.That(RadialVfxAnchorTable.HistoryCount, Is.EqualTo(3));

                RadialVfxAnchorTable.PruneStaleHistories(now);

                Assert.That(RadialVfxAnchorTable.HistoryCount, Is.EqualTo(2),
                    "閾値を超えた古い Camera の履歴だけが消えます。");
            }
            finally
            {
                RadialVfxAnchorTable.Clear();
            }
        }

        [Test]
        public void ReleaseDropsTheHistories_OfADestroyedRenderer()
        {
            RadialVfxAnchorTable.Clear();
            try
            {
                GameObject owner = Create("Destroyed history renderer");
                var renderer = owner.AddComponent<MeshRenderer>();
                RadialVfxAnchorTable.BeginRefresh();
                Assert.That(RadialVfxAnchorTable.AssignSlotForTesting(renderer), Is.True);
                RadialVfxAnchorTable.RecordHistoryForTesting(renderer, 7, Time.frameCount);
                RadialVfxAnchorTable.RecordHistoryForTesting(renderer, 8, Time.frameCount);
                Assert.That(RadialVfxAnchorTable.HistoryCount, Is.EqualTo(2));

                Object.DestroyImmediate(owner);
                RadialVfxAnchorTable.EndRefresh();
                Assert.That(RadialVfxAnchorTable.HistoryCount, Is.Zero,
                    "破棄された Renderer の履歴が残っています。");
            }
            finally
            {
                RadialVfxAnchorTable.Clear();
            }
        }

        [Test]
        public void PresentationPlaceholderDoesNotApplyInsidePhysicalSafety()
        {
            GameObject target = Create("Near VFX owner");
            Omni.Logical.Transform logical = target.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("12", "-3", "40");
            logical.SyncUnityTransform();

            logical.SetPresentationPlaceholder(RadialVfxAnchorTable.PlaceholderPosition(0));
            Assert.That(target.transform.position, Is.EqualTo(new Vector3(12f, -3f, 40f)),
                "安全域内の Unity Transform は正本なので、実値のままです。");
            Assert.That(logical.IsPresentationPlaceholderApplied(), Is.False);
            logical.ClearPresentationPlaceholder();
        }

        [Test]
        public void FarLogicalVfxIsDrawnFromThePerCameraAnchorTable()
        {
            Camera camera = CreateOwnerCamera("Anchor camera");
            GameObject vfxObject = Create("Far VFX");
            Omni.Logical.Transform logical = vfxObject.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition = Vector("0", "0", "1e15");
            Quaternion rotation = Quaternion.Euler(0f, 30f, 0f);
            logical.LocalRotation = Rotation(rotation);
            logical.SyncUnityTransform();
            var effect = vfxObject.AddComponent<VisualEffect>();
            effect.visualEffectAsset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(QuadFixturePath);
            Assert.That(effect.visualEffectAsset, Is.Not.Null, QuadFixturePath);
            Renderer renderer = vfxObject.GetComponent<Renderer>();
            Assert.That(renderer, Is.Not.Null);

            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);

            Assert.That(RadialVfxAnchorTable.TryGetSlot(renderer, out int slot), Is.True,
                "安全域外の Logical Transform を持つ VFX は、精密な経路の番号を持ちます。");
            Assert.That(RadialGlobalRenderSystem.IsSharedUnityTransformBoundsTarget(renderer), Is.False,
                "Unity の座標を絶対の Logical として読む共有の経路へ入れてはいけません。");
            Assert.That(RadialVfxAnchorTable.TryDecodeSlot(vfxObject.transform.position, out int decoded), Is.True);
            Assert.That(decoded, Is.EqualTo(slot));
            Assert.That(Quaternion.Angle(vfxObject.transform.rotation, rotation), Is.LessThan(0.01f));

            Vector4[] table = Shader.GetGlobalVectorArray("_OmniVfxAnchors");
            Assert.That(table, Is.Not.Null);
            Assert.That(table.Length, Is.GreaterThanOrEqualTo(RadialVfxAnchorTable.Capacity * RadialVfxAnchorTable.Stride));
            int offset = slot * RadialVfxAnchorTable.Stride;
            Vector4 center = table[offset];
            Vector4 info = table[offset + 1];
            Assert.That(info.y, Is.EqualTo(1f), "このカメラでは表が有効です。");
            double scale = System.Math.Pow(2.0, center.w);
            Assert.That(center.z * scale, Is.EqualTo(1e15).Within(1e15 * 1e-6),
                "(対象 − 写像の中心) を Logical 精度から作ります。");
            Assert.That(System.Math.Abs(center.x * scale), Is.LessThan(1.0));
            Assert.That(System.Math.Abs(center.y * scale), Is.LessThan(1.0));
            Vector4 viewPosition = table[offset + 12];
            Vector3 expectedView = Quaternion.Inverse(rotation) * new Vector3(0f, 0f, -1e15f);
            Assert.That(Vector3.Distance(viewPosition, expectedView), Is.LessThan(1e15f * 1e-5f),
                "VFX の局所空間でのカメラの位置は、回転の逆で写した (眼 − 対象) です。");

            Assert.That(vfxObject.transform.position.magnitude, Is.LessThan(0.6f),
                "VFX 自身の Bounds でカリングされるので、代理は原点（安全域外の Radial カメラの Unity 位置）の近くに置きます。");

            logical.LocalPosition = Vector("0", "0", "50");
            logical.SyncUnityTransform();
            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);

            Assert.That(RadialVfxAnchorTable.TryGetSlot(renderer, out _), Is.False,
                "安全域へ戻ると番号を外します。");
            Assert.That(logical.HasPresentationPlaceholder, Is.False);
            Assert.That(Vector3.Distance(vfxObject.transform.position, new Vector3(0f, 0f, 50f)), Is.LessThan(1e-3f));
        }

        private GameObject Create(string name)
        {
            var gameObject = new GameObject(name);
            m_Objects.Add(gameObject);
            return gameObject;
        }

        private Camera CreateOwnerCamera(string name)
        {
            GameObject gameObject = Create(name);
            Camera camera = gameObject.AddComponent<Camera>();
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 1000f;
            RadialCamera driver = gameObject.AddComponent<RadialCamera>();
            return camera;
        }

        private static Omni.Logical.Quaternion Rotation(Quaternion value)
        {
            Assert.That(Omni.Logical.Quaternion.TryFromFloat4(
                value.x, value.y, value.z, value.w, out Omni.Logical.Quaternion rotation), Is.True);
            return rotation;
        }

        private static Omni.Logical.Vector3 Vector(string x, string y, string z) => Omni.Editor.Manager.Tests.LogicalTestValues.Vector(x, y, z);
    }
}
