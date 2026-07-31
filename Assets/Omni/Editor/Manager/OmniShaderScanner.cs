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
        URPLit,
        URPSimpleLit,
        URPBakedLit,
        URPComplexLit,
        Other,
    }

    public enum ShaderStatus
    {
        NotGenerated,
        Generated,
        Skipped,
        URPNotNeeded,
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
        private static readonly HashSet<string> s_URPShaders = new(StringComparer.OrdinalIgnoreCase)
        {
            "Universal Render Pipeline/Lit",
            "Universal Render Pipeline/Simple Lit",
            "Universal Render Pipeline/Baked Lit",
            "Universal Render Pipeline/Complex Lit",
        };

        public static List<ShaderEntry> Scan(string folder)
        {
            var entries = new List<ShaderEntry>();
            string[] guids = AssetDatabase.FindAssets("t:Shader", new[] { folder });

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) &&
                    !path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (Omni.Converter.RadialMaterialConverter.ShouldSkip(path)) continue;

                var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
                string shaderName = shader != null ? shader.name : "";
                ShaderKind kind = Classify(shaderName, path);

                string omniPath = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(path);
                bool omniExists = File.Exists(Path.GetFullPath(omniPath));

                ShaderStatus status;
                if (kind == ShaderKind.URPLit || kind == ShaderKind.URPSimpleLit ||
                    kind == ShaderKind.URPBakedLit || kind == ShaderKind.URPComplexLit)
                {
                    status = ShaderStatus.URPNotNeeded;
                }
                else if (omniExists)
                {
                    status = ShaderStatus.Generated;
                }
                else
                {
                    status = ShaderStatus.NotGenerated;
                }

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

                var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
                string shaderName = shader != null ? shader.name : "";
                ShaderKind kind = Classify(shaderName, path);

                string omniPath = Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(path);
                bool omniExists = File.Exists(Path.GetFullPath(omniPath));

                ShaderStatus status = omniExists ? ShaderStatus.Generated
                    : (kind == ShaderKind.URPLit || kind == ShaderKind.URPSimpleLit ||
                       kind == ShaderKind.URPBakedLit || kind == ShaderKind.URPComplexLit)
                        ? ShaderStatus.URPNotNeeded
                        : ShaderStatus.NotGenerated;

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

        private static ShaderKind Classify(string shaderName, string path)
        {
            if (path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                return ShaderKind.ShaderGraph;

            if (shaderName == "Universal Render Pipeline/Lit") return ShaderKind.URPLit;
            if (shaderName == "Universal Render Pipeline/Simple Lit") return ShaderKind.URPSimpleLit;
            if (shaderName == "Universal Render Pipeline/Baked Lit") return ShaderKind.URPBakedLit;
            if (shaderName == "Universal Render Pipeline/Complex Lit") return ShaderKind.URPComplexLit;

            return ShaderKind.HandWritten;
        }
    }
}
