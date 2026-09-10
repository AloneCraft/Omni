using System;
using System.Collections;
using System.Globalization;
using System.Reflection;
using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// float／論理座標のSphere生成器と、旧CreateShpereから具体生成器への移行を確認します。
    /// Assembly-CSharpの生成器は、テストasmdefとの循環参照を避けるため実行時に解決します。
    /// </summary>
    public sealed class CreateSphereTests
    {
        private GameObject m_Root;
        private Material m_Material;
        private GameObject m_SpherePrefab;

        /// <summary>CameraCombinationVerificationの親解除で論理ワールド姿勢を保持します。</summary>
        [Test]
        public void DetachFromParentPreservingWorld_LogicalPoseSurvivesRotatedParent()
        {
            Component generator = CreateGenerator("LogicalCreateSphere", 2, true);
            var parentObject = new GameObject("Rotated logical parent");
            try
            {
                var parent = parentObject.AddComponent<Omni.Logical.Transform>();
                Assert.That(Omni.Logical.Scalar.TryParse("1000000000000.000000001", out var huge), Is.True);
                parent.LocalPosition = new Omni.Logical.Vector3(huge, Omni.Logical.Scalar.Zero, huge);
                Assert.That(Omni.Logical.Quaternion.TryFromFloat4(0f, 1f, 0f, 0f, out var rotation), Is.True);
                parent.LocalRotation = rotation;
                m_Root.transform.SetParent(parentObject.transform, false);
                var logical = m_Root.GetComponent<Omni.Logical.Transform>();
                logical.LocalRotation = Omni.Logical.Quaternion.Identity;
                var sphere = m_Root.transform.GetChild(0).GetComponent<Omni.Logical.Transform>();
                Assert.That(logical.TryGetWorldTrs(out var position, out var worldRotation, out var scale), Is.True);
                Assert.That(sphere.TryGetWorldTrs(out var spherePosition, out _, out _), Is.True);
                MethodInfo detach = FindGeneratorType("CreateSphereBehaviour").GetMethod(
                    "DetachFromParentPreservingWorld", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(detach, Is.Not.Null);
                Assert.That((bool)detach.Invoke(generator, null), Is.True);
                Assert.That(m_Root.transform.parent, Is.Null);
                Assert.That(logical.TryGetWorldTrs(out var afterPosition, out var afterRotation, out var afterScale), Is.True);
                Assert.That(afterPosition, Is.EqualTo(position));
                Assert.That(afterRotation, Is.EqualTo(worldRotation));
                Assert.That(afterScale, Is.EqualTo(scale));
                Assert.That(sphere.TryGetWorldTrs(out var afterSpherePosition, out _, out _), Is.True);
                Assert.That(afterSpherePosition, Is.EqualTo(spherePosition));
            }
            finally
            {
                if (m_Root != null) m_Root.transform.SetParent(null, false);
                UnityEngine.Object.DestroyImmediate(parentObject);
            }
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Root != null)
            {
                UnityEngine.Object.DestroyImmediate(m_Root);
            }

            if (m_Material != null)
            {
                UnityEngine.Object.DestroyImmediate(m_Material);
            }

            if (m_SpherePrefab != null)
            {
                UnityEngine.Object.DestroyImmediate(m_SpherePrefab);
            }
        }

        [Test]
        public void ConcreteGenerators_HaveNonGenericMonoBehaviourBase()
        {
            Type behaviourType = FindGeneratorType("CreateSphereBehaviour");
            Type floatType = FindGeneratorType("FloatCreateSphere");
            Type logicalType = FindGeneratorType("LogicalCreateSphere");

            Assert.That(floatType.BaseType, Is.EqualTo(behaviourType));
            Assert.That(logicalType.BaseType, Is.EqualTo(behaviourType));
            Assert.That(floatType.BaseType.IsGenericType, Is.False);
            Assert.That(logicalType.BaseType.IsGenericType, Is.False);
        }

        /// <summary>
        /// Inspectorの設定入力は生成済みHierarchyへ即時反映せず、明示した生成操作でだけ反映します。
        /// CameraCombinationVerificationで極小値を一文字ずつ編集するときの中間値生成を防ぎます。
        /// </summary>
        [UnityTest]
        public IEnumerator InspectorInputChange_WaitsForGenerateButton()
        {
            Component generator = CreateGenerator("FloatCreateSphere", 3, false);

            // OnEnable直後のEditor更新をまたいでから、Inspector変更だけの副作用を観測します。
            yield return null;
            Assert.That(m_Root.transform.childCount, Is.EqualTo(3));

            var serializedGenerator = new SerializedObject(generator);
            SerializedProperty count = serializedGenerator.FindProperty("Count");
            Assert.That(count, Is.Not.Null);
            count.intValue = 5;
            Assert.That(serializedGenerator.ApplyModifiedProperties(), Is.True);

            yield return null;
            yield return null;
            Assert.That(m_Root.transform.childCount, Is.EqualTo(3),
                "Inspector入力だけでSphere列が再生成されました。");

            InvokeInspectorGenerate(generator);
            Assert.That(m_Root.transform.childCount, Is.EqualTo(5));
        }

        [Test]
        public void InspectorGenerate_UndoRoundTripDoesNotLeaveDanglingComponents()
        {
            Component generator = CreateGenerator("LogicalCreateSphere", 2, true);
            var serializedGenerator = new SerializedObject(generator);
            SerializedProperty count = serializedGenerator.FindProperty("Count");
            Assert.That(count, Is.Not.Null);
            count.intValue = 3;
            Assert.That(serializedGenerator.ApplyModifiedProperties(), Is.True);

            InvokeInspectorGenerateWithUndo(generator);
            Assert.That(m_Root.transform.childCount, Is.EqualTo(3));
            for (int index = 0; index < m_Root.transform.childCount; index++)
            {
                Assert.That(
                    m_Root.transform.GetChild(index).GetComponents<Omni.Logical.Transform>(),
                    Has.Length.EqualTo(1));
            }

            Assert.DoesNotThrow(Undo.PerformUndo);
            Assert.That(m_Root.transform.childCount, Is.EqualTo(2));
            Assert.DoesNotThrow(Undo.PerformRedo);
            Assert.That(m_Root.transform.childCount, Is.EqualTo(3));
        }

        [Test]
        public void ConcreteGenerators_UseGenerateButtonInspector()
        {
            Component generator = CreateGenerator("FloatCreateSphere", 2, false);
            UnityEditor.Editor editor = UnityEditor.Editor.CreateEditor(generator);
            try
            {
                Assert.That(editor, Is.Not.Null);
                Assert.That(editor.GetType().Name, Is.EqualTo("CreateSphereBehaviourEditor"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(editor);
            }
        }

        [Test]
        public void FloatCreateSphere_GeneratesExpectedFloatTransformsWithoutTransform()
        {
            Component generator = CreateGenerator("FloatCreateSphere", 3, false);

            Assert.That(m_Root.transform.childCount, Is.EqualTo(3));
            AssertFloatSphere(m_Root.transform.GetChild(0), 0.001f, 3f);
            AssertFloatSphere(m_Root.transform.GetChild(1), 0.002f, 3.0015f);
            AssertFloatSphere(m_Root.transform.GetChild(2), 0.004f, 3.0045f);
            Assert.That(m_Root.transform.GetChild(0).name, Is.EqualTo("1.0000e-03,3.0000e+00"));
            Assert.That(generator, Is.Not.Null);
        }

        [Test]
        public void CreateSphere_GeneratesFiftyTransforms()
        {
            Component generator = CreateGenerator("LogicalCreateSphere", 50, true);

            Assert.That(m_Root.transform.childCount, Is.EqualTo(50));
            Assert.That(Omni.Logical.Scalar.TryParse("0.0009765625", out Omni.Logical.Scalar diameter), Is.True);
            Assert.That(Omni.Logical.Scalar.TryParse("3", out Omni.Logical.Scalar distance), Is.True);
            Assert.That(Omni.Logical.Scalar.TryParse("1.5", out Omni.Logical.Scalar gapFactor), Is.True);
            Assert.That(Omni.Logical.Scalar.TryParse("2", out Omni.Logical.Scalar growthRatio), Is.True);

            for (int index = 0; index < m_Root.transform.childCount; index++)
            {
                Transform child = m_Root.transform.GetChild(index);
                Omni.Logical.Transform logicalTransform = child.GetComponent<Omni.Logical.Transform>();

                Assert.That(logicalTransform, Is.Not.Null, $"Sphere {index} にLogicalTransformがありません。");
                Assert.That(child.GetComponents<Omni.Logical.Transform>(), Has.Length.EqualTo(1));
                Assert.That(logicalTransform.LocalPosition, Is.EqualTo(new Omni.Logical.Vector3(
                    Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, distance)));
                Assert.That(logicalTransform.LocalRotation, Is.EqualTo(Omni.Logical.Quaternion.Identity));
                Assert.That(logicalTransform.LocalScale, Is.EqualTo(
                    new Omni.Logical.Vector3(diameter, diameter, diameter)));
                Assert.That(child.name, Is.EqualTo(FormatSphereName(diameter, distance)));
                if (index == 0)
                {
                    Assert.That(child.name, Is.EqualTo("9.7656e-04,3.0000e+00"));
                }

                if (index == m_Root.transform.childCount - 1)
                {
                    continue;
                }

                Assert.That(Omni.Logical.Scalar.TryMultiply(diameter, gapFactor, out Omni.Logical.Scalar gap), Is.True);
                Assert.That(Omni.Logical.Scalar.TryAdd(distance, gap, out distance), Is.True);
                Assert.That(Omni.Logical.Scalar.TryMultiply(diameter, growthRatio, out diameter), Is.True);
            }

            Regenerate(generator);
            Assert.That(m_Root.transform.childCount, Is.EqualTo(50));
            for (int index = 0; index < m_Root.transform.childCount; index++)
            {
                Assert.That(m_Root.transform.GetChild(index).GetComponents<Omni.Logical.Transform>(), Has.Length.EqualTo(1));
            }
        }

        [Test]
        public void CreateSphere_NamesUseInvariantScientificNotation()
        {
            Component generator = CreateGenerator("FloatCreateSphere", 1, false);
            CultureInfo previousCulture = CultureInfo.CurrentCulture;
            CultureInfo previousUiCulture = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                CultureInfo.CurrentUICulture = new CultureInfo("de-DE");
                Regenerate(generator);

                Assert.That(m_Root.transform.GetChild(0).name, Is.EqualTo("1.0000e-03,3.0000e+00"));
            }
            finally
            {
                CultureInfo.CurrentCulture = previousCulture;
                CultureInfo.CurrentUICulture = previousUiCulture;
            }
        }

        [Test]
        public void CreateShpere_UsesGenerationForRootAndIsIdempotent()
        {
            Component generator = CreateGenerator("CreateShpere", 4, true);

            Assert.That(m_Root.transform.childCount, Is.EqualTo(4));
            AssertChildren(4);

            Regenerate(generator);
            Assert.That(m_Root.transform.childCount, Is.EqualTo(4));
            AssertChildren(4);
        }

        [Test]
        public void CreateShpere_UsesFloatGenerationForNormalRoot()
        {
            Component generator = CreateGenerator("CreateShpere", 4, false);

            Assert.That(m_Root.transform.childCount, Is.EqualTo(4));
            for (int index = 0; index < m_Root.transform.childCount; index++)
            {
                Assert.That(m_Root.transform.GetChild(index).GetComponent<Omni.Logical.Transform>(), Is.Null);
            }

            Assert.That(generator, Is.Not.Null);
        }

        [Test]
        public void FloatCreateSphere_GapZero_TouchesRegardlessOfGrowthRatio()
        {
            Component generator = CreateGenerator("FloatCreateSphere", 4, false);
            SetNumericLikeField(generator, "GrowthRatio", 3f);
            SetNumericLikeField(generator, "Gap", 0f);
            Regenerate(generator);

            AssertFloatChildrenTouch(m_Root.transform);
        }

        [Test]
        public void FloatCreateSphere_GapOne_AddsFullDiameterSpacing()
        {
            Component generator = CreateGenerator("FloatCreateSphere", 3, false);
            SetNumericLikeField(generator, "Gap", 1f);
            Regenerate(generator);

            AssertFloatSpacing(m_Root.transform, 1f);
        }

        [Test]
        public void FloatCreateSphere_Gap_DoesNotChangeRootRotation()
        {
            Component generator = CreateGenerator("FloatCreateSphere", 2, false);
            Quaternion zeroGapRotation = m_Root.transform.localRotation;

            SetNumericLikeField(generator, "Gap", 1f);
            Regenerate(generator);

            Assert.That(m_Root.transform.localRotation, Is.EqualTo(zeroGapRotation));
        }

        [Test]
        public void CreateSphere_GapZero_TouchesRegardlessOfGrowthRatio()
        {
            Component generator = CreateGenerator("LogicalCreateSphere", 4, true);
            SetNumericLikeField(generator, "GrowthRatio", 3f);
            SetNumericLikeField(generator, "Gap", 0f);
            Regenerate(generator);

            AssertChildrenTouch(m_Root.transform);
        }

        [Test]
        public void CreateSphere_GapOne_AddsFullDiameterSpacing()
        {
            Component generator = CreateGenerator("LogicalCreateSphere", 3, true);
            SetNumericLikeField(generator, "Gap", 1f);
            Regenerate(generator);

            AssertSpacing(m_Root.transform, Parse("1"));
        }

        [Test]
        public void CreateSphere_Gap_DoesNotChangeRootRotation()
        {
            Component generator = CreateGenerator("LogicalCreateSphere", 2, true);
            Quaternion zeroGapRotation = m_Root.transform.localRotation;

            SetNumericLikeField(generator, "Gap", 1f);
            Regenerate(generator);

            Assert.That(m_Root.transform.localRotation, Is.EqualTo(zeroGapRotation));
        }

        [Test]
        public void CreateShpere_PropagatesGapToBothGenerators()
        {
            Component logicalGenerator = CreateGenerator("CreateShpere", 3, true);
            SetNumericLikeField(logicalGenerator, "Gap", 1f);
            Regenerate(logicalGenerator);
            AssertSpacing(m_Root.transform, Parse("1"));

            UnityEngine.Object.DestroyImmediate(m_Root);

            Component floatGenerator = CreateGenerator("CreateShpere", 3, false);
            SetNumericLikeField(floatGenerator, "Gap", 1f);
            Regenerate(floatGenerator);
            AssertFloatSpacing(m_Root.transform, 1f);
        }

        [Test]
        public void FloatCreateSphere_RefusesRootWithoutChangingExistingChildren()
        {
            m_Root = new GameObject("Logical Float Rejection Root");
            m_Root.SetActive(false);
            m_Root.AddComponent<Omni.Logical.Transform>();
            GameObject existingChild = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            existingChild.transform.SetParent(m_Root.transform, false);
            m_Root.SetActive(true);

            m_Root.AddComponent(FindGeneratorType("FloatCreateSphere"));

            Assert.That(m_Root.transform.childCount, Is.EqualTo(1));
            Assert.That(m_Root.transform.GetChild(0).gameObject, Is.SameAs(existingChild));
            Assert.That(existingChild.GetComponent<Omni.Logical.Transform>(), Is.Null);
        }

        [Test]
        public void Migration_Legacy_ReplacesWithCreateSphereAndPreservesSettings()
        {
            Component legacy = CreateGenerator("CreateShpere", 4, true);
            m_Material = CreateTestMaterial();
            SetMaterial(legacy, m_Material);
            Regenerate(legacy);

            Assert.That(InvokeMigration(legacy), Is.True);
            Assert.That(m_Root.GetComponent(FindGeneratorType("CreateShpere")), Is.Null);
            Component concrete = m_Root.GetComponent(FindGeneratorType("LogicalCreateSphere"));
            Assert.That(concrete, Is.Not.Null);
            Assert.That(GetCount(concrete), Is.EqualTo(4));
            Assert.That(GetMaterial(concrete), Is.SameAs(m_Material));
            Assert.That(m_Root.transform.childCount, Is.EqualTo(4));
            AssertChildren(4);
        }

        [Test]
        public void Migration_FloatLegacy_ReplacesWithFloatCreateSphereAndPreservesSettings()
        {
            Component legacy = CreateGenerator("CreateShpere", 3, false);

            Assert.That(InvokeMigration(legacy), Is.True);
            Assert.That(m_Root.GetComponent(FindGeneratorType("CreateShpere")), Is.Null);
            Component concrete = m_Root.GetComponent(FindGeneratorType("FloatCreateSphere"));
            Assert.That(concrete, Is.Not.Null);
            Assert.That(GetCount(concrete), Is.EqualTo(3));
            Assert.That(m_Root.transform.childCount, Is.EqualTo(3));
            AssertFloatSphere(m_Root.transform.GetChild(0), 0.001f, 3f);
        }

        private Component CreateGenerator(string typeName, int count, bool addTransform)
        {
            m_Root = new GameObject(typeName + " Root");
            m_Root.SetActive(false);
            if (addTransform)
            {
                m_Root.AddComponent<Omni.Logical.Transform>();
            }

            Component generator = m_Root.AddComponent(FindGeneratorType(typeName));
            SetCount(generator, count);
            SetPrefab(generator, EnsureSpherePrefab());
            m_Root.SetActive(true);
            InvokeExplicitGenerate(generator);
            return generator;
        }

        /// <summary>
        /// 生成テンプレートとして使う球を用意します。
        /// </summary>
        /// <remarks>
        /// 生成器の <c>Prefab</c> は <c>Object.Instantiate</c> の元になるだけなので、
        /// アセット化されたPrefabである必要はありません。プロジェクトへ書き込まずに済むよう、
        /// テスト内で作った GameObject をそのままテンプレートとして渡します。
        /// ここではTransformとLogicalTransformの検証だけを行うため、ラベルは付けません。
        /// </remarks>
        private GameObject EnsureSpherePrefab()
        {
            if (m_SpherePrefab == null)
            {
                // 実際のPrefabインスタンスと同じくactiveのままにします。非activeにすると
                // 複製された球も非activeになり、本番と異なる状態を検証してしまいます。
                m_SpherePrefab = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                m_SpherePrefab.name = "Sphere";
            }

            return m_SpherePrefab;
        }

        private void AssertChildren(int expectedCount)
        {
            for (int index = 0; index < expectedCount; index++)
            {
                Assert.That(m_Root.transform.GetChild(index).GetComponents<Omni.Logical.Transform>(), Has.Length.EqualTo(1));
            }
        }

        private static void AssertFloatSphere(Transform child, float diameter, float distance)
        {
            Assert.That(child.GetComponent<Omni.Logical.Transform>(), Is.Null);
            Assert.That(child.localPosition, Is.EqualTo(new Vector3(0f, 0f, distance)));
            Assert.That(child.localRotation, Is.EqualTo(Quaternion.identity));
            Assert.That(child.localScale, Is.EqualTo(Vector3.one * diameter));
            Assert.That(child.name, Is.EqualTo(FormatSphereName(diameter, distance)));
        }

        private static string FormatSphereName(float diameter, float distance)
        {
            return diameter.ToString("0.0000e+00", CultureInfo.InvariantCulture) + "," +
                distance.ToString("0.0000e+00", CultureInfo.InvariantCulture);
        }

        private static string FormatSphereName(Omni.Logical.Scalar diameter, Omni.Logical.Scalar distance)
        {
            Assert.That(diameter.TryToFloat(out float diameterFloat), Is.True);
            Assert.That(distance.TryToFloat(out float distanceFloat), Is.True);
            return FormatSphereName(diameterFloat, distanceFloat);
        }

        /// <summary>隣接する各球が、Gap=0のときの接触条件(中心間距離=半径の和)を満たすことを検証します。</summary>
        private static void AssertFloatChildrenTouch(Transform root)
        {
            AssertFloatSpacing(root, 0f);
        }

        /// <summary>隣接する各球の中心間距離が、接触に必要な距離+指定したGap分になることを検証します。</summary>
        private static void AssertFloatSpacing(Transform root, float gap)
        {
            for (int index = 0; index < root.childCount - 1; index++)
            {
                Transform current = root.GetChild(index);
                Transform next = root.GetChild(index + 1);
                float diameter = current.localScale.x;
                float growthRatio = diameter > 0f ? next.localScale.x / diameter : 0f;
                float expectedDistance = diameter * ((1f + growthRatio) / 2f + gap);
                float actualDistance = next.localPosition.z - current.localPosition.z;
                Assert.That(actualDistance, Is.EqualTo(expectedDistance).Within(0.0001f),
                    $"{index}番目と{index + 1}番目の球の間隔が想定と異なります。");
            }
        }

        private static void AssertChildrenTouch(Transform root)
        {
            AssertSpacing(root, Omni.Logical.Scalar.Zero);
        }

        private static void AssertSpacing(Transform root, in Omni.Logical.Scalar gap)
        {
            Omni.Logical.Scalar half = Parse("0.5");
            for (int index = 0; index < root.childCount - 1; index++)
            {
                Omni.Logical.Transform current = root.GetChild(index).GetComponent<Omni.Logical.Transform>();
                Omni.Logical.Transform next = root.GetChild(index + 1).GetComponent<Omni.Logical.Transform>();
                Omni.Logical.Scalar diameter = current.LocalScale.X;
                Omni.Logical.Scalar nextDiameter = next.LocalScale.X;
                Assert.That(Omni.Logical.Scalar.TryDivide(nextDiameter, diameter, out Omni.Logical.Scalar growthRatio), Is.True);
                Assert.That(Omni.Logical.Scalar.TryAdd(Omni.Logical.Scalar.One, growthRatio, out Omni.Logical.Scalar onePlusGrowth), Is.True);
                Assert.That(Omni.Logical.Scalar.TryMultiply(onePlusGrowth, half, out Omni.Logical.Scalar contactFactor), Is.True);
                Assert.That(Omni.Logical.Scalar.TryAdd(contactFactor, gap, out Omni.Logical.Scalar distanceFactor), Is.True);
                Assert.That(Omni.Logical.Scalar.TryMultiply(diameter, distanceFactor, out Omni.Logical.Scalar expectedDistance), Is.True);
                Assert.That(Omni.Logical.Scalar.TrySubtract(
                    next.LocalPosition.Z, current.LocalPosition.Z, out Omni.Logical.Scalar actualDistance), Is.True);
                Assert.That(actualDistance, Is.EqualTo(expectedDistance),
                    $"{index}番目と{index + 1}番目の球の間隔が想定と異なります。");
            }
        }

        private static Omni.Logical.Scalar Parse(string text)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar value), Is.True,
                $"LogicalScalarとして解析できません: {text}");
            return value;
        }

        private static Type FindGeneratorType(string typeName)
        {
            return OmniTestContractResolver.ResolveCreateSphereType(typeName);
        }

        private static bool InvokeMigration(Component legacy)
        {
            Type migrationType = Type.GetType(
                "CameraCombinationVerificationCreateSphereMigration, Assembly-CSharp-Editor") ??
                throw new TypeLoadException("CameraCombinationVerificationCreateSphereMigrationが見つかりません。");
            MethodInfo migration = migrationType.GetMethod(
                "MigrateLegacy", BindingFlags.Public | BindingFlags.Static) ??
                throw new MissingMethodException(migrationType.FullName, "MigrateLegacy");
            return (bool)migration.Invoke(null, new object[] { legacy });
        }

        private static void InvokeInspectorGenerate(Component generator)
        {
            Type editorType = Type.GetType(
                "CreateSphereBehaviourEditor, Assembly-CSharp-Editor") ??
                throw new TypeLoadException("CreateSphereBehaviourEditorが見つかりません。");
            MethodInfo generate = editorType.GetMethod(
                "GenerateTargetsWithoutUndoForTesting", BindingFlags.NonPublic | BindingFlags.Static) ??
                throw new MissingMethodException(editorType.FullName, "GenerateTargetsWithoutUndoForTesting");
            generate.Invoke(null, new object[] { new UnityEngine.Object[] { generator } });
        }

        private static void InvokeInspectorGenerateWithUndo(Component generator)
        {
            Type editorType = Type.GetType(
                "CreateSphereBehaviourEditor, Assembly-CSharp-Editor") ??
                throw new TypeLoadException("CreateSphereBehaviourEditorが見つかりません。");
            MethodInfo generate = editorType.GetMethod(
                "GenerateTargets",
                BindingFlags.NonPublic | BindingFlags.Static,
                binder: null,
                types: new[] { typeof(UnityEngine.Object[]) },
                modifiers: null) ??
                throw new MissingMethodException(editorType.FullName, "GenerateTargets");
            generate.Invoke(null, new object[] { new UnityEngine.Object[] { generator } });
        }

        /// <summary>
        /// テストの初期配置は製品の明示生成APIを直接使います。InspectorのUndo登録まで
        /// 各テストのセットアップへ混ぜると、Unity Test Frameworkが終了時に行う
        /// RevertAllDownToGroupと破棄済み一時Hierarchyが競合します。
        /// </summary>
        private static void InvokeExplicitGenerate(Component generator)
        {
            MethodInfo generate = FindGeneratorType("CreateSphereBehaviour").GetMethod(
                "TryRegenerateNow", BindingFlags.Public | BindingFlags.Instance) ??
                throw new MissingMethodException("CreateSphereBehaviour", "TryRegenerateNow");
            object[] arguments = { null };
            Assert.That((bool)generate.Invoke(generator, arguments), Is.True, arguments[0] as string);
        }

        private static Material CreateTestMaterial()
        {
            Shader shader = Shader.Find("Sprites/Default");
            Assert.That(shader, Is.Not.Null);
            return new Material(shader);
        }

        private static void Regenerate(Component generator)
        {
            if (FindGeneratorType("CreateSphereBehaviour").IsInstanceOfType(generator))
            {
                InvokeExplicitGenerate(generator);
                return;
            }

            Behaviour behaviour = generator as Behaviour;
            Assert.That(behaviour, Is.Not.Null);
            behaviour.enabled = false;
            behaviour.enabled = true;
        }

        private static int GetCount(Component generator)
        {
            return (int)FindField(generator, "Count").GetValue(generator);
        }

        private static Material GetMaterial(Component generator)
        {
            return FindField(generator, "Material").GetValue(generator) as Material;
        }

        private static void SetCount(Component generator, int count)
        {
            FindField(generator, "Count").SetValue(generator, count);
        }

        private static void SetPrefab(Component generator, GameObject prefab)
        {
            FindField(generator, "Prefab").SetValue(generator, prefab);
        }

        /// <summary>
        /// FloatCreateSphere(float型)とLogicalCreateSphere(LogicalScalarField型)の両方で、
        /// GrowthRatio・Gapのように型が異なる数値系フィールドへ同じ数値を設定します。
        /// </summary>
        private static void SetNumericLikeField(Component generator, string fieldName, float value)
        {
            FieldInfo field = FindField(generator, fieldName);
            if (field.FieldType == typeof(float))
            {
                field.SetValue(generator, value);
                return;
            }

            if (field.FieldType == typeof(Omni.Logical.ScalarField))
            {
                field.SetValue(generator, Omni.Logical.ScalarField.FromString(
                    value.ToString("0.0###############", System.Globalization.CultureInfo.InvariantCulture)));
                return;
            }

            throw new NotSupportedException($"{fieldName} の型 {field.FieldType} には対応していません。");
        }

        private static void SetMaterial(Component generator, Material material)
        {
            FindField(generator, "Material").SetValue(generator, material);
        }

        private static FieldInfo FindField(Component generator, string fieldName)
        {
            Type type = generator.GetType();
            while (type != null)
            {
                FieldInfo field = type.GetField(
                    fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null)
                {
                    return field;
                }

                type = type.BaseType;
            }

            throw new MissingFieldException(generator.GetType().FullName, fieldName);
        }
    }
}
