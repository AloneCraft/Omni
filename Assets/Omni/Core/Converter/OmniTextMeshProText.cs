using System;
using System.Text.RegularExpressions;
using TMPro;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter{
    /// <summary>
    /// TextMesh Proの既定の文字（SDF方式のShaderLab Shader）を、同じ計算を持つ対数用のShaderへ替えるための入口です。
    /// 元のMaterialはUIの文字とも共有されるので書き換えず、呼び出し側が作る管理Materialの写しだけを替えます。
    /// 公式のURP用Graph（TMP_SDF-URP Unlit）は太字を描かず、半透明の文字がほとんど消えるので、経由しません。
    /// 利用者の取り込み先は決まっていないので、ShaderはUnityが配るGUIDで見分けます（名前や置き場所で推測しません）。
    /// </summary>
    public static class OmniTextMeshProText{
        // SSDは、同じ名前のShaderが2つの番号で見つかっています。
        private static readonly string[] s_MobileGuids={
            "fe393ace9b354375a9cb14cdbbc28be4", // TextMeshPro/Mobile/Distance Field（既定の文字）
            "c8d12adcee749c344b8117cf7c7eb912", // TextMeshPro/Mobile/Distance Field SSD
            "7e6f9b14414240e4e8628776f2ee17fd", // 同上（別の番号）
        };

        private static readonly string[] s_DesktopGuids={
            "68e6db2ebdc24f95958faec2be5558d6", // TextMeshPro/Distance Field
            "14eb328de4b8eb245bb7cea29e4ac00b", // TextMeshPro/Distance Field SSD
            "0561cd24dea50f14bba1a465ecf161d7", // 同上（別の番号）
        };

        // 1画素の大きさを、元から画面上の微分で求めるShader（SSD）です。
        private static readonly string[] s_ScreenDerivativeGuids={
            "c8d12adcee749c344b8117cf7c7eb912",
            "7e6f9b14414240e4e8628776f2ee17fd",
            "14eb328de4b8eb245bb7cea29e4ac00b",
            "0561cd24dea50f14bba1a465ecf161d7",
        };

        /// <summary>対数用の文字のShaderへ替えられるTextMesh ProのShaderならtrueを返します。</summary>
        public static bool IsSource(Shader shader)=>
            shader!=null&&IsSourcePath(AssetDatabase.GetAssetPath(shader));

        /// <summary>対数用の文字のShaderへ替えられるTextMesh ProのShaderのアセットパスならtrueを返します。</summary>
        public static bool IsSourcePath(string shaderPath){
            if(string.IsNullOrEmpty(shaderPath)){
                return false;
            }
            string guid=AssetDatabase.AssetPathToGUID(shaderPath);
            return Array.IndexOf(s_MobileGuids,guid)>=0||Array.IndexOf(s_DesktopGuids,guid)>=0;
        }

        /// <summary>対数用の文字のShaderのアセットパスです。</summary>
        public static string RadialShaderPath=>OmniProductPaths.Combine("Runtime/Sharders/RadialForwardText.shader");

        /// <summary>対数用の文字のShaderを返します。読めないかコンパイルできなければ、理由と一緒にfalseを返します。</summary>
        internal static bool TryGetRadialShader(out Shader shader,out string reason){
            shader=AssetDatabase.LoadAssetAtPath<Shader>(RadialShaderPath);
            bool usable=shader!=null&&shader.isSupported&&!ShaderUtil.ShaderHasError(shader);
            reason=usable?string.Empty:"Omni text Shader is unavailable: "+RadialShaderPath;
            if(!usable){
                shader=null;
            }
            return usable;
        }

        /// <summary>
        /// 写しを作って切り替えるMaterialならtrueです。利用者がShaderの代わりを登録していれば、そちらに従います。
        /// </summary>
        internal static bool UsesManagedCopy(Material material)=>
            material!=null&&IsSource(material.shader)&&
            !OmniRadialShaderSubstitutes.TryGetSubstitute(material.shader,out _,out string reason)&&
            string.IsNullOrEmpty(reason);

        /// <summary>
        /// 参照を差し替えてよい部品ならtrueです。文字のMaterialは、画面の文字（TextMeshProUGUI）とフォントの資産も
        /// 参照するので、3Dの文字の部品だけを差し替えます。文字以外のMaterialには制限をかけません。
        /// </summary>
        internal static bool MayReplace(UnityEngine.Object owner,Material from,Material to)=>
            !IsTextPair(from,to)||owner is Renderer||IsWorldText(owner);

        /// <summary>差し替えの片方が、TextMesh Proの文字のMaterialならtrueです。</summary>
        internal static bool IsTextPair(Material from,Material to)=>
            (from!=null&&IsSource(from.shader))||(to!=null&&IsSource(to.shader));

        /// <summary>自分でもMaterialの参照を持つ、3Dの文字の部品ならtrueです。</summary>
        internal static bool IsWorldText(UnityEngine.Object owner)=>owner is TextMeshPro||owner is TMP_SubMesh;

        private const string RendererClassId="23";
        private const string BehaviourClassId="114";
        private const string PrefabInstanceClassId="1001";

        private static readonly Regex s_Documents=new Regex(
            @"^--- !u!(\d+) &.*?(?=^--- !u!|\z)",RegexOptions.Multiline|RegexOptions.Singleline);
        // TextMeshPro.csとTMP_SubMesh.csのGUIDです。
        private static readonly Regex s_WorldTextScript=new Regex(
            @"m_Script: \{fileID: 11500000, guid: (9541d86e2fd84c1d9990edf0852d74ab|07994bfe8b0e4adb97d706de5dea48d5)");
        private static readonly Regex s_PrefabOverride=new Regex(
            @"- target:\s+\{fileID: (-?\d+),\s+guid: ([0-9a-f]{32}),.*?(?=^\s*- target:|^\s*m_RemovedComponents:|\z)",
            RegexOptions.Multiline|RegexOptions.Singleline);

        /// <summary>保存されたSceneやPrefabの文字列のうち、3Dの文字の部品が持つ参照だけを<paramref name="replace"/>で書き換えます。</summary>
        internal static string ReplaceWorldTextReferences(string yaml,Func<string,string> replace)=>
            s_Documents.Replace(yaml,match=>{
                string document=match.Value;
                switch(match.Groups[1].Value){
                    case RendererClassId:
                        return replace(document);
                    case BehaviourClassId:
                        return s_WorldTextScript.IsMatch(document)?replace(document):document;
                    case PrefabInstanceClassId:
                        return s_PrefabOverride.Replace(document,entry=>{
                            string replaced=replace(entry.Value);
                            return replaced!=entry.Value&&
                                IsWorldTextTarget(entry.Groups[2].Value,entry.Groups[1].Value)?replaced:entry.Value;
                        });
                    default:
                        return document;
                }
            });

        private static bool IsWorldTextTarget(string prefabGuid,string fileId){
            foreach(UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GUIDToAssetPath(prefabGuid))){
                if((asset is Renderer||IsWorldText(asset))&&
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset,out _,out long localId)&&
                    localId.ToString(System.Globalization.CultureInfo.InvariantCulture)==fileId){
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 対数用のShaderに替えた写しへ、元のShaderの種類を伝えます。値とKeywordは同じ名前なので、写すだけで済みます。
        /// </summary>
        internal static void MarkSourceKind(Material managed,Shader source){
            string guid=AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(source));
            SetKeyword(managed,"OMNI_TMP_MOBILE",Array.IndexOf(s_MobileGuids,guid)>=0);
            SetKeyword(managed,"OMNI_TMP_SCREEN_DERIVATIVES",Array.IndexOf(s_ScreenDerivativeGuids,guid)>=0);
            MatchHdrColors(managed,source);
        }

        // 以前のTextMesh Proは色に[HDR]を付けていて、Linearの描画でも値をそのままGPUへ渡します。
        // 対数用のShaderは今の版と同じく付けていないので、GPUへ渡る値が同じになるように直します。
        private static void MatchHdrColors(Material managed,Shader source){
            if(PlayerSettings.colorSpace!=ColorSpace.Linear){
                return;
            }
            for(int i=0;i<source.GetPropertyCount();i++){
                string name=source.GetPropertyName(i);
                if(source.GetPropertyType(i)==UnityEngine.Rendering.ShaderPropertyType.Color&&
                    (source.GetPropertyFlags(i)&UnityEngine.Rendering.ShaderPropertyFlags.HDR)!=0&&
                    managed.HasProperty(name)){
                    managed.SetColor(name,managed.GetColor(name).gamma);
                }
            }
        }

        private static void SetKeyword(Material material,string keyword,bool enabled){
            if(enabled){
                material.EnableKeyword(keyword);
            }else{
                material.DisableKeyword(keyword);
            }
        }
    }
}
