using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using Omni.Verification.Editor.AxisTests;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>デカール比較の最初の有効な Game View 観測を保持します。</summary>
    internal sealed class DecalGameViewObservation
    {
        internal bool? Passed { get; private set; }
        internal int[] FloorGreen { get; private set; }
        internal int[] ProjectionBlue { get; private set; }

        internal bool TryObserve(Color32[] pixels, int width, bool bindingsMatch)
        {
            if (Passed.HasValue || pixels == null || width < 3 || pixels.Length < width || pixels.Length % width != 0)
                return false;

            (FloorGreen, ProjectionBlue) = MeasureColumns(pixels, width);
            Passed = bindingsMatch && DistanceComparisonSceneBuilder.AllGameViewColumnsVisible(FloorGreen) &&
                DistanceComparisonSceneBuilder.AllGameViewColumnsVisible(ProjectionBlue);
            return true;
        }

        internal static (int[] Floor, int[] Projection) MeasureColumns(Color32[] pixels, int width)
        {
            var floor = new int[3];
            var projection = new int[3];
            for (int index = 0; index < pixels.Length; index++)
            {
                Color32 color = pixels[index];
                int column = (index % width) * 3 / width;
                Count(color, ref floor[column], ref projection[column]);
            }
            return (floor, projection);
        }

        internal static (int Floor, int Projection) MeasureTexture(Color32[] pixels)
        {
            int floor = 0;
            int projection = 0;
            foreach (Color32 color in pixels) Count(color, ref floor, ref projection);
            return (floor, projection);
        }

        private static void Count(Color32 color, ref int floor, ref int projection)
        {
            // この例の投影に覆われていない緑の床のみを露出の指標とします。
            if (color.g > 110 && color.g > color.r * 1.4f && color.g > color.b * 1.4f) floor++;
            if (color.b > 130 && color.b > color.r * 1.4f && color.b > color.g * 1.7f) projection++;
        }
    }

    /// <summary>Decal_CheckerFootprint で欠落を最初に検出した呼び出し中に、表示と描画先を保存します。</summary>
    internal static class DecalGameViewDiagnostic
    {
        [Serializable]
        private sealed class Report
        {
            public int schemaVersion = 1;
            public string outcome;
            public string reason;
            public string utc;
            public int frame;
            public int renderedFrame;
            public double editorTime;
            public bool playMode;
            public long generation;
            public string sampleScene;
            public string sampleSceneHandle;
            public string outputCameraId;
            public string panelId;
            public int panelVersion;
            public bool panelAttached;
            public string gameViewTextureId;
            public string gameViewWindowId;
            public string gameViewFile;
            public int gameViewWidth;
            public int gameViewHeight;
            public string floorMetric = "Green estimates exposed floor in this example. Projection and floor counts are color measurements.";
            public string referenceRole = "CPU reference column shows positions and colors.";
            public Column[] columns;
        }

        [Serializable]
        private sealed class Column
        {
            public string name;
            public string cameraId;
            public string cameraScene;
            public string cameraSceneMask;
            public string cameraLayerMask;
            public bool cameraEnabled;
            public string imageId;
            public bool imageAttached;
            public bool matchesBinding;
            public string bindingStatus;
            public string gameViewStatus;
            public int gameViewFloorGreen = -1;
            public int gameViewProjectionBlue = -1;
            public Target cameraTarget;
            public Target imageTarget;
        }

        [Serializable]
        private sealed class Target
        {
            public string textureId;
            public string status = "Unavailable";
            public string detail;
            public string file;
            public bool measured;
            public int width;
            public int height;
            public int floorGreen = -1;
            public int projectionBlue = -1;
        }

        internal static void Save(string directory, DistanceComparisonPresentation.DisplaySnapshot snapshot,
            DecalGameViewObservation observation, EditorWindow gameView, RenderTexture gameViewTarget, byte[] png, string reason)
        {
            // この関数に入った時点の世代・時刻と実参照を使い、次の描画は要求しません。
            string screenshot = png == null ? string.Empty : "game-view-unmatched.png";
            var report = new Report
            {
                outcome = observation.Passed.HasValue ? "Failed" : "Unavailable",
                reason = reason,
                utc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                frame = Time.frameCount,
                renderedFrame = Time.renderedFrameCount,
                editorTime = EditorApplication.timeSinceStartup,
                playMode = Application.isPlaying,
                generation = snapshot.Generation,
                sampleScene = snapshot.Sample != null ? snapshot.Sample.gameObject.scene.path : string.Empty,
                sampleSceneHandle = snapshot.Sample != null ? snapshot.Sample.gameObject.scene.handle.ToString() : string.Empty,
                outputCameraId = Id(snapshot.OutputCamera),
                panelId = Id(snapshot.Panel),
                panelVersion = snapshot.PanelVersion,
                panelAttached = snapshot.Root?.panel != null && snapshot.Panel != null && snapshot.Panel.enabled &&
                    snapshot.Panel.gameObject.activeInHierarchy,
                gameViewWindowId = Id(gameView),
                gameViewTextureId = Id(gameViewTarget),
                gameViewFile = screenshot,
                gameViewWidth = gameViewTarget != null ? gameViewTarget.width : 0,
                gameViewHeight = gameViewTarget != null ? gameViewTarget.height : 0,
            };
            if (png != null) File.WriteAllBytes(Path.Combine(directory, screenshot), png);
            report.columns = new[]
            {
                SaveColumn("standard", 0, snapshot.Standard),
                SaveColumn("logarithmic", 1, snapshot.Logarithmic),
                SaveColumn("cpu", 2, snapshot.Reference),
            };
            File.WriteAllText(Path.Combine(directory, "game-view-decal-first-failure.json"), JsonUtility.ToJson(report, true));

            Column SaveColumn(string name, int index, DistanceComparisonPresentation.DisplayedColumn column)
            {
                Camera camera = column.Camera;
                bool imageAttached = column.Image?.panel != null;
                string bindingStatus = column.MatchesBinding ? "Current" : column.CameraTarget == null ? "CameraTargetUnavailable" :
                    !imageAttached || column.ImageTarget == null ? "PanelImageUnavailable" : "PanelTargetMismatch";
                Target cameraTarget = SaveTarget(directory, $"game-view-{name}-target-before-redraw.png", column.CameraTarget);
                Target imageTarget = column.ImageTarget != null && column.ImageTarget == column.CameraTarget ? cameraTarget :
                    SaveTarget(directory, $"game-view-{name}-image-before-redraw.png", column.ImageTarget);
                int floor = observation.FloorGreen?[index] ?? -1;
                int projection = observation.ProjectionBlue?[index] ?? -1;
                return new Column
                {
                    name = name,
                    cameraId = Id(camera),
                    cameraScene = camera != null ? camera.gameObject.scene.path : string.Empty,
                    cameraSceneMask = camera != null ? $"0x{camera.overrideSceneCullingMask:X16}" : string.Empty,
                    cameraLayerMask = camera != null ? $"0x{camera.cullingMask:X8}" : string.Empty,
                    cameraEnabled = camera != null && camera.isActiveAndEnabled,
                    imageId = column.Image != null ? RuntimeHelpers.GetHashCode(column.Image).ToString(CultureInfo.InvariantCulture) : string.Empty,
                    imageAttached = imageAttached,
                    matchesBinding = column.MatchesBinding,
                    bindingStatus = bindingStatus,
                    gameViewStatus = Status(floor, projection, 1000),
                    gameViewFloorGreen = floor,
                    gameViewProjectionBlue = projection,
                    cameraTarget = cameraTarget,
                    imageTarget = imageTarget,
                };
            }
        }

        private static Target SaveTarget(string directory, string file, Texture texture)
        {
            var evidence = new Target { textureId = Id(texture) };
            if (texture == null)
            {
                evidence.detail = "TextureMissing";
                return evidence;
            }
            evidence.width = texture.width;
            evidence.height = texture.height;
            try
            {
                byte[] png;
                Color32[] pixels;
                if (texture is RenderTexture renderTarget && renderTarget.IsCreated())
                    pixels = ComparisonCapture.Read(renderTarget, out png);
                else if (texture is Texture2D image && image.isReadable)
                {
                    pixels = image.GetPixels32();
                    png = image.EncodeToPNG();
                }
                else
                {
                    evidence.detail = "TextureNotReadable";
                    return evidence;
                }
                (evidence.floorGreen, evidence.projectionBlue) = DecalGameViewObservation.MeasureTexture(pixels);
                evidence.measured = true;
                evidence.status = Status(evidence.floorGreen, evidence.projectionBlue, 0);
                if (png != null && png.Length != 0)
                {
                    File.WriteAllBytes(Path.Combine(directory, file), png);
                    evidence.file = file;
                }
                else evidence.detail = "PngEncodingUnavailable";
            }
            catch (Exception exception)
            {
                evidence.detail = exception.GetType().Name + ": " + exception.Message;
            }
            return evidence;
        }

        private static string Status(int floor, int projection, int minimum) => projection < 0 ? "Unavailable" :
            projection > minimum ? (floor > minimum ? "ProjectionVisible" : "ProjectionOnly") :
            floor > minimum ? "FloorOnly" : "FloorNotObserved";

        private static string Id(Object item) => item != null
            ? EntityId.ToULong(item.GetEntityId()).ToString(CultureInfo.InvariantCulture)
            : string.Empty;
    }
}
