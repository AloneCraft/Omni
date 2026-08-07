using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

[ExecuteAlways]public class CreateShpere : MonoBehaviour{
    private const float GrowthRatio=2f;
    private const float mm=1000;
    private const float um=mm*1000;
    private const float nm=um*1000;
    private const float pm=nm*1000;
    private const float InitialMeter=1f/mm;

    [SerializeField] private Material Material;
    [SerializeField] private int Count=20;
    void OnEnable(){
        this.Regenerate();
    }
    void Start(){
        if(Application.isPlaying){
            this.transform.SetParent(null,true);
        }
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
        this.ApplyTangentTilt();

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
        var Scale=InitialMeter;
        var z=3f;
        for(var a=0;a<this.Count;a++){
            var Sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Sphere.transform.position= new Vector3(0f,0f,z);
            //Sphere.transform.localPosition= new Vector3(0f,0f,z);
            Sphere.transform.localScale = Vector3.one * Scale;
            Sphere.transform.SetParent(this.transform,false);
            Sphere.name = $"直径{Scale}m,距離{z}m";
            var MeshRenderer=Sphere.GetComponent<MeshRenderer>();
            MeshRenderer.material = this.Material;
            z+=Scale+Mathf.Pow(GrowthRatio,a);
            Scale*=GrowthRatio;
        }
    }

    /// <summary>
    /// 球数を無限大とした極限での、原点から球列への外接線角ぶんだけ Root を下に傾けます。
    /// 実際に生成された最後の球には依存せず、GrowthRatio/InitialScale の定数だけで決まります。
    /// </summary>
    private void ApplyTangentTilt(){
        float limitRatio=Mathf.Clamp(
            InitialMeter*(GrowthRatio-1f)/(2f*(InitialMeter+1f)),-1f,1f);
        float theta=Mathf.Asin(limitRatio);

        var tangentDir=new Vector3(0f,Mathf.Sin(theta),Mathf.Cos(theta));
        var targetDir=new Vector3(0f,0f,Mathf.Cos(theta));
        this.transform.localRotation=Quaternion.FromToRotation(tangentDir,targetDir);
    }
}
