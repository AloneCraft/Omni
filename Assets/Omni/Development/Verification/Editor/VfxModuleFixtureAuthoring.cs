using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Omni.Converter;
using Omni.Verification.Vfx;
using UnityEditor;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// VFX の出力を1つずつ分離して確かめる Module の fixture（<see cref="VfxModuleDefinitions.FixtureFolder"/> の <c>NN_名前.vfx</c>）を、
    /// 製品の <see cref="VfxGraphAuthoring"/> で作ります（開発環境専用）。
    /// <para>
    /// どの Module も同じ粒子の配置です: 1回の Burst で 9 個を出し、Custom HLSL で particleId から 3×3 の格子
    /// （間隔 <see cref="VfxModuleDefinitions.Spacing"/>、大きさ <see cref="VfxModuleDefinitions.ParticleSize"/>）に置きます。
    /// 色は灰色（線形 0.8 の sRGB に相当する値）で、寿命はありません。Strip は格子の代わりに 9 個を1本の横の列にします。
    /// </para>
    /// <para>
    /// Context を作れなかった出力は作らず、理由を <see cref="VfxModuleDefinitions.ManifestPath"/> に書きます（Scene の生成器はそれを読む）。
    /// 生成物はコミットし、配布物の利用者の環境ではこの工程を実行しません。
    /// </para>
    /// </summary>
    public static class VfxModuleFixtureAuthoring
    {
        /// <summary>参照メッシュの材質の色（sRGB）。粒子の色はこの線形の値にします。</summary>
        public static readonly Color ReferenceColor = new Color(0.8f, 0.8f, 0.8f, 1f);

        private const string InitCode =
            "void ModuleGrid(inout VFXAttributes attributes, in float spacing, in float particleSize, in float3 tint, in float strip)\n" +
            "{\n" +
            "    uint id = attributes.particleId;\n" +
            "    float x = strip > 0.5 ? ((float)id - 4.0) * 0.5 : (float)(id % 3u) - 1.0;\n" +
            "    float y = strip > 0.5 ? 0.0 : (float)(id / 3u) - 1.0;\n" +
            "    attributes.position = float3(x * spacing, y * spacing, 0.0);\n" +
            "    attributes.targetPosition = attributes.position + float3(0.0, spacing * 0.8, 0.0);\n" +
            "    attributes.size = particleSize;\n" +
            "    attributes.color = tint;\n" +
            "    attributes.alpha = 1.0;\n" +
            "}\n";

        private static void AuthorMenu() => Debug.Log(AuthorAll());

        /// <summary>全ての Module を既定の置き場へ作り、結果の一覧を書きます。</summary>
        public static string AuthorAll() => AuthorAllTo(VfxModuleDefinitions.FixtureFolder, writeManifest: true);

        /// <summary>指定の比較用 Graph を既存の GUID のまま再生成します。</summary>
        internal static string RebuildFixture(string module)
        {
            VfxModuleDefinition definition = VfxModuleDefinitions.Find(module) ??
                throw new ArgumentException("VFX モジュールが見つかりません。 " + module, nameof(module));
            var asset = Author(VfxModuleDefinitions.FixtureFolder, definition, requireExistingGuid: true);
            return AssetDatabase.GetAssetPath(asset);
        }

        /// <summary><paramref name="folder"/> へ作ります（テストは一時フォルダを渡し、一覧は書きません）。</summary>
        internal static string AuthorAllTo(string folder, bool writeManifest)
        {
            var lines = new List<string>();
            var manifest = new StringBuilder();
            manifest.Append("{\n  \"modules\": [\n");
            int index = 0;
            foreach (VfxModuleDefinition definition in VfxModuleDefinitions.All)
            {
                string status;
                string reason = null;
                try
                {
                    Author(folder, definition);
                    status = "ok";
                }
                catch (Exception exception)
                {
                    status = "unavailable";
                    reason = (exception.InnerException ?? exception).Message;
                    // 途中で作られた資産を残しません（Scene の生成器が「ある」と誤認しないように）。
                    AssetDatabase.DeleteAsset(folder + "/" + definition.Name + ".vfx");
                }
                lines.Add(definition.Name + "=" + status + (reason != null ? " (" + reason + ")" : string.Empty));
                manifest.Append(index++ > 0 ? ",\n" : string.Empty)
                    .Append("    {\"name\": \"").Append(definition.Name)
                    .Append("\", \"context\": \"").Append(definition.Context)
                    .Append("\", \"status\": \"").Append(status)
                    .Append("\", \"reason\": \"").Append(Escape(reason ?? string.Empty)).Append("\"}");
            }
            foreach ((string name, string reason) in VfxModuleDefinitions.Unavailable)
            {
                manifest.Append(",\n    {\"name\": \"").Append(name).Append("\", \"context\": \"\", \"status\": \"absent\", \"reason\": \"")
                    .Append(Escape(reason)).Append("\"}");
            }
            manifest.Append("\n  ]\n}\n");
            if (writeManifest)
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(VfxModuleDefinitions.ManifestPath, manifest.ToString(), new UTF8Encoding(false));
                AssetDatabase.ImportAsset(VfxModuleDefinitions.ManifestPath, ImportAssetOptions.ForceSynchronousImport);
            }
            AssetDatabase.SaveAssets();
            return "Authored VFX module fixtures: " + string.Join(", ", lines);
        }

        private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ").Replace("\r", " ");

        internal static VisualEffectAsset Author(string folder, VfxModuleDefinition definition, bool requireExistingGuid = false)
        {
            string path = folder + "/" + definition.Name + ".vfx";
            VisualEffectAsset asset = VfxGraphAuthoring.Author(path, graph => Build(graph, definition), requireExistingGuid);
            RadialVfxBackend.CountPatchedShaders(asset, out int renderShaders, out int patchedShaders);
            // Static Mesh の出力は、VFX がシェーダーを生成せず、指定した Shader の Material で描きます。
            if (renderShaders == 0 && definition.Context != "VFXStaticMeshOutput")
            {
                throw new InvalidOperationException("表示用シェーダーが生成されませんでした: " + path);
            }
            return asset;
        }

        private static void Build(VfxGraphBuilder g, VfxModuleDefinition definition)
        {
            if (definition.Context == "VFXStaticMeshOutput")
            {
                BuildStaticMesh(g);
                return;
            }

            bool strip = definition.Context.Contains("Strip");
            object spawner = g.Context("VFXBasicSpawner", new Vector2(0, 0));
            object burst = g.Block(spawner, "VFXSpawnerBurst", ("repeat", "Single"), ("spawnMode", "Constant"));
            g.SetValue(g.Slot(burst, "Count"), (float)VfxModuleDefinitions.ParticleCount);

            object initialize = g.Context("VFXBasicInitialize", new Vector2(0, 300));
            object data = g.DataOf(initialize);
            if (strip)
            {
                g.Set(data, "dataType", "ParticleStrip");
                g.Set(data, "stripCapacity", 1u);
                g.Set(data, "particlePerStripCount", 16u);
            }
            else
            {
                g.Set(data, "capacity", 16u);
            }
            g.SetSpace(initialize, "Local");
            g.Link(spawner, initialize);
            g.Set(data, "boundsMode", "Manual");
            g.SetValue(g.Slot(initialize, "bounds"), g.Box(Vector3.zero, new Vector3(8f, 8f, 8f)));
            object grid = g.CustomHlslBlock(initialize, InitCode);
            g.SetValue(g.Slot(grid, "_spacing"), VfxModuleDefinitions.Spacing);
            g.SetValue(g.Slot(grid, "_particleSize"), VfxModuleDefinitions.ParticleSize);
            Color linear = ReferenceColor.linear;
            g.SetValue(g.Slot(grid, "_tint"), new Vector3(linear.r, linear.g, linear.b));
            g.SetValue(g.Slot(grid, "_strip"), strip ? 1f : 0f);

            object output;
            switch (definition.Name)
            {
                case "01_UnlitQuad":
                    output = Planar(g, "VFXPlanarPrimitiveOutput", "Quad");
                    // Quad の輪郭を見比べます。既定の DefaultDot が粒子の輪郭に混ざらないようにします。
                    g.Set(output, "useBaseColorMap", "None");
                    break;
                case "02_UnlitTriangle":
                    output = Planar(g, "VFXPlanarPrimitiveOutput", "Triangle");
                    g.Set(output, "useBaseColorMap", "None");
                    break;
                case "03_UnlitOctagon":
                    output = Planar(g, "VFXPlanarPrimitiveOutput", "Octagon");
                    g.Set(output, "useBaseColorMap", "None");
                    g.SetValue(g.Slot(output, "cropFactor"), VfxModuleDefinitions.OctagonCropFactor);
                    break;
                case "04_UnlitMesh":
                    output = g.Context("VFXMeshOutput", new Vector2(0, 800));
                    Opaque(g, output);
                    g.Set(output, "useBaseColorMap", "None");
                    g.SetValue(g.Slot(output, "mesh"), PrimitiveMesh(PrimitiveType.Sphere));
                    break;
                case "05_UnlitCube":
                    output = g.Context("VFXBasicCubeOutput", new Vector2(0, 800));
                    Opaque(g, output);
                    // 既定の粒子テクスチャは立方体の各面に丸い模様を描きます。無地の CPU 見本と材質を揃えます。
                    g.Set(output, "useBaseColorMap", "None");
                    break;
                case "06_UnlitQuadStrip":
                    // Strip は Orient の FaceCameraPlane を使えない（VFX Graph がコード生成で例外を出す）。既定の向きのまま。
                    output = g.Context("VFXQuadStripOutput", new Vector2(0, 800));
                    Opaque(g, output);
                    break;
                case "07_UnlitLine":
                    output = g.Context("VFXLineOutput", new Vector2(0, 800));
                    // targetPosition の属性（Custom HLSL が書く）へ線を繋ぎます。
                    g.Set(output, "useTargetOffset", false);
                    break;
                case "08_UnlitLineStrip":
                    output = g.Context("VFXLineStripOutput", new Vector2(0, 800));
                    break;
                case "09_UnlitPoint":
                    output = g.Context("VFXPointOutput", new Vector2(0, 800));
                    break;
                case "10_SoftParticle":
                    output = g.Context("VFXPlanarPrimitiveOutput", new Vector2(0, 800));
                    g.Set(output, "primitiveType", "Quad");
                    g.Set(output, "blendMode", "Alpha");
                    g.Set(output, "useSoftParticle", true);
                    g.Set(output, "castShadows", false);
                    g.SetValue(g.Slot(output, "softParticleFadeDistance"), VfxModuleDefinitions.SoftParticleFadeDistance);
                    g.Block(output, "Orient", ("mode", "FaceCameraPlane"));
                    break;
                case "11_ShaderGraphQuad":
                    output = g.ComposedQuadOutput(new Vector2(0, 800));
                    Opaque(g, output);
                    g.OverrideSurfaceType(output, opaque: true);
                    g.Block(output, "Orient", ("mode", "FaceCameraPlane"));
                    break;
                case "12_ShaderGraphStrip":
                    output = g.ComposedQuadStripOutput(new Vector2(0, 800));
                    Opaque(g, output);
                    g.OverrideSurfaceType(output, opaque: true);
                    break;
                case "14_URPLitQuad":
                    output = Planar(g, "VFXURPLitPlanarPrimitiveOutput", "Quad");
                    break;
                case "15_URPLitMesh":
                    output = g.Context("VFXURPLitMeshOutput", new Vector2(0, 800));
                    Opaque(g, output);
                    g.SetValue(g.Slot(output, "mesh"), PrimitiveMesh(PrimitiveType.Sphere));
                    break;
                case "16_URPLitQuadStrip":
                    output = g.Context("VFXURPLitQuadStripOutput", new Vector2(0, 800));
                    Opaque(g, output);
                    break;
                case "17_URPDecal":
                    output = g.Context("VFXDecalURPOutput", new Vector2(0, 800));
                    g.SetValue(g.Slot(output, "smoothness"), VfxModuleDefinitions.DecalSmoothness);
                    var decalDot = AssetDatabase.LoadAssetAtPath<Texture2D>(VfxModuleDefinitions.DefaultDotTexturePath);
                    if (decalDot == null) throw new IOException("Decal 粒子のテクスチャが見つかりません。");
                    g.SetValue(g.Slot(output, "baseColorMap"), decalDot);
                    break;
                default:
                    throw new InvalidOperationException("Module の組み立てが定義されていません: " + definition.Name);
            }
            g.Link(initialize, output);
        }

        private static object Planar(VfxGraphBuilder g, string context, string primitive)
        {
            object output = g.Context(context, new Vector2(0, 800));
            g.Set(output, "primitiveType", primitive);
            Opaque(g, output);
            g.Block(output, "Orient", ("mode", "FaceCameraPlane"));
            return output;
        }

        private static void Opaque(VfxGraphBuilder g, object output)
        {
            g.Set(output, "blendMode", "Opaque");
            // 参照メッシュも影を落とさないので、VFX も落とさない（互いの影で比較が崩れないように）。
            g.Set(output, "castShadows", false);
        }

        // 粒子ではなく、VFX の Transform に1つのメッシュ（球、直径 1）を、URP Unlit の材質で描きます。
        private static void BuildStaticMesh(VfxGraphBuilder g)
        {
            object output = g.Context("VFXStaticMeshOutput", new Vector2(0, 0));
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlit == null) throw new InvalidOperationException("URP Unlit が見つかりません。");
            g.Set(output, "shader", unlit);
            g.SetValue(g.Slot(output, "mesh"), PrimitiveMesh(PrimitiveType.Sphere));
            // Shader の property は入力 slot になります。参照メッシュの材質と同じ色にそろえます（既定は白）。
            // slot の色は線形の値のまま材質へ渡ります（材質の色の sRGB 変換を通らない）ので、線形の値を入れます。
            g.SetValue(g.Slot(output, "_BaseColor"), ReferenceColor.linear);
        }

        /// <summary>Unity の組み込みのプリミティブのメッシュ（資産は組み込みの資源を参照します）。</summary>
        internal static Mesh PrimitiveMesh(PrimitiveType type)
        {
            GameObject temporary = GameObject.CreatePrimitive(type);
            try
            {
                return temporary.GetComponent<MeshFilter>().sharedMesh;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(temporary);
            }
        }
    }
}
