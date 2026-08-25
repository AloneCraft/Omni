using Omni;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

public class LogicalMove:MonoBehaviour{
    [SerializeField]private Vector3 from;
    [SerializeField]private Vector3 to;
    [SerializeField]private float second=10;

    private float elapsed;
    private LogicalTransform logicalTransform;
    private LogicalVector3 basePosition;

    private void OnEnable(){
        this.logicalTransform=this.GetComponent<LogicalTransform>();
        this.elapsed=0;
        if(this.logicalTransform==null){
            return;
        }

        // 正本(ExactLocalPosition)を一度だけ読み、以後はこの値からのみ再計算する。
        // double/float版プロパティを経由すると読んだ瞬間に正本が53bit(位置)・
        // float32(回転)へ切り捨てられ、有効になった直後に永久劣化する。
        this.basePosition=this.logicalTransform.ExactLocalPosition;
        if(this.TryComputePosition(this.from,out LogicalVector3 startPosition)){
            this.logicalTransform.ExactLocalPosition=startPosition;
        }

        this.logicalTransform.SyncUnityTransform();
    }

    private void Update(){
        if(this.logicalTransform==null){
            return;
        }

        this.elapsed+=Time.deltaTime;
        float t;
        if(this.second>0){
            t=Mathf.PingPong(this.elapsed,this.second)/this.second;
        }else{
            t=0;
        }

        if(this.TryComputePosition(Vector3.Lerp(this.from,this.to,t),out LogicalVector3 position)){
            this.logicalTransform.ExactLocalPosition=position;
        }

        this.logicalTransform.SyncUnityTransform();
    }

    private bool TryComputePosition(Vector3 offset,out LogicalVector3 result){
        result=this.basePosition;
        if(!LogicalVector3.TryFromDouble3(new double3(offset.x,offset.y,offset.z),out LogicalVector3 offsetExact)){
            return false;
        }

        if(!LogicalQuaternion.TryRotate(this.logicalTransform.ExactLocalRotation,offsetExact,out LogicalVector3 rotatedOffset)){
            return false;
        }

        return LogicalVector3.TryAdd(this.basePosition,rotatedOffset,out result);
    }
}
