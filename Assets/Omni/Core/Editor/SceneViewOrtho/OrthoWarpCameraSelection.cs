using Omni.Core;
using Omni.Editor.State;
using UnityEditor;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.SceneViewOrtho
{
    /// <summary>
    /// このScene ViewのOrthographic対数投影パラメータを解決する唯一の場所です。
    /// カメラが供給する描画境界のfloatを入口でLogicalへ変換し、設定の空間正本を保ちます。
    /// </summary>
    internal static class OrthoWarpCameraSelection
    {
        /// <summary>
        /// 指定したScene Viewカメラの、現在有効なOrthographic対数投影パラメータを解決します。
        /// 恒等領域は既定で画面中央50%です。
        /// </summary>
        public static OrthographicViewSettings ResolveSceneViewSettings(
            Camera sceneViewCamera,
            OmniViewState state)
        {
            if (sceneViewCamera == null)
            {
                return OrthographicViewSettings.Default;
            }

            float widthFraction = state?.OrthoIdentityHalfWidthFraction ??
                OrthographicViewSettings.DefaultHalfExtentFraction;
            float heightFraction = state?.OrthoIdentityHalfHeightFraction ??
                OrthographicViewSettings.DefaultHalfExtentFraction;

            float halfHeight = sceneViewCamera.orthographicSize * heightFraction;
            float halfWidth = sceneViewCamera.orthographicSize * sceneViewCamera.aspect * widthFraction;
            float halfDepth = sceneViewCamera.orthographicSize * 0.5f;
            float smaxX = 1f / widthFraction;
            float smaxY = 1f / heightFraction;

            if (!Omni.Logical.Scalar.TryFromFloat(halfWidth, out Omni.Logical.Scalar logicalHalfWidth) ||
                !Omni.Logical.Scalar.TryFromFloat(halfHeight, out Omni.Logical.Scalar logicalHalfHeight) ||
                !Omni.Logical.Scalar.TryFromFloat(halfDepth, out Omni.Logical.Scalar logicalHalfDepth))
            {
                return OrthographicViewSettings.Default;
            }

            Omni.Logical.Scalar qMax = ResolveQMax(
                state?.OrthoLogGridDataType ?? OrthoLogGridDataType.Float);
            return new OrthographicViewSettings(
                logicalHalfWidth,
                logicalHalfHeight,
                logicalHalfDepth,
                smaxX,
                smaxY,
                OrthographicViewSettings.DefaultSmax,
                qMax,
                qMax,
                qMax);
        }

        /// <summary>
        /// 選択されたデータ型が表現できる最大のLogical qMaxを解決します。
        /// </summary>
        private static Omni.Logical.Scalar ResolveQMax(OrthoLogGridDataType dataType)
        {
            if (dataType == OrthoLogGridDataType.Logic)
            {
                return Omni.Logical.Scalar.MaxValue;
            }

            return Omni.Logical.Scalar.TryFromFloat(float.MaxValue, out Omni.Logical.Scalar value)
                ? value
                : OrthographicViewSettings.DefaultQMax;
        }

        /// <summary>
        /// Unity/GPU境界で使うfloatのワープ原点を解決します。
        /// 論理オブジェクトの相対姿勢には使用せず、<see cref="TryResolveWarpOrigin"/>を使います。
        /// </summary>
        public static Vector3 ResolveWarpOrigin(Camera sceneViewCamera, OmniViewState state)
        {
            if (sceneViewCamera == null)
            {
                return Vector3.zero;
            }

            float offset = state?.OrthoWarpDepthOffset ?? 0f;
            Transform camT = sceneViewCamera.transform;
            return camT.position + (camT.forward * offset);
        }

        internal static bool TryResolveWarpOrigin(
            SceneView sceneView,
            OmniViewState state,
            out Omni.Logical.Position3 logicalOrigin)
        {
            logicalOrigin = Omni.Logical.Position3.Zero;
            if (sceneView?.camera == null ||
                !Omni.Logical.SceneViewViewportController.TryGetCameraPosition(
                    sceneView, out Omni.Logical.Position3 logicalCameraPosition))
            {
                return false;
            }

            float offset = state?.OrthoWarpDepthOffset ?? 0f;
            Vector3 forward = sceneView.camera.transform.forward * offset;
            if (!Omni.Logical.Vector3.TryFromFloat3(
                    new float3(forward.x, forward.y, forward.z),
                    out Omni.Logical.Vector3 logicalOffset))
            {
                return false;
            }

            return Omni.Logical.Position3.TryAdd(
                logicalCameraPosition, logicalOffset, out logicalOrigin);
        }
    }
}
