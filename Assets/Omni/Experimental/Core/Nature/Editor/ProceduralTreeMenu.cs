using UnityEditor;
using UnityEngine;

namespace Omni.ProceduralTree.Editor{
    /// <summary>
    /// 手続きの木のメニュー。試験段階の部品(Assets/Omni/Experimental)なので、全部「Omni Experimental」の下に出す。
    /// シーンに置く・ベイク: プロジェクトウィンドウの右クリック → Omni Experimental → Procedural Tree。
    /// </summary>
    public static class ProceduralTreeMenu{
        private const string PlaceMenu="Assets/Omni Experimental/Procedural Tree/シーンに置く";
        private const string BakeMenu="Assets/Omni Experimental/Procedural Tree/ベイク";

        /// <summary>選んでいるシーンの Scene View の中心(無ければ原点)に、木を置く。</summary>
        public static GameObject PlaceInScene(ProceduralTreeSpecies species,int seed){
            var go=new GameObject(species.name);
            go.AddComponent<MeshFilter>();go.AddComponent<MeshRenderer>();
            var tree=go.AddComponent<ProceduralTree>();
            tree.Seed=seed;
            tree.Species=species;
            SceneView view=SceneView.lastActiveSceneView;
            if(view!=null){go.transform.position=view.pivot;}
            Undo.RegisterCreatedObjectUndo(go,"手続きの木を置く");
            Selection.activeGameObject=go;
            return go;
        }

        [MenuItem(PlaceMenu)]
        private static void Place(){
            foreach(Object o in Selection.objects){
                if(o is ProceduralTreeSpecies species){PlaceInScene(species,ProceduralTreeSpeciesEditor.PreviewSeed(species));}
            }
        }

        [MenuItem(BakeMenu)]
        private static void Bake(){
            foreach(Object o in Selection.objects){
                if(o is ProceduralTreeSpecies species){ProceduralTreeBaker.Bake(species,ProceduralTreeSpeciesEditor.PreviewSeed(species));}
            }
        }

        // 右クリック → Create → Omni Experimental → Procedural Tree Preset → 木の名前: その木の既定の値の資産を作る
        private const string PresetMenu="Assets/Create/Omni Experimental/Procedural Tree Preset/";
        [MenuItem(PresetMenu+"トウヒ (Spruce)",false,301)] private static void CreateSpruce()=>CreatePreset(ProceduralTreePreset.Spruce);
        [MenuItem(PresetMenu+"カラマツ (Larch)",false,302)] private static void CreateLarch()=>CreatePreset(ProceduralTreePreset.Larch);
        [MenuItem(PresetMenu+"ブナ (Beech)",false,303)] private static void CreateBeech()=>CreatePreset(ProceduralTreePreset.Beech);
        [MenuItem(PresetMenu+"白樺 (Birch)",false,304)] private static void CreateBirch()=>CreatePreset(ProceduralTreePreset.Birch);
        [MenuItem(PresetMenu+"カエデ (Maple)",false,305)] private static void CreateMaple()=>CreatePreset(ProceduralTreePreset.Maple);

        private const string PlantMenu="Assets/Create/Omni Experimental/Procedural Plant Preset/";
        [MenuItem(PlantMenu+"牧草地の草 (Meadow)",false,311)] private static void CreateMeadow()=>CreatePlant(ProceduralPlantPreset.Meadow);
        [MenuItem(PlantMenu+"高山の草花 (AlpineFlower)",false,312)] private static void CreateFlower()=>CreatePlant(ProceduralPlantPreset.AlpineFlower);
        [MenuItem(PlantMenu+"シダ (Fern)",false,313)] private static void CreateFern()=>CreatePlant(ProceduralPlantPreset.Fern);

        private static void CreatePlant(ProceduralPlantPreset preset){
            var plant=ScriptableObject.CreateInstance<ProceduralPlantSpecies>();
            plant.shader=AssetDatabase.LoadAssetAtPath<Shader>(ProceduralTreeModel.ShaderPath);
            ProceduralPlantPresets.Apply(plant,preset);
            ProjectWindowUtil.CreateAsset(plant,preset+".asset");
        }

        private static void CreatePreset(ProceduralTreePreset preset){
            var species=ScriptableObject.CreateInstance<ProceduralTreeSpecies>();
            species.shader=AssetDatabase.LoadAssetAtPath<Shader>(ProceduralTreeModel.ShaderPath);
            ProceduralTreePresets.Apply(species,preset);
            ProjectWindowUtil.CreateAsset(species,preset+".asset");
        }

        [MenuItem(PlaceMenu,true)]
        [MenuItem(BakeMenu,true)]
        private static bool HasSpecies()=>Selection.activeObject is ProceduralTreeSpecies;
    }
}
