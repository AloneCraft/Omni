Shader "Hidden/Omni/Verification/DepthResolution"
{
    SubShader
    {
        Pass
        {
            Cull Off ZWrite On ZTest Always
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag

            // D08 A は格納だけ、B は描画空間の奥行きからの量子化も通す。
            StructuredBuffer<uint> _Indices;
            StructuredBuffer<float2> _DrawingDepth;
            float2 _NearPair;
            float2 _IndexPerUnit;
            int _Stage;

            static const uint LastIndex = 0x3c000000u;
            static const uint OneBits = 0x3f800000u;

            float2 TwoSum(float a, float b)
            {
                precise float s = a + b;
                precise float v = s - a;
                precise float e = (a - (s - v)) + (b - v);
                return float2(s, e);
            }

            float2 Split(float a)
            {
                precise float t = a * 4097.0f;
                precise float hi = t - (t - a);
                return float2(hi, a - hi);
            }

            uint QuantizeDrawingDepth(float2 z)
            {
                precise float2 d = TwoSum(z.x, -_NearPair.x);
                // 近面と上位値が等しい場合も、積の残差まで下位項を独立に運ぶ。
                precise float low = d.y + (z.y - _NearPair.y);
                // CPU で K / (F - N) を上下に分割。mad が融合しない GPU でも積の残差を保つ。
                precise float2 a = Split(d.x);
                precise float2 b = Split(_IndexPerUnit.x);
                precise float p = d.x * _IndexPerUnit.x;
                precise float e = ((a.x * b.x - p) + a.x * b.y + a.y * b.x) + a.y * b.y;
                e += d.x * _IndexPerUnit.y + low * _IndexPerUnit.x;
                // 大きい整数に小数を足す前に分離し、ちょうど半分なら偶数側へ丸める。
                if (p < 0.0f) return 0u;
                if (p > 2.0f * (float)LastIndex) return LastIndex;
                precise float whole = floor(p);
                precise float residual = (p - whole) + e;
                precise float shift = floor(residual);
                precise float fraction = residual - shift;
                int index = (int)whole + (int)shift;
                if (fraction > 0.5f || (fraction == 0.5f && (index & 1) != 0)) ++index;
                return (uint)clamp(index, 0, (int)LastIndex);
            }

            float4 Vert(uint id : SV_VertexID) : SV_POSITION
            {
                return float4(id == 1u ? 3 : -1, id == 2u ? 3 : -1, 0, 1);
            }

            float Frag(float4 pixel : SV_POSITION) : SV_Depth
            {
                uint x = (uint)pixel.x;
                uint i = _Stage == 0 ? _Indices[x] : QuantizeDrawingDepth(_DrawingDepth[x]);
                return asfloat(OneBits - min(i, LastIndex));
            }
            ENDHLSL
        }
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex ReadVert
            #pragma fragment ReadFrag
            Texture2D<float> _StoredDepth;
            StructuredBuffer<float2> _DrawingDepth;
            float4 ReadVert(uint id : SV_VertexID) : SV_POSITION
            {
                return float4(id == 1u ? 3 : -1, id == 2u ? 3 : -1, 0, 1);
            }
            float4 ReadFrag(float4 pixel : SV_POSITION) : SV_Target
            {
                float raw = _StoredDepth.Load(int3((int)pixel.x, 0, 0));
                uint bits = asuint(raw);
                // -1 は背景または規約外。整数を 16 ビットずつ格納して読戻す。
                if (bits < 0x03800000u || bits > 0x3f800000u) return float4(raw, -1, -1, 1);
                uint index = 0x3f800000u - bits;
                return float4(raw, index >> 16u, index & 65535u, _DrawingDepth[(uint)pixel.x].y);
            }
            ENDHLSL
        }
    }
}
