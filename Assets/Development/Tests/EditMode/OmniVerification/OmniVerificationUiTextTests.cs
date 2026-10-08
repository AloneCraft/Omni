using System.Linq;
using NUnit.Framework;
using Omni.Verification;
using UnityEngine.UIElements;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// 検証UIの文言の言語切替と、暗い背景でも読める見た目の契約です。
    /// </summary>
    public sealed class OmniVerificationUiTextTests
    {
        [TearDown]
        public void TearDown()
        {
            OmniVerificationUiText.SetJapaneseForTests(null);
        }

        [Test]
        public void Tr_FollowsTheLanguage()
        {
            OmniVerificationUiText.SetJapaneseForTests(true);
            Assert.AreEqual("再生", OmniVerificationUiText.Button("Play"));
            Assert.AreEqual("一覧へ戻る", OmniVerificationUiText.Tr("Back to List", "一覧へ戻る"));

            OmniVerificationUiText.SetJapaneseForTests(false);
            Assert.AreEqual("Play", OmniVerificationUiText.Button("Play"));
            Assert.AreEqual("Back to List", OmniVerificationUiText.Tr("Back to List", "一覧へ戻る"));
        }

        [Test]
        public void EveryCaseTitleHasAJapaneseTranslation()
        {
            var cases = RenderingRegressionDefaults.CreateCases();
            OmniVerificationUiText.SetJapaneseForTests(true);
            foreach (RenderingRegressionCase item in cases)
            {
                string title = OmniVerificationUiText.CaseTitle(item.title);
                Assert.AreNotEqual(item.title, title, item.id + " has no Japanese title: " + item.title);
            }

            OmniVerificationUiText.SetJapaneseForTests(false);
            foreach (RenderingRegressionCase item in cases)
            {
                Assert.AreEqual(item.title, OmniVerificationUiText.CaseTitle(item.title));
            }
        }

        [Test]
        public void ReadableStyle_OverridesTheThemeTextColorAndSize()
        {
            var root = new VisualElement();
            root.Add(new Label("a"));
            root.Add(new Button { text = "b" });

            OmniVerificationUiText.ApplyReadableTextStyle(root, OmniVerificationUiText.BaseFontSize);

            foreach (TextElement element in root.Query<TextElement>().ToList())
            {
                Assert.AreEqual(OmniVerificationUiText.TextColor, element.style.color.value);
                Assert.AreEqual(OmniVerificationUiText.BaseFontSize, element.style.fontSize.value.value);
            }

            Assert.That(OmniVerificationUiText.BaseFontSize, Is.GreaterThanOrEqualTo(16));
        }
    }
}
