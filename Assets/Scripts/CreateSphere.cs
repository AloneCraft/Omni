using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

[ExecuteAlways]public class CreateShpere : MonoBehaviour{
    [SerializeField] private Material Material;
    [SerializeField] private int Count=20;
    void OnEnable(){
        this.Regenerate();
    }
#if UNITY_EDITOR
    void OnValidate(){
        if(!Application.isPlaying){
            EditorApplication.delayCall+=this.RegenerateIfAlive;
        }
    }
    private void RegenerateIfAlive(){
        if(this==null){
            return;
        }
        this.Regenerate();
    }
#endif
    private void Regenerate(){
        if(this.transform.childCount==this.Count){
            return;
        }
        for(var i=this.transform.childCount-1;i>=0;i--){
            var Child=this.transform.GetChild(i).gameObject;
            if(Application.isPlaying){
                Destroy(Child);
            }else{
#if UNITY_EDITOR
                DestroyImmediate(Child);
#else
                Destroy(Child);
#endif
            }
        }
        var Scale=2.0f;
        var z=3f;
        for(var a=0;a<this.Count;a++){
            var Sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Sphere.transform.localPosition= new Vector3(0f, 0f,z);
            Sphere.transform.localScale = Vector3.one * Scale;
            Sphere.transform.SetParent(this.transform,false);
            Sphere.name = $"直径{Scale}m,距離{z}m";
            var MeshRenderer=Sphere.GetComponent<MeshRenderer>();
            MeshRenderer.material = this.Material;
            z+=Scale+(1<<a);
            Scale*=2f;
        }
    }
}
