using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Bake
{
    /// <summary>
    /// シーンGUID → <see cref="Omni.Rendering.Radial.BakeData"/> の対応表です。プロジェクトに1つ。
    /// <para>
    /// <c>Assets/Radial/Resources/</c> 配下に置き、ランタイムから <see cref="Resources.Load"/> で
    /// 引けるようにします（<c>[CreateAssetMenu]</c> は使わず、固定パスでロード/生成する
    /// 既存の慣習に合わせます）。
    /// </para>
    /// <para>
    /// シーンを開かずにベイク状態を検証したい（<c>OmniValidator</c> の要件）ため、
    /// シーンを開いて <see cref="RadialBakeBinding"/> を辿る方式ではなく、こちらを正本にします。
    /// </para>
    /// </summary>
    public sealed class RadialBakeRegistry : ScriptableObject
    {
        /// <summary><see cref="Resources.Load{T}"/> に渡すパス（拡張子・Resourcesプレフィックス無し）。</summary>
        public const string ResourcesPath = "RadialBakeRegistry";

#if UNITY_EDITOR
        internal const string AssetPath = "Assets/Radial/Resources/RadialBakeRegistry.asset";
#endif

        [Serializable]
        private struct RegistryEntry
        {
            public string SceneGuid;
            public Omni.Rendering.Radial.BakeData Data;
        }

        [SerializeField] private List<RegistryEntry> m_Entries = new();

        [NonSerialized] private Dictionary<string, Omni.Rendering.Radial.BakeData> m_Lookup;

        private static RadialBakeRegistry s_Instance;
        private static bool s_LoadAttempted;

        /// <summary>
        /// ロード済みインスタンスを返します。無ければ Resources から読み込みます。
        /// プロジェクトでまだ一度もベイクしていない場合は null（Editorでのベイク実行が生成のきっかけ）。
        /// </summary>
        public static RadialBakeRegistry Instance
        {
            get
            {
                if (s_Instance != null)
                    return s_Instance;
                if (s_LoadAttempted)
                    return null;

                s_LoadAttempted = true;
                s_Instance = Resources.Load<RadialBakeRegistry>(ResourcesPath);
                return s_Instance;
            }
        }

        /// <summary>指定シーンGUIDのベイクデータを取得します。</summary>
        public bool TryGetData(string sceneGuid, out Omni.Rendering.Radial.BakeData data)
        {
            EnsureLookup();
            return m_Lookup.TryGetValue(sceneGuid, out data) && data != null;
        }

        /// <summary>指定シーンGUIDのベイクデータを登録・更新します。</summary>
        public void SetData(string sceneGuid, Omni.Rendering.Radial.BakeData data)
        {
            if (string.IsNullOrEmpty(sceneGuid))
                return;

            for (int i = 0; i < m_Entries.Count; i++)
            {
                if (m_Entries[i].SceneGuid == sceneGuid)
                {
                    m_Entries[i] = new RegistryEntry { SceneGuid = sceneGuid, Data = data };
                    m_Lookup = null;
                    return;
                }
            }

            m_Entries.Add(new RegistryEntry { SceneGuid = sceneGuid, Data = data });
            m_Lookup = null;
        }

        /// <summary>登録済みの全シーンGUIDです（Validatorが全シーンを検証する際に使用）。</summary>
        public IEnumerable<string> AllSceneGuids
        {
            get
            {
                foreach (RegistryEntry entry in m_Entries)
                    yield return entry.SceneGuid;
            }
        }

        private void EnsureLookup()
        {
            if (m_Lookup != null)
                return;

            m_Lookup = new Dictionary<string, Omni.Rendering.Radial.BakeData>();
            foreach (RegistryEntry entry in m_Entries)
            {
                if (!string.IsNullOrEmpty(entry.SceneGuid) && entry.Data != null)
                    m_Lookup[entry.SceneGuid] = entry.Data;
            }
        }

#if UNITY_EDITOR
        private static RadialBakeRegistry s_EditorInstance;

        /// <summary>既存のRegistryだけを読み取り、見つからない場合は生成しません。</summary>
        internal static RadialBakeRegistry LoadForEditor() =>
            UnityEditor.AssetDatabase.LoadAssetAtPath<RadialBakeRegistry>(AssetPath);

        /// <summary>
        /// Editor専用: アセットが無ければ生成し、あればロードして返します。
        /// </summary>
        public static RadialBakeRegistry GetOrCreateForEditor()
        {
            if (s_EditorInstance != null)
                return s_EditorInstance;

            s_EditorInstance = LoadForEditor();
            if (s_EditorInstance != null)
            {
                s_Instance = s_EditorInstance;
                s_LoadAttempted = true;
                return s_EditorInstance;
            }

            string dir = System.IO.Path.GetDirectoryName(AssetPath);
            if (!string.IsNullOrEmpty(dir) && !UnityEditor.AssetDatabase.IsValidFolder(dir))
            {
                System.IO.Directory.CreateDirectory(dir);
                UnityEditor.AssetDatabase.Refresh();
            }

            s_EditorInstance = CreateInstance<RadialBakeRegistry>();
            UnityEditor.AssetDatabase.CreateAsset(s_EditorInstance, AssetPath);
            s_Instance = s_EditorInstance;
            s_LoadAttempted = true;
            return s_EditorInstance;
        }
#endif
    }
}
