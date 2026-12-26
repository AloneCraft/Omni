using System.Collections.Generic;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>試験の間だけ、Material の写しを試験用のフォルダーへ作ります。Project の写しには触りません。</summary>
    internal static class OmniMaterialCopyTestScope
    {
        internal const string Root = "Assets/Radial/__OmniMaterialCopyTests";

        internal static void Begin()
        {
            AssetDatabase.DeleteAsset(Root);
            OmniMaterialCopies.SetRootForTests(Root);
        }

        internal static void End()
        {
            OmniMaterialCopies.SetRootForTests(null);
            AssetDatabase.DeleteAsset(Root);
        }

        internal static List<Material> Radial => Enumerate(OmniMaterialCopies.Kind.Radial);

        internal static List<Material> Diagnostic => Enumerate(OmniMaterialCopies.Kind.Diagnostic);

        private static List<Material> Enumerate(OmniMaterialCopies.Kind kind)
        {
            var materials = new List<Material>();
            foreach (OmniMaterialCopies.Copy copy in OmniMaterialCopies.Enumerate(kind)) materials.Add(copy.Material);
            return materials;
        }
    }
}
