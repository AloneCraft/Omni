using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using VirtualizedGeometry;
using VirtualizedGeometry.Editor;

namespace VirtualGeometry.Omni.Tests{
    /// <summary>
    /// streaming archive(版 5)の page の符号化。cluster ごとの可変幅の位置・UV と、cluster 内の番号の index が、元の三角形を格子の刻みの範囲で再現し、
    /// 同じ頂点がどの page でも同じ値になる(段の境目で割れない)こと、壊れた入力を投げて拒むこと。
    /// </summary>
    public sealed class VirtualGeometryPayloadCoderTests{
        private static VirtualGeometryMeshInput CreateWaveGrid(int width,int height,float uvScale){
            var vertices=new Vector3[(width+1)*(height+1)];var normals=new Vector3[vertices.Length];var uv=new Vector2[vertices.Length];
            for(int y=0;y<=height;y++){
                for(int x=0;x<=width;x++){
                    int i=y*(width+1)+x;float px=x*0.73f-2.13f,py=y*0.61f+0.17f;
                    float pz=Mathf.Sin(px*1.31f)*Mathf.Cos(py*0.83f)*0.47f+0.031f*x*y;
                    vertices[i]=new Vector3(px,py,pz);
                    normals[i]=new Vector3(-Mathf.Cos(px*1.31f)*0.6f,Mathf.Sin(py*0.83f)*0.4f,1f).normalized;uv[i]=new Vector2(x/(float)width,y/(float)height)*uvScale;
                }
            }
            var triangles=new int[width*height*6];int offset=0;
            for(int y=0;y<height;y++){
                for(int x=0;x<width;x++){
                    int a=y*(width+1)+x,b=a+1,c=a+width+1,d=c+1;
                    triangles[offset++]=a;triangles[offset++]=c;triangles[offset++]=b;triangles[offset++]=b;triangles[offset++]=c;triangles[offset++]=d;
                }
            }
            return new VirtualGeometryMeshInput(vertices,normals,uv,new[]{triangles});
        }

        private sealed class Archive{
            public VirtualGeometryPage Source;public byte[] Bytes;public VirtualGeometryStreamMetadata Metadata;public VirtualGeometryPagePayload[] Payloads;
        }

        private static Archive Build(float uvScale){
            var settings=new VirtualGeometryBuildSettings{MaxTrianglesPerCluster=64,GenerateHierarchy=true,HierarchyFanout=4,SimplificationRatio=0.5f,PositionQuantizationBits=16};
            var archive=new Archive{Source=VirtualGeometryBuilder.Build(CreateWaveGrid(90,90,uvScale),settings).Page};
            archive.Bytes=VirtualGeometryStreamCodec.Write(archive.Source);
            archive.Metadata=VirtualGeometryStreamCodec.ReadMetadata(new MemoryStream(archive.Bytes,false),archive.Bytes.Length);
            archive.Payloads=new VirtualGeometryPagePayload[archive.Metadata.Pages.Length];
            for(int p=0;p<archive.Payloads.Length;p++){archive.Payloads[p]=VirtualGeometryStreamCodec.DecodePayload(Slice(archive,p),archive.Metadata.Pages[p],archive.Metadata);}
            return archive;
        }

        private static byte[] Slice(Archive archive,int page){
            VirtualGeometryPageDescriptor descriptor=archive.Metadata.Pages[page];
            var slice=new byte[descriptor.ByteCount];Array.Copy(archive.Bytes,descriptor.Offset,slice,0,descriptor.ByteCount);return slice;
        }

        [Test]
        public void EveryClusterTriangle_ReturnsWithinTheQuantizationSteps(){
            Archive archive=Build(1f);
            Assert.That(archive.Metadata.FormatVersion,Is.EqualTo(VirtualGeometryStreamCodec.Version));
            VirtualGeometryVertexCompression.GetPositionRange(archive.Metadata.Bounds,out Vector3 minimum,out Vector3 extent);
            float positionTolerance=Mathf.Max(extent.x,Mathf.Max(extent.y,extent.z))/2097151f*1.5f+1e-4f*1e-2f;
            float uvTolerance=archive.Metadata.UvExtent/65535f*0.6f+1e-6f;
            Assert.That(archive.Metadata.UvPacked,Is.True);
            for(int c=0;c<archive.Source.Clusters.Length;c++){
                VirtualGeometryCluster original=archive.Source.Clusters[c],stored=archive.Metadata.Clusters[c];
                Assert.That(stored.IndexCount,Is.EqualTo(original.IndexCount));
                VirtualGeometryPagePayload payload=archive.Payloads[stored.PageId];
                for(uint i=0;i<original.IndexCount;i++){
                    VirtualGeometryPackedVertex want=archive.Source.Vertices[archive.Source.Indices[original.FirstIndex+i]];
                    VirtualGeometryPackedVertex got=payload.Vertices[payload.Indices[stored.FirstIndex+i]];
                    Assert.That(Vector3.Distance(got.Position,want.Position),Is.LessThanOrEqualTo(positionTolerance*2f),"cluster "+c+" index "+i);
                    Assert.That(Mathf.Abs(got.UV.x-want.UV.x),Is.LessThanOrEqualTo(uvTolerance));Assert.That(Mathf.Abs(got.UV.y-want.UV.y),Is.LessThanOrEqualTo(uvTolerance));
                    Assert.That(Vector3.Angle(got.Normal,want.Normal),Is.LessThan(0.5f),"10-bit octahedral normal");
                }
            }
        }

        [Test]
        public void SameSourceVertex_DecodesToTheSameValueInEveryPage(){
            // 簡略化は頂点を選ぶだけなので、同じ頂点は複数の page・cluster に現れる。どこでも同じ整数 → 同じ float でなければ、段の境目で割れる。
            Archive archive=Build(1f);
            var seen=new Dictionary<uint,(Vector3 position,Vector2 uv)>();int repeated=0;
            for(int c=0;c<archive.Source.Clusters.Length;c++){
                VirtualGeometryCluster original=archive.Source.Clusters[c],stored=archive.Metadata.Clusters[c];
                VirtualGeometryPagePayload payload=archive.Payloads[stored.PageId];
                for(uint i=0;i<original.IndexCount;i++){
                    uint source=archive.Source.Indices[original.FirstIndex+i];
                    VirtualGeometryPackedVertex got=payload.Vertices[payload.Indices[stored.FirstIndex+i]];
                    if(seen.TryGetValue(source,out var previous)){
                        repeated++;Assert.That(got.Position,Is.EqualTo(previous.position));Assert.That(got.UV,Is.EqualTo(previous.uv));
                    }else{seen.Add(source,(got.Position,got.UV));}
                }
            }
            Assert.That(repeated,Is.GreaterThan(0),"vertices are shared between clusters");
        }

        [Test]
        public void Archive_IsMuchSmallerThanTheRawVerticesAndIndices(){
            Archive archive=Build(1f);
            long stored=0,raw=0;
            foreach(VirtualGeometryPageDescriptor page in archive.Metadata.Pages){stored+=page.ByteCount;raw+=page.DecodedBytes;}
            // 頂点 32 byte + index 4 byte の生の形に対し、半分未満(今の試験 mesh で約 0.3)。
            Assert.That(stored,Is.LessThan(raw/2),"stored="+stored+" raw="+raw);
        }

        [Test]
        public void DescriptorCounts_MatchTheDecodedPage(){
            Archive archive=Build(1f);
            for(int p=0;p<archive.Payloads.Length;p++){
                Assert.That(archive.Payloads[p].Vertices.Length,Is.EqualTo(archive.Metadata.Pages[p].VertexCount));
                Assert.That(archive.Payloads[p].Indices.Length,Is.EqualTo(archive.Metadata.Pages[p].IndexCount));
            }
        }

        [Test]
        public void WideUvRange_KeepsFloatUvExactly(){
            // タイルした UV(範囲の幅が 2 を超える)は格子にせず、float のまま持つ。
            Archive archive=Build(9f);
            Assert.That(VirtualGeometryVertexCompression.IsPackableExtent(archive.Metadata.UvExtent),Is.False);
            for(int c=0;c<archive.Source.Clusters.Length;c+=7){
                VirtualGeometryCluster original=archive.Source.Clusters[c],stored=archive.Metadata.Clusters[c];
                VirtualGeometryPagePayload payload=archive.Payloads[stored.PageId];
                for(uint i=0;i<original.IndexCount;i++){
                    Vector2 want=archive.Source.Vertices[archive.Source.Indices[original.FirstIndex+i]].UV;
                    Vector2 got=payload.Vertices[payload.Indices[stored.FirstIndex+i]].UV;
                    Assert.That(got,Is.EqualTo(want));
                }
            }
        }

        [Test]
        public void SomeClustersUseTheFiveBitDeltaIndex(){
            // 頂点が最初に使われた順に並んでいる cluster は、index を 5 bit の差分で持つ(header の index の形の最上位 bit)。差分に収まらない cluster は、番号をそのまま持つ。
            Archive archive=Build(1f);
            int delta=0,plain=0;
            for(int p=0;p<archive.Metadata.Pages.Length;p++){
                byte[] bytes=Slice(archive,p);int segments=(int)BitConverter.ToUInt32(bytes,0);
                for(int s=0;s<segments;s++){if((bytes[(2+s*8)*4+8+2]&0x10)!=0){delta++;}else{plain++;}}
            }
            Assert.That(delta,Is.GreaterThan(0),"delta="+delta+" plain="+plain);
            Assert.That(plain,Is.GreaterThan(0),"delta="+delta+" plain="+plain);
        }

        [Test]
        public void DeltaIndexCheckpointThatDisagrees_IsRejected(){
            // 差分の形の cluster の checkpoint(32 個ごとの「新しい頂点の数」)が、index の列と合わなければ拒む(GPU は checkpoint から並列に読むので、食い違いを読み込みで止める)。
            Archive archive=Build(1f);
            for(int p=0;p<archive.Metadata.Pages.Length;p++){
                byte[] bytes=Slice(archive,p);int segments=(int)BitConverter.ToUInt32(bytes,0);
                for(int s=0;s<segments;s++){
                    int record=(2+s*8)*4;uint r0=BitConverter.ToUInt32(bytes,record);uint r2=BitConverter.ToUInt32(bytes,record+8);
                    int indexCount=(int)(r0>>16);
                    if(((r2>>20)&1)==0||indexCount<=32){continue;}
                    int vertexCount=(int)(r0&0xFFFF);uint bitsPerVertex=BitConverter.ToUInt32(bytes,record+28);
                    long checkpointBit=(long)BitConverter.ToUInt32(bytes,record+4)*32+(long)vertexCount*bitsPerVertex;
                    // 最初の checkpoint の最下位 bit を反転する。
                    bytes[(int)(checkpointBit/8)]^=(byte)(1<<(int)(checkpointBit%8));
                    VirtualGeometryPageDescriptor descriptor=archive.Metadata.Pages[p];
                    descriptor.Crc=VirtualGeometryPageCodec.ComputeCrc32(bytes,0,bytes.Length);
                    Assert.Throws<InvalidDataException>(()=>VirtualGeometryStreamCodec.DecodePayload(bytes,descriptor,archive.Metadata));
                    return;
                }
            }
            Assert.Fail("no delta cluster with a checkpoint was found");
        }

        [Test]
        public void Version4Archive_StillReads(){
            // 版 4(頂点 32 byte・index 32 bit を生のまま並べた形)の archive を、版 5 の復号結果から組み立て、同じ内容で読めること。
            Archive archive=Build(1f);
            int pageCount=archive.Metadata.Pages.Length;
            byte[] metadataPart=new byte[archive.Metadata.MetadataBytes];Array.Copy(archive.Bytes,metadataPart,metadataPart.Length);
            var bodies=new byte[pageCount][];long offset=archive.Metadata.MetadataBytes;
            for(int p=0;p<pageCount;p++){
                VirtualGeometryPagePayload payload=archive.Payloads[p];
                int vertexBytes=payload.Vertices.Length*VirtualGeometryPackedVertex.Stride,indexBytes=payload.Indices.Length*sizeof(uint);
                byte[] body=new byte[vertexBytes+indexBytes];
                System.Runtime.InteropServices.MemoryMarshal.AsBytes(new ReadOnlySpan<VirtualGeometryPackedVertex>(payload.Vertices)).CopyTo(new Span<byte>(body,0,vertexBytes));
                System.Runtime.InteropServices.MemoryMarshal.AsBytes(new ReadOnlySpan<uint>(payload.Indices)).CopyTo(new Span<byte>(body,vertexBytes,indexBytes));
                bodies[p]=body;
                int at=VirtualGeometryStreamCodec.HeaderBytes+p*32;
                BitConverter.GetBytes(offset).CopyTo(metadataPart,at);BitConverter.GetBytes(body.Length).CopyTo(metadataPart,at+8);
                BitConverter.GetBytes(VirtualGeometryPageCodec.ComputeCrc32(body,0,body.Length)).CopyTo(metadataPart,at+20);
                offset+=body.Length;
            }
            BitConverter.GetBytes(4u).CopyTo(metadataPart,4);BitConverter.GetBytes(4u).CopyTo(metadataPart,52);BitConverter.GetBytes(offset).CopyTo(metadataPart,16);
            BitConverter.GetBytes(VirtualGeometryPageCodec.ComputeCrc32(metadataPart,VirtualGeometryStreamCodec.HeaderBytes,metadataPart.Length-VirtualGeometryStreamCodec.HeaderBytes)).CopyTo(metadataPart,48);
            var file=new List<byte>(metadataPart);foreach(byte[] body in bodies){file.AddRange(body);}
            byte[] legacy=file.ToArray();
            VirtualGeometryStreamMetadata metadata=VirtualGeometryStreamCodec.ReadMetadata(new MemoryStream(legacy,false),legacy.Length);
            Assert.That(metadata.FormatVersion,Is.EqualTo(4u));
            for(int p=0;p<pageCount;p++){
                var slice=new byte[metadata.Pages[p].ByteCount];Array.Copy(legacy,metadata.Pages[p].Offset,slice,0,slice.Length);
                VirtualGeometryPagePayload payload=VirtualGeometryStreamCodec.DecodePayload(slice,metadata.Pages[p],metadata);
                Assert.That(payload.Vertices,Is.EqualTo(archive.Payloads[p].Vertices));Assert.That(payload.Indices,Is.EqualTo(archive.Payloads[p].Indices));
            }
        }

        [Test]
        public void CorruptedHeaderWithAValidCrc_IsRejected(){
            Archive archive=Build(1f);
            int page=1;byte[] bytes=Slice(archive,page);
            // 最初の cluster の record の、位置の幅の bit 数 x(record の 3 語目の下位 5 bit)を範囲外にして、CRC を付け直す。
            bytes[8+8]=30;
            VirtualGeometryPageDescriptor descriptor=archive.Metadata.Pages[page];
            descriptor.Crc=VirtualGeometryPageCodec.ComputeCrc32(bytes,0,bytes.Length);
            Assert.Throws<InvalidDataException>(()=>VirtualGeometryStreamCodec.DecodePayload(bytes,descriptor,archive.Metadata));
            // cluster の数を大きくしても、読み出しは範囲の中で止まる。
            bytes=Slice(archive,page);bytes[0]=0xFF;bytes[1]=0xFF;
            descriptor.Crc=VirtualGeometryPageCodec.ComputeCrc32(bytes,0,bytes.Length);
            Assert.Throws<InvalidDataException>(()=>VirtualGeometryStreamCodec.DecodePayload(bytes,descriptor,archive.Metadata));
            // 末尾を欠くと、size の検査で拒む。
            bytes=Slice(archive,page);Array.Resize(ref bytes,bytes.Length-1);
            Assert.Throws<InvalidDataException>(()=>VirtualGeometryStreamCodec.DecodePayload(bytes,archive.Metadata.Pages[page],archive.Metadata));
        }
    }
}
