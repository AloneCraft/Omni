using System;
using System.Collections.Generic;
using Omni;
using Omni.Core;
using UnityEditor;
using UnityEngine;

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

            // Renderers。RadialSceneMaterialState.EnumerateRenderers() と同じ列挙（非アクティブを
            // 含み、プレビューシーンを除く）に揃える。ここだけ既定の FindObjectsByType（非アクティブ
            // 除外）を使うと、放射適用/検証側の Renderer 数と食い違う（例: 実 Renderer 数 866 に対し
            // ここでは 138 しか数えない）。
            var renderers = new List<Renderer>(Omni.Converter.RadialSceneMaterialState.EnumerateRenderers());
            summary.TotalRenderers = renderers.Count;

            var uniqueMaterials = new HashSet<Material>();
            int omniMatCount = 0;
            int unsupportedCount = 0;
            int missingCount = 0;
            int omniRendererCount = 0;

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

                    // Omni 変換版が存在するか。ファイルの存在だけでなく、実際に Radial ワープ
                    // 注入済みのシェーダーを指しているかまで見ます。ConvertMaterial はシェーダー
                    // 解決に失敗しても元シェーダーのまま成功扱いで返るため、生成物として存在する
                    // のに未ワープのままのマテリアルが実在します（RadialSourceResolver.
                    // IsRadialInjected のコメント参照）。
                    string srcPath = AssetDatabase.GetAssetPath(mat);
                    if (!string.IsNullOrEmpty(srcPath))
                    {
                        // 既に生成済みパス（Assets/Omni/Generated/**）を参照している場合、
                        // この mat 自身が Omni 版そのものです。ここでさらに
                        // GetOmniOutputPath を掛けると "Generated/Project/Omni/..." の
                        // ようにパスが二重化して存在しないアセットを探すことになるため、
                        // その手前で判定を打ち切ります。
                        if (Omni.Converter.RadialSourceResolver.IsGeneratedPath(srcPath))
                        {
                            if (Omni.Converter.RadialSourceResolver.IsRadialInjected(mat))
                            {
                                omniMatCount++;
                                hasOmniMat = true;
                            }
                        }
                        else
                        {
                            // サブアセット（埋め込みマテリアル等）にも対応した
                            // Material 版オーバーロードを使う（パス版はコンテナの
                            // 出力先を返すため、埋め込みマテリアルでは常に見つからない）。
                            string omniPath =
                                Omni.Converter.RadialMaterialConverter.GetOmniMaterialOutputPath(mat);
                            Material omniMat = string.IsNullOrEmpty(omniPath)
                                ? null
                                : AssetDatabase.LoadAssetAtPath<Material>(omniPath);
                            if (omniMat != null &&
                                Omni.Converter.RadialSourceResolver.IsRadialInjected(omniMat))
                            {
                                omniMatCount++;
                                hasOmniMat = true;
                            }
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
