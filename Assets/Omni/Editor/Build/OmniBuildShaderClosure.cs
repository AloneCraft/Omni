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
    /// 理由: scene、pipeline（対象ビルドの URP 資産・Renderer・グローバル設定が直接参照する Shader）、
    /// brg-sidecar、dependency / usepass / fallback（ShaderLab の宣言を辿ったもの）、runtime-lookup、catalog-pair、extra。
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

        private OmniBuildShaderClosure()
        {
        }

        /// <summary>残す Shader の資産パス → 最初に当たった理由。</summary>
        public IReadOnlyDictionary<string, string> KeepReasons => this.m_Keep;

        /// <summary>目録の版が合わない、宣言を解決できないなど、除外を弱めた理由。</summary>
        public IReadOnlyList<string> Warnings => this.m_Warnings;

        /// <summary>Terrain の層が少ないので残さなかった Shader（AddPassShader）の資産パス。</summary>
        public IReadOnlyCollection<string> SkippedAddPassShaders => this.m_Skipped;

        /// <summary>目録（元 ↔ Radial の対応）を使えたか。目録が無いか、版が合わないと false で、そのときは何も外さない。</summary>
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

            // 1. Scene
            var roots = new List<string>(request.ScenePaths);
            roots.AddRange(request.ExtraRootAssetPaths);
            string[] sceneDependencies = roots.Count == 0
                ? Array.Empty<string>()
                : AssetDatabase.GetDependencies(roots.ToArray(), true);
            foreach (string path in sceneDependencies)
            {
                closure.AddShaderAt(path, "scene");
            }

            // 2. パイプライン: 直接の参照だけを読む。Material を辿ると既定 Material 経由で Lit などが戻ってしまう。
            foreach (string path in PipelineRootPaths(target))
            {
                foreach (string dependency in AssetDatabase.GetDependencies(path, false))
                {
                    closure.AddShaderAt(dependency, "pipeline:" + Path.GetFileName(path));
                }
            }

            // グローバル設定は、Editor アセンブリの設定（Editor 専用の Shader 集合）を除いて読む。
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

            // 5. 従属（Dependency / UsePass / Fallback）と、目録の対応の Shader を、増えなくなるまで辿る
            OmniShaderCatalog catalog = closure.ResolveUsableCatalog();
            closure.CatalogUsable = catalog != null;
            while (closure.m_Pending.Count > 0)
            {
                Shader shader = closure.m_Pending.Dequeue();
                closure.FollowShaderLabDeclarations(shader);
                if (catalog != null)
                {
                    closure.FollowCatalogPair(catalog, shader);
                }
            }

            if (request.SkipTerrainAddPassWhenLayersUpToFour)
            {
                closure.SkipTerrainAddPass(request.ScenePaths);
            }

            return closure;
        }

        /// <summary>Terrain の層の数から、AddPassShader を残さなくてよいかを返す。Terrain が無い、または層が5以上なら false。</summary>
        internal static bool CanSkipAddPass(IReadOnlyCollection<int> layerCounts)
        {
            return layerCounts.Count > 0 && layerCounts.All(count => count <= 4);
        }

        private const string AddPassDependencyName = "AddPassShader";

        private void SkipTerrainAddPass(IEnumerable<string> scenePaths)
        {
            var layerCounts = new List<int>();
            foreach (string scenePath in scenePaths)
            {
                Scene preview = EditorSceneManager.OpenPreviewScene(scenePath);
                try
                {
                    foreach (GameObject root in preview.GetRootGameObjects())
                    {
                        foreach (Terrain terrain in root.GetComponentsInChildren<Terrain>(true))
                        {
                            layerCounts.Add(terrain.terrainData != null ? terrain.terrainData.terrainLayers.Length : 0);
                        }
                    }
                }
                finally
                {
                    EditorSceneManager.ClosePreviewScene(preview);
                }
            }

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

        private static IEnumerable<string> PipelineRootPaths(BuildTarget target)
        {
            var paths = new List<string>();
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

            foreach (UniversalRenderPipelineAsset asset in urpAssets)
            {
                if (asset == null)
                {
                    continue;
                }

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
        /// オブジェクトが直接持つ Shader 参照を読む。<paramref name="skipEditorTypes"/> が true なら、参照の持ち主が
        /// Editor アセンブリの型（[SerializeReference] の型名が <c>*.Editor</c> のアセンブリ）のものを除く。
        /// </summary>
        private void AddSerializedShaders(UnityEngine.Object[] objects, string reason, bool skipEditorTypes)
        {
            foreach (UnityEngine.Object owner in objects)
            {
                if (owner == null)
                {
                    continue;
                }

                var serialized = new SerializedObject(owner);
                var referenceRoots = new List<KeyValuePair<string, string>>();
                var references = new List<KeyValuePair<string, Shader>>();
                SerializedProperty iterator = serialized.GetIterator();
                while (iterator.Next(true))
                {
                    if (iterator.propertyType == SerializedPropertyType.ManagedReference)
                    {
                        referenceRoots.Add(new KeyValuePair<string, string>(
                            iterator.propertyPath, iterator.managedReferenceFullTypename ?? string.Empty));
                    }
                    else if (iterator.propertyType == SerializedPropertyType.ObjectReference &&
                             iterator.objectReferenceValue is Shader shader)
                    {
                        references.Add(new KeyValuePair<string, Shader>(iterator.propertyPath, shader));
                    }
                }

                foreach (KeyValuePair<string, Shader> reference in references)
                {
                    if (skipEditorTypes && IsEditorTypeReference(referenceRoots, reference.Key))
                    {
                        continue;
                    }

                    this.Add(reference.Value, reason);
                }
            }
        }

        /// <summary>プロパティが、Editor アセンブリの型の [SerializeReference] の下にあるか。</summary>
        private static bool IsEditorTypeReference(List<KeyValuePair<string, string>> roots, string propertyPath)
        {
            string typeName = string.Empty;
            int bestLength = -1;
            foreach (KeyValuePair<string, string> root in roots)
            {
                if (root.Key.Length > bestLength && propertyPath.StartsWith(root.Key + ".", StringComparison.Ordinal))
                {
                    bestLength = root.Key.Length;
                    typeName = root.Value;
                }
            }

            // 形式: "<アセンブリ名> <名前空間.型名>"
            int space = typeName.IndexOf(' ');
            string assembly = space > 0 ? typeName.Substring(0, space) : typeName;
            return assembly.EndsWith(".Editor", StringComparison.Ordinal);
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

        private void FollowCatalogPair(OmniShaderCatalog catalog, Shader shader)
        {
            if (catalog.TryResolve(shader, out OmniShaderCatalog.Entry toOmni))
            {
                this.Add(toOmni.OmniShader, "catalog-pair");
            }

            if (catalog.TryResolveOmni(shader, out OmniShaderCatalog.Entry toSource))
            {
                this.Add(toSource.SourceShader, "catalog-pair");
            }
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
