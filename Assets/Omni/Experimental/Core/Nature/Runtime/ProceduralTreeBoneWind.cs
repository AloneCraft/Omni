using System;
using UnityEngine;

namespace Omni.ProceduralTree{
    /// <summary>
    /// ベイクした木のボーンを、シェーダー(ProceduralTreePass.hlsl の ProceduralTreeWindOffset)と同じ式で動かす。
    /// 幹: 高さ y の横ずれ = 風の強さ × 幹の揺れ × 高さ × (y ÷ 高さ)² × (0.6 + 0.4 sin(2π(f t + 木の位相)))。節ごとに、その区間の傾きの差だけ回す。
    /// 枝: 枝先の上下 = 風の強さ × 枝の揺れ × 長さ × sin(2π(f t + 枝の位相 + 木の位相))。付け根のボーンを、枝先がその分だけ上下する角度で回す
    /// (シェーダーは付け根からの位置の 2 乗で曲げ、ボーンは枝を硬い棒として回すので、途中の形だけが少し違う)。小枝の震えはシェーダーが続けて描く。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class ProceduralTreeBoneWind:MonoBehaviour{
        [Serializable]
        public struct Bone{
            public Transform Transform;
            /// <summary>true = 幹の節、false = 枝の付け根。</summary>
            public bool Trunk;
            /// <summary>物体空間の高さ(幹の節)。</summary>
            public float Height;
            public float Length,Phase;
            public Vector3 Direction;
            public Quaternion Rest;
        }

        [SerializeField] private Bone[] bones=Array.Empty<Bone>();
        [SerializeField] private float treeHeight=24;
        [SerializeField] private float trunkSway=0.008f,trunkFrequency=0.25f,branchSway=0.04f,branchFrequency=0.9f;
        [Tooltip("風の向き(この木の物体空間。水平に直して使う)")] public Vector3 windDirection=Vector3.right;
        [Tooltip("風の強さ(0 = 無風、1 = 普通の風)")] [Range(0,3)] public float windStrength=1;

        public void Configure(Bone[] configured,ProceduralTreeSpecies species){
            this.bones=configured;
            this.treeHeight=species.height;
            this.trunkSway=species.trunkSway;this.trunkFrequency=species.trunkFrequency;
            this.branchSway=species.branchSway;this.branchFrequency=species.branchFrequency;
        }

        private void OnDisable(){
            foreach(Bone b in this.bones){if(b.Transform!=null){b.Transform.localRotation=b.Rest;}}
        }

        private void Update(){
            float time=Application.isPlaying?Time.time:(float)(DateTime.Now.TimeOfDay.TotalSeconds%3600.0);
            Vector3 wind=new Vector3(this.windDirection.x,0,this.windDirection.z);
            wind=wind.sqrMagnitude>1e-6f?wind.normalized:Vector3.right;
            Vector3 origin=this.transform.position;
            float treePhase=Mathf.Repeat(origin.x*0.1317f+origin.y*0.0731f+origin.z*0.1093f,1f);
            const float tau=6.2831853f;
            float trunkWave=0.6f+0.4f*Mathf.Sin(tau*(this.trunkFrequency*time+treePhase));
            float amplitude=this.windStrength*this.trunkSway*this.treeHeight*trunkWave;
            Vector3 trunkAxis=Vector3.Cross(Vector3.up,wind);
            float previousSlope=0;
            for(int i=0;i<this.bones.Length;i++){
                Bone b=this.bones[i];
                if(b.Transform==null){continue;}
                if(b.Trunk){
                    // 区間 [y, y + Δ] の傾き(横ずれの微分 2 A y ÷ H²)を、親の傾きとの差だけ回す
                    float y=b.Height+this.treeHeight/(2f*ProceduralTreeGenerator.TrunkBones);
                    float slope=2*amplitude*y/(this.treeHeight*this.treeHeight);
                    float delta=Mathf.Atan(slope)-Mathf.Atan(previousSlope);
                    previousSlope=slope;
                    b.Transform.localRotation=b.Rest*Quaternion.AngleAxis(delta*Mathf.Rad2Deg,trunkAxis);
                }else if(b.Length>0){
                    float bob=Mathf.Sin(tau*(this.branchFrequency*time+b.Phase+treePhase));
                    float lift=this.windStrength*this.branchSway*b.Length*bob;
                    Vector3 axis=Vector3.Cross(b.Direction,Vector3.up);
                    // 親(幹)の回りを打ち消さずに、枝先を上下させる角度だけ回す
                    b.Transform.localRotation=b.Rest*Quaternion.AngleAxis(-Mathf.Atan2(lift,b.Length)*Mathf.Rad2Deg,axis);
                }
            }
#if UNITY_EDITOR
            if(!Application.isPlaying){UnityEditor.EditorApplication.QueuePlayerLoopUpdate();}
#endif
        }
    }
}
