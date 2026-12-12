using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Converter
{
    /// <summary>
    /// VFX Graph の資産（<c>.vfx</c>）を、コードから空の状態で組み立て直します（Editor 専用）。
    /// <para>
    /// 流れ: 空のグラフの YAML を書く → 取り込む → グラフを空にする → <see cref="VfxGraphBuilder"/> で組む → 書き出す → 取り込み直す。
    /// 既存の <c>.vfx</c> は <c>.meta</c>（GUID）を保ったまま上書きするので、Scene や Profile の参照は変わりません。
    /// 取り込みのたびに <see cref="RadialVfxImportHook"/> が表示用シェーダーへ Radial のパッチを当てます。
    /// </para>
    /// <para>
    /// VFX Graph の編集 API は internal なので反射で使います。型やメンバーが見つからない版では、組み立てを始める前に
    /// <see cref="CheckEnvironment"/> が理由を返し、<see cref="Author"/> は例外で止めます（途中まで作った資産を残しません）。
    /// 組み立ての途中で設定名や slot が見つからないときも、名前と候補を含む例外で止めます。
    /// </para>
    /// </summary>
    public static class VfxGraphAuthoring
    {
        /// <summary>インポート済み VFX の生成ソースを、グラフを書き換えずに読み出します。</summary>
        public static IReadOnlyList<(string Name, string Source)> ReadGeneratedSources(VisualEffectAsset asset)
        {
            if (asset == null) throw new ArgumentNullException(nameof(asset));
            string path = AssetDatabase.GetAssetPath(asset);
            object resource = VfxGraphReflection.GetResourceAtPath(path);
            int count = (int)VfxGraphReflection.Invoke(resource, "GetShaderSourceCount");
            var sources = new (string Name, string Source)[count];
            for (int i = 0; i < count; i++)
            {
                sources[i] = ((string)VfxGraphReflection.Invoke(resource, "GetShaderSourceName", i),
                    (string)VfxGraphReflection.Invoke(resource, "GetShaderSource", i));
            }
            return sources;
        }

        // VFX Graph が新規作成時に書く内容と同じ、空のグラフだけを持つ YAML です（m_Script は package の VFXGraph の GUID）。
        private const string EmptyGraphYaml =
            "%YAML 1.1\n" +
            "%TAG !u! tag:unity3d.com,2011:\n" +
            "--- !u!114 &114350483966674976\n" +
            "MonoBehaviour:\n" +
            "  m_Script: {fileID: 11500000, guid: 7d4c867f6b72b714dbb5fd1780afe208, type: 3}\n" +
            "--- !u!2058629511 &1\n" +
            "VisualEffectResource:\n" +
            "  m_Graph: {fileID: 114350483966674976}\n";

        // 組み立てに使う internal の型（どれか1つでも無ければ組み立てを始めません）。
        private static readonly string[] s_RequiredTypes =
        {
            "VisualEffectResource",
            "VisualEffectResourceExtensions",
            "VFXContext",
            "VFXParameter",
            "VFXBasicSpawner",
            "VFXBasicInitialize",
            "VFXBasicUpdate",
            "VFXPlanarPrimitiveOutput",
        };

        /// <summary>この Editor の VFX Graph で、組み立てに必要な internal の型とメソッドが揃っているか。</summary>
        public static bool CheckEnvironment(out string reason)
        {
            try
            {
                foreach (string name in s_RequiredTypes)
                {
                    VfxGraphReflection.FindType(name);
                }
                Type extensions = VfxGraphReflection.FindType("VisualEffectResourceExtensions");
                foreach (string method in new[] { "GetGraph", "CreateGraph", "WriteAssetWithSubAssets" })
                {
                    if (extensions.GetMethod(method, VfxGraphReflection.Static) == null)
                    {
                        reason = "VisualEffectResourceExtensions." + method + " が見つかりません。";
                        return false;
                    }
                }
                if (VfxGraphReflection.FindType("VisualEffectResource")
                        .GetMethod("GetResourceAtPath", VfxGraphReflection.Static, null, new[] { typeof(string) }, null) == null)
                {
                    reason = "VisualEffectResource.GetResourceAtPath が見つかりません。";
                    return false;
                }
                if (VfxGraphReflection.FindType("VFXContext").GetMethod("CanLink", VfxGraphReflection.Static) == null)
                {
                    reason = "VFXContext.CanLink が見つかりません。";
                    return false;
                }
            }
            catch (Exception exception)
            {
                reason = exception.Message;
                return false;
            }
            reason = null;
            return true;
        }

        /// <summary>
        /// <paramref name="path"/> の <c>.vfx</c> を空から組み立て直し、取り込んだ資産を返します。
        /// <paramref name="requireExistingGuid"/> が true なら、<c>.meta</c> が無いときは作らずに止めます
        /// （Scene や Profile が参照している資産の GUID を新しくしないため）。
        /// </summary>
        public static VisualEffectAsset Author(string path, Action<VfxGraphBuilder> build, bool requireExistingGuid = false)
        {
            if (build == null) throw new ArgumentNullException(nameof(build));
            if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal) ||
                !path.EndsWith(".vfx", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Assets/ の下の .vfx のパスを指定してください: " + path, nameof(path));
            }
            string metaPath = path + ".meta";
            if (requireExistingGuid && !File.Exists(metaPath))
            {
                throw new FileNotFoundException(
                    "Scene や Profile の参照を保つため、既存の GUID（.meta）が必要です。", metaPath);
            }
            if (!CheckEnvironment(out string reason))
            {
                throw new InvalidOperationException("この Editor の VFX Graph では組み立てられません: " + reason);
            }

            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(path, EmptyGraphYaml, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            object resource = VfxGraphReflection.GetResourceAtPath(path);
            object graph = VfxGraphReflection.GetOrCreateGraph(resource);
            // 途中で失敗した前回の作成物がメモリ上のグラフに残ることがあるため、必ず空から組みます。
            VfxGraphReflection.Invoke(graph, "RemoveAllChildren", true);
            if ((int)VfxGraphReflection.Invoke(graph, "GetNbChildren") != 0)
            {
                throw new InvalidOperationException("VFX のグラフを空にできませんでした: " + path);
            }
            build(new VfxGraphBuilder(graph));
            VfxGraphReflection.WriteAssetWithSubAssets(resource);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);

            var asset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(path);
            if (asset == null)
            {
                throw new InvalidOperationException("組み立てた VFX が取り込まれませんでした: " + path);
            }
            return asset;
        }

        /// <summary>元の Graph を保ち、指定のシステムの粒子範囲を自動計算する比較用の複製を保存します。</summary>
        public static VisualEffectAsset CopyWithAutomaticBounds(VisualEffectAsset source, string path, params string[] systems)
            => CopyWithAutomaticBounds(source, path, null, null, systems);

        /// <summary>比較向けの複製で、指定した出力 Shader Graph も差し替えます。</summary>
        public static VisualEffectAsset CopyWithAutomaticBounds(VisualEffectAsset source, string path,
            UnityEngine.Object sourceShaderGraph, UnityEngine.Object replacementShaderGraph, params string[] systems)
            => CopyWithAutomaticBounds(source, path, sourceShaderGraph, replacementShaderGraph, null, systems);

        /// <summary>VFX の比較用の複製に、追加の計測ブロックなどを設定します。</summary>
        public static VisualEffectAsset CopyWithAutomaticBounds(VisualEffectAsset source, string path,
            UnityEngine.Object sourceShaderGraph, UnityEngine.Object replacementShaderGraph,
            Action<VfxGraphBuilder> configure, params string[] systems)
        {
            string sourcePath = AssetDatabase.GetAssetPath(source);
            if (source == null || string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal) ||
                !path.EndsWith(".vfx", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(sourcePath, path, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("別の .vfx アセットのパスを指定してください。", nameof(path));
            if (systems == null || systems.Length == 0)
                throw new ArgumentException("自動で範囲を求めるシステムを指定してください。", nameof(systems));
            if ((sourceShaderGraph == null) != (replacementShaderGraph == null))
                throw new ArgumentException("差し替え元と差し替え先の Shader Graph を指定してください。");

            const ImportAssetOptions import = ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate;
            byte[] previous = File.Exists(path) ? File.ReadAllBytes(path) : null;
            try
            {
                if (previous == null)
                {
                    if (!AssetDatabase.CopyAsset(sourcePath, path))
                        throw new IOException("VFX Graph を複製できません。 " + sourcePath);
                }
                else
                {
                    File.Copy(sourcePath, path, overwrite: true);
                    AssetDatabase.ImportAsset(path, import);
                }

                object resource = VfxGraphReflection.GetResourceAtPath(path);
                object graph = VfxGraphReflection.GetOrCreateGraph(resource);
                Type initializeType = VfxGraphReflection.FindType("VFXBasicInitialize");
                var remaining = new HashSet<string>(systems, StringComparer.Ordinal);
                int replacedOutputs = 0;
                foreach (object context in (IEnumerable)VfxGraphReflection.ReadProperty(graph, "children"))
                {
                    if (initializeType.IsInstanceOfType(context))
                    {
                        object data = VfxGraphReflection.Invoke(context, "GetData");
                        string title = (string)VfxGraphReflection.GetField(data, "title");
                        if (remaining.Remove(title)) VfxGraphReflection.SetSetting(data, "boundsMode", "Automatic");
                    }
                    if (sourceShaderGraph == null) continue;
                    object setting = VfxGraphReflection.Invoke(context, "GetSetting", "shaderGraph");
                    if (!(bool)VfxGraphReflection.ReadProperty(setting, "valid")) continue;
                    if ((UnityEngine.Object)VfxGraphReflection.Invoke(context, "GetSettingValue", "shaderGraph") != sourceShaderGraph)
                        continue;
                    VfxGraphReflection.SetSetting(context, "shaderGraph", replacementShaderGraph);
                    replacedOutputs++;
                }
                if (remaining.Count != 0)
                    throw new InvalidOperationException("VFX の対象システムがありません。 " + string.Join(", ", remaining));
                if (sourceShaderGraph != null && replacedOutputs == 0)
                    throw new InvalidOperationException("指定された Shader Graph を使用する VFX 出力がありません。 " + sourcePath);
                configure?.Invoke(new VfxGraphBuilder(graph));

                VfxGraphReflection.WriteAssetWithSubAssets(resource);
                AssetDatabase.ImportAsset(path, import);
                return AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(path) ??
                    throw new InvalidOperationException("比較用 VFX を取り込めません。 " + path);
            }
            catch
            {
                if (previous == null) AssetDatabase.DeleteAsset(path);
                else
                {
                    File.WriteAllBytes(path, previous);
                    AssetDatabase.ImportAsset(path, import);
                }
                throw;
            }
        }

        /// <summary>
        /// 資産が公開プロパティを持つことを確かめます（無ければ例外）。型が null の項目は名前だけを確かめます。
        /// 型は互換なら一致とみなします（VFX Graph はテクスチャを基底の <see cref="Texture"/> で報告します）。
        /// </summary>
        public static void RequireExposedProperties(VisualEffectAsset asset, params (string Name, Type Type)[] properties)
        {
            if (asset == null) throw new ArgumentNullException(nameof(asset));
            var exposed = new List<VFXExposedProperty>();
            asset.GetExposedProperties(exposed);
            foreach ((string name, Type type) in properties)
            {
                VFXExposedProperty[] named = exposed.Where(property => property.name == name).ToArray();
                if (named.Any(property => type == null || property.type == type ||
                        (property.type != null && (type.IsAssignableFrom(property.type) || property.type.IsAssignableFrom(type)))))
                {
                    continue;
                }
                string actual = named.Length == 0
                    ? "名前が無い"
                    : "型が " + string.Join(", ", named.Select(property => property.type?.Name ?? "null"));
                throw new InvalidOperationException(
                    $"{AssetDatabase.GetAssetPath(asset)} に公開プロパティ {(type != null ? type.Name + " " : string.Empty)}{name} がありません（{actual}）。");
            }
        }
    }

    /// <summary>VFX Graph と URP の Editor assembly の internal API への反射呼び出しです。失敗は必ず例外にします。</summary>
    internal static class VfxGraphReflection
    {
        internal const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        internal const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly string[] s_Assemblies =
        {
            "Unity.VisualEffectGraph.Editor",
            "Unity.RenderPipelines.Universal.Editor",
            "UnityEditor.VFXModule",
        };

        /// <summary>名前に "." を含むときは完全名で、含まないときは単純名で、ちょうど1つの型を引きます。</summary>
        public static Type FindType(string name)
        {
            // ブロックと演算子に同名の型（CustomHLSL など）があるので、完全名でも引けるようにします。
            bool full = name.Contains('.');
            Type[] matches = UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies()
                .Where(assembly => s_Assemblies.Contains(assembly.GetName().Name))
                .SelectMany(SafeTypes)
                .Where(type => full ? type.FullName == name : type.Name == name)
                .ToArray();
            if (matches.Length != 1)
            {
                throw new InvalidOperationException(
                    $"VFX の型 {name} がちょうど1つではありません（{matches.Length} 個）。");
            }
            return matches[0];
        }

        private static IEnumerable<Type> SafeTypes(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException exception)
            {
                return exception.Types.Where(type => type != null);
            }
        }

        public static object Create(string typeName)
        {
            Type type = FindType(typeName);
            if (typeof(ScriptableObject).IsAssignableFrom(type))
            {
                return ScriptableObject.CreateInstance(type);
            }
            return Activator.CreateInstance(type, true);
        }

        public static object GetResourceAtPath(string path)
        {
            object resource = FindType("VisualEffectResource")
                .GetMethod("GetResourceAtPath", Static, null, new[] { typeof(string) }, null)
                ?.Invoke(null, new object[] { path });
            return resource ?? throw new InvalidOperationException("VisualEffectResource が見つかりません: " + path);
        }

        public static object GetOrCreateGraph(object resource)
        {
            object graph = ReadGraph(resource);
            if (graph == null)
            {
                graph = FindType("VisualEffectResourceExtensions").GetMethod("CreateGraph", Static)?.Invoke(null, new[] { resource });
            }
            return graph ?? throw new InvalidOperationException("VFX のグラフを作れませんでした。");
        }

        public static object ReadGraph(object resource)
        {
            MethodInfo method = FindType("VisualEffectResourceExtensions").GetMethod("GetGraph", Static)
                ?? throw new MissingMethodException("VisualEffectResourceExtensions.GetGraph");
            return method.Invoke(null, new[] { resource });
        }

        public static void WriteAssetWithSubAssets(object resource)
        {
            MethodInfo write = FindType("VisualEffectResourceExtensions").GetMethod("WriteAssetWithSubAssets", Static)
                ?? throw new MissingMethodException("VisualEffectResourceExtensions.WriteAssetWithSubAssets");
            write.Invoke(null, new[] { resource });
        }

        public static object DefaultShaderGraph()
        {
            Type defaults = FindType("VFXResources").GetNestedType("defaultResources", Static);
            object shaderGraph = defaults?.GetProperty("shaderGraphVfx", Static)?.GetValue(null);
            if (shaderGraph is not UnityEngine.Object asset || asset == null ||
                !AssetDatabase.GetAssetPath(asset).StartsWith("Packages/", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("VFX Graph package の既定の ShaderGraph が見つかりません。");
            }
            return shaderGraph;
        }

        public static void AddChild(object parent, object child)
        {
            FindMethod(parent.GetType(), "AddChild", 3).Invoke(parent, new[] { child, -1, (object)true });
        }

        public static void LinkContexts(object from, object to)
        {
            MethodInfo canLink = FindType("VFXContext").GetMethod("CanLink", Static)
                ?? throw new MissingMethodException("VFXContext.CanLink");
            if (!(bool)canLink.Invoke(null, new[] { from, to, 0, (object)0 }))
            {
                throw new InvalidOperationException($"{from.GetType().Name} から {to.GetType().Name} へ繋げません。");
            }
            FindMethod(from.GetType(), "LinkTo", 3).Invoke(from, new[] { to, 0, (object)0 });
        }

        public static void LinkSlots(object output, object input)
        {
            if (!(bool)FindMethod(output.GetType(), "Link", 2).Invoke(output, new[] { input, (object)true }))
            {
                throw new InvalidOperationException($"slot {Name(output)} を {Name(input)} へ繋げません。");
            }
        }

        public static void SetSetting(object model, string name, object value)
        {
            // Model に無い設定（Composed 出力の shaderGraph 等）は、Model 自身が内部の部品へ委譲します。
            FieldInfo field = FindField(model.GetType(), name);
            object converted = value;
            if (field != null && field.FieldType.IsEnum && value is string text)
            {
                converted = Enum.Parse(field.FieldType, text);
            }
            MethodInfo setSetting = model.GetType().GetMethod(
                "SetSettingValue", Instance, null, new[] { typeof(string), typeof(object) }, null)
                ?? throw new MissingMethodException(model.GetType().Name + ".SetSettingValue");
            setSetting.Invoke(model, new[] { name, converted });
        }

        public static void SetEnumProperty(object target, string name, string value)
        {
            PropertyInfo property = FindProperty(target.GetType(), name);
            if (property == null || !property.PropertyType.IsEnum)
            {
                throw new MissingMemberException(target.GetType().Name, name);
            }
            property.SetValue(target, Enum.Parse(property.PropertyType, value));
            object actual = property.GetValue(target);
            if (!string.Equals(actual.ToString(), value, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"{target.GetType().Name}.{name} が {value} ではなく {actual} のままです。");
            }
        }

        public static void SetProperty(object target, string name, object value)
        {
            PropertyInfo property = FindProperty(target.GetType(), name)
                ?? throw new MissingMemberException(target.GetType().Name, name);
            property.SetValue(target, value);
        }

        public static object ReadProperty(object target, string name)
        {
            PropertyInfo property = FindProperty(target.GetType(), name)
                ?? throw new MissingMemberException(target.GetType().Name, name);
            return property.GetValue(target);
        }

        public static void SetFieldValue(object target, string name, object value)
        {
            FieldInfo field = FindField(target.GetType(), name) ?? throw new MissingFieldException(target.GetType().Name, name);
            field.SetValue(target, value);
        }

        public static object GetField(object target, string name)
        {
            FieldInfo field = FindField(target.GetType(), name) ?? throw new MissingFieldException(target.GetType().Name, name);
            return field.GetValue(target);
        }

        public static void SetPosition(object model, Vector2 position)
        {
            FindProperty(model.GetType(), "position")?.SetValue(model, position);
        }

        public static object Invoke(object target, string name, params object[] arguments)
        {
            return FindMethod(target.GetType(), name, arguments.Length).Invoke(target, arguments);
        }

        public static IList Slots(object model, string property)
        {
            return (IList)FindProperty(model.GetType(), property)?.GetValue(model)
                ?? throw new MissingMemberException(model.GetType().Name, property);
        }

        public static object FindSlot(object model, string[] path)
        {
            IEnumerable current = Slots(model, "inputSlots");
            object slot = null;
            foreach (string segment in path)
            {
                slot = current.Cast<object>().FirstOrDefault(candidate => Name(candidate) == segment);
                if (slot == null)
                {
                    string available = string.Join(", ", current.Cast<object>().Select(Name));
                    throw new InvalidOperationException(
                        $"{model.GetType().Name} に slot {string.Join("/", path)} がありません（{segment} で停止。候補: {available}）。");
                }
                current = (IEnumerable)FindProperty(slot.GetType(), "children")?.GetValue(slot) ?? Array.Empty<object>();
            }
            return slot;
        }

        private static string Name(object slot)
        {
            return FindProperty(slot.GetType(), "name")?.GetValue(slot) as string ?? "<unnamed>";
        }

        private static MethodInfo FindMethod(Type type, string name, int parameterCount)
        {
            for (Type current = type; current != null; current = current.BaseType)
            {
                MethodInfo method = current.GetMethods(Instance | BindingFlags.DeclaredOnly)
                    .FirstOrDefault(candidate => candidate.Name == name && candidate.GetParameters().Length == parameterCount);
                if (method != null) return method;
            }
            throw new MissingMethodException(type.Name, name);
        }

        private static PropertyInfo FindProperty(Type type, string name)
        {
            for (Type current = type; current != null; current = current.BaseType)
            {
                PropertyInfo property = current.GetProperty(name, Instance | BindingFlags.DeclaredOnly);
                if (property != null) return property;
            }
            return null;
        }

        private static FieldInfo FindField(Type type, string name)
        {
            for (Type current = type; current != null; current = current.BaseType)
            {
                FieldInfo field = current.GetField(name, Instance | BindingFlags.DeclaredOnly);
                if (field != null) return field;
            }
            return null;
        }
    }
}
