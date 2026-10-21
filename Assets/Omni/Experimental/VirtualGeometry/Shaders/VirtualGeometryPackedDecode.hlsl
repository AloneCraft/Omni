#ifndef VIRTUAL_GEOMETRY_PACKED_DECODE_INCLUDED
#define VIRTUAL_GEOMETRY_PACKED_DECODE_INCLUDED
// streaming archive(版 6)の page を、符号化したまま GPU の pool に置いた形の読み取り(頂点の shader と index を作る compute が共有する)。
// 並びの定義は VirtualGeometryPayloadCoder.cs の要約と同じ。include する側は、pool の語の配列を返す macro VG_PACKED_WORD(i) を先に定義する。

#define VG_PACKED_HEADER_WORDS 2u
#define VG_PACKED_RECORD_WORDS 8u
#define VG_PACKED_NORMAL_BITS 10u
// visible index は (cluster の番号 << VG_PACKED_LOCAL_BITS) | cluster 内の頂点番号。
#define VG_PACKED_LOCAL_BITS 9u
#define VG_PACKED_LOCAL_MASK 511u
#define VG_PACKED_DELTA_BITS 5u
#define VG_PACKED_CHECKPOINT_INTERVAL 32u
#define VG_PACKED_CHECKPOINT_BITS 9u

struct VGPackedSegment
{
    uint vertexCount;
    uint indexCount;
    uint dataWord;
    uint bitsX;
    uint bitsY;
    uint bitsZ;
    uint indexBits;
    uint delta;
    uint bitsU;
    uint bitsV;
    uint3 low;
    uint2 uvLow;
    uint bitsPerVertex;
};

// pool の語 [wordBase + (bitOffset >> 5)] から、下位から数えた bitOffset 番目の bit を先頭に bits(0〜32)bit を読む。
uint VGPackedRead(uint wordBase,uint bitOffset,uint bits)
{
    if(bits == 0u) { return 0u; }
    uint word=wordBase+(bitOffset >> 5);
    uint shift=bitOffset & 31u;
    uint value=VG_PACKED_WORD(word) >> shift;
    if(shift+bits > 32u) { value|=VG_PACKED_WORD(word+1u) << (32u-shift); }
    return bits >= 32u ? value : (value & ((1u << bits)-1u));
}

// pageWord は page の先頭の語、ordinal はその page の中の cluster の番号。
VGPackedSegment VGPackedLoadSegment(uint pageWord,uint ordinal)
{
    uint record=pageWord+VG_PACKED_HEADER_WORDS+ordinal*VG_PACKED_RECORD_WORDS;
    uint r0=VG_PACKED_WORD(record);
    uint r2=VG_PACKED_WORD(record+2u);
    uint r6=VG_PACKED_WORD(record+6u);
    VGPackedSegment segment;
    segment.vertexCount=r0 & 0xFFFFu;
    segment.indexCount=r0 >> 16;
    segment.dataWord=VG_PACKED_WORD(record+1u);
    segment.bitsX=r2 & 31u;
    segment.bitsY=(r2 >> 5) & 31u;
    segment.bitsZ=(r2 >> 10) & 31u;
    segment.indexBits=(r2 >> 15) & 31u;
    segment.delta=(r2 >> 20) & 1u;
    segment.bitsU=(r2 >> 21) & 31u;
    segment.bitsV=(r2 >> 26) & 31u;
    segment.low=uint3(VG_PACKED_WORD(record+3u),VG_PACKED_WORD(record+4u),VG_PACKED_WORD(record+5u));
    segment.uvLow=uint2(r6 & 0xFFFFu,r6 >> 16);
    segment.bitsPerVertex=VG_PACKED_WORD(record+7u);
    return segment;
}
#endif
