#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Omni.Converter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using ActorAssets = Omni.Asteria.AsteriaStreetActorAssets;

namespace Omni.Asteria.Editor
{
    /// <summary>AsteriaStreet用のFab actor素材を新規専用assetへ構築し、既存Sceneは開閉・保存しません。</summary>
    internal static class AsteriaStreetActorAssetBuilder
    {
        private const string OutputRoot = "Assets/Omni/Development/Asteria/Generated/StreetActors";
        private const string StageRoot = "TestResults/ChatConsolidation/20261026-163640/Execution02/AsteriaActorBuild";
        private const string TextureStage = "TestResults/ChatConsolidation/20261026-163640/Execution02/AsteriaMaterials/PreparedTextures";
        private const string ConfigPath = OutputRoot + "/AsteriaStreetActorAssets.asset";
        private const string ContractsSha256 = "98E0C6059DE9C888C3D1A7FD72BA89190B399F20458E083EED0EE5F04E94C61B";
        private const string TextureProvenanceSha256 = "19B5E0EF7BEE011423C7C91DD6D6B18DE4D09886A3BD7A87F06FC8A31C96BDF4";

        [Serializable] private sealed class ContractEnvelope { public SourceContract[] items; }
        [Serializable] private sealed class SourceContract
        {
            public string role, kind, assetPath, guid, fileSha256, metaSha256, expectedAnimationType, expectedAvatarSetup;
            public float targetHeightMeters, expectedGlobalScale, expectedFileScale;
            public bool expectedUseFileScale, expectedImportAnimation;
        }
        [Serializable] private sealed class TextureManifest { public TextureRecord[] files; public string[] unknownNotUsed; public bool originalsUntouched, sharedAssetsApplied; }
        [Serializable] private sealed class TextureRecord { public string kind, source, stage, sha256, operation, colorSpace; public int bytes; }
        private sealed class BoundsInfo { public Vector3 min, max; }
        private sealed class ActorBuild
        {
            public GameObject prefab;
            public string animatorPath;
            public AnimationClip idle, walk;
            public Material[] materials;
            public ActorAssets.Normalization normalization;
            public ActorAssets.CurveBindingAudit idleAudit, walkAudit;
        }

        /// <summary>検査済みFBXとprepared textureから新しい通常Lit actor assetを作ります。</summary>
        [MenuItem("Asteria/Street Actors/Build Actor Assets (Preview Scene)")]
        internal static void BuildActorAssets()
        {
            string projectRoot = ProjectRoot;
            string output = FullPath(projectRoot, OutputRoot);
            if (AssetDatabase.IsValidFolder(OutputRoot) || Directory.Exists(output))
                throw new InvalidOperationException("生成先が既にあります。上書きせず停止しました: " + OutputRoot);

            SourceContract[] contracts = ReadContracts(projectRoot);
            TextureRecord[] textureRecords = ReadTextureManifest(projectRoot);
            VerifySourceContracts(projectRoot, contracts);
            Scene previewScene = default;
            bool createdOutputRoot = false;
            try
            {
                CreateAssetFolder(OutputRoot);
                createdOutputRoot = true;
                foreach (string folder in new[] { "/Textures/Android", "/Textures/Mech", "/Materials", "/Clips/Android", "/Clips/Mech", "/Prefabs" })
                    CreateAssetFolder(OutputRoot + folder);
                previewScene = EditorSceneManager.NewPreviewScene();

                Dictionary<string, Texture2D> textures = ImportPreparedTextures(projectRoot, textureRecords);
                Shader lit = Shader.Find("Universal Render Pipeline/Lit");
                if (lit == null) throw new InvalidOperationException("Universal Render Pipeline/Lit shaderが見つかりません。");
                Material androidMaterial = CreateAndroidMaterial(lit, textures);
                Material mech1 = CreateMechMaterial(lit, "Mech_MAT1", textures, "TX_MAT1_BC.png", "TX_MAT1_EM.png");
                Material mech2 = CreateMechMaterial(lit, "Mech_MAT2", textures, "TX_MAT2_BC.png", null);

                ActorBuild android = BuildActor(projectRoot, previewScene, contracts, "Android", "AndroidModel", "AndroidIdle", "AndroidWalk",
                    new Dictionary<string, Material>(StringComparer.Ordinal) { ["M_Robot3"] = androidMaterial });
                ActorBuild mech = BuildActor(projectRoot, previewScene, contracts, "Mech", "MechModel", "MechIdle", "MechWalk",
                    new Dictionary<string, Material>(StringComparer.Ordinal)
                    {
                        ["MAT_MPMECH_01_MASTER"] = mech1,
                        ["MAT_MPMECH_02_MASTER"] = mech2
                    });

                var data = ScriptableObject.CreateInstance<ActorAssets>();
                data.android = ToActor(android);
                data.mech = ToActor(mech);
                data.sourceContractsSha256 = Sha256(Path.Combine(projectRoot, StageRoot, "source-contracts.json"));
                CreateAssetChecked(data, ConfigPath);
                AssetDatabase.SaveAssetIfDirty(data);
                VerifySourceContracts(projectRoot, contracts);
                Debug.Log("AsteriaStreet actor assets created: " + ConfigPath);
            }
            catch
            {
                // OutputRootは実行前に不存在を確認し、このBuilderだけが作ったassetに限って片付けます。
                if (createdOutputRoot && AssetDatabase.IsValidFolder(OutputRoot)) AssetDatabase.DeleteAsset(OutputRoot);
                throw;
            }
            finally
            {
                if (previewScene.IsValid()) EditorSceneManager.ClosePreviewScene(previewScene);
            }
        }

        /// <summary>Radial版はOmni.Converterの正規準備serviceで生成し、返されたmaterialをdata assetへ記録します。</summary>
        [MenuItem("Asteria/Street Actors/Prepare Radial Material Variants")]
        internal static void PrepareRadialMaterialVariants()
        {
            var data = AssetDatabase.LoadAssetAtPath<ActorAssets>(ConfigPath);
            if (data == null) throw new InvalidOperationException("先にActor assetを作ってください: " + ConfigPath);
            Material[] source = data.android.litMaterials.Concat(data.mech.litMaterials).Where(x => x != null).Distinct().ToArray();
            var prepared = new Dictionary<Material, Material>();
            foreach (Material material in source)
            {
                if (!RadialMaterialPreparationService.TryEnsure(material, false, out Material radial, out bool changed, out string reason))
                    throw new InvalidOperationException("Radial materialの準備に失敗しました: " + material.name + " / " + reason);
                prepared.Add(material, radial);
                Debug.Log("Radial material: " + AssetDatabase.GetAssetPath(material) + " -> " + AssetDatabase.GetAssetPath(radial) + "; changed=" + changed);
            }
            data.android.radialMaterials = data.android.litMaterials.Select(x => prepared[x]).ToArray();
            data.mech.radialMaterials = data.mech.litMaterials.Select(x => prepared[x]).ToArray();
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
        }

        private const string ActorLightingStage = "TestResults/ChatConsolidation/20261026-163640/Execution02/AsteriaActorSceneLighting";
        private const string ActorLightingShaderPath = "Assets/Omni/Development/Asteria/Shaders/AsteriaStructure.shader";
        private const string ActorOrmAssetPath = OutputRoot + "/Textures/Android/Robot3_AsteriaORM.png";
        [Serializable] private sealed class ActorOrmInput { public string file, sha256; }
        [Serializable] private sealed class ActorOrmManifest
        {
            public int schema, width, height;
            public string outputFile, outputSha256, channels, colorSpace, scriptSha256;
            public bool verifiedChannels, sharedAssetsApplied;
            public ActorOrmInput[] inputs;
        }

        /// <summary>Asteria.unityのStreet Actorsだけを既存の主星・BH・線光源へ接続します。Scene、Prefab、元FBXは保存しません。</summary>
        [MenuItem("Asteria/Street Actors/Upgrade Scene Lighting In Place")]
        internal static void UpgradeActorSceneLightingInPlace()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Actor材質更新はEdit Modeだけで実行します。");
            string projectRoot = ProjectRoot;
            VerifySourceContracts(projectRoot, ReadContracts(projectRoot));
            TextureRecord[] sourceTextures = ReadTextureManifest(projectRoot);
            string ormStage = Path.Combine(projectRoot, ActorLightingStage, "DerivedAndroidORM");
            string manifestPath = Path.Combine(ormStage, "orm-manifest.json");
            if (!File.Exists(manifestPath)) throw new FileNotFoundException("Android ORM派生は未生成です。BGOでderive_android_orm.pyを実行してください。", manifestPath);
            ActorOrmManifest manifest = JsonUtility.FromJson<ActorOrmManifest>(File.ReadAllText(manifestPath, Encoding.UTF8));
            if (manifest == null || manifest.schema != 1 || manifest.width != 4096 || manifest.height != 4096 ||
                manifest.outputFile != "Robot3_AsteriaORM.png" || manifest.channels != "R=AO;G=Roughness;B=Metallic" ||
                manifest.colorSpace != "Linear" || !manifest.verifiedChannels || manifest.sharedAssetsApplied ||
                manifest.inputs == null || manifest.inputs.Length != 3 ||
                !Eq(manifest.scriptSha256, Sha256(Path.Combine(projectRoot, ActorLightingStage, "derive_android_orm.py"))))
                throw new InvalidOperationException("Android ORM manifestの形式・channel検証・派生scriptが想定外です。");
            foreach (string file in new[] { "T_Robot3_Body_Mixed_AO.png", "T_Robot3_Body_Roughness.png", "T_Robot3_Body_Metallic.png" })
            {
                TextureRecord original = sourceTextures.Single(x => x.kind == "Android" && Path.GetFileName(x.stage) == file);
                ActorOrmInput input = manifest.inputs.Single(x => x.file == file);
                if (!Eq(input.sha256, original.sha256) || !Eq(Sha256(Path.Combine(projectRoot, TextureStage, original.stage)), original.sha256))
                    throw new InvalidOperationException("Android ORM入力SHAが元provenanceと一致しません: " + file);
            }
            string ormInput = Path.Combine(ormStage, manifest.outputFile);
            if (!File.Exists(ormInput) || string.IsNullOrEmpty(manifest.outputSha256) || !Eq(Sha256(ormInput), manifest.outputSha256))
                throw new InvalidOperationException("Android ORM出力SHAが一致しません。");
            var data = AssetDatabase.LoadAssetAtPath<ActorAssets>(ConfigPath);
            string[] names = { "AndroidBase", "Mech_MAT1", "Mech_MAT2" };
            string[] expectedGuids = { "70d34ffee756db347a18012100a099f5", "73ecb6dcdad6e86449e37e40e6d239c8", "8d5f36b5b7ffca0409ed2d62bed7fca4" };
            Material[] materials = names.Select(x => AssetDatabase.LoadAssetAtPath<Material>(OutputRoot + "/Materials/" + x + ".mat")).ToArray();
            if (data == null || data.android == null || data.mech == null || materials.Any(x => x == null))
                throw new InvalidOperationException("既存Actor SO/3材質がありません。");
            // SaveAssetIfDirtyはasset全体を保存するため、subasset/Importerを含め事前の未保存編集を拒否します。
            RequireActorLightingClean(data, materials);
            if (AssetDatabase.AssetPathToGUID(ConfigPath) != "2ca4dc551748de94482204a3fc99e9a2" ||
                data.android.litMaterials == null || data.android.litMaterials.Length != 1 || data.android.litMaterials[0] != materials[0] ||
                data.mech.litMaterials == null || !data.mech.litMaterials.SequenceEqual(materials.Skip(1)))
                throw new InvalidOperationException("SO GUID/所有lit配列が候補baselineと一致しません。");
            for (int i = 0; i < names.Length; i++)
                if (AssetDatabase.AssetPathToGUID(OutputRoot + "/Materials/" + names[i] + ".mat") != expectedGuids[i])
                    throw new InvalidOperationException("所有材質GUIDが候補baselineと一致しません: " + names[i]);
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(ActorLightingShaderPath);
            if (shader == null || shader.name != "Omni/Asteria/AsteriaStructure")
                throw new InvalidOperationException("AsteriaStructure authoring Shaderがありません。");
            Dictionary<string, Texture2D> textures = LoadActorLightingTextures(projectRoot, sourceTextures);
            Texture2D orm = ReadExistingActorOrm(projectRoot, manifest.outputSha256);
            bool allSource = materials.All(x => x.shader != null && x.shader.name == "Universal Render Pipeline/Lit");
            bool allKind4 = materials.All(x => x.shader == shader && x.GetVector("_AsteriaStructure").x == 4f);
            if (!allSource && !allKind4) throw new InvalidOperationException("混在/未知の材質移行状態を上書きしません。");
            if (allKind4)
            {
                if (orm == null) throw new InvalidOperationException("Kind4の既存ORMがありません。再実行で補完しません。");
                for (int i = 0; i < materials.Length; i++) ValidateActorKind4Material(materials[i], shader, i, textures, orm);
                if (data.android.radialMaterials == null || !data.android.radialMaterials.SequenceEqual(data.android.litMaterials) ||
                    data.mech.radialMaterials == null || !data.mech.radialMaterials.SequenceEqual(data.mech.litMaterials))
                    throw new InvalidOperationException("既存Kind4のSO radial配列がpinned参照と異なります。上書きしません。");
                Debug.Log("Actor scene lighting already matches Kind4 contract; unchanged, no import/save/Prepare.");
                return;
            }
            for (int i = 0; i < materials.Length; i++) ValidateActorUrpMaterial(materials[i], i, textures);
            Material[] snapshots = null;
            Material[] oldAndroid = data.android.radialMaterials, oldMech = data.mech.radialMaterials;
            bool mutatedMaterials = false, createdOrm = false;
            string createdOrmGuid = null;
            string transaction = Guid.NewGuid().ToString("N");
            try
            {
                RequireActorLightingClean(data, materials);
                if (orm == null)
                {
                    // ReadExistingActorOrmはPNG/meta/登録の全てが無い場合だけnullを返します。
                    string output = FullPath(projectRoot, ActorOrmAssetPath);
                    File.Copy(ormInput, output, false);
                    createdOrm = true;
                    try { AssetDatabase.ImportAsset(ActorOrmAssetPath, ImportAssetOptions.ForceSynchronousImport); }
                    finally
                    {
                        createdOrmGuid = ActorOrmMetaGuid(output + ".meta");
                        WriteActorOrmReceipt(projectRoot, transaction, createdOrmGuid, manifest.outputSha256, "Created");
                    }
                    if (string.IsNullOrEmpty(createdOrmGuid) || AssetDatabase.AssetPathToGUID(ActorOrmAssetPath) != createdOrmGuid)
                        throw new InvalidOperationException("新規ORMの所有GUIDを確認できません。");
                    var importer = AssetImporter.GetAtPath(ActorOrmAssetPath) as TextureImporter;
                    if (importer == null || EditorUtility.IsDirty(importer)) throw new InvalidOperationException("新規ORM Importerが無効/予期せずdirtyです。");
                    importer.textureType = TextureImporterType.Default;
                    importer.sRGBTexture = false;
                    importer.maxTextureSize = 4096;
                    importer.SaveAndReimport();
                    orm = ReadExistingActorOrm(projectRoot, manifest.outputSha256);
                    if (orm == null || AssetDatabase.AssetPathToGUID(ActorOrmAssetPath) != createdOrmGuid)
                        throw new InvalidOperationException("新規ORM import後の所有契約が不成立です。");
                    WriteActorOrmReceipt(projectRoot, transaction, createdOrmGuid, manifest.outputSha256, "Configured");
                }
                // texture import callbackの後にも事前cleanを要求し、外からの編集はsnapshot/保存へ巻き込みません。
                RequireActorLightingClean(data, materials);
                snapshots = materials.Select(x => new Material(x)).ToArray();
                mutatedMaterials = true;
                ConfigureActorSceneMaterial(materials[0], shader, textures["T_Robot3_Body_Base_color.png"], orm, textures["T_Robot3_Body_Normal_Unity.png"], textures["T_Robot3_Body_Emissive.png"], true);
                ConfigureActorSceneMaterial(materials[1], shader, textures["TX_MAT1_BC.png"], null, null, textures["TX_MAT1_EM.png"], false);
                ConfigureActorSceneMaterial(materials[2], shader, textures["TX_MAT2_BC.png"], null, null, null, false);
                PrepareRadialMaterialVariants();
                for (int i = 0; i < materials.Length; i++) ValidateActorKind4Material(materials[i], shader, i, textures, orm);
                if (!data.android.radialMaterials.SequenceEqual(data.android.litMaterials) || !data.mech.radialMaterials.SequenceEqual(data.mech.litMaterials))
                    throw new InvalidOperationException("正規Prepare結果の参照がKind4契約と異なります。");
                VerifySourceContracts(projectRoot, ReadContracts(projectRoot));
                for (int i = 0; i < materials.Length; i++)
                {
                    if (AssetDatabase.AssetPathToGUID(OutputRoot + "/Materials/" + names[i] + ".mat") != expectedGuids[i])
                        throw new InvalidOperationException("材質GUIDが変化しました: " + names[i]);
                    AssetDatabase.SaveAssetIfDirty(materials[i]);
                }
                if (createdOrm) WriteActorOrmReceipt(projectRoot, transaction, createdOrmGuid, manifest.outputSha256, "Committed");
                Debug.Log("Actor lighting Kind4 upgraded: 3 owned initially-clean materials/SO; Mech metal=0 roughness=.5 AO=1; unknown NMR/ORM unused. Asteria approximate lighting; GPU/emission units unverified.");
            }
            catch (Exception failure)
            {
                // snapshotはbeforecleanを満たした対象だけです。失敗前に保存したものも同じ状態へ戻します。
                Exception recoveryFailure = null;
                try
                {
                    if (mutatedMaterials)
                    {
                        for (int i = 0; i < materials.Length; i++) { EditorUtility.CopySerialized(snapshots[i], materials[i]); EditorUtility.SetDirty(materials[i]); AssetDatabase.SaveAssetIfDirty(materials[i]); }
                        data.android.radialMaterials = oldAndroid; data.mech.radialMaterials = oldMech;
                        EditorUtility.SetDirty(data); AssetDatabase.SaveAssetIfDirty(data);
                    }
                }
                catch (Exception error) { recoveryFailure = error; }
                try
                {
                    if (createdOrm)
                    {
                        // 参照復元が失敗した場合、指されている可能性のあるORMを破壊しません。
                        bool removed = recoveryFailure == null && CleanupCreatedActorOrm(projectRoot, createdOrmGuid, manifest.outputSha256);
                        WriteActorOrmReceipt(projectRoot, transaction, createdOrmGuid, manifest.outputSha256, removed ? "RolledBackRemoved" : "CleanupUnavailable");
                        if (!removed) throw new InvalidOperationException("新規ORMの安全なcleanupを確認できません。所有receiptを確認してください。");
                    }
                }
                catch (Exception error) { recoveryFailure = recoveryFailure == null ? error : new AggregateException(recoveryFailure, error); }
                if (recoveryFailure != null) throw new AggregateException("Actor lighting失敗と復元/cleanup失敗", failure, recoveryFailure);
                throw;
            }
            finally { if (snapshots != null) foreach (Material snapshot in snapshots) UnityEngine.Object.DestroyImmediate(snapshot); }
        }

        /// <summary>対象ファイルに含まれるsubasset/Importerの未保存編集も保存前に拒否します。</summary>
        private static void RequireActorLightingClean(ActorAssets data, Material[] materials)
        {
            foreach (UnityEngine.Object target in new UnityEngine.Object[] { data }.Concat(materials.Cast<UnityEngine.Object>()))
            {
                string path = AssetDatabase.GetAssetPath(target);
                AssetImporter importer = AssetImporter.GetAtPath(path);
                if (EditorUtility.IsDirty(target) || importer != null && EditorUtility.IsDirty(importer) ||
                    AssetDatabase.LoadAllAssetsAtPath(path).Any(x => x != null && EditorUtility.IsDirty(x)))
                    throw new InvalidOperationException("対象assetに既存dirty編集があります。保存せず停止: " + path);
            }
        }

        private static Dictionary<string, Texture2D> LoadActorLightingTextures(string projectRoot, TextureRecord[] sourceTextures)
        {
            var textures = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
            foreach (TextureRecord record in sourceTextures)
            {
                string file = Path.GetFileName(record.stage), path = OutputRoot + "/Textures/" + record.kind + "/" + file;
                if (!Eq(Sha256(FullPath(projectRoot, path)), record.sha256)) throw new InvalidOperationException("所有texture SHA不一致: " + path);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                bool srgb = file == "T_Robot3_Body_Base_color.png" || file == "T_Robot3_Body_Emissive.png" || file == "TX_MAT1_BC.png" || file == "TX_MAT2_BC.png" || file == "TX_MAT1_EM.png";
                TextureImporterType type = file == "T_Robot3_Body_Normal_Unity.png" ? TextureImporterType.NormalMap : TextureImporterType.Default;
                Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (texture == null || importer == null || EditorUtility.IsDirty(texture) || EditorUtility.IsDirty(importer) || importer.sRGBTexture != srgb || importer.textureType != type)
                    throw new InvalidOperationException("所有texture import/dirty契約不一致: " + path);
                textures.Add(file, texture);
            }
            return textures;
        }

        /// <summary>既存ORMは読取検査だけです。設定を直すための再importは行いません。</summary>
        private static Texture2D ReadExistingActorOrm(string projectRoot, string expectedSha)
        {
            string path = FullPath(projectRoot, ActorOrmAssetPath), guid = AssetDatabase.AssetPathToGUID(ActorOrmAssetPath);
            if (!File.Exists(path))
            {
                if (File.Exists(path + ".meta") || !string.IsNullOrEmpty(guid)) throw new InvalidOperationException("ORM出力に孤立meta/登録があります。");
                return null;
            }
            var importer = AssetImporter.GetAtPath(ActorOrmAssetPath) as TextureImporter;
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(ActorOrmAssetPath);
            if (!Eq(Sha256(path), expectedSha) || string.IsNullOrEmpty(guid) || ActorOrmMetaGuid(path + ".meta") != guid ||
                importer == null || texture == null || EditorUtility.IsDirty(importer) || EditorUtility.IsDirty(texture) ||
                importer.textureType != TextureImporterType.Default || importer.sRGBTexture || importer.maxTextureSize != 4096 || texture.width != 4096 || texture.height != 4096)
                throw new InvalidOperationException("既存ORMのpinned SHA/GUID/Importer/dirty契約不一致。設定変更せず停止します。");
            return texture;
        }

        private static void ValidateActorUrpMaterial(Material material, int index, Dictionary<string, Texture2D> textures)
        {
            string baseFile = index == 0 ? "T_Robot3_Body_Base_color.png" : index == 1 ? "TX_MAT1_BC.png" : "TX_MAT2_BC.png";
            Texture2D emission = index == 0 ? textures["T_Robot3_Body_Emissive.png"] : index == 1 ? textures["TX_MAT1_EM.png"] : null;
            if (material.GetColor("_BaseColor") != Color.white || material.renderQueue != 2000 ||
                material.GetTextureScale("_BaseMap") != Vector2.one || material.GetTextureOffset("_BaseMap") != Vector2.zero ||
                material.GetFloat("_Surface") != 0f || material.GetFloat("_AlphaClip") != 0f ||
                material.GetTexture("_BaseMap") != textures[baseFile] || material.GetTexture("_EmissionMap") != emission ||
                emission != null && material.GetColor("_EmissionColor") != Color.white ||
                index > 0 && (material.GetFloat("_Metallic") != 0f || material.GetFloat("_Smoothness") != .5f || material.GetTexture("_BumpMap") != null || material.GetTexture("_MetallicGlossMap") != null || material.GetTexture("_OcclusionMap") != null) ||
                index == 0 && (material.GetTexture("_BumpMap") != textures["T_Robot3_Body_Normal_Unity.png"] || material.GetTexture("_MetallicGlossMap") != textures["Robot3_MetallicSmoothness.png"] ||
                    material.GetTexture("_OcclusionMap") != textures["T_Robot3_Body_Mixed_AO.png"] || material.GetFloat("_BumpScale") != 1f || material.GetFloat("_OcclusionStrength") != 1f || material.GetFloat("_Metallic") != 1f || material.GetFloat("_Smoothness") != 1f))
                throw new InvalidOperationException("元URP入力metadataがpinned値と異なります: " + material.name);
        }

        /// <summary>再実行は所有入力/設定が全部同じ場合だけ無変更で成功します。</summary>
        private static void ValidateActorKind4Material(Material material, Shader shader, int index, Dictionary<string, Texture2D> textures, Texture2D orm)
        {
            string baseFile = index == 0 ? "T_Robot3_Body_Base_color.png" : index == 1 ? "TX_MAT1_BC.png" : "TX_MAT2_BC.png";
            Texture2D normal = index == 0 ? textures["T_Robot3_Body_Normal_Unity.png"] : null;
            Texture2D emission = index == 0 ? textures["T_Robot3_Body_Emissive.png"] : index == 1 ? textures["TX_MAT1_EM.png"] : null;
            if (material.shader != shader || material.GetVector("_AsteriaStructure") != new Vector4(4f, index == 0 ? 1f : 0f, .5f, 1f) ||
                material.GetVector("_AsteriaStructureColor") != Vector4.one || material.renderQueue != 2000 ||
                material.shaderKeywords.Length != 0 || material.GetTag("RenderType", false) != "Opaque" ||
                material.GetFloat("_AsteriaStencilRef") != 0f || material.GetFloat("_AsteriaStencilWriteMask") != 0f ||
                material.GetTexture("_ShipBaseMap") != textures[baseFile] || material.GetTexture("_ShipOrmMap") != (index == 0 ? orm : null) ||
                material.GetTexture("_ShipNormalMap") != normal || material.GetTexture("_ShipEmissionMap") != emission)
                throw new InvalidOperationException("既存Kind4の入力/設定がpinned値と異なります。上書きしません: " + material.name);
            foreach (string property in new[] { "_ShipBaseMap", "_ShipOrmMap", "_ShipNormalMap", "_ShipEmissionMap" })
                if (material.GetTextureScale(property) != Vector2.one || material.GetTextureOffset(property) != Vector2.zero)
                    throw new InvalidOperationException("既存Kind4のtexture変換がpinned値と異なります: " + material.name + "/" + property);
        }

        [Serializable] private sealed class ActorOrmOwnershipReceipt { public string transaction, assetPath, guid, sha256, state; }
        private static void WriteActorOrmReceipt(string root, string transaction, string guid, string sha256, string state)
        {
            string folder = Path.Combine(root, ActorLightingStage, "V2", "OrmOwnership");
            Directory.CreateDirectory(folder);
            var receipt = new ActorOrmOwnershipReceipt { transaction = transaction, assetPath = ActorOrmAssetPath, guid = guid ?? "", sha256 = sha256, state = state };
            File.WriteAllText(Path.Combine(folder, transaction + ".json"), JsonUtility.ToJson(receipt, true), new UTF8Encoding(false));
        }

        private static string ActorOrmMetaGuid(string meta)
        {
            if (!File.Exists(meta)) return null;
            string line = File.ReadLines(meta).SingleOrDefault(x => x.StartsWith("guid: ", StringComparison.Ordinal));
            return line == null ? null : line.Substring(6).Trim();
        }

        /// <summary>このtransactionが新規作成した同hash/同GUIDのORMだけを削除します。既存ORMには呼びません。</summary>
        private static bool CleanupCreatedActorOrm(string root, string createdGuid, string expectedSha)
        {
            string path = FullPath(root, ActorOrmAssetPath);
            if (!File.Exists(path) || !Eq(Sha256(path), expectedSha)) return false;
            string currentGuid = AssetDatabase.AssetPathToGUID(ActorOrmAssetPath), metaGuid = ActorOrmMetaGuid(path + ".meta");
            if (string.IsNullOrEmpty(createdGuid))
            {
                if (File.Exists(path + ".meta") || !string.IsNullOrEmpty(currentGuid)) return false;
                File.Delete(path);
                return !File.Exists(path);
            }
            if (createdGuid != currentGuid || createdGuid != metaGuid) return false;
            return AssetDatabase.DeleteAsset(ActorOrmAssetPath) && !File.Exists(path) && !File.Exists(path + ".meta");
        }

        /// <summary>Kind4は輸入UV0だけを使い、UV1/UV2を街路・建物Tagとして解釈しません。</summary>
        private static void ConfigureActorSceneMaterial(Material material, Shader shader, Texture2D baseMap,
            Texture2D orm, Texture2D normal, Texture2D emission, bool hasPbrMaps)
        {
            material.shader = shader;
            material.shaderKeywords = Array.Empty<string>();
            material.SetVector("_AsteriaStructure", new Vector4(4f, hasPbrMaps ? 1f : 0f, .5f, 1f));
            material.SetVector("_AsteriaStructureColor", Vector4.one);
            material.SetTexture("_ShipBaseMap", baseMap); material.SetTexture("_ShipOrmMap", orm);
            material.SetTexture("_ShipNormalMap", normal); material.SetTexture("_ShipEmissionMap", emission);
            foreach (string property in new[] { "_ShipBaseMap", "_ShipOrmMap", "_ShipNormalMap", "_ShipEmissionMap" })
            { material.SetTextureScale(property, Vector2.one); material.SetTextureOffset(property, Vector2.zero); }
            material.SetFloat("_AsteriaStencilRef", 0f); material.SetFloat("_AsteriaStencilWriteMask", 0f);
            material.SetOverrideTag("RenderType", "Opaque"); material.renderQueue = 2000;
            EditorUtility.SetDirty(material);
        }


        /// <summary>生成した参照・正規化・clip結合だけを専用JSONへ保存する。Sceneは変更しません。</summary>
        internal static string Describe()
        {
            var data = AssetDatabase.LoadAssetAtPath<ActorAssets>(ConfigPath);
            if (data == null) throw new InvalidOperationException("Actor assetは未生成です。");
            string output = Path.Combine(ProjectRoot, StageRoot, "build-summary.json");
            File.WriteAllText(output, EditorJsonUtility.ToJson(data, true), new UTF8Encoding(false));
            return "Actor assets: " + ConfigPath + "\nAndroid " + data.android.normalization.sourceHeightMeters + " -> " + data.android.normalization.targetHeightMeters + "m; " + AuditText(data.android.walkBinding) +
                "\nMech " + data.mech.normalization.sourceHeightMeters + " -> " + data.mech.normalization.targetHeightMeters + "m; " + AuditText(data.mech.walkBinding) + "\nreport=" + output;
        }

        private static ActorAssets.Actor ToActor(ActorBuild actor) => new ActorAssets.Actor
        {
            preparedPrefab = actor.prefab,
            animatorPath = actor.animatorPath,
            idle = actor.idle,
            walkInPlace = actor.walk,
            litMaterials = actor.materials,
            radialMaterials = Array.Empty<Material>(),
            normalization = actor.normalization,
            idleBinding = actor.idleAudit,
            walkBinding = actor.walkAudit
        };

        private static ActorBuild BuildActor(string projectRoot, Scene previewScene, SourceContract[] contracts,
            string label, string modelRole, string idleRole, string walkRole, IReadOnlyDictionary<string, Material> materialMap)
        {
            SourceContract modelContract = Contract(contracts, modelRole);
            AnimationClip idleSource = LoadPrimaryClip(Contract(contracts, idleRole).assetPath);
            AnimationClip walkSource = LoadPrimaryClip(Contract(contracts, walkRole).assetPath);
            GameObject modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(modelContract.assetPath);
            if (modelAsset == null) throw new InvalidOperationException("FBX prefabを読み込めません: " + modelContract.assetPath);

            var wrapper = EditorUtility.CreateGameObjectWithHideFlags(label + "ActorRoot", HideFlags.HideAndDontSave);
            SceneManager.MoveGameObjectToScene(wrapper, previewScene);
            wrapper.hideFlags = HideFlags.None;
            var geometry = EditorUtility.CreateGameObjectWithHideFlags("Geometry", HideFlags.HideAndDontSave);
            SceneManager.MoveGameObjectToScene(geometry, previewScene);
            geometry.transform.SetParent(wrapper.transform, false);
            geometry.hideFlags = HideFlags.None;
            GameObject model = PrefabUtility.InstantiatePrefab(modelAsset, previewScene) as GameObject;
            if (model == null) throw new InvalidOperationException("FBX prefabをPreview Sceneへ生成できません: " + modelContract.assetPath);
            model.transform.SetParent(geometry.transform, false); // FBX root poseを維持する。
            Vector3 rootPosition = model.transform.localPosition;
            Quaternion rootRotation = model.transform.localRotation;
            Vector3 rootScale = model.transform.localScale;

            BoundsInfo bounds = MeasureMeshBounds(wrapper.transform, model);
            float height = bounds.max.y - bounds.min.y;
            if (!Finite(height) || height <= 0f) throw new InvalidOperationException(label + "のMesh.bounds高さが不正です。");
            float targetHeight = Contract(contracts, modelRole).targetHeightMeters;
            float scale = targetHeight / height;
            float footOffset = -bounds.min.y * scale;
            geometry.transform.localScale = Vector3.one * scale;
            geometry.transform.localPosition = new Vector3(0f, footOffset, 0f);

            Material[] usedMaterials = AssignMaterials(model, materialMap, label);
            SkinnedMeshRenderer[] skinned = model.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (skinned.Length == 0) throw new InvalidOperationException(label + "にSkinnedMeshRendererがありません。");
            if (model.GetComponentInChildren<Animator>(true) != null) throw new InvalidOperationException(label + "に既存Animatorがあるため停止しました。");
            string rootName = FirstCurveRootName(idleSource);
            Transform skeletonRoot = string.IsNullOrEmpty(rootName) ? null : FindDeep(model.transform, rootName);
            skeletonRoot ??= skinned.Select(x => x.rootBone).FirstOrDefault(x => x != null);
            if (skeletonRoot == null) throw new InvalidOperationException(label + "のskeleton rootを特定できません。");
            Transform animatorRoot = skeletonRoot.parent != null ? skeletonRoot.parent : skeletonRoot;
            Animator animator = animatorRoot.gameObject.AddComponent<Animator>();
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            PrefabUtility.RecordPrefabInstancePropertyModifications(animator);

            AnimationClip idleCopy = RebindClip(idleSource, animatorRoot, skeletonRoot, label + "_Idle", out var idleAudit);
            AnimationClip walkCopy = RebindClip(walkSource, animatorRoot, skeletonRoot, label + "_WalkInPlace", out var walkAudit);
            if (idleAudit.reboundBindings == 0 || walkAudit.reboundBindings == 0)
                throw new InvalidOperationException(label + "のclipがtarget skeletonへ結合できませんでした。");
            if (idleAudit.unmatchedBindings > 0 || walkAudit.unmatchedBindings > 0)
                Debug.LogWarning(label + " clip未対応binding: Idle " + AuditText(idleAudit) + "; Walk " + AuditText(walkAudit));

            string clipDir = OutputRoot + "/Clips/" + label;
            string idlePath = clipDir + "/" + label + "_Idle.anim";
            string walkPath = clipDir + "/" + label + "_WalkInPlace.anim";
            CreateAssetChecked(idleCopy, idlePath);
            CreateAssetChecked(walkCopy, walkPath);
            string prefabPath = OutputRoot + "/Prefabs/" + label + "Actor.prefab";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(wrapper, prefabPath, out bool saved);
            if (!saved || prefab == null) throw new InvalidOperationException("Prefab保存に失敗しました: " + prefabPath);
            return new ActorBuild
            {
                prefab = prefab,
                animatorPath = RelativePath(wrapper.transform, animatorRoot),
                idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(idlePath),
                walk = AssetDatabase.LoadAssetAtPath<AnimationClip>(walkPath),
                materials = usedMaterials,
                idleAudit = idleAudit,
                walkAudit = walkAudit,
                normalization = new ActorAssets.Normalization
                {
                    sourceModelPath = modelContract.assetPath,
                    sourceModelGuid = modelContract.guid,
                    sourceModelSha256 = modelContract.fileSha256,
                    sourceRootPosition = rootPosition,
                    sourceRootRotation = rootRotation,
                    sourceRootScale = rootScale,
                    sourceFrameBoundsMin = bounds.min,
                    sourceFrameBoundsMax = bounds.max,
                    sourceHeightMeters = height,
                    targetHeightMeters = targetHeight,
                    wrapperUniformScale = scale,
                    wrapperFootOffsetMeters = footOffset
                }
            };
        }

        private static BoundsInfo MeasureMeshBounds(Transform wrapper, GameObject model)
        {
            Vector3 min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            Vector3 max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            int count = 0;
            foreach (SkinnedMeshRenderer renderer in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                Mesh mesh = renderer.sharedMesh;
                if (mesh == null) continue;
                Bounds bounds = mesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var local = new Vector3((i & 1) == 0 ? bounds.min.x : bounds.max.x,
                        (i & 2) == 0 ? bounds.min.y : bounds.max.y, (i & 4) == 0 ? bounds.min.z : bounds.max.z);
                    Vector3 point = wrapper.InverseTransformPoint(renderer.transform.TransformPoint(local));
                    min = Vector3.Min(min, point);
                    max = Vector3.Max(max, point);
                }
                count++;
            }
            if (count == 0) throw new InvalidOperationException("Mesh.boundsを持つSkinnedMeshRendererがありません。");
            return new BoundsInfo { min = min, max = max };
        }

        private static Material[] AssignMaterials(GameObject model, IReadOnlyDictionary<string, Material> materialMap, string label)
        {
            var used = new HashSet<Material>();
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                Material[] slots = renderer.sharedMaterials;
                if (slots.Length == 0) continue;
                var assigned = new Material[slots.Length];
                for (int i = 0; i < slots.Length; i++)
                {
                    Material source = slots[i];
                    if (source == null || !materialMap.TryGetValue(source.name, out assigned[i]))
                        throw new InvalidOperationException(label + "に未対応material slotがあります: " + renderer.name + " / " + (source == null ? "<null>" : source.name));
                    used.Add(assigned[i]);
                }
                renderer.sharedMaterials = assigned;
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            }
            if (used.Count != materialMap.Count) throw new InvalidOperationException(label + "の全material mappingがRenderer slotに使われていません。");
            return used.OrderBy(x => x.name, StringComparer.Ordinal).ToArray();
        }

        private static Material CreateAndroidMaterial(Shader lit, IReadOnlyDictionary<string, Texture2D> textures)
        {
            Material material = NewLitMaterial("AndroidBase", lit);
            material.SetTexture("_BaseMap", Texture(textures, "T_Robot3_Body_Base_color.png"));
            material.SetTexture("_BumpMap", Texture(textures, "T_Robot3_Body_Normal_Unity.png"));
            material.SetTexture("_MetallicGlossMap", Texture(textures, "Robot3_MetallicSmoothness.png"));
            material.SetTexture("_OcclusionMap", Texture(textures, "T_Robot3_Body_Mixed_AO.png"));
            material.SetTexture("_EmissionMap", Texture(textures, "T_Robot3_Body_Emissive.png"));
            material.EnableKeyword("_NORMALMAP");
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            material.EnableKeyword("_OCCLUSIONMAP");
            material.EnableKeyword("_EMISSION");
            material.SetFloat("_Metallic", 1f);
            material.SetFloat("_Smoothness", 1f); // packed map alphaは1 - roughness。
            material.SetFloat("_OcclusionStrength", 1f);
            material.SetColor("_EmissionColor", Color.white);
            CreateAssetChecked(material, OutputRoot + "/Materials/AndroidBase.mat");
            return material;
        }

        private static Material CreateMechMaterial(Shader lit, string name, IReadOnlyDictionary<string, Texture2D> textures, string baseColor, string emission)
        {
            Material material = NewLitMaterial(name, lit);
            material.SetTexture("_BaseMap", Texture(textures, baseColor));
            if (emission != null)
            {
                material.SetTexture("_EmissionMap", Texture(textures, emission));
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", Color.white);
            }
            // Mech NMR/ORM channel layoutは未知なので接続しない。
            CreateAssetChecked(material, OutputRoot + "/Materials/" + name + ".mat");
            return material;
        }

        private static Material NewLitMaterial(string name, Shader shader)
        {
            var material = new Material(shader) { name = name };
            material.SetColor("_BaseColor", Color.white);
            material.SetFloat("_Surface", 0f);
            material.SetFloat("_AlphaClip", 0f);
            material.SetOverrideTag("RenderType", "Opaque");
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
            return material;
        }

        private static Dictionary<string, Texture2D> ImportPreparedTextures(string projectRoot, TextureRecord[] records)
        {
            var result = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
            foreach (TextureRecord record in records)
            {
                string input = Path.GetFullPath(Path.Combine(projectRoot, TextureStage, record.stage));
                if (!File.Exists(input) || !string.Equals(Sha256(input), record.sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Prepared texture SHA不一致: " + record.stage);
                string file = Path.GetFileName(record.stage);
                string assetPath = OutputRoot + "/Textures/" + record.kind + "/" + file;
                string output = FullPath(projectRoot, assetPath);
                if (File.Exists(output) || AssetDatabase.LoadMainAssetAtPath(assetPath) != null)
                    throw new InvalidOperationException("Texture出力先が既存です: " + assetPath);
                File.Copy(input, output, false);
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
                var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (importer == null) throw new InvalidOperationException("TextureImporterがありません: " + assetPath);
                importer.textureType = file == "T_Robot3_Body_Normal_Unity.png" ? TextureImporterType.NormalMap : TextureImporterType.Default;
                importer.sRGBTexture = file == "T_Robot3_Body_Base_color.png" || file == "T_Robot3_Body_Emissive.png" ||
                    file == "TX_MAT1_BC.png" || file == "TX_MAT2_BC.png" || file == "TX_MAT1_EM.png";
                importer.maxTextureSize = 4096;
                importer.SaveAndReimport();
                Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                if (texture == null) throw new InvalidOperationException("Prepared Texture importに失敗しました: " + assetPath);
                result[file] = texture;
            }
            return result;
        }

        private static Texture2D Texture(IReadOnlyDictionary<string, Texture2D> textures, string name)
        {
            if (!textures.TryGetValue(name, out Texture2D texture) || texture == null) throw new InvalidOperationException("Prepared textureがありません: " + name);
            return texture;
        }

        private static AnimationClip LoadPrimaryClip(string path)
        {
            AnimationClip[] all = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().ToArray();
            AnimationClip[] primary = all.Where(x => string.Equals(x.name, "Unreal Take", StringComparison.Ordinal)).ToArray();
            if (primary.Length != 1 || primary[0].name.StartsWith("__preview__", StringComparison.Ordinal))
                throw new InvalidOperationException("非preview 'Unreal Take' clipが一意ではありません: " + path);
            return primary[0];
        }

        private static string FirstCurveRootName(AnimationClip clip)
        {
            EditorCurveBinding first = AnimationUtility.GetCurveBindings(clip).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.path));
            return string.IsNullOrEmpty(first.path) ? string.Empty : first.path.Split('/')[0];
        }

        private static AnimationClip RebindClip(AnimationClip source, Transform animatorRoot, Transform skeletonRoot, string name, out ActorAssets.CurveBindingAudit audit)
        {
            AnimationClip copy = UnityEngine.Object.Instantiate(source);
            copy.name = name;
            audit = default;
            foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(copy))
            {
                audit.totalBindings++;
                AnimationCurve curve = AnimationUtility.GetEditorCurve(copy, binding);
                AnimationUtility.SetEditorCurve(copy, binding, null);
                if (!TryRebindPath(binding.path, animatorRoot, skeletonRoot, out string target, out bool rootPose))
                {
                    if (rootPose) audit.droppedRootPoseBindings++; else audit.unmatchedBindings++;
                    continue;
                }
                EditorCurveBinding rebound = binding;
                rebound.path = target;
                AnimationUtility.SetEditorCurve(copy, rebound, curve);
                audit.reboundBindings++;
            }
            foreach (EditorCurveBinding binding in AnimationUtility.GetObjectReferenceCurveBindings(copy))
            {
                audit.totalBindings++;
                ObjectReferenceKeyframe[] curve = AnimationUtility.GetObjectReferenceCurve(copy, binding);
                AnimationUtility.SetObjectReferenceCurve(copy, binding, null);
                if (!TryRebindPath(binding.path, animatorRoot, skeletonRoot, out string target, out bool rootPose))
                {
                    if (rootPose) audit.droppedRootPoseBindings++; else audit.unmatchedBindings++;
                    continue;
                }
                EditorCurveBinding rebound = binding;
                rebound.path = target;
                AnimationUtility.SetObjectReferenceCurve(copy, rebound, curve);
                audit.reboundBindings++;
            }
            EditorUtility.SetDirty(copy);
            return copy;
        }

        private static bool TryRebindPath(string sourcePath, Transform animatorRoot, Transform skeletonRoot, out string target, out bool rootPose)
        {
            target = string.Empty;
            rootPose = false;
            string[] parts = (sourcePath ?? string.Empty).Split('/');
            Transform start = parts[0].Length == 0 ? animatorRoot : FindDeep(animatorRoot, parts[0]);
            if (start == null) return false;
            string rest = string.Join("/", parts.Skip(1));
            if (start == skeletonRoot && rest.Length == 0) { rootPose = true; return false; }
            string prefix = RelativePath(animatorRoot, start);
            target = prefix.Length == 0 ? rest : rest.Length == 0 ? prefix : prefix + "/" + rest;
            return target.Length == 0 || animatorRoot.Find(target) != null;
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform child in root) { Transform found = FindDeep(child, name); if (found != null) return found; }
            return null;
        }

        private static string RelativePath(Transform root, Transform node)
        {
            var parts = new List<string>();
            for (Transform current = node; current != null && current != root; current = current.parent) parts.Add(current.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        private static SourceContract[] ReadContracts(string projectRoot)
        {
            string path = Path.Combine(projectRoot, StageRoot, "source-contracts.json");
            if (!File.Exists(path)) throw new FileNotFoundException("source-contracts.jsonがありません。", path);
            if (!Eq(Sha256(path), ContractsSha256)) throw new InvalidOperationException("source-contracts.jsonが候補baselineから変化しました。");
            SourceContract[] items = JsonUtility.FromJson<ContractEnvelope>("{\"items\":" + File.ReadAllText(path, Encoding.UTF8) + "}").items;
            if (items == null || items.Length != 6) throw new InvalidOperationException("FBX source contractは6件必要です。");
            return items;
        }

        private static TextureRecord[] ReadTextureManifest(string projectRoot)
        {
            string path = Path.Combine(projectRoot, TextureStage, "provenance.json");
            if (!File.Exists(path)) throw new FileNotFoundException("prepared texture provenanceがありません。", path);
            if (!Eq(Sha256(path), TextureProvenanceSha256)) throw new InvalidOperationException("texture provenanceが候補baselineから変化しました。");
            TextureManifest manifest = JsonUtility.FromJson<TextureManifest>(File.ReadAllText(path, Encoding.UTF8));
            if (manifest.files == null || manifest.files.Length != 10 || !manifest.originalsUntouched || manifest.sharedAssetsApplied ||
                manifest.unknownNotUsed == null || !manifest.unknownNotUsed.Contains("Mech NMR channel layout") || !manifest.unknownNotUsed.Contains("Mech ORM channel layout"))
                throw new InvalidOperationException("prepared texture provenanceの件数、未知channel、適用状態が想定外です。");
            return manifest.files;
        }

        private static void VerifySourceContracts(string projectRoot, IEnumerable<SourceContract> contracts)
        {
            foreach (SourceContract item in contracts)
            {
                string path = FullPath(projectRoot, item.assetPath);
                string meta = path + ".meta";
                if (!File.Exists(path) || !File.Exists(meta) || !Eq(Sha256(path), item.fileSha256) || !Eq(Sha256(meta), item.metaSha256) ||
                    !Eq(AssetDatabase.AssetPathToGUID(item.assetPath), item.guid))
                    throw new InvalidOperationException("FBX path/content/meta/GUIDがbaselineと一致しません。変更せず停止: " + item.assetPath);
                var importer = AssetImporter.GetAtPath(item.assetPath) as ModelImporter;
                if (importer == null || importer.animationType.ToString() != item.expectedAnimationType || importer.avatarSetup.ToString() != item.expectedAvatarSetup ||
                    !Mathf.Approximately(importer.globalScale, item.expectedGlobalScale) || !Mathf.Approximately(importer.fileScale, item.expectedFileScale) ||
                    importer.useFileScale != item.expectedUseFileScale || importer.importAnimation != item.expectedImportAnimation)
                    throw new InvalidOperationException("FBX importerがprobe基準と異なります。Importer変更はせず停止: " + item.assetPath);
            }
        }

        private static SourceContract Contract(IEnumerable<SourceContract> all, string role) => all.Single(x => x.role == role);
        private static string AuditText(ActorAssets.CurveBindingAudit a) => a.reboundBindings + "/" + a.totalBindings + " rebound, root dropped=" + a.droppedRootPoseBindings + ", unmatched=" + a.unmatchedBindings;
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        private static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName;
        private static string FullPath(string root, string relative) => Path.GetFullPath(Path.Combine(root, relative));
        private static string Sha256(string path) { using (var sha = SHA256.Create()) using (var stream = File.OpenRead(path)) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty); }

        private static void CreateAssetFolder(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath)) throw new InvalidOperationException("新規出力folderが既にあります: " + assetPath);
            string parent = Path.GetDirectoryName(assetPath).Replace('\\', '/');
            string leaf = Path.GetFileName(assetPath);
            if (!AssetDatabase.IsValidFolder(parent)) CreateAssetFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }

        private static void CreateAssetChecked(UnityEngine.Object asset, string path)
        {
            if (AssetDatabase.LoadMainAssetAtPath(path) != null || File.Exists(FullPath(ProjectRoot, path)))
                throw new InvalidOperationException("Builder-owned assetが既にあります: " + path);
            AssetDatabase.CreateAsset(asset, path);
        }
    }
}
#endif
