using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni
{
    /// <summary>
    /// Play中に元Materialの代わりに描く複製を、元Materialごとに1つ持ちます。
    /// </summary>
    /// <remarks>
    /// 元Materialへ後から書かれた値は、変わった値だけを複製へ写します。複製へ直接書かれた値(Renderer.sharedMaterialで
    /// 取り出したMaterialへの変更)と、Omniが毎回書く値は残します。1つのMaterialで描く時と同じく、後から書いた値が出ます。
    /// ShaderのPropertiesに無い値(SetMatrixなど)の変更は、UnityのCRCに出ないので見つけられません。
    /// </remarks>
    internal sealed class RadialRuntimeMaterialCopies
    {
        /// <summary>1回の見回りで値の変更を確かめる、元Materialの数の下限です。</summary>
        private const int ScanMinimum = 64;

        /// <summary>すべての元Materialを確かめ終えるまでの回数の上限です。</summary>
        private const int ScanSweep = 8;

        /// <summary>値が変わったMaterialを、続けて毎回確かめる回数です。毎フレーム変わる色を遅らせません。</summary>
        private const int WatchCount = 120;

        private struct Value : IEquatable<Value>
        {
            public Vector4 Number;
            public int Integer;
            public Texture Texture;

            // Vector4の==は近い値を同じとみなすので、Equalsで厳密に比べます。
            public bool Equals(Value other) =>
                Number.Equals(other.Number) && Integer == other.Integer && ReferenceEquals(Texture, other.Texture);
        }

        /// <summary>複製と、最後に写した時の元Materialの値です。</summary>
        private sealed class Entry
        {
            public Material Source;
            public Material Copy;
            public Shader Shader;
            public (int Id, ShaderPropertyType Type)[] Properties;
            public Value[] Values;
            public LocalKeyword[] Keywords;
            public bool[] KeywordStates;
            public string[] Passes;
            public bool[] PassStates;
            public int RenderQueue;
            public bool Instancing;
            public bool DoubleSidedGI;
            public MaterialGlobalIlluminationFlags GlobalIllumination;
            public int Crc;
            public int Watch;
        }

        private readonly Dictionary<Material, Entry> m_BySource = new();
        private readonly Dictionary<Material, Material> m_SourceByCopy = new();
        private readonly List<Entry> m_Entries = new();
        private readonly string m_NameSuffix;
        private int m_Cursor;

        internal RadialRuntimeMaterialCopies(string nameSuffix)
        {
            m_NameSuffix = nameSuffix;
        }

        internal int Count => m_Entries.Count;

        /// <summary>複製を返します。外から破棄された複製はnullになります。</summary>
        internal Material this[int index] => m_Entries[index].Copy;

        /// <summary>元Materialの複製を返します。無ければ、いまの値で作ります。</summary>
        internal Material GetOrCreate(Material source)
        {
            if (!m_BySource.TryGetValue(source, out Entry entry))
            {
                entry = new Entry { Source = source };
                m_BySource.Add(source, entry);
                m_Entries.Add(entry);
            }

            if (entry.Copy == null)
            {
                entry.Copy = new Material(source) { name = source.name + m_NameSuffix };
                m_SourceByCopy.Add(entry.Copy, source);
                Remember(entry);
            }

            return entry.Copy;
        }

        /// <summary>この仕組みが作った複製なら、元Materialを返します。</summary>
        internal bool TryGetSource(Material copy, out Material source) => m_SourceByCopy.TryGetValue(copy, out source);

        /// <summary>元Materialの値が変わっていたら、変わった値だけを複製へ写します。</summary>
        internal void Sync()
        {
            int count = m_Entries.Count;
            if (count == 0)
            {
                return;
            }

            int budget = Math.Min(count, Math.Max(ScanMinimum, (count + ScanSweep - 1) / ScanSweep));
            int cursor = m_Cursor % count;
            m_Cursor = (cursor + budget) % count;
            for (int index = 0; index < count; index++)
            {
                Entry entry = m_Entries[index];
                bool scanned = (index >= cursor ? index - cursor : index - cursor + count) < budget;
                if (!scanned && entry.Watch == 0)
                {
                    continue;
                }

                if (entry.Watch > 0)
                {
                    entry.Watch--;
                }

                if (entry.Source == null || entry.Copy == null || entry.Source.ComputeCRC() == entry.Crc)
                {
                    continue;
                }

                CopyChanges(entry);
                entry.Watch = WatchCount;
            }
        }

        /// <summary>複製をすべて破棄します。元Materialは変更しません。</summary>
        internal void DestroyAll()
        {
            foreach (Entry entry in m_Entries)
            {
                if (entry.Copy == null)
                {
                    continue;
                }

                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(entry.Copy);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(entry.Copy);
                }
            }

            m_Entries.Clear();
            m_BySource.Clear();
            m_SourceByCopy.Clear();
            m_Cursor = 0;
        }

        /// <summary>Passの有効・無効を指す名前(LightMode)を返します。</summary>
        internal static string[] ReadPassNames(Material source)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var lightMode = new ShaderTagId("LightMode");
            for (int pass = 0; pass < source.passCount; pass++)
            {
                string name = source.shader.FindPassTagValue(pass, lightMode).name;
                if (!string.IsNullOrEmpty(name))
                {
                    names.Add(name);
                }
            }

            var result = new string[names.Count];
            names.CopyTo(result);
            return result;
        }

        private static void CopyChanges(Entry entry)
        {
            Material source = entry.Source;
            Material copy = entry.Copy;
            if (source.shader != entry.Shader || source.shader.GetPropertyCount() != entry.Properties.Length)
            {
                // Shaderが替わると値の名前ごと替わるので、全部を写し直します。
                copy.shader = source.shader;
                copy.CopyPropertiesFromMaterial(source);
                Remember(entry);
                return;
            }

            for (int index = 0; index < entry.Properties.Length; index++)
            {
                (int id, ShaderPropertyType type) = entry.Properties[index];
                Value value = Read(source, id, type);
                if (!value.Equals(entry.Values[index]))
                {
                    entry.Values[index] = value;
                    Write(copy, id, type, in value);
                }
            }

            for (int index = 0; index < entry.Keywords.Length; index++)
            {
                bool enabled = source.IsKeywordEnabled(in entry.Keywords[index]);
                if (enabled == entry.KeywordStates[index])
                {
                    continue;
                }

                // 複製のShaderは直接替えられていることがあるので、名前で指定します。
                entry.KeywordStates[index] = enabled;
                if (enabled)
                {
                    copy.EnableKeyword(entry.Keywords[index].name);
                }
                else
                {
                    copy.DisableKeyword(entry.Keywords[index].name);
                }
            }

            for (int index = 0; index < entry.Passes.Length; index++)
            {
                bool enabled = source.GetShaderPassEnabled(entry.Passes[index]);
                if (enabled != entry.PassStates[index])
                {
                    entry.PassStates[index] = enabled;
                    copy.SetShaderPassEnabled(entry.Passes[index], enabled);
                }
            }

            if (source.renderQueue != entry.RenderQueue)
            {
                copy.renderQueue = source.renderQueue;
            }

            if (source.enableInstancing != entry.Instancing)
            {
                copy.enableInstancing = source.enableInstancing;
            }

            if (source.doubleSidedGI != entry.DoubleSidedGI)
            {
                copy.doubleSidedGI = source.doubleSidedGI;
            }

            if (source.globalIlluminationFlags != entry.GlobalIllumination)
            {
                copy.globalIlluminationFlags = source.globalIlluminationFlags;
            }

            RememberState(entry);
        }

        /// <summary>元Materialのいまの値を、次に見比べるために覚えます。</summary>
        private static void Remember(Entry entry)
        {
            Material source = entry.Source;
            Shader shader = source.shader;
            entry.Shader = shader;
            int count = shader.GetPropertyCount();
            entry.Properties = new (int, ShaderPropertyType)[count];
            entry.Values = new Value[count];
            for (int index = 0; index < count; index++)
            {
                (int id, ShaderPropertyType type) = (shader.GetPropertyNameId(index), shader.GetPropertyType(index));
                entry.Properties[index] = (id, type);
                entry.Values[index] = Read(source, id, type);
            }

            entry.Keywords = shader.keywordSpace.keywords;
            entry.KeywordStates = Array.ConvertAll(entry.Keywords, keyword => source.IsKeywordEnabled(in keyword));
            entry.Passes = ReadPassNames(source);
            entry.PassStates = Array.ConvertAll(entry.Passes, source.GetShaderPassEnabled);
            RememberState(entry);
        }

        private static void RememberState(Entry entry)
        {
            Material source = entry.Source;
            entry.RenderQueue = source.renderQueue;
            entry.Instancing = source.enableInstancing;
            entry.DoubleSidedGI = source.doubleSidedGI;
            entry.GlobalIllumination = source.globalIlluminationFlags;
            entry.Crc = source.ComputeCRC();
        }

        private static Value Read(Material source, int id, ShaderPropertyType type)
        {
            switch (type)
            {
                case ShaderPropertyType.Color:
                    return new Value { Number = (Vector4)source.GetColor(id) };
                case ShaderPropertyType.Vector:
                    return new Value { Number = source.GetVector(id) };
                case ShaderPropertyType.Int:
                    return new Value { Integer = source.GetInteger(id) };
                case ShaderPropertyType.Texture:
                    Vector2 scale = source.GetTextureScale(id);
                    Vector2 offset = source.GetTextureOffset(id);
                    return new Value
                    {
                        Texture = source.GetTexture(id),
                        Number = new Vector4(scale.x, scale.y, offset.x, offset.y)
                    };
                default:
                    return new Value { Number = new Vector4(source.GetFloat(id), 0f) };
            }
        }

        private static void Write(Material copy, int id, ShaderPropertyType type, in Value value)
        {
            switch (type)
            {
                case ShaderPropertyType.Color:
                    copy.SetColor(id, (Color)value.Number);
                    break;
                case ShaderPropertyType.Vector:
                    copy.SetVector(id, value.Number);
                    break;
                case ShaderPropertyType.Int:
                    copy.SetInteger(id, value.Integer);
                    break;
                case ShaderPropertyType.Texture:
                    copy.SetTexture(id, value.Texture);
                    copy.SetTextureScale(id, new Vector2(value.Number.x, value.Number.y));
                    copy.SetTextureOffset(id, new Vector2(value.Number.z, value.Number.w));
                    break;
                default:
                    copy.SetFloat(id, value.Number.x);
                    break;
            }
        }
    }
}
