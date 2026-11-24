using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Mathematics;
using UnityEngine;
using VirtualizedGeometry;

namespace VirtualGeometry.World{
    /// <summary>logical slotから12 B/元の32 Bの物理word領域へ写す。範囲はCell局所、UVは格子から復元する。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PlanetTerrainStorageRecord{
        public const int Stride=64;
        public Vector4 Minimum,Extent,FaceRange;
        public uint4 Control;
    }

    /// <summary>惑星の共有index用の混合pool。接地のCPU正本を保持し、保護から外れた32 B領域を再利用する。</summary>
    public sealed class PlanetTerrainVertexPool:IDisposable{
        public int GridQuads{get;}
        public int Capacity{get;}
        public int ExactCapacity{get;}
        public int SlotVertices{get;}
        public GraphicsBuffer Words{get;private set;}
        public GraphicsBuffer Records{get;private set;}
        public long GpuBytes=>WordCount*4L+(long)Capacity*PlanetTerrainStorageRecord.Stride;
        public long ExactCpuBytes{get;private set;}
        public int WordCount{get;}
        public int ExactUsed=>ExactCapacity-freeExact.Count;
        private readonly PlanetTerrainStorageRecord[] records;
        private readonly int[] exactOwners,exactBySlot;
        private readonly VirtualGeometryPackedVertex[][] exactCpu;
        private readonly Stack<int> freeExact=new Stack<int>();
        private readonly uint[] transfer;
        private readonly PlanetTerrainStorageRecord[] one=new PlanetTerrainStorageRecord[1];
        private readonly VirtualGeometryPackedVertex[] decoded;
        private int demoteCursor;
        private bool disposed;

        /// <summary>単一word bindingの上限からlogical slot数を決める。接地別枠も同じbindingへ含める。</summary>
        public static int ResolveCapacity(int wanted,int n,int exactSlots,long maximumBytes){
            if(wanted<1||exactSlots<0){throw new ArgumentOutOfRangeException();}
            if(n!=8&&n!=16){throw new ArgumentOutOfRangeException(nameof(n));}
            long vertices=(n+1L)*(n+5L);int low=0,high=wanted;
            while(low<high){int mid=low+(int)(((long)high-low+1)/2);long words=vertices*(3L*mid+8L*Math.Min(mid,exactSlots));
                if(words<=int.MaxValue&&words*4<=maximumBytes){low=mid;}else{high=mid-1;}}
            return low;
        }
        public PlanetTerrainVertexPool(int n,int capacity,int exactCapacity,long maximumStorageBytes){
            if(capacity<1||exactCapacity<0||exactCapacity>capacity||ResolveCapacity(capacity,n,exactCapacity,maximumStorageBytes)!=capacity){throw new ArgumentOutOfRangeException();}
            GridQuads=n;Capacity=capacity;ExactCapacity=exactCapacity;SlotVertices=(n+1)*(n+5);
            WordCount=checked(SlotVertices*(3*capacity+8*exactCapacity));
            records=new PlanetTerrainStorageRecord[capacity];exactBySlot=new int[capacity];Array.Fill(exactBySlot,-1);
            exactOwners=new int[exactCapacity];Array.Fill(exactOwners,-1);exactCpu=new VirtualGeometryPackedVertex[exactCapacity][];
            for(int i=exactCapacity-1;i>=0;i--){freeExact.Push(i);}
            transfer=new uint[SlotVertices*8];decoded=new VirtualGeometryPackedVertex[SlotVertices];
            try{Words=new GraphicsBuffer(GraphicsBuffer.Target.Structured,WordCount,4);Records=new GraphicsBuffer(GraphicsBuffer.Target.Structured,capacity,64);Records.SetData(records);}
            catch{Dispose();throw;}
        }
        public bool IsExact(int slot)=>!disposed&&(uint)slot<(uint)Capacity&&records[slot].Control.y==2;
        /// <summary>量子化半刻みだけでなくfloat復元の丸めも囲む余裕。exactを後で圧縮する場合にも使う。</summary>
        public float QuantizationPadding(int slot){
            var r=records[slot];double x=r.Extent.x,y=r.Extent.y,z=r.Extent.z;
            double scale=Math.Max(Math.Abs(r.Minimum.x)+x,Math.Max(Math.Abs(r.Minimum.y)+y,Math.Abs(r.Minimum.z)+z));
            return (float)(Math.Sqrt(x*x+y*y+z*z)/65535+scale*4e-7+1e-30);
        }
        private void Guard(int slot){if(disposed){throw new ObjectDisposedException(nameof(PlanetTerrainVertexPool));}if((uint)slot>=(uint)Capacity){throw new ArgumentOutOfRangeException(nameof(slot));}}
        private static uint Bits(float value)=>unchecked((uint)BitConverter.SingleToInt32Bits(value));
        private static float Float(uint value)=>BitConverter.Int32BitsToSingle(unchecked((int)value));
        private static bool Finite(Vector3 v)=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z);
        private Vector2 Uv(int local,Vector4 range){
            int side=GridQuads+1,grid=side*side,i,j;
            if(local<grid){i=local%side;j=local/side;}else{int edge=(local-grid)/side,t=(local-grid)%side;i=edge==1?GridQuads:edge==3?0:t;j=edge==0?0:edge==2?GridQuads:t;}
            return new Vector2(range.x+i*(range.z/GridQuads),range.y+j*(range.z/GridQuads));
        }
        /// <summary>全入力の検査後にuploadする。falseでは既存のreadyデータと割当を変更しない。</summary>
        public bool TryStore(int slot,VirtualGeometryPackedVertex[] input,bool exact,Vector4 faceRange,uint version,out VirtualGeometryPackedVertex[] stored,out string reason){
            Guard(slot);stored=null;reason=null;
            if(input==null||input.Length<SlotVertices){reason="vertex count mismatch";return false;}
            if(!float.IsFinite(faceRange.x)||!float.IsFinite(faceRange.y)||!float.IsFinite(faceRange.z)||faceRange.z<0){reason="invalid UV range";return false;}
            Vector3 low=Vector3.positiveInfinity,high=Vector3.negativeInfinity;
            for(int i=0;i<SlotVertices;i++){var v=input[i];if(!Finite(v.Position)||!Finite(v.Normal)||(v.Normal.x==0&&v.Normal.y==0&&v.Normal.z==0)||!float.IsFinite(v.UV.x)||!float.IsFinite(v.UV.y)){reason="non-finite vertex or zero normal";return false;}low=Vector3.Min(low,v.Position);high=Vector3.Max(high,v.Position);}
            Vector3 extent=high-low;
            // min+extentの丸めで元の最大頂点を外さない。範囲をclampして頂点を切り捨てない。
            for(int axis=0;axis<3;axis++){for(int step=0;step<8&&float.IsFinite(extent[axis])&&low[axis]+extent[axis]<high[axis];step++){extent[axis]=Float(Bits(extent[axis])+1);}}
            var bounds=new PlanetPackedTerrainBounds{Minimum=low,Extent=extent};
            if(!bounds.IsValid){reason="invalid quantization extent";return false;}
            int prior=exactBySlot[slot],physical=prior;
            if(exact&&physical<0&&freeExact.Count==0){reason="exact contact slot capacity exhausted";return false;}
            int words=exact?8:3;
            for(int i=0;i<SlotVertices;i++){
                var v=input[i];int at=i*words;
                if(exact){transfer[at]=Bits(v.Position.x);transfer[at+1]=Bits(v.Position.y);transfer[at+2]=Bits(v.Position.z);transfer[at+3]=Bits(v.Normal.x);transfer[at+4]=Bits(v.Normal.y);transfer[at+5]=Bits(v.Normal.z);transfer[at+6]=Bits(v.UV.x);transfer[at+7]=Bits(v.UV.y);}
                else{
                    if(!PlanetPackedTerrainCodec.TryPack(v.Position,v.Normal,in bounds,0,out var packed)||!PlanetPackedTerrainCodec.TryUnpack(in packed,in bounds,out var p,out var normal)){reason="vertex encoding failed";return false;}
                    transfer[at]=packed.A;transfer[at+1]=packed.B;transfer[at+2]=packed.C;decoded[i]=new VirtualGeometryPackedVertex(p,normal,Uv(i,faceRange));
                }
            }
            if(exact){
                if(physical<0){physical=freeExact.Peek();}
                if(exactCpu[physical]==null){exactCpu[physical]=new VirtualGeometryPackedVertex[SlotVertices];ExactCpuBytes+=(long)SlotVertices*32;}
            }
            int wordBase=exact?checked(Capacity*SlotVertices*3+physical*SlotVertices*8):slot*SlotVertices*3;
            var record=new PlanetTerrainStorageRecord{Minimum=bounds.Minimum,Extent=bounds.Extent,FaceRange=faceRange,Control=new uint4((uint)wordBase,exact?2u:1u,version,0)};
            Words.SetData(transfer,0,wordBase,SlotVertices*words);one[0]=record;Records.SetData(one,0,slot,1);
            if(exact){if(prior<0){freeExact.Pop();exactBySlot[slot]=physical;exactOwners[physical]=slot;}Array.Copy(input,exactCpu[physical],SlotVertices);stored=input;}
            else{if(prior>=0){exactBySlot[slot]=-1;exactOwners[prior]=-1;freeExact.Push(prior);}stored=decoded;}
            records[slot]=record;return true;
        }
        /// <summary>生成→圧縮の完了後だけCPU側のrecordを受理する。bufferの再uploadや同期readbackはしない。</summary>
        public bool TryAcceptGpuRecord(int slot,in PlanetTerrainStorageRecord record,uint version,uint epoch,Vector4 faceRange,out string reason){
            reason=null;
            if(disposed||(uint)slot>=(uint)Capacity){reason="retired or invalid packed pool";return false;}
            var bounds=new PlanetPackedTerrainBounds{Minimum=record.Minimum,Extent=record.Extent};
            if(version==0||epoch==0||record.Control.x!=(uint)(slot*SlotVertices*3)||record.Control.y!=1||record.Control.z!=version||record.Control.w!=epoch||
                !bounds.IsValid||record.Minimum.w!=0||record.Extent.w!=0||!record.FaceRange.Equals(faceRange)||
                !float.IsFinite(faceRange.x)||!float.IsFinite(faceRange.y)||!float.IsFinite(faceRange.z)||faceRange.z<0||faceRange.w!=0||exactBySlot[slot]>=0){
                reason="GPU packed metadata does not match the generation lease";return false;
            }
            records[slot]=record;return true;
        }
        /// <summary>接地から外れた32 BのCPU正本を圧縮して枠を返す。通常frameのGPU同期読取りは不要。</summary>
        public bool TryDemoteOne(Func<int,bool> mustRemainExact){
            if(mustRemainExact==null){throw new ArgumentNullException(nameof(mustRemainExact));}
            for(int i=0;i<ExactCapacity;i++){
                int physical=demoteCursor;demoteCursor=(demoteCursor+1)%ExactCapacity;int slot=exactOwners[physical];
                if(slot<0||mustRemainExact(slot)){continue;}var r=records[slot];
                if(TryStore(slot,exactCpu[physical],false,r.FaceRange,r.Control.z,out _,out _)){return true;}
            }
            return false;
        }
        public void Release(int slot){Guard(slot);int physical=exactBySlot[slot];if(physical>=0){exactBySlot[slot]=-1;exactOwners[physical]=-1;freeExact.Push(physical);}records[slot]=default;}
        /// <summary>検証用の同期readback。32 B領域は位置・法線・UVを元のbitで返す。</summary>
        public VirtualGeometryPackedVertex[] Readback(int slot){
            Guard(slot);var r=records[slot];if(r.Control.y!=1&&r.Control.y!=2){throw new InvalidOperationException("slot has no stored vertices");}
            int words=r.Control.y==2?8:3;var data=new uint[SlotVertices*words];Words.GetData(data,0,(int)r.Control.x,data.Length);var result=new VirtualGeometryPackedVertex[SlotVertices];
            var bounds=new PlanetPackedTerrainBounds{Minimum=r.Minimum,Extent=r.Extent};
            for(int i=0;i<result.Length;i++){int at=i*words;
                if(words==8){result[i]=new VirtualGeometryPackedVertex(new Vector3(Float(data[at]),Float(data[at+1]),Float(data[at+2])),new Vector3(Float(data[at+3]),Float(data[at+4]),Float(data[at+5])),new Vector2(Float(data[at+6]),Float(data[at+7])));}
                else{var packed=new PlanetPackedTerrainVertex{A=data[at],B=data[at+1],C=data[at+2]};if(!PlanetPackedTerrainCodec.TryUnpack(in packed,in bounds,out var p,out var normal)){throw new InvalidOperationException("invalid stored vertex");}result[i]=new VirtualGeometryPackedVertex(p,normal,Uv(i,r.FaceRange));}
            }
            return result;
        }
        public void Dispose(){if(disposed){return;}disposed=true;Words?.Dispose();Words=null;Records?.Dispose();Records=null;freeExact.Clear();Array.Clear(exactCpu,0,exactCpu.Length);}
    }
}
