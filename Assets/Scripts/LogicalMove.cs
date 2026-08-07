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
        this.logicalTransform.LogicalLocalPosition=this.basePosition+this.RotateOffset(this.from);
        this.logicalTransform.SyncUnityTransform();
    }

    private void Update(){
        if(this.logicalTransform==null){
            return;
        }

        this.elapsed+=Time.deltaTime;
        float t=this.second>0?Mathf.PingPong(this.elapsed,this.second)/this.second:0;
        this.logicalTransform.LogicalLocalPosition=this.basePosition+this.RotateOffset(Vector3.Lerp(this.from,this.to,t));
        this.logicalTransform.SyncUnityTransform();
    }

    private double3 RotateOffset(Vector3 v){
        float3 rotated=math.mul(this.logicalTransform.LogicalLocalRotation,new float3(v.x,v.y,v.z));
        return new double3(rotated.x,rotated.y,rotated.z);
    }
}
