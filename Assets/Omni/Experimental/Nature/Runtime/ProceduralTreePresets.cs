using System;
using UnityEngine;

namespace Omni.ProceduralTree{
    /// <summary>アルプスの山のふもとの木の、既定の値(推測を含む初期値。撮影で実物と比べて直す)。</summary>
    public enum ProceduralTreePreset{
        /// <summary>ドイツトウヒ(Picea abies)。</summary>
        Spruce,
        /// <summary>ヨーロッパカラマツ(Larix decidua)。</summary>
        Larch,
        /// <summary>ヨーロッパブナ(Fagus sylvatica)。</summary>
        Beech,
        /// <summary>シダレカンバ(白樺、Betula pendula)。</summary>
        Birch,
        /// <summary>セイヨウカジカエデ(Acer pseudoplatanus)。</summary>
        Maple,
    }

    public static class ProceduralTreePresets{
        /// <summary>species の値を、既定の値(トウヒ)に戻してから preset の値にする。shader の参照は残す。</summary>
        public static void Apply(ProceduralTreeSpecies species,ProceduralTreePreset preset){
            if(species==null){throw new ArgumentNullException(nameof(species));}
            Shader shader=species.shader;
            var defaults=ScriptableObject.CreateInstance<ProceduralTreeSpecies>();
            try{JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(defaults),species);}
            finally{UnityEngine.Object.DestroyImmediate(defaults);}
            species.shader=shader;
            switch(preset){
                case ProceduralTreePreset.Larch:
                    species.height=25;species.trunkBaseRadius=0.3f;
                    species.leafStyle=ProceduralLeafStyle.LarchTuft;species.barkStyle=ProceduralBarkStyle.Furrowed;
                    species.barkColor=new Color(0.36f,0.22f,0.16f);species.barkSecondColor=new Color(0.15f,0.08f,0.06f);
                    species.crownBase=0.25f;species.whorlSpacing=0.6f;species.branchesPerWhorl=4;species.branchesBetweenWhorls=2;
                    species.branchAngle=95;species.topBranchAngle=60;species.bottomBranchLength=3.2f;species.crownShape=1.1f;
                    species.branchDroop=0.35f;species.branchTipUp=0.25f;species.branchRadiusRatio=0.1f;
                    species.sprayLength=0.8f;species.sprayHalfWidth=0.5f;species.sprayOverlap=0.55f;
                    species.sideSprayLength=0.8f;species.hangingSprays=0.8f;species.hangingLength=1.0f;
                    species.needleColor=new Color(0.25f,0.38f,0.12f);species.needleTipColor=new Color(0.38f,0.5f,0.18f);species.needleDensity=1.3f;
                    break;
                case ProceduralTreePreset.Beech:
                    Broadleaf(species);
                    species.height=28;species.trunkBaseRadius=0.45f;species.rootFlare=1.3f;
                    species.leafStyle=ProceduralLeafStyle.Elliptic;species.barkStyle=ProceduralBarkStyle.Smooth;
                    species.barkColor=new Color(0.48f,0.47f,0.44f);species.barkSecondColor=new Color(0.3f,0.3f,0.28f);
                    species.needleColor=new Color(0.12f,0.22f,0.06f);species.needleTipColor=new Color(0.3f,0.42f,0.1f);
                    // 樹冠は幅が広く低くまで(ふもとの森の外のブナ)
                    species.forkHeight=0.3f;species.leaders=3;species.leaderAngle=28;species.lowerBranches=4;
                    species.branchLevels=3;species.childrenPerMeter=1.6f;species.childAngle=45;species.childLengthRatio=0.65f;
                    species.branchUpCurve=0.3f;species.twigDroop=0.15f;species.crownWidth=17;
                    species.leafClusterSize=0.9f;species.leafClustersPerMeter=4f;
                    break;
                case ProceduralTreePreset.Birch:
                    Broadleaf(species);
                    species.height=20;species.trunkBaseRadius=0.2f;species.rootFlare=1.2f;
                    species.leafStyle=ProceduralLeafStyle.Serrate;species.barkStyle=ProceduralBarkStyle.Birch;
                    species.barkColor=new Color(0.85f,0.84f,0.8f);species.barkSecondColor=new Color(0.08f,0.08f,0.08f);
                    species.needleColor=new Color(0.18f,0.3f,0.08f);species.needleTipColor=new Color(0.35f,0.48f,0.14f);
                    // 白樺: 幹が頂まで通り(主枝 1 本)、そこから多くの枝が斜め上へ出て、細い枝が長く垂れる
                    species.forkHeight=0.25f;species.leaders=1;species.leaderAngle=5;species.lowerBranches=0;
                    species.branchLevels=3;species.childrenPerMeter=3.0f;species.childAngle=55;species.childLengthRatio=0.55f;
                    species.branchUpCurve=0.15f;species.twigDroop=0.9f;species.crownWidth=9;
                    species.leafClusterSize=0.55f;species.leafClustersPerMeter=6f;
                    break;
                case ProceduralTreePreset.Maple:
                    Broadleaf(species);
                    species.height=25;species.trunkBaseRadius=0.38f;
                    species.leafStyle=ProceduralLeafStyle.Palmate;species.barkStyle=ProceduralBarkStyle.Plated;
                    species.barkColor=new Color(0.42f,0.4f,0.36f);species.barkSecondColor=new Color(0.25f,0.22f,0.19f);
                    species.needleColor=new Color(0.1f,0.2f,0.06f);species.needleTipColor=new Color(0.25f,0.38f,0.1f);
                    species.forkHeight=0.35f;species.leaders=4;species.leaderAngle=30;species.lowerBranches=2;
                    species.branchLevels=3;species.childrenPerMeter=1.2f;species.childAngle=40;species.childLengthRatio=0.62f;
                    species.branchUpCurve=0.35f;species.twigDroop=0.1f;species.crownWidth=15;
                    species.leafClusterSize=0.9f;species.leafClustersPerMeter=3f;
                    break;
            }
        }

        private static void Broadleaf(ProceduralTreeSpecies species){
            species.form=ProceduralTreeForm.Broadleaf;
            species.trunkBend=0.02f;species.trunkSides=10;species.trunkSegments=12;
            // 広葉樹の葉は針より大きく揺れる
            species.branchSway=0.05f;species.sprayFlutter=0.03f;species.flutterFrequency=5f;
        }
    }
}
