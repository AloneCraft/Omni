using Omni.Editor.Viewport;
using Omni.Editor.Manager.Tests;
using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>
    /// 安全域外Rendererのカリング用Bounds上書きに関する回帰テストです。
    /// </summary>
    [TestFixture]
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "LogicalRenderProxyRegistryTests")]
    public sealed class RenderProxyRegistryTests
    {
        private readonly List<GameObject> m_CreatedObjects=new();
        private readonly List<Material> m_CreatedMaterials=new();

        [TearDown]
        public void TearDown()
        {
            Omni.Logical.RenderProxyRegistry.RestoreAll();
            Omni.Logical.PhysicalSafety.ResetDefaults();
            Omni.Logical.OmniCullingDebug.ResetDefaults();
            for(int i=this.m_CreatedObjects.Count-1;i>=0;i--)
            {
                if(this.m_CreatedObjects[i]!=null)
                {
                    Object.DestroyImmediate(this.m_CreatedObjects[i]);
                }
            }

            this.m_CreatedObjects.Clear();
            for(int i=this.m_CreatedMaterials.Count-1;i>=0;i--)
            {
                if(this.m_CreatedMaterials[i]!=null)
                {
                    Object.DestroyImmediate(this.m_CreatedMaterials[i]);
                }
            }

            this.m_CreatedMaterials.Clear();
        }

        [Test]
        public void IsCullingBoundsOverridden()
        {
            Renderer source=this.CreateSphere("Bounds identity",new global::UnityEngine.Vector3(0.0f,0.0f,12289.5f),8192.0f);
            Camera camera=this.CreateCamera("Identity camera",global::UnityEngine.Vector3.zero);
            {
                //安全域外の元Rendererが上書き対象として識別されることのテスト
                Assert.That(this.TryPrepareTarget(source,camera,out Renderer _),Is.True);
                Assert.That(Omni.Logical.RenderProxyRegistry.IsCullingBoundsOverridden(source),Is.True);
            }
            {
                //nullでも例外にならないことのテスト
                Assert.That(Omni.Logical.RenderProxyRegistry.IsCullingBoundsOverridden(null),Is.False);
            }
            {
                //復元後は識別対象から外れることのテスト
                Omni.Logical.RenderProxyRegistry.RestoreAll();
                Assert.That(Omni.Logical.RenderProxyRegistry.IsCullingBoundsOverridden(source),Is.False);
            }
        }

        [Test]
        public void TryPrepare()
        {
            Renderer source=this.CreateSphere("Bounds source",new global::UnityEngine.Vector3(0.0f,0.0f,12289.5f),8192.0f);
            {
                //カメラが安全域の内側にあるとき、描画対象が元Renderer自身のまま
                //カリング用Boundsだけがカメラを包むことのテスト
                Camera camera=this.CreateCamera("Near origin",new global::UnityEngine.Vector3(0.0f,0.0f,0.0f));
                Assert.That(this.TryPrepareTarget(source,camera,out Renderer target),Is.True);
                AssertRendersSourceItself(source,target);
                AssertCullingBoundsCoverCamera(camera,source);
            }
            {
                //カメラが安全域の外にあっても同じであることのテスト。
                //以前は代理GameObjectが原点へ落ちており、視線を少し振るだけで錐台外へ出て
                //安全域外のコンテンツが丸ごと消えていた（カメラ位置 (11407,3550,5688) の回帰）。
                Camera camera=this.CreateCamera("Far from origin",new global::UnityEngine.Vector3(11407.16f,3550.27f,5688.30f));
                Assert.That(this.TryPrepareTarget(source,camera,out Renderer target),Is.True);
                AssertRendersSourceItself(source,target);
                AssertCullingBoundsCoverCamera(camera,source);
            }
        }

        [Test]
        public void TryPrepare_HugeTransform_KeepsWorldBoundsAtCamera()
        {
            // S02/Galaxy相当の巨大Transformでは、camera中心をlocalBoundsへ逆変換すると
            // float丸めで数十kmずれ、専用GPU Pickerだけ当たってForward描画が消えていました。
            Renderer source=this.CreateSphere(
                "Huge transform bounds",new global::UnityEngine.Vector3(0.0f,0.0f,1.0e12f),1.0e9f);
            Camera camera=this.CreateCamera(
                "Huge transform camera",new global::UnityEngine.Vector3(227920.6f,-25010.33f,-99632.61f));

            Assert.That(this.TryPrepareTarget(source,camera,out Renderer target),Is.True);
            AssertRendersSourceItself(source,target);
            Assert.That(
                global::UnityEngine.Vector3.Distance(source.bounds.center,camera.transform.position),
                Is.LessThan(0.1f),
                "world custom Boundsの中心は巨大Transformの逆変換精度に依存してはいけません。");
            AssertCullingBoundsCoverCamera(camera,source);
        }

        [Test]
        public void TryPrepare_CompatibilityOffsetIsIgnored()
        {
            // 互換オーバーロードへ渡す旧引数はBounds計算へ影響しません。
            Renderer source=this.CreateSphere(
                "Bounds offset source",new global::UnityEngine.Vector3(0.0f,0.0f,12289.5f),8192.0f);
            Camera camera=this.CreateCamera("Offset camera",new global::UnityEngine.Vector3(0.0f,0.0f,0.0f));
            Assert.That(Omni.Logical.RenderPose.TryResolve(source.transform,out Omni.Logical.RenderPose pose),Is.True);

            // 旧引数へ任意の値を渡しても、有限で等方な固定サイズを維持します。
            var cullingAnchorOffset=new global::UnityEngine.Vector3(50.0f,180.0f,600.0f);
            Assert.That(
                Omni.Logical.RenderProxyRegistry.TryPrepare(
                    source,camera,in pose,cullingAnchorOffset,
                    out Renderer target,out Omni.Logical.PhysicalSafetyResult _),
                Is.True);
            AssertRendersSourceItself(source,target);

            Bounds bounds=source.bounds;
            global::UnityEngine.Vector3 frustumApex=camera.transform.position;
            Assert.That(
                bounds.Contains(frustumApex),Is.True,
                "カメラ中心を包むBoundsでなければなりません。");
            Assert.That(
                bounds.extents.x,Is.EqualTo(8.0f).Within(0.01f),
                "互換引数によって半径が変化してはいけません。");
            Assert.That(
                bounds.extents.y,Is.EqualTo(bounds.extents.x).Within(0.01f),
                "Boundsは回転に依存しない等方半径でなければなりません。");
            Assert.That(
                bounds.extents.z,Is.EqualTo(bounds.extents.x).Within(0.01f));
        }

        [Test]
        public void TryPrepare_CompatibilityOffsetIsIgnoredForRotatedTargets()
        {
            // 対象がワールド回転を持つ場合でも、Boundsはカメラ中心を包む
            // 有限・等方の契約を維持します。
            Renderer source=this.CreateSphere(
                "Rotated offset source",new global::UnityEngine.Vector3(0.0f,0.0f,12289.5f),8192.0f);
            source.transform.rotation=global::UnityEngine.Quaternion.Euler(0.0f,0.0f,45.0f);
            Camera camera=this.CreateCamera("Rotated offset camera",new global::UnityEngine.Vector3(0.0f,0.0f,0.0f));
            Assert.That(Omni.Logical.RenderPose.TryResolve(source.transform,out Omni.Logical.RenderPose pose),Is.True);

            var cullingAnchorOffset=new global::UnityEngine.Vector3(1_000_000.0f,0.0f,0.0f);
            Assert.That(
                Omni.Logical.RenderProxyRegistry.TryPrepare(
                    source,camera,in pose,cullingAnchorOffset,
                    out Renderer _,out Omni.Logical.PhysicalSafetyResult _),
                Is.True);

            Bounds bounds=source.bounds;
            global::UnityEngine.Vector3 frustumApex=camera.transform.position;
            Assert.That(
                bounds.Contains(frustumApex),Is.True,
                "対象が回転している場合でもカメラ中心を含まなければなりません。");
        }

        [Test]
        public void TryGetProxyDiagnostics()
        {
            Renderer source=this.CreateSphere("Bounds diagnostics",new global::UnityEngine.Vector3(0.0f,0.0f,12289.5f),8192.0f);
            {
                //上書き前は記録が無いことのテスト
                Assert.That(
                    Omni.Logical.RenderProxyRegistry.TryGetProxyDiagnostics(
                        source,out Omni.Logical.RenderProxyDiagnostics _),Is.False);
            }
            {
                //カリング用Boundsがカメラの至近を包み、今フレーム同期されていることのテスト
                Camera camera=this.CreateCamera("Diagnostics camera",new global::UnityEngine.Vector3(11407.16f,3550.27f,5688.30f));
                Assert.That(this.TryPrepareTarget(source,camera,out Renderer _),Is.True);
                Assert.That(
                    Omni.Logical.RenderProxyRegistry.TryGetProxyDiagnostics(
                        source,out Omni.Logical.RenderProxyDiagnostics diagnostics),Is.True);

                Assert.That(diagnostics.BoundsOverridden,Is.True);
                Assert.That(diagnostics.Unsupported,Is.False);
                Assert.That(diagnostics.SourceForceRenderingOff,Is.False,
                    "元Rendererを抑制するとシーンビューでクリック選択できなくなります。");
                Assert.That(diagnostics.LastSynchronizedFrame,Is.EqualTo(Time.renderedFrameCount));
                Assert.That(
                    global::UnityEngine.Vector3.Distance(diagnostics.CullingBoundsCenter,camera.transform.position),
                    Is.LessThan(1.0f),
                    "カリング用Boundsがカメラから離れると、視線を振っただけで錐台から外れます。");
            }
        }

        [Test]
        public void TryPrepare_RecoversFromUnsupportedIsolation()
        {
            // 未対応隔離は一度立つと二度と降りず、安全域外の対象（直径8192m以上の球など）が
            // 永久に消えてピッキングパスからも外れる、という回帰の固定です。
            // マテリアルを正しく適用し直しても直らなかったのは、ProxyRecord側が
            // Unsupported=true を握り続け、IsSourceSuppressed が真のままだったためです。
            Renderer source=this.CreateSphere(
                "Unsupported recovery",new global::UnityEngine.Vector3(0.0f,0.0f,12289.5f),8192.0f);
            Camera camera=this.CreateCamera("Recovery camera",global::UnityEngine.Vector3.zero);
            Material[] supported=source.sharedMaterials;

            {
                //まず対応マテリアルで「描く」経路に乗ることを確認（前提の確認）
                Assert.That(this.TryPrepareTarget(source,camera,out Renderer _),Is.True);
                Assert.That(Omni.Logical.RenderProxyRegistry.IsSourceSuppressed(source),Is.False);
                Assert.That(source.forceRenderingOff,Is.False);
            }
            {
                //マテリアルを未対応にすると隔離され、forceRenderingOffが立つ
                source.sharedMaterials=new Material[0];
                Assert.That(this.TryPrepareTarget(source,camera,out Renderer _),Is.False);
                Assert.That(Omni.Logical.RenderProxyRegistry.IsSourceSuppressed(source),Is.True);
                Assert.That(source.forceRenderingOff,Is.True);
            }
            {
                //対応マテリアルへ戻したら隔離が解除され、再び描かれること。
                //ここが本命。以前はEnsureBoundsRecordが既存レコードをそのまま返していたため、
                //Unsupportedが永久に降りず、forceRenderingOffも戻りませんでした。
                source.sharedMaterials=supported;
                Assert.That(this.TryPrepareTarget(source,camera,out Renderer target),Is.True);
                Assert.That(
                    Omni.Logical.RenderProxyRegistry.IsSourceSuppressed(source),Is.False,
                    "未対応隔離が解除されないと、RestoreCameraScopedVisibilityが"+
                    "forceRenderingOffを戻さず対象が永久に消えます。");
                AssertRendersSourceItself(source,target);
            }
        }

        [Test]
        public void ResolveLocalExtent()
        {
            System.Reflection.MethodInfo method=typeof(Omni.Logical.RenderProxyRegistry).GetMethod(
                "ResolveLocalExtent",
                System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
            Assert.That(method,Is.Not.Null,"LogicalRenderProxyRegistry.ResolveLocalExtentが見つかりません。");

            {
                //通常のlossyScaleでは、これまでどおりworldExtent/scaleを返すことのテスト
                var result=(float)method.Invoke(null,new object[]{8192.0f,8.0f});
                Assert.That(result,Is.EqualTo(8.0f/8192.0f).Within(1.0e-6f));
            }
            {
                // LogicalTransformが安全域外で精度を落とした実値をUnity Transformへ書くように
                // なったことで、scaleが真にゼロに近い対象がこの経路へ到達し得るようになりました
                // （以前は中立化により常に1でした）。0を返すと非有限（無限大）になるため、
                // 下限でクランプして有限な値を返すことのテスト。
                var result=(float)method.Invoke(null,new object[]{0.0f,8.0f});
                Assert.That(float.IsFinite(result),Is.True);
                Assert.That(result,Is.EqualTo(8.0f/1.0e-6f).Within(1.0f));
            }
            {
                //極小scale(1e-9)でも、以前のように「worldExtentをそのまま返す」
                //（実際のワールド半径がnaメートル級まで潰れる）のではなく、
                //下限1e-6でクランプして除算することのテスト。
                var result=(float)method.Invoke(null,new object[]{1.0e-9f,8.0f});
                Assert.That(result,Is.EqualTo(8.0f/1.0e-6f).Within(1.0f));
            }
            {
                //非有限なscaleでは、従来どおりworldExtentをそのまま返すことのテスト
                var result=(float)method.Invoke(null,new object[]{float.NaN,8.0f});
                Assert.That(result,Is.EqualTo(8.0f));
            }
        }

        [Test]
        public void RestoreAll_DoesNotReleasePersistentBrgOwnership()
        {
            Renderer source=this.CreateSphere(
                nameof(RestoreAll_DoesNotReleasePersistentBrgOwnership),
                new global::UnityEngine.Vector3(0.0f,0.0f,12289.5f),
                8192.0f);
            Camera camera=this.CreateCamera(
                nameof(RestoreAll_DoesNotReleasePersistentBrgOwnership),
                global::UnityEngine.Vector3.zero);
            Assert.That(this.TryPrepareTarget(source,camera,out Renderer _),Is.True);
            RadialRendererSuppressionLease lease=
                RadialRendererSuppressionRegistry.AcquirePersistent(source);

            Omni.Logical.RenderProxyRegistry.RestoreAll();

            Assert.That(source.forceRenderingOff,Is.True);
            RadialRendererSuppressionRegistry.ReleasePersistent(lease);
            Assert.That(source.forceRenderingOff,Is.False);
        }

        [Test]
        public void PersistentOwnershipBeforeBoundsProxy_DoesNotBecomeProxyRestoreState()
        {
            Renderer source=this.CreateSphere(
                nameof(PersistentOwnershipBeforeBoundsProxy_DoesNotBecomeProxyRestoreState),
                new global::UnityEngine.Vector3(0.0f,0.0f,12289.5f),
                8192.0f);
            Camera camera=this.CreateCamera(
                nameof(PersistentOwnershipBeforeBoundsProxy_DoesNotBecomeProxyRestoreState),
                global::UnityEngine.Vector3.zero);
            RadialRendererSuppressionLease lease=
                RadialRendererSuppressionRegistry.AcquirePersistent(source);
            try
            {
                Assert.That(this.TryPrepareTarget(source,camera,out Renderer _),Is.True);
                Assert.That(
                    Omni.Logical.RenderProxyRegistry.IsCullingBoundsOverridden(source),
                    Is.True);

                RadialRendererSuppressionRegistry.ReleasePersistent(lease);
                Assert.That(
                    source.forceRenderingOff,
                    Is.False,
                    "BRG解放後はbounds-only Proxyが元Rendererを抑止してはいけません。");

                Omni.Logical.RenderProxyRegistry.Restore(source);
                Assert.That(
                    source.forceRenderingOff,
                    Is.False,
                    "BRG所有中のtrueをProxyのAuthoring復元値として再適用してはいけません。");
            }
            finally
            {
                RadialRendererSuppressionRegistry.ReleasePersistent(lease);
            }
        }

        [Test]
        public void PrepareKnownSafe_RestoresPriorProxyAndPublishesSafeResult()
        {
            Renderer source=this.CreateSphere(
                nameof(PrepareKnownSafe_RestoresPriorProxyAndPublishesSafeResult),
                new global::UnityEngine.Vector3(0.0f,0.0f,12289.5f),
                8192.0f);
            Camera camera=this.CreateCamera(
                nameof(PrepareKnownSafe_RestoresPriorProxyAndPublishesSafeResult),
                global::UnityEngine.Vector3.zero);
            Assert.That(this.TryPrepareTarget(source,camera,out Renderer _),Is.True);
            Assert.That(Omni.Logical.RenderProxyRegistry.IsCullingBoundsOverridden(source),Is.True);

            source.transform.SetPositionAndRotation(global::UnityEngine.Vector3.zero,global::UnityEngine.Quaternion.identity);
            source.transform.localScale=global::UnityEngine.Vector3.one;
            Assert.That(
                Omni.Logical.RenderPose.TryResolve(source.transform,out Omni.Logical.RenderPose safePose),
                Is.True);
            Assert.That(
                Omni.Logical.RenderProxyRegistry.TryGetLocalBounds(source,out Bounds localBounds),
                Is.True);
            Omni.Logical.PhysicalSafetyResult safeResult=
                Omni.Logical.PhysicalSafety.Evaluate(in safePose,in localBounds);
            Assert.That(safeResult.IsSafe,Is.True);

            Assert.That(
                Omni.Logical.RenderProxyRegistry.PrepareKnownSafe(
                    source,in safePose,in safeResult,warnIfNeutralizedButSafe:true),
                Is.True);
            Assert.That(Omni.Logical.RenderProxyRegistry.IsCullingBoundsOverridden(source),Is.False);
            Assert.That(source.forceRenderingOff,Is.False);
            Assert.That(
                Omni.Logical.RenderProxyRegistry.TryGetLastResult(
                    source,out Omni.Logical.PhysicalSafetyResult published),
                Is.True);
            Assert.That(published.IsSafe,Is.True);
        }

        [Test]
        public void EditorBoundaryTransientBeforeBoundsProxy_DoesNotBecomeProxyRestoreState()
        {
            Renderer source=this.CreateSphere(
                nameof(EditorBoundaryTransientBeforeBoundsProxy_DoesNotBecomeProxyRestoreState),
                new global::UnityEngine.Vector3(0.0f,0.0f,12289.5f),
                8192.0f);
            Camera camera=this.CreateCamera(
                nameof(EditorBoundaryTransientBeforeBoundsProxy_DoesNotBecomeProxyRestoreState),
                global::UnityEngine.Vector3.zero);

            // Scene View境界が一時的に隠した同じcamera frameで、論理Bounds所有者が
            // Rendererの元状態を捕捉するS03実機の順序を再現します。
            OmniEditorSpatialBoundary.TrackHiddenRendererForTests(source);
            try
            {
                Assert.That(source.forceRenderingOff,Is.True);
                Assert.That(this.TryPrepareTarget(source,camera,out Renderer _),Is.True);

                OmniEditorSpatialBoundary.RestoreHiddenRenderersForTests();
                Assert.That(
                    source.forceRenderingOff,
                    Is.False,
                    "Editor境界の一時抑止を解除したら、元Rendererは同じframeで再表示されるべきです。");

                Omni.Logical.RenderProxyRegistry.Restore(source);
                Assert.That(
                    source.forceRenderingOff,
                    Is.False,
                    "Editor境界の一時trueをProxyのAuthoring復元値として再適用してはいけません。");
            }
            finally
            {
                OmniEditorSpatialBoundary.RestoreHiddenRenderersForTests();
            }
        }

        /// <summary>
        /// 描画対象が元Renderer自身であり、抑制もされていないことを確認します。
        /// </summary>
        /// <remarks>
        /// 以前は代理GameObjectへ描画を移し元Rendererを
        /// <see cref="Renderer.forceRenderingOff"/> で止めていました。この構成では元Rendererが
        /// ピッキングパスから消え、代理GameObjectも <see cref="HideFlags.HideAndDontSave"/> のため
        /// Unityの選択候補に入らないため、直径8192m以上の球をシーンビューでクリック選択できません。
        /// </remarks>
        private static void AssertRendersSourceItself(Renderer source,Renderer target)
        {
            Assert.That(
                target,Is.SameAs(source),
                "描画対象は元Renderer自身でなければ、シーンビューでクリック選択できません。");
            Assert.That(
                source.forceRenderingOff,Is.False,
                "元Rendererを抑制するとピッキングパスからも消えます。");
        }

        private static void AssertCullingBoundsCoverCamera(Camera camera,Renderer source)
        {
            Bounds bounds=source.bounds;
            Assert.That(
                bounds.Contains(camera.transform.position),Is.True,
                "カリング用Boundsがカメラを包んでいなければ、カリングを必ず通過できません。");
            Assert.That(
                bounds.extents.magnitude,Is.LessThan(1000.0f),
                "カリング用Boundsが巨大化すると、Unityネイティブへ有限なAABBを渡す目的を失います。");
        }

        [Test]
        public void ShadowPlaceholder_ReassertsChildrenAfterParentsAndIsReleasedByRestore()
        {
            // 影を落とす追加ライトがあると、安全域外のMeshRendererのUnity Transformを描画Cameraの物理位置へ
            // 代理として置きます（SHADOW-HUGE-001）。代理はworld位置なので、Unityの子は親の代理が後から動くとずれます。
            var lightObject=new GameObject("Shadow placeholder spot");
            this.m_CreatedObjects.Add(lightObject);
            Light spot=lightObject.AddComponent<Light>();
            spot.type=LightType.Spot;
            spot.shadows=LightShadows.Hard;
            try
            {
                Omni.RadialGlobalRenderSystem.InvalidateShadowedAdditionalLightCache();
                Assert.That(Omni.RadialGlobalRenderSystem.HasShadowedAdditionalLightForBounds(),Is.True);

                // RadialCameraを持つ安全域外のCameraはnative位置が原点proxyなので、代理はLogical差分そのものになります。
                Camera camera=this.CreateCamera("Shadow placeholder camera",global::UnityEngine.Vector3.zero);
                camera.gameObject.AddComponent<Omni.RadialCamera>();
                Omni.Logical.Transform cameraLogical=AddLogical(camera.transform,1.0e5);
                Renderer parent=this.CreateSphere("Shadow placeholder parent",new global::UnityEngine.Vector3(10.0f,0.0f,20.0f),2.0f);
                Omni.Logical.Transform parentLogical=AddLogical(parent.transform,1.0e5);
                Renderer child=this.CreateSphere("Shadow placeholder child",global::UnityEngine.Vector3.zero,1.0f);
                child.transform.SetParent(parent.transform,false);
                child.transform.localPosition=new global::UnityEngine.Vector3(3.0f,0.0f,0.0f);
                AddLogical(child.transform,0.0);
                Assert.That(parentLogical.IsPoseNeutralizedForFiniteProxy,Is.True);

                Assert.That(this.TryPrepareTarget(parent,camera,out Renderer _),Is.True);
                Assert.That(this.TryPrepareTarget(child,camera,out Renderer _),Is.True);
                AssertNear(parent.transform.position,new global::UnityEngine.Vector3(10.0f,0.0f,20.0f));
                AssertNear(child.transform.position,new global::UnityEngine.Vector3(16.0f,0.0f,20.0f));

                {
                    //準備が子→親の順でも、置き直しの後は子が自分の物理位置にあることのテスト
                    Assert.That(Omni.Logical.Scalar.TryFromDouble(4.0,out Omni.Logical.Scalar step),Is.True);
                    Assert.That(Omni.Logical.Vector3.TryAdd(
                        cameraLogical.LocalPosition,
                        new Omni.Logical.Vector3(step,Omni.Logical.Scalar.Zero,Omni.Logical.Scalar.Zero),
                        out Omni.Logical.Vector3 moved),Is.True);
                    cameraLogical.LocalPosition=moved;
                    cameraLogical.SyncUnityTransform();
                    Assert.That(this.TryPrepareTarget(child,camera,out Renderer _),Is.True);
                    Assert.That(this.TryPrepareTarget(parent,camera,out Renderer _),Is.True);
                    Assert.That(
                        global::UnityEngine.Vector3.Distance(child.transform.position,new global::UnityEngine.Vector3(12.0f,0.0f,20.0f)),
                        Is.GreaterThan(1.0f),
                        "前提: 子を先に置くと、後から動いた親の分だけ子がずれます。");
                    Omni.Logical.RenderProxyRegistry.ReassertShadowPlaceholders();
                    AssertNear(parent.transform.position,new global::UnityEngine.Vector3(6.0f,0.0f,20.0f));
                    AssertNear(child.transform.position,new global::UnityEngine.Vector3(12.0f,0.0f,20.0f));
                }
                {
                    //復元で代理を解放し、Unity Transformが通常の代理値（実倍率）へ戻ることのテスト
                    Omni.Logical.RenderProxyRegistry.RestoreAll();
                    Assert.That(parent.transform.lossyScale.x,Is.EqualTo(2.0f).Within(1.0e-3f));
                    Assert.That(parent.transform.position.x,Is.GreaterThan(5.0e4f));
                }
            }
            finally
            {
                Object.DestroyImmediate(lightObject);
                Omni.RadialGlobalRenderSystem.InvalidateShadowedAdditionalLightCache();
            }
        }

        private static Omni.Logical.Transform AddLogical(global::UnityEngine.Transform target,double offsetX)
        {
            Omni.Logical.Transform logical=target.gameObject.AddComponent<Omni.Logical.Transform>();
            Assert.That(logical.CaptureFromTransform(target),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(offsetX,out Omni.Logical.Scalar x),Is.True);
            Assert.That(Omni.Logical.Vector3.TryAdd(
                logical.LocalPosition,
                new Omni.Logical.Vector3(x,Omni.Logical.Scalar.Zero,Omni.Logical.Scalar.Zero),
                out Omni.Logical.Vector3 position),Is.True);
            logical.LocalPosition=position;
            logical.SyncUnityTransform();
            return logical;
        }

        private static void AssertNear(global::UnityEngine.Vector3 actual,global::UnityEngine.Vector3 expected)
        {
            Assert.That(
                global::UnityEngine.Vector3.Distance(actual,expected),Is.LessThan(1.0e-2f),
                "actual="+actual.ToString("F3")+" expected="+expected.ToString("F3"));
        }

        private bool TryPrepareTarget(Renderer source,Camera camera,out Renderer target)
        {
            target=null;
            if(!Omni.Logical.RenderPose.TryResolve(source.transform,out Omni.Logical.RenderPose pose))
            {
                return false;
            }

            return Omni.Logical.RenderProxyRegistry.TryPrepare(
                source,camera,in pose,out target,out Omni.Logical.PhysicalSafetyResult _);
        }

        private Renderer CreateSphere(string name,global::UnityEngine.Vector3 position,float scale)
        {
            GameObject target=GameObject.CreatePrimitive(PrimitiveType.Sphere);
            target.name=name;
            this.m_CreatedObjects.Add(target);
            target.transform.position=position;
            target.transform.localScale=new global::UnityEngine.Vector3(scale,scale,scale);
            MeshRenderer renderer=target.GetComponent<MeshRenderer>();
            Shader shader=Shader.Find("Omni/RadialGlobalLit");
            Assert.That(shader,Is.Not.Null,"Radial対応Shaderが見つかりません。");
            var material=new Material(shader)
            {
                name="LogicalRenderProxyRegistryTests Radial Material",
            };
            Assert.That(
                material.HasProperty("_RadialGlobal_UseRadialTransform"),Is.True,
                "有限ProxyのBounds上書きはRadialTransform対応Materialだけに適用されます。");
            this.m_CreatedMaterials.Add(material);
            renderer.sharedMaterial=material;
            return renderer;
        }

        private Camera CreateCamera(string name,global::UnityEngine.Vector3 position)
        {
            var target=new GameObject(name);
            this.m_CreatedObjects.Add(target);
            target.transform.position=position;
            Camera camera=target.AddComponent<Camera>();
            camera.nearClipPlane=0.3f;
            camera.farClipPlane=1000.0f;
            return camera;
        }
    }
}
