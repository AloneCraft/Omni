using System;
using Unity.Collections;
using Unity.Mathematics;

namespace PcgWfc{
    /// <summary>
    /// 点の列(列ごとの配列)。PCG の部品が受け渡す入れ物。Burst の Job がそのまま読み書きする。
    /// World は配置の空間の座標(double)、Position は区画の原点からの差(float、出力用)。
    /// Rank は細かさの段と間引きの順位(大きいほど優先)、StableId は作り直しても変わらない点の ID。
    /// 使い回す前提: <see cref="Clear"/> で長さを 0 に戻し、確保した容量は残す。
    /// </summary>
    public struct PointSet:IDisposable{
        public NativeList<double3> World;
        public NativeList<float3> Position;
        public NativeList<quaternion> Rotation;
        public NativeList<float3> Scale;
        public NativeList<uint> Rank;
        public NativeList<ulong> StableId;
        public NativeList<int> Prototype;

        public PointSet(int capacity,Allocator allocator){
            World=new NativeList<double3>(capacity,allocator);
            Position=new NativeList<float3>(capacity,allocator);
            Rotation=new NativeList<quaternion>(capacity,allocator);
            Scale=new NativeList<float3>(capacity,allocator);
            Rank=new NativeList<uint>(capacity,allocator);
            StableId=new NativeList<ulong>(capacity,allocator);
            Prototype=new NativeList<int>(capacity,allocator);
        }
        public bool IsCreated=>World.IsCreated;
        public int Length=>World.Length;

        public void Clear(){
            World.Clear();Position.Clear();Rotation.Clear();Scale.Clear();Rank.Clear();StableId.Clear();Prototype.Clear();
        }

        public void Add(double3 world,float3 position,uint rank,ulong stableId){
            World.Add(world);Position.Add(position);Rotation.Add(quaternion.identity);Scale.Add(new float3(1));
            Rank.Add(rank);StableId.Add(stableId);Prototype.Add(-1);
        }

        /// <summary>from 番目の点を to 番目へ写す(残す点を前へ詰めるのに使う。to ≤ from)。</summary>
        public void Move(int from,int to){
            if(from==to){return;}
            World[to]=World[from];Position[to]=Position[from];Rotation[to]=Rotation[from];Scale[to]=Scale[from];
            Rank[to]=Rank[from];StableId[to]=StableId[from];Prototype[to]=Prototype[from];
        }

        /// <summary>長さを length に縮める(前へ詰めた後に呼ぶ)。</summary>
        public void Truncate(int length){
            World.Length=length;Position.Length=length;Rotation.Length=length;Scale.Length=length;
            Rank.Length=length;StableId.Length=length;Prototype.Length=length;
        }

        public void Dispose(){
            if(World.IsCreated){World.Dispose();}
            if(Position.IsCreated){Position.Dispose();}
            if(Rotation.IsCreated){Rotation.Dispose();}
            if(Scale.IsCreated){Scale.Dispose();}
            if(Rank.IsCreated){Rank.Dispose();}
            if(StableId.IsCreated){StableId.Dispose();}
            if(Prototype.IsCreated){Prototype.Dispose();}
        }
    }

    /// <summary>置いた記録。形は持たない(原型の番号と姿勢だけ)。形にするのは使う側。</summary>
    public struct PcgInstance{
        public RegionId Region;
        /// <summary>区画の原点からの位置(配置の空間の単位)。</summary>
        public float3 LocalPosition;
        public quaternion Rotation;
        public float3 Scale;
        public int Prototype;
        /// <summary>作り直しても変わらない ID(どの区画の作り方でも同じ点は同じ値)。</summary>
        public ulong StableId;
        public uint Rank;
    }

    /// <summary>場: 配置の空間の位置 → 値(高さ、湿り気、置かない範囲など)。Burst から呼べるよう、構造体で実装して型引数で渡す。</summary>
    public interface IScalarField{
        float Sample(double3 world);
    }

    /// <summary>構造を決める判断に使う、整数への丸め。</summary>
    public static class PcgQuantize{
        /// <summary>
        /// value を step の刻みの整数に丸める(切り捨て)。しきい値との比較は、この整数どうしで行う。
        /// 有限でない値(NaN、無限大)は false を返す。呼び出し側は失敗として扱い、黙って別の値にしない。
        /// </summary>
        public static bool TryQuantize(float value,float step,out int quantized){
            quantized=0;
            if(!math.isfinite(value)){return false;}
            double scaled=math.floor((double)value/step);
            if(scaled<int.MinValue||scaled>int.MaxValue){return false;}
            quantized=(int)scaled;
            return true;
        }
    }

    /// <summary>生成の状態。</summary>
    public enum PcgStatus{
        /// <summary>まだ始めていない。</summary>
        Idle,
        /// <summary>途中(次の Step で続く)。</summary>
        Pending,
        /// <summary>完了した。</summary>
        Ready,
        /// <summary>失敗した(理由は FailureReason)。黙って別の結果を出さない。</summary>
        Failed,
    }
}
