using UnityEngine;

namespace Omni.ProceduralTree{
    /// <summary>木の形の作り方。</summary>
    public enum ProceduralTreeForm{
        /// <summary>針葉樹の形: 幹が頂まで通り、枝が輪で出る(トウヒ、カラマツ)。</summary>
        Conifer,
        /// <summary>広葉樹の形: 幹が途中で数本に分かれ、枝が枝を出す(ブナ、白樺、カエデ)。</summary>
        Broadleaf,
    }

    /// <summary>葉の絵の種類。</summary>
    public enum ProceduralLeafStyle{
        /// <summary>トウヒ: 針の並んだ小枝。</summary>
        SpruceSpray,
        /// <summary>カラマツ: 短い針が束で出る房。</summary>
        LarchTuft,
        /// <summary>ブナ: 小さな楕円の葉。</summary>
        Elliptic,
        /// <summary>白樺: 小さな三角で縁がぎざぎざの葉。</summary>
        Serrate,
        /// <summary>カエデ: 手のひら形の葉。</summary>
        Palmate,
    }

    /// <summary>樹皮の絵の種類。</summary>
    public enum ProceduralBarkStyle{
        /// <summary>鱗のような板(トウヒ)。</summary>
        Scaly,
        /// <summary>深い縦の溝(カラマツ)。</summary>
        Furrowed,
        /// <summary>なめらか(ブナ)。</summary>
        Smooth,
        /// <summary>白に黒い横の皮目(白樺)。</summary>
        Birch,
        /// <summary>剥がれる板(カエデ)。</summary>
        Plated,
    }

    /// <summary>
    /// 手続きの木の種類(パラメーターだけ。メッシュは持たない)。プロジェクトウィンドウの右クリック → Create → Omni Development → Procedural Tree で作る。
    /// 同じパラメーターと同じ種(<see cref="ProceduralTreeGenerator.Generate"/> の seed)からは、いつも同じ木ができる。
    /// 既定の値はトウヒ(ドイツトウヒ。アルプスの森で一番多い針葉樹)。長さは m、角度は度。
    /// </summary>
    // 開発用(Assets/Omni/Development は配布に入らない)。製品の「Omni」と分けて「Omni Development」に出す。
    [CreateAssetMenu(menuName="Omni Development/Procedural Tree",fileName="ProceduralTree",order=300)]
    public sealed class ProceduralTreeSpecies:ScriptableObject{
        [Header("形")]
        [Tooltip("針葉樹の形(幹が頂まで通る)か、広葉樹の形(幹が分かれる)か")] public ProceduralTreeForm form=ProceduralTreeForm.Conifer;
        public ProceduralLeafStyle leafStyle=ProceduralLeafStyle.SpruceSpray;
        public ProceduralBarkStyle barkStyle=ProceduralBarkStyle.Scaly;

        [Header("幹")]
        [Tooltip("木の高さ(m)")] [Min(1)] public float height=24f;
        [Tooltip("根元の幹の半径(m)")] [Min(0.01f)] public float trunkBaseRadius=0.32f;
        [Tooltip("頂の幹の半径(m)")] [Min(0.001f)] public float trunkTopRadius=0.015f;
        [Tooltip("根元の張り出し(根元の半径に掛ける倍率。地面から高さ 1 m までで細る)")] [Min(1)] public float rootFlare=1.5f;
        [Tooltip("幹の曲がり(高さに対する横ずれの割合)")] [Range(0,0.1f)] public float trunkBend=0.015f;
        [Tooltip("幹の断面の角の数")] [Range(4,16)] public int trunkSides=9;
        [Tooltip("幹の高さ方向の段の数")] [Range(4,48)] public int trunkSegments=20;

        [Header("枝(1 次)")]
        [Tooltip("枝が出始める高さ(木の高さに対する割合)")] [Range(0,0.8f)] public float crownBase=0.1f;
        [Tooltip("枝の輪の高さの間隔(m。1 年に伸びる長さ)")] [Min(0.1f)] public float whorlSpacing=0.45f;
        [Tooltip("1 つの輪の枝の本数")] [Range(1,12)] public int branchesPerWhorl=5;
        [Tooltip("輪と輪の間に出る小さな枝の本数")] [Range(0,8)] public int branchesBetweenWhorls=3;
        [Tooltip("いちばん下の枝が幹から出る角度(真上から測る。90 = 水平、90 より大きいと下向き)")] [Range(20,130)] public float branchAngle=100f;
        [Tooltip("頂の枝が幹から出る角度(真上から測る)")] [Range(10,120)] public float topBranchAngle=50f;
        [Tooltip("いちばん下の枝の長さ(m)")] [Min(0.1f)] public float bottomBranchLength=3.8f;
        [Tooltip("頂の枝の長さ(m)")] [Min(0.01f)] public float topBranchLength=0.25f;
        [Tooltip("枝の長さの、高さに沿った形(1 = 直線の円錐、1 未満 = 下ぶくれ)")] [Range(0.3f,2f)] public float crownShape=0.9f;
        [Tooltip("枝の垂れ下がり(枝の長さに対する、先の下がりの割合)")] [Range(0,1)] public float branchDroop=0.45f;
        [Tooltip("枝先の反り上がり(枝の長さに対する割合)")] [Range(0,0.5f)] public float branchTipUp=0.2f;
        [Tooltip("枝の付け根の半径(幹の半径に対する割合)")] [Range(0.03f,0.6f)] public float branchRadiusRatio=0.11f;
        [Tooltip("枝の断面の角の数")] [Range(3,8)] public int branchSides=4;
        [Tooltip("枝の長さ方向の段の数")] [Range(2,12)] public int branchSegments=5;
        [Tooltip("枝の向き・長さのばらつき(0〜1)")] [Range(0,1)] public float branchJitter=0.25f;

        [Header("小枝の板(針の房)")]
        [Tooltip("1 本の小枝の板の長さ(m、枝に沿う向き)")] [Min(0.05f)] public float sprayLength=0.8f;
        [Tooltip("小枝の板の片側の幅(m、枝の長さが長いほど広い。この値は最大)")] [Min(0.05f)] public float sprayHalfWidth=0.5f;
        [Tooltip("小枝の板の両側の垂れ角(度。0 = 平ら)")] [Range(0,70)] public float sprayDroop=30f;
        [Tooltip("小枝の板を並べる間隔(板の長さに対する割合。1 未満で重なる)")] [Range(0.3f,1.5f)] public float sprayOverlap=0.45f;
        [Tooltip("枝の左右へ出る小枝(2 次の枝)の、枝からの角度(度)")] [Range(10,90)] public float sideSprayAngle=55f;
        [Tooltip("左右へ出る小枝のいちばん長いもの(m。枝の根元。先ほど短い)")] [Min(0)] public float sideSprayLength=0.9f;
        [Tooltip("下の枝から垂れ下がる小枝の多さ(0〜1。ドイツトウヒの「櫛」の形)")] [Range(0,1)] public float hangingSprays=0.6f;
        [Tooltip("垂れ下がる小枝の長さ(m)")] [Min(0.05f)] public float hangingLength=0.8f;
        [Tooltip("幹の頂の小枝の板の数")] [Range(0,8)] public int leaderSprays=3;

        [Header("広葉樹の枝(形が Broadleaf のとき)")]
        [Tooltip("幹が分かれる高さ(木の高さに対する割合)")] [Range(0.1f,0.9f)] public float forkHeight=0.35f;
        [Tooltip("分かれた後の太い枝(主枝)の本数")] [Range(1,6)] public int leaders=3;
        [Tooltip("主枝が上から開く角度(度)")] [Range(0,70)] public float leaderAngle=28f;
        [Tooltip("幹の分かれ目より下にも出る枝の数")] [Range(0,12)] public int lowerBranches=3;
        [Tooltip("枝分かれの段の数(主枝の子、孫…)")] [Range(1,4)] public int branchLevels=3;
        [Tooltip("1 m あたりに出る子の枝の数")] [Range(0.3f,4f)] public float childrenPerMeter=1.3f;
        [Tooltip("子の枝が親から開く角度(度)")] [Range(10,90)] public float childAngle=42f;
        [Tooltip("子の枝の長さ(親の残りの長さに対する割合)")] [Range(0.1f,1f)] public float childLengthRatio=0.6f;
        [Tooltip("枝が上へ曲がる強さ(光へ向かう)")] [Range(-1,1)] public float branchUpCurve=0.25f;
        [Tooltip("細い枝が垂れる強さ(白樺で大きい)")] [Range(0,1)] public float twigDroop=0.1f;
        [Tooltip("樹冠の幅(m。枝先がこの幅の楕円体に収まる)")] [Min(0.5f)] public float crownWidth=10f;
        [Tooltip("葉の房の大きさ(m)")] [Min(0.05f)] public float leafClusterSize=0.7f;
        [Tooltip("細い枝 1 m あたりの葉の房の数")] [Range(0.5f,10f)] public float leafClustersPerMeter=3.5f;

        [Header("色と絵")]
        public Color barkColor=new Color(0.33f,0.25f,0.19f);
        [Tooltip("樹皮の 2 つ目の色(白樺の皮目、溝の奥など)")] public Color barkSecondColor=new Color(0.12f,0.09f,0.07f);
        [Tooltip("針・葉の色(トウヒは暗い青みの緑)")] public Color needleColor=new Color(0.08f,0.14f,0.09f);
        [Tooltip("針・葉の明るい色(新芽、葉の表の光)")] public Color needleTipColor=new Color(0.15f,0.24f,0.11f);
        [Tooltip("1 つの小枝の板の絵の、針の密度")] [Range(0.2f,1.5f)] public float needleDensity=1.1f;
        [Tooltip("樹皮の溝の深さ")] [Range(0,1)] public float barkRoughness=0.6f;

        [Header("揺れ")]
        [Tooltip("幹の揺れの大きさ(頂の横ずれ ÷ 高さ。風の強さ 1 のとき)")] [Range(0,0.05f)] public float trunkSway=0.008f;
        [Tooltip("幹の揺れの速さ(Hz)")] [Range(0.05f,2f)] public float trunkFrequency=0.25f;
        [Tooltip("枝の揺れの大きさ(枝先の上下 ÷ 枝の長さ)")] [Range(0,0.2f)] public float branchSway=0.04f;
        [Tooltip("枝の揺れの速さ(Hz)")] [Range(0.1f,4f)] public float branchFrequency=0.9f;
        [Tooltip("小枝の細かい震え(m)")] [Range(0,0.1f)] public float sprayFlutter=0.02f;
        [Tooltip("小枝の震えの速さ(Hz)")] [Range(0.5f,10f)] public float flutterFrequency=4f;

        [Header("描き方")]
        [Tooltip("木のシェーダー(Omni/ProceduralTree/Tree)。Player でも生成できるよう、参照で持つ")]
        public Shader shader;

        /// <summary>値が変わった(Inspector で編集した)ときに呼ばれる。置いた木と見本が作り直す。</summary>
        public event System.Action Changed;

        private void OnValidate(){
#if UNITY_EDITOR
            if(this.shader==null){this.shader=UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>(ProceduralTreeModel.ShaderPath);}
#endif
            this.Changed?.Invoke();
        }
    }
}
