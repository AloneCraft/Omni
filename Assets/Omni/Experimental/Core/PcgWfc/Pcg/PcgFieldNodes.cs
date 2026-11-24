using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PcgWfc.Pcg{
    /// <summary>場の値としきい値の比べ方。</summary>
    public enum PcgCompare{
        /// <summary>丸めた値 ≥ しきい値 の点を残す。</summary>
        AtLeast,
        /// <summary>丸めた値 &lt; しきい値 の点を残す。</summary>
        Below,
    }

    /// <summary>
    /// 場の値で点をふるう。値は Step の刻みの整数に丸めてから、整数のしきい値と比べる(構造の判断を浮動小数に任せない)。
    /// 「置かない範囲」も、この部品で表す(範囲の中で 1、外で 0 を返す場を渡し、Below 1 を残す)。
    /// 場が有限でない値を返したら、生成は失敗する(黙って捨てたり残したりしない)。
    /// Burst で動かすには、使う側が具体的な型を [assembly: RegisterGenericJobType(typeof(FieldFilterNode&lt;T&gt;.FilterJob))] で登録する。
    /// 登録しなければ、同じ結果のまま Burst を使わずに動く。
    /// </summary>
    public sealed class FieldFilterNode<TField>:PcgNode where TField:struct,IScalarField{
        public TField Field{get;}
        public float Step{get;}
        public int Threshold{get;}
        public PcgCompare Compare{get;}

        public FieldFilterNode(uint id,TField field,float step,int threshold,PcgCompare compare):base(id){
            if(!(step>0)||float.IsInfinity(step)){throw new ArgumentOutOfRangeException(nameof(step));}
            Field=field;Step=step;Threshold=threshold;Compare=compare;
        }

        internal override JobHandle Schedule(in PcgContext context,PcgBuffers buffers,bool inline){
            var job=new FilterJob{Field=Field,Step=Step,Threshold=Threshold,KeepAtLeast=Compare==PcgCompare.AtLeast,Points=buffers.Points,Failures=buffers.Failures};
            if(inline){job.Run();return default;}
            return job.Schedule();
        }

        [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard)]
        public struct FilterJob:IJob{
            public TField Field;
            public float Step;
            public int Threshold;
            public bool KeepAtLeast;
            public PointSet Points;
            public NativeReference<int> Failures;
            public void Execute(){
                int kept=0,failures=0;
                for(int i=0;i<Points.Length;i++){
                    if(!PcgQuantize.TryQuantize(Field.Sample(Points.World[i]),Step,out int q)){failures++;continue;}
                    if((q>=Threshold)!=KeepAtLeast){continue;}
                    Points.Move(i,kept);kept++;
                }
                Points.Truncate(kept);
                Failures.Value+=failures;
            }
        }
    }

    /// <summary>
    /// 点を場の高さに載せる(配置の空間の Y = 場の値)。連続の値なので丸めない。
    /// 場が有限でない値を返したら、生成は失敗する。Burst の登録は <see cref="FieldFilterNode{TField}"/> と同じ。
    /// </summary>
    public sealed class ProjectHeightNode<TField>:PcgNode where TField:struct,IScalarField{
        public TField Field{get;}
        public ProjectHeightNode(uint id,TField field):base(id){Field=field;}

        internal override JobHandle Schedule(in PcgContext context,PcgBuffers buffers,bool inline){
            var job=new ProjectJob{Field=Field,MinY=context.Bounds.Min.y,Points=buffers.Points,Failures=buffers.Failures};
            if(inline){job.Run();return default;}
            return job.Schedule();
        }

        [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard)]
        public struct ProjectJob:IJob{
            public TField Field;
            public double MinY;
            public PointSet Points;
            public NativeReference<int> Failures;
            public void Execute(){
                int failures=0;
                for(int i=0;i<Points.Length;i++){
                    float height=Field.Sample(Points.World[i]);
                    if(!math.isfinite(height)){failures++;continue;}
                    double3 world=Points.World[i];world.y=height;Points.World[i]=world;
                    float3 local=Points.Position[i];local.y=(float)(height-MinY);Points.Position[i]=local;
                }
                Failures.Value+=failures;
            }
        }
    }
}
