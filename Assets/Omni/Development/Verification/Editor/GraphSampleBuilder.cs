using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Shader Graph の資産（<c>.shadergraph</c>）を、Shader Graph 自身のデータ構造（GraphData・ノード・ターゲット）でコードから組み立て、
    /// Shader Graph 自身の書き出し（FileUtilities.WriteShaderGraphToDisk）で保存します（開発環境専用。見本の Graph の生成器が使います）。
    /// <para>
    /// 新規作成のメニュー（URP の Unlit Shader Graph）と同じ手順です: GraphData を作り、文脈を足し、ターゲットとブロックで出力を初期化し、
    /// 既定の分類を足して書き出します。Shader Graph の編集 API は internal なので反射で使い、型やメンバーが見つからない版では、
    /// 名前を含む例外で止めます（途中まで作った資産は書きません）。
    /// </para>
    /// </summary>
    internal sealed class GraphSampleBuilder
    {
        private static readonly string[] s_Assemblies =
        {
            "Unity.ShaderGraph.Editor",
            "Unity.RenderPipelines.Universal.Editor",
        };

        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private readonly object m_Graph;
        private readonly object m_Target;
        private readonly List<object> m_Properties = new List<object>();

        private GraphSampleBuilder(object graph, object target)
        {
            m_Graph = graph;
            m_Target = target;
        }

        /// <summary>Graph の設定（ターゲットの種類と、ターゲットの設定項目）。</summary>
        internal readonly struct TargetSettings
        {
            public TargetSettings(string subTarget, string[] blocks, params (string Name, object Value)[] properties)
                : this(subTarget, blocks, null, Array.Empty<(string, object)>(), properties)
            {
            }

            public TargetSettings(string subTarget, string[] blocks, string subTargetDataProperty,
                (string Name, object Value)[] subTargetData, params (string Name, object Value)[] properties)
            {
                SubTarget = subTarget;
                Blocks = blocks;
                SubTargetDataProperty = subTargetDataProperty;
                SubTargetData = subTargetData;
                Properties = properties;
            }

            /// <summary>SubTarget の設定のデータのプロパティ名（例: Fullscreen の fullscreenData）。無ければ null。</summary>
            public string SubTargetDataProperty { get; }
            /// <summary>SubTarget の設定のデータへ入れる値（例: depthWrite = true）。ブロックの有無が変わるので出力の初期化の前に入れます。</summary>
            public (string Name, object Value)[] SubTargetData { get; }

            /// <summary>URP の SubTarget の型名（例: UniversalUnlitSubTarget、UniversalFullscreenSubTarget）。</summary>
            public string SubTarget { get; }
            /// <summary>出力のブロック（例: VertexDescription.Position、SurfaceDescription.BaseColor）。</summary>
            public string[] Blocks { get; }
            /// <summary>UniversalTarget の設定（例: surfaceType = "Transparent"）。列挙型は名前の文字列で渡します。</summary>
            public (string Name, object Value)[] Properties { get; }
        }

        /// <summary>空の Graph を作ります（URP の Target と、指定の SubTarget・ブロック）。</summary>
        public static GraphSampleBuilder Create(TargetSettings settings)
        {
            Type graphType = FindType("UnityEditor.ShaderGraph.GraphData");
            object graph = Activator.CreateInstance(graphType, true);
            Invoke(graph, "AddContexts");

            Type targetType = FindType("UnityEditor.Rendering.Universal.ShaderGraph.UniversalTarget");
            object target = Activator.CreateInstance(targetType, true);
            Type subTargetType = FindType("UnityEditor.Rendering.Universal.ShaderGraph." + settings.SubTarget);
            if (!(bool)Invoke(target, "TrySetActiveSubTarget", subTargetType))
            {
                throw new InvalidOperationException("URP の Target に SubTarget を設定できません: " + settings.SubTarget);
            }
            foreach ((string name, object value) in settings.Properties)
            {
                SetProperty(target, name, value);
            }
            if (settings.SubTargetDataProperty != null)
            {
                object data = GetProperty(GetProperty(target, "activeSubTarget"), settings.SubTargetDataProperty);
                foreach ((string name, object value) in settings.SubTargetData)
                {
                    SetProperty(data, name, value);
                }
            }

            Type targetBase = FindType("UnityEditor.ShaderGraph.Target");
            Array targets = Array.CreateInstance(targetBase, 1);
            targets.SetValue(target, 0);
            Type descriptorType = FindType("UnityEditor.ShaderGraph.BlockFieldDescriptor");
            Array blocks = Array.CreateInstance(descriptorType, settings.Blocks.Length);
            for (int i = 0; i < settings.Blocks.Length; i++)
            {
                blocks.SetValue(BlockDescriptor(settings.Blocks[i]), i);
            }
            Invoke(graph, "InitializeOutputs", targets, blocks);
            SetProperty(graph, "path", "Omni Samples");
            // Custom Function の HLSL は float 版（_float）だけを持つので、Graph の精度を単精度にします。
            Invoke(graph, "SetGraphDefaultPrecision", Enum.Parse(FindType("UnityEditor.ShaderGraph.Internal.GraphPrecision"), "Single"));
            return new GraphSampleBuilder(graph, target);
        }

        /// <summary>UniversalTarget の設定項目の値を変えます（例: Fullscreen の SubTarget の設定は SubTarget 側を使う）。</summary>
        public void SetTargetProperty(string name, object value) => SetProperty(m_Target, name, value);

        /// <summary>Shader の名前の分類（Material の Shader 選択のメニューの階層。既定は見本用の "Omni Samples"）。</summary>
        public void SetShaderPath(string path) => SetProperty(m_Graph, "path", path);

        /// <summary>現在の SubTarget の設定（データ）を返します。</summary>
        public object ActiveSubTarget => GetProperty(m_Target, "activeSubTarget");

        /// <summary>Vector4 のプロパティを足します（Material の Inspector に出ます）。</summary>
        public object AddVector4Property(string displayName, string referenceName, Vector4 value)
            => AddProperty("UnityEditor.ShaderGraph.Internal.Vector4ShaderProperty", displayName, referenceName, value);

        /// <summary>Float のプロパティを足します。</summary>
        public object AddFloatProperty(string displayName, string referenceName, float value)
            => AddProperty("UnityEditor.ShaderGraph.Internal.Vector1ShaderProperty", displayName, referenceName, value);

        /// <summary>Texture2D のプロパティを足します（画像は Material で割り当てます）。</summary>
        public object AddTexture2DProperty(string displayName, string referenceName)
            => AddProperty("UnityEditor.ShaderGraph.Internal.Texture2DShaderProperty", displayName, referenceName, null);

        private object AddProperty(string typeName, string displayName, string referenceName, object value)
        {
            object property = Activator.CreateInstance(FindType(typeName), true);
            Invoke(property, "SetDisplayNameAndSanitizeForGraph", m_Graph, displayName);
            Invoke(property, "SetReferenceNameAndSanitizeForGraph", m_Graph, referenceName);
            if (value != null) SetProperty(property, "value", value);
            InvokeWithDefaults(m_Graph, "AddGraphInput", property);
            m_Properties.Add(property);
            return property;
        }

        /// <summary>
        /// 公開しない（Material の Inspector に出さない）プロパティにします。Shader.SetGlobal… で値を渡す global になります
        /// （Graph は CBUFFER の外へ宣言する）。既定の値はありません。
        /// </summary>
        public void SetGlobal(object property) => SetProperty(property, "generatePropertyBlock", false);

        /// <summary>
        /// 繋いでいない入力の slot の値（ノードの欄に直接入れる数値）を設定します。Float と Vector3 の slot、
        /// 多次元（Dynamic）の slot（Add・Multiply など。全成分に同じ値）を扱います。
        /// </summary>
        public void SetInputValue(object node, int slotId, float value)
        {
            MethodInfo find = FindType("UnityEditor.ShaderGraph.AbstractMaterialNode").GetMethods(Instance)
                .First(m => m.Name == "FindSlot" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1);
            object slot = find.MakeGenericMethod(FindType("UnityEditor.ShaderGraph.MaterialSlot")).Invoke(node, new object[] { slotId })
                ?? throw new InvalidOperationException("slot がありません: " + node.GetType().Name + "[" + slotId + "]");
            Type valueType = slot.GetType().GetProperty("value", Instance)?.PropertyType
                ?? throw new MissingMemberException(slot.GetType().Name, "value");
            object converted =
                valueType == typeof(float) ? value :
                valueType == typeof(Vector2) ? new Vector2(value, value) :
                valueType == typeof(Vector3) ? new Vector3(value, value, value) :
                valueType == typeof(Vector4) ? (object)new Vector4(value, value, value, value) :
                valueType == typeof(Matrix4x4) ? (object)new Matrix4x4(
                    new Vector4(value, value, value, value), new Vector4(value, value, value, value),
                    new Vector4(value, value, value, value), new Vector4(value, value, value, value)) :
                throw new ArgumentException("未対応の slot の値の型: " + valueType.Name);
            SetProperty(slot, "value", converted);
        }

        /// <summary>Vector3 の slot（Vector3 ノードの X・Y・Z など、1 成分ずつの Float の slot）へ、成分ごとの値を入れます。</summary>
        public void SetInputValues(object node, int firstSlotId, params float[] values)
        {
            for (int i = 0; i < values.Length; i++) SetInputValue(node, firstSlotId + i, values[i]);
        }

        /// <summary>プロパティを読むノード（出力の slot は 0）。</summary>
        public object AddPropertyNode(object property, Vector2 position)
        {
            object node = CreateNode("UnityEditor.ShaderGraph.PropertyNode", position);
            SetProperty(node, "property", property);
            return node;
        }

        /// <summary>ノードを作って足します。settings は設定項目（列挙型は名前の文字列）。</summary>
        public object AddNode(string typeName, Vector2 position, params (string Name, object Value)[] settings)
        {
            object node = Activator.CreateInstance(FindType(typeName), true);
            foreach ((string name, object value) in settings)
            {
                SetProperty(node, name, value);
            }
            SetPosition(node, position);
            InvokeWithDefaults(m_Graph, "AddNode", node);
            return node;
        }

        private object CreateNode(string typeName, Vector2 position) => AddNode(typeName, position);

        /// <summary>
        /// HLSL ファイルの関数を呼ぶ Custom Function ノードを足します。slot は入力が 0 から、出力はその後の番号です。
        /// 型は "Float"・"Vector2"・"Vector3"・"Vector4"。
        /// </summary>
        public object AddCustomFunction(string functionName, string hlslPath, Vector2 position,
            (string Name, string Type)[] inputs, (string Name, string Type)[] outputs)
        {
            string guid = AssetDatabase.AssetPathToGUID(hlslPath);
            if (string.IsNullOrEmpty(guid))
            {
                throw new FileNotFoundException("Custom Function の HLSL が取り込まれていません。", hlslPath);
            }
            object node = Activator.CreateInstance(FindType("UnityEditor.ShaderGraph.CustomFunctionNode"), true);
            SetProperty(node, "sourceType", "File");
            SetProperty(node, "functionName", functionName);
            SetProperty(node, "functionSource", guid);
            int slot = 0;
            foreach ((string name, string type) in inputs) AddSlot(node, slot++, name, type, input: true);
            foreach ((string name, string type) in outputs) AddSlot(node, slot++, name, type, input: false);
            SetPosition(node, position);
            InvokeWithDefaults(m_Graph, "AddNode", node);
            return node;
        }

        private static void AddSlot(object node, int id, string name, string type, bool input)
        {
            Type slotType = FindType("UnityEditor.ShaderGraph." + (type == "Float" ? "Vector1" : type) + "MaterialSlot");
            Type slotKind = FindType("UnityEditor.Graphing.SlotType");
            object kind = Enum.Parse(slotKind, input ? "Input" : "Output");
            object value = type switch
            {
                "Float" => 0f,
                "Vector2" => (object)Vector2.zero,
                "Vector3" => Vector3.zero,
                "Vector4" => Vector4.zero,
                _ => throw new ArgumentException("未対応の slot の型: " + type),
            };
            ConstructorInfo constructor = slotType.GetConstructors(Instance)
                .Where(c => c.GetParameters().Length >= 5 && c.GetParameters()[0].ParameterType == typeof(int))
                .OrderBy(c => c.GetParameters().Length).FirstOrDefault()
                ?? throw new MissingMethodException(slotType.Name, ".ctor");
            ParameterInfo[] parameters = constructor.GetParameters();
            var arguments = new object[parameters.Length];
            arguments[0] = id;
            arguments[1] = name;
            arguments[2] = name;
            arguments[3] = kind;
            arguments[4] = value;
            for (int i = 5; i < parameters.Length; i++)
            {
                arguments[i] = parameters[i].HasDefaultValue ? parameters[i].DefaultValue : null;
            }
            object slot = constructor.Invoke(arguments);
            InvokeWithDefaults(node, "AddSlot", slot);
        }

        /// <summary>出力のブロックのノード（例: "SurfaceDescription.BaseColor"）。入力の slot は 0。</summary>
        public object Block(string descriptor)
        {
            Type blockType = FindType("UnityEditor.ShaderGraph.BlockNode");
            foreach (object node in Nodes())
            {
                if (!blockType.IsInstanceOfType(node)) continue;
                object field = GetProperty(node, "descriptor");
                string tag = GetProperty(field, "tag") as string;
                string name = GetProperty(field, "name") as string;
                if (descriptor == tag + "." + name) return node;
            }
            throw new InvalidOperationException("出力のブロックがありません: " + descriptor);
        }

        private IEnumerable<object> Nodes()
        {
            MethodInfo method = m_Graph.GetType().GetMethod("GetNodes", Instance)
                ?? throw new MissingMethodException("GraphData.GetNodes");
            Type nodeBase = FindType("UnityEditor.ShaderGraph.AbstractMaterialNode");
            return ((IEnumerable)method.MakeGenericMethod(nodeBase).Invoke(m_Graph, null)).Cast<object>().ToList();
        }

        /// <summary>from の出力の slot を、to の入力の slot へ繋ぎます。</summary>
        public void Connect(object from, int fromSlot, object to, int toSlot)
        {
            object fromReference = Invoke(from, "GetSlotReference", fromSlot);
            object toReference = Invoke(to, "GetSlotReference", toSlot);
            if (Invoke(m_Graph, "Connect", fromReference, toReference) == null)
            {
                throw new InvalidOperationException(
                    $"slot を繋げません: {from.GetType().Name}[{fromSlot}] → {to.GetType().Name}[{toSlot}]");
            }
        }

        /// <summary>Shader Graph 自身の書き出しで保存し、取り込みます。</summary>
        public void Write(string path)
        {
            if (!path.StartsWith("Assets/", StringComparison.Ordinal) || !path.EndsWith(".shadergraph", StringComparison.Ordinal))
            {
                throw new ArgumentException("Assets/ の下の .shadergraph を指定してください: " + path);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            // 既定の分類（Blackboard）に、足したプロパティを並べます（分類に入らないプロパティは Blackboard に出ない）。
            Type inputType = FindType("UnityEditor.ShaderGraph.Internal.ShaderInput");
            var children = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(inputType));
            foreach (object property in m_Properties) children.Add(property);
            object category = FindType("UnityEditor.ShaderGraph.CategoryData").GetMethod("DefaultCategory", Static)
                ?.Invoke(null, new object[] { children }) ?? throw new MissingMethodException("CategoryData.DefaultCategory");
            Invoke(m_Graph, "AddCategory", category);
            MethodInfo write = FindType("UnityEditor.ShaderGraph.FileUtilities").GetMethod("WriteShaderGraphToDisk", Static)
                ?? throw new MissingMethodException("FileUtilities.WriteShaderGraphToDisk");
            if (write.Invoke(null, new[] { path, m_Graph }) == null)
            {
                throw new IOException("Shader Graph を書き出せませんでした: " + path);
            }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            if (shader == null)
            {
                throw new InvalidOperationException("Shader Graph が取り込まれませんでした: " + path);
            }
            if (ShaderUtil.ShaderHasError(shader))
            {
                throw new InvalidOperationException("Shader Graph のシェーダーにエラーがあります: " + path + " / " +
                    string.Join(" | ", ShaderUtil.GetShaderMessages(shader).Select(m => m.message)));
            }
        }

        /// <summary>Transform ノードの座標系の変換（例: "World" → "Object"）。</summary>
        public static object Conversion(string from, string to)
        {
            Type space = FindType("UnityEditor.ShaderGraph.Internal.CoordinateSpace");
            Type conversion = FindType("UnityEditor.ShaderGraph.CoordinateSpaceConversion");
            return Activator.CreateInstance(conversion, Enum.Parse(space, from), Enum.Parse(space, to));
        }

        // ── 反射 ──

        private static void SetPosition(object node, Vector2 position)
        {
            object drawState = GetProperty(node, "drawState");
            SetProperty(drawState, "expanded", true);
            SetProperty(drawState, "position", new Rect(position, new Vector2(240f, 200f)));
            SetProperty(node, "drawState", drawState);
        }

        private static object BlockDescriptor(string name)
        {
            // 完全名の型とフィールド（例: "UnityEditor.Rendering.Fullscreen.ShaderGraph.FullscreenBlocks/eyeDepth"）。
            int slash = name.IndexOf('/');
            if (slash > 0)
            {
                Type type = FindType(name.Substring(0, slash));
                FieldInfo custom = type.GetField(name.Substring(slash + 1), Static)
                    ?? throw new MissingFieldException(type.Name, name.Substring(slash + 1));
                return custom.GetValue(null);
            }
            string[] parts = name.Split('.');
            Type owner = FindType("UnityEditor.ShaderGraph.BlockFields+" + parts[0]);
            FieldInfo field = owner.GetField(parts[1], Static) ?? throw new MissingFieldException(owner.Name, parts[1]);
            return field.GetValue(null);
        }

        internal static Type FindType(string fullName)
        {
            foreach (Assembly assembly in UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies())
            {
                if (!s_Assemblies.Contains(assembly.GetName().Name)) continue;
                Type type = assembly.GetType(fullName, false);
                if (type != null) return type;
            }
            throw new InvalidOperationException("Shader Graph の型が見つかりません: " + fullName);
        }

        private static object Invoke(object target, string name, params object[] arguments)
        {
            MethodInfo method = FindMethod(target.GetType(), name, arguments.Length)
                ?? throw new MissingMethodException(target.GetType().Name, name);
            return method.Invoke(target, arguments);
        }

        // 省略可能な引数を既定値で埋めて呼びます（AddNode(node, usePreviewPref = true) など）。
        private static object InvokeWithDefaults(object target, string name, params object[] arguments)
        {
            for (Type type = target.GetType(); type != null; type = type.BaseType)
            {
                foreach (MethodInfo method in type.GetMethods(Instance | BindingFlags.DeclaredOnly))
                {
                    if (method.Name != name || method.IsGenericMethodDefinition) continue;
                    ParameterInfo[] parameters = method.GetParameters();
                    if (parameters.Length < arguments.Length) continue;
                    if (parameters.Skip(arguments.Length).Any(p => !p.HasDefaultValue)) continue;
                    bool match = true;
                    for (int i = 0; i < arguments.Length; i++)
                    {
                        if (arguments[i] != null && !parameters[i].ParameterType.IsInstanceOfType(arguments[i])) { match = false; break; }
                    }
                    if (!match) continue;
                    object[] full = arguments.Concat(parameters.Skip(arguments.Length).Select(p => p.DefaultValue)).ToArray();
                    return method.Invoke(target, full);
                }
            }
            throw new MissingMethodException(target.GetType().Name, name);
        }

        private static MethodInfo FindMethod(Type type, string name, int parameterCount)
        {
            for (Type current = type; current != null; current = current.BaseType)
            {
                MethodInfo method = current.GetMethods(Instance | BindingFlags.DeclaredOnly)
                    .FirstOrDefault(m => m.Name == name && m.GetParameters().Length == parameterCount && !m.IsGenericMethodDefinition);
                if (method != null) return method;
            }
            return null;
        }

        private static object GetProperty(object target, string name)
        {
            for (Type type = target.GetType(); type != null; type = type.BaseType)
            {
                PropertyInfo property = type.GetProperty(name, Instance | BindingFlags.DeclaredOnly);
                if (property != null) return property.GetValue(target);
            }
            throw new MissingMemberException(target.GetType().Name, name);
        }

        /// <summary>プロパティ（無ければフィールド）へ値を入れます。列挙型は名前の文字列でも渡せます。</summary>
        internal static void SetProperty(object target, string name, object value)
        {
            for (Type type = target.GetType(); type != null; type = type.BaseType)
            {
                PropertyInfo property = type.GetProperty(name, Instance | BindingFlags.DeclaredOnly);
                if (property != null && property.CanWrite)
                {
                    property.SetValue(target, Convert(value, property.PropertyType));
                    return;
                }
                FieldInfo field = type.GetField(name, Instance | BindingFlags.DeclaredOnly);
                if (field != null)
                {
                    field.SetValue(target, Convert(value, field.FieldType));
                    return;
                }
            }
            throw new MissingMemberException(target.GetType().Name, name);
        }

        private static object Convert(object value, Type type)
        {
            if (value is string text && type.IsEnum) return Enum.Parse(type, text);
            return value;
        }
    }
}
