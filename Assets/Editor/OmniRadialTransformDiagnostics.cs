#if UNITY_EDITOR
using System.Reflection;
using System.Text;
using Omni;
using Omni.Core;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 対数レンダリングでLogicalTransform配下のオブジェクトが描画されない件の、
/// 実行時状態のダンプ専用の一時的な診断ツールです。原因が判明したら削除してください。
/// </summary>
/// <remarks>
/// <para>
/// 「見えるRenderer」と「見えないRenderer」を両方選択してから実行すると、両者の
/// MaterialPropertyBlockの<c>_RadialGlobal_*</c>値・<see cref="RadialGlobalRenderSystem"/>の
/// 収集状態・<see cref="LogicalTransform"/>の位置解決結果を並べて比較できます。
/// </para>
/// <para>
/// 最重要なのは<c>_RadialGlobal_UseRadialTransform</c>です。これが0のまま描画されている
/// Rendererは、<see cref="Omni.RadialTransform.TryCreate(Transform,Transform,out Omni.RadialTransform)"/>
/// のfloatフォールバック（<c>TransformObjectToWorld</c>基準）へ落ちており、
/// LogicalTransformが保持する実位置とは無関係な座標で描かれています。
/// </para>
/// </remarks>
public static class OmniRadialTransformDiagnostics
{
    private const string MenuPath = "Omni/Debug/Dump Warp State of Selected Renderer(s)";
    private static string Missing => OmniL10n.Tr("<none>");

    [MenuItem(MenuPath)]
    private static void Dump()
    {
        GameObject[] selection = Selection.gameObjects;
        if (selection.Length == 0)
        {
            Debug.LogWarning(OmniL10n.Tr("[OmniDiag] Select one or more GameObjects with a Renderer before running this."));
            return;
        }

        var report = new StringBuilder();
        report.AppendLine(OmniL10n.Tr("=== [OmniDiag] Radial warp state dump: start ==="));
        DumpEnvironment(report);

        for (int i = 0; i < selection.Length; i++)
        {
            var renderer = selection[i].GetComponent<Renderer>();
            if (renderer == null)
            {
                report.AppendLine(OmniL10n.Tr("[Skip] '{0}' has no Renderer component.", selection[i].name));
                continue;
            }

            DumpRenderer(report, renderer);
        }

        report.AppendLine(OmniL10n.Tr("=== [OmniDiag] Radial warp state dump: end ==="));
        Debug.Log(report.ToString());
    }

    private static void DumpEnvironment(StringBuilder report)
    {
        report.AppendLine($"[Env] Application.isPlaying={Application.isPlaying}");
        report.AppendLine(
            $"[Env] LogicalFloatOrigin.Origin={LogicalFloatOrigin.Origin} " +
            $"Revision={LogicalFloatOrigin.Revision} Suspended={LogicalFloatOrigin.Suspended}");

        SceneView sceneView = SceneView.lastActiveSceneView;
        if (sceneView == null || sceneView.camera == null)
        {
            report.AppendLine(OmniL10n.Tr("[Env] No active SceneView camera was found."));
            return;
        }

        Camera cam = sceneView.camera;
        report.AppendLine(
            $"[Env] SceneViewCamera pos={cam.transform.position} near={cam.nearClipPlane} " +
            $"far={cam.farClipPlane} orthographic={cam.orthographic}");
        report.AppendLine(
            $"[Env] SceneViewCamera hasLogicalTransform=" +
            $"{cam.GetComponent<LogicalTransform>() != null}");
        report.AppendLine(
            $"[Env] RadialGlobalRenderSystem.SupportsSceneViewLogicalViewport()=" +
            $"{RadialGlobalRenderSystem.SupportsSceneViewLogicalViewport()}");
        report.AppendLine(OmniL10n.Tr(
            "[Env] Targets total={0} TerrainTargets total={1}",
            RadialGlobalRenderSystem.Targets.Count, RadialGlobalRenderSystem.TerrainTargets.Count));
    }

    private static void DumpRenderer(StringBuilder report, Renderer renderer)
    {
        Transform t = renderer.transform;
        string name = renderer.name;
        report.AppendLine($"--- [{name}] path={GetPath(t)} ---");
        report.AppendLine(
            $"[{name}] transform.position={t.position} localPosition={t.localPosition} " +
            $"lossyScale={t.lossyScale}");
        report.AppendLine(
            $"[{name}] Renderer forceRenderingOff={renderer.forceRenderingOff} " +
            $"isVisible={renderer.isVisible} enabled={renderer.enabled} bounds={renderer.bounds}");

        var logicalTransform = t.GetComponentInParent<LogicalTransform>(true);
        report.AppendLine(OmniL10n.Tr(
            "[{0}] under LogicalTransform={1} owner={2}",
            name, logicalTransform != null, logicalTransform != null ? GetPath(logicalTransform.transform) : Missing));
        if (logicalTransform != null)
        {
            bool worldOk = logicalTransform.TryGetWorldLogicalAffine(
                out LogicalPosition3 worldPos, out LogicalMatrix3x3 _);
            report.AppendLine(OmniL10n.Tr(
                "[{0}] LogicalTransform.TryGetWorldLogicalAffine succeeded={1} worldPos={2}",
                name, worldOk, worldOk ? DescribeLogicalPosition(worldPos) : Missing));
        }

        Material mat = renderer.sharedMaterial;
        report.AppendLine(
            $"[{name}] Material='{(mat != null ? mat.name : Missing)}' " +
            $"shader='{(mat != null && mat.shader != null ? mat.shader.name : Missing)}'");

        bool inTargets = false;
        var targets = RadialGlobalRenderSystem.Targets;
        for (int i = 0; i < targets.Count; i++)
        {
            if (targets[i] == renderer)
            {
                inTargets = true;
                break;
            }
        }

        report.AppendLine(OmniL10n.Tr(
            "[{0}] contained in s_Targets={1} IsWarpExcluded={2} IsRigidAnchorWarp={3}",
            name, inTargets, RadialGlobalRenderSystem.IsWarpExcluded(renderer), RadialGlobalRenderSystem.IsRigidAnchorWarp(renderer)));

        var block = new MaterialPropertyBlock();
        renderer.GetPropertyBlock(block);
        report.AppendLine($"[{name}] PropertyBlock isEmpty={block.isEmpty}");
        report.AppendLine(
            $"[{name}]   UseRadialTransform={DescribeBlockFloat(block, "_RadialGlobal_UseRadialTransform")} " +
            $"UseRigidAnchor={DescribeBlockFloat(block, "_RadialGlobal_UseRigidAnchor")} " +
            $"UseObjectRelative={DescribeBlockFloat(block, "_RadialGlobal_UseObjectRelative")}");
        report.AppendLine(
            $"[{name}]   RadialTransformRelative={DescribeBlockVector(block, "_RadialGlobal_RadialTransformRelative")} " +
            $"RadialTransformExponents={DescribeBlockVector(block, "_RadialGlobal_RadialTransformExponents")}");
        report.AppendLine(
            $"[{name}]   BasisRow0={DescribeBlockVector(block, "_RadialGlobal_RadialTransformBasisRow0")}");
        report.AppendLine(
            $"[{name}]   ObjectRelativeHi={DescribeBlockVector(block, "_RadialGlobal_ObjectRelativeHi")} " +
            $"ObjectRelativeLo={DescribeBlockVector(block, "_RadialGlobal_ObjectRelativeLo")}");
        report.AppendLine(
            $"[{name}]   CameraPos={DescribeBlockVector(block, "_RadialGlobal_CameraPos")} " +
            $"CameraPosLo={DescribeBlockVector(block, "_RadialGlobal_CameraPosLo")}");
        report.AppendLine(
            $"[{name}]   Mode={DescribeBlockFloat(block, "_RadialGlobal_Mode")} " +
            $"RadialScale={DescribeBlockFloat(block, "_RadialGlobal_RadialScale")} " +
            $"LinearRadius={DescribeBlockFloat(block, "_RadialGlobal_LinearRadius")} " +
            $"Log2ViewScale={DescribeBlockFloat(block, "_RadialGlobal_Log2ViewScale")}");

        DumpTryCreateReplay(report, renderer, t);
    }

    /// <summary>
    /// <see cref="Omni.RadialTransform.TryCreate(Transform,Transform,out Omni.RadialTransform)"/>を
    /// SceneViewカメラのTransformを基準中心として再現し、内部でどの分岐（LogicalAnchor同士 /
    /// FloatOrigin中心 / floatフォールバック）を通ったかを切り分けます。
    /// </summary>
    /// <remarks>
    /// 実際のワープ中心（隠しSceneView用アンカーや基準カメラのRadialCamera）はLogicalTransformを
    /// 持たない点でSceneViewカメラ自身と等価なので、代用として問題ありません。
    /// <see cref="Omni.RadialTransform"/>の分岐選択ロジック自体は<c>private static</c>のため、
    /// リフレクションで直接呼び出して切り分けます（診断専用・一時的な用途）。
    /// </remarks>
    private static void DumpTryCreateReplay(StringBuilder report, Renderer renderer, Transform target)
    {
        SceneView sceneView = SceneView.lastActiveSceneView;
        if (sceneView == null || sceneView.camera == null)
        {
            report.AppendLine(OmniL10n.Tr(
                "[{0}] Skipping the TryCreate replay because there is no SceneView camera.", renderer.name));
            return;
        }

        Transform radialCenter = sceneView.camera.transform;
        bool created = Omni.RadialTransform.TryCreate(
            radialCenter, target, out Omni.RadialTransform result);
        report.AppendLine(OmniL10n.Tr(
            "[{0}] RadialTransform.TryCreate(relative to SceneViewCamera) succeeded={1}", renderer.name, created));
        if (created)
        {
            report.AppendLine(
                $"[{renderer.name}]   RelativePositionMantissa={result.RelativePositionMantissa} " +
                $"RelativePositionExponent={result.RelativePositionExponent} " +
                $"PrecisionGuaranteed={result.PrecisionGuaranteed}");
        }

        System.Type type = typeof(Omni.RadialTransform);
        MethodInfo resolveAnchor = type.GetMethod(
            "TryResolveLogicalAnchor", BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo resolveFloatOriginCenter = type.GetMethod(
            "TryResolveFloatOriginCenter", BindingFlags.NonPublic | BindingFlags.Static);
        if (resolveAnchor == null || resolveFloatOriginCenter == null)
        {
            report.AppendLine(OmniL10n.Tr(
                "[{0}] Could not get the internal methods via reflection " +
                "(RadialTransform's signature may have changed).", renderer.name));
            return;
        }

        bool targetResolved = (bool)resolveAnchor.Invoke(null, new object[] { target, null });
        bool centerResolved = (bool)resolveAnchor.Invoke(null, new object[] { radialCenter, null });
        bool floatOriginResolved = (bool)resolveFloatOriginCenter.Invoke(
            null, new object[] { radialCenter.position, null });

        report.AppendLine(OmniL10n.Tr(
            "[{0}]   ①target-side TryResolveLogicalAnchor={1} " +
            "①center-side TryResolveLogicalAnchor={2} " +
            "②TryResolveFloatOriginCenter={3}",
            renderer.name, targetResolved, centerResolved, floatOriginResolved));

        string branch = !targetResolved
            ? OmniL10n.Tr("③float fallback (target could not resolve a LogicalTransform)")
            : targetResolved && centerResolved
                ? OmniL10n.Tr("①LogicalAnchor-to-LogicalAnchor (the center side also resolved a LogicalTransform)")
                : targetResolved && floatOriginResolved
                    ? OmniL10n.Tr("②FloatOrigin center (center has no LogicalTransform, used as a substitute)")
                    : OmniL10n.Tr("③float fallback (both ① and ② failed, falling back to TransformObjectToWorld)");
        report.AppendLine(OmniL10n.Tr("[{0}]   → Estimated path: {1}", renderer.name, branch));
    }

    private static string DescribeLogicalPosition(in LogicalPosition3 position)
    {
        return $"({position.Value.X.ToDouble():G17}, " +
            $"{position.Value.Y.ToDouble():G17}, {position.Value.Z.ToDouble():G17})";
    }

    private static string DescribeBlockFloat(MaterialPropertyBlock block, string property)
    {
        if (!block.HasFloat(property))
        {
            return OmniL10n.Tr("<not set>");
        }
        return block.GetFloat(property).ToString("R");
    }

    private static string DescribeBlockVector(MaterialPropertyBlock block, string property)
    {
        if (!block.HasVector(property))
        {
            return OmniL10n.Tr("<not set>");
        }
        return block.GetVector(property).ToString("G6");
    }

    private static string GetPath(Transform t)
    {
        var builder = new StringBuilder(t.name);
        Transform current = t.parent;
        while (current != null)
        {
            builder.Insert(0, current.name + "/");
            current = current.parent;
        }
        return builder.ToString();
    }
}
#endif
