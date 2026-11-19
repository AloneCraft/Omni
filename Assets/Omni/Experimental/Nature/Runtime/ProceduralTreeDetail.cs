using UnityEngine;

namespace Omni.ProceduralTree{
    /// <summary>
    /// 細部を減らした木(遠くの木の軽い形)。パラメーターの写しを作り、細部の値だけを下げる。木の高さ・樹冠の広がり・色は変えない
    /// (近くの形から切り替えても、同じ木に見える)。
    /// detail = 1 でそのまま、0.5 で頂点が約 3 分の 1、0.25 で約 8 分の 1(撮影で測った目安)。
    /// 減らした分の葉の量は、小枝の板と葉の房を大きくして補う(遠くから見た葉の塊の濃さを保つ)。
    /// </summary>
    public static class ProceduralTreeDetail{
        /// <summary>細部を減らした写しを作る(呼んだ側が Object.Destroy する)。detail は 0.1〜1。</summary>
        public static ProceduralTreeSpecies Simplify(ProceduralTreeSpecies species,float detail){
            detail=Mathf.Clamp(detail,0.1f,1f);
            var copy=Object.Instantiate(species);
            copy.name=species.name+"_Detail"+Mathf.RoundToInt(detail*100);
            copy.hideFlags=HideFlags.DontSave;
            if(detail>=0.999f){return copy;}
            float grow=1/Mathf.Sqrt(detail);
            // 幹と枝の管の角と段
            copy.trunkSides=Mathf.Max(5,Mathf.RoundToInt(species.trunkSides*Mathf.Sqrt(detail)));
            copy.trunkSegments=Mathf.Max(4,Mathf.RoundToInt(species.trunkSegments*detail));
            copy.branchSides=Mathf.Max(3,Mathf.RoundToInt(species.branchSides*Mathf.Sqrt(detail)));
            copy.branchSegments=Mathf.Max(2,Mathf.RoundToInt(species.branchSegments*detail));
            // 針葉樹: 輪と輪の間の小枝・垂れる小枝・左右の小枝を減らし、板を大きく粗く並べる
            copy.branchesBetweenWhorls=Mathf.RoundToInt(species.branchesBetweenWhorls*detail);
            copy.hangingSprays=species.hangingSprays*detail;
            if(detail<0.5f){copy.sideSprayLength=0;}
            copy.sprayOverlap=Mathf.Min(1.5f,species.sprayOverlap*grow);
            copy.sprayLength=species.sprayLength*grow;
            copy.sprayHalfWidth=species.sprayHalfWidth*(detail<0.5f?1.6f:grow);
            // 広葉樹: 子の枝と葉の房を減らし、房を大きくする
            copy.childrenPerMeter=Mathf.Max(0.3f,species.childrenPerMeter*Mathf.Sqrt(detail));
            // 子の枝が減る分、枝 1 m あたりの房は減らしすぎない(detail を掛けると、ブナの 0.25 が枝ばかりに見えた)
            copy.leafClustersPerMeter=Mathf.Max(0.5f,species.leafClustersPerMeter*Mathf.Sqrt(detail));
            copy.leafClusterSize=species.leafClusterSize*grow;
            return copy;
        }
    }
}
