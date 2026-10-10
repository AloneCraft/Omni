using System.Collections.Generic;
using Omni.Converter;
using Omni.Converter.Guarantees;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// プロジェクト全体（Assets/ 配下の全シーン・全マテリアル）を対象に、
    /// Omni ラッパーシェーダー／マテリアルを再生成します。
    /// RadialInject.hlsl の CBUFFER 配置修正など、生成テンプレート側の変更を
    /// 既存の生成済みアセットへ反映するために使います。
    /// </summary>
    public static class OmniRegenerateAll
    {
        public static void Run()
        {
            List<string> shaderGraphs = RadialMaterialConverter.ScanShaderGraphs("Assets");
            List<Material> materials = RadialMaterialConverter.ScanMaterials("Assets");
            if (!OmniMaterialGenerator.TryValidateAll(materials, out string validationReport))
            {
                Debug.LogError(validationReport);
                if (Application.isBatchMode) EditorApplication.Exit(1);
                return;
            }

            int sgConverted = 0;
            for (int i = 0; i < shaderGraphs.Count; i++)
            {
                // 保証表の対象の元（TMP の原本）は、利用者の切替と同じ門（OmniShaderGenerator.Generate）を通します。
                // 直接変換すると、引退した規約や規約の無い版の元まで変換し、判定の無い生成物が残ります。
                string generated = OmniConversionRuleRegistry.TryClassify(shaderGraphs[i], out _)
                    ? OmniShaderGenerator.Generate(shaderGraphs[i])
                    : RadialMaterialConverter.ConvertShaderGraph(shaderGraphs[i]);
                if (generated != null)
                    sgConverted++;
            }

            int matConverted = 0;
            int matFailed = 0;
            for (int i = 0; i < materials.Count; i++)
            {
                if (!OmniMaterialScanner.CanConvert(materials[i]))
                    continue;

                if (OmniMaterialGenerator.Generate(materials[i]) != null)
                    matConverted++;
                else
                    matFailed++;
            }

            RadialMaterialConverter.SaveGuidManifest();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);

            Debug.Log($"[OmniRegenerateAll] ShaderGraph: {sgConverted}/{shaderGraphs.Count}, " +
                $"Material: {matConverted}/{materials.Count} (failed={matFailed})");

            if (Application.isBatchMode)
                EditorApplication.Exit(0);
        }
    }
}
