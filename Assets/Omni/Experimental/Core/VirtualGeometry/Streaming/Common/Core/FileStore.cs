using System;
using System.Collections.Generic;
using System.IO;

namespace Omni.Streaming{
    /// <summary>
    /// ディスク(またはブラウザの IndexedDB を背にしたファイルシステム)上の内容ストア。中身は内容 ID を名前にしたファイルで、
    /// 書き込みは一時ファイルに書いてから名前を付け替える(途中で止まっても壊れたファイルを名乗らない)。
    /// 合計バイト数が予算を超えたら、使われていない古いファイルから消す。起動時にディレクトリを1回数え上げて索引を作る。
    /// 書き込み後に壊れうる保存先なので <see cref="RequiresVerification"/> は true(host が取り出し時に ID を照合する)。
    /// 保存の失敗(容量不足・書き込み禁止など)は黙って捨てる(キャッシュなので)。<see cref="Failures"/> で数える。
    /// </summary>
    public sealed class FileStore:IContentStore{
        public StreamingTraceContext Diagnostics{get;set;}
        private sealed class Item{public long Size;public long Access;}
        private readonly string directory;
        private readonly long budgetBytes;
        private readonly BufferPool pool;
        private readonly Action changed;
        private readonly Dictionary<ContentId,Item> index=new Dictionary<ContentId,Item>();
        private long used;
        private long accessCounter;

        /// <param name="changed">ファイルを書いた・消した後に呼ぶ(WebGL でファイルシステムの保存を促す、など。呼び手が間引く)。</param>
        public FileStore(string directory,long budgetBytes,BufferPool pool,Action changed=null,StreamingTraceContext diagnostics=null){
            this.Diagnostics=diagnostics;
            if(string.IsNullOrEmpty(directory)){throw new ArgumentException("A directory is required.",nameof(directory));}
            if(budgetBytes<0){throw new ArgumentOutOfRangeException(nameof(budgetBytes));}
            this.directory=directory;this.budgetBytes=budgetBytes;this.pool=pool??throw new ArgumentNullException(nameof(pool));this.changed=changed;
            Directory.CreateDirectory(directory);
            this.Scan();
        }

        public bool RequiresVerification=>true;
        public long UsedBytes=>this.used;
        public int Count=>this.index.Count;
        public long Failures{get;private set;}
        public long Evictions{get;private set;}
        public string DirectoryPath=>this.directory;

        private string PathOf(in ContentId id){
            string name=id.ToString();
            return Path.Combine(this.directory,name.Substring(0,2),name+".bin");
        }

        private void Scan(){
            using var trace=this.Diagnostics?.Measure(StreamingPhase.CacheScan)??default;
            var found=new List<KeyValuePair<DateTime,KeyValuePair<ContentId,long>>>();
            foreach(string sub in System.IO.Directory.EnumerateDirectories(this.directory)){
                foreach(string file in System.IO.Directory.EnumerateFiles(sub)){
                    string name=Path.GetFileName(file);
                    try{
                        if(name.EndsWith(".tmp",StringComparison.Ordinal)){File.Delete(file);continue;}
                        if(!name.EndsWith(".bin",StringComparison.Ordinal)||!ContentId.TryParse(name.Substring(0,name.Length-4),out ContentId id)){continue;}
                        var info=new FileInfo(file);
                        found.Add(new KeyValuePair<DateTime,KeyValuePair<ContentId,long>>(info.LastWriteTimeUtc,new KeyValuePair<ContentId,long>(id,info.Length)));
                    }catch(IOException){this.Failures++;}
                    catch(UnauthorizedAccessException){this.Failures++;}
                }
            }
            // 古いものほど小さい access 番号にする(更新時刻の順)。
            found.Sort((a,b)=>a.Key.CompareTo(b.Key));
            foreach(KeyValuePair<DateTime,KeyValuePair<ContentId,long>> pair in found){
                this.index[pair.Value.Key]=new Item{Size=pair.Value.Value,Access=++this.accessCounter};
                this.used+=pair.Value.Value;
            }
            this.Trim();
        }

        /// <summary>worker開始前に取得する索引snapshot。以後のdisk操作は同じworkerだけが行う。</summary>
        public List<KeyValuePair<ContentId,long>> SnapshotInventory(){var items=new List<KeyValuePair<ContentId,long>>(this.index.Count);foreach(var item in this.index)items.Add(new KeyValuePair<ContentId,long>(item.Key,item.Value.Size));return items;}
        public bool Contains(in ContentId id)=>this.index.ContainsKey(id);

        public bool TryGet(in ContentId id,out PooledBuffer buffer){
            using var trace=this.Diagnostics?.Measure(StreamingPhase.CacheRead,default,id)??default;
            buffer=null;
            if(!this.index.TryGetValue(id,out Item item)){return false;}
            string path=this.PathOf(in id);
            try{
                using(FileStream stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                    if(stream.Length!=item.Size||stream.Length>int.MaxValue){this.Drop(in id,item,path);return false;}
                    PooledBuffer rented=this.pool.Rent((int)stream.Length);
                    try{
                        int read=0;
                        Memory<byte> memory=rented.Memory;
                        while(read<memory.Length){
                            int n=stream.Read(memory.Span.Slice(read));
                            if(n<=0){rented.Release();this.Drop(in id,item,path);return false;}
                            read+=n;
                        }
                    }catch{rented.Release();throw;}
                    item.Access=++this.accessCounter;
                    buffer=rented;
                    return true;
                }
            }catch(IOException){this.Failures++;this.Drop(in id,item,path);return false;}
            catch(UnauthorizedAccessException){this.Failures++;this.Drop(in id,item,path);return false;}
        }

        public void Put(in ContentId id,PooledBuffer buffer){
            using var trace=this.Diagnostics?.Measure(StreamingPhase.CacheWrite,default,id,buffer?.Length??0)??default;
            if(buffer==null){throw new ArgumentNullException(nameof(buffer));}
            if(this.index.TryGetValue(id,out Item existing)){existing.Access=++this.accessCounter;return;}
            if(buffer.Length>this.budgetBytes){return;}
            string path=this.PathOf(in id);
            string temp=path+".tmp";
            try{
                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path));
                using(FileStream stream=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None)){
                    stream.Write(buffer.ReadOnlyMemory.Span);
                }
                if(File.Exists(path)){File.Delete(path);}
                File.Move(temp,path);
            }catch(IOException){this.Failures++;this.TryDelete(temp);return;}
            catch(UnauthorizedAccessException){this.Failures++;this.TryDelete(temp);return;}
            this.index[id]=new Item{Size=buffer.Length,Access=++this.accessCounter};
            this.used+=buffer.Length;
            this.Trim();
            this.changed?.Invoke();
        }

        public bool Remove(in ContentId id){
            if(!this.index.TryGetValue(id,out Item item)){return false;}
            this.Drop(in id,item,this.PathOf(in id));
            this.changed?.Invoke();
            return true;
        }

        /// <summary>全部消す(試験台の「ストアを空にする」など)。消した数を返す。</summary>
        public int Clear(){
            if(this.index.Count==0){return 0;}
            var ids=new List<ContentId>(this.index.Keys);
            for(int i=0;i<ids.Count;i++){
                ContentId id=ids[i];
                this.Drop(in id,this.index[id],this.PathOf(in id));
            }
            this.changed?.Invoke();
            return ids.Count;
        }

        private void Drop(in ContentId id,Item item,string path){
            this.index.Remove(id);this.used-=item.Size;
            this.TryDelete(path);
        }

        private void TryDelete(string path){
            try{if(File.Exists(path)){File.Delete(path);}}
            catch(IOException){this.Failures++;}
            catch(UnauthorizedAccessException){this.Failures++;}
        }

        private void Trim(){
            using var trace=this.Diagnostics?.Measure(StreamingPhase.CacheTrim)??default;
            if(this.used<=this.budgetBytes){return;}
            var order=new List<KeyValuePair<ContentId,Item>>(this.index);
            order.Sort((a,b)=>a.Value.Access.CompareTo(b.Value.Access));
            for(int i=0;i<order.Count&&this.used>this.budgetBytes;i++){
                ContentId id=order[i].Key;
                this.Drop(in id,order[i].Value,this.PathOf(in id));
                this.Evictions++;
            }
        }
    }

    /// <summary>
    /// ファイルから範囲を読む取得元(Container は <see cref="Add"/> した順の番号)。読みは呼び出し内で同期的に済ませる
    /// (ローカルの SSD や IndexedDB 上のファイルでは小さな範囲の読みは短い。遅い保存先は別の取得元にする)。
    /// </summary>
    public sealed class FileByteSource:IByteSource{
        public StreamingTraceContext Diagnostics{get;set;}
        private readonly List<string> paths=new List<string>();

        public ByteSourceInfo Info=>new ByteSourceInfo("file",true);

        public int Add(string path){
            if(string.IsNullOrEmpty(path)){throw new ArgumentException("A path is required.",nameof(path));}
            this.paths.Add(path);
            return this.paths.Count-1;
        }

        public IByteRequest Begin(in ByteLocation location,BufferPool pool){
            using var trace=this.Diagnostics?.Measure(StreamingPhase.LocalRead,default,default,location.Length,location)??default;
            if(location.Container<0||location.Container>=this.paths.Count){return CompletedByteRequest.Failure("unknown container "+location.Container);}
            string path=this.paths[location.Container];
            try{
                using(FileStream stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
                    if(location.End>stream.Length){return CompletedByteRequest.Failure("range "+location+" is outside "+path+" ("+stream.Length+" bytes)");}
                    stream.Seek(location.Offset,SeekOrigin.Begin);
                    PooledBuffer buffer=pool.Rent(location.Length);
                    try{
                        Memory<byte> memory=buffer.Memory;
                        int read=0;
                        while(read<memory.Length){
                            int n=stream.Read(memory.Span.Slice(read));
                            if(n<=0){buffer.Release();return CompletedByteRequest.Failure("unexpected end of "+path);}
                            read+=n;
                        }
                    }catch{buffer.Release();throw;}
                    return CompletedByteRequest.Success(buffer);
                }
            }catch(IOException error){return CompletedByteRequest.Failure(error.Message);}
            catch(UnauthorizedAccessException error){return CompletedByteRequest.Failure(error.Message);}
        }
    }
}
