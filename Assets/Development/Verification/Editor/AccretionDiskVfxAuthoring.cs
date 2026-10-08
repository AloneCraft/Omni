using System;
using System.Globalization;
using System.IO;
using Omni.Celestial;
using Omni.Converter;
using UnityEditor;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 粒子の降着円盤の VFX（<see cref="VfxPath"/>）と、粒子の見た目の筋のテクスチャ（<see cref="StreakPath"/>）をコードから作ります（開発環境専用）。
    /// <para>
    /// 粒子はケプラー回転しながら内側へ渦を巻いて落ち、出力の段の Custom HLSL で、光線の表（<see cref="SchwarzschildLensTable"/>）を引いて
    /// 一次像と二次像の見かけの位置へ移ります。見た目は軌道に沿って伸びた細い筋です（雲の塊のテクスチャでは円盤が雲のように見えた）。
    /// 駆動は <c>Omni.Verification.Vfx.AccretionDiskParticles</c>、確認は <c>Functions/Vfx/FarLogicalAccretionDisk.unity</c> です。
    /// </para>
    /// <para>
    /// 組み立ては製品の <see cref="VfxGraphAuthoring"/> と <see cref="VfxGraphBuilder"/> を使います。生成物はコミットし、配布物の
    /// 利用者の環境ではこの工程を実行しません。Radial のパッチは取り込みのたびに <see cref="RadialVfxImportHook"/> が当てます。
    /// </para>
    /// </summary>
    public static class AccretionDiskVfxAuthoring
    {
        public static readonly string Folder = RenderingRegressionSceneBuilder.Generated + "/VFX";
        public const string VfxName = FarLogicalVfxVerificationSceneBuilder.AccretionDiskVfxName;
        public const string StreakName = "VFX_AccretionStreak";
        public static readonly string VfxPath = Folder + "/" + VfxName + ".vfx";
        public static readonly string StreakPath = Folder + "/" + StreakName + ".png";

        private const int StreakWidth = 32;
        private const int StreakLength = 128;
        private const uint Capacity = 40000;

        [MenuItem("Window/Omni Development/Verification/Author Accretion Disk VFX")]
        private static void AuthorMenu() => Debug.Log(Author());

        /// <summary>既定の置き場（<see cref="Folder"/>）へ作ります。</summary>
        public static string Author()
        {
            VisualEffectAsset asset = AuthorTo(Folder);
            // 取り込みのパッチが当たっていなければ取り込み直します（当たらなければ例外）。
            if (!RadialVfxBackend.GenerateForAssetPaths(new[] { VfxPath }, out string error))
            {
                throw new InvalidOperationException("Radial VFX のパッチを当てられませんでした: " + error);
            }
            AssetDatabase.SaveAssets();
            return "Authored accretion disk VFX: " + AssetDatabase.GetAssetPath(asset);
        }

        /// <summary>
        /// <paramref name="folder"/> へ VFX と筋のテクスチャを作り、取り込んだ VFX を返します（テストは一時フォルダを渡します）。
        /// </summary>
        public static VisualEffectAsset AuthorTo(string folder)
        {
            Texture2D streak = WriteStreak(folder + "/" + StreakName + ".png");
            VisualEffectAsset asset = VfxGraphAuthoring.Author(folder + "/" + VfxName + ".vfx", graph => BuildGraph(graph, streak));
            VfxGraphAuthoring.RequireExposedProperties(asset,
                ("Observer", typeof(Vector3)),
                ("LensTable", typeof(Texture2D)),
                ("Opacity", typeof(float)),
                ("Lens", typeof(float)),
                ("InnerRadius", typeof(float)),
                ("OuterRadius", typeof(float)),
                ("InnerPeriod", typeof(float)),
                ("Temperature", typeof(float)),
                ("Brightness", typeof(float)));
            return asset;
        }

        // ── 筋: 幅方向はガウス分布の細い線、長さ方向は尾（v = 0）から頭（v = 1）へ明るくなり、両端は丸く消えます ──
        private static Texture2D WriteStreak(string path)
        {
            var pixels = new Color32[StreakWidth * StreakLength];
            for (int y = 0; y < StreakLength; y++)
            {
                float v = (y + 0.5f) / StreakLength;
                float along = Smooth(Mathf.Clamp01(v / 0.3f)) * (1f - Smooth(Mathf.Clamp01((v - 0.88f) / 0.12f))) * (0.35f + 0.65f * v);
                for (int x = 0; x < StreakWidth; x++)
                {
                    float u = (x + 0.5f) / StreakWidth * 2f - 1f;
                    float across = Mathf.Exp(-u * u / 0.12f);
                    byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(across * along) * 255f);
                    pixels[y * StreakWidth + x] = new Color32(255, 255, 255, a);
                }
            }
            var texture = new Texture2D(StreakWidth, StreakLength, TextureFormat.RGBA32, false, true);
            texture.SetPixels32(pixels);
            texture.Apply();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = false;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static float Smooth(float t) => t * t * (3f - 2f * t);

        // ── VFX Graph ──
        // 初期化: 半径 r0（内側ほど多い）、角度 φ0、高さ y0（外側ほど厚い）を velocity に、内側へ落ちきる時間 T を mass に入れます
        // （Update の速度の積分は切るので、velocity は軌道の初期値の入れ物です）。寿命は内縁に届くまでの時間です。
        private const string InitCode =
"void AccretionDiskInit(inout VFXAttributes attributes, in float innerRadius, in float outerRadius, in float inflowTime, in float particleSize)\n" +
"{\n" +
"    float a = VFXRAND;\n" +
"    float b = VFXRAND;\n" +
"    float c = VFXRAND;\n" +
"    float d = VFXRAND;\n" +
"    float r0 = lerp(innerRadius * 1.05, outerRadius, pow(a, 0.75));\n" +
"    float thickness = 0.06 * r0 + 0.05;\n" +
"    float y0 = (b + c - 1.0) * thickness;\n" +
"    float T = inflowTime * pow(r0 / outerRadius, 1.5) * (0.7 + 0.6 * d);\n" +
"    attributes.velocity = float3(r0, VFXRAND * 6.2831853, y0);\n" +
"    attributes.mass = T;\n" +
"    attributes.lifetime = T * (1.0 - pow(saturate(innerRadius / r0), 2.5));\n" +
"    attributes.size = particleSize * (0.45 + 0.55 * r0 / outerRadius) * (0.7 + 0.6 * VFXRAND);\n" +
"    attributes.angleZ = 0.0;\n" +
"}\n";

        // 出力: 経過時間から軌道上の位置（r = r0 (1 − t/T)^0.4、角度はケプラーの角速度の積分の閉じた式）、温度とドップラー効果の色、
        // 光線の表を引いた見かけの位置（image 0 = 一次像、1 = 二次像）。Radial の写像はこの後で Omni がかけます。
        // 筋: 今の位置と、内縁の周期の 8% 前の位置を両方レンズで移し、その差の向きを粒子の Y 軸、長さ（scaleY）で粒子を伸ばします。
        // 面はカメラへ向けますが、向きの軸は observer（粒子の空間でのカメラの位置）から求めます（Orient のブロックは使いません）。
        // HLSL の予約語（pass、point、half、sample など）を変数名に使わないこと。出力のシェーダーがエラーを出さずに描かれなくなります。
        // {0} = 表の最小半径、{1} = 最大半径、{2} = 行数 − 1、{3} = 行数。
        private const string LensCodeTemplate =
"void AccretionDiskLens(inout VFXAttributes attributes, in float3 observer, in VFXSampler2D lensTable, in float image, in float innerRadius, in float innerPeriod, in float temperature, in float brightness, in float opacity, in float lens)\n" +
"{{\n" +
"    float r0 = attributes.velocity.x;\n" +
"    float T = max(attributes.mass, 1e-3);\n" +
"    float D = max(length(observer), 1.0);\n" +
"    float3 no = observer / D;\n" +
"    float omega0 = 6.2831853 / max(innerPeriod, 1e-3) * pow(r0 / innerRadius, -1.5);\n" +
"    float trail = innerPeriod * 0.08;\n" +
"    float3 points[2];\n" +
"    float3 s0 = 0;\n" +
"    float r = r0;\n" +
"    float k0 = 0;\n" +
"    [unroll] for (int phase = 0; phase < 2; phase++)\n" +
"    {{\n" +
"        float age = max(attributes.age - phase * trail, 0.0);\n" +
"        float k = saturate(age / T);\n" +
"        float shrink = pow(1.0 - k * 0.999, 0.4);\n" +
"        float rp = r0 * shrink;\n" +
"        float phi = attributes.velocity.y + omega0 * T / 0.4 * (1.0 - shrink);\n" +
"        float3 s = float3(rp * cos(phi), attributes.velocity.z * shrink, rp * sin(phi));\n" +
"        if (phase == 0) {{ s0 = s; r = rp; k0 = k; }}\n" +
"        float rs = max(length(s), 1.05);\n" +
"        float3 ns = s / rs;\n" +
"        float cpsi = clamp(dot(ns, no), -1.0, 1.0);\n" +
"        float psi = acos(cpsi);\n" +
"        float target = image < 0.5 ? psi : 6.2831853 - psi;\n" +
"        float row = saturate((rs - {0}) / ({1} - {0}));\n" +
"        float v = (row * {2} + 0.5) / {3};\n" +
"        float lo = 0.0;\n" +
"        float hi = 0.999;\n" +
"        float bImpact = 0.0;\n" +
"        [loop] for (int i = 0; i < 16; i++)\n" +
"        {{\n" +
"            float mid = (lo + hi) * 0.5;\n" +
"            float2 e = SampleTexture(lensTable, float2(mid, v), 0.0).rg;\n" +
"            float f = e.x - asin(saturate(e.y / D)) - target;\n" +
"            if (f < 0.0) lo = mid; else hi = mid;\n" +
"            bImpact = e.y;\n" +
"        }}\n" +
"        float3 side = ns - cpsi * no;\n" +
"        float sideLength = length(side);\n" +
"        side = sideLength > 1e-4 ? side / sideLength : normalize(cross(no, float3(0.0, 1.0, 0.31)));\n" +
"        if (image > 0.5) side = -side;\n" +
"        float theta = asin(saturate(bImpact / D));\n" +
"        float3 dir = -no * cos(theta) + side * sin(theta);\n" +
"        float3 lensed = observer + dir * length(s - observer);\n" +
"        // lens = 0 でレンズを使わない（比較・切り分け用）。計算が数値として壊れた粒子は元の位置に置きます。\n" +
"        points[phase] = (lens > 0.5 && all(isfinite(lensed))) ? lensed : s;\n" +
"    }}\n" +
"    float3 motion = points[0] - points[1];\n" +
"    float travel = length(motion);\n" +
"    attributes.scaleX = 0.3;\n" +
"    attributes.scaleY = 1.0 + travel / max(attributes.size, 1e-4);\n" +
"    attributes.position = points[0] - motion * 0.5;\n" +
"    float3 up = travel > 1e-5 ? motion / travel : float3(0.0, 1.0, 0.0);\n" +
"    float3 away = attributes.position - observer;\n" +
"    float3 across = cross(up, away);\n" +
"    float acrossLength = length(across);\n" +
"    across = acrossLength > 1e-6 ? across / acrossLength : float3(1.0, 0.0, 0.0);\n" +
"    attributes.axisX = across;\n" +
"    attributes.axisY = up;\n" +
"    attributes.axisZ = cross(across, up);\n" +
"    float beta = min(sqrt(0.5 / max(r - 1.0, 0.05)), 0.95);\n" +
"    float gamma = rsqrt(1.0 - beta * beta);\n" +
"    float3 tangent = normalize(float3(-s0.z, 0.0, s0.x));\n" +
"    float delta = 1.0 / (gamma * (1.0 - beta * dot(tangent, normalize(observer - s0))));\n" +
"    float g = delta * sqrt(saturate(1.0 - 1.0 / r));\n" +
"    float profile = pow(max(r / innerRadius, 1.0), -0.75) * pow(saturate(1.0 - sqrt(innerRadius / max(r, innerRadius))), 0.25) / 0.488;\n" +
"    float kelvin = clamp(temperature * profile * g, 1000.0, 40000.0) / 100.0;\n" +
"    float red = kelvin <= 66.0 ? 1.0 : saturate(1.29293618 * pow(kelvin - 60.0, -0.1332047592));\n" +
"    float green = kelvin <= 66.0 ? saturate(0.39008157876 * log(kelvin) - 0.63184144378) : saturate(1.12989086 * pow(kelvin - 60.0, -0.0755148492));\n" +
"    float blue = kelvin >= 66.0 ? 1.0 : (kelvin <= 19.0 ? 0.0 : saturate(0.54320678911 * log(kelvin - 10.0) - 1.19625408914));\n" +
"    float3 chroma = float3(red, green, blue);\n" +
"    chroma /= max(max(chroma.r, chroma.g), max(chroma.b, 1e-3));\n" +
"    float lifeFade = smoothstep(0.0, 0.08, k0) * smoothstep(1.0, 0.85, k0);\n" +
"    // 粒子は数万個が加算で重なるので、1個あたりの明るさは小さくします。筋は長さが scaleY 倍になる分だけ下げます。\n" +
"    attributes.color = chroma * pow(saturate(profile), 3.0) * pow(g, 4.0) * brightness * (0.33 / attributes.scaleY) * (image > 0.5 ? 0.6 : 1.0);\n" +
"    attributes.alpha = opacity * lifeFade;\n" +
"}}\n";

        /// <summary>出力の Custom HLSL（光線の表の寸法を <see cref="SchwarzschildLensTable"/> の定数から埋めたもの）。</summary>
        internal static string LensCode => string.Format(CultureInfo.InvariantCulture, LensCodeTemplate,
            Literal(SchwarzschildLensTable.RMin), Literal(SchwarzschildLensTable.RMax),
            Literal(SchwarzschildLensTable.Rows - 1), Literal(SchwarzschildLensTable.Rows));

        private static string Literal(float value) => value.ToString("0.0###", CultureInfo.InvariantCulture);

        private static void BuildGraph(VfxGraphBuilder g, Texture2D streak)
        {
            object rate = g.Parameter(typeof(float), "Rate", 1500f, new Vector2(-900, 0));
            object inner = g.Parameter(typeof(float), "InnerRadius", 3f, new Vector2(-900, 100));
            object outer = g.Parameter(typeof(float), "OuterRadius", 8.5f, new Vector2(-900, 200));
            object inflow = g.Parameter(typeof(float), "InflowTime", 40f, new Vector2(-900, 300));
            object size = g.Parameter(typeof(float), "ParticleSize", 0.6f, new Vector2(-900, 400));
            object observer = g.Parameter(typeof(Vector3), "Observer", new Vector3(0, 0, -40), new Vector2(-900, 500));
            object lensTable = g.Parameter(typeof(Texture2D), "LensTable", null, new Vector2(-900, 600));
            object period = g.Parameter(typeof(float), "InnerPeriod", 5f, new Vector2(-900, 700));
            object temperature = g.Parameter(typeof(float), "Temperature", 9000f, new Vector2(-900, 800));
            object brightness = g.Parameter(typeof(float), "Brightness", 1f, new Vector2(-900, 900));
            object opacity = g.Parameter(typeof(float), "Opacity", 1f, new Vector2(-900, 1000));
            object lensSwitch = g.Parameter(typeof(float), "Lens", 1f, new Vector2(-900, 1100));

            object spawner = g.Context("VFXBasicSpawner", new Vector2(0, 0));
            object constant = g.Block(spawner, "VFXSpawnerConstantRate");
            g.Connect(rate, g.Slot(constant, "Rate"));

            object initialize = g.Context("VFXBasicInitialize", new Vector2(0, 300));
            g.Set(g.DataOf(initialize), "capacity", Capacity);
            g.SetSpace(initialize, "Local");
            g.Link(spawner, initialize);
            // 境界箱は円盤とレンズで移した像を含む ±20 Rs（自動の記録ではなく固定。視錐台の外で消えないように）。
            g.Set(g.DataOf(initialize), "boundsMode", "Manual");
            g.SetValue(g.Slot(initialize, "bounds"), g.Box(Vector3.zero, new Vector3(40, 40, 40)));
            object init = g.CustomHlslBlock(initialize, InitCode);
            g.Connect(inner, g.Slot(init, "_innerRadius"));
            g.Connect(outer, g.Slot(init, "_outerRadius"));
            g.Connect(inflow, g.Slot(init, "_inflowTime"));
            g.Connect(size, g.Slot(init, "_particleSize"));

            object update = g.Context("VFXBasicUpdate", new Vector2(0, 700));
            g.Set(update, "integration", "None");
            g.Link(initialize, update);

            string lensCode = LensCode;
            for (int image = 0; image < 2; image++)
            {
                object output = g.Context("VFXPlanarPrimitiveOutput", new Vector2(-400 + 800 * image, 1100));
                g.Set(output, "primitiveType", "Quad");
                g.Set(output, "blendMode", "Additive");
                // 透明の描画順: ほかの半透明物の後に描きます。深度は通常どおり比べます（手前の不透明な物体に隠れる）。
                g.Set(output, "sortingPriority", 20);
                g.Set(output, "zTestMode", "Default");
                g.Link(update, output);
                g.SetValue(g.Slot(output, "mainTexture"), streak);
                object lensBlock = g.CustomHlslBlock(output, lensCode);
                g.Connect(observer, g.Slot(lensBlock, "_observer"));
                g.Connect(lensTable, g.Slot(lensBlock, "_lensTable"));
                g.SetValue(g.Slot(lensBlock, "_image"), (float)image);
                g.Connect(inner, g.Slot(lensBlock, "_innerRadius"));
                g.Connect(period, g.Slot(lensBlock, "_innerPeriod"));
                g.Connect(temperature, g.Slot(lensBlock, "_temperature"));
                g.Connect(brightness, g.Slot(lensBlock, "_brightness"));
                g.Connect(opacity, g.Slot(lensBlock, "_opacity"));
                g.Connect(lensSwitch, g.Slot(lensBlock, "_lens"));
            }
        }
    }
}
