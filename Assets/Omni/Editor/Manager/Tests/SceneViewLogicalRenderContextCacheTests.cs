using System.Collections;
using System.Reflection;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.SceneViewOrtho;
using Omni.Editor.State;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="SceneViewLogicalViewportController.GetLastRenderedContext"/> の回帰テストです。
    /// <para>
    /// 自己中心の対数（Radial）Scene Viewで、選択輪郭・グリッド・対数側Transformギズモが
    /// GPU描画とズレる不具合の直接原因は、<c>ResolveRenderContext</c> を
    /// GPU描画経路（<see cref="RadialGlobalRenderSystem.SceneViewLogicalContextProvider"/>）と
    /// CPU側オーバーレイ描画（<c>duringSceneGui</c>）の両方が独立に呼んでおり、
    /// その間に <c>SceneViewLogicalViewportController.OnSceneGui</c> が
    /// <c>state.LogicalPivot</c> を書き換えることでした。<c>GetLastRenderedContext</c> は
    /// GPU描画時に凍結した値だけを返すことで、この経路依存を無くします。
    /// </para>
    /// </summary>
    [TestFixture]
    public sealed class SceneViewLogicalRenderContextCacheTests
    {
        private SceneView m_SceneView;
        private SceneView m_SecondSceneView;
        private GameObject m_Target;
        private GameObject m_RadialRenderer;
        private Material m_RadialMaterial;

        [TearDown]
        public void TearDown()
        {
            if (m_Target != null)
            {
                Object.DestroyImmediate(m_Target);
            }

            if (m_RadialRenderer != null)
            {
                Object.DestroyImmediate(m_RadialRenderer);
            }

            if (m_RadialMaterial != null)
            {
                Object.DestroyImmediate(m_RadialMaterial);
            }

            if (m_RadialRenderer != null || m_Target != null)
            {
                // 破棄したRendererを対象一覧から追い出します。放置すると次のテストの
                // RefreshTargets実行までnull参照として残ります。
                RadialGlobalRenderSystem.MarkDirty();
            }

            if (m_SceneView != null)
            {
                Object.DestroyImmediate(m_SceneView);
            }

            if (m_SecondSceneView!=null)
            {
                Object.DestroyImmediate(m_SecondSceneView);
            }
        }

        [Test]
        public void GetLastRenderedContext_ReturnsNoneBeforeAnyResolve()
        {
            CreateHiddenSceneView();

            SceneViewLogicalRenderContext context =
                SceneViewLogicalViewportController.GetLastRenderedContext(m_SceneView.camera);

            Assert.That(context.IsActive, Is.False);
        }

        [Test]
        public void GetLastRenderedContext_MatchesTheResolveThatPopulatedIt()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();

            SceneViewLogicalRenderContext resolved =
                SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);
            Assert.That(resolved.IsActive, Is.True);

            SceneViewLogicalRenderContext cached =
                SceneViewLogicalViewportController.GetLastRenderedContext(m_SceneView.camera);

            Assert.That(cached.IsActive, Is.True);
            Assert.That(cached.LogicalPivot.Value.X, Is.EqualTo(resolved.LogicalPivot.Value.X));
            Assert.That(cached.PhysicalPivot, Is.EqualTo(resolved.PhysicalPivot));
            Assert.That(cached.IsComparisonMode, Is.EqualTo(resolved.IsComparisonMode));
        }

        /// <summary>
        /// 今回の不具合そのものを固定します: <c>state.LogicalPivot</c> が
        /// <c>ResolveRenderContext</c>（GPU描画時点）の後に書き換わっても、
        /// <c>GetLastRenderedContext</c>（CPU側オーバーレイが読む値）は描画時点の値のままです。
        /// </summary>
        [Test]
        public void GetLastRenderedContext_IsFrozenAgainstLaterLogicalPivotMutation()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();

            SceneViewLogicalRenderContext renderTimeContext =
                SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);
            Assert.That(renderTimeContext.IsActive, Is.True);

            // SceneViewLogicalViewportController.OnSceneGui（461-484行）がパン差分を積算して
            // state.LogicalPivotを書き換える状況を、直接（reflectionで）再現します。
            // FocusSelection等の公開経路を使わないのは、カメラフレーミングの副作用を持ち込まず
            // 「LogicalPivotが書き換わる」ことだけを孤立させて検証するためです。
            SetLogicalPivotViaReflection(m_SceneView, CreatePosition(9_000_000f, 1f, 2f));

            SceneViewLogicalRenderContext frozen =
                SceneViewLogicalViewportController.GetLastRenderedContext(m_SceneView.camera);

            Assert.That(
                frozen.LogicalPivot.Value.X,
                Is.EqualTo(renderTimeContext.LogicalPivot.Value.X),
                "GetLastRenderedContextは、後からstate.LogicalPivotが書き換わっても" +
                "影響を受けてはいけません。");

            // 対照: ResolveRenderContextを直接呼べば、書き換え後の新しい値が返ることを確認する。
            // これでGetLastRenderedContextとの違いが本物であることが分かる。
            SceneViewLogicalRenderContext freshlyResolved =
                SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);
            Assert.That(
                freshlyResolved.LogicalPivot.Value.X,
                Is.EqualTo(CreateScalar(9_000_000f)));

            // そして、その新しい値は次のGetLastRenderedContextへ反映される（凍結の更新）。
            SceneViewLogicalRenderContext refrozen =
                SceneViewLogicalViewportController.GetLastRenderedContext(m_SceneView.camera);
            Assert.That(
                refrozen.LogicalPivot.Value.X,
                Is.EqualTo(CreateScalar(9_000_000f)));
        }

        [Test]
        public void ResolveRenderContext_OrthographicDoesNotUseLogicalViewport()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            m_SceneView.camera.orthographic=true;

            SceneViewLogicalRenderContext context=
                SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);

            Assert.That(context.IsActive,Is.False);
        }

        [Test]
        public void TryResolveNativeGizmoPivot_UsesFloatLimitForPivotAndCamera()
        {
            // OmniEditorSettings.CameraPivotFloatLimitから動的に境界値を作る。
            // OmniEditorSpatialBoundary.FloatLimit（オブジェクトのfinite proxy切替・境界キューブ・
            // グリッド用）とは別の、この判定専用の閾値であるため、それと混同しないよう
            // 数値をハードコードせずここから読む。
            float limit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit;
            float margin = Mathf.Max(10f, limit * 0.001f);

            Assert.That(LogicalPosition3.TryFromFloat3(new float3(limit - margin, 0f, 0f), out LogicalPosition3 safe),Is.True);
            Assert.That(
                SceneViewLogicalViewportController.TryResolveNativeGizmoPivot(
                    safe,new Vector3(5f,0f,0f),limit,out Vector3 unityPivot),
                Is.True);
            Assert.That(unityPivot.x,Is.EqualTo(limit - margin).Within(0.01f));

            Assert.That(
                SceneViewLogicalViewportController.TryResolveNativeGizmoPivot(
                    safe,new Vector3(margin * 2f,0f,0f),limit,out Vector3 _),
                Is.False,"ピボットが安全でもカメラ位置がFloatLimit外なら退避が必要です。");

            Assert.That(LogicalPosition3.TryFromFloat3(new float3(limit + margin, 0f, 0f), out LogicalPosition3 unsafePivot),Is.True);
            Assert.That(
                SceneViewLogicalViewportController.TryResolveNativeGizmoPivot(
                    unsafePivot,Vector3.zero,limit,out Vector3 _),
                Is.False);
        }

        [Test]
        public void TryResolveNativeGizmoPivot_IsIndependentOfCameraOrientation()
        {
            // 論理位置を固定したまま、カメラの向き（＝physicalCameraOffsetの向き）だけを
            // 一周させても、表現可否が変わらないことを確認する。以前は合成後の実際の
            // カメラ位置で判定しており、pivotとoffsetが同方向か逆方向かで結果が反転した。
            // 「操作途中で突然カメラ角度が大きく変化する」症状の直接の回帰テスト。
            float limit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit;

            // 判定の境界に十分近い距離を選ぶ。ここが境界から遠いと、向きを変えても
            // どの向きでも通ってしまい、回帰テストとして意味を持たない。
            float cameraDistance = limit * 0.2f;
            float pivotMagnitude = limit * 0.7f;

            Assert.That(LogicalPosition3.TryFromFloat3(new float3(pivotMagnitude, 0f, 0f), out LogicalPosition3 pivot), Is.True);

            bool? expected = null;
            for (int degrees = 0; degrees < 360; degrees += 15)
            {
                Vector3 offset = Quaternion.Euler(0f, degrees, 0f) *
                    new Vector3(cameraDistance, 0f, 0f);

                bool resolved = SceneViewLogicalViewportController.TryResolveNativeGizmoPivot(
                    pivot, offset, limit, out Vector3 _);

                if (expected == null)
                {
                    expected = resolved;
                    continue;
                }

                Assert.That(
                    resolved, Is.EqualTo(expected.Value),
                    $"カメラの向き{degrees}度で表現可否が反転しました。" +
                    "閾値がカメラの回転に依存しています。");
            }
        }

        [Test]
        public void TryResolveNativeGizmoPivot_IsIndependentOfPivotDirection()
        {
            // 原点からの距離が同じなら、軸方向でも対角方向でも同じ結果になることを確認する。
            // 以前は成分ごとの判定（立方体）だったため、対角方向は軸方向の√3倍まで通っていた。
            float limit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit;
            float magnitude = limit * 0.9f;
            float diagonal = magnitude / Mathf.Sqrt(3f);

            Assert.That(LogicalPosition3.TryFromFloat3(new float3(magnitude, 0f, 0f), out LogicalPosition3 axisPosition), Is.True);
            Assert.That(LogicalPosition3.TryFromFloat3(new float3(diagonal, diagonal, diagonal), out LogicalPosition3 diagonalPosition), Is.True);

            bool axisResolved = SceneViewLogicalViewportController.TryResolveNativeGizmoPivot(
                axisPosition, Vector3.zero, limit, out Vector3 _);
            bool diagonalResolved = SceneViewLogicalViewportController.TryResolveNativeGizmoPivot(
                diagonalPosition, Vector3.zero, limit, out Vector3 _);

            Assert.That(axisResolved, Is.True);
            Assert.That(
                diagonalResolved, Is.EqualTo(axisResolved),
                "同じ距離でも方向によって表現可否が変わっています。判定が立方体のままです。");
        }

        [Test]
        public void NativeGizmoVisibility_IsIndependentPerSceneViewAndRestores()
        {
            CreateHiddenSceneView();
            m_SecondSceneView=ScriptableObject.CreateInstance<SceneView>();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);
            SceneViewLogicalViewportController.ResolveRenderContext(m_SecondSceneView.camera);
            object firstState=GetViewportStateViaReflection(m_SceneView);
            object secondState=GetViewportStateViaReflection(m_SecondSceneView);
            MethodInfo apply=typeof(SceneViewLogicalViewportController).GetMethod(
                "ApplyLogicalViewportPhysicalState",BindingFlags.NonPublic|BindingFlags.Static);
            Assert.That(apply,Is.Not.Null);

            // OmniEditorSettings.CameraPivotFloatLimitより確実に外側の値を動的に作る
            // （TryResolveNativeGizmoPivot_UsesFloatLimitForPivotAndCameraと同じ理由）。
            float outsideLimit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit * 2f;

            m_SceneView.drawGizmos=true;
            m_SecondSceneView.drawGizmos=true;
            SetLogicalPivotViaReflection(
                m_SceneView,CreatePositionFromUnity(outsideLimit,0f,0f));
            SetLogicalPivotViaReflection(
                m_SecondSceneView,CreatePositionFromUnity(10f,0f,0f));
            apply.Invoke(null,new[]{m_SceneView,firstState,(object)Vector3.zero,false});
            apply.Invoke(null,new[]{m_SecondSceneView,secondState,(object)Vector3.zero,false});

            Assert.That(m_SceneView.drawGizmos,Is.False);
            Assert.That(m_SecondSceneView.drawGizmos,Is.True);

            SetLogicalPivotViaReflection(
                m_SceneView,CreatePositionFromUnity(10f,0f,0f));
            apply.Invoke(null,new[]{m_SceneView,firstState,(object)Vector3.zero,false});
            Assert.That(m_SceneView.drawGizmos,Is.True);
        }

        [Test]
        public void PinnedPivot_DoesNotFeedAbsoluteCoordinatesIntoTheLogicalPivot()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);
            object state=GetViewportStateViaReflection(m_SceneView);

            MethodInfo apply=typeof(SceneViewLogicalViewportController).GetMethod(
                "ApplyLogicalViewportPhysicalState",BindingFlags.NonPublic|BindingFlags.Static);
            Assert.That(apply,Is.Not.Null);

            // 表現できない位置へ置いて、原点ピン留めを起こす。
            float outsideLimit =
                (float)OmniEditorSettings.instance.CameraPivotFloatLimit * 2f;
            SetLogicalPivotViaReflection(
                m_SceneView,CreatePositionFromUnity(outsideLimit,0f,0f));
            apply.Invoke(null,new[]{m_SceneView,state,(object)Vector3.zero,false});

            FieldInfo pinnedField=state.GetType().GetField(
                "PivotPinned",BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Public);
            Assert.That(pinnedField,Is.Not.Null);
            Assert.That(
                (bool)pinnedField.GetValue(state),Is.True,
                "表現できない位置ではピン留めされているはずです。");

            FieldInfo lastPivotField=state.GetType().GetField(
                "LastUnityPivot",BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Public);
            Assert.That(lastPivotField,Is.Not.Null);
            Assert.That(
                (Vector3)lastPivotField.GetValue(state),Is.EqualTo(Vector3.zero),
                "ピン留めはLastUnityPivotも0にします。これが次フレームの差分の嘘の基準になります。");

            // ここが本題。Unityは次フレームでsceneView.pivotを0でない値へ書き戻す
            // （FPS Lookはカメラ位置を固定したままピボットを動かすため）。その状態で
            // 差分吸収が走っても、正本を動かしてはいけない。
            FieldInfo pivotField=state.GetType().GetField(
                "LogicalPivot",BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Public);
            Assert.That(pivotField,Is.Not.Null);
            var before=(LogicalPosition3)pivotField.GetValue(state);

            m_SceneView.pivot=new Vector3(1234567.0f,-891011.0f,121314.0f);
            InvokeOnSceneGui(m_SceneView);

            var after=(LogicalPosition3)pivotField.GetValue(state);
            Assert.That(
                after.Value.X, Is.EqualTo(before.Value.X),
                "ピン留め明けのpivotは差分ではなく絶対座標です。正本へ加算してはいけません。");
            Assert.That(after.Value.Y, Is.EqualTo(before.Value.Y));
            Assert.That(after.Value.Z, Is.EqualTo(before.Value.Z));
        }

        [Test]
        public void PivotPinned_ResetsInNonVirtualViewportBranch()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);
            object state=GetViewportStateViaReflection(m_SceneView);

            MethodInfo apply=typeof(SceneViewLogicalViewportController).GetMethod(
                "ApplyLogicalViewportPhysicalState",BindingFlags.NonPublic|BindingFlags.Static);
            Assert.That(apply,Is.Not.Null);

            FieldInfo pinnedField=state.GetType().GetField(
                "PivotPinned",BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Public);
            Assert.That(pinnedField,Is.Not.Null);

            // 表現できない位置へ置いて、原点ピン留めを起こす（既存テストと同じ手順）。
            float outsideLimit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit * 2f;
            SetLogicalPivotViaReflection(
                m_SceneView,CreatePositionFromUnity(outsideLimit,0f,0f));
            apply.Invoke(null,new[]{m_SceneView,state,(object)Vector3.zero,false});
            Assert.That(
                (bool)pinnedField.GetValue(state),Is.True,
                "前提: 表現できない位置ではピン留めされているはずです。");

            // 非仮想ビューポート（Unity標準Scene Viewモード）へ切り替える。この分岐は
            // sceneView.pivotを一切書き換えないため、ピン留めという概念自体が存在しない。
            OmniViewState viewState=OmniViewStateRegistry.GetOrCreate(m_SceneView);
            viewState.SceneViewMode=SceneViewWarpMode.Unity;

            // ネイティブ飛行（Unity標準RMB+WASD）が実際にpivotを動かした状況を模す。
            m_SceneView.pivot=new Vector3(10f,20f,30f);
            InvokeOnSceneGui(m_SceneView);

            Assert.That(
                (bool)pinnedField.GetValue(state),Is.False,
                "非仮想ビューポート分岐を通ったら、PivotPinnedは必ず下ろされていなければなりません。" +
                "ここが下りないと、以後の正本更新が凍結されたまま蓄積され、仮想ビューポートへ" +
                "戻った瞬間に古い位置へスナップバックします（実機で確認済みの不具合）。");
        }

        /// <summary>
        /// <see cref="SceneView.mouseOverWindow"/>はOSのマウス位置に基づく値でEditModeテストから
        /// 直接偽装できないため、<c>OnSceneGui</c>を通さず<c>AbsorbViewportDelta</c>を明示的な
        /// <c>isNativeFlying=true</c>で直接呼びます。
        /// </summary>
        /// <remarks>
        /// 以前は「飛行中の純回転で正本(LogicalPivot)自体が動かないこと」を検証していたが、
        /// これは誤った不変条件だった。正しい不変条件は「論理カメラ位置(LogicalPivot - P、
        /// Pはrotationとcameradistanceから決まるFPS Lookのオフセット)が動かないこと」であり、
        /// LogicalPivot自体はPの変化分だけ正しく動く（AbsorbViewportDeltaのdoc参照）。
        /// </remarks>
        [Test]
        public void LogicalCameraPosition_IsInvariantUnderRotationWhileFlying()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);
            object state = GetViewportStateViaReflection(m_SceneView);

            MethodInfo absorb = typeof(SceneViewLogicalViewportController).GetMethod(
                "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo apply = typeof(SceneViewLogicalViewportController).GetMethod(
                "ApplyLogicalViewportPhysicalState", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(absorb, Is.Not.Null);
            Assert.That(apply, Is.Not.Null);

            System.Type stateType = state.GetType();
            FieldInfo pivotField = stateType.GetField(
                "LogicalPivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            FieldInfo lastUnityPivotField = stateType.GetField(
                "LastUnityPivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            Assert.That(pivotField, Is.Not.Null);
            Assert.That(lastUnityPivotField, Is.Not.Null);

            // 安全域内の位置・大きなcameraDistanceにする。
            m_SceneView.size = 100000f;
            float cameraDistance = m_SceneView.cameraDistance;
            Assert.That(cameraDistance, Is.GreaterThan(1000f), "前提: cameraDistanceが十分大きいこと。");

            Quaternion oldRotation = Quaternion.identity;
            Vector3 cameraPos = new Vector3(10f, 20f, 30f);
            Vector3 oldPivot = cameraPos + oldRotation * new Vector3(0f, 0f, cameraDistance);
            m_SceneView.rotation = oldRotation;
            m_SceneView.pivot = oldPivot;
            // state.LogicalPivotは、いま実際にsceneView.pivotが指している値と対応させておく
            // （通常の運用どおり）。差分吸収の検証には絶対値の対応が必要なため、以前のテスト
            // のように(0,0,0)へ切り離しては、末尾のテレポート再現チェックが意味を持たない。
            SetLogicalPivotViaReflection(m_SceneView, CreatePositionFromUnity(oldPivot.x, oldPivot.y, oldPivot.z));
            lastUnityPivotField.SetValue(state, oldPivot);

            var logicalBefore = (LogicalPosition3)pivotField.GetValue(state);
            Vector3 pOld = SceneViewCameraSyncMath.ComputePivotOffset(oldRotation, cameraDistance);
            Assert.That(
                TryComputeLogicalCameraPosition(logicalBefore, pOld, out LogicalPosition3 camBefore),
                Is.True);

            // FPS Lookが実際に行う再計算(pivot = cameraPos + rotation*forward*cameraDistance)を
            // 模す。カメラ位置は変えず、回転だけ変える。isNativeFlying=trueを明示的に渡す。
            Quaternion newRotation = Quaternion.Euler(0f, 5f, 0f);
            Vector3 newPivot = cameraPos + newRotation * new Vector3(0f, 0f, cameraDistance);
            m_SceneView.rotation = newRotation;
            m_SceneView.pivot = newPivot;

            absorb.Invoke(null, new object[] { m_SceneView, state, true, Vector3.zero, true });

            var logicalAfter = (LogicalPosition3)pivotField.GetValue(state);
            Vector3 pNew = SceneViewCameraSyncMath.ComputePivotOffset(newRotation, cameraDistance);
            Assert.That(
                TryComputeLogicalCameraPosition(logicalAfter, pNew, out LogicalPosition3 camAfter),
                Is.True);

            Assert.That(
                LogicalPosition3.TryDifference(camAfter, camBefore, out LogicalVector3 diff), Is.True);
            float movedMetres = LogicalLengthAsFloat(diff);
            Assert.That(
                movedMetres, Is.LessThan(0.01f),
                "飛行中の純回転（カメラ位置は固定）では、論理カメラ位置(LogicalPivot - P)は" +
                $"ほぼ動いてはいけません（実測: {movedMetres}m動きました）。");

            // 飛行が終わったフレームで物理ピボットを再構築しても、飛行中の見た目位置から
            // 視点がテレポートしないことを確認する（RMBを離した瞬間に視点が飛ぶ不具合の
            // 直接の回帰テスト）。
            apply.Invoke(null, new object[] { m_SceneView, state, Vector3.zero, false });
            Assert.That(
                Vector3.Distance(m_SceneView.pivot, newPivot), Is.LessThan(0.1f),
                "飛行終了時の物理ピボット再構築で視点がテレポートしてはいけません" +
                $"（再構築後={m_SceneView.pivot}、期待値={newPivot}）。");
        }

        [Test]
        public void RotationChangeWithoutFlying_DoesNotFeedIntoTheLogicalPivot()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);
            object state = GetViewportStateViaReflection(m_SceneView);

            MethodInfo absorb = typeof(SceneViewLogicalViewportController).GetMethod(
                "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(absorb, Is.Not.Null);

            System.Type stateType = state.GetType();
            FieldInfo pivotField = stateType.GetField(
                "LogicalPivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            FieldInfo lastUnityPivotField = stateType.GetField(
                "LastUnityPivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            Assert.That(pivotField, Is.Not.Null);
            Assert.That(lastUnityPivotField, Is.Not.Null);

            // 安全域内の位置・大きなcameraDistanceにし、直前フレームの基準を現在値へ揃える。
            SetLogicalPivotViaReflection(m_SceneView, CreatePositionFromUnity(0f, 0f, 0f));
            m_SceneView.size = 100000f;
            float cameraDistance = m_SceneView.cameraDistance;
            Assert.That(cameraDistance, Is.GreaterThan(1000f), "前提: cameraDistanceが十分大きいこと。");

            Quaternion oldRotation = Quaternion.identity;
            Vector3 fixedCameraLookAt = new Vector3(10f, 20f, 30f);
            m_SceneView.rotation = oldRotation;
            m_SceneView.pivot = fixedCameraLookAt;
            lastUnityPivotField.SetValue(state, fixedCameraLookAt);

            var before = (LogicalPosition3)pivotField.GetValue(state);

            // オービット・角度入力欄からの明示的な回転設定を模す。pivot自体は動かさず、
            // 回転だけを変える（isNativeFlying=falseで呼ぶ）。
            Quaternion newRotation = Quaternion.Euler(0f, 5f, 0f);
            m_SceneView.rotation = newRotation;

            absorb.Invoke(null, new object[] { m_SceneView, state, true, Vector3.zero, false });

            var after = (LogicalPosition3)pivotField.GetValue(state);
            Assert.That(LogicalPosition3.TryDifference(after, before, out LogicalVector3 diff), Is.True);
            float movedMetres = LogicalLengthAsFloat(diff);
            Assert.That(
                movedMetres, Is.LessThan(0.01f),
                "飛行中でないなら、pivotが動いていないのに回転だけを変えても正本は動いてはいけません" +
                $"（実測: {movedMetres}m動きました）。");
        }

        /// <summary>
        /// 実機で観測した暴走（<c>OmniFreeFlightDriver</c>のNative速度抑止漏れにより、
        /// Unity純正のFPS分岐が入力なしにpivotへ書き込み続けた事例）の直接の回帰テストです。
        /// 旋回半径・cameraDistanceがどちらも小さいのに、桁で大きすぎるdeltaが来た場合、
        /// <c>AbsorbViewportDelta</c>の安全弁（<see cref="SceneViewLogicalViewportController.
        /// TryResolveCameraMoveBoundMetres"/>）がそれを棄却し、正本を汚染してはいけません。
        /// </summary>
        [Test]
        public void RunawayDelta_IsRejectedAndDoesNotCorruptTheLogicalPivot()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);
            object state = GetViewportStateViaReflection(m_SceneView);

            MethodInfo absorb = typeof(SceneViewLogicalViewportController).GetMethod(
                "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(absorb, Is.Not.Null);

            System.Type stateType = state.GetType();
            FieldInfo pivotField = stateType.GetField(
                "LogicalPivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            FieldInfo lastUnityPivotField = stateType.GetField(
                "LastUnityPivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            Assert.That(pivotField, Is.Not.Null);
            Assert.That(lastUnityPivotField, Is.Not.Null);

            // 実機の報告値と同条件（cameraDistanceが小さい＝旋回半径も小さい）にする。
            SetLogicalPivotViaReflection(m_SceneView, CreatePositionFromUnity(0f, 0f, 0f));
            m_SceneView.size = 1f;
            float cameraDistance = m_SceneView.cameraDistance;
            Assert.That(
                cameraDistance, Is.LessThan(10f),
                "前提: cameraDistanceが小さいこと（実機の報告値と同条件）。");

            m_SceneView.rotation = Quaternion.identity;
            m_SceneView.pivot = Vector3.zero;
            lastUnityPivotField.SetValue(state, Vector3.zero);

            var before = (LogicalPosition3)pivotField.GetValue(state);

            {
                // 実機で観測した暴走delta(約300万m)そのもの（Logs/Editor.logの実測値）。
                var runaway = new Vector3(2_809_532f, -1_008_643f, 495_396f);
                m_SceneView.pivot = runaway;

                absorb.Invoke(null, new object[] { m_SceneView, state, true, Vector3.zero, false });

                var after = (LogicalPosition3)pivotField.GetValue(state);
                Assert.That(
                    LogicalPosition3.TryDifference(after, before, out LogicalVector3 diff), Is.True);
                float movedMetres = LogicalLengthAsFloat(diff);
                Assert.That(
                    movedMetres, Is.LessThan(0.01f),
                    "旋回半径・cameraDistanceに対して桁で大きすぎるdeltaは棄却され、正本を" +
                    $"汚染してはいけません（実測: {movedMetres}m動きました）。");
            }
            {
                // 妥当な大きさのdelta（上界の範囲内）は、棄却されず従来どおり適用される。
                lastUnityPivotField.SetValue(state, m_SceneView.pivot);
                var beforePlausible = (LogicalPosition3)pivotField.GetValue(state);

                Vector3 plausible = m_SceneView.pivot + new Vector3(3f, 0f, 0f);
                m_SceneView.pivot = plausible;

                absorb.Invoke(null, new object[] { m_SceneView, state, true, Vector3.zero, false });

                var afterPlausible = (LogicalPosition3)pivotField.GetValue(state);
                Assert.That(
                    LogicalPosition3.TryDifference(
                        afterPlausible, beforePlausible, out LogicalVector3 diffPlausible),
                    Is.True);
                float movedPlausibleMetres = LogicalLengthAsFloat(diffPlausible);
                Assert.That(
                    movedPlausibleMetres, Is.EqualTo(3f).Within(0.01f),
                    "安全弁が妥当な大きさの移動まで誤って棄却してはいけません" +
                    $"（実測: {movedPlausibleMetres}m動きました）。");
            }
        }

        /// <summary>
        /// <see cref="SceneView.mouseOverWindow"/>はOSのマウス位置に基づく値でEditModeテストから
        /// 直接偽装できないため、<c>OnSceneGui</c>を通さず<c>AbsorbViewportDelta</c>を明示的な
        /// <c>isNativeFlying=true</c>で直接呼びます（<c>AbsorbViewportDelta</c>のdoc参照）。
        /// </summary>
        [Test]
        public void NativeFlying_AccumulatesTranslationAcrossMultipleFramesWithoutDeadlock()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);
            object state = GetViewportStateViaReflection(m_SceneView);

            MethodInfo apply = typeof(SceneViewLogicalViewportController).GetMethod(
                "ApplyLogicalViewportPhysicalState", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo absorb = typeof(SceneViewLogicalViewportController).GetMethod(
                "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(apply, Is.Not.Null);
            Assert.That(absorb, Is.Not.Null);

            // 表現できない位置へ置いて、原点ピン留めを起こす（既存テストと同じ手順）。
            float outsideLimit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit * 2f;
            SetLogicalPivotViaReflection(
                m_SceneView, CreatePositionFromUnity(outsideLimit, 0f, 0f));
            apply.Invoke(null, new[] { m_SceneView, state, (object)Vector3.zero, false });

            FieldInfo pivotField = state.GetType().GetField(
                "LogicalPivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            Assert.That(pivotField, Is.Not.Null);
            var frozen = (LogicalPosition3)pivotField.GetValue(state);

            // フレーム1: ピン留め直後にネイティブ飛行(isNativeFlying=true)が実際にpivotを
            // 動かした状況を模す。再構築による絶対座標のジャンプ(0→100)は破棄されるはずである。
            m_SceneView.pivot = new Vector3(100f, 0f, 0f);
            absorb.Invoke(null, new object[] { m_SceneView, state, true, Vector3.zero, true });
            var afterFrame1 = (LogicalPosition3)pivotField.GetValue(state);
            Assert.That(
                LogicalPosition3.TryDifference(afterFrame1, frozen, out LogicalVector3 frame1Diff),
                Is.True);
            Assert.That(
                frame1Diff.X, Is.EqualTo(LogicalScalar.Zero),
                "ピン留め直後の1フレーム目は、再構築による絶対座標のジャンプを破棄しなければ" +
                "なりません。");

            // フレーム2・3: 飛行中の実際の並進(各+50m)は、デッドロックせず正本へ蓄積される
            // はずである。
            m_SceneView.pivot += new Vector3(50f, 0f, 0f);
            absorb.Invoke(null, new object[] { m_SceneView, state, true, Vector3.zero, true });
            m_SceneView.pivot += new Vector3(50f, 0f, 0f);
            absorb.Invoke(null, new object[] { m_SceneView, state, true, Vector3.zero, true });
            var afterFrame3 = (LogicalPosition3)pivotField.GetValue(state);

            Assert.That(
                LogicalPosition3.TryDifference(afterFrame3, frozen, out LogicalVector3 totalDiff),
                Is.True);
            Assert.That(
                totalDiff.X, Is.EqualTo(CreateScalar(100f)),
                "飛行中はフレーム2以降の並進(合計100m)がそのまま正本へ蓄積されなければ" +
                "なりません。デッドロックすると1フレーム目以降ずっと0のまま凍結します" +
                $"（実測: {totalDiff.X}m）。");
        }

        [Test]
        public void PendingViewSync_IsConsumedOnce()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);

            var referenceObject = new GameObject("PendingViewSync Test Reference Camera");
            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                referenceObject.AddComponent<RadialCamera>();
                referenceObject.transform.position = new Vector3(10f, 20f, 30f);
                referenceObject.transform.rotation = Quaternion.Euler(5f, 15f, 0f);

                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;
                viewState.PendingViewSync = true;

                InvokeOnSceneGui(m_SceneView);

                Assert.That(
                    viewState.PendingViewSync, Is.False, "1回読んだら即座に消費されるはずです。");
                Assert.That(
                    m_SceneView.rotation, Is.EqualTo(referenceCamera.transform.rotation),
                    "1フレーム目は基準カメラの回転へ合わせるはずです。");

                // 2フレーム目: 手動オービットと同じ状況(回転を変える)を模す。
                // 同期は既に消費済みなので、上書きされずそのまま残るはずである。
                Quaternion manualRotation = Quaternion.Euler(45f, 90f, 0f);
                m_SceneView.rotation = manualRotation;
                InvokeOnSceneGui(m_SceneView);

                Assert.That(
                    m_SceneView.rotation, Is.EqualTo(manualRotation),
                    "同期済み後の手動回転は、無言で基準カメラへ戻されてはいけません" +
                    "（かつての持続的なSyncViewToCameraトグルが持っていた不具合の回帰テスト）。");
            }
            finally
            {
                Object.DestroyImmediate(referenceObject);
            }
        }

        [Test]
        public void TryMoveLogicalCamera_UpdatesLogicalPivotInBothViewportModes()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);
            object state = GetViewportStateViaReflection(m_SceneView);

            // TryGetLogicalCameraPositionはsceneView.camera.transform.positionを読みますが、
            // これはUnityの実描画サイクル（SetupCamera）でしかpivotから再計算されず、
            // ヘッドレスなEditModeテストでは更新されません。そのため往復の検証は
            // 正本(state.LogicalPivot)を直接リフレクションで読むことで行います。
            FieldInfo pivotField = state.GetType().GetField(
                "LogicalPivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            Assert.That(pivotField, Is.Not.Null);

            // cameraDistanceを0でない値にする。0だと今回直した非対称
            // （書き込みがcameraDistanceぶんのオフセットを含む）が見た目上そろってしまい、
            // 回帰があっても素通りしてしまう。
            m_SceneView.size = 10f;
            Assert.That(m_SceneView.cameraDistance, Is.GreaterThan(0f));

            Quaternion rotation = Quaternion.Euler(10f, 20f, 0f);
            Vector3 pivotOffset = rotation * new Vector3(0f, 0f, m_SceneView.cameraDistance);
            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);

            {
                //仮想ビューポート有効（対数Scene View）時。
                viewState.SceneViewMode = SceneViewWarpMode.Radial;
                LogicalPosition3 requested = CreatePosition(123f, 45f, -67f);

                Assert.That(
                    SceneViewLogicalViewportController.TryMoveLogicalCamera(
                        m_SceneView, requested, rotation),
                    Is.True);

                var pivot = (LogicalPosition3)pivotField.GetValue(state);
                AssertPositionOffset(pivot, requested, pivotOffset);
            }
            {
                //非仮想ビューポート（Unity標準Scene Viewモード）時。
                //以前はこちらだけstate.LogicalPivotを更新し忘れており、入力した位置が
                //どんな値でも正本へ反映されなかった（実機で確認済みの不具合。
                //Omniオーバーレイの位置入力欄が常に元の値へ戻って見える原因だった）。
                viewState.SceneViewMode = SceneViewWarpMode.Unity;
                LogicalPosition3 requested = CreatePosition(200f, -30f, 400f);

                Assert.That(
                    SceneViewLogicalViewportController.TryMoveLogicalCamera(
                        m_SceneView, requested, rotation),
                    Is.True);

                var pivot = (LogicalPosition3)pivotField.GetValue(state);
                AssertPositionOffset(pivot, requested, pivotOffset);
            }
        }

        /// <summary>
        /// 平行投影プレビューの論理ワープ原点は、Unityの絶対floatカメラ位置ではなく
        /// Scene Viewの論理カメラ正本へ深度offsetだけを加えます。
        /// </summary>
        [Test]
        public void TryResolveLogicalWarpOrigin_HugeLogicalCameraUsesViewportState()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);

            m_SceneView.pivot = Vector3.zero;
            m_SceneView.camera.transform.SetPositionAndRotation(
                Vector3.zero, Quaternion.identity);
            LogicalPosition3 logicalCamera = CreatePosition(
                12_466_300f, -1_890_358f, 11_746_700f);
            SetLogicalPivotViaReflection(m_SceneView, logicalCamera);

            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
            viewState.OrthoWarpDepthOffset = 7.25f;

            Assert.That(
                OrthoWarpCameraSelection.TryResolveLogicalWarpOrigin(
                    m_SceneView, viewState, out LogicalPosition3 resolved),
                Is.True);
            Assert.That(
                LogicalPosition3.TryDifference(resolved, logicalCamera,
                    out LogicalVector3 actualOffset),
                Is.True);
            Assert.That(actualOffset.X, Is.EqualTo(LogicalScalar.Zero));
            Assert.That(actualOffset.Y, Is.EqualTo(LogicalScalar.Zero));
            Assert.That(actualOffset.Z, Is.EqualTo(CreateScalar(7.25f)));
        }

        /// <summary>
        /// <see cref="SceneViewLogicalViewportController.TryReconstructObserverModeLogicalPivot"/>が
        /// <see cref="SceneViewLogicalViewportController.TryResolveObserverModeGizmoPivot"/>の
        /// 厳密な逆写像であることを確認します。
        /// </summary>
        [Test]
        public void TryReconstructObserverModeLogicalPivot_IsInverseOfTryResolveObserverModeGizmoPivot()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);

            var referenceObject = new GameObject("Observer Unmap Test Reference Camera");
            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                referenceObject.AddComponent<RadialCamera>();
                referenceObject.transform.position = new Vector3(100f, 200f, 300f);

                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;

                LogicalPosition3 original = CreatePositionFromUnity(
                    100f + 5_000_000f, 200f, 300f);
                SceneViewLogicalRenderContext context =
                    SceneViewLogicalViewportController.GetLastRenderedContext(m_SceneView.camera);

                // cameraDistance相当の非ゼロオフセットを使う。0のままだと
                // カメラ位置基準への変更（見回し不変のための修正）を素通りしてしまう。
                var physicalCameraOffset = new Vector3(0f, 0f, -42f);

                Assert.That(
                    SceneViewLogicalViewportController.TryResolveObserverModeGizmoPivot(
                        viewState, m_SceneView, context, original, physicalCameraOffset,
                        out Vector3 physicalPivot),
                    Is.True);

                Assert.That(
                    SceneViewLogicalViewportController.TryReconstructObserverModeLogicalPivot(
                        viewState, m_SceneView, context, physicalPivot, physicalCameraOffset,
                        out LogicalPosition3 recovered),
                    Is.True);

                // 許容誤差はベクトル全体の大きさ(≈5,000,000m)基準で決める。Y/Zはoriginal自体は
                // 小さい値だが、圧縮は「方向＋全体の大きさ」を経由するため、丸め誤差はどの成分にも
                // 全体の大きさに比例して現れる（RadialSettingsTests.TryMap_TryUnmap_RoundTripsが
                // 使う相対許容誤差 d*1e-6 と同じ考え方）。
                float tolerance = Mathf.Max(1f, Mathf.Abs(LogicalScalarAsFloat(original.Value.X)) * 1e-5f);
                Assert.That(
                    LogicalScalarAsFloat(recovered.Value.X),
                    Is.EqualTo(LogicalScalarAsFloat(original.Value.X)).Within(tolerance),
                    "TryUnmapはTryMapの厳密な逆写像であるべきです。");
                Assert.That(
                    LogicalScalarAsFloat(recovered.Value.Y),
                    Is.EqualTo(LogicalScalarAsFloat(original.Value.Y)).Within(tolerance));
                Assert.That(
                    LogicalScalarAsFloat(recovered.Value.Z),
                    Is.EqualTo(LogicalScalarAsFloat(original.Value.Z)).Within(tolerance));
            }
            finally
            {
                Object.DestroyImmediate(referenceObject);
            }
        }

        /// <summary>
        /// 基準カメラ(Observer)モードで安全域を超えた位置にいるとき、ネイティブ飛行(RMB+WASD)の
        /// 物理ピボット移動が、生の1:1加算ではなく<b>その地点の局所倍率で割り戻した</b>
        /// 論理メートルとして正本へ反映されることを確認します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 回帰対象は2方向あります。<b>下側</b>: 対数圧縮の深い位置（論理距離が安全域の5倍）では
        /// 圧縮曲線の微分が極端に小さいため、物理1m相当の移動は論理座標では遥かに大きい移動に
        /// 対応します。生差分をそのまま論理メートルとして加算する実装だと<c>movedMetres</c>は
        /// 1m程度にしかならず、「WASDで動いても見た目もLogicalもほぼ変わらない」不具合になります。
        /// </para>
        /// <para>
        /// <b>上側</b>: 逆に、物理ピボット全体を<c>RadialSettings.TryUnmap</c>で逆写像すると、
        /// 逆写像が指数関数であるために圧縮空間の差分がそのまま指数へ入り、1手ごとに桁が飛びます
        /// （実機の<c>verify-sceneview:observer-absorb</c>で 1.7e21 → 1.9e36 → 2.1e51 m を観測）。
        /// このテストは以前その厳密な逆写像を期待値にしていましたが、契約は
        /// <b>現在位置での一次近似（局所倍率での割り戻し）</b>へ変わりました。期待値は本番の
        /// 関数を呼ばず、カーブの数値微分から独立に組み立てます。
        /// </para>
        /// </remarks>
        [Test]
        public void ObserverWarped_AbsorbsFlightDeltaThroughLocalScaleInsteadOfRawAddition()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);

            var referenceObject = new GameObject("ObserverWarped Absorb Test Reference Camera");
            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                RadialCamera driverComponent = referenceObject.AddComponent<RadialCamera>();

                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;

                object state = GetViewportStateViaReflection(m_SceneView);
                float limit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit;
                LogicalPosition3 before = CreatePositionFromUnity(limit * 5f, 0f, 0f);
                SetLogicalPivotViaReflection(m_SceneView, before);

                MethodInfo apply = typeof(SceneViewLogicalViewportController).GetMethod(
                    "ApplyLogicalViewportPhysicalState", BindingFlags.NonPublic | BindingFlags.Static);
                Assert.That(apply, Is.Not.Null);
                apply.Invoke(null, new object[] { m_SceneView, state, Vector3.zero, false });

                FieldInfo pathField = state.GetType().GetField(
                    "PivotWritePath", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                Assert.That(pathField, Is.Not.Null);
                Assert.That(
                    pathField.GetValue(state).ToString(), Is.EqualTo("ObserverWarped"),
                    "前提: 安全域を大きく超えた位置では基準カメラ圧縮経路が使われるはずです。");

                Vector3 warpedPivotBefore = m_SceneView.pivot;

                // WASD 1フレーム分の物理移動を模す（圧縮後の座標系での移動）。
                var movement = new Vector3(1f, 0f, 0f);
                m_SceneView.pivot = warpedPivotBefore + movement;

                MethodInfo absorb = typeof(SceneViewLogicalViewportController).GetMethod(
                    "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
                Assert.That(absorb, Is.Not.Null);
                absorb.Invoke(null, new object[] { m_SceneView, state, true, Vector3.zero, true });

                FieldInfo pivotField = state.GetType().GetField(
                    "LogicalPivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                var actual = (LogicalPosition3)pivotField.GetValue(state);

                // 期待値は本番の関数を一切呼ばず、カーブの数値微分だけから独立に組み立てる
                // （同じ関数で突き合わせると恒真な検査になるため）。
                // 圧縮空間で movement だけ動いたなら、論理移動量は movement / f'(d) になる。
                RadialSettings curve = RadialSettings.FromDriver(driverComponent);
                Assert.That(
                    LogicalScalar.TryFromFloat(
                        referenceCamera.transform.position.x, out LogicalScalar referenceX),
                    Is.True);
                Assert.That(
                    LogicalScalar.TrySubtract(before.Value.X, referenceX, out LogicalScalar distanceBefore),
                    Is.True);
                float distanceBeforeMetres = LogicalScalarAsFloat(distanceBefore);
                float hMetres = Mathf.Max(Mathf.Abs(distanceBeforeMetres) * 1e-4f, 1e-6f);
                LogicalScalar h = CreateScalar(hMetres);
                Assert.That(
                    LogicalScalar.TrySubtract(distanceBefore, h, out LogicalScalar lowerCandidate),
                    Is.True);
                LogicalScalar lower = lowerCandidate.IsNegative ? LogicalScalar.Zero : lowerCandidate;
                Assert.That(
                    LogicalScalar.TryAdd(distanceBefore, h, out LogicalScalar upper),
                    Is.True);
                Assert.That(
                    LogicalScalar.TrySubtract(upper, lower, out LogicalScalar sampleSpan),
                    Is.True);
                Assert.That(curve.TryMapDistance(lower, out float mappedLower), Is.True);
                Assert.That(curve.TryMapDistance(upper, out float mappedUpper), Is.True);
                float slope = (mappedUpper - mappedLower) / LogicalScalarAsFloat(sampleSpan);
                Assert.That(slope, Is.GreaterThan(0f));

                float expectedMoved = movement.x / slope;
                Assert.That(
                    LogicalScalar.TrySubtract(actual.Value.X, before.Value.X, out LogicalScalar movedLogical),
                    Is.True);
                float movedMetres = LogicalScalarAsFloat(movedLogical);

                // 局所倍率は現在位置での一次近似なので厳密には一致しない。素朴な逆写像との差は
                // 10桁以上あるため、この幅でも「厳密な逆写像へ戻す」回帰は確実に捕まえられる。
                Assert.That(
                    movedMetres, Is.EqualTo(expectedMoved).Within(Mathf.Abs(expectedMoved) * 0.25f),
                    "ObserverWarped経路では、圧縮空間の差分をその地点の局所倍率で割り戻した" +
                    $"論理メートルが正本へ加算されなければなりません（期待 {expectedMoved}m）。" +
                    "桁で外れているなら、物理ピボット全体をTryUnmapで逆写像する実装へ" +
                    "戻っている疑いがあります。");
                Assert.That(
                    Mathf.Abs(movedMetres), Is.GreaterThan(100f),
                    "この深さの対数圧縮域では、物理1m相当の移動は論理座標で遥かに大きい移動に" +
                    "対応するはずです。100m未満なら生の1:1加算のまま（回帰）である疑いがあります" +
                    $"（実測: {movedMetres}m）。");
            }
            finally
            {
                Object.DestroyImmediate(referenceObject);
            }
        }

        /// <summary>
        /// ObserverWarped経路の吸収が、同じ移動量を何フレームに分けても実質同じ結果になる
        /// （＝経路依存で発散しない）ことを確認します。
        /// </summary>
        /// <remarks>
        /// 圧縮空間の差分をその地点の局所倍率で割り戻すのは<b>現在位置での一次近似</b>なので、
        /// 分割回数によって厳密には一致しません（分けるほど各段の基準距離が伸び、わずかに
        /// 大きく出ます）。ここで捕まえたいのはその数%のズレではなく、<b>桁が変わること</b>です。
        /// 物理ピボット全体を<c>TryUnmap</c>で逆写像していた頃は逆写像が指数関数だったため、
        /// 同じ総移動量でも分割の仕方で結果が桁で変わりました。
        /// <para>
        /// 期待値を式で書かず「同じ移動量を1回でやった結果」と突き合わせるので、
        /// 実装の数式そのものではなく<b>経路非依存性</b>という性質を直接検証できます。
        /// </para>
        /// </remarks>
        [Test]
        public void ObserverWarped_AbsorbIsIndependentOfHowTheMovementIsSplitAcrossFrames()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);

            var referenceObject = new GameObject("ObserverWarped MultiFrame Test Reference Camera");
            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                referenceObject.AddComponent<RadialCamera>();

                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;

                object state = GetViewportStateViaReflection(m_SceneView);
                float limit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit;
                LogicalPosition3 before = CreatePositionFromUnity(limit * 5f, 0f, 0f);
                SetLogicalPivotViaReflection(m_SceneView, before);

                MethodInfo apply = typeof(SceneViewLogicalViewportController).GetMethod(
                    "ApplyLogicalViewportPhysicalState", BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo absorb = typeof(SceneViewLogicalViewportController).GetMethod(
                    "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
                Assert.That(apply, Is.Not.Null);
                Assert.That(absorb, Is.Not.Null);

                FieldInfo pivotField = state.GetType().GetField(
                    "LogicalPivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);

                // 3フレームに分けて物理ピボットを動かす（飛行中を模す）。
                apply.Invoke(null, new object[] { m_SceneView, state, Vector3.zero, false });
                for (int i = 0; i < 3; i++)
                {
                    m_SceneView.pivot += new Vector3(0.3f, 0f, 0f);
                    absorb.Invoke(null, new object[] { m_SceneView, state, true, Vector3.zero, true });
                }

                var afterThreeFrames = (LogicalPosition3)pivotField.GetValue(state);

                // 同じ総移動量(0.9)を1フレームで動かした場合と比べる。同じ開始状態から
                // やり直すため、正本を戻してから順写像を呼び直す。
                SetLogicalPivotViaReflection(m_SceneView, before);
                apply.Invoke(null, new object[] { m_SceneView, state, Vector3.zero, false });
                m_SceneView.pivot += new Vector3(0.9f, 0f, 0f);
                absorb.Invoke(null, new object[] { m_SceneView, state, true, Vector3.zero, true });

                var afterSingleFrame = (LogicalPosition3)pivotField.GetValue(state);

                Assert.That(
                    LogicalPosition3.TryDifference(
                        afterThreeFrames, before, out LogicalVector3 splitDelta),
                    Is.True);
                Assert.That(
                    LogicalPosition3.TryDifference(
                        afterSingleFrame, before, out LogicalVector3 singleDelta),
                    Is.True);
                float splitMoved = LogicalScalarAsFloat(splitDelta.X);
                float singleMoved = LogicalScalarAsFloat(singleDelta.X);
                Assert.That(Mathf.Abs(singleMoved), Is.GreaterThan(0f));

                Assert.That(
                    splitMoved,
                    Is.EqualTo(singleMoved).Within(Mathf.Abs(singleMoved) * 0.25f),
                    "同じ総移動量なら、何フレームに分けても実質同じ結果にならなければなりません" +
                    $"（3分割={splitMoved}m / 1回={singleMoved}m）。桁で外れているなら、" +
                    "圧縮空間の差分を指数関数（TryUnmap）へ通す実装へ戻っている疑いがあります。");

                Assert.That(
                    Mathf.Abs(splitMoved), Is.GreaterThan(100f),
                    "3フレーム分の移動後、正本が凍結したまま（デッドロック）であってはいけません" +
                    $"（実測: {splitMoved}m）。");
            }
            finally
            {
                Object.DestroyImmediate(referenceObject);
            }
        }

        /// <summary>
        /// 基準カメラR自身が動いても、sceneView.pivot自体が不変なら、正本(LogicalPivot)は
        /// Rの移動によって変えてはいけないことを確認します（振動回帰の直接テスト）。
        /// </summary>
        /// <remarks>
        /// 当初はこのテストの逆（Rが動けば正本も追従すべき）を検証していたが、これは
        /// 「LogicalPivotは固定小数点の正本であり、ユーザーが実際にカメラを動かしたときだけ
        /// 変わるべき」という設計原則と矛盾していた。振動修正（AbsorbViewportDeltaの
        /// delta!=Vector3.zeroガード）はこの矛盾を解消する形で正しく機能しており、
        /// Rの移動への追従は表示側の順写像（TryResolveObserverModeGizmoPivot、常に現在のRを
        /// 使う）が別途担う。この分離を直接確認する。
        /// </remarks>
        [Test]
        public void ObserverWarped_LogicalPivotIsStableWhenOnlyReferenceCameraMovesWithoutPivotChange()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);

            var referenceObject = new GameObject("ObserverWarped MovingR Test Reference Camera");
            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                referenceObject.AddComponent<RadialCamera>();

                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;

                object state = GetViewportStateViaReflection(m_SceneView);
                float limit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit;
                SetLogicalPivotViaReflection(
                    m_SceneView, CreatePositionFromUnity(limit * 5f, 0f, 0f));

                MethodInfo apply = typeof(SceneViewLogicalViewportController).GetMethod(
                    "ApplyLogicalViewportPhysicalState", BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo absorb = typeof(SceneViewLogicalViewportController).GetMethod(
                    "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
                Assert.That(apply, Is.Not.Null);
                Assert.That(absorb, Is.Not.Null);

                apply.Invoke(null, new object[] { m_SceneView, state, Vector3.zero, false });

                FieldInfo pivotField = state.GetType().GetField(
                    "LogicalPivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                var before = (LogicalPosition3)pivotField.GetValue(state);
                Vector3 pivotBeforeRMoved = m_SceneView.pivot;

                // sceneView.pivotは動かさず、基準カメラR自身だけを動かす。
                referenceCamera.transform.position += new Vector3(100f, 0f, 0f);
                absorb.Invoke(null, new object[] { m_SceneView, state, true, Vector3.zero, true });

                var after = (LogicalPosition3)pivotField.GetValue(state);

                Assert.That(
                    after.Value.X, Is.EqualTo(before.Value.X),
                    "sceneView.pivotが不変なら、Rだけが動いても正本(LogicalPivot)は" +
                    "変わってはいけません（正本はユーザーが実際にカメラを動かしたときだけ変わる" +
                    "固定小数点の正本であり、Rの移動への追従は表示側の順写像が別途担います）。");

                // 表示側（順写像）は正本を変えなくても常に現在のRを使って計算し直されるため、
                // Rが動いた後は元のRを基準にした物理ピボットとは異なる値を返すはずである
                // （見た目がRの移動へ追従することの確認）。
                SceneViewLogicalRenderContext context =
                    SceneViewLogicalViewportController.GetLastRenderedContext(m_SceneView.camera);
                Assert.That(
                    SceneViewLogicalViewportController.TryResolveObserverModeGizmoPivot(
                        viewState, m_SceneView, context, after, Vector3.zero, out Vector3 pivotAfterRMoved),
                    Is.True);
                Assert.That(
                    Vector3.Distance(pivotAfterRMoved, pivotBeforeRMoved), Is.GreaterThan(1.0f),
                    "正本(LogicalPivot)を変えなくても、Rが動けば次の順写像で表示側の物理ピボットは" +
                    "Rの新しい位置へ追従して変わるはずです。");
            }
            finally
            {
                Object.DestroyImmediate(referenceObject);
            }
        }

        /// <summary>
        /// 基準カメラ(Observer)モードでも、Unity標準の見回し(FPS Look)中はカメラ位置が固定される
        /// という公式の意味論どおり、論理カメラ位置(LogicalPivot + physicalCameraOffset)が
        /// 見回しの間不変であることを確認します。
        /// </summary>
        /// <remarks>
        /// 回帰対象: pivot自身を対数圧縮の基準にしていると、FPS Look中にpivotが
        /// <c>rotation*forward*cameraDistance</c>ぶん振れるため、見回しただけで圧縮後の値が
        /// 非線形に暴れる（またはオーバーフローして正本が据え置かれる）。カメラ位置
        /// （<c>pivot + physicalCameraOffset</c>）を基準にすることで、Native経路と同じ
        /// 「見回しでは論理カメラ位置が動かない」という不変条件を保つ。
        /// </remarks>
        [Test]
        public void ObserverWarped_LogicalCameraPositionIsInvariantUnderRotationWhileFlying()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);

            var referenceObject = new GameObject("ObserverWarped Rotation Invariance Test Reference Camera");
            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                referenceObject.AddComponent<RadialCamera>();

                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;

                object state = GetViewportStateViaReflection(m_SceneView);
                float limit = (float)OmniEditorSettings.instance.CameraPivotFloatLimit;
                SetLogicalPivotViaReflection(
                    m_SceneView, CreatePositionFromUnity(limit * 5f, 0f, 0f));

                MethodInfo apply = typeof(SceneViewLogicalViewportController).GetMethod(
                    "ApplyLogicalViewportPhysicalState", BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo absorb = typeof(SceneViewLogicalViewportController).GetMethod(
                    "AbsorbViewportDelta", BindingFlags.NonPublic | BindingFlags.Static);
                Assert.That(apply, Is.Not.Null);
                Assert.That(absorb, Is.Not.Null);

                // カメラ位置(見回し中も固定)を模した、cameraDistance相当のオフセットで基準を作る。
                var offsetBefore = new Vector3(0f, 0f, -50f);
                apply.Invoke(null, new object[] { m_SceneView, state, offsetBefore, false });

                FieldInfo pathField = state.GetType().GetField(
                    "PivotWritePath", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                Assert.That(
                    pathField.GetValue(state).ToString(), Is.EqualTo("ObserverWarped"),
                    "前提: 安全域を大きく超えた位置では基準カメラ圧縮経路が使われるはずです。");

                FieldInfo pivotField = state.GetType().GetField(
                    "LogicalPivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                var logicalBefore = (LogicalPosition3)pivotField.GetValue(state);

                Vector3 pivotBefore = m_SceneView.pivot;
                // GetPhysicalCameraOffsetの定義(cameraPos - pivot)どおりカメラ位置を逆算する。
                Vector3 cameraPositionFixed = pivotBefore + offsetBefore;

                // FPS Lookが実際に行う再計算を模す。カメラ位置(cameraPositionFixed)は変えず、
                // オフセット(＝回転)だけを変える。
                var offsetAfter = new Vector3(30f, -20f, -40f);
                Vector3 pivotAfter = cameraPositionFixed - offsetAfter;
                m_SceneView.pivot = pivotAfter;

                absorb.Invoke(null, new object[] { m_SceneView, state, true, offsetAfter, true });

                var logicalAfter = (LogicalPosition3)pivotField.GetValue(state);

                // 「論理カメラ位置」(LogicalPivot + オフセット)で比較する。LogicalPivot自体は
                // オフセットの変化分だけ動くのが正しい(Native経路のAbsorbViewportDeltaと同じ仕様)。
                Assert.That(
                    AddVector3ToLogicalPosition(logicalBefore, offsetBefore, out LogicalPosition3 camBefore),
                    Is.True);
                Assert.That(
                    AddVector3ToLogicalPosition(logicalAfter, offsetAfter, out LogicalPosition3 camAfter),
                    Is.True);

                Assert.That(
                    LogicalPosition3.TryDifference(camAfter, camBefore, out LogicalVector3 diff), Is.True);
                float movedMetres = LogicalLengthAsFloat(diff);

                // 許容誤差は論理距離(≈5,000,000m)基準のTryMap/TryUnmap往復精度（
                // RadialSettingsTests.TryMap_TryUnmap_RoundTripsの相対許容誤差 d*1e-6 と同じ考え方）
                // を上回る値にする。壊れた実装なら見回しの向きでオーダー違いに暴れるため、
                // この許容誤差でも十分に検出できる。
                float tolerance = Mathf.Max(
                    10f, Mathf.Abs(LogicalScalarAsFloat(logicalBefore.Value.X)) * 1e-5f);
                Assert.That(
                    movedMetres, Is.LessThan(tolerance),
                    "FPS Look中はカメラ位置が固定されるため、回転(オフセット)だけが変わっても" +
                    "論理カメラ位置は動いてはいけません（見回しで正本が暴れる不具合の回帰テスト。" +
                    $"実測: {movedMetres}m）。");
            }
            finally
            {
                Object.DestroyImmediate(referenceObject);
            }
        }

        /// <summary>
        /// <see cref="SceneViewLogicalViewportController.TryRecenterLogicalPivot"/>が
        /// 正本を対象へ直接置き換え、現在の回転を保ったまま距離だけ更新することを確認します。
        /// </summary>
        [Test]
        public void TryRecenterLogicalPivot_SetsPivotToFocusAndKeepsRotation()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);

            // 自己中心(Radial)モードは既定なので、UseGameCameraAsWarpCenterは設定しない。
            Quaternion rotationBefore = Quaternion.Euler(12f, 34f, 0f);
            m_SceneView.rotation = rotationBefore;

            // 最大級の球（約2.5e7m規模）を模した、原点から遠く離れた対象。
            LogicalPosition3 focus = CreatePositionFromUnity(1.0e7f, 2.0e7f, -3.0e7f);

            bool ok = SceneViewLogicalViewportController.TryRecenterLogicalPivot(
                m_SceneView, focus, 12.5f);

            Assert.That(ok, Is.True);
            Assert.That(m_SceneView.rotation, Is.EqualTo(rotationBefore),
                "再センタリングは回転を変えてはいけません（Unityのカメラモデルeye=pivot-" +
                "rotation*forward*cameraDistanceにより、pivotを対象へ置くだけで自動的に" +
                "対象を中心に据えた位置へ収まるはずです）。");

            object state = GetViewportStateViaReflection(m_SceneView);
            var pivotField = state.GetType().GetField(
                "LogicalPivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            var logicalPivot = (LogicalPosition3)pivotField.GetValue(state);

            Assert.That(
                LogicalPosition3.TryDifference(logicalPivot, focus, out LogicalVector3 diff),
                Is.True);
            float driftMetres = LogicalLengthAsFloat(diff);
            Assert.That(
                driftMetres, Is.LessThan(1f),
                "正本(LogicalPivot)は対象の論理位置と厳密に一致しなければなりません" +
                $"（実測ズレ: {driftMetres}m）。");
        }

        /// <summary>
        /// 最大級の球（約2.5e7m、安全域1,000,000mの外）にオービット中心を合わせた状態で
        /// ホイール接近の複数ノッチを模して繰り返し再センタリングしても、物理ピボットが
        /// 振動域（float32のulpが粗くなる1e7規模）へ飛ばず、正本(LogicalPivot)が対象の
        /// 論理位置と厳密に一致し続けることを確認します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 対象自体が安全域(<see cref="OmniEditorSettings.CameraPivotFloatLimit"/>、既定
        /// 1,000,000m)の外にあるため、<c>state.LogicalPivot</c>をその対象へ厳密に一致させる
        /// （＝再センタリング）と、物理ピボットは<b>意図的に</b>原点へピン留めされます。
        /// これはこのアーキテクチャの設計どおりの状態であり、メインのジオメトリ描画は
        /// ピン留めとは無関係に固定小数点の正本から再構成されるため、ピン留め自体は不具合では
        /// ありません。この回帰テストが検証するのは「ピン留めが起きないこと」ではなく、
        /// **ピン留め中もUnity座標(物理ピボット)がfloat32の振動域(概ね1e7m)へ飛ばないこと**
        /// （＝原点付近の小さい値に固定され続けること）と、**正本が対象からズレないこと**です。
        /// </para>
        /// <para>
        /// 本セッションの発端になった実機不具合（原点距離1.72e7mでRMB+Sすると振動する）は、
        /// 飛行中に再構築が止まりUnity純正のfloatピボットが無防備に伸び続けたことが原因でした。
        /// 独自飛行・接近ドライバはどちらも再構築(ApplyLogicalViewportPhysicalState)を
        /// 毎回走らせるため、その伸び続ける経路自体が構造的に存在しません。
        /// </para>
        /// </remarks>
        [Test]
        public void TryRecenterLogicalPivot_RepeatedApproachAcrossHugeScaleRangeDoesNotVibrate()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);

            LogicalPosition3 focus = CreatePositionFromUnity(2.5e7f, 0f, 0f);
            float distance = 2.5e7f;

            for (int notch = 0; notch < 48; notch++)
            {
                distance *= 0.7f;
                float newSize = Mathf.Max(distance, 1e-3f);

                bool ok = SceneViewLogicalViewportController.TryRecenterLogicalPivot(
                    m_SceneView, focus, newSize);
                Assert.That(ok, Is.True, $"ノッチ{notch}で再センタリングが失敗しました。");

                // 物理ピボット(Unity座標)がfloat32のulpが粗くなる領域(概ね1e7m超)へ
                // 一度も入らないこと。対象自体が安全域の外にある間は原点へピン留めされる
                // （＝ゼロに近い、安全な小さい値になる）ため、この上限には常に収まるはずである。
                Assert.That(
                    m_SceneView.pivot.magnitude, Is.LessThan(1.0e7f),
                    $"ノッチ{notch}で物理ピボットが振動域まで伸びました: {m_SceneView.pivot}");

                // 正本(LogicalPivot)は、物理ピボットがピン留めされているかどうかに関わらず、
                // 対象の論理位置と厳密に一致し続けなければならない。
                object state = GetViewportStateViaReflection(m_SceneView);
                var pivotField = state.GetType().GetField(
                    "LogicalPivot",
                    BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                var logicalPivot = (LogicalPosition3)pivotField.GetValue(state);
                Assert.That(
                    LogicalPosition3.TryDifference(logicalPivot, focus, out LogicalVector3 diff),
                    Is.True);
                float driftMetres = LogicalLengthAsFloat(diff);
                Assert.That(
                    driftMetres, Is.LessThan(1f),
                    $"ノッチ{notch}で正本が対象からズレました（実測: {driftMetres}m）。");
            }

            Assert.That(distance, Is.LessThan(1f),
                "48ノッチ後、最小級(1m未満)まで到達しているはずです。");
        }

        /// <summary>
        /// 対象が安全域(既定1,000,000m)の内側にある間は、繰り返し再センタリングしても
        /// 一度もピン留めされず、Unity座標(物理ピボット)とLogical座標(正本)が
        /// どちらも矛盾なく対象への接近を反映し続けることを確認します。
        /// </summary>
        /// <remarks>
        /// 「Logical座標だけが動く／Unity座標だけが動く」という乖離が起きないことの
        /// 直接の回帰テストです。安全域の内側では表現不能になる理由が無いため、
        /// 毎ノッチ<c>IsLogicalPositionRepresentable</c>がtrueのまま、かつ物理ピボットが
        /// 対象(Origin基準)と整合した値であり続けるはずです。
        /// </remarks>
        [Test]
        public void TryRecenterLogicalPivot_WithinSafeZoneNeverPinsAndTracksBothCoordinates()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
            viewState.SceneViewMode = SceneViewWarpMode.Radial;
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);

            LogicalPosition3 focus = CreatePositionFromUnity(500000f, 0f, 0f);
            float distance = 200000f;

            for (int notch = 0; notch < 20; notch++)
            {
                distance *= 0.7f;
                float newSize = Mathf.Max(distance, 1e-3f);

                bool ok = SceneViewLogicalViewportController.TryRecenterLogicalPivot(
                    m_SceneView, focus, newSize);
                Assert.That(ok, Is.True, $"ノッチ{notch}で再センタリングが失敗しました。");

                Assert.That(
                    SceneViewLogicalViewportController.IsLogicalPositionRepresentable(m_SceneView),
                    Is.True,
                    $"ノッチ{notch}で安全域の内側にもかかわらずピン留めされました。");

                // Unity座標(物理ピボット)は対象(500000, 0, 0)へ収束しているはずである
                // （Origin=0前提。cameraDistanceが縮むほどpivotはfocusへ近づく）。
                Assert.That(
                    m_SceneView.pivot.x, Is.EqualTo(500000.0f).Within(1.0f),
                    $"ノッチ{notch}でUnity座標が対象と一致しません: {m_SceneView.pivot}");
            }
        }

        /// <summary>
        /// 巨大多軸Logicalカメラの標準回帰テストです。X=1.24663e7m、Y=-1.890358e6m、
        /// Z=1.17467e7m（原点距離約1.72e7m）から毎フレームわずかな並進を続けても、
        /// 物理ピボットがfloat32のulpが粗くなる領域(概ね1e7m超)へ一度も入らないことを確認します。
        /// </summary>
        /// <remarks>
        /// <see cref="SceneViewLogicalViewportController.TryTranslateLogicalCamera"/>は
        /// <see cref="OmniFreeFlightDriver.ApplyFrameMovement"/>が毎フレーム呼ぶのと同じAPIです。
        /// 独自飛行は「移動量が0でも必ず呼ぶ」ことで再構築(ApplyLogicalViewportPhysicalState)を
        /// 毎フレーム走らせるため、物理ピボットは常に安全域（表現可能な限り）か、
        /// 表現不能なら原点付近へピン留めされたままになり、Unity純正のFPS Lookが無防備に
        /// 生み出していた1240万規模の暴走（float32 ulp≈1mでの量子化振動）が構造的に
        /// 起こり得ないことを確認します。
        /// </remarks>
        [Test]
        public void HugeMultiAxisLogicalCamera_RepeatedFlightKeepsPhysicalPivotSafe()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);

            // 実機で報告された座標そのもの（原点距離1.72327E+07m）。
            SetLogicalPivotViaReflection(
                m_SceneView, CreatePositionFromUnity(1.2466300e7f, -1.890358e6f, 1.1746700e7f));

            for (int frame = 0; frame < 60; frame++)
            {
                // WASD相当の小さな並進（毎フレーム約1m、実際のRMB+WASD飛行と同程度の規模）。
                LogicalVector3 translation = CreateVector(1f, 0f, -0.5f);

                bool ok = SceneViewLogicalViewportController.TryTranslateLogicalCamera(
                    m_SceneView, translation);
                Assert.That(ok, Is.True, $"フレーム{frame}で並進の適用が失敗しました。");

                Assert.That(
                    m_SceneView.pivot.magnitude, Is.LessThan(1.0e7f),
                    $"フレーム{frame}で物理ピボットが振動域まで伸びました: {m_SceneView.pivot}" +
                    "（Unity純正FPS Lookのfloat32量子化振動と同じ症状が再現しています）。");
            }
        }

        /// <summary>
        /// 基準カメラ(Observer)モードでも、ホイール接近の再センタリングが変形なく機能する
        /// ことを確認します（カメラ基準の切り替えで変形が起きないことの回帰テスト）。
        /// </summary>
        [Test]
        public void TryRecenterLogicalPivot_WorksWithObserverModeReferenceCamera()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);

            var referenceObject = new GameObject("TryRecenterLogicalPivot Observer Reference Camera");
            try
            {
                Camera referenceCamera = referenceObject.AddComponent<Camera>();
                referenceObject.AddComponent<RadialCamera>();

                OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
                viewState.UseGameCameraAsWarpCenter = true;
                viewState.WarpCameraOverride = referenceCamera;

                LogicalPosition3 focus = CreatePositionFromUnity(300f, 0f, 0f);

                bool ok = SceneViewLogicalViewportController.TryRecenterLogicalPivot(
                    m_SceneView, focus, 5f);

                Assert.That(ok, Is.True,
                    "基準カメラ(Observer)モードでも再センタリングは失敗してはいけません。");

                object state = GetViewportStateViaReflection(m_SceneView);
                var pivotField = state.GetType().GetField(
                    "LogicalPivot",
                    BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                var logicalPivot = (LogicalPosition3)pivotField.GetValue(state);
                Assert.That(
                    LogicalPosition3.TryDifference(logicalPivot, focus, out LogicalVector3 diff),
                    Is.True);
                float driftMetres = LogicalLengthAsFloat(diff);
                Assert.That(
                    driftMetres, Is.LessThan(1f),
                    $"基準カメラモードでも正本は対象と一致しなければなりません（実測: {driftMetres}m）。");
            }
            finally
            {
                Object.DestroyImmediate(referenceObject);
            }
        }

        /// <summary>
        /// 非仮想ビューポート（標準モード）では、<c>Vector3.zero</c>ではなく対象の
        /// 実Unity座標へpivotを直接置き換えることを確認します（仮想ビューポート用の
        /// プレースホルダパターンを誤って標準モードへ適用しないことの回帰テスト）。
        /// </summary>
        [Test]
        public void TryRecenterLogicalPivot_NonVirtualViewportSetsRealUnityPosition()
        {
            CreateHiddenSceneView();
            OmniViewState viewState = OmniViewStateRegistry.GetOrCreate(m_SceneView);
            viewState.SceneViewMode = SceneViewWarpMode.Unity;
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);

            LogicalPosition3 focus = CreatePositionFromUnity(123f, 45f, -67f);

            bool ok = SceneViewLogicalViewportController.TryRecenterLogicalPivot(
                m_SceneView, focus, 10f);

            Assert.That(ok, Is.True);
            Assert.That(m_SceneView.pivot.x, Is.EqualTo(123.0f).Within(1e-3f));
            Assert.That(m_SceneView.pivot.y, Is.EqualTo(45.0f).Within(1e-3f));
            Assert.That(m_SceneView.pivot.z, Is.EqualTo(-67.0f).Within(1e-3f));
            Assert.That(m_SceneView.size, Is.EqualTo(10.0f).Within(1e-3f));
        }

        /// <summary>
        /// <c>OnSceneGui</c>をリフレクションで1回呼びます。差分吸収はここにしかありません。
        /// </summary>
        private static void InvokeOnSceneGui(SceneView sceneView)
        {
            MethodInfo onSceneGui=typeof(SceneViewLogicalViewportController).GetMethod(
                "OnSceneGui",BindingFlags.NonPublic|BindingFlags.Static);
            Assert.That(onSceneGui,Is.Not.Null);
            onSceneGui.Invoke(null,new object[]{sceneView});
        }

        private void CreateHiddenSceneView()
        {
            m_SceneView = ScriptableObject.CreateInstance<SceneView>();
        }

        /// <summary>
        /// <see cref="RadialGlobalRenderSystem.SupportsSceneViewLogicalViewport"/>を確実に
        /// true にします。
        /// </summary>
        /// <remarks>
        /// このテストが検証したいのは<c>ResolveRenderContext</c>/<c>GetLastRenderedContext</c>の
        /// 凍結契約であり、テスト実行時にたまたまどのシーンが開かれているかに結果が左右されては
        /// いけません。<c>Omni/RadialGlobalLit</c>（<c>_RadialGlobal_UseRadialTransform</c>プロパティを持つ、プロジェクト本物のRadial
        /// シェーダー）を使ったRendererを自前で用意し、判定条件を毎回満たします。
        /// </remarks>
        private void EnsureRadialViewportSupport()
        {
            Shader shader = Shader.Find("Omni/RadialGlobalLit");
            Assert.That(shader, Is.Not.Null,
                "Omni/RadialGlobalLit が見つかりません。Tools > Omni > Generate All SRP Shaders " +
                "を実行済みか確認してください。");

            m_RadialMaterial = new Material(shader);
            m_RadialRenderer = GameObject.CreatePrimitive(PrimitiveType.Cube);
            m_RadialRenderer.name = "SceneViewLogicalRenderContextCacheTests Radial Renderer";
            m_RadialRenderer.GetComponent<MeshRenderer>().sharedMaterial = m_RadialMaterial;
            RadialGlobalRenderSystem.MarkDirty();

            Assert.That(RadialGlobalRenderSystem.SupportsSceneViewLogicalViewport(), Is.True,
                "自前で用意したRadialレンダラーでもSupportsSceneViewLogicalViewportがfalseでした。" +
                "シェーダーのプロパティ構成が変わった可能性があります。");
        }

        private static void SetLogicalPivotViaReflection(SceneView sceneView, LogicalPosition3 pivot)
        {
            FieldInfo statesField = typeof(SceneViewLogicalViewportController).GetField(
                "States", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(statesField, Is.Not.Null, "States フィールドが見つかりません。");

            var states = (IDictionary)statesField.GetValue(null);
            EntityId id = sceneView.GetEntityId();
            Assert.That(states.Contains(id), Is.True,
                "先に ResolveRenderContext を呼び、ViewportState を作成しておく必要があります。");

            object viewportState = states[id];
            FieldInfo pivotField = viewportState.GetType().GetField(
                "LogicalPivot", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.That(pivotField, Is.Not.Null, "LogicalPivot フィールドが見つかりません。");

            pivotField.SetValue(viewportState, pivot);
        }

        private static object GetViewportStateViaReflection(SceneView sceneView)
        {
            FieldInfo statesField=typeof(SceneViewLogicalViewportController).GetField(
                "States",BindingFlags.NonPublic|BindingFlags.Static);
            Assert.That(statesField,Is.Not.Null);
            var states=(IDictionary)statesField.GetValue(null);
            Assert.That(states.Contains(sceneView.GetEntityId()),Is.True);
            return states[sceneView.GetEntityId()];
        }

        private static LogicalScalar CreateScalar(float value)
        {
            Assert.That(LogicalScalar.TryFromFloat(value, out LogicalScalar logical), Is.True);
            return logical;
        }

        private static LogicalVector3 CreateVector(float x, float y, float z)
        {
            Assert.That(
                LogicalVector3.TryFromFloat3(new float3(x, y, z), out LogicalVector3 logical),
                Is.True);
            return logical;
        }

        private static LogicalPosition3 CreatePosition(float x, float y, float z)
        {
            return new LogicalPosition3(CreateVector(x, y, z));
        }

        private static LogicalPosition3 CreatePositionFromUnity(float x, float y, float z)
        {
            Assert.That(
                LogicalPosition3.TryFromFloat3(new float3(x, y, z), out LogicalPosition3 logical),
                Is.True);
            return logical;
        }

        private static float LogicalScalarAsFloat(in LogicalScalar value)
        {
            Assert.That(value.TryToFloat(out float result), Is.True);
            return result;
        }

        private static float LogicalLengthAsFloat(in LogicalVector3 value)
        {
            Assert.That(LogicalVector3.TryLength(value, out LogicalScalar length), Is.True);
            return LogicalScalarAsFloat(length);
        }

        private static void AssertPositionOffset(
            in LogicalPosition3 position, in LogicalPosition3 basePosition, Vector3 expectedOffset)
        {
            Assert.That(
                LogicalPosition3.TryDifference(position, basePosition, out LogicalVector3 actualOffset),
                Is.True);
            Assert.That(
                LogicalVector3.TryFromFloat3(
                    new float3(expectedOffset.x, expectedOffset.y, expectedOffset.z),
                    out LogicalVector3 expectedLogicalOffset),
                Is.True);
            Assert.That(actualOffset.X, Is.EqualTo(expectedLogicalOffset.X));
            Assert.That(actualOffset.Y, Is.EqualTo(expectedLogicalOffset.Y));
            Assert.That(actualOffset.Z, Is.EqualTo(expectedLogicalOffset.Z));
        }

        /// <summary>
        /// <c>logicalPivot - pivotOffset</c>（論理カメラ位置）を計算します。
        /// <see cref="SceneViewLogicalViewportController"/>内部の<c>TryAddUnityDelta</c>と
        /// 同じ式ですが、privateなためテスト側で直接組み立てます。
        /// </summary>
        private static bool TryComputeLogicalCameraPosition(
            LogicalPosition3 logicalPivot, Vector3 pivotOffset, out LogicalPosition3 result)
        {
            result = LogicalPosition3.Zero;
            if (!LogicalVector3.TryFromFloat3(
                    new float3(-pivotOffset.x, -pivotOffset.y, -pivotOffset.z),
                    out LogicalVector3 logicalOffset))
            {
                return false;
            }

            return LogicalPosition3.TryAdd(logicalPivot, logicalOffset, out result);
        }

        /// <summary>
        /// <c>position + delta</c>を計算します。<c>SceneViewLogicalViewportController</c>内部の
        /// <c>TryAddUnityDelta</c>と同じ式ですが、privateなためテスト側で直接組み立てます。
        /// </summary>
        private static bool AddVector3ToLogicalPosition(
            LogicalPosition3 position, Vector3 delta, out LogicalPosition3 result)
        {
            result = LogicalPosition3.Zero;
            if (!LogicalVector3.TryFromFloat3(
                    new float3(delta.x, delta.y, delta.z), out LogicalVector3 logicalDelta))
            {
                return false;
            }

            return LogicalPosition3.TryAdd(position, logicalDelta, out result);
        }
    }
}
