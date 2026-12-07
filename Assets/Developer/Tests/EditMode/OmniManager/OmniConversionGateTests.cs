using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.Converter;
using Omni.Converter.Guarantees;
using Omni.Editor.Build;
using Omni.Editor.Manager.Radial;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 生成器を包む門（<see cref="OmniConversionGuarantee.RunGuarded"/>）と、生成の失敗を無視しない呼び出し側の契約を確かめます。
    /// 判定の置き場と SessionState の鍵はテスト専用へ差し替え、共有 Editor の判定を書き換えません。
    /// </summary>
    [TestFixture]
    public sealed class OmniConversionGateTests
    {
        private const string TempFolderName = "__OmniConversionGateTests";
        private const string TempFolder = "Assets/" + TempFolderName;
        private const string TempShaderPath = TempFolder + "/GateUser.shader";
        private const string SidecarFolder = "Temp/OmniConversionGateTests";

        private readonly List<IDisposable> m_Scopes = new List<IDisposable>();
        private FakeEnvironment m_Environment;
        private bool m_SsaoWasConnected;

        [SetUp]
        public void SetUp()
        {
            m_SsaoWasConnected = OmniSsaoResourceAdapter.IsConnectedToGenerated();
            m_Environment = new FakeEnvironment();
            m_Scopes.Add(OmniConversionGuarantee.OverrideEnvironmentForTests(m_Environment));
            RadialMaterialPreparationService.ResetRefreshedSourcesForTests();
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = m_Scopes.Count - 1; i >= 0; i--) m_Scopes[i].Dispose();
            m_Scopes.Clear();

            // 差し替えた生成器を戻し、作り直しの記録も消します（次の切替で本物の変換器が作り直すように）。
            RadialMaterialPreparationService.RegisterShaderGenerator(OmniShaderGenerator.Generate);
            RadialMaterialPreparationService.ResetRefreshedSourcesForTests();
            OmniSsaoResourceAdapter.RegisterGenerator(OmniShaderGenerator.GenerateSsao);
            OmniSsaoResourceAdapter.ResetRegenerationForTests();
            // SSAOの試験は共有resourceの接続を変えるので、試験の前の状態へ戻します（共有Editorの対数表示のSSAOを外したままにしない）。
            bool connected = OmniSsaoResourceAdapter.IsConnectedToGenerated();
            if (m_SsaoWasConnected && !connected) OmniSsaoResourceAdapter.TryInstall(out _);
            else if (!m_SsaoWasConnected && connected) OmniSsaoResourceAdapter.TryRestore(out _);

            string generatedFolder = Path.GetDirectoryName(RadialMaterialConverter.GetOmniOutputPath(TempShaderPath))
                ?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(generatedFolder) && AssetDatabase.IsValidFolder(generatedFolder))
                AssetDatabase.DeleteAsset(generatedFolder);
            if (AssetDatabase.IsValidFolder(TempFolder)) AssetDatabase.DeleteAsset(TempFolder);
            if (Directory.Exists(SidecarFolder)) Directory.Delete(SidecarFolder, true);
        }

        [Test]
        public void Unclassified_PassThroughNoVerdict()
        {
            m_Scopes.Add(OmniConversionRuleRegistry.OverrideForTests(OmniConversionRuleRegistry.All, _ => null));
            int calls = 0;

            string output = OmniConversionGuarantee.RunGuarded("Assets/Tests/User.shader", path =>
            {
                calls++;
                return "Assets/Radial/User/Tests/User.shader";
            });

            Assert.That(output, Is.EqualTo("Assets/Radial/User/Tests/User.shader"));
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(OmniConversionGuarantee.TryGetVerdict("Assets/Tests/User.shader", out _), Is.False);
            Assert.That(OmniConversionGuarantee.Snapshot, Is.Empty, "自作 Shader には保証の段がありません。");
            Assert.That(m_Environment.FingerprintCalls, Is.Zero);
        }

        [Test]
        public void RetiredRule_ConverterNotInvoked()
        {
            var retired = new OmniConversionRule("Tmp.TestRetired", OmniConversionFamily.Tmp, "com.unity.ugui", "2.5.0", "2.6.0",
                true, "graph-injector/1", OmniTemplateSets.ShaderGraph17_6, new[] { "anchor" }, null);
            const string path = "Assets/TextMesh Pro/Shaders/TMP_SDF-URP Lit.shadergraph";
            m_Scopes.Add(OmniConversionRuleRegistry.OverrideForTests(new[] { retired },
                source => new OmniConversionItem(source, "TMP_SDF-URP Lit", OmniConversionFamily.Tmp, null, retired.Id)));
            m_Environment.Table = OmniConversionTestData.Table(null, extraRules: new[] { retired });
            int calls = 0;

            string output = OmniConversionGuarantee.RunGuarded(path, _ =>
            {
                calls++;
                return "Assets/Radial/User/TextMesh Pro/Shaders/TMP_SDF-URP Lit.shadergraph";
            });

            Assert.That(output, Is.Null);
            Assert.That(calls, Is.Zero, "引退した規約しか合わない元は、変換器を呼びません。");
            Assert.That(OmniConversionGuarantee.TryGetVerdict(path, out OmniConversionVerdict verdict), Is.True);
            Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.Unconvertible));
            Assert.That(verdict.reasons, Does.Contain(OmniVerdictReason.RetiredRuleOnly));
            Assert.That(m_Environment.FingerprintCalls, Is.Zero);
        }

        [Test]
        public void ConverterNull_RecordsUnconvertible()
        {
            string lit = OmniStandardUrpSources.GetSourcePath("Shaders/Lit.shader");
            int calls = 0;

            string output = OmniConversionGuarantee.RunGuarded(lit, _ =>
            {
                calls++;
                return null;
            });

            Assert.That(output, Is.Null);
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(OmniConversionGuarantee.TryGetVerdict(lit, out OmniConversionVerdict verdict), Is.True);
            Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.Unconvertible));
            Assert.That(verdict.reasons, Is.EquivalentTo(new[] { OmniVerdictReason.ConversionFailed }));
            Assert.That(m_Environment.FingerprintCalls, Is.Zero, "失敗した変換の出力の指紋は取りません。");
        }

        [Test]
        public void TerrainUnit_RecordsAllFour()
        {
            IReadOnlyList<string> closure = OmniStandardUrpSources.TerrainClosure;
            int calls = 0;
            int changed = 0;
            Action onChanged = () => changed++;
            OmniConversionGuarantee.Changed += onChanged;
            try
            {
                string output = OmniConversionGuarantee.RunGuarded(closure[0], _ =>
                {
                    calls++;
                    return "Assets/Radial/User/Terrain.shader";
                });
                Assert.That(output, Is.EqualTo("Assets/Radial/User/Terrain.shader"));
            }
            finally
            {
                OmniConversionGuarantee.Changed -= onChanged;
            }

            Assert.That(calls, Is.EqualTo(1), "閉包は1回の変換で4本を作ります。");
            Assert.That(m_Environment.SourceCalls, Is.EqualTo(1));
            Assert.That(changed, Is.EqualTo(1));
            string source = null;
            foreach (string member in closure)
            {
                Assert.That(OmniConversionGuarantee.TryGetVerdict(member, out OmniConversionVerdict verdict), Is.True, member);
                Assert.That(verdict.kind, Is.EqualTo(OmniConversionVerdictKind.ValidatedOnly), member);
                Assert.That(verdict.reasons, Is.EquivalentTo(new[] { OmniVerdictReason.SourceNotVerified }), member);
                Assert.That(verdict.sourceFingerprint, Is.Not.Null.And.EqualTo(source ?? verdict.sourceFingerprint), member);
                source = verdict.sourceFingerprint;
            }
            Assert.That(OmniConversionGuarantee.Snapshot, Has.Count.EqualTo(closure.Count));
        }

        [Test]
        public void PreparationService_GenerationFailure_DoesNotUseStaleOutput()
        {
            Shader source = CreateTempShader();
            string stalePath = RadialMaterialConverter.GetOmniOutputPath(TempShaderPath);
            WriteShader(stalePath, "Hidden/OmniTests/GateUserStale");
            Assert.That(AssetDatabase.LoadAssetAtPath<Shader>(stalePath), Is.Not.Null, "古い生成物の用意に失敗しました。");
            m_Scopes.Add(OmniConversionRuleRegistry.OverrideForTests(OmniConversionRuleRegistry.All,
                path => string.Equals(path, TempShaderPath, StringComparison.Ordinal)
                    ? new OmniConversionItem(path, path, OmniConversionFamily.UrpShaderLab, null, null)
                    : null));
            int calls = 0;
            RadialMaterialPreparationService.RegisterShaderGenerator(_ =>
            {
                calls++;
                return null;
            });

            {
                //作り直しに失敗したら、古い生成物では描かずに止める
                bool resolved = RadialMaterialPreparationService.TryResolveRadialShader(
                    source, true, out Shader radial, out _, out string reason);
                Assert.That(calls, Is.EqualTo(1), "保証表の対象の元は、生成物があってもドメインに1回は作り直します。");
                Assert.That(resolved, Is.False, "生成に失敗したのに古い生成物を使いました: " + AssetDatabase.GetAssetPath(radial));
                Assert.That(reason, Does.Contain("generation failed"));
            }
            {
                //変換不能と記録された元は、生成しない経路でも古い生成物を使わない
                Assert.That(OmniConversionGuarantee.RunGuarded(TempShaderPath, _ => null), Is.Null);
                bool resolved = RadialMaterialPreparationService.TryResolveRadialShader(
                    source, false, out _, out _, out string reason);
                Assert.That(resolved, Is.False, "変換不能と記録された元に、古い生成物を使いました。");
                Assert.That(reason, Does.Contain(TempShaderPath));
            }
        }

        [Test]
        public void ApplyPreparedMaterials_MissingShaderDoesNotCallGeneratorOrChangeMaterial()
        {
            Shader source = CreateTempShader();
            string materialPath = TempFolder + "/ApplyPrepared.mat";
            var material = new Material(source);
            AssetDatabase.CreateAsset(material, materialPath);
            byte[] before = File.ReadAllBytes(materialPath);
            string output = RadialMaterialConverter.GetOmniOutputPath(TempShaderPath);
            int generationCalls = 0;
            RadialMaterialPreparationService.RegisterShaderGenerator(path =>
            {
                Assert.That(path, Is.EqualTo(TempShaderPath));
                generationCalls++;
                WriteShader(output, "Hidden/OmniTests/ApplyPrepared", declaresRadialTransform: true);
                return output;
            });
            var store = ScriptableObject.CreateInstance<OmniMaterialShaderMappingStore>();
            OmniMaterialShaderSwitchService.SetStoreForTests(store);
            try
            {
                OmniMaterialShaderSwitchService.Plan plan =
                    OmniMaterialShaderSwitchService.PrepareProjectAssets(new[] { material });
                Assert.That(plan.Items, Has.Count.EqualTo(1), string.Join("\n", plan.Issues));
                Assert.That(generationCalls, Is.EqualTo(1));
                Assert.That(AssetDatabase.DeleteAsset(output), Is.True);

                OmniMaterialShaderSwitchService.Result result = OmniMaterialShaderSwitchService.Apply(plan);

                Assert.That(generationCalls, Is.EqualTo(1), "Apply must not replace the missing output.");
                Assert.That(result.Succeeded, Is.False);
                Assert.That(result.Changed, Is.Zero);
                Assert.That(AssetDatabase.LoadAssetAtPath<Shader>(output), Is.Null);
                Assert.That(material.shader, Is.SameAs(source));
                Assert.That(File.ReadAllBytes(materialPath), Is.EqualTo(before));
                Assert.That(store.Entries, Is.Empty);
                Assert.That(store.TransactionInProgress, Is.False);
            }
            finally
            {
                OmniMaterialShaderSwitchService.SetStoreForTests(null);
                UnityEngine.Object.DestroyImmediate(store);
            }
        }

        [Test]
        public void PreparationService_RefreshOnlyAfterSuccess()
        {
            {
                //登録済みの標準URP Shader（Lit）: 作り直しに失敗したら、次の準備でも作り直しを試みる（ファイルは書きません）
                Shader lit = AssetDatabase.LoadAssetAtPath<Shader>(OmniStandardUrpSources.GetSourcePath("Shaders/Lit.shader"));
                Assert.That(lit, Is.Not.Null);
                int calls = 0;
                RadialMaterialPreparationService.RegisterShaderGenerator(_ =>
                {
                    calls++;
                    return null;
                });

                bool first = RadialMaterialPreparationService.TryResolveRadialShader(lit, true, out _, out _, out string reason);
                bool second = RadialMaterialPreparationService.TryResolveRadialShader(lit, true, out _, out _, out _);
                Assert.That(first, Is.False);
                Assert.That(reason, Does.Contain("generation failed"));
                Assert.That(second, Is.False);
                Assert.That(calls, Is.EqualTo(2), "失敗した作り直しを済みと数えると、次の準備で古い生成物が使われます。");
            }
            {
                //保証表の対象の元（一時資産を分類して模す）: 成功した後は、ドメインの中で作り直さない
                Shader source = CreateTempShader();
                m_Scopes.Add(OmniConversionRuleRegistry.OverrideForTests(OmniConversionRuleRegistry.All,
                    path => string.Equals(path, TempShaderPath, StringComparison.Ordinal)
                        ? new OmniConversionItem(path, path, OmniConversionFamily.UrpShaderLab, null, null)
                        : null));
                int calls = 0;
                bool succeed = false;
                RadialMaterialPreparationService.RegisterShaderGenerator(path =>
                {
                    calls++;
                    if (!succeed) return null;
                    string output = RadialMaterialConverter.GetOmniOutputPath(path);
                    WriteShader(output, "Hidden/OmniTests/GateUserGenerated");
                    return output;
                });

                Assert.That(RadialMaterialPreparationService.TryResolveRadialShader(source, true, out _, out _, out _), Is.False);
                succeed = true;
                Assert.That(RadialMaterialPreparationService.TryResolveRadialShader(
                    source, true, out Shader radial, out _, out string reason), Is.True, reason);
                Assert.That(radial.name, Is.EqualTo("Hidden/OmniTests/GateUserGenerated"));
                Assert.That(RadialMaterialPreparationService.TryResolveRadialShader(source, true, out _, out _, out _), Is.True);
                Assert.That(calls, Is.EqualTo(2), "成功した後は、同じドメインで作り直しません。");
            }
        }

        [Test]
        public void PassFileSidecars_FailureWritesNothing()
        {
            if (Directory.Exists(SidecarFolder)) Directory.Delete(SidecarFolder, true);
            const string valid = "Packages/com.unity.render-pipelines.universal/Shaders/UnlitForwardPass.hlsl";
            const string missing = "Packages/com.unity.render-pipelines.universal/Shaders/__OmniMissingPass.hlsl";
            string validDestination = SidecarFolder + "/UnlitForwardPass.hlsl";
            string missingDestination = SidecarFolder + "/Missing.hlsl";
            RadialPipelineProfile universal = RadialPipelineProfile.Universal;
            var profile = new RadialPipelineProfile
            {
                Id = universal.Id,
                GuardMacro = universal.GuardMacro,
                HookSymbols = universal.HookSymbols,
                InjectIncludePath = universal.InjectIncludePath,
                CoreIncludePath = universal.CoreIncludePath,
                ExpectActiveMacro = universal.ExpectActiveMacro,
                PackagePrefixes = universal.PackagePrefixes,
                SkipLightModes = universal.SkipLightModes,
                FullscreenMarkerPaths = universal.FullscreenMarkerPaths,
                // 1本目は作れ、2本目で失敗する順に並べます。
                PassFileForks = new Dictionary<string, string>
                {
                    { valid, validDestination },
                    { missing, missingDestination },
                },
            };

            bool ensured = OmniShaderGenerator.EnsurePassFileSidecarsFor(profile, out string error);

            Assert.That(ensured, Is.False);
            Assert.That(error, Does.Contain("__OmniMissingPass"));
            Assert.That(File.Exists(validDestination), Is.False,
                "途中で失敗したのに、先に作れた sidecar だけを書きました（部分変換）。");
            Assert.That(File.Exists(missingDestination), Is.False);
        }

        [Test]
        public void SessionState_RoundTrip_DropsOtherPackages()
        {
            string lit = OmniStandardUrpSources.GetSourcePath("Shaders/Lit.shader");
            Assert.That(OmniConversionGuarantee.RunGuarded(lit, _ => "Assets/Radial/User/Lit.shader"), Is.Not.Null);
            Assert.That(OmniConversionGuarantee.TryGetVerdict(lit, out OmniConversionVerdict recorded), Is.True);
            Assert.That(recorded.restored, Is.False);

            {
                //スクリプトを読み直しても、判定は SessionState の写しから戻る
                OmniConversionGuarantee.SimulateDomainReloadForTests();
                Assert.That(OmniConversionGuarantee.TryGetVerdict(lit, out OmniConversionVerdict restored), Is.True);
                Assert.That(restored.restored, Is.True);
                Assert.That(restored.kind, Is.EqualTo(recorded.kind));
                Assert.That(restored.reasons, Is.EquivalentTo(recorded.reasons));
                Assert.That(restored.sourceFingerprint, Is.EqualTo(recorded.sourceFingerprint));
                Assert.That(restored.ruleId, Is.EqualTo(recorded.ruleId));
            }
            {
                //パッケージの版が変わったら、写しの判定は捨てる
                m_Environment.Versions[OmniConversionRuleRegistry.UrpPackage] = "17.6.1";
                OmniConversionGuarantee.SimulateDomainReloadForTests();
                Assert.That(OmniConversionGuarantee.TryGetVerdict(lit, out _), Is.False);
                Assert.That(OmniConversionGuarantee.Snapshot, Is.Empty);
            }
        }

        [Test]
        public void Ssao_GeneratorNull_InstallFails()
        {
            Assume.That(OmniSsaoResourceAdapter.TryValidateContract(out string contractError), Is.True, contractError);
            int calls = 0;
            OmniSsaoResourceAdapter.RegisterGenerator(() =>
            {
                calls++;
                return null;
            });
            OmniSsaoResourceAdapter.ResetRegenerationForTests();

            bool installed = OmniSsaoResourceAdapter.TryInstall(out string error);

            Assert.That(calls, Is.EqualTo(1), "生成物があっても、ドメインに1回は現在の変換器で作り直します。");
            Assert.That(installed, Is.False, "SSAO の生成に失敗したのに接続しました。");
            Assert.That(error, Does.Contain(OmniConversionRuleRegistry.UrpRuleId));
            Assert.That(OmniSsaoResourceAdapter.IsConnectedToGenerated(), Is.False,
                "作り直しに失敗したのに、前に接続した生成物が共有resourceに残っています（古い生成物を使い続けます）。");
            Assert.That(OmniSsaoResourceAdapter.RegeneratedInThisDomain, Is.False);
        }

        [Test]
        public void Ssao_ConnectedThenRegenerationFails_DisconnectsStaleOutput()
        {
            Assume.That(OmniSsaoResourceAdapter.TryValidateContract(out string contractError), Is.True, contractError);
            {
                //前提: 本物の生成器で作り、共有resourceへ接続する（前のドメインの接続を模す）
                OmniSsaoResourceAdapter.ResetRegenerationForTests();
                Assert.That(OmniSsaoResourceAdapter.TryInstall(out string installError), Is.True, installError);
                Assert.That(OmniSsaoResourceAdapter.IsConnectedToGenerated(), Is.True);
            }
            {
                //次のドメインで作り直しに失敗したら、古い生成物を外す（失敗しても描画とPlayer Buildで使われ続けない）
                OmniSsaoResourceAdapter.ResetRegenerationForTests();
                int calls = 0;
                OmniSsaoResourceAdapter.RegisterGenerator(() =>
                {
                    calls++;
                    return null;
                });

                bool regenerated = OmniSsaoResourceAdapter.TryRegenerateConnected(out string error);

                Assert.That(calls, Is.EqualTo(1), "接続済みでも、ドメインに1回は現在の変換器で作り直します。");
                Assert.That(regenerated, Is.False);
                Assert.That(error, Does.Contain(OmniConversionRuleRegistry.UrpRuleId));
                Assert.That(OmniSsaoResourceAdapter.IsConnectedToGenerated(), Is.False,
                    "作り直しに失敗したのに、前の生成物が共有resourceに接続されたままです。");
                Assert.That(OmniSsaoResourceAdapter.TryValidateInstalled(out _), Is.False);
            }
        }

        [Test]
        public void PreparationService_UnconvertibleAfterSuccess_RetriesGeneration()
        {
            Shader source = CreateTempShader();
            m_Scopes.Add(OmniConversionRuleRegistry.OverrideForTests(OmniConversionRuleRegistry.All,
                path => string.Equals(path, TempShaderPath, StringComparison.Ordinal)
                    ? new OmniConversionItem(path, path, OmniConversionFamily.UrpShaderLab, null, null)
                    : null));
            int calls = 0;
            // 本物の入口と同じく、生成器を門で包みます。
            RadialMaterialPreparationService.RegisterShaderGenerator(path => OmniConversionGuarantee.RunGuarded(path, input =>
            {
                calls++;
                string output = RadialMaterialConverter.GetOmniOutputPath(input);
                WriteShader(output, "Hidden/OmniTests/GateUserRetried");
                return output;
            }));

            Assert.That(RadialMaterialPreparationService.TryResolveRadialShader(
                source, true, out _, out _, out string first), Is.True, first);
            Assert.That(calls, Is.EqualTo(1));

            {
                //作り直しに成功した後に、別の入口（ShadersTab など）の生成で変換不能と記録されたら、次の準備で作り直しを試みる
                Assert.That(OmniConversionGuarantee.RunGuarded(TempShaderPath, _ => null), Is.Null);
                bool resolved = RadialMaterialPreparationService.TryResolveRadialShader(
                    source, true, out Shader radial, out _, out string reason);
                Assert.That(calls, Is.EqualTo(2), "変換不能と記録された元を、作り直し済みの記録だけで止めたままにしました。");
                Assert.That(resolved, Is.True, reason);
                Assert.That(radial.name, Is.EqualTo("Hidden/OmniTests/GateUserRetried"));
                Assert.That(OmniConversionGuarantee.TryGetVerdict(TempShaderPath, out OmniConversionVerdict verdict), Is.True);
                Assert.That(verdict.kind, Is.Not.EqualTo(OmniConversionVerdictKind.Unconvertible));
            }
        }

        // ── 補助 ─────────────────────────────────────────

        private static Shader CreateTempShader()
        {
            if (!AssetDatabase.IsValidFolder(TempFolder)) AssetDatabase.CreateFolder("Assets", TempFolderName);
            WriteShader(TempShaderPath, "Hidden/OmniTests/GateUser");
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(TempShaderPath);
            Assert.That(shader, Is.Not.Null);
            return shader;
        }

        private static void WriteShader(string assetPath, string shaderName, bool declaresRadialTransform = false)
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(assetPath));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            string properties = declaresRadialTransform
                ? "    Properties { _RadialGlobal_UseRadialTransform (\"Radial\", Float) = 1 }\n"
                : string.Empty;
            File.WriteAllText(Path.GetFullPath(assetPath),
                "Shader \"" + shaderName + "\"\n{\n" + properties +
                "    SubShader\n    {\n        Pass\n        {\n            HLSLPROGRAM\n" +
                "            #pragma vertex vert\n            #pragma fragment frag\n" +
                "            float4 vert(float4 position : POSITION) : SV_POSITION { return position; }\n" +
                "            float4 frag() : SV_Target { return 1; }\n            ENDHLSL\n        }\n    }\n}\n");
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
        }

        /// <summary>パッケージの版と指紋を固定し、呼び出しを数える環境です。</summary>
        private sealed class FakeEnvironment : IOmniGuaranteeEnvironment
        {
            public readonly Dictionary<string, string> Versions = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "com.unity.render-pipelines.universal", "17.6.0" },
                { "com.unity.shadergraph", "17.6.0" },
                { "com.unity.visualeffectgraph", "17.6.0" },
                { "com.unity.render-pipelines.core", "17.6.0" },
                { "com.unity.ugui", "2.6.0" },
            };

            public int SourceCalls;
            public int FingerprintCalls;

            public OmniConversionGuaranteeTable Table { get; set; } = OmniConversionTestData.Table(null);

            public string InstalledVersion(string packageName) =>
                Versions.TryGetValue(packageName, out string version) ? version : null;

            public bool TrySource(OmniConversionItem item, OmniConversionRule rule, out OmniFingerprint fp, out string error)
            {
                SourceCalls++;
                FingerprintCalls++;
                error = null;
                fp = OmniConversionTestData.Compose("source", "urp-shaderlab",
                    OmniConversionTestData.F("Packages/com.unity.render-pipelines.universal/ShaderLibrary/UnityInput.hlsl", '1'));
                return true;
            }

            public bool TryOutput(OmniConversionItem item, OmniConversionRule rule, out OmniFingerprint fp, out string error)
            {
                FingerprintCalls++;
                error = null;
                fp = OmniConversionTestData.Compose("output", "urp-shaderlab",
                    OmniConversionTestData.A("format=" + rule.OutputFormat));
                return true;
            }

            public bool TryContract(out OmniFingerprint fp, out string error)
            {
                FingerprintCalls++;
                error = null;
                fp = OmniConversionTestData.Compose("contract", "omni-sharders", OmniConversionTestData.A("epoch=1"));
                return true;
            }
        }
    }
}
