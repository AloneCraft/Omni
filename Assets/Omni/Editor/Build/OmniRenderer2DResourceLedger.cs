using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Editor.Build
{
    /// <summary>
    /// Renderer2D の共有内部リソースを安全に復元するための永続台帳です。
    /// Unity が Domain Reload 後も型を解決できるよう、型名と同名のファイルで保持します。
    /// </summary>
    public sealed class OmniRenderer2DResourceLedger : ScriptableObject
    {
        [Serializable]
        internal sealed class Entry
        {
            [SerializeField] private string m_Field;
            [SerializeField] private Shader m_Original;
            [SerializeField] private Shader m_Installed;

            internal string Field { get => m_Field; set => m_Field = value; }
            internal Shader Original { get => m_Original; set => m_Original = value; }
            internal Shader Installed { get => m_Installed; set => m_Installed = value; }
        }

        [SerializeField] private List<Entry> m_Entries = new List<Entry>();

        internal Entry Find(string field)
        {
            return m_Entries.Find(entry => entry != null && entry.Field == field);
        }

        internal Entry GetOrCreate(string field)
        {
            Entry entry = Find(field);
            if (entry != null)
            {
                return entry;
            }
            entry = new Entry { Field = field };
            m_Entries.Add(entry);
            return entry;
        }
    }
}
