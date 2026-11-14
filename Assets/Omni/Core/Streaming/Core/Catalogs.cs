using System;
using System.Collections.Generic;

namespace Omni.Streaming{
    /// <summary>
    /// メモリ上のカタログ(テスト・合成データ・小さなデータ用)。登録したキーは Found、<see cref="MarkAbsent"/> したキーは Absent、
    /// それ以外は <see cref="UnknownKeys"/> の答え(既定は Absent: このカタログが全体の正本という扱い)。
    /// <see cref="PendingPumps"/> 回の Pump が終わるまで、全キーが Pending を返す(目録の遅延読み込みの再現)。
    /// </summary>
    public sealed class InMemoryCatalog:ICatalog{
        private readonly Dictionary<StreamKey,CatalogEntry> entries=new Dictionary<StreamKey,CatalogEntry>();
        private readonly HashSet<StreamKey> absent=new HashSet<StreamKey>();

        public CatalogLookup UnknownKeys=CatalogLookup.Absent;
        public int PendingPumps;
        public int PumpCount{get;private set;}
        public int LookupCount{get;private set;}

        public void Add(in StreamKey key,in CatalogEntry entry){
            this.entries[key]=entry;this.absent.Remove(key);
        }

        public void MarkAbsent(in StreamKey key){
            this.entries.Remove(key);this.absent.Add(key);
        }

        public bool Remove(in StreamKey key)=>this.entries.Remove(key)|this.absent.Remove(key);

        public CatalogLookup Lookup(in StreamKey key,out CatalogEntry entry){
            this.LookupCount++;
            entry=default;
            if(this.PumpCount<this.PendingPumps){return CatalogLookup.Pending;}
            if(this.entries.TryGetValue(key,out entry)){return CatalogLookup.Found;}
            if(this.absent.Contains(key)){return CatalogLookup.Absent;}
            return this.UnknownKeys;
        }

        public void Pump(){this.PumpCount++;}
    }

    /// <summary>層ごとに別のカタログへ振り分ける。登録の無い層は Unavailable(取得手段が無い)。</summary>
    public sealed class LayeredCatalog:ICatalog{
        private readonly Dictionary<uint,ICatalog> layers=new Dictionary<uint,ICatalog>();

        public void Set(uint layer,ICatalog catalog){
            if(catalog==null){throw new ArgumentNullException(nameof(catalog));}
            this.layers[layer]=catalog;
        }

        public bool Remove(uint layer)=>this.layers.Remove(layer);

        public CatalogLookup Lookup(in StreamKey key,out CatalogEntry entry){
            if(this.layers.TryGetValue(key.Layer,out ICatalog catalog)){return catalog.Lookup(in key,out entry);}
            entry=default;
            return CatalogLookup.Unavailable;
        }

        public void Pump(){
            foreach(KeyValuePair<uint,ICatalog> pair in this.layers){pair.Value.Pump();}
        }
    }
}
