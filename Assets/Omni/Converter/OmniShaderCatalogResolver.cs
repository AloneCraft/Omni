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

        internal static void ResetForTests(){
            s_Catalog=null;
        }

        internal static void SetCatalogForTests(OmniShaderCatalog catalog){
            s_Catalog=catalog;
        }
    }
}
