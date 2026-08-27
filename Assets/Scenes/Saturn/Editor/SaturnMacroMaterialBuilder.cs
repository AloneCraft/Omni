using System;
using Omni.Localization;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Saturn.Editor{
    /// <summary>
    /// SaturnデモのMacro本体・Macroリング用マテリアルを生成します。
    /// <para>
    /// ここで作るのはBRG用ではなく、常に表示するMacroリングの診断ビジュアルです。
    /// Meso粒子は専用DOTS Instancing shaderを使うため、このURP Lit材質へ依存しません。
    /// </para>
    /// </summary>
    internal static class SaturnMacroMaterialBuilder{
        internal const string MaterialFolder=SaturnAssetUtility.RootFolder+"/Materials";
        internal const string BodyMaterialPath=MaterialFolder+"/SaturnBody.mat";
        internal const string MacroRingMaterialPath=MaterialFolder+"/SaturnMacroRing.mat";
        private const string LitShaderName="Universal Render Pipeline/Lit";

        /// <summary>
        /// Saturnシーンが参照するMacroマテリアルを生成します。
        /// </summary>
        /// <param name="bodyMaterial">土星本体用マテリアル。</param>
        /// <param name="ringMaterial">Macroリング用マテリアル。</param>
        internal static void BuildAll(out Material bodyMaterial,out Material ringMaterial){
            SaturnAssetUtility.EnsureFolder(MaterialFolder);
            bodyMaterial=LoadOrCreate(BodyMaterialPath,out bool bodyCreated);
            ringMaterial=LoadOrCreate(MacroRingMaterialPath,out bool ringCreated);

            if(bodyCreated){
                ConfigureBody(bodyMaterial);
            }

            if(ringCreated){
                ConfigureRing(ringMaterial);
            }

            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// URP LitのMaterialを読み込み、なければ作成します。既存は置換せずGUIDを維持します。
        /// </summary>
        /// <param name="assetPath">保存するMaterial Assetパス。</param>
        /// <param name="wasCreated">今回新規作成した場合はtrue。</param>
        /// <returns>既存または新規のURP Lit Material。</returns>
        private static Material LoadOrCreate(string assetPath,out bool wasCreated){
            Shader shader=Shader.Find(LitShaderName);
            if(shader==null){
                throw new InvalidOperationException(OmniL10n.Tr("The URP Lit shader was not found: {0}",LitShaderName));
            }

            Material material=AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if(material==null){
                material=new Material(shader){name=System.IO.Path.GetFileNameWithoutExtension(assetPath)};
                AssetDatabase.CreateAsset(material,assetPath);
                wasCreated=true;
                return material;
            }

            wasCreated=false;
            return material;
        }

        /// <summary>土星本体を落ち着いたガス惑星色へ設定します。</summary>
        private static void ConfigureBody(Material material){
            material.SetColor("_BaseColor",new Color(0.63f,0.43f,0.22f,1.0f));
            material.SetFloat("_Metallic",0.0f);
            material.SetFloat("_Smoothness",0.24f);
            material.SetColor("_EmissionColor",Color.black);
            material.DisableKeyword("_EMISSION");
            material.globalIlluminationFlags=MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            material.SetFloat("_Cull",(float)CullMode.Back);
            EditorUtility.SetDirty(material);
        }

        /// <summary>両面ジオメトリのMacroリングを見分けやすい薄い砂色へ設定します。</summary>
        private static void ConfigureRing(Material material){
            material.SetColor("_BaseColor",new Color(0.80f,0.71f,0.54f,1.0f));
            material.SetFloat("_Metallic",0.0f);
            material.SetFloat("_Smoothness",0.12f);
            material.SetColor("_EmissionColor",new Color(0.02f,0.016f,0.008f,1.0f));
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags=MaterialGlobalIlluminationFlags.RealtimeEmissive;
            material.SetFloat("_Cull",(float)CullMode.Off);
            material.renderQueue=(int)RenderQueue.Geometry;
            EditorUtility.SetDirty(material);
        }
    }
}
