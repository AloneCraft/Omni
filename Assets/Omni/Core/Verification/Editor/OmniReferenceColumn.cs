using System.Collections.Generic;
using System.IO;
using Omni.Verification.Reference;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 画面を分けて比べる検証 Scene に「正解の見本」の列(<see cref="OmniReferenceView"/>)を足す組み立てです。
    /// 見本は最新の列の Camera と同じ視点から、CPU の double で描きます。列は一番右(最新の列の隣)に置きます。
    /// </summary>
    internal static class OmniReferenceColumn
    {
        public const string Title = "正解の見本(CPU・double)";
        public const string TitleEnglish = "Reference (CPU, double)";

        public const string Detail =
            "最新の列と同じ視点から、GPU を使わずに描いた本物の見え方。形・前後・影は正確。陰影は URP Lit の式に合わせた近似" +
            "(反射プローブ・霧・後処理・法線の Texture は再現しない)。最新の列との違いが、方式の限界や近似による劣化";

        public const string DetailEnglish =
            "The true view from the same viewpoint as the newest column, drawn without the GPU. Shapes, occlusion and shadows are exact; " +
            "shading approximates the URP Lit formula (no reflection probes, fog, post-processing or normal maps). " +
            "Differences from the newest column are the limits or approximations of that method";

        private const float OrthographicSize = 5f;
        private static readonly string MaterialPath = RenderingRegressionSceneBuilder.Generated + "/Reference/OmniReference_Display.mat";

        /// <summary>
        /// <paramref name="rect"/> の位置に見本の列を足します。Camera の名前は <paramref name="cameraName"/> で始まる(撮影で一緒に撮るため)。
        /// </summary>
        public static Camera Add(Camera source, Transform sceneRoot, string cameraName, Rect rect,
            List<OmniVerificationSceneControls.ColumnLabel> labels, float noteWidth, string extraDetail = null, string extraDetailEnglish = null)
        {
            Camera camera = Create(source, sceneRoot, cameraName, rect);
            var anchor = new GameObject("Reference label").transform;
            anchor.SetParent(camera.transform, false);
            anchor.localPosition = new Vector3(0f, -OmniVerificationSceneControls.ColumnLabelHeight - 2.2f, 1f);
            string detail = string.IsNullOrEmpty(extraDetail) ? Detail : Detail + "\n" + extraDetail;
            string detailEnglish = string.IsNullOrEmpty(extraDetailEnglish) ? DetailEnglish : DetailEnglish + "\n" + extraDetailEnglish;
            labels.Add(new OmniVerificationSceneControls.ColumnLabel(Title, TitleEnglish, anchor, detail, detailEnglish)
                { camera = camera, width = noteWidth, placement = OmniVerificationSceneControls.PlacementColumnTop });
            return camera;
        }

        /// <summary>見本を描くカメラと表示面を作ります。列名は呼び出し元の画面が表示します。</summary>
        internal static Camera Create(Camera source, Transform sceneRoot, string cameraName, Rect rect)
        {
            var owner = new GameObject(cameraName + " Reference");
            owner.AddComponent<RadialSwitchExcludedCamera>();
            Camera camera = owner.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = OrthographicSize;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 10f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.cullingMask = 1 << OmniReferenceView.Layer;
            camera.rect = rect;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.renderShadows = false;
            data.antialiasing = AntialiasingMode.None;

            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "Reference Display";
            Object.DestroyImmediate(quad.GetComponent<Collider>());
            quad.layer = OmniReferenceView.Layer;
            quad.transform.SetParent(owner.transform, false);
            quad.transform.localPosition = new Vector3(0f, 0f, 1f);
            quad.transform.localScale = new Vector3(OrthographicSize * 2f * (16f / 9f) * rect.width / rect.height, OrthographicSize * 2f, 1f);
            MeshRenderer display = quad.GetComponent<MeshRenderer>();
            display.sharedMaterial = DisplayMaterial();
            display.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            display.receiveShadows = false;
            // 絵は MaterialPropertyBlock で貼るので、Omni のまとめ描き(Scene BRG)に引き取らせない。
            quad.AddComponent<Omni.BatchRendering.RadialSceneBatchRendererExclusion>();

            OmniReferenceView view = owner.AddComponent<OmniReferenceView>();
            view.Source = source;
            view.SceneRoot = sceneRoot;
            view.Display = display;

            return camera;
        }

        /// <summary>見本の列以外の Camera が、見本の板(Layer 29)を映さないようにします。</summary>
        public static void ExcludeReferenceLayerFromOtherCameras()
        {
            foreach (Camera camera in Object.FindObjectsByType<Camera>())
            {
                if (camera.GetComponent<OmniReferenceView>() != null) continue;
                camera.cullingMask &= ~(1 << OmniReferenceView.Layer);
            }
        }

        private static Material DisplayMaterial()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material != null) return material;
            Directory.CreateDirectory(Path.GetDirectoryName(MaterialPath) ?? ".");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            material = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = "OmniReference_Display" };
            material.SetColor("_BaseColor", Color.white);
            AssetDatabase.CreateAsset(material, MaterialPath);
            return material;
        }

        /// <summary>
        /// 撮った画像の、最新の列(見本の左隣)と見本の列の違いを数えます。色の差(sRGB の 0〜1)が 0.1 を超える画素の割合と、
        /// 差の平均を返し、差を 4 倍にした画像を <paramref name="diffPath"/> に保存します。
        /// </summary>
        public static string CompareColumns(Texture2D image, Rect newest, Rect reference, string diffPath)
        {
            int width = Mathf.Min(Mathf.RoundToInt(newest.width), Mathf.RoundToInt(reference.width));
            int height = Mathf.Min(Mathf.RoundToInt(newest.height), Mathf.RoundToInt(reference.height));
            Color32[] pixels = image.GetPixels32();
            int stride = image.width;
            var diff = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            var output = new Color32[width * height];
            int mismatched = 0;
            double total = 0;
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                Color32 a = pixels[(y + (int)newest.y) * stride + x + (int)newest.x];
                Color32 b = pixels[(y + (int)reference.y) * stride + x + (int)reference.x];
                int dr = Mathf.Abs(a.r - b.r), dg = Mathf.Abs(a.g - b.g), db = Mathf.Abs(a.b - b.b);
                int max = Mathf.Max(dr, Mathf.Max(dg, db));
                if (max > 25) mismatched++;
                total += max / 255.0;
                output[y * width + x] = new Color32((byte)Mathf.Min(255, dr * 4), (byte)Mathf.Min(255, dg * 4), (byte)Mathf.Min(255, db * 4), 255);
            }
            diff.SetPixels32(output);
            diff.Apply(false, false);
            File.WriteAllBytes(diffPath, diff.EncodeToPNG());
            Object.DestroyImmediate(diff);
            double count = width * (double)height;
            return $"reference-diff: mismatched={100.0 * mismatched / count:0.00}% meanAbs={total / count:0.0000} diff={Path.GetFullPath(diffPath)}";
        }
    }
}
