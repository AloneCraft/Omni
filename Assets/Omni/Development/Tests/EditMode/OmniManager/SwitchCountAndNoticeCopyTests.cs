using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 切替の件数（切替対象と対象外）と、通知のコピー本文の契約を検証します。
    /// 件数は「書換可能」の表示・確認ダイアログ・目標行で同じ定義を使います。
    /// </summary>
    [TestFixture]
    public sealed class SwitchCountAndNoticeCopyTests
    {
        private readonly List<Material> m_Materials = new List<Material>();

        [TearDown]
        public void TearDown()
        {
            foreach (Material material in m_Materials)
            {
                if (material != null)
                {
                    Object.DestroyImmediate(material);
                }
            }

            m_Materials.Clear();
        }

        [Test]
        public void SwitchTargetsIgnoreShaderExcludedAndCountEachMaterialOnce()
        {
            Material shared = NewMaterial();
            Material other = NewMaterial();
            Material excluded = NewMaterial();
            var entries = new List<MaterialEntry>
            {
                Entry(shared, MaterialShaderUsageKind.UrpStandard),
                Entry(shared, MaterialShaderUsageKind.UrpStandard),
                Entry(other, MaterialShaderUsageKind.CustomStandard),
                Entry(excluded, MaterialShaderUsageKind.Excluded),
                null,
                new MaterialEntry { SourceMaterial = null, ShaderUsage = MaterialShaderUsageKind.UrpStandard },
            };

            Assert.That(OmniMaterialScanner.CountSwitchTargets(entries), Is.EqualTo(2));
        }

        [Test]
        public void ShaderExcludedCountsOnlyUnsupportedShaderEntries()
        {
            Material first = NewMaterial();
            Material second = NewMaterial();
            var entries = new List<MaterialEntry>
            {
                Entry(first, MaterialShaderUsageKind.Excluded),
                Entry(second, MaterialShaderUsageKind.Excluded),
                Entry(NewMaterial(), MaterialShaderUsageKind.UrpStandard),
            };

            Assert.That(OmniMaterialScanner.CountShaderExcluded(entries), Is.EqualTo(2));
        }

        [Test]
        public void SwitchTargetsAndShaderExcludedDoNotOverlap()
        {
            var entries = new List<MaterialEntry>
            {
                Entry(NewMaterial(), MaterialShaderUsageKind.UrpStandard),
                Entry(NewMaterial(), MaterialShaderUsageKind.Excluded),
            };

            int targets = OmniMaterialScanner.CountSwitchTargets(entries);
            int excluded = OmniMaterialScanner.CountShaderExcluded(entries);

            Assert.That(targets, Is.EqualTo(1));
            Assert.That(excluded, Is.EqualTo(1));
            Assert.That(targets + excluded, Is.EqualTo(entries.Count));
        }

        [Test]
        public void NoticeCopyTextIncludesDetailsEvenWhenDetailsAreCollapsed()
        {
            var notice = new OmniManagerNotice(
                OmniNoticeSeverity.Error,
                "描画切替に失敗しました。",
                details: "- 準備: Shader を生成できませんでした\n- 理由: TMP_SDF-Mobile");

            string copied = OmniManagerWindow.NoticeCopyText(notice);

            Assert.That(copied, Does.StartWith("描画切替に失敗しました。"));
            Assert.That(copied, Does.Contain("理由: TMP_SDF-Mobile"));
        }

        [Test]
        public void NoticeCopyTextIsTheTextAloneWhenThereAreNoDetails()
        {
            var notice = new OmniManagerNotice(OmniNoticeSeverity.Warning, "注意です。");

            Assert.That(OmniManagerWindow.NoticeCopyText(notice), Is.EqualTo("注意です。"));
        }

        private Material NewMaterial()
        {
            // InternalErrorShader は Unity に常にあるため、テストの Material の元として使えます。
            var material = new Material(Shader.Find("Hidden/InternalErrorShader"));
            m_Materials.Add(material);
            return material;
        }

        private static MaterialEntry Entry(Material material, MaterialShaderUsageKind usage)
        {
            return new MaterialEntry { SourceMaterial = material, ShaderUsage = usage };
        }
    }
}
