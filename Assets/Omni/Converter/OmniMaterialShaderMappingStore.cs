using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter{
    /// <summary>
    /// 既存Materialを直接Omni Shaderへ切り替えた履歴を永続化します。
    /// Libraryやstatic状態に依存せず、Editor再起動後も同じMaterialを復元できます。
    /// </summary>
    public sealed class OmniMaterialShaderMappingStore:ScriptableObject{
        [Serializable]
        public sealed class PassState{
            public string Name;
            public bool Enabled;
        }

        [Serializable]
        public sealed class Entry{
            public string TransactionId;
            public Material Material;
            public Shader OriginalShader;
            public Shader OmniShader;
            public string MaterialGuid;
            public long MaterialLocalId;
            public int OriginalRawRenderQueue;
            public int AppliedRawRenderQueue;
            public string[] OriginalKeywords=Array.Empty<string>();
            public string[] AppliedKeywords=Array.Empty<string>();
            public bool OriginalInstancing;
            public bool AppliedInstancing;
            public bool OriginalDoubleSidedGi;
            public bool AppliedDoubleSidedGi;
            public MaterialGlobalIlluminationFlags OriginalGiFlags;
            public MaterialGlobalIlluminationFlags AppliedGiFlags;
            public List<PassState> OriginalPasses=new List<PassState>();
            public List<PassState> AppliedPasses=new List<PassState>();
        }

        [SerializeField]private bool m_TransactionInProgress;
        [SerializeField]private string m_TransactionId;
        [SerializeField]private List<Entry> m_Entries=new List<Entry>();

        public bool TransactionInProgress=>this.m_TransactionInProgress;
        public string TransactionId=>this.m_TransactionId;
        public IReadOnlyList<Entry> Entries=>this.m_Entries;

        public Entry Find(Material material){
            for(int index=0;index<this.m_Entries.Count;index++){
                if(this.m_Entries[index].Material==material){
                    return this.m_Entries[index];
                }
            }

            return null;
        }

        public void Add(Entry entry){
            this.m_Entries.Add(entry);
        }

        public void Remove(Entry entry){
            this.m_Entries.Remove(entry);
        }

        public void BeginTransaction(string id){
            this.m_TransactionInProgress=true;
            this.m_TransactionId=id;
        }

        public void CompleteTransaction(){
            this.m_TransactionInProgress=false;
            this.m_TransactionId=string.Empty;
        }

        /// <summary>固定パスから台帳を読み、必要なら利用者データ領域へ作成します。</summary>
        public static OmniMaterialShaderMappingStore LoadOrCreate(){
            OmniMaterialShaderMappingStore store=
                AssetDatabase.LoadAssetAtPath<OmniMaterialShaderMappingStore>(
                    OmniGeneratedAssetPaths.MaterialMappingPath);
            if(store!=null){
                return store;
            }

            EnsureFolder(OmniGeneratedAssetPaths.UserDataRoot+"/Mappings");
            store=CreateInstance<OmniMaterialShaderMappingStore>();
            AssetDatabase.CreateAsset(store,OmniGeneratedAssetPaths.MaterialMappingPath);
            AssetDatabase.SaveAssets();
            return store;
        }

        private static void EnsureFolder(string path){
            string[] parts=path.Split('/');
            string current=parts[0];
            for(int index=1;index<parts.Length;index++){
                string next=current+"/"+parts[index];
                if(!AssetDatabase.IsValidFolder(next)){
                    AssetDatabase.CreateFolder(current,parts[index]);
                }

                current=next;
            }
        }
    }
}
