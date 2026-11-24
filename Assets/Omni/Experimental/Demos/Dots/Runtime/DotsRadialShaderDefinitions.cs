using System;
using System.Collections.Generic;

namespace Omni.Development.DotsRadial
{
    /// <summary>サンプル内での展示用途です。Shader自体の対応範囲を表す合格判定ではありません。</summary>
    public enum DotsRadialShaderFamily : byte
    {
        Surface,
        Vegetation,
        Particle,
        SpatialMapping,
        Terrain,
    }

    /// <summary>Play Modeで実測した互換性に基づくサンプル内の描画経路です。</summary>
    public enum DotsRadialRenderRoute : byte
    {
        EntitiesGraphics,
        Explicit3D,
    }

    /// <summary>
    /// 標準URPのMaterial Shader 17件の固定順序です。サンプルは標準のShaderで保存し、
    /// サンプル専用の変換操作で同じMaterialを対数（Radial）版のShaderへ切り替えます。
    /// </summary>
    public readonly struct DotsRadialShaderDefinition
    {
        /// <summary>定義を構築します。</summary>
        public DotsRadialShaderDefinition(
            string id,
            string displayName,
            string shaderName,
            string sourceAssetPath,
            DotsRadialShaderFamily family,
            DotsRadialRenderRoute route)
        {
            Id = id;
            DisplayName = displayName;
            ShaderName = shaderName;
            SourceAssetPath = sourceAssetPath;
            Family = family;
            Route = route;
        }

        /// <summary>順序を含む安定IDです。</summary>
        public string Id { get; }
        /// <summary>展示名です。</summary>
        public string DisplayName { get; }
        /// <summary>変換後のRadial版のShader名です（<c>Omni/Radial/&lt;package相対パス&gt;</c>）。</summary>
        public string ShaderName { get; }
        /// <summary>変換元の標準URPのShaderのasset pathです。</summary>
        public string SourceAssetPath { get; }
        /// <summary>展示用途です。</summary>
        public DotsRadialShaderFamily Family { get; }
        /// <summary>このサンプルが使用する描画経路です。</summary>
        public DotsRadialRenderRoute Route { get; }
    }

    /// <summary>標準URPの手書きShader 13件とTerrainLitの閉包4件を、パスの順に並べたカタログです。</summary>
    public static class DotsRadialShaderDefinitions
    {
        private const string ShaderRoot =
            "Packages/com.unity.render-pipelines.universal/Shaders/";
        private const string ShaderPrefix =
            "Omni/Radial/com.unity.render-pipelines.universal/Shaders/";

        private static readonly DotsRadialShaderDefinition[] s_All =
        {
            Create("01", "BakedLit", "BakedLit", DotsRadialShaderFamily.Surface, DotsRadialRenderRoute.EntitiesGraphics),
            Create("02", "ComplexLit", "ComplexLit", DotsRadialShaderFamily.Surface, DotsRadialRenderRoute.EntitiesGraphics),
            Create("03", "Lit", "Lit", DotsRadialShaderFamily.Surface, DotsRadialRenderRoute.Explicit3D),
            Create("04", "SpeedTree7", "Nature/SpeedTree7", DotsRadialShaderFamily.Vegetation, DotsRadialRenderRoute.Explicit3D),
            Create("05", "SpeedTree7Billboard", "Nature/SpeedTree7Billboard", DotsRadialShaderFamily.Vegetation, DotsRadialRenderRoute.Explicit3D),
            Create("06", "SpeedTree8", "Nature/SpeedTree8", DotsRadialShaderFamily.Vegetation, DotsRadialRenderRoute.Explicit3D),
            Create("07", "ParticlesLit", "Particles/ParticlesLit", DotsRadialShaderFamily.Particle, DotsRadialRenderRoute.EntitiesGraphics),
            Create("08", "ParticlesSimpleLit", "Particles/ParticlesSimpleLit", DotsRadialShaderFamily.Particle, DotsRadialRenderRoute.EntitiesGraphics),
            Create("09", "ParticlesUnlit", "Particles/ParticlesUnlit", DotsRadialShaderFamily.Particle, DotsRadialRenderRoute.EntitiesGraphics),
            Create("10", "SimpleLit", "SimpleLit", DotsRadialShaderFamily.Surface, DotsRadialRenderRoute.EntitiesGraphics),
            Create("11", "SpatialMappingOcclusion", "SpatialMappingOcclusion", DotsRadialShaderFamily.SpatialMapping, DotsRadialRenderRoute.Explicit3D),
            Create("12", "SpatialMappingWireframe", "SpatialMappingWireframe", DotsRadialShaderFamily.SpatialMapping, DotsRadialRenderRoute.Explicit3D),
            Create("13", "TerrainLit", "Terrain/TerrainLit", DotsRadialShaderFamily.Terrain, DotsRadialRenderRoute.Explicit3D),
            Create("14", "TerrainLitAdd", "Terrain/TerrainLitAdd", DotsRadialShaderFamily.Terrain, DotsRadialRenderRoute.Explicit3D),
            Create("15", "TerrainLitBase", "Terrain/TerrainLitBase", DotsRadialShaderFamily.Terrain, DotsRadialRenderRoute.Explicit3D),
            Create("16", "TerrainLitBasemapGen", "Terrain/TerrainLitBasemapGen", DotsRadialShaderFamily.Terrain, DotsRadialRenderRoute.Explicit3D),
            // Unlitは現行生成ShaderでSRP Batcher非互換のためBRGに載せず、元Materialを明示描画します。
            Create("17", "Unlit", "Unlit", DotsRadialShaderFamily.Surface, DotsRadialRenderRoute.Explicit3D),
        };

        /// <summary>17件をmanifest順で返します。</summary>
        public static IReadOnlyList<DotsRadialShaderDefinition> All => s_All;

        private static DotsRadialShaderDefinition Create(
            string id,
            string displayName,
            string relativePath,
            DotsRadialShaderFamily family,
            DotsRadialRenderRoute route)
        {
            return new DotsRadialShaderDefinition(
                id,
                displayName,
                ShaderPrefix + relativePath,
                ShaderRoot + relativePath + ".shader",
                family,
                route);
        }
    }
}
