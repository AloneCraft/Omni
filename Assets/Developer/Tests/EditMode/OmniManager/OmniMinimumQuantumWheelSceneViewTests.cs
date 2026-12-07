using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Omni.Editor.Diagnostics;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>保存済み最小Logical量子オブジェクトの実SceneView Wheel回帰です。</summary>
    public sealed class OmniMinimumQuantumWheelSceneViewTests
    {
        private static readonly string ScenePath =
            "Assets/Developer/Verification/Integration/Fixtures/Geometry/CameraCombinationVerification/CameraCombinationVerification.unity";
        private const string TargetName =
            "2.3283e-10,4.6566e-10";
        private const int WheelEventsPerLeg = 56;
        private const float WheelNotchesPerEvent = 8f;
        private static readonly string OutputDirectory =
            Path.GetFullPath("Logs/SceneViewNavigation/MinimumQuantumWheel");

        [UnityTest]
        public IEnumerator FocusWheelAwayReturnAway_PreservesLogicalAxisAndVisibleProjection()
        {
            Scene previousScene = SceneManager.GetActiveScene();
            string previousScenePath = previousScene.path;
            if (previousScene.isDirty &&
                !string.Equals(previousScenePath, ScenePath, StringComparison.Ordinal))
            {
                Assert.Ignore("Minimum-quantum verification requires a clean active scene.");
            }

            SceneView view = SceneView.lastActiveSceneView;
            Assert.That(view, Is.Not.Null);
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
            Tool previousTool = Tools.current;
            Quaternion previousRotation = view.rotation;
            Vector3 previousPivot = view.pivot;
            float previousSize = view.size;
            bool previousOrtho = view.orthographic;
            bool previousMaximized = view.maximized;
            bool previousHidden = state.OverlayHidden;
            Camera previousWarpCamera = state.WarpCameraOverride;
            bool previousObserver = state.UseGameCameraAsWarpCenter;
            bool previousComparison = state.ComparisonMode;
            SceneViewWarpMode previousMode = state.SceneViewMode;
            UnityEngine.Object[] previousSelection = Selection.objects;
            bool previousNavigatorVisible =
                OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(view);
            float previousApproachRatio = OmniEditorSettings.instance.ApproachStepRatio;
            bool hasPreviousEye =
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    view, out Omni.Logical.Position3 previousEye);
            Camera temporarySettingsSource = null;

            Directory.CreateDirectory(OutputDirectory);
            string csvPath = Path.Combine(OutputDirectory, "wheel-path.csv");
            File.WriteAllText(
                csvPath,
                "phase,index,logicalEye,logicalFocus,logicalDistance,scenePivot," +
                "cameraDistance,size,unityCamera,renderEye,projection,mappedDepth," +
                "apparentDiameter\n",
                Encoding.UTF8);

            try
            {
                EditorSceneManager.OpenScene(ScenePath);
                GameObject target = Resources.FindObjectsOfTypeAll<GameObject>()
                    .FirstOrDefault(candidate =>
                        candidate.scene.IsValid() &&
                        string.Equals(candidate.scene.path, ScenePath, StringComparison.Ordinal) &&
                        string.Equals(candidate.name, TargetName, StringComparison.Ordinal));
                Assert.That(target, Is.Not.Null, TargetName);

                view = SceneView.lastActiveSceneView;
                state = OmniViewStateRegistry.GetOrCreate(view);
                view.maximized = true;
                view.Focus();
                Tools.current = Tool.None;
                state.OverlayHidden = false;
                state.SceneViewMode = SceneViewWarpMode.Radial;
                temporarySettingsSource = CreateMinimumQuantumSettingsSource();
                state.WarpCameraOverride = temporarySettingsSource;
                state.ExploreFromSceneView = true;
                OmniEditorSettings.instance.ApproachStepRatio = 1f / 0.95f;
                view.orthographic = false;
                view.LookAtDirect(Vector3.zero, Quaternion.Euler(90f, 0f, 0f), 5f);
                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(view, true);
                Selection.activeGameObject = target;

                Assert.That(
                    OmniApproachDriver.TryResolveNavigationTarget(
                        target, out OmniNavigationTarget navigationTarget),
                    Is.True);
                Assert.That(navigationTarget.Diameter, Is.GreaterThan(Omni.Logical.Scalar.Zero));
                Assert.That(
                    Omni.Logical.SceneViewViewportController.FocusSelection(view),
                    Is.True);
                for (int frame = 0; frame < 4; frame++)
                {
                    view.Repaint();
                    yield return null;
                }

                Sample start = RecordSample(csvPath, view, state, navigationTarget, "focus", 0);
                Assert.That(start.ApparentDiameter, Is.GreaterThan(0f));
                yield return Capture(view, Path.Combine(OutputDirectory, "00-focus.png"));

                Vector2 wheelPoint = new Vector2(
                    view.camera.pixelWidth * 0.5f,
                    view.camera.pixelHeight * 0.5f) /
                    Mathf.Max(0.0001f, EditorGUIUtility.pixelsPerPoint);
                Sample previous = start;
                for (int index = 1; index <= WheelEventsPerLeg; index++)
                {
                    SendWheel(view, wheelPoint, WheelNotchesPerEvent);
                    view.Repaint();
                    yield return null;
                    Sample current = RecordSample(
                        csvPath, view, state, navigationTarget, "away-1", index);
                    AssertAway(previous, current, start);
                    previous = current;
                }
                Sample firstAway = previous;
                yield return Capture(view, Path.Combine(OutputDirectory, "01-away.png"));

                for (int index = 1; index <= WheelEventsPerLeg; index++)
                {
                    SendWheel(view, wheelPoint, -WheelNotchesPerEvent);
                    view.Repaint();
                    yield return null;
                    Sample current = RecordSample(
                        csvPath, view, state, navigationTarget, "return", index);
                    AssertApproach(previous, current, start);
                    previous = current;
                }
                AssertPositionWithinOneQuantum(start.Eye, previous.Eye);
                Assert.That(previous.Focus, Is.EqualTo(start.Focus));
                yield return Capture(view, Path.Combine(OutputDirectory, "02-return.png"));

                for (int index = 1; index <= WheelEventsPerLeg; index++)
                {
                    SendWheel(view, wheelPoint, WheelNotchesPerEvent);
                    view.Repaint();
                    yield return null;
                    Sample current = RecordSample(
                        csvPath, view, state, navigationTarget, "away-2", index);
                    AssertAway(previous, current, start);
                    previous = current;
                }
                AssertPositionWithinOneQuantum(firstAway.Eye, previous.Eye);
                yield return Capture(view, Path.Combine(OutputDirectory, "03-away-again.png"));
            }
            finally
            {
                OmniSceneNavigationGestureRouter.ResetAll();
                OmniEditorSettings.instance.ApproachStepRatio = previousApproachRatio;
                Selection.objects = previousSelection;
                Tools.current = previousTool;
                if (view != null)
                {
                    state = OmniViewStateRegistry.GetOrCreate(view);
                    state.OverlayHidden = previousHidden;
                    state.WarpCameraOverride = previousWarpCamera;
                    state.UseGameCameraAsWarpCenter = previousObserver;
                    state.ComparisonMode = previousComparison;
                    state.SceneViewMode = previousMode;
                    view.orthographic = previousOrtho;
                    view.LookAtDirect(previousPivot, previousRotation, previousSize);
                    if (hasPreviousEye)
                    {
                        Omni.Logical.SceneViewViewportController.TryMoveCamera(
                            view, previousEye, previousRotation);
                    }
                    view.maximized = previousMaximized;
                    OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(
                        view, previousNavigatorVisible);
                }
                if (!string.IsNullOrEmpty(previousScenePath) &&
                    !string.Equals(previousScenePath, ScenePath, StringComparison.Ordinal) &&
                    File.Exists(previousScenePath))
                {
                    EditorSceneManager.OpenScene(previousScenePath);
                }
                if (temporarySettingsSource != null)
                    UnityEngine.Object.DestroyImmediate(temporarySettingsSource.gameObject);
            }
        }

        /// <summary>
        /// 最小接近位置で奥へ回した無効なWheel入力が、次の手前1ノッチを
        /// 打ち消さないことを、保存済み最小量子Sphereへの実SceneViewイベントで確認します。
        /// </summary>
        [UnityTest]
        public IEnumerator MinimumApproachOverflow_RecedesWithTheNextSingleWheelNotch()
        {
            Scene previousScene = SceneManager.GetActiveScene();
            string previousScenePath = previousScene.path;
            if (previousScene.isDirty &&
                !string.Equals(previousScenePath, ScenePath, StringComparison.Ordinal))
            {
                Assert.Ignore("Minimum-quantum verification requires a clean active scene.");
            }

            SceneView view = SceneView.lastActiveSceneView;
            Assert.That(view, Is.Not.Null);
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
            Tool previousTool = Tools.current;
            Quaternion previousRotation = view.rotation;
            Vector3 previousPivot = view.pivot;
            float previousSize = view.size;
            bool previousOrtho = view.orthographic;
            bool previousMaximized = view.maximized;
            bool hasPreviousEye =
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    view, out Omni.Logical.Position3 previousEye);
            UnityEngine.Object[] previousSelection = Selection.objects;
            float previousApproachRatio = OmniEditorSettings.instance.ApproachStepRatio;
            bool previousNavigatorVisible =
                OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(view);
            bool previousHidden = state.OverlayHidden;
            Camera previousWarpCamera = state.WarpCameraOverride;
            bool previousObserver = state.UseGameCameraAsWarpCenter;
            bool previousComparison = state.ComparisonMode;
            SceneViewWarpMode previousMode = state.SceneViewMode;
            Camera temporarySettingsSource = null;

            try
            {
                EditorSceneManager.OpenScene(ScenePath);
                GameObject target = Resources.FindObjectsOfTypeAll<GameObject>()
                    .FirstOrDefault(candidate =>
                        candidate.scene.IsValid() &&
                        string.Equals(candidate.scene.path, ScenePath, StringComparison.Ordinal) &&
                        string.Equals(candidate.name, TargetName, StringComparison.Ordinal));
                Assert.That(target, Is.Not.Null, TargetName);

                view = SceneView.lastActiveSceneView;
                state = OmniViewStateRegistry.GetOrCreate(view);
                view.Focus();
                Tools.current = Tool.None;
                state.OverlayHidden = false;
                state.SceneViewMode = SceneViewWarpMode.Radial;
                temporarySettingsSource = CreateMinimumQuantumSettingsSource();
                state.WarpCameraOverride = temporarySettingsSource;
                state.ExploreFromSceneView = true;
                OmniEditorSettings.instance.ApproachStepRatio = 1f / 0.95f;
                view.orthographic = false;
                view.LookAtDirect(Vector3.zero, Quaternion.Euler(90f, 0f, 0f), 5f);
                OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(view, true);
                Selection.activeGameObject = target;
                Assert.That(
                    OmniApproachDriver.TryResolveNavigationTarget(
                        target, out OmniNavigationTarget navigationTarget),
                    Is.True);
                Assert.That(navigationTarget.Diameter, Is.GreaterThan(Omni.Logical.Scalar.Zero));
                Assert.That(Omni.Logical.SceneViewViewportController.FocusSelection(view), Is.True);
                for (int frame = 0; frame < 4; frame++)
                {
                    view.Repaint();
                    yield return null;
                }

                Vector2 wheelPoint = new Vector2(
                    view.camera.pixelWidth * 0.5f,
                    view.camera.pixelHeight * 0.5f) /
                    Mathf.Max(0.0001f, EditorGUIUtility.pixelsPerPoint);

                // ScrollWheel deltaの負方向はRouterで正の「接近」段数として解決されます。
                // 物理操作と同じく別イベントの1ノッチを送り、実Renderer Boundsから解いた
                // Logical eyeが表現可能な下限へ到達するまで進めます。
                OmniSceneNavigationGestureRouter.WheelStateSnapshot lowerLimitState = default;
                bool reachedLogicalEyeLimit = false;
                for (int index = 0; index < 64; index++)
                {
                    SendWheel(view, wheelPoint, -1f);
                    view.Repaint();
                    yield return null;
                    Assert.That(
                        OmniSceneNavigationGestureRouter.TryGetWheelStateForTesting(
                            view, out lowerLimitState),
                        Is.True);
                    if (lowerLimitState.AtApproachLimit)
                    {
                        reachedLogicalEyeLimit = true;
                        break;
                    }
                }

                Assert.That(
                    reachedLogicalEyeLimit,
                    Is.True,
                    "実対象の最終Logical eye下限へ64ノッチ以内に到達すること。");
                Assert.That(lowerLimitState.Accumulator, Is.EqualTo(0d));
                Omni.Logical.Position3 minimumEye = lowerLimitState.LastEye;
                double minimumCurveSteps = lowerLimitState.TotalSteps;

                // 下限後の奥10ノッチは、eyeだけでなく曲線段数と端数にも一切残しません。
                for (int index = 0; index < 10; index++)
                {
                    SendWheel(view, wheelPoint, -1f);
                    view.Repaint();
                    yield return null;
                    Assert.That(
                        OmniSceneNavigationGestureRouter.TryGetWheelStateForTesting(
                            view, out OmniSceneNavigationGestureRouter.WheelStateSnapshot overflowState),
                        Is.True);
                    Assert.That(overflowState.LastEye, Is.EqualTo(minimumEye));
                    Assert.That(overflowState.TotalSteps, Is.EqualTo(minimumCurveSteps));
                    Assert.That(overflowState.Accumulator, Is.EqualTo(0d));
                    Assert.That(overflowState.AtApproachLimit, Is.True);
                }

                SendWheel(view, wheelPoint, 1f);
                view.Repaint();
                yield return null;
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetLogicalNavigationEye(
                        view, out Omni.Logical.Position3 receded),
                    Is.True);
                Assert.That(receded, Is.Not.EqualTo(minimumEye));
                Assert.That(
                    Omni.Logical.Position3.TryDifference(
                        receded, minimumEye, out Omni.Logical.Vector3 oneStepDelta),
                    Is.True);
                Assert.That(
                    Omni.Logical.Vector3.TryLength(
                        oneStepDelta, out Omni.Logical.Scalar oneStepLength),
                    Is.True);
                Assert.That(
                    Omni.Logical.Scalar.TryScaleByPowerOfTwo(
                        Omni.Logical.Scalar.One,
                        -Omni.Logical.Precision.FractionalBits,
                        out Omni.Logical.Scalar quantum),
                    Is.True);
                Assert.That(
                    oneStepLength,
                    Is.GreaterThanOrEqualTo(quantum));

                Assert.That(
                    OmniSceneNavigationGestureRouter.TryGetWheelStateForTesting(
                        view, out OmniSceneNavigationGestureRouter.WheelStateSnapshot recededState),
                    Is.True);
                Assert.That(recededState.TotalSteps, Is.LessThan(minimumCurveSteps));
                Assert.That(recededState.AtApproachLimit, Is.False);

                SendWheel(view, wheelPoint, -1f);
                view.Repaint();
                yield return null;
                Assert.That(
                    Omni.Logical.SceneViewViewportController.TryGetLogicalNavigationEye(
                        view, out Omni.Logical.Position3 returnedEye),
                    Is.True);
                Assert.That(returnedEye, Is.EqualTo(minimumEye));
                Assert.That(
                    OmniSceneNavigationGestureRouter.TryGetWheelStateForTesting(
                        view, out OmniSceneNavigationGestureRouter.WheelStateSnapshot returnedState),
                    Is.True);
                Assert.That(returnedState.AtApproachLimit, Is.True);
            }
            finally
            {
                OmniSceneNavigationGestureRouter.ResetAll();
                OmniEditorSettings.instance.ApproachStepRatio = previousApproachRatio;
                Selection.objects = previousSelection;
                Tools.current = previousTool;
                if (view != null)
                {
                    state = OmniViewStateRegistry.GetOrCreate(view);
                    state.OverlayHidden = previousHidden;
                    state.WarpCameraOverride = previousWarpCamera;
                    state.UseGameCameraAsWarpCenter = previousObserver;
                    state.ComparisonMode = previousComparison;
                    state.SceneViewMode = previousMode;
                    view.orthographic = previousOrtho;
                    view.LookAtDirect(previousPivot, previousRotation, previousSize);
                    if (hasPreviousEye)
                    {
                        Omni.Logical.SceneViewViewportController.TryMoveCamera(
                            view, previousEye, previousRotation);
                    }
                    view.maximized = previousMaximized;
                    OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(
                        view, previousNavigatorVisible);
                }

                if (!string.IsNullOrEmpty(previousScenePath) &&
                    !string.Equals(previousScenePath, ScenePath, StringComparison.Ordinal) &&
                    File.Exists(previousScenePath))
                {
                    EditorSceneManager.OpenScene(previousScenePath);
                }
                if (temporarySettingsSource != null)
                    UnityEngine.Object.DestroyImmediate(temporarySettingsSource.gameObject);
            }
        }

        private static void SendWheel(SceneView view, Vector2 point, float deltaY)
        {
            view.SendEvent(new Event
            {
                type = EventType.ScrollWheel,
                mousePosition = point,
                delta = new Vector2(0f, deltaY),
            });
        }

        private static Sample RecordSample(
            string csvPath,
            SceneView view,
            OmniViewState state,
            in OmniNavigationTarget target,
            string phase,
            int index)
        {
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetLogicalNavigationEye(
                    view, out Omni.Logical.Position3 eye),
                Is.True);
            Assert.That(
                Omni.Logical.SceneViewViewportController.TryGetViewportStateSnapshot(
                    view, out var snapshot),
                Is.True);
            Assert.That(
                Omni.Logical.Position3.TryDifference(
                    eye, snapshot.FocusPivot, out Omni.Logical.Vector3 focusDelta),
                Is.True);
            Assert.That(
                Omni.Logical.Vector3.TryLength(
                    focusDelta, out Omni.Logical.Scalar logicalDistance),
                Is.True);
            Assert.That(
                OmniNavigationProjection.TryProject(
                    view, state, target.Position,
                    out _, out Vector2 centerGui, out float mappedDepth),
                Is.True);

            Vector3 physicalRight = view.rotation * Vector3.right;
            Assert.That(
                Omni.Logical.Vector3.TryFromFloat3(
                    new float3(physicalRight.x, physicalRight.y, physicalRight.z),
                    out Omni.Logical.Vector3 logicalRight),
                Is.True);
            Assert.That(
                Omni.Logical.Vector3.TryScale(
                    logicalRight, target.Diameter, out Omni.Logical.Vector3 diameterOffset),
                Is.True);
            Assert.That(
                Omni.Logical.Position3.TryAdd(
                    target.Position, diameterOffset, out Omni.Logical.Position3 diameterPoint),
                Is.True);
            Assert.That(
                OmniNavigationProjection.TryProject(
                    view, state, diameterPoint, out _, out Vector2 edgeGui, out _),
                Is.True);
            float apparentDiameter = Vector2.Distance(centerGui, edgeGui);

            Omni.Logical.SceneViewRenderContext context =
                Omni.Logical.SceneViewViewportController.ResolveRenderContext(view.camera);
            Assert.That(context.IsActive, Is.True);
            Assert.That(
                context.TryGetCameraPosition(
                    view.camera.transform, out Omni.Logical.Position3 renderEye),
                Is.True);
            Assert.That(renderEye, Is.EqualTo(eye));

            string line = string.Join(",", new[]
            {
                Quote(phase),
                index.ToString(CultureInfo.InvariantCulture),
                Quote(eye.ToString()),
                Quote(snapshot.FocusPivot.ToString()),
                Quote(logicalDistance.ToString()),
                Quote(view.pivot.ToString("G9")),
                view.cameraDistance.ToString("R", CultureInfo.InvariantCulture),
                view.size.ToString("R", CultureInfo.InvariantCulture),
                Quote(view.camera.transform.position.ToString("G9")),
                Quote(renderEye.ToString()),
                Quote(centerGui.ToString("G9")),
                mappedDepth.ToString("R", CultureInfo.InvariantCulture),
                apparentDiameter.ToString("R", CultureInfo.InvariantCulture),
            });
            File.AppendAllText(csvPath, line + Environment.NewLine, Encoding.UTF8);

            return new Sample(
                eye,
                snapshot.FocusPivot,
                logicalDistance,
                centerGui,
                mappedDepth,
                apparentDiameter);
        }

        private static void AssertAway(in Sample previous, in Sample current, in Sample start)
        {
            Assert.That(
                current.Distance,
                Is.GreaterThan(previous.Distance),
                "Wheel離脱でLogical距離が増加しませんでした。");
            Assert.That(
                current.MappedDepth,
                Is.GreaterThan(previous.MappedDepth),
                "Wheel離脱で表示空間の投影深度が変化しませんでした。");
            Assert.That(current.ApparentDiameter, Is.LessThanOrEqualTo(previous.ApparentDiameter));
            AssertAxisAndFocus(current, start);
        }

        private static void AssertApproach(
            in Sample previous, in Sample current, in Sample start)
        {
            if (current.Distance == previous.Distance)
            {
                AssertPositionWithinOneQuantum(start.Eye, current.Eye);
                Assert.That(current.MappedDepth, Is.EqualTo(previous.MappedDepth));
            }
            else
            {
                Assert.That(
                    current.Distance,
                    Is.LessThan(previous.Distance),
                    "Wheel接近でLogical距離が減少しませんでした。");
                Assert.That(
                    current.MappedDepth,
                    Is.LessThan(previous.MappedDepth),
                    "Wheel接近で表示空間の投影深度が変化しませんでした。");
            }
            Assert.That(current.ApparentDiameter, Is.GreaterThanOrEqualTo(previous.ApparentDiameter));
            AssertAxisAndFocus(current, start);
        }

        private static void AssertAxisAndFocus(in Sample current, in Sample start)
        {
            Assert.That(current.Focus, Is.EqualTo(start.Focus));
            Assert.That(
                current.Eye.Value.X,
                Is.EqualTo(start.Eye.Value.X),
                "Wheel中に視線軸と直交するLogical Xがドリフトしました。");
            Assert.That(
                current.Eye.Value.Z,
                Is.EqualTo(start.Eye.Value.Z),
                "Wheel中に視線軸と直交するLogical Zがドリフトしました。");
        }

        private static void AssertPositionWithinOneQuantum(
            in Omni.Logical.Position3 expected,
            in Omni.Logical.Position3 actual)
        {
            Assert.That(
                Omni.Logical.Position3.TryDifference(
                    actual, expected, out Omni.Logical.Vector3 difference),
                Is.True);
            Assert.That(
                Omni.Logical.Vector3.TryLength(
                    difference, out Omni.Logical.Scalar error),
                Is.True);
            Assert.That(error.TryToDouble(out double meters), Is.True);
            Assert.That(
                meters,
                Is.LessThanOrEqualTo(global::System.Math.Pow(2d, -32d)),
                "Wheel往復誤差が1 Logical量子を超えました。");
        }

        private static IEnumerator Capture(SceneView view, string path)
        {
            bool completed = false;
            bool succeeded = false;
            string message = string.Empty;
            view.Focus();
            OmniSceneViewCapture.Begin(
                path,
                (ok, result) =>
                {
                    succeeded = ok;
                    message = result;
                    completed = true;
                });
            double deadline = EditorApplication.timeSinceStartup + 20d;
            while (!completed && EditorApplication.timeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.That(completed, Is.True, "SceneView capture timed out: " + path);
            Assert.That(succeeded, Is.True, message);
            Assert.That(File.Exists(path), Is.True, path);
        }

        private static Camera CreateMinimumQuantumSettingsSource()
        {
            var sourceObject = new GameObject("Minimum Quantum Radial Settings Source");
            Camera source = sourceObject.AddComponent<Camera>();
            source.enabled = false;
            RadialCamera driver = sourceObject.AddComponent<RadialCamera>();
            driver.nearClip = Omni.Logical.ScalarField.FromString(
                "2.3283064365386962890625e-10");
            return source;
        }

        private readonly struct Sample
        {
            internal readonly Omni.Logical.Position3 Eye;
            internal readonly Omni.Logical.Position3 Focus;
            internal readonly Omni.Logical.Scalar Distance;
            internal readonly Vector2 Projection;
            internal readonly float MappedDepth;
            internal readonly float ApparentDiameter;

            internal Sample(
                in Omni.Logical.Position3 eye,
                in Omni.Logical.Position3 focus,
                in Omni.Logical.Scalar distance,
                Vector2 projection,
                float mappedDepth,
                float apparentDiameter)
            {
                Eye = eye;
                Focus = focus;
                Distance = distance;
                Projection = projection;
                MappedDepth = mappedDepth;
                ApparentDiameter = apparentDiameter;
            }
        }

        private static string Quote(string value)
        {
            return (value ?? string.Empty)
                .Replace(',', ';')
                .Replace('\r', ' ')
                .Replace('\n', ' ');
        }
    }
}
