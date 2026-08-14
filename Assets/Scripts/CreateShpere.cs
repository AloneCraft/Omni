using ScaleSpace.Render;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// Sphere列の状態計算と子Sphereへの反映を共有する、Unityコンポーネントではない共通ロジックです。
/// CameraCombinationVerificationの各生成Rootでは、具体的なFloatCreateSphereまたはLogicalCreateSphereから使用します。
/// </summary>
/// <typeparam name="TState">直径と中心距離を表す派生ロジック固有の生成状態。</typeparam>
public abstract class CreateSphere<TState>
{
    protected const float DefaultGrowthRatio = 2f;
    protected const float InitialFloatDiameter = 0.001f;
    protected const float InitialFloatDistance = 3f;
    protected const float GapFactor = 1.5f;

    /// <summary>直径の成長率(N倍)。既定は2倍で、派生クラスがインスタンスごとに上書きできます。</summary>
    protected virtual float GrowthRatio => DefaultGrowthRatio;

    /// <summary>
    /// Root直下のSphere列を現在のMaterial・Countへ同期します。
    /// </summary>
    /// <param name="root">Sphere列の親Transform。nullは無効です。</param>
    /// <param name="material">各Sphereへ設定する共有Material。nullの場合はMaterialを外します。</param>
    /// <param name="count">生成数。負値は0として扱います。</param>
    /// <param name="labelFont">
    /// 直径・中心距離ラベルに使うフォント。nullならラベルは作りません（既定はオプトイン、
    /// 未設定の既存シーンの見た目を変えないため）。
    /// </param>
    /// <param name="labelMaterial">
    /// ラベルに使うマテリアル。null なら <paramref name="labelFont"/> の既定マテリアルを使います。
    /// 対数(Radial)表示でも球と一致させたい場合は、Omni で対数変換済みのマテリアルを渡してください。
    /// </param>
    /// <param name="reason">失敗時の理由。成功時はnullです。</param>
    /// <returns>全Sphereを同期できた場合はtrueです。</returns>
    public bool Regenerate(
        Transform root, Material material, int count,
        TMP_FontAsset labelFont, Material labelMaterial, out string reason)
    {
        if (root == null)
        {
            reason = "RootのTransformがありません。";
            return false;
        }

        if (!CanGenerate(root, out reason))
        {
            return false;
        }

        ApplyRootTilt(root);
        int safeCount = Mathf.Max(0, count);
        if (root.childCount != safeCount)
        {
            DestroyAllChildren(root);
        }

        if (!TryCreateInitialState(out TState state))
        {
            reason = "Sphere列の初期値を作成できませんでした。";
            return false;
        }

        for (int index = 0; index < safeCount; index++)
        {
            Transform child = index < root.childCount ? root.GetChild(index) : CreateSphereChild(root);
            if (!TryApplyState(child, in state, out string displayName))
            {
                reason = $"{index}番目のSphereへ生成状態を適用できませんでした。";
                return false;
            }

            child.name = displayName;
            MeshRenderer renderer = child.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = ResolveRadialMaterialIfAvailable(material);
            }

            if (labelFont != null)
            {
                EnsureLabel(child, displayName, labelFont, labelMaterial);
            }

            if (index + 1 < safeCount)
            {
                // 同一変数をin/outへ渡すと、out初期化で現在状態まで失われます。
                // 次状態は別変数で受けてから更新します。
                if (!TryAdvance(in state, out TState nextState))
                {
                    reason = $"{index + 1}番目のSphereの生成値が表現範囲を超えました。";
                    return false;
                }

                state = nextState;
            }
        }

        reason = null;
        return true;
    }

    /// <summary>Rootと直下子が生成器の契約を満たすか確認します。</summary>
    protected virtual bool CanGenerate(Transform root, out string reason)
    {
        reason = null;
        return true;
    }

    /// <summary>最初のSphereの生成状態を作成します。</summary>
    protected abstract bool TryCreateInitialState(out TState state);

    /// <summary>現在の生成状態をSphereへ設定し、Hierarchy表示名を返します。</summary>
    protected abstract bool TryApplyState(Transform child, in TState state, out string displayName);

    /// <summary>次のSphere用の直径・中心距離を計算します。</summary>
    protected abstract bool TryAdvance(in TState state, out TState nextState);

    /// <summary>球列の共通接線方向へRootを傾けます。</summary>
    protected virtual void ApplyRootTilt(Transform root)
    {
        float limitRatio = Mathf.Clamp((GrowthRatio - 1f) / (GrowthRatio + 1f), -1f, 1f);
        float theta = Mathf.Asin(limitRatio);
        Vector3 tangentDirection = new(0f, Mathf.Sin(theta), Mathf.Cos(theta));
        Vector3 targetDirection = new(0f, 0f, Mathf.Cos(theta));
        root.localRotation = Quaternion.FromToRotation(tangentDirection, targetDirection);
    }

    /// <summary>
    /// <paramref name="material"/> に Radial（対数）変換済みの版があれば、そちらを返します。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 生成Radialマテリアルは、ワープが恒等（<c>_RadialGlobal_Mode</c>が未設定/-1、または
    /// RadialCameraを持たないカメラで描画される場合）でも、実座標へそのままフォールバックする
    /// ため常に元マテリアルと同じ見た目になります。したがって「現在シーンがRadial表示中か」を
    /// 判定する必要はなく、生成済みの版があれば無条件に使って安全です。
    /// </para>
    /// <para>
    /// このメソッドが無いと、Sphere再生成のたびに（本メソッドを経由せず）Inspectorで指定した
    /// 生の（非Radial）Materialがそのまま書き戻され、以前「放射を適用」で行った変換が
    /// 巻き戻ります。<see cref="ScaleSpace.Render.RadialGlobalRenderSystem"/>は
    /// LogicalTransform配下で非Radialマテリアルを検出すると、Radialカメラでの描画時に
    /// そのRendererを一時的に非表示にする安全機構を持つため（誤った位置に描かれるより
    /// 消える方が安全という設計）、症状としては「対数レンダリングに切り替えると
    /// 球が消える」という形で現れます。
    /// </para>
    /// </remarks>
    private static Material ResolveRadialMaterialIfAvailable(Material material)
    {
#if UNITY_EDITOR
        if (material == null)
        {
            return null;
        }

        string srcPath = AssetDatabase.GetAssetPath(material);
        if (string.IsNullOrEmpty(srcPath) ||
            Omni.Converter.RadialSourceResolver.IsGeneratedPath(srcPath))
        {
            // アセット化されていない（実行時生成物）か、既にRadial版そのもの。
            return material;
        }

        string omniPath = Omni.Converter.RadialMaterialConverter.GetOmniMaterialOutputPath(material);
        if (string.IsNullOrEmpty(omniPath))
        {
            return material;
        }

        Material radialMaterial = AssetDatabase.LoadAssetAtPath<Material>(omniPath);
        return radialMaterial != null ? radialMaterial : material;
#else
        return material;
#endif
    }

    private static Transform CreateSphereChild(Transform root)
    {
        GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.transform.SetParent(root, false);
        return sphere.transform;
    }

    /// <summary>
    /// 球の表面に貼り付く直径・中心距離ラベルを、球の子として作成または更新します。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 位置と向きは <see cref="SphereLabelBillboard"/> が毎フレーム球面上のカメラ最寄り点へ
    /// 追従させるので、ここでは中身（文字・フォント・マテリアル）だけを設定します。
    /// </para>
    /// <para>
    /// マテリアルは <see cref="Renderer.sharedMaterial"/> ではなく
    /// <see cref="TMP_Text.fontSharedMaterial"/> 経由で設定します。TextMeshPro は自身の
    /// マテリアル同期ロジックを持ち、Renderer へ直接書いた値は後で上書きされるためです。
    /// </para>
    /// </remarks>
    private static void EnsureLabel(
        Transform sphere, string displayName, TMP_FontAsset labelFont, Material labelMaterial)
    {
        SphereLabelBillboard billboard = sphere.GetComponentInChildren<SphereLabelBillboard>(true);
        TextMeshPro label;

        if (billboard == null)
        {
            var labelObject = new GameObject("Label");
            labelObject.transform.SetParent(sphere, false);
            billboard = labelObject.AddComponent<SphereLabelBillboard>();
            label = labelObject.AddComponent<TextMeshPro>();
            label.alignment = TextAlignmentOptions.Center;
            label.enableAutoSizing = true;
            label.fontSizeMin = 0.01f;
            label.fontSizeMax = 4f;

            // 半径0.5基準のローカル空間で、球の直径におおむね収まる矩形にします。
            // 親の一様スケール（直径）がそのまま実寸へ変換してくれます。
            RectTransform rectTransform = label.rectTransform;
            rectTransform.sizeDelta = new Vector2(0.8f, 0.4f);

            // 影を落とす／受けると、シーン内の各ライトのシャドウマップ描画でも
            // OnWillRenderObject が呼ばれてしまいます。SphereLabelBillboard はそのたびに
            // Camera.current（＝そのライトの投影カメラ）を向いてしまい、本来のビュー
            // カメラとは無関係な位置へ書き換えられます（実機で確認済みの不具合）。
            // ラベルは影の授受と無関係なので、両方切って余計な描画パスを起こさせません。
            MeshRenderer labelRenderer = label.GetComponent<MeshRenderer>();
            if (labelRenderer != null)
            {
                labelRenderer.shadowCastingMode = ShadowCastingMode.Off;
                labelRenderer.receiveShadows = false;

                // SphereLabelBillboard が毎フレーム登録し直すが、生成直後の1フレーム目
                // (まだ OnWillRenderObject が呼ばれる前)から剛体アンカーで描かれるよう
                // 先に登録しておく。
                RadialGlobalRenderSystem.SetRigidAnchorWarp(labelRenderer, true);
            }
        }
        else
        {
            label = billboard.GetComponent<TextMeshPro>();
        }

        // ラベルはシーンへ保存しません。位置・向きは SphereLabelBillboard が
        // OnWillRenderObject でカメラに応じて毎回書き直す派生データであり、保存対象のままだと
        // シーンビューが再描画されるたびに全ラベルのTransform書き込みがシーンをdirtyにし続け、
        // Undoしても未保存マーク(*)が消えなくなります（実際に踏んだ不具合）。
        // 生成側（CreateSphereBehaviourのOnEnable/OnValidateからのRegenerate）が
        // シーン読み込みのたびに作り直すため、保存しなくても失われません。
        // 既存シーンに保存済みのラベルもこの経路を通るので、ここで毎回付け直します。
        billboard.gameObject.hideFlags = HideFlags.DontSaveInEditor;

        // カンマ区切りの表示名（"直径Xm,距離Ym"）から漢字を除いて2行に割ります。
        // Hierarchy上の名前(displayName、child.name)には漢字を残したまま、
        // 3Dラベルの表示だけを簡略化します。Float/Logical それぞれの数値フォーマットを
        // 二重に持たずに済むよう、既に計算済みの displayName をそのまま流用します。
        label.text = displayName.Replace("直径", string.Empty).Replace("距離", string.Empty).Replace(",", "\n");
        label.font = labelFont;
        label.fontSharedMaterial = labelMaterial != null ? labelMaterial : labelFont.material;

        // TextMeshPro は通常「次にカメラが描画する直前」にジオメトリを生成しますが、
        // Editor の編集中(Play していない状態)ではその契機が保証されません。生成直後に
        // ここで明示的に確定させておかないと、頂点数 0 の空メッシュのまま放置され、
        // シーンビューに何も表示されない状態になります(実測で確認済み)。
        label.ForceMeshUpdate(true, true);
    }

    private static void DestroyAllChildren(Transform root)
    {
        for (int index = root.childCount - 1; index >= 0; index--)
        {
            GameObject child = root.GetChild(index).gameObject;
            if (Application.isPlaying)
            {
                Object.Destroy(child);
            }
            else
            {
#if UNITY_EDITOR
                Object.DestroyImmediate(child);
#else
                Object.Destroy(child);
#endif
            }
        }
    }
}

/// <summary>
/// 既存シーン互換用のSphere生成器です。新規RootにはFloatCreateSphereまたはLogicalCreateSphereを使用します。
/// </summary>
[ExecuteAlways]
public sealed class CreateShpere : CreateSphereBehaviour
{
    // 既存CreateShpereのシーンYAMLと同じフィールド名を維持します。
    [SerializeField] private Material Material;
    [SerializeField] private int Count = 20;
    [SerializeField] private TMP_FontAsset LabelFont;
    [SerializeField] private Material LabelMaterial;

    private readonly FloatCreateSphere.Generator m_FloatGenerator = new();
    private readonly LogicalCreateSphere.Generator m_LogicalGenerator = new();



    protected override bool TryRegenerate(out string reason)
    {
        return TryGetComponent(out Omni.LogicalTransform _)
            ? m_LogicalGenerator.Regenerate(
                transform, Material, Count, LabelFont, LabelMaterial, out reason)
            : m_FloatGenerator.Regenerate(
                transform, Material, Count, LabelFont, LabelMaterial, out reason);
    }
}