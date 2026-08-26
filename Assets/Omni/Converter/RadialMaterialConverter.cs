using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.Localization;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Omni.Converter
{
    /// <summary>
    /// シーン内のマテリアル・シェーダーを走査し、Radial対応版へ一括変換する Editor ツールです。
    /// <para>
    /// 変換後アセットは <c>Assets/Omni/</c> 配下に集約されます：
    /// <c>Packages/X</c> → <c>Assets/Omni/Packages/X</c>、
    /// <c>Assets/X</c> → <c>Assets/Omni/Project/X</c>。
    /// シェーダーが URP 標準 Lit 等の手書きシェーダーの場合は
    /// <c>Omni/RadialGlobalLit</c> へ差し替えます。
    /// ShaderGraph の場合は <c>.shadergraph</c> を複製し、
    /// <c>_RadialGlobal_*</c> プロパティを注入します。
    /// </para>
    /// </summary>
    public static class RadialMaterialConverter
    {
        private const string OmniOutputRoot = "Assets/Omni";
        // Shader差し替え後もUnityは未知の保存済み値を残すため、絶対world座標契約の
        // プロパティをcamera-relative版の材質へ持ち込ませない。
        private static readonly HashSet<string> RetiredRadialPropertyNames =
            new HashSet<string>(StringComparer.Ordinal)
            {
                "_RadialGlobal_CameraPos",
                "_RadialGlobal_CameraPosLo",
                "_RadialGlobal_PrevCameraPos",
                "_RadialGlobal_ObjectRelativeHi",
                "_RadialGlobal_ObjectRelativeLo",
                "_RadialGlobal_UseObjectRelative",
                "_RadialGlobal_RigidAnchorWS",
                "_RadialGlobal_RigidAnchorLog2Scale",
                "_RadialGlobal_NearClip",
            };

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
        public static void SaveGuidManifest() => OmniGuidManifest.SaveIfDirty();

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

            string srcPath = AssetDatabase.GetAssetPath(material);
            if (string.IsNullOrEmpty(srcPath)) return null;
            if (ShouldSkip(srcPath)) return null;

            string dstPath = GetOmniMaterialOutputPath(material);
            EnsureDirectoryExists(dstPath);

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
                // Assets/Omni/Generated/ が削除された後の再生成でも同じGUIDが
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

            Shader targetShader = ResolveRadialShader(material.shader);
            if (targetShader != null && !radialMat.isVariant)
            {
                radialMat.shader = targetShader;
            }
            else if (targetShader == null && !radialMat.isVariant)
            {
                // 放射シェーダーがまだ生成されていない → 元のままコピー
                // シェーダー生成後に再生成すれば自動で差し替わる
                Debug.Log(OmniL10n.Tr("[RadialConverter] Radial shader not yet generated: {0} -> copied as the original shader", material.shader?.name));
            }

            // LitShader 等の ShaderGUI は、どのテクスチャスロットが埋まっているかに応じて
            // _NORMALMAP / _METALLICSPECGLOSSMAP / _EMISSION 等のキーワードを自動管理するが、
            // スクリプトからの生成ではその処理が一切走らない。ラッパー側は元シェーダーと
            // 同じキーワード名を使うよう設計されているため、元マテリアルのキーワード状態を
            // そのまま転写すれば、インスペクターを一度も開かなくても正しい見た目
            // （マテリアルプレビュー含む）になる。
            radialMat.shaderKeywords = material.shaderKeywords;
            PruneRetiredRadialProperties(radialMat);

            EditorUtility.SetDirty(radialMat);
            AssetDatabase.SaveAssetIfDirty(radialMat);

            return radialMat;
        }

        /// <summary>
        /// 廃止済みabsolute-world Radial schemaの保存値を除去します。
        /// <see cref="Material.CopyPropertiesFromMaterial"/> は未知の値も保持するため、
        /// Shaderを差し替えるだけでは旧値が残ります。
        /// </summary>
        private static void PruneRetiredRadialProperties(Material material)
        {
            if (material == null) return;

            var serialized = new SerializedObject(material);
            SerializedProperty savedProperties = serialized.FindProperty("m_SavedProperties");
            if (savedProperties == null) return;

            int removed = 0;
            removed += PruneNamedProperties(savedProperties.FindPropertyRelative("m_TexEnvs"));
            removed += PruneNamedProperties(savedProperties.FindPropertyRelative("m_Ints"));
            removed += PruneNamedProperties(savedProperties.FindPropertyRelative("m_Floats"));
            removed += PruneNamedProperties(savedProperties.FindPropertyRelative("m_Colors"));

            if (removed <= 0) return;

            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(material);
        }

        private static int PruneNamedProperties(SerializedProperty properties)
        {
            if (properties == null || !properties.isArray) return 0;

            int removed = 0;
            for (int i = properties.arraySize - 1; i >= 0; i--)
            {
                SerializedProperty entry = properties.GetArrayElementAtIndex(i);
                SerializedProperty name = entry.FindPropertyRelative("first");
                if (name == null || name.propertyType != SerializedPropertyType.String ||
                    !RetiredRadialPropertyNames.Contains(name.stringValue))
                {
                    continue;
                }

                properties.DeleteArrayElementAtIndex(i);
                removed++;
            }

            return removed;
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
                generatedPath.StartsWith("Assets/Omni/Generated/", StringComparison.OrdinalIgnoreCase))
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
            if (string.IsNullOrEmpty(shaderGraphPath) ||
                !shaderGraphPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (ShouldSkip(shaderGraphPath)) return null;

            string dstPath = GetOmniOutputPath(shaderGraphPath);
            EnsureDirectoryExists(dstPath);

            string fullSrcPath = UnityAssetPathResolver.GetFullPath(shaderGraphPath);
            string fullDstPath = Path.GetFullPath(dstPath);

            try
            {
                // Generator経路と同じcanonical injectorを必ず通す。
                File.Copy(fullSrcPath, fullDstPath, overwrite: true);
                OmniShaderGraphInjector.InjectRadialWarp(dstPath);
                AssetDatabase.ImportAsset(dstPath, ImportAssetOptions.ForceUpdate);
                return dstPath;
            }
            catch (Exception ex)
            {
                // コピー失敗時はクリーンアップ
                if (File.Exists(fullDstPath))
                {
                    try { File.Delete(fullDstPath); } catch { /* ignore */ }
                }

                Debug.LogError(OmniL10n.Tr("[RadialConverter] ShaderGraph conversion failed: {0}\n{1}", shaderGraphPath, ex));
                return null;
            }
        }

        /// <summary>
        /// マテリアルのシェーダーに対応する Radial 版シェーダーを解決します。
        /// <para>
        /// 解決は<b>元アセットパス由来の一意な出力先</b>（<see cref="GetOmniOutputPath"/>）のみで行います。
        /// <c>Shader.Find(名前)</c> は生成物どうしの名前衝突（例: <c>Lit</c> と <c>Particles/Lit</c> が
        /// どちらも内部名 <c>Lit</c> になり <c>Omni/Radial/Lit</c> を取り合う）に弱いため使いません。
        /// </para>
        /// <para>
        /// URP 標準 Lit 系を <c>RadialGlobalLit.shader</c> のコピーへ差し替える特別扱いは廃止しました。
        /// あれは SimpleLit / BakedLit / ComplexLit を一律 Lit の見た目へ潰してしまうためです。
        /// 現在は全シェーダーが「原文を複製して頂点フックだけ注入する」共通経路を通ります。
        /// </para>
        /// </summary>
        private static Shader ResolveRadialShader(Shader srcShader)
        {
            if (srcShader == null) return null;

            string srcPath = AssetDatabase.GetAssetPath(srcShader);
            if (string.IsNullOrEmpty(srcPath)) return null;

            // StencilOnly だけは手書きの Radial 版を用意してある
            if (Path.GetFileNameWithoutExtension(srcPath)
                    .Equals("StencilOnly", StringComparison.OrdinalIgnoreCase))
            {
                var stencilShader = AssetDatabase.LoadAssetAtPath<Shader>(
                    "Assets/Omni/Runtime/Sharders/RadialStencilOnly.shader");
                if (stencilShader != null) return stencilShader;
            }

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
        /// <c>Assets/Omni/Generated/</c> 配下のパスは変換対象外です（自分自身の出力先のため）。
        /// </summary>
        public static bool ShouldSkip(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath))
            {
                return false;
            }

            return assetPath.StartsWith(
                    OmniOutputRoot + "/Generated/", StringComparison.OrdinalIgnoreCase) ||
                assetPath.StartsWith(
                    OmniOutputRoot + "/Runtime/Sharders/", StringComparison.OrdinalIgnoreCase) ||
                assetPath.StartsWith(
                    OmniOutputRoot + "/Editor/Sharders/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// ソースパスから Omni 出力先パスを生成します。
        /// <para>
        /// <c>Packages/X</c> → <c>Assets/Omni/Generated/Packages/X</c><br/>
        /// <c>Assets/X.mat</c> → <c>Assets/Omni/Generated/Project/X.mat</c><br/>
        /// <c>Assets/X.shader</c> / <c>.shadergraph</c> → <c>Assets/Omni/Generated/User/X.*</c>
        /// </para>
        /// </summary>
        public static string GetOmniOutputPath(string srcPath)
        {
            string ext = Path.GetExtension(srcPath);

            if (srcPath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
            {
                string subFolder = IsShaderFile(ext) ? "User" : "Packages";
                return OmniOutputRoot + "/Generated/" + subFolder + "/" +
                    srcPath.Substring("Packages/".Length);
            }

            if (srcPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
            {
                string subFolder = IsShaderFile(ext) ? "User" : "Project";
                return OmniOutputRoot + "/Generated/" + subFolder + "/" +
                    srcPath.Substring("Assets/".Length);
            }

            string name = Path.GetFileName(srcPath);
            return OmniOutputRoot + "/Generated/" + name;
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
