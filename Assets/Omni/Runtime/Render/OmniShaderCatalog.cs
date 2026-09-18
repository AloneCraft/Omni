using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni{
    /// <summary>
    /// 開発環境で検証済みの標準URP ShaderとOmni Shaderの対応を保持します。
    /// Resources内の実参照がPlayer収録の正本となり、Shader名検索だけには依存しません。
    /// </summary>
    public sealed class OmniShaderCatalog:ScriptableObject{
        public const string ResourcesPath="OmniShaderCatalog";

        [Serializable]
        public sealed class Entry{
            [SerializeField]private Shader m_SourceShader;
            [SerializeField]private Shader m_OmniShader;
            [SerializeField]private string m_SourcePackage;
            [SerializeField]private string m_SourceVersion;
            [SerializeField]private string m_SourcePath;
            [SerializeField]private string m_SourceGuid;
            [SerializeField]private long m_SourceLocalId;
            [SerializeField]private string m_InputHash;
            [SerializeField]private string m_OutputHash;
            [SerializeField]private string m_GeneratorVersion;
            [SerializeField]private string m_License;
            [SerializeField]private string[] m_ValidatedCapabilities=Array.Empty<string>();

            public Shader SourceShader=>this.m_SourceShader;
            public Shader OmniShader=>this.m_OmniShader;
            public string SourcePackage=>this.m_SourcePackage;
            public string SourceVersion=>this.m_SourceVersion;
            public string SourcePath=>this.m_SourcePath;
            public string SourceGuid=>this.m_SourceGuid;
            public long SourceLocalId=>this.m_SourceLocalId;
            public string InputHash=>this.m_InputHash;
            public string OutputHash=>this.m_OutputHash;
            public string GeneratorVersion=>this.m_GeneratorVersion;
            public string License=>this.m_License;
            public IReadOnlyList<string> ValidatedCapabilities=>this.m_ValidatedCapabilities;

#if UNITY_EDITOR
            /// <summary>開発用製造器だけがカタログ項目を確定するときに使用します。</summary>
            public void SetManufacturedData(
                Shader sourceShader,Shader omniShader,string sourcePackage,string sourceVersion,
                string sourcePath,string sourceGuid,long sourceLocalId,string inputHash,
                string outputHash,string generatorVersion,string license,string[] capabilities){
                this.m_SourceShader=sourceShader;
                this.m_OmniShader=omniShader;
                this.m_SourcePackage=sourcePackage;
                this.m_SourceVersion=sourceVersion;
                this.m_SourcePath=sourcePath;
                this.m_SourceGuid=sourceGuid;
                this.m_SourceLocalId=sourceLocalId;
                this.m_InputHash=inputHash;
                this.m_OutputHash=outputHash;
                this.m_GeneratorVersion=generatorVersion;
                this.m_License=license;
                this.m_ValidatedCapabilities=capabilities??Array.Empty<string>();
            }
#endif
        }

        [SerializeField]private string m_ProductVersion="0.1.0";
        [SerializeField]private string m_UnityVersion;
        [SerializeField]private string m_UrpVersion;
        [SerializeField]private List<Entry> m_Entries=new List<Entry>();

        public string ProductVersion=>this.m_ProductVersion;
        public string UnityVersion=>this.m_UnityVersion;
        public string UrpVersion=>this.m_UrpVersion;
        public IReadOnlyList<Entry> Entries=>this.m_Entries;

        /// <summary>同じShaderアセット参照に対応する検証済み項目を返します。</summary>
        public bool TryResolve(Shader source,out Entry entry){
            entry=null;
            if(source==null){
                return false;
            }

            for(int index=0;index<this.m_Entries.Count;index++){
                Entry candidate=this.m_Entries[index];
                if(candidate!=null&&candidate.SourceShader==source&&candidate.OmniShader!=null){
                    entry=candidate;
                    return true;
                }
            }

            return false;
        }
        /// <summary>同梱対数Shaderの実参照から対応する標準Shader項目を返します。</summary>
        public bool TryResolveOmni(Shader omni,out Entry entry){
            entry=null;
            if(omni==null){
                return false;
            }

            for(int index=0;index<this.m_Entries.Count;index++){
                Entry candidate=this.m_Entries[index];
                if(candidate!=null&&candidate.OmniShader==omni&&candidate.SourceShader!=null){
                    entry=candidate;
                    return true;
                }
            }

            return false;
        }

#if UNITY_EDITOR
        /// <summary>製造工程が検証済み項目を決定的な順序で置換します。</summary>
        public void ReplaceManufacturedEntries(
            string productVersion,string unityVersion,string urpVersion,List<Entry> entries){
            this.m_ProductVersion=productVersion;
            this.m_UnityVersion=unityVersion;
            this.m_UrpVersion=urpVersion;
            this.m_Entries=entries??new List<Entry>();
        }
#endif
    }
}
