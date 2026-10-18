using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// 旧配置 <c>Assets/Radial/User/&lt;パッケージ名&gt;/…</c> の Shader・Shader Graph（とその <c>*_Materials</c>）を、
    /// 現在の規則 <c>Assets/Radial/Packages/&lt;パッケージ名&gt;/…</c>（<see cref="RadialMaterialConverter.GetOmniOutputPath"/>）へ
    /// <b>移動</b>します。
    /// </summary>
    /// <remarks>
    /// 再生成ではなく移動にするのは、GUID を保つためです。再生成すると、旧ファイルの .meta と GUID 台帳の記録が同じ GUID を
    /// 持ったまま二重になり、Material や Scene の参照も壊れます。移動した分は <see cref="OmniGuidManifest.RenameEntry"/> で
    /// 台帳の記録も付け替えます。
    /// 旧配置かどうかは「User 直下のフォルダ名が <c>Packages/</c> にあるパッケージ名で、同名の <c>Assets/</c> フォルダが無い」で決めます。
    /// </remarks>
    public static class OmniRadialOutputMigration
    {
        /// <summary>移行の結果です。</summary>
        public readonly struct Result
        {
            internal Result(int moved, int failed, int manifestRenamed)
            {
                Moved = moved;
                Failed = failed;
                ManifestRenamed = manifestRenamed;
            }

            /// <summary>移動した資産の数。</summary>
            public int Moved { get; }

            /// <summary>移動に失敗した資産の数（元の場所に残しています）。</summary>
            public int Failed { get; }

            /// <summary>台帳の記録を付け替えた数。</summary>
            public int ManifestRenamed { get; }
        }

        /// <summary>
        /// 旧配置のパスを新配置のパスへ写します。旧配置でなければ false です（フォルダの実在は見ません）。
        /// </summary>
        internal static bool TryMapLegacyPath(string legacyPath, Func<string, bool> isPackageFolder,
            Func<string, bool> isAssetsFolder, out string newPath)
        {
            newPath = null;
            string prefix = OmniGeneratedAssetPaths.UserShaderRoot + "/";
            if (string.IsNullOrEmpty(legacyPath) || !legacyPath.StartsWith(prefix, StringComparison.Ordinal))
            {
                return false;
            }

            string rest = legacyPath.Substring(prefix.Length);
            int slash = rest.IndexOf('/');
            if (slash <= 0)
            {
                return false;
            }

            string first = rest.Substring(0, slash);
            if (!isPackageFolder(first) || isAssetsFolder(first))
            {
                return false;
            }

            newPath = OmniGeneratedAssetPaths.PackagesRoot + "/" + rest;
            return true;
        }

        private static bool s_Checked;

        /// <summary>
        /// 切替・ビルド準備の入口から呼びます。ドメインごとに 1 回だけ旧配置を調べ、あれば <see cref="Migrate"/> します。
        /// 結果を 1 行のログに残します（移す物が無いときは何も出しません）。
        /// </summary>
        public static void EnsureMigrated()
        {
            if (s_Checked)
            {
                return;
            }

            s_Checked = true;
            if (!IsMigrationNeeded())
            {
                return;
            }

            Result result = Migrate();
            string message = "[OmniMigration] Moved legacy package outputs from " + OmniGeneratedAssetPaths.UserShaderRoot +
                " to " + OmniGeneratedAssetPaths.PackagesRoot + ": moved=" + result.Moved +
                " failed=" + result.Failed + " manifestRenamed=" + result.ManifestRenamed;
            if (result.Failed > 0) Debug.LogWarning(message);
            else Debug.Log(message);
        }

        /// <summary>旧配置の資産が残っているか（移行が必要か）を返します。</summary>
        public static bool IsMigrationNeeded()
        {
            return EnumerateLegacyFolders().Count > 0;
        }

        /// <summary>旧配置の資産を新配置へ移動し、台帳を付け替えます。移す物がなければ何もしません。</summary>
        public static Result Migrate()
        {
            List<string> folders = EnumerateLegacyFolders();
            if (folders.Count == 0)
            {
                return new Result(0, 0, 0);
            }

            int moved = 0, failed = 0, renamed = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string folder in folders)
                {
                    foreach (string guid in AssetDatabase.FindAssets(string.Empty, new[] { folder }))
                    {
                        string oldPath = AssetDatabase.GUIDToAssetPath(guid);
                        if (string.IsNullOrEmpty(oldPath) || AssetDatabase.IsValidFolder(oldPath))
                        {
                            continue;
                        }

                        if (!TryMapLegacyPath(oldPath, IsPackageFolder, IsAssetsFolder, out string newPath))
                        {
                            continue;
                        }

                        if (File.Exists(newPath))
                        {
                            // 新しい場所に既に別の実体がある。取り違えないよう旧物は触らない。
                            failed++;
                            continue;
                        }

                        EnsureFolder(Path.GetDirectoryName(newPath)?.Replace('\\', '/'));
                        string error = AssetDatabase.MoveAsset(oldPath, newPath);
                        if (!string.IsNullOrEmpty(error))
                        {
                            Debug.LogWarning("[OmniMigration] " + oldPath + " -> " + newPath + ": " + error);
                            failed++;
                            continue;
                        }

                        moved++;
                        if (OmniGuidManifest.RenameEntry(oldPath, newPath))
                        {
                            renamed++;
                        }
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            foreach (string folder in folders)
            {
                DeleteIfEmpty(folder);
            }

            OmniGuidManifest.SaveIfDirty(OmniGuidManifest.SaveIntent.BestEffortMetadata);
            return new Result(moved, failed, renamed);
        }

        private static List<string> EnumerateLegacyFolders()
        {
            var result = new List<string>();
            string root = OmniGeneratedAssetPaths.UserShaderRoot;
            if (!AssetDatabase.IsValidFolder(root))
            {
                return result;
            }

            foreach (string folder in AssetDatabase.GetSubFolders(root))
            {
                string name = Path.GetFileName(folder);
                if (IsPackageFolder(name) && !IsAssetsFolder(name))
                {
                    result.Add(folder);
                }
            }

            return result;
        }

        private static bool IsPackageFolder(string name) => AssetDatabase.IsValidFolder("Packages/" + name);

        private static bool IsAssetsFolder(string name) => AssetDatabase.IsValidFolder("Assets/" + name);

        private static void EnsureFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder))
            {
                return;
            }

            string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        private static void DeleteIfEmpty(string folder)
        {
            if (!AssetDatabase.IsValidFolder(folder))
            {
                return;
            }

            foreach (string guid in AssetDatabase.FindAssets(string.Empty, new[] { folder }))
            {
                if (!AssetDatabase.IsValidFolder(AssetDatabase.GUIDToAssetPath(guid)))
                {
                    return;
                }
            }

            AssetDatabase.DeleteAsset(folder);
        }
    }
}
