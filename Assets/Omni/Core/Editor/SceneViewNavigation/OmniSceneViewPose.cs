using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor.SceneManagement;
using Quaternion = UnityEngine.Quaternion;
using Vector3 = UnityEngine.Vector3;
using Omni.Logical;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>Scene View 専用の論理 eye 操作。Scene と Main Camera は変更しません。</summary>
    [InitializeOnLoad]
    public static class OmniSceneViewPose
    {
        private static ulong s_SceneGeneration;
        static OmniSceneViewPose() {
            EditorSceneManager.sceneOpened += (_,_) => s_SceneGeneration++;
            EditorSceneManager.sceneClosed += _ => s_SceneGeneration++;
            EditorSceneManager.activeSceneChangedInEditMode += (_,_) => s_SceneGeneration++;
            EditorApplication.playModeStateChanged += _ => s_SceneGeneration++;
        }
        /// <summary>View/camera と Scene 世代を固定した観測結果。回転は Scene View 正本の Unity float 成分です。</summary>
        public readonly struct Snapshot
        {
            internal readonly SceneView View;
            internal readonly EntityId ViewId, CameraId;
            internal readonly ulong SceneHandle, SceneGeneration;
            public readonly Position3 Eye;
            public readonly Quaternion Rotation;
            internal Snapshot(SceneView view, Position3 eye, Quaternion rotation)
            { View=view; ViewId=view.GetEntityId(); CameraId=view.camera.GetEntityId(); SceneHandle=SceneManager.GetActiveScene().handle.GetRawData(); SceneGeneration=s_SceneGeneration; Eye=eye; Rotation=rotation; }
        }
        private static bool Eligible(SceneView view) => !EditorApplication.isPlayingOrWillChangePlaymode && view != null && view.camera != null &&
            SceneManager.GetActiveScene().IsValid();
        private static bool Valid(in Snapshot pose) => Eligible(pose.View) && pose.View.GetEntityId().Equals(pose.ViewId) &&
            pose.View.camera.GetEntityId().Equals(pose.CameraId) && SceneManager.GetActiveScene().handle.GetRawData()==pose.SceneHandle && s_SceneGeneration==pose.SceneGeneration;
        private static bool RotationValid(Quaternion q) => float.IsFinite(q.x)&&float.IsFinite(q.y)&&float.IsFinite(q.z)&&float.IsFinite(q.w)&&
            Mathf.Abs(q.x*q.x+q.y*q.y+q.z*q.z+q.w*q.w-1f)<0.001f;
        /// <summary>既存 viewport の raw Position3 と Unity 回転を取得します。</summary>
        public static bool TryCapture(SceneView view, out Snapshot pose)
        {
            pose=default;
            if(!Eligible(view)||!RotationValid(view.rotation)||!SceneViewViewportController.TryGetCameraPosition(view,out Position3 eye))return false;
            pose=new Snapshot(view,eye,view.rotation);return true;
        }
        /// <summary>同じ View/camera/Scene へ raw eye と有限回転を適用します。</summary>
        public static bool TryMove(in Snapshot owner, in Position3 eye, Quaternion rotation)
        {
            if(!Valid(owner)||!RotationValid(rotation))return false;
            if(!SceneViewViewportController.TryMoveCamera(owner.View,eye,rotation))return false;
            Omni.Editor.Diagnostics.OmniInvariantMonitor.NotifyCameraDiscontinuity(owner.View,"external Scene View navigation");
            return true;
        }
    }
}
