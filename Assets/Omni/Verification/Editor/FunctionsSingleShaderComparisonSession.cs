using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Omni.BatchRendering;
using Omni.Converter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Functionsの選択Shaderだけを、元Shaderを使う一時材質へ戻すEditor比較です。
    /// MeshRendererのOFFは既存除外markerによりLegacyへ移るため、BRG同経路比較ではありません。
    /// </summary>
    internal sealed class FunctionsSingleShaderComparisonSession : IDisposable
    {
        internal sealed class ShaderChoice
        {
            internal Shader Shader;
            internal string Label;
            internal bool Supported;
            internal string Reason;
            internal int MaterialSlotCount;
            internal int MeshRendererCount;
            internal int ProjectorCount;
        }

        private sealed class Slot
        {
            internal Renderer Renderer;
            internal DecalProjector Projector;
            internal int Index;
            internal Material Original;
            internal Shader SourceShader;
            internal Material Clone;

            internal Material Read()
            {
                if (Renderer != null)
                {
                    Material[] values = Renderer.sharedMaterials;
                    if (Index >= values.Length) throw new InvalidOperationException("材質slot数が外部で変更されました。");
                    return values[Index];
                }
                if (Projector != null) return Projector.material;
                throw new InvalidOperationException("対象の描画Componentが失われました。");
            }

            internal void Write(Material value)
            {
                if (Renderer != null)
                {
                    Material[] values = Renderer.sharedMaterials;
                    if (Index >= values.Length) throw new InvalidOperationException("材質slot数が外部で変更されました。");
                    values[Index] = value;
                    Renderer.sharedMaterials = values;
                    RadialGlobalRenderSystem.NotifyRendererCompatibilityChanged(Renderer);
                }
                else if (Projector != null) Projector.material = value;
                else throw new InvalidOperationException("対象の描画Componentが失われました。");
            }
        }

        private static FunctionsSingleShaderComparisonSession owner;
        private readonly Scene scene;
        private readonly List<Slot> slots;
        private readonly Dictionary<MeshRenderer, RadialSceneBatchRendererExclusion> existingMarkers = new();
        private readonly Dictionary<MeshRenderer, RadialSceneBatchRendererExclusion> ownedMarkers = new();
        private bool disposed;
        private bool restoring;
        private bool logarithmic = true;
        private string pendingSavePath;

        internal static bool HasActiveSession => owner != null && !owner.disposed;
        internal bool IsActive => !disposed && ReferenceEquals(owner, this);
        internal bool LogarithmicEnabled => logarithmic;
        internal Shader SelectedShader { get; }
        internal int MaterialSlotCount => slots.Count;
        internal int MeshRendererCount => slots.Where(item => item.Renderer != null).Select(item => item.Renderer).Distinct().Count();
        internal int ProjectorCount => slots.Count(item => item.Projector != null);
        internal string LastRestoreNote { get; private set; } = string.Empty;

        /// <summary>実Scene内のShaderだけを列挙し、不明な対応は理由付きで表示します。生成や資産書込みはしません。</summary>
        internal static IReadOnlyList<ShaderChoice> GetAvailableShaders()
        {
            Scene current = ValidateContext();
            var shaders = new HashSet<Shader>();
            foreach (GameObject root in current.GetRootGameObjects())
            {
                foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                    foreach (Material material in renderer.sharedMaterials)
                        if (material != null && material.shader != null) shaders.Add(material.shader);
                foreach (DecalProjector projector in root.GetComponentsInChildren<DecalProjector>(true))
                    if (projector.material != null && projector.material.shader != null) shaders.Add(projector.material.shader);
                foreach (Terrain terrain in root.GetComponentsInChildren<Terrain>(true))
                    if (terrain.materialTemplate != null && terrain.materialTemplate.shader != null) shaders.Add(terrain.materialTemplate.shader);
            }
            var choices = new List<ShaderChoice>();
            foreach (Shader shader in shaders.OrderBy(item => item.name, StringComparer.Ordinal))
            {
                var choice = new ShaderChoice { Shader = shader, Label = shader.name + " — " + AssetDatabase.GetAssetPath(shader) };
                try
                {
                    List<Slot> plan = BuildPlan(current, shader);
                    choice.MaterialSlotCount = plan.Count;
                    choice.MeshRendererCount = plan.Where(item => item.Renderer != null).Select(item => item.Renderer).Distinct().Count();
                    choice.ProjectorCount = plan.Count(item => item.Projector != null);
                    choice.Supported = true;
                    choice.Reason = choice.MeshRendererCount > 0 ? "OFF中は対象Renderer全体がLegacyになります。" : "Projectorの材質参照だけを一時切替します。";
                }
                catch (Exception exception) { choice.Reason = exception.Message; }
                choices.Add(choice);
            }
            return choices;
        }

        /// <summary>元状態を保持し、対象を事前検査します。開始時点では材質/markerを変更しません。</summary>
        internal FunctionsSingleShaderComparisonSession(Shader selectedShader)
        {
            if (HasActiveSession || FunctionsShaderComparisonSession.HasActiveSession)
                throw new InvalidOperationException("別のFunctions比較が実行中です。先に終了してください。");
            scene = ValidateContext();
            ValidateGlobals();
            if (selectedShader == null) throw new ArgumentNullException(nameof(selectedShader));
            slots = BuildPlan(scene, selectedShader);
            SelectedShader = selectedShader;
            foreach (MeshRenderer renderer in slots.Where(item => item.Renderer != null).Select(item => item.Renderer).Cast<MeshRenderer>().Distinct())
                existingMarkers.Add(renderer, renderer.GetComponent<RadialSceneBatchRendererExclusion>());
            owner = this;
            EditorSceneManager.sceneSaving += SceneSaving;
            EditorSceneManager.sceneClosing += SceneClosing;
            EditorSceneManager.activeSceneChangedInEditMode += SceneChanged;
            EditorApplication.playModeStateChanged += PlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload += RestoreForLifecycle;
            EditorApplication.quitting += RestoreForLifecycle;
        }

        /// <summary>選択Shaderを使用するslotだけを変更します。他Shaderのslotをcloneしません。</summary>
        internal void SetLogarithmic(bool enabled)
        {
            ValidateCurrentState();
            if (enabled == logarithmic) return;
            if (enabled)
            {
                RestoreOwnedState();
                logarithmic = true;
                NoteDirtyState();
                return;
            }
            try
            {
                // 全cloneを作ってから参照を変更し、途中失敗を同じ復元経路で扱います。
                foreach (Slot slot in slots)
                {
                    slot.Clone = new Material(slot.Original)
                    {
                        name = slot.Original.name + " (Omni single-shader OFF)",
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    int queue = slot.Original.renderQueue;
                    string[] keywords = slot.Original.shaderKeywords;
                    slot.Clone.shader = slot.SourceShader;
                    slot.Clone.shaderKeywords = keywords;
                    slot.Clone.renderQueue = queue;
                    for (int pass = 0; pass < slot.Original.passCount; pass++)
                    {
                        string name = slot.Original.GetPassName(pass);
                        if (slot.Clone.FindPass(name) >= 0)
                            slot.Clone.SetShaderPassEnabled(name, slot.Original.GetShaderPassEnabled(name));
                    }
                }
                foreach (var pair in existingMarkers)
                {
                    if (pair.Key == null) throw new InvalidOperationException("対象Rendererが失われました。");
                    if (pair.Value == null)
                    {
                        var marker = pair.Key.gameObject.AddComponent<RadialSceneBatchRendererExclusion>();
                        ownedMarkers.Add(pair.Key, marker);
                        marker.hideFlags = HideFlags.HideAndDontSave;
                    }
                }
                foreach (Slot slot in slots) slot.Write(slot.Clone);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                foreach (MeshRenderer renderer in existingMarkers.Keys)
                    if (renderer != null && renderer.forceRenderingOff)
                        throw new InvalidOperationException("BRG除外後もRendererが抑止されています。OFF成功にはしません: " + renderer.name);
                logarithmic = false;
                EditorSceneManager.MarkSceneDirty(scene);
                ValidateCurrentState();
            }
            catch
            {
                restoring = true;
                RestoreOwnedState();
                logarithmic = true;
                NoteDirtyState();
                restoring = false;
                throw;
            }
        }

        /// <summary>操作時だけ実状態を再検査します。毎frame監視はありません。</summary>
        internal void ValidateCurrentState()
        {
            if (!IsActive) throw new ObjectDisposedException(nameof(FunctionsSingleShaderComparisonSession));
            if (restoring) throw new InvalidOperationException("復元が未完了です。比較を終了してください。");
            Scene current = ValidateContext();
            if (current.handle != scene.handle || current.path != scene.path)
                throw new InvalidOperationException("開始時と異なるSceneです。");
            ValidateGlobals();
            foreach (Slot slot in slots)
            {
                if (slot.Original == null || slot.Original.shader != SelectedShader ||
                    slot.Read() != (logarithmic ? slot.Original : slot.Clone))
                    throw new InvalidOperationException("対象のShader/材質参照が外部で変更されました。");
            }
            foreach (var pair in existingMarkers)
            {
                if (pair.Key != null && IsExplicitlyRegistered(pair.Key))
                    throw new InvalidOperationException("対象Rendererは外部でBRG明示登録されました。");
                RadialSceneBatchRendererExclusion actual = pair.Key != null ? pair.Key.GetComponent<RadialSceneBatchRendererExclusion>() : null;
                RadialSceneBatchRendererExclusion expected = ownedMarkers.TryGetValue(pair.Key, out var owned) ? owned : pair.Value;
                if (actual != expected || (!logarithmic && (actual == null || !actual.enabled)))
                    throw new InvalidOperationException("対象のBRG除外markerが外部で変更されました。");
            }
        }

        /// <summary>保存・Play・Reloadより前に使う共通境界。例外を成功表示に変換しません。</summary>
        internal void RestoreForLifecycle() => Dispose();
        private void SceneSaving(Scene saving, string path)
        {
            if (saving.handle != scene.handle && !HasOwnedReferences(saving)) return;
            pendingSavePath = path;
            try { RestoreForLifecycle(); }
            catch (Exception exception)
            {
                // イベント例外だけでは保存を止められないため、下のsave processorが対象pathを除外します。
                Debug.LogWarning("[Functions Single Shader] 保存前復元に失敗: " + exception.Message);
            }
        }
        private void SceneClosing(Scene closing, bool removing) { if (closing.handle == scene.handle) RestoreForLifecycle(); }
        private void SceneChanged(Scene before, Scene after) => RestoreForLifecycle();
        private void PlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode || state == PlayModeStateChange.EnteredPlayMode)
                RestoreForLifecycle();
        }

        public void Dispose()
        {
            if (disposed) return;
            restoring = true;
            try
            {
                RestoreOwnedState();
                logarithmic = true;
                NoteDirtyState();
            }
            finally
            {
                // 復元できずcloneが参照中なら回復情報を保持します。native setter失敗を隠しません。
                bool pending = slots.Any(item => item.Clone != null) || ownedMarkers.Values.Any(item => item != null);
                if (!pending)
                {
                    disposed = true;
                    if (ReferenceEquals(owner, this)) owner = null;
                    EditorSceneManager.sceneSaving -= SceneSaving;
                    EditorSceneManager.sceneClosing -= SceneClosing;
                    EditorSceneManager.activeSceneChangedInEditMode -= SceneChanged;
                    EditorApplication.playModeStateChanged -= PlayModeChanged;
                    AssemblyReloadEvents.beforeAssemblyReload -= RestoreForLifecycle;
                    EditorApplication.quitting -= RestoreForLifecycle;
                }
            }
        }

        private void RestoreOwnedState()
        {
            var issues = new List<string>();
            foreach (Slot slot in slots)
            {
                try
                {
                    Material actual = slot.Read();
                    if (slot.Clone != null && actual == slot.Clone) slot.Write(slot.Original);
                    else if (actual != slot.Original) issues.Add("外部で変更された材質slotは上書きしませんでした。");
                }
                catch (Exception exception) { issues.Add(exception.Message); }
            }
            foreach (Slot slot in slots)
            {
                if (slot.Clone == null) continue;
                if (IsReferencedInLoadedScenes(slot.Clone))
                {
                    issues.Add("一時材質がまだSceneから参照されています。破棄しません。");
                    continue;
                }
                Object.DestroyImmediate(slot.Clone);
                slot.Clone = null;
            }
            // slotがcloneを参照中の間はBRG除外も維持し、部分復元で再登録しません。
            if (!slots.Any(item => item.Clone != null))
            {
                foreach (var pair in ownedMarkers.ToArray())
                {
                    try { if (pair.Value != null) Object.DestroyImmediate(pair.Value); ownedMarkers.Remove(pair.Key); }
                    catch (Exception exception) { issues.Add(exception.Message); }
                }
                RadialSceneBatchRendererService.ProcessPendingChanges();
            }
            LastRestoreNote = string.Join("\n", issues);
            if (issues.Count != 0) throw new InvalidOperationException(LastRestoreNote);
        }

        private void NoteDirtyState()
        {
            if (scene.IsValid() && scene.isLoaded && scene.isDirty)
                LastRestoreNote = "材質参照は復元しました。Sceneのdirtyは消しません。必要に応じて保存してください。";
        }

        /// <summary>保存直前の最終防壁です。無関係なasset pathは残し、未復元の対象Sceneだけを保存対象から外します。</summary>
        internal static string[] FilterSavePaths(string[] paths)
        {
            FunctionsSingleShaderComparisonSession active = owner;
            if (active == null || !active.IsActive) return paths;
            try { active.Dispose(); return paths; }
            catch (Exception exception)
            {
                Debug.LogWarning("[Functions Single Shader] 保存前復元に失敗: " + exception.Message);
                if (!active.IsActive) return paths;
                var blocked = new HashSet<string>(StringComparer.Ordinal) { active.scene.path, active.pendingSavePath };
                for (int index = 0; index < SceneManager.sceneCount; index++)
                {
                    Scene loaded = SceneManager.GetSceneAt(index);
                    if (active.HasOwnedReferences(loaded)) blocked.Add(loaded.path);
                }
                return paths.Where(path => !blocked.Contains(path)).ToArray();
            }
        }

        private bool HasOwnedReferences(Scene loaded)
        {
            if (!loaded.IsValid() || !loaded.isLoaded) return false;
            if (ownedMarkers.Values.Any(item => item != null && item.gameObject.scene.handle == loaded.handle)) return true;
            var clones = new HashSet<Material>(slots.Select(item => item.Clone).Where(item => item != null));
            if (clones.Count == 0) return false;
            foreach (GameObject root in loaded.GetRootGameObjects())
                if (root.GetComponentsInChildren<Renderer>(true).Any(item => item.sharedMaterials.Any(clones.Contains)) ||
                    root.GetComponentsInChildren<DecalProjector>(true).Any(item => clones.Contains(item.material)) ||
                    root.GetComponentsInChildren<Terrain>(true).Any(item => clones.Contains(item.materialTemplate))) return true;
            return false;
        }

        private static bool IsReferencedInLoadedScenes(Material material)
        {
            for (int index = 0; index < SceneManager.sceneCount; index++)
                foreach (GameObject root in SceneManager.GetSceneAt(index).GetRootGameObjects())
                {
                    if (root.GetComponentsInChildren<Renderer>(true).Any(item => item.sharedMaterials.Contains(material)) ||
                        root.GetComponentsInChildren<DecalProjector>(true).Any(item => item.material == material) ||
                        root.GetComponentsInChildren<Terrain>(true).Any(item => item.materialTemplate == material)) return true;
                }
            return false;
        }

        private static Scene ValidateContext()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isPlaying ||
                EditorApplication.isCompiling || EditorApplication.isUpdating || PrefabStageUtility.GetCurrentPrefabStage() != null ||
                StageUtility.GetCurrentStageHandle() != StageUtility.GetMainStageHandle())
                throw new InvalidOperationException("安定したMain StageのEdit Modeだけが対象です。");
            Scene current = SceneManager.GetActiveScene();
            if (SceneManager.sceneCount != 1 || !current.IsValid() || !current.isLoaded ||
                !FunctionsShaderComparisonSession.IsFunctionsScenePath(current.path) || !File.Exists(current.path))
                throw new InvalidOperationException("保存済みのFunctions Sceneを1つだけ開いてください。");
            return current;
        }

        private static void ValidateGlobals()
        {
            if (!RadialGlobalRenderSystem.WarpEnabled || Shader.GetGlobalInteger("_OmniRadialDiagnosticEnabled") != 0)
                throw new InvalidOperationException("単独Shader比較には全体対数ON・他のglobal診断OFFが必要です。");
            foreach (RenderingRegressionRuntimeController controller in Object.FindObjectsByType<RenderingRegressionRuntimeController>(FindObjectsInactive.Include))
                if (controller != null && controller.isActiveAndEnabled && controller.runInEditMode)
                    throw new InvalidOperationException("別のEdit Mode診断controllerが有効です。");
        }

        private static List<Slot> BuildPlan(Scene scene, Shader selected)
        {
            var slots = new List<Slot>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                {
                    Material[] materials = renderer.sharedMaterials;
                    for (int index = 0; index < materials.Length; index++)
                    {
                        Material material = materials[index];
                        if (material == null || material.shader != selected) continue;
                        if (!(renderer is MeshRenderer mesh) || !renderer.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null)
                            throw new InvalidOperationException("MeshRenderer+MeshFilter以外（VFX/Particle/Skinned/procedural等）は未対応: " + renderer.name);
                        if (IsExplicitlyRegistered(mesh))
                            throw new InvalidOperationException("明示登録済みBRG Rendererはmarkerで除外できないため未対応: " + renderer.name);
                        var marker = mesh.GetComponent<RadialSceneBatchRendererExclusion>();
                        if (marker != null && !marker.enabled)
                            throw new InvalidOperationException("既存の無効なBRG除外markerは変更できません: " + renderer.name);
                        slots.Add(NewSlot(material, renderer, null, index));
                    }
                }
                foreach (DecalProjector projector in root.GetComponentsInChildren<DecalProjector>(true))
                    if (projector.material != null && projector.material.shader == selected)
                        slots.Add(NewSlot(projector.material, null, projector, 0));
                if (root.GetComponentsInChildren<Terrain>(true).Any(item => item.materialTemplate != null && item.materialTemplate.shader == selected))
                    throw new InvalidOperationException("Terrain materialの単独切替は未対応です。");
            }
            if (slots.Count == 0) throw new InvalidOperationException("Scene内に対応する材質slotがありません。procedural参照は列挙できません。");
            return slots;
        }

        private static Slot NewSlot(Material material, Renderer renderer, DecalProjector projector, int index)
        {
            if (!TryResolveSourceShader(material, out Shader source, out string reason)) throw new InvalidOperationException(reason);
            return new Slot { Renderer = renderer, Projector = projector, Index = index, Original = material, SourceShader = source };
        }

        private static bool IsExplicitlyRegistered(MeshRenderer renderer)
        {
            // Runtimeへ新しい公開APIやfriendを加えず、既存の読取専用契約をEditor操作時だけ照会します。
            MethodInfo method = typeof(RadialBatchRendererRegistry).GetMethod("TryGetValues",
                BindingFlags.Static | BindingFlags.NonPublic, null,
                new[] { typeof(MeshRenderer), typeof(IReadOnlyDictionary<int, Vector4>).MakeByRefType() }, null);
            if (method == null || method.ReturnType != typeof(bool))
                throw new InvalidOperationException("BRG明示登録の検査APIが一致しません。安全に除外できないため中止します。");
            return (bool)method.Invoke(null, new object[] { renderer, null });
        }

        /// <summary>既存manifestのidentity・直接変換台帳・catalog実参照だけから元Shaderを一意解決します。</summary>
        internal static bool TryResolveSourceShader(Material material, out Shader source, out string reason)
        {
            source = null;
            reason = string.Empty;
            if (material == null || material.shader == null || !EditorUtility.IsPersistent(material))
            {
                reason = "永続MaterialとShaderの参照が必要です。既存の一時cloneは対象外です。";
                return false;
            }
            var candidates = new HashSet<Shader>();
            string materialPath = AssetDatabase.GetAssetPath(material);
            string shaderPath = AssetDatabase.GetAssetPath(material.shader);
            Object originalMaterial = ResolveExactManifestSource(materialPath);
            Object originalShader = ResolveExactManifestSource(shaderPath);
            if (originalMaterial is Material mapped && mapped.shader != material.shader) candidates.Add(mapped.shader);
            if (originalShader is Shader mappedShader && mappedShader != material.shader) candidates.Add(mappedShader);
            var store = AssetDatabase.LoadAssetAtPath<OmniMaterialShaderMappingStore>(OmniGeneratedAssetPaths.MaterialMappingPath);
            if (store != null)
                foreach (var entry in store.Entries)
                    if (entry.Material == material && entry.OmniShader == material.shader && entry.OriginalShader != null)
                        candidates.Add(entry.OriginalShader);
            if (OmniShaderCatalogResolver.TryResolveSource(material.shader, out Shader catalogSource, out _)) candidates.Add(catalogSource);
            // 旧 Functions fixture の既知 Lit だけを、台帳に対応がない場合に限り扱う。
            // 任意の Shader 名から URP Lit を推測すると誤った OFF 比較になる。
            string legacyReason = string.Empty;
            if (candidates.Count == 0 && TryResolveLegacyFixtureLit(material, out Shader legacySource, out legacyReason))
                candidates.Add(legacySource);
            else if (candidates.Count == 0 && !string.IsNullOrEmpty(legacyReason))
            {
                reason = legacyReason;
                return false;
            }
            if (candidates.Count != 1)
            {
                reason = candidates.Count == 0 ? "元Shaderを実参照から解決できません（通常元Shader/未登録/欠損を含む）: " + materialPath
                    : "元Shaderの対応が矛盾しています: " + materialPath;
                return false;
            }
            source = candidates.Single();
            if (source == null || source == material.shader || !source.isSupported || ShaderUtil.ShaderHasError(source))
            {
                source = null;
                reason = "元Shaderが欠損・非対応・同一・コンパイルエラーのため比較できません: " + materialPath;
                return false;
            }
            return true;
        }

        private static bool TryResolveLegacyFixtureLit(Material material, out Shader source, out string reason)
        {
            source = null;
            reason = string.Empty;
            const string legacyPath = "Assets/Omni/Runtime/Sharders/RadialGlobalLit.shader";
            const string legacyGuid = "d5c4fa78ec040a444ac2c57c39fa6854";
            if (AssetDatabase.GetAssetPath(material.shader) != legacyPath ||
                AssetDatabase.AssetPathToGUID(legacyPath) != legacyGuid ||
                material.shader.name != "Omni/RadialGlobalLit") return false;

            string[] keywords = material.shaderKeywords;
            if (keywords.Length != 0 || material.GetTexture("_PlanetAlbedoTiles") != null ||
                !LegacyLitFloatIs(material, "_Surface", 0f) ||
                !LegacyLitFloatIs(material, "_AlphaClip", 0f) ||
                !LegacyLitFloatIs(material, "_Blend", 0f) ||
                !LegacyLitFloatIs(material, "_SrcBlend", 1f) ||
                !LegacyLitFloatIs(material, "_DstBlend", 0f) ||
                !LegacyLitFloatIs(material, "_ZWrite", 1f) ||
                !LegacyLitFloatIs(material, "_AlphaToMask", 0f) ||
                !LegacyLitFloatIs(material, "_WorkflowMode", 1f) ||
                material.renderQueue > (int)UnityEngine.Rendering.RenderQueue.AlphaTest)
            {
                reason = "既知 RadialGlobalLit の通常 opaque Lit 材質だけが比較対象です。keyword、planet array、透明/alpha 設定、render queue を確認してください: " + AssetDatabase.GetAssetPath(material);
                return false;
            }
            source = AssetDatabase.LoadAssetAtPath<Shader>("Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader");
            if (source == null || source.name != "Universal Render Pipeline/Lit" ||
                !source.isSupported || ShaderUtil.ShaderHasError(source))
            {
                source = null;
                reason = "公式 URP Lit の実参照を解決できません: Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader";
                return false;
            }
            return true;
        }

        private static bool LegacyLitFloatIs(Material material, string property, float expected) =>
            material.HasProperty(property) && Mathf.Abs(material.GetFloat(property) - expected) <= 1e-5f;

        [Serializable] private sealed class ManifestEntry { public string path; public string sourceGuid; public long sourceLocalId; }
        [Serializable] private sealed class ManifestData { public ManifestEntry[] entries; }

        private static Object ResolveExactManifestSource(string path)
        {
            // 既存ResolveSourceのGUID+名前fallbackではなく、記録localID一致まで確認します。
            // manifest自体の生成/バックフィルやLoadOrCreateによる書込みは行いません。
            string manifestPath = OmniGeneratedAssetPaths.GuidManifestPath;
            if (string.IsNullOrEmpty(path) || !File.Exists(manifestPath)) return null;
            ManifestData manifest = JsonUtility.FromJson<ManifestData>(File.ReadAllText(manifestPath));
            ManifestEntry[] entries = manifest?.entries?.Where(item => item.path == path).ToArray();
            if (entries == null || entries.Length == 0) return null;
            if (entries.Length != 1) throw new InvalidOperationException("manifest対応が重複しています: " + path);
            ManifestEntry entry = entries[0];
            if (string.IsNullOrEmpty(entry.sourceGuid)) return null;
            string sourcePath = AssetDatabase.GUIDToAssetPath(entry.sourceGuid);
            if (string.IsNullOrEmpty(sourcePath)) return null;
            Object[] matches = AssetDatabase.LoadAllAssetsAtPath(sourcePath).Where(item => item != null &&
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(item, out string guid, out long localId) &&
                guid == entry.sourceGuid && localId == entry.sourceLocalId).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException("manifestのsource GUID/localIDが一意に解決できません: " + path);
            return matches[0];
        }
    }

    /// <summary>単独比較中のScene保存だけに復元フェンスを掛けます。毎frame処理はありません。</summary>
    internal sealed class FunctionsSingleShaderSaveGuard : AssetModificationProcessor
    {
        private static string[] OnWillSaveAssets(string[] paths) => FunctionsSingleShaderComparisonSession.FilterSavePaths(paths);
    }
}
