using System.Collections.Generic;
using System.Linq;
using Omni.NativeDraw.Generation;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    /// <summary>現在読み込まれた Editor と URP の実体で Grass 計画を準備する。</summary>
    internal static class GrassUnityConversionPreparation
    {
        internal static GrassIndirectPlan Create(string projectRoot, string sourceRoot, string outputRoot,
            string dataRoot, IEnumerable<GrassEnvironmentSelection.Profile> qualifiedProfiles,
            out GrassUnityEnvironment.Observation environment)
        {
            environment = GrassUnityEnvironment.Observe();
            var profiles = qualifiedProfiles?.ToArray() ?? throw new System.ArgumentNullException(nameof(qualifiedProfiles));
            var profile = GrassEnvironmentSelection.SelectForEditor(profiles, environment.EditorVersion,
                environment.FullEditorVersion, environment.UrpVersion, environment.UrpContentSha256);
            return GrassConversionPreparation.Create(projectRoot, sourceRoot, outputRoot, dataRoot,
                new[] { profile }, environment.EditorVersion, environment.UrpVersion, environment.UrpContentSha256);
        }
    }
}
