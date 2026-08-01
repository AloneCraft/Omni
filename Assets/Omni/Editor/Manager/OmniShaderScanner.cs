using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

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
    }

    public class ShaderEntry
    {
        public string SourcePath;
        public string OmniPath;
        public ShaderKind Kind;
        public ShaderStatus Status;
        public bool OmniExists;
        public int SceneUsageCount;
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
                ShaderStatus status = omniExists ? ShaderStatus.Generated : ShaderStatus.NotGenerated;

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
            var usedPaths = new HashSet<string>();
            var renderers = Object.FindObjectsByType<Renderer>();

            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null) continue;
                var mats = renderers[i].sharedMaterials;
                for (int j = 0; j < mats.Length; j++)
                {
                    if (mats[j] == null || mats[j].shader == null) continue;
                    string p = AssetDatabase.GetAssetPath(mats[j].shader);
                    if (!string.IsNullOrEmpty(p)) usedPaths.Add(p);
                }
            }

            var entries = new List<ShaderEntry>();
            foreach (string path in usedPaths)
            {
                if (Omni.Converter.RadialMaterialConverter.ShouldSkip(path)) continue;
                if (!path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) &&
                    !path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                    continue;

                ShaderKind kind = Classify(path);

                string omniPath = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(path);
                bool omniExists = File.Exists(Path.GetFullPath(omniPath));
                ShaderStatus status = omniExists ? ShaderStatus.Generated : ShaderStatus.NotGenerated;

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

        private static ShaderKind Classify(string path)
        {
            if (path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                return ShaderKind.ShaderGraph;
            return ShaderKind.HandWritten;
        }
    }
}
