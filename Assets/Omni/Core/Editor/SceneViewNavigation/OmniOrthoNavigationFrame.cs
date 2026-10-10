using Omni.Core;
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
        internal readonly Omni.Logical.Position3 WarpOrigin;
        internal readonly Vector3 PhysicalWarpOrigin;
        internal readonly Vector3 Right;
        internal readonly Vector3 Up;
        internal readonly Vector3 Forward;
        internal readonly Omni.Logical.Vector3 PreciseRight;
        internal readonly Omni.Logical.Vector3 PreciseUp;
        internal readonly Omni.Logical.Vector3 PreciseForward;
        internal readonly OrthographicViewSettings Settings;
        internal readonly float ViewHalfWidth;
        internal readonly float ViewHalfHeight;
        internal readonly int PixelWidth;
        internal readonly int PixelHeight;

        private OmniOrthoNavigationFrame(
            Camera camera,
            in Omni.Logical.Position3 logicalWarpOrigin,
            Vector3 physicalWarpOrigin,
            Vector3 right,
            Vector3 up,
            Vector3 forward,
            in Omni.Logical.Vector3 logicalRight,
            in Omni.Logical.Vector3 logicalUp,
            in Omni.Logical.Vector3 logicalForward,
            in OrthographicViewSettings settings,
            float viewHalfWidth,
            float viewHalfHeight,
            int pixelWidth,
            int pixelHeight)
        {
            Camera = camera;
            WarpOrigin = logicalWarpOrigin;
            PhysicalWarpOrigin = physicalWarpOrigin;
            Right = right;
            Up = up;
            Forward = forward;
            PreciseRight = logicalRight;
            PreciseUp = logicalUp;
            PreciseForward = logicalForward;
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
                !OrthoWarpCameraSelection.TryResolveWarpOrigin(
                    sceneView, state, out Omni.Logical.Position3 logicalOrigin))
            {
                return false;
            }

            Vector3 right = camera.transform.right;
            Vector3 up = camera.transform.up;
            Vector3 forward = camera.transform.forward;
            if (!IsFinite(right) || !IsFinite(up) || !IsFinite(forward) ||
                !Omni.Logical.Vector3.TryFromFloat3(
                    new float3(right.x, right.y, right.z), out Omni.Logical.Vector3 logicalRight) ||
                !Omni.Logical.Vector3.TryFromFloat3(
                    new float3(up.x, up.y, up.z), out Omni.Logical.Vector3 logicalUp) ||
                !Omni.Logical.Vector3.TryFromFloat3(
                    new float3(forward.x, forward.y, forward.z), out Omni.Logical.Vector3 logicalForward))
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
            in Omni.Logical.Position3 logicalPosition,
            out Vector3 physicalPosition,
            out Vector2 guiPosition,
            out float mappedDepth)
        {
            physicalPosition = Vector3.zero;
            guiPosition = Vector2.zero;
            mappedDepth = 0f;
            if (Camera == null ||
                !TryGetCameraLocal(logicalPosition, out Omni.Logical.Vector3 logicalLocal) ||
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
            out Omni.Logical.Position3 logicalPosition)
        {
            logicalPosition = Omni.Logical.Position3.Zero;
            if (!TryResolveMappedCameraLocal(
                    guiPosition, mappedDepth, out Vector3 mappedLocal))
            {
                return false;
            }

            return Settings.TryUnmap(mappedLocal, out Omni.Logical.Vector3 local) &&
                TryCameraLocalToPosition(local, out logicalPosition);
        }

        /// <summary>
        /// 対象のLogical位置を指定GUI座標へ正確に投影するためのEyeを、開始Frameから解きます。
        /// </summary>
        /// <remarks>
        /// クリック地点ではなく対象自身の開始GUI位置へマウス総差分を加えた座標を渡します。
        /// これにより線形領域と対数領域を跨いでも、対象の画面移動量はマウス移動量と一致します。
        /// </remarks>
        internal bool TryResolveEyeForTargetAtGui(
            in Omni.Logical.Position3 target,
            Vector2 desiredGuiPosition,
            float mappedDepth,
            in Omni.Logical.Position3 startEye,
            out Omni.Logical.Position3 desiredEye)
        {
            desiredEye = startEye;
            if (!TryResolveMappedCameraLocal(
                    desiredGuiPosition, mappedDepth, out Vector3 mappedLocal) ||
                !Settings.TryUnmap(mappedLocal, out Omni.Logical.Vector3 desiredTargetLocal) ||
                !TryResolveOriginForTarget(target, desiredTargetLocal, out Omni.Logical.Position3 desiredOrigin) ||
                !Omni.Logical.Position3.TryDifference(
                    WarpOrigin, startEye, out Omni.Logical.Vector3 originOffset) ||
                !Omni.Logical.Vector3.TryNegate(
                    originOffset, out Omni.Logical.Vector3 inverseOffset))
            {
                return false;
            }

            return Omni.Logical.Position3.TryAdd(desiredOrigin, inverseOffset, out desiredEye);
        }

        /// <summary>Logical位置をこのFrameのカメラローカル座標へ変換します。</summary>
        internal bool TryGetCameraLocal(
            in Omni.Logical.Position3 logicalPosition,
            out Omni.Logical.Vector3 local)
        {
            local = Omni.Logical.Vector3.Zero;
            return Omni.Logical.Position3.TryDifference(
                    logicalPosition, WarpOrigin, out Omni.Logical.Vector3 relative) &&
                Omni.Logical.Vector3.TryDot(relative, PreciseRight, out Omni.Logical.Scalar x) &&
                Omni.Logical.Vector3.TryDot(relative, PreciseUp, out Omni.Logical.Scalar y) &&
                Omni.Logical.Vector3.TryDot(relative, PreciseForward, out Omni.Logical.Scalar z) &&
                TryCreateVector(x, y, z, out local);
        }

        /// <summary>カメラローカルLogical座標をワールドLogical位置へ変換します。</summary>
        internal bool TryCameraLocalToPosition(
            in Omni.Logical.Vector3 local,
            out Omni.Logical.Position3 logicalPosition)
        {
            logicalPosition = Omni.Logical.Position3.Zero;
            return TryCameraLocalToVector(local, out Omni.Logical.Vector3 world) &&
                Omni.Logical.Position3.TryAdd(WarpOrigin, world, out logicalPosition);
        }

        /// <summary>
        /// 指定した対象を指定のカメラローカルLogical位置へ置くためのWarp原点を解きます。
        /// </summary>
        internal bool TryResolveOriginForTarget(
            in Omni.Logical.Position3 target,
            in Omni.Logical.Vector3 targetCameraLocal,
            out Omni.Logical.Position3 logicalOrigin)
        {
            logicalOrigin = Omni.Logical.Position3.Zero;
            return TryCameraLocalToVector(targetCameraLocal, out Omni.Logical.Vector3 world) &&
                Omni.Logical.Vector3.TryNegate(world, out Omni.Logical.Vector3 inverse) &&
                Omni.Logical.Position3.TryAdd(target, inverse, out logicalOrigin);
        }

        private bool TryCameraLocalToVector(
            in Omni.Logical.Vector3 local,
            out Omni.Logical.Vector3 world)
        {
            world = Omni.Logical.Vector3.Zero;
            return Omni.Logical.Vector3.TryScale(PreciseRight, local.X, out Omni.Logical.Vector3 x) &&
                Omni.Logical.Vector3.TryScale(PreciseUp, local.Y, out Omni.Logical.Vector3 y) &&
                Omni.Logical.Vector3.TryScale(PreciseForward, local.Z, out Omni.Logical.Vector3 z) &&
                Omni.Logical.Vector3.TryAdd(x, y, out Omni.Logical.Vector3 xy) &&
                Omni.Logical.Vector3.TryAdd(xy, z, out world);
        }

        /// <summary>GUI座標と既知のDepthを開始Frameの写像後カメラローカル座標へ変換します。</summary>
        private bool TryResolveMappedCameraLocal(
            Vector2 guiPosition,
            float mappedDepth,
            out Vector3 mappedLocal)
        {
            mappedLocal = Vector3.zero;
            if (!IsFinite(guiPosition) || !float.IsFinite(mappedDepth) ||
                PixelWidth <= 0 || PixelHeight <= 0 ||
                !(ViewHalfWidth > 0f) || !(ViewHalfHeight > 0f))
            {
                return false;
            }

            float normalizedX = ((guiPosition.x / PixelWidth) - 0.5f) * 2f;
            float normalizedY = (0.5f - (guiPosition.y / PixelHeight)) * 2f;
            mappedLocal = new Vector3(
                normalizedX * ViewHalfWidth,
                normalizedY * ViewHalfHeight,
                mappedDepth);
            return IsFinite(mappedLocal);
        }

        private static bool TryCreateVector(
            in Omni.Logical.Scalar x,
            in Omni.Logical.Scalar y,
            in Omni.Logical.Scalar z,
            out Omni.Logical.Vector3 value)
        {
            value = new Omni.Logical.Vector3(x, y, z);
            return true;
        }

        private static bool IsFinite(Vector2 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y);

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
    }
}
