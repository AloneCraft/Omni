#if UNITY_EDITOR
using System.IO;
using Omni.Localization;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// CreateSphere系の生成器が使う Sphere.prefab（球本体＋直径・距離ラベル）を組み立てます。
/// </summary>
/// <remarks>
/// <para>
/// TextMeshProはシリアライズ項目が多く、prefabのYAMLを手で書くとフォントアトラスの
/// スケール値のようなグリフ成立に必須のフィールドを取りこぼします。Unityのコンポーネントを
/// 実際に生成してから <see cref="PrefabUtility.SaveAsPrefabAsset(GameObject,string)"/> で
/// 保存することで、その取りこぼしを構造的に防ぎます。
/// </para>
/// <para>
/// ラベルのマテリアルは <see cref="RadialTmpMaterialPath"/> 固定です。対数(Radial)表示で
/// 実際に頂点ワープするTMPシェーダーは <c>Omni/RadialTMPSDF</c> だけで、自動生成された
/// <c>Omni/Radial/.../TMP_*</c> は <c>RadialInject.hlsl</c> をincludeしておらずワープせず、
/// さらに <c>_RadialGlobal_UseRadialTransform</c> を持たないためLogicalTransform配下では
/// 強制的に非表示にされます。ここで別のマテリアルを選べるようにはしません。
/// </para>
/// <para>
/// 「対数表示でも球に埋まらない」のは、このマテリアルの <c>_ZTestMode</c> が
/// <c>Always</c>(8) に設定されているためです。シェーダー側は3つのPass(本体・Picking・
/// SceneSelection)すべてで <c>ZTest [_ZTestMode]</c> を使うため、見た目と選択判定が揃います。
/// </para>
/// </remarks>
public static class SphereLabelPrefabBuilder
{
    private const string MenuPath = "Omni/Migration/CameraCombinationVerification/Rebuild Sphere.prefab";
    private const string PrefabPath = "Assets/Scenes/CameraCombinationVerification/Sphere.prefab";
    private const string FontPath =
        "Assets/SharedAssets/TextMeshPro/Resources/FontsAndMaterials/LiberationSansSDF.asset";
    private const string RadialTmpMaterialPath =
        "Assets/Omni/Runtime/Sharders/RadialTMPSDF_LiberationSans.mat";
    private const string DefaultSphereMaterialPath =
        "Assets/Omni/Generated/Project/Scenes/CameraCombinationVerification/7,White.mat";

    private const string LabelName = "Label";

    [MenuItem(MenuPath)]
    private static void BuildMenu()
    {
        if (Build(out string reason))
        {
            Debug.Log(OmniL10n.Tr("{0}: Rebuilt {1}.", MenuPath, PrefabPath));
            return;
        }

        Debug.LogError($"{MenuPath}: {reason}");
    }

    /// <summary>Sphere.prefabを作り直します。EditModeテストからも使えるようpublicにしています。</summary>
    public static bool Build(out string reason)
    {
        TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (font == null)
        {
            reason = OmniL10n.Tr("The font was not found: {0}", FontPath);
            return false;
        }

        Material labelMaterial = AssetDatabase.LoadAssetAtPath<Material>(RadialTmpMaterialPath);
        if (labelMaterial == null)
        {
            reason = OmniL10n.Tr("The Radial-compatible material for the label was not found: {0}", RadialTmpMaterialPath);
            return false;
        }

        Material sphereMaterial = AssetDatabase.LoadAssetAtPath<Material>(DefaultSphereMaterialPath);
        if (sphereMaterial == null)
        {
            reason = OmniL10n.Tr("The default sphere material was not found: {0}", DefaultSphereMaterialPath);
            return false;
        }

        GameObject sphere = null;
        try
        {
            sphere = CreateSphereRoot(sphereMaterial);
            CreateLabel(sphere.transform, font, labelMaterial);

            string directory = Path.GetDirectoryName(PrefabPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // GUIDを保つため、既存prefabがあってもDeleteAssetせず同じパスへ上書きします。
            // 削除すると、シーン側でPrefab欄へ割り当て済みの参照が切れます。
            PrefabUtility.SaveAsPrefabAsset(sphere, PrefabPath, out bool saved);
            if (!saved)
            {
                reason = OmniL10n.Tr("Failed to save the Prefab: {0}", PrefabPath);
                return false;
            }
        }
        finally
        {
            if (sphere != null)
            {
                Object.DestroyImmediate(sphere);
            }
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.ImportAsset(PrefabPath);
        reason = null;
        return true;
    }

    private static GameObject CreateSphereRoot(Material sphereMaterial)
    {
        GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = "Sphere";

        // Prefabの姿勢は必ず原点・無回転・スケール1にします。生成器は子のlocalPositionと
        // localScaleを直径・距離で上書きしますが、残留した回転や座標はそのまま球列へ
        // 持ち込まれてしまいます。
        sphere.transform.localPosition = Vector3.zero;
        sphere.transform.localRotation = Quaternion.identity;
        sphere.transform.localScale = Vector3.one;

        MeshRenderer renderer = sphere.GetComponent<MeshRenderer>();
        if (renderer != null)
        {
            renderer.sharedMaterial = sphereMaterial;
        }

        return sphere;
    }

    private static void CreateLabel(Transform parent, TMP_FontAsset font, Material labelMaterial)
    {
        var labelObject = new GameObject(LabelName);
        labelObject.transform.SetParent(parent, false);
        labelObject.AddComponent<SphereLabelBillboard>();

        TextMeshPro label = labelObject.AddComponent<TextMeshPro>();
        label.alignment = TextAlignmentOptions.Center;
        label.enableAutoSizing = true;
        label.fontSizeMin = 0.01f;
        label.fontSizeMax = 4f;
        label.text = "0m\n0m";

        // 半径0.5基準のローカル空間で、球の直径におおむね収まる矩形にします。
        // 親の一様スケール（直径）がそのまま実寸へ変換してくれます。
        RectTransform rectTransform = label.rectTransform;
        rectTransform.sizeDelta = new Vector2(0.8f, 0.4f);

        // マテリアルは Renderer.sharedMaterial ではなく fontSharedMaterial 経由で設定します。
        // TextMeshPro は自身のマテリアル同期ロジックを持ち、Renderer へ直接書いた値は
        // 後で上書きされるためです。
        label.font = font;
        label.fontSharedMaterial = labelMaterial;

        MeshRenderer labelRenderer = label.GetComponent<MeshRenderer>();
        if (labelRenderer != null)
        {
            // 影を落とす／受けると、シーン内の各ライトのシャドウマップ描画でも
            // OnWillRenderObject が呼ばれてしまいます。SphereLabelBillboard はそのたびに
            // Camera.current（＝そのライトの投影カメラ）を向いてしまい、本来のビュー
            // カメラとは無関係な位置へ書き換えられます（実機で確認済みの不具合）。
            labelRenderer.shadowCastingMode = ShadowCastingMode.Off;
            labelRenderer.receiveShadows = false;
        }

        label.ForceMeshUpdate(true, true);
    }
}
#endif
