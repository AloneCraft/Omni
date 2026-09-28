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
        Renderer2D,
    }

    /// <summary>Play Modeで実測した互換性に基づくサンプル内の描画経路です。</summary>
    public enum DotsRadialRenderRoute : byte
    {
        EntitiesGraphics,
        Explicit3D,
        Renderer2D,
    }

    /// <summary>製造済み標準URP Radial Material Shader 22件の固定順序です。</summary>
    public readonly struct DotsRadialShaderDefinition
    {
        /// <summary>定義を構築します。</summary>
        public DotsRadialShaderDefinition(
            string id,
            string displayName,
            string shaderName,
            string assetPath,
            DotsRadialShaderFamily family,
            DotsRadialRenderRoute route)
        {
            Id = id;
            DisplayName = displayName;
            ShaderName = shaderName;
            AssetPath = assetPath;
            Family = family;
            Route = route;
        }

        /// <summary>順序を含む安定IDです。</summary>
        public string Id { get; }
        /// <summary>展示名です。</summary>
        public string DisplayName { get; }
        /// <summary>Shader.Findで解決できる製品Shader名です。</summary>
        public string ShaderName { get; }
        /// <summary>製造済みShader asset pathです。</summary>
        public string AssetPath { get; }
        /// <summary>展示用途です。</summary>
        public DotsRadialShaderFamily Family { get; }
        /// <summary>このサンプルが使用する描画経路です。</summary>
        public DotsRadialRenderRoute Route { get; }
    }

    /// <summary>manifestのMaterialConversion 22件と同じ順序を共有するカタログです。</summary>
    public static class DotsRadialShaderDefinitions
    {
        private const string ShaderRoot =
            "Assets/Omni/Radial/Universal Render Pipeline/Shaders/";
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
            Create("18", "Mesh2D-Lit-Default", "2D/Mesh2D-Lit-Default", DotsRadialShaderFamily.Renderer2D, DotsRadialRenderRoute.Renderer2D),
            Create("19", "Mesh2D-Unlit-Default", "2D/Mesh2D-Unlit-Default", DotsRadialShaderFamily.Renderer2D, DotsRadialRenderRoute.Renderer2D),
            Create("20", "Sprite-Lit-Default", "2D/Sprite-Lit-Default", DotsRadialShaderFamily.Renderer2D, DotsRadialRenderRoute.Renderer2D),
            Create("21", "Sprite-Mask", "2D/Sprite-Mask", DotsRadialShaderFamily.Renderer2D, DotsRadialRenderRoute.Renderer2D),
            Create("22", "Sprite-Unlit-Default", "2D/Sprite-Unlit-Default", DotsRadialShaderFamily.Renderer2D, DotsRadialRenderRoute.Renderer2D),
        };

        /// <summary>22件をmanifest順で返します。</summary>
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
