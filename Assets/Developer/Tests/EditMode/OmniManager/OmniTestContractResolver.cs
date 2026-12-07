using System;
using System.IO;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Assembly-CSharp内の製品型と、移動可能な製品ソースを静的契約テストから一元解決します。
    /// </summary>
    internal static class OmniTestContractResolver
    {
        internal const string LogicalCreateSphereTypeName = "Omni.Logical.CreateSphere";
        internal const string SpatialBoundarySource =
            "Assets/Omni/Core/Editor/Viewport/OmniEditorSpatialBoundary.cs";
        internal const string ViewportControllerSource =
            "Assets/Omni/Core/Editor/Viewport/Logical/SceneViewViewportController.cs";
        internal const string EditingNavigationSource =
            "Assets/Omni/Core/Editor/Viewport/Logical/SceneViewEditingNavigation.cs";
        internal const string SceneOverlaySource =
            "Assets/Omni/Core/Editor/Overlay/OmniSceneOverlay.cs";

        internal static Type ResolveAssemblyCSharpType(string fullName)
        {
            Type type = Type.GetType(fullName + ", Assembly-CSharp");
            return type ?? throw new TypeLoadException(
                $"Assembly-CSharpに{fullName}が見つかりません。");
        }

        internal static Type ResolveCreateSphereType(string requestedName)
        {
            string fullName = string.Equals(
                requestedName, "LogicalCreateSphere", StringComparison.Ordinal)
                ? LogicalCreateSphereTypeName
                : requestedName;
            return ResolveAssemblyCSharpType(fullName);
        }

        internal static string ReadProductSource(string assetPath, string expectedTypeName)
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            string fullPath = Path.Combine(
                projectRoot ?? throw new InvalidOperationException("Project root could not be resolved."),
                assetPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException(
                    $"製品ソースが見つかりません: {assetPath} ({expectedTypeName})", fullPath);
            }

            string source = File.ReadAllText(fullPath);
            if (!source.Contains(expectedTypeName, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"製品ソースに期待する型がありません: {expectedTypeName} ({assetPath})");
            }

            return source;
        }
    }
}
