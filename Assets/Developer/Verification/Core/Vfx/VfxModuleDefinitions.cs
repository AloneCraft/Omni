using System;
using System.Collections.Generic;

namespace Omni.Verification.Vfx
{
    /// <summary>VFX の出力の種類（参照メッシュの材質と、照明の比較をするかを決めます）。</summary>
    public enum VfxModuleOutputKind
    {
        Unlit,
        Lit,
        ShaderGraph,
        Decal,
        StaticMesh,
    }

    /// <summary>遠い群で VFX と重ねる参照メッシュの形（None は参照を置かず、近い群の Radial と標準の比較だけをします）。</summary>
    public enum VfxModuleReferenceShape
    {
        None,
        Quad,
        Sphere,
        Cube,
    }

    /// <summary>
    /// VFX の出力を1つずつ分離して確かめる Module Scene（<c>Fixtures/Vfx/Modules/NN_名前.unity</c>）の定義です。
    /// fixture の <c>.vfx</c>（<c>Generated/VFX/Modules/NN_名前.vfx</c>）は開発環境の生成器が作ってコミットし、
    /// Scene の生成器と採点はこの表と、その資産だけを読みます。
    /// </summary>
    public sealed class VfxModuleDefinition
    {
        public VfxModuleDefinition(string name, string context, VfxModuleOutputKind kind, VfxModuleReferenceShape reference, string note,
            string knownIssue = null, float nearErrorP95 = 0.05f)
        {
            Name = name;
            Context = context;
            Kind = kind;
            Reference = reference;
            Note = note;
            KnownIssue = knownIssue;
            NearErrorP95 = nearErrorP95;
        }

        /// <summary>
        /// 近い群（標準 ↔ Radial）で許す、色の誤差の P95。粒子の頂点だけを写像する出力は、四角形の内側の深度が写像後の曲面に厳密には沿わないので、
        /// 深度で縁を薄める出力（Soft Particle）は、受け面との交線の縁で少し大きくなります。
        /// </summary>
        public float NearErrorP95 { get; }

        /// <summary>
        /// Radial と関係なく、この出力が今の版で描けない既知の問題（無ければ null）。採点は不合格のまま報告し、テストは理由付きで無視します。
        /// </summary>
        public string KnownIssue { get; }

        /// <summary>"NN_名前"（Scene と資産のファイル名）。</summary>
        public string Name { get; }

        /// <summary>VFX Graph の出力の Context の型名。</summary>
        public string Context { get; }

        public VfxModuleOutputKind Kind { get; }

        public VfxModuleReferenceShape Reference { get; }

        /// <summary>Scene の説明に足す、この出力で特に見るもの。</summary>
        public string Note { get; }

        public bool HasReference => Reference != VfxModuleReferenceShape.None;

        public bool UsesLighting => Kind == VfxModuleOutputKind.Lit || Kind == VfxModuleOutputKind.Decal;
    }

    public static class VfxModuleDefinitions
    {
        public static readonly string FixtureFolder = OmniProductPaths.Combine("Verification/Generated/VFX/Modules");
        public const string SceneFolderRelative = "Verification/Fixtures/Vfx/Modules";
        public static readonly string SceneFolder = OmniProductPaths.Combine(SceneFolderRelative);
        /// <summary>生成器が書く、各 Module の作成の結果（作れなかった出力と理由を含む）。</summary>
        public static readonly string ManifestPath = FixtureFolder + "/modules.json";

        /// <summary>粒子の格子（3×3）の間隔と大きさ（Graph の局所の単位）。</summary>
        public const float Spacing = 1.2f;
        public const float ParticleSize = 1f;
        public const float OctagonCropFactor = 0.293f;
        public const int ParticleCount = 9;
        public const float SoftParticleFadeDistance = 0.5f;
        public const float DecalSmoothness = 0.5f;
        public const string DefaultDotTexturePath = "Packages/com.unity.visualeffectgraph/Textures/DefaultDot.tga";

        public static readonly IReadOnlyList<VfxModuleDefinition> All = new[]
        {
            new VfxModuleDefinition("01_UnlitQuad", "VFXPlanarPrimitiveOutput", VfxModuleOutputKind.Unlit, VfxModuleReferenceShape.Quad,
                "カメラ正対の四角形。遠い群は同じ姿勢の Quad メッシュと重なる。"),
            new VfxModuleDefinition("02_UnlitTriangle", "VFXPlanarPrimitiveOutput", VfxModuleOutputKind.Unlit, VfxModuleReferenceShape.None,
                "三角形の板。"),
            new VfxModuleDefinition("03_UnlitOctagon", "VFXPlanarPrimitiveOutput", VfxModuleOutputKind.Unlit, VfxModuleReferenceShape.None,
                "八角形の板。"),
            new VfxModuleDefinition("04_UnlitMesh", "VFXMeshOutput", VfxModuleOutputKind.Unlit, VfxModuleReferenceShape.Sphere,
                "粒子ごとの球のメッシュ。遠い群は球のメッシュと重なる。"),
            new VfxModuleDefinition("05_UnlitCube", "VFXBasicCubeOutput", VfxModuleOutputKind.Unlit, VfxModuleReferenceShape.Cube,
                "立方体の出力。world 位置を clip へ移す経路で、以前は写像が二重にかかっていた。",
                knownIssue: "Unity 6.6 の元の Module Scene では標準・Radial の粒子出力を確認できない。3Cameras の Vfx_05_UnlitCube では両方を確認済み。"),
            new VfxModuleDefinition("06_UnlitQuadStrip", "VFXQuadStripOutput", VfxModuleOutputKind.Unlit, VfxModuleReferenceShape.None,
                "粒子を結ぶ帯（Strip）。"),
            new VfxModuleDefinition("07_UnlitLine", "VFXLineOutput", VfxModuleOutputKind.Unlit, VfxModuleReferenceShape.None,
                "粒子ごとの線分（1 画素の線）。"),
            new VfxModuleDefinition("08_UnlitLineStrip", "VFXLineStripOutput", VfxModuleOutputKind.Unlit, VfxModuleReferenceShape.None,
                "粒子を結ぶ線（1 画素の線）。"),
            new VfxModuleDefinition("09_UnlitPoint", "VFXPointOutput", VfxModuleOutputKind.Unlit, VfxModuleReferenceShape.None,
                "点（1 画素）。"),
            new VfxModuleDefinition("10_SoftParticle", "VFXPlanarPrimitiveOutput", VfxModuleOutputKind.Unlit, VfxModuleReferenceShape.None,
                "半透明の soft particle。後ろの受け面の深度と比べて縁を薄める（深度の空間がそろっているか）。",
                nearErrorP95: 0.10f),
            new VfxModuleDefinition("11_ShaderGraphQuad", "VFXComposedParticleOutput", VfxModuleOutputKind.ShaderGraph, VfxModuleReferenceShape.None,
                "VFX Graph の既定の Shader Graph で描く四角形。"),
            new VfxModuleDefinition("12_ShaderGraphStrip", "VFXComposedParticleStripOutput", VfxModuleOutputKind.ShaderGraph, VfxModuleReferenceShape.None,
                "既定の Shader Graph で描く帯。"),
            new VfxModuleDefinition("13_StaticMesh", "VFXStaticMeshOutput", VfxModuleOutputKind.StaticMesh, VfxModuleReferenceShape.Sphere,
                "粒子ではなく1つのメッシュを描く出力（VFX が生成しない Material の経路）。遠い群は球のメッシュと重なる。"),
            new VfxModuleDefinition("14_URPLitQuad", "VFXURPLitPlanarPrimitiveOutput", VfxModuleOutputKind.Lit, VfxModuleReferenceShape.Quad,
                "URP Lit の四角形。照明・影・追加ライトが物理位置で計算され、URP Lit の Quad と同じ明るさになる。"),
            new VfxModuleDefinition("15_URPLitMesh", "VFXURPLitMeshOutput", VfxModuleOutputKind.Lit, VfxModuleReferenceShape.Sphere,
                "URP Lit の球のメッシュ。照明・影・追加ライトが物理位置で計算され、URP Lit の球と同じ明るさになる。"),
            new VfxModuleDefinition("16_URPLitQuadStrip", "VFXURPLitQuadStripOutput", VfxModuleOutputKind.Lit, VfxModuleReferenceShape.None,
                "URP Lit の帯。"),
            new VfxModuleDefinition("17_URPDecal", "VFXDecalURPOutput", VfxModuleOutputKind.Decal, VfxModuleReferenceShape.None,
                "URP の Decal。投影の行列の約束のため写像せず、後ろの受け面へ投影する。"),
        };

        /// <summary>この版に出力の Context の型が無いため作らない出力（一覧と README に残す）。</summary>
        public static readonly IReadOnlyList<(string Name, string Reason)> Unavailable = new[]
        {
            ("Six-way", "VFX Graph 17.6 / URP 17.6 に Six-way の出力の Context が無い。"),
            ("Sphere", "Sphere の出力はテンプレート（ParticleSpheres）だけで、Context の型が無い。"),
        };

        public static VfxModuleDefinition Find(string name)
        {
            foreach (VfxModuleDefinition definition in All)
            {
                if (string.Equals(definition.Name, name, StringComparison.Ordinal)) return definition;
            }
            return null;
        }

        public static string FixturePath(VfxModuleDefinition definition) => FixtureFolder + "/" + definition.Name + ".vfx";

        public static string ScenePath(VfxModuleDefinition definition) => SceneFolder + "/" + definition.Name + ".unity";
    }
}
