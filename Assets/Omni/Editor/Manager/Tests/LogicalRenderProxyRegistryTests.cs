using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 有限描画プロキシの配置と識別の回帰テストです。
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
        public void TryPrepare()
        {
            Renderer source=this.CreateSphere("Proxy source",new Vector3(0.0f,0.0f,12289.5f),8192.0f);
            {
                //カメラが安全域の内側にあるとき、プロキシがカメラ正面へ置かれることのテスト
                Camera camera=this.CreateCamera("Near origin",new Vector3(0.0f,0.0f,0.0f));
                Assert.That(this.TryPrepareProxy(source,camera,out Renderer proxy),Is.True);
                Assert.That(proxy,Is.Not.SameAs(source),"安全域外なのでプロキシを使うはずです。");
                AssertInFrontOfCamera(camera,proxy);
            }
            {
                //カメラが安全域の外にあってもプロキシがカメラ正面へ置かれることのテスト。
                //以前はここで原点へ落ちており、視線を少し振るだけで錐台外へ出て
                //安全域外のコンテンツが丸ごと消えていた（カメラ位置 (11407,3550,5688) の回帰）。
                Camera camera=this.CreateCamera("Far from origin",new Vector3(11407.16f,3550.27f,5688.30f));
                Assert.That(this.TryPrepareProxy(source,camera,out Renderer proxy),Is.True);
                AssertInFrontOfCamera(camera,proxy);
                Assert.That(
                    Vector3.Distance(proxy.transform.position,Vector3.zero),
                    Is.GreaterThan(1000.0f),
                    "プロキシを原点へ落としてはいけません。カリングを必ず通過できなくなります。");
            }
        }

        [Test]
        public void IsProxyRenderer()
        {
            Renderer source=this.CreateSphere("Proxy identity",new Vector3(0.0f,0.0f,12289.5f),8192.0f);
            Camera camera=this.CreateCamera("Identity camera",Vector3.zero);
            {
                //プロキシ本体はtrue、元Rendererはfalseになることのテスト
                Assert.That(this.TryPrepareProxy(source,camera,out Renderer proxy),Is.True);
                Assert.That(LogicalRenderProxyRegistry.IsProxyRenderer(proxy),Is.True);
                Assert.That(LogicalRenderProxyRegistry.IsProxyRenderer(source),Is.False);
            }
            {
                //nullでも例外にならないことのテスト
                Assert.That(LogicalRenderProxyRegistry.IsProxyRenderer(null),Is.False);
            }
            {
                //復元後は識別対象から外れることのテスト
                LogicalRenderProxyRegistry.RestoreAll();
                Assert.That(LogicalRenderProxyRegistry.IsProxyRenderer(source),Is.False);
            }
        }

        [Test]
        public void TryGetProxyDiagnostics()
        {
            Renderer source=this.CreateSphere("Proxy diagnostics",new Vector3(0.0f,0.0f,12289.5f),8192.0f);
            {
                //プロキシ生成前は記録が無いことのテスト
                Assert.That(
                    LogicalRenderProxyRegistry.TryGetProxyDiagnostics(
                        source,out LogicalRenderProxyDiagnostics _),Is.False);
            }
            {
                //プロキシがカメラの至近で有効になっており、今フレーム同期されていることのテスト
                Camera camera=this.CreateCamera("Diagnostics camera",new Vector3(11407.16f,3550.27f,5688.30f));
                Assert.That(this.TryPrepareProxy(source,camera,out Renderer _),Is.True);
                Assert.That(
                    LogicalRenderProxyRegistry.TryGetProxyDiagnostics(
                        source,out LogicalRenderProxyDiagnostics diagnostics),Is.True);

                Assert.That(diagnostics.HasProxy,Is.True);
                Assert.That(diagnostics.ProxyEnabled,Is.True);
                Assert.That(diagnostics.ProxyForceRenderingOff,Is.False);
                Assert.That(diagnostics.Unsupported,Is.False);
                Assert.That(diagnostics.SourceForceRenderingOff,Is.True,
                    "プロキシ経路では元Rendererを抑制します。");
                Assert.That(diagnostics.LastSynchronizedFrame,Is.EqualTo(Time.renderedFrameCount));
                Assert.That(
                    Vector3.Distance(diagnostics.ProxyPosition,camera.transform.position),
                    Is.LessThan(10.0f),
                    "プロキシがカメラの至近から離れると、視線を振っただけで錐台から外れます。");
            }
        }

        private static void AssertInFrontOfCamera(Camera camera,Renderer proxy)
        {
            Vector3 offset=proxy.transform.position-camera.transform.position;
            Assert.That(
                Vector3.Dot(offset,camera.transform.forward),Is.GreaterThan(0.0f),
                "プロキシはカメラの正面にいなければ、カリングを必ず通過できません。");
            Assert.That(
                offset.magnitude,Is.LessThan(10.0f),
                "プロキシはカメラの至近になければ、視線を振ったときに錐台から外れます。");
        }

        private bool TryPrepareProxy(Renderer source,Camera camera,out Renderer proxy)
        {
            proxy=null;
            if(!LogicalRenderPose.TryResolve(source.transform,out LogicalRenderPose pose))
            {
                return false;
            }

            return LogicalRenderProxyRegistry.TryPrepare(
                source,camera,in pose,out proxy,out LogicalPhysicalSafetyResult _);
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
