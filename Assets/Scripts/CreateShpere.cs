using System.Globalization;
using Omni.Core;
using Omni;
using Omni.Localization;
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

    private GameObject m_Prefab;

    /// <summary>直径の成長率(N倍)。既定は2倍で、派生クラスがインスタンスごとに上書きできます。</summary>
    protected virtual float GrowthRatio => DefaultGrowthRatio;

    /// <summary>各Sphereとして生成するPrefabを設定します。TextMeshProを含む場合は直径・距離のテキストを反映します。</summary>
    internal void SetPrefab(GameObject prefab)
    {
        m_Prefab = prefab;
    }

    /// <summary>
    /// CameraCombinationVerificationなどのSphere列で使うHierarchy名を、
    /// 直径と中心距離の指数表記へ整形します。実行環境のカルチャには依存しません。
    /// </summary>
    /// <param name="diameter">Sphereの直径（メートル）。有限値である必要があります。</param>
    /// <param name="distance">Sphere中心までの距離（メートル）。有限値である必要があります。</param>
    /// <param name="displayName">成功時は「直径,距離」の数値だけを返します。失敗時はnullです。</param>
    /// <returns>両方の値を有限な指数表記へ変換できた場合はtrueです。</returns>
    protected static bool TryFormatSphereName(
        float diameter,
        float distance,
        out string displayName)
    {
        displayName = null;
        if (!TryFormatScientific(diameter, out string diameterText) ||
            !TryFormatScientific(distance, out string distanceText))
        {
            return false;
        }

        displayName = string.Concat(diameterText, ",", distanceText);
        return true;
    }

    /// <summary>
    /// Logical座標のSphere列で使うHierarchy名を、floatへ縮小可能な範囲で指数表記へ整形します。
    /// </summary>
    /// <param name="diameter">LogicalなSphereの直径（メートル）。</param>
    /// <param name="distance">LogicalなSphere中心までの距離（メートル）。</param>
    /// <param name="displayName">成功時は「直径,距離」の数値だけを返します。失敗時はnullです。</param>
    /// <returns>両方の値を有限な指数表記へ変換できた場合はtrueです。</returns>
    protected static bool TryFormatSphereName(
        Omni.Logical.Scalar diameter,
        Omni.Logical.Scalar distance,
        out string displayName)
    {
        displayName = null;
        return diameter.TryToFloat(out float diameterFloat) &&
            distance.TryToFloat(out float distanceFloat) &&
            TryFormatSphereName(diameterFloat, distanceFloat, out displayName);
    }

    /// <summary>
    /// Sphereの数値を仮数1桁・小数4桁・符号付き2桁指数へ変換します。
    /// </summary>
    private static bool TryFormatScientific(float value, out string text)
    {
        text = null;
        if (float.IsNaN(value) || float.IsInfinity(value))
        {
            return false;
        }

        text = value.ToString("0.0000e+00", CultureInfo.InvariantCulture);
        return true;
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
        if (root == null)
        {
            reason = OmniL10n.Tr("The Root Transform is missing.");
            return false;
        }

        if (m_Prefab == null)
        {
            reason = OmniL10n.Tr("Prefab is not set.");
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
            reason = OmniL10n.Tr("Could not create the initial values for the Sphere row.");
            return false;
        }

        for (int index = 0; index < safeCount; index++)
        {
            Transform child = index < root.childCount ? root.GetChild(index) : CreateSphereChild(root);
            if (!TryApplyState(child, in state, out string displayName, out string labelText))
            {
                reason = OmniL10n.Tr("Could not apply the generation state to Sphere #{0}.", index);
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

            EnsureLabel(child, labelText);

            if (index + 1 < safeCount)
            {
                // 同一変数をin/outへ渡すと、out初期化で現在状態まで失われます。
                // 次状態は別変数で受けてから更新します。
                if (!TryAdvance(in state, out TState nextState))
                {
                    reason = OmniL10n.Tr("Sphere #{0}'s generated value exceeded the representable range.", index + 1);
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

    /// <summary>
    /// 現在の生成状態をSphereへ設定し、Hierarchy表示名(<paramref name="displayName"/>)と
    /// 3Dラベル文字列(<paramref name="labelText"/>)を返します。前者は直径と距離の指数表記を
    /// カンマで結んだ識別用、後者は単位付きの表示用で、互いに文字列パースで導出しません。
    /// </summary>
    protected abstract bool TryApplyState(
        Transform child, in TState state, out string displayName, out string labelText);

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
    /// 巻き戻ります。<see cref="Omni.RadialGlobalRenderSystem"/>は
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
#if UNITY_EDITOR
        if (!Application.isPlaying && CreateSphereBehaviour.IsEditorUndoGenerationActive)
        {
            Undo.RegisterCreatedObjectUndo(instance, OmniL10n.Tr("Generate Spheres"));
        }
#endif
        return instance.transform;
    }

    /// <summary>
    /// 生成対象へ必要なComponentを追加します。InspectorのUndoスコープ中は
    /// <see cref="Undo.AddComponent(GameObject, System.Type)"/>を使用し、通常のAddComponentで
    /// 作られたComponentがUndo復元時に孤立しないようにします。
    /// </summary>
    protected static TComponent AddGeneratedComponent<TComponent>(GameObject target)
        where TComponent : Component
    {
#if UNITY_EDITOR
        if (!Application.isPlaying && CreateSphereBehaviour.IsEditorUndoGenerationActive)
        {
            return Undo.AddComponent(target, typeof(TComponent)) as TComponent;
        }
#endif
        return target.AddComponent<TComponent>();
    }

    /// <summary>
    /// 球の直径・中心距離ラベルを、必要ならPrefabのLabelから作り直したうえで内容を更新します。
    /// </summary>
    /// <remarks>
    /// <para>
    /// ラベルはシーンへ保存しません（<see cref="HideFlags.DontSaveInEditor"/>）。位置と向きは
    /// <see cref="SphereLabelBillboard"/> が毎フレーム書き直す派生データであり、保存対象のままだと
    /// シーンビューが再描画されるたびに全ラベルのTransform書き込みがシーンをdirtyにし続け、
    /// Undoしても未保存マーク(*)が消えなくなります（実際に踏んだ不具合）。
    /// </para>
    /// <para>
    /// その結果、球本体は保存されるのにラベルだけ保存されないという非対称が生まれます。
    /// シーンを開き直すと球の数は一致したまま子のラベルだけが失われているため、
    /// 「TextMeshProが見つからなければ何もしない」では二度と復活しません。ここで
    /// Prefab内のLabelを複製し直すのは、その再生成を保証するためです。
    /// </para>
    /// <para>
    /// フォントと通常URP MaterialはPrefab側を正本にします。対数表示ではOmni Managerが
    /// 同じURP ShaderGraphから生成したRadial Materialへ切り替えるため、TMP専用の
    /// 手書きRadial Shaderをコードから割り当てません。
    /// </para>
    /// </remarks>
    private void EnsureLabel(Transform sphere, string labelText)
    {
        TextMeshPro label = sphere.GetComponentInChildren<TextMeshPro>(true);
        if (label == null)
        {
            label = InstantiateLabel(sphere);
        }

        if (label == null)
        {
            return;
        }

        label.gameObject.hideFlags = HideFlags.DontSaveInEditor;

        MeshRenderer labelRenderer = label.GetComponent<MeshRenderer>();
        if (labelRenderer != null)
        {
            // 影を落とす／受けると、シーン内の各ライトのシャドウマップ描画でも
            // OnWillRenderObject が呼ばれてしまいます。SphereLabelBillboard はそのたびに
            // Camera.current（＝そのライトの投影カメラ）を向いてしまい、本来のビュー
            // カメラとは無関係な位置へ書き換えられます（実機で確認済みの不具合）。
            // Prefab側でも切ってありますが、編集で戻されると原因の分かりにくい
            // 位置ズレとして現れるだけなので、ここでも確定させます。
            labelRenderer.shadowCastingMode = ShadowCastingMode.Off;
            labelRenderer.receiveShadows = false;

            // SphereLabelBillboard が毎フレーム登録し直しますが、生成直後の1フレーム目
            // (まだ OnWillRenderObject が呼ばれる前)から剛体アンカーで描かれるよう
            // 先に登録しておきます。per-vertexワープのままだと、巨大な球ではラベル矩形が
            // 実空間で広範囲へ広がり、頂点ごとの圧縮率の差で文字が中心へ潰れます。
            RadialGlobalRenderSystem.SetRigidAnchorWarp(labelRenderer, true);
        }

        label.text = labelText;

        // TextMeshPro は通常「次にカメラが描画する直前」にジオメトリを生成しますが、
        // Editor の編集中(Play していない状態)ではその契機が保証されません。生成直後に
        // ここで明示的に確定させておかないと、頂点数 0 の空メッシュのまま放置され、
        // シーンビューに何も表示されない状態になります(実測で確認済み)。
        label.ForceMeshUpdate(true, true);
    }

    /// <summary>Prefab内のLabelを複製して球の子へ取り付けます。Prefabにラベルが無ければnullを返します。</summary>
    private TextMeshPro InstantiateLabel(Transform sphere)
    {
        if (m_Prefab == null)
        {
            return null;
        }

        TextMeshPro template = m_Prefab.GetComponentInChildren<TextMeshPro>(true);
        if (template == null || template.transform == m_Prefab.transform)
        {
            // Prefab自身がTextMeshProの場合は球の子として複製できないので作りません。
            return null;
        }

        GameObject instance = Object.Instantiate(template.gameObject, sphere, false);
#if UNITY_EDITOR
        if (!Application.isPlaying && CreateSphereBehaviour.IsEditorUndoGenerationActive)
        {
            Undo.RegisterCreatedObjectUndo(instance, OmniL10n.Tr("Generate Spheres"));
        }
#endif
        instance.name = template.gameObject.name;
        return instance.GetComponent<TextMeshPro>();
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
                if (CreateSphereBehaviour.IsEditorUndoGenerationActive)
                {
                    Undo.DestroyObjectImmediate(child);
                }
                else
                {
                    Object.DestroyImmediate(child);
                }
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

    // 0ならGrowthRatioに関わらず隣接する球が接触します。1にすると前の球の直径1個分の
    // すき間が空きます。Float/Logical共通の単一値としてInspectorへ公開します。
    [SerializeField] private float Gap = 0f;

    private readonly FloatCreateSphere.Generator m_FloatGenerator = new();
    private readonly Omni.Logical.CreateSphere.Generator m_Generator = new();

    protected override bool TryRegenerate(out string reason)
    {
        m_FloatGenerator.SetPrefab(Prefab);
        m_Generator.SetPrefab(Prefab);
        m_FloatGenerator.SetGap(Gap);
        m_Generator.SetGap(
            Omni.Logical.Scalar.TryFromFloat(Gap, out Omni.Logical.Scalar logicalGap) ? logicalGap : Omni.Logical.Scalar.Zero);
        return TryGetComponent(out Omni.Logical.Transform _)
            ? m_Generator.Regenerate(transform, Material, Count, out reason)
            : m_FloatGenerator.Regenerate(transform, Material, Count, out reason);
    }
}
