using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Asteria.Editor{
    /// <summary>
    /// キットのカタログ（AsteriaKitCatalog）と共通の材質を作る。kit.json と取り込み済みの FBX から、型ごとの変種と LOD ごとのメッシュを集める。
    /// マスター（AsteriaKitCatalog.asset）は全部を採用し、ティアの採用結果は別の一時資産（<see cref="TierCatalogPath"/>）へ作る。
    /// </summary>
    public static class AsteriaKitCatalogBuilder{
        public const string CatalogPath=AsteriaKitImport.Folder+"/AsteriaKitCatalog.asset";
        public const string MaterialPath=AsteriaKitImport.Folder+"/AsteriaKitTrim.mat";
        /// <summary>ビルドの間だけ存在する、ティアの採用結果。</summary>
        public const string TierCatalogPath=AsteriaKitImport.Folder+"/AsteriaKitCatalog.Tier.asset";
        private const string ShaderName="Omni/Asteria/AsteriaStructure";
        /// <summary>
        /// 材質のベースカラーの倍率（_AsteriaStructureColor）。トリムシートは見えている明るさ（拡散の反射率）そのもので描く（build_kit.py の BAND_TARGET が帯ごとの平均を
        /// 都市の基本の壁に揃えた値へ較正する）ので 1。Blender の look-dev（lookdev.py）と Unity が同じ明るさで読める。世代の素材の明るさは外装の頂点の Tag で別に掛かり、
        /// 縁などの飽和はシェーダーの上限（AsteriaKitFacadeAlbedoCap）が抑える。
        /// </summary>
        public const float AlbedoGain=1f;

        [MenuItem("Omni/Asteria/Kit/Rebuild Catalog")]
        public static void RebuildMenu(){
            AsteriaKitCatalog catalog=BuildMaster();
            Debug.Log("[Asteriaキット] カタログを作りました: 型 "+catalog.Types.Count+"、変種 "+TotalVariants(catalog)+"。");
        }

        private static int TotalVariants(AsteriaKitCatalog catalog){
            int n=0;
            foreach(AsteriaKitCatalog.TypeEntry type in catalog.Types){n+=type.Variants.Count;}
            return n;
        }

        /// <summary>共通の材質（AsteriaStructure の移民船の種別 = 3 と同じ、ベースカラー・ORM・発光のテクスチャ）。無ければ作り、あれば参照を直す。</summary>
        public static Material EnsureMaterial(){
            Shader shader=Shader.Find(ShaderName);
            if(shader==null){throw new InvalidOperationException("シェーダー "+ShaderName+" が見つかりません。");}
            var material=AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            bool created=material==null;
            if(created){material=new Material(shader){name="AsteriaKitTrim"};}
            material.shader=shader;
            // 種別 3（移民船と同じテクスチャの経路）。y = 1 は UV をそのまま使う（移民船は 0。タイルは UV 1 = 8 m）。キットの UV はトリムシート上の座標。
            material.SetVector("_AsteriaStructure",new Vector4(3f,1f,0f,4f));
            material.SetVector("_AsteriaStructureColor",new Vector4(AlbedoGain,AlbedoGain,AlbedoGain,1f));
            material.SetTexture("_ShipBaseMap",Require<Texture2D>(AsteriaKitImport.TexturesFolder+"/T_AsteriaTrim_BaseColor.png"));
            material.SetTexture("_ShipOrmMap",Require<Texture2D>(AsteriaKitImport.TexturesFolder+"/T_AsteriaTrim_ORM.png"));
            material.SetTexture("_ShipEmissionMap",Require<Texture2D>(AsteriaKitImport.TexturesFolder+"/T_AsteriaTrim_Emission.png"));
            material.SetTexture("_ShipNormalMap",Require<Texture2D>(AsteriaKitImport.TexturesFolder+"/T_AsteriaTrim_Normal.png"));
            if(created){AssetDatabase.CreateAsset(material,MaterialPath);}
            else{EditorUtility.SetDirty(material);}
            return material;
        }

        private static T Require<T>(string path) where T:UnityEngine.Object{
            var asset=AssetDatabase.LoadAssetAtPath<T>(path);
            if(asset==null){throw new InvalidOperationException("キットの資産を読めません: "+path+"（取り込みが終わっていない可能性があります）");}
            return asset;
        }

        /// <summary>マスターのカタログ（全変種・全 LOD）を作り直して保存する。</summary>
        public static AsteriaKitCatalog BuildMaster(){
            AsteriaKitManifest manifest=AsteriaKitManifest.Load();
            Material material=EnsureMaterial();
            var catalog=AssetDatabase.LoadAssetAtPath<AsteriaKitCatalog>(CatalogPath);
            bool created=catalog==null;
            if(created){catalog=ScriptableObject.CreateInstance<AsteriaKitCatalog>();}
            catalog.Tier=AsteriaQualityBudget.TwoGigabytes.Id;
            catalog.Material=material;
            catalog.NormalMap=Require<Texture2D>(AsteriaKitImport.TexturesFolder+"/T_AsteriaTrim_Normal.png");
            catalog.Types=new List<AsteriaKitCatalog.TypeEntry>();
            foreach(AsteriaKitManifest.TypeEntry type in manifest.types){
                var entry=new AsteriaKitCatalog.TypeEntry{Type=type.type,Placement=type.placement,MasterVariants=type.variants.Count};
                var ordered=new List<AsteriaKitManifest.Variant>(type.variants);
                ordered.Sort((a,b)=>a.variant.CompareTo(b.variant));
                for(int i=0;i<ordered.Count;i++){
                    if(ordered[i].variant!=i){throw new InvalidOperationException("kit.json の変種の番号が 0 から連続していません: "+type.type);}
                    entry.Variants.Add(LoadVariant(type,ordered[i]));
                }
                catalog.Types.Add(entry);
            }
            if(created){AssetDatabase.CreateAsset(catalog,CatalogPath);}
            else{EditorUtility.SetDirty(catalog);}
            AssetDatabase.SaveAssets();
            return catalog;
        }

        private static AsteriaKitCatalog.Variant LoadVariant(AsteriaKitManifest.TypeEntry type,AsteriaKitManifest.Variant variant){
            var result=new AsteriaKitCatalog.Variant{Index=variant.variant};
            if(type.placement==AsteriaKitCatalog.FacadePlacement){
                // 建物: Unity が grammar の箱へ実寸に外装を敷く（メッシュは作者の確認用で、カタログへ入れない）。様式は kit.json の facade。
                AsteriaKitManifest.Facade f=variant.facade;
                if(f==null){throw new InvalidOperationException("kit.json に facade がありません: "+type.type+" V"+variant.variant);}
                result.Style=new AsteriaKitCatalog.FacadeStyle{Wall=f.wall,Top=f.top,TopFloors=f.topFloors,Plinth=f.plinth,Roof=f.roof};
                return result;
            }
            if(type.placement!=AsteriaKitCatalog.InstancePlacement){throw new InvalidOperationException("kit.json の placement が不明です: "+type.type+"（"+type.placement+"）");}
            if(variant.refSize==null||variant.refSize.Length!=3){throw new InvalidOperationException("kit.json に refSize がありません: "+type.type+" V"+variant.variant);}
            result.RefSize=new Vector3(variant.refSize[0],variant.refSize[1],variant.refSize[2]);
            string path=AsteriaKitImport.Folder+"/"+variant.file;
            UnityEngine.Object[] all=AssetDatabase.LoadAllAssetsAtPath(path);
            if(all==null||all.Length==0){throw new InvalidOperationException("FBX を読めません: "+path);}
            string baseName=System.IO.Path.GetFileNameWithoutExtension(path);
            for(int lod=0;lod<=AsteriaQualityBudget.LastLod;lod++){
                string meshName=baseName+"_LOD"+lod;
                foreach(UnityEngine.Object asset in all){
                    if(asset is Mesh mesh&&mesh.name==meshName){result.Lods[lod]=mesh;break;}
                }
                if(result.Lods[lod]==null){throw new InvalidOperationException("FBX にメッシュ "+meshName+" がありません: "+path);}
            }
            return result;
        }

        /// <summary>
        /// ティアの採用結果を一時資産へ作る（先頭の AdoptedVariants 個の変種、FirstLod 以降の LOD）。マスターのカタログは変えない。
        /// 古い一時資産が残っていれば作り直す。
        /// </summary>
        public static AsteriaKitCatalog CreateTierCatalog(AsteriaQualityBudget tier){
            var master=AssetDatabase.LoadAssetAtPath<AsteriaKitCatalog>(CatalogPath);
            if(master==null){master=BuildMaster();}
            if(AssetDatabase.LoadAssetAtPath<AsteriaKitCatalog>(TierCatalogPath)!=null){AssetDatabase.DeleteAsset(TierCatalogPath);}
            AsteriaKitCatalog copy=Adopt(master,tier);
            copy.IsBuildTier=true;
            AssetDatabase.CreateAsset(copy,TierCatalogPath);
            AssetDatabase.SaveAssets();
            return copy;
        }

        /// <summary>ティアの採用結果（メモリ上の複製）。資産は作らない。テストも使う。</summary>
        public static AsteriaKitCatalog Adopt(AsteriaKitCatalog master,AsteriaQualityBudget tier){
            var copy=ScriptableObject.CreateInstance<AsteriaKitCatalog>();
            copy.name="AsteriaKitCatalog.Tier";
            copy.Tier=tier.Id;
            copy.Material=master.Material;
            copy.NormalMap=tier.TrimSheets>=1?master.NormalMap:null;
            foreach(AsteriaKitCatalog.TypeEntry type in master.Types){
                var entry=new AsteriaKitCatalog.TypeEntry{Type=type.Type,Placement=type.Placement,MasterVariants=type.MasterVariants};
                int adopted=tier.AdoptedVariants(type.Variants.Count);
                for(int i=0;i<adopted;i++){
                    var variant=new AsteriaKitCatalog.Variant{Index=type.Variants[i].Index,Style=type.Variants[i].Style,RefSize=type.Variants[i].RefSize};
                    for(int lod=0;lod<=AsteriaQualityBudget.LastLod;lod++){
                        variant.Lods[lod]=tier.AdoptsLod(lod)?type.Variants[i].Lods[lod]:null;
                    }
                    entry.Variants.Add(variant);
                }
                copy.Types.Add(entry);
            }
            return copy;
        }
    }
}
