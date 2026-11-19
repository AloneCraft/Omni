using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Omni.Editor.Diagnostics
{
    /// <summary>比較試験と不具合報告で共用する同一の読み戻し・RGB差分です。</summary>
    internal static class OmniIssuePixels
    {
        internal static Color32[] Read(RenderTexture target, out byte[] png, bool flipVertically = false)
        {
            var pixels = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                pixels.Apply(false, false);
                Color32[] colors = pixels.GetPixels32();
                if (flipVertically)
                {
                    for (int y = 0; y < target.height / 2; y++)
                    {
                        int top = y * target.width;
                        int bottom = (target.height - y - 1) * target.width;
                        for (int x = 0; x < target.width; x++)
                            (colors[top + x], colors[bottom + x]) = (colors[bottom + x], colors[top + x]);
                    }
                    pixels.SetPixels32(colors);
                }
                png = pixels.EncodeToPNG();
                return colors;
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(pixels);
            }
        }

        internal static Color32[] Difference(Color32[] left, Color32[] right)
        {
            if (left.Length != right.Length) throw new ArgumentException("比較画像の寸法が一致しません。");
            byte Delta(byte a, byte b) => (byte)Math.Min(255, 4 * Math.Abs(a - b));
            var result = new Color32[left.Length];
            for (int i = 0; i < left.Length; i++)
                result[i] = new Color32(Delta(left[i].r, right[i].r), Delta(left[i].g, right[i].g),
                    Delta(left[i].b, right[i].b), 255);
            return result;
        }

        internal static byte[] EncodeDifference(Color32[] left, Color32[] right, int width, int height)
        {
            var image = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                image.SetPixels32(Difference(left, right));
                image.Apply(false, false);
                return image.EncodeToPNG();
            }
            finally { Object.DestroyImmediate(image); }
        }
    }
}
