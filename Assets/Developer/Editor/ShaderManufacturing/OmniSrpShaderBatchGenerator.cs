using System;
using System.Collections.Generic;
using System.IO;
using Omni.Converter;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// SRP パッケージ（<c>Packages/com.unity.render-pipelines.*</c>）配下のシェーダーを
    /// まとめて Radial 対応版へ変換します。
    /// <para>
    /// シーンで実際に使われたものだけを都度生成する方式だと、マテリアルを1つ足すたびに
    /// 生成漏れでマゼンタになります。あらかじめ全部揃えておけば、その事故が起きません。
    /// </para>
    /// <para>
    /// <c>Hidden/</c> で始まるシェーダー（Blit・CopyDepth・ポストプロセス等の内部ユーティリティ。
    /// URP では 70 個中 50 個）は<b>除外します</b>。これらはマテリアルのシェーダーとして
    /// 割り当てられるものではなく、変換するとレンダーパイプライン自体が壊れます。
    /// </para>
    /// </summary>
    public static class OmniSrpShaderBatchGenerator
    {
        /// <summary>
        /// 走査対象のパッケージ名プレフィックスです。<c>universal</c> 決め打ちにしないのは、
        /// HDRP など他の SRP を入れたときに自然に対象へ入るようにするためです。
        /// </summary>
        private const string SrpPackagePrefix = "Packages/com.unity.render-pipelines.";
        /// <summary>Assets/ 由来の生成 Shader の根（<see cref="Omni.Converter.RadialMaterialConverter.GetOmniOutputPath"/>）。</summary>
        private const string GeneratedUserRoot =
            Omni.Converter.OmniGeneratedAssetPaths.UserShaderRoot + "/";

        /// <summary>Packages/ 由来の生成 Shader の根。</summary>
        private const string GeneratedPackagesRoot =
            Omni.Converter.OmniGeneratedAssetPaths.PackagesRoot + "/";

        /// <summary>対数版を生成する標準URPの手書きShaderの確定一覧です（13本。Terrainの閉包とDecal Graphは別に生成します）。</summary>
        public static IReadOnlyList<string> StandardSourcePaths=>OmniStandardUrpSources.HandWrittenShaders;

        /// <summary>対数版を生成する標準URP Shader Graphの確定一覧です。</summary>
        public static IReadOnlyList<string> StandardShaderGraphPaths=>
            new[]{OmniStandardUrpSources.DecalGraph};

        public static void RunAndLog()
        {
            (int generated, int skipped, List<string> failed) = GenerateAll();

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(
                $"[OmniSrpShaderBatch] 生成 {generated} 件 / Hidden等スキップ {skipped} 件 / 失敗 {failed.Count} 件");
            foreach (string f in failed) sb.AppendLine("  失敗: " + f);

            if (failed.Count > 0) Debug.LogWarning(sb.ToString());
            else Debug.Log(sb.ToString());

            OmniShaderErrorChecker.RunAndLog();
        }

        /// <summary>
        /// 標準URPのShader（手書き13本、Terrainの閉包4本、Decal Graph、SSAO）の対数版を、対数への切替の準備と
        /// 同じ生成（利用者の環境）で全て用意します。検証・テストの前提を揃える入口です。
        /// </summary>
        /// <returns>生成数・スキップ数・失敗したソースパス一覧。</returns>
        public static (int generated, int skipped, List<string> failed) GenerateAll()
        {
            var handWritten = new string[OmniStandardUrpSources.HandWrittenShaders.Count];
            for (int index = 0; index < handWritten.Length; index++)
                handWritten[index] = OmniStandardUrpSources.HandWrittenShaders[index];
            List<string> targets = CollectProductStandardTargets(handWritten, out int skipped);
            targets.Sort(StringComparer.Ordinal);
            List<string> graphTargets = CollectProductStandardTargets(
                new[] { OmniStandardUrpSources.DecalGraph }, out int skippedGraphs);
            skipped += skippedGraphs;
            if (!OmniShaderPipelineValidator.TryValidateAllPaths(
                    targets, out string validationReport))
            {
                Debug.LogError(validationReport);
                return (0, skipped, new List<string> { validationReport });
            }

            int removedObsoleteHelpers = RemoveUnreferencedGeneratedCopiesOfExcludedHelpers();
            if (removedObsoleteHelpers > 0)
            {
                Debug.Log($"[OmniSrpShaderBatch] 誤生成helperを {removedObsoleteHelpers} 件削除しました。");
            }

            // Terrain は通常の Hidden 除外規則を通すと Add/Base/Basemap が落ちます。一方で
            // Hidden を一括許可すると URP の内部ユーティリティを壊すため、閉包専用の fail-closed
            // 生成器だけを先に実行します。失敗時にも元 Terrain Material はこの層で触りません。
            TerrainShaderClosureResult terrainResult = OmniTerrainShaderClosureGenerator.Generate();

            var failed = new List<string>();
            int generated = terrainResult.IsReady ? terrainResult.GeneratedShaderCount : 0;
            if (!terrainResult.IsReady)
            {
                string detail = terrainResult.Diagnostics.Length > 0
                    ? string.Join(" / ", terrainResult.Diagnostics)
                    : terrainResult.Status.ToString();
                failed.Add("Terrain Shader closure: " + detail);
            }

            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    string path = targets[i];
                    EditorUtility.DisplayProgressBar(
                        OmniL10n.Tr("Omni: SRP Shader Conversion"), path,
                        (float)i / Mathf.Max(1, targets.Count));

                    string result = OmniShaderGenerator.Generate(path);
                    if (result != null) generated++;
                    else failed.Add(path);
                }

                string ssaoResult = OmniShaderGenerator.GenerateSsao();
                if (ssaoResult != null) generated++;
                else failed.Add(OmniShaderGenerator.SsaoShaderSourcePath);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                EditorUtility.ClearProgressBar();
            }

            // ShaderGraphは変換器自身が同期importと検証まで行うため、StartAssetEditingの外で生成します。
            for (int i = 0; i < graphTargets.Count; i++)
            {
                string result = OmniShaderGenerator.Generate(graphTargets[i]);
                if (result != null) generated++;
                else failed.Add(graphTargets[i]);
            }

            AssetDatabase.Refresh();
            return (generated, skipped, failed);
        }

        private static List<string> CollectProductStandardTargets(
            string[] sourcePaths,out int skipped)
        {
            skipped=0;
            var targets=new List<string>();
            for(int index=0;index<sourcePaths.Length;index++)
            {
                string path=sourcePaths[index];
                if(AssetDatabase.LoadAssetAtPath<Shader>(path)==null)
                {
                    skipped++;
                    continue;
                }
                targets.Add(path);
            }
            return targets;
        }

        /// <summary>
        /// 既存生成物だけを対象に、現在のパッチャ出力と食い違うShaderを再生成します。
        /// 全対象の事前検証に成功してから書き込みを開始し、GenerateAllのFail Closed契約は
        /// 変更しません。
        /// </summary>
        public static (int generated, int skipped, List<string> failed) GenerateStaleExisting()
        {
            if (!Omni.Editor.Build.OmniUniversalRendererResourceInstaller.TryInstall(
                    out string resourceError))
            {
                return (0, 0, new List<string> { resourceError });
            }

            var stalePaths = new List<string>();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int skipped = 0;
            foreach (ShaderEntry entry in OmniShaderScanner.Scan(string.Empty))
            {
                visited.Add(entry.SourcePath);
                if (!entry.OmniExists)
                {
                    skipped++;
                    continue;
                }

                if (OmniShaderGenerator.IsGeneratedShaderStale(entry.SourcePath, out _))
                {
                    stalePaths.Add(entry.SourcePath);
                }
                else
                {
                    skipped++;
                }
            }

            // AssetDatabase.FindAssets は package cache 内の既存 Shader を常に全件返すとは
            // 限らない。既に生成したコピーを正本の補助索引として逆引きし、パッチャ更新後に
            // package 由来生成物だけが古いまま残る穴を塞ぐ。
            foreach (string generatedRootAsset in new[] { GeneratedUserRoot, GeneratedPackagesRoot })
            {
                string generatedRoot = Path.GetFullPath(generatedRootAsset);
                if (!Directory.Exists(generatedRoot))
                {
                    continue;
                }

                foreach (string generatedFullPath in Directory.GetFiles(
                             generatedRoot, "*.shader", SearchOption.AllDirectories))
                {
                    string relative = generatedFullPath.Substring(generatedRoot.Length)
                        .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                        .Replace('\\', '/');
                    if (!TryResolveGeneratedSource(generatedRootAsset + relative, out string sourcePath) ||
                        !visited.Add(sourcePath))
                    {
                        continue;
                    }

                    // 旧生成物に BRP/HDRP が含まれていても削除・再生成はしない。現在の
                    // Forward/Forward+ 契約で安全に変換できる既存 Shader だけを対象にする。
                    if (!OmniShaderPipelineValidator.TryValidatePath(sourcePath, out _))
                    {
                        skipped++;
                        continue;
                    }

                    if (OmniShaderGenerator.IsGeneratedShaderStale(sourcePath, out _))
                        stalePaths.Add(sourcePath);
                    else
                        skipped++;
                }
            }

            stalePaths.Sort(StringComparer.Ordinal);
            if (!OmniShaderPipelineValidator.TryValidateAllPaths(
                    stalePaths, out string validationReport))
            {
                Debug.LogError(validationReport);
                return (0, skipped, new List<string> { validationReport });
            }

            var failed = new List<string>();
            int generated = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 0; i < stalePaths.Count; i++)
                {
                    string path = stalePaths[i];
                    string result = OmniShaderGenerator.Generate(path);
                    if (result != null) generated++;
                    else failed.Add(path);
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            AssetDatabase.Refresh();
            return (generated, skipped, failed);
        }

        /// <summary>
        /// 生成 Shader のパス（<c>Assets/Radial/User/…</c> は Assets/ 由来、<c>Assets/Radial/Packages/…</c> は Packages/ 由来）から、
        /// 元の Shader パスを逆引きします。出力先の規則で同じ生成先へ戻り、元が実在するものだけを返します。
        /// </summary>
        internal static bool TryResolveGeneratedSource(
            string generatedPath,
            out string sourcePath)
        {
            sourcePath = null;
            if (string.IsNullOrWhiteSpace(generatedPath) ||
                !generatedPath.EndsWith(".shader", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string path = generatedPath.Replace('\\', '/');
            if (path.StartsWith(GeneratedPackagesRoot, StringComparison.OrdinalIgnoreCase))
            {
                string packageCandidate = "Packages/" + path.Substring(GeneratedPackagesRoot.Length);
                if (File.Exists(Omni.Converter.UnityAssetPathResolver.GetFullPath(packageCandidate)) &&
                    string.Equals(
                        Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(packageCandidate),
                        path,
                        StringComparison.OrdinalIgnoreCase))
                {
                    sourcePath = packageCandidate;
                    return true;
                }

                return false;
            }

            if (path.StartsWith(GeneratedUserRoot, StringComparison.OrdinalIgnoreCase))
            {
                string assetCandidate = "Assets/" + path.Substring(GeneratedUserRoot.Length);
                if (File.Exists(Path.GetFullPath(assetCandidate)) &&
                    string.Equals(
                        Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(assetCandidate),
                        path,
                        StringComparison.OrdinalIgnoreCase))
                {
                    sourcePath = assetCandidate;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 変換対象のシェーダーパスを集めます。対象は次の 3 種類です。
        /// <list type="number">
        /// <item>SRP パッケージ配下の非 Hidden シェーダー（事前生成）</item>
        /// <item><c>Assets/</c> 配下で<b>既に生成物を持っている</b>シェーダー（作り直し）。
        /// 生成方式を変えたときに古い生成物が壊れたまま残るのを防ぎます。</item>
        /// <item><c>Assets/</c> 配下で<b>シーンのマテリアルから使われている</b>シェーダー。
        /// これが無いと (2) の「既に生成物がある物だけ」という条件のせいで、生成方式を
        /// 直しても<b>一度も生成したことがないシェーダーには修正が届きません</b>。
        /// ShaderGraph 書き出しの ShaderLab（影とライトマップが誤ってワープされていた
        /// 種類）は、まさにこの穴に落ちていました。</item>
        /// </list>
        /// </summary>
        public static List<string> CollectTargets(out int skipped)
        {
            var targets = new List<string>();
            skipped = 0;

            // (1) SRP パッケージ
            foreach (string guid in AssetDatabase.FindAssets("t:Shader", new[] { "Packages" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);

                if (!path.StartsWith(SrpPackagePrefix, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (Omni.Converter.RadialMaterialConverter.ShouldSkip(path))
                    continue;

                // 内部ユーティリティ（Hidden）とパッケージ同梱のテスト用シェーダーは対象外です。
                // TerrainLit 閉包だけは GenerateAll の専用経路で全件検証・生成します。
                if (OmniTerrainShaderClosureGenerator.IsTerrainClosureSource(path))
                {
                    continue;
                }

                if (OmniShaderGenerator.IsHiddenShader(path))
                {
                    skipped++;
                    continue;
                }
                if (IsTestAsset(path))
                {
                    skipped++;
                    continue;
                }

                targets.Add(path);
            }

            // (2)(3) Assets 配下
            HashSet<string> usedByMaterials = CollectShadersUsedByMaterials();

            foreach (string guid in AssetDatabase.FindAssets("t:Shader", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);

                if (!path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (Omni.Converter.RadialMaterialConverter.ShouldSkip(path))
                    continue;
                if (IsTestAsset(path) || IsConvertedVerificationCopy(path))
                    continue;

                string generated = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(path);
                bool alreadyGenerated = File.Exists(Path.GetFullPath(generated));

                if (!alreadyGenerated && !usedByMaterials.Contains(path))
                    continue;

                targets.Add(path);
            }

            targets.Sort(StringComparer.Ordinal);
            return targets;
        }

        /// <summary>
        /// 既に生成物を持つプロジェクト内 ShaderGraph のソースパスを集めます。
        /// <para>
        /// ShaderGraph は JSON アセットであり、ShaderLab本文を前提とする
        /// <see cref="CollectTargets"/> には混ぜません。生成方式が変わった際にだけ、
        /// 既存の生成物へ現行の注入器を再適用するための独立した収集経路です。
        /// </para>
        /// </summary>
        /// <returns>現在の生成物を持つプロジェクト ShaderGraph のソースパス。</returns>
        internal static List<string> CollectShaderGraphRegenerationTargets()
        {
            var targets = new List<string>();

            foreach (string guid in AssetDatabase.FindAssets("t:Shader", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (Omni.Converter.RadialMaterialConverter.ShouldSkip(path))
                    continue;
                if (IsTestAsset(path))
                    continue;

                string generated = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(path);
                if (File.Exists(Path.GetFullPath(generated)))
                    targets.Add(path);
            }

            targets.Sort(StringComparer.Ordinal);
            return targets;
        }

        /// <summary>
        /// 現在は変換対象外である手書き Omni helper から、過去の生成器が誤って作成した
        /// 未参照コピーだけを集めます。出力パスだけでは削除せず、元アセットの存在と
        /// <see cref="Omni.Converter.RadialMaterialConverter.ShouldSkip"/> の両方を確認します。
        /// </summary>
        internal static List<string> CollectUnreferencedGeneratedCopiesOfExcludedHelpers()
        {
            var paths = new List<string>();
            string generatedUserFolder = GeneratedUserRoot.TrimEnd('/');
            if (!AssetDatabase.IsValidFolder(generatedUserFolder))
            {
                return paths;
            }

            foreach (string guid in AssetDatabase.FindAssets("t:Shader", new[] { generatedUserFolder }))
            {
                string generatedPath = AssetDatabase.GUIDToAssetPath(guid);
                if (IsUnreferencedGeneratedCopyOfExcludedHelper(generatedPath))
                {
                    paths.Add(generatedPath);
                }
            }

            paths.Sort(StringComparer.Ordinal);
            return paths;
        }

        /// <summary>
        /// 指定した生成シェーダーが、存在する変換対象外 helper の未参照コピーかを返します。
        /// 参照中なら削除せず、通常のコンパイル検査対象として残します。
        /// </summary>
        internal static bool IsUnreferencedGeneratedCopyOfExcludedHelper(string generatedPath)
        {
            return TryGetExcludedHelperSourcePath(generatedPath, out _) &&
                !IsShaderReferencedByAnyMaterial(generatedPath);
        }

        /// <summary>
        /// 生成先パスが手書き helper の誤生成コピーに対応するかを、元アセットの実在と
        /// 変換対象外判定で確認します。出力ファイルの有無は呼び出し側が確認します。
        /// </summary>
        internal static bool TryGetExcludedHelperSourcePath(string generatedPath, out string sourcePath)
        {
            sourcePath = null;
            if (string.IsNullOrEmpty(generatedPath))
            {
                return false;
            }

            string normalizedGeneratedPath = generatedPath.Replace('\\', '/');
            if (!normalizedGeneratedPath.StartsWith(GeneratedUserRoot, StringComparison.OrdinalIgnoreCase) ||
                !normalizedGeneratedPath.EndsWith(".shader", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string candidate = "Assets/" + normalizedGeneratedPath.Substring(GeneratedUserRoot.Length);
            if (!Omni.Converter.RadialMaterialConverter.ShouldSkip(candidate) ||
                AssetDatabase.LoadMainAssetAtPath(candidate) == null)
            {
                return false;
            }

            sourcePath = candidate;
            return true;
        }

        /// <summary>
        /// 誤生成コピーのうち、現在のマテリアルから参照されないものだけを削除します。
        /// 削除直前にも同じ条件を再確認し、途中で参照が追加されたコピーを消しません。
        /// </summary>
        private static int RemoveUnreferencedGeneratedCopiesOfExcludedHelpers()
        {
            int removed = 0;
            foreach (string generatedPath in CollectUnreferencedGeneratedCopiesOfExcludedHelpers())
            {
                if (!IsUnreferencedGeneratedCopyOfExcludedHelper(generatedPath))
                {
                    continue;
                }

                if (AssetDatabase.DeleteAsset(generatedPath))
                {
                    removed++;
                }
                else
                {
                    Debug.LogWarning(
                        "[OmniSrpShaderBatch] 誤生成helperの削除に失敗しました: " + generatedPath);
                }
            }

            return removed;
        }

        /// <summary>
        /// 生成シェーダーを直接参照するマテリアルがあるかを返します。ShaderGraph の
        /// Preview Material も含め、参照が1件でもあれば安全側で削除しません。
        /// </summary>
        private static bool IsShaderReferencedByAnyMaterial(string shaderPath)
        {
            string normalizedShaderPath = shaderPath.Replace('\\', '/');
            foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }))
            {
                string materialPath = AssetDatabase.GUIDToAssetPath(guid);
                UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(materialPath);
                for (int i = 0; i < assets.Length; i++)
                {
                    if (!(assets[i] is Material material) || material.shader == null)
                    {
                        continue;
                    }

                    string materialShaderPath = AssetDatabase.GetAssetPath(material.shader);
                    if (string.Equals(
                            materialShaderPath?.Replace('\\', '/'), normalizedShaderPath,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// プロジェクト内のマテリアルが実際に参照しているシェーダーのパスを集めます。
        /// <para>
        /// 「まだ生成物が無いが、使われているので生成すべき」シェーダーを拾うためのものです。
        /// 生成済みマテリアル（<c>Assets/Radial/</c> 配下）は既に変換後のシェーダーを
        /// 指しているので数えません。
        /// </para>
        /// </summary>
        private static HashSet<string> CollectShadersUsedByMaterials()
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }))
            {
                string matPath = AssetDatabase.GUIDToAssetPath(guid);
                if (Omni.Converter.RadialMaterialConverter.ShouldSkip(matPath)) continue;

                var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null || mat.shader == null) continue;

                string shaderPath = AssetDatabase.GetAssetPath(mat.shader);
                if (!string.IsNullOrEmpty(shaderPath)) used.Add(shaderPath);
            }

            return used;
        }

        /// <summary>パッケージ同梱のテスト用アセットかどうかを返します。</summary>
        private static bool IsTestAsset(string path)
        {
            return path.Contains("/Tests/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 検証の材質が使う、変換済みの Lit の写しです。Tools の Make-DepthHistoryVerificationShaders.py と
        /// Make-FacePlaneNearestVertexShader.py が作ります。もう一度変換すると、対数の変換が二重になります。
        /// 同じ置き場のほかのシェーダーは変換の対象に残すので、フォルダーではなくファイルで指定します。
        /// </summary>
        internal static readonly string[] ConvertedVerificationCopies =
        {
            "Assets/Developer/Verification/Core/Shaders/DepthHistoryBrg/Interpolated/Lit.shader",
            "Assets/Developer/Verification/Core/Shaders/DepthHistoryBrg/Raster/Lit.shader",
            "Assets/Developer/Verification/Core/Shaders/FacePlaneNearestVertex/Lit.shader",
        };

        private static bool IsConvertedVerificationCopy(string path) =>
            Array.Exists(ConvertedVerificationCopies,
                copy => string.Equals(copy, path, StringComparison.OrdinalIgnoreCase));

    }
}
