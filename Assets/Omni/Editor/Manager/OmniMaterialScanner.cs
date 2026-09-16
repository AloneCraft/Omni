using System;
using System.Collections.Generic;
using System.IO;
using Omni.Converter;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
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
        NotWarped,          // Omni版は存在するが、割り当てシェーダーがRadial注入済みではない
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

        /// <summary>
        /// シーンが現在この行の<b>生成マテリアル側</b>を参照しているかどうか。
        /// 一覧は常に元マテリアルの行として出すので、適用中かどうかはこのフラグで示します。
        /// </summary>
        public bool AppliedInScene;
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
                if (string.IsNullOrEmpty(path))
                    continue;

                // 放射マテリアル適用後は、シーン内の全マテリアルが Assets/OmniUserData/Generated/
                // 配下になります。ここで ShouldSkip して弾くと一覧が 0 件になり、
                // それが「両方のボタンが無効になって往復できない」詰みの一因でした。
                // 生成物なら元マテリアルを逆引きして、元の行として出します。
                // こうすれば往復しても一覧の行数と並びが変わりません。
                bool appliedInScene = false;
                if (RadialSourceResolver.IsGeneratedPath(path))
                {
                    Material source = RadialSourceResolver.ResolveSourceMaterial(mat, out _);
                    if (source == null)
                        continue; // 元が分からない生成物は一覧に出しても操作できない

                    appliedInScene = true;
                    mat = source;
                    path = AssetDatabase.GetAssetPath(source);
                    if (string.IsNullOrEmpty(path)) continue;
                }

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
                    AppliedInScene = appliedInScene,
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

            if (!RadialSourceResolver.IsRadialInjected(omni))
            {
                // ファイルは存在するが、シェーダー生成の失敗等で元シェーダーのまま
                // 成功扱いになった生成物（RadialSourceResolver.IsRadialInjected 参照）。
                return MaterialStatus.NotWarped;
            }

            // TODO: Phase 2 でハッシュ比較による SourceChanged / UserModified 判定
            return MaterialStatus.Generated;
        }

        // ToSourceMaterialPath は削除しました。どこからも呼ばれていないうえ、
        // Project/ と Packages/ の 2 prefix しか扱えない作りかけの逆引きでした。
        // 逆引きは RadialSourceResolver（マニフェストの GUID + localId が正規経路）に一本化しています。

        private static Dictionary<Material, int> BuildUsageMap()
        {
            var map = new Dictionary<Material, int>();
            Renderer[] renderers = Object.FindObjectsByType<Renderer>();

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


            foreach (DecalProjector projector in RadialSceneMaterialState.EnumerateDecalProjectors())
            {
                Material material = projector == null ? null : projector.material;
                if (material == null) continue;

                map.TryGetValue(material, out int count);
                map[material] = count + 1;
            }

            return map;
        }
    }
}
