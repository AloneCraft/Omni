using System;
using Omni;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Scene ViewのAlt+左ドラッグを、開始状態から毎回再計算するTrackball Orbitへ変換します。
    /// </summary>
    /// <remarks>
    /// Orbit対象（選択原点またはLogicalPivot）を開始時に固定し、カメラ位置と姿勢を開始状態から絶対計算してScene Viewの既存論理ビューポート反映経路へ渡します。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniTrackballOrbitDriver
    {
        static OmniTrackballOrbitDriver()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= ResetAll;
            AssemblyReloadEvents.beforeAssemblyReload += ResetAll;
            EditorApplication.quitting -= ResetAll;
            EditorApplication.quitting += ResetAll;
            EditorApplication.focusChanged -= OnEditorFocusChanged;
            EditorApplication.focusChanged += OnEditorFocusChanged;
        }

        /// <summary>
        /// 現在のScene GUIイベントをTrackballとして処理します。
        /// </summary>
        /// <returns>
        /// Trackballが有効な間は、描画・レイアウトイベントを含めてtrueを返します。
        /// 呼び出し側はUnity標準のpivot差分吸収を実行しません。
        /// </returns>
        internal static bool TryHandleSceneGui(SceneView sceneView, OmniViewState viewState)
        {
            if (sceneView == null || sceneView.camera == null || viewState == null ||
                Event.current == null)
            {
                return false;
            }

            Event current = Event.current;
            // 毎イベントでIDを取得し、他のScene GUIコントロールとのID順を安定させます。
            int controlId = GUIUtility.GetControlID(FocusType.Passive);
            bool active = viewState.TrackballOrbitPhase != TrackballOrbitPhase.Idle;
            if (!active)
            {
                if (!OmniEditorSettings.instance.TrackballOrbitEnabled ||
                    current.type != EventType.MouseDown || current.button != 0 || !current.alt ||
                    GUIUtility.hotControl != 0)
                {
                    return false;
                }

                return BeginOrbit(sceneView, viewState, current, controlId);
            }

            // 外部ハンドルがhotControlを奪った場合は、次の入力を通常経路へ戻します。
            if (viewState.TrackballOrbitControlId <= 0 ||
                GUIUtility.hotControl != viewState.TrackballOrbitControlId)
            {
                EndOrbit(viewState);
                return true;
            }

            switch (current.type)
            {
                case EventType.Layout:
                case EventType.Repaint:
                    return true;

                case EventType.MouseDrag:
                    if (!current.alt)
                    {
                        EndOrbit(viewState);
                        current.Use();
                        return true;
                    }

                    UpdateOrbit(sceneView, viewState, current);
                    current.Use();
                    return true;

                case EventType.MouseUp:
                    EndOrbit(viewState);
                    current.Use();
                    return true;

                case EventType.KeyDown:
                    if (current.keyCode == KeyCode.Escape)
                    {
                        EndOrbit(viewState);
                        current.Use();
                    }

                    return true;

                case EventType.KeyUp:
                    if (current.keyCode == KeyCode.LeftAlt || current.keyCode == KeyCode.RightAlt)
                    {
                        EndOrbit(viewState);
                        current.Use();
                    }

                    return true;

                case EventType.Ignore:
                    EndOrbit(viewState);
                    return true;

                default:
                    // Orbit中の他入力で標準Scene Viewがpivotを動かさないよう、
                    // このScene Viewの通常差分吸収だけを止めます。
                    return true;
            }
        }

        /// <summary>診断Overlay用に、指定Scene Viewの直近Trackball値を返します。</summary>
        internal static bool TryGetDiagnostics(
            SceneView sceneView, out TrackballOrbitDiagnostics diagnostics)
        {
            diagnostics = default;
            if (sceneView == null)
            {
                return false;
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
            if (state == null || !state.TrackballOrbitHasDiagnostics)
            {
                return false;
            }

            diagnostics = state.GetTrackballOrbitDiagnostics();
            return true;
        }

        /// <summary>全Scene ViewのTrackball入力状態を解放します。</summary>
        internal static void ResetAll()
        {
            foreach (SceneView sceneView in SceneView.sceneViews)
            {
                if (sceneView == null)
                {
                    continue;
                }

                OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);
                if (state == null)
                {
                    continue;
                }

                if (state.TrackballOrbitControlId > 0 &&
                    GUIUtility.hotControl == state.TrackballOrbitControlId)
                {
                    GUIUtility.hotControl = 0;
                }

                ClearState(state);
            }
        }

        private static bool BeginOrbit(
            SceneView sceneView, OmniViewState state, Event current, int controlId)
        {
            if (!SceneViewLogicalViewportController.TryGetViewportStateSnapshot(
                    sceneView, out SceneViewLogicalViewportController.ViewportStateSnapshot snapshot) ||
                !SceneViewLogicalViewportController.TryResolveTrackballTarget(
                    sceneView, in snapshot.LogicalPivot, out LogicalPosition3 targetLogical,
                    out Vector2 targetGui, out Vector3 targetPhysical,
                    out TrackballOrbitTargetMode targetMode) ||
                !SceneViewLogicalViewportController.TryGetTrackballLogicalCameraPosition(
                    sceneView, out LogicalPosition3 startCameraLogical))
            {
                return false;
            }

            Vector2 screenCenter = targetMode == TrackballOrbitTargetMode.ActiveSelection
                ? targetGui
                : new Vector2(sceneView.camera.pixelWidth * 0.5f,
                    sceneView.camera.pixelHeight * 0.5f);
            if (!OmniNavigationMath.TryProjectTrackballPoint(
                    current.mousePosition, screenCenter,
                    sceneView.camera.pixelWidth, sceneView.camera.pixelHeight,
                    out Vector3 startVector))
            {
                return false;
            }

            float pivotDistance = sceneView.cameraDistance;
            if (!float.IsFinite(pivotDistance) || pivotDistance < 0.0f)
            {
                return false;
            }

            state.TrackballOrbitPhase = TrackballOrbitPhase.OrbitBegin;
            state.TrackballOrbitControlId = controlId;
            state.TrackballOrbitStartMousePosition = current.mousePosition;
            state.TrackballOrbitStartCameraRotation = sceneView.rotation;
            state.TrackballOrbitStartLogicalPivot = snapshot.LogicalPivot;
            state.TrackballOrbitStartLogicalCameraPosition = startCameraLogical;
            state.TrackballOrbitTargetLogicalPosition = targetLogical;
            state.TrackballOrbitStartCameraPhysicalPosition = sceneView.camera.transform.position;
            state.TrackballOrbitStartTargetPhysicalPosition = targetPhysical;
            state.TrackballOrbitScreenCenter = screenCenter;
            state.TrackballOrbitTargetGuiPosition = targetGui;
            state.TrackballOrbitCurrentTargetGuiPosition = targetGui;
            state.TrackballOrbitTargetScreenErrorPixels = 0.0f;
            state.TrackballOrbitTargetMode = targetMode;

            // 軌道をどの空間で組むかは、ここで決めて以後変えません。開始値は今この瞬間の
            // 空間で捕捉しているので、途中で判定をやり直すと意味が食い違います。
            state.TrackballOrbitUsesWarpedSpace =
                SceneViewLogicalViewportController.ShouldOrbitInWarpedSpace(
                    sceneView, targetMode);
            state.TrackballOrbitStartPivotDistance = pivotDistance;
            state.TrackballOrbitStartVector = startVector;
            state.TrackballOrbitCurrentVector = startVector;
            state.TrackballOrbitAxis = Vector3.zero;
            state.TrackballOrbitAngleDegrees = 0.0f;
            state.TrackballOrbitHasDiagnostics = true;

            GUIUtility.hotControl = controlId;
            current.Use();
            sceneView.Repaint();
            return true;
        }

        private static void UpdateOrbit(SceneView sceneView, OmniViewState state, Event current)
        {
            if (!OmniNavigationMath.TryProjectTrackballPoint(
                    current.mousePosition, state.TrackballOrbitScreenCenter,
                    sceneView.camera.pixelWidth, sceneView.camera.pixelHeight,
                    out Vector3 currentVector) ||
                !OmniNavigationMath.TryBuildTrackballRotation(
                    state.TrackballOrbitStartVector, currentVector,
                    out Quaternion deltaRotation, out Vector3 axis, out float angleDegrees))
            {
                return;
            }

            state.TrackballOrbitPhase = TrackballOrbitPhase.OrbitDragging;
            state.TrackballOrbitCurrentVector = currentVector;
            state.TrackballOrbitAxis = axis;
            state.TrackballOrbitAngleDegrees = angleDegrees;

            Quaternion rotation = NormalizeRotation(
                state.TrackballOrbitStartCameraRotation * deltaRotation);
            LogicalPosition3 targetLogical = state.TrackballOrbitTargetLogicalPosition;
            LogicalPosition3 startCameraLogical = state.TrackballOrbitStartLogicalCameraPosition;
            if (!SceneViewLogicalViewportController.TryApplyTrackballOrbitAroundTarget(
                    sceneView, state.TrackballOrbitTargetMode,
                    in targetLogical,
                    in startCameraLogical,
                    state.TrackballOrbitStartCameraPhysicalPosition,
                    state.TrackballOrbitStartTargetPhysicalPosition,
                    state.TrackballOrbitStartCameraRotation,
                    state.TrackballOrbitStartPivotDistance, rotation))
            {
                return;
            }

            if (SceneViewLogicalViewportController.TryResolveTrackballDisplayPosition(
                    sceneView, in targetLogical,
                    out Vector3 currentTargetPhysical))
            {
                Vector2 currentGui = HandleUtility.WorldToGUIPoint(currentTargetPhysical);
                if (IsFinite(currentGui))
                {
                    state.TrackballOrbitCurrentTargetGuiPosition = currentGui;
                    state.TrackballOrbitTargetScreenErrorPixels =
                        Vector2.Distance(state.TrackballOrbitTargetGuiPosition, currentGui);
                }
            }
        }

        private static void EndOrbit(OmniViewState state)
        {
            if (state == null)
            {
                return;
            }

            state.TrackballOrbitPhase = TrackballOrbitPhase.OrbitEnd;
            if (state.TrackballOrbitControlId > 0 &&
                GUIUtility.hotControl == state.TrackballOrbitControlId)
            {
                GUIUtility.hotControl = 0;
            }

            // 現在姿勢を確定し、次回開始時には必ず新しい開始状態を保存します。
            // 開始・終了ベクトルと固定対象は、直近診断として保持します。
            state.TrackballOrbitControlId = 0;
            state.TrackballOrbitPhase = TrackballOrbitPhase.Idle;
        }

        private static void ClearState(OmniViewState state)
        {
            EndOrbit(state);
            state.TrackballOrbitAxis = Vector3.zero;
            state.TrackballOrbitAngleDegrees = 0.0f;
            state.TrackballOrbitHasDiagnostics = false;
        }

        private static void OnEditorFocusChanged(bool focused)
        {
            if (!focused)
            {
                ResetAll();
            }
        }

        private static bool IsFinite(Vector2 value) => float.IsFinite(value.x) && float.IsFinite(value.y);

        private static Quaternion NormalizeRotation(Quaternion rotation)
        {
            float magnitude = Mathf.Sqrt(
                rotation.x * rotation.x + rotation.y * rotation.y +
                rotation.z * rotation.z + rotation.w * rotation.w);
            if (!float.IsFinite(magnitude) || magnitude <= Mathf.Epsilon)
            {
                return Quaternion.identity;
            }

            return new Quaternion(
                rotation.x / magnitude, rotation.y / magnitude,
                rotation.z / magnitude, rotation.w / magnitude);
        }
    }
}
