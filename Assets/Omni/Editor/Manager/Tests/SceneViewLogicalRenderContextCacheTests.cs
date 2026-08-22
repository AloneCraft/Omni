using System.Collections;
using System.Reflection;
using NUnit.Framework;
using Omni;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.State;
using ScaleSpace;
using ScaleSpace.Render;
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
            Assert.That(
                cached.LogicalPivot.Value.X.ToDouble(),
                Is.EqualTo(resolved.LogicalPivot.Value.X.ToDouble()).Within(1e-9));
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
            SetLogicalPivotViaReflection(m_SceneView, CreatePosition(9_000_000.0, 1.0, 2.0));

            SceneViewLogicalRenderContext frozen =
                SceneViewLogicalViewportController.GetLastRenderedContext(m_SceneView.camera);

            Assert.That(
                frozen.LogicalPivot.Value.X.ToDouble(),
                Is.EqualTo(renderTimeContext.LogicalPivot.Value.X.ToDouble()).Within(1e-9),
                "GetLastRenderedContextは、後からstate.LogicalPivotが書き換わっても" +
                "影響を受けてはいけません。");

            // 対照: ResolveRenderContextを直接呼べば、書き換え後の新しい値が返ることを確認する。
            // これでGetLastRenderedContextとの違いが本物であることが分かる。
            SceneViewLogicalRenderContext freshlyResolved =
                SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);
            Assert.That(
                freshlyResolved.LogicalPivot.Value.X.ToDouble(),
                Is.EqualTo(9_000_000.0).Within(1e-9));

            // そして、その新しい値は次のGetLastRenderedContextへ反映される（凍結の更新）。
            SceneViewLogicalRenderContext refrozen =
                SceneViewLogicalViewportController.GetLastRenderedContext(m_SceneView.camera);
            Assert.That(
                refrozen.LogicalPivot.Value.X.ToDouble(),
                Is.EqualTo(9_000_000.0).Within(1e-9));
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
            double limit=OmniEditorSettings.instance.CameraPivotFloatLimit;
            double margin=Mathf.Max(10.0f,(float)(limit*0.001));

            double3 safeLogical=LogicalFloatOrigin.UnityToLogical(
                new double3(limit-margin,0.0,0.0));
            LogicalPosition3 safe=CreatePosition(
                safeLogical.x,safeLogical.y,safeLogical.z);
            Assert.That(
                SceneViewLogicalViewportController.TryResolveNativeGizmoPivot(
                    safe,new Vector3(5.0f,0.0f,0.0f),limit,out Vector3 unityPivot),
                Is.True);
            Assert.That(unityPivot.x,Is.EqualTo((float)(limit-margin)).Within(0.01f));

            Assert.That(
                SceneViewLogicalViewportController.TryResolveNativeGizmoPivot(
                    safe,new Vector3((float)(margin*2.0),0.0f,0.0f),limit,out Vector3 _),
                Is.False,"ピボットが安全でもカメラ位置がFloatLimit外なら退避が必要です。");

            double3 unsafeLogical=LogicalFloatOrigin.UnityToLogical(
                new double3(limit+margin,0.0,0.0));
            LogicalPosition3 unsafePivot=CreatePosition(
                unsafeLogical.x,unsafeLogical.y,unsafeLogical.z);
            Assert.That(
                SceneViewLogicalViewportController.TryResolveNativeGizmoPivot(
                    unsafePivot,Vector3.zero,limit,out Vector3 _),
                Is.False);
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
            double outsideLimit=OmniEditorSettings.instance.CameraPivotFloatLimit*2.0;

            m_SceneView.drawGizmos=true;
            m_SecondSceneView.drawGizmos=true;
            SetLogicalPivotViaReflection(
                m_SceneView,CreatePositionFromUnity(outsideLimit,0.0,0.0));
            SetLogicalPivotViaReflection(
                m_SecondSceneView,CreatePositionFromUnity(10.0,0.0,0.0));
            apply.Invoke(null,new[]{m_SceneView,firstState,(object)Vector3.zero});
            apply.Invoke(null,new[]{m_SecondSceneView,secondState,(object)Vector3.zero});

            Assert.That(m_SceneView.drawGizmos,Is.False);
            Assert.That(m_SecondSceneView.drawGizmos,Is.True);

            SetLogicalPivotViaReflection(
                m_SceneView,CreatePositionFromUnity(10.0,0.0,0.0));
            apply.Invoke(null,new[]{m_SceneView,firstState,(object)Vector3.zero});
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
            double outsideLimit=
                OmniEditorSettings.instance.CameraPivotFloatLimit*2.0;
            SetLogicalPivotViaReflection(
                m_SceneView,CreatePositionFromUnity(outsideLimit,0.0,0.0));
            apply.Invoke(null,new[]{m_SceneView,state,(object)Vector3.zero});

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
                after.Value.X.ToDouble(),Is.EqualTo(before.Value.X.ToDouble()).Within(1e-6),
                "ピン留め明けのpivotは差分ではなく絶対座標です。正本へ加算してはいけません。");
            Assert.That(
                after.Value.Y.ToDouble(),Is.EqualTo(before.Value.Y.ToDouble()).Within(1e-6));
            Assert.That(
                after.Value.Z.ToDouble(),Is.EqualTo(before.Value.Z.ToDouble()).Within(1e-6));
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
            double outsideLimit=OmniEditorSettings.instance.CameraPivotFloatLimit*2.0;
            SetLogicalPivotViaReflection(
                m_SceneView,CreatePositionFromUnity(outsideLimit,0.0,0.0));
            apply.Invoke(null,new[]{m_SceneView,state,(object)Vector3.zero});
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
        /// <c>isNativeFlying=true</c>で直接呼びます。この相殺はFPS Look中（
        /// <c>isNativeFlying=true</c>）だけ意味を持つため、それ以外（オービット・角度入力欄からの
        /// 明示的な回転設定）では検証しません（<c>RotationChangeWithoutFlying_...</c>参照）。
        /// </summary>
        [Test]
        public void RotationOnlySwing_DoesNotFeedIntoTheLogicalPivotWhileFlying()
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
            FieldInfo rotationField = stateType.GetField(
                "Rotation", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            FieldInfo distanceField = stateType.GetField(
                "Distance", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            Assert.That(pivotField, Is.Not.Null);
            Assert.That(lastUnityPivotField, Is.Not.Null);
            Assert.That(rotationField, Is.Not.Null);
            Assert.That(distanceField, Is.Not.Null);

            // 安全域内の位置・大きなcameraDistanceにし、直前フレームの基準
            // (Rotation/Distance/LastUnityPivot)をすべて現在値へ揃える。
            SetLogicalPivotViaReflection(m_SceneView, CreatePositionFromUnity(0.0, 0.0, 0.0));
            m_SceneView.size = 100000f;
            float cameraDistance = m_SceneView.cameraDistance;
            Assert.That(cameraDistance, Is.GreaterThan(1000f), "前提: cameraDistanceが十分大きいこと。");

            Quaternion oldRotation = Quaternion.identity;
            Vector3 cameraPos = new Vector3(10f, 20f, 30f);
            Vector3 oldPivot = cameraPos + oldRotation * new Vector3(0f, 0f, cameraDistance);
            m_SceneView.rotation = oldRotation;
            m_SceneView.pivot = oldPivot;
            lastUnityPivotField.SetValue(state, oldPivot);
            rotationField.SetValue(state, oldRotation);
            distanceField.SetValue(state, cameraDistance);

            var before = (LogicalPosition3)pivotField.GetValue(state);

            // FPS Lookが実際に行う再計算(pivot = cameraPos + rotation*forward*cameraDistance)を
            // 模す。カメラ位置は変えず、回転だけ変える。isNativeFlying=trueを明示的に渡す。
            Quaternion newRotation = Quaternion.Euler(0f, 5f, 0f);
            Vector3 newPivot = cameraPos + newRotation * new Vector3(0f, 0f, cameraDistance);
            m_SceneView.rotation = newRotation;
            m_SceneView.pivot = newPivot;

            absorb.Invoke(null, new object[] { m_SceneView, state, true, Vector3.zero, true });

            var after = (LogicalPosition3)pivotField.GetValue(state);
            Assert.That(LogicalPosition3.TryDifference(after, before, out LogicalVector3 diff), Is.True);
            double movedMetres = math.length(new double3(
                diff.X.ToDouble(), diff.Y.ToDouble(), diff.Z.ToDouble()));
            Assert.That(
                movedMetres, Is.LessThan(0.01),
                "飛行中は、回転だけでピボットがスイングしても正本はほぼ動いてはいけません" +
                $"（実測: {movedMetres}m動きました）。");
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
            FieldInfo rotationField = stateType.GetField(
                "Rotation", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            FieldInfo distanceField = stateType.GetField(
                "Distance", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            Assert.That(pivotField, Is.Not.Null);
            Assert.That(lastUnityPivotField, Is.Not.Null);
            Assert.That(rotationField, Is.Not.Null);
            Assert.That(distanceField, Is.Not.Null);

            // 安全域内の位置・大きなcameraDistanceにし、直前フレームの基準を現在値へ揃える。
            // ただしstate.Rotationは意図的に「古い」値のまま残す
            // （TryMoveLogicalCameraがOnSceneGuiの末尾を経由せずpivot・正本だけをその場で
            // 更新し、state.Rotation/Distanceの更新は次のOnSceneGuiまで遅れる、という
            // 実際の不具合状況を再現するため）。
            SetLogicalPivotViaReflection(m_SceneView, CreatePositionFromUnity(0.0, 0.0, 0.0));
            m_SceneView.size = 100000f;
            float cameraDistance = m_SceneView.cameraDistance;
            Assert.That(cameraDistance, Is.GreaterThan(1000f), "前提: cameraDistanceが十分大きいこと。");

            Quaternion oldRotation = Quaternion.identity;
            Vector3 fixedCameraLookAt = new Vector3(10f, 20f, 30f);
            m_SceneView.rotation = oldRotation;
            m_SceneView.pivot = fixedCameraLookAt;
            lastUnityPivotField.SetValue(state, fixedCameraLookAt);
            rotationField.SetValue(state, oldRotation);
            distanceField.SetValue(state, cameraDistance);

            var before = (LogicalPosition3)pivotField.GetValue(state);

            // オービット・角度入力欄からの明示的な回転設定を模す。pivot自体は動かさず、
            // 回転だけを変える（state.Rotationは古いまま、isNativeFlying=falseで呼ぶ）。
            Quaternion newRotation = Quaternion.Euler(0f, 5f, 0f);
            m_SceneView.rotation = newRotation;

            absorb.Invoke(null, new object[] { m_SceneView, state, true, Vector3.zero, false });

            var after = (LogicalPosition3)pivotField.GetValue(state);
            Assert.That(LogicalPosition3.TryDifference(after, before, out LogicalVector3 diff), Is.True);
            double movedMetres = math.length(new double3(
                diff.X.ToDouble(), diff.Y.ToDouble(), diff.Z.ToDouble()));
            Assert.That(
                movedMetres, Is.LessThan(0.01),
                "飛行中でないなら、pivotが動いていないのに回転だけを変えても正本は動いてはいけません" +
                $"（実測: {movedMetres}m動きました。架空のrotationOnlyDelta相殺による回帰）。");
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
            double outsideLimit = OmniEditorSettings.instance.CameraPivotFloatLimit * 2.0;
            SetLogicalPivotViaReflection(
                m_SceneView, CreatePositionFromUnity(outsideLimit, 0.0, 0.0));
            apply.Invoke(null, new[] { m_SceneView, state, (object)Vector3.zero });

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
                frame1Diff.X.ToDouble(), Is.EqualTo(0.0).Within(1e-3),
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
                totalDiff.X.ToDouble(), Is.EqualTo(100.0).Within(1e-3),
                "飛行中はフレーム2以降の並進(合計100m)がそのまま正本へ蓄積されなければ" +
                "なりません。デッドロックすると1フレーム目以降ずっと0のまま凍結します" +
                $"（実測: {totalDiff.X.ToDouble()}m）。");
        }

        [Test]
        public void NotifyOriginShifted_PreventsNextFrameFromDoubleApplyingTheRebase()
        {
            CreateHiddenSceneView();
            EnsureRadialViewportSupport();
            SceneViewLogicalViewportController.ResolveRenderContext(m_SceneView.camera);
            object state = GetViewportStateViaReflection(m_SceneView);

            FieldInfo pivotField = state.GetType().GetField(
                "LogicalPivot", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            Assert.That(pivotField, Is.Not.Null);

            // 直前フレームの基準(LastUnityPivot)を現在値へ揃える。
            SetLogicalPivotViaReflection(m_SceneView, CreatePositionFromUnity(100.0, 0.0, 0.0));
            m_SceneView.pivot = new Vector3(100f, 0f, 0f);
            InvokeOnSceneGui(m_SceneView);

            var before = (LogicalPosition3)pivotField.GetValue(state);

            // SceneViewOriginPivotTracker.OnRootsShiftedと同じ順序を模す:
            // pivotを動かしてからNotifyOriginShiftedを呼ぶ。
            var delta = new Vector3(50f, 0f, 0f);
            m_SceneView.pivot += delta;
            SceneViewLogicalViewportController.NotifyOriginShifted(m_SceneView, delta);

            InvokeOnSceneGui(m_SceneView);

            var after = (LogicalPosition3)pivotField.GetValue(state);
            Assert.That(LogicalPosition3.TryDifference(after, before, out LogicalVector3 diff), Is.True);
            double movedMetres = math.length(new double3(
                diff.X.ToDouble(), diff.Y.ToDouble(), diff.Z.ToDouble()));
            Assert.That(
                movedMetres, Is.LessThan(0.01),
                "Float Originのリベースはこの通知で吸収されるべきで、次のAbsorbViewportDeltaが" +
                $"それを二重適用してはいけません（実測: {movedMetres}m動きました）。");
        }

        [Test]
        public void PendingViewSync_IsConsumedExactlyOnce()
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
                var requested = new double3(123.0, 45.0, -67.0);

                Assert.That(
                    SceneViewLogicalViewportController.TryMoveLogicalCamera(
                        m_SceneView, requested, rotation),
                    Is.True);

                var pivot = (LogicalPosition3)pivotField.GetValue(state);
                Assert.That(
                    pivot.Value.X.ToDouble(), Is.EqualTo(requested.x + pivotOffset.x).Within(1e-2));
                Assert.That(
                    pivot.Value.Y.ToDouble(), Is.EqualTo(requested.y + pivotOffset.y).Within(1e-2));
                Assert.That(
                    pivot.Value.Z.ToDouble(), Is.EqualTo(requested.z + pivotOffset.z).Within(1e-2));
            }
            {
                //非仮想ビューポート（Unity標準Scene Viewモード）時。
                //以前はこちらだけstate.LogicalPivotを更新し忘れており、入力した位置が
                //どんな値でも正本へ反映されなかった（実機で確認済みの不具合。
                //Omniオーバーレイの位置入力欄が常に元の値へ戻って見える原因だった）。
                viewState.SceneViewMode = SceneViewWarpMode.Unity;
                var requested = new double3(200.0, -30.0, 400.0);

                Assert.That(
                    SceneViewLogicalViewportController.TryMoveLogicalCamera(
                        m_SceneView, requested, rotation),
                    Is.True);

                var pivot = (LogicalPosition3)pivotField.GetValue(state);
                Assert.That(
                    pivot.Value.X.ToDouble(), Is.EqualTo(requested.x + pivotOffset.x).Within(1e-2));
                Assert.That(
                    pivot.Value.Y.ToDouble(), Is.EqualTo(requested.y + pivotOffset.y).Within(1e-2));
                Assert.That(
                    pivot.Value.Z.ToDouble(), Is.EqualTo(requested.z + pivotOffset.z).Within(1e-2));
            }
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
        /// いけません。<c>Omni/RadialGlobalLit</c>（<c>_RadialGlobal_UseObjectRelative</c>/
        /// <c>_RadialGlobal_UseRadialTransform</c>プロパティを持つ、プロジェクト本物のRadial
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

        private static LogicalPosition3 CreatePosition(double x, double y, double z)
        {
            Assert.That(LogicalScalar.TryFromDouble(x, out LogicalScalar sx), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(y, out LogicalScalar sy), Is.True);
            Assert.That(LogicalScalar.TryFromDouble(z, out LogicalScalar sz), Is.True);
            return new LogicalPosition3(new LogicalVector3(sx, sy, sz));
        }

        private static LogicalPosition3 CreatePositionFromUnity(double x,double y,double z)
        {
            double3 logical=LogicalFloatOrigin.UnityToLogical(new double3(x,y,z));
            return CreatePosition(logical.x,logical.y,logical.z);
        }
    }
}
