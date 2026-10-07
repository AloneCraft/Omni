using System;
using System.Collections.Generic;
using System.Linq;

namespace Omni.Converter{
    /// <summary>
    /// Radial版を作るURP同梱の標準Shaderの確定一覧です。利用者の環境で、対数への切替の準備の段に生成します
    /// （同梱カタログを製造していた頃と同じ変換規則。TerrainLitは4本の閉包）。
    /// </summary>
    public static class OmniStandardUrpSources{
        public const string UrpPrefix="Packages/com.unity.render-pipelines.universal/";

        private static readonly string[] s_HandWrittenShaders={
            UrpPrefix+"Shaders/Lit.shader",
            UrpPrefix+"Shaders/ComplexLit.shader",
            UrpPrefix+"Shaders/SimpleLit.shader",
            UrpPrefix+"Shaders/BakedLit.shader",
            UrpPrefix+"Shaders/Unlit.shader",
            UrpPrefix+"Shaders/Particles/ParticlesLit.shader",
            UrpPrefix+"Shaders/Particles/ParticlesSimpleLit.shader",
            UrpPrefix+"Shaders/Particles/ParticlesUnlit.shader",
            UrpPrefix+"Shaders/Nature/SpeedTree7.shader",
            UrpPrefix+"Shaders/Nature/SpeedTree7Billboard.shader",
            UrpPrefix+"Shaders/Nature/SpeedTree8.shader",
            UrpPrefix+"Shaders/SpatialMappingOcclusion.shader",
            UrpPrefix+"Shaders/SpatialMappingWireframe.shader",
        };

        private static readonly string[] s_TerrainClosure={
            UrpPrefix+"Shaders/Terrain/TerrainLit.shader",
            UrpPrefix+"Shaders/Terrain/TerrainLitAdd.shader",
            UrpPrefix+"Shaders/Terrain/TerrainLitBase.shader",
            UrpPrefix+"Shaders/Terrain/TerrainLitBasemapGen.shader",
        };

        private static readonly string[] s_ModuleSources=
            s_HandWrittenShaders.Concat(s_TerrainClosure).OrderBy(path=>path,StringComparer.Ordinal).ToArray();

        /// <summary>URPの手書きShader（13本）です。</summary>
        public static IReadOnlyList<string> HandWrittenShaders=>s_HandWrittenShaders;

        /// <summary>TerrainLitの閉包（4本）です。</summary>
        public static IReadOnlyList<string> TerrainClosure=>s_TerrainClosure;

        /// <summary>手書きShaderとTerrainの閉包をパスの順に並べた17本です（検証のModule Sceneの番号の順）。</summary>
        public static IReadOnlyList<string> ModuleSources=>s_ModuleSources;

        /// <summary>URP既定のDecal Projector用のShader Graphです（一般のShader Graphの注入器で変換します）。</summary>
        public const string DecalGraph=UrpPrefix+"Shaders/Decal.shadergraph";

        /// <summary>URPのSSAOのShaderです（Renderer Featureの資源。Materialでは使いません）。</summary>
        public const string Ssao=UrpPrefix+"Shaders/Utils/ScreenSpaceAmbientOcclusion.shader";

        /// <summary>このShaderのRadial版の生成名（<c>Omni/Radial/&lt;package相対パス&gt;</c>）を返します。</summary>
        public static string GetRadialShaderName(string sourcePath){
            string path=sourcePath.Replace('\\','/');
            if(path.StartsWith("Packages/",StringComparison.OrdinalIgnoreCase))
                path=path.Substring("Packages/".Length);
            int dot=path.LastIndexOf('.');
            if(dot>path.LastIndexOf('/'))
                path=path.Substring(0,dot);
            return "Omni/Radial/"+path;
        }
    }
}
