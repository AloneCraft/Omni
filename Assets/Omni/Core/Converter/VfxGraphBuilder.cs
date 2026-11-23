using System;
using System.Collections;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// VFX Graph のグラフを組み立てる薄い層です（<see cref="VfxGraphAuthoring.Author"/> が渡します）。
    /// Context・Block・Operator・公開パラメーターを型名と設定名で作り、slot を名前で繋ぎます。
    /// 返す値は VFX Graph の internal のモデルなので、このクラスのメソッドにだけ渡してください。
    /// 型・設定・slot が見つからないときは、名前と候補を含む例外で止めます。
    /// </summary>
    public sealed class VfxGraphBuilder
    {
        /// <summary>Custom HLSL のブロックの型の完全名（同名の演算子があるため完全名で引きます）。</summary>
        public const string CustomHlslBlockType = "UnityEditor.VFX.Block.CustomHLSL";

        private readonly object m_Graph;

        internal VfxGraphBuilder(object graph)
        {
            m_Graph = graph ?? throw new InvalidOperationException("VFX のグラフがありません。");
        }

        /// <summary>Context（VFXBasicSpawner、VFXBasicInitialize、VFXPlanarPrimitiveOutput など）を作ってグラフへ足します。</summary>
        public object Context(string typeName, Vector2 position) => AddToGraph(typeName, position);

        /// <summary>Operator（Multiply、Length、ChangeSpace など）を作ってグラフへ足します。</summary>
        public object Operator(string typeName, Vector2 position) => AddToGraph(typeName, position);

        /// <summary>VFX Graph package の既定の ShaderGraph で描く、Quad の Composed 出力を作ります。</summary>
        public object ComposedQuadOutput(Vector2 position)
        {
            object output = VfxGraphReflection.Create("VFXComposedParticleOutput");
            Set(output, "m_Topology", VfxGraphReflection.Create("ParticleTopologyPlanarPrimitive"));
            Set(output, "shaderGraph", VfxGraphReflection.DefaultShaderGraph());
            VfxGraphReflection.SetPosition(output, position);
            VfxGraphReflection.AddChild(m_Graph, output);
            return output;
        }

        /// <summary>VFX Graph package の既定の ShaderGraph で描く、Quad Strip の Composed 出力を作ります（粒子のデータは Strip にします）。</summary>
        public object ComposedQuadStripOutput(Vector2 position)
        {
            object output = VfxGraphReflection.Create("VFXComposedParticleStripOutput");
            Set(output, "m_Topology", VfxGraphReflection.Create("ParticleTopologyQuadStrip"));
            Set(output, "shaderGraph", VfxGraphReflection.DefaultShaderGraph());
            VfxGraphReflection.SetPosition(output, position);
            VfxGraphReflection.AddChild(m_Graph, output);
            return output;
        }

        /// <summary>ブロックを作り、設定を入れてから Context へ足します。</summary>
        public object Block(object context, string typeName, params (string Name, object Value)[] settings)
        {
            object block = VfxGraphReflection.Create(typeName);
            foreach ((string name, object value) in settings)
            {
                Set(block, name, value);
            }
            VfxGraphReflection.AddChild(context, block);
            return block;
        }

        /// <summary>
        /// Custom HLSL のブロックを足します。入力 slot は関数の引数から作られ、名前は引数名の前に "_" が付きます
        /// （例: <c>in float radius</c> → <c>_radius</c>）。
        /// </summary>
        public object CustomHlslBlock(object context, string hlslCode)
        {
            if (string.IsNullOrEmpty(hlslCode)) throw new ArgumentException("HLSL のコードが空です。", nameof(hlslCode));
            object block = Block(context, CustomHlslBlockType, ("m_HLSLCode", hlslCode));
            // Context へ足した後で関数を解析し直し、入力 slot を作ります。
            VfxGraphReflection.Invoke(block, "ResyncSlots", true);
            return block;
        }

        /// <summary>
        /// Material Override を許す ShaderGraph の出力の Surface を上書きします（Inspector の「Surface Type」と同じ設定）。
        /// URP の VFX 出力は Surface を materialSettings の _Surface（0: Opaque、1: Transparent）から読みます。
        /// </summary>
        public void OverrideSurfaceType(object output, bool opaque)
        {
            object settings = VfxGraphReflection.Create("VFXMaterialSerializedSettings");
            var map = (IDictionary)VfxGraphReflection.GetField(settings, "m_PropertyMap");
            map["_Surface"] = opaque ? 0f : 1f;
            Set(output, "materialSettings", settings);
        }

        /// <summary>Local 空間の (1, 0, 0) を World 空間へ変換した長さ（Effect の縮尺）を出す Operator の出力 slot です。</summary>
        public object WorldLengthOfLocalUnit(Vector2 position)
        {
            object change = Operator("ChangeSpace", position);
            Type vectorType = VfxGraphReflection.FindType("Vector");
            VfxGraphReflection.Invoke(change, "SetOperandType", vectorType);
            Set(change, "m_targetSpace", "World");
            object input = Input(change, 0);
            SetSlotSpace(input, "Local");
            object unit = Activator.CreateInstance(vectorType);
            VfxGraphReflection.SetFieldValue(unit, "vector", Vector3.right);
            SetValue(input, unit);
            object length = Operator("Length", position + new Vector2(150f, 0f));
            LinkSlots(Output(change, 0), Input(length, 0));
            return Output(length, 0);
        }

        /// <summary>Context の粒子のデータ（capacity、boundsMode などの設定を持つ）。</summary>
        public object DataOf(object context) => VfxGraphReflection.Invoke(context, "GetData");

        /// <summary>既存の粒子システムの Update Context を名前で取得します。</summary>
        public object ParticleUpdate(string systemName)
        {
            Type updateType = VfxGraphReflection.FindType("VFXBasicUpdate");
            foreach (object context in (IEnumerable)VfxGraphReflection.ReadProperty(m_Graph, "children"))
            {
                if (updateType.IsInstanceOfType(context) &&
                    (string)VfxGraphReflection.GetField(DataOf(context), "title") == systemName)
                    return context;
            }
            throw new InvalidOperationException("VFX の Update Context が見つかりません。 " + systemName);
        }

        /// <summary>Context の流れを繋ぎます（繋げない組み合わせは例外）。</summary>
        public void Link(object from, object to) => VfxGraphReflection.LinkContexts(from, to);

        /// <summary>設定（VFXSetting）を入れます。列挙型の設定は名前の文字列でも渡せます。</summary>
        public void Set(object model, string setting, object value) => VfxGraphReflection.SetSetting(model, setting, value);

        /// <summary>Context の空間（"Local" または "World"）。</summary>
        public void SetSpace(object context, string space) => VfxGraphReflection.SetEnumProperty(context, "space", space);

        /// <summary>空間を持つ slot（位置・球など）の空間。</summary>
        public void SetSlotSpace(object slot, string space) => VfxGraphReflection.SetEnumProperty(slot, "space", space);

        /// <summary>入力 slot を名前の経路で引きます（例: "arcSphere", "sphere", "radius"）。</summary>
        public object Slot(object model, params string[] path) => VfxGraphReflection.FindSlot(model, path);

        public object FirstInput(object model) => Input(model, 0);

        public object Input(object model, int index) => VfxGraphReflection.Slots(model, "inputSlots")[index];

        public object Output(object model, int index) => VfxGraphReflection.Slots(model, "outputSlots")[index];

        /// <summary>slot の値（float、Vector3、Texture、<see cref="Box"/> の値など）を入れます。</summary>
        public void SetValue(object slot, object value) => VfxGraphReflection.SetProperty(slot, "value", value);

        public void LinkSlots(object output, object input) => VfxGraphReflection.LinkSlots(output, input);

        /// <summary>公開パラメーターの出力を入力 slot へ繋ぎます。</summary>
        public void Connect(object parameter, object input)
        {
            LinkSlots(Output(parameter, 0), input);
            // 接続を保持する UI のノードを作ります（グラフを開いたときにも接続が見えるように）。
            VfxGraphReflection.Invoke(parameter, "ValidateNodes");
        }

        /// <summary>公開パラメーターを作ります。<paramref name="value"/> が null なら既定値のままにします（Texture など）。</summary>
        public object Parameter(Type type, string exposedName, object value, Vector2 position)
        {
            object parameter = VfxGraphReflection.Create("VFXParameter");
            VfxGraphReflection.Invoke(parameter, "Init", type);
            VfxGraphReflection.AddChild(m_Graph, parameter);
            Set(parameter, "m_ExposedName", exposedName);
            Set(parameter, "m_Exposed", true);
            if (value != null)
            {
                VfxGraphReflection.SetProperty(parameter, "value", value);
            }
            VfxGraphReflection.SetPosition(parameter, position);
            return parameter;
        }

        /// <summary>Position 型の slot（SetAttribute position の入力）へ、Local 空間の固定位置を入れます。</summary>
        public void SetPositionValue(object slot, Vector3 position)
        {
            Type positionType = VfxGraphReflection.FindType("UnityEditor.VFX.Position");
            object value = Activator.CreateInstance(positionType);
            VfxGraphReflection.SetFieldValue(value, "position", position);
            SetSlotSpace(slot, "Local");
            SetValue(slot, value);
        }

        /// <summary>境界箱（AABox）の値です。<see cref="SetValue"/> で bounds の slot へ入れます。</summary>
        public object Box(Vector3 center, Vector3 size)
        {
            object value = Activator.CreateInstance(VfxGraphReflection.FindType("UnityEditor.VFX.AABox"));
            VfxGraphReflection.SetFieldValue(value, "center", center);
            VfxGraphReflection.SetFieldValue(value, "size", size);
            return value;
        }

        /// <summary>フリップブックのコマ数（UnityEditor.VFX.FlipBook。Vector2 は受け付けません）の値です。<see cref="SetValue"/> で flipBookSize の slot へ入れます。</summary>
        public object FlipBook(int columns, int rows)
        {
            object value = Activator.CreateInstance(VfxGraphReflection.FindType("UnityEditor.VFX.FlipBook"));
            VfxGraphReflection.SetFieldValue(value, "x", columns);
            VfxGraphReflection.SetFieldValue(value, "y", rows);
            return value;
        }

        private object AddToGraph(string typeName, Vector2 position)
        {
            object model = VfxGraphReflection.Create(typeName);
            VfxGraphReflection.SetPosition(model, position);
            VfxGraphReflection.AddChild(m_Graph, model);
            return model;
        }
    }
}
