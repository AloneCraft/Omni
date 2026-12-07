using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// Blender 製の都市キットの採用結果（DevelopmentDocs/Plans/AsteriaBlenderKit.md）。建物の型ごとに、採用した変種と、その外装の様式（建物）またはメッシュ（リング・スパイア）、共通の材質を持つ。
    /// 資産 AsteriaKitCatalog.asset はマスター（全変種）を持ち、City が参照する。ビルドでは容量ティアに合わせた採用結果の複製（AsteriaKitTierScope）が preloaded assets に入り、
    /// 読み込まれると <see cref="Current"/> になる（マスターより優先）。採用しなかった変種のメッシュはどこからも参照されないのでビルドに入らない。
    /// </summary>
    [CreateAssetMenu(fileName="AsteriaKitCatalog",menuName="Omni Development/Asteria/Kit Catalog")]
    public sealed class AsteriaKitCatalog:ScriptableObject{
        public const string FacadePlacement="facade",InstancePlacement="instance";

        /// <summary>外装の様式（kit.json の facade。帯の番号は <see cref="AsteriaKitFacade.Band"/>）。</summary>
        [Serializable]
        public struct FacadeStyle{
            public int Wall,Top,TopFloors,Plinth,Roof;
        }

        [Serializable]
        public sealed class Variant{
            /// <summary>マスターの中の変種の番号。</summary>
            public int Index;
            /// <summary>placement が facade の型の外装の様式。</summary>
            public FacadeStyle Style;
            /// <summary>placement が instance の型の、拡大の基準の寸法（kit.json の refSize。x = 接線 / 東、y = 上 / 厚さ、z = 幅 / 北）。実物の寸法 ÷ これ が各軸の倍率。</summary>
            public Vector3 RefSize;
            /// <summary>placement が instance の型の LOD0〜2 のメッシュ。採用しない LOD は null。facade の型は持たない（メッシュは作者の確認用で、ビルドに入れない）。</summary>
            public Mesh[] Lods=new Mesh[AsteriaQualityBudget.LastLod+1];
        }

        [Serializable]
        public sealed class TypeEntry{
            /// <summary>建物の型（キットでの名前。Tower・Slab・RingBay など）。</summary>
            public string Type;
            /// <summary>facade（Unity が grammar の箱へ実寸に外装を敷く）か instance（メッシュを一様に拡大して置く）。</summary>
            public string Placement=FacadePlacement;
            /// <summary>マスターの変種の数（ティアに依らない。変種の選択の分母）。</summary>
            public int MasterVariants;
            /// <summary>採用した変種。Index が 0 から連続する先頭の部分。</summary>
            public List<Variant> Variants=new List<Variant>();
        }

        /// <summary>採用したティアの識別子（マスターは "2gb"）。</summary>
        public string Tier="2gb";
        /// <summary>true ならビルドのティアの採用結果（読み込まれると <see cref="Current"/> になる）。マスターは false。</summary>
        public bool IsBuildTier;
        public Material Material;
        /// <summary>トリムシートの法線マップ（AsteriaStructure は読まないが、キットの一部として採用に含める。以後の材質が使う）。</summary>
        public Texture2D NormalMap;
        public List<TypeEntry> Types=new List<TypeEntry>();

        private static AsteriaKitCatalog s_Current;
        /// <summary>プレイ中・Player で使う採用結果。ビルドのティアの複製が読み込まれていればそれ、無ければ null（City の参照するマスターを使う）。</summary>
        public static AsteriaKitCatalog Current=>s_Current;

        private void OnEnable(){
            if(this.IsBuildTier){s_Current=this;}
        }

        private void OnDisable(){
            if(s_Current==this){s_Current=null;}
        }

        public TypeEntry Find(string type){
            foreach(TypeEntry entry in this.Types){
                if(entry.Type==type){return entry;}
            }
            return null;
        }

        /// <summary>
        /// instance の変種の、LOD の希望 preferred 以上で最初に採用している LOD のメッシュ（LOD0 が細かい。採用していなければ粗い側へ）。無ければ null。
        /// 採用範囲はティア（web は LOD1〜2）で変わるので、希望の LOD が無いときは使える中でいちばん細かい LOD を返す。
        /// </summary>
        public static Mesh PickLod(Variant variant,int preferred){
            if(variant==null){return null;}
            for(int lod=Mathf.Clamp(preferred,0,AsteriaQualityBudget.LastLod);lod<=AsteriaQualityBudget.LastLod;lod++){
                if(variant.Lods[lod]!=null){return variant.Lods[lod];}
            }
            for(int lod=Mathf.Clamp(preferred,0,AsteriaQualityBudget.LastLod)-1;lod>=0;lod--){
                if(variant.Lods[lod]!=null){return variant.Lods[lod];}
            }
            return null;
        }

        /// <summary>
        /// 建物の鍵に対する変種を返す。マスターの変種の番号は鍵だけで決まり（AsteriaQualityBudget.MasterVariant）、採用した変種への写像だけがティアで変わる。
        /// 型が無い・採用した変種が無いときは false。
        /// </summary>
        public bool TryResolve(string type,uint buildingKey,out Variant variant){
            variant=null;
            TypeEntry entry=this.Find(type);
            if(entry==null||entry.MasterVariants<=0||entry.Variants.Count==0){return false;}
            int master=AsteriaQualityBudget.MasterVariant(buildingKey,entry.MasterVariants);
            variant=entry.Variants[master%entry.Variants.Count];
            return true;
        }
    }
}
