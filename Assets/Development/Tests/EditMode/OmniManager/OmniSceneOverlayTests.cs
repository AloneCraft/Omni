using System;
using NUnit.Framework;
using Omni.Editor.Overlay;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// OmniSceneOverlayの論理「位置」「角度」欄が、カメラ姿勢を置き換えた成功時に
    /// 不変条件モニタへ通知する契約を固定します。
    /// </summary>
    /// <remarks>
    /// UB-019: Overlay（UIElements）の欄への入力はScene ViewのIMGUI入力として監視に記録されないため、
    /// 通知が無いと利用者が入力した角度変更が「Stable without input」の破れとして警告されていた。
    /// </remarks>
    [TestFixture]
    public sealed class OmniSceneOverlayTests
    {
        private const string NotifyCall = "NotifyLogicalPoseFieldApplied(";

        [Test]
        public void BuildCoordinateContent()
        {
            string source = ReadSource();
            {
                //位置欄: 移動に成功したときだけ通知し、失敗時の警告経路には通知を置かないテスト
                string body = Slice(
                    source,
                    "EventCallback<ChangeEvent<string>> onPositionChanged",
                    "positionX.RegisterValueChangedCallback(onPositionChanged);");
                Assert.That(CountOccurrences(body, NotifyCall), Is.EqualTo(1));
                StringAssert.Contains("NotifyLogicalPoseFieldApplied(sceneView, \"Position\")", body);
                AssertNotifyOnlyOnSuccess(body);
            }
            {
                //角度欄: 回転に成功したときだけ通知し、失敗時の警告経路には通知を置かないテスト
                string body = Slice(
                    source,
                    "EventCallback<ChangeEvent<double>> onRotationChanged",
                    "rotationX.RegisterValueChangedCallback(onRotationChanged);");
                Assert.That(CountOccurrences(body, NotifyCall), Is.EqualTo(1));
                StringAssert.Contains("NotifyLogicalPoseFieldApplied(sceneView, \"Rotation\")", body);
                AssertNotifyOnlyOnSuccess(body);
            }
            {
                //UB-022。「Unity:」行のピン留め注記は、floatで表せるかではなく実際のピン留め状態で決めるテスト
                string body = Slice(
                    source,
                    "bool pivotPinned =",
                    "unityLabel.text =");
                StringAssert.Contains("TryGetViewportStateSnapshot(", body);
                StringAssert.Contains(".PivotPinned", body);
                StringAssert.Contains("ResolvePinnedNote(pivotPinned)", body);
                StringAssert.DoesNotContain("IsPositionRepresentable", body);
            }
            {
                //UB-023。Refreshは入力エラーを保持したまま警告行を作り直すテスト
                string body = Slice(
                    source,
                    "void Refresh()",
                    "EventCallback<ChangeEvent<string>> onPositionChanged");
                StringAssert.Contains("ResolvePrecisionLabel(coordinateInputError, BuildPrecisionWarning(sceneView))", body);
            }
            {
                //UB-023。解析できなかった入力は「TryMoveCamera failed」として記録せず、入力エラーとして保持するテスト
                string body = Slice(
                    source,
                    "EventCallback<ChangeEvent<string>> onPositionChanged",
                    "positionX.RegisterValueChangedCallback(onPositionChanged);");
                int resolvedGuard = body.IndexOf("if (resolved)", StringComparison.Ordinal);
                int moveFailedLog = body.IndexOf("TryMoveCamera failed", StringComparison.Ordinal);
                Assert.That(resolvedGuard, Is.GreaterThanOrEqualTo(0), "if (resolved)");
                Assert.That(moveFailedLog, Is.GreaterThan(resolvedGuard));
                StringAssert.Contains("coordinateInputError = OmniL10n.Tr(", body);
                StringAssert.Contains("coordinateInputError = null;", body);
            }
            {
                //UB-023。入力エラーは文字の編集で消し、Enter確定後のフォーカスの入り直し（FocusIn）では消さないテスト
                string body = Slice(
                    source,
                    "positionZ.RegisterValueChangedCallback(onPositionChanged);",
                    "EventCallback<ChangeEvent<double>> onRotationChanged");
                StringAssert.Contains("RegisterCallback<InputEvent>(_ => ClearCoordinateInputError())", body);
                StringAssert.DoesNotContain("FocusInEvent", body);
            }
            {
                //UB-023。文字の編集で入力エラーを消したら、視点が動かずRefreshが呼ばれなくても警告行をその場で書き直すテスト
                string body = Slice(
                    source,
                    "void ClearCoordinateInputError()",
                    "void Refresh()");
                StringAssert.Contains("coordinateInputError = null;", body);
                StringAssert.Contains("precisionLabel.text = ResolvePrecisionLabel(", body);
            }
            {
                //角度欄もUB-023と同じく、失敗の理由を保持し、成功で消すテスト
                string body = Slice(
                    source,
                    "EventCallback<ChangeEvent<double>> onRotationChanged",
                    "rotationX.RegisterValueChangedCallback(onRotationChanged);");
                StringAssert.Contains("coordinateInputError = OmniL10n.Tr(", body);
                StringAssert.Contains("coordinateInputError = null;", body);
                StringAssert.Contains("ResolvePrecisionLabel(coordinateInputError, BuildPrecisionWarning(sceneView))", body);
            }
            {
                //角度欄の文字を編集し始めたときも、保持した入力エラーを消して警告行を書き直すテスト
                string body = Slice(
                    source,
                    "rotationZ.RegisterValueChangedCallback(onRotationChanged);",
                    "refresh = Refresh;");
                StringAssert.Contains("RegisterCallback<InputEvent>(_ => ClearCoordinateInputError())", body);
            }
        }

        [Test]
        public void RotationInput_ValidatesOriginalRangeBeforeCreatingQuaternion()
        {
            string source = ReadSource();
            StringAssert.Contains("var rotationX = new DoubleField(\"X\")", source);
            StringAssert.Contains("var rotationY = new DoubleField(\"Y\")", source);
            StringAssert.Contains("var rotationZ = new DoubleField(\"Z\")", source);

            string body = Slice(
                source,
                "onRotationChanged = _ =>",
                "rotationX.RegisterValueChangedCallback(onRotationChanged);");
            StringAssert.Contains("TryResolveEditedRotation(", body);
            StringAssert.DoesNotContain("Quaternion.Euler(euler)", body);

            int resolvedGuard = body.IndexOf("if (resolved)", StringComparison.Ordinal);
            int moveFailedLog = body.IndexOf(
                "TryMoveCamera failed while changing rotation",
                StringComparison.Ordinal);
            Assert.That(resolvedGuard, Is.GreaterThanOrEqualTo(0), "if (resolved)");
            Assert.That(moveFailedLog, Is.GreaterThan(resolvedGuard));
        }

        [Test]
        public void TryResolveEditedRotation_RejectsNonFiniteAndFloatOverflowWithoutQuaternionSideEffects()
        {
            double[] invalidValues =
            {
                double.NaN,
                double.PositiveInfinity,
                double.NegativeInfinity,
                1e39,
                -1e39,
            };

            foreach (double value in invalidValues)
            {
                Assert.That(
                    OmniSceneOverlay.TryResolveEditedRotation(
                        value, 0.0, 0.0, out Vector3 euler, out Quaternion rotation),
                    Is.False,
                    value.ToString("R"));
                Assert.That(euler, Is.EqualTo(Vector3.zero));
                Assert.That(rotation, Is.EqualTo(Quaternion.identity));
            }
        }

        [Test]
        public void TryResolveEditedRotation_AcceptsFiniteRepresentableAngles()
        {
            Assert.That(
                OmniSceneOverlay.TryResolveEditedRotation(
                    330.0, -720.0, 41.5, out Vector3 euler, out Quaternion rotation),
                Is.True);
            Assert.That(euler, Is.EqualTo(new Vector3(330.0f, -720.0f, 41.5f)));
            Assert.That(float.IsFinite(rotation.x), Is.True);
            Assert.That(float.IsFinite(rotation.y), Is.True);
            Assert.That(float.IsFinite(rotation.z), Is.True);
            Assert.That(float.IsFinite(rotation.w), Is.True);
        }

        [Test]
        public void NotifyLogicalPoseFieldApplied()
        {
            string body = Slice(
                ReadSource(),
                "private static void NotifyLogicalPoseFieldApplied(",
                "位置欄の確定から移動先を組み立てます");
            {
                //比較基準だけを破棄する通知を使う（違反の記録は残る）テスト
                StringAssert.Contains("OmniInvariantMonitor.NotifyCameraDiscontinuity(", body);
            }
            {
                //F専用の「Focus frame applied」を記録する通知は流用しないテスト
                StringAssert.DoesNotContain("NotifyFocusFrameApplied", body);
            }
        }

        [Test]
        public void TryResolveEditedPosition()
        {
            var positionX = new OmniScientificLengthField("X", true, true);
            var positionY = new OmniScientificLengthField("Y", true, true);
            var positionZ = new OmniScientificLengthField("Z", true, true);
            Omni.Logical.Scalar exactX = Omni.Logical.ScalarField.FromString("-29.855648");
            Omni.Logical.Scalar exactY = Omni.Logical.ScalarField.FromString("-24.334795");
            Omni.Logical.Scalar exactZ = Omni.Logical.ScalarField.FromString("-223.288086");
            positionX.SetValueWithoutNotify(exactX);
            positionY.SetValueWithoutNotify(exactY);
            positionZ.SetValueWithoutNotify(exactZ);
            {
                //前提: フォーカスの無い欄の文字列は全精度ではなく短縮表示になっているテスト
                Assert.That(positionX.value, Is.Not.EqualTo(OmniLengthFormat.FormatExactOverlay(exactX)));
            }
            {
                //UB-021。Z欄だけ確定したとき、X/Yは短縮表示の丸め値ではなく全精度の値のまま使うテスト
                Assert.That(OmniLengthFormat.TryParseOverlay("1e12", true, true, out Omni.Logical.Scalar farZ), Is.True);
                Assert.That(
                    OmniSceneOverlay.TryResolveEditedPosition(
                        positionZ, "1e12", positionX, positionY, positionZ, out Omni.Logical.Position3 position),
                    Is.True);
                Assert.That(position.Value.X.ToString(), Is.EqualTo(exactX.ToString()));
                Assert.That(position.Value.Y.ToString(), Is.EqualTo(exactY.ToString()));
                Assert.That(position.Value.Z.ToString(), Is.EqualTo(farZ.ToString()));
            }
            {
                //X欄を確定したときはXだけが入力値になり、Y/Zは全精度のまま残るテスト
                Assert.That(OmniLengthFormat.TryParseOverlay("12.5", true, true, out Omni.Logical.Scalar editedX), Is.True);
                Assert.That(
                    OmniSceneOverlay.TryResolveEditedPosition(
                        positionX, "12.5", positionX, positionY, positionZ, out Omni.Logical.Position3 position),
                    Is.True);
                Assert.That(position.Value.X.ToString(), Is.EqualTo(editedX.ToString()));
                Assert.That(position.Value.Y.ToString(), Is.EqualTo(exactY.ToString()));
                Assert.That(position.Value.Z.ToString(), Is.EqualTo(exactZ.ToString()));
            }
            {
                //解析できない入力や、3欄以外からの通知では移動先を作らないテスト
                Assert.That(
                    OmniSceneOverlay.TryResolveEditedPosition(
                        positionX, "not-a-number", positionX, positionY, positionZ, out _),
                    Is.False);
                Assert.That(
                    OmniSceneOverlay.TryResolveEditedPosition(
                        new object(), "1", positionX, positionY, positionZ, out _),
                    Is.False);
            }
        }

        [Test]
        public void ResolvePrecisionLabel()
        {
            {
                //入力エラーも精度警告も無ければ空のテスト
                Assert.That(OmniSceneOverlay.ResolvePrecisionLabel(null, string.Empty), Is.Empty);
                Assert.That(OmniSceneOverlay.ResolvePrecisionLabel(string.Empty, null), Is.Empty);
            }
            {
                //精度警告だけなら、そのまま返すテスト
                Assert.That(OmniSceneOverlay.ResolvePrecisionLabel(null, "warning"), Is.EqualTo("warning"));
            }
            {
                //UB-023。入力エラーは精度警告が無くても残るテスト
                Assert.That(OmniSceneOverlay.ResolvePrecisionLabel("input error", string.Empty), Is.EqualTo("input error"));
            }
            {
                //入力エラーと精度警告の両方があれば、入力エラーを先に並べるテスト
                Assert.That(
                    OmniSceneOverlay.ResolvePrecisionLabel("input error", "warning"),
                    Is.EqualTo("input error\nwarning"));
            }
        }

        [Test]
        public void ResolvePinnedNote()
        {
            {
                //実際にピン留めしている（Radialの仮想ビューポートで安全域外）ときだけ注記を出すテスト
                Assert.That(
                    OmniSceneOverlay.ResolvePinnedNote(true),
                    Is.EqualTo(Omni.Localization.OmniL10n.Tr("  ⚠ Pinned (actual position is tracked via Logical)")));
            }
            {
                //UB-022。ピン留めしていない（標準描画など）なら、floatで表せない位置でも注記を出さないテスト
                Assert.That(OmniSceneOverlay.ResolvePinnedNote(false), Is.Empty);
            }
        }

        private static void AssertNotifyOnlyOnSuccess(string body)
        {
            int success = body.IndexOf("if (moved)", StringComparison.Ordinal);
            int failure = body.IndexOf("else", success < 0 ? 0 : success, StringComparison.Ordinal);
            int notify = body.IndexOf(NotifyCall, StringComparison.Ordinal);
            Assert.That(success, Is.GreaterThanOrEqualTo(0), "if (moved)");
            Assert.That(failure, Is.GreaterThan(success), "else");
            Assert.That(notify, Is.GreaterThan(success).And.LessThan(failure));
        }

        private static string ReadSource()
        {
            return OmniTestContractResolver.ReadProductSource(
                OmniTestContractResolver.SceneOverlaySource,
                "class OmniSceneOverlay");
        }

        private static string Slice(string source, string startMarker, string endMarker)
        {
            int start = source.IndexOf(startMarker, StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0), startMarker);
            int end = source.IndexOf(endMarker, start, StringComparison.Ordinal);
            Assert.That(end, Is.GreaterThan(start), endMarker);
            return source.Substring(start, end - start);
        }

        private static int CountOccurrences(string source, string value)
        {
            int count = 0;
            int index = source.IndexOf(value, StringComparison.Ordinal);
            while (index >= 0)
            {
                count++;
                index = source.IndexOf(value, index + value.Length, StringComparison.Ordinal);
            }

            return count;
        }
    }
}
