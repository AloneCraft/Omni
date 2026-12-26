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
    public static class RadialMaterialConverter
    {
        private static string OmniProductRoot => OmniProductPaths.Root;
        private const string OmniOutputRoot = OmniGeneratedAssetPaths.UserDataRoot;
        private static Func<string, bool> s_ExternalAssetOwnership;

        /// <summary>
        /// 検証やサンプルが自ら生成物を所有するasset pathを登録します。
        /// 登録されたassetは製品用Material／GUID manifestへ取り込みません。
        /// </summary>
        public static void RegisterExternalAssetOwnership(Func<string, bool> ownership)
        {
            s_ExternalAssetOwnership = ownership;
        }
        /// <summary>
        /// 指定フォルダ配下の全マテリアルを列挙します（<c>Assets/Omni/</c> 配下は除外）。
        /// </summary>
        public static List<Material> ScanMaterials(string folder)
        {
            var materials = new List<Material>();
            string[] guids = AssetDatabase.FindAssets("t:Material", new[] { folder });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (ShouldSkip(path)) continue;
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat != null)
                {
                    materials.Add(mat);
                }
            }

            return materials;
        }

        /// <summary>
        /// 指定フォルダ配下の全 ShaderGraph アセットを列挙します（<c>Assets/Omni/</c> 配下は除外）。
        /// </summary>
        public static List<string> ScanShaderGraphs(string folder)
        {
            var paths = new List<string>();
            string[] guids = AssetDatabase.FindAssets("t:Shader", new[] { folder });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (ShouldSkip(path)) continue;
                if (path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                {
                    paths.Add(path);
                }
            }

            return paths;
        }

        /// <summary>
        /// GUID安定化マニフェスト（<see cref="OmniGuidManifest"/>）への変更をディスクへ保存します。
        /// <see cref="ConvertMaterial"/> を連続呼び出しするバッチ処理の最後に1回呼ぶこと
        /// （1件ごとの保存は遅いため、内部では記録のみ・保存はまとめて行う設計）。
        /// </summary>
        public static void SaveGuidManifest()
        {
            OmniGuidManifest.SaveResult result = OmniGuidManifest.SaveIfDirty(
                OmniGuidManifest.SaveIntent.RequiredForTransaction);
            if (!result.Succeeded)
            {
                throw new IOException(
                    "Required GUID manifest persistence failed: " + result.Reason);
            }
        }

        /// <summary>
        /// マテリアルを複製し、シェーダーを Radial 版に差し替えます。
        /// <para>
        /// 出力先は <see cref="GetOmniOutputPath"/> のルールに従います。
        /// Packages 内のマテリアルは <c>new Material(source)</c> で新規作成、
        /// Assets 内のマテリアルは <c>AssetDatabase.CopyAsset</c> で複製します。
        /// </para>
        /// </summary>
        /// <param name="material">元マテリアル。</param>
        /// <returns>複製したマテリアル。失敗時、または <c>Assets/Omni/</c> 配下の場合は null。</returns>
        public static Material ConvertMaterial(Material material)
        {
            if (material == null) return null;

            return ConvertMaterial(material, ResolveRadialShader(material.shader));
        }

        /// <summary>
        /// 事前解析で確定したRadial Shaderを使ってMaterialを複製します。
        /// Shader解決とMaterial生成の間で別の経路へ解決し直さないための共通境界です。
        /// </summary>
        internal static Material ConvertMaterial(Material material, Shader targetShader)
        {
            if (material == null) return null;

            string srcPath = AssetDatabase.GetAssetPath(material);
            if (string.IsNullOrEmpty(srcPath)) return null;
            if (ShouldSkip(srcPath)) return null;

            string dstPath = GetOmniMaterialOutputPath(material);
            EnsureDirectoryExists(dstPath);
            if (!OmniGuidManifest.TryPrepareGeneratedPathForSource(
                    dstPath,
                    material,
                    out _,
                    out string migrationError))
            {
                Debug.LogError(OmniL10n.Tr(
                    "[RadialConverter] Generated Material migration failed: {0}",
                    migrationError));
                return null;
            }

            bool dstExists = File.Exists(Path.GetFullPath(dstPath));
            bool isPackages = srcPath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase);
            bool isEmbeddedMaterial = !srcPath.EndsWith(".mat", StringComparison.OrdinalIgnoreCase);

            Material radialMat;

            if (dstExists)
            {
                // 既存アセットを上書き更新（GUID を維持してシーン参照を切らさない）
                radialMat = AssetDatabase.LoadAssetAtPath<Material>(dstPath);
                if (radialMat == null) return null;

                // 元マテリアルのプロパティをコピー
                radialMat.CopyPropertiesFromMaterial(material);

                // まだマニフェストに無い既存生成物を自然に取り込む（自己修復）。
                // 元マテリアルも渡すこと。これが Revert の正規経路になります。
                OmniGuidManifest.RecordGuid(dstPath, radialMat, material);
            }
            else
            {
                // Assets/Radial/ が削除された後の再生成でも同じGUIDが
                // 割り当たるよう、記録があれば生成前に .meta を固定する。
                OmniGuidManifest.PinGuidIfKnown(dstPath);

                // 新規作成
                if (isPackages || isEmbeddedMaterial)
                {
                    // Packages は CopyAsset できないので新規マテリアルを作成
                    radialMat = new Material(material);
                    AssetDatabase.CreateAsset(radialMat, dstPath);
                }
                else
                {
                    // Assets はファイルシステムレベルでコピーしてからインポートする。
                    // AssetDatabase.CopyAsset は直前に PinGuidIfKnown が置いた .meta の
                    // GUIDを尊重せず常に新しいGUIDを発行してしまう（実測で確認済み。
                    // これが原因で PlasticBlackSmooth_Mat 等、埋め込みでない通常の
                    // .mat だけ GUID安定化が効かず、Generated/ 再生成のたびに
                    // シーン参照が壊れていた）。File.Copy + ImportAsset は
                    // OmniShaderGenerator の .shader/.hlsl 生成と同じパターンで、
                    // 事前固定した .meta のGUIDを正しく尊重する。
                    try
                    {
                        File.Copy(Path.GetFullPath(srcPath), Path.GetFullPath(dstPath), overwrite: true);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError(OmniL10n.Tr("[RadialConverter] Failed to duplicate the material: {0} -> {1}\n{2}", srcPath, dstPath, ex));
                        return null;
                    }

                    AssetDatabase.ImportAsset(dstPath, ImportAssetOptions.ForceUpdate);
                    radialMat = AssetDatabase.LoadAssetAtPath<Material>(dstPath);
                    if (radialMat == null) return null;
                }

                OmniGuidManifest.RecordGuid(dstPath, radialMat, material);
            }

            // シェーダー差し替え（Material Variant はスキップ）
            // ?????????????????Material Variant?????
            // Shader?????Unity????????Shader??????????
            if (radialMat.isVariant)
            {
                DetachMaterialVariant(radialMat);
                radialMat = AssetDatabase.LoadAssetAtPath<Material>(dstPath) ?? radialMat;
            }

            if (targetShader != null && !radialMat.isVariant)
            {
                radialMat.shader = targetShader;
                RemoveRetiredProjectionProperties(radialMat);
            }
            else if (targetShader == null && !radialMat.isVariant)
            {
                // 放射シェーダーがまだ生成されていない → 元のままコピー
                // シェーダー生成後に再生成すれば自動で差し替わる。この状態は
                // RadialSourceResolver.IsRadialInjected により Manager 側で
                // 「生成済」ではなく「未ワープ」として検出される。
                Debug.LogWarning(OmniL10n.Tr("[RadialConverter] Radial shader not yet generated: {0} -> copied as the original shader", material.shader?.name));
            }

            // LitShader 等の ShaderGUI は、どのテクスチャスロットが埋まっているかに応じて
            // _NORMALMAP / _METALLICSPECGLOSSMAP / _EMISSION 等のキーワードを自動管理するが、
            // スクリプトからの生成ではその処理が一切走らない。ラッパー側は元シェーダーと
            // 同じキーワード名を使うよう設計されているため、元マテリアルのキーワード状態を
            // そのまま転写すれば、インスペクターを一度も開かなくても正しい見た目
            // （マテリアルプレビュー含む）になる。
            radialMat.shaderKeywords = material.shaderKeywords;

            EditorUtility.SetDirty(radialMat);
            AssetDatabase.SaveAssetIfDirty(radialMat);

            Material persisted = AssetDatabase.LoadAssetAtPath<Material>(dstPath);
            if (persisted == null ||
                (targetShader != null && persisted.shader != targetShader))
            {
                Debug.LogError(OmniL10n.Tr(
                    "[RadialConverter] Generated Material did not persist the expected Shader: {0} -> {1}",
                    dstPath, AssetDatabase.GetAssetPath(targetShader)));
                return null;
            }

            return persisted;
        }
        /// <summary>
        /// 現行 Shader が使用しない旧 Radial の保存値を、材質の適用処理中に除きます。
        /// </summary>
        internal static void RemoveRetiredProjectionProperties(Material material)
        {
            if (material.shader == null) return;

            var serialized = new SerializedObject(material);
            SerializedProperty floats = serialized.FindProperty("m_SavedProperties.m_Floats");
            if (floats == null || !floats.isArray) return;

            bool changed = false;
            for (int index = floats.arraySize - 1; index >= 0; index--)
            {
                SerializedProperty item = floats.GetArrayElementAtIndex(index);
                string name = item.FindPropertyRelative("first")?.stringValue;
                if (name == "_RadialGlobal_Mode" &&
                    material.shader.FindPropertyIndex("_RadialGlobal_LinearRadius") < 0)
                {
                    SerializedProperty value = item.FindPropertyRelative("second");
                    if (value != null && (value.floatValue == 1f || value.floatValue == 2f))
                    {
                        value.floatValue = 0f;
                        changed = true;
                    }
                }
                else if ((name == "_RadialGlobal_LinearRadius" || name == "_RadialGlobal_RadialScale") &&
                    material.shader.FindPropertyIndex(name) < 0)
                {
                    floats.DeleteArrayElementAtIndex(index);
                    changed = true;
                }
            }
            if (changed) serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// 指定 ShaderGraph を複製し、<c>_RadialGlobal_*</c> プロパティを注入します。
        /// </summary>
        /// <param name="shaderGraphPath">元の .shadergraph パス。</param>
        /// <returns>複製先パス。失敗時、または <c>Assets/Omni/</c> 配下の場合は null。</returns>
        /// <summary>
        /// ???Material?Variant?????????????????????
        /// Material????SerializedObject??????Unity????????
        /// ????????????Variant?????????
        /// </summary>
        private static void DetachMaterialVariant(Material material)
        {
            if (material == null || !material.isVariant) return;

            string generatedPath = AssetDatabase.GetAssetPath(material);
            if (!string.IsNullOrEmpty(generatedPath) &&
                generatedPath.StartsWith("Assets/Radial/", StringComparison.OrdinalIgnoreCase))
            {
                string fullPath = Path.GetFullPath(generatedPath);
                string yaml = File.ReadAllText(fullPath);
                string eol = yaml.Contains("\r\n") ? "\r\n" : "\n";
                string updated = System.Text.RegularExpressions.Regex.Replace(yaml, @"(?m)^  m_Parent: \{[^\r\n]*\}\r?\n?", "  m_Parent: {fileID: 0}" + eol);
                if (!string.Equals(yaml, updated, StringComparison.Ordinal))
                {
                    File.WriteAllText(fullPath, updated);
                    AssetDatabase.ImportAsset(generatedPath, ImportAssetOptions.ForceUpdate);
                }
                return;
            }

            var serialized = new SerializedObject(material);
            SerializedProperty parent = serialized.FindProperty("m_Parent");
            if (parent == null || parent.propertyType != SerializedPropertyType.ObjectReference)
            {
                Debug.LogWarning($"[RadialConverter] Material Variant??????????: {material.name}");
                return;
            }

            parent.objectReferenceValue = null;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
        }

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
        /// 変換器が書き込むGraphのバイト列です。生成物の陳腐化判定も同じ関数で期待値を作ります。
        /// </summary>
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
                byte[] generatedBytes = CreateShaderGraphBytes(sourceBytes, dstPath, graphCategory);
                // Fullscreen Graph の Custom Function を包むファイル(生成した Graph が GUID で参照する)を先に用意します。
                var graphConverter = ReadGraphConverter();
                if (graphConverter != null) graphConverter.WriteGraphFunctions(sourceBytes);
                else OmniShaderGraphInjector.WriteFullscreenFunctionWrappers(sourceBytes);
                generatedBytes = OmniShaderGraphInjector.WrapInverseProjectionDepthReaders(generatedBytes);
                generatedBytes = OmniShaderGraphInjector.AddTerrainPatchNormalVariant(generatedBytes, dstPath);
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
        /// マテリアルのシェーダーに対応する Radial 版シェーダーを解決します。
        /// <para>
        /// 標準URP Shaderは同梱カタログの実参照から解決し、それ以外は
        /// <b>元アセットパス由来の一意な出力先</b>（<see cref="GetOmniOutputPath"/>）から解決します。
        /// <c>Shader.Find(名前)</c> は生成物どうしの名前衝突（例: <c>Lit</c> と <c>Particles/Lit</c> が
        /// どちらも内部名 <c>Lit</c> になり <c>Omni/Radial/Lit</c> を取り合う）に弱いため使いません。
        /// </para>
        /// <para>
        /// URP 標準 Lit 系を <c>RadialGlobalLit.shader</c> のコピーへ差し替える特別扱いは廃止しました。
        /// あれは SimpleLit / BakedLit / ComplexLit を一律 Lit の見た目へ潰してしまうためです。
        /// 標準URP Shaderは事前生成した同梱版を使い、ユーザーShaderだけが
        /// 「原文を複製して頂点フックだけ注入する」生成経路を通ります。
        /// </para>
        /// </summary>
        internal static Shader ResolveRadialShader(Shader srcShader)
        {
            if (srcShader == null) return null;

            if (OmniShaderCatalogResolver.TryResolve(
                    srcShader, out Shader catalogShader, out _))
            {
                return catalogShader;
            }

            string srcPath = AssetDatabase.GetAssetPath(srcShader);
            if (string.IsNullOrEmpty(srcPath)) return null;

            // ファイル名が StencilOnly の Shader も、同梱の Radial 版へは差し替えません。固定機能の StencilOnly は
            // 生成器が Radial のプログラムを足して作った生成物（下の出力先）を使います（2026-10-09 のユーザー判断）。
            string omniPath = GetOmniOutputPath(srcPath);

            var radialShader = AssetDatabase.LoadAssetAtPath<Shader>(omniPath);
            if (radialShader != null) return radialShader;

            // .shadergraph は Shader 本体がサブアセットとしてぶら下がる
            Object[] subAssets = AssetDatabase.LoadAllAssetsAtPath(omniPath);
            for (int i = 0; i < subAssets.Length; i++)
            {
                if (subAssets[i] is Shader shader) return shader;
            }

            return null;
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
