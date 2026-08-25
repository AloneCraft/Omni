using Omni;
using Omni.Core;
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
            this.logicalTransform.TryGetWorldLogicalExactTrs(
                out LogicalPosition3 world,out LogicalQuaternion _,out LogicalVector3 _)){
            text+="\nlogical: "+world.ToExactString();
        }

        Rect labelRect;
        if(this.targetCamera!=null){
            Rect pixelRect=this.targetCamera.pixelRect;
            float x=pixelRect.x+10;
            float y=Screen.height-pixelRect.yMax+10;
            // 7台同時表示の3×3枠からはみ出さないよう、対象Cameraの実ピクセル領域へ収める。
            labelRect=new Rect(x,y,Mathf.Max(0,pixelRect.width-20),Mathf.Max(0,pixelRect.height-20));
        }else{
            labelRect=new Rect(10,10,600,80);
        }

        var style=new GUIStyle(GUI.skin.label){
            wordWrap=true,
            fontSize=this.targetCamera!=null
                ? Mathf.Clamp(Mathf.RoundToInt(this.targetCamera.pixelRect.width/38f),9,14)
                : 14
        };
        GUI.Label(labelRect,text,style);
    }
}
