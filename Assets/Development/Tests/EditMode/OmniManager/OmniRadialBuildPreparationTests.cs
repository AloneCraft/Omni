using System;
using NUnit.Framework;
using Omni.Converter;
using Omni.Editor.Build;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Player Buildの前の準備（<see cref="OmniRadialBuildPreparation"/>）の契約です。
    /// 対数が要らないビルドでは何もせず、要るビルドでは生成物が揃わなければ止めます（Fail Closed）。
    /// </summary>
    public sealed class OmniRadialBuildPreparationTests
    {
        private const string MissingSource =
            OmniStandardUrpSources.UrpPrefix + "Shaders/OmniBuildPreparationTestMissing.shader";

        [TearDown]
        public void TearDown()
        {
            // Managerが登録した本来の判定へ戻す。
            OmniRadialBuildPreparation.RegisterRadialModeProbe(() => OmniRenderingModeSettings.AutoApplyActive);
        }

        [Test]
        public void RequiresRadial_IsFalseWithoutRadialSignals()
        {
            OmniRadialBuildPreparation.RegisterRadialModeProbe(() => false);

            // 存在しないSceneは依存が空で、対数を示す根拠が無い。
            Assert.IsFalse(
                OmniRadialBuildPreparation.RequiresRadial(new[] { "Assets/NoSuchScene.unity" }, out string why), why);
        }

        [Test]
        public void RequiresRadial_IsTrueWhenManagerRecordsLogarithmic()
        {
            OmniRadialBuildPreparation.RegisterRadialModeProbe(() => true);

            Assert.IsTrue(
                OmniRadialBuildPreparation.RequiresRadial(new[] { "Assets/NoSuchScene.unity" }, out string why));
            StringAssert.Contains("Manager", why);
        }

        [Test]
        public void TryVerify_FailsClosedWhenAGeneratedShaderIsMissing()
        {
            Assert.IsFalse(OmniRadialBuildPreparation.TryVerify(out string reason, new[] { MissingSource }));
            StringAssert.Contains(RadialMaterialConverter.GetOmniOutputPath(MissingSource), reason);
        }

        [Test]
        public void Prepare_DoesNothingWhenRadialIsNotRequired()
        {
            OmniRadialBuildPreparation.RegisterRadialModeProbe(() => false);

            Assert.DoesNotThrow(() => OmniRadialBuildPreparation.Prepare(new[] { "Assets/NoSuchScene.unity" }));
        }

        [Test]
        public void Prepare_GeneratesTheStandardSetAndThenVerifies()
        {
            OmniRadialBuildPreparation.RegisterRadialModeProbe(() => true);

            Assert.DoesNotThrow(() => OmniRadialBuildPreparation.Prepare(new[] { "Assets/NoSuchScene.unity" }));
            Assert.IsTrue(OmniRadialBuildPreparation.TryVerify(out string reason), reason);
        }

        [Test]
        public void Prepare_RegeneratesAMissingShaderWithTheSameGuid()
        {
            OmniRadialBuildPreparation.RegisterRadialModeProbe(() => true);
            Assert.DoesNotThrow(() => OmniRadialBuildPreparation.Prepare(new[] { "Assets/NoSuchScene.unity" }));
            // 参照されることの少ない1本を消し、ビルドの前の準備が同じGUIDで作り直すことを確かめる。
            string source = OmniStandardUrpSources.UrpPrefix + "Shaders/SpatialMappingWireframe.shader";
            string output = RadialMaterialConverter.GetOmniOutputPath(source);
            string guid = AssetDatabase.AssetPathToGUID(output);
            Assert.IsNotEmpty(guid, output);
            try
            {
                Assert.IsTrue(AssetDatabase.DeleteAsset(output), output);
                Assert.IsFalse(OmniRadialBuildPreparation.TryVerify(out _));

                Assert.DoesNotThrow(() => OmniRadialBuildPreparation.Prepare(new[] { "Assets/NoSuchScene.unity" }));

                Assert.IsTrue(OmniRadialBuildPreparation.TryVerify(out string reason), reason);
                Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(output));
            }
            finally
            {
                OmniRadialBuildPreparation.Prepare(new[] { "Assets/NoSuchScene.unity" });
            }
        }

        [Test]
        public void Guard_StopsABuildThatSkippedThePreparation()
        {
            OmniRadialBuildPreparation.RegisterRadialModeProbe(() => true);
            Assert.DoesNotThrow(() => OmniRadialBuildPreparation.Prepare(new[] { "Assets/NoSuchScene.unity" }));
            string output = RadialMaterialConverter.GetOmniOutputPath(
                OmniStandardUrpSources.UrpPrefix + "Shaders/SpatialMappingWireframe.shader");
            try
            {
                Assert.IsTrue(AssetDatabase.DeleteAsset(output), output);

                var guard = new OmniRadialBuildPreparationGuard();
                BuildFailedException exception =
                    Assert.Throws<BuildFailedException>(() => guard.OnPreprocessBuild(null));
                StringAssert.Contains(output, exception.Message);
                // ビルドの最中には生成しない。
                Assert.IsNull(AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(output));
            }
            finally
            {
                OmniRadialBuildPreparation.Prepare(new[] { "Assets/NoSuchScene.unity" });
            }

            Assert.DoesNotThrow(() => new OmniRadialBuildPreparationGuard().OnPreprocessBuild(null));
        }

        [Test]
        public void BuildPlayerHandler_IsRegisteredByTheEditor()
        {
            bool found = false;
            foreach (FieldInfo field in typeof(BuildPlayerWindow).GetFields(
                         BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (typeof(Delegate).IsAssignableFrom(field.FieldType) && field.GetValue(null) != null &&
                    field.Name.IndexOf("handler", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    found = true;
                }
            }

            Assert.IsTrue(found, "BuildPlayerWindowのビルドハンドラが登録されていない。");
        }
    }
}
