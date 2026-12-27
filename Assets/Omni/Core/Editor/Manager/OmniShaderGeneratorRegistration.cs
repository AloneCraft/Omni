using Omni.Converter;
using UnityEditor;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 対数用シェーダーの生成器を、変換とビルドの処理へ登録します。どちらも <c>Omni.Manager</c> を参照しないので、
    /// Editor が起動するたびに、こちらから登録します。
    /// </summary>
    [InitializeOnLoad]
    internal static class OmniShaderGeneratorRegistration
    {
        static OmniShaderGeneratorRegistration()
        {
            RadialMaterialPreparationService.RegisterShaderGenerator(
                OmniShaderGenerator.Generate);
            RadialMaterialPreparationService.RegisterShaderPatchExclusion(
                OmniMaterialScanner.IsShaderPatchExcluded);
            RadialMaterialPreparationService.RegisterShaderStaleness(
                path => OmniShaderGenerator.IsGeneratedShaderStale(path, out _));
            Omni.Editor.Build.OmniSsaoResourceAdapter.RegisterGenerator(OmniShaderGenerator.GenerateSsao);
            Omni.Editor.Build.OmniScreenSpaceShadowsAdapter.RegisterGenerator(
                OmniShaderGenerator.GenerateScreenSpaceShadows);
        }
    }
}
