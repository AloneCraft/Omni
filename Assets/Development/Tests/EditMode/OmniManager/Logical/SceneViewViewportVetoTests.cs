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

                // UIが「対数レンダリングへ切替」と「対象を選択」を案内できるよう、種類と対象を返す。
                Assert.That(
                    RadialGlobalRenderSystem.TryGetViewportVeto(
                        out ViewportVetoKind kind, out Object culprit),
                    Is.True);
                Assert.That(kind, Is.EqualTo(ViewportVetoKind.StandardMaterial));
                Assert.That(culprit, Is.Not.Null);
                Assert.That(culprit.name, Is.EqualTo("Drawn"));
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

        /// <summary>Logical親の追加直後に、保持済みvetoが明示dirty通知なしで更新されることを確認します。</summary>
        [Test]
        public void WarmVeto_AddLogicalAncestor_ReevaluatesBeforeEditorUpdate()
        {
            GameObject target = CreateTarget(
                "HierarchyVetoMixedTarget", supported: false, logical: false);
            MeshRenderer renderer = target.GetComponent<MeshRenderer>();
            var parent = new GameObject("HierarchyVetoLogicalParent");
            m_Created.Add(parent);
            target.transform.SetParent(parent.transform, false);

            // ClearAllは収集cacheのリセットです。初回購読の再現ではありません。
            RadialGlobalRenderSystem.ClearAll();
            Assert.That(
                RadialGlobalRenderSystem.TryGetViewportVeto(out string initialReason),
                Is.True);
            Assert.That(initialReason, Does.Contain(target.name));
            Assert.That(RadialGlobalRenderSystem.Targets, Has.Member(renderer));
            var before = RadialGlobalRenderSystem.ViewportVetoCacheWork;

            // 同期Test内で変更直後に読むため、EditorのhierarchyChangedや
            // 次のRepaintによる救済を待ちません。明示dirty通知も行いません。
            parent.AddComponent<Omni.Logical.Transform>();

            Assert.That(
                RadialGlobalRenderSystem.TryGetViewportVeto(out string changedReason),
                Is.False,
                $"Logical配下で隠される未対応材質が古いvetoに残っています: {changedReason}");
            Assert.That(RadialGlobalRenderSystem.Targets, Has.Member(renderer),
                "材質とRendererは同じまま、Logical所有分類だけが変わる必要があります。");
            var refreshed = RadialGlobalRenderSystem.ViewportVetoCacheWork;
            Assert.That(refreshed.Refreshes, Is.EqualTo(before.Refreshes + 1));

            Assert.That(RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.True);
            Assert.That(RadialGlobalRenderSystem.Targets, Has.Member(renderer));
            Assert.That(RadialGlobalRenderSystem.ViewportVetoCacheWork,
                Is.EqualTo(refreshed),
                "変更のない再読取りで収集・材質走査を繰り返してはいけません。");
        }

        /// <summary>Logical対象の有効・無効切替が、初回収集後の対象一覧とveto cacheへ同期反映されることを確認します。</summary>
        [Test]
        public void LogicalTarget_InactiveActiveInactive_RefreshesColdAndWarmCollections()
        {
            GameObject control = CreateTarget(
                "HierarchyCollectionControl", supported: true, logical: false);
            MeshRenderer controlRenderer = control.GetComponent<MeshRenderer>();
            GameObject target = CreateTarget(
                "HierarchyCollectionLogicalTarget", supported: true, logical: true);
            MeshRenderer renderer = target.GetComponent<MeshRenderer>();
            target.SetActive(false);

            // coldなのは対象一覧とveto cacheです。Globalの購読寿命は変更しません。
            // controlは空Sceneのveto規約と、この対象のmembership変化を分けます。
            RadialGlobalRenderSystem.ClearAll();
            Assert.That(RadialGlobalRenderSystem.Targets, Has.Member(controlRenderer));
            Assert.That(RadialGlobalRenderSystem.Targets, Has.No.Member(renderer));
            Assert.That(RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.True);
            var cold = RadialGlobalRenderSystem.ViewportVetoCacheWork;

            target.SetActive(true);

            Assert.That(RadialGlobalRenderSystem.Targets, Has.Member(renderer));
            Assert.That(RadialGlobalRenderSystem.Targets, Has.Member(controlRenderer));
            Assert.That(RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.True);
            var active = RadialGlobalRenderSystem.ViewportVetoCacheWork;
            Assert.That(active.Refreshes, Is.EqualTo(cold.Refreshes + 1));

            target.SetActive(false);

            Assert.That(RadialGlobalRenderSystem.Targets, Has.No.Member(renderer));
            Assert.That(RadialGlobalRenderSystem.Targets, Has.Member(controlRenderer));
            Assert.That(RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.True);
            var inactive = RadialGlobalRenderSystem.ViewportVetoCacheWork;
            Assert.That(inactive.Refreshes, Is.EqualTo(active.Refreshes + 1));

            Assert.That(RadialGlobalRenderSystem.Targets, Has.No.Member(renderer));
            Assert.That(RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.True);
            Assert.That(RadialGlobalRenderSystem.ViewportVetoCacheWork,
                Is.EqualTo(inactive));
        }

        /// <summary>階層通知中の失効順を記録し、lifecycle終了までにGlobal cacheが失効することを確認します。</summary>
        [Test]
        public void HierarchyNotification_InvalidatesGlobalCacheBeforeLifecycleReturns()
        {
            CreateTarget(
                "HierarchyNotificationControl", supported: true, logical: false);
            GameObject target = CreateTarget(
                "HierarchyNotificationLogicalTarget", supported: true, logical: true);
            MeshRenderer renderer = target.GetComponent<MeshRenderer>();
            Omni.Logical.Transform logical =
                target.GetComponent<Omni.Logical.Transform>();

            RadialGlobalRenderSystem.ClearAll();
            Assert.That(RadialGlobalRenderSystem.Targets, Has.Member(renderer));
            Assert.That(RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.True);
            var baseline = OmniRenderCacheCoherency.Capture();
            const OmniRenderCacheDomain domains =
                OmniRenderCacheDomain.RendererCompatibility |
                OmniRenderCacheDomain.RendererState;
            var cacheCurrentDuringNotifications = new List<bool>();

            System.Action<Omni.Logical.Transform> observe = changed =>
            {
                if (changed == logical)
                {
                    // observerは記録だけを行い、Assert例外や再収集によって
                    // 後続の製品通知を妨げないようにします。
                    cacheCurrentDuringNotifications.Add(
                        OmniRenderCacheCoherency.IsCurrent(in baseline, domains));
                }
            };
            Omni.Logical.Transform.RenderHierarchyChanged += observe;
            try
            {
                target.SetActive(false);

                Assert.That(cacheCurrentDuringNotifications, Is.Not.Empty,
                    "所有対象のlifecycle変更が階層通知を通っていません。");
                Assert.That(
                    OmniRenderCacheCoherency.IsCurrent(in baseline, domains),
                    Is.False,
                    "lifecycle呼出しから戻るまでにGlobalの派生cacheを失効させる必要があります。");
                Assert.That(RadialGlobalRenderSystem.Targets, Has.No.Member(renderer));
                Assert.That(RadialGlobalRenderSystem.SupportsSceneViewViewport(), Is.True);

                // 現行では通知配送の後にGlobal.MarkDirtyが呼ばれます。
                // この途中順序は証跡へ残し、受信者の登録順を恒久仕様に固定しません。
                TestContext.WriteLine(
                    "Hierarchy notification observation: globalCacheCurrentDuring=[" +
                    string.Join(",", cacheCurrentDuringNotifications) +
                    "], globalCacheInvalidatedBeforeLifecycleReturned=True");
            }
            finally
            {
                Omni.Logical.Transform.RenderHierarchyChanged -= observe;
            }
        }

        [Test]
        public void AdditionalSharedCameraPacketTargets_ComposeAndDisposeRequirementsIndependently()
        {
            System.Func<bool> previous =
                RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider;
            System.IDisposable globalOnly = null;
            System.IDisposable sceneContent = null;
            try
            {
                RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider =
                    () => false;
                globalOnly = RadialGlobalRenderSystem
                    .RegisterAdditionalSharedCameraPacketTargetProvider(() =>
                        RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements
                            .GlobalShaderPacket);
                sceneContent = RadialGlobalRenderSystem
                    .RegisterAdditionalSharedCameraPacketTargetProvider(() =>
                        RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements
                            .GlobalShaderPacket |
                        RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements
                            .SceneViewViewportContent);

                Assert.That(
                    RadialGlobalRenderSystem
                        .GetAdditionalSharedCameraPacketTargetRequirements(),
                    Is.EqualTo(
                        RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements
                            .GlobalShaderPacket |
                        RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements
                            .SceneViewViewportContent),
                    "Entities Graphics参加だけでBRG専用camera-relative flagを立ててはいけません。");

                globalOnly.Dispose();
                globalOnly.Dispose();
                Assert.That(
                    RadialGlobalRenderSystem
                        .GetAdditionalSharedCameraPacketTargetRequirements(),
                    Is.EqualTo(
                        RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements
                            .GlobalShaderPacket |
                        RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements
                            .SceneViewViewportContent),
                    "一方の登録解除が別ownerの登録まで解除しています。");

                sceneContent.Dispose();
                Assert.That(
                    RadialGlobalRenderSystem
                        .GetAdditionalSharedCameraPacketTargetRequirements(),
                    Is.EqualTo(
                        RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements.None));
            }
            finally
            {
                globalOnly?.Dispose();
                sceneContent?.Dispose();
                RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider = previous;
                RadialGlobalRenderSystem.MarkDirty();
            }
        }

        [Test]
        public void TryGetViewportVeto_GlobalOnlyTargetDoesNotClaimSceneViewContent()
        {
            System.Func<bool> previous =
                RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider;
            System.IDisposable globalOnly = null;
            System.IDisposable sceneContent = null;
            try
            {
                RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider =
                    () => false;
                globalOnly = RadialGlobalRenderSystem
                    .RegisterAdditionalSharedCameraPacketTargetProvider(() =>
                        RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements
                            .GlobalShaderPacket);

                Assert.That(
                    RadialGlobalRenderSystem.TryGetViewportVeto(out string _),
                    Is.True,
                    "Game Camera専用の外部drawだけでScene Viewを利用可能にしてはいけません。");

                sceneContent = RadialGlobalRenderSystem
                    .RegisterAdditionalSharedCameraPacketTargetProvider(() =>
                        RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements
                            .GlobalShaderPacket |
                        RadialGlobalRenderSystem.SharedCameraPacketTargetRequirements
                            .SceneViewViewportContent);
                Assert.That(
                    RadialGlobalRenderSystem.TryGetViewportVeto(out string reason),
                    Is.False,
                    $"Scene Viewへ提出する外部対象が存在するのに拒否されました: {reason}");
            }
            finally
            {
                globalOnly?.Dispose();
                sceneContent?.Dispose();
                RadialGlobalRenderSystem.AdditionalSharedCameraPacketTargetProvider = previous;
                RadialGlobalRenderSystem.MarkDirty();
            }
        }

        /// <summary>枝通知が失敗した場合は、後続のGlobal失効へ進まない既存の例外順序を保持します。</summary>
        [Test]
        public void HierarchyNotification_ThrowingBranchSubscriber_DoesNotInvalidateGlobal()
        {
            GameObject target = CreateTarget(
                "HierarchyExceptionTarget", supported: true, logical: true);
            Omni.Logical.Transform logical = target.GetComponent<Omni.Logical.Transform>();
            RadialGlobalRenderSystem.ClearAll();
            RadialGlobalRenderSystem.EnsureTargetsCollected();
            var baseline = OmniRenderCacheCoherency.Capture();
            const OmniRenderCacheDomain domains =
                OmniRenderCacheDomain.RendererCompatibility | OmniRenderCacheDomain.RendererState;
            var expected = new System.InvalidOperationException("Owned hierarchy notification failure");
            System.Action<Omni.Logical.Transform> throwForTarget = changed =>
            {
                if (changed == logical)
                {
                    throw expected;
                }
            };
            var notify = typeof(Omni.Logical.Transform).GetMethod(
                "NotifyCollectionsChanged",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.That(notify, Is.Not.Null);

            Omni.Logical.Transform.RenderHierarchyChanged += throwForTarget;
            try
            {
                // Unityのlifecycle配送は例外をログ化するため、この低レベル通知契約は
                // 通知本体を直接呼んで検証します。実入力やlifecycle全体の代用ではありません。
                var actual = Assert.Throws<System.Reflection.TargetInvocationException>(
                    () => notify.Invoke(logical, null));
                Assert.That(actual.InnerException, Is.SameAs(expected));
                Assert.That(OmniRenderCacheCoherency.IsCurrent(in baseline, domains), Is.True,
                    "先行する枝通知が失敗した後にGlobal失効を配送してはいけません。");
            }
            finally
            {
                Omni.Logical.Transform.RenderHierarchyChanged -= throwForTarget;
            }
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
