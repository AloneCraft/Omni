using Omni.Core;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.Editor.Diagnostics
{
    /// <summary>独立したLogDepthVerificationシーンの検証視点を再現します。</summary>
    internal static class LogDepthVerificationViews
    {
        private const string MenuRoot = "Omni/Tests/Log Depth Verification/";
        [MenuItem(MenuRoot + "Front")]
        private static void Front() => Apply("View_Front");
        [MenuItem(MenuRoot + "Oblique")]
        private static void Oblique() => Apply("View_Oblique");
        [MenuItem(MenuRoot + "Boundary")]
        private static void Boundary() => Apply("View_Boundary");
        [MenuItem(MenuRoot + "Front", true)]
        [MenuItem(MenuRoot + "Oblique", true)]
        [MenuItem(MenuRoot + "Boundary", true)]
        private static bool IsDemoOpen() => EditorSceneManager.GetActiveScene().name == "LogDepthVerification";

        private static void Apply(string name)
        {
            var marker = GameObject.Find(name);
            var view = SceneView.lastActiveSceneView ?? EditorWindow.GetWindow<SceneView>();
            if (marker == null) return;
            var state = OmniViewStateRegistry.GetOrCreate(view);
            state.SceneViewMode = SceneViewWarpMode.Radial;
            state.ComparisonMode = false;
            state.UseGameCameraAsWarpCenter = false;
            view.orthographic = false;
            view.size = 20f;
            OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(view, true);
            SceneViewLogicalViewportController.ResolveRenderContext(view.camera);
            Vector3 position = marker.transform.position;
            if (LogicalPosition3.TryFromFloat3(new float3(position.x, position.y, position.z), out var eye))
                SceneViewLogicalViewportController.TryMoveLogicalCamera(view, eye, marker.transform.rotation);
            view.Focus();
            view.Repaint();
        }
    }
}
