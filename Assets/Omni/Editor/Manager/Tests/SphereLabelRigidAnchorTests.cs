using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Omni;
using Omni.Core;
using ScaleSpace;
using ScaleSpace.Render;
using TMPro;
using Unity.Mathematics;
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
            "Assets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/LiberationSansSDF.asset";
        private const string LabelMaterialPath =
            "Assets/Omni/Runtime/Sharders/RadialTMPSDF_LiberationSans.mat";
        private const string InjectPath = "Assets/Omni/Runtime/Sharders/RadialInject.hlsl";
        private const string TmpSdfPath = "Assets/Omni/Runtime/Sharders/RadialTMPSDF.shader";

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
        public void WriteRigidAnchorParameters()
        {
            {
                //アンカー(positionOS=0)が per-vertex ワープと同じ点になるテスト
                MeshRenderer renderer = CreateWarpTarget(new Vector3(0f, 0f, 1000f), 100f);
                RadialCamera driver = ApplyRigidAnchor(renderer);

                MaterialPropertyBlock block = ReadBlock(renderer);
                Assert.That(block.GetFloat("_RadialGlobal_UseRigidAnchor"), Is.EqualTo(1f),
                    "剛体アンカーのフラグが立っていません。");

                Vector3 relative = m_TargetObject.transform.position - driver.transform.position;
                RadialSettings settings = RadialSettings.FromDriver(driver);
                Assert.IsTrue(settings.TryMap(
                    new double3(relative.x, relative.y, relative.z), out double3 mapped));

                Vector3 expected = driver.transform.position +
                    new Vector3((float)mapped.x, (float)mapped.y, (float)mapped.z);
                AssertApproximately(EvaluateRigidAnchor(block, Vector3.zero), expected,
                    "剛体アンカーが per-vertex ワープの写像点と一致していません。");
            }
            {
                //圧縮が実際に効いていること(テスト前提)のテスト
                MaterialPropertyBlock block = ReadBlock(m_TargetObject.GetComponent<MeshRenderer>());
                float log2Scale = block.GetFloat("_RadialGlobal_RigidAnchorLog2Scale");
                Assert.Less(log2Scale, -1f,
                    "この距離で圧縮が効いていません。テストの前提が崩れています。");
            }
        }

        [Test]
        public void RigidAnchorIsRigid()
        {
            //局所オフセット±dがアンカー対称になるテスト。per-vertexワープは対数が凹関数なので
            //非対称になり、それを下で明示的に確認することでこのテストが空振りしないようにする。
            MeshRenderer renderer = CreateWarpTarget(new Vector3(0f, 0f, 1000f), 100f);
            RadialCamera driver = ApplyRigidAnchor(renderer);

            MaterialPropertyBlock block = ReadBlock(renderer);
            var offsetOS = new Vector3(0f, 0f, 0.5f);
            Vector3 anchor = EvaluateRigidAnchor(block, Vector3.zero);
            Vector3 plus = EvaluateRigidAnchor(block, offsetOS);
            Vector3 minus = EvaluateRigidAnchor(block, -offsetOS);

            AssertApproximately((plus + minus) * 0.5f, anchor,
                "剛体アンカーが対称になっていません。局所形状が非線形に歪んでいます。");

            {
                //前提確認: 同じ2点を per-vertex ワープすると非対称になる
                Vector3 relative = m_TargetObject.transform.position - driver.transform.position;
                Vector3 offsetWS = m_TargetObject.transform.TransformVector(offsetOS);
                RadialSettings settings = RadialSettings.FromDriver(driver);
                Assert.IsTrue(TryMapVector(settings, relative + offsetWS, out Vector3 vertexPlus));
                Assert.IsTrue(TryMapVector(settings, relative - offsetWS, out Vector3 vertexMinus));
                Assert.IsTrue(TryMapVector(settings, relative, out Vector3 vertexCenter));

                float asymmetry = Vector3.Distance((vertexPlus + vertexMinus) * 0.5f, vertexCenter);
                Assert.Greater(asymmetry, 1.0e-4f,
                    "per-vertexワープが対称になっています。この距離では剛体化の効果が測れず、" +
                    "上のアサートが常に通ってしまいます。");
            }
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
            string text = ReadProjectFile("Assets/Scripts/SphereLabelBillboard.cs");

            StringAssert.Contains("RadialGlobalRenderSystem.SetRigidAnchorWarp", text,
                "ラベルを剛体アンカー対象として登録する呼び出しがありません。");
            StringAssert.DoesNotContain("SetWarpExcluded", text,
                "ラベルをワープ対象から除外しています。除外すると剛体パラメータが書かれません。");
            StringAssert.DoesNotContain("GetComponent<RadialCamera>", text,
                "描画カメラからワープドライバを引こうとしています。シーンビューカメラに" +
                "RadialCameraは付いていないため、シーンビューでは必ずnullになりワープが走りません。");
        }

        [Test]
        public void RadialInject_RigidAnchorBranchPrecedesRadialTransform()
        {
            //剛体分岐はUseRadialTransform分岐より前に置くこと。後ろに置くと、
            //RadialTransformが有効なとき(＝通常のカメラ相対経路)に剛体分岐へ到達しない。
            string text = ReadProjectFile(InjectPath);

            int functionIndex = text.IndexOf(
                "ScaleSpaceRadialObjectToWarpedWorld", StringComparison.Ordinal);
            Assert.Greater(functionIndex, -1, "ScaleSpaceRadialObjectToWarpedWorldが見つかりません。");

            int rigidIndex = text.IndexOf(
                "_RadialGlobal_UseRigidAnchor > 0.5f", functionIndex, StringComparison.Ordinal);
            int radialTransformIndex = text.IndexOf(
                "_RadialGlobal_UseRadialTransform > 0.5f", functionIndex, StringComparison.Ordinal);

            Assert.Greater(rigidIndex, -1, "剛体アンカーの分岐がありません。");
            Assert.Greater(radialTransformIndex, -1, "RadialTransformの分岐がありません。");
            Assert.Less(rigidIndex, radialTransformIndex,
                "剛体アンカーの分岐がRadialTransformの分岐より後ろにあります。");
        }

        [Test]
        public void RadialInject_ExposesLocalScaleForSdf()
        {
            //SDFテキストのように画面上のピクセル尺度を自前で計算するシェーダーへ、
            //剛体アンカーが幾何へ掛けた倍率を渡す唯一の入口。
            string text = ReadProjectFile(InjectPath);

            StringAssert.Contains("float ScaleSpaceRadialLocalScale()", text,
                "局所倍率を返すヘルパがありません。");
            StringAssert.Contains("exp2(clamp(_RadialGlobal_RigidAnchorLog2Scale", text,
                "局所倍率がlog2から復元されていません。倍率そのものを渡すと巨大なView Scaleで" +
                "Infinityになります。");
        }

        [Test]
        public void RadialTMPSDF_CompensatesSdfScaleForRigidAnchor()
        {
            //回帰対象のバグ: pixelSizeはワープ後のpositionCS.wを見るのに、texcoord0.wはCPU側の
            //lossyScaleしか知らないため、補正しないとscaleが1/k倍に膨らむ。するとoutlineが
            //同じ倍率で太り、クアッド全体がoutlineColorで塗り潰されて文字が消える。
            string text = ReadProjectFile(TmpSdfPath);

            int compensationIndex = text.IndexOf(
                "scale *= ScaleSpaceRadialLocalScale()", StringComparison.Ordinal);
            Assert.Greater(compensationIndex, -1,
                "SDF尺度へ剛体アンカーの倍率が掛けられていません。");

            int outlineIndex = text.IndexOf("_OutlineWidth * _ScaleRatioA", StringComparison.Ordinal);
            Assert.Greater(outlineIndex, -1, "outlineの計算が見つかりません。");
            Assert.Less(compensationIndex, outlineIndex,
                "補正がoutlineの計算より後ろにあります。outlineへ補正が効かず、" +
                "クアッドが塗り潰される症状に戻ります。");
        }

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
            StringAssert.Contains("clip(_RadialGlobal_LabelVisible - 0.5)", text,
                "TMPラベルの表示フラグがForwardパスで参照されていません。");

            string picking = ReadProjectFile("Assets/Omni/Runtime/Sharders/RadialPickingPass.hlsl");
            StringAssert.Contains("clip(_RadialGlobal_LabelVisible - 0.5)", picking,
                "非表示ラベルがScene ViewのPickingへ残らないようPickingパスも同じ判定を使う必要があります。");
        }

        [Test]
        public void SphereLabelBillboard_UnderActiveSceneViewLogicalContext_StaysNearSphere()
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
            var provider = (ILogicalRenderPoseProvider)billboard;

            m_CameraObject = new GameObject("Camera");
            Camera camera = m_CameraObject.AddComponent<Camera>();
            camera.transform.position = Vector3.zero;

            Assert.IsTrue(LogicalRenderPose.TryResolve(sphere, out LogicalRenderPose spherePose),
                "球本体の位置解決に失敗しました(テスト前提が崩れています)。");
            Assert.IsTrue(spherePose.TryGetWorldPosition(out double3 sphereWorldPosition),
                "球本体のワールド位置取得に失敗しました(テスト前提が崩れています)。");

            LogicalPosition3 pivot = CreatePosition(
                camera.transform.position.x, camera.transform.position.y, camera.transform.position.z);
            var context = new SceneViewLogicalRenderContext(pivot, camera.transform.position, false);

            Assert.IsTrue(
                provider.TryGetLogicalRenderPose(camera, in context, out LogicalRenderPose labelPose),
                "Scene View論理コンテキスト有効時にTryGetLogicalRenderPoseが失敗しました。");
            Assert.IsTrue(labelPose.TryGetWorldPosition(out double3 labelWorldPosition),
                "ラベルのワールド位置取得に失敗しました。");

            double distance = math.distance(sphereWorldPosition, labelWorldPosition);
            double diameter = sphere.lossyScale.x;
            Assert.That(distance, Is.LessThan(diameter),
                $"ラベルが球本体から{distance}m離れています(球の直径{diameter}m以内であるべき)。" +
                $"sphere={sphereWorldPosition} label={labelWorldPosition}");
        }

        private static LogicalPosition3 CreatePosition(double x, double y, double z)
        {
            Assert.That(LogicalScalar.TryFromDouble(x, out LogicalScalar sx), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(y, out LogicalScalar sy), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(z, out LogicalScalar sz), Is.True);
            return new LogicalPosition3(new LogicalVector3(sx, sy, sz));
        }

        [Test]
        public void RadialTransform_TryCreate_MatchesNaiveFloatDifference_WithoutLogicalTransform()
        {
            var cameraGo = new GameObject("Camera");
            var targetGo = new GameObject("Target");
            try
            {
                cameraGo.transform.position = new Vector3(10f, 20f, 30f);
                targetGo.transform.position = new Vector3(13f, 24f, 35f);

                Assert.IsTrue(Omni.RadialTransform.TryCreate(
                    cameraGo.transform, targetGo.transform, out Omni.RadialTransform result));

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
        public void RadialTransform_TryCreate_WithLogicalTransform_IsMorePreciseThanNaiveFloatSubtraction()
        {
            var cameraGo = new GameObject("Camera");
            var sphereRootGo = new GameObject("SphereRoot");
            try
            {
                LogicalTransform logical = sphereRootGo.AddComponent<LogicalTransform>();

                // カメラのUnity Transform.positionは、float表現可能な1e11の最近似値そのものにする
                // (演算による丸めを避けるため)。球側の論理距離はそこから正確に+10した値。
                float hugeFloat = 1.0e11f;
                double sphereLogicalZ = (double)hugeFloat + 10.0;
                Assert.IsTrue(LogicalScalar.TryFromDouble(sphereLogicalZ, out LogicalScalar hugeDistance));

                logical.ExactLocalPosition = new LogicalVector3(
                    LogicalScalar.Zero, LogicalScalar.Zero, hugeDistance);
                logical.SyncUnityTransform();

                cameraGo.transform.position = new Vector3(0f, 0f, hugeFloat);

                Assert.IsTrue(Omni.RadialTransform.TryCreate(
                    cameraGo.transform, sphereRootGo.transform, out Omni.RadialTransform result));
                Assert.IsTrue(result.PrecisionGuaranteed);

                Vector3 relative = DecodeRelativePosition(result);
                double expectedRelativeZ = sphereLogicalZ - (double)hugeFloat; // 理論値、10に極めて近い

                Assert.That(relative.z, Is.EqualTo(expectedRelativeZ).Within(1e-3),
                    "LogicalTransform経由の相対位置が理論値から外れています。");

                float naiveZ = sphereRootGo.transform.position.z - cameraGo.transform.position.z;
                Assert.That(Math.Abs(naiveZ - expectedRelativeZ), Is.GreaterThan(1.0),
                    "この回帰テストの前提(ナイーブなfloat減算が不正確であること)が崩れています。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(sphereRootGo);
            }
        }

        /// <summary>
        /// RadialInject.hlsl の剛体アンカー分岐と同じ式をCPUで評価します。
        /// シェーダーをEditModeテストから走らせられないため、MPBへ実際に書かれた値を使って
        /// 式そのものを二重に持ちます。式を変えるときは両方を揃えてください。
        /// </summary>
        private static Vector3 EvaluateRigidAnchor(MaterialPropertyBlock block, Vector3 positionOS)
        {
            Vector4 row0 = block.GetVector("_RadialGlobal_RadialTransformBasisRow0");
            Vector4 row1 = block.GetVector("_RadialGlobal_RadialTransformBasisRow1");
            Vector4 row2 = block.GetVector("_RadialGlobal_RadialTransformBasisRow2");
            var mantissa = new Vector3(
                Vector3.Dot(new Vector3(row0.x, row0.y, row0.z), positionOS),
                Vector3.Dot(new Vector3(row1.x, row1.y, row1.z), positionOS),
                Vector3.Dot(new Vector3(row2.x, row2.y, row2.z), positionOS));

            float basisExponent = block.GetVector("_RadialGlobal_RadialTransformExponents").y;
            float log2Scale = block.GetFloat("_RadialGlobal_RigidAnchorLog2Scale");
            float exponent = Mathf.Clamp(basisExponent + log2Scale, -126f, 126f);

            Vector4 anchor = block.GetVector("_RadialGlobal_RigidAnchorWS");
            return new Vector3(anchor.x, anchor.y, anchor.z) + mantissa * Mathf.Pow(2f, exponent);
        }

        private static bool TryMapVector(in RadialSettings settings, Vector3 relative, out Vector3 mapped)
        {
            mapped = Vector3.zero;
            if (!settings.TryMap(new double3(relative.x, relative.y, relative.z), out double3 value))
            {
                return false;
            }

            mapped = new Vector3((float)value.x, (float)value.y, (float)value.z);
            return true;
        }

        private static void AssertApproximately(Vector3 actual, Vector3 expected, string message)
        {
            float tolerance = Mathf.Max(expected.magnitude * 1e-4f, 1e-4f);
            Assert.That(Vector3.Distance(actual, expected), Is.LessThan(tolerance),
                $"{message} actual={actual} expected={expected}");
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

            // RefreshTargets はタグ(ScaleSpaceRadialRigidAnchor)を唯一の真実として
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

        private static Vector3 DecodeRelativePosition(Omni.RadialTransform result)
        {
            Vector3 mantissa = result.RelativePositionMantissa;
            double scale = Math.Pow(2.0, result.RelativePositionExponent);
            return new Vector3(
                (float)(mantissa.x * scale), (float)(mantissa.y * scale), (float)(mantissa.z * scale));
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
            m_Root.AddComponent<LogicalTransform>();
            Type generatorType = Type.GetType("LogicalCreateSphere, Assembly-CSharp") ??
                throw new TypeLoadException("Assembly-CSharpにLogicalCreateSphereが見つかりません。");
            Component generator = m_Root.AddComponent(generatorType);
            SetField(generator, "Material", m_SphereMaterial);
            SetField(generator, "Count", count);
            // Scale.unity(1_Origin+Logical+Radial:Black:Camera配下)と同じ初期直径1・倍率2に揃える。
            // Generator既定値(直径2^-10始まり)のままだと、countを揃えても実際のシーンと
            // 同じ直径域を再現できない。
            Assert.That(LogicalScalar.TryParseExact("1", out LogicalScalar initialDiameter), Is.True);
            Assert.That(LogicalScalar.TryParseExact("1", out LogicalScalar initialDistance), Is.True);
            Assert.That(LogicalScalar.TryParseExact("2", out LogicalScalar growthRatio), Is.True);
            SetField(generator, "InitialDiameter", (LogicalScalarField)initialDiameter);
            SetField(generator, "InitialDistance", (LogicalScalarField)initialDistance);
            SetField(generator, "GrowthRatio", (LogicalScalarField)growthRatio);
            SetField(generator, "Prefab", CreateSpherePrefab());
            m_Root.SetActive(true);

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
            Material labelMaterial = AssetDatabase.LoadAssetAtPath<Material>(LabelMaterialPath);
            Assert.That(font, Is.Not.Null, $"テスト用フォントが見つかりません: {FontPath}");
            Assert.That(labelMaterial, Is.Not.Null, $"テスト用ラベルマテリアルが見つかりません: {LabelMaterialPath}");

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
