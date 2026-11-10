#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Omni.Asteria.Editor
{
    /// <summary>AsteriaStreet向けFab素材のimport結果とrigを読み取り、actor組込み前の確認情報を専用stageへ出力します。</summary>
    internal static class AsteriaActorImportProbe
    {
        private const string OutputPath = "TestResults/ChatConsolidation/20261026-163640/Execution02/AsteriaProbePlan/actor-import-probe.json";
        private static readonly string[] ModelPaths =
        {
            "Assets/Omni/Development/LocalAssets/Fab/Mech/SK_MPMECH_LOD0.fbx",
            "Assets/Omni/Development/LocalAssets/Fab/Android/SKM_Robot3_Full.fbx"
        };
        private static readonly string[] ClipPaths =
        {
            "Assets/Omni/Development/LocalAssets/Fab/Mech/MM_Idle_ANIM.fbx",
            "Assets/Omni/Development/LocalAssets/Fab/Mech/MM_Walk_InPlace_ANIM.fbx",
            "Assets/Omni/Development/LocalAssets/Fab/Android/MM_Idle.fbx",
            "Assets/Omni/Development/LocalAssets/Fab/Android/MM_Walk_InPlace.fbx"
        };

        [Serializable] private sealed class Report { public string generatedUtc; public List<FileRecord> files = new List<FileRecord>(); }
        [Serializable] private sealed class FileRecord
        {
            public string assetPath, fileSha256, importerType, materialImportMode, animationType, avatarSetup;
            public string sourceAvatarName, sourceAvatarPath;
            public float globalScale, fileScale;
            public bool useFileScale, importAnimation;
            public List<SubAssetRecord> subAssets = new List<SubAssetRecord>();
            public List<MaterialRecord> materials = new List<MaterialRecord>();
            public List<TransformRecord> transforms = new List<TransformRecord>();
            public List<RendererRecord> renderers = new List<RendererRecord>();
            public List<ClipRecord> clips = new List<ClipRecord>();
        }
        [Serializable] private sealed class SubAssetRecord { public string type, name, guid; public bool isAvatar, avatarIsValid, avatarIsHuman; }
        [Serializable] private sealed class MaterialRecord { public string name, assetPath, guid, shader; public List<TextureRecord> textures = new List<TextureRecord>(); }
        [Serializable] private sealed class TextureRecord { public string property, name, assetPath, guid; }
        [Serializable] private sealed class TransformRecord { public string path, parent; public Vector3 localPosition, localScale; public Quaternion localRotation; }
        [Serializable] private sealed class RendererRecord
        {
            public string path, kind, rootBonePath, meshName;
            public int vertexCount, triangleIndexCount;
            public Bounds meshLocalBounds;
            public Vector3 rootLocalBoundsMin, rootLocalBoundsMax;
            public List<string> bonePaths = new List<string>();
            public List<string> materialNames = new List<string>();
        }
        [Serializable] private sealed class ClipRecord { public string name, assetPath; public float length; public List<string> rootBindings = new List<string>(); }

        // AsteriaStreetの素材・rig確認コマンドから呼び出し、専用JSONだけを書き出します。
        internal static string Run()
        {
            var report = new Report { generatedUtc = DateTime.UtcNow.ToString("o") };
            foreach (string path in ModelPaths) report.files.Add(ReadModel(path));
            foreach (string path in ClipPaths) report.files.Add(ReadClips(path));
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string fullOutput = Path.GetFullPath(Path.Combine(projectRoot, OutputPath));
            string stageRoot = Path.GetFullPath(Path.Combine(projectRoot, "TestResults/ChatConsolidation/20261026-163640/Execution02/AsteriaProbePlan"));
            if (!fullOutput.StartsWith(stageRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Probe output escaped its dedicated stage.");
            Directory.CreateDirectory(Path.GetDirectoryName(fullOutput));
            File.WriteAllText(fullOutput, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
            return "Read-only import probe wrote " + OutputPath;
        }

        private static FileRecord ReadModel(string path)
        {
            var record = NewFile(path);
            var seenMaterials = new HashSet<Material>();
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer != null)
            {
                record.importerType = importer.GetType().FullName;
                record.materialImportMode = importer.materialImportMode.ToString();
                record.animationType = importer.animationType.ToString();
                record.avatarSetup = importer.avatarSetup.ToString();
                record.importAnimation = importer.importAnimation;
                record.globalScale = importer.globalScale;
                record.fileScale = importer.fileScale;
                record.useFileScale = importer.useFileScale;
                var sourceAvatar = importer.sourceAvatar;
                record.sourceAvatarName = sourceAvatar == null ? "" : sourceAvatar.name;
                record.sourceAvatarPath = sourceAvatar == null ? "" : AssetDatabase.GetAssetPath(sourceAvatar);
            }
            foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                record.subAssets.Add(ReadSubAsset(asset));
                if (asset is Material material && seenMaterials.Add(material)) record.materials.Add(ReadMaterial(material));
                if (asset is AnimationClip clip) record.clips.Add(ReadClip(clip, path));
            }
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (root == null) return record;
            var rootTransform = root.transform;
            foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
            {
                record.transforms.Add(new TransformRecord
                {
                    path = RelativePath(rootTransform, transform),
                    parent = transform.parent == null ? "" : RelativePath(rootTransform, transform.parent),
                    localPosition = transform.localPosition,
                    localRotation = transform.localRotation,
                    localScale = transform.localScale
                });
            }
            foreach (var animator in root.GetComponentsInChildren<Animator>(true))
            {
                var avatar = animator.avatar;
                record.subAssets.Add(new SubAssetRecord
                {
                    type = "Animator",
                    name = RelativePath(rootTransform, animator.transform) + " | avatar=" + (avatar == null ? "<null>" : avatar.name),
                    guid = avatar == null ? "" : GuidFor(avatar)
                });
            }
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var material in renderer.sharedMaterials) if (material != null && seenMaterials.Add(material)) record.materials.Add(ReadMaterial(material));
                var result = new RendererRecord { path = RelativePath(rootTransform, renderer.transform), kind = renderer.GetType().Name };
                foreach (var material in renderer.sharedMaterials) result.materialNames.Add(material == null ? "<null>" : material.name);
                var skinned = renderer as SkinnedMeshRenderer;
                var meshFilter = renderer.GetComponent<MeshFilter>();
                Mesh mesh = skinned != null ? skinned.sharedMesh : meshFilter == null ? null : meshFilter.sharedMesh;
                if (skinned != null)
                {
                    result.rootBonePath = skinned.rootBone == null ? "" : RelativePath(rootTransform, skinned.rootBone);
                    foreach (var bone in skinned.bones) result.bonePaths.Add(bone == null ? "<null>" : RelativePath(rootTransform, bone));
                }
                if (mesh != null)
                {
                    result.meshName = mesh.name;
                    result.vertexCount = mesh.vertexCount;
                    for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
                        result.triangleIndexCount += (int)mesh.GetIndexCount(subMesh);
                    result.meshLocalBounds = mesh.bounds;
                    Vector3 min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
                    Vector3 max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
                    var b = mesh.bounds;
                    for (int i = 0; i < 8; i++)
                    {
                        var p = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                        p = rootTransform.InverseTransformPoint(renderer.transform.TransformPoint(p));
                        min = Vector3.Min(min, p); max = Vector3.Max(max, p);
                    }
                    result.rootLocalBoundsMin = min; result.rootLocalBoundsMax = max;
                }
                record.renderers.Add(result);
            }
            return record;
        }

        private static FileRecord ReadClips(string path)
        {
            var record = NewFile(path);
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer != null)
            {
                record.importerType = importer.GetType().FullName;
                record.animationType = importer.animationType.ToString();
                record.avatarSetup = importer.avatarSetup.ToString();
                record.importAnimation = importer.importAnimation;
                record.globalScale = importer.globalScale;
                record.fileScale = importer.fileScale;
                record.useFileScale = importer.useFileScale;
                var sourceAvatar = importer.sourceAvatar;
                record.sourceAvatarName = sourceAvatar == null ? "" : sourceAvatar.name;
                record.sourceAvatarPath = sourceAvatar == null ? "" : AssetDatabase.GetAssetPath(sourceAvatar);
            }
            foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                record.subAssets.Add(ReadSubAsset(asset));
                if (asset is AnimationClip clip) record.clips.Add(ReadClip(clip, path));
            }
            return record;
        }

        private static SubAssetRecord ReadSubAsset(UnityEngine.Object asset)
        {
            var avatar = asset as Avatar;
            return new SubAssetRecord
            {
                type = asset.GetType().FullName,
                name = asset.name,
                guid = GuidFor(asset),
                isAvatar = avatar != null,
                avatarIsValid = avatar != null && avatar.isValid,
                avatarIsHuman = avatar != null && avatar.isHuman
            };
        }

        private static FileRecord NewFile(string path) => new FileRecord { assetPath = path, fileSha256 = Sha256(Path.GetFullPath(Path.Combine(Directory.GetParent(Application.dataPath).FullName, path))) };
        private static ClipRecord ReadClip(AnimationClip clip, string path)
        {
            var result = new ClipRecord { name = clip.name, assetPath = path, length = clip.length };
            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
                if (string.IsNullOrEmpty(binding.path)) result.rootBindings.Add(binding.type.FullName + ":" + binding.propertyName);
            return result;
        }
        private static MaterialRecord ReadMaterial(Material material)
        {
            var record = new MaterialRecord { name = material.name, assetPath = AssetDatabase.GetAssetPath(material), guid = GuidFor(material), shader = material.shader == null ? "<null>" : material.shader.name };
            if (material.shader != null)
                for (int i = 0; i < material.shader.GetPropertyCount(); i++)
                    if (material.shader.GetPropertyType(i) == UnityEngine.Rendering.ShaderPropertyType.Texture)
                    {
                        string property = material.shader.GetPropertyName(i);
                        var texture = material.GetTexture(property);
                        record.textures.Add(new TextureRecord { property = property, name = texture == null ? "" : texture.name, assetPath = texture == null ? "" : AssetDatabase.GetAssetPath(texture), guid = texture == null ? "" : GuidFor(texture) });
                    }
            return record;
        }
        private static string RelativePath(Transform root, Transform child)
        {
            if (root == child) return "";
            var names = new Stack<string>();
            for (var t = child; t != null && t != root; t = t.parent) names.Push(t.name);
            return string.Join("/", names.ToArray());
        }
        private static string GuidFor(UnityEngine.Object asset)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            return string.IsNullOrEmpty(path) ? "" : AssetDatabase.AssetPathToGUID(path);
        }
        private static string Sha256(string path)
        {
            using (var sha = SHA256.Create()) using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToUpperInvariant();
        }
    }
}
#endif





