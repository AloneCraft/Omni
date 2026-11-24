using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace VirtualizedGeometry{
    /// <summary>独立I/O範囲とpage-local geometryのサイズ/CRCを保持するv3 descriptor。</summary>
    public struct VirtualGeometryPageDescriptor{
        public long Offset;
        /// <summary>archive の中の byte 数(版 6 では符号化した大きさ。4 の倍数)。</summary>
        public int ByteCount;
        /// <summary>復号した page の頂点の数(cluster ごとの頂点を整数で重複排除した後)。</summary>
        public int VertexCount;
        public int IndexCount;
        /// <summary>復号した後の頂点(32 byte)と index(4 byte)の byte 数。CPU のメモリの見積りに使う。</summary>
        public long DecodedBytes=>(long)this.VertexCount*32+(long)this.IndexCount*4;
        public uint Crc;
        public bool Pinned;
    }

    /// <summary>GPU転送に使用する単一page。配列の所有者はstreaming controller。</summary>
    public sealed class VirtualGeometryPagePayload{
        public VirtualGeometryPackedVertex[] Vertices{get;}
        public uint[] Indices{get;}
        /// <summary>符号化したままの page(版 6 の page を GPU の pool へそのまま置く形)。これがあるとき、Vertices と Indices は空。</summary>
        public uint[] Words{get;}
        public int ByteCount=>this.Words!=null?checked(this.Words.Length*4):checked(this.Vertices.Length*32+this.Indices.Length*4);
        public VirtualGeometryPagePayload(VirtualGeometryPackedVertex[] vertices,uint[] indices){this.Vertices=vertices;this.Indices=indices;}
        public VirtualGeometryPagePayload(uint[] words){this.Words=words;this.Vertices=Array.Empty<VirtualGeometryPackedVertex>();this.Indices=Array.Empty<uint>();}
    }

    /// <summary>geometryを常駐させず走査できるarchive metadata。</summary>
    public sealed class VirtualGeometryStreamMetadata{
        public VirtualGeometryPageDescriptor[] Pages;
        public VirtualGeometryCluster[] Clusters;
        public VirtualGeometryHierarchyNode[] Nodes;
        /// <summary>各groupの入力を出力しているgroup(生産者)のindex。nodeの FirstChild、ChildCount がこの配列の範囲を指す。</summary>
        public uint[] GroupLinks;
        public uint[] Roots;
        public Bounds Bounds;
        /// <summary>v7の共通局所格子と接続manifest。v4/v6ではnull。</summary>
        public VirtualGeometryConnection Connection;
        /// <summary>形状boundsとは独立した復元規約。CPUとGPUへ渡すパラメーターの共通入口。</summary>
        public void GetPositionRange(out Vector3 minimum,out Vector3 extent){
            if(this.Connection!=null){minimum=this.Connection.Minimum;extent=this.Connection.Extent;}
            else{VirtualGeometryVertexCompression.GetPositionRange(this.Bounds,out minimum,out extent);}
        }
        /// <summary>archive の版(4 = 頂点と index を生のまま、6 = cluster ごとの可変幅で、GPU が直接読める語の並び)。</summary>
        public uint FormatVersion;
        /// <summary>全頂点の UV を含む正方形の範囲(最小と幅)。header の予約領域に書く。幅 0 は「持たない」(古い archive、UV が非有限)で、UV は float のまま GPU へ上げる。</summary>
        public Vector2 UvMinimum;
        public float UvExtent;
        /// <summary>GPU で UV を 16 bit に詰めた頂点(16 byte)にするか。</summary>
        public bool UvPacked=>VirtualGeometryVertexCompression.CanPackUv(this.UvExtent);
        public int MaxPageVertices;
        public int MaxPageIndices;
        public int MetadataBytes;
        public long FileBytes;
        public long UniqueGeometryBytes{
            get{long sum=0;foreach(var page in this.Pages){sum+=page.ByteCount;}return sum;}
        }
        /// <summary>最大のpageの頂点数・添字数を合わせたbytes。どのpageもこの大きさ以下(CPUでの読込と復号の予算の目安)。</summary>
        public int MaxPageBytes=>checked(this.MaxPageVertices*32+this.MaxPageIndices*4);

        /// <summary>
        /// streamingのGPU poolを区切る単位(slot)1つの頂点数・添字数。pageは頂点と添字が入る数だけ連続したslotを使う。
        /// 単位はroot以外のpageの中央値にする。最大のpageに合わせると、段ごとに大きくなる上の段のpageのせいで小さなpageまで大きな枠を使い、
        /// 予算に入るpage数が大きく減る(地形の例で実データの約38倍の枠が要った)。archiveには書かず、page descriptorから決まる。
        /// </summary>
        public int SlotVertices{get{this.EnsureSlotSize();return this.slotVertices;}}
        public int SlotIndices{get{this.EnsureSlotSize();return this.slotIndices;}}
        /// <summary>
        /// true なら、page を符号化したまま 1 本の語の配列の pool へ置く(<c>VirtualGeometryPagePayload.Words</c>)。slot の大きさは byte 数の中央値(<see cref="SlotWords"/>)で、page が使う slot の数は byte 数で決まる。
        /// false なら、復号した頂点と index を別々の pool へ置く(slot の大きさは頂点数と index 数の中央値)。archive の版 6 だけが true にできる。pool を作る前に決める。
        /// </summary>
        public bool PackedPool{
            get=>this.packedPool;
            set{
                if(value&&this.FormatVersion<6){throw new InvalidOperationException("Only a version 6 archive can be held packed.");}
                if(this.packedPool!=value){this.packedPool=value;this.slotVertices=0;this.slotWords=0;}
            }
        }
        private bool packedPool;
        /// <summary>packed の pool の slot 1 つの語(4 byte)の数。root 以外の page の byte 数の中央値。</summary>
        public int SlotWords{get{this.EnsureSlotSize();return this.slotWords;}}
        public int SlotGeometryBytes=>this.packedPool?checked(this.SlotWords*4):checked(this.SlotVertices*32+this.SlotIndices*4);
        /// <summary>pageが使う連続slotの数。</summary>
        public int PageSlots(int page){
            VirtualGeometryPageDescriptor descriptor=this.Pages[page];
            if(this.packedPool){return Math.Max(1,Ceiling(descriptor.ByteCount/4,this.SlotWords));}
            return Math.Max(1,Math.Max(Ceiling(descriptor.VertexCount,this.SlotVertices),Ceiling(descriptor.IndexCount,this.SlotIndices)));
        }
        /// <summary>全pageを同時に置くのに要るslot数。</summary>
        public long TotalPageSlots{
            get{long sum=0;for(int page=0;page<this.Pages.Length;page++){sum+=this.PageSlots(page);}return sum;}
        }
        private int slotVertices;private int slotIndices;private int slotWords;

        private void EnsureSlotSize(){
            if(this.slotVertices>0||this.slotWords>0){return;}
            int first=1;
            if(this.Pages.Length==1){first=0;}
            int count=this.Pages.Length-first;
            if(this.packedPool){
                int[] words=new int[count];
                for(int i=0;i<count;i++){words[i]=this.Pages[first+i].ByteCount/4;}
                Array.Sort(words);this.slotWords=Math.Max(16,words[(count-1)/2]);return;
            }
            int[] vertices=new int[count];int[] indices=new int[count];
            for(int i=0;i<count;i++){vertices[i]=this.Pages[first+i].VertexCount;indices[i]=this.Pages[first+i].IndexCount;}
            Array.Sort(vertices);Array.Sort(indices);
            // slot の index 数は偶数にする(index を 16 bit ずつ詰めても、slot の先頭が word の境界に来る)。
            this.slotIndices=(Math.Max(1,indices[(count-1)/2])+1)&~1;this.slotVertices=Math.Max(1,vertices[(count-1)/2]);
        }

        private static int Ceiling(int value,int unit){return (int)(((long)value+unit-1)/unit);}
    }

    /// <summary>v3のmetadataを先に検証し、payloadをpage単位で独立検証する。</summary>
    public static class VirtualGeometryStreamCodec{
        public const uint Version=6;
        public const uint ConnectedVersion=7;
        /// <summary>読める版。4 は頂点(32 byte)と index(32 bit)を生のまま並べた形。</summary>
        public static bool IsSupportedVersion(uint version)=>version==4||version==Version||version==ConnectedVersion;
        public const int HeaderBytes=96;

        // workerの例外は元の型のまま投げ直す(破損archiveの理由をそのまま利用者へ返すため)。
        private static void RunParallel(int count,Action<int> body){
            try{
                System.Threading.Tasks.Parallel.For(0,count,body);
            }catch(AggregateException error){
                if(error.InnerExceptions.Count==1){System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerExceptions[0]).Throw();}
                throw;
            }
        }

        public static byte[] Write(VirtualGeometryPage source){
            if(source==null||source.Nodes.Length==0){throw new InvalidDataException("Streaming conversion requires a hierarchy.");}
            VirtualGeometryPageCodec.ValidateHierarchy(source);
            var metadata=new VirtualGeometryStreamMetadata{
                Nodes=(VirtualGeometryHierarchyNode[])source.Nodes.Clone(),Clusters=(VirtualGeometryCluster[])source.Clusters.Clone(),
                Roots=(uint[])source.RootNodeIndices.Clone(),GroupLinks=(uint[])source.GroupLinks.Clone(),Bounds=source.Bounds,Connection=source.Connection
            };
            uint outputVersion=source.Connection==null?Version:ConnectedVersion;
            byte[] connectionBytes=source.Connection?.Serialize();
            VirtualGeometryVertexCompression.GetUvRange(source.Vertices,out metadata.UvMinimum,out metadata.UvExtent);
            // v6はbounds由来、接続v7は明示した共通格子。payloadの21bit ABIとUV規約は共通。
            metadata.GetPositionRange(out Vector3 positionMinimum,out Vector3 positionExtent);
            bool uvGrid=VirtualGeometryVertexCompression.IsPackableExtent(metadata.UvExtent);
            var groups=new List<List<int>>{new List<int>()};var roots=new HashSet<int>();
            foreach(uint root in metadata.Roots){if(root!=uint.MaxValue){groups[0].Add((int)root);roots.Add((int)root);}}
            for(int node=0;node<metadata.Nodes.Length;node++){if(!roots.Contains(node)){groups.Add(new List<int>{node});}}
            metadata.Pages=new VirtualGeometryPageDescriptor[groups.Count];
            byte[][] bodies=new byte[groups.Count][];
            // 各pageは別々のnode・clusterだけを書き換えるため、pageの組み立て・符号化・CRCを並列に行う。clusterの所有数は原子的に数え、重複と所有漏れを後で検出する。
            int[] clusterOwners=new int[metadata.Clusters.Length];
            RunParallel(groups.Count,pageId=>{
                var vertices=new List<VirtualGeometryPackedVertex>();var indices=new List<uint>();var segments=new List<VirtualGeometryPayloadCoder.Segment>();
                foreach(int nodeId in groups[pageId]){
                    VirtualGeometryHierarchyNode node=metadata.Nodes[nodeId];node.PageId=(uint)pageId;metadata.Nodes[nodeId]=node;
                    for(uint ci=0;ci<node.ClusterCount;ci++){
                        int clusterId=checked((int)(node.FirstCluster+ci));
                        if(System.Threading.Interlocked.Increment(ref clusterOwners[clusterId])!=1){throw new InvalidDataException("Each representation must own its cluster range.");}
                        VirtualGeometryCluster cluster=metadata.Clusters[clusterId];uint first=(uint)indices.Count;
                        // 頂点は cluster ごとに持つ(page の中の重複は、復号が整数で取り除く)。index は cluster の中の番号。
                        var map=new Dictionary<uint,uint>();int vertexStart=vertices.Count;
                        for(uint i=0;i<cluster.IndexCount;i++){
                            uint sourceVertex=source.Indices[cluster.FirstIndex+i];
                            if(!map.TryGetValue(sourceVertex,out uint local)){
                                local=(uint)map.Count;map.Add(sourceVertex,local);vertices.Add(source.Vertices[sourceVertex]);
                            }
                            indices.Add(local);
                        }
                        segments.Add(new VirtualGeometryPayloadCoder.Segment{VertexStart=vertexStart,VertexCount=vertices.Count-vertexStart,IndexStart=(int)first,IndexCount=(int)cluster.IndexCount});
                        cluster.FirstIndex=first;cluster.PageId=(uint)pageId;metadata.Clusters[clusterId]=cluster;
                    }
                }
                bodies[pageId]=VirtualGeometryPayloadCoder.Encode(vertices.ToArray(),indices.ToArray(),segments.ToArray(),positionMinimum,positionExtent,uvGrid,metadata.UvMinimum,metadata.UvExtent,out int decodedVertices);
                metadata.Pages[pageId]=new VirtualGeometryPageDescriptor{
                    VertexCount=decodedVertices,IndexCount=indices.Count,ByteCount=bodies[pageId].Length,
                    Crc=VirtualGeometryPageCodec.ComputeCrc32(bodies[pageId],0,bodies[pageId].Length),Pinned=pageId==0
                };
            });
            foreach(int owners in clusterOwners){if(owners==0){throw new InvalidDataException("Unowned cluster in streaming conversion.");}}
            foreach(VirtualGeometryPageDescriptor page in metadata.Pages){
                metadata.MaxPageVertices=Math.Max(metadata.MaxPageVertices,page.VertexCount);
                metadata.MaxPageIndices=Math.Max(metadata.MaxPageIndices,page.IndexCount);
            }
            metadata.MetadataBytes=checked(HeaderBytes+groups.Count*32+metadata.Clusters.Length*48+metadata.Nodes.Length*64+metadata.Roots.Length*4+metadata.GroupLinks.Length*4);
            if(connectionBytes!=null){metadata.MetadataBytes=checked(metadata.MetadataBytes+4+connectionBytes.Length);}
            long offset=metadata.MetadataBytes;
            for(int page=0;page<metadata.Pages.Length;page++){
                var descriptor=metadata.Pages[page];descriptor.Offset=offset;metadata.Pages[page]=descriptor;offset+=descriptor.ByteCount;
            }
            metadata.FileBytes=offset;
            // 最終サイズで確保し、数百MBのarchiveで容量拡張のたびに全体を複製しない。
            using(var stream=new MemoryStream(checked((int)metadata.FileBytes)))
            using(var writer=new BinaryWriter(stream)){
                writer.Write(new byte[HeaderBytes]);
                foreach(var descriptor in metadata.Pages){
                    writer.Write(descriptor.Offset);writer.Write(descriptor.ByteCount);writer.Write(descriptor.VertexCount);writer.Write(descriptor.IndexCount);
                    writer.Write(descriptor.Crc);writer.Write(descriptor.Pinned?1u:0u);writer.Write(0u);
                }
                VirtualGeometryPageCodec.WriteClusters(writer,metadata.Clusters);VirtualGeometryPageCodec.WriteNodes(writer,metadata.Nodes);
                foreach(uint root in metadata.Roots){writer.Write(root);}
                foreach(uint link in metadata.GroupLinks){writer.Write(link);}
                if(connectionBytes!=null){writer.Write(connectionBytes.Length);writer.Write(connectionBytes);}
                byte[] metadataBytes=stream.ToArray();uint crc=VirtualGeometryPageCodec.ComputeCrc32(metadataBytes,HeaderBytes,metadataBytes.Length-HeaderBytes);
                stream.Position=0;
                writer.Write(VirtualGeometryPageCodec.Magic);writer.Write(outputVersion);writer.Write(HeaderBytes);writer.Write(metadata.MetadataBytes);
                writer.Write(metadata.FileBytes);writer.Write(metadata.Pages.Length);writer.Write(metadata.Clusters.Length);writer.Write(metadata.Nodes.Length);
                writer.Write(metadata.Roots.Length);writer.Write(metadata.MaxPageVertices);writer.Write(metadata.MaxPageIndices);writer.Write(crc);writer.Write(outputVersion);
                WriteVector(writer,metadata.Bounds.min);WriteVector(writer,metadata.Bounds.max);writer.Write((uint)metadata.GroupLinks.Length);
                writer.Write(metadata.UvMinimum.x);writer.Write(metadata.UvMinimum.y);writer.Write(metadata.UvExtent);
                stream.Position=metadata.MetadataBytes;foreach(byte[] body in bodies){writer.Write(body);}
                writer.Flush();
                // 容量と長さが一致するので、内部bufferをそのまま返して複製を避ける。
                byte[] buffer=stream.GetBuffer();
                if(buffer.Length==stream.Length){return buffer;}
                return stream.ToArray();
            }
        }

        /// <param name="fileLength">archive 全体の長さ。stream が先頭の metadata だけのとき(HTTP の Range で取った場合)に渡す。省略すると stream の長さ。</param>
        public static VirtualGeometryStreamMetadata ReadMetadata(Stream stream,long fileLength=-1){
            if(stream==null||!stream.CanSeek||stream.Length<HeaderBytes){throw new InvalidDataException("Invalid v3 archive stream.");}
            if(fileLength<0){fileLength=stream.Length;}
            using(var reader=new BinaryReader(stream,System.Text.Encoding.UTF8,true)){
                stream.Position=0;
                if(reader.ReadUInt32()!=VirtualGeometryPageCodec.Magic){throw new InvalidDataException("Unsupported v3 archive header.");}
                uint formatVersion=reader.ReadUInt32();
                if(!IsSupportedVersion(formatVersion)||reader.ReadInt32()!=HeaderBytes){throw new InvalidDataException("Unsupported v3 archive header.");}
                int metadataSize=reader.ReadInt32();long fileBytes=reader.ReadInt64();
                int pageCount=reader.ReadInt32();int clusterCount=reader.ReadInt32();int nodeCount=reader.ReadInt32();int materialCount=reader.ReadInt32();
                int maxVertices=reader.ReadInt32();int maxIndices=reader.ReadInt32();uint crc=reader.ReadUInt32();uint builder=reader.ReadUInt32();
                Vector3 min=ReadVector(reader);Vector3 max=ReadVector(reader);int linkCount=checked((int)reader.ReadUInt32());
                // 予約領域だった 12 byte: UV の範囲(最小 x・y、幅)。0 のままの古い archive は幅 0 で、UV は float のまま扱う。
                Vector2 uvMinimum=new Vector2(reader.ReadSingle(),reader.ReadSingle());float uvExtent=reader.ReadSingle();
                long expected=(long)HeaderBytes+(long)pageCount*32+(long)clusterCount*48+(long)nodeCount*64+(long)materialCount*4+(long)linkCount*4;
                if(linkCount<0||pageCount<=0||clusterCount<=0||nodeCount<=0||materialCount<=0||maxVertices<=0||maxIndices<=0||builder!=formatVersion||
                    (formatVersion==ConnectedVersion?metadataSize<expected+4:metadataSize!=expected)||metadataSize>stream.Length||fileBytes<metadataSize||fileBytes!=fileLength){
                    throw new InvalidDataException("v3 counts, offsets, or file size are invalid.");
                }
                stream.Position=HeaderBytes;byte[] bytes=reader.ReadBytes(metadataSize-HeaderBytes);
                if(VirtualGeometryPageCodec.ComputeCrc32(bytes,0,bytes.Length)!=crc){throw new InvalidDataException("v3 metadata CRC failed.");}
                var result=new VirtualGeometryStreamMetadata{
                    Pages=new VirtualGeometryPageDescriptor[pageCount],Clusters=new VirtualGeometryCluster[clusterCount],Nodes=new VirtualGeometryHierarchyNode[nodeCount],
                    Roots=new uint[materialCount],GroupLinks=new uint[linkCount],MaxPageVertices=maxVertices,MaxPageIndices=maxIndices,MetadataBytes=metadataSize,FileBytes=fileBytes,FormatVersion=formatVersion
                };
                if(!Finite(min)||!Finite(max)||min.x>max.x||min.y>max.y||min.z>max.z){throw new InvalidDataException("v3 bounds are invalid.");}
                result.Bounds.SetMinMax(min,max);
                if(float.IsFinite(uvMinimum.x)&&float.IsFinite(uvMinimum.y)&&float.IsFinite(uvExtent)&&uvExtent>=0f){result.UvMinimum=uvMinimum;result.UvExtent=uvExtent;}
                stream.Position=HeaderBytes;long next=metadataSize;int actualMaxVertices=0;int actualMaxIndices=0;
                for(int page=0;page<pageCount;page++){
                    var descriptor=new VirtualGeometryPageDescriptor{Offset=reader.ReadInt64(),ByteCount=reader.ReadInt32(),VertexCount=reader.ReadInt32(),IndexCount=reader.ReadInt32(),Crc=reader.ReadUInt32(),Pinned=reader.ReadUInt32()!=0};
                    reader.ReadUInt32();
                    if(descriptor.Offset!=next||descriptor.VertexCount<=0||descriptor.IndexCount<=0||descriptor.IndexCount%3!=0||
                        descriptor.ByteCount<=0||(formatVersion==4&&descriptor.ByteCount!=descriptor.DecodedBytes)||(formatVersion!=4&&descriptor.ByteCount%4!=0)||descriptor.Pinned!=(page==0)){
                        throw new InvalidDataException("v3 page descriptor is invalid.");
                    }
                    next=checked(next+descriptor.ByteCount);if(next>fileBytes){throw new InvalidDataException("v3 page range exceeds archive.");}
                    actualMaxVertices=Math.Max(actualMaxVertices,descriptor.VertexCount);actualMaxIndices=Math.Max(actualMaxIndices,descriptor.IndexCount);result.Pages[page]=descriptor;
                }
                if(next!=fileBytes||actualMaxVertices!=maxVertices||actualMaxIndices!=maxIndices){throw new InvalidDataException("v3 geometry extent mismatch.");}
                for(int c=0;c<clusterCount;c++){
                    var cluster=new VirtualGeometryCluster{BoundsCenter=ReadVector(reader),BoundsRadius=reader.ReadSingle(),FirstIndex=reader.ReadUInt32(),IndexCount=reader.ReadUInt32(),
                        MaterialSlot=reader.ReadUInt32(),PageId=reader.ReadUInt32(),GeometricError=reader.ReadSingle(),Parent=reader.ReadInt32(),ChildStart=reader.ReadUInt32(),ChildCount=reader.ReadUInt32()};
                    if(cluster.PageId>=pageCount||cluster.MaterialSlot>=materialCount||cluster.IndexCount==0||cluster.IndexCount%3!=0||
                        (ulong)cluster.FirstIndex+cluster.IndexCount>(ulong)result.Pages[cluster.PageId].IndexCount||!Finite(cluster.BoundsCenter)||
                        !float.IsFinite(cluster.BoundsRadius)||cluster.BoundsRadius<0||!float.IsFinite(cluster.GeometricError)||cluster.GeometricError<0){throw new InvalidDataException("v3 cluster is invalid.");}
                    result.Clusters[c]=cluster;
                }
                for(int n=0;n<nodeCount;n++){
                    result.Nodes[n]=new VirtualGeometryHierarchyNode{
                        BoundsCenter=ReadVector(reader),BoundsRadius=reader.ReadSingle(),GeometricError=reader.ReadSingle(),FirstCluster=reader.ReadUInt32(),ClusterCount=reader.ReadUInt32(),
                        FirstChild=reader.ReadUInt32(),ChildCount=reader.ReadUInt32(),PageId=reader.ReadUInt32(),MaterialSlot=reader.ReadUInt32(),Level=reader.ReadUInt32(),
                        LeafStart=reader.ReadUInt32(),LeafCount=reader.ReadUInt32(),Reserved0=reader.ReadUInt32(),Reserved1=reader.ReadUInt32()};
                }
                for(int r=0;r<materialCount;r++){result.Roots[r]=reader.ReadUInt32();}
                for(int l=0;l<linkCount;l++){result.GroupLinks[l]=reader.ReadUInt32();}
                if(formatVersion==ConnectedVersion){
                    int connectionLength=reader.ReadInt32();
                    if(connectionLength<=0||connectionLength!=metadataSize-stream.Position){throw new InvalidDataException("Invalid connection metadata length.");}
                    result.Connection=VirtualGeometryConnection.Deserialize(reader.ReadBytes(connectionLength));
                }
                var metadataPage=new VirtualGeometryPage(Array.Empty<VirtualGeometryPackedVertex>(),Array.Empty<uint>(),result.Clusters,result.Nodes,result.GroupLinks,result.Roots,materialCount,result.Bounds);
                VirtualGeometryPageCodec.ValidateHierarchy(metadataPage);
                bool[] owners=new bool[clusterCount];
                foreach(var node in result.Nodes){
                    if(node.PageId>=pageCount){throw new InvalidDataException("Node page is invalid.");}
                    for(uint c=0;c<node.ClusterCount;c++){
                        int id=(int)(node.FirstCluster+c);
                        if(owners[id]||result.Clusters[id].PageId!=node.PageId){throw new InvalidDataException("Node representation is not atomic.");}
                        owners[id]=true;
                    }
                }
                foreach(bool owned in owners){if(!owned){throw new InvalidDataException("Unowned v3 cluster.");}}
                foreach(uint root in result.Roots){if(root!=uint.MaxValue&&result.Nodes[root].PageId!=0){throw new InvalidDataException("Root page must be pinned page 0.");}}
                return result;
            }
        }

        /// <summary>archiveの版に合わせてpageを復号する。v7はboundsから独立した接続格子を使う。</summary>
        public static VirtualGeometryPagePayload DecodePayload(byte[] bytes,VirtualGeometryPageDescriptor descriptor,VirtualGeometryStreamMetadata metadata){
            if(metadata==null){throw new ArgumentNullException(nameof(metadata));}
            if(metadata.FormatVersion==4){return DecodePayload(bytes,descriptor);}
            if(bytes==null||bytes.Length!=descriptor.ByteCount||VirtualGeometryPageCodec.ComputeCrc32(bytes,0,bytes.Length)!=descriptor.Crc){throw new InvalidDataException("Geometry page size/CRC failed.");}
            if(metadata.PackedPool){
                // 符号化したまま GPU へ置く。header と record だけ検査する(頂点の bit 列は GPU が読む。範囲外の bit 数は record の検査で拒む)。
                VirtualGeometryPayloadCoder.Validate(bytes,descriptor,metadata.UvExtent);
                var words=new uint[bytes.Length/4];Buffer.BlockCopy(bytes,0,words,0,bytes.Length);
                return new VirtualGeometryPagePayload(words);
            }
            metadata.GetPositionRange(out Vector3 positionMinimum,out Vector3 positionExtent);
            return VirtualGeometryPayloadCoder.Decode(bytes,descriptor,positionMinimum,positionExtent,metadata.UvMinimum,metadata.UvExtent);
        }

        /// <summary>版 4(頂点と index を生のまま並べた形)の page を復号する。</summary>
        public static VirtualGeometryPagePayload DecodePayload(byte[] bytes,VirtualGeometryPageDescriptor descriptor){
            if(bytes==null||bytes.Length!=descriptor.ByteCount||VirtualGeometryPageCodec.ComputeCrc32(bytes,0,bytes.Length)!=descriptor.Crc){throw new InvalidDataException("Geometry page size/CRC failed.");}
            var vertices=new VirtualGeometryPackedVertex[descriptor.VertexCount];var indices=new uint[descriptor.IndexCount];
            if(BitConverter.IsLittleEndian){
                // 書き出しと同じく配列ごと写し、その後で値を検証する。PlayerのstreamingでもI/O後の復元が軽くなる。
                int vertexBytes=checked(vertices.Length*VirtualGeometryPackedVertex.Stride);int indexBytes=checked(indices.Length*sizeof(uint));
                if(bytes.Length<vertexBytes+indexBytes){throw new InvalidDataException("Geometry page is shorter than its vertex and index counts.");}
                new ReadOnlySpan<byte>(bytes,0,vertexBytes).CopyTo(MemoryMarshal.AsBytes(new Span<VirtualGeometryPackedVertex>(vertices)));
                new ReadOnlySpan<byte>(bytes,vertexBytes,indexBytes).CopyTo(MemoryMarshal.AsBytes(new Span<uint>(indices)));
                foreach(VirtualGeometryPackedVertex vertex in vertices){
                    if(!Finite(vertex.Position)||!Finite(vertex.Normal)||!float.IsFinite(vertex.UV.x)||!float.IsFinite(vertex.UV.y)){throw new InvalidDataException("Non-finite page vertex.");}
                }
                foreach(uint index in indices){if(index>=vertices.Length){throw new InvalidDataException("Page-local index out of bounds.");}}
                return new VirtualGeometryPagePayload(vertices,indices);
            }
            using(var reader=new BinaryReader(new MemoryStream(bytes,false))){
                for(int i=0;i<vertices.Length;i++){
                    Vector3 position=ReadVector(reader);Vector3 normal=ReadVector(reader);Vector2 uv=new Vector2(reader.ReadSingle(),reader.ReadSingle());
                    if(!Finite(position)||!Finite(normal)||!float.IsFinite(uv.x)||!float.IsFinite(uv.y)){throw new InvalidDataException("Non-finite page vertex.");}
                    vertices[i]=new VirtualGeometryPackedVertex(position,normal,uv);
                }
                for(int i=0;i<indices.Length;i++){indices[i]=reader.ReadUInt32();if(indices[i]>=vertices.Length){throw new InvalidDataException("Page-local index out of bounds.");}}
            }
            return new VirtualGeometryPagePayload(vertices,indices);
        }

        public static VirtualGeometryPage ReadAll(byte[] bytes){
            using(var stream=new MemoryStream(bytes,false)){
                VirtualGeometryStreamMetadata metadata=ReadMetadata(stream);
                var vertices=new List<VirtualGeometryPackedVertex>();var indices=new List<uint>();
                var clusters=(VirtualGeometryCluster[])metadata.Clusters.Clone();
                for(int p=0;p<metadata.Pages.Length;p++){
                    var descriptor=metadata.Pages[p];byte[] body=new byte[descriptor.ByteCount];Array.Copy(bytes,descriptor.Offset,body,0,body.Length);
                    VirtualGeometryPagePayload payload=DecodePayload(body,descriptor,metadata);uint vertexBase=(uint)vertices.Count;uint indexBase=(uint)indices.Count;
                    vertices.AddRange(payload.Vertices);foreach(uint index in payload.Indices){indices.Add(vertexBase+index);}
                    for(int c=0;c<clusters.Length;c++){if(clusters[c].PageId==p){clusters[c].FirstIndex+=indexBase;}}
                }
                return new VirtualGeometryPage(vertices.ToArray(),indices.ToArray(),clusters,metadata.Nodes,metadata.GroupLinks,metadata.Roots,metadata.Roots.Length,metadata.Bounds);
            }
        }

        private static bool Finite(Vector3 value){return float.IsFinite(value.x)&&float.IsFinite(value.y)&&float.IsFinite(value.z);}
        private static void WriteVector(BinaryWriter writer,Vector3 value){writer.Write(value.x);writer.Write(value.y);writer.Write(value.z);}
        private static Vector3 ReadVector(BinaryReader reader){return new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());}
    }
}
