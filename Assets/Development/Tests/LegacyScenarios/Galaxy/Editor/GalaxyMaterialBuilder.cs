using System.Collections.Generic;
using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Galaxy.Editor{
    /// <summary>
    /// 天体・環・星空のマテリアルを生成します。
    /// <para>
    /// 天体のマテリアルはURP Litとして作り、<see cref="RadialMaterialConverter"/> で
    /// Radial版へ変換したものをシーンで使います。これはこのプロジェクトの既存シーン
    /// （CameraCombinationVerification / Scale）と同じ経路です。手書きの
    /// <c>Omni/RadialGlobalLit</c> を直接指定する方法も試しましたが、既存シーンが
    /// 実際に使っているのは変換で生成された <c>Omni/Radial/.../Lit</c> の方でした。
    /// 動いている構成に合わせます。
    /// </para>
    /// </summary>
    internal static class GalaxyMaterialBuilder{
        internal static readonly string MaterialFolder="Assets/Development/Tests/LegacyScenarios/Galaxy/Materials";
        internal const string SourceShaderName="Universal Render Pipeline/Lit";
        internal const string SkyboxShaderName="Skybox/Panoramic";

        internal static readonly string RingMaterialPath=MaterialFolder+"/GalaxyRing.mat";
        internal static readonly string StarfieldMaterialPath=MaterialFolder+"/GalaxyStars.mat";

        internal static void RebuildAndSave(){
            BuildAll();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Galaxy] マテリアルを生成しました。");
        }

        /// <summary>
        /// 全天体・環・星空のマテリアルを生成します。
        /// </summary>
        /// <returns>天体キーからマテリアルを引ける辞書。</returns>
        internal static Dictionary<string,Material> BuildAll(){
            GalaxyAssetUtility.EnsureFolder(MaterialFolder);

            var result=new Dictionary<string,Material>();
            for(int i=0;i<GalaxyPresentationCatalog.Bodies.Length;i++){
                GalaxyBodyPresentation info=GalaxyPresentationCatalog.Bodies[i];
                result[info.Key]=ToRadial(BuildBodyMaterial(in info));
            }

            Material ring=ToRadial(BuildRingMaterial());
            if(ring!=null){
                result["__Ring"]=ring;
            }

            BuildStarfieldMaterial();
            AssetDatabase.SaveAssets();
            return result;
        }

        /// <summary>
        /// URP LitのマテリアルをRadial版へ変換し、変換後のマテリアルを返します。
        /// <para>
        /// 安全域の外に置かれる天体は、<c>_RadialGlobal_UseRadialTransform</c> を持つ
        /// マテリアルでなければ描画側で恒久的に非表示にされます。変換の失敗を
        /// 黙って見逃さないよう、変換できなければ例外にします。
        /// </para>
        /// </summary>
        /// <param name="source">変換元のURP Litマテリアル。</param>
        private static Material ToRadial(Material source){
            if(source==null){
                return null;
            }

            Material converted=RadialMaterialConverter.ConvertMaterial(source);
            if(converted==null){
                throw new System.InvalidOperationException(
                    $"Radialマテリアルへの変換に失敗しました: {AssetDatabase.GetAssetPath(source)}");
            }

            if(!converted.HasProperty("_RadialGlobal_UseRadialTransform")){
                throw new System.InvalidOperationException(
                    $"変換後のマテリアルに_RadialGlobal_UseRadialTransformがありません: {AssetDatabase.GetAssetPath(converted)}");
            }

            EditorUtility.SetDirty(converted);
            return converted;
        }

        /// <summary>
        /// 天体1つ分のマテリアルを作ります。太陽と地球は自己発光を有効にします。
        /// </summary>
        /// <param name="info">カタログ上の天体情報。</param>
        private static Material BuildBodyMaterial(in GalaxyBodyPresentation info){
            string path=$"{MaterialFolder}/Galaxy{info.Key}.mat";
            Material material=LoadOrCreate(path,SourceShaderName);

            Texture2D albedo=AssetDatabase.LoadAssetAtPath<Texture2D>(info.AlbedoTexturePath);
            if(albedo==null){
                Debug.LogWarning($"[Galaxy] {info.Key} のアルベドテクスチャが見つかりません: {info.AlbedoTexturePath}");
            }

            material.SetTexture("_BaseMap",albedo);
            material.SetColor("_BaseColor",Color.white);
            material.SetFloat("_Metallic",0.0f);

            // 天体表面はざらついた岩石・ガスなので、鏡面反射を抑えた方が自然に見えます。
            material.SetFloat("_Smoothness",0.05f);

            if(!string.IsNullOrEmpty(info.EmissionTexturePath)&&info.EmissionHdrIntensity>0.0f){
                Texture2D emission=AssetDatabase.LoadAssetAtPath<Texture2D>(info.EmissionTexturePath);
                material.SetTexture("_EmissionMap",emission);
                material.SetColor("_EmissionColor",Color.white*info.EmissionHdrIntensity);

                // shader_feature_local なので、キーワードを立てないと発光しません。
                material.EnableKeyword("_EMISSION");
                material.globalIlluminationFlags=MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }else{
                material.SetColor("_EmissionColor",Color.black);
                material.DisableKeyword("_EMISSION");
                material.globalIlluminationFlags=MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            }

            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>
        /// 土星の環のマテリアルを作ります。
        /// <para>
        /// RadialGlobalLit は不透明とアルファカットアウトにしか対応していないため、
        /// 半透明ブレンドではなくカットアウトで抜きます。環はバンド構造なので
        /// カットアウトでも成立します（境界のソフトさは失われます）。
        /// </para>
        /// </summary>
        private static Material BuildRingMaterial(){
            Material material=LoadOrCreate(RingMaterialPath,SourceShaderName);
            Texture2D ringTexture=AssetDatabase.LoadAssetAtPath<Texture2D>(GalaxyPresentationCatalog.SaturnRingTexturePath);
            material.SetTexture("_BaseMap",ringTexture);
            material.SetColor("_BaseColor",Color.white);
            material.SetFloat("_Metallic",0.0f);
            material.SetFloat("_Smoothness",0.1f);
            material.SetFloat("_Cutoff",0.15f);
            material.SetFloat("_AlphaClip",1.0f);
            material.EnableKeyword("_ALPHATEST_ON");

            // 環は薄い板なので、裏からも見えるよう両面描画にします
            // （メッシュ側でも両面ジオメトリを持たせて二重に保険をかけています）。
            material.SetFloat("_Cull",(float)UnityEngine.Rendering.CullMode.Off);
            material.renderQueue=(int)UnityEngine.Rendering.RenderQueue.AlphaTest;
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>
        /// 星空スカイボックスのマテリアルを作ります。
        /// <para>
        /// スカイボックスは視線方向だけで描かれるため、頂点ワープとは無関係です
        /// （メッシュ球の星空にするとRadial変換の対象になり、余計なリスクを負います）。
        /// </para>
        /// </summary>
        private static Material BuildStarfieldMaterial(){
            Material material=LoadOrCreate(StarfieldMaterialPath,SkyboxShaderName);
            Texture2D starfield=AssetDatabase.LoadAssetAtPath<Texture2D>(GalaxyPresentationCatalog.StarfieldTexturePath);
            material.SetTexture("_MainTex",starfield);
            material.SetFloat("_Mapping",1.0f);
            material.SetFloat("_ImageType",0.0f);
            material.SetFloat("_Exposure",0.85f);
            material.SetColor("_Tint",new Color(0.5f,0.5f,0.5f,1.0f));
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>
        /// マテリアルを読み込み、無ければ作成します。既存があればシェーダーだけ合わせて再利用し、
        /// GUIDを保ちます（シーンやプレハブからの参照を切らないため）。
        /// </summary>
        /// <param name="path">アセットパス。</param>
        /// <param name="shaderName">使用するシェーダー名。</param>
        private static Material LoadOrCreate(string path,string shaderName){
            Shader shader=Shader.Find(shaderName);
            if(shader==null){
                throw new System.InvalidOperationException($"シェーダーが見つかりません: {shaderName}");
            }

            Material existing=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(existing!=null){
                if(existing.shader!=shader){
                    existing.shader=shader;
                }

                return existing;
            }

            var material=new Material(shader);
            AssetDatabase.CreateAsset(material,path);
            return material;
        }
    }
}
