using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Project ウィンドウで資産に付くのと同じアイコンを、Unity から受け取ります。
    /// </summary>
    /// <remarks>
    /// 名前で引くと、無い版では Console に警告が出ます。そのため、型や実在の資産から Unity に答えさせます。
    /// 名前で引くのは、警告を出さない <see cref="EditorGUIUtility.FindTexture"/> で、無ければ null になる物だけです。
    /// </remarks>
    internal static class OmniAssetIcons
    {
        private static Texture s_ShaderGraph;
        private static bool s_ShaderGraphSearched;

        internal static Texture Material => AssetPreview.GetMiniTypeThumbnail(typeof(Material));

        /// <summary>マテリアルバリアントのアイコンです。この版に無ければ null です。</summary>
        internal static Texture MaterialVariant => EditorGUIUtility.FindTexture("MaterialVariant Icon");

        /// <summary>手書きのシェーダー（.shader）のアイコンです。</summary>
        internal static Texture Shader => AssetPreview.GetMiniTypeThumbnail(typeof(Shader));

        /// <summary>
        /// Shader Graph のアイコンです。Shader Graph の取り込みが付ける物なので、実在の .shadergraph から受け取ります。
        /// 見つからなければ、手書きのシェーダーのアイコンを返します。
        /// </summary>
        internal static Texture ShaderGraph
        {
            get
            {
                if (s_ShaderGraph == null && !s_ShaderGraphSearched)
                {
                    s_ShaderGraphSearched = true;
                    foreach (string path in AssetDatabase.GetAllAssetPaths())
                    {
                        if (!path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase)) continue;
                        s_ShaderGraph = AssetDatabase.GetCachedIcon(path);
                        if (s_ShaderGraph != null) break;
                    }
                }
                return s_ShaderGraph != null ? s_ShaderGraph : Shader;
            }
        }

        /// <summary>シェーダーの元のファイルに合うアイコンです。</summary>
        internal static Texture ForShaderSource(string path) =>
            path != null && path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase) ? ShaderGraph : Shader;
    }

    /// <summary>
    /// Omni Manager のタブの見出しに付けるアイコンです。
    /// </summary>
    /// <remarks>
    /// マテリアルとシェーダーのタブは、Project ウィンドウと同じ Unity のアイコンを使います（<see cref="OmniAssetIcons"/>）。
    /// 事前計算と一括描画には対応する資産のアイコンが無いので、コードで描いて作ります。
    /// 形は 0〜1 の座標の関数で決め、画素ごとに 4×4 点で塗りの割合を求めて縁を滑らかにします。
    /// 画面の倍率と Editor の明暗ごとに一度だけ作り、使い回します。
    /// </remarks>
    internal static class OmniManagerTabIcons
    {
        /// <summary>
        /// タブに並べるアイコンです。マテリアルはマテリアルとバリアント、シェーダーは Shader Graph と手書きの 2 つです。
        /// 知らないタブなら空です。
        /// </summary>
        internal static IReadOnlyList<Texture> For(IOmniManagerTab tab)
        {
            var icons = new List<Texture>(2);
            switch (tab)
            {
                case MaterialsTab _:
                    icons.Add(OmniAssetIcons.Material);
                    icons.Add(OmniAssetIcons.MaterialVariant);
                    break;
                case ShadersTab _:
                    icons.Add(OmniAssetIcons.ShaderGraph);
                    icons.Add(OmniAssetIcons.Shader);
                    break;
                case BakeTab _: icons.Add(Get("bake", Clock)); break;
                case SceneBrgTab _: icons.Add(Get("batched", Layers)); break;
            }
            icons.RemoveAll(icon => icon == null);
            // 同じ絵が二つ来たとき（Shader Graph が見つからない場合など）は一つにします。
            if (icons.Count == 2 && icons[0] == icons[1]) icons.RemoveAt(1);
            return icons;
        }
        /// <summary>見出しに描く大きさ（ポイント）です。</summary>
        internal const float SizePoints = 14f;

        private delegate Color IconShape(float x, float y, Palette palette);

        private readonly struct Palette
        {
            internal Palette(bool dark)
            {
                Line = dark ? new Color(0.82f, 0.82f, 0.82f) : new Color(0.24f, 0.24f, 0.24f);
                Accent = dark ? new Color(0.36f, 0.62f, 0.95f) : new Color(0.18f, 0.43f, 0.78f);
                Warm = dark ? new Color(0.95f, 0.62f, 0.30f) : new Color(0.85f, 0.45f, 0.12f);
                Cool = dark ? new Color(0.40f, 0.85f, 0.70f) : new Color(0.10f, 0.60f, 0.48f);
            }

            internal Color Line { get; }
            internal Color Accent { get; }
            internal Color Warm { get; }
            internal Color Cool { get; }
        }

        private static readonly Dictionary<string, Texture2D> s_Cache = new Dictionary<string, Texture2D>(StringComparer.Ordinal);

        /// <summary>前の画面へ戻るボタンの、左向きの矢印です。</summary>
        internal static Texture2D Back => Get("back", BackArrow);

        private static Texture2D Get(string name, IconShape shape)
        {
            bool dark = EditorGUIUtility.isProSkin;
            int pixels = Mathf.Clamp(Mathf.RoundToInt(SizePoints * EditorGUIUtility.pixelsPerPoint), 8, 64);
            string key = name + (dark ? ":d:" : ":l:") + pixels;
            if (s_Cache.TryGetValue(key, out Texture2D cached) && cached != null) return cached;
            Texture2D texture = Draw(pixels, shape, new Palette(dark));
            texture.name = "OmniManagerTab_" + name;
            s_Cache[key] = texture;
            return texture;
        }

        /// <summary>形の関数を、縁を滑らかにして画像にします。</summary>
        internal static Texture2D Draw(int size, Func<float, float, Color> shade)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            var pixels = new Color[size * size];
            const int samples = 4;
            for (int py = 0; py < size; py++)
            for (int px = 0; px < size; px++)
            {
                Color sum = Color.clear;
                for (int sy = 0; sy < samples; sy++)
                for (int sx = 0; sx < samples; sx++)
                {
                    float x = (px + (sx + 0.5f) / samples) / size;
                    // 画像の行は下から上なので、形の座標（上から下）へ合わせて反転します。
                    float y = 1f - (py + (sy + 0.5f) / samples) / size;
                    Color c = shade(x, y);
                    sum += new Color(c.r * c.a, c.g * c.a, c.b * c.a, c.a);
                }
                float n = samples * samples;
                float a = sum.a / n;
                pixels[py * size + px] = a <= 0f ? Color.clear : new Color(sum.r / n / a, sum.g / n / a, sum.b / n / a, a);
            }
            texture.SetPixels(pixels);
            texture.Apply(false, false);
            return texture;
        }

        private static Texture2D Draw(int size, IconShape shape, Palette palette) =>
            Draw(size, (x, y) => shape(x, y, palette));

        // ── 形 ──────────────────────────────────────

        /// <summary>時計。先に計算しておく（ベイク）ことを表します。</summary>
        private static Color Clock(float x, float y, Palette p)
        {
            float dx = x - 0.5f, dy = y - 0.5f;
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            if (r > 0.45f) return Color.clear;
            if (r > 0.36f) return p.Line;
            // 針: 12 時の向きと 3 時の向き。
            bool hourHand = Mathf.Abs(dx) < 0.045f && dy < 0.02f && dy > -0.27f;
            bool minuteHand = Mathf.Abs(dy) < 0.045f && dx > -0.02f && dx < 0.22f;
            if (hourHand || minuteHand) return p.Line;
            Color face = p.Warm;
            face.a = 0.35f;
            return face;
        }

        /// <summary>左向きの矢印。矢じりは三角、軸は横の棒です。</summary>
        private static Color BackArrow(float x, float y, Palette p)
        {
            float dy = Mathf.Abs(y - 0.5f);
            // 矢じり: 左端 0.12 から 0.50 まで、縦の幅が広がる三角です。
            bool head = x >= 0.12f && x <= 0.50f && dy <= (x - 0.12f) * 0.95f;
            // 軸: 矢じりの右から右端まで。
            bool shaft = x > 0.45f && x <= 0.88f && dy <= 0.08f;
            return head || shaft ? p.Line : Color.clear;
        }

        /// <summary>重なった 3 枚の板。多くの物をまとめて描くことを表します。</summary>
        private static Color Layers(float x, float y, Palette p)
        {
            // 手前の板ほど下に置きます。手前から順に見て、最初に当たった板の色にします。
            for (int i = 2; i >= 0; i--)
            {
                float top = 0.08f + i * 0.20f;
                float left = 0.06f + (2 - i) * 0.10f;
                if (x >= left && x <= left + 0.62f && y >= top && y <= top + 0.38f)
                {
                    bool edge = x < left + 0.08f || x > left + 0.54f || y < top + 0.08f || y > top + 0.30f;
                    if (edge) return p.Line;
                    Color fill = i == 2 ? p.Accent : i == 1 ? p.Cool : p.Warm;
                    fill.a = 1f;
                    return fill;
                }
            }
            return Color.clear;
        }
    }
}
