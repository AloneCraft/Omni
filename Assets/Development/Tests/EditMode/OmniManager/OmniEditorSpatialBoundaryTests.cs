using Omni.Editor.Viewport;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 境界キューブの画面投影補助ロジックを検証します。
    /// </summary>
    public sealed class OmniEditorSpatialBoundaryTests
    {
        private Color m_OriginalGridXAxisColor;
        private Color m_OriginalGridYAxisColor;
        private Color m_OriginalGridZAxisColor;

        /// <summary>
        /// Scene ViewのRepaintホットパスから正常系の同期Consoleログを出さないことを固定します。
        /// </summary>
        [Test]
        public void SceneGui_DoesNotContainPerRepaintRotationDiagnosticLog()
        {
            string source = OmniTestContractResolver.ReadProductSource(
                OmniTestContractResolver.SpatialBoundarySource,
                "class OmniEditorSpatialBoundary");

            StringAssert.DoesNotContain("[OmniRotDiag]", source);
        }

        /// <summary>
        /// グリッド軸の色はUnityの<c>SessionState</c>で永続化されるため、
        /// <c>new OmniViewState()</c>してもプロセス生存中ずっと残る同じグローバルキーを読み書きする。
        /// 退避せずに書き換えると、このテストクラスの実行が実機のScene Viewが読む「既定色」そのものを
        /// 恒久的に上書きしてしまう（実機で確認済みの不具合）。
        /// </summary>
        /// <remarks>
        /// 退避だけでは足りない。既に他の実行（別のテスト実行やライブのEditorセッション）で
        /// SessionStateが汚染済みの場合、退避した値そのものが既定値ではなくなっているため、
        /// 既定値に依存するテスト（<c>GridColors_MatchTheirPlanes</c>等）が汚染を引き継いで
        /// 失敗し続ける。<b>各テストの開始時点でコード側の既定値へ強制してから</b>実行する。
        /// </remarks>
        [SetUp]
        public void SetUp()
        {
            OmniEditorSpatialBoundary.ClearEffectiveProjectionFrames();
            OmniEditorSpatialBoundary.ClearGridBuildClaimsForTesting();
            var probe = new OmniViewState();
            m_OriginalGridXAxisColor = probe.GridXAxisColor;
            m_OriginalGridYAxisColor = probe.GridYAxisColor;
            m_OriginalGridZAxisColor = probe.GridZAxisColor;

            probe.GridXAxisColor = OmniEditorSpatialBoundary.GetDefaultGridAxisColor(0);
            probe.GridYAxisColor = OmniEditorSpatialBoundary.GetDefaultGridAxisColor(1);
            probe.GridZAxisColor = OmniEditorSpatialBoundary.GetDefaultGridAxisColor(2);
        }

        [TearDown]
        public void TearDown()
        {
            OmniEditorSpatialBoundary.ClearEffectiveProjectionFrames();
            OmniEditorSpatialBoundary.ClearGridBuildClaimsForTesting();
            var probe = new OmniViewState();
            probe.GridXAxisColor = m_OriginalGridXAxisColor;
            probe.GridYAxisColor = m_OriginalGridYAxisColor;
            probe.GridZAxisColor = m_OriginalGridZAxisColor;
        }

        [Test]
        public void BoundaryCube_ContainsAllSixFaces()
        {
            Assert.That(OmniEditorSpatialBoundary.BoundaryFaceCount, Is.EqualTo(6));
        }

        [Test]
        public void BoundaryCube_ContainsAllTwelveEdges()
        {
            Assert.That(OmniEditorSpatialBoundary.BoundaryEdgeCount, Is.EqualTo(12));
        }

        [Test]
        public void BoundaryFaces_DefaultToHiddenAndRequireExplicitViewSetting()
        {
            var state = new OmniViewState();
            bool originalSuppression = OmniEditorSpatialBoundary.SuppressBoundaryFacesForTesting;
            try
            {
                OmniEditorSpatialBoundary.SuppressBoundaryFacesForTesting = false;

                Assert.That(state.ShowSafetyBoundaryFaces, Is.False);
                Assert.That(OmniEditorSpatialBoundary.ShouldDrawBoundaryFaces(null), Is.False);
                Assert.That(OmniEditorSpatialBoundary.ShouldDrawBoundaryFaces(state), Is.False);

                state.ShowSafetyBoundaryFaces = true;
                Assert.That(OmniEditorSpatialBoundary.ShouldDrawBoundaryFaces(state), Is.True);

                OmniEditorSpatialBoundary.SuppressBoundaryFacesForTesting = true;
                Assert.That(OmniEditorSpatialBoundary.ShouldDrawBoundaryFaces(state), Is.False);
            }
            finally
            {
                OmniEditorSpatialBoundary.SuppressBoundaryFacesForTesting = originalSuppression;
            }
        }

        [Test]
        public void BoundaryFaceVertices_AreExactlyTheSameEightCornersAsBoundaryEdges()
        {
            Vector3[] faceVertices =
                OmniEditorSpatialBoundary.GetBoundaryFaceVerticesForTesting();

            Assert.That(faceVertices, Has.Length.EqualTo(24));
            var unique = new HashSet<Vector3>();
            for (int i = 0; i < faceVertices.Length; i++)
            {
                Vector3 vertex = faceVertices[i];
                Assert.That(Mathf.Abs(vertex.x), Is.EqualTo(10000.0f));
                Assert.That(Mathf.Abs(vertex.y), Is.EqualTo(10000.0f));
                Assert.That(Mathf.Abs(vertex.z), Is.EqualTo(10000.0f));
                unique.Add(vertex);
            }

            Assert.That(unique.Count, Is.EqualTo(8),
                "面は辺と同じ8隅だけを共有し、継ぎ目用の別頂点へ膨張してはいけません。");
        }

        [Test]
        public void BoundaryFaceMappedVertices_UseExactlyTheSameCpuWarpAsBoundaryEdges()
        {
            Vector3 eye = new(30000.0f, 30000.0f, 30000.0f);
            var curve = new RadialSettings(0.0f);
            Vector3[] raw = OmniEditorSpatialBoundary.GetBoundaryFaceVerticesForTesting();
            Vector3[] mapped = OmniEditorSpatialBoundary.GetMappedBoundaryFaceVerticesForTesting(
                eye, true, in curve);

            Assert.That(mapped, Has.Length.EqualTo(raw.Length));
            for (int index = 0; index < raw.Length; index++)
            {
                Vector3 expected = OmniEditorSpatialBoundary.WarpBoundaryCorner(
                    raw[index], eye, in curve);
                Assert.That(mapped[index], Is.EqualTo(expected),
                    "面と線でRadial写像を別評価してはいけません。index=" + index);
            }
        }

        /// <summary>
        /// 境界面はCPU写像済み頂点でラスタライズし、元位置を透視補正補間して
        /// fragment側でシーンと同じ対数深度を再計算する。
        /// </summary>
        [Test]
        public void BoundaryFaceShader_UsesCpuMappedRasterAndPerspectiveCorrectFragmentDepth()
        {
            const string path = "Assets/Omni/Editor/Sharders/RadialBoundaryFace.shader";
            string source = File.ReadAllText(Path.GetFullPath(path));

            StringAssert.Contains("ProjectBoundaryCameraRelative(", source);
            StringAssert.Contains(
                "float3 mappedRelative = input.positionOS.xyz - _WarpCamPos.xyz;", source);
            // 頂点のクリップだけはfarを隅まで広げた行列、SV_Depthはシーンと同じ行列を使います。
            StringAssert.Contains(
                "output.positionCS = ProjectBoundaryCameraRelative(mappedRelative, _BoundaryClipVP);",
                source);
            StringAssert.Contains("float4x4 _BoundaryClipVP;", source);
            StringAssert.Contains(
                "output.rawRelative = float4(rawRelative * weight, weight);", source);
            StringAssert.Contains(
                "float3 raw = input.rawRelative.xyz / max(input.rawRelative.w, 1.0e-30f);",
                source);
            StringAssert.Contains("RadialMapRelativeExponent(raw, 0.0f,", source);
            StringAssert.Contains(
                "ProjectBoundaryCameraRelative(mapped, _BoundaryVP)", source);
            StringAssert.DoesNotContain("_DepthVP", source);
            StringAssert.DoesNotContain("_ClipVP", source);
            StringAssert.DoesNotContain("MapBoundaryCameraRelative(", source);
            StringAssert.DoesNotContain("logicalPositionOS", source);
            StringAssert.DoesNotContain("RadialWarp(", source);
        }

        /// <summary>
        /// 面のクリップ用投影は、far平面だけを伸ばすべきです。隅がシーンのfarの外にあっても
        /// 頂点段で欠けないよう奥へ広げつつ、x/w・y/wは変えてはいけません（三角形状の欠けの回帰）。
        /// </summary>
        [Test]
        public void BuildBoundaryClipProjection_ExtendsFarPlaneWithoutChangingScreenPositions()
        {
            const float near = 1.0f;
            const float sceneFar = 10000.0f;
            const float requiredFar = 17493.0f;
            Matrix4x4 projection = Matrix4x4.Perspective(60.0f, 16.0f / 9.0f, near, sceneFar);
            Matrix4x4 clip = OmniEditorSpatialBoundary.BuildBoundaryClipProjection(
                projection, near, sceneFar, requiredFar, false);

            Vector4 point = new Vector4(3000.0f, -2000.0f, -5000.0f, 1.0f);
            Vector4 before = projection * point;
            Vector4 after = clip * point;
            Assert.That(after.x / after.w, Is.EqualTo(before.x / before.w).Within(1.0e-5f));
            Assert.That(after.y / after.w, Is.EqualTo(before.y / before.w).Within(1.0e-5f));

            // 距離17000の隅は、シーンのfar(10000)の外なので旧投影ではクリップされる。
            Vector4 corner = new Vector4(0.0f, 0.0f, -17000.0f, 1.0f);
            Assert.That((projection * corner).z / (projection * corner).w, Is.GreaterThan(1.0f));
            Vector4 cornerAfter = clip * corner;
            Assert.That(cornerAfter.z / cornerAfter.w, Is.LessThanOrEqualTo(1.0f));
        }

        [Test]
        public void BuildBoundaryClipProjection_ReturnsTheSceneProjectionWhenFarIsSufficient()
        {
            Matrix4x4 projection = Matrix4x4.Perspective(60.0f, 16.0f / 9.0f, 1.0f, 10000.0f);
            Matrix4x4 clip = OmniEditorSpatialBoundary.BuildBoundaryClipProjection(
                projection, 1.0f, 10000.0f, 5000.0f, false);

            Assert.That(clip.m22, Is.EqualTo(projection.m22));
            Assert.That(clip.m23, Is.EqualTo(projection.m23));
        }


        /// <summary>
        /// 安全域の面・辺はScene View表示専用で、ベイク（Lightmap／Reflection Probe／APV）と
        /// 照明計算の入力へ入ってはいけません。Rendererを持つ物体を作らず、LightMode付きpass
        /// （Meta・ShadowCaster・UniversalForwardなど）を持たないことで、Lightmapperや
        /// Probe用Cameraの収集対象から外します。
        /// </summary>
        [Test]
        public void BoundaryFace_IsNeverAnInputToBakingOrLighting()
        {
            {
                //面のShaderはLightMode無しの単一passだけを持ちます。
                const string path = "Assets/Omni/Editor/Sharders/RadialBoundaryFace.shader";
                string shader = File.ReadAllText(Path.GetFullPath(path));
                StringAssert.DoesNotContain("LightMode", shader);
                StringAssert.DoesNotContain("\"Meta\"", shader);
                StringAssert.DoesNotContain("ShadowCaster", shader);
            }
            {
                //描画はRendererを持つGameObjectを作らず、Scene ViewのimmediateなDrawMeshNowだけで行います。
                string source = OmniTestContractResolver.ReadProductSource(
                    OmniTestContractResolver.SpatialBoundarySource,
                    "class OmniEditorSpatialBoundary");
                StringAssert.DoesNotContain("new GameObject", source);
                StringAssert.DoesNotContain("AddComponent", source);
                StringAssert.Contains("Graphics.DrawMeshNow(mesh, Matrix4x4.identity, i);", source);
            }
        }

        [Test]
        public void BoundaryFaceShader_UsesDepthTestedNonOccludingAlphaBlend()
        {
            const string path = "Assets/Omni/Editor/Sharders/RadialBoundaryFace.shader";
            string source = File.ReadAllText(Path.GetFullPath(path));

            StringAssert.Contains("ZWrite Off", source);
            StringAssert.Contains("ZTest LEqual", source);
            StringAssert.Contains("Blend SrcAlpha OneMinusSrcAlpha", source);
            StringAssert.Contains("SV_Depth", source);
        }

        [Test]
        public void EffectiveProjectionFrame_IsSeparatedBySceneViewAndConsumedOnce()
        {
            var first = ScriptableObject.CreateInstance<SceneView>();
            var second = ScriptableObject.CreateInstance<SceneView>();
            var third = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                Matrix4x4 firstProjection = Matrix4x4.Perspective(
                    41.0f, 1.2f, 0.2f, 21000.0f);
                Matrix4x4 secondProjection = Matrix4x4.Perspective(
                    67.0f, 1.6f, 0.4f, 48000.0f);
                Matrix4x4 thirdProjection = Matrix4x4.Perspective(
                    53.0f, 1.4f, 0.3f, 33000.0f);

                OmniEditorSpatialBoundary.BeginEffectiveProjectionFrameForTesting(first);
                OmniEditorSpatialBoundary.BeginEffectiveProjectionFrameForTesting(second);
                OmniEditorSpatialBoundary.BeginEffectiveProjectionFrameForTesting(third);
                OmniEditorSpatialBoundary.RecordEffectiveProjection(
                    second.camera, secondProjection, 0.4f, 48000.0f);
                OmniEditorSpatialBoundary.RecordEffectiveProjection(
                    first.camera, firstProjection, 0.2f, 21000.0f);
                OmniEditorSpatialBoundary.RecordEffectiveProjection(
                    third.camera, thirdProjection, 0.3f, 33000.0f);

                Assert.That(OmniEditorSpatialBoundary.TryGetEffectiveProjectionForTesting(
                    first, out OmniEditorSpatialBoundary.EffectiveProjectionSnapshot firstState),
                    Is.True);
                Assert.That(firstState.Projection, Is.EqualTo(firstProjection));
                Assert.That(firstState.NearClipPlane, Is.EqualTo(0.2f));
                Assert.That(firstState.FarClipPlane, Is.EqualTo(21000.0f));
                Assert.That(OmniEditorSpatialBoundary.TryGetEffectiveProjectionForTesting(
                    second, out OmniEditorSpatialBoundary.EffectiveProjectionSnapshot secondState),
                    Is.True);
                Assert.That(secondState.Projection, Is.EqualTo(secondProjection));
                Assert.That(secondState.NearClipPlane, Is.EqualTo(0.4f));
                Assert.That(secondState.FarClipPlane, Is.EqualTo(48000.0f));
                Assert.That(OmniEditorSpatialBoundary.TryGetEffectiveProjectionForTesting(
                    third, out OmniEditorSpatialBoundary.EffectiveProjectionSnapshot thirdState),
                    Is.True);
                Assert.That(thirdState.Projection, Is.EqualTo(thirdProjection));
                Assert.That(thirdState.FarClipPlane, Is.EqualTo(33000.0f));

                OmniEditorSpatialBoundary.ConsumeEffectiveProjectionFrameForTesting(first);
                Assert.That(OmniEditorSpatialBoundary.TryGetEffectiveProjectionForTesting(
                    first, out _), Is.False);
                Assert.That(OmniEditorSpatialBoundary.TryGetEffectiveProjectionForTesting(
                    second, out _), Is.True,
                    "一つのScene Viewの消費で別Viewの投影を破棄してはいけません");
                Assert.That(OmniEditorSpatialBoundary.TryGetEffectiveProjectionForTesting(
                    third, out _), Is.True);

                OmniEditorSpatialBoundary.BeginEffectiveProjectionFrameForTesting(second);
                Assert.That(OmniEditorSpatialBoundary.TryGetEffectiveProjectionForTesting(
                    second, out _), Is.False,
                    "次のRepaint開始後に前回の確定投影を再利用してはいけません");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
                UnityEngine.Object.DestroyImmediate(third);
            }
        }

        [Test]
        public void UnityStandardGrid_IsHiddenWhenOmniGridOwnsSceneView()
        {
            var sceneView = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                sceneView.showGrid = true;

                OmniEditorSpatialBoundary.HideUnityStandardGridForTesting(sceneView);

                Assert.That(sceneView.showGrid, Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sceneView);
            }
        }

        [Test]
        public void GridBuildDispatch_AllowsOnlyRepaint()
        {
            Assert.That(
                OmniEditorSpatialBoundary.ShouldDispatchGridBuildForTesting(EventType.Layout),
                Is.False);
            Assert.That(
                OmniEditorSpatialBoundary.ShouldDispatchGridBuildForTesting(EventType.MouseMove),
                Is.False);
            Assert.That(
                OmniEditorSpatialBoundary.ShouldDispatchGridBuildForTesting(EventType.Repaint),
                Is.True);
        }

        [Test]
        public void GridBuildClaim_AllowsOnlyOneBuildPerSceneViewAndRepaintSequence()
        {
            var sceneView = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                Assert.That(
                    OmniEditorSpatialBoundary.TryClaimGridBuildForTesting(sceneView, 41UL),
                    Is.True);
                Assert.That(
                    OmniEditorSpatialBoundary.TryClaimGridBuildForTesting(sceneView, 41UL),
                    Is.False,
                    "同一Scene Viewの同一Repaintでグリッドを二重構築してはいけません");
                Assert.That(
                    OmniEditorSpatialBoundary.TryClaimGridBuildForTesting(sceneView, 42UL),
                    Is.True,
                    "次のRepaintでは新しいグリッド構築を許可する必要があります");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sceneView);
            }
        }

        [Test]
        public void GridBuildClaim_IsSeparatedBySceneView()
        {
            var first = ScriptableObject.CreateInstance<SceneView>();
            var second = ScriptableObject.CreateInstance<SceneView>();
            try
            {
                Assert.That(
                    OmniEditorSpatialBoundary.TryClaimGridBuildForTesting(first, 73UL),
                    Is.True);
                Assert.That(
                    OmniEditorSpatialBoundary.TryClaimGridBuildForTesting(second, 73UL),
                    Is.True,
                    "一つのScene Viewの構築済み状態を別Scene Viewへ共有してはいけません");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
            }
        }
        [Test]
        public void BlendBoundaryFace_MatchesStraightAlphaContract()
        {
            var scene = new Color(0.2f, 0.4f, 0.8f, 1.0f);
            var face = new Color(1.0f, 0.0f, 0.5f, 0.25f);

            Color actual = OmniEditorSpatialBoundary.BlendBoundaryFaceForTesting(scene, face);

            Assert.That(actual.r, Is.EqualTo(0.4f).Within(0.0001f));
            Assert.That(actual.g, Is.EqualTo(0.3f).Within(0.0001f));
            Assert.That(actual.b, Is.EqualTo(0.725f).Within(0.0001f));
            Assert.That(actual.a, Is.EqualTo(1.0f).Within(0.0001f));
        }

        [Test]
        public void BoundaryEdgeColor_UsesTheVaryingAxisColorWithoutBlending()
        {
            var state = new OmniViewState();

            Color xColor = OmniEditorSpatialBoundary.GetGridPlaneColor(state, 0);
            Color yColor = OmniEditorSpatialBoundary.GetGridPlaneColor(state, 1);
            Color zColor = OmniEditorSpatialBoundary.GetGridPlaneColor(state, 2);
            {
                //X方向に伸びる辺(varyingAxis=0、X-隅とX+隅をつなぐ)はX軸色そのまま
                Color edgeColor = OmniEditorSpatialBoundary.GetBoundaryEdgeColor(state, 0);
                Assert.That(edgeColor, Is.EqualTo(xColor));
            }
            {
                //Y方向に伸びる辺(varyingAxis=1、Y-隅とY+隅をつなぐ)はY軸色そのまま
                Color edgeColor = OmniEditorSpatialBoundary.GetBoundaryEdgeColor(state, 1);
                Assert.That(edgeColor, Is.EqualTo(yColor));
            }
            {
                //Z方向に伸びる辺(varyingAxis=2、Z-隅とZ+隅をつなぐ)はZ軸色そのまま
                Color edgeColor = OmniEditorSpatialBoundary.GetBoundaryEdgeColor(state, 2);
                Assert.That(edgeColor, Is.EqualTo(zColor));
            }
        }

        /// <summary>
        /// <c>BuildBoundaryViewProjection(..., flipY: false)</c>が、辺の投影
        /// （GUI座標経由でGPUクリップ空間へ戻す描画）および<see cref="Camera.WorldToScreenPoint"/>
        /// の論理スクリーン座標と一致すること、また<c>flipY: true</c>がY軸だけを正しく
        /// 反転させることを検証します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>これは「実際のScene View描画がflipYどちらを使うべきか」を証明するテストでは
        /// ありません。</b>その判断は<see cref="OmniEditorSpatialBoundary.
        /// ShouldFlipImmediateModeProjection"/>が実行時に<c>_ProjectionParams.x</c>
        /// （Unity/URP自身が現在のレンダーターゲットに対して設定する値）から行います。
        /// <c>Camera.WorldToScreenPoint</c>はCPU側の論理スクリーン座標（常にY-up・下原点）を
        /// 返すだけで、実際のレンダーターゲットのGPU側フリップ規約を考慮しないため、
        /// 地上真値にはなり得ません（この誤解が実機での不具合再発の一因でした。
        /// <c>ShouldFlipImmediateModeProjection</c>のdoc参照）。
        /// </para>
        /// <para>
        /// ここで固定しているのは、<c>BuildBoundaryViewProjection</c>という<b>純関数の意味論</b>
        /// だけです: <c>flipY=false</c>は辺の経路・論理スクリーン座標と一致し、<c>flipY=true</c>は
        /// Y成分だけを符号反転させる。この意味論が崩れると、<c>ShouldFlipImmediateModeProjection</c>
        /// が正しい値を返しても最終的な見た目は直りません。
        /// </para>
        /// </remarks>
        [Test]
        public void BuildBoundaryViewProjection_MatchesTheEdgeScreenConvention()
        {
            var cameraObject = new GameObject("BuildBoundaryViewProjectionTestCamera");
            RenderTexture targetTexture = null;
            try
            {
                Camera camera = cameraObject.AddComponent<Camera>();
                targetTexture = new RenderTexture(800, 600, 0);
                camera.targetTexture = targetTexture;
                camera.transform.position = new Vector3(3.0f, 5.0f, -8.0f);
                camera.transform.rotation = Quaternion.Euler(12.0f, -20.0f, 0.0f);
                camera.fieldOfView = 60.0f;
                camera.nearClipPlane = 0.3f;
                camera.farClipPlane = 500.0f;

                Rect guiRect = new Rect(0.0f, 0.0f, camera.pixelWidth, camera.pixelHeight);
                Matrix4x4 worldToCamera = camera.worldToCameraMatrix;
                Matrix4x4 projection = camera.projectionMatrix;
                Matrix4x4 unflippedFaceViewProjection = OmniEditorSpatialBoundary.BuildBoundaryViewProjection(
                    projection, worldToCamera, false);
                Matrix4x4 flippedFaceViewProjection = OmniEditorSpatialBoundary.BuildBoundaryViewProjection(
                    projection, worldToCamera, true);

                // カメラのローカル前方(+Z)へ、画面の上寄り/中央/下寄り/左右にずれた点を並べる。
                // 中央付近だけだと符号違いの差が0へ潰れて検出できないため、上下端寄りの点を含める。
                Vector3[] worldPoints =
                {
                    camera.transform.TransformPoint(new Vector3(0.0f, 2.5f, 20.0f)),
                    camera.transform.TransformPoint(new Vector3(0.0f, 0.0f, 20.0f)),
                    camera.transform.TransformPoint(new Vector3(0.0f, -2.5f, 20.0f)),
                    camera.transform.TransformPoint(new Vector3(3.0f, 1.5f, 20.0f)),
                    camera.transform.TransformPoint(new Vector3(-3.0f, -1.5f, 20.0f)),
                };

                foreach (Vector3 worldPoint in worldPoints)
                {
                    Vector4 homogeneousWorld = new Vector4(worldPoint.x, worldPoint.y, worldPoint.z, 1.0f);
                    Vector4 unflippedFaceClip = unflippedFaceViewProjection * homogeneousWorld;
                    float unflippedFaceNdcY = unflippedFaceClip.y / unflippedFaceClip.w;
                    Vector4 flippedFaceClip = flippedFaceViewProjection * homogeneousWorld;
                    float flippedFaceNdcY = flippedFaceClip.y / flippedFaceClip.w;

                    bool projected = OmniEditorSpatialBoundary.TryProjectPointIgnoringClipPlanes(
                        worldToCamera, projection, guiRect, worldPoint, out Vector2 gui);
                    Assert.IsTrue(projected, $"world={worldPoint}");

                    // TryCreateGpuClipVertexと同じ式でGUI座標をNDC-Yへ戻す(辺の実効反転回数=0)。
                    float edgeNdcY = 1.0f - (gui.y / guiRect.height) * 2.0f;

                    // Camera.WorldToScreenPointはCPU側の論理スクリーン座標(常にY-up・下原点)で、
                    // レンダーターゲットのGPU側フリップ規約を考慮しない。flipY=falseの意味論の
                    // 基準としてのみ使う(「実際に使うべき値」の地上真値ではない、doc参照)。
                    Vector3 screenPoint = camera.WorldToScreenPoint(worldPoint);
                    float logicalNdcY = (screenPoint.y / guiRect.height) * 2.0f - 1.0f;

                    Assert.That(unflippedFaceNdcY, Is.EqualTo(logicalNdcY).Within(0.0001f),
                        $"flipY=false face vs WorldToScreenPoint world={worldPoint}");
                    Assert.That(edgeNdcY, Is.EqualTo(logicalNdcY).Within(0.0001f),
                        $"edge vs WorldToScreenPoint world={worldPoint}");
                    Assert.That(unflippedFaceNdcY, Is.EqualTo(edgeNdcY).Within(0.0001f),
                        $"flipY=false face vs edge world={worldPoint}");

                    // flipY=trueはY成分だけを符号反転させる(x/wはflipYの影響を受けない)。
                    Assert.That(flippedFaceNdcY, Is.EqualTo(-unflippedFaceNdcY).Within(0.0001f),
                        $"flipY=true must negate Y world={worldPoint}");
                    Assert.That(flippedFaceClip.x, Is.EqualTo(unflippedFaceClip.x).Within(0.0001f),
                        $"flipY must not affect X world={worldPoint}");
                }
            }
            finally
            {
                // Cameraがtargetを参照したままRenderTextureを先に破棄すると
                // 「Releasing render texture that is set as Camera.targetTexture!」という
                // エンジン警告が出てテストが失敗扱いになるため、Camera側を先に破棄する。
                UnityEngine.Object.DestroyImmediate(cameraObject);
                if (targetTexture != null)
                {
                    UnityEngine.Object.DestroyImmediate(targetTexture);
                }
            }
        }

        [Test]
        public void AxisOverlay_UsesSixEndpointCirclesAndTwoPointRadialLines()
        {
            Assert.That(OmniEditorSpatialBoundary.AxisEndpointCount, Is.EqualTo(6));
            Assert.That(OmniEditorSpatialBoundary.ProjectedRadialLinePointCount, Is.EqualTo(2));
        }

        [Test]
        public void GridColors_MatchTheirPlanes()
        {
            Color expectedX = new Color(255.0f / 255.0f, 127.0f / 255.0f, 127.0f / 255.0f, 1.0f);
            Color expectedY = new Color(95.0f / 255.0f, 191.0f / 255.0f, 95.0f / 255.0f, 1.0f);
            Color expectedZ = new Color(127.0f / 255.0f, 127.0f / 255.0f, 255.0f / 255.0f, 1.0f);
            {
                //軸色そのものは彩度を落としたR/G/B配色（アルファ1.0でも主張しすぎないための組み合わせ）
                Assert.That(OmniEditorSpatialBoundary.GetDefaultGridAxisColor(0), Is.EqualTo(expectedX));
                Assert.That(OmniEditorSpatialBoundary.GetDefaultGridAxisColor(1), Is.EqualTo(expectedY));
                Assert.That(OmniEditorSpatialBoundary.GetDefaultGridAxisColor(2), Is.EqualTo(expectedZ));
            }
            {
                //平面色は「線の向き」ではなく「平面の法線＝固定軸」で決まる。
                //YZ(法線X) / XZ(法線Y) / XY(法線Z)。
                var state = new OmniViewState();

                Assert.That(OmniEditorSpatialBoundary.GetGridPlaneColor(state, 0),
                    Is.EqualTo(expectedX), "YZ平面はX軸色");
                Assert.That(OmniEditorSpatialBoundary.GetGridPlaneColor(state, 1),
                    Is.EqualTo(expectedY), "XZ平面はY軸色");
                Assert.That(OmniEditorSpatialBoundary.GetGridPlaneColor(state, 2),
                    Is.EqualTo(expectedZ), "XY平面はZ軸色");
            }
        }

        [Test]
        public void IsGridPlaneVisible()
        {
            {
                //stateが無いときは全平面を描く
                Assert.IsTrue(OmniEditorSpatialBoundary.IsGridPlaneVisible(null, 0));
                Assert.IsTrue(OmniEditorSpatialBoundary.IsGridPlaneVisible(null, 1));
                Assert.IsTrue(OmniEditorSpatialBoundary.IsGridPlaneVisible(null, 2));
            }
            {
                //固定軸と平面トグルの対応
                var state = new OmniViewState();
                state.GridShowPlaneYZ = false;
                state.GridShowPlaneXZ = true;
                state.GridShowPlaneXY = false;

                Assert.IsFalse(OmniEditorSpatialBoundary.IsGridPlaneVisible(state, 0));
                Assert.IsTrue(OmniEditorSpatialBoundary.IsGridPlaneVisible(state, 1));
                Assert.IsFalse(OmniEditorSpatialBoundary.IsGridPlaneVisible(state, 2));
            }
        }

        [Test]
        public void GridColors_AlphaIsTheOnlyOpacitySource()
        {
            // 専用のStrengthは廃止済み。Colorのアルファ成分がそのまま不透明度であり、
            // GetGridAxisColorは軸ごとに設定したColorをそのまま返す（上書きしない）。
            var state = new OmniViewState();
            state.GridXAxisColor = new Color(0.2f, 0.3f, 0.4f, 0.65f);
            state.GridYAxisColor = new Color(0.5f, 0.6f, 0.7f, 0.15f);

            Color x = OmniEditorSpatialBoundary.GetGridAxisColor(state, 0);
            Color y = OmniEditorSpatialBoundary.GetGridAxisColor(state, 1);

            Assert.That(x, Is.EqualTo(new Color(0.2f, 0.3f, 0.4f, 0.65f)));
            Assert.That(y, Is.EqualTo(new Color(0.5f, 0.6f, 0.7f, 0.15f)));
        }

        [Test]
        public void SharedGridScale_CoversRangeAndKeepsPrimaryTierSafe()
        {
            int maximum = OmniEditorSpatialBoundary.GetMaximumGridScaleExponent();
            Assert.That(maximum, Is.GreaterThanOrEqualTo(-4));
            Assert.That(OmniEditorSpatialBoundary.TryGetGridBaseScale(-4, out Omni.Logical.Scalar minimum), Is.True);
            Assert.That(minimum, Is.EqualTo(Scalar("0.0001")));
            Assert.That(OmniEditorSpatialBoundary.TryGetGridBaseScale(maximum, out Omni.Logical.Scalar maximumScale), Is.True);
            Omni.Logical.Scalar thousand = Scalar("1000");
            Assert.That(Omni.Logical.Scalar.TryMultiply(maximumScale, thousand, out _), Is.True);
        }

        [Test]
        public void GridScaleState_IsSharedByStandardAndRadialModes()
        {
            var state = new OmniViewState();
            int previous = state.GridScaleExponent;
            try
            {
                state.GridScaleExponent = -4;
                state.SceneViewMode = SceneViewWarpMode.Unity;
                Assert.That(state.GridScaleExponent, Is.EqualTo(-4));
                state.SceneViewMode = SceneViewWarpMode.Radial;
                Assert.That(state.GridScaleExponent, Is.EqualTo(-4));
            }
            finally
            {
                state.GridScaleExponent = previous;
            }
        }

        /// <summary>
        /// 保存設定がRadialでも、オーバーレイ非表示中の境界表示はUnity標準モードへ揃うことを
        /// 確認します。
        /// </summary>
        [Test]
        public void ResolveEffectiveMode_OnlyHiddenOrMissingSourceUsesUnityMode()
        {
            var sourceObject = new GameObject("Boundary Mode Radial Source");
            try
            {
                Camera source = sourceObject.AddComponent<Camera>();
                source.enabled = false;
                sourceObject.AddComponent<RadialCamera>();
                var state = new OmniViewState
                {
                    SceneViewMode = SceneViewWarpMode.Radial,
                    WarpCameraOverride = source,
                    ExploreFromSceneView = true,
                    OverlayHidden = true,
                };

                Assert.That(
                    OmniEditorSpatialBoundary.ResolveEffectiveModeForTesting(state),
                    Is.EqualTo(SceneViewWarpMode.Unity));

                state.OverlayHidden = false;
                Assert.That(
                    OmniEditorSpatialBoundary.ResolveEffectiveModeForTesting(state),
                    Is.EqualTo(SceneViewWarpMode.Radial));

                state.ExploreFromSceneView = false;
                Assert.That(
                    OmniEditorSpatialBoundary.ResolveEffectiveModeForTesting(state),
                    Is.EqualTo(SceneViewWarpMode.Radial),
                    "探索OFFも圧縮を維持するため、境界表示はRadialのままである必要があります。");

                state.WarpCameraOverride = null;
                Assert.That(
                    OmniEditorSpatialBoundary.ResolveEffectiveModeForTesting(state),
                    Is.EqualTo(SceneViewWarpMode.Unity));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sourceObject);
            }
        }

        [Test]
        public void EffectiveRadialCenter_UsesSelectedCameraPositionAndCurve()
        {
            GameObject gameObject=new GameObject("Effective Radial Camera Test");
            try
            {
                Camera camera=gameObject.AddComponent<Camera>();
                RadialCamera driver=gameObject.AddComponent<RadialCamera>();
                gameObject.transform.position=new Vector3(100f,200f,300f);
                driver.SetViewScale(37f);
                driver.farClip=Scalar("12345");

                OmniViewState state=new OmniViewState();
                state.UseGameCameraAsWarpCenter=true;
                state.WarpCameraOverride=camera;

                Assert.That(
                    Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                        state,null,in Omni.Logical.SceneViewRenderContext.None,
                        out Omni.Logical.Position3 floatCenter),
                    Is.True);
                Assert.That(floatCenter.Value.X,Is.EqualTo(Scalar("100")));
                Assert.That(floatCenter.Value.Y,Is.EqualTo(Scalar("200")));
                Assert.That(floatCenter.Value.Z,Is.EqualTo(Scalar("300")));

                RadialSettings curve=Omni.Logical.WarpCameraSelection.ResolveEffectiveRadialCurve(state);
                Assert.That(curve.Log2ViewScale,Is.EqualTo(Mathf.Log(37f,2f)).Within(1e-4f));
                Assert.That(curve.FarClip,Is.EqualTo(Scalar("12345")));

                Omni.Logical.Transform logical=gameObject.AddComponent<Omni.Logical.Transform>();
                Omni.Logical.Scalar logicalX = Scalar("200");
                logical.LocalPosition=new Omni.Logical.Vector3(
                    logicalX,Omni.Logical.Scalar.Zero,Omni.Logical.Scalar.Zero);

                Assert.That(
                    Omni.Logical.WarpCameraSelection.TryResolveEffectiveRadialCenter(
                        state,null,in Omni.Logical.SceneViewRenderContext.None,
                        out Omni.Logical.Position3 logicalCenter),
                    Is.True);
                Assert.That(logicalCenter.Value.X,Is.EqualTo(Scalar("200")));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
            }
        }

        [Test]
        public void TryResolveObserverModeGizmoPivot()
        {
            GameObject gameObject = new GameObject("Observer Mode Gizmo Pivot Test Camera");
            try
            {
                Camera camera = gameObject.AddComponent<Camera>();
                RadialCamera driver = gameObject.AddComponent<RadialCamera>();
                gameObject.transform.position = new Vector3(100f, 200f, 300f);

                OmniViewState state = new OmniViewState();
                state.UseGameCameraAsWarpCenter = true;
                state.WarpCameraOverride = camera;

                {
                    //観測中心の近くでも写像は Smooth Log だけ（S = 1）なので、x 方向へ 50 m の相対位置は
                    //S·log2(1 + d·M/S) = log2(1 + 50·M) に縮んで観測中心へ足されるテスト（M は表示倍率）
                    float viewScale = Mathf.Pow(2f, RadialSettings.FromDriver(driver).Log2ViewScale);
                    float expectedX = 100f + RadialSettings.RadialScale *
                        Mathf.Log(1f + 50f * viewScale / RadialSettings.RadialScale, 2f);
                    Omni.Logical.Scalar nearX = Scalar("150");
                    Omni.Logical.Scalar nearY = Scalar("200");
                    Omni.Logical.Scalar nearZ = Scalar("300");
                    var nearPivot = new Omni.Logical.Position3(new Omni.Logical.Vector3(nearX, nearY, nearZ));

                    bool ok = Omni.Logical.SceneViewViewportController.TryResolveObserverModeGizmoPivot(
                        state, null, in Omni.Logical.SceneViewRenderContext.None, in nearPivot,
                        Vector3.zero, out Vector3 unityPivot);

                    Assert.That(ok, Is.True);
                    Assert.That(unityPivot.x, Is.EqualTo(expectedX).Within(0.001f));
                    Assert.That(unityPivot.y, Is.EqualTo(200.0f).Within(0.001f));
                    Assert.That(unityPivot.z, Is.EqualTo(300.0f).Within(0.001f));
                }
                {
                    //遥か遠く(対数圧縮域、1,000,000mを超える)でも、必ず有限な値を返す
                    //テスト(ピン留めが不要になることの直接の回帰テスト)
                    Omni.Logical.Scalar farX = Scalar("5000100");
                    Omni.Logical.Scalar farY = Scalar("200");
                    Omni.Logical.Scalar farZ = Scalar("300");
                    var farPivot = new Omni.Logical.Position3(new Omni.Logical.Vector3(farX, farY, farZ));

                    bool ok = Omni.Logical.SceneViewViewportController.TryResolveObserverModeGizmoPivot(
                        state, null, in Omni.Logical.SceneViewRenderContext.None, in farPivot,
                        Vector3.zero, out Vector3 unityPivot);

                    Assert.That(ok, Is.True);
                    Assert.That(float.IsFinite(unityPivot.x), Is.True);
                    Assert.That(float.IsFinite(unityPivot.y), Is.True);
                    Assert.That(float.IsFinite(unityPivot.z), Is.True);
                    Assert.That(
                        Mathf.Abs(unityPivot.x - camera.transform.position.x), Is.LessThan(5_000_000f),
                        "対数圧縮域では、素の相対位置(500万m)よりずっと小さい値になるはず");
                }
                {
                    //自己中心モード(基準カメラ未選択)では、常にfalseを返し、既存経路への
                    //フォールスルーを許すテスト
                    var selfCenteredState = new OmniViewState();
                    selfCenteredState.UseGameCameraAsWarpCenter = false;

                    bool ok = Omni.Logical.SceneViewViewportController.TryResolveObserverModeGizmoPivot(
                        selfCenteredState, null, in Omni.Logical.SceneViewRenderContext.None,
                        in Omni.Logical.Position3.Zero, Vector3.zero, out Vector3 _);

                    Assert.That(ok, Is.False);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
            }
        }

        [Test]
        public void Overlay_RegistersOnlyOneSharedGridScaleField()
        {
            // グリッド設定はOmni Settingsオーバーレイへ移設済み。Omni Navigator
            // （旧OmniSceneOverlay）にはグリッド関連のフィールド名が一切残っていないことを確認する。
            Assert.That(OmniSettingsOverlay.GridScaleFieldName, Is.EqualTo("omni-settings-grid-scale"));
            Assert.That(typeof(OmniSceneOverlay).GetField(
                "GridScaleFieldName",
                System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic), Is.Null);
            Assert.That(typeof(OmniSceneOverlay).GetField(
                "StandardGridScaleFieldName",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic), Is.Null);
            Assert.That(typeof(OmniSceneOverlay).GetField(
                "RadialGridScaleFieldName",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic), Is.Null);
        }

        [Test]
        public void CalculateGridLodExponent()
        {
            const float min = 100.0f;
            {
                //十分空いていれば間引かない
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(200.0f, min), Is.EqualTo(0));
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(100.0f, min), Is.EqualTo(0));
            }
            {
                //間隔が10分の1になるごとに1段ずつ粗くなる（10の冪）
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(50.0f, min), Is.EqualTo(1));
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(1.0f, min), Is.EqualTo(2));
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(0.5f, min), Is.EqualTo(3));
            }
            {
                //10の冪ちょうどでは切り上げが1段余分に働かない（log10の丸め誤差対策）
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(10.0f, min), Is.EqualTo(1));
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(30.0f, min), Is.EqualTo(1));
            }
            {
                //判定不能なら間引かず可視性を優先する
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(float.NaN, min), Is.EqualTo(0));
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(0.0f, min), Is.EqualTo(0));
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(-1.0f, min), Is.EqualTo(0));
                Assert.That(OmniEditorSpatialBoundary.CalculateGridLodExponent(4.0f, 0.0f), Is.EqualTo(0));
            }
            {
                //極端に潰れても上限でクランプし、索引計算を溢れさせない
                Assert.That(
                    OmniEditorSpatialBoundary.CalculateGridLodExponent(float.Epsilon, float.MaxValue),
                    Is.EqualTo(OmniEditorSpatialBoundary.MaximumGridLodExponent));
            }
        }

        [Test]
        public void TryGetGridLineStride_ReturnsPowersOfTen()
        {
            Assert.That(OmniEditorSpatialBoundary.TryGetGridLineStride(0, out Omni.Logical.Scalar stride0), Is.True);
            Assert.That(OmniEditorSpatialBoundary.TryGetGridLineStride(1, out Omni.Logical.Scalar stride1), Is.True);
            Assert.That(OmniEditorSpatialBoundary.TryGetGridLineStride(3, out Omni.Logical.Scalar stride3), Is.True);
            Assert.That(stride0, Is.EqualTo(Scalar("1")));
            Assert.That(stride1, Is.EqualTo(Scalar("10")));
            Assert.That(stride3, Is.EqualTo(Scalar("1000")));

            Assert.That(
                OmniEditorSpatialBoundary.TryGetGridLineStride(
                    OmniEditorSpatialBoundary.MaximumGridLodExponent, out Omni.Logical.Scalar maximumStride),
                Is.True);
            Assert.That(maximumStride.IsZero, Is.False);
            Assert.That(maximumStride.IsNegative, Is.False);
        }

        [Test]
        public void TryGetGridAnchorIndex_LocksThePhaseToTheOrigin()
        {
            Omni.Logical.Scalar stride = Scalar("10");
            Assert.That(
                OmniEditorSpatialBoundary.TryGetGridAnchorIndex(
                    Scalar("71"), stride, out Omni.Logical.Scalar firstAnchor),
                Is.True);
            Assert.That(
                OmniEditorSpatialBoundary.TryGetGridAnchorIndex(
                    Scalar("76"), stride, out Omni.Logical.Scalar secondAnchor),
                Is.True);
            Assert.That(
                OmniEditorSpatialBoundary.TryGetGridAnchorIndex(
                    Scalar("-71"), stride, out Omni.Logical.Scalar negativeAnchor),
                Is.True);
            Assert.That(firstAnchor, Is.EqualTo(Scalar("70")));
            Assert.That(secondAnchor, Is.EqualTo(Scalar("80")));
            Assert.That(negativeAnchor, Is.EqualTo(Scalar("-70")));

            Assert.That(OmniEditorSpatialBoundary.TryGetGridLineStride(3, out Omni.Logical.Scalar largeStride), Is.True);
            foreach (string centerText in new[] { "0", "1", "-1", "12345", "-98765" })
            {
                Omni.Logical.Scalar center = Scalar(centerText);
                Assert.That(
                    OmniEditorSpatialBoundary.TryGetGridAnchorIndex(center, largeStride, out Omni.Logical.Scalar anchor),
                    Is.True);
                Assert.That(OmniEditorSpatialBoundary.IsGridDecadeMultiple(anchor, largeStride), Is.True);
                Assert.That(Omni.Logical.Scalar.TrySubtract(anchor, center, out Omni.Logical.Scalar difference), Is.True);
                Assert.That(Absolute(difference) <= Scalar("500"), Is.True);
            }

            Assert.That(
                OmniEditorSpatialBoundary.TryGetGridAnchorIndex(Scalar("70"), Omni.Logical.Scalar.Zero, out _),
                Is.False);
        }

        [Test]
        public void TryGetGridLevelIndexSpan_GrowsWithTheLevelSoLevelsNeverLeaveGaps()
        {
            const float ratio = 2.0f;
            Omni.Logical.Scalar planeDistance = Scalar("100");
            Assert.That(
                OmniEditorSpatialBoundary.TryGetGridLevelIndexSpan(
                    ratio, planeDistance, 0, out _),
                Is.False);

            Assert.That(
                OmniEditorSpatialBoundary.TryGetGridLevelIndexSpan(
                    ratio, planeDistance, 1, out Omni.Logical.Scalar firstSpan),
                Is.True);
            Assert.That(firstSpan, Is.EqualTo(Scalar("200")));

            Omni.Logical.Scalar previous = Omni.Logical.Scalar.Zero;
            for (int level = 1; level <= 12; level++)
            {
                Assert.That(
                    OmniEditorSpatialBoundary.TryGetGridLevelIndexSpan(
                        ratio, planeDistance, level, out Omni.Logical.Scalar span),
                    Is.True);
                Assert.That(span > previous, Is.True);
                previous = span;
            }

            Assert.That(
                OmniEditorSpatialBoundary.TryGetGridLevelIndexSpan(
                    0.0f, planeDistance, 3, out _),
                Is.False);
            Assert.That(
                OmniEditorSpatialBoundary.TryGetGridLevelIndexSpan(
                    ratio, Omni.Logical.Scalar.Zero, 3, out _),
                Is.False);
            Assert.That(
                OmniEditorSpatialBoundary.TryGetGridLevelIndexSpan(
                    float.NaN, planeDistance, 3, out _),
                Is.False);
        }

        [Test]
        public void TryFindFinestGridLevel_FallsBackWhenEveryLevelIsNumericallyBroken()
        {
            Omni.Logical.Scalar planeDistance = Scalar("100");
            Assert.That(
                OmniEditorSpatialBoundary.TryFindFinestGridLevel(
                    0.5f, planeDistance, 0, out int immediateLevel),
                Is.True);
            Assert.That(immediateLevel, Is.EqualTo(0));

            Assert.That(
                OmniEditorSpatialBoundary.TryFindFinestGridLevel(
                    1.0e7f, planeDistance, 0, out int delayedLevel),
                Is.True);
            Assert.That(delayedLevel, Is.GreaterThan(0));

            Assert.That(
                OmniEditorSpatialBoundary.TryFindFinestGridLevel(
                    float.PositiveInfinity, planeDistance, 0, out int invalidLevel),
                Is.False);
            Assert.That(invalidLevel, Is.EqualTo(OmniEditorSpatialBoundary.MaximumGridLodExponent));

            Assert.That(
                OmniEditorSpatialBoundary.TryFindFinestGridLevel(
                    2.0f, Omni.Logical.Scalar.Zero, 0, out _),
                Is.False);
        }

        [Test]
        public void IsGridDecadeMultiple_UsesIntegerIndices()
        {
            Omni.Logical.Scalar ten = Scalar("10");
            Assert.IsTrue(OmniEditorSpatialBoundary.IsGridDecadeMultiple(Omni.Logical.Scalar.Zero, ten));
            Assert.IsTrue(OmniEditorSpatialBoundary.IsGridDecadeMultiple(Scalar("-30"), ten));
            Assert.IsFalse(OmniEditorSpatialBoundary.IsGridDecadeMultiple(Scalar("5"), ten));

            Assert.That(OmniEditorSpatialBoundary.TryGetGridLineStride(25, out Omni.Logical.Scalar coarseStride), Is.True);
            Assert.That(Omni.Logical.Scalar.TryMultiply(coarseStride, Scalar("7"), out Omni.Logical.Scalar multiple), Is.True);
            Assert.That(Omni.Logical.Scalar.TryMultiply(coarseStride, Scalar("0.3"), out Omni.Logical.Scalar nonMultiple), Is.True);
            Assert.IsTrue(OmniEditorSpatialBoundary.IsGridDecadeMultiple(multiple, coarseStride));
            Assert.IsFalse(OmniEditorSpatialBoundary.IsGridDecadeMultiple(nonMultiple, coarseStride));
            Assert.IsFalse(OmniEditorSpatialBoundary.IsGridDecadeMultiple(ten, Omni.Logical.Scalar.Zero));
        }

        [Test]
        public void TryGetGridLineIndex_ThinsSymmetricallyAndWidensCoverage()
        {
            Omni.Logical.Scalar center = Scalar("70");
            Omni.Logical.Scalar unitStride = Scalar("1");
            Assert.That(OmniEditorSpatialBoundary.TryGetGridLineIndex(center, 0, unitStride, out Omni.Logical.Scalar centerLine), Is.True);
            Assert.That(OmniEditorSpatialBoundary.TryGetGridLineIndex(center, 3, unitStride, out Omni.Logical.Scalar positiveLine), Is.True);
            Assert.That(OmniEditorSpatialBoundary.TryGetGridLineIndex(center, -3, unitStride, out Omni.Logical.Scalar negativeLine), Is.True);
            Assert.That(centerLine, Is.EqualTo(Scalar("70")));
            Assert.That(positiveLine, Is.EqualTo(Scalar("73")));
            Assert.That(negativeLine, Is.EqualTo(Scalar("67")));

            Omni.Logical.Scalar thinnedStride = Scalar("10");
            var indices = new List<Omni.Logical.Scalar>();
            for (int ordinal = -3; ordinal <= 3; ordinal++)
            {
                Assert.That(
                    OmniEditorSpatialBoundary.TryGetGridLineIndex(
                        center, ordinal, thinnedStride, out Omni.Logical.Scalar index),
                    Is.True);
                indices.Add(index);
            }

            CollectionAssert.AreEqual(
                new[] { Scalar("40"), Scalar("50"), Scalar("60"), Scalar("70"), Scalar("80"), Scalar("90"), Scalar("100") },
                indices);

            Omni.Logical.Scalar wideStride = Scalar("1000");
            Assert.That(
                OmniEditorSpatialBoundary.TryGetGridLineIndex(
                    Omni.Logical.Scalar.Zero, 100, wideStride, out Omni.Logical.Scalar farPositive),
                Is.True);
            Assert.That(
                OmniEditorSpatialBoundary.TryGetGridLineIndex(
                    Omni.Logical.Scalar.Zero, -100, wideStride, out Omni.Logical.Scalar farNegative),
                Is.True);
            Assert.That(farPositive, Is.EqualTo(Scalar("100000")));
            Assert.That(farNegative, Is.EqualTo(Scalar("-100000")));
        }

        [Test]
        public void TryClipParameterizedLineToRect_KeepsInfiniteLinesWithoutTruncation()
        {
            var rect = new Rect(0.0f, 0.0f, 100.0f, 100.0f);
            {
                bool clipped = OmniEditorSpatialBoundary.TryClipParameterizedLineToRect(
                    rect, new Vector2(50.0f, 50.0f), Vector2.right,
                    0.0f, float.PositiveInfinity, out float enter, out float exit);
                Assert.That(clipped, Is.True);
                Assert.That(enter, Is.EqualTo(0.0f).Within(0.000001f));
                Assert.That(exit, Is.EqualTo(50.0f).Within(0.000001f));
            }
            {
                bool clipped = OmniEditorSpatialBoundary.TryClipParameterizedLineToRect(
                    rect, new Vector2(50.0f, 50.0f), Vector2.up,
                    float.NegativeInfinity, float.PositiveInfinity, out float enter, out float exit);
                Assert.That(clipped, Is.True);
                Assert.That(enter, Is.EqualTo(-50.0f).Within(0.000001f));
                Assert.That(exit, Is.EqualTo(50.0f).Within(0.000001f));
            }
            {
                bool clipped = OmniEditorSpatialBoundary.TryClipParameterizedLineToRect(
                    rect, new Vector2(-10.0f, 50.0f), Vector2.left,
                    0.0f, float.PositiveInfinity, out _, out _);
                Assert.That(clipped, Is.False);
            }
        }
        [Test]
        public void AnalyticBasePixelSpacing_DoesNotDependOnCameraRotation()
        {
            var testCamera = new GameObject("AnalyticBasePixelSpacingTestCamera").AddComponent<Camera>();
            try
            {
                testCamera.fieldOfView = 60.0f;
                testCamera.orthographic = false;
                testCamera.pixelRect = new Rect(0.0f, 0.0f, 800.0f, 600.0f);
                Omni.Logical.Scalar planeDistance = Scalar("250");

                testCamera.transform.rotation = Quaternion.identity;
                bool measuredA = OmniEditorSpatialBoundary.TryGetAnalyticBasePixelSpacing(
                    testCamera, planeDistance, out float spacingA);

                testCamera.transform.rotation = Quaternion.Euler(2.14f, 339.2f, -1.64f);
                bool measuredB = OmniEditorSpatialBoundary.TryGetAnalyticBasePixelSpacing(
                    testCamera, planeDistance, out float spacingB);

                testCamera.transform.rotation = Quaternion.Euler(0.0f, 331.0f, 0.0f);
                bool measuredC = OmniEditorSpatialBoundary.TryGetAnalyticBasePixelSpacing(
                    testCamera, planeDistance, out float spacingC);

                Assert.That(measuredA, Is.True);
                Assert.That(measuredB, Is.True);
                Assert.That(measuredC, Is.True);
                Assert.That(spacingB, Is.EqualTo(spacingA).Within(0.0001f));
                Assert.That(spacingC, Is.EqualTo(spacingA).Within(0.0001f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(testCamera.gameObject);
            }
        }

        [Test]
        public void AnalyticBasePixelSpacing_GrowsAsThePlaneGetsCloser()
        {
            var testCamera = new GameObject("AnalyticBasePixelSpacingDistanceTestCamera").AddComponent<Camera>();
            try
            {
                testCamera.fieldOfView = 60.0f;
                testCamera.orthographic = false;
                testCamera.pixelRect = new Rect(0.0f, 0.0f, 800.0f, 600.0f);

                bool measuredFar = OmniEditorSpatialBoundary.TryGetAnalyticBasePixelSpacing(
                    testCamera, Scalar("200"), out float spacingFar);
                bool measuredNear = OmniEditorSpatialBoundary.TryGetAnalyticBasePixelSpacing(
                    testCamera, Scalar("100"), out float spacingNear);

                Assert.That(measuredFar, Is.True);
                Assert.That(measuredNear, Is.True);
                Assert.That(spacingNear, Is.EqualTo(spacingFar * 2.0f).Within(0.01f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(testCamera.gameObject);
            }
        }

        [Test]
        public void AnalyticBasePixelSpacing_RejectsInvalidDistance()
        {
            var testCamera = new GameObject("AnalyticBasePixelSpacingInvalidTestCamera").AddComponent<Camera>();
            try
            {
                testCamera.fieldOfView = 60.0f;
                testCamera.pixelRect = new Rect(0.0f, 0.0f, 800.0f, 600.0f);

                Assert.That(
                    OmniEditorSpatialBoundary.TryGetAnalyticBasePixelSpacing(
                        null, Scalar("100"), out _),
                    Is.False, "カメラ無しは拒否する");
                Assert.That(
                    OmniEditorSpatialBoundary.TryGetAnalyticBasePixelSpacing(
                        testCamera, Omni.Logical.Scalar.Zero, out _),
                    Is.False, "距離0は拒否する");
                Assert.That(
                    OmniEditorSpatialBoundary.TryGetAnalyticBasePixelSpacing(
                        testCamera, Scalar("-1"), out _),
                    Is.False, "負の論理距離は拒否する");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(testCamera.gameObject);
            }
        }
        [Test]
        public void GridCameraPosition_UsesOnlyTheSceneViewPhysicalPosition()
        {
            var unityPosition = new Vector3(123.25f, -456.5f, 789.75f);

            bool converted = OmniEditorSpatialBoundary.TryCreateGridCameraPosition(
                unityPosition, out Omni.Logical.Position3 logicalPosition);

            Assert.That(converted, Is.True);
            Assert.That(logicalPosition.TryToFloat3(out float3 renderPosition), Is.True);
            Assert.That(renderPosition.x, Is.EqualTo(unityPosition.x));
            Assert.That(renderPosition.y, Is.EqualTo(unityPosition.y));
            Assert.That(renderPosition.z, Is.EqualTo(unityPosition.z));
        }

        [Test]
        public void CameraLocalInfiniteLine_RemainsFiniteAtMaximum()
        {
            var cameraPosition = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                Omni.Logical.Scalar.MaxValue, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero));

            bool created = OmniEditorSpatialBoundary.TryCreateCameraLocalLine(
                cameraPosition,
                0,
                1,
                Omni.Logical.Scalar.Zero,
                2,
                out Omni.Logical.Position3 start,
                out Omni.Logical.Position3 end);

            Assert.That(created, Is.True);
            Assert.That(Omni.Logical.Position3.TryDifference(end, start, out Omni.Logical.Vector3 difference), Is.True);
            Assert.That(Absolute(difference.X), Is.EqualTo(Omni.Logical.Scalar.One));
        }
        [Test]
        public void Limit_EqualsScalarMaximum()
        {
            Assert.That(OmniEditorSpatialBoundary.Limit, Is.EqualTo(Omni.Logical.Scalar.MaxValue));
        }

        [Test]
        public void TryMapPoint_OppositeLimitsAndHugeViewScale_FailsAtFloatBoundary()
        {
            Assert.That(Omni.Logical.Scalar.TryNegate(
                OmniEditorSpatialBoundary.Limit, out Omni.Logical.Scalar negativeLimit), Is.True);
            var point = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                OmniEditorSpatialBoundary.Limit,
                Omni.Logical.Scalar.Zero,
                Omni.Logical.Scalar.Zero));
            var camera = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                negativeLimit,
                Omni.Logical.Scalar.Zero,
                Omni.Logical.Scalar.Zero));
            var curve = new RadialSettings(float.MaxValue / 20.0f);

            bool mapped = OmniEditorSpatialBoundary.TryMapPoint(
                point, camera, Vector3.zero, curve, out Vector3 result);

            Assert.That(mapped, Is.False);
            Assert.That(result, Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void ClipSegmentToFrontHemisphere_CrossingCameraPlane_RemainsFiniteAndInFront()
        {
            Vector3 a = new Vector3(0.0f, 0.0f, 1.0f);
            Vector3 b = new Vector3(0.0f, 0.0f, -1.0f);

            bool clipped = OmniEditorSpatialBoundary.TryClipSegmentToFrontHemisphere(
                Matrix4x4.identity, a, b, out Vector3 clippedA, out Vector3 clippedB);

            Assert.That(clipped, Is.True);
            Assert.That(clippedA.z, Is.LessThanOrEqualTo(-0.000099f));
            Assert.That(clippedB.z, Is.EqualTo(-1.0f).Within(0.000001f));
            Assert.That(float.IsFinite(clippedA.x), Is.True);
            Assert.That(float.IsFinite(clippedA.y), Is.True);
            Assert.That(float.IsFinite(clippedA.z), Is.True);
        }

        [Test]
        public void PlaneVanishingLine_IsTheHorizonOfThePlane()
        {
            Matrix4x4 projection = Matrix4x4.Perspective(60.0f, 1.0f, 0.1f, 1000.0f);
            var rect = new Rect(0.0f, 0.0f, 100.0f, 100.0f);
            Assert.IsTrue(OmniEditorSpatialBoundary.TryGetPlaneVanishingClipLine(
                projection, Vector3.up, out Vector3 horizontalLine));
            Assert.IsTrue(OmniEditorSpatialBoundary.TryClipClipSpaceLineToRect(
                rect, horizontalLine, out Vector2 horizontalA, out Vector2 horizontalB));
            Assert.That(horizontalA.y, Is.EqualTo(50.0f).Within(0.001f));
            Assert.That(horizontalB.y, Is.EqualTo(50.0f).Within(0.001f));
            Assert.That(Mathf.Abs(horizontalA.x - horizontalB.x), Is.EqualTo(100.0f).Within(0.001f));

            Assert.IsTrue(OmniEditorSpatialBoundary.TryGetPlaneVanishingClipLine(
                projection, Vector3.forward, out Vector3 faceOnLine));
            Assert.IsFalse(OmniEditorSpatialBoundary.TryClipClipSpaceLineToRect(
                rect, faceOnLine, out _, out _));

            Matrix4x4 ortho = Matrix4x4.Ortho(-1.0f, 1.0f, -1.0f, 1.0f, 0.1f, 1000.0f);
            // 平行投影には有限な消失線が存在しないため、GUI境界へ渡さず失敗として扱う。
            Assert.IsFalse(OmniEditorSpatialBoundary.TryGetPlaneVanishingClipLine(
                ortho, Vector3.up, out _));
            Assert.IsFalse(OmniEditorSpatialBoundary.TryGetPlaneVanishingClipLine(
                projection, Vector3.zero, out _));
        }

        [Test]
        public void PlaneVanishingLine_PassesThroughTheVanishingPointsOfInPlaneDirections()
        {
            Matrix4x4 projection = Matrix4x4.Perspective(60.0f, 1.0f, 0.1f, 1000.0f);
            var rect = new Rect(0.0f, 0.0f, 100.0f, 100.0f);
            Vector3 normal = new Vector3(0.0f, 2.0f, 1.0f);

            Assert.IsTrue(OmniEditorSpatialBoundary.TryGetPlaneVanishingClipLine(
                projection, normal, out Vector3 clipLine));
            Assert.IsTrue(OmniEditorSpatialBoundary.TryClipClipSpaceLineToRect(
                rect, clipLine, out Vector2 a, out Vector2 b));

            Vector2 first = ProjectVanishingPoint(projection, rect, new Vector3(0.0f, 1.0f, -2.0f));
            Vector2 second = ProjectVanishingPoint(projection, rect, new Vector3(1.0f, 1.0f, -2.0f));
            Assert.That(Cross(b - a, first - a), Is.EqualTo(0.0f).Within(0.05f));
            Assert.That(Cross(b - a, second - a), Is.EqualTo(0.0f).Within(0.05f));
        }

        /// <summary>方向ベクトル（無限遠点）をGUI座標の消失点へ投影します。</summary>
        private static Vector2 ProjectVanishingPoint(
            Matrix4x4 projection, Rect guiRect, Vector3 direction)
        {
            float x = (projection.m00 * direction.x) + (projection.m01 * direction.y) +
                (projection.m02 * direction.z);
            float y = (projection.m10 * direction.x) + (projection.m11 * direction.y) +
                (projection.m12 * direction.z);
            float w = (projection.m30 * direction.x) + (projection.m31 * direction.y) +
                (projection.m32 * direction.z);
            Assert.That(Mathf.Abs(w), Is.GreaterThan(0.000001f));
            return new Vector2(
                guiRect.xMin + (((x / w) + 1.0f) * 0.5f * guiRect.width),
                guiRect.yMin + ((1.0f - (((y / w) + 1.0f) * 0.5f)) * guiRect.height));
        }

        /// <summary>2Dの外積。0なら3点が同一直線上にあります。</summary>
        private static float Cross(Vector2 left, Vector2 right)
        {
            return (left.x * right.y) - (left.y * right.x);
        }

        [Test]
        public void TryGetGridLineHalfLengthIndex_NeverExceedsTheLevelRadius()
        {
            foreach ((string spanText, string offsetText) in new[]
                { ("10", "0"), ("10", "6"), ("10", "10"), ("1000", "999"), ("0.5", "0.3") })
            {
                Omni.Logical.Scalar span = Scalar(spanText);
                Omni.Logical.Scalar offset = Scalar(offsetText);
                Assert.That(
                    OmniEditorSpatialBoundary.TryGetGridLineHalfLengthIndex(
                        span, offset, out Omni.Logical.Scalar halfLength),
                    Is.True);
                Assert.That(halfLength.IsNegative, Is.False);
                Assert.That(halfLength <= span, Is.True);
            }

            Assert.That(
                OmniEditorSpatialBoundary.TryGetGridLineHalfLengthIndex(
                    Scalar("10"), Scalar("10"), out Omni.Logical.Scalar rimLength),
                Is.True);
            Assert.That(rimLength, Is.EqualTo(Omni.Logical.Scalar.Zero));
            Assert.That(
                OmniEditorSpatialBoundary.TryGetGridLineHalfLengthIndex(
                    Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero, out _),
                Is.False);
            Assert.That(
                OmniEditorSpatialBoundary.TryGetGridLineHalfLengthIndex(
                    Scalar("10"), Scalar("11"), out _),
                Is.False);
            Assert.That(
                OmniEditorSpatialBoundary.TryGetGridLineHalfLengthIndex(
                    Scalar("10"), Scalar("-11"), out _),
                Is.False);
        }

        [Test]
        public void GridRebuildMath_CompletesWithinSceneViewInteractionBudget()
        {
            Omni.Logical.Scalar span = Scalar("100");
            Omni.Logical.Scalar planeDistance = Scalar("100");
            var offsets = new Omni.Logical.Scalar[201];
            for (int line = -100; line <= 100; line++)
            {
                Assert.That(Omni.Logical.Scalar.TryFromFloat(Math.Abs(line), out offsets[line + 100]), Is.True);
            }

            var stopwatch = Stopwatch.StartNew();

            // 1回の再構築で描き得る6線族×201本と、全LOD探索を模擬します。
            // 汎用LogicalScalar.TrySqrt/TryDivideを使っていた旧経路は、ここで数十万回の
            // Newton-Raphson反復を行いSceneView.Repaintを10秒以上占有していました。
            for (int family = 0; family < 6; family++)
            {
                for (int line = -100; line <= 100; line++)
                {
                    Assert.That(
                        OmniEditorSpatialBoundary.TryGetGridLineHalfLengthIndex(
                            span, offsets[line + 100], out Omni.Logical.Scalar halfLength),
                        Is.True);
                    Assert.That(halfLength <= span, Is.True);
                }

                for (int level = 0; level <= OmniEditorSpatialBoundary.MaximumGridLodExponent; level++)
                {
                    OmniEditorSpatialBoundary.TryGetGridLevelIndexSpan(
                        2.0f, planeDistance, level, out _);
                }
            }

            for (int i = 0; i < 1000; i++)
            {
                Assert.That(OmniEditorSpatialBoundary.GetMaximumGridScaleExponent(), Is.GreaterThanOrEqualTo(-4));
            }

            stopwatch.Stop();
            Assert.That(stopwatch.ElapsedMilliseconds, Is.LessThan(5000),
                "1回分のグリッド再構築数学がSceneViewのbusyダイアログ閾値へ近づいています。");
        }

        [Test]
        public void TryGetGridLineHalfLengthIndex_PreservesExactPythagoreanResult()
        {
            Assert.That(
                OmniEditorSpatialBoundary.TryGetGridLineHalfLengthIndex(
                    Scalar("10"), Scalar("6"), out Omni.Logical.Scalar halfLength),
                Is.True);
            Assert.That(halfLength, Is.EqualTo(Scalar("8")));
        }

        [Test]
        public void TryCreateBoundedCameraLocalLine_ReturnsSymmetricFinitePoints()
        {
            Omni.Logical.Scalar cameraX = Scalar("100");
            var cameraPosition = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                cameraX, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero));
            Omni.Logical.Scalar halfLength = Scalar("5");
            Omni.Logical.Scalar coordinateValue = Scalar("7");

            bool created = OmniEditorSpatialBoundary.TryCreateBoundedCameraLocalLine(
                cameraPosition, 0, 1, coordinateValue, 2, Omni.Logical.Scalar.Zero, halfLength,
                out Omni.Logical.Position3 start, out Omni.Logical.Position3 end);

            Assert.That(created, Is.True);
            Assert.That(start.Value.X, Is.EqualTo(Scalar("95")));
            Assert.That(end.Value.X, Is.EqualTo(Scalar("105")));
            Assert.That(start.Value.Y, Is.EqualTo(Scalar("7")));
            Assert.That(end.Value.Y, Is.EqualTo(Scalar("7")));
            Assert.That(start.Value.Z, Is.EqualTo(Omni.Logical.Scalar.Zero));
            Assert.That(end.Value.Z, Is.EqualTo(Omni.Logical.Scalar.Zero));
        }

        [Test]
        public void TryClipCameraSegmentToFrontHemisphere_UsesFloatGuiBoundary()
        {
            Assert.That(
                OmniEditorSpatialBoundary.TryClipCameraSegmentToFrontHemisphere(
                    new Vector3(0.0f, 0.0f, 1.0f), new Vector3(1.0f, 0.0f, 2.0f), out _, out _),
                Is.False);

            Assert.That(
                OmniEditorSpatialBoundary.TryClipCameraSegmentToFrontHemisphere(
                    new Vector3(0.0f, 0.0f, 1.0f), new Vector3(0.0f, 0.0f, -1.0f),
                    out Vector3 clippedA, out Vector3 clippedB),
                Is.True);
            Assert.That(clippedA.z, Is.LessThanOrEqualTo(-0.000099f));
            Assert.That(clippedB.z, Is.EqualTo(-1.0f).Within(0.000001f));
            Assert.That(float.IsFinite(clippedA.x), Is.True);
            Assert.That(float.IsFinite(clippedA.y), Is.True);
            Assert.That(float.IsFinite(clippedA.z), Is.True);

            Assert.That(
                OmniEditorSpatialBoundary.TryClipCameraSegmentToFrontHemisphere(
                    new Vector3(0.0f, 0.0f, -1.0f), new Vector3(0.0f, 0.0f, -2.0f),
                    out clippedA, out clippedB),
                Is.True);
            Assert.That(clippedA, Is.EqualTo(new Vector3(0.0f, 0.0f, -1.0f)));
            Assert.That(clippedB, Is.EqualTo(new Vector3(0.0f, 0.0f, -2.0f)));
        }
        [Test]
        public void ClipSegmentToFrontHemisphere_BehindCamera_ReturnsFalse()
        {
            bool clipped = OmniEditorSpatialBoundary.TryClipSegmentToFrontHemisphere(
                Matrix4x4.identity,
                new Vector3(0.0f, 0.0f, 1.0f),
                new Vector3(1.0f, 0.0f, 2.0f),
                out _,
                out _);

            Assert.That(clipped, Is.False);
        }

        [Test]
        public void ProjectPointIgnoringClipPlanes_DoesNotApplyNearOrFarRange()
        {
            Matrix4x4 projection = Matrix4x4.Perspective(60.0f, 1.0f, 0.1f, 10.0f);
            Rect guiRect = new Rect(0.0f, 0.0f, 100.0f, 100.0f);

            bool beforeNear = OmniEditorSpatialBoundary.TryProjectPointIgnoringClipPlanes(
                Matrix4x4.identity,
                projection,
                guiRect,
                new Vector3(0.0f, 0.0f, -0.01f),
                out Vector2 nearPoint);
            bool beyondFar = OmniEditorSpatialBoundary.TryProjectPointIgnoringClipPlanes(
                Matrix4x4.identity,
                projection,
                guiRect,
                new Vector3(0.0f, 0.0f, -1000.0f),
                out Vector2 farPoint);

            Assert.That(beforeNear, Is.True);
            Assert.That(beyondFar, Is.True);
            Assert.That(nearPoint.x, Is.EqualTo(50.0f).Within(0.000001f));
            Assert.That(nearPoint.y, Is.EqualTo(50.0f).Within(0.000001f));
            Assert.That(farPoint.x, Is.EqualTo(50.0f).Within(0.000001f));
            Assert.That(farPoint.y, Is.EqualTo(50.0f).Within(0.000001f));
        }

        [Test]
        public void ClipGuiSegmentToRect_CrossingViewport_ClipsOnlyToGuiBounds()
        {
            Vector2 a = new Vector2(-10.0f, 50.0f);
            Vector2 b = new Vector2(110.0f, 50.0f);

            bool clipped = OmniEditorSpatialBoundary.TryClipGuiSegmentToRect(
                new Rect(0.0f, 0.0f, 100.0f, 100.0f), ref a, ref b);

            Assert.That(clipped, Is.True);
            Assert.That(a.x, Is.EqualTo(0.0f).Within(0.000001f));
            Assert.That(b.x, Is.EqualTo(100.0f).Within(0.000001f));
            Assert.That(a.y, Is.EqualTo(50.0f).Within(0.000001f));
            Assert.That(b.y, Is.EqualTo(50.0f).Within(0.000001f));
        }

        [Test]
        public void ClipGuiSegmentToRect_OutsideParallelSegment_ReturnsFalse()
        {
            Vector2 a = new Vector2(-10.0f, -5.0f);
            Vector2 b = new Vector2(110.0f, -5.0f);

            bool clipped = OmniEditorSpatialBoundary.TryClipGuiSegmentToRect(
                new Rect(0.0f, 0.0f, 100.0f, 100.0f), ref a, ref b);

            Assert.That(clipped, Is.False);
        }

        [Test]
        public void SegmentRectInterval_AndCenterDepthOcclusion_UseScreenSpaceFrontOrdering()
        {
            bool intersects = OmniEditorSpatialBoundary.TryGetSegmentRectInterval(
                new Rect(25.0f, 25.0f, 50.0f, 50.0f),
                new Vector2(0.0f, 50.0f), new Vector2(100.0f, 50.0f),
                out float enter, out float exit);

            Assert.That(intersects, Is.True);
            Assert.That(enter, Is.EqualTo(0.25f).Within(0.000001f));
            Assert.That(exit, Is.EqualTo(0.75f).Within(0.000001f));
            Assert.That(OmniEditorSpatialBoundary.IsOccluderInFront(5.0f, 10.0f), Is.True);
            Assert.That(OmniEditorSpatialBoundary.IsOccluderInFront(10.0f, 5.0f), Is.False);
            Assert.That(OmniEditorSpatialBoundary.IsOccluderInFront(float.NaN, 5.0f), Is.False);
        }

        [Test]
        public void OverlayColor_OccludedRegionUsesFixedHalfAlpha()
        {
            Color source = new Color(0.2f, 0.4f, 0.6f, 0.8f);

            Assert.That(OmniEditorSpatialBoundary.GetOverlayColor(source, false), Is.EqualTo(source));
            Assert.That(OmniEditorSpatialBoundary.GetOverlayColor(source, true),
                Is.EqualTo(new Color(0.2f, 0.4f, 0.6f, 0.4f)));
        }
        [Test]
        public void InfiniteLine_BothFiniteEndpointsBehindCamera_ExtendsIntoFrontHemisphere()
        {
            Matrix4x4 projection = Matrix4x4.Perspective(60.0f, 1.0f, 0.1f, 10.0f);
            Rect guiRect = new Rect(0.0f, 0.0f, 100.0f, 100.0f);
            Vector3 finiteA = new Vector3(0.0f, 0.0f, 1.0f);
            Vector3 finiteB = new Vector3(0.1f, 0.0f, 2.0f);

            Assert.That(OmniEditorSpatialBoundary.TryClipSegmentToFrontHemisphere(
                Matrix4x4.identity, finiteA, finiteB, out _, out _), Is.False);

            bool projected = OmniEditorSpatialBoundary.TryProjectInfiniteLineIgnoringClipPlanes(
                Matrix4x4.identity,
                projection,
                guiRect,
                finiteA,
                finiteB,
                out Vector2 guiA,
                out Vector2 guiB,
                out float depthA,
                out float depthB);

            Assert.That(projected, Is.True);
            Assert.That(depthA, Is.GreaterThan(0.0f));
            Assert.That(depthB, Is.GreaterThan(0.0f));
            Assert.That(float.IsFinite(guiA.x) && float.IsFinite(guiA.y), Is.True);
            Assert.That(float.IsFinite(guiB.x) && float.IsFinite(guiB.y), Is.True);
            Assert.That((guiA - guiB).sqrMagnitude, Is.GreaterThan(0.000001f));
        }

        [Test]
        public void InfiniteLine_ParallelAndEntirelyBehindCamera_ReturnsFalse()
        {
            bool projected = OmniEditorSpatialBoundary.TryProjectInfiniteLineIgnoringClipPlanes(
                Matrix4x4.identity,
                Matrix4x4.Perspective(60.0f, 1.0f, 0.1f, 10.0f),
                new Rect(0.0f, 0.0f, 100.0f, 100.0f),
                new Vector3(0.0f, 0.0f, 1.0f),
                new Vector3(1.0f, 0.0f, 1.0f),
                out _,
                out _,
                out _,
                out _);

            Assert.That(projected, Is.False);
        }

        [Test]
        public void ShouldLockGizmo()
        {
            var target = new GameObject("Lock gizmo test");
            try
            {
                Omni.Logical.Transform logical = target.AddComponent<Omni.Logical.Transform>();
                {
                    //安全域内はロックしないことのテスト
                    logical.LocalPosition = Vector("1234.5", "0", "0");
                    logical.SyncUnityTransform();

                    Assert.That(
                        OmniEditorSpatialBoundary.ShouldLockGizmo(target, SceneViewWarpMode.Unity),
                        Is.False);
                }
                {
                    //安全域外の対象はモードによらずロックすることのテスト。
                    //Unity Transformには精度を落とした実値（またはプレースホルダ）が入るため、
                    //値ベースの判定では「安全域内」に見えかねず、最も守るべき対象が
                    //素通りしないよう、フラグで判定する。
                    logical.LocalPosition = Vector("12289.5", "0", "0");
                    logical.SyncUnityTransform();
                    Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.True);

                    Assert.That(
                        OmniEditorSpatialBoundary.ShouldLockGizmo(target, SceneViewWarpMode.Unity),
                        Is.True);
                    Assert.That(
                        OmniEditorSpatialBoundary.ShouldLockGizmo(target, SceneViewWarpMode.Radial),
                        Is.True);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void ShouldHideInSceneView()
        {
            var target = new GameObject("Hide in scene view test");
            try
            {
                Omni.Logical.Transform logical = target.AddComponent<Omni.Logical.Transform>();
                {
                    //安全域内は両モードで隠さないことのテスト
                    logical.LocalPosition = Vector("1234.5", "0", "0");
                    logical.SyncUnityTransform();

                    Assert.That(
                        OmniEditorSpatialBoundary.ShouldHideInSceneView(
                            target.transform, SceneViewWarpMode.Unity),
                        Is.False);
                    Assert.That(
                        OmniEditorSpatialBoundary.ShouldHideInSceneView(
                            target.transform, SceneViewWarpMode.Radial),
                        Is.False);
                }
                {
                    //物理安全域を超えてもUnityの有限範囲には収まるため、Transformには
                    //精度を落とした実値が残ります。これはプレースホルダではないので
                    //標準Scene Viewでも隠しません。
                    logical.LocalPosition = Vector("12289.5", "0", "0");
                    logical.SyncUnityTransform();
                    Assert.That(logical.IsPoseNeutralizedForFiniteProxy, Is.True);
                    Assert.That(logical.IsUnityTransformPlaceholder, Is.False);

                    Assert.That(
                        OmniEditorSpatialBoundary.ShouldHideInSceneView(
                            target.transform, SceneViewWarpMode.Unity),
                        Is.False);
                    Assert.That(
                        OmniEditorSpatialBoundary.ShouldHideInSceneView(
                            target.transform, SceneViewWarpMode.Radial),
                        Is.False);
                }
                {
                    //Unityネイティブが実際に破綻する限界を超えプレースホルダ(0/1)になった対象は
                    //標準モードで隠すことのテスト。Unity Transformは0/1のプレースホルダになるため、
                    //IsPositionOutsideだけでは「安全域内」に見えて素通りし、
                    //原点へ集まって描かれてしまう。
                    logical.LocalPosition = Vector("5e19", "0", "0");
                    logical.SyncUnityTransform();
                    Assert.That(logical.IsUnityTransformPlaceholder, Is.True);

                    Assert.That(
                        OmniEditorSpatialBoundary.ShouldHideInSceneView(
                            target.transform, SceneViewWarpMode.Unity),
                        Is.True);

                    //対数モードではRadial経路がMPB経由で正しい位置へ描くので隠さない
                    //（非対応マテリアルはRadialGlobalRenderSystem側の互換性層が隠す）。
                    Assert.That(
                        OmniEditorSpatialBoundary.ShouldHideInSceneView(
                            target.transform, SceneViewWarpMode.Radial),
                        Is.False);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void ResolveTrueBoundaryCameraPosition()
        {
            var cameraObject = new GameObject("ResolveTrueBoundaryCameraPositionTestCamera");
            try
            {
                Camera camera = cameraObject.AddComponent<Camera>();
                camera.transform.position = new Vector3(1.0f, 2.0f, 3.0f);

                Vector3 unityResult = OmniEditorSpatialBoundary.ResolveTrueBoundaryCameraPosition(
                    camera, false, in Omni.Logical.Position3.Zero);
                Assert.That(unityResult, Is.EqualTo(camera.transform.position));

                Omni.Logical.Scalar x = Scalar("179119");
                Omni.Logical.Scalar y = Scalar("-205335");
                Omni.Logical.Scalar z = Scalar("720514");
                var far = new Omni.Logical.Position3(new Omni.Logical.Vector3(x, y, z));
                Vector3 radialResult = OmniEditorSpatialBoundary.ResolveTrueBoundaryCameraPosition(
                    camera, true, in far);
                Assert.That(radialResult.x, Is.EqualTo(179119.0f).Within(1.0f));
                Assert.That(radialResult.y, Is.EqualTo(-205335.0f).Within(1.0f));
                Assert.That(radialResult.z, Is.EqualTo(720514.0f).Within(1.0f));

                Assert.That(Omni.Logical.Scalar.MaxValue.TryToFloat(out float maximumX), Is.True);
                var maximum = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                    Omni.Logical.Scalar.MaxValue,
                    Omni.Logical.Scalar.Zero,
                    Omni.Logical.Scalar.Zero));
                Vector3 maximumResult = OmniEditorSpatialBoundary.ResolveTrueBoundaryCameraPosition(
                    camera, true, in maximum);
                Assert.That(maximumResult.x, Is.EqualTo(maximumX));
                Assert.That(maximumResult.y, Is.Zero);
                Assert.That(maximumResult.z, Is.Zero);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        [Test]
        public void TryCreateRadialBoundaryFrame()
        {
            var center = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                Scalar("100"), Scalar("200"), Scalar("300")));
            var eyeRelative = new Omni.Logical.Vector3(Scalar("-1"), Scalar("3.5"), Scalar("-5"));
            var curve = new RadialSettings(0.0f);
            var centerPosition = new Vector3(100.0f, 200.0f, 300.0f);
            var eye = new Vector3(-1.0f, 3.5f, -5.0f);
            {
                //比較表示（marker -1）：視点Eは写像せず、写像中心から線形差分だけ離れた物理位置のままです。
                Assert.That(
                    OmniEditorSpatialBoundary.TryCreateRadialBoundaryFrame(
                        in curve, -1.0f, in center, in eyeRelative,
                        out OmniEditorSpatialBoundary.BoundaryFrame frame),
                    Is.True);
                Assert.That(frame.Radial, Is.True);
                Assert.That(frame.WarpCenter, Is.EqualTo(centerPosition));
                AssertVector(frame.ObserverPosition, centerPosition + eye, 1.0e-4f,
                    "比較表示の観察位置はE=C+(E-C)です。F(E-C)で写像してはいけません。");
                Assert.That(curve.TryUnmap(
                    new float3(eye.x, eye.y, eye.z), out Omni.Logical.Vector3 preimageRelative), Is.True);
                Assert.That(preimageRelative.TryToFloat3(out float3 preimage), Is.True);
                AssertVector(frame.ObserverPreimage,
                    centerPosition + new Vector3(preimage.x, preimage.y, preimage.z), 1.0e-3f,
                    "入口側の面の判定は、写像後の空間に置いたEの写像前の位置で行います。");
                Assert.That(frame.UsesInterpolationWeight, Is.False,
                    "中心と視点が異なると視線方向が保たれないため、シーンと同じくweightは使いません。");
            }
            {
                //自己中心（marker 0、eye相対0）：中心＝観察位置で、接線倍率weightを使います。
                Assert.That(
                    OmniEditorSpatialBoundary.TryCreateRadialBoundaryFrame(
                        in curve, 0.0f, in center, Omni.Logical.Vector3.Zero,
                        out OmniEditorSpatialBoundary.BoundaryFrame frame),
                    Is.True);
                Assert.That(frame.WarpCenter, Is.EqualTo(centerPosition));
                Assert.That(frame.ObserverPosition, Is.EqualTo(centerPosition));
                Assert.That(frame.UsesInterpolationWeight, Is.True);
            }
            {
                //Orbit表示残差（marker +1）：残差rを差し引いた中心C+rでの自己中心です。
                Assert.That(
                    OmniEditorSpatialBoundary.TryCreateRadialBoundaryFrame(
                        in curve, 1.0f, in center, in eyeRelative,
                        out OmniEditorSpatialBoundary.BoundaryFrame frame),
                    Is.True);
                AssertVector(frame.WarpCenter, centerPosition + eye, 1.0e-4f, "Orbit残差の中心");
                Assert.That(frame.ObserverPosition, Is.EqualTo(frame.WarpCenter));
                Assert.That(frame.UsesInterpolationWeight, Is.True);
            }
            {
                //通常のObserver（marker 0、eye相対≠0）：視点もF(E-C)へ写像し、weightは使いません。
                Assert.That(
                    OmniEditorSpatialBoundary.TryCreateRadialBoundaryFrame(
                        in curve, 0.0f, in center, in eyeRelative,
                        out OmniEditorSpatialBoundary.BoundaryFrame frame),
                    Is.True);
                Assert.That(curve.TryMap(eyeRelative, out float3 mappedEye), Is.True);
                AssertVector(frame.ObserverPosition,
                    centerPosition + new Vector3(mappedEye.x, mappedEye.y, mappedEye.z), 1.0e-4f,
                    "通常のObserverはF(P-C)-F(E-C)の契約です。");
                Assert.That(frame.UsesInterpolationWeight, Is.False);
            }
        }

        [Test]
        public void TryCreateBoundaryFrameFromPacket()
        {
            var center = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                Scalar("0"), Scalar("2.3"), Scalar("-11.5")));
            var identityObserver = new Vector3(7.0f, 8.0f, 9.0f);
            {
                //探索ON：シーンはScene Viewの論理Nearによる倍率Mで描くため、面・辺もpacketのMを使います。
                RadialGlobalRenderSystem.SharedCameraPacket packet = CreateBoundaryPacket(
                    true, 25.0f, 0.0f,
                    Vector3.zero, 0.0f, in center);
                Assert.That(
                    OmniEditorSpatialBoundary.TryCreateBoundaryFrameFromPacket(
                        in packet, false, identityObserver, in center,
                        out OmniEditorSpatialBoundary.BoundaryFrame frame),
                    Is.True);
                Assert.That(frame.Radial, Is.True);
                Assert.That(frame.Curve.Log2ViewScale, Is.EqualTo(25.0f),
                    "設定元RadialCameraの曲線（M=1）から組み直すと、部屋の深度（約27〜31）より" +
                    "面（約13）が手前になります（2026-09-23実測）。");
                Assert.That(frame.UsesInterpolationWeight, Is.True);
                AssertVector(frame.ObserverPosition, new Vector3(0.0f, 2.3f, -11.5f), 1.0e-4f,
                    "自己中心の観察位置は写像中心です。");
            }
            {
                //比較表示・ワープ後Shading：packetの物理eye（仮数×2^指数）を線形のまま使います。
                RadialGlobalRenderSystem.SharedCameraPacket packet = CreateBoundaryPacket(
                    true, 0.0f, -1.0f,
                    new Vector3(-0.243654f, 0.847869f, -1.219286f), 2.0f, in center);
                Assert.That(
                    OmniEditorSpatialBoundary.TryCreateBoundaryFrameFromPacket(
                        in packet, false, identityObserver, in center,
                        out OmniEditorSpatialBoundary.BoundaryFrame frame),
                    Is.True);
                Assert.That(frame.Radial, Is.True);
                AssertVector(frame.ObserverPosition,
                    new Vector3(-0.974616f, 5.691476f, -16.377144f), 1.0e-4f,
                    "比較表示の観察位置はScene Viewの物理eyeです。");
                Assert.That(frame.UsesInterpolationWeight, Is.False);
            }
            {
                //比較表示・ワープ前Shading：Standard proxyは物理深度なので、面・辺も物理空間で描きます。
                RadialGlobalRenderSystem.SharedCameraPacket packet = CreateBoundaryPacket(
                    true, 0.0f, -1.0f,
                    new Vector3(-0.243654f, 0.847869f, -1.219286f), 2.0f, in center);
                Assert.That(
                    OmniEditorSpatialBoundary.TryCreateBoundaryFrameFromPacket(
                        in packet, true, identityObserver, in center,
                        out OmniEditorSpatialBoundary.BoundaryFrame frame),
                    Is.True);
                Assert.That(frame.Radial, Is.False,
                    "圧縮空間の面を物理深度のStandard proxyへ重ねると、面が部屋へ食い込みます。");
                AssertVector(frame.ObserverPosition,
                    new Vector3(-0.974616f, 5.691476f, -16.377144f), 1.0e-4f,
                    "物理空間の観察位置もScene Viewの物理eyeです。");
            }
            {
                //packetが恒等：面・辺も物理空間で、Scene Viewの物理位置から描きます。
                RadialGlobalRenderSystem.SharedCameraPacket packet = CreateBoundaryPacket(
                    false, 0.0f, 0.0f,
                    Vector3.zero, 0.0f, in center);
                Assert.That(
                    OmniEditorSpatialBoundary.TryCreateBoundaryFrameFromPacket(
                        in packet, false, identityObserver, in center,
                        out OmniEditorSpatialBoundary.BoundaryFrame frame),
                    Is.True);
                Assert.That(frame.Radial, Is.False);
                Assert.That(frame.ObserverPosition, Is.EqualTo(identityObserver));
            }
        }

        [Test]
        public void IsBoundaryEntryFace()
        {
            float limit = OmniEditorSpatialBoundary.FloatLimit;
            {
                //安全域の内側から見ると、入る側の面は無く6面すべてが視線の出る側です（診断表示の判定）。
                for (int face = 0; face < 6; face++)
                {
                    Assert.That(
                        OmniEditorSpatialBoundary.IsBoundaryEntryFace(face, Vector3.zero),
                        Is.False, "face=" + face);
                }
            }
            {
                //+Z側の外にいると、Z+面だけが視線の入る側です（面index 5）。
                Vector3 outside = new Vector3(0.0f, 0.0f, limit * 2.0f);
                for (int face = 0; face < 6; face++)
                {
                    Assert.That(
                        OmniEditorSpatialBoundary.IsBoundaryEntryFace(face, outside),
                        Is.EqualTo(face == 5), "face=" + face);
                }
            }
            {
                //-X側の外にいると、X-面だけが視線の入る側です（面index 0）。
                Vector3 outside = new Vector3(-limit * 1.5f, 0.0f, 0.0f);
                for (int face = 0; face < 6; face++)
                {
                    Assert.That(
                        OmniEditorSpatialBoundary.IsBoundaryEntryFace(face, outside),
                        Is.EqualTo(face == 0), "face=" + face);
                }
            }
        }

        /// <summary>
        /// 自己中心Radialで、面の画素が復元する点は「その画素の視線と写像前の面平面の交点」と
        /// 一致しなければなりません。GPUの透視補正補間（写像後三角形上の3D重心座標）をCPUで再現し、
        /// 視点より後ろの頂点を含む三角形でも成立することを確認します。
        /// </summary>
        [Test]
        public void BoundaryFaceInterpolationWeight_ReconstructsRayPlaneIntersection()
        {
            // Lightmaps.unityのLighting Verification Cameraと同じ位置・曲線です。
            var center = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                Scalar("0"), Scalar("2.3"), Scalar("-11.5")));
            foreach (float log2ViewScale in new[] { 0.0f, 25.0f })
            {
                var curve = new RadialSettings(log2ViewScale);
                Assert.That(
                    OmniEditorSpatialBoundary.TryCreateRadialBoundaryFrame(
                        in curve, 0.0f, in center, Omni.Logical.Vector3.Zero,
                        out OmniEditorSpatialBoundary.BoundaryFrame frame),
                    Is.True);
                OmniEditorSpatialBoundary.GetBoundaryFaceVertexDataForTesting(
                    in frame, out Vector3[] mapped, out Vector4[] rawAndWeight);

                // 50°見下ろすと、Z+面の上側2隅（y=+L）が視点より後ろになります。
                Quaternion rotation = Quaternion.Euler(50.0f, 0.0f, 0.0f);
                Vector3 forward = rotation * Vector3.forward;
                Vector3 right = rotation * Vector3.right;
                Vector3 up = rotation * Vector3.up;
                const int zPositiveFace = 5;
                int hits = 0;
                int behindEyeTriangles = 0;
                for (int triangle = 0; triangle < 2; triangle++)
                {
                    int[] local = triangle == 0 ? new[] { 0, 1, 2 } : new[] { 0, 2, 3 };
                    var indices = new int[3];
                    for (int k = 0; k < 3; k++)
                    {
                        indices[k] = (zPositiveFace * 4) + local[k];
                    }

                    bool hasBehindEyeVertex = false;
                    for (int k = 0; k < 3; k++)
                    {
                        Vector4 raw = rawAndWeight[indices[k]];
                        hasBehindEyeVertex |= Vector3.Dot(
                            new Vector3(raw.x, raw.y, raw.z) - frame.WarpCenter, forward) < 0.0f;
                    }
                    behindEyeTriangles += hasBehindEyeVertex ? 1 : 0;

                    for (float sy = -0.6f; sy <= 0.6f; sy += 0.1f)
                    {
                        for (float sx = -0.8f; sx <= 0.8f; sx += 0.2f)
                        {
                            Vector3 direction = (forward + (right * sx) + (up * sy)).normalized;
                            if (!TryIntersectTriangle(
                                    frame.ObserverPosition, direction,
                                    mapped[indices[0]], mapped[indices[1]], mapped[indices[2]],
                                    out Vector3 barycentric))
                            {
                                continue;
                            }

                            Vector3 reconstructed = InterpolateRawRelative(
                                rawAndWeight, indices, barycentric, frame.WarpCenter, useWeight: true);
                            // 自己中心の写像は視線方向を保つので、正解は視線とz=+Lの平面の交点です。
                            float t = (OmniEditorSpatialBoundary.FloatLimit - frame.WarpCenter.z) /
                                direction.z;
                            Vector3 expected = direction * t;
                            float relativeError = (reconstructed - expected).magnitude / expected.magnitude;
                            Assert.That(relativeError, Is.LessThan(1.0e-3f),
                                "log2M=" + log2ViewScale + " triangle=" + triangle +
                                " ray=(" + sx + "," + sy + ")");
                            hits++;
                        }
                    }
                }

                Assert.That(hits, Is.GreaterThan(10), "Z+面を通る視線を検査できていません。");
                Assert.That(behindEyeTriangles, Is.GreaterThan(0),
                    "視点より後ろの頂点を含む三角形を検査できていません。");
            }
        }

        /// <summary>
        /// 旧規約（写像前後のwの比、視点より後ろの頂点では1）が、同じ三角形で元の面上の点を
        /// 復元できないことを示す対照です。上のテストが欠陥を検出できる根拠になります。
        /// </summary>
        [Test]
        public void BoundaryFaceInterpolationWeight_LegacyViewDepthRatioFailsBehindEye()
        {
            var center = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                Scalar("0"), Scalar("2.3"), Scalar("-11.5")));
            var curve = new RadialSettings(0.0f);
            Assert.That(
                OmniEditorSpatialBoundary.TryCreateRadialBoundaryFrame(
                    in curve, 0.0f, in center, Omni.Logical.Vector3.Zero,
                    out OmniEditorSpatialBoundary.BoundaryFrame frame),
                Is.True);
            OmniEditorSpatialBoundary.GetBoundaryFaceVertexDataForTesting(
                in frame, out Vector3[] mapped, out Vector4[] rawAndWeight);

            Quaternion rotation = Quaternion.Euler(50.0f, 0.0f, 0.0f);
            Vector3 forward = rotation * Vector3.forward;
            var legacy = (Vector4[])rawAndWeight.Clone();
            for (int i = 0; i < legacy.Length; i++)
            {
                Vector3 raw = new Vector3(legacy[i].x, legacy[i].y, legacy[i].z);
                float rawW = Vector3.Dot(raw - frame.ObserverPosition, forward);
                float mappedW = Vector3.Dot(mapped[i] - frame.ObserverPosition, forward);
                legacy[i].w = rawW > 1.0e-20f ? mappedW / rawW : 1.0f;
            }

            int[] indices = { 20, 21, 22 };
            Vector3 direction = (forward + ((rotation * Vector3.up) * 0.6f)).normalized;
            Assert.That(
                TryIntersectTriangle(
                    frame.ObserverPosition, direction,
                    mapped[indices[0]], mapped[indices[1]], mapped[indices[2]],
                    out Vector3 barycentric),
                Is.True);
            Vector3 reconstructed = InterpolateRawRelative(
                legacy, indices, barycentric, frame.WarpCenter, useWeight: true);
            float t = (OmniEditorSpatialBoundary.FloatLimit - frame.WarpCenter.z) / direction.z;
            Vector3 expected = direction * t;
            Assert.That((reconstructed - expected).magnitude / expected.magnitude,
                Is.GreaterThan(0.05f));
        }

        private static RadialGlobalRenderSystem.SharedCameraPacket CreateBoundaryPacket(
            bool enabled,
            float log2ViewScale,
            float eyeMode,
            Vector3 eyeMantissa,
            float eyeExponent,
            in Omni.Logical.Position3 center)
        {
            var parameters = new RadialGlobalRenderSystem.WarpParameters
            {
                RadialScale = RadialSettings.RadialScale,
                Mode = 0.0f,
                LinearRadius = 0.0f,
                Log2ViewScale = log2ViewScale,
                EyeRelative = new Vector4(eyeMantissa.x, eyeMantissa.y, eyeMantissa.z, eyeMode),
                EyeRelativeExponent = eyeExponent,
            };
            return new RadialGlobalRenderSystem.SharedCameraPacket(
                enabled, true, true, true, in center, in parameters, Vector4.zero);
        }

        /// <summary>視線と三角形の交点の3D重心座標（GPUの透視補正補間と同じ重み）を返します。</summary>
        private static bool TryIntersectTriangle(
            Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c,
            out Vector3 barycentric)
        {
            barycentric = Vector3.zero;
            Vector3 normal = Vector3.Cross(b - a, c - a);
            float denominator = Vector3.Dot(direction, normal);
            if (Mathf.Abs(denominator) < 1.0e-12f)
            {
                return false;
            }

            float t = Vector3.Dot(a - origin, normal) / denominator;
            if (t <= 0.0f)
            {
                return false;
            }

            Vector3 point = origin + (direction * t);
            Vector3 v0 = b - a;
            Vector3 v1 = c - a;
            Vector3 v2 = point - a;
            double d00 = Vector3.Dot(v0, v0);
            double d01 = Vector3.Dot(v0, v1);
            double d11 = Vector3.Dot(v1, v1);
            double d20 = Vector3.Dot(v2, v0);
            double d21 = Vector3.Dot(v2, v1);
            double det = (d00 * d11) - (d01 * d01);
            float v = (float)(((d11 * d20) - (d01 * d21)) / det);
            float w = (float)(((d00 * d21) - (d01 * d20)) / det);
            float u = 1.0f - v - w;
            if (u < -1.0e-5f || v < -1.0e-5f || w < -1.0e-5f)
            {
                return false;
            }

            barycentric = new Vector3(u, v, w);
            return true;
        }

        /// <summary>RadialBoundaryFace.shaderのvarying補間とfragmentの同次除算を再現します。</summary>
        private static Vector3 InterpolateRawRelative(
            Vector4[] rawAndWeight, int[] indices, Vector3 barycentric, Vector3 warpCenter,
            bool useWeight)
        {
            Vector3 numerator = Vector3.zero;
            float denominator = 0.0f;
            for (int k = 0; k < 3; k++)
            {
                Vector4 data = rawAndWeight[indices[k]];
                float weight = useWeight ? data.w : 1.0f;
                Vector3 rawRelative = new Vector3(data.x, data.y, data.z) - warpCenter;
                numerator += rawRelative * (weight * barycentric[k]);
                denominator += weight * barycentric[k];
            }

            return numerator / denominator;
        }

        private static void AssertVector(Vector3 actual, Vector3 expected, float tolerance, string message)
        {
            Assert.That((actual - expected).magnitude, Is.LessThan(tolerance),
                message + " actual=" + actual.ToString("F6") + " expected=" + expected.ToString("F6"));
        }

        [Test]
        public void RadialGridObservationPosition_UsesSceneViewEyeInsteadOfCompressionCenter()
        {
            var sceneView = ScriptableObject.CreateInstance<SceneView>();
            var sourceObject = new GameObject("Grid Observation Source Camera");
            try
            {
                Camera source = sourceObject.AddComponent<Camera>();
                sourceObject.AddComponent<RadialCamera>();

                OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
                state.SceneViewMode = SceneViewWarpMode.Radial;
                state.WarpCameraOverride = source;
                state.ExploreFromSceneView = false;
                Omni.Logical.SceneViewViewportController.ResolveRenderContext(sceneView.camera);

                var compressionCenter = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                    Scalar("6336000"), Scalar("98000"), Scalar("89000")));
                var observerEye = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                    Scalar("11.31"), Scalar("-8.72"), Scalar("1.87")));
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        sceneView, in observerEye, Quaternion.Euler(357.2f, 196.2f, 1.7f)),
                    Is.True);

                Assert.That(
                    OmniEditorSpatialBoundary.TryResolveGridObservationPosition(
                        sceneView, true, out Omni.Logical.Position3 beforeRotation),
                    Is.True);
                Assert.That(beforeRotation, Is.EqualTo(observerEye),
                    "観察モードのグリッド投影位置へ圧縮中心Rを流用してはいけません。");

                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(
                        sceneView, in observerEye, Quaternion.Euler(12f, 245f, 23f)),
                    Is.True);
                Assert.That(
                    OmniEditorSpatialBoundary.TryResolveGridObservationPosition(
                        sceneView, true, out Omni.Logical.Position3 afterRotation),
                    Is.True);
                Assert.That(afterRotation, Is.EqualTo(observerEye),
                    "RMB回転だけでXYZ軸の投影基準位置が変化してはいけません。");
                Assert.That(afterRotation, Is.Not.EqualTo(compressionCenter));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sourceObject);
                UnityEngine.Object.DestroyImmediate(sceneView);
            }
        }

        [Test]
        public void WarpBoundaryCorner()
        {
            {
                //遠くでは対数圧縮が効き、ワープ後の距離が実距離よりずっと
                //小さくなるテスト。truePositionを原点以外にして、相対位置基準であることも確認する
                var truePosition = new Vector3(1.0f, 2.0f, 3.0f);
                var curve = new RadialSettings(0.0f);
                var corner = truePosition + new Vector3(0.0f, 0.0f, 10000.0f);

                Vector3 warped = OmniEditorSpatialBoundary.WarpBoundaryCorner(corner, truePosition, in curve);

                float rawDistance = Vector3.Distance(truePosition, corner);
                float warpedDistance = Vector3.Distance(truePosition, warped);
                Assert.That(warpedDistance, Is.LessThan(rawDistance * 0.1f),
                    "対数圧縮域ではワープ後の距離が実距離よりずっと小さくなるはず");
            }
        }

        /// <summary>
        /// UB-016。軸ラベルがIMGUIへ縮退したフレームは、Primitiveとして残らない描画を含むため
        /// 固定グリッドキャッシュへ「完全」として記録できません。記録するとキャッシュ再生時に
        /// ラベルだけが消えます。
        /// </summary>
        [Test]
        public void ShouldMarkGridCacheComplete()
        {
            {
                //全てGPU経路で描けたフレームは完全として記録できるテスト
                Assert.That(OmniEditorSpatialBoundary.ShouldMarkGridCacheComplete(
                    useGpuGrid: true, hasCache: true, labelFellBackToImgui: false), Is.True);
            }
            {
                //ラベルが1つでもIMGUIへ縮退したら完全として記録しないテスト
                Assert.That(OmniEditorSpatialBoundary.ShouldMarkGridCacheComplete(
                    useGpuGrid: true, hasCache: true, labelFellBackToImgui: true), Is.False);
            }
            {
                //GPUグリッド自体を使っていない、またはキャッシュが無いときは記録しないテスト
                Assert.That(OmniEditorSpatialBoundary.ShouldMarkGridCacheComplete(
                    useGpuGrid: false, hasCache: true, labelFellBackToImgui: false), Is.False);
                Assert.That(OmniEditorSpatialBoundary.ShouldMarkGridCacheComplete(
                    useGpuGrid: true, hasCache: false, labelFellBackToImgui: false), Is.False);
            }
        }

        /// <summary>
        /// UB-016。<c>MarkComplete</c>の呼び出しが判定を経由せず直接条件式を書くと、
        /// IMGUI縮退の考慮が抜けても気づけません。呼び出し側の契約を固定します。
        /// </summary>
        [Test]
        public void MarkCompleteIsGuardedByReplayability()
        {
            string source = OmniTestContractResolver.ReadProductSource(
                OmniTestContractResolver.SpatialBoundarySource, "OmniEditorSpatialBoundary");
            int index = source.IndexOf("fixedGridCache.MarkComplete(", StringComparison.Ordinal);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), "MarkCompleteの呼び出しがありません。");
            while (index >= 0)
            {
                // 直前の200文字以内に判定呼び出しがあることを求めます。
                int windowStart = Math.Max(0, index - 200);
                string window = source.Substring(windowStart, index - windowStart);
                Assert.That(
                    window.Contains("ShouldMarkGridCacheComplete(", StringComparison.Ordinal),
                    Is.True,
                    "MarkCompleteがShouldMarkGridCacheCompleteの判定を経由していません。");
                index = source.IndexOf(
                    "fixedGridCache.MarkComplete(",
                    index + "fixedGridCache.MarkComplete(".Length,
                    StringComparison.Ordinal);
            }
        }

        private static Omni.Logical.Scalar Scalar(string text)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar value), Is.True, text);
            return value;
        }

        private static Omni.Logical.Scalar Absolute(in Omni.Logical.Scalar value)
        {
            if (!value.IsNegative)
            {
                return value;
            }

            Assert.That(Omni.Logical.Scalar.TryNegate(value, out Omni.Logical.Scalar result), Is.True);
            return result;
        }

        private static Omni.Logical.Vector3 Vector(string x, string y, string z)
        {
            return new Omni.Logical.Vector3(Scalar(x), Scalar(y), Scalar(z));
        }
    }
}
