using UnityEngine;

namespace Omni.ProceduralTree{
    /// <summary>草の種類。</summary>
    public enum ProceduralPlantKind{
        /// <summary>牧草地の草: 細い葉が束になって立ち、上の方でしなる。</summary>
        Grass,
        /// <summary>高山の草花: 草の束の中から、細い茎の先に小さな花が咲く。</summary>
        Flower,
        /// <summary>シダ: 根元から羽の形の葉(羽状の葉)が弓なりに広がる。</summary>
        Fern,
    }

    /// <summary>
    /// 手続きの草(パラメーターだけ)。右クリック → Create → Omni Experimental → Procedural Plant で作る。1 つの資産が「1 株」の形を決める。
    /// 同じパラメーターと同じ種からは、いつも同じ株ができる。長さは m、角度は度。
    /// </summary>
    [CreateAssetMenu(menuName="Omni Experimental/Procedural Plant",fileName="ProceduralPlant",order=301)]
    public sealed class ProceduralPlantSpecies:ScriptableObject{
        public ProceduralPlantKind kind=ProceduralPlantKind.Grass;

        [Header("形")]
        [Tooltip("株の高さ(m)")] [Min(0.02f)] public float height=0.35f;
        [Tooltip("株の広がり(根元からの半径、m)")] [Min(0.01f)] public float spread=0.18f;
        [Tooltip("葉の数(草: 葉の本数、シダ: 羽状の葉の枚数)")] [Range(1,120)] public int leafCount=55;
        [Tooltip("葉の幅(m)")] [Min(0.001f)] public float leafWidth=0.006f;
        [Tooltip("葉のしなり(0 = まっすぐ、1 = 先が地面近くまで垂れる)")] [Range(0,1)] public float bend=0.5f;
        [Tooltip("高さのばらつき(0〜1)")] [Range(0,1)] public float heightJitter=0.4f;

        [Header("花(種類が Flower のとき)")]
        [Tooltip("花の数")] [Range(0,20)] public int flowerCount=5;
        [Tooltip("花の大きさ(直径、m)")] [Min(0.005f)] public float flowerSize=0.03f;
        [Tooltip("花びらの数")] [Range(3,12)] public int petals=5;
        public Color flowerColor=new Color(0.9f,0.85f,0.3f);

        [Header("色")]
        [Tooltip("葉の根元の色")] public Color baseColor=new Color(0.1f,0.16f,0.05f);
        [Tooltip("葉の先の色")] public Color tipColor=new Color(0.38f,0.45f,0.16f);

        [Header("揺れ")]
        [Tooltip("先の揺れの大きさ(高さに対する割合、風の強さ 1 のとき)")] [Range(0,0.5f)] public float sway=0.12f;
        [Tooltip("揺れの速さ(Hz)")] [Range(0.1f,5f)] public float swayFrequency=1.2f;

        [Header("描き方")]
        public Shader shader;

        public event System.Action Changed;

        private void OnValidate(){
#if UNITY_EDITOR
            if(this.shader==null){this.shader=UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>(ProceduralTreeModel.ShaderPath);}
#endif
            this.Changed?.Invoke();
        }
    }

    /// <summary>草の既定の値(推測を含む初期値)。</summary>
    public enum ProceduralPlantPreset{Meadow,AlpineFlower,Fern}

    public static class ProceduralPlantPresets{
        public static void Apply(ProceduralPlantSpecies plant,ProceduralPlantPreset preset){
            Shader shader=plant.shader;
            var defaults=ScriptableObject.CreateInstance<ProceduralPlantSpecies>();
            try{JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(defaults),plant);}
            finally{Object.DestroyImmediate(defaults);}
            plant.shader=shader;
            switch(preset){
                case ProceduralPlantPreset.AlpineFlower:
                    plant.kind=ProceduralPlantKind.Flower;plant.height=0.22f;plant.spread=0.08f;plant.leafCount=24;plant.leafWidth=0.005f;
                    plant.flowerCount=6;plant.flowerSize=0.03f;plant.petals=5;plant.flowerColor=new Color(0.55f,0.35f,0.8f);
                    break;
                case ProceduralPlantPreset.Fern:
                    // 花瓶の形に立ち上がって、先が外へ弓なりに垂れる(オシダの仲間)
                    plant.kind=ProceduralPlantKind.Fern;plant.height=0.7f;plant.spread=0.4f;plant.leafCount=12;plant.leafWidth=0.24f;plant.bend=0.35f;
                    plant.baseColor=new Color(0.08f,0.16f,0.05f);plant.tipColor=new Color(0.25f,0.4f,0.12f);plant.sway=0.06f;plant.swayFrequency=0.8f;
                    break;
            }
        }
    }
}
