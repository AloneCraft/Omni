using Omni;
using ScaleSpace;
using UnityEngine;

namespace Omni.Editor.SceneViewRadial
{
    /// <summary>
    /// GPU頂点ワープの中心をSceneViewカメラへ移すための隠しプロキシです。
    /// <see cref="ScaleSpace.Render.RadialGlobalRenderSystem"/> は
    /// <see cref="RadialCamera"/> の transform.position をワープ中心として読むため、
    /// SceneViewカメラに追従するダミーのGameObjectを1つだけ用意し、そこへドライバを載せます。
    /// </summary>
    internal static class RadialGlobalEditorAnchor
    {
        private const string AnchorName = "[Omni] SceneView Radial Anchor";

        private static GameObject s_AnchorObject;
        private static RadialCamera s_Driver;

        internal static RadialCamera Current => s_Driver;

        internal static RadialCamera Update(Vector3 worldPosition, in ScaleSpaceRadialSettings settings)
        {
            EnsureCreated();
            if (s_Driver == null) return null;

            s_AnchorObject.transform.position = worldPosition;
            settings.ApplyTo(s_Driver);
            return s_Driver;
        }

        internal static void Dispose()
        {
            if (s_AnchorObject != null)
                Object.DestroyImmediate(s_AnchorObject);

            s_AnchorObject = null;
            s_Driver = null;
        }

        private static void EnsureCreated()
        {
            if (s_AnchorObject != null && s_Driver != null) return;

            Dispose();

            s_AnchorObject = new GameObject(AnchorName)
            {
                hideFlags = HideFlags.HideAndDontSave,
            };

            s_Driver = s_AnchorObject.AddComponent<RadialCamera>();
            if (s_AnchorObject.TryGetComponent(out Camera camera))
            {
                camera.enabled = false;
                camera.cullingMask = 0;
            }
        }
    }
}
