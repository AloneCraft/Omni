using System;
using System.Reflection;
using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEngine;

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

        [Test]
        public void FloatCreateSphere_GeneratesExpectedFloatTransformsWithoutLogicalTransform()
        {
            Component generator = CreateGenerator("FloatCreateSphere", 3, false);

            Assert.That(m_Root.transform.childCount, Is.EqualTo(3));
            AssertFloatSphere(m_Root.transform.GetChild(0), 0.001f, 3f);
            AssertFloatSphere(m_Root.transform.GetChild(1), 0.002f, 3.0015f);
            AssertFloatSphere(m_Root.transform.GetChild(2), 0.004f, 3.0045f);
            Assert.That(generator, Is.Not.Null);
        }

        [Test]
        public void LogicalCreateSphere_GeneratesFiftyExactLogicalTransforms()
        {
            Component generator = CreateGenerator("LogicalCreateSphere", 50, true);

            Assert.That(m_Root.transform.childCount, Is.EqualTo(50));
            Assert.That(LogicalScalar.TryParseExact("0.0009765625", out LogicalScalar diameter), Is.True);
            Assert.That(LogicalScalar.TryParseExact("3", out LogicalScalar distance), Is.True);
            Assert.That(LogicalScalar.TryParseExact("1.5", out LogicalScalar gapFactor), Is.True);
            Assert.That(LogicalScalar.TryParseExact("2", out LogicalScalar growthRatio), Is.True);

            for (int index = 0; index < m_Root.transform.childCount; index++)
            {
                Transform child = m_Root.transform.GetChild(index);
                LogicalTransform logicalTransform = child.GetComponent<LogicalTransform>();

                Assert.That(logicalTransform, Is.Not.Null, $"Sphere {index} にLogicalTransformがありません。");
                Assert.That(child.GetComponents<LogicalTransform>(), Has.Length.EqualTo(1));
                Assert.That(logicalTransform.ExactLocalPosition, Is.EqualTo(new LogicalVector3(
                    LogicalScalar.Zero, LogicalScalar.Zero, distance)));
                Assert.That(logicalTransform.ExactLocalRotation, Is.EqualTo(LogicalQuaternion.Identity));
                Assert.That(logicalTransform.ExactLocalScale, Is.EqualTo(
                    new LogicalVector3(diameter, diameter, diameter)));
                Assert.That(child.name, Is.EqualTo($"直径{diameter.ToExactString()}m,距離{distance.ToExactString()}m"));

                if (index == m_Root.transform.childCount - 1)
                {
                    continue;
                }

                Assert.That(LogicalScalar.TryMultiply(diameter, gapFactor, out LogicalScalar gap), Is.True);
                Assert.That(LogicalScalar.TryAdd(distance, gap, out distance), Is.True);
                Assert.That(LogicalScalar.TryMultiply(diameter, growthRatio, out diameter), Is.True);
            }

            Regenerate(generator);
            Assert.That(m_Root.transform.childCount, Is.EqualTo(50));
            for (int index = 0; index < m_Root.transform.childCount; index++)
            {
                Assert.That(m_Root.transform.GetChild(index).GetComponents<LogicalTransform>(), Has.Length.EqualTo(1));
            }
        }

        [Test]
        public void CreateShpere_UsesLogicalGenerationForLogicalRootAndIsIdempotent()
        {
            Component generator = CreateGenerator("CreateShpere", 4, true);

            Assert.That(m_Root.transform.childCount, Is.EqualTo(4));
            AssertLogicalChildren(4);

            Regenerate(generator);
            Assert.That(m_Root.transform.childCount, Is.EqualTo(4));
            AssertLogicalChildren(4);
        }

        [Test]
        public void CreateShpere_UsesFloatGenerationForNormalRoot()
        {
            Component generator = CreateGenerator("CreateShpere", 4, false);

            Assert.That(m_Root.transform.childCount, Is.EqualTo(4));
            for (int index = 0; index < m_Root.transform.childCount; index++)
            {
                Assert.That(m_Root.transform.GetChild(index).GetComponent<LogicalTransform>(), Is.Null);
            }

            Assert.That(generator, Is.Not.Null);
        }

        [Test]
        public void FloatCreateSphere_RefusesLogicalRootWithoutChangingExistingChildren()
        {
            m_Root = new GameObject("Logical Float Rejection Root");
            m_Root.SetActive(false);
            m_Root.AddComponent<LogicalTransform>();
            GameObject existingChild = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            existingChild.transform.SetParent(m_Root.transform, false);
            m_Root.SetActive(true);

            m_Root.AddComponent(FindGeneratorType("FloatCreateSphere"));

            Assert.That(m_Root.transform.childCount, Is.EqualTo(1));
            Assert.That(m_Root.transform.GetChild(0).gameObject, Is.SameAs(existingChild));
            Assert.That(existingChild.GetComponent<LogicalTransform>(), Is.Null);
        }

        [Test]
        public void Migration_LogicalLegacy_ReplacesWithLogicalCreateSphereAndPreservesSettings()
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
            AssertLogicalChildren(4);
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

        private Component CreateGenerator(string typeName, int count, bool addLogicalTransform)
        {
            m_Root = new GameObject(typeName + " Root");
            m_Root.SetActive(false);
            if (addLogicalTransform)
            {
                m_Root.AddComponent<LogicalTransform>();
            }

            Component generator = m_Root.AddComponent(FindGeneratorType(typeName));
            SetCount(generator, count);
            SetPrefab(generator, EnsureSpherePrefab());
            m_Root.SetActive(true);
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

        private void AssertLogicalChildren(int expectedCount)
        {
            for (int index = 0; index < expectedCount; index++)
            {
                Assert.That(m_Root.transform.GetChild(index).GetComponents<LogicalTransform>(), Has.Length.EqualTo(1));
            }
        }

        private static void AssertFloatSphere(Transform child, float diameter, float distance)
        {
            Assert.That(child.GetComponent<LogicalTransform>(), Is.Null);
            Assert.That(child.localPosition, Is.EqualTo(new Vector3(0f, 0f, distance)));
            Assert.That(child.localRotation, Is.EqualTo(Quaternion.identity));
            Assert.That(child.localScale, Is.EqualTo(Vector3.one * diameter));
        }

        private static Type FindGeneratorType(string typeName)
        {
            return Type.GetType(typeName + ", Assembly-CSharp") ??
                throw new TypeLoadException($"Assembly-CSharpに{typeName}が見つかりません。");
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

        private static Material CreateTestMaterial()
        {
            Shader shader = Shader.Find("Sprites/Default");
            Assert.That(shader, Is.Not.Null);
            return new Material(shader);
        }

        private static void Regenerate(Component generator)
        {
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
