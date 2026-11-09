using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Omni.BatchRendering;
using Omni.Converter;
using Omni.Editor.BatchRendering;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 標準の描画方式（元MaterialがURPのShaderのまま）でのScene BRGの自動準備を検証します。
    /// <para>
    /// 利用者の取り込み試験（URP 3DサンプルのTerminal）で、対数から標準へ戻した直後の自動準備が
    /// 全MaterialのRadial Materialの写し（<c>Assets/Radial/Project</c>）を1件ずつ作って取り込み（Refresh 71回、34.6秒）、
    /// 当時は変換できなかったStencilOnly（2026-10-09から、生成器がプログラムを足して変換する）で生成器のエラーとScene BRGのエラーを出していました。
    /// sidecarは元Materialの値を写し、ShaderだけをRadial ShaderのBRG版にするので、写しは要りません。
    /// また、自動準備はScene開閉や<c>projectChanged</c>のたびに走るので、同じ元Shaderの生成を繰り返すと
    /// 生成器が同じエラーを繰り返し出します。
    /// </para>
    /// </summary>
    public sealed class RadialSceneBrgStandardBaseTests
    {
        private const string RootFolder =
            "Assets/Omni/Development/Tests/EditMode/OmniManager/StandardBrgBase.Temp";

        private readonly List<GameObject> m_Owners = new List<GameObject>();
        private readonly List<string> m_SidecarPaths = new List<string>();
        private string m_Folder;
        private string m_TempShaderPath;
        private bool m_GeneratorReplaced;

        [SetUp]
        public void SetUp()
        {
            // 失敗の記録は元Shaderのパスを鍵に含むので、実行ごとに別のフォルダーを使います。
            m_Folder = RootFolder + "/" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(Path.GetFullPath(m_Folder));
            AssetDatabase.Refresh();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject owner in m_Owners)
            {
                if (owner != null)
                {
                    Object.DestroyImmediate(owner);
                }
            }

            m_Owners.Clear();
            if (m_GeneratorReplaced)
            {
                RadialMaterialPreparationService.RegisterShaderGenerator(OmniShaderGenerator.Generate);
                m_GeneratorReplaced = false;
            }

            if (!string.IsNullOrEmpty(m_TempShaderPath))
            {
                ForgetRecordedGenerationFailures(m_TempShaderPath);
                m_TempShaderPath = null;
            }

            foreach (string sidecarPath in m_SidecarPaths)
            {
                AssetDatabase.DeleteAsset(sidecarPath);
            }

            m_SidecarPaths.Clear();
            // 修正前の準備が作った写し（Assets/Radial/Project/...）も残しません。
            string copyFolder = RadialMaterialConverter.GetOmniOutputPath(RootFolder);
            if (AssetDatabase.IsValidFolder(copyFolder))
            {
                AssetDatabase.DeleteAsset(copyFolder);
            }

            AssetDatabase.DeleteAsset(RootFolder);
        }

        /// <summary>
        /// 標準のURP Litの元Materialから、Radial Materialの写しを作らずに、対数版のLitからBRG sidecarを作ります。
        /// BRG ShaderはRadial Shaderから作る（URPのShaderのままではForward描画がRadial座標へ移動しない）ことは変えません。
        /// </summary>
        [Test]
        public void StandardMaterial_PreparesSidecarFromRadialShaderWithoutMaterialCopy()
        {
            Shader urpLit = AssetDatabase.LoadAssetAtPath<Shader>(
                OmniStandardUrpSources.GetSourcePath("Shaders/Lit.shader"));
            Assert.That(urpLit, Is.Not.Null);
            Shader radialLit = RadialTestShaders.Load("Shaders/Lit.shader");

            string sourcePath = m_Folder + "/StandardLit.mat";
            AssetDatabase.CreateAsset(new Material(urpLit), sourcePath);
            Material source = AssetDatabase.LoadAssetAtPath<Material>(sourcePath);
            Assert.That(source, Is.Not.Null, sourcePath);
            Assert.That(
                RadialMaterialContract.DeclaresRadialTransform(source),
                Is.False,
                "標準の描画方式の元Material（URPのShaderのまま）で確かめます。");
            string copyPath = RadialMaterialConverter.GetOmniMaterialOutputPath(source);
            Assert.That(
                File.Exists(Path.GetFullPath(copyPath)),
                Is.False,
                "写しが前から有ると確かめられません: " + copyPath);
            m_SidecarPaths.Add(
                "Assets/Radial/BRG/Materials/" + AssetDatabase.AssetPathToGUID(sourcePath) + "_BRG.mat");
            AddRenderer("Standard BRG base source", source);

            bool prepared = RadialSceneBrgEditorIntegration.TryEnsureLoadedSceneSidecarsForTests(
                false, out RadialSceneBrgPreparationFailure failure);

            Assert.That(prepared, Is.True, failure != null ? failure.ToString() : string.Empty);
            Assert.That(
                File.Exists(Path.GetFullPath(copyPath)),
                Is.False,
                "Scene BRGの準備がRadial Materialの写しを作りました（標準へ戻した直後に全Materialぶん作って取り込みます）: " +
                copyPath);

            Assert.That(
                RadialSceneBrgEditorIntegration.TryResolveBrgShaderForTests(
                    source, out Shader brgBase, out string reason),
                Is.True,
                reason);
            Assert.That(brgBase, Is.SameAs(radialLit), "BRG Shaderの変換元は対数版のLitです。");
            Shader expectedBrg = RadialSceneBrgEditorIntegration.GetExpectedBrgShaderForTests(radialLit);
            Assert.That(expectedBrg, Is.Not.Null);

            string sidecarPath = m_SidecarPaths[0];
            // ディスクの内容で読み直し、メモリ上だけの設定を見ないようにします。
            AssetDatabase.ImportAsset(sidecarPath, ImportAssetOptions.ForceUpdate);
            Material sidecar = AssetDatabase.LoadAssetAtPath<Material>(sidecarPath);
            Assert.That(sidecar, Is.Not.Null, sidecarPath);
            Assert.That(sidecar.shader, Is.SameAs(expectedBrg), sidecarPath);
            Assert.That(sidecar.enableInstancing, Is.True, sidecarPath);
            Assert.That(sidecar.IsKeywordEnabled("DOTS_INSTANCING_ON"), Is.True, sidecarPath);
        }

        /// <summary>
        /// 生成器が出力を返さない元Shader（変換できないShader。ここでは生成器を差し替えて、常に出力を返さないようにします）は、
        /// 自動準備のたびに生成を繰り返しません。失敗は同じ理由で返し続けます（Fail Closedは変えない）。
        /// Omni Managerの再確認（forceRewrite）と、元Shaderが変わった後は、生成を試み直します。
        /// </summary>
        [Test]
        public void AutomaticPreparation_DoesNotRepeatFailedGenerationForTheSameShader()
        {
            m_TempShaderPath = m_Folder + "/UnconvertibleStencil.shader";
            string shaderName = "OmniTests/BrgUnconvertibleStencil_" + Path.GetFileName(m_Folder);
            WriteStencilOnlyShader(m_TempShaderPath, shaderName, "1");
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(m_TempShaderPath);
            Assert.That(shader, Is.Not.Null, m_TempShaderPath);
            Assert.That(shader.isSupported, Is.True, "準備の検証passを通る、使えるShaderで確かめます。");
            Assert.That(
                File.Exists(Path.GetFullPath(RadialMaterialConverter.GetOmniOutputPath(m_TempShaderPath))),
                Is.False,
                "生成物が前から有ると、生成器を呼びません。");

            string materialPath = m_Folder + "/UnconvertibleStencil.mat";
            AssetDatabase.CreateAsset(new Material(shader), materialPath);
            Material source = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            AddRenderer("Unconvertible BRG source", source);

            int calls = 0;
            string watchedPath = m_TempShaderPath;
            RadialMaterialPreparationService.RegisterShaderGenerator(path =>
            {
                if (string.Equals(path, watchedPath, StringComparison.Ordinal))
                {
                    calls++;
                }

                // 変換できないShaderと同じく、変換器が出力を返しません（本物の生成器はここでConsoleへエラーを出します）。
                return null;
            });
            m_GeneratorReplaced = true;

            bool standardPrepared = RadialSceneBrgEditorIntegration.TryEnsureLoadedSceneSidecarsForTests(
                false, out RadialSceneBrgPreparationFailure standardFailure, requireRadial: false);
            Assert.That(standardPrepared, Is.True, standardFailure?.ToString());
            Assert.That(calls, Is.Zero, "標準描画では元ShaderのRadial生成器を呼びません。");
            var manifest = AssetDatabase.LoadAssetAtPath<RadialBrgMaterialManifest>(
                "Assets/Radial/BRG/Editor/RadialBrgMaterialManifest.asset");
            Assert.That(manifest, Is.Not.Null);
            Assert.That(manifest.IsDirectDraw(source), Is.True);
            Assert.That(manifest.TryGetDirectDrawReason(null, new[] { source }, out string directReason), Is.True);
            Assert.That(directReason, Is.Empty, "予定された標準描画の選択に失敗診断はありません。");
            Assert.That(RadialSceneBrgEditorIntegration.TryValidateLoadedPlayManifest(
                manifest, out string standardPlayReason, requireRadial: false), Is.True, standardPlayReason);

            bool first = RadialSceneBrgEditorIntegration.TryEnsureLoadedSceneSidecarsForTests(
                false, out RadialSceneBrgPreparationFailure firstFailure);
            bool second = RadialSceneBrgEditorIntegration.TryEnsureLoadedSceneSidecarsForTests(
                false, out RadialSceneBrgPreparationFailure secondFailure);

            Assert.That(first, Is.False);
            Assert.That(second, Is.False, "記録した失敗を成功として扱ってはいけません（Fail Closed）。");
            Assert.That(firstFailure, Is.Not.Null);
            Assert.That(secondFailure, Is.Not.Null);
            Assert.That(firstFailure.Stage, Is.EqualTo(RadialSceneBrgPreparationStage.PrepareRadialMaterial));
            Assert.That(firstFailure.SourceMaterialPath, Is.EqualTo(materialPath));
            Assert.That(
                secondFailure.ToString(),
                Is.EqualTo(firstFailure.ToString()),
                "同じ理由なら同じ文にします（Consoleへの重複の抑止は、直前と同じ文かどうかで判定します）。");
            Assert.That(
                calls,
                Is.EqualTo(1),
                "自動準備が、同じ元Shaderの生成を繰り返しました（生成器は失敗のたびにConsoleへエラーを出します）。");

            // Omni Managerの再確認（明示操作）は、記録を見ずに試み直します。
            bool manual = RadialSceneBrgEditorIntegration.TryEnsureLoadedSceneSidecarsForTests(
                true, out RadialSceneBrgPreparationFailure manualFailure);
            Assert.That(manual, Is.False);
            Assert.That(manualFailure.Stage, Is.EqualTo(RadialSceneBrgPreparationStage.PrepareRadialMaterial));
            Assert.That(calls, Is.EqualTo(2), "明示の再確認は、記録した失敗も生成し直します。");

            // 元Shaderを直したら、自動準備でも試み直します。
            WriteStencilOnlyShader(m_TempShaderPath, shaderName, "2");
            bool afterEdit = RadialSceneBrgEditorIntegration.TryEnsureLoadedSceneSidecarsForTests(
                false, out _);
            Assert.That(afterEdit, Is.False);
            Assert.That(calls, Is.EqualTo(3), "元Shaderが変わったのに、記録した失敗で止めました。");
        }

        private void AddRenderer(string name, Material material)
        {
            var owner = new GameObject(name);
            m_Owners.Add(owner);
            owner.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            owner.AddComponent<MeshRenderer>().sharedMaterial = material;
        }

        private static void WriteStencilOnlyShader(string assetPath, string shaderName, string reference)
        {
            string text =
                "Shader \"" + shaderName + "\"\n" +
                "{\n" +
                "    SubShader\n" +
                "    {\n" +
                "        Tags { \"RenderType\"=\"Opaque\" \"Queue\"=\"Geometry-1\" }\n" +
                "        Pass\n" +
                "        {\n" +
                "            ZWrite Off\n" +
                "            ColorMask 0\n" +
                "            Stencil\n" +
                "            {\n" +
                "                Ref " + reference + "\n" +
                "                Comp Always\n" +
                "                Pass Replace\n" +
                "            }\n" +
                "        }\n" +
                "    }\n" +
                "}\n";
            File.WriteAllText(Path.GetFullPath(assetPath), text);
            AssetDatabase.ImportAsset(
                assetPath,
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
        }

        /// <summary>
        /// このテストの一時Shaderについて、Scene BRGが覚えた生成の失敗を消します（同じドメインの準備へ持ち越さない）。
        /// 記録は製品の内部状態なので、テスト用の入口を足さずに片付けだけをここで行います。
        /// </summary>
        private static void ForgetRecordedGenerationFailures(string shaderPath)
        {
            FieldInfo field = typeof(RadialSceneBrgEditorIntegration).GetField(
                "s_FailedRadialBaseGenerations",
                BindingFlags.NonPublic | BindingFlags.Static);
            if (!(field?.GetValue(null) is IDictionary failures))
            {
                return;
            }

            var stale = new List<object>();
            foreach (object key in failures.Keys)
            {
                if (key is string text && text.StartsWith(shaderPath + "|", StringComparison.Ordinal))
                {
                    stale.Add(key);
                }
            }

            foreach (object key in stale)
            {
                failures.Remove(key);
            }
        }
    }
}
