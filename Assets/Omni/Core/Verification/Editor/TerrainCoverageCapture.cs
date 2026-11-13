using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 地形の検証 Scene(<see cref="TerrainCoverageSceneBuilder"/>)を Edit Mode で描いて PNG に保存します。
    /// Terrain Lit Graph(右の地形)が、URP 標準の Terrain Lit(左)と同じ絵になるかを、光の向き・色・点光源・遠い場所で比べる用です。
    /// 保存先: Logs/OmniTerrainCoverage/&lt;名前&gt;.png
    /// </summary>
    public static class TerrainCoverageCapture
    {
        public static string ScenePath => RenderingRegressionSceneBuilder.Root + "/Functions/RenderingCoverage/TerrainVegetation.unity";

        /// <summary>
        /// 「名前|pitch|yaw|r|g|b|far|point」。光(Directional)の向き(度)と色、全体を +X へ動かす量(m。0 で動かさない)、
        /// point が 1 なら地形の上に点光源を足します。後ろの項目は省略できます(省略時は 50|-30|1|1|1|0|0)。
        /// </summary>
        public static IEnumerator CaptureRoutine(string spec, Action<string> done)
        {
            string[] parts = spec.Split('|');
            string name = parts[0];
            double Number(int index, double fallback) =>
                parts.Length > index ? double.Parse(parts[index], CultureInfo.InvariantCulture) : fallback;
            Scene active = SceneManager.GetActiveScene();
            Scene scene = active.path == ScenePath ? active : EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Camera camera = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Camera>(true)).First();
            Light sun = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Light>(true))
                .First(light => light.type == LightType.Directional);
            Omni.Logical.Transform rootLogical = scene.GetRootGameObjects()[0].GetComponent<Omni.Logical.Transform>();
            Quaternion savedRotation = sun.transform.localRotation;
            Color savedColor = sun.color;
            Omni.Logical.Vector3 savedPosition = rootLogical.LocalPosition;
            GameObject point = null;
            try
            {
                sun.transform.localRotation = Quaternion.Euler((float)Number(1, 50), (float)Number(2, -30), 0f);
                sun.color = new Color((float)Number(3, 1), (float)Number(4, 1), (float)Number(5, 1), 1f);
                if (Number(6, 0) != 0)
                {
                    if (!Omni.Logical.Scalar.TryParse(Number(6, 0).ToString("R", CultureInfo.InvariantCulture), out var far))
                        throw new InvalidOperationException("遠さを Logical へ変換できません。");
                    rootLogical.LocalPosition = new Omni.Logical.Vector3(far, savedPosition.Y, savedPosition.Z);
                    rootLogical.SyncUnityTransform();
                }
                if (Number(7, 0) != 0)
                {
                    point = new GameObject("Capture Point Light");
                    point.transform.SetParent(camera.transform.parent, false);
                    point.transform.localPosition = new Vector3(0f, 2.5f, 0f);
                    Light light = point.AddComponent<Light>();
                    light.type = LightType.Point;
                    light.range = 9f;
                    light.intensity = 25f;
                    light.color = new Color(1f, 0.7f, 0.4f, 1f);
                }
                const int width = 1280, height = 720;
                var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var readback = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
                try
                {
                    using (OmniVerificationEditorRoutine.SynchronousShaderCompilation())
                    {
                        yield return OmniVerificationEditorRoutine.Frames(20);
                        RenderTexture previous = RenderTexture.active;
                        try
                        {
                            camera.targetTexture = target;
                            camera.Render();
                            camera.Render();
                            RenderTexture.active = target;
                            readback.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                            readback.Apply(false, false);
                        }
                        finally
                        {
                            camera.targetTexture = null;
                            RenderTexture.active = previous;
                        }
                        string directory = Path.Combine("Logs", "OmniTerrainCoverage");
                        Directory.CreateDirectory(directory);
                        string path = Path.Combine(directory, name + ".png");
                        File.WriteAllBytes(path, readback.EncodeToPNG());
                        done?.Invoke("captured " + Path.GetFullPath(path));
                    }
                }
                finally
                {
                    target.Release();
                    UnityEngine.Object.DestroyImmediate(target);
                    UnityEngine.Object.DestroyImmediate(readback);
                }
            }
            finally
            {
                if (point != null) UnityEngine.Object.DestroyImmediate(point);
                sun.transform.localRotation = savedRotation;
                sun.color = savedColor;
                rootLogical.LocalPosition = savedPosition;
                rootLogical.SyncUnityTransform();
            }
        }
    }
}
