using System;
using System.Collections.Generic;
using System.IO;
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
        private const string GeneratedUserRoot = "Assets/Omni/Generated/User/";

        private const string TerrainLitShaderPath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLit.shader";
        private const string TerrainLitAddShaderPath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitAdd.shader";
        private const string TerrainLitBaseShaderPath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitBase.shader";
        private const string TerrainLitBasemapGenShaderPath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitBasemapGen.shader";

        private static readonly HashSet<string> TerrainDependencyHiddenShaderNames =
            new(StringComparer.Ordinal)
            {
                // TerrainLit の ShaderLab dependency 由来。
                "Hidden/Universal Render Pipeline/Terrain/Lit (Base Pass)",
                "Hidden/Universal Render Pipeline/Terrain/Lit (Add Pass)",
                "Hidden/Universal Render Pipeline/Terrain/Lit (Basemap Gen)",

                // Terrain の Pick/Selection 参照。
                "Hidden/Nature/Terrain/Utilities/PICKING",
                "Hidden/Nature/Terrain/Utilities/SELECTION",
            };

        private static readonly Dictionary<string, string> TerrainDependencyShaderPathByName =
            new(StringComparer.Ordinal)
            {
                { "Hidden/Universal Render Pipeline/Terrain/Lit (Base Pass)", TerrainLitBaseShaderPath },
                { "Hidden/Universal Render Pipeline/Terrain/Lit (Add Pass)", TerrainLitAddShaderPath },
                { "Hidden/Universal Render Pipeline/Terrain/Lit (Basemap Gen)", TerrainLitBasemapGenShaderPath },
                // 文字列固定ではなく名前解決を使う場合もあるため、ここは明示登録しておく。
                { "Hidden/Nature/Terrain/Utilities/PICKING", string.Empty },
                { "Hidden/Nature/Terrain/Utilities/SELECTION", string.Empty },
            };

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
        /// SRP パッケージ配下の非 Hidden シェーダーを全変換します。
        /// </summary>
        /// <returns>生成数・スキップ数・失敗したソースパス一覧。</returns>
        public static (int generated, int skipped, List<string> failed) GenerateAll()
        {
            int removedObsoleteHelpers = RemoveUnreferencedGeneratedCopiesOfExcludedHelpers();
            if (removedObsoleteHelpers > 0)
            {
                Debug.Log($"[OmniSrpShaderBatch] 誤生成helperを {removedObsoleteHelpers} 件削除しました。");
            }

            List<string> targets = CollectTargets(out int skipped);
            targets.AddRange(CollectShaderGraphRegenerationTargets());
            targets.Sort(StringComparer.Ordinal);
            var failed = new List<string>();
            int generated = 0;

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
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                EditorUtility.ClearProgressBar();
            }

            Omni.Converter.RadialMaterialConverter.SaveGuidManifest();
            AssetDatabase.Refresh();
            return (generated, skipped, failed);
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

                // 内部ユーティリティ（Hidden/）とパッケージ同梱のテスト用シェーダーは対象外
                bool isHidden = OmniShaderGenerator.IsHiddenShader(path);
                if (isHidden && !IsTerrainDerivedHiddenShader(path))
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
                if (IsTestAsset(path))
                    continue;

                string generated = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(path);
                bool alreadyGenerated = File.Exists(Path.GetFullPath(generated));

                if (!alreadyGenerated && !usedByMaterials.Contains(path))
                    continue;

                targets.Add(path);
            }

            AddTerrainClosureTargets(targets);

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
        /// 生成済みマテリアル（<c>Assets/Omni/Generated/</c> 配下）は既に変換後のシェーダーを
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
        /// Terrain 由来の Hidden シェーダーかどうかを判定します。
        /// TerrainLit の依存・Pick/Selection 用 hidden シェーダーのみ
        /// 既存の一括対象から除外条件を外します。
        /// </summary>
        private static bool IsTerrainDerivedHiddenShader(string path)
        {
            string declaredName = GetDeclaredShaderName(path);
            if (string.IsNullOrEmpty(declaredName))
            {
                return false;
            }

            return TerrainDependencyHiddenShaderNames.Contains(declaredName);
        }

        /// <summary>
        /// 指定シェーダーの宣言名（<c>Shader "..."</c>）を返します。
        /// </summary>
        private static string GetDeclaredShaderName(string shaderPath)
        {
            try
            {
                return OmniShaderGenerator.ReadDeclaredShaderName(File.ReadAllText(Path.GetFullPath(shaderPath)));
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Terrain 依存シェーダーの明示的閉包を追加します。
        /// 主経路で漏れる参照（特に依存名解決の差分）を吸収するための安全策です。
        /// </summary>
        private static void AddTerrainClosureTargets(List<string> targets)
        {
            TryAddTarget(targets, TerrainLitShaderPath);
            TryAddTarget(targets, TerrainLitAddShaderPath);
            TryAddTarget(targets, TerrainLitBaseShaderPath);
            TryAddTarget(targets, TerrainLitBasemapGenShaderPath);

            foreach (KeyValuePair<string, string> kvp in TerrainDependencyShaderPathByName)
            {
                string dependencyPath = kvp.Value;
                if (string.IsNullOrEmpty(dependencyPath))
                {
                    Shader dependencyShader = Shader.Find(kvp.Key);
                    dependencyPath = dependencyShader != null
                        ? AssetDatabase.GetAssetPath(dependencyShader)
                        : string.Empty;
                }

                TryAddTarget(targets, dependencyPath);
            }
        }

        /// <summary>
        /// 追加ターゲットを重複なく追加します。
        /// </summary>
        private static void TryAddTarget(List<string> targets, string path)
        {
            if (string.IsNullOrEmpty(path) ||
                !path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string normalized = path.Replace('\\', '/');
            for (int i = 0; i < targets.Count; i++)
            {
                if (string.Equals(targets[i], normalized, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            targets.Add(normalized);
        }
    }
}
