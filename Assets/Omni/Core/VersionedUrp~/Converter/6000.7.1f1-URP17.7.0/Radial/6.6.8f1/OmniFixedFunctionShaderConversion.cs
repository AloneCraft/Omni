using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Omni.Editor.Manager.ShaderLab;
using Omni.Localization;

namespace Omni.Editor.Manager.Radial
{
    /// <summary>
    /// プログラム（HLSLPROGRAM／CGPROGRAM／HLSLINCLUDE／CGINCLUDE）の無い固定機能だけの Shader（URP 3D Sample の
    /// <c>Custom/StencilOnly</c> のような、Stencil と ColorMask 0 だけの Pass）を Radial 版へ変換できるかを判定し、
    /// 各 Pass の末尾に足すプログラムを作ります（使うのは <see cref="OmniShaderPatcher"/> と
    /// <see cref="OmniShaderPipelineValidator"/>）。
    /// <para>
    /// 固定機能の Pass は頂点を Unity 自身が変換するので、そのままでは対数（Radial）の写像を足す所がありません。
    /// 変換器は描画の状態（Stencil、ColorMask、ZWrite、ZTest など）には触れず、他の変換済みの Pass と同じ頂点の写像と、
    /// 同じ深度の契約（画素ごとの Radial の深度、<c>OmniRadialResolveFragmentDepth</c>）を持つプログラムを足します。
    /// Stencil の Pass 操作は深度の判定にも通った画素にだけ効くので、ステンシルが書かれる形と位置を保つには、深度も
    /// 同じ物体を描く Radial の Pass と同じ値にする必要があります（URP の SpatialMappingOcclusion の変換と同じ扱い）。
    /// </para>
    /// <para>
    /// 足すプログラムは色を出さないので、変換するのは色を書かない（ColorMask 0 の）Pass だけです。固定機能の色の計算
    /// （SetTexture の合成、Lighting、Material、Color など）を再現する必要がある Pass、知らない命令、画素ごとの深度と
    /// 両立しない状態（0 以外の Offset、AlphaToMask On）、描画を前提にできない LightMode と、URP 以外の RenderPipeline タグを
    /// 持つ Shader は変換しません（Fail Closed）。
    /// </para>
    /// </summary>
    internal static class OmniFixedFunctionShaderConversion
    {
        internal static string TranslateKnownUrpSample(string source)
        {
            string translated = TranslateKnownUrpFont(source);
            if (!ReferenceEquals(source, translated)) return translated;
            translated = TranslateKnownToonFace(source);
            return ReferenceEquals(source, translated) ? TranslateKnownToonMirror(source) : translated;
        }

        // 既知のサンプルを、同じ描画状態と色を持つURP Passへ変換する。
        // 全文一致で、同名でも描画内容が異なるカスタムShaderには適用しない。
        internal static string TranslateKnownToonMirror(string source)
        {
            if (source == null || !source.TrimStart().StartsWith(
                    "Shader \"Hidden/UnityChan/MirrorReflection\"", StringComparison.Ordinal))
                return source;

            const string expected =
                "Shader \"Hidden/UnityChan/MirrorReflection\"\n" +
                "{\n" +
                "    Properties\n" +
                "    {\n" +
                "        _MainTex (\"Base (RGB)\", 2D) = \"white\" {}\n" +
                "        [HideInInspector] _ReflectionTex (\"\", 2D) = \"white\" {}\n" +
                "    }\n" +
                "    SubShader\n" +
                "    {\n" +
                "        Tags { \"RenderType\"=\"Opaque\" }\n" +
                "        LOD 100\n" +
                "\n" +
                "        Pass {\n" +
                "            CGPROGRAM\n" +
                "            #pragma vertex vert\n" +
                "            #pragma fragment frag\n" +
                "            #include \"UnityCG.cginc\"\n" +
                "            struct v2f\n" +
                "            {\n" +
                "                float2 uv : TEXCOORD0;\n" +
                "                float4 refl : TEXCOORD1;\n" +
                "                float4 pos : SV_POSITION;\n" +
                "            };\n" +
                "            float4 _MainTex_ST;\n" +
                "            v2f vert(float4 pos : POSITION, float2 uv : TEXCOORD0)\n" +
                "            {\n" +
                "                v2f o;\n" +
                "                o.pos = UnityObjectToClipPos (pos);\n" +
                "                o.uv = TRANSFORM_TEX(uv, _MainTex);\n" +
                "                o.refl = ComputeScreenPos (o.pos);\n" +
                "                return o;\n" +
                "            }\n" +
                "            sampler2D _MainTex;\n" +
                "            sampler2D _ReflectionTex;\n" +
                "            fixed4 frag(v2f i) : SV_Target\n" +
                "            {\n" +
                "                fixed4 wcoord = (i.refl.xyzw/i.refl.w);\n" +
                "                fixed4 tex = tex2D(_MainTex, i.uv);\n" +
                "                fixed4 refl = tex2Dproj(_ReflectionTex, UNITY_PROJ_COORD(wcoord));\n" +
                "                return tex * refl;\n" +
                "            }\n" +
                "            ENDCG\n" +
                "        }\n" +
                "    }\n" +
                "}";
            if (!string.Equals(source.Replace("\r\n", "\n").Trim(), expected, StringComparison.Ordinal))
                return source;

            return
                "Shader \"Hidden/UnityChan/MirrorReflection\"\n" +
                "{\n" +
                "    Properties\n" +
                "    {\n" +
                "        _MainTex (\"Base (RGB)\", 2D) = \"white\" {}\n" +
                "        [HideInInspector] _ReflectionTex (\"\", 2D) = \"white\" {}\n" +
                "    }\n" +
                "    SubShader\n" +
                "    {\n" +
                "        Tags { \"RenderType\"=\"Opaque\" \"RenderPipeline\"=\"UniversalPipeline\" }\n" +
                "        LOD 100\n" +
                "\n" +
                "        Pass {\n" +
                "            HLSLPROGRAM\n" +
                "            #pragma target 4.5\n" +
                "            #pragma vertex MirrorVertex\n" +
                "            #pragma fragment MirrorFragment\n" +
                "            #pragma multi_compile_instancing\n" +
                "            #include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl\"\n" +
                "\n" +
                "            TEXTURE2D(_MainTex);\n" +
                "            SAMPLER(sampler_MainTex);\n" +
                "            TEXTURE2D(_ReflectionTex);\n" +
                "            SAMPLER(sampler_ReflectionTex);\n" +
                "            CBUFFER_START(UnityPerMaterial)\n" +
                "                float4 _MainTex_ST;\n" +
                "            CBUFFER_END\n" +
                "\n" +
                "            struct MirrorAttributes\n" +
                "            {\n" +
                "                float4 positionOS : POSITION;\n" +
                "                float2 uv : TEXCOORD0;\n" +
                "                UNITY_VERTEX_INPUT_INSTANCE_ID\n" +
                "            };\n" +
                "\n" +
                "            struct MirrorVaryings\n" +
                "            {\n" +
                "                float4 positionCS : SV_POSITION;\n" +
                "                float2 uv : TEXCOORD0;\n" +
                "                float4 reflectionPosition : TEXCOORD1;\n" +
                "                UNITY_VERTEX_OUTPUT_STEREO\n" +
                "            };\n" +
                "\n" +
                "            MirrorVaryings MirrorVertex(MirrorAttributes input)\n" +
                "            {\n" +
                "                MirrorVaryings output = (MirrorVaryings)0;\n" +
                "                UNITY_SETUP_INSTANCE_ID(input);\n" +
                "                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);\n" +
                "                VertexPositionInputs vertexPosition = GetVertexPositionInputs(input.positionOS.xyz);\n" +
                "                output.positionCS = vertexPosition.positionCS;\n" +
                "                output.reflectionPosition = vertexPosition.positionNDC;\n" +
                "                output.uv = TRANSFORM_TEX(input.uv, _MainTex);\n" +
                "                return output;\n" +
                "            }\n" +
                "\n" +
                "            half4 MirrorFragment(MirrorVaryings input) : SV_Target\n" +
                "            {\n" +
                "                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);\n" +
                "                // Interpolate like the original. The pixel position differs slightly and moves the reflected edges.\n" +
                "                float2 reflectionUv = input.reflectionPosition.xy / input.reflectionPosition.w;\n" +
                "                half4 baseColor = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);\n" +
                "                half4 reflection = SAMPLE_TEXTURE2D(_ReflectionTex, sampler_ReflectionTex, reflectionUv);\n" +
                "                return baseColor * reflection;\n" +
                "            }\n" +
                "            ENDHLSL\n" +
                "        }\n" +
                "    }\n" +
                "}";
        }

        // 既知のサンプルを、同じ描画状態と色を持つURP Passへ変換する。
        // 全文一致で、同名でも描画内容が異なるカスタムShaderには適用しない。
        // ラスタ位置と深度を保ち、文字の UV だけを物理面の透視補間へ戻す。除算はテクスチャの微分計算より先に行う。
        internal static string TranslateKnownUrpFont(string source)
        {
            if (source == null || !source.TrimStart().StartsWith(
                    "Shader \"GUI/3D Text Shader - Cull Back\"", StringComparison.Ordinal))
                return source;

            const string expected =
                "Shader \"GUI/3D Text Shader - Cull Back\" {\n" +
                "    Properties {\n" +
                "        _MainTex (\"Font Texture\", 2D) = \"white\" {}\n" +
                "        _Color (\"Text Color\", Color) = (1,1,1,1)\n" +
                "    }\n" +
                "\n" +
                "    SubShader {\n" +
                "        Tags { \"Queue\"=\"Transparent\" \"IgnoreProjector\"=\"True\" \"RenderType\"=\"Transparent\" }\n" +
                "        Lighting Off Cull Back ZWrite Off Fog { Mode Off }\n" +
                "        Blend SrcAlpha OneMinusSrcAlpha\n" +
                "        Pass {\n" +
                "            Color [_Color]\n" +
                "            SetTexture [_MainTex] {\n" +
                "                combine primary, texture * primary\n" +
                "            }\n" +
                "        }\n" +
                "    }\n" +
                "}";
            if (!string.Equals(source.Replace("\r\n", "\n").Trim(), expected, StringComparison.Ordinal))
                return source;

            return
                "Shader \"GUI/3D Text Shader - Cull Back\" {\n" +
                "    Properties {\n" +
                "        _MainTex (\"Font Texture\", 2D) = \"white\" {}\n" +
                "        _Color (\"Text Color\", Color) = (1,1,1,1)\n" +
                "    }\n" +
                "\n" +
                "    SubShader {\n" +
                "        Tags { \"Queue\"=\"Transparent\" \"IgnoreProjector\"=\"True\" \"RenderType\"=\"Transparent\" \"RenderPipeline\"=\"UniversalPipeline\" }\n" +
                "        Cull Back\n" +
                "        ZWrite Off\n" +
                "        Blend SrcAlpha OneMinusSrcAlpha\n" +
                "        Pass {\n" +
                "            HLSLPROGRAM\n" +
                "            #pragma target 4.5\n" +
                "            #pragma vertex TextVertex\n" +
                "            #pragma fragment TextFragment\n" +
                "            #pragma multi_compile_instancing\n" +
                "            #include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl\"\n" +
                "\n" +
                "            TEXTURE2D(_MainTex);\n" +
                "            SAMPLER(sampler_MainTex);\n" +
                "            CBUFFER_START(UnityPerMaterial)\n" +
                "                half4 _Color;\n" +
                "            CBUFFER_END\n" +
                "\n" +
                "            struct TextAttributes\n" +
                "            {\n" +
                "                float3 positionOS : POSITION;\n" +
                "                float2 uv : TEXCOORD0;\n" +
                "                UNITY_VERTEX_INPUT_INSTANCE_ID\n" +
                "            };\n" +
                "\n" +
                "            struct TextVaryings\n" +
                "            {\n" +
                "                float4 positionCS : SV_POSITION;\n" +
                "                float3 uv : TEXCOORD0;\n" +
                "                float4 depthPositionOS : TEXCOORD1;\n" +
                "                UNITY_VERTEX_INPUT_INSTANCE_ID\n" +
                "                UNITY_VERTEX_OUTPUT_STEREO\n" +
                "            };\n" +
                "\n" +
                "            TextVaryings TextVertex(TextAttributes input)\n" +
                "            {\n" +
                "                TextVaryings output = (TextVaryings)0;\n" +
                "                UNITY_SETUP_INSTANCE_ID(input);\n" +
                "                UNITY_TRANSFER_INSTANCE_ID(input, output);\n" +
                "                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);\n" +
                "                output.positionCS = TransformObjectToHClip(input.positionOS);\n" +
                "                output.depthPositionOS = OmniRadialInvariantDepthPosition(input.positionOS);\n" +
                "                float weight = output.depthPositionOS.w;\n" +
                "                output.uv = float3(input.uv * weight, weight);\n" +
                "                return output;\n" +
                "            }\n" +
                "\n" +
                "            half4 TextFragment(TextVaryings input, out float outputDepth : SV_Depth) : SV_Target\n" +
                "            {\n" +
                "                UNITY_SETUP_INSTANCE_ID(input);\n" +
                "                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);\n" +
                // ZWrite Off でも台の深度と同じ符号化で比較する必要がある。
                "                outputDepth = OmniRadialResolveFragmentDepth(input.depthPositionOS, input.positionCS.z);\n" +
                "                half alpha = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv.xy / input.uv.z).a;\n" +
                "                return half4(_Color.rgb, _Color.a * alpha);\n" +
                "            }\n" +
                "            ENDHLSL\n" +
                "        }\n" +
                "    }\n" +
                "}";
        }

        // 既知のサンプルを、同じ描画状態と色を持つURP Passへ変換する。
        // 全文一致で、同名でも描画内容が異なるカスタムShaderには適用しない。
        internal static string TranslateKnownToonFace(string source)
        {
            if (source == null || !source.TrimStart().StartsWith(
                    "Shader \"Unlit/FaceOrientation\"", StringComparison.Ordinal))
                return source;

            const string expected =
                "Shader \"Unlit/FaceOrientation\"\n" +
                "{\n" +
                "    Properties\n" +
                "    {\n" +
                "        _ColorFront (\"Front Color\", Color) = (1,0.7,0.7,1)\n" +
                "        _ColorBack (\"Back Color\", Color) = (0.7,1,0.7,1)\n" +
                "    }\n" +
                "    SubShader\n" +
                "    {\n" +
                "        Pass\n" +
                "        {\n" +
                "            Cull Off // \u88cf\u5411\u304d\u306e\u30ab\u30ea\u30f3\u30b0\u3092\u30aa\u30d5\u306b\u3057\u307e\u3059\n" +
                "\n" +
                "            CGPROGRAM\n" +
                "            #pragma vertex vert\n" +
                "            #pragma fragment frag\n" +
                "            #pragma target 3.0\n" +
                "\n" +
                "            float4 vert (float4 vertex : POSITION) : SV_POSITION\n" +
                "            {\n" +
                "                return UnityObjectToClipPos(vertex);\n" +
                "            }\n" +
                "\n" +
                "            fixed4 _ColorFront;\n" +
                "            fixed4 _ColorBack;\n" +
                "\n" +
                "            fixed4 frag (fixed facing : VFACE) : SV_Target\n" +
                "            {\n" +
                "                // VFACE \u5165\u529b\u306f\u6b63\u9762\u5411\u304d\u3067\u306f\u8ca0\u306e\u5024\u3001\n" +
                "                // \u88cf\u5411\u304d\u3067\u306f\u8ca0\u306e\u5024\u3067\u3059\u3002\u305d\u306e\u5024\u306b\u3088\u3063\u3066\n" +
                "                // 2 \u8272\u306e\u3046\u3061\u306e 1 \u3064\u3092\u51fa\u529b\u3057\u307e\u3059\u3002\n" +
                "                return facing > 0 ? _ColorFront : _ColorBack;\n" +
                "            }\n" +
                "            ENDCG\n" +
                "        }\n" +
                "    }\n" +
                "}";
            if (!string.Equals(source.Replace("\r\n", "\n").Trim(), expected, StringComparison.Ordinal))
                return source;

            return
                "Shader \"Unlit/FaceOrientation\"\n" +
                "{\n" +
                "    Properties\n" +
                "    {\n" +
                "        _ColorFront (\"Front Color\", Color) = (1,0.7,0.7,1)\n" +
                "        _ColorBack (\"Back Color\", Color) = (0.7,1,0.7,1)\n" +
                "    }\n" +
                "    SubShader\n" +
                "    {\n" +
                "        Tags { \"RenderPipeline\"=\"UniversalPipeline\" }\n" +
                "        Pass\n" +
                "        {\n" +
                "            Cull Off // \u88cf\u5411\u304d\u306e\u30ab\u30ea\u30f3\u30b0\u3092\u30aa\u30d5\u306b\u3057\u307e\u3059\n" +
                "\n" +
                "            HLSLPROGRAM\n" +
                "            #pragma target 4.5\n" +
                "            #pragma vertex FaceVertex\n" +
                "            #pragma fragment FaceFragment\n" +
                "            #pragma multi_compile_instancing\n" +
                "            #include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl\"\n" +
                "\n" +
                "            CBUFFER_START(UnityPerMaterial)\n" +
                "                half4 _ColorFront;\n" +
                "                half4 _ColorBack;\n" +
                "            CBUFFER_END\n" +
                "\n" +
                "            struct FaceAttributes\n" +
                "            {\n" +
                "                float3 positionOS : POSITION;\n" +
                "                UNITY_VERTEX_INPUT_INSTANCE_ID\n" +
                "            };\n" +
                "\n" +
                "            struct FaceVaryings\n" +
                "            {\n" +
                "                float4 positionCS : SV_POSITION;\n" +
                "                UNITY_VERTEX_OUTPUT_STEREO\n" +
                "            };\n" +
                "\n" +
                "            FaceVaryings FaceVertex(FaceAttributes input)\n" +
                "            {\n" +
                "                FaceVaryings output = (FaceVaryings)0;\n" +
                "                UNITY_SETUP_INSTANCE_ID(input);\n" +
                "                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);\n" +
                "                output.positionCS = TransformObjectToHClip(input.positionOS);\n" +
                "                return output;\n" +
                "            }\n" +
                "\n" +
                "            half4 FaceFragment(FaceVaryings input, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target\n" +
                "            {\n" +
                "                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);\n" +
                "                return IS_FRONT_VFACE(facing, _ColorFront, _ColorBack);\n" +
                "            }\n" +
                "            ENDHLSL\n" +
                "        }\n" +
                "    }\n" +
                "}";
        }

        /// <summary>固定機能だけの Shader かどうかと、変換できるかの判定です。</summary>
        internal sealed class Classification
        {
            /// <summary>プログラムを1つも持たない固定機能だけの Shader でない（通常の Shader の）判定です。</summary>
            internal static readonly Classification NotFixedFunction = new Classification(false, false, null);

            internal Classification(bool isFixedFunction, bool isConvertible, string reason)
            {
                IsFixedFunction = isFixedFunction;
                IsConvertible = isConvertible;
                Reason = reason;
            }

            /// <summary>プログラムの無い固定機能だけの Shader なら true です。</summary>
            internal bool IsFixedFunction { get; }

            /// <summary>変換器が全ての Pass に Radial のプログラムを足して変換できるなら true です。</summary>
            internal bool IsConvertible { get; }

            /// <summary>変換しない理由（Editor の言語）。変換できるとき、固定機能でないときは null です。</summary>
            internal string Reason { get; }
        }

        /// <summary>足すプログラムの頂点関数の名前です。</summary>
        internal const string VertexFunction = "OmniFixedFunctionVertex";

        /// <summary>足すプログラムのフラグメント関数の名前です。</summary>
        internal const string FragmentFunction = "OmniFixedFunctionFragment";

        // 描画の状態の命令（どのパイプラインでも働く ShaderLab の命令）です。値の数は HasValidValueCount で確かめます。
        private static readonly HashSet<string> RenderStateCommands =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Cull", "ZWrite", "ZTest", "ZClip", "Offset", "Blend", "BlendOp", "ColorMask", "AlphaToMask",
                "Conservative",
            };

        // 値の並びを打ち切る命令の名前です（描画の状態、構造、固定機能の命令）。値の位置に来たら次の命令として扱います。
        private static readonly HashSet<string> CommandNames =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Cull", "ZWrite", "ZTest", "ZClip", "Offset", "Blend", "BlendOp", "ColorMask", "AlphaToMask",
                "Conservative", "Name", "LOD", "Tags", "Stencil", "Pass", "UsePass", "GrabPass", "Category",
                "PackageRequirements", "Lighting", "Material", "SeparateSpecular", "Color", "ColorMaterial",
                "SetTexture", "Fog", "AlphaTest", "BindChannels", "Fallback", "CustomEditor",
                "CustomEditorForRenderPipeline", "Dependency",
            };

        // URP が Pass を描く LightMode（タグが無い Pass は SRPDefaultUnlit として描かれる）です。
        private static readonly string[] ConvertibleLightModes =
        {
            "SRPDefaultUnlit", "UniversalForward", "UniversalForwardOnly",
        };

        private sealed class Command
        {
            internal string Keyword;
            internal string Text;
            internal int Commas;
            internal readonly List<string> Values = new List<string>();
        }

        /// <summary>
        /// 固定機能だけの Shader かどうか（<see cref="IsFixedFunctionOnly"/>）と、
        /// 変換できるかを判定します。
        /// </summary>
        internal static Classification Classify(ShaderLabDocument document)
        {
            if (!IsFixedFunctionOnly(document))
            {
                return Classification.NotFixedFunction;
            }

            string reason = FindUnsupportedReason(document);
            return new Classification(true, reason == null, reason);
        }

        internal static bool IsFixedFunctionOnly(ShaderLabDocument document)
        {
            if (document?.Shader == null || document.Shader.IncludeBlocks.Count > 0) return false;
            bool hasPass = false;
            for (int s = 0; s < document.Shader.SubShaders.Count; s++)
            {
                SubShaderNode subShader = document.Shader.SubShaders[s];
                if (subShader.Programs.Count > 0 || subShader.IncludeBlocks.Count > 0) return false;
                for (int i = 0; i < subShader.Leaves.Count; i++)
                {
                    if (string.Equals(subShader.Leaves[i].Keyword, "UsePass", StringComparison.OrdinalIgnoreCase))
                        return false;
                }

                for (int p = 0; p < subShader.Passes.Count; p++)
                {
                    PassNode pass = subShader.Passes[p];
                    if (pass.Programs.Count > 0 || pass.IncludeBlocks.Count > 0) return false;
                    hasPass = true;
                }
            }

            return hasPass;
        }

        private static string FindUnsupportedReason(ShaderLabDocument document)
        {
            string source = document.Source ?? string.Empty;
            List<ShaderLabToken> tokens = ShaderLabLexer.Tokenize(source);

            string reason = FindCategory(source, tokens, document.Shader);
            if (reason != null)
            {
                return reason;
            }

            foreach (SubShaderNode sub in document.Shader.SubShaders)
            {
                string subShader = "SubShader#" + sub.Index;
                string pipeline = sub.Tags?.Find("RenderPipeline");
                if (!string.IsNullOrWhiteSpace(pipeline) &&
                    !string.Equals(pipeline, "UniversalPipeline", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(pipeline, "UniversalRenderPipeline", StringComparison.OrdinalIgnoreCase))
                {
                    return OmniL10n.Tr("{0} is for the render pipeline '{1}'", subShader, pipeline);
                }

                var subState = new List<Command>();
                reason = CollectState(source, tokens, sub.OpenBrace, sub.CloseBrace, subShader, false, subState);
                if (reason != null)
                {
                    return reason;
                }

                foreach (PassNode pass in sub.Passes)
                {
                    string where = subShader + " " + pass.Label;
                    var passState = new List<Command>();
                    reason = CollectState(source, tokens, pass.OpenBrace, pass.CloseBrace, where, true, passState) ??
                        CheckPass(pass, where, passState, subState);
                    if (reason != null)
                    {
                        return reason;
                    }
                }
            }

            return null;
        }

        /// <summary>Pass と、Pass が受け継ぐ SubShader の描画の状態が、足すプログラムで保てるかを確かめます。</summary>
        private static string CheckPass(PassNode pass, string where, List<Command> passState, List<Command> subState)
        {
            string lightMode = pass.LightMode?.Trim();
            if (!string.IsNullOrEmpty(lightMode) &&
                Array.FindIndex(ConvertibleLightModes,
                    mode => string.Equals(mode, lightMode, StringComparison.OrdinalIgnoreCase)) < 0)
            {
                return OmniL10n.Tr(
                    "{0} has LightMode '{1}'. Omni converts only Passes drawn as SRPDefaultUnlit, UniversalForward " +
                    "or UniversalForwardOnly",
                    where, lightMode);
            }

            // Pass の命令は SubShader の同じ命令より優先します。足すプログラムは色を出さないので、色を書かないことが変換の前提です。
            List<Command> colorMasks = Effective(passState, subState, "ColorMask");
            if (colorMasks.Count == 0 ||
                colorMasks.Exists(mask => mask.Values.Count != 1 || mask.Values[0] != "0"))
            {
                return OmniL10n.Tr(
                    "{0} writes color: its ColorMask is not the constant 0. Omni cannot reproduce the color of a " +
                    "fixed-function Pass",
                    where);
            }

            foreach (Command offset in Effective(passState, subState, "Offset"))
            {
                if (!IsZero(offset.Values[0]) || !IsZero(offset.Values[1]))
                {
                    return OmniL10n.Tr(
                        "{0} uses '{1}'. The converted Pass writes the Radial depth of each pixel (SV_Depth), and the GPU " +
                        "does not apply Offset to that depth",
                        where, offset.Text);
                }
            }

            foreach (Command alphaToMask in Effective(passState, subState, "AlphaToMask"))
            {
                if (!string.Equals(alphaToMask.Values[0], "Off", StringComparison.OrdinalIgnoreCase))
                {
                    return OmniL10n.Tr(
                        "{0} uses '{1}'. The converted Pass outputs alpha 0, which would change the samples that " +
                        "AlphaToMask writes",
                        where, alphaToMask.Text);
                }
            }

            return null;
        }

        private static List<Command> Effective(List<Command> passState, List<Command> subState, string keyword)
        {
            List<Command> own = passState.FindAll(
                command => string.Equals(command.Keyword, keyword, StringComparison.OrdinalIgnoreCase));
            return own.Count > 0
                ? own
                : subState.FindAll(
                    command => string.Equals(command.Keyword, keyword, StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsZero(string value) =>
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) &&
            number == 0.0;

        /// <summary>
        /// SubShader または Pass の本体（波括弧の間）の命令を読みます。描画の状態の命令は <paramref name="state"/> へ集め、
        /// 変換できない命令があればその理由を返します。SubShader の中の Pass の本体は、ここでは読み飛ばします。
        /// </summary>
        private static string CollectState(
            string source,
            List<ShaderLabToken> tokens,
            int openBrace,
            int closeBrace,
            string where,
            bool isPass,
            List<Command> state)
        {
            int open = IndexOfTokenAt(tokens, openBrace);
            int close = IndexOfTokenAt(tokens, closeBrace);
            if (open < 0 || close <= open)
            {
                return UnsupportedCommand(where, "{");
            }

            int index = open + 1;
            while (index < close)
            {
                ShaderLabToken token = tokens[index];
                if (token.Kind != ShaderLabTokenKind.Word)
                {
                    return UnsupportedCommand(where, token.Span.Of(source));
                }

                string keyword = token.Span.Of(source);
                if (index + 1 < close && tokens[index + 1].Kind == ShaderLabTokenKind.BraceOpen)
                {
                    int end = FindMatchingBrace(tokens, index + 1, close);
                    bool allowedBlock =
                        string.Equals(keyword, "Tags", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(keyword, "Stencil", StringComparison.OrdinalIgnoreCase) ||
                        (!isPass && string.Equals(keyword, "Pass", StringComparison.OrdinalIgnoreCase));
                    if (end < 0 || !allowedBlock)
                    {
                        return UnsupportedCommand(where, keyword);
                    }

                    index = end + 1;
                    continue;
                }

                if (isPass && string.Equals(keyword, "Name", StringComparison.OrdinalIgnoreCase))
                {
                    if (index + 1 >= close || tokens[index + 1].Kind != ShaderLabTokenKind.String)
                    {
                        return UnsupportedCommand(where, keyword);
                    }

                    index += 2;
                    continue;
                }

                bool lod = !isPass && string.Equals(keyword, "LOD", StringComparison.OrdinalIgnoreCase);
                if (!lod && !RenderStateCommands.Contains(keyword))
                {
                    return UnsupportedCommand(where, keyword);
                }

                var command = new Command { Keyword = keyword };
                int next = index + 1;
                while (next < close)
                {
                    ShaderLabToken value = tokens[next];
                    if (value.Kind == ShaderLabTokenKind.Comma)
                    {
                        command.Commas++;
                        next++;
                        continue;
                    }

                    if (value.Kind == ShaderLabTokenKind.BracketOpen)
                    {
                        int bracketClose = next + 1;
                        while (bracketClose < close && tokens[bracketClose].Kind != ShaderLabTokenKind.BracketClose)
                        {
                            bracketClose++;
                        }

                        if (bracketClose >= close)
                        {
                            return UnsupportedCommand(where, keyword);
                        }

                        command.Values.Add(source.Substring(
                            value.Span.Start, tokens[bracketClose].Span.End - value.Span.Start));
                        next = bracketClose + 1;
                        continue;
                    }

                    if (value.Kind == ShaderLabTokenKind.Word && !CommandNames.Contains(value.Span.Of(source)))
                    {
                        command.Values.Add(value.Span.Of(source));
                        next++;
                        continue;
                    }

                    break;
                }

                command.Text = source.Substring(
                    token.Span.Start, tokens[next - 1].Span.End - token.Span.Start);
                if (!HasValidValueCount(command))
                {
                    return UnsupportedCommand(where, command.Text);
                }

                if (!lod)
                {
                    state.Add(command);
                }

                index = next;
            }

            return null;
        }

        /// <summary>命令ごとの値の数です。合わない並び（知らない語が値の位置に続くなど）は変換しません。</summary>
        private static bool HasValidValueCount(Command command)
        {
            int count = command.Values.Count;
            switch (command.Keyword.ToLowerInvariant())
            {
                case "offset":
                    return count == 2 && command.Commas == 1;
                case "blend":
                    // Blend Off／Blend src dst／Blend N src dst、アルファ別は「, srcA dstA」を続ける。
                    // 数の幅だけで受けると、後ろの知らない語が値として読まれて素通りするので、形ごとの数にする。
                    {
                        bool indexed = count > 0 && IsNumber(command.Values[0]);
                        if (command.Commas == 0)
                        {
                            return count == 1 || count == 2 || (count == 3 && indexed);
                        }

                        return command.Commas == 1 && (count == 4 || (count == 5 && indexed));
                    }
                case "blendop":
                    {
                        bool indexed = count > 0 && IsNumber(command.Values[0]);
                        if (command.Commas == 0)
                        {
                            return count == 1 || (count == 2 && indexed);
                        }

                        return command.Commas == 1 && (count == 2 || (count == 3 && indexed));
                    }
                case "colormask":
                    return (count == 1 || count == 2) && command.Commas == 0;
                default:
                    return count == 1 && command.Commas == 0;
            }
        }

        private static bool IsNumber(string text)
        {
            return !string.IsNullOrEmpty(text) && int.TryParse(
                text, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out _);
        }

        /// <summary>Shader の直下の Category（中の SubShader へ描画の状態を渡す古い形）は扱いません。</summary>
        private static string FindCategory(string source, List<ShaderLabToken> tokens, ShaderNode shader)
        {
            int name = IndexOfTokenAt(tokens, shader.NameToken.Start);
            int open = name + 1;
            if (name < 0 || open >= tokens.Count || tokens[open].Kind != ShaderLabTokenKind.BraceOpen)
            {
                return null;
            }

            int close = FindMatchingBrace(tokens, open, tokens.Count);
            if (close < 0)
            {
                return null;
            }

            for (int index = open + 1; index < close; index++)
            {
                if (tokens[index].IsWord(source, "Category") &&
                    index + 1 < close && tokens[index + 1].Kind == ShaderLabTokenKind.BraceOpen)
                {
                    return UnsupportedCommand("Shader", "Category");
                }

                if (tokens[index].Kind == ShaderLabTokenKind.BraceOpen)
                {
                    int end = FindMatchingBrace(tokens, index, close);
                    if (end < 0)
                    {
                        return null;
                    }

                    index = end;
                }
            }

            return null;
        }

        private static string UnsupportedCommand(string where, string command) =>
            OmniL10n.Tr(
                "{0} uses '{1}', which is not render state (fixed-function texturing or lighting, or a command " +
                "Omni does not know)",
                where, command);

        private static int IndexOfTokenAt(List<ShaderLabToken> tokens, int offset)
        {
            for (int index = 0; index < tokens.Count; index++)
            {
                if (tokens[index].Span.Start == offset)
                {
                    return index;
                }
            }

            return -1;
        }

        private static int FindMatchingBrace(List<ShaderLabToken> tokens, int openIndex, int limit)
        {
            int depth = 0;
            for (int index = openIndex; index < tokens.Count && index <= limit; index++)
            {
                if (tokens[index].Kind == ShaderLabTokenKind.BraceOpen)
                {
                    depth++;
                }
                else if (tokens[index].Kind == ShaderLabTokenKind.BraceClose && --depth == 0)
                {
                    return index;
                }
            }

            return -1;
        }

        /// <summary>
        /// 色を書かない固定機能 Pass に標準投影の DOTS 対応プログラムを加えます。
        /// 元の ShaderLab の状態と Pass 順序を保ち、深度は通常のラスタライザーに任せます。
        /// </summary>
        internal static bool TryBuildStandardBrgShader(
            string source, string generatedName, out string text, out string reason)
        {
            text = null;
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(generatedName) ||
                generatedName.IndexOfAny(new[] { '"', '\\', '\r', '\n', '\0' }) >= 0)
            {
                reason = OmniL10n.Tr("A source Shader and a valid generated Shader name are required.");
                return false;
            }

            if (!ShaderLabParser.TryParse(source, out var document, out reason, out _)) return false;
            if (document.Notes.Count != 0)
            {
                reason = string.Join("\n", document.Notes);
                return false;
            }

            var classification = Classify(document);
            if (!classification.IsConvertible)
            {
                reason = classification.Reason ?? OmniL10n.Tr("The Shader is not a fixed-function Shader.");
                return false;
            }

            var shader = document.Shader;
            var name = shader.NameToken;
            string replacement = "\"" + generatedName + "\"";
            if (name.Length < 2 || source[name.Start] != '"' || name.Of(source) == replacement)
            {
                reason = OmniL10n.Tr("The generated Shader must have a distinct name.");
                return false;
            }

            // 元の構文木の位置が変わらないよう、末尾から編集します。
            var output = new StringBuilder(source);
            for (int s = shader.SubShaders.Count - 1; s >= 0; --s)
            {
                var passes = shader.SubShaders[s].Passes;
                for (int p = passes.Count - 1; p >= 0; --p)
                    output.Insert(passes[p].CloseBrace, StandardBrgProgram);
            }
            output.Remove(name.Start, name.Length).Insert(name.Start, replacement);
            text = output.ToString();
            reason = null;
            return true;
        }

        private static readonly string StandardBrgProgram = @"
HLSLPROGRAM
#pragma target 4.5
#pragma vertex vert
#pragma fragment frag
#pragma multi_compile_instancing
#pragma multi_compile _ DOTS_INSTANCING_ON
#include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
struct A { float3 p:POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
struct V { float4 p:SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
V vert(A i){
 UNITY_SETUP_INSTANCE_ID(i);
 V o=(V)0;
 UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
 o.p=TransformObjectToHClip(i.p);
 return o;
}
half4 frag(V i):SV_Target{
 UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
 return 1;
}
ENDHLSL
".Replace("\r\n", "\n");

        /// <summary>
        /// 固定機能の Pass の末尾（閉じ括弧の前）に Radial のプログラムを足す編集を作ります。元の描画の状態の命令には触れません。
        /// 置き換えるのは閉じ括弧の前の空白だけです。
        /// </summary>
        /// <param name="source">元の Shader の全文。</param>
        /// <param name="pass">足す先の Pass。</param>
        /// <param name="coreInclude">パイプラインの Core.hlsl の論理パス。</param>
        /// <param name="radialInjectInclude">Radial の写像の include（<c>RadialInject.hlsl</c>）の論理パス。</param>
        /// <param name="materialProperties">
        /// 変換器が Properties に足す Radial の Material property の名前と HLSL の型。UnityPerMaterial へ同じ並びで宣言します。
        /// </param>
        /// <param name="start">置き換える範囲の始まり。</param>
        /// <param name="end">置き換える範囲の終わり（Pass の閉じ括弧の位置）。</param>
        /// <param name="text">置き換える文字列（改行は LF）。</param>
        internal static void BuildProgramEdit(
            string source,
            PassNode pass,
            string coreInclude,
            string radialInjectInclude,
            IReadOnlyList<KeyValuePair<string, string>> materialProperties,
            out int start,
            out int end,
            out string text)
        {
            end = pass.CloseBrace;
            start = end;
            while (start > pass.OpenBrace + 1 && (source[start - 1] == ' ' || source[start - 1] == '\t'))
            {
                start--;
            }

            string passIndent = LineIndent(source, pass.OpenBrace);
            string body = BuildProgram(passIndent + "    ", coreInclude, radialInjectInclude, materialProperties);
            text = source[start - 1] == '\n'
                ? body + source.Substring(start, end - start)
                : "\n" + body + passIndent;
        }

        private static string LineIndent(string source, int offset)
        {
            int lineStart = source.LastIndexOf('\n', Math.Max(0, offset - 1)) + 1;
            int indentEnd = lineStart;
            while (indentEnd < source.Length && (source[indentEnd] == ' ' || source[indentEnd] == '\t'))
            {
                indentEnd++;
            }

            return source.Substring(lineStart, indentEnd - lineStart);
        }

        /// <summary>
        /// 足すプログラムの本文です（各行に <paramref name="indent"/> を付け、最後の行も改行で終わります）。
        /// 頂点は他の Radial の Pass（Scene View の Picking を含む）と同じ写像、深度は同じ契約の画素ごとの Radial の深度です。
        /// DOTS instancing の variant（Scene BRG の物体を描くとき）は、Radial の値を DOTS の instance data から読みます
        /// （<c>OMNI_BRG_SIDECAR</c>。Render Objects の上書きの検査と同じ契約）。Material の Radial の値は SRP Batcher の
        /// UnityPerMaterial に置き、<c>RadialInject.hlsl</c> の独自の cbuffer は作らせません（Shader Graph の経路と同じ）。
        /// 宣言の行は Scene BRG の sidecar の書き換え（<c>RewriteBrgRadialPropertyAccess</c>）が見分ける形
        /// （型と名前の間は空白1つ）にします。
        /// </summary>
        internal static string BuildProgram(
            string indent,
            string coreInclude,
            string radialInjectInclude,
            IReadOnlyList<KeyValuePair<string, string>> materialProperties)
        {
            var lines = new List<string>
            {
                "HLSLPROGRAM",
                // 生成物は利用者の環境に置かれる Shader なので、目印の注釈は英語にします。
                "// Omni: program added to a fixed-function Pass. The render state is kept as written; no color is output.",
                "#if UNITY_PLATFORM_ANDROID || (UNITY_PLATFORM_WEBGL && !SHADER_API_WEBGPU) || UNITY_PLATFORM_UWP",
                "    #pragma target 3.5",
                "#else",
                "    #pragma target 4.5",
                "#endif",
                "#pragma vertex " + VertexFunction,
                "#pragma fragment " + FragmentFunction,
                "#pragma multi_compile _ DOTS_INSTANCING_ON",
                "#if defined(DOTS_INSTANCING_ON) && !defined(OMNI_BRG_SIDECAR)",
                "    #define OMNI_BRG_SIDECAR 1",
                "#endif",
                "#include \"" + coreInclude + "\"",
                "#define OMNI_RADIAL_SHADERGRAPH_PROPERTIES 1",
                "CBUFFER_START(UnityPerMaterial)",
            };
            foreach (KeyValuePair<string, string> property in materialProperties)
            {
                lines.Add("    " + property.Value + " " + property.Key + ";");
            }

            lines.AddRange(new[]
            {
                "CBUFFER_END",
                "#include \"" + radialInjectInclude + "\"",
                "",
                "struct OmniFixedFunctionAttributes",
                "{",
                "    float4 positionOS : POSITION;",
                "    UNITY_VERTEX_INPUT_INSTANCE_ID",
                "};",
                "",
                "struct OmniFixedFunctionVaryings",
                "{",
                "    float4 positionCS : SV_POSITION;",
                "    float4 depthPositionOS : TEXCOORD0;",
                "    UNITY_VERTEX_INPUT_INSTANCE_ID",
                "    UNITY_VERTEX_OUTPUT_STEREO",
                "};",
                "",
                "OmniFixedFunctionVaryings " + VertexFunction + "(OmniFixedFunctionAttributes input)",
                "{",
                "    UNITY_SETUP_INSTANCE_ID(input);",
                "    OmniFixedFunctionVaryings output = (OmniFixedFunctionVaryings)0;",
                "    UNITY_TRANSFER_INSTANCE_ID(input, output);",
                "    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);",
                "    output.positionCS = OmniRadialUsesLogicalTransform()",
                "        ? OmniRadialCameraRelativeToHClip(OmniRadialObjectToCameraRelative(input.positionOS.xyz))",
                "        : TransformObjectToHClip(input.positionOS.xyz);",
                "    output.depthPositionOS = OmniRadialInvariantDepthPosition(input.positionOS.xyz);",
                "    return output;",
                "}",
                "",
                "half4 " + FragmentFunction + "(",
                "    OmniFixedFunctionVaryings input, out float outputDepth : SV_Depth) : SV_Target",
                "{",
                "    UNITY_SETUP_INSTANCE_ID(input);",
                "    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);",
                "    outputDepth = OmniRadialResolveFragmentDepth(input.depthPositionOS, input.positionCS.z);",
                "    return half4(0, 0, 0, 0);",
                "}",
                "ENDHLSL",
            });

            var builder = new StringBuilder();
            foreach (string line in lines)
            {
                builder.Append(line.Length == 0 ? string.Empty : indent + line).Append('\n');
            }

            return builder.ToString();
        }
    }
}
