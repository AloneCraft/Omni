using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.Converter;
using Omni.Editor.Manager;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Manager.Radial;

/// <summary>
/// 同梱カタログの製造（profile Universal、HLSLは Assets/Omni/Radial/Hlsl）と、利用者の環境の生成（profile UniversalUser、
/// HLSLは Assets/Radial/Hlsl）の出力を、メモリ上で比べる開発用の診断です。HLSLのルートの違いだけを揃えて全文を比べます。
/// </summary>
internal static class OmniStandardUserPatchComparison
{
    internal static string Compare()
    {
        string productRoot = OmniGeneratedAssetPaths.ProductHlslRoot;
        string userRoot = OmniGeneratedAssetPaths.UserHlslRoot;
        var report = new StringBuilder();
        int same = 0;
        int different = 0;
        var fs = new UnityShaderFileSystem();
        foreach (string source in OmniSrpShaderBatchGenerator.ProductStandardSourcePaths)
        {
            string text = File.ReadAllText(UnityAssetPathResolver.GetFullPath(source));
            string product = OmniShaderGenerator.PatchText(text, source, RadialPipelineProfile.Universal).Text;
            string user = OmniShaderGenerator.PatchText(text, source, RadialPipelineProfile.UniversalUser).Text;
            Record(report, source, product.Replace(productRoot, userRoot), user, ref same, ref different);
        }

        foreach (KeyValuePair<string, string> pair in RadialPipelineProfile.Universal.PassFileForks)
        {
            HlslSidecarMaterializer.MaterializeResult product =
                HlslSidecarMaterializer.MaterializeRadialLighting(pair.Key, fs, RadialPipelineProfile.Universal);
            HlslSidecarMaterializer.MaterializeResult user =
                HlslSidecarMaterializer.MaterializeRadialLighting(pair.Key, fs, RadialPipelineProfile.UniversalUser);
            if (product.Failed || user.Failed)
            {
                different++;
                report.AppendLine("FAILED " + pair.Key + ": " + product.FailureReason + " / " + user.FailureReason);
                continue;
            }
            Record(report, pair.Key, product.Text.Replace(productRoot, userRoot), user.Text, ref same, ref different);
        }

        var terrainSources = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string source in OmniTerrainShaderClosureGenerator.ProductStandardSourcePaths)
        {
            terrainSources[source] = File.ReadAllText(UnityAssetPathResolver.GetFullPath(source));
        }
        TerrainShaderClosureResult productTerrain = OmniTerrainShaderClosureGenerator.BuildInMemoryForTests(
            terrainSources, TerrainClosureTarget.Product, out Dictionary<string, string> productOutputs);
        TerrainShaderClosureResult userTerrain = OmniTerrainShaderClosureGenerator.BuildInMemoryForTests(
            terrainSources, TerrainClosureTarget.User, out Dictionary<string, string> userOutputs);
        if (!productTerrain.IsReady || !userTerrain.IsReady)
        {
            different++;
            report.AppendLine("FAILED terrain closure: " + string.Join(" / ", productTerrain.Diagnostics) + " / " + string.Join(" / ", userTerrain.Diagnostics));
        }
        else
        {
            foreach (KeyValuePair<string, string> pair in productOutputs)
            {
                Record(report, pair.Key, pair.Value.Replace(productRoot, userRoot), userOutputs[pair.Key], ref same, ref different);
            }
        }

        return $"standard-vs-user patch: same={same}, different={different}" + Environment.NewLine + report;
    }

    private static void Record(StringBuilder report, string path, string product, string user,
        ref int same, ref int different)
    {
        string a = product.Replace("\r\n", "\n");
        string b = user.Replace("\r\n", "\n");
        if (string.Equals(a, b, StringComparison.Ordinal))
        {
            same++;
            return;
        }

        different++;
        int index = 0;
        while (index < a.Length && index < b.Length && a[index] == b[index])
        {
            index++;
        }
        int start = Math.Max(0, index - 80);
        report.AppendLine("DIFF " + path + " at " + index + ": product=[" +
            a.Substring(start, Math.Min(200, a.Length - start)).Replace("\n", "\\n") + "] user=[" +
            b.Substring(start, Math.Min(200, b.Length - start)).Replace("\n", "\\n") + "]");
    }
}
