using Omni.Editor.Manager.Tests;
using System;
using System.Globalization;
using NUnit.Framework;
using Omni.Core;
using UnityEditor;
using UnityEngine;

namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "LogicalScalarExpressionTests")]
    /// <summary>式の優先順位、失敗時の編集保持、既存SerializedPropertyのUndoを検証します。</summary>
    public sealed class ScalarExpressionTests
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
            Assert.That(Omni.Logical.ScalarExpression.TryEvaluate(text, out var result, out var error), Is.True, error);
            Assert.That(result, Is.EqualTo((Omni.Logical.Scalar)Omni.Logical.ScalarField.FromString(expected)));
        }
        [TestCase("")][TestCase(".")][TestCase("1e")][TestCase("1/0")][TestCase("0^0")]
        [TestCase("sqrt(-1)")][TestCase("2^.5")][TestCase("2^1000001")][TestCase("unknown")]
        [TestCase("sin(1)")][TestCase("1+(")][TestCase("1)")][TestCase("min(1)")]
        [TestCase("clamp(1,3,2)")][TestCase("NaN")][TestCase("Infinity")][TestCase("1e1000")]
        [TestCase("2(3)")][TestCase("min(1,2,3)")][TestCase("1;2")]
        public void RejectsInvalidInput(string text)
        {
            Assert.That(Omni.Logical.ScalarExpression.TryEvaluate(text, out var value, out var error), Is.False);
            Assert.That(value, Is.EqualTo(Omni.Logical.Scalar.Zero)); Assert.That(error, Is.Not.Empty);
        }
        [Test]
        public void LimitsCultureAndConstants()
        {
            foreach (var text in new[] { new string('1', 4097), new string('-', 65) + "1",
                new string('(', 65) + "1" + new string(')', 65), string.Join("+", new string('1', 257).ToCharArray()) })
                Assert.That(Omni.Logical.ScalarExpression.TryEvaluate(text, out _, out _), Is.False);
            var culture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
                Assert.That(Omni.Logical.ScalarExpression.TryEvaluate("1.5/2", out var r, out _), Is.True);
                Assert.That(r, Is.EqualTo((Omni.Logical.Scalar)Omni.Logical.ScalarField.FromString(".75")));
                Assert.That(Omni.Logical.ScalarExpression.TryEvaluate("1,5", out _, out _), Is.False);
            }
            finally { CultureInfo.CurrentCulture = culture; }
            foreach (var text in new[] { "Pi/180", "TAU/2", "e", "phi", "sqrt2" })
                Assert.That(Omni.Logical.ScalarExpression.TryEvaluate(text, out _, out var error), Is.True, error);
            Assert.That(Omni.Logical.ScalarExpression.TryEvaluate(Omni.Logical.Scalar.MinValue.ToString(), out var min, out _), Is.True);
            Assert.That(min, Is.EqualTo(Omni.Logical.Scalar.MinValue));
        }
        [Test]
        public void InvalidTextAndCancelPreserveValue()
        {
            var state = new Omni.Logical.ExpressionEditState(Omni.Logical.Scalar.One);
            Assert.That(state.TryCommit("1/0", out _), Is.False);
            Assert.That(state.Text, Is.EqualTo("1/0")); Assert.That(state.Value, Is.EqualTo(Omni.Logical.Scalar.One));
            state.Cancel(); Assert.That(state.Error, Is.Null); Assert.That(state.Text, Is.EqualTo("1"));
            Assert.That(state.TryCommit("1/1024", out var r), Is.True);
            Assert.That(state.Text, Is.EqualTo(r.ToString()));
            state.Synchronize(Omni.Logical.Scalar.One); Assert.That(state.Text, Is.EqualTo("1"));
        }
        [Test]
        public void SerializedMultiEditUndoAndRoundTrip()
        {
            var a = ScriptableObject.CreateInstance<Omni.Logical.ExpressionHolder>();
            var b = ScriptableObject.CreateInstance<Omni.Logical.ExpressionHolder>();
            var copy = ScriptableObject.CreateInstance<Omni.Logical.ExpressionHolder>();
            try
            {
                a.Value = Omni.Logical.ScalarField.FromString("1"); b.Value = Omni.Logical.ScalarField.FromString("2");
                // 実際のInspector同様、シリアライズコールバックを通した状態を編集します。
                a.OnBeforeSerialize(); b.OnBeforeSerialize();
                using (var so = new SerializedObject(new UnityEngine.Object[] { a, b }))
                {
                    var property = so.FindProperty("Value"); Assert.That(property.hasMultipleDifferentValues, Is.True);
                    Assert.That(Omni.Logical.ScalarExpression.TryEvaluate("2^-30", out var value, out _), Is.True);
                    Undo.IncrementCurrentGroup();
                    Omni.Logical.ScalarFieldDrawer.WriteValue(property.FindPropertyRelative("m_Limbs"), value);
                    Undo.FlushUndoRecordObjects(); so.Update();
                    Assert.That(Omni.Logical.ScalarFieldDrawer.ReadValue(property.FindPropertyRelative("m_Limbs")), Is.EqualTo(value));
                    EditorJsonUtility.FromJsonOverwrite(EditorJsonUtility.ToJson(a), copy);
                    using (var copied = new SerializedObject(copy)) Assert.That(Omni.Logical.ScalarFieldDrawer.ReadValue(copied.FindProperty("Value.m_Limbs")), Is.EqualTo(value));
                    Undo.PerformUndo(); so.Update();
                    Assert.That(Omni.Logical.ScalarFieldDrawer.ReadValue(property.FindPropertyRelative("m_Limbs")), Is.EqualTo(Omni.Logical.Scalar.One));
                    Undo.PerformRedo(); so.Update();
                    Assert.That(Omni.Logical.ScalarFieldDrawer.ReadValue(property.FindPropertyRelative("m_Limbs")), Is.EqualTo(value));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(a); UnityEngine.Object.DestroyImmediate(b); UnityEngine.Object.DestroyImmediate(copy); }
        }

        [Test]
        public void DrawerStateKeyIsStableDistinctAndSelectionOrderIndependent()
        {
            var a = ScriptableObject.CreateInstance<Omni.Logical.ExpressionHolder>();
            var b = ScriptableObject.CreateInstance<Omni.Logical.ExpressionHolder>();
            try
            {
                a.Value = Omni.Logical.ScalarField.FromString("1");
                b.Value = Omni.Logical.ScalarField.FromString("2");
                a.OnBeforeSerialize();
                b.OnBeforeSerialize();
                Omni.Logical.ScalarFieldDrawer.ClearEditStatesForTests();

                string keyA;
                Omni.Logical.ExpressionEditState firstState;
                using (var first = new SerializedObject(a))
                {
                    SerializedProperty value = first.FindProperty("Value");
                    keyA = Omni.Logical.ScalarFieldDrawer.BuildStateKey(value);
                    firstState = Omni.Logical.ScalarFieldDrawer.State(value);
                    Assert.That(firstState.TryCommit("1/0", out _), Is.False);
                }

                using (var recreated = new SerializedObject(a))
                {
                    SerializedProperty value = recreated.FindProperty("Value");
                    Assert.That(Omni.Logical.ScalarFieldDrawer.BuildStateKey(value), Is.EqualTo(keyA));
                    Assert.That(Omni.Logical.ScalarFieldDrawer.State(value), Is.SameAs(firstState));
                    Assert.That(firstState.Text, Is.EqualTo("1/0"));
                }

                using (var other = new SerializedObject(b))
                {
                    Assert.That(
                        Omni.Logical.ScalarFieldDrawer.BuildStateKey(other.FindProperty("Value")),
                        Is.Not.EqualTo(keyA));
                }

                string forward;
                using (var selection = new SerializedObject(new UnityEngine.Object[] { a, b }))
                {
                    forward = Omni.Logical.ScalarFieldDrawer.BuildStateKey(selection.FindProperty("Value"));
                }
                using (var reversed = new SerializedObject(new UnityEngine.Object[] { b, a }))
                {
                    Assert.That(
                        Omni.Logical.ScalarFieldDrawer.BuildStateKey(reversed.FindProperty("Value")),
                        Is.EqualTo(forward));
                }
            }
            finally
            {
                Omni.Logical.ScalarFieldDrawer.ClearEditStatesForTests();
                UnityEngine.Object.DestroyImmediate(a);
                UnityEngine.Object.DestroyImmediate(b);
            }
        }
    }
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Manager.Tests", sourceAssembly: null, sourceClassName: "ExpressionHolder")]
    /// <summary>式入力の保存と複数編集を検証する専用データです。</summary>
    internal sealed class ExpressionHolder : ScriptableObject, ISerializationCallbackReceiver
    {
        public Omni.Logical.ScalarField Value;
        public void OnBeforeSerialize() { Value.OnBeforeSerialize(); }
        public void OnAfterDeserialize() { Value.OnAfterDeserialize(); }
    }
}
