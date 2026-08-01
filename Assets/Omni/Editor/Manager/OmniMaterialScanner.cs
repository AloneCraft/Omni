using System;
using System.Collections.Generic;
using System.IO;
using Omni.Converter;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// マテリアル対応状態です。
    /// </summary>
    public enum MaterialStatus
    {
        NotGenerated,       // Omni版がまだ生成されていない
        Generated,          // Omni版が存在し一致している
        UpToDate,           // Generated と同じ
        SourceChanged,      // 元マテリアルが変更された
        UserModified,       // ユーザーが Omni 版を手動編集した
        MissingSource,      // 元マテリアルが見つからない
        MissingOmni,        // Omni マテリアルが見つからない
        UnsupportedShader,  // 非対応シェーダー
        Conflict,           // 競合
        Skipped,            // Assets/Omni/ 配下のためスキップ
    }

    /// <summary>
    /// マテリアルスキャン結果のエントリです。
    /// </summary>
    public class MaterialEntry
    {
        public string SourcePath;
        public string OmniPath;
        public Material SourceMaterial;
        public Material OmniMaterial;
        public string ShaderName;
        public MaterialStatus Status;
        public int SceneUsageCount;
    }

    /// <summary>
    /// プロジェクト内のマテリアルをスキャンし、Omni 対応状態を判定します。
    /// </summary>
    public static class OmniMaterialScanner
    {
        /// <summary>
        /// 「Assets全体」スコープの走査ルートです。
        /// <c>Packages</c> を含めるのは、シーンが使うマテリアルの実体が
        /// <c>Packages/com.unity.render-pipelines.*</c> 配下にあることがあり
        /// （例: <c>ParticlesUnlit.mat</c>）、<c>Assets</c> だけを見ると
        /// <b>シーン使用中スコープより検出数が少なくなる</b>（包含関係が逆転する）ためです。
        /// </summary>
        internal static readonly string[] DefaultScanRoots = { "Assets", "Packages" };

        /// <summary>
        /// 指定フォルダ配下の全マテリアルをスキャンし、Omni 対応状態を返します。
        /// </summary>
        public static List<MaterialEntry> Scan(string folder)
        {
            return Scan(string.IsNullOrEmpty(folder) ? DefaultScanRoots : new[] { folder });
        }

        public static List<MaterialEntry> Scan(string[] folders)
        {
            var usageMap = BuildUsageMap();

            var entries = new List<MaterialEntry>();
            string[] guids = AssetDatabase.FindAssets("t:Material", folders);

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);

                // Assets/Omni/ 配下はスキップ
                if (RadialMaterialConverter.ShouldSkip(path)) continue;

                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null) continue;

                string omniPath = RadialMaterialConverter.GetOmniMaterialOutputPath(mat);
                var omniMat = AssetDatabase.LoadAssetAtPath<Material>(omniPath);

                var entry = new MaterialEntry
                {
                    SourcePath = path,
                    OmniPath = omniPath,
                    SourceMaterial = mat,
                    OmniMaterial = omniMat,
                    ShaderName = mat.shader != null ? mat.shader.name : "(null)",
                    Status = DetermineStatus(path, omniPath, mat, omniMat),
                    SceneUsageCount = usageMap.TryGetValue(mat, out int count) ? count : 0,
                };

                entries.Add(entry);
            }

            return entries;
        }

        /// <summary>
        /// 現在アクティブなシーンで使用されているマテリアルだけをスキャンします。
        /// </summary>
        public static List<MaterialEntry> ScanUsedInActiveScene()
        {
            var usageMap = BuildUsageMap();
            var entries = new List<MaterialEntry>();

            foreach (KeyValuePair<Material, int> pair in usageMap)
            {
                Material mat = pair.Key;
                if (mat == null)
                    continue;

                string path = AssetDatabase.GetAssetPath(mat);
                if (string.IsNullOrEmpty(path) || RadialMaterialConverter.ShouldSkip(path))
                    continue;

                string omniPath = RadialMaterialConverter.GetOmniMaterialOutputPath(mat);
                var omniMat = AssetDatabase.LoadAssetAtPath<Material>(omniPath);
                entries.Add(new MaterialEntry
                {
                    SourcePath = path,
                    OmniPath = omniPath,
                    SourceMaterial = mat,
                    OmniMaterial = omniMat,
                    ShaderName = mat.shader != null ? mat.shader.name : "(null)",
                    Status = DetermineStatus(path, omniPath, mat, omniMat),
                    SceneUsageCount = pair.Value,
                });
            }

            return entries;
        }

        /// <summary>
        /// マテリアルが Radial 変換可能かどうかを返します。
        /// </summary>
        public static bool CanConvert(Material material)
        {
            if (material == null || material.shader == null) return false;
            // すべてのマテリアルが変換可能（カスタムシェーダーも先にシェーダー生成すればOK）
            return true;
        }

        private static MaterialStatus DetermineStatus(
            string srcPath, string omniPath, Material src, Material omni)
        {
            if (RadialMaterialConverter.ShouldSkip(srcPath))
                return MaterialStatus.Skipped;

            if (src == null) return MaterialStatus.MissingSource;
            if (src.shader == null) return MaterialStatus.UnsupportedShader;
            if (RadialMaterialConverter.ShouldSkip(srcPath)) return MaterialStatus.Skipped;

            if (omni == null)
            {
                // Omni 版がまだ生成されていない
                return File.Exists(Path.GetFullPath(omniPath))
                    ? MaterialStatus.Conflict     // パスにファイルはあるが読めない
                    : MaterialStatus.NotGenerated;
            }

            // TODO: Phase 2 でハッシュ比較による SourceChanged / UserModified 判定
            return MaterialStatus.Generated;
        }

        /// <summary>
        /// シーン内の全 Renderer/Terrain から、マテリアルパス → 使用数 のマップを1パスで構築します。
        /// </summary>
        private static string ToSourceMaterialPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            const string projectPrefix = "Assets/Omni/Generated/Project/";
            const string packagesPrefix = "Assets/Omni/Generated/Packages/";
            if (path.StartsWith(projectPrefix, StringComparison.OrdinalIgnoreCase))
                return "Assets/" + path.Substring(projectPrefix.Length);
            if (path.StartsWith(packagesPrefix, StringComparison.OrdinalIgnoreCase))
                return "Packages/" + path.Substring(packagesPrefix.Length);
            return path;
        }

        private static Dictionary<Material, int> BuildUsageMap()
        {
            var map = new Dictionary<Material, int>();
            Renderer[] renderers = Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null)
                    continue;

                Material[] materials = renderer.sharedMaterials;
                for (int j = 0; j < materials.Length; j++)
                {
                    Material material = materials[j];
                    if (material == null)
                        continue;

                    map.TryGetValue(material, out int count);
                    map[material] = count + 1;
                }
            }

            return map;
        }
    }
}
