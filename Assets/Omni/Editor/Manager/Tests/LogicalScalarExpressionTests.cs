using System;
using System.Globalization;
using NUnit.Framework;
using Omni.Core;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>式の優先順位、失敗時の編集保持、既存SerializedPropertyのUndoを検証します。</summary>
    public sealed class LogicalScalarExpressionTests
    {
        [TestCase("1/1024", "0.0009765625")]
        [TestCase("2^-30", "0.000000000931322574615478515625")]
        [TestCase("(1+3)/8", "0.5")]
        [TestCase("1+2*3", "7")]
        [TestCase("2^3^2", "512")]
        [TestCase("-2^2", "-4")]
        [TestCase("(-2)^2", "4")]
        [TestCase("sqrt(1/1048576)", "0.0009765625")]
        [TestCase("abs(-.5)", "0.5")]
        [TestCase("max(1e-9,1/1024)", "0.0009765625")]
        [TestCase("min(1e-9,1)", "1e-9")]
        [TestCase("clamp(2^-30,1e-12,1)", "0.000000000931322574615478515625")]
        [TestCase("floor(-3.5)", "-4")]
        [TestCase("ceil(-3.5)", "-3")]
        [TestCase("round(2.5)", "2")]
        [TestCase("lerp(2,4,.5)", "3")]
        [TestCase("SQRT(0)", "0")]
        [TestCase(" .5E+1 ", "5")]
        public void Expressions(string text, string expected)
        {
            Assert.That(LogicalScalarExpression.TryEvaluate(text, out var result, out var error), Is.True, error);
            Assert.That(result, Is.EqualTo((LogicalScalar)LogicalScalarField.FromString(expected)));
        }
        [TestCase("")][TestCase(".")][TestCase("1e")][TestCase("1/0")][TestCase("0^0")]
        [TestCase("sqrt(-1)")][TestCase("2^.5")][TestCase("2^1000001")][TestCase("unknown")]
        [TestCase("sin(1)")][TestCase("1+(")][TestCase("1)")][TestCase("min(1)")]
        [TestCase("clamp(1,3,2)")][TestCase("NaN")][TestCase("Infinity")][TestCase("1e1000")]
        [TestCase("2(3)")][TestCase("min(1,2,3)")][TestCase("1;2")]
        public void RejectsInvalidInput(string text)
        {
            Assert.That(LogicalScalarExpression.TryEvaluate(text, out var value, out var error), Is.False);
            Assert.That(value, Is.EqualTo(LogicalScalar.Zero)); Assert.That(error, Is.Not.Empty);
        }
        [Test]
        public void LimitsCultureAndConstants()
        {
            foreach (var text in new[] { new string('1', 4097), new string('-', 65) + "1",
                new string('(', 65) + "1" + new string(')', 65), string.Join("+", new string('1', 257).ToCharArray()) })
                Assert.That(LogicalScalarExpression.TryEvaluate(text, out _, out _), Is.False);
            var culture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
                Assert.That(LogicalScalarExpression.TryEvaluate("1.5/2", out var r, out _), Is.True);
                Assert.That(r, Is.EqualTo((LogicalScalar)LogicalScalarField.FromString(".75")));
                Assert.That(LogicalScalarExpression.TryEvaluate("1,5", out _, out _), Is.False);
            }
            finally { CultureInfo.CurrentCulture = culture; }
            foreach (var text in new[] { "Pi/180", "TAU/2", "e", "phi", "sqrt2" })
                Assert.That(LogicalScalarExpression.TryEvaluate(text, out _, out var error), Is.True, error);
            Assert.That(LogicalScalarExpression.TryEvaluate(LogicalScalar.MinValue.ToString(), out var min, out _), Is.True);
            Assert.That(min, Is.EqualTo(LogicalScalar.MinValue));
        }
        [Test]
        public void InvalidTextAndCancelPreserveValue()
        {
            var state = new LogicalExpressionEditState(LogicalScalar.One);
            Assert.That(state.TryCommit("1/0", out _), Is.False);
            Assert.That(state.Text, Is.EqualTo("1/0")); Assert.That(state.Value, Is.EqualTo(LogicalScalar.One));
            state.Cancel(); Assert.That(state.Error, Is.Null); Assert.That(state.Text, Is.EqualTo("1"));
            Assert.That(state.TryCommit("1/1024", out var r), Is.True);
            Assert.That(state.Text, Is.EqualTo(r.ToString()));
            state.Synchronize(LogicalScalar.One); Assert.That(state.Text, Is.EqualTo("1"));
        }
        [Test]
        public void SerializedMultiEditUndoAndRoundTrip()
        {
            var a = ScriptableObject.CreateInstance<ExpressionHolder>();
            var b = ScriptableObject.CreateInstance<ExpressionHolder>();
            var copy = ScriptableObject.CreateInstance<ExpressionHolder>();
            try
            {
                a.Value = LogicalScalarField.FromString("1"); b.Value = LogicalScalarField.FromString("2");
                // 実際のInspector同様、シリアライズコールバックを通した状態を編集します。
                a.OnBeforeSerialize(); b.OnBeforeSerialize();
                using (var so = new SerializedObject(new UnityEngine.Object[] { a, b }))
                {
                    var property = so.FindProperty("Value"); Assert.That(property.hasMultipleDifferentValues, Is.True);
                    Assert.That(LogicalScalarExpression.TryEvaluate("2^-30", out var value, out _), Is.True);
                    Undo.IncrementCurrentGroup();
                    LogicalScalarFieldDrawer.WriteValue(property.FindPropertyRelative("m_Limbs"), value);
                    Undo.FlushUndoRecordObjects(); so.Update();
                    Assert.That(LogicalScalarFieldDrawer.ReadValue(property.FindPropertyRelative("m_Limbs")), Is.EqualTo(value));
                    EditorJsonUtility.FromJsonOverwrite(EditorJsonUtility.ToJson(a), copy);
                    using (var copied = new SerializedObject(copy)) Assert.That(LogicalScalarFieldDrawer.ReadValue(copied.FindProperty("Value.m_Limbs")), Is.EqualTo(value));
                    Undo.PerformUndo(); so.Update();
                    Assert.That(LogicalScalarFieldDrawer.ReadValue(property.FindPropertyRelative("m_Limbs")), Is.EqualTo(LogicalScalar.One));
                    Undo.PerformRedo(); so.Update();
                    Assert.That(LogicalScalarFieldDrawer.ReadValue(property.FindPropertyRelative("m_Limbs")), Is.EqualTo(value));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(a); UnityEngine.Object.DestroyImmediate(b); UnityEngine.Object.DestroyImmediate(copy); }
        }

        [Test]
        public void DrawerStateKeyIsStableDistinctAndSelectionOrderIndependent()
        {
            var a = ScriptableObject.CreateInstance<ExpressionHolder>();
            var b = ScriptableObject.CreateInstance<ExpressionHolder>();
            try
            {
                a.Value = LogicalScalarField.FromString("1");
                b.Value = LogicalScalarField.FromString("2");
                a.OnBeforeSerialize();
                b.OnBeforeSerialize();
                LogicalScalarFieldDrawer.ClearEditStatesForTests();

                string keyA;
                LogicalExpressionEditState firstState;
                using (var first = new SerializedObject(a))
                {
                    SerializedProperty value = first.FindProperty("Value");
                    keyA = LogicalScalarFieldDrawer.BuildStateKey(value);
                    firstState = LogicalScalarFieldDrawer.State(value);
                    Assert.That(firstState.TryCommit("1/0", out _), Is.False);
                }

                using (var recreated = new SerializedObject(a))
                {
                    SerializedProperty value = recreated.FindProperty("Value");
                    Assert.That(LogicalScalarFieldDrawer.BuildStateKey(value), Is.EqualTo(keyA));
                    Assert.That(LogicalScalarFieldDrawer.State(value), Is.SameAs(firstState));
                    Assert.That(firstState.Text, Is.EqualTo("1/0"));
                }

                using (var other = new SerializedObject(b))
                {
                    Assert.That(
                        LogicalScalarFieldDrawer.BuildStateKey(other.FindProperty("Value")),
                        Is.Not.EqualTo(keyA));
                }

                string forward;
                using (var selection = new SerializedObject(new UnityEngine.Object[] { a, b }))
                {
                    forward = LogicalScalarFieldDrawer.BuildStateKey(selection.FindProperty("Value"));
                }
                using (var reversed = new SerializedObject(new UnityEngine.Object[] { b, a }))
                {
                    Assert.That(
                        LogicalScalarFieldDrawer.BuildStateKey(reversed.FindProperty("Value")),
                        Is.EqualTo(forward));
                }
            }
            finally
            {
                LogicalScalarFieldDrawer.ClearEditStatesForTests();
                UnityEngine.Object.DestroyImmediate(a);
                UnityEngine.Object.DestroyImmediate(b);
            }
        }
    }
    /// <summary>式入力の保存と複数編集を検証する専用データです。</summary>
    internal sealed class ExpressionHolder : ScriptableObject, ISerializationCallbackReceiver
    {
        public LogicalScalarField Value;
        public void OnBeforeSerialize() { Value.OnBeforeSerialize(); }
        public void OnAfterDeserialize() { Value.OnAfterDeserialize(); }
    }
}
