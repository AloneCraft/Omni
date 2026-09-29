using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Omni.BatchRendering;
using Omni.Converter;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Build
{
    /// <summary>Player 用に残す Shader の集合を計算する入力です（<see cref="OmniBuildShaderClosure.Compute"/>）。</summary>
    public sealed class OmniBuildShaderRequest
    {
        /// <summary>ログに出す呼び出し元の名前。</summary>
        public string Label = "build";

        /// <summary>対象のビルド先。<see cref="BuildTarget.NoTarget"/> なら今の Editor の Active Build Target。</summary>
        public BuildTarget Target = BuildTarget.NoTarget;

        /// <summary>Player に入れる Scene（ステージした Scene を含む）。</summary>
        public readonly List<string> ScenePaths = new List<string>();

        /// <summary>Scene 以外で Player の依存になる資産（例: WebGPU 用に差し替える月の定義）。</summary>
        public readonly List<string> ExtraRootAssetPaths = new List<string>();

        /// <summary>
        /// true にすると、どの理由にも当たらない <c>Hidden/</c> の Shader も外す。false（既定）は外さずログに出す。
        /// 「パイプライン」の理由が実際にコンパイルされる URP の内部 Shader を覆うと実測で確かめてから true にする。
        /// </summary>
        public bool StripUnclassifiedHidden;

        /// <summary>
        /// true にすると、<paramref name="ScenePaths"/> の全 Terrain の TerrainLayer が4以下のとき、Terrain Shader の
        /// <c>AddPassShader</c>（層が5以上のときだけ使う追加の Pass 用 Shader）を残さない。Scene を開いて層の数を読む。
        /// 層を実行時に足す Scene では使わない（開発用ビルド限定）。
        /// </summary>
        public bool SkipTerrainAddPassWhenLayersUpToFour;

        /// <summary>
        /// true にすると、<paramref name="ScenePaths"/> のどの Terrain にも細部（detail prototype）が無いとき、グローバル設定の
        /// Terrain 細部・草の Shader（UniversalRenderPipelineRuntimeTerrainShaders）を残さない。Scene を開いて数える。
        /// Terrain や細部を実行時に足す Scene では使わない（開発用ビルド限定）。
        /// </summary>
        public bool SkipTerrainDetailShadersWhenNoDetails;

        internal readonly List<KeyValuePair<Shader, string>> ExtraKeep = new List<KeyValuePair<Shader, string>>();

        /// <summary>理由つきで残す Shader を足す。理由はログに出る。</summary>
        public void KeepShader(Shader shader, string reason)
        {
            if (shader != null)
            {
                this.ExtraKeep.Add(new KeyValuePair<Shader, string>(shader, reason));
            }
        }
    }

    /// <summary>
    /// Player に残す Shader を、資産（パス）と理由で求めた結果です。名前は表示にだけ使います。
    /// 理由: scene、pipeline（対象ビルドの URP 資産・Renderer と、グローバル設定のうち Player に入る設定が直接参照する Shader）、
    /// brg-sidecar、dependency / usepass / fallback（ShaderLab の宣言を辿ったもの）、runtime-lookup、extra。
    /// 目録（元 ↔ Radial の対応）は版の一致の確認にだけ使う。Player 側に元 ↔ Radial の切り替えは無いので、対応する Shader は残さない。
    /// </summary>
    public sealed class OmniBuildShaderClosure
    {
        // ShaderLab は大文字小文字を区別しない（RadialGlobalLit は "FallBack" と書く）。
        private static readonly Regex s_Dependency =
            new Regex("^\\s*Dependency\\s+\"([^\"]+)\"\\s*=", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex s_UsePass =
            new Regex("^\\s*UsePass\\s+\"([^\"]+)\"", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex s_Fallback =
            new Regex("^\\s*Fallback\\s+\"([^\"]+)\"", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Shader Graph が生成する全 Shader の Fallback（生成 Shader の本文は読めない）。</summary>
        private const string ShaderGraphFallbackShaderName = "Hidden/Shader Graph/FallbackError";

        private readonly Dictionary<string, string> m_Keep = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly HashSet<string> m_Skipped = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<string> m_Warnings = new List<string>();
        private readonly Queue<Shader> m_Pending = new Queue<Shader>();
        private bool m_HasRenderer2D = true;
        private bool m_TerrainDetailsUsed = true;

        private OmniBuildShaderClosure()
        {
        }

        /// <summary>残す Shader の資産パス → 最初に当たった理由。</summary>
        public IReadOnlyDictionary<string, string> KeepReasons => this.m_Keep;

        /// <summary>目録の版が合わない、宣言を解決できないなど、除外を弱めた理由。</summary>
        public IReadOnlyList<string> Warnings => this.m_Warnings;

        /// <summary>Terrain の層が少ないので残さなかった Shader（AddPassShader）の資産パス。</summary>
        public IReadOnlyCollection<string> SkippedAddPassShaders => this.m_Skipped;

        /// <summary>目録の Unity / URP の版が今の版と一致したか。目録が無いか、版が合わないと false で、そのときは何も外さない。</summary>
        public bool CatalogUsable { get; private set; }

        /// <summary>テストが目録を差し替える入口。null なら同梱の目録を使う。</summary>
        internal static Func<OmniShaderCatalog> CatalogOverrideForTests;

        /// <summary>どの理由にも当たらない <c>Hidden/</c> の Shader も外す設定か。</summary>
        public bool StripUnclassifiedHidden { get; private set; }

        /// <summary>Shader の扱い。</summary>
        public enum Decision
        {
            /// <summary>理由があって残す。</summary>
            Keep,
            /// <summary>エンジン内蔵（Assets / Packages の外）なので判定しない。</summary>
            Engine,
            /// <summary>どの理由にも当たらないが、Hidden/ なので外さない（StripUnclassifiedHidden が false のとき）。</summary>
            UnclassifiedHidden,
            /// <summary>外す。</summary>
            Strip,
        }

        /// <summary>この Shader をどう扱うか。</summary>
        public Decision Classify(Shader shader)
        {
            if (shader == null)
            {
                return Decision.Engine;
            }

            string path = AssetDatabase.GetAssetPath(shader);
            if (!IsProjectAsset(path))
            {
                return Decision.Engine;
            }

            // 目録が使えない（版が合わない）ときは、除外は最適化にすぎないので何も外さない（fail-closed）。
            if (this.m_Skipped.Contains(path))
            {
                return Decision.Strip;
            }

            if (!this.CatalogUsable || this.m_Keep.ContainsKey(path))
            {
                return Decision.Keep;
            }

            if (!this.StripUnclassifiedHidden && shader.name.StartsWith("Hidden/", StringComparison.Ordinal))
            {
                return Decision.UnclassifiedHidden;
            }

            return Decision.Strip;
        }

        /// <summary>Scene・パイプライン・宣言から、残す Shader を計算します。Editor で読み取るだけで、資産は変えません。</summary>
        public static OmniBuildShaderClosure Compute(OmniBuildShaderRequest request)
        {
            var closure = new OmniBuildShaderClosure { StripUnclassifiedHidden = request.StripUnclassifiedHidden };
            BuildTarget target = request.Target == BuildTarget.NoTarget
                ? EditorUserBuildSettings.activeBuildTarget
                : request.Target;

            // 1. Scene: Scene を開き、実際の部品が持つ参照（prefab の上書きを反映した値）から辿る
            var layerCounts = new List<int>();
            var detailCounts = new List<int>();
            string[] sceneDependencies = closure.CollectSceneDependencies(request, layerCounts, detailCounts);
            foreach (string path in sceneDependencies)
            {
                closure.AddShaderAt(path, "scene");
            }

            // 2. パイプライン: URP 資産と Renderer の直接の参照を読む。Material は辿らない（既定 Material 経由で Lit などが戻る）が、
            // Material 以外の資産（Renderer の PostProcessData など、Player でポストプロセスの Shader を渡す資源）は1段だけ辿る。
            List<UniversalRenderPipelineAsset> urpAssets = BuildTargetUrpAssets(target);
            foreach (string path in PipelineRootPaths(urpAssets))
            {
                string reason = "pipeline:" + Path.GetFileName(path);
                foreach (string dependency in AssetDatabase.GetDependencies(path, false))
                {
                    closure.AddShaderAt(dependency, reason);
                    if (dependency == path || !IsProjectAsset(dependency) ||
                        AssetDatabase.GetMainAssetTypeAtPath(dependency) == typeof(Material))
                    {
                        continue;
                    }

                    foreach (string resource in AssetDatabase.GetDependencies(dependency, false))
                    {
                        closure.AddShaderAt(resource, reason + " > " + Path.GetFileName(dependency));
                    }
                }
            }

            // グローバル設定は、Player に入る設定（IRenderPipelineGraphicsSettings.isAvailableInPlayerBuild）だけを読む。
            // Editor 専用の設定（UniversalRenderPipelineEditorShaders の SpeedTree など）は Runtime アセンブリの型でも Player に入らない。
            // Player に入っても使わない設定も読まない: 2D Renderer の資源（対象ビルドの URP 資産に 2D Renderer が無いとき）と、
            // Terrain 細部・草の Shader（SkipTerrainDetailShadersWhenNoDetails で、どの Terrain にも細部が無いとき）。
            closure.m_HasRenderer2D = HasRenderer2D(urpAssets);
            closure.m_TerrainDetailsUsed = !request.SkipTerrainDetailShadersWhenNoDetails || !CanSkipTerrainDetailShaders(detailCounts);
            if (!closure.m_HasRenderer2D)
            {
                closure.m_Warnings.Add("対象ビルドの URP 資産に 2D Renderer が無いので、2D Renderer の資源の Shader を残しません。");
            }

            if (!closure.m_TerrainDetailsUsed)
            {
                closure.m_Warnings.Add("どの Terrain にも細部が無い（Terrain " + detailCounts.Count + " 個）ので、Terrain 細部・草の Shader を残しません。");
            }

            RenderPipelineGlobalSettings global = GraphicsSettings.GetSettingsForRenderPipeline<UniversalRenderPipeline>();
            if (global != null)
            {
                closure.AddSerializedShaders(new[] { global }, "pipeline:" + global.name, true);
            }

            // プロジェクト設定（Always Included Shaders、VFX Graph の既定 Shader など）はアセットではなく、GetDependencies で読めない。
            foreach (string projectSettings in new[] { "ProjectSettings/GraphicsSettings.asset", "ProjectSettings/VFXManager.asset" })
            {
                closure.AddSerializedShaders(
                    AssetDatabase.LoadAllAssetsAtPath(projectSettings), "project-settings:" + Path.GetFileName(projectSettings), false);
            }

            // 3. BRG sidecar: Scene の元 Material に対応する sidecar Material の Shader。名前の連結ではなく Manifest の対応で読む。
            closure.AddBrgSidecarShaders(sceneDependencies);

            // 4. 実行時に名前で探す Shader と、呼び出し側が理由つきで足した Shader
            foreach (OmniRuntimeShaderLookups.Lookup lookup in OmniRuntimeShaderLookups.All)
            {
                Shader found = Shader.Find(lookup.ShaderName);
                if (found == null)
                {
                    closure.m_Warnings.Add("実行時に探す Shader が見つかりません: " + lookup.ShaderName + " (" + lookup.AssemblyName + ")");
                    continue;
                }

                closure.Add(found, "runtime-lookup:" + lookup.AssemblyName);
            }

            foreach (KeyValuePair<Shader, string> extra in request.ExtraKeep)
            {
                closure.Add(extra.Key, "extra:" + extra.Value);
            }

            // 5. 従属（Dependency / UsePass / Fallback）の Shader を、増えなくなるまで辿る
            closure.CatalogUsable = closure.ResolveUsableCatalog() != null;
            while (closure.m_Pending.Count > 0)
            {
                Shader shader = closure.m_Pending.Dequeue();
                closure.FollowShaderLabDeclarations(shader);
            }

            if (request.SkipTerrainAddPassWhenLayersUpToFour)
            {
                closure.SkipTerrainAddPass(layerCounts);
            }

            return closure;
        }

        /// <summary>Terrain の層の数から、AddPassShader を残さなくてよいかを返す。Terrain が無い、または層が5以上なら false。</summary>
        internal static bool CanSkipAddPass(IReadOnlyCollection<int> layerCounts)
        {
            return layerCounts.Count > 0 && layerCounts.All(count => count <= 4);
        }

        /// <summary>Terrain ごとの細部（detail prototype）の数から、Terrain 細部・草の Shader を残さなくてよいかを返す。Terrain が無いときも true。</summary>
        internal static bool CanSkipTerrainDetailShaders(IReadOnlyCollection<int> detailCounts)
        {
            return detailCounts.All(count => count == 0);
        }

        private const string AddPassDependencyName = "AddPassShader";

        /// <summary>
        /// Scene の依存を集める。<c>AssetDatabase.GetDependencies(scene, true)</c> は Scene に置いた prefab の資産まで辿り、
        /// Scene 側で上書きして使っていない元の値（例: Radial へ切り替えた Terrain の元の URP 材質）も数えてしまう。そこで Scene を
        /// プレビューで開き、部品が実際に持つ参照（上書きを反映した値）と、prefab の資産を除いた Scene の直接の依存（skybox、
        /// Lighting Data など Scene 自体の設定）を起点に辿る。Scene を開けないときは従来どおり Scene から全部辿る（fail-closed）。
        /// あわせて Terrain ごとの層と細部の数を数える。
        /// </summary>
        private string[] CollectSceneDependencies(OmniBuildShaderRequest request, List<int> layerCounts, List<int> detailCounts)
        {
            var roots = new HashSet<string>(request.ExtraRootAssetPaths, StringComparer.Ordinal);
            foreach (string scenePath in request.ScenePaths)
            {
                this.CollectSceneRoots(scenePath, roots, layerCounts, detailCounts);
            }

            if (roots.Count == 0)
            {
                return Array.Empty<string>();
            }

            return AssetDatabase.GetDependencies(roots.ToArray(), true);
        }

        private void CollectSceneRoots(string scenePath, HashSet<string> roots, List<int> layerCounts, List<int> detailCounts)
        {
            Scene preview;
            try
            {
                preview = EditorSceneManager.OpenPreviewScene(scenePath);
            }
            catch (Exception exception)
            {
                this.m_Warnings.Add("Scene を開けないので、Scene の依存を全部辿ります: " + scenePath + " (" + exception.Message + ")");
                roots.Add(scenePath);
                return;
            }

            try
            {
                var instanceSources = new HashSet<string>(StringComparer.Ordinal);
                foreach (GameObject root in preview.GetRootGameObjects())
                {
                    foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
                    {
                        AddPrefabSources(transform.gameObject, instanceSources);
                        foreach (Component component in transform.GetComponents<Component>())
                        {
                            if (component == null)
                            {
                                continue;
                            }

                            AddReferencedAssets(component, scenePath, roots);
                            if (component is Terrain terrain)
                            {
                                int layers = 0;
                                int details = 0;
                                if (terrain.terrainData != null)
                                {
                                    layers = terrain.terrainData.terrainLayers.Length;
                                    details = terrain.terrainData.detailPrototypes.Length;
                                }

                                layerCounts.Add(layers);
                                detailCounts.Add(details);
                            }
                        }
                    }
                }

                // Scene 自体の設定は Scene の直接の依存から読む。置いた prefab の資産は上書き前の値まで辿るので起点にしない
                // （部品が実際に持つ値は上で読んだ。部品が prefab を値として持つ場合は、そちらで起点になる）。
                foreach (string dependency in AssetDatabase.GetDependencies(scenePath, false))
                {
                    if (dependency != scenePath && !instanceSources.Contains(dependency))
                    {
                        roots.Add(dependency);
                    }
                }
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        /// <summary>GameObject が prefab のインスタンスなら、元の prefab の資産（入れ子を含む）のパスを足す。</summary>
        private static void AddPrefabSources(GameObject gameObject, HashSet<string> sources)
        {
            UnityEngine.Object source = PrefabUtility.GetCorrespondingObjectFromSource(gameObject);
            while (source != null)
            {
                string path = AssetDatabase.GetAssetPath(source);
                if (!string.IsNullOrEmpty(path))
                {
                    sources.Add(path);
                }

                source = PrefabUtility.GetCorrespondingObjectFromSource(source);
            }
        }

        private static readonly HashSet<string> s_PrefabConnectionProperties = new HashSet<string>(StringComparer.Ordinal)
        {
            "m_CorrespondingSourceObject",
            "m_PrefabInstance",
            "m_PrefabAsset",
        };

        /// <summary>部品が直接持つ資産への参照（Scene 内の物への参照は除く）を起点に足す。</summary>
        private static void AddReferencedAssets(Component component, string scenePath, HashSet<string> roots)
        {
            var serialized = new SerializedObject(component);
            SerializedProperty iterator = serialized.GetIterator();
            while (iterator.Next(true))
            {
                if (iterator.propertyType != SerializedPropertyType.ObjectReference || iterator.objectReferenceValue == null)
                {
                    continue;
                }

                // prefab との接続（元の prefab 側の部品など）は描画に使う参照ではなく、辿ると上書き前の値まで数えてしまう。
                if (s_PrefabConnectionProperties.Contains(iterator.name))
                {
                    continue;
                }

                string path = AssetDatabase.GetAssetPath(iterator.objectReferenceValue);
                if (!string.IsNullOrEmpty(path) && path != scenePath)
                {
                    roots.Add(path);
                }
            }
        }

        private void SkipTerrainAddPass(List<int> layerCounts)
        {
            if (!CanSkipAddPass(layerCounts))
            {
                return;
            }

            foreach (string path in this.m_Keep.Keys.ToArray())
            {
                Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
                Shader add = shader != null ? shader.GetDependency(AddPassDependencyName) : null;
                string addPath = add != null ? AssetDatabase.GetAssetPath(add) : null;
                if (!string.IsNullOrEmpty(addPath))
                {
                    this.m_Skipped.Add(addPath);
                }
            }

            if (this.m_Skipped.Count > 0)
            {
                this.m_Warnings.Add("Terrain の層が4以下（" + layerCounts.Count + " 個）なので、AddPassShader を残しません: " +
                    string.Join(", ", this.m_Skipped.Select(Path.GetFileNameWithoutExtension)));
            }
        }

        private static bool IsProjectAsset(string path)
        {
            return !string.IsNullOrEmpty(path) &&
                (path.StartsWith("Assets/", StringComparison.Ordinal) ||
                 path.StartsWith("Packages/", StringComparison.Ordinal));
        }

        private void AddShaderAt(string assetPath, string reason)
        {
            if (!IsProjectAsset(assetPath))
            {
                return;
            }

            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(assetPath);
            if (shader != null)
            {
                this.Add(shader, reason);
            }
        }

        private void Add(Shader shader, string reason)
        {
            string path = AssetDatabase.GetAssetPath(shader);
            if (IsProjectAsset(path) && this.m_Keep.TryAdd(path, reason))
            {
                this.m_Pending.Enqueue(shader);
            }
        }

        /// <summary>対象ビルドの品質レベルが使う URP 資産（上書きの無い品質レベルがあれば既定の資産も）。</summary>
        private static List<UniversalRenderPipelineAsset> BuildTargetUrpAssets(BuildTarget target)
        {
            NamedBuildTarget named =
                NamedBuildTarget.FromBuildTargetGroup(BuildPipeline.GetBuildTargetGroup(target));
            QualitySettings.GetRenderPipelineAssetsForPlatform(
                named.TargetName, out HashSet<UniversalRenderPipelineAsset> assets, out bool allOverridden);
            var urpAssets = new List<UniversalRenderPipelineAsset>(assets);
            if ((urpAssets.Count == 0 || !allOverridden) &&
                GraphicsSettings.defaultRenderPipeline is UniversalRenderPipelineAsset defaultAsset)
            {
                urpAssets.Add(defaultAsset);
            }

            urpAssets.RemoveAll(asset => asset == null);
            return urpAssets;
        }

        /// <summary>URP 資産のどれかが 2D Renderer を持つか。</summary>
        private static bool HasRenderer2D(List<UniversalRenderPipelineAsset> urpAssets)
        {
            foreach (UniversalRenderPipelineAsset asset in urpAssets)
            {
                foreach (ScriptableRendererData data in asset.rendererDataList)
                {
                    if (OmniRenderer2DResourceAdapter.IsRenderer2DData(data))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static IEnumerable<string> PipelineRootPaths(List<UniversalRenderPipelineAsset> urpAssets)
        {
            var paths = new List<string>();
            foreach (UniversalRenderPipelineAsset asset in urpAssets)
            {
                paths.Add(AssetDatabase.GetAssetPath(asset));
                foreach (ScriptableRendererData data in asset.rendererDataList)
                {
                    // 2D Renderer は製品では Fail Closed（Docs/OmniUniversalInvariants.md）。Scene が参照していれば Scene の理由で残る。
                    if (data != null && !OmniRenderer2DResourceAdapter.IsRenderer2DData(data))
                    {
                        paths.Add(AssetDatabase.GetAssetPath(data));
                    }
                }
            }

            paths.RemoveAll(string.IsNullOrEmpty);
            return paths;
        }

        /// <summary>
        /// オブジェクトが直接持つ Shader 参照を読む。<paramref name="playerSettingsOnly"/> が true なら、参照の持ち主の
        /// [SerializeReference] が Player に入らない設定（<see cref="IsSettingsInPlayer"/>）のものを除く。
        /// </summary>
        private void AddSerializedShaders(UnityEngine.Object[] objects, string reason, bool playerSettingsOnly)
        {
            foreach (UnityEngine.Object owner in objects)
            {
                if (owner == null)
                {
                    continue;
                }

                var serialized = new SerializedObject(owner);
                var referenceRoots = new List<KeyValuePair<string, bool>>();
                var references = new List<KeyValuePair<string, Shader>>();
                SerializedProperty iterator = serialized.GetIterator();
                while (iterator.Next(true))
                {
                    if (iterator.propertyType == SerializedPropertyType.ManagedReference)
                    {
                        if (playerSettingsOnly)
                        {
                            referenceRoots.Add(new KeyValuePair<string, bool>(
                                iterator.propertyPath,
                                IsSettingsInPlayer(
                                    iterator.managedReferenceFullTypename, iterator.managedReferenceValue,
                                    this.m_HasRenderer2D, this.m_TerrainDetailsUsed)));
                        }
                    }
                    else if (iterator.propertyType == SerializedPropertyType.ObjectReference &&
                             iterator.objectReferenceValue is Shader shader)
                    {
                        references.Add(new KeyValuePair<string, Shader>(iterator.propertyPath, shader));
                    }
                }

                foreach (KeyValuePair<string, Shader> reference in references)
                {
                    if (playerSettingsOnly && !IsUnderPlayerSettings(referenceRoots, reference.Key))
                    {
                        continue;
                    }

                    this.Add(reference.Value, reason);
                }
            }
        }

        /// <summary>プロパティが、Player に入る設定の [SerializeReference] の下にあるか。どの [SerializeReference] の下でもなければ true。</summary>
        private static bool IsUnderPlayerSettings(List<KeyValuePair<string, bool>> roots, string propertyPath)
        {
            bool inPlayer = true;
            int bestLength = -1;
            foreach (KeyValuePair<string, bool> root in roots)
            {
                if (root.Key.Length > bestLength && propertyPath.StartsWith(root.Key + ".", StringComparison.Ordinal))
                {
                    bestLength = root.Key.Length;
                    inPlayer = root.Value;
                }
            }

            return inPlayer;
        }

        /// <summary>
        /// グローバル設定の [SerializeReference] の設定が Player に入るか。Editor アセンブリの型は入らない。
        /// 設定 stripper（<see cref="IRenderPipelineGraphicsSettingsStripper{T}"/>）を持つ型は、Unity がビルド中のデータ
        /// （URP 資産と Renderer、開発ビルドか等）で決めるのでここでは再現できず、残す（fail-closed）。
        /// それ以外は <see cref="IRenderPipelineGraphicsSettings.isAvailableInPlayerBuild"/>（Unity が stripper の無い設定に使う判定）。
        /// Player に入っても使わない設定は、先に除く: 2D Renderer の資源（<paramref name="hasRenderer2D"/> が false）と、
        /// Terrain 細部・草の Shader（<paramref name="terrainDetailsUsed"/> が false）。
        /// </summary>
        internal static bool IsSettingsInPlayer(
            string managedReferenceFullTypename, object value, bool hasRenderer2D, bool terrainDetailsUsed)
        {
            // 形式: "<アセンブリ名> <名前空間.型名>"
            string typeName = managedReferenceFullTypename ?? string.Empty;
            int space = typeName.IndexOf(' ');
            string assembly = typeName;
            if (space > 0)
            {
                assembly = typeName.Substring(0, space);
            }

            if (assembly.EndsWith(".Editor", StringComparison.Ordinal))
            {
                return false;
            }

            if (!(value is IRenderPipelineGraphicsSettings settings))
            {
                return true;
            }

            // Renderer2DResources は URP の internal 型なので名前で比べる。
            if (!hasRenderer2D && settings.GetType().FullName == Renderer2DResourcesTypeName)
            {
                return false;
            }

            if (!terrainDetailsUsed && settings is UniversalRenderPipelineRuntimeTerrainShaders)
            {
                return false;
            }

            if (SettingsTypesWithStripper.Contains(settings.GetType()))
            {
                return true;
            }

            return settings.isAvailableInPlayerBuild;
        }

        private const string Renderer2DResourcesTypeName = "UnityEngine.Rendering.Universal.Renderer2DResources";

        private static HashSet<Type> s_SettingsTypesWithStripper;

        /// <summary>設定 stripper が対象にする設定の型（公開の TypeCache で集める。stripper は生成しない）。</summary>
        private static HashSet<Type> SettingsTypesWithStripper
        {
            get
            {
                if (s_SettingsTypesWithStripper != null)
                {
                    return s_SettingsTypesWithStripper;
                }

                var types = new HashSet<Type>();
                Type definition = typeof(IRenderPipelineGraphicsSettingsStripper<>);
                foreach (Type stripper in TypeCache.GetTypesDerivedFrom(definition))
                {
                    if (stripper.IsAbstract)
                    {
                        continue;
                    }

                    foreach (Type implemented in stripper.GetInterfaces())
                    {
                        if (implemented.IsGenericType && implemented.GetGenericTypeDefinition() == definition)
                        {
                            types.Add(implemented.GetGenericArguments()[0]);
                        }
                    }
                }

                s_SettingsTypesWithStripper = types;
                return types;
            }
        }

        private void AddBrgSidecarShaders(string[] sceneDependencies)
        {
            var manifest = AssetDatabase.LoadAssetAtPath<RadialBrgMaterialManifest>(
                "Assets/Radial/BRG/Editor/RadialBrgMaterialManifest.asset");
            if (manifest == null)
            {
                return;
            }

            var used = new HashSet<string>(sceneDependencies, StringComparer.Ordinal);
            foreach (RadialBrgMaterialManifestEntry entry in manifest.Entries)
            {
                if (entry?.SourceMaterial == null || entry.SidecarMaterial == null ||
                    !used.Contains(AssetDatabase.GetAssetPath(entry.SourceMaterial)))
                {
                    continue;
                }

                this.Add(entry.SidecarMaterial.shader, "brg-sidecar");
            }
        }

        /// <summary>目録の Unity / URP の版が今の版と一致するときだけ目録を返す。不一致は警告して null。</summary>
        private OmniShaderCatalog ResolveUsableCatalog()
        {
            OmniShaderCatalog catalog = CatalogOverrideForTests != null
                ? CatalogOverrideForTests()
                : OmniShaderCatalogResolver.Catalog;
            if (catalog == null)
            {
                this.m_Warnings.Add("Omni Shader 目録が見つかりません。Shader は外しません。");
                return null;
            }

            UnityEditor.PackageManager.PackageInfo urp =
                UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(UniversalRenderPipelineAsset).Assembly);
            string urpVersion = urp?.version ?? "(unknown)";
            if (catalog.UnityVersion != Application.unityVersion || catalog.UrpVersion != urpVersion)
            {
                this.m_Warnings.Add(
                    "Omni Shader 目録の版が今の版と一致しません。Shader は外しません（ビルドは続けます）。" +
                    " 目録=Unity " + catalog.UnityVersion + " / URP " + catalog.UrpVersion +
                    "、今=Unity " + Application.unityVersion + " / URP " + urpVersion + "。");
                return null;
            }

            return catalog;
        }

        private void FollowShaderLabDeclarations(Shader shader)
        {
            string path = AssetDatabase.GetAssetPath(shader);
            if (path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
            {
                Shader fallback = Shader.Find(ShaderGraphFallbackShaderName);
                if (fallback == null)
                {
                    this.m_Warnings.Add("Shader Graph の Fallback Shader が見つかりません: " + ShaderGraphFallbackShaderName);
                }
                else
                {
                    this.Add(fallback, "fallback <- Shader Graph");
                }

                return;
            }

            if (!path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            {
                return;
            }

            // Shader Graph の生成 Shader は本文を読めないが、Fallback は Shader Graph の固定の内部 Shader（版が変わって
            // 見つからなければ警告するだけで、Hidden/ は外さない設定のままなら影響しない）。
            string text = File.ReadAllText(path);
            foreach (Match match in s_Dependency.Matches(text))
            {
                string name = match.Groups[1].Value;
                Shader dependency = shader.GetDependency(name);
                if (dependency == null)
                {
                    this.m_Warnings.Add(path + " の Dependency \"" + name + "\" を解決できません。");
                    continue;
                }

                this.Add(dependency, "dependency:" + name + " <- " + shader.name);
            }

            foreach (Match match in s_UsePass.Matches(text))
            {
                string reference = match.Groups[1].Value;
                int slash = reference.LastIndexOf('/');
                this.AddByName(slash > 0 ? reference.Substring(0, slash) : reference, "usepass <- " + shader.name);
            }

            foreach (Match match in s_Fallback.Matches(text))
            {
                string reference = match.Groups[1].Value;
                if (!string.Equals(reference, "Off", StringComparison.OrdinalIgnoreCase))
                {
                    this.AddByName(reference, "fallback <- " + shader.name);
                }
            }
        }

        private void AddByName(string shaderName, string reason)
        {
            Shader found = Shader.Find(shaderName);
            if (found != null)
            {
                this.Add(found, reason);
            }
        }
    }
}
