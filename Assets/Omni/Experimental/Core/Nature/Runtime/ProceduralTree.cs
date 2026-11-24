using UnityEngine;

namespace Omni.ProceduralTree{
    /// <summary>
    /// 置いた手続きの木。開くたびに、パラメーターの資産(<see cref="Species"/>)と種(<see cref="Seed"/>)から木を生成する(生成物は保存しない)。
    /// パラメーターを Inspector で変えると、すぐ作り直す。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter),typeof(MeshRenderer))]
    public sealed class ProceduralTree:MonoBehaviour{
        [SerializeField] private ProceduralTreeSpecies species;
        [SerializeField] private int seed=1;

        private ProceduralTreeModel model;
        private ProceduralTreeSpecies subscribed;
        private bool dirty;

        public ProceduralTreeSpecies Species{get=>this.species;set{this.species=value;this.Rebuild();}}
        public int Seed{get=>this.seed;set{this.seed=value;this.Rebuild();}}
        public ProceduralTreeModel Model=>this.model;

        private void OnEnable(){this.Rebuild();}

        private void OnDisable(){
            this.Unsubscribe();
            this.Release();
        }

        private void OnValidate(){this.dirty=true;}

        private void Update(){
            if(this.dirty){this.dirty=false;this.Rebuild();}
        }

        private void OnSpeciesChanged(){this.dirty=true;
#if UNITY_EDITOR
            if(!Application.isPlaying){UnityEditor.EditorApplication.QueuePlayerLoopUpdate();}
#endif
        }

        /// <summary>今の値で作り直す。</summary>
        public void Rebuild(){
            if(!this.isActiveAndEnabled){return;}
            this.Release();
            if(this.subscribed!=this.species){
                this.Unsubscribe();
                if(this.species!=null){this.species.Changed+=this.OnSpeciesChanged;this.subscribed=this.species;}
            }
            if(this.species==null){return;}
            this.model=ProceduralTreeModel.Create(this.species,this.seed);
            this.GetComponent<MeshFilter>().sharedMesh=this.model.Mesh;
            this.GetComponent<MeshRenderer>().sharedMaterials=this.model.Materials;
        }

        private void Unsubscribe(){
            if(this.subscribed!=null){this.subscribed.Changed-=this.OnSpeciesChanged;this.subscribed=null;}
        }

        private void Release(){
            if(this.model==null){return;}
            var filter=this.GetComponent<MeshFilter>();
            if(filter!=null&&filter.sharedMesh==this.model.Mesh){filter.sharedMesh=null;}
            var renderer=this.GetComponent<MeshRenderer>();
            if(renderer!=null){renderer.sharedMaterials=new Material[0];}
            this.model.Dispose();
            this.model=null;
        }
    }
}
