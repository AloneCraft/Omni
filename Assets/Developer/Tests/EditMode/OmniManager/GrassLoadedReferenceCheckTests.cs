using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Editor.Manager.NativeDraw.Grass;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    public sealed class GrassLoadedReferenceCheckTests
    {
        public sealed class Holder : ScriptableObject { public Object Reference; public Material TypedReference; }

        [Test]
        public void UnsavedPrefabComponentReferenceBlocksRemoval()
        {
            string id = Guid.NewGuid().ToString("N");
            string prefabPath = "Assets/OmniGrassPrefabReference_" + id + ".prefab";
            string generatedPath = "Assets/OmniGrassPrefabGenerated_" + id + ".asset";
            var root = new GameObject("Grass reference guard");
            try
            {
                root.AddComponent<MeshFilter>();
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                var mesh = new Mesh();
                AssetDatabase.CreateAsset(mesh, generatedPath);
                AssetDatabase.SaveAssets();

                var filter = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath).GetComponent<MeshFilter>();
                Assert.That(EditorUtility.IsPersistent(filter), Is.True);
                Assert.That(filter.gameObject.scene.IsValid() && filter.gameObject.scene.isLoaded, Is.False,
                    "A loaded prefab asset is outside the former scene-only scan.");
                Assert.That(AssetDatabase.GetAssetPath(filter), Is.EqualTo(prefabPath));
                byte[] savedPrefab = File.ReadAllBytes(prefabPath);
                using (var serialized = new SerializedObject(filter))
                {
                    serialized.FindProperty("m_Mesh").objectReferenceValue = mesh;
                    Assert.That(serialized.ApplyModifiedPropertiesWithoutUndo(), Is.True);
                }

                var owners = GrassLoadedReferenceCheck.EnumerateLoadedComponents().Where(component => component == filter).ToArray();
                Assert.That(owners, Has.Length.EqualTo(1));
                var owned = new HashSet<string>();
                var generated = new HashSet<string> { generatedPath };
                Assert.That(() => GrassLoadedReferenceCheck.RequireClear(owners, owned, generated, AssetDatabase.GetAssetPath),
                    Throws.TypeOf<InvalidOperationException>().With.Message.Contains(generatedPath));
                Assert.That(File.ReadAllBytes(prefabPath), Is.EqualTo(savedPrefab), "The prefab reference must remain unsaved.");

                filter.sharedMesh = null;
                Assert.DoesNotThrow(() => GrassLoadedReferenceCheck.RequireClear(owners, owned, generated, AssetDatabase.GetAssetPath));
            }
            finally
            {
                Object.DestroyImmediate(root);
                AssetDatabase.DeleteAsset(prefabPath);
                AssetDatabase.DeleteAsset(generatedPath);
            }
        }

        [Test]
        public void PersistentUnmarkedChangeMustStillBeInspected()
        {
            string path="Assets/ReferenceGuard_"+Guid.NewGuid().ToString("N")+".asset";
            string targetPath="Assets/GeneratedGuard_"+Guid.NewGuid().ToString("N")+".asset";
            var holder=ScriptableObject.CreateInstance<Holder>(); var target=ScriptableObject.CreateInstance<Holder>();
            try
            {
                UnityEditor.AssetDatabase.CreateAsset(holder,path); UnityEditor.AssetDatabase.CreateAsset(target,targetPath); UnityEditor.AssetDatabase.SaveAssets();
                holder.Reference=target;
                Assert.That(UnityEditor.EditorUtility.IsPersistent(holder),Is.True);
                Assert.That(UnityEditor.EditorUtility.IsDirty(holder),Is.False,"direct assignment should reproduce unmarked change");
                using (var serialized = new UnityEditor.SerializedObject(holder)) { var prop = serialized.FindProperty("Reference"); var generatedObjects = UnityEditor.AssetDatabase.LoadAllAssetsAtPath(targetPath); Assert.That(generatedObjects, Is.Not.Empty); Assert.That(prop.objectReferenceEntityIdValue.IsValid(), Is.True); Assert.That(prop.objectReferenceEntityIdValue, Is.EqualTo(target.GetEntityId()), "serialized reference entity must match actual generated object"); Assert.That(Array.Exists(generatedObjects, item => item != null && item.GetEntityId().Equals(prop.objectReferenceEntityIdValue)), Is.True, "asset inventory must contain the referenced entity"); }
                Assert.That(GrassLoadedReferenceCheck.RequiresLoadedInspection(holder),Is.True,"loaded in-memory reference must be inspected");
                var owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var generated = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { targetPath };
                string Resolve(Object value) => UnityEditor.AssetDatabase.GetAssetPath(value);
                Assert.That(() => GrassLoadedReferenceCheck.RequireClear(new Object[] { holder }, owned, generated, Resolve), Throws.TypeOf<InvalidOperationException>(), "unmarked live reference must prevent deletion");
            }
            finally { UnityEditor.AssetDatabase.DeleteAsset(path); UnityEditor.AssetDatabase.DeleteAsset(targetPath); }
        }

        [Test]
        public void UnresolvedGeneratedReferenceMustBlock()
        {
            string suffix = Guid.NewGuid().ToString("N");
            string shaderPath = "Assets/OmniReferenceGenerated_" + suffix + ".shader";
            string otherPath = "Assets/OmniReferenceOther_" + suffix + ".shader";
            string materialPath = "Assets/OmniReferenceMissing_" + suffix + ".mat";
            try
            {
                System.IO.File.WriteAllText(shaderPath, "Shader \"Hidden/OmniReferenceGenerated_" + suffix + "\" { SubShader { Pass {} } }");
                System.IO.File.WriteAllText(otherPath, "Shader \"Hidden/OmniReferenceOther_" + suffix + "\" { SubShader { Pass {} } }");
                UnityEditor.AssetDatabase.ImportAsset(shaderPath, UnityEditor.ImportAssetOptions.ForceUpdate);
                UnityEditor.AssetDatabase.ImportAsset(otherPath, UnityEditor.ImportAssetOptions.ForceUpdate);
                var shader = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
                Assert.That(shader, Is.Not.Null);
                var material = new Material(shader); UnityEditor.AssetDatabase.CreateAsset(material,materialPath); UnityEditor.AssetDatabase.SaveAssets();
                string original = System.IO.File.ReadAllText(materialPath); string guid = UnityEditor.AssetDatabase.AssetPathToGUID(shaderPath);
                string changed = System.Text.RegularExpressions.Regex.Replace(original, @"(?m)^  m_Shader:.*$", "  m_Shader: {fileID: 99999999, guid: " + guid + ", type: 3}");
                Assert.That(changed, Is.Not.EqualTo(original), "material text fixture required");
                System.IO.File.WriteAllText(materialPath, changed); UnityEditor.AssetDatabase.ImportAsset(materialPath, UnityEditor.ImportAssetOptions.ForceUpdate);
                material = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(materialPath);
                using (var serialized = new UnityEditor.SerializedObject(material))
                {
                    var property = serialized.FindProperty("m_Shader");
                    Assert.That(property.objectReferenceValue, Is.Null);
                    Assert.That(property.objectReferenceEntityIdValue.IsValid(), Is.True);
                }
                var generated = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { shaderPath };
                var ids = GrassLoadedReferenceCheck.CollectGeneratedIds(generated);
                Assert.That(() => GrassLoadedReferenceCheck.RequireClear(new Object[]{material}, new HashSet<string>(), generated, UnityEditor.AssetDatabase.GetAssetPath, ids, GrassLoadedReferenceCheck.CollectGeneratedGuids(generated)), Throws.TypeOf<InvalidOperationException>());
                var unrelated = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { otherPath };
                Assert.DoesNotThrow(() => GrassLoadedReferenceCheck.RequireClear(new Object[]{material}, new HashSet<string>(), unrelated, UnityEditor.AssetDatabase.GetAssetPath, GrassLoadedReferenceCheck.CollectGeneratedIds(unrelated), GrassLoadedReferenceCheck.CollectGeneratedGuids(unrelated)));
            }
            finally { UnityEditor.AssetDatabase.DeleteAsset(materialPath); UnityEditor.AssetDatabase.DeleteAsset(shaderPath); UnityEditor.AssetDatabase.DeleteAsset(otherPath); }
        }
        [Test]
        public void MissingGeneratedAssetBlocksReferenceInspection()
        {
            var missing = "Assets/Nonexistent_" + Guid.NewGuid().ToString("N") + ".asset";
            Assert.That(() => GrassLoadedReferenceCheck.CollectGeneratedIds(new[] { missing }), Throws.TypeOf<InvalidOperationException>());
        }
        [Test]
        public void ExternalLoadedReferenceBlocksButOwnedSourceDoesNot()
        {
            var holder=ScriptableObject.CreateInstance<Holder>(); var target=ScriptableObject.CreateInstance<Holder>();
            try
            {
                holder.Reference=target;
                var owned=new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Assets/Grass/Settings.asset" };
                var generated=new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Assets/Radial/Grass/Generated.asset" };
                string ownerPath="Assets/Other/Holder.asset";
                string Resolve(Object value) => value==target?"Assets/Radial/Grass/Generated.asset":value==holder?ownerPath:"";
                Assert.That(()=>GrassLoadedReferenceCheck.RequireClear(new Object[]{holder},owned,generated,Resolve),Throws.TypeOf<InvalidOperationException>());
                ownerPath="Assets/Grass/Settings.asset";
                Assert.DoesNotThrow(()=>GrassLoadedReferenceCheck.RequireClear(new Object[]{holder},owned,generated,Resolve));
                ownerPath="Assets/Other/Holder.asset"; holder.Reference=null;
                Assert.DoesNotThrow(()=>GrassLoadedReferenceCheck.RequireClear(new Object[]{holder},owned,generated,Resolve));
            }
            finally { Object.DestroyImmediate(holder); Object.DestroyImmediate(target); }
        }
    }
}
