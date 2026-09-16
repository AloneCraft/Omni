using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Omni;
using Omni.BatchRendering;
using Omni.Core;
using TMPro;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 剛体アンカーワープ(<see cref="RadialGlobalRenderSystem.SetRigidAnchorWarp"/>)と、
    /// それを使う球体ラベル(<see cref="SphereLabelBillboard"/>)の契約を検証します。
    /// <para>
    /// 直径が極端に大きい球では、ラベルのローカル矩形が親スケールで実空間では巨大な範囲へ広がるため、
    /// GPUのper-vertexワープにそのまま任せると頂点ごとに圧縮率がバラバラになって文字が崩れます。
    /// 剛体アンカーモードはアンカー1点だけを写像し、局所形状を剛体＋等方スケールで運びます。
    /// </para>
    /// <para>
    /// <b>ラベルをワープ対象から除外してはいけません。</b>除外すると
    /// <c>WriteCameraScopedRadialTransform</c> が走らず剛体パラメータが一度も書かれないため、
    /// ラベルだけ実座標に取り残されてワープで手前に来た球の裏に隠れます(実際に踏んだ不具合)。
    /// </para>
    /// </summary>
    [TestFixture]
    public class SphereLabelRigidAnchorTests
    {
        private const string FontPath =
            "Assets/Development/ReferenceAssets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/LiberationSansSDF.asset";
        private const string LabelMaterialPath =
            "Assets/Development/ReferenceAssets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/" +
            "TMP_SDF_URP_Lit_LiberationSans.mat";
        private const string InjectPath = "Assets/Omni/Runtime/Sharders/RadialInject.hlsl";
        private const string TmpLitGraphPath =
            "Assets/Development/ReferenceAssets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Lit.shadergraph";
        private const string TmpUnlitGraphPath =
            "Assets/Development/ReferenceAssets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-URP Unlit.shadergraph";
        private const string LegacyRigidAnchorPositionProperty =
            "_RadialGlobal_Rigid" + "AnchorWS";
        private const string LegacyRigidAnchorScaleProperty =
            "_RadialGlobal_Rigid" + "AnchorLog2Scale";
        private const string LegacyCpuAnchorRestoreMethod =
            "TryRestoreLogical" + "Vector";

        private GameObject m_Root;
        private GameObject m_CameraObject;
        private GameObject m_TargetObject;
        private GameObject m_SpherePrefab;
        private Material m_SphereMaterial;
        private bool m_WarpEnabled;

        [SetUp]
        public void SetUp()
        {
            m_WarpEnabled = RadialGlobalRenderSystem.WarpEnabled;
            RadialGlobalRenderSystem.WarpEnabled = true;
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Root != null)
            {
                UnityEngine.Object.DestroyImmediate(m_Root);
            }

            if (m_CameraObject != null)
            {
                UnityEngine.Object.DestroyImmediate(m_CameraObject);
            }

            if (m_TargetObject != null)
            {
                UnityEngine.Object.DestroyImmediate(m_TargetObject);
            }

            if (m_SpherePrefab != null)
            {
                UnityEngine.Object.DestroyImmediate(m_SpherePrefab);
            }

            if (m_SphereMaterial != null)
            {
                UnityEngine.Object.DestroyImmediate(m_SphereMaterial);
            }

            RadialGlobalRenderSystem.WarpEnabled = m_WarpEnabled;
            RadialGlobalRenderSystem.MarkDirty();
        }

        [Test]
        public void SetRigidAnchorWarp()
        {
            {
                //登録した Renderer が剛体アンカー対象になるテスト
                MeshRenderer renderer = CreateWarpTarget(new Vector3(0f, 0f, 1000f), 100f);
                RadialGlobalRenderSystem.SetRigidAnchorWarp(renderer, true);
                Assert.IsTrue(RadialGlobalRenderSystem.IsRigidAnchorWarp(renderer));
            }
            {
                //解除すると対象から外れるテスト
                MeshRenderer renderer = m_TargetObject.GetComponent<MeshRenderer>();
                RadialGlobalRenderSystem.SetRigidAnchorWarp(renderer, false);
                Assert.IsFalse(RadialGlobalRenderSystem.IsRigidAnchorWarp(renderer));
            }
            {
                //nullを渡しても例外にならないテスト
                Assert.DoesNotThrow(() => RadialGlobalRenderSystem.SetRigidAnchorWarp(null, true));
                Assert.IsFalse(RadialGlobalRenderSystem.IsRigidAnchorWarp(null));
            }
        }

        [Test]
        public void RadialRigidAnchorComponent_PersistsAcrossTargetRefreshAndHonorsEnabledState()
        {
            MeshRenderer renderer = CreateWarpTarget(new Vector3(0f, 0f, 1000f), 100f);
            var marker = renderer.gameObject.AddComponent<Omni.Logical.RadialRigidAnchor>();

            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.EnsureTargetsCollected();
            Assert.That(RadialGlobalRenderSystem.IsRigidAnchorWarp(renderer), Is.True);

            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.EnsureTargetsCollected();
            Assert.That(RadialGlobalRenderSystem.IsRigidAnchorWarp(renderer), Is.True,
                "Hierarchy再収集でRendererの正式な剛体契約を失ってはいけません。");

            marker.enabled = false;
            RadialGlobalRenderSystem.EnsureTargetsCollected();
            Assert.That(RadialGlobalRenderSystem.IsRigidAnchorWarp(renderer), Is.False,
                "無効な剛体Componentを有効な契約として扱ってはいけません。");
        }

        [Test]
        public void WritesRigidAnchorPacket()
        {
            MeshRenderer renderer = CreateWarpTarget(new Vector3(0f, 0f, 1000f), 100f);
            ApplyRigidAnchor(renderer);

            MaterialPropertyBlock block = ReadBlock(renderer);
            Assert.That(block.GetFloat("_RadialGlobal_UseRigidAnchor"), Is.EqualTo(1f),
                "剛体アンカーのGPUサブモードが有効になっていません。");
            Assert.That(block.GetFloat("_RadialGlobal_UseRadialTransform"), Is.EqualTo(1f),
                "剛体アンカーにはLogical RadialTransform packetが必要です。");

            Vector4 relative = block.GetVector("_RadialGlobal_RadialTransformRelative");
            Vector4 exponents = block.GetVector("_RadialGlobal_RadialTransformExponents");
            Assert.That(float.IsFinite(relative.x) && float.IsFinite(relative.y) &&
                float.IsFinite(relative.z) && float.IsFinite(exponents.x) &&
                float.IsFinite(exponents.y), Is.True,
                "剛体アンカー用の相対mantissa/exponent packetが有限ではありません。");
            Assert.That(block.HasVector(LegacyRigidAnchorPositionProperty), Is.False,
                "CPUが絶対anchor座標をMPBへ書き戻してはいけません。");
            Assert.That(block.HasFloat(LegacyRigidAnchorScaleProperty), Is.False,
                "CPUが局所倍率をMPBへ先計算してはいけません。");
        }

        [Test]
        public void RigidAnchor_UsesGpuRelativeCenterAndTangentialScale()
        {
            string inject = ReadProjectFile(InjectPath);
            StringAssert.Contains("OmniRadialRigidObjectMappedRelative", inject,
                "剛体アンカーのcamera-relative GPU経路がありません。");
            StringAssert.Contains("RadialSampleRelativeExponent(", inject,
                "中心のRadial写像をGPUで評価する入口がありません。");
            StringAssert.Contains("center.log2TangentialScale", inject,
                "剛体アンカーの局所倍率がGPU中心の接線倍率から導かれていません。");
            StringAssert.DoesNotContain(LegacyRigidAnchorPositionProperty, inject,
                "絶対anchor座標をGPU契約へ戻してはいけません。");
            StringAssert.DoesNotContain(LegacyRigidAnchorScaleProperty, inject,
                "CPU供給の局所倍率をGPU契約へ戻してはいけません。");

            string renderSystem = ReadProjectFile(
                "Assets/Omni/Runtime/Render/RadialGlobalRenderSystem.cs");
            StringAssert.DoesNotContain(LegacyCpuAnchorRestoreMethod, renderSystem,
                "C#が剛体anchorのLogical座標を絶対floatへ復元してはいけません。");
            StringAssert.DoesNotContain("TryProject(", renderSystem,
                "C#が剛体anchorのRadial写像を先計算してはいけません。");
        }
        [Test]
        public void ClearRadialTransformParameters()
        {
            //剛体指定を外すとフラグが0へ戻るテスト。RadialTransformのサブモードなので、
            //片方だけ残ると恒等化したカメラで剛体指定が居座る。
            MeshRenderer renderer = CreateWarpTarget(new Vector3(0f, 0f, 1000f), 100f);
            ApplyRigidAnchor(renderer);
            Assert.That(ReadBlock(renderer).GetFloat("_RadialGlobal_UseRigidAnchor"), Is.EqualTo(1f));

            RadialGlobalRenderSystem.SetRigidAnchorWarp(renderer, false);
            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(m_CameraObject.GetComponent<Camera>());

            Assert.That(ReadBlock(renderer).GetFloat("_RadialGlobal_UseRigidAnchor"), Is.EqualTo(0f),
                "剛体指定を外してもフラグがMPBに残っています。");
        }

        [Test]
        public void SphereLabel_IsWarpTargetAndMarkedRigid()
        {
            //回帰対象のバグ: ラベルをワープ対象から除外すると、剛体パラメータを書く経路自体が
            //走らず、ラベルだけ実座標に取り残されて球の裏に隠れる。
            (Transform sphere, MeshRenderer labelRenderer) = CreateLabeledSphere();

            Assert.That(
                labelRenderer.gameObject.hideFlags & HideFlags.DontSaveInEditor,
                Is.EqualTo(HideFlags.DontSaveInEditor),
                "再生成可能な実ラベルがDontSaveInEditorである前提が崩れています。");

            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.EnsureTargetsCollected();

            MeshRenderer sphereRenderer = sphere.GetComponent<MeshRenderer>();
            CollectionAssert.Contains(
                (System.Collections.ICollection)RadialGlobalRenderSystem.Targets, sphereRenderer,
                "比較対象の球本体がRadialワープ対象に含まれていません(テスト前提が崩れています)。");
            CollectionAssert.Contains(
                (System.Collections.ICollection)RadialGlobalRenderSystem.Targets, labelRenderer,
                "ラベルがRadialワープ対象から外れています。除外すると剛体パラメータが書かれず、" +
                "ラベルだけ実座標に取り残されます。");
            Assert.IsTrue(RadialGlobalRenderSystem.IsRigidAnchorWarp(labelRenderer),
                "ラベルが剛体アンカー対象として登録されていません。");
        }

        [Test]
        public void SphereLabelBillboard_Source_DelegatesWarpToGpu()
        {
            string text = ReadProjectFile("Assets/Development/Tests/Harness/LegacyRuntime/SphereLabelBillboard.cs");

            StringAssert.Contains("RadialGlobalRenderSystem.SetRigidAnchorWarp", text,
                "ラベルを剛体アンカー対象として登録する呼び出しがありません。");
            StringAssert.DoesNotContain("SetWarpExcluded", text,
                "ラベルをワープ対象から除外しています。除外すると剛体パラメータが書かれません。");
            StringAssert.DoesNotContain("GetComponent<RadialCamera>", text,
                "描画カメラからワープドライバを引こうとしています。シーンビューカメラに" +
                "RadialCameraは付いていないため、シーンビューでは必ずnullになりワープが走りません。");
        }

        [Test]
        public void SphereLabelBillboard_RegistersCameraFacingAnchorWithBrg()
        {
            int registeredBefore = RadialBatchRendererRegistry.RegisteredRendererCount;
            (_, MeshRenderer labelRenderer) = CreateLabeledSphere();
            string source = ReadProjectFile("Assets/Development/Tests/Harness/LegacyRuntime/SphereLabelBillboard.cs");
            string backend = ReadProjectFile(
                "Assets/Omni/Runtime/BatchRendering/RadialSceneBatchBackend.Build.cs");
            string inject = ReadProjectFile(InjectPath);

            Assert.That(
                RadialBatchRendererRegistry.RegisteredRendererCount,
                Is.GreaterThan(registeredBefore),
                "DontSave TMPラベルが世代Handle付きBRG Registryへ明示登録されていません。");
            StringAssert.Contains(
                "IRadialBatchCameraFacingLabelProvider",
                source,
                "親球のカメラ非依存アンカーをBRGへ渡す契約がありません。");
            StringAssert.Contains(
                "RadialBatchRendererRegistry.Register",
                source,
                "動的に生成されたTMPラベルがBRGへ登録されません。");
            StringAssert.Contains(
                "RadialBatchRendererRegistry.Unregister",
                source,
                "Disable/Destroy時に世代Handleを解放する経路がありません。");
            StringAssert.Contains(
                "cameraFacingLabel",
                backend,
                "BRG build recordがカメラ正対ラベルを通常Rendererと区別していません。");
            StringAssert.Contains(
                "OmniRadialCameraFacingLabelFrame",
                inject,
                "球面アンカーとbillboard基底をGPUで算出する経路がありません。");
            StringAssert.Contains(
                "_OmniRadialCamera_EyeRelative",
                inject,
                "GPUラベル姿勢がカメラ共有packetを参照していません。");
        }

        [Test]
        public void TmpBootstrap_PreservesHandleOwnedBySphereLabelBillboard()
        {
            int registeredBefore = RadialBatchRendererRegistry.RegisteredRendererCount;
            CreateLabeledSphere();
            int registeredAfterLabelCreation =
                RadialBatchRendererRegistry.RegisteredRendererCount;
            Assert.That(
                registeredAfterLabelCreation,
                Is.GreaterThan(registeredBefore),
                "テスト前提としてラベルComponent自身がBRG Handleを所有する必要があります。");

            Type bootstrapType =
                Type.GetType("TmpRadialDiagnosticBootstrap, Assembly-CSharp") ??
                throw new TypeLoadException(
                    "Assembly-CSharpにTmpRadialDiagnosticBootstrapが見つかりません。");
            Component bootstrap = m_Root.AddComponent(bootstrapType);
            bootstrapType.GetMethod("ArmOnSceneLoad", BindingFlags.Instance | BindingFlags.Public)
                ?.Invoke(bootstrap, null);
            bootstrapType.GetMethod("ApplyNow", BindingFlags.Instance | BindingFlags.Public)
                ?.Invoke(bootstrap, null);

            Assert.That(
                RadialBatchRendererRegistry.RegisteredRendererCount,
                Is.EqualTo(registeredAfterLabelCreation),
                "診断BootstrapがSphereLabelBillboard所有の本登録Handleを解除しました。");

            string bootstrapSource =
                ReadProjectFile("Assets/Development/Tests/Harness/LegacyRuntime/TmpRadialDiagnosticBootstrap.cs");
            StringAssert.Contains("RefreshBatchRegistration", bootstrapSource);
            StringAssert.DoesNotContain(
                "RadialBatchRendererRegistry.Unregister(handle)",
                bootstrapSource,
                "Bootstrap内で一時Handleを解除すると、重複排除された本Handleまで失われます。");
        }

        [Test]
        public void CameraFacingAnchor_NormalTransform_CanUseRadialPoseWithoutOwner()
        {
            var parent = new GameObject("NormalTransformSphere");
            try
            {
                parent.transform.position = new Vector3(12f, -3f, 45f);
                parent.transform.rotation = Quaternion.Euler(5f, 27f, -2f);
                parent.transform.localScale = new Vector3(2f, 3f, 4f);

                Assert.That(
                    Omni.Logical.RenderPose.TryResolve(parent.transform, out Omni.Logical.RenderPose pose),
                    Is.True);
                Assert.That(
                    pose.PrecisionGuaranteed,
                    Is.False,
                    "通常Transform fallbackがLogical所有と誤分類されています。");
                Assert.That(
                    Omni.Rendering.Radial.DrawTransform.TryCreate(
                        Omni.Logical.Position3.Zero, in pose, out Omni.Rendering.Radial.DrawTransform radial),
                    Is.True,
                    "有限な通常Transform姿勢はTMP用Radial packetへ符号化できる必要があります。");
                Assert.That(radial.PrecisionGuaranteed, Is.False);

                string build = ReadProjectFile(
                    "Assets/Omni/Runtime/BatchRendering/RadialSceneBatchBackend.Build.cs");
                string data = ReadProjectFile(
                    "Assets/Omni/Runtime/BatchRendering/RadialSceneBatchBackend.Data.cs");
                StringAssert.Contains("source.UsesRadialPose", build);
                StringAssert.DoesNotContain("cameraFacingLabel && !precise", build);
                StringAssert.Contains(
                    "!pose.PrecisionGuaranteed && !cameraFacingLabel",
                    data,
                    "通常Transformラベルの増分更新が精度フラグだけで停止します。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        [Test]
        public void SphereLabelBillboard_PerCameraPose_AvoidsArbitraryPrecisionDivision()
        {
            // CameraCombinationVerification は約1,259ラベルを9カメラで評価します。
            // カメラ単位経路へ固定小数点のNewton-Raphson正規化・逆行列を置くと、
            // GameView.Repaintだけで数十秒停止するため、既存のmantissa/exponent符号化を
            // 使った有限float方向計算へ限定します。
            string text = ReadProjectFile("Assets/Development/Tests/Harness/LegacyRuntime/SphereLabelBillboard.cs");

            StringAssert.Contains("DrawTransform.TryEncodeRelativeVector", text,
                "Logical方向を共通指数で有限floatへ符号化する経路がありません。");
            StringAssert.Contains("DrawTransform.TryEncodeBasis", text,
                "親Basisを共通指数で有限floatへ符号化する経路がありません。");
            StringAssert.DoesNotContain("LogicalVector3.TryNormalize", text,
                "カメラ×ラベルのホットパスへ任意精度の反復正規化を戻してはいけません。");
            StringAssert.DoesNotContain("spherePose.Basis.TryInverse", text,
                "カメラ×ラベルのホットパスへ任意精度の逆行列を戻してはいけません。");
        }

        [Test]
        public void RadialInject_RigidAnchorStaysInCameraRelativePath()
        {
            string text = ReadProjectFile(InjectPath);
            StringAssert.Contains("OmniRadialObjectToCameraRelative", text,
                "objectMapped-eyeMappedを使うcamera-relative出口がありません。");
            StringAssert.Contains("OmniRadialObjectMappedRelative(positionOS) -", text,
                "objectとeyeの写像差分を絶対worldへ戻さずに引いていません。");
            StringAssert.Contains("OmniRadialRigidObjectMappedRelative(positionOS)", text,
                "剛体アンカーが同じcamera-relative出口へ接続されていません。");
        }
        [Test]
        public void RadialInject_ExposesLocalScaleForSdf()
        {
            // SDFテキストのように画面上のピクセル尺度を自前で計算するシェーダーへ、
            // GPUが中心の接線倍率から導いた剛体アンカー尺度を渡す唯一の入口。
            string text = ReadProjectFile(InjectPath);

            StringAssert.Contains("float OmniRadialLocalScale()", text,
                "局所倍率を返すヘルパがありません。");
            StringAssert.Contains("RadialDifferentialScale(center.log2TangentialScale)", text,
                "局所倍率がGPU中心の接線log2倍率から復元されていません。");
            StringAssert.DoesNotContain(LegacyRigidAnchorScaleProperty, text,
                "旧CPU供給倍率を参照してはいけません。");
        }
        [TestCase(TmpLitGraphPath)]
        [TestCase(TmpUnlitGraphPath)]
        public void OfficialTmpUrpGraph_KeepsTextMeshProContract(string graphPath)
        {
            string source = ReadProjectFile(graphPath);
            StringAssert.Contains(
                "UnityEditor.Rendering.Universal.ShaderGraph.UniversalTarget",
                source,
                "TMP入力はURP ShaderGraphである必要があります。");
            StringAssert.Contains("TMPro.EditorUtilities.TMP_SDFShaderGUI", source,
                "TMP用Material GUI契約が失われています。");
        }

#if false // Retained temporarily only as history of the removed handwritten Shader contract.
        [Test]
        public void RadialTMPSDF_ZTestIsMaterialControlled()
        {
            //対数ワープで潰れた球面に剛体のラベル平面が食い込むため、ラベル材だけ
            //ZTest Always にできる必要がある。ピッキング側を揃え忘れると
            //「見えているのにクリックで選択できない」になるので、全パスで同じ式を使う。
            string text = ReadProjectFile(TmpSdfPath);

            StringAssert.Contains("_ZTestMode(\"Z Test\", Float) = 4", text,
                "_ZTestMode プロパティがありません（既定は LEqual=4）。");
            StringAssert.DoesNotContain("ZTest LEqual", text,
                "ZTest がハードコードされたままのパスがあります。マテリアルで制御できません。");

            int ztestCount = 0;
            for (int i = text.IndexOf("ZTest [_ZTestMode]", StringComparison.Ordinal);
                 i >= 0;
                 i = text.IndexOf("ZTest [_ZTestMode]", i + 1, StringComparison.Ordinal))
            {
                ztestCount++;
            }

            Assert.That(ztestCount, Is.GreaterThanOrEqualTo(3),
                "本描画・ScenePickingPass・SceneSelectionPass の3箇所すべてで揃えてください。");
        }

        [Test]
        public void RadialTMPSDF_UsesCameraScopedLabelVisibility()
        {
            string text = ReadProjectFile(TmpSdfPath);
            StringAssert.Contains("_RadialGlobal_LabelVisible", text,
                "論理Scene Viewの安全域外でTMPラベルだけを抑制するプロパティがありません。");
            StringAssert.Contains(
                "clip(OmniRadialLabelVisibleValue() - 0.5)",
                text,
                "TMPラベルの表示フラグがForwardパスでDOTS対応アクセサから参照されていません。");

            string picking = ReadProjectFile("Assets/Omni/Runtime/Sharders/RadialPickingPass.hlsl");
            StringAssert.Contains(
                "clip(OmniRadialLabelVisibleValue() - 0.5)",
                picking,
                "非表示ラベルがScene ViewのPickingへ残らないようDOTS対応アクセサで同じ判定を使う必要があります。");

            string inject = ReadProjectFile(InjectPath);
            StringAssert.Contains("_OmniRadialCamera_State.y", inject,
                "BRGラベルの安全域可視状態がカメラ共有packetへ移されていません。");
        }

#endif

        [TestCase(TmpLitGraphPath)]
        [TestCase(TmpUnlitGraphPath)]
        public void GeneratedTmpUrpGraph_UsesRadialVertexAndVisibilityContracts(string sourcePath)
        {
            string generatedPath = OmniShaderGenerator.Generate(sourcePath);
            string generated = ReadProjectFile(generatedPath);
            StringAssert.Contains("RadialKeepObjectPosition", generated,
                "TMP GraphのVertex PositionへRadial変換が注入されていません。");
            StringAssert.Contains("_RadialGlobal_UseRigidAnchor", generated,
                "TMP Graphが剛体アンカー契約を公開していません。");
            StringAssert.Contains("_RadialGlobal_LabelVisible", generated,
                "TMP Graphがカメラ単位の可視契約を公開していません。");

            string picking = ReadProjectFile("Assets/Omni/Runtime/Sharders/RadialPickingPass.hlsl");
            StringAssert.Contains(
                "clip(OmniRadialLabelVisibleValue() - 0.5)",
                picking,
                "非表示ラベルがScene ViewのPickingへ残らないよう共通アクセサを使う必要があります。");
        }

        /// <summary>
        /// TMPの頂点を保持するCustom Functionが、Material値の加算結果へゼロを掛けて
        /// Positionへ混ぜないことを保証します。未初期化値やNaNはゼロ倍でもNaNのままなので、
        /// Passごとの最適化差によってUnlitだけ頂点が消える回帰を防ぎます。
        /// </summary>
        [Test]
        public void RadialWarpNode_PositionOutput_DoesNotDependOnMaterialValueArithmetic()
        {
            string source = ReadProjectFile(
                "Assets/Omni/Runtime/Sharders/RadialWarpNode.hlsl");

            StringAssert.DoesNotContain("keepProperties", source,
                "Radialの位置出力をMaterial値の算術結果へ依存させないでください。");
            StringAssert.Contains("Out = PositionOS;", source,
                "Custom FunctionはObject空間の頂点を無条件に保持する必要があります。");
        }

        /// <summary>
        /// camera-relative投影で反転するrigid anchorのVFACEだけを元のObject描画と揃えます。
        /// TMP URP UnlitはVFACEをSDF法線へ使うため、補正がないと文字全体が透明になります。
        /// </summary>
        [Test]
        public void RadialWarpNode_RigidAnchor_RestoresShaderGraphFrontFaceMeaning()
        {
            string source = ReadProjectFile(
                "Assets/Omni/Runtime/Sharders/RadialWarpNode.hlsl");

            StringAssert.Contains(
                "#if defined(IS_FRONT_VFACE) && !defined(OMNI_RADIAL_HOOKS_DISABLED)",
                source,
                "VFACE補正をShadow/Metaへ適用しないガードが必要です。");
            StringAssert.Contains("#undef IS_FRONT_VFACE", source,
                "ShaderGraphがFaceSignを構築する前にVFACEの意味を補正する必要があります。");
            StringAssert.Contains("OmniRadialUseRigidAnchorValue() > 0.5f", source,
                "VFACE反転はrigid anchorだけへ限定する必要があります。");
            StringAssert.Contains("? ((value) ? (backValue) : (frontValue))", source,
                "rigid anchor時のfront/back入れ替えが失われています。");
        }

        [Test]
        public void SphereLabelBillboard_UnderActiveSceneViewContext_StaysNearSphere()
        {
            // 回帰対象の疑い: Scale.unityの実測で、Scene Viewの仮想論理視点
            // (SceneViewLogicalRenderContext.IsActive=true)が有効な間、直径に関わらずラベルが
            // 一箇所(~16m相当)へ収束し、大きな球(4096m超)ではラベルが完全に不可視になる。
            // Game View(IsActive=false)では同じ球列が正しく表示されるため、
            // IsActive=trueの経路だけを直接叩いて球本体の位置とラベルの位置を比較する。
            const int sphereCount = 13; // 初期直径1、倍率2で13個目の直径が4096になる。
            (Transform sphere, MeshRenderer labelRenderer) = CreateLabeledSphereChain(sphereCount);

            Component billboard = labelRenderer.GetComponent(FindBillboardType());
            Assert.That(billboard, Is.Not.Null);
            var provider = (Omni.Logical.IRenderPoseProvider)billboard;

            m_CameraObject = new GameObject("Camera");
            Camera camera = m_CameraObject.AddComponent<Camera>();
            camera.transform.position = Vector3.zero;

            Assert.IsTrue(Omni.Logical.RenderPose.TryResolve(sphere, out Omni.Logical.RenderPose spherePose),
                "球本体の位置解決に失敗しました(テスト前提が崩れています)。");
            Assert.IsTrue(spherePose.TryGetWorldPosition(out Omni.Logical.Position3 sphereWorldPosition),
                "球本体のワールド位置取得に失敗しました(テスト前提が崩れています)。");

            Omni.Logical.Position3 pivot = CreatePosition(
                camera.transform.position.x, camera.transform.position.y, camera.transform.position.z);
            var context = new Omni.Logical.SceneViewRenderContext(pivot, camera.transform.position, false);

            Assert.IsTrue(
                provider.TryGetRenderPose(camera, in context, out Omni.Logical.RenderPose labelPose),
                "Scene View論理コンテキスト有効時にTryGetLogicalRenderPoseが失敗しました。");
            Assert.IsTrue(labelPose.TryGetWorldPosition(out Omni.Logical.Position3 labelWorldPosition),
                "ラベルのワールド位置取得に失敗しました。");
            Assert.IsTrue(Omni.Logical.Position3.TryDifference(
                sphereWorldPosition, labelWorldPosition, out Omni.Logical.Vector3 sphereToLabel));
            Assert.IsTrue(Omni.Logical.Vector3.TryLength(sphereToLabel, out Omni.Logical.Scalar distance));
            Assert.IsTrue(Omni.Logical.Scalar.TryFromFloat(sphere.lossyScale.x, out Omni.Logical.Scalar diameter));
            Assert.IsTrue(distance < diameter,
                $"ラベルが球本体から{distance}m離れています(球の直径{diameter}m以内であるべき)。" +
                $"sphere={sphereWorldPosition} label={labelWorldPosition}");
        }

        private static Omni.Logical.Position3 CreatePosition(float x, float y, float z)
        {
            Assert.That(Omni.Logical.Scalar.TryFromFloat(x, out Omni.Logical.Scalar sx), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(y, out Omni.Logical.Scalar sy), Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(z, out Omni.Logical.Scalar sz), Is.True);
            return new Omni.Logical.Position3(new Omni.Logical.Vector3(sx, sy, sz));
        }

        [Test]
        public void RadialTransform_TryCreate_MatchesNaiveFloatDifference_WithoutTransform()
        {
            var cameraGo = new GameObject("Camera");
            var targetGo = new GameObject("Target");
            try
            {
                cameraGo.transform.position = new Vector3(10f, 20f, 30f);
                targetGo.transform.position = new Vector3(13f, 24f, 35f);

                Assert.IsTrue(Omni.Rendering.Radial.DrawTransform.TryCreate(
                    cameraGo.transform, targetGo.transform, out Omni.Rendering.Radial.DrawTransform result));

                Vector3 relative = DecodeRelativePosition(result);
                Vector3 expected = targetGo.transform.position - cameraGo.transform.position;
                Assert.That(relative.x, Is.EqualTo(expected.x).Within(1e-3f));
                Assert.That(relative.y, Is.EqualTo(expected.y).Within(1e-3f));
                Assert.That(relative.z, Is.EqualTo(expected.z).Within(1e-3f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(targetGo);
            }
        }

        [Test]
        public void RadialTransform_TryCreate_WithTransform_IsMorePreciseThanNaiveFloatSubtraction()
        {
            var cameraGo = new GameObject("Camera");
            var sphereRootGo = new GameObject("SphereRoot");
            try
            {
                Omni.Logical.Transform logical = sphereRootGo.AddComponent<Omni.Logical.Transform>();

                // カメラのUnity Transform.positionは、float表現可能な1e11の最近似値そのものにする
                // (演算による丸めを避けるため)。球側の論理距離はそこから正確に+10した値。
                float hugeFloat = 1.0e11f;
                Assert.IsTrue(Omni.Logical.Scalar.TryFromFloat(hugeFloat, out Omni.Logical.Scalar cameraZ));
                Assert.IsTrue(Omni.Logical.Scalar.TryFromFloat(10f, out Omni.Logical.Scalar intendedOffset));
                Assert.IsTrue(Omni.Logical.Scalar.TryAdd(
                    cameraZ, intendedOffset, out Omni.Logical.Scalar hugeDistance));

                logical.LocalPosition = new Omni.Logical.Vector3(
                    Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, hugeDistance);
                logical.SyncUnityTransform();

                cameraGo.transform.position = new Vector3(0f, 0f, hugeFloat);

                Assert.IsTrue(Omni.Rendering.Radial.DrawTransform.TryCreate(
                    cameraGo.transform, sphereRootGo.transform, out Omni.Rendering.Radial.DrawTransform result));
                Assert.IsTrue(result.PrecisionGuaranteed);

                Vector3 relative = DecodeRelativePosition(result);
                Assert.IsTrue(Omni.Logical.Scalar.TrySubtract(
                    hugeDistance, cameraZ, out Omni.Logical.Scalar expectedRelativeZ));
                Assert.IsTrue(expectedRelativeZ.TryToFloat(out float expectedRelativeZFloat));

                Assert.That(relative.z, Is.EqualTo(expectedRelativeZFloat).Within(1e-3f),
                    "LogicalTransform経由の相対位置が理論値から外れています。");

                float naiveZ = sphereRootGo.transform.position.z - cameraGo.transform.position.z;
                Assert.That(Mathf.Abs(naiveZ - expectedRelativeZFloat), Is.GreaterThan(1f),
                    "この回帰テストの前提(ナイーブなfloat減算が不正確であること)が崩れています。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(sphereRootGo);
            }
        }

        /// <summary>ワープ対象になる MeshRenderer を1つ作ります。</summary>
        private MeshRenderer CreateWarpTarget(Vector3 position, float scale)
        {
            Shader shader = Shader.Find("Omni/RadialGlobalLit");
            Assert.That(shader, Is.Not.Null, "Omni/RadialGlobalLitシェーダーが見つかりません。");
            m_SphereMaterial = new Material(shader);

            m_TargetObject = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            m_TargetObject.transform.position = position;
            m_TargetObject.transform.localScale = Vector3.one * scale;

            MeshRenderer renderer = m_TargetObject.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = m_SphereMaterial;
            return renderer;
        }

        /// <summary>剛体アンカーを指定し、1カメラ分の描画パラメータ配布を走らせます。</summary>
        private RadialCamera ApplyRigidAnchor(MeshRenderer renderer)
        {
            m_CameraObject = new GameObject("Driver");
            Camera camera = m_CameraObject.AddComponent<Camera>();
            camera.orthographic = false;
            RadialCamera driver = m_CameraObject.AddComponent<RadialCamera>();

            // RefreshTargets はタグ(OmniRadialRigidAnchor)を唯一の真実として
            // s_RigidAnchor を同期する。ここで使う Omni/RadialGlobalLit はそのタグを
            // 持たないため、SetRigidAnchorWarp を先に呼んでも MarkDirty 後の
            // RefreshTargets(=ApplyForCameraの1回目)で即座に外れてしまう。
            // 先に収集だけ済ませ(dirtyを消化させ)、そのあとで手動指定してから
            // (RefreshTargetsを再度走らせずに)書き込みだけを行う。
            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            RadialGlobalRenderSystem.SetRigidAnchorWarp(renderer, true);
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            return driver;
        }

        private static MaterialPropertyBlock ReadBlock(Renderer renderer)
        {
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            return block;
        }

        private static string ReadProjectFile(string relativePath)
        {
            string full = Path.GetFullPath(relativePath);
            Assert.IsTrue(File.Exists(full), $"{relativePath} が見つかりません。");
            return File.ReadAllText(full);
        }

        private static Vector3 DecodeRelativePosition(Omni.Rendering.Radial.DrawTransform result)
        {
            Vector3 mantissa = result.RelativePositionMantissa;
            float scale = Mathf.Pow(2f, result.RelativePositionExponent);
            return new Vector3(
                mantissa.x * scale, mantissa.y * scale, mantissa.z * scale);
        }

        private (Transform sphere, MeshRenderer labelRenderer) CreateLabeledSphere()
        {
            return CreateLabeledSphereChain(1);
        }

        /// <summary>
        /// LogicalCreateSphereで<paramref name="count"/>個の球列を生成し、
        /// 最後(最大直径)の球とそのラベルを返します。Scale.unityの大直径球を模した検証用です。
        /// </summary>
        private (Transform sphere, MeshRenderer labelRenderer) CreateLabeledSphereChain(int count)
        {
            Shader sphereShader = Shader.Find("Omni/RadialGlobalLit");
            Assert.That(sphereShader, Is.Not.Null, "Omni/RadialGlobalLitシェーダーが見つかりません。");
            m_SphereMaterial = new Material(sphereShader);

            m_Root = new GameObject("SphereLabelRigidAnchorTests Root");
            m_Root.SetActive(false);
            m_Root.AddComponent<Omni.Logical.Transform>();
            Type generatorType = OmniTestContractResolver.ResolveCreateSphereType("LogicalCreateSphere");
            Component generator = m_Root.AddComponent(generatorType);
            SetField(generator, "Material", m_SphereMaterial);
            SetField(generator, "Count", count);
            // Scale.unity(1_Origin+Logical+Radial:Black:Camera配下)と同じ初期直径1・倍率2に揃える。
            // Generator既定値(直径2^-10始まり)のままだと、countを揃えても実際のシーンと
            // 同じ直径域を再現できない。
            Assert.That(Omni.Logical.Scalar.TryParse("1", out Omni.Logical.Scalar initialDiameter), Is.True);
            Assert.That(Omni.Logical.Scalar.TryParse("1", out Omni.Logical.Scalar initialDistance), Is.True);
            Assert.That(Omni.Logical.Scalar.TryParse("2", out Omni.Logical.Scalar growthRatio), Is.True);
            SetField(generator, "InitialDiameter", (Omni.Logical.ScalarField)initialDiameter);
            SetField(generator, "InitialDistance", (Omni.Logical.ScalarField)initialDistance);
            SetField(generator, "GrowthRatio", (Omni.Logical.ScalarField)growthRatio);
            SetField(generator, "Prefab", CreateSpherePrefab());
            m_Root.SetActive(true);
            MethodInfo regenerate = generatorType.GetMethod(
                "TryRegenerateNow", BindingFlags.Public | BindingFlags.Instance) ??
                throw new MissingMethodException(generatorType.FullName, "TryRegenerateNow");
            object[] regenerateArguments = { null };
            Assert.That(
                (bool)regenerate.Invoke(generator, regenerateArguments),
                Is.True,
                regenerateArguments[0] as string);

            Assert.That(m_Root.transform.childCount, Is.EqualTo(count));
            Transform sphere = m_Root.transform.GetChild(count - 1);

            Component billboard = sphere.GetComponentInChildren(FindBillboardType(), true);
            Assert.That(billboard, Is.Not.Null, "ラベルが生成されていません。");
            MeshRenderer labelRenderer = billboard.GetComponent<MeshRenderer>();
            Assert.That(labelRenderer, Is.Not.Null);

            return (sphere, labelRenderer);
        }

        /// <summary>
        /// 生成器へ渡す球テンプレート(球本体＋Label子)を作ります。
        /// </summary>
        /// <remarks>
        /// 生成器の <c>Prefab</c> は <c>Object.Instantiate</c> の元になるだけなので、
        /// アセット化されたPrefabである必要はありません。プロジェクトへ書き込まずに済むよう、
        /// テスト内で組み立てた GameObject をそのままテンプレートとして渡します。
        /// ラベルのマテリアルは <see cref="LabelMaterialPath"/> 固定です。対数表示で実際に
        /// 頂点ワープするTMPマテリアルはこれだけで、差し替えると剛体アンカーの検証が
        /// 意味を失うためです。
        /// </remarks>
        private GameObject CreateSpherePrefab()
        {
            TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
            Material sourceLabelMaterial =
                AssetDatabase.LoadAssetAtPath<Material>(LabelMaterialPath);
            Assert.That(font, Is.Not.Null, $"テスト用フォントが見つかりません: {FontPath}");
            Assert.That(sourceLabelMaterial, Is.Not.Null,
                $"テスト用ラベルマテリアルが見つかりません: {LabelMaterialPath}");
            Material labelMaterial = OmniMaterialGenerator.Generate(sourceLabelMaterial);
            Assert.That(labelMaterial, Is.Not.Null,
                "公式URP TMP MaterialからRadial版を生成できません。");

            m_SpherePrefab = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            m_SpherePrefab.name = "Sphere";

            var labelObject = new GameObject("Label");
            labelObject.transform.SetParent(m_SpherePrefab.transform, false);
            labelObject.AddComponent(FindBillboardType());

            TextMeshPro label = labelObject.AddComponent<TextMeshPro>();
            label.alignment = TextAlignmentOptions.Center;
            label.enableAutoSizing = true;
            label.fontSizeMin = 0.01f;
            label.fontSizeMax = 4f;
            label.rectTransform.sizeDelta = new Vector2(0.8f, 0.4f);
            label.font = font;
            label.fontSharedMaterial = labelMaterial;

            return m_SpherePrefab;
        }

        /// <summary>
        /// SphereLabelBillboardの型を解決します。
        /// </summary>
        /// <remarks>
        /// SphereLabelBillboardはAssembly-CSharpに属し、テストasmdefとの循環参照を避けるため
        /// 直接参照しません(CreateSphereTests.csと同じ理由でリフレクション経由に解決します)。
        /// </remarks>
        private static Type FindBillboardType()
        {
            return Type.GetType("SphereLabelBillboard, Assembly-CSharp") ??
                throw new TypeLoadException("Assembly-CSharpにSphereLabelBillboardが見つかりません。");
        }

        private static void SetField(Component generator, string fieldName, object value)
        {
            Type type = generator.GetType();
            while (type != null)
            {
                FieldInfo field = type.GetField(
                    fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null)
                {
                    field.SetValue(generator, value);
                    return;
                }

                type = type.BaseType;
            }

            throw new MissingFieldException(generator.GetType().FullName, fieldName);
        }
    }
}
