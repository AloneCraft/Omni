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
    // Explicit preparation boundary. Automatic startup must wait until the matching generator and
    // restoration lifecycle are installed; otherwise a discovered Material could be misconverted.
    internal sealed class GrassProviderRegistration : IDisposable
    {
        private static readonly HashSet<string> ActiveRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly string root;
        private IDisposable registration;
        private readonly List<IDisposable> shaderRegistrations = new List<IDisposable>();

        internal static bool HasActiveRoot(string root) => ActiveRoots.Contains(root);

        private GrassProviderRegistration(string root, IDisposable registration)
        {
            this.root = root;
            this.registration = registration;
        }

        internal static GrassProviderRegistration Prepare(
            string root,
            IEnumerable<GrassEnvironmentSelection.Profile> profiles,
            string sourceProfile,
            IReadOnlyDictionary<string, string> sourceFingerprints,
            GrassIndirectPlan.Manifest installed, bool projectAssets = false, IReadOnlyList<ScriptableObject> projectSettings = null)
        {
            if (string.IsNullOrWhiteSpace(root)) throw new ArgumentException("Grass root is required.");
            if (ActiveRoots.Contains(root)) throw new InvalidOperationException("Grass source is already registered.");
            var environment = GrassUnityEnvironment.Resolve(profiles);
            if (!string.Equals(environment.Profile.Id, sourceProfile, StringComparison.Ordinal))
                throw new InvalidOperationException("Selected environment and Grass source profiles differ.");

            var binding = new GrassSceneSourceBinding(root, sourceProfile, sourceFingerprints, installed);
            IDisposable handle = OmniExternalMaterialSources.Register(projectAssets
                ? binding.CreateProjectMaterialSource(projectSettings) : binding.CreateMaterialSource());
            try
            {
                var result = new GrassProviderRegistration(root, handle);
                ActiveRoots.Add(root);
                AssemblyReloadEvents.beforeAssemblyReload += result.Dispose;
                return result;
            }
            catch
            {
                ActiveRoots.Remove(root);
                handle.Dispose();
                throw;
            }
        }

        /// <summary>生成物と参照を検証した後、同じ所有期間に Material と Shader の対応を公開する。</summary>
        internal static GrassProviderRegistration PrepareInstalled(
            string root, IEnumerable<GrassEnvironmentSelection.Profile> profiles, string sourceProfile,
            IReadOnlyDictionary<string, string> sourceFingerprints, GrassIndirectPlan.Manifest installed, bool projectAssets = false)
        {
            if (installed == null) throw new ArgumentNullException(nameof(installed));
            var plan = GrassIndirectPlan.FromManifest(installed);
            string project = Directory.GetParent(Application.dataPath).FullName;
            plan.ValidateInstalledState(project);
            var binding = new GrassSceneSourceBinding(root, sourceProfile, sourceFingerprints, installed);
            var bindings = projectAssets ? binding.EnumerateProjectBindings() : binding.CreateMaterialSource().EnumerateBindings();
            if (bindings.Count == 0)
                throw new InvalidOperationException("No verified Grass Settings were found for this source.");
            var targets = installed.Changes.Where(change => !change.Existed &&
                change.Path.EndsWith("/GrassBillboardIndirect.shader", StringComparison.Ordinal)).ToArray();
            if (targets.Length != 1) throw new InvalidOperationException("Grass generated Shader is missing or ambiguous.");
            var source = AssetDatabase.LoadAssetAtPath<Shader>(root + "/Shaders/GrassBillboardIndirect.shader");
            var target = AssetDatabase.LoadAssetAtPath<Shader>(targets[0].Path);
            if (source == null || target == null || !EditorUtility.IsPersistent(source) || !EditorUtility.IsPersistent(target))
                throw new InvalidOperationException("Grass source or generated Shader is unavailable.");
            var handles = new List<IDisposable>();
            try
            {
                foreach (Material material in bindings.Select(item => item.Material).Distinct())
                {
                    if (material.shader != source && material.shader != target)
                        throw new InvalidOperationException("Grass Material has an unrecognized Shader.");
                    handles.Add(OmniExternalShaderTargets.Register(material, source, target));
                }
                var result = Prepare(root, profiles, sourceProfile, sourceFingerprints, installed, projectAssets,
                    projectAssets ? bindings.Select(item => item.Settings).ToArray() : null);
                result.shaderRegistrations.AddRange(handles);
                return result;
            }
            catch
            {
                for (int i = handles.Count - 1; i >= 0; i--) handles[i].Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            if (registration == null) return;
            AssemblyReloadEvents.beforeAssemblyReload -= Dispose;
            registration.Dispose();
            registration = null;
            for (int i = shaderRegistrations.Count - 1; i >= 0; i--) shaderRegistrations[i].Dispose();
            shaderRegistrations.Clear();
            ActiveRoots.Remove(root);
        }
    }
}
