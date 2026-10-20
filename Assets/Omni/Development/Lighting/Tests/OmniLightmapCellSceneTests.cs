using System.IO;
using NUnit.Framework;
using Omni.Development.Lighting.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Development.Lighting.Tests
{
    public sealed class OmniLightmapCellSceneTests
    {
        private const float MeanTolerance = 0.01f;

        private static OmniLightmapCellAdapter Open(string path, string[] origins)
        {
            if (!File.Exists(path))
                OmniLightmapCellSceneBuilder.Build(path, origins, true);
            EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            return Object.FindFirstObjectByType<OmniLightmapCellAdapter>();
        }

        private static Vector3 ViewOffset => new Vector3(0f, 2f, -8f);

        private static Omni.Logical.Position3 Logical(string x, Vector3 offset)
        {
            Assert.IsTrue(Omni.Logical.Scalar.TryParse(x, out Omni.Logical.Scalar sx));
            Assert.IsTrue(Omni.Logical.Position3.TryAdd(
                new Omni.Logical.Position3(new Omni.Logical.Vector3(
                    sx, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero)),
                Vec(offset), out Omni.Logical.Position3 p));
            return p;
        }

        private static Omni.Logical.Vector3 Vec(Vector3 v)
        {
            Assert.IsTrue(Omni.Logical.Vector3.TryFromFloat3(
                new Unity.Mathematics.float3(v.x, v.y, v.z), out Omni.Logical.Vector3 r));
            return r;
        }

        private static Color[] Render(Vector3 position)
        {
            var go = new GameObject("LM Probe Camera");
            try
            {
                Camera camera = go.AddComponent<Camera>();
                camera.transform.position = position;
                camera.transform.rotation = Quaternion.Euler(8f, 0f, 0f);
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.fieldOfView = 60f;
                camera.allowHDR = false;
                RenderTexture rt = RenderTexture.GetTemporary(128, 128, 24, RenderTextureFormat.ARGB32);
                camera.targetTexture = rt;
                camera.Render();
                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(128, 128, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, 128, 128), 0, 0);
                RenderTexture.active = previous;
                camera.targetTexture = null;
                RenderTexture.ReleaseTemporary(rt);
                Color[] pixels = tex.GetPixels();
                Object.DestroyImmediate(tex);
                return pixels;
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        private static float Mean(Color[] pixels)
        {
            float sum = 0f;
            foreach (Color c in pixels)
                sum += (c.r + c.g + c.b) / 3f;
            return sum / pixels.Length;
        }

        private static float MeanAbsDiff(Color[] a, Color[] b)
        {
            Assert.AreEqual(a.Length, b.Length);
            float sum = 0f;
            for (int i = 0; i < a.Length; i++)
                sum += (Mathf.Abs(a[i].r - b[i].r) + Mathf.Abs(a[i].g - b[i].g) + Mathf.Abs(a[i].b - b[i].b)) / 3f;
            return sum / a.Length;
        }

        [Test]
        public void Parity_PlainLightmapAndAdapterLightmapMatch()
        {
            OmniLightmapCellAdapter adapter = Open(
                OmniLightmapCellSceneBuilder.ParityScene, OmniLightmapCellSceneBuilder.ParityOrigins);
            Assert.IsTrue(adapter.TryValidateLightmaps(out string reason), reason);

            Assert.IsTrue(adapter.TrySelect(Logical("500", ViewOffset), out int cell, out Vector3 baked, out reason), reason);
            Assert.AreEqual(1, cell);

            Color[] plain = Render(new Vector3(0f, 0f, 0f) + ViewOffset);
            Color[] viaAdapter = Render(baked);

            // 背景一致を合格にしない: 両方が実際にメッシュを描画していること。
            Assert.Greater(Mean(plain), 0.02f, "plain image is blank");
            Assert.Greater(Mean(viaAdapter), 0.02f, "adapter image is blank");
            float diff = MeanAbsDiff(plain, viaAdapter);
            Assert.LessOrEqual(diff, MeanTolerance, $"mean abs diff {diff}");
            TestContext.WriteLine($"parity meanAbsDiff={diff}");
        }

        [Test]
        public void Huge_EachCellSelectsExactBakedPositionAndRenders()
        {
            OmniLightmapCellAdapter adapter = Open(
                OmniLightmapCellSceneBuilder.HugeScene, OmniLightmapCellSceneBuilder.HugeOrigins);
            Assert.IsTrue(adapter.TryValidateLightmaps(out string reason), reason);

            string[] origins = { "1e9", "1e12" };
            float reference = -1f;
            for (int i = 0; i < origins.Length; i++)
            {
                Assert.IsTrue(adapter.TrySelect(Logical(origins[i], ViewOffset), out int cell, out Vector3 baked, out reason), reason);
                Assert.AreEqual(i, cell);
                Assert.AreEqual(new Vector3(i * OmniLightmapCellSceneBuilder.CellSpacing, 0f, 0f) + ViewOffset, baked);
                float mean = Mean(Render(baked));
                Assert.Greater(mean, 0.02f, $"cell {i} image is blank");
                if (reference < 0f)
                    reference = mean;
                Assert.AreEqual(reference, mean, MeanTolerance, $"cell {i} luminance differs");
            }
        }

        [Test]
        public void Huge_FailsClosedFarFromEveryCell()
        {
            OmniLightmapCellAdapter adapter = Open(
                OmniLightmapCellSceneBuilder.HugeScene, OmniLightmapCellSceneBuilder.HugeOrigins);
            Assert.IsFalse(adapter.TrySelect(Logical("5e11", Vector3.zero), out int cell, out _, out string reason));
            Assert.AreEqual(-1, cell);
            Assert.IsNotEmpty(reason);
        }

        [Test]
        public void Huge_SeamBetweenAdjacentCellsIsContinuousAndStable()
        {
            OmniLightmapCellAdapter adapter = Open(
                OmniLightmapCellSceneBuilder.HugeScene, OmniLightmapCellSceneBuilder.HugeOrigins);

            // Cell 2 (1e12) と Cell 3 (1e12+4000) の境界は +2000。
            string a = "1000000000000";
            Assert.IsTrue(adapter.TrySelect(Logical(a, new Vector3(1900f, 0f, 0f)), out int c0, out _, out _));
            Assert.AreEqual(2, c0);
            Assert.IsTrue(adapter.TrySelect(Logical(a, new Vector3(2010f, 0f, 0f)), out int c1, out _, out _));
            Assert.AreEqual(2, c1, "hysteresis must keep the current cell near the seam");
            Assert.IsTrue(adapter.TrySelect(Logical(a, new Vector3(2200f, 0f, 0f)), out int c2, out _, out _));
            Assert.AreEqual(3, c2);

            Assert.IsTrue(adapter.TrySelect(Logical(a, ViewOffset), out _, out Vector3 bakedA, out _));
            Assert.IsTrue(adapter.TrySelect(Logical("1000000004000", ViewOffset), out _, out Vector3 bakedB, out _));
            float meanA = Mean(Render(bakedA));
            float meanB = Mean(Render(bakedB));
            Assert.Greater(meanA, 0.02f);
            Assert.AreEqual(meanA, meanB, MeanTolerance, "luminance step across the seam");
        }
    }
}
