#ifndef OMNI_RADIAL_GRASS_WIND_INCLUDED
#define OMNI_RADIAL_GRASS_WIND_INCLUDED

// Terrain detail grass for Radial rendering: wind sway, waving tint and billboard expansion.
// The vertex data follows RadialTerrainVegetationBackend.GrassMesh: uv.y is the blade height (0 root, 1 tip),
// billboard grass stores its centre in positionOS and the corner offset in tangentOS.xy.
// _GrassWave = (TerrainData speed, amount, strength, billboard flag), _GrassTint = waving tint.
// The wave shape follows URP's TerrainWaveGrass (Shaders/Terrain/WavingGrassInput.hlsl): sin^4 waves, the
// lighting term taken before the bending amount, and the bending strength applied to both the amount and the move.
// Match the native Terrain shader inputs measured for Speed, Amount and Strength.
float3 OmniGrassWaveParameters()
{
    return float3(_Time.y * _GrassWave.z * 0.05, _GrassWave.x * 0.4, _GrassWave.y * 6.0);
}

float3 OmniGrassPosition(float3 positionOS, float2 uv, float4 vertexColor, float4 tangentOS, out float3 tint)
{
    tint = float3(1.0, 1.0, 1.0);
    float3 p = positionOS;
    bool billboard = _GrassWave.w > 0.5;
    if (billboard)
    {
        // URP の TerrainBillboardGrass は横だけカメラに向け、縦は地形の Y 軸に沿わせます。
        p += tangentOS.x * UNITY_MATRIX_V[0].xyz;
        p.y += tangentOS.y;
    }

    float3 wave = OmniGrassWaveParameters();
    float windTime = wave.x;
    float waveSize = wave.y;
    float4 waveXSize = float4(0.012, 0.02, 0.06, 0.024) * waveSize;
    float4 waveZSize = float4(0.006, 0.02, 0.02, 0.05) * waveSize;
    float4 waveSpeed = float4(0.3, 0.5, 0.4, 1.2) * 4.0;
    float4 waveXMove = float4(0.012, 0.02, -0.06, 0.048) * 2.0;
    float4 waveZMove = float4(0.006, 0.02, -0.02, 0.1);

    float4 waves = p.x * waveXSize + p.z * waveZSize + windTime * waveSpeed;
    // URP FastSinCos uses this polynomial rather than a hardware sine.
    float4 angle = frac(waves) * 6.408849 - 3.1415927;
    float4 angleSquared = angle * angle;
    float4 angleCubed = angleSquared * angle;
    float4 angleFifth = angleCubed * angleSquared;
    float4 angleSeventh = angleFifth * angleSquared;
    float4 s = angle - 0.16161616 * angleCubed + 0.0083333 * angleFifth - 0.00019841 * angleSeventh;
    s = s * s;
    s = s * s;
    float lighting = dot(s, normalize(float4(1.0, 1.0, 0.4, 0.2))) * 0.7;
    // WavingGrassBillboardVert uses the corner's height offset in metres.
    // For fixed grass URP uses normalized blade height multiplied by bending.
    s *= billboard ? tangentOS.y : uv.y * wave.z;
    float3 waveMove = float3(dot(s, waveXMove), 0.0, dot(s, waveZMove));
    p.xz -= waveMove.xz * wave.z;

    float3 waveColor = lerp(float3(0.5, 0.5, 0.5), _GrassTint.rgb, lighting);
    tint = 2.0 * waveColor * vertexColor.rgb;
    return p;
}

#endif
