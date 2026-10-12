using System;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Converter{
    /// <summary>
    /// Built-in RP専用のParticle Shaderを、URPのMaterial Upgrader（Unity標準）でURPのShaderへ移してから
    /// Omniの対数変換へ渡すための入口です。Omniは変換表を持たず、Shaderの対応とPropertyの写し方は
    /// URPのUpgraderに任せます。元のMaterialは書き換えず、呼び出し側が作る管理Materialの写しにだけ適用します。
    /// 範囲はParticle系に限ります（Legacy Shaders等は未対応のまま診断表示にします）。
    /// </summary>
    public static class OmniBuiltInToUrpUpgrade{
        private static readonly string[] s_SupportedShaders={
            "Particles/Standard Unlit",
            "Particles/Standard Surface",
            "Legacy Shaders/Particles/VertexLit Blended",
        };

        /// <summary>URPのUpgraderでURPのShaderへ移せるBuilt-inのShaderなら、そのUpgraderと対数Shaderを返します。</summary>
        public static bool TryFind(Shader builtIn,out MaterialUpgrader upgrader,out Shader omniTarget,
            out string reason){
            upgrader=null;
            omniTarget=null;
            reason=string.Empty;
            if(builtIn==null||Array.IndexOf(s_SupportedShaders,builtIn.name)<0){
                reason="No Built-in to URP upgrade is registered for: "+
                    (builtIn!=null?builtIn.name:"<null>");
                return false;
            }

            var upgraders=MaterialUpgrader.FetchAllUpgradersForPipeline(typeof(UniversalRenderPipelineAsset));
            for(int index=0;index<upgraders.Count;index++){
                if(upgraders[index]!=null&&
                    string.Equals(upgraders[index].OldShaderPath,builtIn.name,StringComparison.Ordinal)){
                    upgrader=upgraders[index];
                    break;
                }
            }

            if(upgrader==null){
                reason="The URP Material Upgrader for "+builtIn.name+" was not found.";
                return false;
            }

            Shader urpShader=Shader.Find(upgrader.NewShaderPath);
            if(urpShader==null){
                reason="The URP Shader the upgrader converts "+builtIn.name+" to is missing: "+
                    upgrader.NewShaderPath;
                upgrader=null;
                return false;
            }

            if(!OmniShaderCatalogResolver.TryResolve(urpShader,out omniTarget,out reason)){
                upgrader=null;
                return false;
            }

            return true;
        }

        /// <summary>管理Materialの写しをURPのShaderへ移します。移せなければ例外にして、半端な状態を残しません。</summary>
        public static void Apply(Material managed,MaterialUpgrader upgrader){
            string expected=upgrader.NewShaderPath;
            string before=managed.shader!=null?managed.shader.name:"<missing>";
            MaterialUpgrader.Upgrade(managed,upgrader,MaterialUpgrader.UpgradeFlags.None);
            if(managed.shader==null||!string.Equals(managed.shader.name,expected,StringComparison.Ordinal)){
                throw new InvalidOperationException(
                    "The URP Material Upgrader did not convert "+managed.name+" to "+expected+
                    "; Shader="+(managed.shader!=null?managed.shader.name:"<missing>"));
            }

            Debug.Log("Omni: Built-in Material '"+managed.name+"' ("+before+
                ") was upgraded to URP ("+expected+") before the logarithmic conversion. "+
                "The original Material is unchanged.");
        }
    }
}
