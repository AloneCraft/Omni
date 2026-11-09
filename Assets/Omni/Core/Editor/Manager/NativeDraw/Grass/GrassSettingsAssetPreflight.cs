using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    internal static class GrassSettingsAssetPreflight
    {
        internal static void Validate(string path, HashSet<ScriptableObject> selected)
        {
            var objects = AssetDatabase.LoadAllAssetsAtPath(path);
            if (objects == null || objects.Length == 0 || objects.Any(item => item == null ||
                !EditorUtility.IsPersistent(item) || EditorUtility.IsDirty(item)))
                throw new InvalidOperationException("Grass Settings asset contains unavailable or unsaved objects.");
            var types = new HashSet<Type>(selected.Select(item => item.GetType()));
            var found = objects.OfType<ScriptableObject>().Where(item => types.Contains(item.GetType())).ToArray();
            if (found.Length != selected.Count || !selected.SetEquals(found))
                throw new InvalidOperationException("Grass Settings asset includes an unselected or missing Settings object.");
        }
    }
}
