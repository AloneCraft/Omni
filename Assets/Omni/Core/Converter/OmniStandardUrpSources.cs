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

        private static readonly string[] s_StandardGraphs={
            UrpPrefix+"Shaders/AutodeskInteractive/AutodeskInteractive.shadergraph",
            UrpPrefix+"Shaders/AutodeskInteractive/AutodeskInteractiveMasked.shadergraph",
            UrpPrefix+"Shaders/AutodeskInteractive/AutodeskInteractiveTransparent.shadergraph",
            UrpPrefix+"Shaders/Nature/SpeedTree8_PBRLit.shadergraph",
            UrpPrefix+"Shaders/Nature/SpeedTree9_URP.shadergraph",
            UrpPrefix+"Runtime/Materials/ArnoldStandardSurface/ArnoldStandardSurface.shadergraph",
            UrpPrefix+"Runtime/Materials/ArnoldStandardSurface/ArnoldStandardSurfaceTransparent.shadergraph",
            UrpPrefix+"Runtime/Materials/PhysicalMaterial3DsMax/PhysicalMaterial3DsMax.shadergraph",
            UrpPrefix+"Runtime/Materials/PhysicalMaterial3DsMax/PhysicalMaterial3DsMaxTransparent.shadergraph",
        };

        /// <summary>
        /// URPに同梱され、Materialに割り当てるShader Graph（9本）です。一般のShader Graphの注入器で変換し、保証表の対象です
        /// （検証のGraphのModule Sceneと同じ一覧）。
        /// </summary>
        public static IReadOnlyList<string> StandardGraphs=>s_StandardGraphs;

        /// <summary>URP既定のDecal Projector用のShader Graphです（一般のShader Graphの注入器で変換します）。</summary>
        public const string DecalGraph=UrpPrefix+"Shaders/Decal.shadergraph";

        /// <summary>URPのSSAOのShaderです（Renderer Featureの資源。Materialでは使いません）。</summary>
        public const string Ssao=UrpPrefix+"Shaders/Utils/ScreenSpaceAmbientOcclusion.shader";

        /// <summary>URPの画面の影のShaderです（Renderer Featureの資源。Materialでは使いません）。</summary>
        public const string ScreenSpaceShadows=UrpPrefix+"Shaders/Utils/ScreenSpaceShadows.shader";

        /// <summary>
        /// インスタンスを使わない Vertex Lit の小物を、標準の URP が描くShaderです。Materialでは使わず、
        /// Terrain の植生の切替が、専用の入口で対数用を作ります。
        /// </summary>
        public const string TerrainDetailLit=UrpPrefix+"Shaders/Terrain/TerrainDetailLit.shader";

        /// <summary>URP package内の相対パス（例: <c>Shaders/Lit.shader</c>）から、元Shaderの資産パスを返します。</summary>
        public static string GetSourcePath(string urpRelativePath)=>UrpPrefix+urpRelativePath;

        /// <summary>URP package内の相対パスから、利用者の環境に生成したRadial Shaderの資産パスを返します（生成は別）。</summary>
        public static string GetGeneratedShaderPath(string urpRelativePath)=>
            RadialMaterialConverter.GetOmniOutputPath(GetSourcePath(urpRelativePath));

        /// <summary>URP package内の相対パスから、利用者の環境に生成したHLSLの資産パスを返します（生成は別）。</summary>
        public static string GetGeneratedHlslPath(string urpRelativePath)=>
            OmniGeneratedAssetPaths.UserHlslRoot+"/"+GetSourcePath(urpRelativePath);

        /// <summary>
        /// 元のURP Shaderから、対数への切替の準備と同じ生成で対数版を用意して返します（検証・テスト・自動化の入口）。
        /// 生成できなければ、理由を<paramref name="reason"/>へ返してnullを返します。
        /// </summary>
        public static UnityEngine.Shader EnsureGenerated(string urpRelativePath,out string reason){
            UnityEngine.Shader source=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(GetSourcePath(urpRelativePath));
            if(source==null){
                reason="URP source shader is missing: "+GetSourcePath(urpRelativePath);
                return null;
            }

            return RadialMaterialPreparationService.TryResolveRadialShader(source,true,out UnityEngine.Shader radial,out _,out reason)
                ?radial
                :null;
        }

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
