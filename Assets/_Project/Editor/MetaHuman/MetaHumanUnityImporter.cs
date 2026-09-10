using System;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// Unreal Engineから書き出したNomad Wave Undercutの頭部アセットを、
/// Omniプロジェクトで使うURPマテリアルとPrefabに整えるEditor専用ユーティリティです。
/// </summary>
internal static class MetaHumanUnityImporter
{
    private const string Root = "Assets/SharedAssets";
    private const string ModelPath = Root + "/Meshes/MetaHuman/NomadWaveUndercut/SK_FemaleHead_BA.fbx";
    private const string NormalPath = Root + "/Textures/MetaHuman/NomadWaveUndercut/T_FemaleHead_N.tga";
    private const string HairNoisePath = Root + "/Textures/MetaHuman/NomadWaveUndercut/T_TilingNoise_005.tga";
    private const string HairBlackPath = Root + "/Textures/MetaHuman/NomadWaveUndercut/T_Black_Linear.tga";
    private const string MaterialDirectory = Root + "/Materials/MetaHuman/NomadWaveUndercut";
    private const string PrefabDirectory = Root + "/Prefabs/MetaHuman/NomadWaveUndercut";
    private const string HeadMaterialPath = MaterialDirectory + "/M_FemaleHead_BA_URP.mat";
    private const string HeadPrefabPath = PrefabDirectory + "/MetaHuman_NomadWaveUndercut_Head.prefab";

    /// <summary>
    /// Unreal由来のモデル・テクスチャのImport Settings、URPマテリアル、Prefabを再生成します。
    /// Unityメニュー: Tools/MetaHuman/Import or Refresh Nomad Wave Undercut。
    /// </summary>
    [MenuItem("Tools/MetaHuman/Import or Refresh Nomad Wave Undercut")]
    internal static void ImportOrRefresh()
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        string stage = "モデルファイル確認";
        string assetPath = ModelPath;

        try
        {
            if (!File.Exists(ModelPath))
            {
                throw new FileNotFoundException("MetaHuman FBXが見つかりません。", ModelPath);
            }

            stage = "モデルImport Settings更新";
            bool modelReimported = ConfigureModelImport();

            int changedTextureCount = 0;
            stage = "法線テクスチャImport Settings更新";
            assetPath = NormalPath;
            changedTextureCount += ConfigureTextureImport(NormalPath, isNormalMap: true) ? 1 : 0;

            stage = "ノイズテクスチャImport Settings更新";
            assetPath = HairNoisePath;
            changedTextureCount += ConfigureTextureImport(HairNoisePath, isNormalMap: false) ? 1 : 0;

            stage = "黒テクスチャImport Settings更新";
            assetPath = HairBlackPath;
            changedTextureCount += ConfigureTextureImport(HairBlackPath, isNormalMap: false) ? 1 : 0;

            stage = "URPマテリアル生成";
            assetPath = HeadMaterialPath;
            Material headMaterial = CreateOrUpdateHeadMaterial();

            stage = "頭部Prefab生成";
            assetPath = HeadPrefabPath;
            CreateOrUpdateHeadPrefab(headMaterial);
            AssetDatabase.SaveAssets();

            stage = "Prefab検証";
            ImportedAssetValidation validation = ReadImportedAssetValidation();
            stopwatch.Stop();
            Debug.Log(
                $"[MetaHuman] Manual import completed. modelReimported={modelReimported}, " +
                $"changedTextures={changedTextureCount}, vertices={validation.VertexCount}, " +
                $"bones={validation.BoneCount}, blendShapes={validation.BlendShapeCount}, " +
                $"elapsedSeconds={stopwatch.Elapsed.TotalSeconds:F3}, prefab={HeadPrefabPath}");
        }
        catch (Exception exception)
        {
            stopwatch.Stop();
            Debug.LogError(
                $"[MetaHuman] Manual import failed. stage={stage}, path={assetPath}, " +
                $"elapsedSeconds={stopwatch.Elapsed.TotalSeconds:F3}, exception={exception}");
            throw;
        }
    }

    /// <summary>
    /// UnrealのFBX単位（cm）をファイル定義どおりに扱い、表情用Blend Shapeを維持します。
    /// </summary>
    private static bool ConfigureModelImport()
    {
        ModelImporter importer = GetOrImportAsset<ModelImporter>(ModelPath);
        bool requiresReimport =
            !importer.useFileScale ||
            importer.globalScale != 1.0f ||
            !importer.importBlendShapes ||
            importer.importAnimation ||
            importer.importCameras ||
            importer.importLights ||
            importer.materialImportMode != ModelImporterMaterialImportMode.None;

        if (!requiresReimport)
        {
            return false;
        }

        importer.useFileScale = true;
        importer.globalScale = 1.0f;
        importer.importBlendShapes = true;
        importer.importAnimation = false;
        importer.importCameras = false;
        importer.importLights = false;
        importer.materialImportMode = ModelImporterMaterialImportMode.None;
        importer.SaveAndReimport();
        return true;
    }

    /// <summary>
    /// Unrealの補助テクスチャをリニア扱いにし、頭部法線だけNormal Mapとして登録します。
    /// </summary>
    private static bool ConfigureTextureImport(string assetPath, bool isNormalMap)
    {
        if (!File.Exists(assetPath))
        {
            Debug.LogWarning($"[MetaHuman] テクスチャが見つからないためスキップします: {assetPath}");
            return false;
        }

        TextureImporter importer = GetOrImportAsset<TextureImporter>(assetPath);
        TextureImporterType expectedType =
            isNormalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
        bool requiresReimport =
            importer.textureType != expectedType ||
            importer.sRGBTexture ||
            importer.alphaSource != TextureImporterAlphaSource.None ||
            !importer.mipmapEnabled;

        if (!requiresReimport)
        {
            return false;
        }

        importer.textureType = expectedType;
        importer.sRGBTexture = false;
        importer.alphaSource = TextureImporterAlphaSource.None;
        importer.mipmapEnabled = true;
        importer.SaveAndReimport();
        return true;
    }

    /// <summary>
    /// 未登録の新規ファイルだけ同期インポートし、登録済みアセットは現在のImporterを再利用します。
    /// </summary>
    private static TImporter GetOrImportAsset<TImporter>(string assetPath)
        where TImporter : AssetImporter
    {
        AssetImporter importer = AssetImporter.GetAtPath(assetPath);
        if (importer == null)
        {
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            importer = AssetImporter.GetAtPath(assetPath);
        }

        if (importer is not TImporter typedImporter)
        {
            throw new InvalidOperationException(
                $"{typeof(TImporter).Name}を取得できません。{assetPath}");
        }

        return typedImporter;
    }

    /// <summary>
    /// 同梱されている頭部法線をURP/Litへ割り当てます。
    /// このFabパッケージにはアルベドが含まれないため、Base Colorは確認しやすい中立の肌色です。
    /// </summary>
    private static Material CreateOrUpdateHeadMaterial()
    {
        EnsureDirectory(MaterialDirectory);
        Material material = AssetDatabase.LoadAssetAtPath<Material>(HeadMaterialPath);
        if (material == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
            {
                throw new InvalidOperationException("URP/Litシェーダーを取得できません。");
            }

            material = new Material(shader);
            AssetDatabase.CreateAsset(material, HeadMaterialPath);
        }

        Texture2D normalMap = AssetDatabase.LoadAssetAtPath<Texture2D>(NormalPath);
        material.SetColor("_BaseColor", new Color(0.69f, 0.45f, 0.34f, 1.0f));
        material.SetFloat("_Metallic", 0.0f);
        material.SetFloat("_Smoothness", 0.52f);
        material.SetTexture("_BumpMap", normalMap);
        material.EnableKeyword("_NORMALMAP");
        EditorUtility.SetDirty(material);
        return material;
    }

    /// <summary>
    /// 頭部のSkinnedMeshRendererにURPマテリアルを設定した再利用用Prefabを保存します。
    /// </summary>
    private static void CreateOrUpdateHeadPrefab(Material headMaterial)
    {
        EnsureDirectory(PrefabDirectory);
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (model == null)
        {
            throw new InvalidOperationException($"FBXのモデルPrefabを取得できません。{ModelPath}");
        }

        GameObject instance = PrefabUtility.InstantiatePrefab(model) as GameObject;
        if (instance == null)
        {
            throw new InvalidOperationException("MetaHuman頭部のPrefabインスタンス化に失敗しました。");
        }

        try
        {
            instance.name = "MetaHuman_NomadWaveUndercut_Head";
            foreach (SkinnedMeshRenderer renderer in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                Material[] materials = new Material[Math.Max(1, renderer.sharedMaterials.Length)];
                for (int index = 0; index < materials.Length; index++)
                {
                    materials[index] = headMaterial;
                }

                renderer.sharedMaterials = materials;
                renderer.updateWhenOffscreen = true;
            }

            PrefabUtility.SaveAsPrefabAsset(instance, HeadPrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(instance);
        }
    }

    /// <summary>
    /// Unityへ取り込まれた骨格・Blend Shape・Prefabを検査してConsoleへ記録します。
    /// </summary>
    [MenuItem("Tools/MetaHuman/Validate Nomad Wave Undercut")]
    internal static void ValidateImportedAssets()
    {
        ImportedAssetValidation validation = ReadImportedAssetValidation();
        Debug.Log(
            $"[MetaHuman] Import validated. vertices={validation.VertexCount}, " +
            $"bones={validation.BoneCount}, blendShapes={validation.BlendShapeCount}, " +
            $"localBounds={validation.LocalBoundsSize}, prefab={HeadPrefabPath}");
    }

    /// <summary>
    /// 生成済みPrefabから品質確認に必要なモデル統計を取得します。
    /// </summary>
    private static ImportedAssetValidation ReadImportedAssetValidation()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HeadPrefabPath);
        SkinnedMeshRenderer renderer = prefab != null
            ? prefab.GetComponentInChildren<SkinnedMeshRenderer>(true)
            : null;
        if (renderer == null || renderer.sharedMesh == null)
        {
            throw new InvalidOperationException("MetaHuman頭部PrefabのSkinnedMeshRendererを検出できません。");
        }

        Mesh mesh = renderer.sharedMesh;
        return new ImportedAssetValidation(
            mesh.vertexCount,
            renderer.bones.Length,
            mesh.blendShapeCount,
            renderer.localBounds.size);
    }

    /// <summary>
    /// 手動処理の完了ログへ記録するインポート済みモデル統計です。
    /// </summary>
    private readonly struct ImportedAssetValidation
    {
        internal ImportedAssetValidation(
            int vertexCount,
            int boneCount,
            int blendShapeCount,
            Vector3 localBoundsSize)
        {
            VertexCount = vertexCount;
            BoneCount = boneCount;
            BlendShapeCount = blendShapeCount;
            LocalBoundsSize = localBoundsSize;
        }

        internal int VertexCount { get; }

        internal int BoneCount { get; }

        internal int BlendShapeCount { get; }

        internal Vector3 LocalBoundsSize { get; }
    }

    /// <summary>
    /// AssetDatabase用のフォルダをルートから順に作成します。
    /// </summary>
    private static void EnsureDirectory(string assetDirectory)
    {
        string[] parts = assetDirectory.Split('/');
        string current = parts[0];
        for (int index = 1; index < parts.Length; index++)
        {
            string next = current + "/" + parts[index];
            if (!AssetDatabase.IsValidFolder(next))
            {
                AssetDatabase.CreateFolder(current, parts[index]);
            }

            current = next;
        }
    }
}
