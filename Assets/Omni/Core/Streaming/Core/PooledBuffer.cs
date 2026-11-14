using System;
using System.Collections.Generic;
using System.Threading;

namespace Omni.Streaming{
    /// <summary>
    /// 参照カウントつきのバイト列。所有者(取得元・ストア・利用者)が <see cref="Retain"/>/<see cref="Release"/> で寿命を共有する。
    /// 参照が 0 になると <see cref="OnReleased"/> が呼ばれ、プールへ戻る(または解放される)。0 になった後は使えない。
    /// 派生クラスは Memory の実体(byte[]、NativeArray など)を決める。
    /// </summary>
    public abstract class PooledBuffer{
        private int references=1;

        public abstract Memory<byte> Memory{get;}
        public int Length=>this.Memory.Length;
        public int ReferenceCount=>Volatile.Read(ref this.references);

        public ReadOnlyMemory<byte> ReadOnlyMemory=>this.Memory;

        public PooledBuffer Retain(){
            int count;
            do{
                count=Volatile.Read(ref this.references);
                if(count<=0){throw new ObjectDisposedException(nameof(PooledBuffer));}
            }while(Interlocked.CompareExchange(ref this.references,count+1,count)!=count);
            return this;
        }

        public void Release(){
            int count=Interlocked.Decrement(ref this.references);
            if(count==0){this.OnReleased();}
            else if(count<0){Interlocked.Increment(ref this.references);throw new InvalidOperationException("The buffer was released too many times.");}
        }

        protected abstract void OnReleased();

        /// <summary>[offset, offset+length) を指す、同じ寿命を共有する view(親を保持する)。コピーしない。</summary>
        public PooledBuffer Slice(int offset,int length){
            if(offset<0||length<0||offset+(long)length>this.Length){throw new ArgumentOutOfRangeException(nameof(offset));}
            return new SlicedBuffer(this,offset,length);
        }

        private sealed class SlicedBuffer:PooledBuffer{
            private readonly PooledBuffer parent;
            private readonly int offset;
            private readonly int length;
            public SlicedBuffer(PooledBuffer parent,int offset,int length){this.parent=parent.Retain();this.offset=offset;this.length=length;}
            public override Memory<byte> Memory=>this.parent.Memory.Slice(this.offset,this.length);
            protected override void OnReleased(){this.parent.Release();}
        }
    }

    /// <summary>バイト列の借り出し先。実装は借りたバッファの <see cref="PooledBuffer.Release"/> で戻る先を決める。</summary>
    public abstract class BufferPool{
        /// <summary>length byte 以上を指す Memory を持つバッファ(Length は length ちょうど)。参照は 1。</summary>
        public abstract PooledBuffer Rent(int length);
    }

    /// <summary>byte[] の既定のプール。2 の冪の大きさごとに返却を溜め、溜める総量に上限を持つ。</summary>
    public sealed class ArrayBufferPool:BufferPool{
        private readonly long retainLimitBytes;
        private readonly Dictionary<int,Stack<byte[]>> free=new Dictionary<int,Stack<byte[]>>();
        private long retainedBytes;
        private readonly object gate=new object();

        public ArrayBufferPool(long retainLimitBytes=64L*1024*1024){
            if(retainLimitBytes<0){throw new ArgumentOutOfRangeException(nameof(retainLimitBytes));}
            this.retainLimitBytes=retainLimitBytes;
        }

        public long RetainedBytes{get{lock(this.gate){return this.retainedBytes;}}}

        public static int SizeClass(int length){
            if(length<=0){return 0;}
            if(length<=256){return 256;}
            uint v=(uint)(length-1);
            v|=v>>1;v|=v>>2;v|=v>>4;v|=v>>8;v|=v>>16;
            if(v>=0x40000000u){return length;}
            return (int)(v+1);
        }

        public override PooledBuffer Rent(int length){
            if(length<0){throw new ArgumentOutOfRangeException(nameof(length));}
            int size=SizeClass(length);
            byte[] array=null;
            lock(this.gate){
                if(this.free.TryGetValue(size,out Stack<byte[]> stack)&&stack.Count>0){
                    array=stack.Pop();this.retainedBytes-=array.Length;
                }
            }
            return new ArrayBuffer(this,array??new byte[size],length);
        }

        private void Return(byte[] array){
            lock(this.gate){
                if(this.retainedBytes+array.Length>this.retainLimitBytes){return;}
                if(!this.free.TryGetValue(array.Length,out Stack<byte[]> stack)){stack=new Stack<byte[]>();this.free.Add(array.Length,stack);}
                stack.Push(array);this.retainedBytes+=array.Length;
            }
        }

        private sealed class ArrayBuffer:PooledBuffer{
            private readonly ArrayBufferPool owner;
            private byte[] array;
            private readonly int length;
            public ArrayBuffer(ArrayBufferPool owner,byte[] array,int length){this.owner=owner;this.array=array;this.length=length;}
            public override Memory<byte> Memory=>new Memory<byte>(this.array,0,this.length);
            protected override void OnReleased(){
                byte[] returned=this.array;this.array=null;
                if(returned!=null&&returned.Length>0){this.owner.Return(returned);}
            }
        }
    }
}
