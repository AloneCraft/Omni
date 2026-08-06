using Omni;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

public class CameraOriginOverlay:MonoBehaviour{
    private LogicalTransform logicalTransform;
    private Camera targetCamera;

    private void OnEnable(){
        this.logicalTransform=this.GetComponent<LogicalTransform>();
        this.targetCamera=this.GetComponent<Camera>();
    }

    private void OnGUI(){
        string text=this.name+
            "\nunity: "+this.transform.position.ToString("F2")+
            "\norigin: "+LogicalFloatOrigin.Origin;

        if(this.logicalTransform!=null&&
            this.logicalTransform.TryGetWorldLogical(out double3 world,out quaternion _,out double _)){
            text+="\nlogical: "+world;
        }

        Rect labelRect;
        if(this.targetCamera!=null){
            Rect pixelRect=this.targetCamera.pixelRect;
            float x=pixelRect.x+10;
            float y=Screen.height-pixelRect.yMax+10;
            labelRect=new Rect(x,y,600,80);
        }else{
            labelRect=new Rect(10,10,600,80);
        }

        GUI.Label(labelRect,text);
    }
}
