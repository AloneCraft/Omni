using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using ScaleSpace.Render;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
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
    public class SceneViewLogicalViewportVetoTests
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
        public void TryGetLogicalViewportVeto()
        {
            {
                //対応マテリアルだけなら拒否されないテスト
                CreateTarget("Supported", supported: true, logical: false);
                RadialGlobalRenderSystem.MarkDirty();

                Assert.That(
                    RadialGlobalRenderSystem.TryGetLogicalViewportVeto(out string _), Is.False,
                    "対応マテリアルだけなのに拒否されています。");
                Assert.That(
                    RadialGlobalRenderSystem.SupportsSceneViewLogicalViewport(), Is.True);
            }
            {
                //LogicalTransform配下の未対応マテリアルは拒否権を持たないテスト。
                //この経路では必ず隠されるため、誤配置しようがない。
                GameObject hidden = CreateTarget("Hidden", supported: false, logical: true);
                RadialGlobalRenderSystem.MarkDirty();

                Assert.That(
                    RadialGlobalRenderSystem.TryGetLogicalViewportVeto(out string _), Is.False,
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
                    RadialGlobalRenderSystem.TryGetLogicalViewportVeto(out string reason), Is.True,
                    "実際に描かれる未対応対象が拒否されていません。");
                Assert.That(reason, Does.Contain("Drawn"),
                    "拒否理由が対象を名指ししていません。原因の切り分けに実測が要る状態です。");
                Assert.That(
                    RadialGlobalRenderSystem.SupportsSceneViewLogicalViewport(), Is.False);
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
                target.AddComponent<LogicalTransform>();
            }

            return target;
        }
    }
}
