using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Omni.BatchRendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

internal static class TerminalShadowMultiViewAutomation
{
    public static string Capture()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!string.Equals(
                scene.path,
                Omni.Verification.LightingVerificationPaths.TerminalShadowIsolationScene,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Terminal shadow multiview capture requires TerminalShadowIsolation.unity.");
        }
        if (scene.isDirty)
        {
            throw new InvalidOperationException(
                "Refusing to mutate a dirty TerminalShadowIsolation scene.");
        }
        RequireSingleLoadedScene(scene);

        Camera primaryCamera = Resources.FindObjectsOfTypeAll<Camera>()
            .Single(candidate =>
                candidate.gameObject.scene == scene &&
                candidate.name == "Lighting Verification Camera");
        Camera standardCamera = Resources.FindObjectsOfTypeAll<Camera>()
            .Single(candidate =>
                candidate.gameObject.scene == scene &&
                candidate.name == "Standard Lighting Verification Camera");
        Omni.RadialCamera primaryDriver = primaryCamera.GetComponent<Omni.RadialCamera>();
        if (primaryDriver == null)
        {
            throw new InvalidOperationException(
                "Terminal shadow multiview capture requires a RadialCamera.");
        }
        UniversalAdditionalCameraData primaryCameraData =
            primaryCamera.GetUniversalAdditionalCameraData();

        Transform finiteRoot = primaryCamera.transform.parent;
        // 経路は名前ではなくSceneが持つ印で探す（保存済みTerminalの写し×Radial対数のScene BRG）。
        Omni.Verification.TerminalShadowIsolationRoute targetMarker = scene.GetRootGameObjects()
            .SelectMany(root => root
                .GetComponentsInChildren<Omni.Verification.TerminalShadowIsolationRoute>(true))
            .SingleOrDefault(route =>
                route.Subject == "Saved Scene" &&
                route.Column ==
                    Omni.Verification.TerminalShadowIsolationColumn.RadialLogSceneBrg);
        if (targetMarker == null)
        {
            throw new InvalidOperationException(
                "Terminal Saved Scene Radial Log Scene BRG route was not found.");
        }
        Transform targetRoute = targetMarker.transform;
        MeshRenderer receiver = targetMarker.Receiver;
        Transform[] movableRoots = Enumerable.Range(0, finiteRoot.childCount)
            .Select(finiteRoot.GetChild)
            .Where(child => child.name.StartsWith("Terminal ", StringComparison.Ordinal))
            .ToArray();
        Vector3[] originalPositions = movableRoots
            .Select(root => root.localPosition)
            .ToArray();
        bool[] originalStates = movableRoots
            .Select(root => root.gameObject.activeSelf)
            .ToArray();
        bool originalPrimaryState = primaryCamera.gameObject.activeSelf;
        bool originalStandardState = standardCamera.gameObject.activeSelf;
        int originalRendererIndex = GetRendererIndex(primaryCameraData);
        Vector3 originalPrimaryPosition = primaryCamera.transform.localPosition;
        Quaternion originalPrimaryRotation = primaryCamera.transform.localRotation;
        float originalOctaveStep = primaryDriver.octaveStep;
        bool originalAutoRadialScale = primaryDriver.autoRadialScale;
        RadialSceneBatchBackendMode originalMode = RadialBatchRendererRegistry.Mode;

        var target = new Vector3(74f, 366.116455f, -2418.301f);
        GameObject secondaryOwner = null;
        string runId = DateTime.UtcNow.ToString(
            "yyyyMMdd-HHmmss",
            CultureInfo.InvariantCulture);
        string outputDirectory = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath,
            "TestResults",
            "TerminalShadowMultiView",
            runId);
        var report = new StringBuilder();
        report.AppendLine(
            $"scene={scene.path}, route={targetRoute.name}, " +
            "sequence=A0,A1,B,A2, rebuildBetweenCaptures=false");

        Omni.Verification.Editor.TerminalShadowIsolationRadialMaterials radialMaterials = null;
        try
        {
            // 保存済みSceneは元のMaterialだけを参照するため、撮影の間だけRadial版へ差し替えます。
            radialMaterials =
                Omni.Verification.Editor.TerminalShadowIsolationRadialMaterials.Apply(scene);
            Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration
                .PrepareLoadedSceneSidecarsForAutomation();
            primaryCamera.gameObject.SetActive(true);
            standardCamera.gameObject.SetActive(false);
            primaryCamera.transform.localPosition =
                new Vector3(77f, 367.216461f, -2412.301f);
            primaryCamera.transform.localRotation = Quaternion.LookRotation(
                target - primaryCamera.transform.localPosition,
                Vector3.up);
            primaryDriver.autoRadialScale = false;
            primaryDriver.SetIdentityViewScale();

            for (int index = 0; index < movableRoots.Length; index++)
            {
                Transform root = movableRoots[index];
                root.gameObject.SetActive(true);
                root.localPosition = ReferenceEquals(root, targetRoute)
                    ? target
                    : target + Vector3.right * (1000f + index * 100f);
                if (root.name.StartsWith("Terminal BRG Stress ", StringComparison.Ordinal))
                    root.gameObject.SetActive(false);
            }

            secondaryOwner = new GameObject("Lighting Verification Secondary Camera");
            secondaryOwner.transform.SetParent(finiteRoot, false);
            secondaryOwner.transform.localPosition =
                primaryCamera.transform.localPosition + new Vector3(-4f, 2f, 2f);
            secondaryOwner.transform.localRotation = Quaternion.LookRotation(
                target - secondaryOwner.transform.localPosition,
                Vector3.up);
            Camera secondaryCamera = secondaryOwner.AddComponent<Camera>();
            secondaryCamera.CopyFrom(primaryCamera);
            secondaryCamera.enabled = false;
            UniversalAdditionalCameraData secondaryCameraData =
                secondaryOwner.AddComponent<UniversalAdditionalCameraData>();
            Omni.RadialCamera secondaryDriver = secondaryOwner.AddComponent<Omni.RadialCamera>();
            secondaryDriver.mode = primaryDriver.mode;
            secondaryDriver.autoRadialScale = false;
            secondaryDriver.linearRadius = primaryDriver.linearRadius;
            secondaryDriver.SetIdentityViewScale();

            Physics.SyncTransforms();
            foreach ((string rendererLabel, int rendererIndex) in new[]
                     {
                         ("default", -1),
                         ("terminal-forward", 2),
                         ("regression-forward", 3),
                     })
            {
                primaryCameraData.SetRenderer(rendererIndex);
                secondaryCameraData.SetRenderer(rendererIndex);
                if (GetRendererIndex(primaryCameraData) != rendererIndex ||
                    GetRendererIndex(secondaryCameraData) != rendererIndex)
                {
                    throw new InvalidOperationException(
                        $"Failed to select renderer index {rendererIndex} for " +
                        $"{rendererLabel} capture.");
                }

                foreach (RadialSceneBatchBackendMode mode in new[]
                         {
                             RadialSceneBatchBackendMode.Legacy,
                             RadialSceneBatchBackendMode.BatchRendererGroup,
                         })
                {
                    foreach (float octaveStep in new[]
                             {
                                 Omni.Verification.LightingVerificationController.ProductOctaveStep,
                                 Omni.Verification.LightingVerificationController.StressOctaveStep,
                             })
                    {
                        primaryDriver.octaveStep = octaveStep;
                        primaryDriver.SetIdentityViewScale();
                        secondaryDriver.octaveStep = octaveStep;
                        secondaryDriver.SetIdentityViewScale();
                        SetSceneBrgMode(mode);
                        Omni.RadialGlobalRenderSystem.MarkDirty();
                        if (mode == RadialSceneBatchBackendMode.BatchRendererGroup &&
                            !RadialSceneBatchRendererService.IsActive)
                        {
                            throw new InvalidOperationException(
                                "Terminal shadow multiview BRG route did not activate: " +
                                RadialSceneBatchRendererService.LastFailureReason);
                        }

                        string stem = rendererLabel + "-" +
                            (mode == RadialSceneBatchBackendMode.Legacy
                                ? "legacy"
                                : "brg");
                        stem += octaveStep >= 1f ? "-octave-1" : "-octave-0.01";
                        using Omni.Verification.LightingVerificationCaptureService.Capture a0 =
                            Capture(primaryCamera, receiver, outputDirectory, stem + "-a0");
                        using Omni.Verification.LightingVerificationCaptureService.Capture a1 =
                            Capture(primaryCamera, receiver, outputDirectory, stem + "-a1-repeat");
                        using Omni.Verification.LightingVerificationCaptureService.Capture b =
                            Capture(secondaryCamera, receiver, outputDirectory, stem + "-b-interleave");
                        using Omni.Verification.LightingVerificationCaptureService.Capture a2 =
                            Capture(primaryCamera, receiver, outputDirectory, stem + "-a2-after-b");

                        report.AppendLine(
                            $"renderer={rendererLabel}, rendererIndex={rendererIndex}, " +
                            $"mode={mode}, octaveStep={octaveStep:R}, " +
                            $"brgActive={RadialSceneBatchRendererService.IsActive}, " +
                            $"culls={GetSceneBrgCounter("CullingInvocationCountForDiagnostics")}, " +
                            $"cameraCulls={GetSceneBrgCounter("CameraCullingInvocationCountForDiagnostics")}, " +
                            $"cameraVisible={GetSceneBrgCounter("LastCameraVisibleCountForDiagnostics")}, " +
                            $"cameraCommands={GetSceneBrgCounter("LastCameraCommandCountForDiagnostics")}, " +
                            $"lightCulls={RadialSceneBatchRendererService.LightCullingInvocationCount}, " +
                            "repeatMasked=[" + MeasureDifference(a0, a1, true) +
                            "], repeatFull=[" + MeasureDifference(a0, a1, false) +
                            "], afterBMasked=[" + MeasureDifference(a1, a2, true) +
                            "], afterBFull=[" + MeasureDifference(a1, a2, false) + "]");
                    }
                }
            }
        }
        finally
        {
            radialMaterials?.Dispose();
            if (secondaryOwner != null)
                UnityEngine.Object.DestroyImmediate(secondaryOwner);
            for (int index = 0; index < movableRoots.Length; index++)
            {
                movableRoots[index].localPosition = originalPositions[index];
                movableRoots[index].gameObject.SetActive(originalStates[index]);
            }
            primaryCamera.transform.localPosition = originalPrimaryPosition;
            primaryCamera.transform.localRotation = originalPrimaryRotation;
            primaryCamera.gameObject.SetActive(originalPrimaryState);
            standardCamera.gameObject.SetActive(originalStandardState);
            primaryCameraData.SetRenderer(originalRendererIndex);
            primaryDriver.octaveStep = originalOctaveStep;
            primaryDriver.autoRadialScale = originalAutoRadialScale;
            primaryDriver.SetIdentityViewScale();
            SetSceneBrgMode(originalMode);
            Physics.SyncTransforms();
            ClearSceneDirtiness(scene);
        }

        Directory.CreateDirectory(outputDirectory);
        string reportText = report.ToString();
        File.WriteAllText(
            Path.Combine(outputDirectory, "metrics.txt"),
            reportText,
            Encoding.UTF8);
        return $"terminal-shadow-multiview-capture: output={outputDirectory}" +
               Environment.NewLine + reportText;
    }

    private static void RequireSingleLoadedScene(Scene expectedScene)
    {
        Scene[] loadedScenes = Enumerable.Range(0, SceneManager.sceneCount)
            .Select(SceneManager.GetSceneAt)
            .Where(candidate => candidate.isLoaded)
            .ToArray();
        if (loadedScenes.Length == 1 &&
            loadedScenes[0].handle == expectedScene.handle)
        {
            return;
        }

        string inventory = string.Join(
            ", ",
            loadedScenes.Select(candidate =>
                $"{candidate.path}[dirty={candidate.isDirty}]"));
        throw new InvalidOperationException(
            "Terminal shadow multiview capture requires exactly one loaded scene. " +
            "Loaded scenes: " + inventory);
    }

    private static int GetRendererIndex(
        UniversalAdditionalCameraData cameraData)
    {
        SerializedProperty property = new SerializedObject(cameraData)
            .FindProperty("m_RendererIndex");
        if (property == null)
        {
            throw new InvalidOperationException(
                "UniversalAdditionalCameraData.m_RendererIndex was not found.");
        }

        return property.intValue;
    }

    private static int GetSceneBrgCounter(string propertyName)
    {
        PropertyInfo property = typeof(RadialSceneBatchRendererService).GetProperty(
            propertyName,
            BindingFlags.Static | BindingFlags.NonPublic);
        if (property == null || property.PropertyType != typeof(int))
        {
            throw new InvalidOperationException(
                $"Scene BRG diagnostic counter '{propertyName}' was not found.");
        }

        return (int)property.GetValue(null);
    }

    private static Omni.Verification.LightingVerificationCaptureService.Capture Capture(
        Camera camera,
        MeshRenderer receiver,
        string outputDirectory,
        string stem) =>
        Omni.Verification.LightingVerificationCaptureService.CaptureHdr(
            camera,
            receiver,
            outputDirectory,
            stem,
            physicalBounds: receiver.bounds,
            requireInputBuffers: false);

    private static void SetSceneBrgMode(RadialSceneBatchBackendMode mode)
    {
        RadialBatchRendererRegistry.Mode = mode;
        RadialSceneBatchRendererService.RequestRebuild();
        RadialSceneBatchRendererService.ProcessPendingChanges();
        SceneView.RepaintAll();
    }

    private static void ClearSceneDirtiness(Scene scene)
    {
        MethodInfo method = typeof(EditorSceneManager).GetMethod(
            "ClearSceneDirtiness",
            BindingFlags.Static | BindingFlags.NonPublic);
        if (method == null)
            throw new InvalidOperationException(
                "EditorSceneManager.ClearSceneDirtiness is unavailable.");
        method.Invoke(null, new object[] { scene });
    }

    private static string MeasureDifference(
        Omni.Verification.LightingVerificationCaptureService.Capture before,
        Omni.Verification.LightingVerificationCaptureService.Capture after,
        bool useReceiverMask)
    {
        if (before == null || after == null ||
            before.Width != after.Width || before.Height != after.Height)
        {
            throw new ArgumentException("Capture dimensions must match.");
        }

        const float changedThreshold = 0.0001f;
        int sampleCount = 0;
        int changedCount = 0;
        double differenceSum = 0d;
        float maximumDifference = 0f;
        for (int index = 0; index < before.Pixels.Length; index++)
        {
            if (useReceiverMask && (!before.Mask[index] || !after.Mask[index]))
                continue;

            Color first = before.Pixels[index];
            Color second = after.Pixels[index];
            float difference = Mathf.Max(
                Mathf.Abs(first.r - second.r),
                Mathf.Max(
                    Mathf.Abs(first.g - second.g),
                    Mathf.Abs(first.b - second.b)));
            sampleCount++;
            maximumDifference = Mathf.Max(maximumDifference, difference);
            differenceSum += difference;
            if (difference > changedThreshold)
                changedCount++;
        }

        float changedRatio = sampleCount > 0
            ? (float)changedCount / sampleCount
            : 0f;
        float meanDifference = sampleCount > 0
            ? (float)(differenceSum / sampleCount)
            : 0f;
        return string.Format(
            CultureInfo.InvariantCulture,
            "samples={0}, changed={1}, changedRatio={2:F6}, mean={3:F6}, max={4:F6}",
            sampleCount,
            changedCount,
            changedRatio,
            meanDifference,
            maximumDifference);
    }
}
