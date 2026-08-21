using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 安全域外Rendererのカリング用Bounds上書きに関する回帰テストです。
    /// </summary>
    [TestFixture]
    public sealed class LogicalRenderProxyRegistryTests
    {
        private readonly List<GameObject> m_CreatedObjects=new();

        [TearDown]
        public void TearDown()
        {
            LogicalRenderProxyRegistry.RestoreAll();
            LogicalPhysicalSafety.ResetDefaults();
            OmniCullingDebug.ResetDefaults();
            for(int i=this.m_CreatedObjects.Count-1;i>=0;i--)
            {
                if(this.m_CreatedObjects[i]!=null)
                {
                    Object.DestroyImmediate(this.m_CreatedObjects[i]);
                }
            }

            this.m_CreatedObjects.Clear();
        }

        [Test]
        public void IsCullingBoundsOverridden()
        {
            Renderer source=this.CreateSphere("Bounds identity",new Vector3(0.0f,0.0f,12289.5f),8192.0f);
            Camera camera=this.CreateCamera("Identity camera",Vector3.zero);
            {
                //安全域外の元Rendererが上書き対象として識別されることのテスト
                Assert.That(this.TryPrepareTarget(source,camera,out Renderer _),Is.True);
                Assert.That(LogicalRenderProxyRegistry.IsCullingBoundsOverridden(source),Is.True);
            }
            {
                //nullでも例外にならないことのテスト
                Assert.That(LogicalRenderProxyRegistry.IsCullingBoundsOverridden(null),Is.False);
            }
            {
                //復元後は識別対象から外れることのテスト
                LogicalRenderProxyRegistry.RestoreAll();
                Assert.That(LogicalRenderProxyRegistry.IsCullingBoundsOverridden(source),Is.False);
            }
        }

        [Test]
        public void TryPrepare()
        {
            Renderer source=this.CreateSphere("Bounds source",new Vector3(0.0f,0.0f,12289.5f),8192.0f);
            {
                //カメラが安全域の内側にあるとき、描画対象が元Renderer自身のまま
                //カリング用Boundsだけがカメラを包むことのテスト
                Camera camera=this.CreateCamera("Near origin",new Vector3(0.0f,0.0f,0.0f));
                Assert.That(this.TryPrepareTarget(source,camera,out Renderer target),Is.True);
                AssertRendersSourceItself(source,target);
                AssertCullingBoundsCoverCamera(camera,source);
            }
            {
                //カメラが安全域の外にあっても同じであることのテスト。
                //以前は代理GameObjectが原点へ落ちており、視線を少し振るだけで錐台外へ出て
                //安全域外のコンテンツが丸ごと消えていた（カメラ位置 (11407,3550,5688) の回帰）。
                Camera camera=this.CreateCamera("Far from origin",new Vector3(11407.16f,3550.27f,5688.30f));
                Assert.That(this.TryPrepareTarget(source,camera,out Renderer target),Is.True);
                AssertRendersSourceItself(source,target);
                AssertCullingBoundsCoverCamera(camera,source);
            }
        }

        [Test]
        public void TryPrepare_WidensCullingBoundsForNonZeroCullingAnchorOffset()
        {
            // カリング行列の頂点はcamera.transform.position + cullingAnchorOffsetにある
            // （RadialGlobalRenderSystem.TryResolveLogicalSceneViewCullingOffset参照、
            // 物理ピボットが原点へ固定されている間はこのoffsetが非ゼロになる）。箱の半径を
            // 固定のままカメラ位置だけに中心を置くと、頂点が箱の外へはみ出し得る
            // （実機で確認済みの不具合）。
            Renderer source=this.CreateSphere(
                "Bounds offset source",new Vector3(0.0f,0.0f,12289.5f),8192.0f);
            Camera camera=this.CreateCamera("Offset camera",new Vector3(0.0f,0.0f,0.0f));
            Assert.That(LogicalRenderPose.TryResolve(source.transform,out LogicalRenderPose pose),Is.True);

            var cullingAnchorOffset=new Vector3(50.0f,0.0f,0.0f);
            Assert.That(
                LogicalRenderProxyRegistry.TryPrepare(
                    source,camera,in pose,cullingAnchorOffset,
                    out Renderer target,out LogicalPhysicalSafetyResult _),
                Is.True);
            AssertRendersSourceItself(source,target);

            Bounds bounds=source.bounds;
            Vector3 frustumApex=camera.transform.position+cullingAnchorOffset;
            Assert.That(
                bounds.Contains(frustumApex),Is.True,
                "cullingAnchorOffsetぶん広げなければ、錐台の頂点が箱の外へ出ます。");
            Assert.That(
                bounds.extents.x,Is.GreaterThan(cullingAnchorOffset.x),
                "半径がoffsetの大きさぶん広がっていません。");
        }

        [Test]
        public void TryGetProxyDiagnostics()
        {
            Renderer source=this.CreateSphere("Bounds diagnostics",new Vector3(0.0f,0.0f,12289.5f),8192.0f);
            {
                //上書き前は記録が無いことのテスト
                Assert.That(
                    LogicalRenderProxyRegistry.TryGetProxyDiagnostics(
                        source,out LogicalRenderProxyDiagnostics _),Is.False);
            }
            {
                //カリング用Boundsがカメラの至近を包み、今フレーム同期されていることのテスト
                Camera camera=this.CreateCamera("Diagnostics camera",new Vector3(11407.16f,3550.27f,5688.30f));
                Assert.That(this.TryPrepareTarget(source,camera,out Renderer _),Is.True);
                Assert.That(
                    LogicalRenderProxyRegistry.TryGetProxyDiagnostics(
                        source,out LogicalRenderProxyDiagnostics diagnostics),Is.True);

                Assert.That(diagnostics.BoundsOverridden,Is.True);
                Assert.That(diagnostics.Unsupported,Is.False);
                Assert.That(diagnostics.SourceForceRenderingOff,Is.False,
                    "元Rendererを抑制するとシーンビューでクリック選択できなくなります。");
                Assert.That(diagnostics.LastSynchronizedFrame,Is.EqualTo(Time.renderedFrameCount));
                Assert.That(
                    Vector3.Distance(diagnostics.CullingBoundsCenter,camera.transform.position),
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
                "Unsupported recovery",new Vector3(0.0f,0.0f,12289.5f),8192.0f);
            Camera camera=this.CreateCamera("Recovery camera",Vector3.zero);
            Material[] supported=source.sharedMaterials;

            {
                //まず対応マテリアルで「描く」経路に乗ることを確認（前提の確認）
                Assert.That(this.TryPrepareTarget(source,camera,out Renderer _),Is.True);
                Assert.That(LogicalRenderProxyRegistry.IsSourceSuppressed(source),Is.False);
                Assert.That(source.forceRenderingOff,Is.False);
            }
            {
                //マテリアルを未対応にすると隔離され、forceRenderingOffが立つ
                source.sharedMaterials=new Material[0];
                Assert.That(this.TryPrepareTarget(source,camera,out Renderer _),Is.False);
                Assert.That(LogicalRenderProxyRegistry.IsSourceSuppressed(source),Is.True);
                Assert.That(source.forceRenderingOff,Is.True);
            }
            {
                //対応マテリアルへ戻したら隔離が解除され、再び描かれること。
                //ここが本命。以前はEnsureBoundsRecordが既存レコードをそのまま返していたため、
                //Unsupportedが永久に降りず、forceRenderingOffも戻りませんでした。
                source.sharedMaterials=supported;
                Assert.That(this.TryPrepareTarget(source,camera,out Renderer target),Is.True);
                Assert.That(
                    LogicalRenderProxyRegistry.IsSourceSuppressed(source),Is.False,
                    "未対応隔離が解除されないと、RestoreCameraScopedVisibilityが"+
                    "forceRenderingOffを戻さず対象が永久に消えます。");
                AssertRendersSourceItself(source,target);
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

        private bool TryPrepareTarget(Renderer source,Camera camera,out Renderer target)
        {
            target=null;
            if(!LogicalRenderPose.TryResolve(source.transform,out LogicalRenderPose pose))
            {
                return false;
            }

            return LogicalRenderProxyRegistry.TryPrepare(
                source,camera,in pose,out target,out LogicalPhysicalSafetyResult _);
        }

        private Renderer CreateSphere(string name,Vector3 position,float scale)
        {
            GameObject target=GameObject.CreatePrimitive(PrimitiveType.Sphere);
            target.name=name;
            this.m_CreatedObjects.Add(target);
            target.transform.position=position;
            target.transform.localScale=new Vector3(scale,scale,scale);
            return target.GetComponent<MeshRenderer>();
        }

        private Camera CreateCamera(string name,Vector3 position)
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
