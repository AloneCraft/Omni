using System;
using System.Collections.Generic;
using System.Linq;
using Omni.NativeDraw.Generation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    /// <summary>ロード中オブジェクトの直列化参照を検査する。static やネイティブ内部の参照は対象外。</summary>
    internal static class GrassLoadedReferenceCheck
    {
        internal static void RequireClear(GrassIndirectPlan plan)
        {
            if (plan == null || plan.Data == null || plan.Data.Changes == null)
                throw new InvalidOperationException("Grass installation manifest is unavailable.");
            RequireNoActiveBindings(plan);
            var owned = new HashSet<string>(plan.Data.Changes.Select(change => change.Path), StringComparer.OrdinalIgnoreCase);
            var generated = new HashSet<string>(plan.Data.Changes.Where(change => !change.Existed &&
                !change.Path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)).Select(change => change.Path), StringComparer.OrdinalIgnoreCase);
            var objects = new List<Object>();
            objects.AddRange(EnumerateLoadedComponents());
            // SetDirty を伴わない変更もあるため、ロード中の全 ScriptableObject を確認する。
            // 保存済みの依存関係検査は、この呼出しより前に必ず行う。
            foreach (var asset in Resources.FindObjectsOfTypeAll<ScriptableObject>())
                if (RequiresLoadedInspection(asset)) objects.Add(asset);
            foreach (var material in Resources.FindObjectsOfTypeAll<Material>())
                if (material != null) objects.Add(material);
            var generatedIds = CollectGeneratedIds(generated);
            RequireClear(objects, owned, generated, AssetDatabase.GetAssetPath, generatedIds, CollectGeneratedGuids(generated));
        }

        private static void RequireNoActiveBindings(GrassIndirectPlan plan)
        {
            GrassCompiledSourceEvidence.Require(plan);
            var types = UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies()
                .Select(assembly => assembly.GetType("Omni.Generated.GrassIndirect.DrawResources", false, false))
                .Where(type => type != null).ToArray();
            if (types.Length != 1) throw new InvalidOperationException("Grass draw binding type is missing or ambiguous.");
            var field = types[0].GetField("bindings", System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly);
            if (field == null || !(field.GetValue(null) is System.Collections.ICollection bindings))
                throw new InvalidOperationException("Grass draw bindings cannot be inspected.");
            if (bindings.Count != 0) throw new InvalidOperationException("Grass draw bindings are still active.");
        }

        internal static ISet<ulong> CollectGeneratedIds(IEnumerable<string> paths)
        {
            var result = new HashSet<ulong>();
            foreach (string path in paths)
            {
                var items = AssetDatabase.LoadAllAssetsAtPath(path);
                if (items == null || items.Length == 0 || items.Any(item => item == null || !item.GetEntityId().IsValid()))
                    throw new InvalidOperationException("Generated asset inventory incomplete: " + path);
                foreach (var item in items) result.Add(EntityId.ToULong(item.GetEntityId()));
            }
            return result;
        }
        internal static ISet<string> CollectGeneratedGuids(IEnumerable<string> paths)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in paths)
            {
                string guid = AssetDatabase.AssetPathToGUID(path);
                if (string.IsNullOrEmpty(guid)) throw new InvalidOperationException("Generated asset GUID unavailable: " + path);
                result.Add(guid);
            }
            return result;
        }
        internal static bool RequiresLoadedInspection(ScriptableObject asset) =>
            asset != null;

        internal static IEnumerable<Component> EnumerateLoadedComponents() =>
            Resources.FindObjectsOfTypeAll<Component>().Where(component => component != null &&
                (EditorUtility.IsPersistent(component) ||
                    (component.gameObject.scene.IsValid() && component.gameObject.scene.isLoaded)));

        internal static void RequireClear(IEnumerable<Object> objects, ISet<string> owned, ISet<string> generated, Func<Object, string> pathOf, ISet<ulong> generatedIds = null, ISet<string> generatedGuids = null)
        {
            if (objects == null || owned == null || generated == null || pathOf == null)
                throw new ArgumentNullException("Grass loaded-reference input is unavailable.");
            foreach (var owner in objects)
            {
                if (owner == null) continue;
                string ownerPath = pathOf(owner) ?? string.Empty;
                if (owned.Contains(ownerPath)) continue;
                using (var serialized = new SerializedObject(owner))
                {
                    var property = serialized.GetIterator();
                    while (property.Next(true))
                    {
                        if (property.propertyType == SerializedPropertyType.ExposedReference)
                            throw new InvalidOperationException("A loaded exposed reference cannot be verified: " + owner.name + "." + property.propertyPath);
                        if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                        Object target = property.objectReferenceValue;
                        if (target == null)
                        {
                            if (property.objectReferenceEntityIdValue.IsValid() && (generatedIds == null || generatedGuids == null || !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(property.objectReferenceEntityIdValue, out string unresolvedGuid, out long unresolvedFile) || string.IsNullOrEmpty(unresolvedGuid) || generatedGuids.Contains(unresolvedGuid) || generatedIds.Contains(EntityId.ToULong(property.objectReferenceEntityIdValue))))
                                throw new InvalidOperationException("A loaded reference is unresolved: " + owner.name + "." + property.propertyPath);
                            continue;
                        }
                        string targetPath = pathOf(target) ?? string.Empty;
                        if (generated.Contains(targetPath))
                            throw new InvalidOperationException("A loaded object references generated Grass data: " + owner.name + "." + property.propertyPath + " -> " + targetPath);
                    }
                }
            }
        }
    }
}
