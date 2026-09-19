using System.Collections.Generic;
using UnityEngine;

namespace Omni.Converter{
    /// <summary>
    /// 同梱カタログの実参照から標準URP用Omni Shaderを解決します。
    /// 名前一致だけの推測を行わないため、同名のユーザーShaderを誤変換しません。
    /// </summary>
    public static class OmniShaderCatalogResolver{
        private static OmniShaderCatalog s_Catalog;

        public static OmniShaderCatalog Catalog{
            get{
                if(s_Catalog==null){
                    s_Catalog=Resources.Load<OmniShaderCatalog>(OmniShaderCatalog.ResourcesPath);
                }

                return s_Catalog;
            }
        }

        /// <summary>元Shaderの実参照に対応する同梱Shaderを返します。</summary>
        public static bool TryResolve(Shader source,out Shader omniShader,out string reason){
            omniShader=null;
            reason=string.Empty;
            OmniShaderCatalog catalog=Catalog;
            if(catalog==null){
                reason="Omni Shader catalog is missing from the product package.";
                return false;
            }

            if(!catalog.TryResolve(source,out OmniShaderCatalog.Entry entry)){
                reason="The Shader is not registered in the shipped Omni catalog: "+
                    (source!=null?source.name:"<null>");
                return false;
            }

            if(entry.OmniShader==null||!entry.OmniShader.isSupported){
                reason="The registered Omni Shader is missing or unsupported: "+entry.SourcePath;
                return false;
            }

            omniShader=entry.OmniShader;
            return true;
        }


        /// <summary>同梱対数Shaderの実参照から対応する標準Shaderを返します。</summary>
        public static bool TryResolveSource(Shader omniShader,out Shader sourceShader,out string reason){
            sourceShader=null;
            reason=string.Empty;
            OmniShaderCatalog catalog=Catalog;
            if(catalog==null){
                reason="Omni Shader catalog is missing from the product package.";
                return false;
            }

            if(!catalog.TryResolveOmni(omniShader,out OmniShaderCatalog.Entry entry)){
                reason="The Shader is not registered as a shipped Omni Shader: "+
                    (omniShader!=null?omniShader.name:"<null>");
                return false;
            }

            if(entry.SourceShader==null||!entry.SourceShader.isSupported){
                reason="The registered source Shader is missing or unsupported: "+entry.SourcePath;
                return false;
            }

            sourceShader=entry.SourceShader;
            return true;
        }

        /// <summary>指定Shaderが同梱対数Shaderならtrueを返します。</summary>
        public static bool IsBundledOmniShader(Shader shader){
            return Catalog!=null&&Catalog.TryResolveOmni(shader,out _);
        }

        /// <summary>
        /// 同梱Radial Shaderと同じ内部名を持つものの、カタログの実参照とは異なるShaderを検出します。
        /// 名前一致を変換成功とみなさず、旧生成物や別GUIDの複製を明示的に拒否するための境界です。
        /// </summary>
        /// <param name="shader">Materialが現在参照しているShaderです。nullは競合なしです。</param>
        /// <param name="sourceShader">競合名に対応する元Shaderです。検出できない場合はnullです。</param>
        /// <param name="expectedOmniShader">カタログが所有する正規Radial Shaderです。</param>
        /// <returns>内部名は一致するが実参照が異なる場合はtrueです。</returns>
        public static bool TryResolveConflictingOmniName(
            Shader shader,out Shader sourceShader,out Shader expectedOmniShader){
            sourceShader=null;
            expectedOmniShader=null;
            if(shader==null||Catalog==null)
                return false;

            IReadOnlyList<OmniShaderCatalog.Entry> entries=Catalog.Entries;
            for(int index=0;index<entries.Count;index++){
                OmniShaderCatalog.Entry entry=entries[index];
                if(entry?.OmniShader==null||entry.SourceShader==null||
                    entry.OmniShader==shader||
                    !string.Equals(
                        entry.OmniShader.name,shader.name,System.StringComparison.Ordinal)){
                    continue;
                }

                sourceShader=entry.SourceShader;
                expectedOmniShader=entry.OmniShader;
                return true;
            }

            return false;
        }
        internal static void ResetForTests(){
            s_Catalog=null;
        }

        internal static void SetCatalogForTests(OmniShaderCatalog catalog){
            s_Catalog=catalog;
        }
    }
}
