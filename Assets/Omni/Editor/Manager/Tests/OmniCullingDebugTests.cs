using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// カリング全オフ（全表示）スイッチと、層別の非表示スナップショットの回帰テストです。
    /// </summary>
    [TestFixture]
    public sealed class OmniCullingDebugTests
    {
        private readonly List<GameObject> m_CreatedObjects=new();

        [TearDown]
        public void TearDown()
        {
            Omni.Logical.OmniCullingDebug.ResetDefaults();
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
        public void DisableCulling()
        {
            {
                //既定はOFFで、通常の描画を一切変えないことのテスト
                Assert.That(Omni.Logical.OmniCullingDebug.DisableCulling,Is.False);
            }
            {
                //ONへ切り替えられることのテスト
                Omni.Logical.OmniCullingDebug.DisableCulling=true;
                Assert.That(Omni.Logical.OmniCullingDebug.DisableCulling,Is.True);
            }
            {
                //ResetDefaultsでOFFへ戻ることのテスト（切り忘れ対策の最終防波堤）
                Omni.Logical.OmniCullingDebug.ResetDefaults();
                Assert.That(Omni.Logical.OmniCullingDebug.DisableCulling,Is.False);
            }
        }

        [Test]
        public void LayerCount()
        {
            {
                //全ての層が集計対象になっていることのテスト
                Assert.That(
                    Omni.Logical.OmniCullingDebug.LayerCount,
                    Is.EqualTo(System.Enum.GetValues(typeof(Omni.Logical.OmniHideLayer)).Length));
            }
        }

        [Test]
        public void BeginFrame()
        {
            Renderer renderer=this.CreateRenderer("BeginFrame target");
            {
                //フレーム境界で蓄積中の集計が確定することのテスト
                Omni.Logical.OmniCullingDebug.BeginFrame(1);
                Omni.Logical.OmniCullingDebug.NoteHidden(renderer,Omni.Logical.OmniHideLayer.ShellCulling);
                Assert.That(Omni.Logical.OmniCullingDebug.GetLastFrameCount(Omni.Logical.OmniHideLayer.ShellCulling),Is.EqualTo(0));

                Omni.Logical.OmniCullingDebug.BeginFrame(2);
                Assert.That(Omni.Logical.OmniCullingDebug.GetLastFrameCount(Omni.Logical.OmniHideLayer.ShellCulling),Is.EqualTo(1));
                Assert.That(
                    Omni.Logical.OmniCullingDebug.TryGetLastFrameLayer(renderer,out Omni.Logical.OmniHideLayer layer),Is.True);
                Assert.That(layer,Is.EqualTo(Omni.Logical.OmniHideLayer.ShellCulling));
            }
            {
                //同一フレーム内の再呼び出しでは確定し直さないことのテスト
                Omni.Logical.OmniCullingDebug.NoteHidden(renderer,Omni.Logical.OmniHideLayer.EditorBoundary);
                Omni.Logical.OmniCullingDebug.BeginFrame(2);
                Assert.That(Omni.Logical.OmniCullingDebug.GetPendingCount(Omni.Logical.OmniHideLayer.EditorBoundary),Is.EqualTo(1));
                Assert.That(Omni.Logical.OmniCullingDebug.GetLastFrameCount(Omni.Logical.OmniHideLayer.ShellCulling),Is.EqualTo(1));
            }
            {
                //何も消さなかったフレームでは件数が0へ戻ることのテスト
                //（全表示モードをONにした直後に古い件数が残り続けないことを保証する）
                Omni.Logical.OmniCullingDebug.BeginFrame(3);
                Omni.Logical.OmniCullingDebug.BeginFrame(4);
                Assert.That(Omni.Logical.OmniCullingDebug.GetLastFrameCount(Omni.Logical.OmniHideLayer.ShellCulling),Is.EqualTo(0));
                Assert.That(Omni.Logical.OmniCullingDebug.GetLastFrameCount(Omni.Logical.OmniHideLayer.EditorBoundary),Is.EqualTo(0));
                Assert.That(
                    Omni.Logical.OmniCullingDebug.TryGetLastFrameLayer(renderer,out Omni.Logical.OmniHideLayer _),Is.False);
            }
        }

        [Test]
        public void NoteHidden()
        {
            Renderer first=this.CreateRenderer("NoteHidden first");
            Renderer second=this.CreateRenderer("NoteHidden second");
            {
                //層ごとに件数が分かれることのテスト
                Omni.Logical.OmniCullingDebug.BeginFrame(10);
                Omni.Logical.OmniCullingDebug.NoteHidden(first,Omni.Logical.OmniHideLayer.ShellCulling);
                Omni.Logical.OmniCullingDebug.NoteHidden(second,Omni.Logical.OmniHideLayer.FiniteProxy);
                Omni.Logical.OmniCullingDebug.BeginFrame(11);

                Assert.That(Omni.Logical.OmniCullingDebug.GetLastFrameCount(Omni.Logical.OmniHideLayer.ShellCulling),Is.EqualTo(1));
                Assert.That(Omni.Logical.OmniCullingDebug.GetLastFrameCount(Omni.Logical.OmniHideLayer.FiniteProxy),Is.EqualTo(1));
                Assert.That(Omni.Logical.OmniCullingDebug.GetLastFrameCount(Omni.Logical.OmniHideLayer.EditorBoundary),Is.EqualTo(0));
            }
            {
                //同一フレームに複数の層が同じRendererを消したら最初の層だけを残すことのテスト
                Omni.Logical.OmniCullingDebug.NoteHidden(first,Omni.Logical.OmniHideLayer.EditorBoundary);
                Omni.Logical.OmniCullingDebug.NoteHidden(first,Omni.Logical.OmniHideLayer.MaterialCompatibility);
                Omni.Logical.OmniCullingDebug.BeginFrame(12);

                Assert.That(Omni.Logical.OmniCullingDebug.GetLastFrameCount(Omni.Logical.OmniHideLayer.EditorBoundary),Is.EqualTo(1));
                Assert.That(
                    Omni.Logical.OmniCullingDebug.GetLastFrameCount(Omni.Logical.OmniHideLayer.MaterialCompatibility),Is.EqualTo(0));
                Assert.That(
                    Omni.Logical.OmniCullingDebug.TryGetLastFrameLayer(first,out Omni.Logical.OmniHideLayer layer),Is.True);
                Assert.That(layer,Is.EqualTo(Omni.Logical.OmniHideLayer.EditorBoundary));
            }
            {
                //nullを渡しても件数が動かないことのテスト
                Omni.Logical.OmniCullingDebug.NoteHidden(null,Omni.Logical.OmniHideLayer.Unsupported);
                Assert.That(Omni.Logical.OmniCullingDebug.GetPendingCount(Omni.Logical.OmniHideLayer.Unsupported),Is.EqualTo(0));
            }
        }

        [Test]
        public void NoteCullingMatrix()
        {
            Camera camera=this.CreateCamera("Culling matrix camera");
            {
                //適用した行列と出所がフレーム確定後に読めることのテスト。
                //Scene Viewカメラの上書きはendCameraRenderingで解除されるため、
                //あとからcamera.cullingMatrixを読んでも実際に使われた行列は得られない。
                Matrix4x4 applied=Matrix4x4.Perspective(60.0f,1.5f,0.5f,1234.0f);
                Omni.Logical.OmniCullingDebug.BeginFrame(20);
                Omni.Logical.OmniCullingDebug.NoteCullingMatrix(camera,in applied,"第1層（実距離錐台）");
                Omni.Logical.OmniCullingDebug.BeginFrame(21);

                Assert.That(
                    Omni.Logical.OmniCullingDebug.TryGetLastFrameCullingMatrix(
                        camera,out Matrix4x4 recorded,out string source),Is.True);
                Assert.That(recorded,Is.EqualTo(applied));
                Assert.That(source,Is.EqualTo("第1層（実距離錐台）"));
            }
            {
                //同一フレーム内は最後の適用が残ることのテスト（描画へ効くのも最後の適用）
                Matrix4x4 first=Matrix4x4.Perspective(60.0f,1.5f,0.5f,1234.0f);
                Matrix4x4 last=Matrix4x4.Ortho(-1.0f,1.0f,-1.0f,1.0f,0.0f,2.0f);
                Omni.Logical.OmniCullingDebug.NoteCullingMatrix(camera,in first,"最初");
                Omni.Logical.OmniCullingDebug.NoteCullingMatrix(camera,in last,"最後");
                Omni.Logical.OmniCullingDebug.BeginFrame(22);

                Assert.That(
                    Omni.Logical.OmniCullingDebug.TryGetLastFrameCullingMatrix(
                        camera,out Matrix4x4 recorded,out string source),Is.True);
                Assert.That(recorded,Is.EqualTo(last));
                Assert.That(source,Is.EqualTo("最後"));
            }
            {
                //記録の無いフレームではfalseになることのテスト
                Omni.Logical.OmniCullingDebug.BeginFrame(23);
                Assert.That(
                    Omni.Logical.OmniCullingDebug.TryGetLastFrameCullingMatrix(
                        camera,out Matrix4x4 _,out string _),Is.False);
            }
        }

        [Test]
        public void NoteCullingRange()
        {
            Camera camera=this.CreateCamera("Culling range camera");
            {
                //描画near/farと逆写像した実距離が対で読めることのテスト
                Omni.Logical.OmniCullingDebug.BeginFrame(30);
                Omni.Logical.OmniCullingDebug.NoteCullingRange(camera,0.3f,1000f,0.19f,1.0e18f,false);
                Omni.Logical.OmniCullingDebug.BeginFrame(31);

                Assert.That(
                    Omni.Logical.OmniCullingDebug.TryGetLastFrameCullingRange(
                        camera,out Omni.Logical.OmniCullingRange range),Is.True);
                Assert.That(range.RenderNear,Is.EqualTo(0.3f));
                Assert.That(range.RenderFar,Is.EqualTo(1000f));
                Assert.That(range.CullNear,Is.EqualTo(0.19f));
                Assert.That(range.CullFar,Is.EqualTo(1.0e18f));
                Assert.That(range.UnmapFailed,Is.False);
            }
            {
                //逆写像失敗の事実が残ることのテスト（この場合カリングは原因ではない）
                Omni.Logical.OmniCullingDebug.NoteCullingRange(camera,137f,1.0e9f,1.0e-9f,1.0e30f,true);
                Omni.Logical.OmniCullingDebug.BeginFrame(32);

                Assert.That(
                    Omni.Logical.OmniCullingDebug.TryGetLastFrameCullingRange(
                        camera,out Omni.Logical.OmniCullingRange range),Is.True);
                Assert.That(range.UnmapFailed,Is.True);
            }
        }

        [Test]
        public void NoteNearClip_PreservesValueOutsideFloatRange()
        {
            Camera camera=this.CreateCamera("Logical near camera");
            Assert.That(
                Omni.Logical.Scalar.TryParse("1e40",out Omni.Logical.Scalar logicalNear),
                Is.True);

            Omni.Logical.OmniCullingDebug.BeginFrame(35);
            Omni.Logical.OmniCullingDebug.NoteNearClip(
                camera,resolved:true,hardwarePlaneMatches:false,
                orthographic:false,logicalNear,
                renderNear:3.5f,cameraNear:0.1f,
                cosMinAngle:0.75f,centerUnderClipRatio:0.125f);
            Omni.Logical.OmniCullingDebug.BeginFrame(36);

            Assert.That(
                Omni.Logical.OmniCullingDebug.TryGetLastFrameNearClip(
                    camera,out Omni.Logical.OmniNearClip record),
                Is.True);
            Assert.That(record.Near,Is.EqualTo(logicalNear));
            Assert.That(record.RenderNear,Is.EqualTo(3.5f));
            Assert.That(record.CenterUnderClipRatio,Is.EqualTo(0.125f));
        }

        [Test]
        public void NoteWarpMode()
        {
            Camera camera=this.CreateCamera("Warp mode camera");
            {
                //恒等になった判断材料がフレーム確定後に読めることのテスト。
                //3条件は描画後に読み直しても当時の値を復元できないため、
                //決めた時点の記録だけが「なぜ恒等になったか」の根拠になる。
                Omni.Logical.OmniCullingDebug.BeginFrame(40);
                Omni.Logical.OmniCullingDebug.NoteWarpMode(camera,true,false,true,false);
                Omni.Logical.OmniCullingDebug.BeginFrame(41);

                Assert.That(
                    Omni.Logical.OmniCullingDebug.TryGetLastFrameWarpMode(
                        camera,out Omni.Logical.OmniWarpMode mode),Is.True);
                Assert.That(mode.Identity,Is.True);
                Assert.That(mode.WarpEnabled,Is.False);
                Assert.That(mode.HasDriver,Is.True);
                Assert.That(mode.Orthographic,Is.False);
            }
            {
                //同一フレーム内は最後の適用が残ることのテスト（描画へ効くのも最後の適用）
                Omni.Logical.OmniCullingDebug.NoteWarpMode(camera,true,true,false,false);
                Omni.Logical.OmniCullingDebug.NoteWarpMode(camera,false,true,true,false);
                Omni.Logical.OmniCullingDebug.BeginFrame(42);

                Assert.That(
                    Omni.Logical.OmniCullingDebug.TryGetLastFrameWarpMode(
                        camera,out Omni.Logical.OmniWarpMode mode),Is.True);
                Assert.That(mode.Identity,Is.False);
                Assert.That(mode.HasDriver,Is.True);
            }
            {
                //記録の無いフレームではfalseになることのテスト
                Omni.Logical.OmniCullingDebug.BeginFrame(43);
                Assert.That(
                    Omni.Logical.OmniCullingDebug.TryGetLastFrameWarpMode(
                        camera,out Omni.Logical.OmniWarpMode _),Is.False);
            }
            {
                //nullカメラを渡しても記録されないことのテスト
                Omni.Logical.OmniCullingDebug.NoteWarpMode(null,true,false,false,false);
                Omni.Logical.OmniCullingDebug.BeginFrame(44);
                Assert.That(
                    Omni.Logical.OmniCullingDebug.TryGetLastFrameWarpMode(
                        null,out Omni.Logical.OmniWarpMode _),Is.False);
            }
        }

        [Test]
        public void GetLayerDisplayName()
        {
            {
                //全ての層が空でない表示名を持つことのテスト
                for(int i=0;i<Omni.Logical.OmniCullingDebug.LayerCount;i++)
                {
                    string name=Omni.Logical.OmniCullingDebug.GetLayerDisplayName((Omni.Logical.OmniHideLayer)i);
                    Assert.That(string.IsNullOrEmpty(name),Is.False,$"層{i}の表示名が空です");
                }
            }
        }

        private Renderer CreateRenderer(string name)
        {
            var target=new GameObject(name);
            this.m_CreatedObjects.Add(target);
            target.AddComponent<MeshFilter>();
            return target.AddComponent<MeshRenderer>();
        }

        private Camera CreateCamera(string name)
        {
            var target=new GameObject(name);
            this.m_CreatedObjects.Add(target);
            return target.AddComponent<Camera>();
        }
    }
}
