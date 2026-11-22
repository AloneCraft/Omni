// Earth2 の区画の形(Docs/Plans/0.2.0/Earth2Design.md)。区画の一覧 _Earth2Tiles(C# の Earth2Quadtree.WriteInstance と同じ並び)から、
// 格子の頂点の番号を、目が原点・天体の局所の軸の位置へ写す。いまは高さ 0 の球(段階 1)。
// 精度: 区画の中心の目からの差は CPU が倍精度で引いて渡す。区画の中の点は「中心からの小さな差」で球面の位置を作る式で求める(桁落ちしない)。
// 寄せ方(CDLOD): 奇数の番号の頂点を、粗い格子での位置(隣の 2 頂点の中点。球の上ではなく直線の上)へ距離に応じて寄せる。
// 寄せ終わると細かい区画の縁は粗い隣の縁の直線と同じになり、すき間が出ない。立方体の面の境でも、向きによらず同じ点へ寄る。
#ifndef EARTH2_HEIGHT_INCLUDED
#define EARTH2_HEIGHT_INCLUDED

StructuredBuffer<float4> _Earth2Tiles;
// x: 球の半径(天体の局所の長さ)
float4 _Earth2Planet;

#define EARTH2_GRID_CELLS 64.0

// 面ごとの U・V(C# の Earth2Quadtree と同じ。外から見て U が右、V が上)。
static const float3 Earth2FaceU[6] = { float3(0, 0, 1), float3(0, 0, -1), float3(1, 0, 0), float3(1, 0, 0), float3(-1, 0, 0), float3(1, 0, 0) };
static const float3 Earth2FaceV[6] = { float3(0, 1, 0), float3(0, 1, 0), float3(0, 0, 1), float3(0, 0, -1), float3(0, 1, 0), float3(0, 1, 0) };

struct Earth2TileData
{
    float3 centerFromEye; // 区画の中心の目からの差
    float uvStep;         // 1 マスの uv の幅
    float3 cubeCenter;    // 中心の面の点(球へ写す前)
    float morphStart;     // 寄せ始めの距離
    float morphEnd;       // 寄せ終わりの距離
    uint face;
    uint level;
};

Earth2TileData Earth2LoadTile(uint instance)
{
    float4 a = _Earth2Tiles[instance * 3];
    float4 b = _Earth2Tiles[instance * 3 + 1];
    float4 c = _Earth2Tiles[instance * 3 + 2];
    Earth2TileData tile;
    tile.centerFromEye = a.xyz;
    tile.uvStep = a.w;
    tile.cubeCenter = b.xyz;
    tile.morphStart = b.w;
    tile.morphEnd = c.x;
    tile.face = (uint)(c.y + 0.5);
    tile.level = (uint)(c.z + 0.5);
    return tile;
}

// 面の点 cubeCenter + delta を球へ写した位置と、cubeCenter を写した位置の差(×半径)。
// 1/|q| − 1/|c| = −(2 c·d + d·d) / ((|c| + |q|)|q||c|) で、近い値どうしの引き算をしない。
float3 Earth2SphereOffset(float3 cubeCenter, float3 delta, float radius)
{
    precise float3 q = cubeCenter + delta;
    precise float lq = sqrt(dot(q, q));
    precise float lc = sqrt(dot(cubeCenter, cubeCenter));
    precise float change = -(2.0 * dot(cubeCenter, delta) + dot(delta, delta)) / ((lc + lq) * lq * lc);
    return radius * (delta / lq + cubeCenter * change);
}

// 格子の番号 g(0〜64)の点の、面の点の中心からの差。
float3 Earth2CubeDelta(Earth2TileData tile, float2 g)
{
    float2 d = (g - EARTH2_GRID_CELLS * 0.5) * tile.uvStep;
    return d.x * Earth2FaceU[tile.face] + d.y * Earth2FaceV[tile.face];
}

// 格子の番号 g の点の、目からの位置(寄せる前)。
float3 Earth2TilePoint(Earth2TileData tile, float2 g)
{
    return tile.centerFromEye + Earth2SphereOffset(tile.cubeCenter, Earth2CubeDelta(tile, g), _Earth2Planet.x);
}

struct Earth2Vertex
{
    float3 positionOS; // 目からの位置(天体の局所の軸)
    float3 up;         // 外向きの方向(天体の局所の軸。長さは 1 でなくてよい)
    float morph;       // 寄せた割合(0〜1)
};

// すその深さ(1 マスの幅に対する比)。境目の丸めのずれ(相対 約 1e-7)より十分に大きく、外からは見えない深さ。
#define EARTH2_SKIRT_DEPTH 0.5

// 格子の頂点(xy = 番号、z = 1 ならすそ)を、寄せた後の位置にする。すそは縁の頂点と同じ位置から、外向きと逆へ下げる。
Earth2Vertex Earth2TileVertex(uint instance, float3 grid)
{
    float2 g = grid.xy;
    Earth2TileData tile = Earth2LoadTile(instance);
    precise float3 p = Earth2TilePoint(tile, g);
    float3 up = tile.cubeCenter + Earth2CubeDelta(tile, g);
    // 粗い格子での位置: 奇数の番号の向きの、隣の 2 頂点の中点(両方奇数なら、三角形の対角線 (i−1, j+1)-(i+1, j−1) の中点)。
    uint2 index = (uint2)(g + 0.5);
    bool oddI = (index.x & 1u) != 0u;
    bool oddJ = (index.y & 1u) != 0u;
    precise float3 target = p;
    float3 targetUp = up;
    if (oddI || oddJ)
    {
        float2 offsetA = oddI && oddJ ? float2(-1.0, 1.0) : (oddI ? float2(-1.0, 0.0) : float2(0.0, -1.0));
        float2 offsetB = -offsetA;
        target = 0.5 * (Earth2TilePoint(tile, g + offsetA) + Earth2TilePoint(tile, g + offsetB));
        targetUp = tile.cubeCenter + 0.5 * (Earth2CubeDelta(tile, g + offsetA) + Earth2CubeDelta(tile, g + offsetB));
    }
    float morph = saturate((length(p) - tile.morphStart) / (tile.morphEnd - tile.morphStart));
    Earth2Vertex vertex;
    vertex.positionOS = p + (target - p) * morph;
    vertex.up = lerp(up, targetUp, morph);
    if (grid.z > 0.5)
    {
        vertex.positionOS -= normalize(vertex.up) * (EARTH2_SKIRT_DEPTH * tile.uvStep * _Earth2Planet.x);
    }
    vertex.morph = morph;
    return vertex;
}
#endif
