using UnityEngine;

public class InitialTransform:MonoBehaviour{
    [SerializeField]private float range=1;
    [SerializeField]private int count=1;
    [Tooltip("配置の疎密を決める指数。1=等間隔（従来通り）。1未満（例:0.5）で原点付近が疎、" +
        "range端点付近が密になる。1超で逆（原点密・端点疎）になる。")]
    [SerializeField]private float power=0.5f;
    private bool pendingApply;
    private float appliedRange;
    private int appliedCount;
    private float appliedPower;
    private bool hasApplied;

    // +X,+Z,-X,-Z,+Y,-Yの順で、各軸両端に生成したCubeを保持する。
    private readonly Transform[] axisEndpoints=new Transform[6];

    private void Reset(){
        this.Apply();
    }

    private void OnValidate(){
#if UNITY_EDITOR
        if(this.pendingApply){
            return;
        }

        this.pendingApply=true;
        UnityEditor.EditorApplication.delayCall+=this.ApplyIfAlive;
#endif
    }

#if UNITY_EDITOR
    private void ApplyIfAlive(){
        UnityEditor.EditorApplication.delayCall-=this.ApplyIfAlive;
        this.pendingApply=false;
        if(this==null){
            return;
        }

        // このプロジェクトはEnter Play Mode OptionsでDomain Reloadを無効化しているため、
        // OnValidate()がPlay開始前に予約したこのdelayCallは、Domain Reloadで破棄されずに
        // Play開始後まで生き残って発火し得る。Play中に無条件で作り直すと、既に手動で
        // 参照を持たせた側(CubeTourCameraControllerのTargets等)が破棄済み参照になって
        // しまうため、Play中はここで打ち切る。
        if(Application.isPlaying){
            return;
        }

        if(this.transform.childCount>0){
            // hasAppliedがfalse＝このC#インスタンスはまだ一度も生成していない。つまり目の前の
            // 子はシーンから復元されたものなので、作り直さず「生成済み」として引き取る。
            // このプロジェクトはScene Reloadも無効化しているため、Play Mode終了時にUnityが
            // シーンを復元してコンポーネントを作り直し、その過程でOnValidate()が再発火する。
            // ここで作り直すと、手動で張った参照(CubeTourCameraControllerのTargets等)が
            // 再生のたびにMissingになる。
            if(!this.hasApplied){
                this.appliedRange=this.range;
                this.appliedCount=this.count;
                this.appliedPower=this.power;
                this.hasApplied=true;
                return;
            }

            // range/count/powerが前回生成時から変わっていなければ作り直さない。
            if(this.appliedRange==this.range&&this.appliedCount==this.count&&this.appliedPower==this.power){
                return;
            }
        }

        this.Apply();
    }
#endif

    private void Awake(){
        // 既に子Cubeがあるなら作り直さない。Playモード開始時もAwakeは呼ばれるため、
        // ここで無条件にApply()すると、手動で参照を持たせた側(CubeTourCameraControllerの
        // Targets等)がPlayのたびに破棄済み参照になってしまう。
        if(this.transform.childCount>0){
            return;
        }

        this.Apply();
    }

    private void Apply(){
        this.ClearChildren();
        this.CreateCubes();
        this.appliedRange=this.range;
        this.appliedCount=this.count;
        this.appliedPower=this.power;
        this.hasApplied=true;
    }

    private void ClearChildren(){
        for(int i=this.transform.childCount-1;i>=0;i--){
            GameObject child=this.transform.GetChild(i).gameObject;
            if(Application.isPlaying){
                Destroy(child);
            }else{
                DestroyImmediate(child);
            }
        }

        for(int i=0;i<this.axisEndpoints.Length;i++){
            this.axisEndpoints[i]=null;
        }
    }

    private void CreateCubes(){
        if(this.count<=0){
            return;
        }

        this.CreateAxis(0,"X",out Transform negativeX,out Transform positiveX);
        this.CreateAxis(2,"Z",out Transform negativeZ,out Transform positiveZ);
        this.CreateAxis(1,"Y",out Transform negativeY,out Transform positiveY);

        this.axisEndpoints[0]=positiveX;
        this.axisEndpoints[1]=positiveZ;
        this.axisEndpoints[2]=negativeX;
        this.axisEndpoints[3]=negativeZ;
        this.axisEndpoints[4]=positiveY;
        this.axisEndpoints[5]=negativeY;

        this.BringAxisEndpointsToFront();
    }

    // 名前付きの6端点(-X/+X/-Y/+Y/-Z/+Z)を、探しやすいよう兄弟リストの先頭へまとめる。
    // SetSiblingIndexを0,1,2...の順で呼ぶと、この並び順のまま先頭に並ぶ。
    private void BringAxisEndpointsToFront(){
        Transform[] front={
            this.axisEndpoints[2], // -X
            this.axisEndpoints[0], // +X
            this.axisEndpoints[5], // -Y
            this.axisEndpoints[4], // +Y
            this.axisEndpoints[3], // -Z
            this.axisEndpoints[1], // +Z
        };

        for(int i=0;i<front.Length;i++){
            if(front[i]!=null){
                front[i].SetSiblingIndex(i);
            }
        }
    }

    // axisは0=X,1=Y,2=Z(Vector3のインデクサに合わせる)。
    // 各Cubeは t=-1..+1 に等間隔配置してから offset=sign(t)*|t|^power*range へ写像する。
    // power=1なら従来通りの等間隔。power<1だとtの微小変化が原点付近で大きなoffsetの変化になる
    // （疎）一方、端点付近では小さなoffsetの変化にしかならない（密）。
    private void CreateAxis(int axis,string axisName,out Transform negative,out Transform positive){
        if(this.count==1){
            negative=this.CreateCube(axis,-this.range);
            negative.name="-"+axisName;
            positive=negative;
            return;
        }

        negative=null;
        positive=null;
        for(int i=0;i<this.count;i++){
            float t=-1f+2f*i/(this.count-1);
            float offset=Mathf.Sign(t)*Mathf.Pow(Mathf.Abs(t),this.power)*this.range;
            Transform cube=this.CreateCube(axis,offset);
            if(i==0){
                negative=cube;
            }
            positive=cube;
        }

        negative.name="-"+axisName;
        positive.name="+"+axisName;
    }

    private Transform CreateCube(int axis,float offset){
        GameObject cube=GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.transform.SetParent(this.transform,false);

        Vector3 position=Vector3.zero;
        position[axis]=offset;
        cube.transform.localPosition=position;
        return cube.transform;
    }
}
