using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Omni.Verification.Vfx;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.VFX;
using L = Omni.Logical;
using LogicalTransform = Omni.Logical.Transform;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// VFX の出力を1つずつ分離して確かめる Module Scene（<see cref="VfxModuleDefinitions.SceneFolder"/>）を作ります。
    /// <para>
    /// 全体を原点から <see cref="FrameOffset"/> m ずらした Logical の枠に置きます。安全域の内側なので共有の経路を通り、
    /// カメラが原点に無いので、照明に原点のずれが混じると見えます。
    /// - 近い群（<see cref="NearDistance"/> m 先）: 左に VFX、右に参照メッシュ。写像は視線の向きを保つので、標準と Radial の画像は照明が正しければ一致する。
    /// - 遠い群（<see cref="FarDistance"/> m 先、倍率 <see cref="FarScale"/>、写像が効く）: VFX と参照メッシュを同じ場所に重ねる。
    /// 照明は各群のそばの点光源と、影を落とすディレクショナルです。採点は <see cref="VfxModuleVerification"/> です。
    /// </para>
    /// <para>fixture の <c>.vfx</c> は開発環境の生成器が作ってコミットしたものを読むだけです。無い Module は作りません。</para>
    /// </summary>
    public static class VfxModuleVerificationSceneBuilder
    {
        public static readonly Vector3 FrameOffset = new Vector3(400f, 0f, 250f);
        public static readonly Vector3 CameraPosition = new Vector3(0f, 2f, -10f);
        public const float NearDistance = 6f;
        public const float NearHalfSeparation = 2.2f;
        public const float NearHeight = -0.8f;
        public const float FarDistance = 400f;
        public const float FarHeight = 60f;
        public const float FarScale = 40f;
        /// <summary>カメラの背景色（線形）。採点の前景のマスクはこの色との差で作ります。</summary>
        public static readonly Color Background = new Color(0.02f, 0.025f, 0.035f, 1f);

        public const string CameraName = "VFX Module Camera";
        public const string NearEffectName = "Near VFX";
        public const string FarEffectName = "Far VFX";
        public const string NearReferenceName = "Near Reference";
        public const string FarReferenceName = "Far Reference";

        private static readonly string MaterialFolder = RenderingRegressionSceneBuilder.Generated + "/Materials";
        public static readonly string ReferenceLitPath = MaterialFolder + "/VfxModule_ReferenceLit.mat";
        public static readonly string ReferenceUnlitPath = MaterialFolder + "/VfxModule_ReferenceUnlit.mat";
        public static readonly string ReceiverPath = MaterialFolder + "/VfxModule_Receiver.mat";
        public static readonly string OccluderPath = MaterialFolder + "/VfxModule_Occluder.mat";
        /// <summary>VFX の URP Lit の出力の既定の smoothness（参照の材質をそろえます）。</summary>
        public const float LitSmoothness = 0.5f;

        // 開発用メニュー: 開発プロジェクトが OMNI_DEVELOPMENT を定義したときだけ登録する（配布のパッケージには出さない。DevelopmentDocs/Verification.md）。
#if OMNI_DEVELOPMENT
        private static void BuildMenu() => Debug.Log(Build());
#endif

        [OmniVerificationSceneAction(VfxModuleDefinitions.SceneFolderRelative + "/", "Module を全て作り直す", Order = 20,
            Tooltip = "全ての VFX の Module Scene を作り直して保存します。")]
        private static string RebuildAction() => Build();

        /// <summary>fixture のある全ての Module の Scene を作り直し、一覧へ足します。開いていた Scene の構成は元へ戻します。</summary>
        public static string Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Play Mode を終えてから作り直してください。");
            }
            string[] dirty = Enumerable.Range(0, SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt)
                .Where(scene => scene.IsValid() && scene.isLoaded && scene.isDirty)
                .Select(scene => string.IsNullOrEmpty(scene.path) ? scene.name : scene.path)
                .ToArray();
            if (dirty.Length > 0)
            {
                throw new InvalidOperationException("未保存の変更がある Scene が開いているので止めました: " + string.Join(", ", dirty));
            }

            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            bool restore = previousSetup.Length > 0 && previousSetup.All(setup => !string.IsNullOrEmpty(setup.path));
            var built = new List<string>();
            var skipped = new List<string>();
            try
            {
                EnsureFolder(VfxModuleDefinitions.SceneFolder);
                EnsureFolder(MaterialFolder);
                Materials materials = CreateMaterials();
                foreach (VfxModuleDefinition definition in VfxModuleDefinitions.All)
                {
                    var asset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(VfxModuleDefinitions.FixturePath(definition));
                    if (asset == null)
                    {
                        skipped.Add(definition.Name);
                        continue;
                    }
                    BuildScene(definition, asset, materials);
                    built.Add(definition.Name);
                }
            }
            finally
            {
                if (restore) EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }
            return "Built VFX module verification: " + string.Join(", ", built) +
                (skipped.Count > 0 ? "; fixture が無いので作らなかった: " + string.Join(", ", skipped) : string.Empty);
        }

        private static void BuildScene(VfxModuleDefinition definition, VisualEffectAsset asset, Materials materials)
        {
            string path = VfxModuleDefinitions.ScenePath(definition);
            string previousGuid = AssetDatabase.AssetPathToGUID(path);
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.skybox = null;
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.12f, 0.12f, 0.14f, 1f);
            RenderSettings.reflectionIntensity = 0f;

            var root = new GameObject("VFX Module " + definition.Name);
            root.AddComponent<LogicalTransform>();
            LogicalTransform frame = CreateLogical(root.transform, "Frame", FrameOffset, Quaternion.identity, 1f);

            Camera camera = CreateCamera(frame.transform, definition);
            Material reference = definition.Kind == VfxModuleOutputKind.Unlit || definition.Kind == VfxModuleOutputKind.StaticMesh
                ? materials.ReferenceUnlit
                : materials.ReferenceLit;

            // 近い群: 左に VFX、右に参照メッシュ。
            var nearCenter = new Vector3(0f, NearHeight, NearDistance);
            VisualEffect nearEffect = CreateEffect(frame.transform, NearEffectName, asset, nearCenter + Vector3.left * NearHalfSeparation, 1f);
            Renderer[] nearReference = CreateReference(frame.transform, NearReferenceName, definition, reference,
                nearCenter + Vector3.right * NearHalfSeparation, 1f, camera.transform.rotation);

            // 遠い群: VFX と参照メッシュを同じ場所に重ねる。
            var farCenter = new Vector3(0f, FarHeight, FarDistance);
            VisualEffect farEffect = CreateEffect(frame.transform, FarEffectName, asset, farCenter, FarScale);
            Renderer[] farReference = CreateReference(frame.transform, FarReferenceName, definition, reference,
                farCenter, FarScale, camera.transform.rotation);
            foreach (Renderer renderer in farReference) renderer.enabled = false;

            var environment = new List<Renderer>();
            if (definition.Context == "VFXDecalURPOutput" || definition.Name == "10_SoftParticle")
            {
                // 受け面: 粒子の少し後ろ（Decal は投影先、soft particle は深度の比較の相手）。
                float behind = definition.Name == "10_SoftParticle" ? 0.3f : 0.25f;
                environment.Add(CreatePrimitive(frame.transform, PrimitiveType.Quad, "Near Receiver", materials.Receiver,
                    nearCenter + Vector3.left * NearHalfSeparation + new Vector3(0f, 0f, behind), Quaternion.identity, new Vector3(4.5f, 4.5f, 1f)));
                environment.Add(CreatePrimitive(frame.transform, PrimitiveType.Quad, "Far Receiver", materials.Receiver,
                    farCenter + new Vector3(0f, 0f, behind * FarScale), Quaternion.identity, new Vector3(4.5f, 4.5f, 1f) * FarScale));
            }
            // 影を落とす細い板（近い群の上の方に影の帯を作る）。カメラの視野の上の外に置きます。
            Renderer occluder = CreatePrimitive(frame.transform, PrimitiveType.Cube, "Shadow Occluder", materials.Occluder,
                nearCenter + new Vector3(-NearHalfSeparation, 5f, -3.2f), Quaternion.identity, new Vector3(6f, 0.1f, 0.35f));
            occluder.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            environment.Add(occluder);

            CreateLights(frame.transform, nearCenter, farCenter);

            var fixture = root.AddComponent<VfxModuleVerificationFixture>();
            fixture.Configure(definition.Name, camera, nearEffect, farEffect, nearReference, farReference, environment.ToArray());

            OmniVerificationSceneControls controls = OmniVerificationSceneControlsEditorUtility.Install(camera);
            controls.ConfigureLabels(Describe(definition), new[]
            {
                new OmniVerificationSceneControls.ColumnLabel("VFX（近い）", "VFX (near)", nearEffect.transform,
                    "参照メッシュと同じ位置・大きさか", "Same position and size as the reference mesh"),
                new OmniVerificationSceneControls.ColumnLabel("参照メッシュ（近い）", "Reference mesh (near)", nearReference.Length > 0 ? nearReference[0].transform.parent : nearEffect.transform,
                    "VFX と比べる正しい位置", "The correct position to compare with the VFX"),
                new OmniVerificationSceneControls.ColumnLabel("遠い群（VFX と参照を重ねる）", "Far group (VFX over reference)", farEffect.transform,
                    "遠くでも VFX と参照がずれないか", "VFX and reference stay aligned far away"),
            });

            if (!EditorSceneManager.SaveScene(scene, path))
            {
                throw new IOException("Scene を保存できませんでした: " + path);
            }
            if (!string.IsNullOrEmpty(previousGuid) && AssetDatabase.AssetPathToGUID(path) != previousGuid)
            {
                throw new IOException("作り直しで Scene の GUID が変わりました: " + path);
            }
        }

        internal static string Describe(VfxModuleDefinition definition)
        {
            string comparison = definition.HasReference
                ? "採点: 近い群は Radial と標準が一致すること、遠い群は VFX と参照メッシュの形（前景の一致率）と明るさが一致すること。"
                : "採点: 近い群は Radial と標準が一致すること（遠い群は描かれていることだけを確かめる）。";
            return definition.Name + "（" + definition.Context + "）: " + definition.Note + " " + comparison +
                " 操作:「VFX ／参照 切替」「霧 切替」「撮影して採点」。";
        }

        private static Camera CreateCamera(Transform frame, VfxModuleDefinition definition)
        {
            var owner = new GameObject(CameraName) { tag = "MainCamera" };
            owner.transform.SetParent(frame, false);
            LogicalTransform logical = owner.AddComponent<LogicalTransform>();
            logical.LocalPosition = FromFloat3(CameraPosition);
            logical.LocalRotation = FromRotation(Quaternion.identity);
            logical.SyncUnityTransform();

            Camera camera = owner.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Background.gamma;
            camera.fieldOfView = 60f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 2000f;
            camera.allowHDR = true;
            camera.allowMSAA = false;
            UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.renderShadows = true;
            data.antialiasing = AntialiasingMode.None;
            // Soft particle と Decal は深度テクスチャを読みます。
            data.requiresDepthOption = CameraOverrideOption.On;
            RadialCamera radial = owner.AddComponent<RadialCamera>();
            radial.SetIdentityViewScale();
            return camera;
        }

        private static VisualEffect CreateEffect(Transform frame, string name, VisualEffectAsset asset, Vector3 position, float scale)
        {
            LogicalTransform logical = CreateLogical(frame, name, position, Quaternion.identity, scale);
            var effect = logical.gameObject.AddComponent<VisualEffect>();
            effect.visualEffectAsset = asset;
            if (logical.TryGetComponent(out Renderer renderer))
            {
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = true;
            }
            return effect;
        }

        // 参照メッシュ: VFX の粒子の格子（3×3、Strip は横の列）と同じ場所・同じ姿勢・同じ大きさ。
        private static Renderer[] CreateReference(Transform frame, string name, VfxModuleDefinition definition, Material material,
            Vector3 position, float scale, Quaternion cameraRotation)
        {
            LogicalTransform group = CreateLogical(frame, name, position, Quaternion.identity, scale);
            if (!definition.HasReference) return Array.Empty<Renderer>();
            var renderers = new List<Renderer>();
            if (definition.Context == "VFXStaticMeshOutput")
            {
                renderers.Add(CreatePrimitive(group.transform, PrimitiveType.Sphere, "Sphere", material, Vector3.zero, Quaternion.identity, Vector3.one));
                return renderers.ToArray();
            }
            PrimitiveType type = definition.Reference switch
            {
                VfxModuleReferenceShape.Quad => PrimitiveType.Quad,
                VfxModuleReferenceShape.Cube => PrimitiveType.Cube,
                _ => PrimitiveType.Sphere,
            };
            // カメラ正対の板は、カメラの向きと同じ回転（Quad の表はカメラを向く）。
            Quaternion rotation = definition.Reference == VfxModuleReferenceShape.Quad ? cameraRotation : Quaternion.identity;
            for (int id = 0; id < VfxModuleDefinitions.ParticleCount; id++)
            {
                var local = new Vector3((id % 3 - 1) * VfxModuleDefinitions.Spacing, (id / 3 - 1) * VfxModuleDefinitions.Spacing, 0f);
                renderers.Add(CreatePrimitive(group.transform, type, "Element " + id, material, local, rotation,
                    Vector3.one * VfxModuleDefinitions.ParticleSize));
            }
            return renderers.ToArray();
        }

        private static Renderer CreatePrimitive(Transform parent, PrimitiveType type, string name, Material material,
            Vector3 position, Quaternion rotation, Vector3 scale)
        {
            GameObject owner = GameObject.CreatePrimitive(type);
            owner.name = name;
            Object.DestroyImmediate(owner.GetComponent<Collider>());
            owner.transform.SetParent(parent, false);
            LogicalTransform logical = owner.AddComponent<LogicalTransform>();
            logical.LocalPosition = FromFloat3(position);
            logical.LocalRotation = FromRotation(rotation);
            logical.LocalScale = FromFloat3(scale);
            logical.SyncUnityTransform();
            Renderer renderer = owner.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = true;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            // Scene BRG に引き継がせず、通常の Renderer のまま描きます（採点は VFX と同じく Renderer を直接描いて比べる）。
            owner.AddComponent<Omni.BatchRendering.RadialSceneBatchRendererExclusion>();
            return renderer;
        }

        private static void CreateLights(Transform frame, Vector3 nearCenter, Vector3 farCenter)
        {
            Light near = CreateLight(frame, "Near Point Light", LightType.Point, nearCenter + new Vector3(0f, 1.8f, -1.6f), Quaternion.identity);
            near.range = 12f;
            near.intensity = 6f;
            near.color = new Color(1f, 0.85f, 0.7f);
            Light far = CreateLight(frame, "Far Point Light", LightType.Point, farCenter + new Vector3(0f, 1.8f, -1.6f) * FarScale, Quaternion.identity);
            far.range = 12f * FarScale;
            far.intensity = 6f * FarScale * FarScale;
            far.color = new Color(1f, 0.85f, 0.7f);
            Light sun = CreateLight(frame, "Directional Light", LightType.Directional, Vector3.zero, Quaternion.Euler(50f, -20f, 0f));
            sun.intensity = 0.6f;
            sun.shadows = LightShadows.Hard;
            RenderSettings.sun = sun;
        }

        private static Light CreateLight(Transform frame, string name, LightType type, Vector3 position, Quaternion rotation)
        {
            LogicalTransform logical = CreateLogical(frame, name, position, rotation, 1f);
            Light light = logical.gameObject.AddComponent<Light>();
            light.type = type;
            light.shadows = LightShadows.None;
            return light;
        }

        private static LogicalTransform CreateLogical(Transform parent, string name, Vector3 position, Quaternion rotation, float scale)
        {
            var owner = new GameObject(name);
            owner.transform.SetParent(parent, false);
            LogicalTransform logical = owner.AddComponent<LogicalTransform>();
            logical.LocalPosition = FromFloat3(position);
            logical.LocalRotation = FromRotation(rotation);
            logical.LocalScale = FromFloat3(Vector3.one * scale);
            logical.SyncUnityTransform();
            return logical;
        }

        private static L.Vector3 FromFloat3(Vector3 value)
        {
            if (!L.Vector3.TryFromFloat3(value, out L.Vector3 result))
                throw new InvalidOperationException("Logical の値にできません: " + value);
            return result;
        }

        private static L.Quaternion FromRotation(Quaternion value)
        {
            if (!L.Quaternion.TryFromFloat4(value.x, value.y, value.z, value.w, out L.Quaternion result))
                throw new InvalidOperationException("Logical の回転にできません: " + value);
            return result;
        }

        private sealed class Materials
        {
            public Material ReferenceLit;
            public Material ReferenceUnlit;
            public Material Receiver;
            public Material Occluder;
        }

        private static Materials CreateMaterials()
        {
            return new Materials
            {
                ReferenceLit = CreateMaterial(ReferenceLitPath, "Universal Render Pipeline/Lit", VfxReferenceColor, LitSmoothness),
                ReferenceUnlit = CreateMaterial(ReferenceUnlitPath, "Universal Render Pipeline/Unlit", VfxReferenceColor, 0f),
                Receiver = CreateMaterial(ReceiverPath, "Universal Render Pipeline/Lit", new Color(0.25f, 0.35f, 0.6f, 1f), 0.2f),
                Occluder = CreateMaterial(OccluderPath, "Universal Render Pipeline/Lit", new Color(0.1f, 0.1f, 0.1f, 1f), 0f),
            };
        }

        /// <summary>参照メッシュの色（sRGB）。粒子の色はこの色の線形の値です（生成器と同じ値）。</summary>
        public static readonly Color VfxReferenceColor = new Color(0.8f, 0.8f, 0.8f, 1f);

        internal static Material CreateMaterial(string path, string shaderName, Color color, float smoothness)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null) throw new InvalidOperationException("シェーダーが見つかりません: " + shaderName);
            var generated = new Material(shader) { name = Path.GetFileNameWithoutExtension(path), enableInstancing = true };
            generated.SetColor("_BaseColor", color);
            if (generated.HasProperty("_Smoothness")) generated.SetFloat("_Smoothness", smoothness);
            if (generated.HasProperty("_Metallic")) generated.SetFloat("_Metallic", 0f);
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(generated, path);
                return generated;
            }
            EditorUtility.CopySerialized(generated, existing);
            Object.DestroyImmediate(generated);
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssetIfDirty(existing);
            return existing;
        }

        private static void EnsureFolder(string path)
        {
            if (string.IsNullOrEmpty(path) || AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
