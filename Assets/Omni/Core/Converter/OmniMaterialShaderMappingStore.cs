using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter{
    /// <summary>
    /// その場で書き換えられないMaterial（Unity内蔵、Package内、Variantなど）と、参照を差し替えた写しの対応を永続化します。
    /// Libraryやstatic状態に依存せず、Editor再起動後も元のMaterialへ戻せます。その場でShaderを替えるMaterialは記録しません。
    /// </summary>
    public sealed class OmniMaterialShaderMappingStore:ScriptableObject{
        [Serializable]
        public sealed class BuiltInReplacement{
            public string TransactionId;
            public Material OriginalMaterial;
            public Material ManagedMaterial;
            public Shader OriginalShader;
            public Shader OmniShader;
            public string SourceIdentity;
            /// <summary>写しを作った時の、元Materialの状態です。元が編集できるMaterialのときだけ記録します。</summary>
            public string SourceStateHash;
        }

        [Serializable]
        public sealed class DiagnosticReplacement{
            public string TransactionId;
            public Material OriginalMaterial;
            public Material ManagedMaterial;
            public Shader OriginalShader;
            public Shader DiagnosticShader;
            public string SourceIdentity;
            public string FailureReason;
        }

        [SerializeField]private bool m_TransactionInProgress;
        [SerializeField]private string m_TransactionId;
        [SerializeField]private List<BuiltInReplacement> m_BuiltInReplacements=
            new List<BuiltInReplacement>();
        [SerializeField]private List<DiagnosticReplacement> m_DiagnosticReplacements=
            new List<DiagnosticReplacement>();

        public bool TransactionInProgress=>this.m_TransactionInProgress;
        public string TransactionId=>this.m_TransactionId;
        public IReadOnlyList<BuiltInReplacement> BuiltInReplacements=>this.m_BuiltInReplacements;
        public IReadOnlyList<DiagnosticReplacement> DiagnosticReplacements=>
            this.m_DiagnosticReplacements;

        // 写しの対応が外れたときに通知します。
        internal static event Action<OmniMaterialShaderMappingStore> ManagedReplacementRemoved;

        public BuiltInReplacement FindBuiltIn(Material original,Shader omniShader){
            for(int index=0;index<this.m_BuiltInReplacements.Count;index++){
                BuiltInReplacement entry=this.m_BuiltInReplacements[index];
                if(entry.OriginalMaterial==original&&entry.OmniShader==omniShader){
                    return entry;
                }
            }
            return null;
        }

        public BuiltInReplacement FindManagedBuiltIn(Material managed){
            for(int index=0;index<this.m_BuiltInReplacements.Count;index++){
                if(this.m_BuiltInReplacements[index].ManagedMaterial==managed){
                    return this.m_BuiltInReplacements[index];
                }
            }
            return null;
        }

        public void Add(BuiltInReplacement entry){
            this.m_BuiltInReplacements.Add(entry);
        }

        public void Remove(BuiltInReplacement entry){
            if(this.m_BuiltInReplacements.Remove(entry)){
                ManagedReplacementRemoved?.Invoke(this);
            }
        }

        public DiagnosticReplacement FindDiagnostic(Material original){
            for(int index=0;index<this.m_DiagnosticReplacements.Count;index++){
                if(this.m_DiagnosticReplacements[index].OriginalMaterial==original){
                    return this.m_DiagnosticReplacements[index];
                }
            }
            return null;
        }

        public DiagnosticReplacement FindManagedDiagnostic(Material managed){
            for(int index=0;index<this.m_DiagnosticReplacements.Count;index++){
                if(this.m_DiagnosticReplacements[index].ManagedMaterial==managed){
                    return this.m_DiagnosticReplacements[index];
                }
            }
            return null;
        }

        public void Add(DiagnosticReplacement entry){
            this.m_DiagnosticReplacements.Add(entry);
        }

        public void Remove(DiagnosticReplacement entry){
            if(this.m_DiagnosticReplacements.Remove(entry)){
                ManagedReplacementRemoved?.Invoke(this);
            }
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
