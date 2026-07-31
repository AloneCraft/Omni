using System;
using System.Collections.Generic;
using ScaleSpace;
using Omni.Core;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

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

            // Renderers
            Renderer[] renderers = Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            summary.TotalRenderers = renderers.Length;

            var uniqueMaterials = new HashSet<Material>();
            int omniMatCount = 0;
            int unsupportedCount = 0;
            int missingCount = 0;
            int omniRendererCount = 0;

            for (int i = 0; i < renderers.Length; i++)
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

                    // Omni 変換版が存在するか
                    string srcPath = AssetDatabase.GetAssetPath(mat);
                    if (!string.IsNullOrEmpty(srcPath))
                    {
                        string omniPath = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(srcPath);
                        if (AssetDatabase.LoadAssetAtPath<Material>(omniPath) != null)
                        {
                            omniMatCount++;
                            hasOmniMat = true;
                        }
                    }
                    else if (OmniMaterialScanner.CanConvert(mat))
                    {
                        unsupportedCount++;
                    }
                }

                if (hasOmniMat) omniRendererCount++;
            }

            summary.TotalMaterials = uniqueMaterials.Count;
            summary.OmniMaterials = omniMatCount;
            summary.UnsupportedMaterials = unsupportedCount;
            summary.MissingMaterials = missingCount;
            summary.OmniRenderers = omniRendererCount;
            summary.TotalCameras = OmniCameraScanner.CountAllCameras();
            summary.OmniCameras = OmniCameraScanner.CountOmniCameras();

            return summary;
        }
    }
}
