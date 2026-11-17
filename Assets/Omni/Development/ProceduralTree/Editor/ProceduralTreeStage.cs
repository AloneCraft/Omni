using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.ProceduralTree.Editor{
    /// <summary>
    /// 手続きの木の専用の画面(Prefab を開くのと同じ、Scene View の中の別の場面)。資産をダブルクリックすると開く。
    /// 太陽(影あり)と地面の上に木を 1 本置き、Inspector には資産のパラメーターを出す(値を変えると、すぐ作り直す)。
    /// 画面の上の帯の「&lt;」で元のシーンへ戻る。
    /// </summary>
    public sealed class ProceduralTreeStage:PreviewSceneStage{
        private ProceduralTreeSpecies species;
        private GameObject tree;

        public static void Open(ProceduralTreeSpecies species){
            if(species==null){return;}
            var stage=CreateInstance<ProceduralTreeStage>();
            stage.species=species;
            StageUtility.GoToStage(stage,true);
        }

        [OnOpenAsset]
        private static bool OnOpen(EntityId entityId,int line){
            if(!(EditorUtility.EntityIdToObject(entityId) is ProceduralTreeSpecies species)){return false;}
            Open(species);
            return true;
        }

        protected override GUIContent CreateHeaderContent()=>new GUIContent(this.species!=null?this.species.name+"(手続きの木)":"手続きの木");

        protected override bool OnOpenStage(){
            if(!base.OnOpenStage()){return false;}
            var sun=new GameObject("Sun");
            var light=sun.AddComponent<Light>();
            light.type=LightType.Directional;light.intensity=1.3f;light.shadows=LightShadows.Soft;
            sun.transform.rotation=Quaternion.Euler(40,-35,0);
            SceneManager.MoveGameObjectToScene(sun,this.scene);
            var ground=GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name="Ground";
            ground.transform.localScale=Vector3.one*4;
            SceneManager.MoveGameObjectToScene(ground,this.scene);
            this.tree=new GameObject(this.species.name);
            this.tree.AddComponent<MeshFilter>();this.tree.AddComponent<MeshRenderer>();
            var component=this.tree.AddComponent<ProceduralTree>();
            SceneManager.MoveGameObjectToScene(this.tree,this.scene);
            component.Seed=ProceduralTreeSpeciesEditor.PreviewSeed(this.species);
            component.Species=this.species;
            // Inspector には資産のパラメーターを出し、木の全体が見えるように Scene View を合わせる
            Selection.activeObject=this.species;
            float height=this.species.height;
            EditorApplication.delayCall+=()=>{
                SceneView view=SceneView.lastActiveSceneView;
                if(view!=null){view.Frame(new Bounds(new Vector3(0,height*0.5f,0),new Vector3(height*0.5f,height,height*0.5f)),false);}
            };
            return true;
        }

        protected override void OnCloseStage(){
            if(this.tree!=null){Object.DestroyImmediate(this.tree);}
            base.OnCloseStage();
        }
    }
}
