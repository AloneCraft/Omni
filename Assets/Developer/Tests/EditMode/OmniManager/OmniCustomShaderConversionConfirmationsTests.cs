using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 自作 Shader の変換の確認済みの表。指紋の一致で確認済み、記録の後に元・出力が変われば Changed（青へ戻る）、
    /// 承認した検出は確認と別に持つ、を検証します。表は一時フォルダに作り、プロジェクトに他の表があるときは確かめません
    /// （書き込み先が一時の表に決まらないため）。
    /// </summary>
    [TestFixture]
    public sealed class OmniCustomShaderConversionConfirmationsTests
    {
        private const string Folder = CustomShaderFixtureManifest.TemporaryFolder + "/Confirmations";
        private const string SourceFingerprint = "src-1";
        private const string OutputFingerprint = "out-1";

        private OmniCustomShaderConversionConfirmations _registry;
        private Shader _shader;
        private int _changedCount;

        private void CountChanged() => _changedCount++;

        [SetUp]
        public void SetUp()
        {
            Assume.That(AssetDatabase.FindAssets("t:" + nameof(OmniCustomShaderConversionConfirmations)), Is.Empty,
                "プロジェクトに自作 Shader の確認済みの表があるので、書き込み先が一時の表に決まりません");
            DeleteTemporary();
            AssetDatabase.CreateFolder("Assets", CustomShaderFixtureManifest.TemporaryFolder.Substring("Assets/".Length));
            AssetDatabase.CreateFolder(CustomShaderFixtureManifest.TemporaryFolder, "Confirmations");

            // 確認の対象にする Shader アセット（中身は何でもよい）。
            string shaderPath = Folder + "/Confirmed.shader";
            File.WriteAllText(Path.GetFullPath(shaderPath),
                "Shader \"Tests/OmniAiJudgeCopy/Confirmed\" { SubShader { Pass { } } }");
            AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceSynchronousImport);
            _shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            Assert.That(_shader, Is.Not.Null, shaderPath);

            _registry = ScriptableObject.CreateInstance<OmniCustomShaderConversionConfirmations>();
            AssetDatabase.CreateAsset(_registry, Folder + "/Confirmations.asset");
            AssetDatabase.SaveAssets();
            OmniCustomShaderConversionConfirmations.InvalidateRegistryCache();

            _changedCount = 0;
            OmniCustomShaderConversionConfirmations.Changed += CountChanged;
        }

        [TearDown]
        public void TearDown()
        {
            OmniCustomShaderConversionConfirmations.Changed -= CountChanged;
            DeleteTemporary();
            OmniCustomShaderConversionConfirmations.InvalidateRegistryCache();
        }

        private static void DeleteTemporary()
        {
            if (AssetDatabase.IsValidFolder(CustomShaderFixtureManifest.TemporaryFolder))
                AssetDatabase.DeleteAsset(CustomShaderFixtureManifest.TemporaryFolder);
        }

        private static OmniCustomShaderConversionConfirmations.Entry Entry(string source, string output, int schema = OmniCustomShaderConversionConfirmations.CurrentJudgeSchema)
        {
            return new OmniCustomShaderConversionConfirmations.Entry
            {
                sourceFingerprint = source,
                outputFingerprint = output,
                judgeSchema = schema,
            };
        }

        // ── EvaluateEntries（純粋な判定）──

        [Test]
        public void EvaluateEntries()
        {
            var confirmed = new List<OmniCustomShaderConversionConfirmations.Entry> { Entry("s", "o") };
            {
                // 記録が無い
                Assert.That(OmniCustomShaderConversionConfirmations.EvaluateEntries(null, "s", "o"),
                    Is.EqualTo(OmniCustomShaderConversionConfirmations.State.None));
                Assert.That(OmniCustomShaderConversionConfirmations.EvaluateEntries(new List<OmniCustomShaderConversionConfirmations.Entry>(), "s", "o"),
                    Is.EqualTo(OmniCustomShaderConversionConfirmations.State.None));
            }
            {
                // 元と出力が合う
                Assert.That(OmniCustomShaderConversionConfirmations.EvaluateEntries(confirmed, "s", "o"),
                    Is.EqualTo(OmniCustomShaderConversionConfirmations.State.Confirmed));
                Assert.That(OmniCustomShaderConversionConfirmations.EvaluateEntries(confirmed, "S", "O"),
                    Is.EqualTo(OmniCustomShaderConversionConfirmations.State.Confirmed), "指紋の大小は区別しない");
            }
            {
                // 元が変わった／出力が変わった
                Assert.That(OmniCustomShaderConversionConfirmations.EvaluateEntries(confirmed, "s2", "o"),
                    Is.EqualTo(OmniCustomShaderConversionConfirmations.State.Changed));
                Assert.That(OmniCustomShaderConversionConfirmations.EvaluateEntries(confirmed, "s", "o2"),
                    Is.EqualTo(OmniCustomShaderConversionConfirmations.State.Changed));
            }
            {
                // 生成物がまだ無い（clone 直後）: 元の指紋が合えば確認済みのまま
                Assert.That(OmniCustomShaderConversionConfirmations.EvaluateEntries(confirmed, "s", null),
                    Is.EqualTo(OmniCustomShaderConversionConfirmations.State.Confirmed));
                Assert.That(OmniCustomShaderConversionConfirmations.EvaluateEntries(confirmed, "s2", null),
                    Is.EqualTo(OmniCustomShaderConversionConfirmations.State.Changed));
            }
            {
                // 判定の版が違う記録は信用しない
                var old = new List<OmniCustomShaderConversionConfirmations.Entry>
                {
                    Entry("s", "o", OmniCustomShaderConversionConfirmations.CurrentJudgeSchema + 1),
                };
                Assert.That(OmniCustomShaderConversionConfirmations.EvaluateEntries(old, "s", "o"),
                    Is.EqualTo(OmniCustomShaderConversionConfirmations.State.Changed));
            }
            {
                // 承認だけの項目（確認の指紋が空）は確認済みにならない
                var approvalOnly = new List<OmniCustomShaderConversionConfirmations.Entry> { Entry("", "") };
                Assert.That(OmniCustomShaderConversionConfirmations.EvaluateEntries(approvalOnly, "s", "o"),
                    Is.EqualTo(OmniCustomShaderConversionConfirmations.State.None));
            }
        }

        // ── Confirm／Unconfirm ──

        [Test]
        public void Confirm_ThenEvaluate_FollowsFingerprints()
        {
            Assert.That(OmniCustomShaderConversionConfirmations.Evaluate(_shader, SourceFingerprint, OutputFingerprint),
                Is.EqualTo(OmniCustomShaderConversionConfirmations.State.None));

            Assert.That(OmniCustomShaderConversionConfirmations.Confirm(
                    _shader, OmniCustomShaderConversionConfirmations.KindShaderLab, SourceFingerprint, OutputFingerprint),
                Is.SameAs(_registry));
            Assert.That(_changedCount, Is.GreaterThanOrEqualTo(1), "Changed が通知される");
            Assert.That(OmniCustomShaderConversionConfirmations.Evaluate(_shader, SourceFingerprint, OutputFingerprint),
                Is.EqualTo(OmniCustomShaderConversionConfirmations.State.Confirmed));
            Assert.That(OmniCustomShaderConversionConfirmations.Evaluate(AssetDatabase.GetAssetPath(_shader), SourceFingerprint, OutputFingerprint),
                Is.EqualTo(OmniCustomShaderConversionConfirmations.State.Confirmed), "パスで指定しても同じ");
            Assert.That(OmniCustomShaderConversionConfirmations.Evaluate(_shader, "edited", OutputFingerprint),
                Is.EqualTo(OmniCustomShaderConversionConfirmations.State.Changed));
            Assert.That(OmniCustomShaderConversionConfirmations.Evaluate(_shader, SourceFingerprint, "regenerated"),
                Is.EqualTo(OmniCustomShaderConversionConfirmations.State.Changed));

            // 同じ Shader の記録は書き換え、増やさない
            OmniCustomShaderConversionConfirmations.Confirm(_shader, OmniCustomShaderConversionConfirmations.KindShaderLab, "edited", OutputFingerprint);
            Assert.That(_registry.Entries.Count, Is.EqualTo(1));
            Assert.That(OmniCustomShaderConversionConfirmations.Evaluate(_shader, "edited", OutputFingerprint),
                Is.EqualTo(OmniCustomShaderConversionConfirmations.State.Confirmed));

            Assert.That(OmniCustomShaderConversionConfirmations.Unconfirm(_shader), Is.EqualTo(1));
            Assert.That(OmniCustomShaderConversionConfirmations.Evaluate(_shader, "edited", OutputFingerprint),
                Is.EqualTo(OmniCustomShaderConversionConfirmations.State.None));
            Assert.That(_registry.Entries.Count, Is.EqualTo(0), "承認も無い項目は消える");
            Assert.That(OmniCustomShaderConversionConfirmations.Unconfirm(_shader), Is.EqualTo(0));
        }

        [Test]
        public void Confirm_RejectsMissingArguments()
        {
            Assert.Throws<System.ArgumentNullException>(() =>
                OmniCustomShaderConversionConfirmations.Confirm(null, "shaderlab", "s", "o"));
            Assert.Throws<System.ArgumentException>(() =>
                OmniCustomShaderConversionConfirmations.Confirm(_shader, "shaderlab", string.Empty, "o"));
            Assert.That(OmniCustomShaderConversionConfirmations.Evaluate((Shader)null, "s", "o"),
                Is.EqualTo(OmniCustomShaderConversionConfirmations.State.None));
        }

        [Test]
        public void Confirm_WithoutOutputFingerprint_StaysConfirmedUntilOutputDiffers()
        {
            OmniCustomShaderConversionConfirmations.Confirm(_shader, "shaderlab", SourceFingerprint, null);
            Assert.That(OmniCustomShaderConversionConfirmations.Evaluate(_shader, SourceFingerprint, "anything"),
                Is.EqualTo(OmniCustomShaderConversionConfirmations.State.Confirmed),
                "出力なしで確認した記録は、後で出力ができても元が同じなら確認済みのまま");
        }

        [Test]
        public void UnconfirmAll_RemovesConfirmationsButKeepsApprovals()
        {
            OmniCustomShaderConversionConfirmations.ApproveSilentHit(_shader, "shaderlab", "hit-1");
            OmniCustomShaderConversionConfirmations.Confirm(_shader, "shaderlab", SourceFingerprint, OutputFingerprint);
            Assert.That(OmniCustomShaderConversionConfirmations.UnconfirmAll(), Is.EqualTo(1));
            Assert.That(OmniCustomShaderConversionConfirmations.Evaluate(_shader, SourceFingerprint, OutputFingerprint),
                Is.EqualTo(OmniCustomShaderConversionConfirmations.State.None));
            Assert.That(OmniCustomShaderConversionConfirmations.TryGetApprovedFingerprints(AssetDatabase.GetAssetPath(_shader), out HashSet<string> approved),
                Is.True);
            Assert.That(approved, Is.EquivalentTo(new[] { "hit-1" }));
            Assert.That(OmniCustomShaderConversionConfirmations.CountAll(), Is.EqualTo(1));
        }

        // ── 検出の承認 ──

        [Test]
        public void ApproveAndRevokeSilentHit()
        {
            string path = AssetDatabase.GetAssetPath(_shader);
            Assert.That(OmniCustomShaderConversionConfirmations.TryGetApprovedFingerprints(path, out HashSet<string> none), Is.False);
            Assert.That(none, Is.Empty);

            Assert.That(OmniCustomShaderConversionConfirmations.ApproveSilentHit(_shader, "shaderlab", "hit-1"), Is.True);
            Assert.That(OmniCustomShaderConversionConfirmations.ApproveSilentHit(_shader, "shaderlab", "hit-1"), Is.False, "同じ指紋は増やさない");
            Assert.That(OmniCustomShaderConversionConfirmations.ApproveSilentHit(_shader, "shaderlab", "hit-2"), Is.True);
            Assert.That(OmniCustomShaderConversionConfirmations.TryGetApprovedFingerprints(path, out HashSet<string> approved), Is.True);
            Assert.That(approved, Is.EquivalentTo(new[] { "hit-1", "hit-2" }));
            Assert.That(OmniCustomShaderConversionConfirmations.Evaluate(_shader, SourceFingerprint, OutputFingerprint),
                Is.EqualTo(OmniCustomShaderConversionConfirmations.State.None), "承認だけでは確認済みにならない");

            Assert.That(OmniCustomShaderConversionConfirmations.RevokeSilentHit(_shader, "hit-1"), Is.True);
            Assert.That(OmniCustomShaderConversionConfirmations.RevokeSilentHit(_shader, "hit-1"), Is.False);
            OmniCustomShaderConversionConfirmations.TryGetApprovedFingerprints(path, out approved);
            Assert.That(approved, Is.EquivalentTo(new[] { "hit-2" }));
            Assert.That(OmniCustomShaderConversionConfirmations.RevokeSilentHit(_shader, "hit-2"), Is.True);
            Assert.That(_registry.Entries.Count, Is.EqualTo(0), "確認も承認も無い項目は消える");
        }

        // ── Undo ──

        [Test]
        public void Confirm_CanBeUndone()
        {
            Undo.IncrementCurrentGroup();
            OmniCustomShaderConversionConfirmations.Confirm(_shader, "shaderlab", SourceFingerprint, OutputFingerprint);
            Assert.That(OmniCustomShaderConversionConfirmations.Evaluate(_shader, SourceFingerprint, OutputFingerprint),
                Is.EqualTo(OmniCustomShaderConversionConfirmations.State.Confirmed));

            Undo.PerformUndo();
            Assert.That(OmniCustomShaderConversionConfirmations.Evaluate(_shader, SourceFingerprint, OutputFingerprint),
                Is.EqualTo(OmniCustomShaderConversionConfirmations.State.None), "Undo で確認が外れる");

            Undo.PerformRedo();
            Assert.That(OmniCustomShaderConversionConfirmations.Evaluate(_shader, SourceFingerprint, OutputFingerprint),
                Is.EqualTo(OmniCustomShaderConversionConfirmations.State.Confirmed), "Redo で戻る");
        }

        // ── Changed ──

        [Test]
        public void Changed_FiresForEveryMutation()
        {
            int before = _changedCount;
            OmniCustomShaderConversionConfirmations.Confirm(_shader, "shaderlab", SourceFingerprint, OutputFingerprint);
            Assert.That(_changedCount, Is.GreaterThan(before));

            before = _changedCount;
            OmniCustomShaderConversionConfirmations.ApproveSilentHit(_shader, "shaderlab", "hit-1");
            Assert.That(_changedCount, Is.GreaterThan(before));

            before = _changedCount;
            OmniCustomShaderConversionConfirmations.RevokeSilentHit(_shader, "hit-1");
            Assert.That(_changedCount, Is.GreaterThan(before));

            before = _changedCount;
            OmniCustomShaderConversionConfirmations.Unconfirm(_shader);
            Assert.That(_changedCount, Is.GreaterThan(before));

            before = _changedCount;
            Assert.That(OmniCustomShaderConversionConfirmations.Unconfirm(_shader), Is.EqualTo(0));
            Assert.That(_changedCount, Is.EqualTo(before), "何も変わらない呼び出しでは通知しない");
        }

        // ── 保存 ──

        [Test]
        public void Confirm_IsSavedToTheAssetFile()
        {
            OmniCustomShaderConversionConfirmations.Confirm(_shader, "shaderlab", SourceFingerprint, OutputFingerprint);
            OmniCustomShaderConversionConfirmations.ApproveSilentHit(_shader, "shaderlab", "hit-1");
            string yaml = File.ReadAllText(Path.GetFullPath(Folder + "/Confirmations.asset"));
            StringAssert.Contains(SourceFingerprint, yaml);
            StringAssert.Contains(OutputFingerprint, yaml);
            StringAssert.Contains("hit-1", yaml, "Git で共有できるよう、その場でファイルへ保存する");
        }
    }
}
