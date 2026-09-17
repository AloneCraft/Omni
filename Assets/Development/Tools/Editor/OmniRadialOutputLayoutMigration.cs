using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Development
{
    /// <summary>
    /// 旧成果物ルートを、製品同梱用 <c>Assets/Omni/Radial</c> と
    /// 購入者プロジェクト用 <c>Assets/Radial</c> へGUIDを維持して移行します。
    /// </summary>
    internal static class OmniRadialOutputLayoutMigration
    {
        private const string LegacyProductRoot = "Assets/Omni/Generated";
        private const string LegacyUserRoot = "Assets/OmniUserData";
        private const string MenuPath =
            "Tools/Omni Development/Migrate Radial Output Layout";

        private static readonly (string Source, string Destination)[] s_Moves =
        {
            (LegacyProductRoot, OmniGeneratedAssetPaths.ProductRadialRoot),

            (LegacyUserRoot + "/Mappings", OmniGeneratedAssetPaths.UserDataRoot + "/Mappings"),
            (LegacyUserRoot + "/Resources", OmniGeneratedAssetPaths.UserDataRoot + "/Resources"),
            (LegacyUserRoot + "/Tests", OmniGeneratedAssetPaths.UserDataRoot + "/Tests"),
            (LegacyUserRoot + "/Generated.manifest.json", OmniGeneratedAssetPaths.GuidManifestPath),
        };

        /// <summary>Unity Editorのメニューから既存成果物を新しいRadialルートへ移行します。</summary>
        [MenuItem(MenuPath)]
        public static void RunFromMenu()
        {
            Debug.Log(Run());
        }

        /// <summary>
        /// 移動済み項目をスキップし、移動元と移動先が共存する場合はデータを上書きせず失敗します。
        /// </summary>
        public static string Run()
        {
            var moved = new List<string>();
            var skipped = new List<string>();
            var errors = new List<string>();
            MoveFolderContentsIfPresent(
                LegacyUserRoot + "/Generated",
                OmniGeneratedAssetPaths.GeneratedRoot,
                moved, skipped, errors);
            foreach ((string source, string destination) in s_Moves)
            {
                MoveIfPresent(source, destination, moved, skipped, errors);
            }

            if (errors.Count > 0)
            {
                throw new InvalidOperationException(
                    "Radial output layout migration failed:" + Environment.NewLine +
                    string.Join(Environment.NewLine, errors));
            }

            RewriteLegacyPathsInGuidManifest();
            RemoveEmptyLegacyRoot();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            return $"Radial output layout migrated: moved={moved.Count}, skipped={skipped.Count}";
        }

        private static void MoveIfPresent(
            string source,
            string destination,
            ICollection<string> moved,
            ICollection<string> skipped,
            ICollection<string> errors)
        {
            bool sourceExists = AssetExists(source);
            bool destinationExists = AssetExists(destination);
            if (!sourceExists)
            {
                skipped.Add(source);
                return;
            }

            if (destinationExists &&
                CanReplaceEmptyBrgDestination(source, destination))
            {
                if (!AssetDatabase.DeleteAsset(destination))
                {
                    errors.Add("Could not remove empty BRG migration destination: " + destination);
                    return;
                }
                destinationExists = false;
            }

            if (destinationExists)
            {
                errors.Add($"Both legacy and destination assets exist: {source} -> {destination}");
                return;
            }

            EnsureParentFolder(destination);
            string error = AssetDatabase.MoveAsset(source, destination);
            if (!string.IsNullOrEmpty(error))
            {
                errors.Add($"Could not move {source} -> {destination}: {error}");
                return;
            }

            moved.Add(destination);
        }

        /// <summary>
        /// 移行実行中に初期化された空のBRG manifestだけを、旧BRG成果物へ置き換え可能と判定します。
        /// 実際のMaterialまたはShaderが1件でもあればfalseとなり、通常の競合として停止します。
        /// </summary>
        private static bool CanReplaceEmptyBrgDestination(string source, string destination)
        {
            if (!string.Equals(source, LegacyUserRoot + "/Generated/BRG",
                    StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(destination, OmniGeneratedAssetPaths.GeneratedRoot + "/BRG",
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string destinationFullPath = Path.GetFullPath(destination);
            string[] contentFiles = Directory.GetFiles(
                    destinationFullPath, "*", SearchOption.AllDirectories)
                .Where(path => !path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (contentFiles.Length != 1 ||
                !contentFiles[0].EndsWith("RadialBrgMaterialManifest.asset",
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return File.ReadAllText(contentFiles[0]).IndexOf(
                "m_Entries: []", StringComparison.Ordinal) >= 0;
        }

        private static void MoveFolderContentsIfPresent(
            string sourceFolder,
            string destinationFolder,
            ICollection<string> moved,
            ICollection<string> skipped,
            ICollection<string> errors)
        {
            if (!AssetDatabase.IsValidFolder(sourceFolder))
            {
                skipped.Add(sourceFolder);
                return;
            }

            EnsureParentFolder(destinationFolder + "/placeholder.asset");
            string sourceFullPath = Path.GetFullPath(sourceFolder);
            string[] entries = Directory.EnumerateFileSystemEntries(sourceFullPath)
                .Where(path => !path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            foreach (string entry in entries)
            {
                string name = Path.GetFileName(entry);
                MoveIfPresent(
                    sourceFolder + "/" + name,
                    destinationFolder + "/" + name,
                    moved,
                    skipped,
                    errors);
            }

            if (errors.Count == 0)
            {
                RemoveEmptyFolder(sourceFolder);
            }
        }

        private static bool AssetExists(string path)
        {
            return AssetDatabase.IsValidFolder(path) || File.Exists(Path.GetFullPath(path));
        }

        private static void EnsureParentFolder(string assetPath)
        {
            string parent = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            if (string.IsNullOrEmpty(parent) || AssetDatabase.IsValidFolder(parent))
            {
                return;
            }

            EnsureParentFolder(parent);
            string folderName = Path.GetFileName(parent);
            string parentOfParent = Path.GetDirectoryName(parent)?.Replace('\\', '/');
            if (!AssetDatabase.IsValidFolder(parentOfParent))
            {
                throw new InvalidOperationException("Missing Unity asset parent: " + parentOfParent);
            }

            string guid = AssetDatabase.CreateFolder(parentOfParent, folderName);
            if (string.IsNullOrEmpty(guid))
            {
                throw new InvalidOperationException("Could not create Unity asset folder: " + parent);
            }
        }

        private static void RewriteLegacyPathsInGuidManifest()
        {
            string path = OmniGeneratedAssetPaths.GuidManifestPath;
            if (!File.Exists(Path.GetFullPath(path)))
            {
                return;
            }

            string original = File.ReadAllText(Path.GetFullPath(path));
            string updated = original.Replace(
                LegacyUserRoot + "/Generated/",
                OmniGeneratedAssetPaths.GeneratedRoot + "/");
            if (string.Equals(original, updated, StringComparison.Ordinal))
            {
                return;
            }

            File.WriteAllText(Path.GetFullPath(path), updated, new System.Text.UTF8Encoding(false));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        }

        private static void RemoveEmptyFolder(string assetPath)
        {
            if (!AssetDatabase.IsValidFolder(assetPath))
            {
                return;
            }

            string fullPath = Path.GetFullPath(assetPath);
            if (Directory.EnumerateFileSystemEntries(fullPath)
                .Any(entry => !entry.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            AssetDatabase.DeleteAsset(assetPath);
        }

        private static void RemoveEmptyLegacyRoot()
        {
            if (!AssetDatabase.IsValidFolder(LegacyUserRoot))
            {
                return;
            }

            string fullPath = Path.GetFullPath(LegacyUserRoot);
            foreach (string entry in Directory.EnumerateFileSystemEntries(fullPath))
            {
                if (!entry.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            AssetDatabase.DeleteAsset(LegacyUserRoot);
        }
    }
}