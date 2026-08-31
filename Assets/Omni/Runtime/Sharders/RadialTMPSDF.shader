// TextMeshPro の距離field(SDF)描画を、対数(Radial)ワープに対応させた手書きURPシェーダーです。
//
// ── なぜ必要か ──────────────────────────────────────────────────────
// プロジェクトが同梱している TMP のシェーダー群（TMP_SDF-Mobile.shader 等）はすべて
// CGPROGRAM/ENDCG のBuilt-inパイプライン向けで、そのままでは 3D空間の TextMeshPro
// （Canvas を介さない世界座標表示）が URP で正しく描画されません。理由は2つあります。
//
//   1. ZTest [unity_GUIZTestMode] を使っている。このグローバルは Unity の GUI 描画
//      経路だけが設定するもので、URP のシーン描画では誰も設定しません（URPパッケージ内に
//      設定箇所ゼロ。TMP 自身の設定コードも TextMeshPro.SetShaderDepth でコメント
//      アウト済み）。未設定のまま ZTest ステートに使われます。
//   2. Omni のパッチャー（OmniShaderPatcher）が URP 由来のシェーダーだけを対象にして
//      いるため、対数(Radial)ワープの頂点注入が NotUrpPass として無言スキップされ、
//      球と同じ圧縮が掛かりません。
//
//   （なお「SubShader に "RenderPipeline"="UniversalPipeline" タグが無いと URP が
//     描画対象にしない」は誤りです。LightMode タグの無いパスは Unity が暗黙に
//     SRPDefaultUnlit へ改名し、それは URP の既定タグリストに含まれます。
//     最初にこの誤診断で時間を使ったので、繰り返さないよう記録しておきます。）
//
// そこで RadialGlobalLit.shader / RadialStencilOnly.shader と同じ要領で、TMP の
// SDF演算（しきい値処理・アウトライン合成）だけを移植した最小限のURP版を手書きします。
// 頂点変位（VertexOffset）・スケール/バイアス計算・フラグメント合成の式は TMP 本家と
// 数式レベルで一致させています。省いたのは Underlay（縁取りの下敷き）と UI専用の
// クリップ矩形・アルファクリップキーワードだけです（Canvas上でのみ意味を持つため）。
//
// ── 移植元に関する重大な注意 ────────────────────────────────────────
// Assets/SharedAssets/TextMeshPro/Shaders/ にある TMP シェーダー13本は、インポート済み
// の "TMP Essential Resources" が古いため、頂点レイアウトが現行パッケージと異なります
// （SDFスケールが uv2.y にある旧方式）。ここを移植元にするとグリフが一切出ません。
// 正しいレイアウトはインストール済みパッケージ側（com.unity.ugui の
// Editor Resources/Shaders/TMP_SDF_SSD.cginc、および Runtime/TMP/TMP_MeshInfo.cs の
// uvs0 のドキュメントコメント）を参照してください。詳細は下の Attributes 定義のコメント。
Shader "Omni/RadialTMPSDF"
{
    Properties
    {
        [HDR] _FaceColor("Face Color", Color) = (1, 1, 1, 1)
        _FaceDilate("Face Dilate", Range(-1, 1)) = 0

        [HDR] _OutlineColor("Outline Color", Color) = (0, 0, 0, 1)
        _OutlineWidth("Outline Thickness", Range(0, 1)) = 0
        _OutlineSoftness("Outline Softness", Range(0, 1)) = 0

        _WeightNormal("Weight Normal", Float) = 0
        _WeightBold("Weight Bold", Float) = 0.75

        _ScaleRatioA("Scale RatioA", Float) = 1

        _MainTex("Font Atlas", 2D) = "white" {}
        _TextureWidth("Texture Width", Float) = 1024
        _TextureHeight("Texture Height", Float) = 1024
        _GradientScale("Gradient Scale", Float) = 10
        _ScaleX("Scale X", Float) = 1
        _ScaleY("Scale Y", Float) = 1
        _PerspectiveFilter("Perspective Correction", Range(0, 1)) = 0.875
        _Sharpness("Sharpness", Range(-1, 1)) = 0

        _VertexOffsetX("Vertex OffsetX", Float) = 0
        _VertexOffsetY("Vertex OffsetY", Float) = 0

        _CullMode("Cull Mode", Float) = 0
        _ColorMask("Color Mask", Float) = 15

        // 深度比較。既定 4 = LEqual（通常の 3D テキストと同じ）。
        //
        // ラベル用途では 8 = Always にできるようにしてあります。対数(Radial)ワープは球を
        // 半径方向へ潰すのに対し、剛体アンカーで運ぶラベルは平面のままなので、両者が交差して
        // 文字の一部が球面に食い込みます。これは手法上避けられません。ラベルは実体ではなく
        // 注釈なので、深度で隠されるより常に読めることを優先できるようにします。
        // Always にすると、遠い球のラベルが手前の球に重なって見えます（Queue=Transparent で
        // 不透明の球はすべて先に描かれるため）。それを承知の材だけ 8 にしてください。
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTestMode("Z Test", Float) = 4

        // Radial ワープ用プロパティ（MaterialPropertyBlock で上書きされる）。
        // 宣言が無いと Material.SetXxx / MaterialPropertyBlock からの上書きが
        // HasProperty=false で黙って無視される。
        [HideInInspector] _RadialGlobal_RadialScale("_RadialGlobal_RadialScale", Float) = 1
        [HideInInspector] _RadialGlobal_Mode("_RadialGlobal_Mode", Float) = 2
        [HideInInspector] _RadialGlobal_LinearRadius("_RadialGlobal_LinearRadius", Float) = 10
        [HideInInspector] _RadialGlobal_Log2ViewScale("_RadialGlobal_Log2ViewScale", Float) = 0
        [HideInInspector] _RadialGlobal_EyeRelative("_RadialGlobal_EyeRelative", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_EyeRelativeExponent("_RadialGlobal_EyeRelativeExponent", Float) = 0
        [HideInInspector] _RadialGlobal_ViewRow0("_RadialGlobal_ViewRow0", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_ViewRow1("_RadialGlobal_ViewRow1", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_ViewRow2("_RadialGlobal_ViewRow2", Vector) = (0, 0, -1, 0)
        [HideInInspector] _RadialGlobal_UseRadialTransform("_RadialGlobal_UseRadialTransform", Float) = 0
        [HideInInspector] _RadialGlobal_RadialTransformRelative("_RadialGlobal_RadialTransformRelative", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformExponents("_RadialGlobal_RadialTransformExponents", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow0("_RadialGlobal_RadialTransformBasisRow0", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow1("_RadialGlobal_RadialTransformBasisRow1", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow2("_RadialGlobal_RadialTransformBasisRow2", Vector) = (0, 0, 1, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow0("_RadialGlobal_RadialTransformNormalRow0", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow1("_RadialGlobal_RadialTransformNormalRow1", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow2("_RadialGlobal_RadialTransformNormalRow2", Vector) = (0, 0, 1, 0)
        [HideInInspector] _RadialGlobal_UseRigidAnchor("_RadialGlobal_UseRigidAnchor", Float) = 0
        [HideInInspector] _RadialGlobal_LabelVisible("_RadialGlobal_LabelVisible", Float) = 1
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "ScaleSpaceRadial" = "True"
            "ScaleSpaceRadialRigidAnchor" = "True"
        }

        Cull [_CullMode]
        ZWrite Off
        ZTest [_ZTestMode]
        Blend One OneMinusSrcAlpha
        ColorMask [_ColorMask]

        // ── 本描画 ──
        Pass
        {
            Name "ForwardSDF"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex VertShader
            #pragma fragment PixShader
            #pragma shader_feature_local _ OUTLINE_ON
            #pragma multi_compile _ DOTS_INSTANCING_ON

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _FaceColor;
                float _FaceDilate;
                float4 _OutlineColor;
                float _OutlineWidth;
                float _OutlineSoftness;
                float _WeightNormal;
                float _WeightBold;
                float _ScaleRatioA;
                float _TextureWidth;
                float _TextureHeight;
                float _GradientScale;
                float _ScaleX;
                float _ScaleY;
                float _PerspectiveFilter;
                float _Sharpness;
                float _VertexOffsetX;
                float _VertexOffsetY;
                // 論理Scene Viewの安全域外でTMPラベルだけをカメラ単位に抑制します。
                float _RadialGlobal_LabelVisible;
            CBUFFER_END

            // ── TEXCOORD0 が float4 でなければならない理由 ──
            // TMP は SDF スケールを uv0 の w 成分に入れます（TMP_MeshInfo.cs の uvs0 の
            // ドキュメントコメント「W is the SDF Scale where a negative value represents
            // bold text」、および TextMeshPro.cs の vertex_BL/TL/TR/BR.uv.w = xScale）。
            // アップロードは mesh.SetUVs(0, Vector4[]) で行われます。
            // ここを float2 で宣言すると .zw が「警告もエラーも無く」切り捨てられ、SDF
            // スケールが失われてグリフが一切出なくなります（実際にこれで一度ハマりました）。
            //
            // 古い TMP（プロジェクトの Assets/SharedAssets/TextMeshPro/Shaders/ にある
            // 13本はこの古い版）は uv2.y にスケールを入れていましたが、インストール済み
            // パッケージ（com.unity.ugui）は uv0.w 方式です。uv2 は現在 _FaceTex/_OutlineTex
            // 用のマッピングUV専用（既定設定では BL=(0,0) TL=(0,1) TR=(1,1) BR=(1,0)）に
            // なっているため、スケールとして読んではいけません。本シェーダーは FaceTex を
            // 実装しないので uv2 は受け取りません。
            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 color      : COLOR;
                float4 texcoord0  : TEXCOORD0; // xy=アトラスUV, z=アトラス索引(未使用), w=SDFスケール(負=bold)
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS   : SV_POSITION;
                float4 faceColor    : COLOR0;
                float4 outlineColor : COLOR1;
                float2 uv           : TEXCOORD0;
                // scale(x), bias-outline(y), bias+outline(z), bias(w)。
                // TMP_SDF-Mobile.shader の param と同じ意味・同じ式。
                half4 param         : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings VertShader(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                // SDFスケール（uv0.w）の符号でボールド体かどうかを判定する（TMPの規約）。
                float bold = step(input.texcoord0.w, 0);

                float3 positionOS = input.positionOS.xyz;
                positionOS.x += _VertexOffsetX;
                positionOS.y += _VertexOffsetY;

                float3 positionForView;
                float3 normalForView;
                float4 positionCS;
                if (ScaleSpaceRadialUsesLogicalTransform())
                {
                    RadialMapSample sample = ScaleSpaceRadialObjectSample(positionOS);
                    positionForView =
                        ScaleSpaceRadialObjectToCameraRelative(positionOS);
                    positionCS =
                        ScaleSpaceRadialCameraRelativeToHClip(positionForView);
                    normalForView = ScaleSpaceRadialObjectToMappedNormal(
                        positionOS, input.normalOS, sample);
                }
                else
                {
                    positionForView = TransformObjectToWorld(positionOS);
                    positionCS = TransformWorldToHClip(positionForView);
                    normalForView = TransformObjectToWorldNormal(input.normalOS);
                }

                // 以降はワープ後のクリップ座標(positionCS)を基準に、画面上で一定の太さの
                // アンチエイリアスが掛かるようスケール/バイアスを求める。ワープは非線形なので
                // 「実座標での見た目」ではなく「実際にラスタライズされる位置」を基準にする
                // 必要があり、ここが移植元と唯一異なる前提（Radial非対応時は恒等写像なので
                // 数式自体は完全に同じ）。
                // _ScaleX/_ScaleY は除数なので 0 にしてはいけません。TMP ランタイムはこの2つを
                // 一切書き込まない（ShaderUtilities に ID 定義はあるが参照ゼロ）ため、マテリアル
                // アセットに保存された値がそのまま使われます。既定値は必ず 1 にしておくこと。
                float2 pixelSize = positionCS.w;
                pixelSize /= float2(_ScaleX, _ScaleY) * abs(mul((float2x2)UNITY_MATRIX_P, _ScreenParams.xy));

                float scale = rsqrt(dot(pixelSize, pixelSize));
                scale *= abs(input.texcoord0.w) * _GradientScale * (_Sharpness + 1);

                // texcoord0.w は CPU 側の lossyScale（TMP_Text.UpdateSDFScale）しか知らないため、
                // GPU の剛体アンカーが幾何へ掛けた倍率をここで合わせる。上の pixelSize は
                // ワープ後の positionCS.w を見ているので、これが無いと尺度だけが 1/k 倍に膨らみ、
                // 下の outline が同じ倍率で太ってクアッド全体が outlineColor に塗り潰される
                // （＝文字が消える）。必ず outline を求める前に掛けること。
                scale *= ScaleSpaceRadialLocalScale();

                if (UNITY_MATRIX_P[3][3] == 0)
                {
                    float3 normalWS = normalForView;
                    float3 viewDirWS = ScaleSpaceRadialUsesLogicalTransform()
                        ? normalize(-positionForView)
                        : normalize(GetWorldSpaceViewDir(positionForView));
                    scale = lerp(abs(scale) * (1 - _PerspectiveFilter), scale,
                        abs(dot(normalWS, viewDirWS)));
                }

                float weight = lerp(_WeightNormal, _WeightBold, bold) / 4.0;
                weight = (weight + _FaceDilate) * _ScaleRatioA * 0.5;

                scale /= 1 + (_OutlineSoftness * _ScaleRatioA * scale);
                float bias = (0.5 - weight) * scale - 0.5;
                float outline = _OutlineWidth * _ScaleRatioA * 0.5 * scale;

                float4 faceColor = float4(input.color.rgb, input.color.a) * _FaceColor;
                faceColor.rgb *= faceColor.a;

                float4 outlineColor = _OutlineColor;
                outlineColor.a *= input.color.a;
                outlineColor.rgb *= outlineColor.a;
                outlineColor = lerp(faceColor, outlineColor, sqrt(min(1.0, outline * 2)));

                output.positionCS = positionCS;
                output.faceColor = faceColor;
                output.outlineColor = outlineColor;
                output.uv = input.texcoord0.xy;
                output.param = half4(scale, bias - outline, bias + outline, bias);
                return output;
            }

            half4 PixShader(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                clip(_RadialGlobal_LabelVisible - 0.5);
                half d = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).a * input.param.x;
                half4 c = input.faceColor * saturate(d - input.param.w);

                #ifdef OUTLINE_ON
                c = lerp(input.outlineColor, input.faceColor, saturate(d - input.param.z));
                c *= saturate(d - input.param.y);
                #endif

                clip(c.a - 0.001);
                return c;
            }
            ENDHLSL
        }

        // ── Scene View 選択(Picking / SceneSelectionPass) ──
        // 「見えている位置」と同じワープ後座標で当たり判定しないと、Unity のフォールバック
        // ピッキング(実座標ベース)がワープ前の位置で判定し、選択できなくなる。
        //
        // Blend/ColorMask を明示的に打ち消すこと。これらのパスが書くのは色ではなく
        // ID 値（_SelectionID / _ObjectId）なので、SubShader レベルの
        // 「Blend One OneMinusSrcAlpha」「ColorMask [_ColorMask]」をそのまま継承すると
        // ID がアルファ合成・マスクされて壊れます。RadialGlobalLit.shader は SubShader
        // レベルのステートを持たないためこの問題が起きませんが、こちらは持っています。
        Pass
        {
            Name "ScenePickingPass"
            Tags { "LightMode" = "Picking" }
            ZWrite On
            // 本描画と同じ深度比較を使うこと。食い違わせると「見えているのにクリックで
            // 選択できない」（またはその逆）になります。
            ZTest [_ZTestMode]
            Cull Off
            Blend Off
            ColorMask RGBA

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex OmniPickingVert
            #pragma fragment OmniPickingPickFrag
            #pragma multi_compile _ DOTS_INSTANCING_ON
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(RadialTMPLabelVisibility)
                float _RadialGlobal_LabelVisible;
            CBUFFER_END
            #define SCALESPACE_RADIAL_TMP_LABEL_VISIBILITY
            #include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialPickingPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "SceneSelectionPass"
            Tags { "LightMode" = "SceneSelectionPass" }
            ZWrite On
            // ScenePickingPass と同じ理由で本描画に揃えます。
            ZTest [_ZTestMode]
            Cull Off
            Blend Off
            ColorMask RGBA

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex OmniPickingVert
            #pragma fragment OmniPickingSelectionFrag
            #pragma multi_compile _ DOTS_INSTANCING_ON
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(RadialTMPLabelVisibility)
                float _RadialGlobal_LabelVisible;
            CBUFFER_END
            #define SCALESPACE_RADIAL_TMP_LABEL_VISIBILITY
            #include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialPickingPass.hlsl"
            ENDHLSL
        }
    }

    // コンパイル失敗を「マゼンタ」として可視化するため、Off にしないこと。
    // Off だとバリアントのコンパイルに失敗しても本当に何も描画されず、
    // 「マテリアルが当たっていない」「カリングされた」等と区別できなくなります。
    // RadialGlobalLit.shader と同じ規約です。
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
