using System.Collections.Generic;
using TMPro;
using UnityEngine;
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

    private readonly List<SphereLabelEntry> m_Labels = new();
    private GameObject m_Prefab;

    /// <summary>直径の成長率(N倍)。既定は2倍で、派生クラスがインスタンスごとに上書きできます。</summary>
    protected virtual float GrowthRatio => DefaultGrowthRatio;

    /// <summary>
    /// 直近の<see cref="Regenerate"/>で生成した球のラベル一覧です。
    /// 画面座標オーバーレイ(<see cref="SphereLabelOverlayRenderer"/>)がここから直接読みます。
    /// </summary>
    internal IReadOnlyList<SphereLabelEntry> Labels => m_Labels;

    /// <summary>各Sphereとして生成するPrefabを設定します。</summary>
    internal void SetPrefab(GameObject prefab)
    {
        m_Prefab = prefab;
    }

    /// <summary>
    /// Root直下のSphere列を現在のMaterial・Countへ同期します。
    /// </summary>
    /// <param name="root">Sphere列の親Transform。nullは無効です。</param>
    /// <param name="material">各Sphereへ設定する共有Material。nullならPrefabの割り当てをそのまま残します。</param>
    /// <param name="count">生成数。負値は0として扱います。</param>
    /// <param name="reason">失敗時の理由。成功時はnullです。</param>
    /// <returns>全Sphereを同期できた場合はtrueです。</returns>
    public bool Regenerate(Transform root, Material material, int count, out string reason)
    {
        // 失敗時に古いラベル情報を表示し続けないよう、判定より前にクリアします。
        m_Labels.Clear();

        if (root == null)
        {
            reason = "RootのTransformがありません。";
            return false;
        }

        if (m_Prefab == null)
        {
            reason = "Prefabが設定されていません。";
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

            // materialがnullのときは書き換えません。無条件に代入すると、Prefabが持っている
            // マテリアル（Radial変換済みであることが期待される）をnullで潰してしまい、
            // Radialカメラでは「マテリアル未対応」として非表示にされてしまいます。
            MeshRenderer renderer = child.GetComponent<MeshRenderer>();
            if (renderer != null && material != null)
            {
                renderer.sharedMaterial = ResolveRadialMaterialIfAvailable(material);
            }

            // 旧ビルボード方式(TextMeshProを子に持つ3Dラベル)の残骸を破棄します。ラベルは
            // 今後IMGUIオーバーレイ(SphereLabelOverlayRenderer)が描画するため、球の子には
            // 不要です。HideFlags.DontSaveInEditorが効いていなかった時期に生成されたラベルが
            // 通常の子としてシーンへ保存されてしまっているため、この自己修復コードでシーンを
            // 開くだけで自動的に取り除かれます。
            DestroyLegacyLabelChildren(child);
            m_Labels.Add(new SphereLabelEntry(child, ToOverlayText(displayName)));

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

    private Transform CreateSphereChild(Transform root)
    {
        GameObject instance = Object.Instantiate(m_Prefab, root, false);
        return instance.transform;
    }

    /// <summary>カンマ区切りの表示名（"直径Xm,距離Ym"）から漢字を除いて2行に割ります。</summary>
    /// <remarks>
    /// Hierarchy上の名前(displayName、child.name)には漢字を残したまま、
    /// オーバーレイの表示だけを簡略化します。
    /// </remarks>
    private static string ToOverlayText(string displayName)
    {
        return displayName.Replace("直径", string.Empty).Replace("距離", string.Empty).Replace(",", "\n");
    }

    /// <summary>
    /// 旧ビルボード方式(TextMeshProを子に持つ3Dラベル)の残骸を破棄します。
    /// </summary>
    /// <remarks>
    /// ラベルは画面座標オーバーレイ(<see cref="SphereLabelOverlayRenderer"/>)が描画するため、
    /// 球の子には不要です。以前の実装では<c>HideFlags.DontSaveInEditor</c>が効いていなかった
    /// 時期があり、生成されたラベルが通常の子としてシーンへそのまま保存されてしまっています。
    /// childCountが一致する限り既存の球インスタンスをそのまま使い回すため、これを取り除かないと
    /// 二度とシーンから消えません。
    /// </remarks>
    private static void DestroyLegacyLabelChildren(Transform sphere)
    {
        for (int index = sphere.childCount - 1; index >= 0; index--)
        {
            GameObject child = sphere.GetChild(index).gameObject;
            if (child.GetComponent<TextMeshPro>() == null)
            {
                continue;
            }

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
    [SerializeField] private GameObject Prefab;

    private readonly FloatCreateSphere.Generator m_FloatGenerator = new();
    private readonly LogicalCreateSphere.Generator m_LogicalGenerator = new();
    private bool m_UsedLogicalGenerator;

    protected override bool TryRegenerate(out string reason)
    {
        m_FloatGenerator.SetPrefab(Prefab);
        m_LogicalGenerator.SetPrefab(Prefab);
        m_UsedLogicalGenerator = TryGetComponent(out Omni.LogicalTransform _);
        return m_UsedLogicalGenerator
            ? m_LogicalGenerator.Regenerate(transform, Material, Count, out reason)
            : m_FloatGenerator.Regenerate(transform, Material, Count, out reason);
    }

    protected override IReadOnlyList<SphereLabelEntry> GetLabelEntries() =>
        m_UsedLogicalGenerator ? m_LogicalGenerator.Labels : m_FloatGenerator.Labels;
}