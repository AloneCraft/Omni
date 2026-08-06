using Omni;
using Unity.Mathematics;
using UnityEngine;

public class LogicalMove:MonoBehaviour{
    [SerializeField]private Vector3 from;
    [SerializeField]private Vector3 to;
    [SerializeField]private float second=10;

    private float elapsed;
    private LogicalTransform logicalTransform;
    private double3 basePosition;

    private void OnEnable(){
        this.logicalTransform=this.GetComponent<LogicalTransform>();
        this.elapsed=0;
        if(this.logicalTransform==null){
            return;
        }

        this.basePosition=this.logicalTransform.LogicalLocalPosition;
        this.logicalTransform.LogicalLocalPosition=this.basePosition+ToDouble3(this.from);
        this.logicalTransform.SyncUnityTransform();
    }

    private void Update(){
        if(this.logicalTransform==null){
            return;
        }

        this.elapsed+=Time.deltaTime;
        float t=this.second>0?Mathf.PingPong(this.elapsed,this.second)/this.second:0;
        this.logicalTransform.LogicalLocalPosition=this.basePosition+ToDouble3(Vector3.Lerp(this.from,this.to,t));
        this.logicalTransform.SyncUnityTransform();
    }

    private static double3 ToDouble3(Vector3 v){
        return new double3(v.x,v.y,v.z);
    }
}
