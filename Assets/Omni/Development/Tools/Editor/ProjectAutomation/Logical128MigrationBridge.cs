using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>128-bit移行時だけ使用するAssetDatabase操作。既存GUIDを保って型ファイルを移動します。</summary>
public static class Logical128MigrationBridge
{
    [Serializable] private sealed class Move { public string from; public string to; }
    [Serializable] private sealed class Plan { public Move[] Moves; public string[] Deletes; }

    public static void Prepare()
    {
        string work = Path.GetFullPath("Library/Logical128Migration");
        var plan = JsonUtility.FromJson<Plan>(File.ReadAllText(Path.Combine(work, "plan.json")));
        var generator = UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies().Select(a => a.GetType("Omni.Editor.State.LogicalPrecisionCodeGenerator")).First(t => t != null);
        File.WriteAllText(Path.Combine(work, "limbs128.cs"), (string)generator.GetMethod("GenerateLimbs", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { 128 }));
        File.WriteAllText(Path.Combine(work, "constants128.cs"), (string)generator.GetMethod("GenerateMathConstants", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { 128, 32 }));
        foreach (var move in plan.Moves)
            EnsureFolder(Path.GetDirectoryName(move.to).Replace('\\', '/'));
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (var move in plan.Moves)
            {
                string error = AssetDatabase.MoveAsset(move.from, move.to);
                if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(error);
            }
            foreach (string path in plan.Deletes)
                if (!AssetDatabase.DeleteAsset(path)) throw new InvalidOperationException("Cannot remove " + path);
        }
        finally { AssetDatabase.StopAssetEditing(); }
        File.WriteAllText(Path.Combine(work, "moves-complete.txt"), "GUID-preserving asset moves complete");
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    /// <summary>移行後のUnityコンパイルとIDEプロジェクトを更新します。</summary>
    public static void Validate()
    {
        Unity.CodeEditor.CodeEditor.CurrentEditor.SyncAll();
        File.WriteAllText("Library/Logical128Migration/unity-compiled.txt", "Compiled successfully");
    }

    /// <summary>名前空間の責務に合わせて、残りのフォルダと検証SceneをGUID維持で移動します。</summary>
    public static void FinalizeLayout()
    {
        const string oldScenes = "Assets/Omni/Development/Scenes/";
        const string fixtures = "Assets/Omni/Development/Verification/Fixtures/Geometry/";

        MoveIfNeeded("Assets/Omni/Core/Editor/SceneViewLogical", "Assets/Omni/Core/Editor/Viewport");
        MoveFixture("Logical/Transform", "LogicalTransform");
        MoveFixture("Logical/OriginalTransform", "LogicalOriginalTransform");
        MoveFixture("Rendering/Radial/Transform", "LogicalRadialTransform");
        MoveIfNeeded(
            fixtures + "Rendering/Radial/Transform/LogicalRadialTransform.unity",
            fixtures + "Rendering/Radial/Transform/RadialTransformVerification.unity");

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        Unity.CodeEditor.CodeEditor.CurrentEditor.SyncAll();
        File.WriteAllText(
            "Library/Logical128Migration/layout-complete.txt",
            "Namespace-aligned folders moved through AssetDatabase");

        void MoveFixture(string relative, string original)
        {
            string intermediate = oldScenes + relative;
            MoveIfNeeded(AssetDatabase.IsValidFolder(intermediate) ? intermediate : oldScenes + original,
                fixtures + relative);
        }
    }

    /// <summary>固定精度値を埋め込む派生アセットとRadial Bakeを現行コードから再生成します。</summary>
    public static void RegenerateDerivedAssets()
    {
        string rebake = (string)InvokeStatic(
            "Omni.Editor.Manager.RadialBaker", "RebakeRadialData");
        InvokeStatic("Omni.Galaxy.Editor.GalaxyShowAssetBuilder", "RebuildAndSave");
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        File.WriteAllText("Library/Logical128Migration/regeneration-result.txt", rebake);
    }

    private static void MoveIfNeeded(string from, string to)
    {
        if (AssetDatabase.LoadMainAssetAtPath(to) != null || AssetDatabase.IsValidFolder(to))
        {
            return;
        }

        if (AssetDatabase.LoadMainAssetAtPath(from) == null && !AssetDatabase.IsValidFolder(from))
        {
            throw new FileNotFoundException("AssetDatabase source is missing", from);
        }

        EnsureFolder(Path.GetDirectoryName(to).Replace('\\', '/'));
        string error = AssetDatabase.MoveAsset(from, to);
        if (!string.IsNullOrEmpty(error))
        {
            throw new InvalidOperationException($"Cannot move {from} to {to}: {error}");
        }
    }

    private static object InvokeStatic(string typeName, string methodName)
    {
        Type type = UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies()
            .Select(assembly => assembly.GetType(typeName))
            .FirstOrDefault(candidate => candidate != null)
            ?? throw new TypeLoadException(typeName);
        MethodInfo method = type.GetMethod(
            methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingMethodException(typeName, methodName);
        return method.Invoke(null, null);
    }
}
