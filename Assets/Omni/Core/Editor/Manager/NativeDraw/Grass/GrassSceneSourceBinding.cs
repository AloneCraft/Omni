using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Omni.Converter;
using Omni.NativeDraw.Generation;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    // This is a source-identity boundary, not an assertion that an Editor/URP pair is supported.
    internal sealed class GrassSceneSourceBinding
    {
        private readonly string root;
        private readonly string profile;
        private readonly IReadOnlyDictionary<string, string> expected;
        private readonly GrassIndirectPlan.Manifest installed;

        internal GrassSceneSourceBinding(string assetRoot, string profile,
            IReadOnlyDictionary<string, string> expected, GrassIndirectPlan.Manifest installed)
        {
            if (string.IsNullOrEmpty(assetRoot) || !assetRoot.StartsWith("Assets/", StringComparison.Ordinal) ||
                assetRoot.Contains("\\") || assetRoot.Contains(":"))
                throw new ArgumentException("Grass source must be a project Assets path.");
            foreach (string part in assetRoot.Split('/'))
                if (part.Length == 0 || part == "." || part == "..")
                    throw new ArgumentException("Unsafe Grass source path.");
            this.root = assetRoot;
            this.profile = profile;
            this.expected = expected ?? throw new ArgumentNullException(nameof(expected));
            this.installed = installed;
        }

        internal GrassSceneMaterialSource CreateMaterialSource() =>
            new GrassSceneMaterialSource(IsCandidate, VerifyController, VerifySettings);

        /// <summary>Project Assets の対象 Settings を、この source の認証規則で検証する。</summary>
        internal IReadOnlyList<GrassSceneMaterialSource.Binding> EnumerateProjectBindings() =>
            CreateMaterialSource().EnumerateProjectBindings(GrassSceneProviderBatch.DiscoverProjectSettings(root));

        internal IOmniExternalMaterialSource CreateProjectMaterialSource(IReadOnlyList<ScriptableObject> settings = null) =>
            new ProjectSource(this, settings ?? GrassSceneProviderBatch.DiscoverProjectSettings(root));

        private sealed class ProjectSource : IOmniExternalMaterialSource
        {
            private readonly GrassSceneSourceBinding binding;
            private readonly ScriptableObject[] settings;
            internal ProjectSource(GrassSceneSourceBinding binding, IReadOnlyList<ScriptableObject> settings)
            {
                this.binding = binding;
                this.settings = settings.ToArray();
            }
            public IEnumerable<Material> EnumerateMaterials()
            {
                var current = GrassSceneProviderBatch.DiscoverProjectSettings(binding.root);
                if (current.Count != settings.Length || !new HashSet<ScriptableObject>(current).SetEquals(settings))
                    throw new InvalidOperationException("Grass project Settings changed after registration; prepare again.");
                return binding.CreateMaterialSource().EnumerateProjectBindings(settings)
                    .Select(item => item.Material).Distinct().ToArray();
            }
        }

        private bool IsCandidate(MonoBehaviour component)
        {
            var script = MonoScript.FromMonoBehaviour(component);
            string path = AssetDatabase.GetAssetPath(script);
            if (path == root + "/Scripts/GrassInstancerController.cs") return true;
            // 他の検証済み root の同型は、その root の供給元が処理する。
            if (component.GetType().FullName == "Acetix.Grass.GrassInstancerController" &&
                path.EndsWith("/Scripts/GrassInstancerController.cs", StringComparison.Ordinal)) return false;
            return component.GetType().FullName == "Acetix.Grass.GrassInstancerController";
        }

        private bool VerifyController(MonoBehaviour component)
        {
            var script = MonoScript.FromMonoBehaviour(component);
            if (component.GetType().FullName != "Acetix.Grass.GrassInstancerController" ||
                AssetDatabase.GetAssetPath(script) != root + "/Scripts/GrassInstancerController.cs")
                return false;
            ValidateInventory();
            return true;
        }

        private bool VerifySettings(ScriptableObject settings)
        {
            var script = MonoScript.FromScriptableObject(settings);
            if (settings.GetType().FullName != "Acetix.Grass.GrassInstancerSettings" ||
                AssetDatabase.GetAssetPath(script) != root + "/Scripts/GrassInstancerSettings.cs")
                return false;
            ValidateInventory();
            return true;
        }

        private void ValidateInventory()
        {
            string project = Directory.GetParent(Application.dataPath).FullName;
            var actual = GrassIndirectPlan.ReadSourceInventory(project, root);
            GrassSourceIdentity.Validate(root, profile, expected, actual, installed);
            // source だけでなく、既に記録された生成物と参照変更も同じ導入状態であることを確認する。
            if (installed != null) GrassIndirectPlan.FromManifest(installed).ValidateInstalledState(project);
        }
    }
}
