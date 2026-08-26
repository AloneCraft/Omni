using Omni.Core;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.SceneViewOrtho;
using Omni.Editor.State;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// 対数Orthographicの表示・逆表示を、ナビゲーション用に開始時の状態で固定します。
    /// </summary>
    /// <remarks>
    /// プレビュー描画と同じ論理Warp原点・カメラ基底・<see cref="OrthographicViewSettings"/>を
    /// 使用します。入力中にScene Viewの物理Transformを読み返さないため、Repaintまでの遅延で
    /// パン量がぶれることがありません。
    /// </remarks>
    internal readonly struct OmniOrthoNavigationFrame
    {
        internal readonly Camera Camera;
        internal readonly LogicalPosition3 LogicalWarpOrigin;
        internal readonly Vector3 PhysicalWarpOrigin;
        internal readonly Vector3 Right;
        internal readonly Vector3 Up;
        internal readonly Vector3 Forward;
        internal readonly LogicalVector3 LogicalRight;
        internal readonly LogicalVector3 LogicalUp;
        internal readonly LogicalVector3 LogicalForward;
        internal readonly OrthographicViewSettings Settings;
        internal readonly float ViewHalfWidth;
        internal readonly float ViewHalfHeight;
        internal readonly int PixelWidth;
        internal readonly int PixelHeight;

        private OmniOrthoNavigationFrame(
            Camera camera,
            in LogicalPosition3 logicalWarpOrigin,
            Vector3 physicalWarpOrigin,
            Vector3 right,
            Vector3 up,
            Vector3 forward,
            in LogicalVector3 logicalRight,
            in LogicalVector3 logicalUp,
            in LogicalVector3 logicalForward,
            in OrthographicViewSettings settings,
            float viewHalfWidth,
            float viewHalfHeight,
            int pixelWidth,
            int pixelHeight)
        {
            Camera = camera;
            LogicalWarpOrigin = logicalWarpOrigin;
            PhysicalWarpOrigin = physicalWarpOrigin;
            Right = right;
            Up = up;
            Forward = forward;
            LogicalRight = logicalRight;
            LogicalUp = logicalUp;
            LogicalForward = logicalForward;
            Settings = settings;
            ViewHalfWidth = viewHalfWidth;
            ViewHalfHeight = viewHalfHeight;
            PixelWidth = pixelWidth;
            PixelHeight = pixelHeight;
        }

        internal static bool TryCreate(
            SceneView sceneView,
            OmniViewState state,
            out OmniOrthoNavigationFrame frame)
        {
            frame = default;
            if (sceneView?.camera == null || state == null ||
                !sceneView.camera.orthographic || !state.OrthoLogGridEnabled)
            {
                return false;
            }

            Camera camera = sceneView.camera;
            float halfHeight = camera.orthographicSize;
            float halfWidth = halfHeight * camera.aspect;
            if (!float.IsFinite(halfWidth) || !float.IsFinite(halfHeight) ||
                !(halfWidth > 0f) || !(halfHeight > 0f) ||
                camera.pixelWidth <= 0 || camera.pixelHeight <= 0 ||
                !OrthoWarpCameraSelection.TryResolveLogicalWarpOrigin(
                    sceneView, state, out LogicalPosition3 logicalOrigin))
            {
                return false;
            }

            Vector3 right = camera.transform.right;
            Vector3 up = camera.transform.up;
            Vector3 forward = camera.transform.forward;
            if (!IsFinite(right) || !IsFinite(up) || !IsFinite(forward) ||
                !LogicalVector3.TryFromFloat3(
                    new float3(right.x, right.y, right.z), out LogicalVector3 logicalRight) ||
                !LogicalVector3.TryFromFloat3(
                    new float3(up.x, up.y, up.z), out LogicalVector3 logicalUp) ||
                !LogicalVector3.TryFromFloat3(
                    new float3(forward.x, forward.y, forward.z), out LogicalVector3 logicalForward))
            {
                return false;
            }

            frame = new OmniOrthoNavigationFrame(
                camera,
                logicalOrigin,
                OrthoWarpCameraSelection.ResolveWarpOrigin(camera, state),
                right,
                up,
                forward,
                logicalRight,
                logicalUp,
                logicalForward,
                OrthoWarpCameraSelection.ResolveSceneViewSettings(camera, state),
                halfWidth,
                halfHeight,
                camera.pixelWidth,
                camera.pixelHeight);
            return true;
        }

        /// <summary>Logical位置を、プレビューと同じ表示位置およびGUI位置へ写します。</summary>
        internal bool TryProject(
            in LogicalPosition3 logicalPosition,
            out Vector3 physicalPosition,
            out Vector2 guiPosition,
            out float mappedDepth)
        {
            physicalPosition = Vector3.zero;
            guiPosition = Vector2.zero;
            mappedDepth = 0f;
            if (Camera == null ||
                !TryGetLogicalCameraLocal(logicalPosition, out LogicalVector3 logicalLocal) ||
                !Settings.TryMap(logicalLocal, out Vector3 mapped) ||
                !IsFinite(mapped))
            {
                return false;
            }

            mappedDepth = mapped.z;
            physicalPosition = PhysicalWarpOrigin +
                (Right * mapped.x) +
                (Up * mapped.y) +
                (Forward * mapped.z);
            if (!IsFinite(physicalPosition))
            {
                return false;
            }

            guiPosition = HandleUtility.WorldToGUIPoint(physicalPosition);
            return IsFinite(guiPosition);
        }

        /// <summary>
        /// 開始時の投影状態で、指定GUI位置と既知の表示DepthをLogical位置へ戻します。
        /// </summary>
        internal bool TryUnprojectGuiAtMappedDepth(
            Vector2 guiPosition,
            float mappedDepth,
            out LogicalPosition3 logicalPosition)
        {
            logicalPosition = LogicalPosition3.Zero;
            if (!IsFinite(guiPosition) || !float.IsFinite(mappedDepth) ||
                PixelWidth <= 0 || PixelHeight <= 0 ||
                !(ViewHalfWidth > 0f) || !(ViewHalfHeight > 0f))
            {
                return false;
            }

            float normalizedX = ((guiPosition.x / PixelWidth) - 0.5f) * 2f;
            float normalizedY = (0.5f - (guiPosition.y / PixelHeight)) * 2f;
            Vector3 mappedLocal = new Vector3(
                normalizedX * ViewHalfWidth,
                normalizedY * ViewHalfHeight,
                mappedDepth);
            return Settings.TryUnmap(mappedLocal, out LogicalVector3 local) &&
                TryCameraLocalToLogicalPosition(local, out logicalPosition);
        }

        /// <summary>Logical位置をこのFrameのカメラローカル座標へ変換します。</summary>
        internal bool TryGetLogicalCameraLocal(
            in LogicalPosition3 logicalPosition,
            out LogicalVector3 local)
        {
            local = LogicalVector3.Zero;
            return LogicalPosition3.TryDifference(
                    logicalPosition, LogicalWarpOrigin, out LogicalVector3 relative) &&
                LogicalVector3.TryDot(relative, LogicalRight, out LogicalScalar x) &&
                LogicalVector3.TryDot(relative, LogicalUp, out LogicalScalar y) &&
                LogicalVector3.TryDot(relative, LogicalForward, out LogicalScalar z) &&
                TryCreateLogicalVector(x, y, z, out local);
        }

        /// <summary>カメラローカルLogical座標をワールドLogical位置へ変換します。</summary>
        internal bool TryCameraLocalToLogicalPosition(
            in LogicalVector3 local,
            out LogicalPosition3 logicalPosition)
        {
            logicalPosition = LogicalPosition3.Zero;
            return TryCameraLocalToLogicalVector(local, out LogicalVector3 world) &&
                LogicalPosition3.TryAdd(LogicalWarpOrigin, world, out logicalPosition);
        }

        /// <summary>
        /// 指定した対象を指定のカメラローカルLogical位置へ置くためのWarp原点を解きます。
        /// </summary>
        internal bool TryResolveLogicalOriginForTarget(
            in LogicalPosition3 target,
            in LogicalVector3 targetCameraLocal,
            out LogicalPosition3 logicalOrigin)
        {
            logicalOrigin = LogicalPosition3.Zero;
            return TryCameraLocalToLogicalVector(targetCameraLocal, out LogicalVector3 world) &&
                LogicalVector3.TryNegate(world, out LogicalVector3 inverse) &&
                LogicalPosition3.TryAdd(target, inverse, out logicalOrigin);
        }

        private bool TryCameraLocalToLogicalVector(
            in LogicalVector3 local,
            out LogicalVector3 world)
        {
            world = LogicalVector3.Zero;
            return LogicalVector3.TryScale(LogicalRight, local.X, out LogicalVector3 x) &&
                LogicalVector3.TryScale(LogicalUp, local.Y, out LogicalVector3 y) &&
                LogicalVector3.TryScale(LogicalForward, local.Z, out LogicalVector3 z) &&
                LogicalVector3.TryAdd(x, y, out LogicalVector3 xy) &&
                LogicalVector3.TryAdd(xy, z, out world);
        }

        private static bool TryCreateLogicalVector(
            in LogicalScalar x,
            in LogicalScalar y,
            in LogicalScalar z,
            out LogicalVector3 value)
        {
            value = new LogicalVector3(x, y, z);
            return true;
        }

        private static bool IsFinite(Vector2 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y);

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
    }
}
