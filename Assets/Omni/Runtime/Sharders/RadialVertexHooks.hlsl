// SRP の頂点パイプラインを乗っ取る本体です。<b>ここが唯一の実装</b>で、
// 手書き .shader 経路（RadialVertexInject.hlsl）と ShaderGraph 経路（RadialWarpNode.hlsl）の
// 両方がこのファイルを include します。表示・深度・PBR ライティングが同じワープ後座標を
// 共有することで、基準カメラと Scene View のシェーディングを一致させます。
//
// ── 使い方（include する側の責務）────────────────────────────────
//   1. パイプラインの Core.hlsl を include した後に include すること。
//   2. include より前に OMNI_RADIAL_WARP_WORLD(worldPos) を定義しておくこと。
//      ワープのパラメータをどこから取るかは経路ごとに違うため、そこだけ外に出しています
//      （手書き経路は plain global、ShaderGraph 経路は Blackboard プロパティ）。
//   3. ワープしてはいけないパスでは OMNI_RADIAL_HOOKS_DISABLED を定義しておくこと。
//
// ── なぜ関数定義がマクロ定義より前なのか ────────────────────────
// 各ヘルパの中では、まだ下の #define が効いていないので URP 本来の関数が呼ばれます。
// 順序を逆にすると自己再帰的な展開になり壊れます。
#ifndef OMNI_RADIAL_VERTEX_HOOKS_INCLUDED
#define OMNI_RADIAL_VERTEX_HOOKS_INCLUDED

#ifndef OMNI_RADIAL_WARP_WORLD
    #error "OMNI_RADIAL_WARP_WORLD(worldPos) must be defined before including RadialVertexHooks.hlsl."
#endif

#if defined(UNIVERSAL_PIPELINE_CORE_INCLUDED) && !defined(OMNI_RADIAL_HOOKS_DISABLED)

/// オブジェクト空間 → ワープ後クリップ空間。
/// DepthOnly / DepthNormals 系が TransformObjectToHClip を直接呼ぶため必要です。
/// これを外すと深度プリパスだけワープされず Z が食い違います。
float4 OmniWarpObjectToHClip(float3 positionOS)
{
    return TransformWorldToHClip(OMNI_RADIAL_WARP_WORLD(TransformObjectToWorld(positionOS)));
}

/// ワールド空間 → ワープ後クリップ空間。
float4 OmniWarpWorldToHClip(float3 positionWS)
{
    return TransformWorldToHClip(OMNI_RADIAL_WARP_WORLD(positionWS));
}

/// URP の GetVertexPositionInputs の置き換え先です。
///
/// positionWS / positionVS / positionCS をすべて同じワープ後座標から作るのが要点です。
/// URP の PBR ライティング、追加ライト、Forward+、反射プローブ、シャドウ座標が
/// 表示位置と同じ空間で評価されるため、基準カメラの床や球体も Scene View と一致します。
/// viewDirectionWS は下流で positionWS から計算されるので、ここで座標系を分離しません。
VertexPositionInputs OmniGetVertexPositionInputs(float3 positionOS)
{
    VertexPositionInputs o;

    float3 realWS = TransformObjectToWorld(positionOS);
    float3 drawWS = OMNI_RADIAL_WARP_WORLD(realWS);

    o.positionWS = drawWS;                        // ライティング用（ワープ後座標）
    o.positionVS = TransformWorldToView(drawWS);  // フォグ等の奥行き（ワープ後）
    o.positionCS = TransformWorldToHClip(drawWS); // ラスタライズ・深度（ワープ後）

    float4 ndc = o.positionCS * 0.5f;
    o.positionNDC.xy = float2(ndc.x, ndc.y * _ProjectionParams.x) + ndc.w;
    o.positionNDC.zw = o.positionCS.zw;

    return o;
}

// ── リダイレクト本体 ────────────────────────────────────────────────
// これ以降にテキストとして現れる呼び出しが、上のヘルパへ差し替わります。
//
// ShaderGraph 経路ではこの後に Varyings.hlsl が読まれます。BuildVaryings は
//   VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);
//   float3 positionWS = vertexInput.positionWS;          // ← ワープ後座標
//   output.positionCS = TransformWorldToHClip(positionWS); // ← 追加ワープしない
// という形なので、positionWS は既に表示座標です。TransformWorldToHClip は
// ShaderGraph 経路だけ素通しにして二重ワープを防ぎます。
// 上流がこの経路を変えるとワープが 0 回または 2 回になるため、
// UpstreamContractTests が両方の呼び出しの存在を主張しています。
float4 OmniPassThroughWorldToHClip(float3 positionWS)
{
    return TransformWorldToHClip(positionWS);
}

#define GetVertexPositionInputs(positionOS) OmniGetVertexPositionInputs(positionOS)
#define TransformObjectToHClip(positionOS)  OmniWarpObjectToHClip(positionOS)
#if defined(OMNI_RADIAL_SHADERGRAPH_PATH)
    #define TransformWorldToHClip(positionWS) OmniPassThroughWorldToHClip(positionWS)
#else
    #define TransformWorldToHClip(positionWS) OmniWarpWorldToHClip(positionWS)
#endif

#endif // UNIVERSAL_PIPELINE_CORE_INCLUDED && !OMNI_RADIAL_HOOKS_DISABLED

#endif // OMNI_RADIAL_VERTEX_HOOKS_INCLUDED
