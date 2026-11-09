using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.NativeDraw.Generation;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    /// <summary>実環境と配布 source を照合し、副作用のない Grass 変換計画を作る。</summary>
    internal static class GrassConversionPreparation
    {
        internal static GrassIndirectPlan Create(string projectRoot, string sourceRoot, string outputRoot,
            string dataRoot, IEnumerable<GrassEnvironmentSelection.Profile> profiles,
            string editorVersion, string urpVersion, string urpContentSha256)
        {
            var profile = GrassEnvironmentSelection.Select(profiles, editorVersion, urpVersion, urpContentSha256);
            string id = profile.Id;
            foreach (char value in id)
                if (!((value >= 'a' && value <= 'z') || (value >= '0' && value <= '9') || value == '.' || value == '-'))
                    throw new InvalidOperationException("Grass profile ID is unsafe for template lookup.");
            if (id == "." || id == "..") throw new InvalidOperationException("Grass profile ID is unsafe for template lookup.");

            var fingerprints = GrassSourceProfileCatalog.Load(Path.Combine(dataRoot, "source-profiles.json"), id);
            var inputs = GrassIndirectPlan.ReadSourceInventory(projectRoot, sourceRoot);
            var templates = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string name in new[] { "DrawResources.cs", "GrassWorldClip.hlsl", "GrassPhysicalDepth.hlsl" })
            {
                string path = Path.Combine(dataRoot, "Templates", id, name + ".template");
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > 1024 * 1024 || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Grass template is missing, too large, or a reparse point: " + name);
                templates.Add(name, File.ReadAllText(path, new UTF8Encoding(false, true)));
            }
            return GrassIndirectPlan.Build(sourceRoot, outputRoot, id, fingerprints, inputs, templates);
        }
    }
}
