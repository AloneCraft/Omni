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

        [Test]
        public void Visibility_TogglesAndNotifies()
        {
            OmniVerificationUiVisibility.SetHidden(false);
            int notified = 0;
            void OnChanged() => notified++;
            OmniVerificationUiVisibility.Changed += OnChanged;
            try
            {
                OmniVerificationUiVisibility.Toggle();
                Assert.IsTrue(OmniVerificationUiVisibility.Hidden);
                Assert.IsFalse(OmniVerificationUiVisibility.BeginRightImguiArea(100f, 50f, 12f, out _));
                OmniVerificationUiVisibility.Toggle();
                Assert.IsFalse(OmniVerificationUiVisibility.Hidden);
                OmniVerificationUiVisibility.SetHidden(false);
                Assert.AreEqual(2, notified);
            }
            finally
            {
                OmniVerificationUiVisibility.Changed -= OnChanged;
                OmniVerificationUiVisibility.SetHidden(false);
                OmniVerificationUiVisibility.EndImgui();
            }
        }

        [Test]
        public void MotionVectorsLegend_ExplainsThatYellowMeansNoMotion()
        {
            OmniVerificationUiText.SetJapaneseForTests(true);
            StringAssert.Contains("黄色＝動きなし", OmniVerificationUiText.MotionVectorsLegend);
            StringAssert.Contains("黄色＝動きなし", OmniVerificationUiText.MotionVectorsHelp);

            OmniVerificationUiText.SetJapaneseForTests(false);
            StringAssert.Contains("Yellow = no motion", OmniVerificationUiText.MotionVectorsLegend);
        }

        [Test]
        public void HelpPopup_IsIgnoredOutsideAPanel()
        {
            var button = new Button();
            OmniVerificationUiText.AttachHelp(button, "help");
            Assert.DoesNotThrow(() => OmniVerificationUiText.ShowHelp(button, "help"));
            Assert.IsNull(OmniVerificationUiText.VisibleHelpText(button));
        }

        [Test]
        public void ActionLabels_FollowTheLanguageInBothDirections()
        {
            OmniVerificationUiText.SetJapaneseForTests(true);
            Assert.AreEqual("Lightmap をベイク", OmniVerificationUiText.ActionLabel("Bake Lightmaps"));
            Assert.AreEqual("撮影して採点", OmniVerificationUiText.ActionLabel("撮影して採点"));
            Assert.AreEqual("未知の操作", OmniVerificationUiText.ActionLabel("未知の操作"));

            OmniVerificationUiText.SetJapaneseForTests(false);
            Assert.AreEqual("Bake Lightmaps", OmniVerificationUiText.ActionLabel("Bake Lightmaps"));
            Assert.AreEqual("Capture and score", OmniVerificationUiText.ActionLabel("撮影して採点"));
        }

        [Test]
        public void EveryJapaneseOrEnglishSceneActionLabelHasAPair()
        {
            OmniVerificationUiText.SetJapaneseForTests(true);
            foreach (System.Reflection.MethodInfo method in UnityEditor.TypeCache.GetMethodsWithAttribute<OmniVerificationSceneActionAttribute>())
            {
                foreach (OmniVerificationSceneActionAttribute attribute in
                         method.GetCustomAttributes(typeof(OmniVerificationSceneActionAttribute), false))
                {
                    string japanese = OmniVerificationUiText.ActionLabel(attribute.Label);
                    OmniVerificationUiText.SetJapaneseForTests(false);
                    string english = OmniVerificationUiText.ActionLabel(attribute.Label);
                    OmniVerificationUiText.SetJapaneseForTests(true);
                    Assert.AreNotEqual(japanese, english, method.Name + ": no English/Japanese pair for " + attribute.Label);
                }
            }
        }
    }
}
