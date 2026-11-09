using System;
using System.Collections.Generic;

namespace Omni.Streaming{
    /// <summary>
    /// メモリ上の内容ストア。合計バイト数の予算を超えたら、使われていない(最後に触れたのが古い)ものから外す。
    /// 外すのはストア自身の参照だけで、利用者が取り出して持っているバッファは、その利用者が戻すまで生きる。
    /// </summary>
    public sealed class MemoryStore:IContentStore{
        private sealed class Entry{public ContentId Id;public PooledBuffer Buffer;}
        private readonly Dictionary<ContentId,LinkedListNode<Entry>> map=new Dictionary<ContentId,LinkedListNode<Entry>>();
        // 先頭が最近、末尾が最も古い。
        private readonly LinkedList<Entry> order=new LinkedList<Entry>();
        private long budgetBytes;
        private long used;

        public MemoryStore(long budgetBytes){
            if(budgetBytes<0){throw new ArgumentOutOfRangeException(nameof(budgetBytes));}
            this.budgetBytes=budgetBytes;
        }

        /// <summary>所有threadから予算を変更する。既存leaseは維持する。</summary>
        public void SetBudget(long bytes){
            if(bytes<0)throw new ArgumentOutOfRangeException(nameof(bytes));
            this.budgetBytes=bytes;
            while(this.used>bytes&&this.order.Last!=null)this.RemoveNode(this.order.Last);
        }
        public long UsedBytes=>this.used;
        public int Count=>this.map.Count;
        public long Evictions{get;private set;}

        public bool Contains(in ContentId id)=>this.map.ContainsKey(id);

        public bool TryGet(in ContentId id,out PooledBuffer buffer){
            buffer=null;
            if(!this.map.TryGetValue(id,out LinkedListNode<Entry> node)){return false;}
            this.order.Remove(node);this.order.AddFirst(node);
            buffer=node.Value.Buffer.Retain();
            return true;
        }

        public void Put(in ContentId id,PooledBuffer buffer){
            if(buffer==null){throw new ArgumentNullException(nameof(buffer));}
            if(this.map.TryGetValue(id,out LinkedListNode<Entry> existing)){
                this.order.Remove(existing);this.order.AddFirst(existing);
                return;
            }
            if(buffer.Length>this.budgetBytes){return;}
            var node=new LinkedListNode<Entry>(new Entry{Id=id,Buffer=buffer.Retain()});
            this.order.AddFirst(node);this.map.Add(id,node);this.used+=buffer.Length;
            while(this.used>this.budgetBytes&&this.order.Last!=null&&this.order.Last!=node){
                this.RemoveNode(this.order.Last);this.Evictions++;
            }
        }

        public bool Remove(in ContentId id){
            if(!this.map.TryGetValue(id,out LinkedListNode<Entry> node)){return false;}
            this.RemoveNode(node);
            return true;
        }

        public bool RequiresVerification=>false;

        public void Clear(){
            while(this.order.Last!=null){this.RemoveNode(this.order.Last);}
        }

        private void RemoveNode(LinkedListNode<Entry> node){
            this.order.Remove(node);this.map.Remove(node.Value.Id);this.used-=node.Value.Buffer.Length;
            node.Value.Buffer.Release();
        }
    }

    /// <summary>
    /// 段を重ねた内容ストア。取り出しは先頭の段から順に探し、後ろの段で見つけたら前の段へ移す(昇格)。保存はすべての段に書く。
    /// 例: メモリ(速い・小さい)→ ディスク(遅い・大きい)。
    /// </summary>
    public sealed class TieredStore:IContentStore{
        private readonly IContentStore[] tiers;

        public TieredStore(params IContentStore[] tiers){
            if(tiers==null||tiers.Length==0){throw new ArgumentException("At least one tier is required.",nameof(tiers));}
            for(int i=0;i<tiers.Length;i++){if(tiers[i]==null){throw new ArgumentNullException(nameof(tiers));}}
            this.tiers=(IContentStore[])tiers.Clone();
        }

        public int TierCount=>this.tiers.Length;
        public long UsedBytes{get{long sum=0;for(int i=0;i<this.tiers.Length;i++){sum+=this.tiers[i].UsedBytes;}return sum;}}

        public bool Contains(in ContentId id){
            for(int i=0;i<this.tiers.Length;i++){if(this.tiers[i].Contains(in id)){return true;}}
            return false;
        }

        public bool Remove(in ContentId id){
            bool removed=false;
            for(int i=0;i<this.tiers.Length;i++){removed|=this.tiers[i].Remove(in id);}
            return removed;
        }

        public bool RequiresVerification{get{for(int i=0;i<this.tiers.Length;i++){if(this.tiers[i].RequiresVerification){return true;}}return false;}}

        public bool TryGet(in ContentId id,out PooledBuffer buffer){
            for(int i=0;i<this.tiers.Length;i++){
                if(!this.tiers[i].TryGet(in id,out buffer)){continue;}
                for(int j=0;j<i;j++){this.tiers[j].Put(in id,buffer);}
                return true;
            }
            buffer=null;
            return false;
        }

        public void Put(in ContentId id,PooledBuffer buffer){
            for(int i=0;i<this.tiers.Length;i++){this.tiers[i].Put(in id,buffer);}
        }
    }
}
