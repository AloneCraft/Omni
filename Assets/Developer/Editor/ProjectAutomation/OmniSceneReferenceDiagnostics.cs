using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// ロード済みSceneの参照を点検します。切れた参照（Missing）と、生成物（Assets/Radial）への参照を数えます。
/// Assets/Radialは追跡しない生成物なので、保存するSceneはそこを参照してはいけません。
/// </summary>
internal static class OmniSceneReferenceDiagnostics
{
    private const string GeneratedRoot = "Assets/Radial/";
    private const int MaxExamples = 20;

    internal static string ReportLoadedSceneReferences()
    {
        int missing = 0;
        int generated = 0;
        int omniShader = 0;
        int components = 0;
        var examples = new List<string>();
        var scenes = new List<string>();
        for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
        {
            Scene scene = SceneManager.GetSceneAt(sceneIndex);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                continue;
            }
            // 未保存の変更があるSceneには * を付けます（空パスは保存前のuntitled Sceneです）。
            string label = scene.path;
            if (scene.isDirty)
            {
                label += "*";
            }
            GameObject[] roots = scene.GetRootGameObjects();
            if (roots.Length <= 8)
            {
                // 少数のRootだけのSceneは、何が置かれているかを名前で示します（テストの残骸の確認用）。
                var names = new List<string>();
                foreach (GameObject root in roots)
                {
                    names.Add(root.name);
                }
                label += "{" + string.Join("|", names) + "}";
            }
            scenes.Add(label);
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Component component in root.GetComponentsInChildren<Component>(true))
                {
                    if (component == null)
                    {
                        missing++;
                        AddExample(examples, root.name + ": missing script");
                        continue;
                    }
                    components++;
                    var serialized = new SerializedObject(component);
                    SerializedProperty property = serialized.GetIterator();
                    while (property.Next(true))
                    {
                        if (property.propertyType != SerializedPropertyType.ObjectReference)
                        {
                            continue;
                        }
                        Object value = property.objectReferenceValue;
                        if (value == null)
                        {
                            if (property.objectReferenceEntityIdValue.IsValid())
                            {
                                missing++;
                                AddExample(examples, Describe(component, property) + " = Missing");
                            }
                            continue;
                        }
                        string path = AssetDatabase.GetAssetPath(value);
                        if (path.StartsWith(GeneratedRoot, StringComparison.Ordinal))
                        {
                            generated++;
                            AddExample(examples, Describe(component, property) + " = " + path);
                        }
                        else if (value is Material material && material.shader != null &&
                            material.shader.name.StartsWith("Omni/", StringComparison.Ordinal))
                        {
                            omniShader++;
                            AddExample(examples, Describe(component, property) + " = " + path + " (" +
                                material.shader.name + ")");
                        }
                    }
                }
            }
        }

        var report = new StringBuilder();
        report.Append("scenes=[").Append(string.Join(",", scenes)).Append("], components=").Append(components)
            .Append(", missing=").Append(missing).Append(", generated=").Append(generated)
            .Append(", omniShaderMaterials=").Append(omniShader);
        foreach (string example in examples)
        {
            report.Append("\n  ").Append(example);
        }
        return report.ToString();
    }

    /// <summary>
    /// アクティブSceneから、名前が完全に一致するRoot GameObjectを削除します（Sceneは保存しません）。
    /// テストが作った物が保存済みSceneに残った場合の掃除用です。引数は「名前」または「名前|children」で、
    /// 既定では子を持つRootを残し、「|children」を付けたときだけ子ごと削除します。
    /// </summary>
    internal static string RemoveRootObjects(string argument)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            throw new InvalidOperationException("Removing root objects requires Edit Mode.");
        }
        const string childrenSuffix = "|children";
        bool includeChildren = argument != null && argument.EndsWith(childrenSuffix, StringComparison.Ordinal);
        string name = argument;
        if (includeChildren)
        {
            name = argument.Substring(0, argument.Length - childrenSuffix.Length);
        }
        if (string.IsNullOrEmpty(name))
        {
            throw new ArgumentException("A root object name is required.");
        }
        Scene scene = SceneManager.GetActiveScene();
        int removed = 0;
        int removedChildren = 0;
        int skipped = 0;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (!string.Equals(root.name, name, StringComparison.Ordinal))
            {
                continue;
            }
            int childCount = root.transform.childCount;
            if (childCount > 0 && !includeChildren)
            {
                skipped++;
                continue;
            }
            Undo.DestroyObjectImmediate(root);
            removed++;
            removedChildren += childCount;
        }
        return "scene=" + scene.path + ", name=" + name + ", removed=" + removed + ", removedChildren=" + removedChildren +
            ", skippedWithChildren=" + skipped + ", dirty=" + scene.isDirty;
    }

    /// <summary>
    /// 統合切替（標準／対数）の判定に使う状態をそのまま返します。事後検証がどの条件で落ちたかを切り分けるためです。
    /// </summary>
    internal static string ReportRenderingSwitchState()
    {
        Omni.Editor.Manager.RadialRenderingSwitch.State state = Omni.Editor.Manager.RadialRenderingSwitch.Scan();
        Omni.Converter.RadialSceneState materials = state.Materials;
        var report = new StringBuilder();
        report.Append("fullyUnity=").Append(state.IsFullyUnity).Append(", fullyRadial=").Append(state.IsFullyRadial)
            .Append(", cameras=").Append(state.CamerasTotal).Append(" (radialEnabled=").Append(state.CamerasWithRadialEnabled)
            .Append(", radialDisabled=").Append(state.CamerasWithRadialDisabled).Append(", withoutRadial=").Append(state.CamerasWithoutRadial)
            .Append("), applied=").Append(materials.AppliedSlots).Append(", unwarped=").Append(materials.UnwarpedSlots)
            .Append(", diagnostic=").Append(materials.DiagnosticSlots).Append(", applicable=").Append(materials.ApplicableSlots)
            .Append(", standard=").Append(materials.StandardSlots).Append(", revertible=").Append(materials.RevertibleSlots)
            .Append(", unreliable=").Append(materials.Unreliable).Append(", unknownRuntime=").Append(materials.UnknownRuntimeSlots)
            .Append(", managedVfxRuntime=").Append(materials.ManagedVfxRuntimeSlots);
        if (materials.Unresolved != null)
        {
            report.Append(", unresolved=").Append(materials.Unresolved.Count);
            for (int index = 0; index < materials.Unresolved.Count && index < MaxExamples; index++)
            {
                report.Append("\n  ").Append(materials.Unresolved[index]);
            }
        }
        int listed = 0;
        foreach (Renderer renderer in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include))
        {
            Material[] slots = renderer.sharedMaterials;
            for (int slot = 0; slot < slots.Length && listed < MaxExamples; slot++)
            {
                Material material = slots[slot];
                if (material == null)
                {
                    continue;
                }
                string reason = null;
                if (Omni.Converter.OmniMaterialShaderSwitchService.IsApplied(material))
                {
                    reason = "switched-in-place";
                }
                else if (Omni.Converter.OmniShaderCatalogResolver.IsBundledOmniShader(material.shader))
                {
                    reason = "bundled-omni-shader";
                }
                else if (Omni.Converter.RadialSourceResolver.IsRadialInjected(material))
                {
                    reason = "radial-injected";
                }
                if (reason != null)
                {
                    listed++;
                    string shaderName = "<null>";
                    if (material.shader != null)
                    {
                        shaderName = material.shader.name;
                    }
                    report.Append("\n  applied=").Append(GetHierarchyPath(renderer.transform)).Append('[').Append(slot)
                        .Append("] ").Append(AssetDatabase.GetAssetPath(material)).Append(" shader=")
                        .Append(shaderName).Append(" (").Append(reason).Append(')');
                }
            }
        }
        foreach (Camera camera in Omni.Editor.Manager.OmniCameraScanner.EnumerateCameras())
        {
            var radial = camera.GetComponent<Omni.RadialCamera>();
            if (radial != null && radial.enabled)
            {
                report.Append("\n  radialEnabledCamera=").Append(GetHierarchyPath(camera.transform))
                    .Append(" scene=").Append(camera.gameObject.scene.path);
            }
        }
        return report.ToString();
    }

    /// <summary>
    /// アクティブSceneの未保存の変更を捨て、ディスクの内容で開き直します。Radialへの切替を
    /// 保存せずに確かめた後、標準状態で保存されたSceneへ戻すための検証用です。
    /// </summary>
    internal static string DiscardActiveSceneChanges()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            throw new InvalidOperationException("Discarding Scene changes requires Edit Mode.");
        }
        Scene scene = SceneManager.GetActiveScene();
        if (string.IsNullOrEmpty(scene.path))
        {
            throw new InvalidOperationException("The active Scene has no asset path.");
        }
        bool wasDirty = scene.isDirty;
        Scene reopened = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
            scene.path, UnityEditor.SceneManagement.OpenSceneMode.Single);
        return "scene=" + reopened.path + ", discarded=" + wasDirty + ", dirty=" + reopened.isDirty;
    }

    /// <summary>
    /// 空の新規Sceneだけを開きます。既存Sceneの状態に依存するテストを、何も開いていない状態から
    /// 実行するための検証用です。未保存の変更があるSceneがあれば開きません。
    /// </summary>
    internal static string OpenEmptyScene(bool discardChanges)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            throw new InvalidOperationException("Opening an empty Scene requires Edit Mode.");
        }
        var discarded = new List<string>();
        for (int index = 0; index < SceneManager.sceneCount; index++)
        {
            Scene loaded = SceneManager.GetSceneAt(index);
            if (loaded.isLoaded && loaded.isDirty)
            {
                if (!discardChanges)
                {
                    throw new InvalidOperationException("A loaded Scene has unsaved changes: " + loaded.path);
                }
                discarded.Add(loaded.path);
            }
        }
        UnityEditor.SceneManagement.EditorSceneManager.NewScene(
            UnityEditor.SceneManagement.NewSceneSetup.EmptyScene,
            UnityEditor.SceneManagement.NewSceneMode.Single);
        return "Opened an empty untitled Scene. discarded=[" + string.Join(",", discarded) + "]";
    }

    /// <summary>
    /// 指定Assetを変更せずに保存し直します。Unity／URPの保存時の自動更新だけで生じる差分を、
    /// Omniの処理による差分と区別するための検証用です。
    /// </summary>
    internal static string ResaveAsset(string path)
    {
        Object asset = AssetDatabase.LoadMainAssetAtPath(path);
        if (asset == null)
        {
            throw new ArgumentException("Asset was not found: " + path);
        }
        EditorUtility.SetDirty(asset);
        AssetDatabase.SaveAssetIfDirty(asset);
        return "resaved=" + path;
    }

    private static void AddExample(List<string> examples, string example)
    {
        if (examples.Count < MaxExamples)
        {
            examples.Add(example);
        }
    }

    private static string Describe(Component component, SerializedProperty property)
    {
        return GetHierarchyPath(component.transform) + " [" + component.GetType().Name + "] " + property.propertyPath;
    }

    private static string GetHierarchyPath(Transform transform)
    {
        string path = transform.name;
        while (transform.parent != null)
        {
            transform = transform.parent;
            path = transform.name + "/" + path;
        }
        return path;
    }
}
