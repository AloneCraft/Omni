#ifndef OMNI_RADIAL_GRASS_WIND_INCLUDED
#define OMNI_RADIAL_GRASS_WIND_INCLUDED

// Terrain detail grass for Radial rendering: wind sway, waving tint and billboard expansion.
// The vertex data follows RadialTerrainVegetationBackend.GrassMesh: uv.y is the blade height (0 root, 1 tip),
// billboard grass stores its centre in positionOS and the corner offset in tangentOS.xy.
// _GrassWave = (wind speed, wave size, bending strength, billboard flag), _GrassTint = waving tint.
// The wave shape follows URP's TerrainWaveGrass (Shaders/Terrain/WavingGrassInput.hlsl): sin^4 waves, the
// lighting term taken before the bending amount, and the bending strength applied to both the amount and the move.
// The time term (_Time.y * wind speed) is NOT yet calibrated against the native renderer's _WaveAndDistance.x.
float3 OmniGrassPosition(float3 positionOS, float2 uv, float4 vertexColor, float4 tangentOS, out float3 tint)
{
    tint = float3(1.0, 1.0, 1.0);
    float3 p = positionOS;
    if (_GrassWave.w > 0.5)
    {
        // Native billboard: pos += offset.x * cameraRight + offset.y * cameraUp (terrain has no rotation).
        p += tangentOS.x * UNITY_MATRIX_V[0].xyz + tangentOS.y * UNITY_MATRIX_V[1].xyz;
    }

    float windTime = _Time.y * _GrassWave.x;
    float waveSize = _GrassWave.y;
    float4 waveXSize = float4(0.012, 0.02, 0.06, 0.024) * waveSize;
    float4 waveZSize = float4(0.006, 0.02, 0.02, 0.05) * waveSize;
    float4 waveSpeed = float4(0.3, 0.5, 0.4, 1.2) * 4.0;
    float4 waveXMove = float4(0.012, 0.02, -0.06, 0.048) * 2.0;
    float4 waveZMove = float4(0.006, 0.02, -0.02, 0.1);

    float4 waves = p.x * waveXSize + p.z * waveZSize + windTime * waveSpeed;
    waves = frac(waves);
    float4 s = sin(waves * 6.28318530718);
    s = s * s;
    s = s * s;
    float lighting = dot(s, normalize(float4(1.0, 1.0, 0.4, 0.2))) * 0.7;
    // URP: waveAmount = color.a (blade height) * bending; the move is scaled by bending once more.
    s *= uv.y * _GrassWave.z;
    float3 waveMove = float3(dot(s, waveXMove), 0.0, dot(s, waveZMove));
    p.xz -= waveMove.xz * _GrassWave.z;

    float3 waveColor = lerp(float3(0.5, 0.5, 0.5), _GrassTint.rgb, lighting);
    tint = 2.0 * waveColor * vertexColor.rgb;
    return p;
}

#endif
