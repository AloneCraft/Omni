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
            // 対数Graphへの切替中だけ自動計算を止めた印。旧台帳では従来どおり扱います。
            [SerializeField] internal bool PinnedAutomaticQueue;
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
            /// <summary>
            /// 適用前のMaterialが保存していたProperty名です。復元時に、適用中だけ増えたProperty
            /// （Radial Shaderの <c>_RadialGlobal_*</c> 等）を元のMaterialへ持ち込まないために使います。
            /// 空の場合（この記録が無い旧Entry）は取り除きません。
            /// </summary>
            public string[] OriginalSavedPropertyNames=Array.Empty<string>();
            public bool OriginalPersistedNamesKnown;
            public string[] OriginalPersistedPropertyNames=Array.Empty<string>();
            /// <summary>
            /// 適用前のMaterialの保存内容（<c>EditorJsonUtility.ToJson</c>）です。標準へ戻すとき、適用中に
            /// Materialが変わっていなければ（<see cref="AppliedStateHash"/>が一致すれば）、APIで戻した後に
            /// <c>EditorJsonUtility.FromJsonOverwrite</c>で上書きし、同じMaterialオブジェクトのまま保存内容を
            /// 適用前へ戻します。Shaderの代入やkeywordの設定でUnityが既定値のPropertyを補い、Shaderが宣言しない
            /// keyword（<c>m_InvalidKeywords</c>）を落とすため、APIだけでは <c>.mat</c> が元と一致しません。
            /// 空の場合（この記録が無い旧Entry）はAPIで戻すだけです。
            /// </summary>
            public string OriginalMaterialFile=string.Empty;
            public bool RestorePending;
            public string OriginalStateJson=string.Empty;
            /// <summary>
            /// <see cref="OriginalStateJson"/>を書いたEditorの起動の識別子です。<c>EditorJsonUtility.ToJson</c>はShaderとTextureの参照を
            /// その起動の中でだけ有効なinstance IDで書くので、Editorを開き直した後の上書きは参照を壊します（Shaderがnullのピンクになる）。
            /// 今の起動の識別子と違えば、上書きはせずAPIで戻します。
            /// </summary>
            public string OriginalStateSession=string.Empty;
            /// <summary>
            /// 適用直後（最初の保存でURPが検証し直した後）のMaterialの保存内容を、利用者の編集かを見る形にした
            /// hashです（Unityが描画時に書き足す既定値のPropertyと、URPが決めるPassの状態は含めません）。
            /// 標準へ戻す時点のhashと一致すれば、適用中に利用者の編集も外からの書換えも無かったとみなします。
            /// 空なら一致しないものとして扱います。
            /// </summary>
            public string AppliedStateHash=string.Empty;
        }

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
        [SerializeField]private List<Entry> m_Entries=new List<Entry>();
        [SerializeField]private List<BuiltInReplacement> m_BuiltInReplacements=
            new List<BuiltInReplacement>();
        [SerializeField]private List<DiagnosticReplacement> m_DiagnosticReplacements=
            new List<DiagnosticReplacement>();

        public bool TransactionInProgress=>this.m_TransactionInProgress;
        public string TransactionId=>this.m_TransactionId;
        public IReadOnlyList<Entry> Entries=>this.m_Entries;
        public IReadOnlyList<BuiltInReplacement> BuiltInReplacements=>this.m_BuiltInReplacements;
        public IReadOnlyList<DiagnosticReplacement> DiagnosticReplacements=>
            this.m_DiagnosticReplacements;

        // 直接のシェーダー切替の記録と区別し、管理コピーの対応が外れたときだけ通知します。
        internal static event Action<OmniMaterialShaderMappingStore> ManagedReplacementRemoved;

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
