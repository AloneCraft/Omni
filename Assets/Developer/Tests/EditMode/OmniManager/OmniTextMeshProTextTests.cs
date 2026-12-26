using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.Converter;
using Omni.Editor.BatchRendering;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// TextMesh Pro の既定の 3D の文字が、対数描画へ切り替わり、標準と同じ見た目になり、元へ戻ることを確かめます。
    /// 元の材質は画面の文字（UI）とも共有されるので、変わらないことも確かめます。
    /// </summary>
    [TestFixture]
    public sealed class OmniTextMeshProTextTests
    {
        // 生成物の置き場所（Assets/Radial）の中に作ると、Scene BRG が元の材質として扱いません。
        private const string TestRoot = "Assets/Developer/Tests/EditMode/OmniManager/TextMeshProText.Temp";
        private const string MobileGuid = "fe393ace9b354375a9cb14cdbbc28be4";
        private const string DesktopGuid = "68e6db2ebdc24f95958faec2be5558d6";
        // 中身が ugui 2.7 の TMP Essential Resources と同じ SSD です（この Project では別の番号で入っています）。
        private const string MobileSsdGuid = "7e6f9b14414240e4e8628776f2ee17fd";
        private const string DesktopSsdGuid = "0561cd24dea50f14bba1a465ecf161d7";
        // 色に [HDR] が付いた以前の版です。以前の版のデスクトップ用 SSD は今の文字の Mesh と合わないので、比べません。
        private const string OldMobileSsdGuid = "c8d12adcee749c344b8117cf7c7eb912";
        private const int Width = 480;
        private const int Height = 160;

        private readonly List<GameObject> m_Objects = new();
        private readonly List<Object> m_Assets = new();
        private OmniMaterialShaderMappingStore m_Store;
        private bool m_Saved, m_WarpEnabled, m_Async, m_Fog;

        [SetUp]
        public void SetUp()
        {
            m_WarpEnabled = RadialGlobalRenderSystem.WarpEnabled;
            m_Async = ShaderUtil.allowAsyncCompilation;
            m_Fog = RenderSettings.fog;
            m_Saved = true;
            RadialGlobalRenderSystem.WarpEnabled = true;
            ShaderUtil.allowAsyncCompilation = false;
            RenderSettings.fog = false;
            AssetDatabase.DeleteAsset(TestRoot);
            Directory.CreateDirectory(TestRoot);
            AssetDatabase.Refresh();
            m_Store = ScriptableObject.CreateInstance<OmniMaterialShaderMappingStore>();
            // Scene を開くと、どこからも参照されない物は消えます。消えると本物の記録へ書いてしまいます。
            m_Store.hideFlags = HideFlags.HideAndDontSave;
            OmniMaterialShaderSwitchService.SetStoreForTests(m_Store);
        }

        [TearDown]
        public void TearDown()
        {
            RadialGlobalRenderSystem.RestoreAllCameraOverrides();
            foreach (OmniMaterialShaderMappingStore.BuiltInReplacement entry in m_Store.BuiltInReplacements)
                AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(entry.ManagedMaterial));
            foreach (OmniMaterialShaderMappingStore.DiagnosticReplacement entry in m_Store.DiagnosticReplacements)
                AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(entry.ManagedMaterial));
            for (int i = m_Objects.Count - 1; i >= 0; i--) if (m_Objects[i] != null) Object.DestroyImmediate(m_Objects[i]);
            foreach (Object asset in m_Assets) if (asset != null) Object.DestroyImmediate(asset);
            m_Objects.Clear();
            m_Assets.Clear();
            OmniMaterialShaderSwitchService.SetStoreForTests(null);
            Object.DestroyImmediate(m_Store);
            AssetDatabase.DeleteAsset(TestRoot);
            if (!m_Saved) return;
            RadialGlobalRenderSystem.WarpEnabled = m_WarpEnabled;
            ShaderUtil.allowAsyncCompilation = m_Async;
            RenderSettings.fog = m_Fog;
        }

        /// <summary>対数用の文字の Shader の見た目が、元の Shader と同じになること（対数描画を使わない比較）。</summary>
        [Test]
        public void RadialShader_LooksLikeTheOriginal(
            [Values(MobileGuid, MobileSsdGuid, OldMobileSsdGuid, DesktopGuid, DesktopSsdGuid)] string shaderGuid,
            [Values("plain", "color", "outline", "soft", "underlay", "inner", "bold", "fade", "tilt", "effects")] string style)
        {
            RequireGraphicsDevice();
            Material original = CreateFontMaterial(shaderGuid, style);
            Assert.That(OmniTextMeshProText.TryGetRadialShader(out Shader radial, out string reason), Is.True, reason);
            var mapped = new Material(original);
            m_Assets.Add(mapped);
            mapped.shader = radial;
            OmniTextMeshProText.MarkSourceKind(mapped, original.shader);
            TextMeshPro text = CreateText(original);
            ApplyTextStyle(text, style);
            Camera camera = CreateCamera(radial: false);
            Color[] standard = Capture(camera, text, original, $"{Short(shaderGuid)}_{style}_standard");
            Color[] converted = Capture(camera, text, mapped, $"{Short(shaderGuid)}_{style}_mapped");
            AssertSameLook(standard, converted, $"{Short(shaderGuid)} {style}");
        }

        /// <summary>切り替えると、文字が写しの対数用の材質に替わり、同じ見た目で写り、戻すと元の材質へ戻ること。</summary>
        [Test]
        public void Switch_ReplacesOnlyWorldText_LooksTheSame_AndReverts(
            [Values(MobileGuid, DesktopGuid)] string shaderGuid,
            [Values("plain", "outline", "bold", "fade", "tilt")] string style)
        {
            RequireGraphicsDevice();
            Material original = CreateFontMaterial(shaderGuid, style);
            string originalText = File.ReadAllText(AssetDatabase.GetAssetPath(original));
            TextMeshPro text = CreateText(original);
            ApplyTextStyle(text, style);
            var canvas = new GameObject("TMP UI", typeof(Canvas));
            m_Objects.Add(canvas);
            var ui = new GameObject("Label").AddComponent<TextMeshProUGUI>();
            ui.transform.SetParent(canvas.transform, false);
            ui.font = text.font;
            ui.fontSharedMaterial = original;

            Camera standardCamera = CreateCamera(radial: false);
            Camera radialCamera = CreateCamera(radial: true);
            Color[] standard = Capture(standardCamera, text, original, $"{Short(shaderGuid)}_{style}_switch_standard");

            OmniMaterialShaderSwitchService.Plan plan = Prepare(original);
            Assert.That(plan.DiagnosticItems, Is.Empty, string.Join("\n", plan.Issues));
            Assert.That(plan.BuiltInItems, Has.Count.EqualTo(1), "写しを作る計画がありません。");
            OmniMaterialShaderSwitchService.Result applied = OmniMaterialShaderSwitchService.Apply(plan);
            Assert.That(applied.Succeeded, Is.True, applied.Reason);

            Material managed = text.fontSharedMaterial;
            Assert.That(managed, Is.Not.EqualTo(original), "文字の部品が元の材質のままです。");
            Assert.That(text.GetComponent<MeshRenderer>().sharedMaterial, Is.EqualTo(managed));
            Assert.That(RadialMaterialContract.DeclaresRadialTransform(managed), Is.True);
            Assert.That(managed.FindPass("ShadowCaster"), Is.EqualTo(-1), "元には無い影を落とします。");
            Assert.That(ui.fontSharedMaterial, Is.EqualTo(original), "画面の文字の材質まで替えています。");
            Assert.That(File.ReadAllText(AssetDatabase.GetAssetPath(original)), Is.EqualTo(originalText), "元の材質が変わっています。");
            text.enabled = false;
            text.enabled = true;
            text.ForceMeshUpdate(true, true);
            Assert.That(text.fontSharedMaterial, Is.EqualTo(managed), "作り直しで元の材質へ戻っています。");
            Color[] radial = Capture(radialCamera, text, managed, $"{Short(shaderGuid)}_{style}_switch_radial");

            OmniMaterialShaderSwitchService.Result restored = OmniMaterialShaderSwitchService.Revert(new[] { original }, false);
            Assert.That(restored.Succeeded, Is.True, restored.Reason);
            Assert.That(text.fontSharedMaterial, Is.EqualTo(original));
            Assert.That(text.GetComponent<MeshRenderer>().sharedMaterial, Is.EqualTo(original));
            AssertSameLook(standard, radial, $"{Short(shaderGuid)} {style} radial");

            // 標準へ戻している間の変更は、次に切り替えた時の写しにも入ること。
            original.SetColor("_FaceColor", Color.red);
            AssetDatabase.SaveAssets();
            plan = OmniMaterialShaderSwitchService.Analyze(new[] { original });
            Assert.That(OmniMaterialShaderSwitchService.Apply(plan).Succeeded, Is.True);
            Assert.That(text.fontSharedMaterial.GetColor("_FaceColor"), Is.EqualTo(Color.red), "古い写しを使っています。");
            Assert.That(OmniMaterialShaderSwitchService.Revert(new[] { original }, false).Succeeded, Is.True);
        }

        /// <summary>まとめて描く仕組み（Scene BRG）で描いても、Renderer で描いた時と同じ見た目になること。</summary>
        [Test]
        public void SceneBrg_DrawsTextLikeTheRenderer(
            [Values(MobileGuid, DesktopGuid, DesktopSsdGuid)] string shaderGuid,
            [Values("outline", "bold", "fade", "effects")] string style)
        {
            RequireGraphicsDevice();
            Material original = CreateFontMaterial(shaderGuid, style);
            Assert.That(OmniTextMeshProText.TryGetRadialShader(out Shader radialShader, out string reason), Is.True, reason);
            var material = new Material(original);
            m_Assets.Add(material);
            material.shader = radialShader;
            OmniTextMeshProText.MarkSourceKind(material, original.shader);
            TextMeshPro text = CreateText(material);
            ApplyTextStyle(text, style);
            Camera camera = CreateCamera(radial: true);
            Color[] renderer = Capture(camera, text, material, $"{Short(shaderGuid)}_{style}_renderer");
            using var probe = new H2BrgProbe(true);
            probe.PrepareMaterials(material);
            probe.RegisterScene(camera);
            probe.Rebuild();
            H2BrgProbe.Sample sample = default;
            Color[] brg = Capture(camera, text, material, $"{Short(shaderGuid)}_{style}_brg",
                () => sample = probe.Render(camera, text.GetComponent<MeshRenderer>()));
            Assert.That(sample.packet && sample.visible > 0 && sample.owned > 0, Is.True,
                $"文字がまとめて描く仕組みで描かれていません。packet={sample.packet} visible={sample.visible} owned={sample.owned}");
            AssertSameLook(renderer, brg, $"{Short(shaderGuid)} {style} brg");
        }

        /// <summary>切り替えた文字と標準のままの文字があっても、Scene BRG の自動の準備が止まらないこと。</summary>
        [Test]
        public void SceneBrgPreparation_AcceptsSwitchedAndStandardText([Values(true, false)] bool switched)
        {
            Material original = CreateFontMaterial(MobileGuid, "plain");
            TextMeshPro text = CreateText(original);
            if (switched)
                Assert.That(OmniMaterialShaderSwitchService.Apply(Prepare(original)).Succeeded, Is.True);
            Material current = text.fontSharedMaterial;
            Assert.That(current == original, Is.EqualTo(!switched));
            string sidecar = "Assets/Radial/BRG/Materials/" +
                AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(current)) + "_BRG.mat";
            try
            {
                Assert.That(RadialSceneBrgEditorIntegration.TryEnsureLoadedSceneSidecarsForTests(
                    false, out RadialSceneBrgPreparationFailure failure, requireRadial: switched), Is.True, failure?.ToString());
                Assert.That(AssetDatabase.LoadAssetAtPath<Material>(sidecar), Is.Not.Null, sidecar);
            }
            finally
            {
                AssetDatabase.DeleteAsset(sidecar);
            }
        }

        /// <summary>
        /// Project 全体の切り替えで、保存された Prefab の 3D の文字だけが写しに替わり、画面の文字とフォントの資産は変わらず、
        /// 標準へ戻すとファイルが元どおりになること。Prefab の上書き（Variant）も同じに扱うこと。
        /// </summary>
        [Test]
        public void ProjectSwitch_RewritesOnlyWorldTextInSavedAssets_AndRestoresFiles()
        {
            Material original = CreateFontMaterial(MobileGuid, "plain");
            var other = new Material(original) { name = "Other" };
            AssetDatabase.CreateAsset(other, TestRoot + "/Other.mat");
            var root = new GameObject("Root");
            m_Objects.Add(root);
            TextMeshPro world = CreateText(original);
            world.transform.SetParent(root.transform);
            TextMeshPro second = CreateText(other);
            second.name = "Second";
            second.transform.SetParent(root.transform);
            var canvas = new GameObject("Canvas", typeof(Canvas));
            canvas.transform.SetParent(root.transform);
            var ui = new GameObject("Label").AddComponent<TextMeshProUGUI>();
            ui.transform.SetParent(canvas.transform, false);
            ui.font = world.font;
            ui.fontSharedMaterial = original;
            string basePath = TestRoot + "/Base.prefab", variantPath = TestRoot + "/Variant.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, basePath);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(saved);
            m_Objects.Add(instance);
            TextMeshPro overridden = instance.transform.Find("Second").GetComponent<TextMeshPro>();
            var serialized = new SerializedObject(overridden);
            serialized.FindProperty("m_sharedMaterial").objectReferenceValue = original;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            overridden.GetComponent<MeshRenderer>().sharedMaterial = original;
            PrefabUtility.RecordPrefabInstancePropertyModifications(overridden.GetComponent<MeshRenderer>());
            PrefabUtility.SaveAsPrefabAsset(instance, variantPath);
            foreach (GameObject go in m_Objects) if (go != null) Object.DestroyImmediate(go);
            AssetDatabase.SaveAssets();
            string baseText = File.ReadAllText(basePath), variantText = File.ReadAllText(variantPath);
            string token = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(original));
            Assert.That(variantText, Does.Contain(token), "前提: Variant が元の材質を上書きで参照していません。");

            Prepare(original);
            OmniMaterialShaderSwitchService.SetProjectDirtySceneGuardOverrideForTests(true);
            try
            {
                OmniMaterialShaderSwitchService.Plan plan = OmniMaterialShaderSwitchService.PrepareProjectAssets(new[] { original });
                Assert.That(plan.BuiltInItems, Has.Count.EqualTo(1), string.Join("\n", plan.Issues));
                OmniMaterialShaderSwitchService.Result applied = OmniMaterialShaderSwitchService.Apply(plan);
                Assert.That(applied.Succeeded, Is.True, applied.Reason);
                Material managed = m_Store.BuiltInReplacements[0].ManagedMaterial;

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(basePath);
                TextMeshPro worldNow = prefab.transform.Find("TMP World Text").GetComponent<TextMeshPro>();
                Assert.That(worldNow.fontSharedMaterial, Is.EqualTo(managed));
                Assert.That(worldNow.GetComponent<MeshRenderer>().sharedMaterial, Is.EqualTo(managed));
                Assert.That(prefab.GetComponentInChildren<TextMeshProUGUI>(true).fontSharedMaterial, Is.EqualTo(original), "画面の文字まで替えています。");
                TextMeshPro variantNow = AssetDatabase.LoadAssetAtPath<GameObject>(variantPath).transform.Find("Second").GetComponent<TextMeshPro>();
                Assert.That(variantNow.fontSharedMaterial, Is.EqualTo(managed), "Prefab の上書きが元の材質のままです。");
                Assert.That(variantNow.GetComponent<MeshRenderer>().sharedMaterial, Is.EqualTo(managed));

                OmniMaterialShaderSwitchService.Result restored = OmniMaterialShaderSwitchService.RevertProjectAssets(new[] { original }, dryRun: false);
                Assert.That(restored.Succeeded, Is.True, restored.Reason);
                Assert.That(File.ReadAllText(basePath), Is.EqualTo(baseText));
                Assert.That(File.ReadAllText(variantPath), Is.EqualTo(variantText));
                Assert.That(m_Store.BuiltInReplacements, Is.Empty);
            }
            finally
            {
                OmniMaterialShaderSwitchService.SetProjectDirtySceneGuardOverrideForTests(false);
            }
        }

        /// <summary>切り替えた場面を保存して開き直しても、文字の部品が元の材質へ戻さないこと。</summary>
        [Test]
        public void SwitchedScene_KeepsTheManagedMaterialAfterReload()
        {
            Material original = CreateFontMaterial(MobileGuid, "plain");
            Prepare(original);
            // 保存していない無題の Scene があると、Scene を追加できません。
            EditorSceneManager.SaveScene(EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single), TestRoot + "/Base.unity");
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            string scenePath = TestRoot + "/Text.unity";
            try
            {
                SceneManager.MoveGameObjectToScene(CreateText(original).gameObject, scene);
                EditorSceneManager.SaveScene(scene, scenePath);
                Assert.That(OmniMaterialShaderSwitchService.Apply(OmniMaterialShaderSwitchService.Analyze(new[] { original })).Succeeded, Is.True);
                Material managed = m_Store.BuiltInReplacements[0].ManagedMaterial;
                EditorSceneManager.SaveScene(scene, scenePath);
                EditorSceneManager.CloseScene(scene, true);
                scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                TextMeshPro text = scene.GetRootGameObjects()[0].GetComponent<TextMeshPro>();
                text.ForceMeshUpdate(true, true);
                Assert.That(text.fontSharedMaterial, Is.EqualTo(managed));
                Assert.That(text.GetComponent<MeshRenderer>().sharedMaterial, Is.EqualTo(managed));
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        /// <summary>フォントの資産の中にある既定の材質も、Project 全体の切り替えの対象になり、変換できると分類されること。</summary>
        [Test]
        public void FontAssetMaterial_IsASwitchTarget()
        {
            string path = TestRoot + "/Font.asset";
            Assert.That(AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(LoadFont()), path), Is.True);
            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
            font.material.shader = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(MobileGuid));
            AssetDatabase.SaveAssets();
            Assert.That(OmniMaterialScanner.TryGetWritableProjectMaterial(font.material, path, out string reason), Is.True, reason);
            Assert.That(OmniMaterialScanner.CanConvert(font.material), Is.True);
            OmniMaterialShaderSwitchService.Plan plan = Prepare(font.material);
            Assert.That(plan.BuiltInItems, Has.Count.EqualTo(1), string.Join("\n", plan.Issues));
        }

        private static void ApplyTextStyle(TextMeshPro text, string style)
        {
            if (style == "bold") text.fontStyle = FontStyles.Bold;
            if (style == "fade") text.color = new Color(1f, 1f, 1f, 0.5f);
            if (style == "tilt") text.transform.rotation = Quaternion.Euler(0f, 50f, 0f);
        }

        private static OmniMaterialShaderSwitchService.Plan Prepare(Material material)
        {
            Assert.That(RadialMaterialPreparationService.TryResolveRadialShader(material.shader, true, out _, out _, out string reason), Is.True, reason);
            return OmniMaterialShaderSwitchService.Analyze(new[] { material });
        }

        private static string Short(string guid) => guid == MobileGuid ? "mobile" : guid == MobileSsdGuid ? "mobileSsd" : guid == OldMobileSsdGuid ? "mobileSsdOld" : guid == DesktopGuid ? "desktop" : "desktopSsd";

        private static void AssertSameLook(Color[] a, Color[] b, string label)
        {
            double sum = 0, coverA = 0, coverB = 0;
            int big = 0, drawn = 0;
            for (int i = 0; i < a.Length; i++)
            {
                float difference = Mathf.Max(Mathf.Abs(a[i].r - b[i].r), Mathf.Max(Mathf.Abs(a[i].g - b[i].g), Mathf.Abs(a[i].b - b[i].b)));
                float ca = Distance(a[i]), cb = Distance(b[i]);
                coverA += ca;
                coverB += cb;
                if (ca < 0.02f && cb < 0.02f) continue;
                drawn++;
                sum += difference;
                if (difference > 0.25f) big++;
            }

            string report = $"{label}: drawn={drawn} mean={sum / Mathf.Max(1, drawn):F4} big={(double)big / Mathf.Max(1, drawn):P2} cover={coverB / System.Math.Max(1e-6, coverA):F4}";
            TestContext.WriteLine(report);
            Assert.That(coverA, Is.GreaterThan(500), "標準の文字が写っていません。" + report);
            Assert.That(sum / Mathf.Max(1, drawn), Is.LessThan(0.02), "見た目が違います。" + report);
            Assert.That(coverB / coverA, Is.InRange(0.98, 1.02), "文字の太さが違います。" + report);
        }

        private static readonly Color s_Background = new Color(0.2f, 0.3f, 0.4f, 1f);

        private static float Distance(Color c) =>
            Mathf.Max(Mathf.Abs(c.r - s_Background.r), Mathf.Max(Mathf.Abs(c.g - s_Background.g), Mathf.Abs(c.b - s_Background.b)));

        private Material CreateFontMaterial(string shaderGuid, string style)
        {
            TMP_FontAsset font = LoadFont();
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(shaderGuid));
            Assert.That(shader, Is.Not.Null);
            var material = new Material(shader) { name = "TmpSource" };
            foreach (string name in new[] { "_TextureWidth", "_TextureHeight", "_GradientScale", "_WeightNormal", "_WeightBold" })
                material.SetFloat(name, font.material.GetFloat(name));
            material.SetTexture("_MainTex", font.atlasTexture);
            switch (style)
            {
                case "color": material.SetColor("_FaceColor", new Color(0.9f, 0.5f, 0.1f, 0.8f)); material.SetFloat("_FaceDilate", 0.2f); break;
                case "outline": material.SetFloat("_OutlineWidth", 0.3f); material.SetColor("_OutlineColor", new Color(0.8f, 0.1f, 0.1f, 1f)); material.EnableKeyword("OUTLINE_ON"); break;
                case "soft": material.SetFloat("_OutlineSoftness", 0.3f); break;
                case "effects":
                    material.EnableKeyword("BEVEL_ON");
                    material.EnableKeyword("GLOW_ON");
                    material.SetFloat("_OutlineWidth", 0.2f);
                    material.SetFloat("_GlowOuter", 0.5f);
                    material.SetFloat("_ShaderFlags", 1f);
                    break;
                case "inner":
                case "underlay":
                    material.EnableKeyword(style == "inner" ? "UNDERLAY_INNER" : "UNDERLAY_ON");
                    material.SetColor("_UnderlayColor", new Color(0f, 0f, 0f, 0.8f));
                    material.SetFloat("_UnderlayOffsetX", 0.5f);
                    material.SetFloat("_UnderlayOffsetY", -0.5f);
                    material.SetFloat("_UnderlaySoftness", 0.2f);
                    break;
            }

            ShaderUtilities.UpdateShaderRatios(material);
            AssetDatabase.CreateAsset(material, TestRoot + "/TmpSource.mat");
            AssetDatabase.SaveAssets();
            return material;
        }

        private static TMP_FontAsset LoadFont()
        {
            TMP_FontAsset font = TMP_Settings.defaultFontAsset;
            Assert.That(font, Is.Not.Null, "TextMesh Pro の既定のフォントがありません。");
            return font;
        }

        private TextMeshPro CreateText(Material material)
        {
            var go = new GameObject("TMP World Text");
            m_Objects.Add(go);
            go.transform.position = new Vector3(0f, 0f, 10f);
            TextMeshPro text = go.AddComponent<TextMeshPro>();
            text.font = LoadFont();
            text.fontSharedMaterial = material;
            text.rectTransform.sizeDelta = new Vector2(12f, 4f);
            text.fontSize = 26f;
            text.alignment = TextAlignmentOptions.Center;
            text.text = "Omni 6.7";
            text.ForceMeshUpdate(true, true);
            return text;
        }

        private Camera CreateCamera(bool radial)
        {
            var go = new GameObject(radial ? "TMP Radial Camera" : "TMP Standard Camera");
            m_Objects.Add(go);
            Camera camera = go.AddComponent<Camera>();
            camera.enabled = false;
            camera.fieldOfView = 24f;
            camera.aspect = (float)Width / Height;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 1000f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = s_Background.gamma;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            if (radial)
            {
                RadialCamera driver = go.AddComponent<RadialCamera>();
                driver.farClip = RadialCamera.DefaultFarClip;
                driver.SetIdentityViewScale();
            }

            return camera;
        }

        private static Color[] Capture(Camera camera, TextMeshPro text, Material material, string name, System.Action render = null)
        {
            text.fontSharedMaterial = material;
            text.ForceMeshUpdate(true, true);
            RenderTexture target = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var readback = new Texture2D(Width, Height, TextureFormat.RGBA32, false, true);
            RenderTexture previous = RenderTexture.active;
            try
            {
                camera.targetTexture = target;
                RadialGlobalRenderSystem.MarkDirty();
                render ??= camera.Render;
                render();
                render();
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0f, 0f, Width, Height), 0, 0);
                readback.Apply();
                string folder = Path.Combine("TestResults", "TmpUrpUpgrade");
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, name + ".png"), readback.EncodeToPNG());
                return readback.GetPixels();
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                Object.DestroyImmediate(readback);
                RenderTexture.ReleaseTemporary(target);
            }
        }

        private static void RequireGraphicsDevice()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Ignore("GPU が要ります。");
        }
    }
}
