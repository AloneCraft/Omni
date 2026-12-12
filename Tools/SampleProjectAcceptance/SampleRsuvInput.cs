using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>検証専用。Agoraの個体ごとにサンプル本来の外見生成と姿勢を再現する。</summary>
internal static class SampleRsuvInput
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const BindingFlags PublicInstance = BindingFlags.Instance | BindingFlags.Public;
    internal const int Seed = 172768;
    internal const float TimeSeconds = 1f;
    private const string AgoraMenu = "Tools/Omni/Agoraの検証状態を適用";
    private const string CatalogPath = "Assets/Editor/OmniInspection/OmniInspectionCatalog.json";

    [MenuItem(AgoraMenu, true)]
    private static bool CanPreviewAgora() => !EditorApplication.isPlaying &&
        SceneManager.GetActiveScene().name == "Agora" && AssetDatabase.LoadAssetAtPath<TextAsset>(CatalogPath);

    [MenuItem(AgoraMenu)]
    private static void PreviewAgora()
    {
        if (!CanPreviewAgora()) return;
        var bodies = SceneManager.GetActiveScene().GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<MonoBehaviour>())
            .Where(body => body && body.isActiveAndEnabled && body.GetType().Name == "BodyRSUV")
            .ToArray();
        if (bodies.Length == 0)
        {
            Debug.LogWarning("Agora の BodyRSUV が見つかりません。");
            return;
        }
        var pose = new Pose(bodies[0].GetType());
        Undo.RecordObjects(bodies.SelectMany(body => new UnityEngine.Object[] { body, body.transform }).ToArray(),
            "Agora comparison inputs");
        foreach (var body in bodies)
        {
            InitializeAgoraBody(body);
            pose.Apply(body);
        }
        SceneView.RepaintAll();
        Debug.Log($"Agora の {bodies.Length} 体に検証用の外見と1秒の姿勢を適用しました。");
    }

    internal static int CharacterSeed(string persistentId)
    {
        // 実行ごとに変わる文字列ハッシュは使わず、同じシーン内の個体IDを同じシードに対応させる。
        uint hash = 2166136261u ^ Seed;
        foreach (char character in persistentId)
            hash = unchecked((hash ^ character) * 16777619u);
        return unchecked((int)hash);
    }

    internal static int InitializeAgoraBody(MonoBehaviour body)
    {
        GlobalObjectId id = GlobalObjectId.GetGlobalObjectIdSlow(body);
        if (id.targetObjectId == 0)
            throw new InvalidOperationException("Agora requires scene-authored BodyRSUV objects with persistent IDs.");
        int seed = CharacterSeed(id.ToString());
        var initialize = body.GetType().GetMethod("Start", PrivateInstance, null, Type.EmptyTypes, null)
            ?? throw new InvalidOperationException("The RSUV sample's authored initialization method is missing.");
        var previousRandom = UnityEngine.Random.state;
        try
        {
            ResetRandomizedStyleHistory(body);
            UnityEngine.Random.InitState(seed);
            initialize.Invoke(body, null);
        }
        finally
        {
            UnityEngine.Random.state = previousRandom;
        }
        return seed;
    }

    private static void ResetRandomizedStyleHistory(MonoBehaviour body)
    {
        Type type = body.GetType();
        if (type.GetField("randomizeOnStart", PublicInstance)?.GetValue(body) is not bool randomize)
            throw new InvalidOperationException("The RSUV sample's appearance initialization setting is missing.");
        if (!randomize) return;

        // OnEnable may have randomized the body before the test seeded it. The authored
        // consistency check chooses between hair and headgear using the previous selections.
        ResetChoice("hairStyle", "lastHairStyle");
        ResetChoice("headgear", "lastHeadGear");

        void ResetChoice(string currentName, string previousName)
        {
            var current = type.GetField(currentName, PublicInstance);
            var previous = type.GetField(previousName, PrivateInstance);
            if (current == null || previous == null || !current.FieldType.IsEnum || previous.FieldType != current.FieldType)
                throw new InvalidOperationException("The RSUV appearance history is missing or incompatible: " + currentName);
            object none = Enum.Parse(current.FieldType, "None");
            current.SetValue(body, none);
            previous.SetValue(body, none);
        }
    }

    internal sealed class Pose
    {
        private readonly FieldInfo fps;
        private readonly FieldInfo fpsOffset;
        private readonly FieldInfo timeOffset;
        private readonly FieldInfo frameOffset;
        private readonly FieldInfo shaderUserValue;
        private readonly MethodInfo updateFrame;

        internal Pose(Type type)
        {
            fps = RequireField(type, "vertexAnimationFps", typeof(int));
            fpsOffset = RequireField(type, "vertexAnimationFpsOffset", typeof(int));
            timeOffset = RequireField(type, "vertexAnimationTimeOffset", typeof(float));
            frameOffset = RequireField(type, "frameOffset", typeof(int));
            shaderUserValue = RequireField(type, "data", typeof(uint));
            updateFrame = type.GetMethod("UpdateVertexAnimationData", PrivateInstance, null, Type.EmptyTypes, null)
                ?? throw new InvalidOperationException("The RSUV sample's animation method is missing.");
        }

        internal (int Fps, int FpsOffset, float TimeOffset, int RequestedFrame, uint Packed) Apply(MonoBehaviour body)
        {
            int authoredFps = (int)fps.GetValue(body);
            int authoredFpsOffset = (int)fpsOffset.GetValue(body);
            int authoredFrameOffset = (int)frameOffset.GetValue(body);
            float authoredTimeOffset = (float)timeOffset.GetValue(body);
            int frame = Mathf.FloorToInt((TimeSeconds + authoredTimeOffset) *
                (authoredFps + authoredFpsOffset)) + authoredFrameOffset;
            try
            {
                // 再生レートを一時的に0にして、Editorの稼働時間と無関係に決めたフレームを描く。
                fps.SetValue(body, 0);
                fpsOffset.SetValue(body, 0);
                frameOffset.SetValue(body, frame);
                updateFrame.Invoke(body, null);
                return (authoredFps, authoredFpsOffset, authoredTimeOffset, frame, (uint)shaderUserValue.GetValue(body));
            }
            finally
            {
                fps.SetValue(body, authoredFps);
                fpsOffset.SetValue(body, authoredFpsOffset);
                frameOffset.SetValue(body, authoredFrameOffset);
            }
        }

        private static FieldInfo RequireField(Type type, string name, Type fieldType)
        {
            var field = type.GetField(name, PrivateInstance);
            if (field?.FieldType != fieldType)
                throw new InvalidOperationException("The RSUV sample's field is missing or incompatible: " + name);
            return field;
        }
    }
}
