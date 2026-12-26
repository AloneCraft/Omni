using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Omni.Localization;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.VFX;

namespace Omni.Converter
{
    /// <summary>
    /// Play の開始時と Player Build のときに、処理する Scene の VFX を対数用の写しへ替えます。替えるのは Unity が作った Scene の写しだけで、
    /// 元の Scene のファイルは変わりません。
    /// <para>
    /// <see cref="VisualEffect"/> だけでなく、部品の欄に置いた VFX（実行中に自分で VisualEffect を作る部品など）も替えます。
    /// Prefab・ScriptableObject・Resources から実行中に作られる VFX はここでは替えられないので、元と写しの対応表
    /// （<see cref="OmniVfxCopyTable"/>）を Scene に入れます。
    /// </para>
    /// <para>
    /// 使える写しが無い VFX があれば、対数の Player と、対数の Scene の AssetBundle のビルドは、名前と理由を出して止めます。Play は止めず、
    /// 警告を出します。対数を使わない Scene の AssetBundle は、写しのあるものだけを替え、止めません。
    /// </para>
    /// <para>Addressables と AssetBundle から読み込む VFX は分からないので、写しを自分で指定してもらいます。</para>
    /// </summary>
    [BuildCallbackVersion(3)]
    internal sealed class OmniVfxSceneProcessor : IProcessSceneWithReport
    {
        private static List<string> s_ResourceEffects;

        // 利用者の Scene の処理（普通は 0）が置いた VFX も替えるため、ほとんど最後に行います。
        public int callbackOrder => int.MaxValue - 1;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (!scene.IsValid() || !scene.isLoaded) return;
            if (report != null)
            {
                ProcessBuild(scene, OmniBuildRadialScope.IsPlayerContent(report), OmniBuildRadialScope.UsesRadial(report, scene));
                return;
            }

            // RadialCamera は、Play の途中で Prefab や別の Scene から作られることもあるので、今あるかどうかでは決めません。
            // 写しは標準カメラでも元と同じ絵です。
            bool logarithmic = UsesRadialCamera(scene);
            if (!logarithmic && !OmniVfxCopySwitch.HasCopies) return;
            Process(scene, false, out SortedDictionary<string, string> skipped);
            if (logarithmic && skipped.Count > 0)
                Debug.LogWarning("[Omni VFX] " + Describe(scene,
                    OmniL10n.Tr("These VFX have no usable logarithmic copy, so they are drawn at wrong positions and depths:"), skipped));
        }

        /// <summary>Player か AssetBundle に入る Scene を処理します。対数を使うのに使える写しが無ければ、例外でビルドを止めます。</summary>
        internal static void ProcessBuild(Scene scene, bool player, bool usesRadial)
        {
            // 対数を使わない Scene の AssetBundle も、対数の Scene に足して読み込めるので、写しがあれば替えます。
            if (!usesRadial && (player || !OmniVfxCopySwitch.HasCopies)) return;
            // Resources は Player に入り、AssetBundle には入りません。表に入れると、VFX が AssetBundle に余計に入ります。
            Process(scene, true, out SortedDictionary<string, string> unusable, player);
            if (usesRadial && unusable.Count > 0)
                throw new BuildFailedException(Describe(scene,
                    OmniL10n.Tr("Omni stopped the build, because these VFX have no usable logarithmic copy:"), unusable));
        }

        private static string Describe(Scene scene, string message, SortedDictionary<string, string> effects)
        {
            var text = new StringBuilder(message).Append('\n').Append(scene.path);
            foreach (KeyValuePair<string, string> effect in effects) text.Append('\n').Append(effect.Key).Append(": ").Append(effect.Value);
            return text.ToString();
        }

        /// <summary>Resources の VFX の一覧を、次に使うときに数え直します。</summary>
        internal static void InvalidateResources() => s_ResourceEffects = null;

        // 警告を出すかどうかに使います。無効な RadialCamera も数えます。
        private static bool UsesRadialCamera(Scene scene) =>
            scene.GetRootGameObjects().Any(root => root.GetComponentInChildren<RadialCamera>(true) != null) ||
            UnityEngine.Object.FindObjectsByType<RadialCamera>(FindObjectsInactive.Include).Length > 0;

        /// <summary>
        /// Player に入る Resources からたどれる、元の VFX のパスです。写し自身は入りません。
        /// </summary>
        internal static IReadOnlyCollection<string> CollectResourceEffects() =>
            s_ResourceEffects ??= CollectEffects(AssetDatabase.GetAllAssetPaths().Where(IsResource).ToArray());

        /// <summary>
        /// Scene の中の参照を写しへ替え、必要なら対応表を入れます。替えた参照の数を返します。<paramref name="unusable"/> は、使える写しが
        /// 無くて替えられなかった VFX と理由です。<paramref name="build"/> なら、まだ検査していない写しを検査します。
        /// <paramref name="resources"/> なら、Resources の VFX も対応表に入れます。
        /// </summary>
        internal static int Process(Scene scene, bool build, out SortedDictionary<string, string> unusable, bool resources = true)
        {
            int replaced = 0;
            var skipped = unusable = new SortedDictionary<string, string>(StringComparer.Ordinal);
            VisualEffectAsset Find(string path) => FindCopy(path, build, skipped);
            var referenced = new HashSet<string>(StringComparer.Ordinal);
            var components = new List<Component>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                root.GetComponentsInChildren(true, components);
                foreach (Component component in components)
                {
                    if (component is VisualEffect effect)
                    {
                        VisualEffectAsset copy = effect.visualEffectAsset == null
                            ? null
                            : Find(AssetDatabase.GetAssetPath(effect.visualEffectAsset));
                        if (copy == null) continue;
                        OmniVfxCopyTable.Assign(effect, copy);
                        replaced++;
                    }
                    else if (CanReferenceEffects(component))
                    {
                        replaced += ReplaceReferences(component, Find, referenced);
                    }
                }
            }

            AddTable(scene, referenced, Find, resources);
            return replaced;
        }

        /// <summary>元の VFX の、使える写しを返します。無ければ理由を <paramref name="unusable"/> に入れて null を返します。</summary>
        private static VisualEffectAsset FindCopy(string path, bool build, SortedDictionary<string, string> unusable)
        {
            // 写しを自分で指定したものは、そのまま使います。
            if (!RadialVfxUsage.IsVfxPath(path) || OmniVfxCopyLedger.IsCopyPath(path) || unusable.ContainsKey(path)) return null;
            if (OmniVfxCopySwitch.TryGetCurrentCopy(path, out VisualEffectAsset copy)) return copy;
            string reason;
            if (build)
            {
                if (RadialVfxBackend.ValidateForBuild(new[] { path }, out reason))
                {
                    copy = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(OmniVfxCopyLedger.GetCopyPath(path));
                    if (copy != null) return copy;
                }
            }
            else
            {
                RadialVfxBackend.IsCopyReady(path, out reason);
            }

            unusable.Add(path, reason);
            return null;
        }

        // VFX への参照を持てない組み込みの部品です。数が多いので、欄を調べません。
        internal static bool CanReferenceEffects(Component component) =>
            component != null && !(component is Transform) && !(component is Renderer) && !(component is MeshFilter) &&
            !(component is Collider) && !(component is Light) && !(component is Camera) && !(component is LODGroup);

        /// <summary>
        /// 部品の欄が指す VFX を、<paramref name="find"/> の返すものへ替えます（null なら替えません）。替えた数を返します。
        /// <paramref name="referenced"/> には、ほかに参照している資産のパスを足します。<paramref name="keepInherited"/> なら、Prefab から
        /// 受け継いだだけの欄は替えません（替えると、余計な上書きになります）。
        /// </summary>
        internal static int ReplaceReferences(
            UnityEngine.Object component, Func<string, VisualEffectAsset> find, HashSet<string> referenced, bool keepInherited = false)
        {
            int replaced = 0;
            keepInherited = keepInherited && PrefabUtility.GetCorrespondingObjectFromSource(component) != null;
            // [SerializeReference] の物は、互いを指して輪になることがあります。同じ物には 1 回だけ入ります。
            var visited = new HashSet<long>();
            using (var serialized = new SerializedObject(component))
            {
                SerializedProperty property = serialized.GetIterator();
                bool enterChildren = true;
                while (property.Next(enterChildren))
                {
                    enterChildren = HasReferenceChildren(property) &&
                        (property.propertyType != SerializedPropertyType.ManagedReference || visited.Add(property.managedReferenceId));
                    if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                    UnityEngine.Object value = property.objectReferenceValue;
                    if (value == null || value is MonoScript || !EditorUtility.IsPersistent(value)) continue;
                    string path = AssetDatabase.GetAssetPath(value);
                    VisualEffectAsset replacement = value is VisualEffectAsset ? find(path) : null;
                    if (replacement != null)
                    {
                        if (keepInherited && !property.prefabOverride) continue;
                        property.objectReferenceValue = replacement;
                        replaced++;
                    }
                    else if (!string.IsNullOrEmpty(path))
                    {
                        referenced?.Add(path);
                    }
                }

                if (replaced > 0) serialized.ApplyModifiedPropertiesWithoutUndo();
            }

            return replaced;
        }

        // 数値や文字の長い配列を 1 つずつたどると遅いので、参照の入らない配列には入りません。
        private static bool HasReferenceChildren(SerializedProperty property)
        {
            if (property.propertyType != SerializedPropertyType.Generic &&
                property.propertyType != SerializedPropertyType.ManagedReference) return false;
            if (!property.isArray) return true;
            if (property.arraySize == 0) return false;
            SerializedPropertyType element = property.GetArrayElementAtIndex(0).propertyType;
            return element == SerializedPropertyType.Generic || element == SerializedPropertyType.ManagedReference ||
                element == SerializedPropertyType.ObjectReference;
        }

        /// <summary>
        /// 部品が参照する資産（Prefab など）と Resources がたどり着く VFX の、元と写しの対応表を入れます。Scene が直接使うだけの VFX は
        /// 替え終わっているので入れません（元の VFX が Player に余計に入るのを防ぐため）。
        /// </summary>
        private static void AddTable(Scene scene, HashSet<string> referenced, Func<string, VisualEffectAsset> find, bool resources)
        {
            var effects = new SortedSet<string>(StringComparer.Ordinal);
            effects.UnionWith(CollectEffects(referenced.ToArray()));
            if (resources) effects.UnionWith(CollectResourceEffects());
            var sources = new List<VisualEffectAsset>();
            var copies = new List<VisualEffectAsset>();
            foreach (string path in effects)
            {
                VisualEffectAsset copy = find(path);
                if (copy == null) continue;
                VisualEffectAsset source = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(path);
                if (source == null) continue;
                sources.Add(source);
                copies.Add(copy);
            }

            if (sources.Count == 0) return;
            var holder = new GameObject("Omni VFX Copies");
            SceneManager.MoveGameObjectToScene(holder, scene);
            holder.AddComponent<OmniVfxCopyTable>().SetPairs(sources.ToArray(), copies.ToArray());
        }

        private static List<string> CollectEffects(string[] paths) => paths.Length == 0
            ? new List<string>()
            : AssetDatabase.GetDependencies(paths, true)
                .Where(path => RadialVfxUsage.IsVfxPath(path) && !OmniVfxCopyLedger.IsCopyPath(path)).ToList();

        // Player に入る Resources です。Editor フォルダーの下のものは入りません。
        /// <summary>Resources から Player に入る資産のパスかを返します。</summary>
        internal static bool IsResource(string path) =>
            path.IndexOf("/Resources/", StringComparison.OrdinalIgnoreCase) >= 0 &&
            path.IndexOf("/Editor/", StringComparison.OrdinalIgnoreCase) < 0 && !AssetDatabase.IsValidFolder(path);
    }
}
