using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Omni.Streaming.Formats{
    public sealed class PackWriterOptions{
        public uint Layer;
        /// <summary>この pack が扱う面(<see cref="PackHeader.AnyFace"/> はどの面も)。</summary>
        public byte Face=PackHeader.AnyFace;
        public byte MinLevel;
        public byte MaxLevel;
        /// <summary>種別を指定しない中身の展開器の種別。</summary>
        public ushort DefaultKind;
        /// <summary>葉の目録の1ページあたりの項目数の下限(根の目録が先頭 16 KiB に収まるよう、必要なら増やす)。</summary>
        public int PageEntries=2048;
        public bool DeflateDirectories=true;
        /// <summary>付随情報(出典・量子化・半径など)。キーと値に改行とタブを含めない。</summary>
        public readonly SortedDictionary<string,string> Metadata=new SortedDictionary<string,string>(StringComparer.Ordinal);
        /// <summary>中身の本体の一時置き場。省略するとメモリ(大きい pack ではファイルを渡す)。</summary>
        public Stream Spool;
    }

    public readonly struct PackWriteResult{
        public readonly ulong TileCount,EntryCount,ContentCount,TotalBytes,DataBytes;
        public PackWriteResult(ulong tiles,ulong entries,ulong contents,ulong total,ulong data){this.TileCount=tiles;this.EntryCount=entries;this.ContentCount=contents;this.TotalBytes=total;this.DataBytes=data;}
    }

    /// <summary>
    /// pack を書く。マスは ID(<see cref="TileId"/>)の昇順に <see cref="AddTile"/> する(Hilbert 順で並ぶので、近いマスの中身が本体の中でも連続する)。
    /// 同じ中身は1回だけ保存し、ID が連続して同じ中身を指すマスは1項目にまとめる。
    /// </summary>
    public sealed class PackWriter{
        private readonly PackWriterOptions options;
        private readonly Stream spool;
        private readonly List<PackEntry> entries=new List<PackEntry>();
        private readonly Dictionary<ContentId,(ulong offset,uint length)> stored=new Dictionary<ContentId,(ulong,uint)>();
        private ulong lastId;
        private bool hasLast;
        private ulong tileCount;
        private bool finished;

        public PackWriter(PackWriterOptions options){
            this.options=options??throw new ArgumentNullException(nameof(options));
            if(options.MinLevel>options.MaxLevel||options.MaxLevel>StreamKey.MaximumLevel){throw new ArgumentException("The level range is invalid.",nameof(options));}
            if(options.PageEntries<1){throw new ArgumentException("PageEntries must be positive.",nameof(options));}
            foreach(KeyValuePair<string,string> pair in options.Metadata){
                if(pair.Key==null||pair.Value==null||pair.Key.IndexOfAny(new[]{'\n','\t'})>=0||pair.Value.IndexOfAny(new[]{'\n','\t'})>=0){
                    throw new ArgumentException("Metadata keys and values must not contain tabs or newlines.",nameof(options));
                }
            }
            this.spool=options.Spool??new MemoryStream();
        }

        public int TileCountSoFar=>(int)this.tileCount;

        public void AddTile(int level,uint x,uint y,ReadOnlySpan<byte> content)=>this.AddTile(level,x,y,content,this.options.DefaultKind);

        public void AddTile(int level,uint x,uint y,ReadOnlySpan<byte> content,ushort kind){
            if(this.finished){throw new InvalidOperationException("The pack was already finished.");}
            if(level<this.options.MinLevel||level>this.options.MaxLevel){throw new ArgumentOutOfRangeException(nameof(level),"The level is outside the pack's range.");}
            if(content.Length==0){throw new ArgumentException("A tile without content is expressed by omitting it.",nameof(content));}
            ulong id=TileId.ToId(level,x,y);
            if(this.hasLast&&id<=this.lastId){throw new ArgumentException("Tiles must be added in ascending tile id order (Hilbert order within a level).",nameof(x));}
            ContentId content_id=ContentId.Compute(content);
            if(!this.stored.TryGetValue(content_id,out (ulong offset,uint length) place)){
                place=((ulong)this.spool.Length,(uint)content.Length);
                this.spool.Seek(0,SeekOrigin.End);
                this.spool.Write(content);
                this.stored.Add(content_id,place);
            }
            this.hasLast=true;this.lastId=id;this.tileCount++;
            if(this.entries.Count>0){
                PackEntry last=this.entries[this.entries.Count-1];
                if(last.TileId+last.RunLength==id&&last.Content==content_id&&last.Kind==kind&&last.RunLength<uint.MaxValue){
                    this.entries[this.entries.Count-1]=new PackEntry(last.TileId,last.RunLength+1,last.Length,last.Offset,last.Content,last.Kind,last.Flags);
                    return;
                }
            }
            this.entries.Add(new PackEntry(id,1,place.length,place.offset,content_id,kind));
        }

        public PackWriteResult Finish(Stream output){
            if(output==null){throw new ArgumentNullException(nameof(output));}
            if(this.finished){throw new InvalidOperationException("The pack was already finished.");}
            this.finished=true;

            byte[] metadata=this.BuildMetadata();
            int pageEntries=this.options.PageEntries;
            int pageCount=this.entries.Count==0?0:(this.entries.Count+pageEntries-1)/pageEntries;
            long room=PackHeader.FirstBlockSize-PackHeader.Size-metadata.Length;
            if(room>=PackRootEntry.Size&&(long)pageCount*PackRootEntry.Size>room){
                long maxPages=room/PackRootEntry.Size;
                pageEntries=(int)((this.entries.Count+maxPages-1)/maxPages);
                pageCount=(this.entries.Count+pageEntries-1)/pageEntries;
            }

            var leaves=new MemoryStream();
            var root=new List<PackRootEntry>(pageCount);
            for(int page=0;page<pageCount;page++){
                int first=page*pageEntries;
                int count=Math.Min(pageEntries,this.entries.Count-first);
                var raw=new byte[count*PackEntry.Size];
                for(int i=0;i<count;i++){this.entries[first+i].Write(raw.AsSpan(i*PackEntry.Size,PackEntry.Size));}
                byte[] stored_bytes=this.options.DeflateDirectories?PackCompression.Deflate(raw):raw;
                root.Add(new PackRootEntry(this.entries[first].TileId,(ulong)leaves.Length,(uint)stored_bytes.Length,(uint)count,Crc32.Compute(stored_bytes)));
                leaves.Write(stored_bytes,0,stored_bytes.Length);
            }

            ulong rootOffset=PackHeader.Size;
            ulong rootLength=(ulong)root.Count*PackRootEntry.Size;
            ulong metadataOffset=rootOffset+rootLength;
            ulong leavesOffset=metadataOffset+(ulong)metadata.Length;
            ulong dataOffset=leavesOffset+(ulong)leaves.Length;
            ulong dataLength=(ulong)this.spool.Length;
            uint flags=this.options.DeflateDirectories?PackHeader.FlagDirectoriesDeflated:0u;
            var header=new PackHeader(flags,this.options.Layer,this.options.Face,this.options.MinLevel,this.options.MaxLevel,this.options.DefaultKind,
                this.tileCount,(ulong)this.entries.Count,(ulong)this.stored.Count,rootOffset,rootLength,metadataOffset,(ulong)metadata.Length,leavesOffset,(ulong)leaves.Length,dataOffset,dataLength,(uint)pageEntries);

            var headerBytes=new byte[PackHeader.Size];
            header.Write(headerBytes);
            output.Write(headerBytes,0,headerBytes.Length);
            var rootBytes=new byte[root.Count*PackRootEntry.Size];
            for(int i=0;i<root.Count;i++){root[i].Write(rootBytes.AsSpan(i*PackRootEntry.Size,PackRootEntry.Size));}
            output.Write(rootBytes,0,rootBytes.Length);
            output.Write(metadata,0,metadata.Length);
            leaves.Position=0;leaves.CopyTo(output);
            this.spool.Position=0;this.spool.CopyTo(output);
            if(this.options.Spool==null){this.spool.Dispose();}
            return new PackWriteResult(this.tileCount,(ulong)this.entries.Count,(ulong)this.stored.Count,dataOffset+dataLength,dataLength);
        }

        private byte[] BuildMetadata(){
            var text=new StringBuilder();
            foreach(KeyValuePair<string,string> pair in this.options.Metadata){text.Append(pair.Key).Append('\t').Append(pair.Value).Append('\n');}
            return Encoding.UTF8.GetBytes(text.ToString());
        }
    }

    /// <summary>目録の探索(同期の純関数)。<see cref="PackCatalog"/>(非同期)と <see cref="PackFile"/>(同期)が共有する。</summary>
    public static class PackDirectory{
        /// <summary>根の目録のうち、FirstTileId ≤ id の最後の項目の番号。無ければ −1。</summary>
        public static int FindPage(IReadOnlyList<PackRootEntry> root,ulong id){
            int low=0,high=root.Count-1,found=-1;
            while(low<=high){
                int mid=(low+high)>>1;
                if(root[mid].FirstTileId<=id){found=mid;low=mid+1;}else{high=mid-1;}
            }
            return found;
        }

        /// <summary>ページ(展開済みの項目列)から、id を含む項目を探す。</summary>
        public static bool FindEntry(ReadOnlySpan<byte> page,ulong id,out PackEntry entry){
            int count=page.Length/PackEntry.Size;
            int low=0,high=count-1,found=-1;
            while(low<=high){
                int mid=(low+high)>>1;
                ulong tileId=System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(page.Slice(mid*PackEntry.Size));
                if(tileId<=id){found=mid;low=mid+1;}else{high=mid-1;}
            }
            entry=default;
            if(found<0){return false;}
            entry=PackEntry.Read(page.Slice(found*PackEntry.Size,PackEntry.Size));
            return id<entry.TileId+entry.RunLength;
        }

        public static List<PackRootEntry> ParseRoot(ReadOnlySpan<byte> bytes,ulong count){
            if((ulong)bytes.Length<count*PackRootEntry.Size){throw new PackFormatException("The root directory is truncated.");}
            var root=new List<PackRootEntry>((int)count);
            for(int i=0;i<(int)count;i++){root.Add(PackRootEntry.Read(bytes.Slice(i*PackRootEntry.Size,PackRootEntry.Size)));}
            for(int i=1;i<root.Count;i++){if(root[i].FirstTileId<=root[i-1].FirstTileId){throw new PackFormatException("The root directory is not sorted.");}}
            return root;
        }

        /// <summary>保存されたページ(圧縮されていれば展開する)を検証して、項目列のバイト列にする。</summary>
        public static byte[] DecodePage(ReadOnlySpan<byte> stored,in PackRootEntry entry,bool deflated){
            if(Crc32.Compute(stored)!=entry.Crc){throw new PackFormatException("A directory page is corrupted.");}
            int rawLength=checked((int)entry.EntryCount*PackEntry.Size);
            return deflated?PackCompression.Inflate(stored,rawLength):stored.ToArray();
        }

        public static Dictionary<string,string> ParseMetadata(ReadOnlySpan<byte> bytes){
            var result=new Dictionary<string,string>(StringComparer.Ordinal);
            string text=Encoding.UTF8.GetString(bytes);
            foreach(string line in text.Split('\n')){
                if(line.Length==0){continue;}
                int tab=line.IndexOf('\t');
                if(tab<0){throw new PackFormatException("A metadata line has no tab.");}
                result[line.Substring(0,tab)]=line.Substring(tab+1);
            }
            return result;
        }
    }

    /// <summary>メモリ上の pack を同期で読む(書き出しの検証、小さな pack、ツール用)。</summary>
    public sealed class PackFile{
        private readonly byte[] bytes;
        private readonly List<PackRootEntry> root;
        private readonly Dictionary<int,byte[]> pages=new Dictionary<int,byte[]>();

        public PackHeader Header{get;}
        public IReadOnlyDictionary<string,string> Metadata{get;}

        public PackFile(byte[] bytes){
            this.bytes=bytes??throw new ArgumentNullException(nameof(bytes));
            this.Header=PackHeader.Parse(bytes);
            PackHeader h=this.Header;
            if(h.DataOffset+h.DataLength>(ulong)bytes.Length||h.LeavesOffset+h.LeavesLength>(ulong)bytes.Length){throw new PackFormatException("The pack is truncated.");}
            this.root=PackDirectory.ParseRoot(bytes.AsSpan((int)h.RootOffset,(int)h.RootLength),h.RootLength/PackRootEntry.Size);
            this.Metadata=PackDirectory.ParseMetadata(bytes.AsSpan((int)h.MetadataOffset,(int)h.MetadataLength));
        }

        public bool TryFind(int level,uint x,uint y,out PackEntry entry){
            entry=default;
            if(level<this.Header.MinLevel||level>this.Header.MaxLevel){return false;}
            ulong id=TileId.ToId(level,x,y);
            int page=PackDirectory.FindPage(this.root,id);
            if(page<0){return false;}
            if(!this.pages.TryGetValue(page,out byte[] raw)){
                PackRootEntry r=this.root[page];
                raw=PackDirectory.DecodePage(this.bytes.AsSpan((int)(this.Header.LeavesOffset+r.PageOffset),(int)r.PageLength),in r,this.Header.DirectoriesDeflated);
                this.pages.Add(page,raw);
            }
            return PackDirectory.FindEntry(raw,id,out entry);
        }

        public ReadOnlySpan<byte> Content(in PackEntry entry)=>this.bytes.AsSpan((int)(this.Header.DataOffset+entry.Offset),(int)entry.Length);
    }
}
