#if UNITY_EDITOR
using System.Reflection;
using System.Text;
using Omni;
using Omni.Core;
using ScaleSpace.Render;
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
    private const string MenuPath = "Omni/Debug/選択中Rendererのワープ状態をダンプ";
    private const string Missing = "<なし>";

    [MenuItem(MenuPath)]
    private static void Dump()
    {
        GameObject[] selection = Selection.gameObjects;
        if (selection.Length == 0)
        {
            Debug.LogWarning("[OmniDiag] Rendererを含むGameObjectを1つ以上選択してから実行してください。");
            return;
        }

        var report = new StringBuilder();
        report.AppendLine("=== [OmniDiag] Radialワープ状態ダンプ 開始 ===");
        DumpEnvironment(report);

        for (int i = 0; i < selection.Length; i++)
        {
            var renderer = selection[i].GetComponent<Renderer>();
            if (renderer == null)
            {
                report.AppendLine($"[Skip] '{selection[i].name}' にRendererコンポーネントがありません。");
                continue;
            }

            DumpRenderer(report, renderer);
        }

        report.AppendLine("=== [OmniDiag] Radialワープ状態ダンプ 終了 ===");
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
            report.AppendLine("[Env] アクティブなSceneViewカメラが見つかりません。");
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
        report.AppendLine(
            $"[Env] Targets総数={RadialGlobalRenderSystem.Targets.Count} " +
            $"TerrainTargets総数={RadialGlobalRenderSystem.TerrainTargets.Count}");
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
        report.AppendLine(
            $"[{name}] LogicalTransform配下={logicalTransform != null} " +
            $"owner={(logicalTransform != null ? GetPath(logicalTransform.transform) : Missing)}");
        if (logicalTransform != null)
        {
            bool worldOk = logicalTransform.TryGetWorldLogicalAffine(
                out LogicalPosition3 worldPos, out LogicalMatrix3x3 _);
            report.AppendLine(
                $"[{name}] LogicalTransform.TryGetWorldLogicalAffine 成功={worldOk} " +
                $"worldPos={(worldOk ? DescribeLogicalPosition(worldPos) : Missing)}");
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

        report.AppendLine(
            $"[{name}] s_Targetsに含まれる={inTargets} " +
            $"IsWarpExcluded={RadialGlobalRenderSystem.IsWarpExcluded(renderer)} " +
            $"IsRigidAnchorWarp={RadialGlobalRenderSystem.IsRigidAnchorWarp(renderer)}");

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
            report.AppendLine($"[{renderer.name}] SceneViewカメラが無いためTryCreate再現をスキップします。");
            return;
        }

        Transform radialCenter = sceneView.camera.transform;
        bool created = Omni.RadialTransform.TryCreate(
            radialCenter, target, out Omni.RadialTransform result);
        report.AppendLine(
            $"[{renderer.name}] RadialTransform.TryCreate(SceneViewCamera基準) 成功={created}");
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
            report.AppendLine(
                $"[{renderer.name}] 内部メソッドをリフレクションで取得できませんでした" +
                "（RadialTransformのシグネチャが変わった可能性があります）。");
            return;
        }

        bool targetResolved = (bool)resolveAnchor.Invoke(null, new object[] { target, null });
        bool centerResolved = (bool)resolveAnchor.Invoke(null, new object[] { radialCenter, null });
        bool floatOriginResolved = (bool)resolveFloatOriginCenter.Invoke(
            null, new object[] { radialCenter.position, null });

        report.AppendLine(
            $"[{renderer.name}]   ①target側TryResolveLogicalAnchor={targetResolved} " +
            $"①center側TryResolveLogicalAnchor={centerResolved} " +
            $"②TryResolveFloatOriginCenter={floatOriginResolved}");

        string branch = !targetResolved
            ? "③floatフォールバック（targetがLogicalTransformを解決できない）"
            : targetResolved && centerResolved
                ? "①LogicalAnchor同士（center側もLogicalTransformを解決できた）"
                : targetResolved && floatOriginResolved
                    ? "②FloatOrigin中心（centerはLogicalTransformを持たないため代用）"
                    : "③floatフォールバック（①②とも失敗し、TransformObjectToWorld基準へ落ちる）";
        report.AppendLine($"[{renderer.name}]   → 推定経路: {branch}");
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
            return "<未設定>";
        }
        return block.GetFloat(property).ToString("R");
    }

    private static string DescribeBlockVector(MaterialPropertyBlock block, string property)
    {
        if (!block.HasVector(property))
        {
            return "<未設定>";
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
