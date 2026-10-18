using System;
using System.Collections.Generic;
using System.IO;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// 生成マテリアル → 元マテリアルの逆引きです。「いつでも元に戻せる」の土台。
    /// <para>
    /// 解決は 3 段で、<b>先勝ち・フォールスルー禁止</b>です。どれも駄目なら null を返し、
    /// 呼び出し側が理由を報告できるようにします（黙って別のものを返しません）。
    /// </para>
    /// <list type="number">
    /// <item><b>マニフェストの GUID + localId</b> …… 正規経路。リネーム・移動に耐えます</item>
    /// <item><b>マニフェストの GUID + 名前</b> …… DCC 側で作り直して localId が動いた場合</item>
    /// <item><b>パス規則からの逆算</b> …… 逆引き未記録（v1 マニフェスト）のエントリの救済のみ</item>
    /// </list>
    /// <para>
    /// 3 は<b>推測</b>であり、これだけに頼っていたのが従来の弱点でした。
    /// バックフィル（<c>Backfill Source Ids</c>）を一度流せば
    /// ほとんどのエントリが 1 で解決するようになります。
    /// </para>
    /// </summary>
    public static class RadialSourceResolver
    {
        private const string GeneratedRoot = OmniGeneratedAssetPaths.GeneratedRoot + "/";
        private const string EmbeddedSuffix = "_Materials";
        private const string RadialTagName = "OmniRadial";
        /// <summary>生成物が置かれるサブフォルダと、それに対応する元アセットの接頭辞。</summary>
        private static readonly (string generatedPrefix, string[] sourcePrefixes)[] s_PrefixMap =
        {
            (GeneratedRoot + "Project/",  new[] { "Assets/" }),
            (GeneratedRoot + "Packages/", new[] { "Packages/" }),
            // User/ は Assets/ 由来の .shader / .shadergraph の出力先で、その配下の *_Materials は
            // ShaderGraph 等のサブ Material。現在の規則では元は Assets/ だけですが、
            // 旧配置（Packages 由来も User/<パッケージ名>/ に置いていた。移行は OmniRadialOutputMigration）の
            // 生成物が残る間は Packages/ も試します。従来はこの prefix を扱っておらず、
            // 実測で 86 件が復元不能でした。
            (GeneratedRoot + "User/",     new[] { "Assets/", "Packages/" }),
        };

        /// <summary>
        /// このパスが Omni の生成物かどうか。
        /// </summary>
        public static bool IsGeneratedPath(string assetPath) =>
            !string.IsNullOrEmpty(assetPath) &&
            assetPath.StartsWith(GeneratedRoot, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// マテリアルが実際に Radial ワープ注入済みのシェーダーを参照しているかどうかを返します。
        /// </summary>
        /// <remarks>
        /// 「Omni版のマテリアルファイルが存在する」ことと「実際にワープする」ことは別問題です。
        /// <see cref="RadialMaterialConverter.ConvertMaterial"/> はシェーダー解決に失敗しても
        /// 元シェーダーを指したまま成功扱いでマテリアルを返すため（当時ログのみ）、生成物として
        /// 存在するのに未ワープのままのマテリアルが実在します（2026-09、CameraCombinationVerification
        /// の`*Metallic`系7本で確認）。自動生成Shaderは生成物パスで判定します。同梱カタログの
        /// Shader（ShaderGraphを含む）は製造工程で検証済みなので、カタログの実参照で判定します。
        /// Omni自身が所有する手書きShaderは、<c>OmniRadial=True</c>タグ、Radial Transform property、
        /// 対応Shaderの3点が揃う場合だけ同じ契約を満たすものとして認めます。
        /// </remarks>
        public static bool IsRadialInjected(Material material)
        {
            if (material == null || material.shader == null)
            {
                return false;
            }

            if (IsGeneratedPath(AssetDatabase.GetAssetPath(material.shader)) ||
                OmniShaderCatalogResolver.IsBundledOmniShader(material.shader))
            {
                return true;
            }

            // タグはURP用SubShaderから読みます。Material.GetTagは、URPが描画する前は代替SubShaderを見ます。
            return material.shader.isSupported &&
                   RadialMaterialContract.DeclaresRadialTransform(material) &&
                   string.Equals(
                       OmniUrpSubshader.Tag(material.shader, RadialTagName, string.Empty),
                       "True",
                       StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 生成マテリアルから元マテリアルを解決します。解決できなければ null。
        /// </summary>
        /// <param name="reason">解決できなかった理由（成功時は null）。</param>
        public static Material ResolveSourceMaterial(Material generated, out string reason)
        {
            reason = null;
            if (generated == null)
            {
                reason = OmniL10n.Tr("The material is null.");
                return null;
            }

            string generatedPath = AssetDatabase.GetAssetPath(generated);

            if (string.IsNullOrEmpty(generatedPath))
            {
                // アセットではないマテリアル。RadialGlobalRenderSystem が描画中に差し込む
                // "(Omni Runtime)" クローンがこれに当たります。ここへ来た時点で
                // フェンスが壊れているので、スキップではなく明示的に報告します。
                reason = OmniL10n.Tr(
                    "This is not an asset material ({0}). " +
                    "It may be holding a runtime instance currently being rendered.", generated.name);
                return null;
            }

            if (!IsGeneratedPath(generatedPath))
            {
                reason = null; // 生成物ではない＝戻す必要が無い
                return null;
            }

            // 1 / 2: マニフェストの逆引き
            UnityEngine.Object viaManifest = OmniGuidManifest.ResolveSource(generatedPath);
            if (viaManifest is Material m1) return m1;

            // 3: パス規則からの逆算（逆引き未記録のエントリの救済）
            Material viaPath = ResolveByPathRule(generatedPath, generated.name);
            if (viaPath != null) return viaPath;

            // 理由を出し分けます。マニフェストに<b>エントリ自体が無い</b>孤児は、
            // Backfill を何度流しても直りません。Backfill は
            // OmniGuidManifest.EnumeratePaths()（＝既存エントリ）だけを回るため、
            // 孤児は一度も訪問されないからです。案内先を間違えると、実際に効かない操作を
            // 繰り返させることになります（100件の未解決で実際に踏んだ経緯）。
            if (!OmniGuidManifest.HasEntry(generatedPath))
            {
                reason = OmniL10n.Tr(
                    "Cannot resolve the original material: {0}\n" +
                    "        There is no manifest entry, and the original asset was not found " +
                    "(the original material may have been deleted/renamed).\n" +
                    "        Restore Orphaned Sources may be able to restore it " +
                    "(Backfill Source Ids only targets generated items that already have an entry, so it won't help).",
                    generatedPath);
                return null;
            }

            reason = OmniL10n.Tr(
                "Cannot resolve the original material: {0}\n" +
                "        The manifest may need to be rebuilt by editor automation.", generatedPath);
            return null;
        }

        /// <summary>
        /// 生成物パスから、<b>復元先として書き込んでよい</b>元アセットのパスを求めます。
        /// </summary>
        /// <param name="generatedPath">生成マテリアルのパス。</param>
        /// <param name="sourcePath">復元先パス。失敗時は null。</param>
        /// <param name="reason">復元対象にできない理由。成功時は null。</param>
        /// <returns>復元先を決められた場合は true。</returns>
        /// <remarks>
        /// <see cref="ResolveByPathRule"/> は「既にある元アセットを探す」ためのものなので、
        /// 元が消えている場合は null しか返せません。こちらは「どこへ作り直せばよいか」を返します。
        /// <para>
        /// 復元できるのは <c>Generated/Project/</c> 配下の<b>独立した .mat</b> だけです。
        /// <c>Packages/</c> は書き込めず、<c>*_Materials/</c> は .fbx などのコンテナへ埋め込まれた
        /// サブアセットなので、外から新規作成しても元の参照は復元されません。
        /// </para>
        /// </remarks>
        public static bool TryGetRestorableSourcePath(
            string generatedPath, out string sourcePath, out string reason)
        {
            sourcePath = null;
            reason = null;

            if (string.IsNullOrEmpty(generatedPath) || !IsGeneratedPath(generatedPath))
            {
                reason = OmniL10n.Tr("This is not a generated-item path.");
                return false;
            }

            const string projectPrefix = GeneratedRoot + "Project/";
            if (!generatedPath.StartsWith(projectPrefix, StringComparison.OrdinalIgnoreCase))
            {
                reason = OmniL10n.Tr(
                    "The original asset cannot be recreated because this is not under Generated/Project/ " +
                    "(Packages/ is not writable, and User/ contains shader-generated items).");
                return false;
            }

            string relative = generatedPath.Substring(projectPrefix.Length).Replace('\\', '/');
            string directory = Path.GetDirectoryName(relative)?.Replace('\\', '/');
            string directoryName = directory != null ? Path.GetFileName(directory) : null;
            if (!string.IsNullOrEmpty(directoryName) &&
                directoryName.EndsWith(EmbeddedSuffix, StringComparison.OrdinalIgnoreCase))
            {
                reason = OmniL10n.Tr(
                    "This is a sub-material embedded in a container (.fbx, etc.), so recreating it as a " +
                    "standalone .mat will not restore the original reference.");
                return false;
            }

            sourcePath = "Assets/" + relative;
            return true;
        }

        /// <summary>
        /// 生成物パスから元アセットの<b>パス</b>を解決します（型を問わず、実体のロードは
        /// 存在確認のためだけに行います）。<see cref="ResolveByPathRule"/> と違い、コンテナ埋め込み
        /// （<c>*_Materials</c>）は扱いません — シェーダー / ShaderGraph はコンテナへ埋め込まれないためです。
        /// </summary>
        /// <remarks>
        /// マニフェストは <c>.shader</c> / <c>.shadergraph</c> のエントリを持たない
        /// （2026-09時点で実測0件）ため、シェーダーの逆引きは現状これが唯一の経路です。
        /// </remarks>
        public static string ResolveGeneratedAssetSourcePath(string generatedPath)
        {
            if (string.IsNullOrEmpty(generatedPath) || !IsGeneratedPath(generatedPath))
            {
                return null;
            }

            foreach ((string generatedPrefix, string[] sourcePrefixes) in s_PrefixMap)
            {
                if (!generatedPath.StartsWith(generatedPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                string relative = generatedPath.Substring(generatedPrefix.Length);
                foreach (string sourcePrefix in sourcePrefixes)
                {
                    string candidate = sourcePrefix + relative;
                    if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(candidate) != null)
                        return candidate;
                }
                return null;
            }

            return null;
        }

        /// <summary>パス規則で元アセットを探した結果です。</summary>
        public enum PathRuleSourceProbe
        {
            /// <summary>生成物のフォルダ（Project/Packages/User）に当てはまらない。</summary>
            NotApplicable,
            /// <summary>元アセットが見つかった。</summary>
            Found,
            /// <summary>元の候補（ファイルまたは同名コンテナ）が一つも存在しない。</summary>
            Missing,
            /// <summary>候補はあるが一致を確定できない、または元のPackage自体が見つからない。</summary>
            Unverifiable,
        }

        /// <summary>
        /// パス規則で元アセットの有無を判定します。<see cref="ResolveByPathRule"/> と違い、
        /// 「元が無いと言い切れる」場合と「判定できない」場合を区別します。
        /// 元が消えた生成物を削除してよいかの判定に使うため、迷う場合は必ず
        /// <see cref="PathRuleSourceProbe.Unverifiable"/> を返します。
        /// </summary>
        /// <param name="materialName">Materialの名前。Shaderなどでは null。</param>
        public static PathRuleSourceProbe ProbeSourceByPathRule(
            string generatedPath, string materialName, out string sourcePath)
        {
            sourcePath = null;
            if (string.IsNullOrEmpty(generatedPath)) return PathRuleSourceProbe.NotApplicable;

            foreach ((string generatedPrefix, string[] sourcePrefixes) in s_PrefixMap)
            {
                if (!generatedPath.StartsWith(generatedPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                string relative = generatedPath.Substring(generatedPrefix.Length).Replace('\\', '/');
                string directory = Path.GetDirectoryName(relative)?.Replace('\\', '/');
                string directoryName = directory != null ? Path.GetFileName(directory) : null;
                bool embedded = !string.IsNullOrEmpty(directoryName) &&
                                directoryName.EndsWith(EmbeddedSuffix, StringComparison.OrdinalIgnoreCase);
                bool candidateExists = false;
                foreach (string sourcePrefix in sourcePrefixes)
                {
                    if (embedded)
                    {
                        string containerName =
                            directoryName.Substring(0, directoryName.Length - EmbeddedSuffix.Length);
                        string parent = Path.GetDirectoryName(directory)?.Replace('\\', '/');
                        string containerDir = sourcePrefix + (string.IsNullOrEmpty(parent) ? "" : parent);
                        foreach (string container in EnumerateContainers(
                                     PhysicalDirectory(containerDir), containerDir, containerName))
                        {
                            candidateExists = true;
                            Material found = LoadNamedMaterial(container, materialName);
                            if (found != null)
                            {
                                sourcePath = container;
                                return PathRuleSourceProbe.Found;
                            }
                        }
                    }
                    else
                    {
                        string candidate = sourcePrefix + relative;
                        if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(candidate) != null)
                        {
                            sourcePath = candidate;
                            return PathRuleSourceProbe.Found;
                        }

                        if (File.Exists(PhysicalDirectory(candidate)))
                            candidateExists = true;
                    }
                }

                if (candidateExists || !IsPackageRootPresentOrNotPackage(relative, generatedPrefix))
                    return PathRuleSourceProbe.Unverifiable;
                return PathRuleSourceProbe.Missing;
            }

            return PathRuleSourceProbe.NotApplicable;
        }

        /// <summary>
        /// 元がPackageにある可能性があるのに、そのPackage自体が見つからない場合は false。
        /// Package解決の一時的な失敗で生成物を孤児と誤認しないためです。
        /// </summary>
        private static bool IsPackageRootPresentOrNotPackage(string relative, string generatedPrefix)
        {
            string firstSegment = relative.Split('/')[0];
            bool mayBePackage =
                generatedPrefix.EndsWith("/Packages/", StringComparison.OrdinalIgnoreCase) ||
                (generatedPrefix.EndsWith("/User/", StringComparison.OrdinalIgnoreCase) &&
                 firstSegment.IndexOf('.') >= 0);
            return !mayBePackage || AssetDatabase.IsValidFolder("Packages/" + firstSegment);
        }

        /// <summary>
        /// 論理パスを物理パスへ変換します。<c>Packages/</c> は Library/PackageCache 等にあるため、
        /// <see cref="Path.GetFullPath(string)"/> では実体を指しません。
        /// </summary>
        private static string PhysicalDirectory(string logicalPath)
        {
            try
            {
                return Path.GetFullPath(FileUtil.GetPhysicalPath(logicalPath.TrimEnd('/')));
            }
            catch (ArgumentException)
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// パス命名規則から元アセットのパスを逆算し、マテリアルを読み込みます。
        /// <para>
        /// 旧実装はコンテナの拡張子を <c>.fbx</c> 決め打ちにしていましたが、実際には
        /// <c>.vfx</c> / <c>.ttf</c> / <c>.asset</c> / <c>.shadergraph</c> のコンテナが存在します。
        /// ここでは拡張子を推測せず、親フォルダを走査して名前が一致するファイルを探します。
        /// </para>
        /// </summary>
        public static Material ResolveByPathRule(string generatedPath, string materialName)
        {
            foreach ((string generatedPrefix, string[] sourcePrefixes) in s_PrefixMap)
            {
                if (!generatedPath.StartsWith(generatedPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                string relative = generatedPath.Substring(generatedPrefix.Length);
                foreach (string sourcePrefix in sourcePrefixes)
                {
                    Material found = TryResolveRelative(relative, sourcePrefix, materialName);
                    if (found != null) return found;
                }
                return null;
            }

            // どの prefix にも当てはまらない = Generated/ 直下。
            // unity_builtin_extra_Materials/ がこれで、元は Unity 組み込みリソースです。
            string leafDir = Path.GetFileName(Path.GetDirectoryName(generatedPath)?.Replace('\\', '/') ?? "");
            if (!string.IsNullOrEmpty(leafDir) &&
                leafDir.StartsWith("unity_builtin_extra", StringComparison.OrdinalIgnoreCase))
            {
                return LoadNamedMaterial("Resources/unity_builtin_extra", materialName);
            }

            return null;
        }

        private static Material TryResolveRelative(string relative, string sourcePrefix,
                                                   string materialName)
        {
            string normalized = relative.Replace('\\', '/');
            string directory = Path.GetDirectoryName(normalized)?.Replace('\\', '/');
            string directoryName = directory != null ? Path.GetFileName(directory) : null;

            if (!string.IsNullOrEmpty(directoryName) &&
                directoryName.EndsWith(EmbeddedSuffix, StringComparison.OrdinalIgnoreCase))
            {
                // 埋め込みマテリアル: <親>/<コンテナ名>_Materials/<マテリアル名>.mat
                string containerName =
                    directoryName.Substring(0, directoryName.Length - EmbeddedSuffix.Length);
                string parent = Path.GetDirectoryName(directory)?.Replace('\\', '/');
                string containerDir = sourcePrefix + (string.IsNullOrEmpty(parent) ? "" : parent);

                foreach (string candidate in EnumerateContainers(containerDir, containerName))
                {
                    Material found = LoadNamedMaterial(candidate, materialName);
                    if (found != null) return found;
                }
                return null;
            }

            return AssetDatabase.LoadAssetAtPath<Material>(sourcePrefix + normalized);
        }

        /// <summary>
        /// 拡張子を決め打ちせず、フォルダ内で「拡張子を除いた名前が一致する」ファイルを列挙します。
        /// </summary>
        private static IEnumerable<string> EnumerateContainers(string directory, string containerName)
        {
            string full;
            try
            {
                full = Path.GetFullPath(directory.TrimEnd('/'));
            }
            catch (ArgumentException)
            {
                return Array.Empty<string>();
            }

            return EnumerateContainers(full, directory, containerName);
        }

        private static IEnumerable<string> EnumerateContainers(
            string full, string directory, string containerName)
        {
            if (string.IsNullOrEmpty(full) || !Directory.Exists(full)) yield break;

            foreach (string file in Directory.GetFiles(full))
            {
                if (file.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.Equals(Path.GetFileNameWithoutExtension(file), containerName,
                                   StringComparison.OrdinalIgnoreCase))
                    continue;

                yield return directory.TrimEnd('/') + "/" + Path.GetFileName(file);
            }
        }

        private static Material LoadNamedMaterial(string containerPath, string materialName)
        {
            if (string.IsNullOrEmpty(containerPath)) return null;

            var direct = AssetDatabase.LoadAssetAtPath<Material>(containerPath);
            if (direct != null &&
                (string.IsNullOrEmpty(materialName) ||
                 string.Equals(direct.name, materialName, StringComparison.OrdinalIgnoreCase)))
                return direct;

            if (string.IsNullOrEmpty(materialName)) return null;

            foreach (UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(containerPath))
            {
                if (o is Material candidate &&
                    string.Equals(candidate.name, materialName, StringComparison.OrdinalIgnoreCase))
                    return candidate;
            }

            return null;
        }

        // ── バックフィル ────────────────────────────────────────────

        /// <summary>
        /// マニフェストの逆引き情報（v2 で追加）が空のエントリを、パス規則から埋めます。
        /// 埋まらないものは<b>空のまま残し、削除も再生成強制もしません</b>。
        /// </summary>
        public readonly struct BackfillResult
        {
            internal BackfillResult(int filled, int alreadyRecorded, int unresolved)
            {
                Filled = filled;
                AlreadyRecorded = alreadyRecorded;
                Unresolved = unresolved;
            }

            public int Filled { get; }
            public int AlreadyRecorded { get; }
            public int Unresolved { get; }
        }

        public static BackfillResult BackfillSourceIds()
        {
            int filled = 0, alreadyHad = 0, failed = 0;
            var unresolved = new List<string>();

            foreach (string generatedPath in OmniGuidManifest.EnumeratePaths())
            {
                if (!generatedPath.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (OmniGuidManifest.HasSourceInfo(generatedPath)) { alreadyHad++; continue; }

                var generated = AssetDatabase.LoadAssetAtPath<Material>(generatedPath);
                string name = generated != null
                    ? generated.name
                    : Path.GetFileNameWithoutExtension(generatedPath);

                Material source = ResolveByPathRule(generatedPath, name);
                if (source != null && OmniGuidManifest.SetSourceInfo(generatedPath, source))
                    filled++;
                else
                {
                    failed++;
                    unresolved.Add(generatedPath);
                }
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(OmniL10n.Tr(
                "[OmniManifest] Reverse-lookup backfill: added {0} / already recorded {1} / unresolved {2}",
                filled, alreadyHad, failed));
            if (unresolved.Count > 0)
            {
                sb.AppendLine(OmniL10n.Tr(
                    "Unresolved (regenerating the material individually will usually fill this in through the normal path):"));
                for (int i = 0; i < unresolved.Count && i < 40; i++) sb.AppendLine("  " + unresolved[i]);
                if (unresolved.Count > 40) sb.AppendLine(OmniL10n.Tr("  ... and {0} more", unresolved.Count - 40));
            }

            if (failed > 0) Debug.LogWarning(sb.ToString());
            else Debug.Log(sb.ToString());

            return new BackfillResult(filled, alreadyHad, failed);
        }
    }
}
