using Omni.Editor.Manager.Tests;
using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>
    /// 高精度(仮想)ビューポートを「誰が拒否できるか」の契約を検証します。
    /// <para>
    /// <b>この境界を間違えると症状が極めて分かりにくくなります。</b>実機では未対応マテリアルを
    /// 持つ<c>Cube</c>が1個あるだけで仮想ビューポート全体が拒否され、Scene Viewは安全域の外を
    /// 表現する手段を失っていました。その結果、論理ピボットが安全域外へ出た瞬間に物理ピボットが
    /// 原点へピン留めされ、「飛行するとワールド原点が画面中央へ吸い寄せられ、いくら速度を
    /// 上げても進まない」という、原因の見えない症状になりました。しかもその<c>Cube</c>は
    /// 対数Scene Viewでは<c>forceRenderingOff</c>で必ず隠されており、<b>一度も描かれません</b>。
    /// </para>
    /// <para>
    /// 収集条件の非対称性がこの状況を作ります。<see cref="RadialGlobalRenderSystem.UsesRadialShader"/>は
    /// <b>いずれか1つ</b>がRadialマテリアルなら収集対象にしますが、高精度座標の可否は
    /// <b>全て</b>が対応している必要があります。したがって「Radialマテリアル＋素のマテリアル」の
    /// 複数マテリアルRendererが、まさに収集対象かつ未対応という組み合わせになります。
    /// </para>
    /// </summary>
    [TestFixture]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "SceneViewLogicalViewportVetoTests")]
    public class SceneViewViewportVetoTests
    {
        private readonly List<GameObject> m_Created = new List<GameObject>();
        private readonly List<Material> m_Materials = new List<Material>();

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < m_Created.Count; i++)
            {
                if (m_Created[i] != null)
                {
                    Object.DestroyImmediate(m_Created[i]);
                }
            }

            m_Created.Clear();

            for (int i = 0; i < m_Materials.Count; i++)
            {
                if (m_Materials[i] != null)
                {
                    Object.DestroyImmediate(m_Materials[i]);
                }
            }

            m_Materials.Clear();
            RadialGlobalRenderSystem.MarkDirty();
        }

        [Test]
        public void TryGetViewportVeto()
        {
            {
                //対応マテリアルだけなら拒否されないテスト
                CreateTarget("Supported", supported: true, logical: false);
                RadialGlobalRenderSystem.MarkDirty();

                Assert.That(
                    RadialGlobalRenderSystem.TryGetViewportVeto(out string _), Is.False,
                    "対応マテリアルだけなのに拒否されています。");
                Assert.That(
                    RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.True);
            }
            {
                //LogicalTransform配下の未対応マテリアルは拒否権を持たないテスト。
                //この経路では必ず隠されるため、誤配置しようがない。
                GameObject hidden = CreateTarget("Hidden", supported: false, logical: true);
                RadialGlobalRenderSystem.MarkDirty();

                Assert.That(
                    RadialGlobalRenderSystem.TryGetViewportVeto(out string _), Is.False,
                    "隠される対象が仮想ビューポートを拒否しています。");

                Object.DestroyImmediate(hidden);
                m_Created.Remove(hidden);
            }
            {
                //LogicalTransform配下でない未対応マテリアルは拒否するテスト。
                //こちらは素のfloat座標でそのまま描かれるので、仮想原点へ移ると破綻する。
                CreateTarget("Drawn", supported: false, logical: false);
                RadialGlobalRenderSystem.MarkDirty();

                Assert.That(
                    RadialGlobalRenderSystem.TryGetViewportVeto(out string reason), Is.True,
                    "実際に描かれる未対応対象が拒否されていません。");
                Assert.That(reason, Does.Contain("Drawn"),
                    "拒否理由が対象を名指ししていません。原因の切り分けに実測が要る状態です。");
                Assert.That(
                    RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.False);
            }
        }

        /// <summary>
        /// BRGがScene Meshを正常所有している場合、Legacy側の収集リストが空でも
        /// 「Radial対象なし」として高精度Scene Viewを拒否してはなりません。
        /// </summary>
        [Test]
        public void TryGetViewportVeto_ActiveBrgOnlyTarget_DoesNotReportEmptyScene()
        {
            System.Func<bool> previous =
                RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider;
            try
            {
                RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider = () => true;
                RadialGlobalRenderSystem.MarkDirty();

                Assert.That(
                    RadialGlobalRenderSystem.TryGetViewportVeto(out string reason),
                    Is.False,
                    $"BRG Residentが存在するのに高精度Scene Viewが拒否されました: {reason}");
                Assert.That(
                    RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.True);
            }
            finally
            {
                RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider = previous;
                RadialGlobalRenderSystem.MarkDirty();
            }
        }

        [Test]
        public void FourThousandTargets_AfterRefresh_VetoQueriesAreCachedAndAllocationFree()
        {
            Shader radial = Shader.Find("Omni/RadialGlobalLit");
            Assert.That(radial, Is.Not.Null, "Omni/RadialGlobalLitシェーダーが見つかりません。");
            var radialMaterial = new Material(radial);
            m_Materials.Add(radialMaterial);

            m_Created.Capacity = System.Math.Max(m_Created.Capacity, 4000);
            MeshRenderer changedRenderer = null;
            for (int i = 0; i < 4000; i++)
            {
                var target = new GameObject(
                    i == 0 ? "CachedVetoChangedTarget" : "CachedVetoSupportedTarget",
                    typeof(MeshRenderer));
                m_Created.Add(target);
                MeshRenderer renderer = target.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = radialMaterial;
                changedRenderer ??= renderer;
            }

            RadialGlobalRenderSystem.MarkDirty();
            bool initialVeto = RadialGlobalRenderSystem.TryGetViewportVeto(
                out string initialReason);
            var initialWork = RadialGlobalRenderSystem.ViewportVetoCacheWork;

            // JIT等の一度限りのコストを測定区間へ混ぜないよう、同じO(1)経路を先に通します。
            for (int i = 0; i < 16; i++)
            {
                Assert.That(
                    RadialGlobalRenderSystem.TryGetViewportVeto(out string warmupReason),
                    Is.EqualTo(initialVeto));
                Assert.That(warmupReason, Is.SameAs(initialReason));
                Assert.That(
                    RadialGlobalRenderSystem.SupportsSceneViewViewport(),
                    Is.EqualTo(!initialVeto));
            }

            long allocatedBefore = System.GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 4096; i++)
            {
                bool veto = RadialGlobalRenderSystem.TryGetViewportVeto(
                    out string repeatedReason);
                if (veto != initialVeto || !ReferenceEquals(repeatedReason, initialReason) ||
                    RadialGlobalRenderSystem.SupportsSceneViewViewport() == initialVeto)
                {
                    Assert.Fail("キャッシュ済みveto問い合わせの結果または理由参照が変化しました。");
                }
            }
            long allocatedAfter = System.GC.GetAllocatedBytesForCurrentThread();
            var repeatedWork = RadialGlobalRenderSystem.ViewportVetoCacheWork;

            Assert.That(repeatedWork.Refreshes, Is.EqualTo(initialWork.Refreshes));
            Assert.That(repeatedWork.RendererScans, Is.EqualTo(initialWork.RendererScans));
            Assert.That(repeatedWork.MaterialReads, Is.EqualTo(initialWork.MaterialReads));
            Assert.That(allocatedAfter - allocatedBefore, Is.Zero,
                "定常問い合わせがmanaged allocationを発生させています。");

            Shader plain = Shader.Find("Unlit/Color");
            Assert.That(plain, Is.Not.Null, "Unlit/Colorシェーダーが見つかりません。");
            var plainMaterial = new Material(plain);
            m_Materials.Add(plainMaterial);
            changedRenderer.sharedMaterials = new[] { radialMaterial, plainMaterial };
            RadialGlobalRenderSystem.NotifyRendererCompatibilityChanged(changedRenderer);

            Assert.That(
                RadialGlobalRenderSystem.TryGetViewportVeto(out string changedReason),
                Is.True);
            Assert.That(changedReason, Does.Contain("CachedVetoChangedTarget"));
            var refreshedWork = RadialGlobalRenderSystem.ViewportVetoCacheWork;
            Assert.That(refreshedWork.Refreshes, Is.EqualTo(initialWork.Refreshes + 1),
                "1回のdirty通知でveto cacheが複数回再計算されました。");

            for (int i = 0; i < 128; i++)
            {
                Assert.That(
                    RadialGlobalRenderSystem.TryGetViewportVeto(out string repeatedReason),
                    Is.True);
                Assert.That(repeatedReason, Is.SameAs(changedReason),
                    "拒否理由が問い合わせ時に再生成されています。");
            }

            var finalWork = RadialGlobalRenderSystem.ViewportVetoCacheWork;
            Assert.That(finalWork.Refreshes, Is.EqualTo(refreshedWork.Refreshes));
            Assert.That(finalWork.RendererScans, Is.EqualTo(refreshedWork.RendererScans));
            Assert.That(finalWork.MaterialReads, Is.EqualTo(refreshedWork.MaterialReads));
        }

        /// <summary>
        /// Radial収集対象になるRendererを作ります。
        /// <paramref name="supported"/>がfalseのときは素のマテリアルを1枠足して、
        /// 「収集対象だが高精度座標には未対応」という実機と同じ組み合わせを作ります。
        /// </summary>
        private GameObject CreateTarget(string name, bool supported, bool logical)
        {
            Shader radial = Shader.Find("Omni/RadialGlobalLit");
            Assert.That(radial, Is.Not.Null, "Omni/RadialGlobalLitシェーダーが見つかりません。");

            var radialMaterial = new Material(radial);
            m_Materials.Add(radialMaterial);

            var target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            target.name = name;
            m_Created.Add(target);

            MeshRenderer renderer = target.GetComponent<MeshRenderer>();
            if (supported)
            {
                renderer.sharedMaterials = new[] { radialMaterial };
            }
            else
            {
                Shader plain = Shader.Find("Unlit/Color");
                Assert.That(plain, Is.Not.Null, "Unlit/Colorシェーダーが見つかりません。");
                var plainMaterial = new Material(plain);
                m_Materials.Add(plainMaterial);
                renderer.sharedMaterials = new[] { radialMaterial, plainMaterial };
            }

            if (logical)
            {
                target.AddComponent<Omni.Logical.Transform>();
            }

            return target;
        }
    }
}
