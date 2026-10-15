using System;
using System.Collections.Generic;
using Omni;
using Omni.Core;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// シーン全体の Omni 関連情報を収集します。
    /// </summary>
    public static class OmniSceneScanner
    {
        /// <summary>シーンスキャン結果のサマリーです。</summary>
        public struct SceneSummary
        {
            public string SceneName;
            public string ScenePath;
            public int TotalRenderers;
            public int TotalCameras;
            public int OmniCameras;
            public int TotalMaterials;         // シーンで使われているユニークマテリアル数
            public int OmniMaterials;          // Omni 版が存在する数
            public int UnsupportedMaterials;   // 非対応シェーダーの数
            public int MissingMaterials;       // Missing Material の数
            public int OmniRenderers;          // Omni マテリアルを使っている Renderer 数
            public int TotalDecalProjectors;   // 永続Scene内のDecalProjector数（非アクティブ含む）
            public int OmniDecalProjectors;    // Radial版を適用済みのDecalProjector数
            public DateTime LastScanTime;
        }

        /// <summary>
        /// アクティブシーンのサマリーを収集します。
        /// </summary>
        public static SceneSummary CollectSummary()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var summary = new SceneSummary
            {
                SceneName = scene.IsValid() ? scene.name : "(none)",
                ScenePath = scene.IsValid() ? scene.path : "",
                LastScanTime = DateTime.Now,
            };

            // Renderers。RadialSceneMaterialState.EnumerateRenderers() と同じ列挙（非アクティブを
            // 含み、プレビューシーンを除く）に揃える。ここだけ既定の FindObjectsByType（非アクティブ
            // 除外）を使うと、放射適用/検証側の Renderer 数と食い違う（例: 実 Renderer 数 866 に対し
            // ここでは 138 しか数えない）。
            var renderers = new List<Renderer>(Omni.Converter.RadialSceneMaterialState.EnumerateRenderers());
            summary.TotalRenderers = renderers.Count;
            var decalProjectors = new List<DecalProjector>(
                Omni.Converter.RadialSceneMaterialState.EnumerateDecalProjectors());
            summary.TotalDecalProjectors = decalProjectors.Count;

            var uniqueMaterials = new HashSet<Material>();
            var omniMaterials = new HashSet<Material>();
            int unsupportedCount = 0;
            int missingCount = 0;
            int omniRendererCount = 0;
            int omniDecalProjectorCount = 0;

            for (int i = 0; i < renderers.Count; i++)
            {
                if (renderers[i] == null) continue;
                Material[] mats = renderers[i].sharedMaterials;
                bool hasOmniMat = false;

                for (int j = 0; j < mats.Length; j++)
                {
                    Material mat = mats[j];
                    if (mat == null)
                    {
                        missingCount++;
                        continue;
                    }

                    uniqueMaterials.Add(mat);

                    if (HasRadialVersion(mat))
                    {
                        omniMaterials.Add(mat);
                        hasOmniMat = true;
                    }
                    else if (string.IsNullOrEmpty(AssetDatabase.GetAssetPath(mat)) &&
                             OmniMaterialScanner.CanConvert(mat))
                    {
                        unsupportedCount++;
                    }
                }

                if (hasOmniMat) omniRendererCount++;
            }

            // DecalProjectorはRendererではない。適用・復元・Material一覧と同じ永続Scene列挙を
            // 使い、非アクティブなProjectorもManagerの状態へ反映する。
            for (int i = 0; i < decalProjectors.Count; i++)
            {
                DecalProjector projector = decalProjectors[i];
                Material mat = projector == null ? null : projector.material;
                if (mat == null)
                {
                    missingCount++;
                    continue;
                }

                uniqueMaterials.Add(mat);
                if (HasRadialVersion(mat))
                {
                    omniMaterials.Add(mat);
                }

                if (Omni.Converter.RadialSourceResolver.IsRadialInjected(mat))
                {
                    omniDecalProjectorCount++;
                }
            }

            summary.TotalMaterials = uniqueMaterials.Count;
            summary.OmniMaterials = omniMaterials.Count;
            summary.UnsupportedMaterials = unsupportedCount;
            summary.MissingMaterials = missingCount;
            summary.OmniRenderers = omniRendererCount;
            summary.OmniDecalProjectors = omniDecalProjectorCount;
            summary.TotalCameras = OmniCameraScanner.CountAllCameras();
            summary.OmniCameras = OmniCameraScanner.CountOmniCameras();

            return summary;
        }

        /// <summary>
        /// 現在のMaterial自身、またはその生成先が、実際にRadial注入済みかを判定します。
        /// ファイルがあるだけの未ワープ生成物はReadyに数えません。
        /// </summary>
        private static bool HasRadialVersion(Material material)
        {
            string sourcePath = AssetDatabase.GetAssetPath(material);
            if (string.IsNullOrEmpty(sourcePath))
            {
                return false;
            }

            if (Omni.Converter.RadialSourceResolver.IsGeneratedPath(sourcePath))
            {
                return Omni.Converter.RadialSourceResolver.IsRadialInjected(material);
            }

            string omniPath =
                Omni.Converter.RadialMaterialConverter.GetOmniMaterialOutputPath(material);
            Material omniMaterial = string.IsNullOrEmpty(omniPath)
                ? null
                : AssetDatabase.LoadAssetAtPath<Material>(omniPath);
            return omniMaterial != null &&
                   Omni.Converter.RadialSourceResolver.IsRadialInjected(omniMaterial);
        }
    }
}
