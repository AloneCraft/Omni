#if UNITY_EDITOR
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
/// 収集状態・<see cref="Omni.Logical.Transform"/>の位置解決結果を並べて比較できます。
/// </para>
/// <para>
/// 最重要なのは<c>_RadialGlobal_UseRadialTransform</c>です。これが0のRendererは
/// LogicalなRadial packetを受け取れなかったため、意図的にUnityのnative非ワープ経路へ
/// 縮退しています。絶対float座標へ戻すフォールバックはありません。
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
            $"{cam.GetComponent<Omni.Logical.Transform>() != null}");
        report.AppendLine(
            $"[Env] RadialGlobalRenderSystem.SupportsSceneViewLogicalViewport()=" +
            $"{RadialGlobalRenderSystem.SupportsSceneViewViewport()}");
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

        var logicalTransform = t.GetComponentInParent<Omni.Logical.Transform>(true);
        report.AppendLine(OmniL10n.Tr(
            "[{0}] under Omni.Logical.Transform={1} owner={2}",
            name, logicalTransform != null, logicalTransform != null ? GetPath(logicalTransform.transform) : Missing));
        if (logicalTransform != null)
        {
            bool worldOk = logicalTransform.TryGetWorldAffine(
                out Omni.Logical.Position3 worldPos, out Omni.Logical.Matrix3x3 _);
            report.AppendLine(OmniL10n.Tr(
                "[{0}] Omni.Logical.Transform.TryGetWorldAffine succeeded={1} worldPos={2}",
                name, worldOk, worldOk ? DescribePosition(worldPos) : Missing));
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
            $"UseRigidAnchor={DescribeBlockFloat(block, "_RadialGlobal_UseRigidAnchor")}");
        report.AppendLine(
            $"[{name}]   RadialTransformRelative={DescribeBlockVector(block, "_RadialGlobal_RadialTransformRelative")} " +
            $"RadialTransformExponents={DescribeBlockVector(block, "_RadialGlobal_RadialTransformExponents")}");
        report.AppendLine(
            $"[{name}]   BasisRow0={DescribeBlockVector(block, "_RadialGlobal_RadialTransformBasisRow0")} " +
            $"NormalRow0={DescribeBlockVector(block, "_RadialGlobal_RadialTransformNormalRow0")}");
        report.AppendLine(
            $"[{name}]   EyeRelative={DescribeBlockVector(block, "_RadialGlobal_EyeRelative")} " +
            $"EyeRelativeExponent={DescribeBlockFloat(block, "_RadialGlobal_EyeRelativeExponent")}");
        report.AppendLine(
            $"[{name}]   ViewRow0={DescribeBlockVector(block, "_RadialGlobal_ViewRow0")} " +
            $"ViewRow1={DescribeBlockVector(block, "_RadialGlobal_ViewRow1")} " +
            $"ViewRow2={DescribeBlockVector(block, "_RadialGlobal_ViewRow2")}");
        report.AppendLine(
            $"[{name}]   Mode={DescribeBlockFloat(block, "_RadialGlobal_Mode")} " +
            $"RadialScale={DescribeBlockFloat(block, "_RadialGlobal_RadialScale")} " +
            $"LinearRadius={DescribeBlockFloat(block, "_RadialGlobal_LinearRadius")} " +
            $"Log2ViewScale={DescribeBlockFloat(block, "_RadialGlobal_Log2ViewScale")}");

        DumpTryCreateReplay(report, renderer, t);
    }

    /// <summary>
    /// <see cref="Omni.Rendering.Radial.DrawTransform.TryCreate(Transform,Transform,out Omni.Rendering.Radial.DrawTransform)"/>を
    /// SceneViewカメラのTransformを基準中心として再現し、camera-relativeなLogical描画姿勢を
    /// 構成できるか確認します。
    /// </summary>
    /// <remarks>
    /// 実際のワープ中心はSceneViewカメラと同じLogical基準で解決されます。
    /// 診断では生成済みのmantissa/exponentだけを表示し、旧座標系への復元は行いません。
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
        bool created = Omni.Rendering.Radial.DrawTransform.TryCreate(
            radialCenter, target, out Omni.Rendering.Radial.DrawTransform result);
        report.AppendLine(OmniL10n.Tr(
            "[{0}] Omni.Rendering.Radial.DrawTransform.TryCreate(relative to SceneViewCamera) succeeded={1}", renderer.name, created));
        if (created)
        {
            report.AppendLine(
                $"[{renderer.name}]   RelativePositionMantissa={result.RelativePositionMantissa} " +
                $"RelativePositionExponent={result.RelativePositionExponent} " +
                $"PrecisionGuaranteed={result.PrecisionGuaranteed}");
        }

        report.AppendLine(OmniL10n.Tr(
            "[{0}]   camera-relative Logical pose is encoded without an absolute float world position.",
            renderer.name));
    }

    private static string DescribePosition(in Omni.Logical.Position3 position)
    {
        return position.ToString();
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
