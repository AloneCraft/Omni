using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.Localization;
using Omni.VersionedConversion;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Omni.Converter
{
    /// <summary>
    /// シーン内のマテリアル・シェーダーを走査し、Radial対応版へ一括変換する Editor ツールです。
    /// <para>
    /// 変換後アセットは <c>Assets/Radial/</c> 配下に集約されます。
    /// 標準URP Shaderは同梱カタログの検証済みShaderへ差し替えます。
    /// ユーザーShaderGraphは <c>.shadergraph</c> を複製し、
    /// <c>_RadialGlobal_*</c> プロパティを注入します。
    /// </para>
    /// </summary>
    public static partial class RadialMaterialConverter
    {
        private static string OmniProductRoot => OmniProductPaths.Root;
        private const string OmniOutputRoot = OmniGeneratedAssetPaths.UserDataRoot;
        private static Func<string, bool> s_ExternalAssetOwnership;

        /// <summary>
        /// 検証やサンプルが自ら生成物を所有するasset pathを登録します。
        /// 登録されたassetは、変換の対象にも、変換の結果を置く場所にもしません。
        /// </summary>
        public static void RegisterExternalAssetOwnership(Func<string, bool> ownership)
        {
            s_ExternalAssetOwnership = ownership;
        }

        /// <summary>
        /// 指定 ShaderGraph を複製し、<c>_RadialGlobal_*</c> プロパティを注入します。
        /// </summary>
        /// <param name="shaderGraphPath">元の .shadergraph パス。</param>
        /// <returns>複製先パス。失敗時、または <c>Assets/Omni/</c> 配下の場合は null。</returns>
        public static string ConvertShaderGraph(string shaderGraphPath)
        {
            if(string.IsNullOrEmpty(shaderGraphPath)||
                !shaderGraphPath.EndsWith(
                    ".shadergraph",StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            return ConvertShaderGraphToPath(
                shaderGraphPath,GetOmniOutputPath(shaderGraphPath));
        }

        /// <summary>
        /// 写しのGraphへ書き込む、完成したバイト列です。書き込み（<see cref="ConvertShaderGraphToPath(string,string,out string,Action{string},string)"/>）と、
        /// 古さの判定（<see cref="IsShaderGraphCopyCurrent"/>）が、同じ関数で作ります。
        /// </summary>
        /// <param name="writeFunctions">
        /// trueなら、写しがGUIDで参照する、Custom Functionを包むファイルも書きます。判定だけのときはfalseにします。
        /// </param>
        private static byte[] CreateShaderGraphCopyBytes(
            byte[] sourceBytes, string dstPath, string graphCategory, bool writeFunctions)
        {
            byte[] bytes = CreateShaderGraphBytes(sourceBytes, dstPath, graphCategory);
            if (writeFunctions)
            {
                var graphConverter = ReadGraphConverter();
                if (graphConverter != null) graphConverter.WriteGraphFunctions(sourceBytes);
                else OmniShaderGraphInjector.WriteFullscreenFunctionWrappers(sourceBytes);
            }
            bytes = OmniShaderGraphInjector.WrapInverseProjectionDepthReaders(bytes, writeFunctions);
            return OmniShaderGraphInjector.AddTerrainPatchNormalVariant(bytes, dstPath);
        }

        /// <summary>
        /// 今ある写しが、元のGraphを今の変換器で変換した結果と同じかを返します。何も書きません。
        /// 改行の違いは数えません（写しはバージョン管理に入り、取り出しで改行が変わることがあるため）。
        /// </summary>
        internal static bool IsShaderGraphCopyCurrent(string shaderGraphPath, string dstPath, string graphCategory)
        {
            byte[] sourceBytes = File.ReadAllBytes(UnityAssetPathResolver.GetFullPath(shaderGraphPath));
            byte[] expected = CreateShaderGraphCopyBytes(sourceBytes, dstPath, graphCategory, false);
            return string.Equals(
                Encoding.UTF8.GetString(expected).Replace("\r\n", "\n"),
                Encoding.UTF8.GetString(File.ReadAllBytes(Path.GetFullPath(dstPath))).Replace("\r\n", "\n"),
                StringComparison.Ordinal);
        }

        /// <summary>元のGraphへ、対数の投影と分類を入れたバイト列です。写しの完成形は<see cref="CreateShaderGraphCopyBytes"/>が作ります。</summary>
        internal static byte[] CreateShaderGraphBytes(
            byte[] sourceBytes,string dstPath,string graphCategory)
        {
            var graphConverter = ReadGraphConverter();
            if (graphConverter != null)
            {
                byte[] versionedGraph = graphConverter.ConvertGraph(sourceBytes, dstPath, graphCategory);
                versionedGraph = OmniShaderGraphInjector.CreateInjectedGraphBytes(versionedGraph, dstPath);
                return OmniShaderGraphInjector.NormalizeFullscreenLinearSceneDepth(versionedGraph, dstPath);
            }
            byte[] generatedBytes=OmniShaderGraphInjector.CreateInjectedGraphBytes(sourceBytes,dstPath);
            if(!string.IsNullOrEmpty(graphCategory))
            {
                generatedBytes=OmniShaderGraphInjector.SetGraphCategory(generatedBytes,graphCategory);
            }
            return generatedBytes;
        }

        private static IVersionedShaderGraphConverter ReadGraphConverter()
        {
            var active = UrpProfileActivation.ReadActiveConverter();
            if (active == null) return null;
            return active as IVersionedShaderGraphConverter ??
                throw new InvalidOperationException("The active URP profile has no Shader Graph converter.");
        }

        internal static string ConvertShaderGraphForTests(
            string shaderGraphPath,string destinationPath,Action<string> afterImport = null)
        {
            return ConvertShaderGraphToPath(shaderGraphPath,destinationPath,afterImport);
        }

        /// <summary>ManagerとMaterial変換から同じ注入・import・復旧トランザクションを使います。</summary>
        /// <param name="graphCategory">
        /// 指定時は生成GraphのShader名の分類（<c>m_Path</c>）を差し替えます。製品同梱の標準URP Graph専用です。
        /// </param>
        internal static string ConvertShaderGraphToPath(
            string shaderGraphPath,string dstPath,Action<string> afterImport = null,
            string graphCategory = null)
        {
            return ConvertShaderGraphToPath(
                shaderGraphPath, dstPath, out _, afterImport, graphCategory);
        }

        /// <summary>
        /// 失敗の理由（<paramref name="failureReason"/>）も返す版です。成功時は null です。
        /// 理由は Console へ出すのとは別に、呼び出し側（<c>OmniShaderGenerator.CopyShaderGraph</c>）が
        /// Material の切替の理由と AI 依頼の判定へ渡します。失敗の Console 出力はこの関数が1回だけ行います。
        /// </summary>
        internal static string ConvertShaderGraphToPath(
            string shaderGraphPath,string dstPath,out string failureReason,
            Action<string> afterImport = null,string graphCategory = null)
        {
            failureReason = null;
            if (string.IsNullOrEmpty(shaderGraphPath) ||
                !shaderGraphPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrEmpty(dstPath))
            {
                failureReason = OmniL10n.Tr(
                    "ShaderGraph conversion needs a .shadergraph source and a destination path. Source={0}, Destination={1}",
                    shaderGraphPath ?? "(null)", dstPath ?? "(null)");
                return null;
            }

            if (ShouldSkip(shaderGraphPath))
            {
                failureReason = OmniL10n.Tr(
                    "Omni does not convert this Shader Graph: it is an Omni-generated asset, an asset in the Omni package, or an asset " +
                    "owned by another tool. Path={0}",
                    shaderGraphPath);
                return null;
            }

            EnsureDirectoryExists(dstPath);

            string fullSrcPath = UnityAssetPathResolver.GetFullPath(shaderGraphPath);
            string fullDstPath = Path.GetFullPath(dstPath);
            string fullMetaPath = fullDstPath + ".meta";
            byte[] previousAsset = null;
            byte[] previousMeta = null;
            bool replacing = false;
            bool assetEditing = false;
            string previousGuid = string.Empty;
            bool previousShaderWasLoaded = false;

            try
            {
                if (string.Equals(fullSrcPath, fullDstPath, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("ShaderGraph source and destination must differ.");
                byte[] sourceBytes = File.ReadAllBytes(fullSrcPath);
                string sourceText = File.ReadAllText(fullSrcPath);
                bool requiresDecalProjector = sourceText.IndexOf(
                    "UniversalDecalSubTarget", StringComparison.Ordinal) >= 0;
                Shader sourceShader = shaderGraphPath.StartsWith("Assets/", StringComparison.Ordinal) ||
                    shaderGraphPath.StartsWith("Packages/", StringComparison.Ordinal)
                    ? AssetDatabase.LoadAssetAtPath<Shader>(shaderGraphPath) : null;
                string[] expectedPasses = requiresDecalProjector && sourceShader != null &&
                    sourceShader.isSupported && !ShaderUtil.ShaderHasError(sourceShader)
                    ? ReadShaderPassNames(sourceShader) : null;
                OmniGeneratedShaderGuid.MoveExistingCopy(dstPath);
                previousAsset = File.Exists(fullDstPath) ? File.ReadAllBytes(fullDstPath) : null;
                previousMeta = File.Exists(fullMetaPath) ? File.ReadAllBytes(fullMetaPath) : null;
                // 写しが消えた後も、Unity は前の GUID をしばらく返すので、.meta がある時だけ使います。
                previousGuid = previousMeta != null ? AssetDatabase.AssetPathToGUID(dstPath) : string.Empty;
                previousShaderWasLoaded = AssetDatabase.LoadAssetAtPath<Shader>(dstPath) != null;
                // IDは生成先asset pathから導出されるため、そのパスを使って完成形を先に計算します。
                // 同一内容の再生成でShaderを破棄・再importすると、同一Editor描画中のBRGが
                // 古いnative Shader状態を参照し得るため、検証済みのno-opだけを省きます。
                // Custom Function を包むファイル(生成した Graph が GUID で参照する)も、Graph の取り込みより先に書きます。
                byte[] generatedBytes = CreateShaderGraphCopyBytes(sourceBytes, dstPath, graphCategory, true);
                // 変換器が直せない視線の使い方は、確認済みでなければ変換のたびに知らせます（写しは作ります）。
                OmniGraphViewWarnings.Result viewWarning = OmniGraphViewWarnings.Inspect(shaderGraphPath, sourceText);
                if (viewWarning.ShouldWarn)
                    Debug.LogWarning(OmniGraphViewWarnings.ConsoleMessage(shaderGraphPath, viewWarning), sourceShader);
                if (afterImport == null && previousAsset != null && previousMeta != null &&
                    !string.IsNullOrEmpty(previousGuid) && AreBytesEqual(previousAsset, generatedBytes) &&
                    TryValidateImportedShaderGraph(dstPath, requiresDecalProjector, out _) &&
                    (!requiresDecalProjector || OmniShaderGraphInjector.TryValidateDecalProjectorGraph(
                        File.ReadAllText(fullDstPath), out _)))
                {
                    Shader current = AssetDatabase.LoadAssetAtPath<Shader>(dstPath);
                    if (current != null &&
                        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(current, out string loadedGuid, out long _) &&
                        string.Equals(previousGuid, loadedGuid, StringComparison.OrdinalIgnoreCase) &&
                        (expectedPasses == null || ShaderPassNamesMatch(expectedPasses, ReadShaderPassNames(current))))
                        return dstPath;
                }
                // Importerが保持するmemory-mapを解放し、完成するまで未注入Graphをimportさせません。
                AssetDatabase.StartAssetEditing();
                assetEditing = true;
                replacing = true;
                if (previousAsset != null || previousMeta != null ||
                    !string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(dstPath)))
                {
                    AssetDatabase.DeleteAsset(dstPath);
                    AssetDatabase.ReleaseCachedFileHandles();
                    if (File.Exists(fullDstPath)) File.Delete(fullDstPath);
                    if (File.Exists(fullMetaPath)) File.Delete(fullMetaPath);
                }
                if (previousMeta != null) File.WriteAllBytes(fullMetaPath, previousMeta);
                else OmniGeneratedShaderGuid.WriteMeta(dstPath);
                File.WriteAllBytes(fullDstPath, generatedBytes);
                EndShaderGraphEditing(ref assetEditing);
                AssetDatabase.ImportAsset(dstPath,
                    ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                // 故障注入はimport後の復旧テスト専用。復旧importでは呼びません。
                afterImport?.Invoke(dstPath);
                if (!TryValidateImportedShaderGraph(dstPath, requiresDecalProjector, out string importReason))
                    throw new InvalidDataException(importReason);
                if (expectedPasses != null)
                {
                    string[] actualPasses = ReadShaderPassNames(AssetDatabase.LoadAssetAtPath<Shader>(dstPath));
                    if (!ShaderPassNamesMatch(expectedPasses, actualPasses))
                        throw new InvalidDataException("Decal ShaderGraph changed the source Pass contract: " + dstPath);
                }
                if (!string.IsNullOrEmpty(previousGuid) &&
                    !string.Equals(previousGuid, AssetDatabase.AssetPathToGUID(dstPath), StringComparison.Ordinal))
                    throw new InvalidDataException("ShaderGraph regeneration changed its GUID: " + dstPath);
                return dstPath;
            }
            catch (Exception ex)
            {
                // 未対応Graphを拒否しても、既存Material/SceneのGUID参照先を失わせません。
                if (replacing)
                {
                    try
                    {
                        if (!assetEditing)
                        {
                            AssetDatabase.StartAssetEditing();
                            assetEditing = true;
                        }
                        // 既にimport済みの失敗生成物もDBから除去し、memory-mapを解放します。
                        AssetDatabase.DeleteAsset(dstPath);
                        AssetDatabase.ReleaseCachedFileHandles();
                        if (File.Exists(fullDstPath)) File.Delete(fullDstPath);
                        if (File.Exists(fullMetaPath)) File.Delete(fullMetaPath);
                        if (previousAsset != null) File.WriteAllBytes(fullDstPath, previousAsset);
                        if (previousMeta != null) File.WriteAllBytes(fullMetaPath, previousMeta);
                        EndShaderGraphEditing(ref assetEditing);
                        if (previousAsset != null)
                        {
                            AssetDatabase.ImportAsset(dstPath,
                                ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                            if (!string.IsNullOrEmpty(previousGuid) &&
                                !string.Equals(previousGuid, AssetDatabase.AssetPathToGUID(dstPath), StringComparison.Ordinal))
                                throw new InvalidDataException("Restored ShaderGraph GUID differs: " + dstPath);
                            if (previousShaderWasLoaded && AssetDatabase.LoadAssetAtPath<Shader>(dstPath) == null)
                                throw new InvalidDataException("Restored ShaderGraph was not loaded: " + dstPath);
                        }
                    }
                    catch (Exception restoreError)
                    {
                        Debug.LogError($"[RadialConverter] ShaderGraph restore failed: {dstPath}\n{restoreError}");
                    }
                }

                Debug.LogError(OmniL10n.Tr("[RadialConverter] ShaderGraph conversion failed: {0}\n{1}", shaderGraphPath, ex));
                failureReason = ex.Message;
                return null;
            }
            finally
            {
                EndShaderGraphEditing(ref assetEditing);
                if (replacing) AssetDatabase.ReleaseCachedFileHandles();
            }
        }

        private static bool AreBytesEqual(byte[] left, byte[] right)
        {
            if (left == null || right == null || left.Length != right.Length) return false;
            for (int index = 0; index < left.Length; index++)
                if (left[index] != right[index]) return false;
            return true;
        }

        private static void EndShaderGraphEditing(ref bool assetEditing)
        {
            if (!assetEditing) return;
            assetEditing = false;
            AssetDatabase.StopAssetEditing();
        }

        /// <summary>
        /// importが例外を出さずErrorShaderへfallbackする場合も成功扱いにしません。
        /// Terminalを含む既存Decal Materialの早期成功判定も、この同じ境界で検査します。
        /// </summary>
        internal static bool TryValidateImportedShaderGraph(
            string shaderGraphPath, bool requiresDecalProjector, out string reason)
        {
            reason = string.Empty;
            ImportLog log = AssetImporter.GetImportLog(shaderGraphPath);
            if (log != null)
            {
                foreach (ImportLog.ImportLogEntry entry in log.logEntries)
                {
                    if ((entry.flags & ImportLogFlags.Error) == 0) continue;
                    reason = $"ShaderGraph import error: {shaderGraphPath}. {entry.message}";
                    return false;
                }
            }
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderGraphPath);
            if (shader == null || !shader.isSupported || ShaderUtil.ShaderHasError(shader))
            {
                reason = $"Imported ShaderGraph is missing, unsupported, or has shader errors: {shaderGraphPath}";
                return false;
            }
            if (requiresDecalProjector)
            {
                string[] passes = ReadShaderPassNames(shader);
                // URP DecalProjector.IsValidと同じ可視Pass条件。Emission-onlyへDBufferを強制しません。
                bool hasProjector = Array.IndexOf(passes, "DBufferProjector") >= 0 ||
                    Array.IndexOf(passes, "DecalProjectorForwardEmissive") >= 0 ||
                    Array.IndexOf(passes, "DecalScreenSpaceProjector") >= 0 ||
                    Array.IndexOf(passes, "DecalGBufferProjector") >= 0;
                if (!hasProjector)
                {
                    reason = $"Imported Decal ShaderGraph has no Projector Pass (possible ErrorShader fallback): {shaderGraphPath}";
                    return false;
                }
            }
            return true;
        }

        /// <summary>URPで使われるSubShaderのPass名です（<see cref="OmniUrpSubshader"/>）。</summary>
        internal static string[] ReadShaderPassNames(Shader shader) => OmniUrpSubshader.PassNames(shader);

        private static bool ShaderPassNamesMatch(string[] expected, string[] actual)
        {
            if (expected.Length != actual.Length) return false;
            for (int index = 0; index < expected.Length; index++)
                if (!string.Equals(expected[index], actual[index], StringComparison.Ordinal)) return false;
            return true;
        }

        /// <summary>
        /// 検証・サンプルなど、製品の自動生成物へ取り込まない外部所有assetかを返します。
        /// </summary>
        public static bool IsExternallyOwnedAsset(string assetPath)
        {
            return !string.IsNullOrEmpty(assetPath) &&
                (s_ExternalAssetOwnership?.Invoke(assetPath) ?? false);
        }

        /// <summary>
        /// <c>Assets/Radial/</c> 配下と外部所有assetは変換対象外です。
        /// </summary>
        public static bool ShouldSkip(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath))
            {
                return false;
            }

            return IsExternallyOwnedAsset(assetPath) ||
                assetPath.StartsWith(
                    OmniGeneratedAssetPaths.GeneratedRoot + "/", StringComparison.OrdinalIgnoreCase) ||
                // 同梱の対数Shader／HLSL（製品の製造物）を利用者のShaderとして作り直すと、
                // 同名のShaderがAssets/Radial/User/Omni/Core/Radialへ写され、同梱品と衝突します。
                assetPath.StartsWith(
                    OmniProductRoot + "/Radial/", StringComparison.OrdinalIgnoreCase) ||
                assetPath.StartsWith(OmniProductRoot + "/RadialDiagnostics/", StringComparison.OrdinalIgnoreCase) ||
                assetPath.Equals(OmniProductRoot + "/Editor/Viewport/EditorGridDepth.shader", StringComparison.OrdinalIgnoreCase) ||
                assetPath.StartsWith(
                    OmniProductRoot + "/Runtime/Sharders/", StringComparison.OrdinalIgnoreCase) ||
                assetPath.StartsWith(
                    OmniProductRoot + "/Editor/Sharders/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// ソースパスから Omni 出力先パスを生成します。
        /// <para>
        /// <c>Packages/X</c>（Shader・Shader Graph を含む全て） → <c>Assets/Radial/Packages/X</c><br/>
        /// <c>Assets/X.mat</c> → <c>Assets/Radial/Project/X.mat</c><br/>
        /// <c>Assets/X.shader</c> / <c>.shadergraph</c> → <c>Assets/Radial/User/X.*</c>
        /// </para>
        /// <para>
        /// 出力は元の根を写します（Packages 由来は Packages、Assets 由来は User／Project）。
        /// 以前は Packages 由来の Shader も <c>User/&lt;パッケージ名&gt;/…</c> へ置いていましたが、
        /// User がパッケージ由来を含むと、元が Assets か Packages かをパス名の「.」の有無から推測するしかなくなるため改めました
        /// （旧配置の移行は <see cref="OmniRadialOutputMigration"/>）。
        /// </para>
        /// </summary>
        public static string GetOmniOutputPath(string srcPath)
        {
            string ext = Path.GetExtension(srcPath);

            if (srcPath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
            {
                return OmniGeneratedAssetPaths.PackagesRoot + "/" +
                    srcPath.Substring("Packages/".Length);
            }

            if (srcPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
            {
                string subFolder = IsShaderFile(ext) ? "User" : "Project";
                return OmniGeneratedAssetPaths.GeneratedRoot + "/" + subFolder + "/" +
                    srcPath.Substring("Assets/".Length);
            }

            string name = Path.GetFileName(srcPath);
            return OmniGeneratedAssetPaths.GeneratedRoot + "/" + name;
        }

        /// <summary>
        /// Returns the generated material path for a material asset or an embedded model material.
        /// Embedded materials cannot be addressed by copying the model asset, so each one is
        /// externalized as an independent generated .mat while retaining its source properties.
        /// </summary>
        public static string GetOmniMaterialOutputPath(Material material)
        {
            if (material == null)
                return null;

            string sourcePath = AssetDatabase.GetAssetPath(material);
            if (string.IsNullOrEmpty(sourcePath))
                return null;

            if (sourcePath.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
                return GetOmniOutputPath(sourcePath);

            string containerPath = GetOmniOutputPath(sourcePath);
            string containerDirectory = Path.GetDirectoryName(containerPath);
            string containerName = Path.GetFileNameWithoutExtension(containerPath);
            string materialName = SanitizeAssetName(material.name);
            string directory = Path.Combine(
                containerDirectory ?? OmniOutputRoot,
                containerName + "_Materials");
            return Path.Combine(directory, materialName + ".mat").Replace('\\', '/');
        }

        private static string SanitizeAssetName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "EmbeddedMaterial";

            var builder = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                builder.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
            }

            return builder.ToString();
        }
        private static bool IsShaderFile(string extension)
        {
            return extension.Equals(".shader", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".shadergraph", StringComparison.OrdinalIgnoreCase);
        }

        private static void EnsureDirectoryExists(string assetPath)
        {
            string dir = Path.GetDirectoryName(assetPath);
            if (string.IsNullOrEmpty(dir))
            {
                return;
            }

            string fullDir = Path.GetFullPath(dir);
            if (!Directory.Exists(fullDir))
            {
                Directory.CreateDirectory(fullDir);
            }
        }

    }

    /// <summary>
    /// Unity の論理アセットパスを、ファイル API で使える実体パスへ解決します。
    /// <para>
    /// Registry / built-in package はプロジェクト直下の <c>Packages/</c> に実ファイルを
    /// 持たず、<c>Library/PackageCache</c> に実体が置かれます。ハッシュ付き cache 名を
    /// 推測せず、<see cref="UnityEditor.PackageManager.PackageInfo.resolvedPath"/> を使います。
    /// </para>
    /// </summary>
    public static class UnityAssetPathResolver
    {
        /// <summary>
        /// 論理アセットパスを実体パスへ解決します。通常の Assets パスはそのまま返し、
        /// 物理的に存在しない Packages パスだけ Package Manager の解決済みパスへ置換します。
        /// </summary>
        public static string GetFullPath(string logicalPath)
        {
            if (string.IsNullOrEmpty(logicalPath)) return null;

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(logicalPath);
            }
            catch (ArgumentException)
            {
                return null;
            }

            if (File.Exists(fullPath)) return fullPath;

            return ResolveViaPackageManager(logicalPath) ?? fullPath;
        }

        /// <summary>
        /// ファイルを直接読み書きするときのパスです。Unity の Mono は、260 文字以上のパスを「ある」と答えても、
        /// そのままでは読み書きできないことがあります。
        /// </summary>
        internal static string GetIoPath(string absolutePath)
        {
            if (Path.DirectorySeparatorChar != '\\' || absolutePath.Length < 260 ||
                absolutePath.StartsWith(@"\\?\", StringComparison.Ordinal)) return absolutePath;
            return absolutePath.StartsWith(@"\\", StringComparison.Ordinal)
                ? @"\\?\UNC\" + absolutePath.Substring(2) : @"\\?\" + absolutePath;
        }

        private static string ResolveViaPackageManager(string logicalPath)
        {
            if (!logicalPath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase)) return null;

            UnityEditor.PackageManager.PackageInfo info =
                UnityEditor.PackageManager.PackageInfo.FindForAssetPath(logicalPath);
            if (info == null || string.IsNullOrEmpty(info.resolvedPath)) return null;

            string rest = logicalPath.Substring("Packages/".Length);
            int slash = rest.IndexOf('/');
            if (slash < 0) return info.resolvedPath;

            return Path.Combine(
                info.resolvedPath,
                rest.Substring(slash + 1).Replace('/', Path.DirectorySeparatorChar));
        }
    }
}
