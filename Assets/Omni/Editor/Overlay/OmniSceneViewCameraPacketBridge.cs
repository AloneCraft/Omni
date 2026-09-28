using UnityEngine;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// Editor専用描画経路へ、Camera別のRadial packetを値として渡します。
    /// 最後に描画した別CameraのShader globalを読むことはありません。
    /// </summary>
    internal static class OmniSceneViewCameraPacketBridge
    {
        internal const int VectorCount = 14;

        internal static bool TryGetLogicalCenter(
            Camera camera, out Omni.Logical.Position3 logicalCenter)
        {
            logicalCenter = Omni.Logical.Position3.Zero;
            if (camera == null || camera.cameraType != CameraType.SceneView ||
                !Omni.RadialGlobalRenderSystem.TryGetSharedCameraPacket(
                    camera.GetEntityId(), out var packet) ||
                !packet.Enabled || !packet.HasLogicalCenter)
            {
                return false;
            }

            logicalCenter = packet.LogicalCenter;
            return true;
        }

        internal static bool TryCopy(Camera camera, Vector4[] destination)
        {
            if (camera == null || destination == null ||
                destination.Length < VectorCount ||
                camera.cameraType != CameraType.SceneView ||
                !Omni.RadialGlobalRenderSystem.TryGetSharedCameraPacket(
                    camera.GetEntityId(), out var packet))
            {
                return false;
            }

            destination[0] = packet.State;
            destination[1] = packet.Curve;
            destination[2] = packet.EyeRelative;
            destination[3] = packet.OriginRelative;
            destination[4] = packet.ViewRow0;
            destination[5] = packet.ViewRow1;
            destination[6] = packet.ViewRow2;
            destination[7] = packet.PreviousState;
            destination[8] = packet.PreviousCurve;
            destination[9] = packet.PreviousEyeRelative;
            destination[10] = packet.PreviousOriginRelative;
            destination[11] = packet.PreviousViewRow0;
            destination[12] = packet.PreviousViewRow1;
            destination[13] = packet.PreviousViewRow2;
            return true;
        }
    }
}
