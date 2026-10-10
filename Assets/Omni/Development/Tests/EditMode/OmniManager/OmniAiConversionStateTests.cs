using NUnit.Framework;
using Omni.Editor.Manager.AiConversion;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// AI 変換依頼の状態（<see cref="OmniAiConversionState.Evaluate"/>）が、設計の表どおりであることを確かめます。
    /// 純粋関数なので、入力の組み合わせだけで決まります。
    /// </summary>
    public sealed class OmniAiConversionStateTests
    {
        private const string Src1 = "src-1";
        private const string Src2 = "src-2";
        private const string Out1 = "out-1";
        private const string Out2 = "out-2";

        private static OmniAiConversionInputs Base() => new OmniAiConversionInputs
        {
            CurrentSourceFingerprint = Src1,
        };

        private static OmniAiConversionInputs WithJudge(OmniAiConversionInputs i, bool passed, string sourceFingerprint = Src1,
            string output = Out1)
        {
            i.HasJudge = true;
            i.JudgePassed = passed;
            i.JudgeSourceFingerprint = sourceFingerprint;
            i.JudgeOutputFingerprint = output;
            return i;
        }

        private static OmniAiConversionInputs WithRequest(OmniAiConversionInputs i, string requestFingerprint = Src1, int attempt = 1)
        {
            i.HasRequest = true;
            i.Attempt = attempt;
            i.RequestSourceFingerprint = requestFingerprint;
            return i;
        }

        private static OmniAiConversionInputs WithConfirmation(OmniAiConversionInputs i, string source = Src1, string output = Out1)
        {
            i.HasConfirmation = true;
            i.ConfirmedSourceFingerprint = source;
            i.ConfirmedOutputFingerprint = output;
            return i;
        }

        [Test]
        public void NoJudgeNoRequest_IsNone()
        {
            Assert.AreEqual(OmniAiConversionStatus.None, OmniAiConversionState.Evaluate(Base()));
        }

        [Test]
        public void JudgeFailedWithoutRequest_IsUnconvertible()
        {
            OmniAiConversionInputs i = WithJudge(Base(), false);
            Assert.AreEqual(OmniAiConversionStatus.Unconvertible, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void StaleJudgeWithoutRequest_IsNone()
        {
            // 元が変わった後の判定は、今の内容に対するものではない。
            OmniAiConversionInputs i = WithJudge(Base(), false, Src2);
            Assert.AreEqual(OmniAiConversionStatus.None, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void RequestWithUnchangedSourceAndNoResult_IsAiPending()
        {
            OmniAiConversionInputs i = WithRequest(WithJudge(Base(), false));
            Assert.AreEqual(OmniAiConversionStatus.AiPending, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void RequestWithoutAnyJudge_IsAiPending()
        {
            OmniAiConversionInputs i = WithRequest(Base());
            Assert.AreEqual(OmniAiConversionStatus.AiPending, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void ResultNoneWithUnchangedSource_IsAiNotApplicable()
        {
            OmniAiConversionInputs i = WithRequest(WithJudge(Base(), false));
            i.HasResult = true;
            i.ResultAction = OmniAiConversionState.ActionNone;
            Assert.AreEqual(OmniAiConversionStatus.AiNotApplicable, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void ResultNoneWithoutJudge_IsAiNotApplicable()
        {
            OmniAiConversionInputs i = WithRequest(Base());
            i.HasResult = true;
            i.ResultAction = OmniAiConversionState.ActionNone;
            Assert.AreEqual(OmniAiConversionStatus.AiNotApplicable, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void ResultModifiedButSourceUnchanged_IsStillAiPending()
        {
            // AI は「書き換えた」と答えたが、まだ保存を検知していない。
            OmniAiConversionInputs i = WithRequest(WithJudge(Base(), false));
            i.HasResult = true;
            i.ResultAction = OmniAiConversionState.ActionModified;
            Assert.AreEqual(OmniAiConversionStatus.AiPending, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void SourceEditedAfterRequest_JudgeFails_IsAiFailedAgain()
        {
            OmniAiConversionInputs i = WithJudge(Base(), false, Src2);
            i.CurrentSourceFingerprint = Src2;
            i = WithRequest(i, Src1, 2);
            Assert.AreEqual(OmniAiConversionStatus.AiFailedAgain, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void SourceEditedAfterRequest_WaitingForRejudge_IsAiPending()
        {
            OmniAiConversionInputs i = WithJudge(Base(), false, Src1);
            i.CurrentSourceFingerprint = Src2;
            i = WithRequest(i, Src1);
            Assert.AreEqual(OmniAiConversionStatus.AiPending, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void ResultNoneButSourceEditedAndJudgeFails_IsAiFailedAgain()
        {
            // 「対応不可」と答えた後に、人が元を直した。その判定が失敗なら、対応不可ではなく失敗。
            OmniAiConversionInputs i = WithJudge(Base(), false, Src2);
            i.CurrentSourceFingerprint = Src2;
            i = WithRequest(i, Src1);
            i.HasResult = true;
            i.ResultAction = OmniAiConversionState.ActionNone;
            Assert.AreEqual(OmniAiConversionStatus.AiFailedAgain, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void JudgePassedWithoutConfirmation_IsConvertedUnconfirmed()
        {
            OmniAiConversionInputs i = WithJudge(Base(), true);
            Assert.AreEqual(OmniAiConversionStatus.ConvertedUnconfirmed, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void JudgePassedAfterAiEdit_IsConvertedUnconfirmed()
        {
            OmniAiConversionInputs i = WithJudge(Base(), true, Src2);
            i.CurrentSourceFingerprint = Src2;
            i = WithRequest(i, Src1);
            Assert.AreEqual(OmniAiConversionStatus.ConvertedUnconfirmed, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void JudgePassedBeatsAiNotApplicable()
        {
            // AI が none と答えても、機械判定が成功なら機械判定が最終。
            OmniAiConversionInputs i = WithRequest(WithJudge(Base(), true));
            i.HasResult = true;
            i.ResultAction = OmniAiConversionState.ActionNone;
            Assert.AreEqual(OmniAiConversionStatus.ConvertedUnconfirmed, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void ConfirmationMatchingSourceAndOutput_IsConfirmed()
        {
            OmniAiConversionInputs i = WithConfirmation(WithJudge(Base(), true));
            Assert.AreEqual(OmniAiConversionStatus.Confirmed, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void ConfirmationWithDifferentSource_IsConvertedUnconfirmed()
        {
            OmniAiConversionInputs i = WithConfirmation(WithJudge(Base(), true), Src2);
            Assert.AreEqual(OmniAiConversionStatus.ConvertedUnconfirmed, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void ConfirmationWithDifferentOutput_IsConvertedUnconfirmed()
        {
            OmniAiConversionInputs i = WithConfirmation(WithJudge(Base(), true), Src1, Out2);
            Assert.AreEqual(OmniAiConversionStatus.ConvertedUnconfirmed, OmniAiConversionState.Evaluate(i));
        }

        [TestCase(null)]
        [TestCase("")]
        public void ConfirmationWithoutOutputFingerprint_SourceMatchSuffices(string confirmedOutput)
        {
            // 生成物が無い clone 直後に確認した記録（生成待ち）。
            OmniAiConversionInputs i = WithConfirmation(WithJudge(Base(), true), Src1, confirmedOutput);
            Assert.AreEqual(OmniAiConversionStatus.Confirmed, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void ConfirmationWithoutOutputFingerprint_ButDifferentSource_IsNotConfirmed()
        {
            OmniAiConversionInputs i = WithConfirmation(WithJudge(Base(), true), Src2, string.Empty);
            Assert.AreEqual(OmniAiConversionStatus.ConvertedUnconfirmed, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void JudgeWithoutOutputFingerprint_SourceMatchSuffices()
        {
            OmniAiConversionInputs i = WithConfirmation(WithJudge(Base(), true, Src1, string.Empty));
            Assert.AreEqual(OmniAiConversionStatus.Confirmed, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void EditAfterConfirmation_ReturnsToConvertedUnconfirmed()
        {
            // 確認済みにした後で元を編集し、再判定が成功した。確認の指紋は古い元のままなので、青へ戻る。
            OmniAiConversionInputs i = WithConfirmation(WithJudge(Base(), true, Src2), Src1);
            i.CurrentSourceFingerprint = Src2;
            Assert.AreEqual(OmniAiConversionStatus.ConvertedUnconfirmed, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void ConfirmationDoesNotRescueFailingJudge()
        {
            OmniAiConversionInputs i = WithConfirmation(WithJudge(Base(), false));
            Assert.AreEqual(OmniAiConversionStatus.Unconvertible, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void MissingFingerprints_NeverMatch()
        {
            // 指紋が取れていない（空）ものどうしは、一致とみなさない（Fail Closed）。
            var i = new OmniAiConversionInputs { HasJudge = true, JudgePassed = true };
            Assert.AreEqual(OmniAiConversionStatus.None, OmniAiConversionState.Evaluate(i));
        }

        [Test]
        public void EveryStatusHasDisplayData()
        {
            foreach (OmniAiConversionStatus status in System.Enum.GetValues(typeof(OmniAiConversionStatus)))
            {
                Assert.IsNotEmpty(OmniAiConversionStatusText.Label(status, 2), status.ToString());
                if (status != OmniAiConversionStatus.None)
                {
                    Assert.IsNotEmpty(OmniAiConversionStatusText.IconName(status), status.ToString());
                    Assert.AreNotEqual(OmniAiConversionIconColor.None, OmniAiConversionStatusText.ColorOf(status), status.ToString());
                }
            }

            Assert.IsTrue(OmniAiConversionStatusText.ShowsAttempt(OmniAiConversionStatus.AiFailedAgain));
            Assert.IsFalse(OmniAiConversionStatusText.ShowsAttempt(OmniAiConversionStatus.Unconvertible));
        }

        [Test]
        public void Tooltip_IncludesExperimentalMarkAndFirstFailure()
        {
            string tip = OmniAiConversionStatusText.Tooltip(OmniAiConversionStatus.AiFailedAgain, 2, true, "J3 hit");
            StringAssert.Contains("J3 hit", tip);
            Assert.Greater(tip.Split('\n').Length, 2);

            string confirmed = OmniAiConversionStatusText.Tooltip(OmniAiConversionStatus.Confirmed, 1, false, "ignored");
            StringAssert.DoesNotContain("ignored", confirmed);
        }
    }
}
