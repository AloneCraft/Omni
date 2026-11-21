using System.Collections.Generic;
using PcgWfc;
using PcgWfc.Pcg;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

[assembly: RegisterGenericJobType(typeof(FieldFilterNode<ValueNoiseField>.FilterJob))]
[assembly: RegisterGenericJobType(typeof(FieldFilterNode<CircleMaskField>.FilterJob))]

namespace PcgWfc.Preview{
    /// <summary>
    /// 点と区画を Scene に描いて確かめる表示(Gizmos)。直交の格子の区画を並べ、見本のグラフで点を出す。
    /// 区画の枠(灰色)、点(色は原型、大きさは順位)、置かない範囲(赤い円)を描く。
    /// 値を変えると作り直す。区画ごとに別々に作るので、境目で点が重ならず抜けないことを目で確かめられる。
    /// </summary>
    [AddComponentMenu("PcgWfc/PcgWfc Preview")]
    public sealed class PcgWfcPreview:MonoBehaviour{
        [SerializeField]private uint m_Version=1;
        [SerializeField]private ulong m_Seed=1;
        [Tooltip("段 0 の区画の辺(m)。")]
        [SerializeField]private double m_CellSize=64;
        [Tooltip("並べる区画の段と数。")]
        [SerializeField]private int m_Level=1;
        [SerializeField]private int m_RegionsX=3,m_RegionsZ=3;
        [Tooltip("すべての点を使う段。表示の段がこれより粗いと、順位の高い点だけが残る。")]
        [SerializeField]private int m_FinestLevel=1;
        [SerializeField]private double m_Spacing=2;
        [SerializeField]private double m_MinDistance=3;
        [Tooltip("ノイズの値がこれ以上の所に置く(0〜100)。")]
        [SerializeField]private int m_NoiseThresholdPercent=35;
        [SerializeField]private double m_NoiseScale=24;
        [Tooltip("置かない範囲(円)。半径 0 で無効。")]
        [SerializeField]private Vector2 m_ExclusionCenter=new Vector2(48,48);
        [SerializeField]private float m_ExclusionRadius=16;

        private readonly List<(RegionBounds bounds,PcgInstance[] instances)> results=new List<(RegionBounds,PcgInstance[])>();
        private string failure;
        private bool dirty=true;

        public string Failure=>failure;
        public int InstanceCount{get{int n=0;foreach(var r in results){n+=r.instances.Length;}return n;}}

        private void OnValidate(){dirty=true;}

        /// <summary>見本のグラフ。部品の番号は固定(1〜6)。</summary>
        public PcgGraph BuildGraph(){
            var nodes=new List<PcgNode>{
                new ScatterNode(1,m_Spacing,m_MinDistance),
                new FieldFilterNode<ValueNoiseField>(2,new ValueNoiseField(m_Seed^0xA5A5UL,m_NoiseScale),0.01f,m_NoiseThresholdPercent,PcgCompare.AtLeast),
            };
            if(m_ExclusionRadius>0){nodes.Add(new FieldFilterNode<CircleMaskField>(6,new CircleMaskField(new double2(m_ExclusionCenter.x,m_ExclusionCenter.y),m_ExclusionRadius),1f,1,PcgCompare.Below));}
            nodes.Add(new LevelFilterNode(3,m_FinestLevel));
            nodes.Add(new RandomizeNode(4,0.6f,1.4f));
            nodes.Add(new SpawnNode(5,new[]{0,1,2},new[]{6,3,1}));
            return new PcgGraph(nodes.ToArray());
        }

        public void Regenerate(){
            dirty=false;results.Clear();failure=null;
            if(m_RegionsX<1||m_RegionsZ<1||m_RegionsX*m_RegionsZ>256){failure="区画の数は 1〜256 にします。";return;}
            try{
                var layout=new GridLayout2D(m_CellSize);
                var key=new GenerationKey(m_Version,m_Seed);
                using var generator=new PcgGenerator(BuildGraph(),PcgExecutionMode.Inline);
                for(int z=0;z<m_RegionsZ;z++){
                    for(int x=0;x<m_RegionsX;x++){
                        RegionId id=layout.Region(m_Level,x,z);
                        RegionBounds bounds=layout.Bounds(in id);
                        generator.Begin(in key,in id,in bounds);
                        if(generator.Step()!=PcgStatus.Ready){failure=id+": "+generator.FailureReason;return;}
                        results.Add((bounds,generator.Instances.ToArray()));
                    }
                }
            }catch(System.Exception error){failure=error.Message;}
        }

        private static readonly Color[] PrototypeColors={new Color(0.35f,0.75f,0.35f),new Color(0.55f,0.45f,0.3f),new Color(0.85f,0.85f,0.3f)};

        private void OnDrawGizmos(){
            if(dirty){Regenerate();}
            Vector3 origin=transform.position;
            Gizmos.color=new Color(0.6f,0.6f,0.6f,0.8f);
            foreach(var (bounds,_) in results){
                Vector3 min=origin+(Vector3)(float3)bounds.Min,size=(Vector3)(float3)bounds.Size;
                Gizmos.DrawWireCube(min+new Vector3(size.x*0.5f,0,size.z*0.5f),new Vector3(size.x,0.01f,size.z));
            }
            if(m_ExclusionRadius>0){
                Gizmos.color=new Color(0.9f,0.2f,0.2f,0.8f);
                Vector3 c=origin+new Vector3(m_ExclusionCenter.x,0,m_ExclusionCenter.y);
                const int segments=48;
                for(int i=0;i<segments;i++){
                    float a0=i*Mathf.PI*2/segments,a1=(i+1)*Mathf.PI*2/segments;
                    Gizmos.DrawLine(c+new Vector3(Mathf.Cos(a0),0,Mathf.Sin(a0))*m_ExclusionRadius,c+new Vector3(Mathf.Cos(a1),0,Mathf.Sin(a1))*m_ExclusionRadius);
                }
            }
            foreach(var (bounds,instances) in results){
                Vector3 regionOrigin=origin+(Vector3)(float3)bounds.Min;
                foreach(PcgInstance instance in instances){
                    Gizmos.color=PrototypeColors[math.clamp(instance.Prototype,0,PrototypeColors.Length-1)];
                    float radius=0.15f+0.35f*(instance.Rank/(float)uint.MaxValue);
                    Gizmos.DrawSphere(regionOrigin+(Vector3)instance.LocalPosition,radius*instance.Scale.x);
                }
            }
        }
    }
}
