using UnityEngine;

public class FloatMove:MonoBehaviour{
    [SerializeField]private Vector3 from;
    [SerializeField]private Vector3 to;
    [SerializeField]private float second=10;

    private float elapsed;
    private Vector3 basePosition;

    private void OnEnable(){
        this.elapsed=0;
        this.basePosition=this.transform.localPosition;
        this.transform.localPosition=this.basePosition+this.from;
    }

    private void Update(){
        this.elapsed+=Time.deltaTime;
        float t=this.second>0?Mathf.PingPong(this.elapsed,this.second)/this.second:0;
        this.transform.localPosition=this.basePosition+Vector3.Lerp(this.from,this.to,t);
        //this.transform.localPosition=Vector3.Lerp(this.from,this.to,t);
    }
}
