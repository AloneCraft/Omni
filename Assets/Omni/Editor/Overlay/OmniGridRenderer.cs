using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using ScaleSpace;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// Scene ViewにUnityワールド座標系のグリッドをGL.LINESで描画します。
    /// 基準カメラがScene Viewカメラ自身のときは放射対数投影で歪ませ、
    /// それ以外は直線グリッド（軽量）を描きます。
    /// </summary>
    [InitializeOnLoad]
    internal static class OmniGridRenderer
    {
        private const float GridExtent = 100.0f;
        private const int GridHalfCount = 2; // ±2 = 5×5=25本の平行線/軸

        private static readonly Color GridColorX = new(1.0f, 0.35f, 0.35f, 0.25f);
        private static readonly Color GridColorY = new(0.35f, 1.0f, 0.35f, 0.25f);
        private static readonly Color GridColorZ = new(0.35f, 0.55f, 1.0f, 0.25f);

        private static Material s_LineMaterial;

        static OmniGridRenderer()
        {
            SceneView.duringSceneGui += OnSceneGui;
        }

        private static void OnSceneGui(SceneView sceneView)
        {
            if (sceneView == null || sceneView.camera == null)
            {
                return;
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);

            if (!state.ShowGridX && !state.ShowGridY && !state.ShowGridZ)
            {
                return;
            }

            bool sceneViewRadial = !Application.isPlaying && !state.UseGameCameraAsWarpCenter;
            Transform camT;
            ScaleSpaceRadialSettings radialSettings;
            bool drawDistorted;

            if (sceneViewRadial)
            {
                camT = sceneView.camera.transform;
                radialSettings = ResolveRadialSettingsForSceneView(state);
                drawDistorted = true;
            }
            else
            {
                Camera warpCamera = LogicalWarpCameraSelection.Resolve(state);
                camT = warpCamera != null ? warpCamera.transform : sceneView.camera.transform;

                if (warpCamera != null && warpCamera.TryGetComponent(out RadialCamera driver))
                {
                    radialSettings = ScaleSpaceRadialSettings.FromDriver(driver);
                    drawDistorted = true;
                }
                else
                {
                    radialSettings = default;
                    drawDistorted = false;
                }
            }

            if (s_LineMaterial == null)
            {
                Shader shader = Shader.Find("Hidden/Internal-Colored");
                s_LineMaterial = new Material(shader);
                s_LineMaterial.hideFlags = HideFlags.HideAndDontSave;
                s_LineMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                s_LineMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                s_LineMaterial.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                s_LineMaterial.SetInt("_ZWrite", 0);
            }

            s_LineMaterial.SetPass(0);
            GL.PushMatrix();
            GL.Begin(GL.LINES);

            float gridSpacing = (int)state.GridSpacingBase;

            Vector3 camPos = sceneView.camera.transform.position;
            var gridCenter = new double3(
                Mathf.Round(camPos.x / gridSpacing) * gridSpacing,
                Mathf.Round(camPos.y / gridSpacing) * gridSpacing,
                Mathf.Round(camPos.z / gridSpacing) * gridSpacing);

            int segments = drawDistorted ? 5 : 0;

            if (state.ShowGridX)
            {
                if (drawDistorted)
                    DrawGridLines(0, GridHalfCount, gridSpacing, GridExtent, segments,
                        camT, radialSettings, gridCenter, GridColorX);
                else
                    DrawStraightGrid(0, GridHalfCount, gridSpacing, GridExtent,
                        GridColorX, camT, gridCenter);
            }

            if (state.ShowGridY)
            {
                if (drawDistorted)
                    DrawGridLines(1, GridHalfCount, gridSpacing, GridExtent, segments,
                        camT, radialSettings, gridCenter, GridColorY);
                else
                    DrawStraightGrid(1, GridHalfCount, gridSpacing, GridExtent,
                        GridColorY, camT, gridCenter);
            }

            if (state.ShowGridZ)
            {
                if (drawDistorted)
                    DrawGridLines(2, GridHalfCount, gridSpacing, GridExtent, segments,
                        camT, radialSettings, gridCenter, GridColorZ);
                else
                    DrawStraightGrid(2, GridHalfCount, gridSpacing, GridExtent,
                        GridColorZ, camT, gridCenter);
            }

            GL.End();
            GL.PopMatrix();
        }

        private static ScaleSpaceRadialSettings ResolveRadialSettingsForSceneView(OmniViewState state)
        {
            Camera priority = LogicalActiveCameraResolver.Resolve();
            if (priority != null && priority.TryGetComponent(out RadialCamera driver) && driver.enabled)
            {
                return ScaleSpaceRadialSettings.FromDriver(driver);
            }

            return OmniEditorSettings.instance.DefaultRadialSettings;
        }

        private static void DrawStraightGrid(int axisId, int halfCount, float spacing,
            float extent, Color baseColor, Transform camT, double3 center)
        {
            Vector3 camPos = camT.position;
            float maxDist = extent * 1.5f;

            for (int a = -halfCount; a <= halfCount; a++)
            {
                for (int b = -halfCount; b <= halfCount; b++)
                {
                    Vector3 midPoint;
                    Vector3 dir;
                    float lineLen = extent * 2f;

                    switch (axisId)
                    {
                        case 0:
                            midPoint = new Vector3((float)center.x, (float)(center.y + a * spacing), (float)(center.z + b * spacing));
                            dir = Vector3.right;
                            break;
                        case 1:
                            midPoint = new Vector3((float)(center.x + a * spacing), (float)center.y, (float)(center.z + b * spacing));
                            dir = Vector3.up;
                            break;
                        default:
                            midPoint = new Vector3((float)(center.x + a * spacing), (float)(center.y + b * spacing), (float)center.z);
                            dir = Vector3.forward;
                            break;
                    }

                    float dist = Vector3.Distance(midPoint, camPos);
                    float alpha = 1f - Mathf.Clamp01(dist / maxDist);
                    alpha *= baseColor.a;
                    GL.Color(new Color(baseColor.r, baseColor.g, baseColor.b, alpha));

                    Vector3 p1 = midPoint - dir * lineLen * 0.5f;
                    Vector3 p2 = midPoint + dir * lineLen * 0.5f;
                    GL.Vertex(p1);
                    GL.Vertex(p2);
                }
            }
        }

        private static void DrawGridLines(int axisId, int halfCount, float spacing, float extent,
            int segments, Transform camT, in ScaleSpaceRadialSettings settings, double3 center,
            Color color)
        {
            float segLen = extent / segments;
            GL.Color(color);

            for (int a = -halfCount; a <= halfCount; a++)
            {
                for (int b = -halfCount; b <= halfCount; b++)
                {
                    for (int s = -segments; s < segments; s++)
                    {
                        double3 p1, p2;
                        switch (axisId)
                        {
                            case 0: p1 = center + new double3(s * segLen, a * spacing, b * spacing);
                                    p2 = center + new double3((s + 1) * segLen, a * spacing, b * spacing); break;
                            case 1: p1 = center + new double3(a * spacing, s * segLen, b * spacing);
                                    p2 = center + new double3(a * spacing, (s + 1) * segLen, b * spacing); break;
                            default: p1 = center + new double3(a * spacing, b * spacing, s * segLen);
                                     p2 = center + new double3(a * spacing, b * spacing, (s + 1) * segLen); break;
                        }

                        if (!ProjectPoint(p1, camT, settings, out Vector3 wp1) ||
                            !ProjectPoint(p2, camT, settings, out Vector3 wp2))
                            continue;

                        GL.Vertex(wp1);
                        GL.Vertex(wp2);
                    }
                }
            }
        }

        /// <summary>
        /// 論理ワールド座標をワープ後のUnityワールド座標へ写像します。
        /// ワープは中心からの距離のみに作用します。
        /// </summary>
        private static bool ProjectPoint(double3 logicalPos, Transform camT,
            in ScaleSpaceRadialSettings settings, out Vector3 worldPos)
        {
            worldPos = Vector3.zero;
            var camPos = new double3(camT.position.x, camT.position.y, camT.position.z);

            if (!settings.TryMap(logicalPos - camPos, out double3 mapped))
                return false;

            double3 renderPos = camPos + mapped;
            worldPos = new Vector3((float)renderPos.x, (float)renderPos.y, (float)renderPos.z);
            return true;
        }
    }
}
