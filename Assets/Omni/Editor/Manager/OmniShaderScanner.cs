using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager
{
    public enum ShaderKind
    {
        HandWritten,
        ShaderGraph,
    }

    public enum ShaderStatus
    {
        NotGenerated,
        Generated,
        Skipped,

        /// <summary>
        /// 生成物はあるが、現在のパッチャの出力と食い違っている（作り直しが必要）。
        /// <para>
        /// 判定は <see cref="OmniShaderGenerator.IsGeneratedShaderStale"/> が行います。
        /// この状態を持たなかったために、パッチャを改良しても古い生成物が使われ続けている
        /// ことを UI から知る術がありませんでした（2026-08 の対数表示オブジェクトが
        /// クリック選択できない不具合）。
        /// </para>
        /// </summary>
        Stale,
    }

    public class ShaderEntry
    {
        public string SourcePath;
        public string OmniPath;
        public ShaderKind Kind;
        public ShaderStatus Status;
        public bool OmniExists;
        public int SceneUsageCount;

        /// <summary>
        /// シーンが現在この行の<b>生成シェーダー側</b>を参照しているかどうか。
        /// 一覧は常に元シェーダーの行として出すので、適用中かどうかはこのフラグで示します。
        /// </summary>
        public bool AppliedInScene;
    }

    public static class OmniShaderScanner
    {
        /// <summary>
        /// 「Assets全体」スコープの走査ルートです。
        /// <c>Packages</c> を含めるのは、シーンが使うシェーダーの実体が
        /// <c>Packages/com.unity.render-pipelines.*</c> 配下にあることが多く、
        /// <c>Assets</c> だけを見ると<b>シーン使用中スコープより検出数が少なくなる</b>
        /// （包含関係が逆転する）ためです。
        /// </summary>
        internal static readonly string[] DefaultScanRoots = { "Assets", "Packages" };

        public static List<ShaderEntry> Scan(string folder)
        {
            return Scan(string.IsNullOrEmpty(folder) ? DefaultScanRoots : new[] { folder });
        }

        public static List<ShaderEntry> Scan(string[] folders)
        {
            var entries = new List<ShaderEntry>();
            string[] guids = AssetDatabase.FindAssets("t:Shader", folders);

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) &&
                    !path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (Omni.Converter.RadialMaterialConverter.ShouldSkip(path)) continue;

                ShaderKind kind = Classify(path);

                string omniPath = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(path);
                bool omniExists = File.Exists(Path.GetFullPath(omniPath));

                // 陳腐化は見ません。このスコープは Assets と Packages 配下の全シェーダーを
                // 拾うため（数百本規模）、1本ごとにパッチャを走らせるとスキャンが重くなります。
                // 陳腐化の検出は ScanUsedInScene（シーンが実際に使う数本）が担います。
                ShaderStatus status = ResolveStatus(path, omniExists, checkStale: false);

                entries.Add(new ShaderEntry
                {
                    SourcePath = path,
                    OmniPath = omniPath,
                    Kind = kind,
                    Status = status,
                    OmniExists = omniExists,
                    SceneUsageCount = 0,
                });
            }

            return entries;
        }

        public static List<ShaderEntry> ScanUsedInScene()
        {
            var rawUsage = new Dictionary<string, int>();

            foreach (Renderer renderer in Omni.Converter.RadialSceneMaterialState.EnumerateRenderers())
            {
                var mats = renderer.sharedMaterials;
                for (int j = 0; j < mats.Length; j++)
                {
                    if (mats[j] == null || mats[j].shader == null) continue;
                    string p = AssetDatabase.GetAssetPath(mats[j].shader);
                    if (string.IsNullOrEmpty(p)) continue;
                    rawUsage.TryGetValue(p, out int rawCount);
                    rawUsage[p] = rawCount + 1;
                }
            }


            foreach (DecalProjector projector in
                     Omni.Converter.RadialSceneMaterialState.EnumerateDecalProjectors())
            {
                Material material = projector.material;
                if (material == null || material.shader == null) continue;
                string path = AssetDatabase.GetAssetPath(material.shader);
                if (string.IsNullOrEmpty(path)) continue;
                rawUsage.TryGetValue(path, out int rawCount);
                rawUsage[path] = rawCount + 1;
            }

            // 対数変換後はシーン中の全シェーダーが Assets/OmniUserData/Generated/ 配下になります。
            // ここで生成物を弾くと一覧が0件になり、陳腐化検出（RadialRenderingSwitch.
            // OfferRegenerateIfStale）まで道連れで機能しなくなります。生成物は元シェーダーへ
            // 逆引きし、元の行へ使用数を合算します（OmniMaterialScanner.ScanUsedInActiveSceneと同じ形）。
            var aggregated = new Dictionary<string, ShaderUsageAggregate>();
            foreach (KeyValuePair<string, int> pair in rawUsage)
            {
                string path = pair.Key;
                bool appliedInScene = false;

                if (Omni.Converter.RadialSourceResolver.IsGeneratedPath(path))
                {
                    string source = Omni.Converter.RadialSourceResolver.ResolveGeneratedAssetSourcePath(path);
                    if (source == null) continue; // 元が分からない生成物は一覧に出しても操作できない

                    path = source;
                    appliedInScene = true;
                }
                else if (Omni.Converter.RadialMaterialConverter.ShouldSkip(path))
                {
                    continue;
                }

                if (!path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) &&
                    !path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                    continue;

                aggregated.TryGetValue(path, out ShaderUsageAggregate existing);
                aggregated[path] = new ShaderUsageAggregate
                {
                    Count = existing.Count + pair.Value,
                    AppliedInScene = existing.AppliedInScene || appliedInScene,
                };
            }

            var entries = new List<ShaderEntry>();
            foreach (KeyValuePair<string, ShaderUsageAggregate> pair in aggregated)
            {
                string path = pair.Key;
                ShaderKind kind = Classify(path);

                string omniPath = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(path);
                bool omniExists = File.Exists(Path.GetFullPath(omniPath));

                // シーン使用中スコープだけは陳腐化まで見ます。対象がシーンで実際に使われている
                // 数本に限られるため、1本ごとにパッチャを走らせても体感できる遅延になりません。
                // 「Assets全体」スコープ（Scan）は数百本を拾うので、あちらでは行いません。
                ShaderStatus status = ResolveStatus(path, omniExists, checkStale: true);

                entries.Add(new ShaderEntry
                {
                    SourcePath = path,
                    OmniPath = omniPath,
                    Kind = kind,
                    Status = status,
                    OmniExists = omniExists,
                    SceneUsageCount = pair.Value.Count,
                    AppliedInScene = pair.Value.AppliedInScene,
                });
            }

            return entries;
        }

        private struct ShaderUsageAggregate
        {
            public int Count;
            public bool AppliedInScene;
        }

        /// <summary>
        /// 生成物の有無（と、要求されれば陳腐化）から状態を決めます。
        /// </summary>
        /// <param name="checkStale">
        /// true のとき、生成物があってもパッチャの現在の出力と比較して
        /// <see cref="ShaderStatus.Stale"/> を返し得ます。1本ごとに再パッチするため、
        /// 対象数が多いスコープでは false にしてください。
        /// </param>
        private static ShaderStatus ResolveStatus(string sourcePath, bool omniExists, bool checkStale)
        {
            if (!omniExists) return ShaderStatus.NotGenerated;
            if (!checkStale) return ShaderStatus.Generated;

            return OmniShaderGenerator.IsGeneratedShaderStale(sourcePath, out _)
                ? ShaderStatus.Stale
                : ShaderStatus.Generated;
        }

        private static ShaderKind Classify(string path)
        {
            if (path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                return ShaderKind.ShaderGraph;
            return ShaderKind.HandWritten;
        }
    }
}
