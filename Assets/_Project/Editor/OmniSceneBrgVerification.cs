using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Omni.BatchRendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>開いているCameraCombinationVerificationのPlay前後を変更せず記録する検証入口です。</summary>
[InitializeOnLoad]
internal static class OmniSceneBrgVerification
{
    private const string DirectoryPath = "Temp/OmniSceneBrgVerification";
    private const string OutputPath = "Logs/SceneBrgPlayFix";
    static OmniSceneBrgVerification()
    {
        EditorApplication.update += Poll;
        Application.logMessageReceived += RecordError;
    }
    private static void RecordError(string message, string stack, LogType type)
    {
        if ((type == LogType.Error || type == LogType.Exception || type == LogType.Assert) &&
            SessionState.GetBool("Omni.SceneBrgVerification.RecordErrors", false))
        {
            Directory.CreateDirectory(OutputPath);
            File.AppendAllText(OutputPath + "/errors.txt", message + "\n" + stack + "\n");
        }
    }
    private static void Poll()
    {
        string request = DirectoryPath + "/request.txt";
        if (!File.Exists(request) || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        string command = File.ReadAllText(request).Trim();
        File.Delete(request);
        try
        {
            Directory.CreateDirectory(OutputPath);
            if (command.StartsWith("options:", StringComparison.Ordinal))
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play before changing options.");
                EditorSettings.enterPlayModeOptionsEnabled = true;
                EditorSettings.enterPlayModeOptions = (EnterPlayModeOptions)int.Parse(command.Substring(8));
                File.WriteAllText(DirectoryPath + "/response.txt", "OK options=" + (int)EditorSettings.enterPlayModeOptions);
                return;
            }
            if (command == "apply-camera-ranges")
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Edit only");
                int changed = 0;
                foreach (var mover in UnityEngine.Object.FindObjectsByType<Omni.Logical.Move>(FindObjectsInactive.Exclude))
                {
                    float distance;
                    if (mover.name == "0_Origin+Logical+Radial:Orange") distance = 45f;
                    else if (mover.name == "1_Origin+Logical+Radial:Black:Camera") distance = 100000f;
                    else continue;
                    var serialized = new SerializedObject(mover);
                    serialized.FindProperty("to").vector3Value = new Vector3(0f, 0f, distance);
                    serialized.ApplyModifiedProperties();
                    changed++;
                }
                File.WriteAllText(DirectoryPath + "/response.txt", "OK camera ranges=" + changed);
                return;
            }
            if (command == "freeze-cameras")
            {
                if (!EditorApplication.isPlaying) throw new InvalidOperationException("Play only");
                foreach (var behaviour in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude))
                {
                    Type type = behaviour.GetType();
                    if (type != typeof(FloatMove) && type != typeof(Omni.Logical.Move)) continue;
                    type.GetField("second", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(behaviour, 0f);
                    type.GetMethod("Update", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(behaviour, null);
                    behaviour.enabled = false;
                }
                File.WriteAllText(DirectoryPath + "/response.txt", "OK cameras at initial animation position");
                return;
            }
            if (command == "record-errors")
            {
                SessionState.SetBool("Omni.SceneBrgVerification.RecordErrors", true);
                File.WriteAllText(OutputPath + "/errors.txt", string.Empty);
                File.WriteAllText(DirectoryPath + "/response.txt", "OK");
                return;
            }
            if (command == "stop-recording")
            {
                SessionState.SetBool("Omni.SceneBrgVerification.RecordErrors", false);
                File.WriteAllText(DirectoryPath + "/response.txt", "OK");
                return;
            }
            if (!command.StartsWith("snapshot:", StringComparison.Ordinal)) throw new ArgumentException(command);
            string tag = command.Substring(9);
            foreach (char c in tag) if (!char.IsLetterOrDigit(c) && c != '-' && c != '_') throw new ArgumentException("Invalid tag");
            var report = new Report
            {
                scene = SceneManager.GetActiveScene().path,
                playing = EditorApplication.isPlaying,
                transitioning = EditorApplication.isPlayingOrWillChangePlaymode,
                options = (int)EditorSettings.enterPlayModeOptions,
                active = RadialSceneBatchRendererService.IsActive,
                residents = RadialSceneBatchRendererService.ResidentInstanceCount,
                failure = RadialSceneBatchRendererService.LastFailureReason,
                manifest = ReadFlag("EditorManifestPresentForDiagnostics"),
                pending = ReadFlag("EditorManifestPreparationPendingForDiagnostics")
            };
            foreach (var generator in UnityEngine.Object.FindObjectsByType<CreateSphereBehaviour>(FindObjectsInactive.Exclude))
            {
                if (!generator.TryGetComponent(out Omni.Logical.Transform logical)) continue;
                if (!logical.TryGetWorldTrs(out var position, out var rotation, out var scale)) throw new InvalidOperationException("Invalid logical pose");
                var field = generator.GetType().GetField("Material", BindingFlags.NonPublic | BindingFlags.Instance);
                var material = field?.GetValue(generator) as Material;
                report.poses.Add((material == null ? generator.name : material.name) + "|" + position + "|" + rotation + "|" + scale);
            }
            report.poses.Sort(StringComparer.Ordinal);
            var gameType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            foreach (var window in Resources.FindObjectsOfTypeAll<EditorWindow>())
            {
                if (window.GetType() != gameType) continue;
                RenderTexture texture = FindTexture(window);
                if (texture != null) report.gameImage = SaveTexture(texture, tag + "-game");
                break;
            }
            var sceneView = SceneView.lastActiveSceneView;
            if (sceneView != null && sceneView.camera != null && sceneView.camera.targetTexture != null)
                report.sceneImage = SaveTexture(sceneView.camera.targetTexture, tag + "-scene");
            string json = JsonUtility.ToJson(report, true);
            File.WriteAllText(OutputPath + "/" + tag + ".json", json);
            File.WriteAllText(DirectoryPath + "/response.txt", json);
        }
        catch (Exception exception)
        {
            File.WriteAllText(DirectoryPath + "/response.txt", "ERROR " + exception);
        }
    }
    private static bool ReadFlag(string name) => (bool)typeof(RadialSceneBatchRendererService)
        .GetProperty(name, BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
    private static RenderTexture FindTexture(EditorWindow window)
    {
        for (Type type = window.GetType(); type != null; type = type.BaseType)
        {
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
                if (field.GetValue(window) is RenderTexture texture && texture.IsCreated()) return texture;
        }
        return null;
    }
    private static string SaveTexture(RenderTexture source, string name)
    {
        RenderTexture previous = RenderTexture.active;
        var texture = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
        try
        {
            RenderTexture.active = source;
            texture.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
            if (SystemInfo.graphicsUVStartsAtTop)
            {
                Color32[] pixels = texture.GetPixels32();
                int width = source.width;
                for (int y = 0; y < source.height / 2; y++)
                    for (int x = 0; x < width; x++)
                    {
                        int top = y * width + x;
                        int bottom = (source.height - 1 - y) * width + x;
                        (pixels[top], pixels[bottom]) = (pixels[bottom], pixels[top]);
                    }
                texture.SetPixels32(pixels);
            }
            texture.Apply();
            string path = OutputPath + "/" + name + ".png";
            File.WriteAllBytes(path, texture.EncodeToPNG());
            return path;
        }
        finally
        {
            RenderTexture.active = previous;
            UnityEngine.Object.DestroyImmediate(texture);
        }
    }
    [Serializable]
    private sealed class Report
    {
        public string scene, failure, gameImage, sceneImage;
        public bool playing, transitioning, active, manifest, pending;
        public int options, residents;
        public List<string> poses = new();
    }
}
