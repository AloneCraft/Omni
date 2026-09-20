using System;
using System.IO;
using UnityEngine;

namespace Omni.Editor.Diagnostics
{
    /// <summary>一つの Scene View に属する復元可能な表示・Logical 状態です。</summary>
    [Serializable]
    public sealed class GalaxyAcceptanceSceneViewSnapshot
    {
        public ulong viewEntityId;
        public Vector3 pivot;
        public Quaternion rotation = Quaternion.identity;
        public float size = 10.0f;
        public bool orthographic;
        public bool in2D;
        public bool rotationLocked;
        public bool navigatorOverlayVisible;
        public bool hasRadialState;
        public string radialCameraGlobalObjectId = string.Empty;
        public bool exploreFromSceneView = true;
        public ulong[] logicalPivotX = Array.Empty<ulong>();
        public ulong[] logicalPivotY = Array.Empty<ulong>();
        public ulong[] logicalPivotZ = Array.Empty<ulong>();
    }

    /// <summary>Acceptance 前の加算 Scene setup と dirty 境界です。</summary>
    [Serializable]
    public sealed class GalaxyAcceptanceSceneSetupSnapshot
    {
        public string path = string.Empty;
        public bool isLoaded;
        public bool isActive;
        public bool isDirty;
    }

    /// <summary>
    /// Galaxy受入の開始・復元境界で扱う失敗分類です。
    /// 文字列はPowerShellランナーとの交換契約として小文字へ正規化します。
    /// </summary>
    public enum GalaxyAcceptanceFailureClass : byte
    {
        Product = 0,
        Infrastructure = 1,
        Environment = 2,
        RequiresExclusiveSession = 3,
    }

    /// <summary>
    /// 受入前に記録するEditor状態のシリアライズ可能なスナップショットです。
    /// Scene/Selection/SceneView以外の設定も同じ復元単位へ含め、失敗時にGalaxyを
    /// 強制的に開き直すことを禁止します。
    /// </summary>
    [Serializable]
    public sealed class GalaxyAcceptanceEditorSnapshot
    {
        public int schemaVersion = GalaxyAcceptanceStateContract.CurrentSchemaVersion;
        public string activeScenePath = string.Empty;
        public bool activeSceneDirty;
        public GalaxyAcceptanceSceneSetupSnapshot[] sceneSetup =
            Array.Empty<GalaxyAcceptanceSceneSetupSnapshot>();
        public GalaxyAcceptanceSceneViewSnapshot[] sceneViews =
            Array.Empty<GalaxyAcceptanceSceneViewSnapshot>();
        public string[] selectionGlobalObjectIds = Array.Empty<string>();
        public Vector3 sceneViewPivot;
        public Quaternion sceneViewRotation = Quaternion.identity;
        public float sceneViewSize = 10.0f;
        public bool sceneViewOrthographic;
        public bool sceneViewIn2D;
        public bool sceneViewRotationLocked;
        public bool navigatorOverlayVisible;
        public bool hasSceneViewRadialState;
        public string sceneViewRadialCameraGlobalObjectId = string.Empty;
        public bool sceneViewExploreFromSceneView = true;
        public string renderingMode = string.Empty;
        public bool brgEnabled;
        public bool cullingEnabled;
        public string qualityName = string.Empty;
        public string graphicsDeviceType = string.Empty;
        public bool useDefaultGraphicsApis;
        public string[] graphicsApis = Array.Empty<string>();
        public ulong[] logicalSceneViewPivotX = Array.Empty<ulong>();
        public ulong[] logicalSceneViewPivotY = Array.Empty<ulong>();
        public ulong[] logicalSceneViewPivotZ = Array.Empty<ulong>();
        public bool isPlaying;
        public bool isCompiling;
        public bool isUpdating;
        public long foregroundWindowHandle;
        public int cursorX;
        public int cursorY;
        public bool hasForegroundWindow;
        public bool hasCursorPosition;
    }

    /// <summary>受入ランナーとEditorコマンドが共有する純粋な契約判定です。</summary>
    public static class GalaxyAcceptanceStateContract
    {
        public const int CurrentSchemaVersion = 2;

        /// <summary>
        /// 実入力を開始できるEditor状態か検証します。
        /// dirty/再生中/コンパイル中/更新中は、製品不具合と混同しないよう
        /// 専用セッション要求として停止します。
        /// </summary>
        public static bool TryValidate(
            GalaxyAcceptanceEditorSnapshot snapshot,
            out GalaxyAcceptanceFailureClass failureClass,
            out string reason)
        {
            failureClass = GalaxyAcceptanceFailureClass.Infrastructure;
            reason = string.Empty;
            if (snapshot == null)
            {
                reason = "snapshot_null";
                return false;
            }

            if (snapshot.schemaVersion != CurrentSchemaVersion)
            {
                reason = "snapshot_schema_mismatch";
                return false;
            }

            if (string.IsNullOrWhiteSpace(snapshot.activeScenePath))
            {
                reason = "active_scene_missing";
                return false;
            }

            if (snapshot.activeSceneDirty)
            {
                failureClass = GalaxyAcceptanceFailureClass.RequiresExclusiveSession;
                reason = "active_scene_dirty";
                return false;
            }

            GalaxyAcceptanceSceneSetupSnapshot[] setup = snapshot.sceneSetup ??
                Array.Empty<GalaxyAcceptanceSceneSetupSnapshot>();
            for (int index = 0; index < setup.Length; index++)
            {
                if (setup[index] != null && setup[index].isDirty)
                {
                    failureClass = GalaxyAcceptanceFailureClass.RequiresExclusiveSession;
                    reason = "scene_setup_dirty:" + setup[index].path;
                    return false;
                }
            }

            if (snapshot.isPlaying)
            {
                failureClass = GalaxyAcceptanceFailureClass.RequiresExclusiveSession;
                reason = "play_mode_active";
                return false;
            }

            if (snapshot.isCompiling)
            {
                failureClass = GalaxyAcceptanceFailureClass.RequiresExclusiveSession;
                reason = "editor_compiling";
                return false;
            }

            if (snapshot.isUpdating)
            {
                failureClass = GalaxyAcceptanceFailureClass.RequiresExclusiveSession;
                reason = "asset_database_updating";
                return false;
            }

            if (snapshot.sceneViewSize <= 0.0f ||
                float.IsNaN(snapshot.sceneViewSize) ||
                float.IsInfinity(snapshot.sceneViewSize))
            {
                failureClass = GalaxyAcceptanceFailureClass.Infrastructure;
                reason = "scene_view_size_invalid";
                return false;
            }

            failureClass = GalaxyAcceptanceFailureClass.Product;
            return true;
        }

        /// <summary>
        /// ランナーの例外・タイムアウト文字列を安定した分類へ写像します。
        /// 明示的な接頭辞を優先し、未知の失敗は製品へ誤分類せず基盤側へ倒します。
        /// </summary>
        public static GalaxyAcceptanceFailureClass ClassifyFailure(string failure)
        {
            string text = failure ?? string.Empty;
            if (text.IndexOf("requires-exclusive-session", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("active_scene_dirty", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("play_mode_active", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("editor_compiling", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("asset_database_updating", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return GalaxyAcceptanceFailureClass.RequiresExclusiveSession;
            }

            if (text.IndexOf("environment", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("graphicsdevice", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("direct3d12", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return GalaxyAcceptanceFailureClass.Environment;
            }

            if (text.IndexOf("infrastructure", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("handshake", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("window", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("process", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("response-file-missing", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return GalaxyAcceptanceFailureClass.Infrastructure;
            }

            return GalaxyAcceptanceFailureClass.Product;
        }

        public static string ToWireString(GalaxyAcceptanceFailureClass value)
        {
            switch (value)
            {
                case GalaxyAcceptanceFailureClass.Product:
                    return "product";
                case GalaxyAcceptanceFailureClass.Infrastructure:
                    return "infrastructure";
                case GalaxyAcceptanceFailureClass.Environment:
                    return "environment";
                case GalaxyAcceptanceFailureClass.RequiresExclusiveSession:
                    return "requires-exclusive-session";
                default:
                    return "infrastructure";
            }
        }

        public static bool TryParseWireString(
            string value,
            out GalaxyAcceptanceFailureClass result)
        {
            if (string.Equals(value, "product", StringComparison.OrdinalIgnoreCase))
            {
                result = GalaxyAcceptanceFailureClass.Product;
                return true;
            }

            if (string.Equals(value, "infrastructure", StringComparison.OrdinalIgnoreCase))
            {
                result = GalaxyAcceptanceFailureClass.Infrastructure;
                return true;
            }

            if (string.Equals(value, "environment", StringComparison.OrdinalIgnoreCase))
            {
                result = GalaxyAcceptanceFailureClass.Environment;
                return true;
            }

            if (string.Equals(value, "requires-exclusive-session", StringComparison.OrdinalIgnoreCase))
            {
                result = GalaxyAcceptanceFailureClass.RequiresExclusiveSession;
                return true;
            }

            result = GalaxyAcceptanceFailureClass.Infrastructure;
            return false;
        }

        public static string Serialize(GalaxyAcceptanceEditorSnapshot snapshot)
        {
            return JsonUtility.ToJson(snapshot, true);
        }

        public static GalaxyAcceptanceEditorSnapshot Deserialize(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            try
            {
                return JsonUtility.FromJson<GalaxyAcceptanceEditorSnapshot>(json);
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static bool TryReadFile(
            string path,
            out GalaxyAcceptanceEditorSnapshot snapshot,
            out string reason)
        {
            snapshot = null;
            reason = string.Empty;
            if (string.IsNullOrWhiteSpace(path))
            {
                reason = "snapshot_path_missing";
                return false;
            }

            try
            {
                if (!File.Exists(path))
                {
                    reason = "snapshot_file_missing";
                    return false;
                }

                snapshot = Deserialize(File.ReadAllText(path));
                if (snapshot == null)
                {
                    reason = "snapshot_json_invalid";
                    return false;
                }

                return true;
            }
            catch (Exception exception)
            {
                reason = "snapshot_read_failed:" + exception.GetType().Name;
                return false;
            }
        }
    }
}
