using UnityEditor;
using UnityEngine;

namespace Omni.ProceduralTree.Editor{
    /// <summary>
    /// 手続きの木の資産の Inspector: パラメーター、種、ボタン(専用の画面で開く・シーンに置く・ベイク)、下の見本(マウスで回せる、風で揺れる)。
    /// </summary>
    [CustomEditor(typeof(ProceduralTreeSpecies))]
    public sealed class ProceduralTreeSpeciesEditor:UnityEditor.Editor{
        /// <summary>見本と専用の画面とベイクで使う種(資産ごとに Editor の中だけ覚える)。</summary>
        public static int PreviewSeed(ProceduralTreeSpecies species)=>SessionState.GetInt(SeedKey(species),1);
        private static string SeedKey(Object species){
            string path=AssetDatabase.GetAssetPath(species);
            return "Omni.ProceduralTree.Seed."+(string.IsNullOrEmpty(path)?species.name:AssetDatabase.AssetPathToGUID(path));
        }

        private PreviewRenderUtility preview;
        private ProceduralTreeModel model;
        private Vector2 angles=new Vector2(30,-10);
        private float zoom=1;
        private bool dirty=true;
        private double startTime;

        private ProceduralTreeSpecies Species=>(ProceduralTreeSpecies)this.target;

        private void OnEnable(){
            this.Species.Changed+=this.MarkDirty;
            this.startTime=EditorApplication.timeSinceStartup;
            EditorApplication.update+=this.Tick;
        }

        private void OnDisable(){
            this.Species.Changed-=this.MarkDirty;
            EditorApplication.update-=this.Tick;
            this.model?.Dispose();this.model=null;
            this.preview?.Cleanup();this.preview=null;
        }

        private void MarkDirty(){this.dirty=true;}

        // 揺れを見せるため、見本を描き直し続ける
        private void Tick(){this.Repaint();}

        public override void OnInspectorGUI(){
            this.DrawDefaultInspector();
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("見本と配置",EditorStyles.boldLabel);
            int seed=PreviewSeed(this.Species);
            int next=EditorGUILayout.IntField(new GUIContent("種","同じパラメーターでも、種を変えると枝の付き方などが違う木になる"),seed);
            if(next!=seed){SessionState.SetInt(SeedKey(this.Species),next);this.dirty=true;}
            if(this.model!=null){
                EditorGUILayout.LabelField("頂点 "+this.model.Mesh.vertexCount.ToString("N0")+"、三角形 "+(this.model.Data.BarkIndices.Count/3+this.model.Data.SprayIndices.Count/3).ToString("N0")
                    +"、枝 "+this.model.Data.BranchCount+"、小枝の板 "+this.model.Data.SprayCount,EditorStyles.miniLabel);
            }
            using(new EditorGUILayout.HorizontalScope()){
                if(GUILayout.Button("専用の画面で開く")){ProceduralTreeStage.Open(this.Species);}
                if(GUILayout.Button("シーンに置く")){ProceduralTreeMenu.PlaceInScene(this.Species,next);}
                if(GUILayout.Button("ベイク")){ProceduralTreeBaker.Bake(this.Species,next);}
            }
        }

        public override bool HasPreviewGUI()=>true;
        public override GUIContent GetPreviewTitle()=>new GUIContent(this.Species.name);

        public override void OnInteractivePreviewGUI(Rect rect,GUIStyle background){
            if(Event.current.type==EventType.MouseDrag&&rect.Contains(Event.current.mousePosition)){
                this.angles+=new Vector2(Event.current.delta.x,-Event.current.delta.y)*0.5f;
                this.angles.y=Mathf.Clamp(this.angles.y,-80,80);
                Event.current.Use();
            }
            if(Event.current.type==EventType.ScrollWheel&&rect.Contains(Event.current.mousePosition)){
                this.zoom=Mathf.Clamp(this.zoom*(1+Event.current.delta.y*0.05f),0.2f,3f);
                Event.current.Use();
            }
            if(Event.current.type!=EventType.Repaint){return;}
            if(this.dirty||this.model==null){
                this.dirty=false;
                this.model?.Dispose();
                this.model=ProceduralTreeModel.Create(this.Species,PreviewSeed(this.Species));
            }
            if(this.preview==null){
                this.preview=new PreviewRenderUtility();
                this.preview.camera.fieldOfView=30;
                this.preview.camera.nearClipPlane=0.1f;
                this.preview.camera.farClipPlane=1000;
                this.preview.lights[0].intensity=1.4f;
                this.preview.lights[0].transform.rotation=Quaternion.Euler(40,-30,0);
                this.preview.lights[1].intensity=0.5f;
                this.preview.ambientColor=new Color(0.35f,0.4f,0.5f);
            }
            Bounds bounds=this.model.Mesh.bounds;
            float distance=bounds.extents.magnitude*2.4f*this.zoom;
            Quaternion orbit=Quaternion.Euler(-this.angles.y,this.angles.x,0);
            Camera camera=this.preview.camera;
            camera.transform.position=bounds.center+orbit*new Vector3(0,0,-distance);
            camera.transform.rotation=orbit;
            camera.farClipPlane=distance*4;
            this.preview.BeginPreview(rect,background);
            Shader.SetGlobalFloat("_ProceduralTreeTime",(float)(EditorApplication.timeSinceStartup-this.startTime)+1f);
            this.preview.DrawMesh(this.model.Mesh,Matrix4x4.identity,this.model.Bark,0);
            this.preview.DrawMesh(this.model.Mesh,Matrix4x4.identity,this.model.Spray,1);
            this.preview.Render(true);
            Shader.SetGlobalFloat("_ProceduralTreeTime",0);
            this.preview.EndAndDrawPreview(rect);
        }
    }
}
