// 影座標を実（論理）座標で計算するための、対数レンダリング専用の追加関数です。
//
// ── なぜ必要か ──────────────────────────────────────────────────────
// ShadowCaster パスは意図的にワープを掛けず、実座標で影マップを焼きます
// （RadialVertexInject.hlsl / RadialWarpNode.hlsl の「ShadowCaster / Meta には
// 効かせないこと」参照）。一方、受け手側（地面など）の positionWS は表示のため
// ワープ済みです。対数ワープはカメラ相対の非剛体変換（頂点ごとに、カメラからの
// 距離に応じて圧縮率が変わる）なので、ワープ後座標のまま影座標を計算すると、
// カメラが動く＝プレイヤーが歩くたびにズレ量が変わり、地面の影が滑って見える
// 不具合になります。
//
// ── なぜマクロ乗っ取りではなく専用関数か ──────────────────────────────
// GetShadowCoord / TransformWorldToShadowCoord は Shadows.hlsl で定義されており、
// RadialVertexHooks.hlsl の注入位置（パイプラインの ForwardPass ファイルより前）
// よりも後で読み込まれます。これらをマクロでリダイレクトすると、Shadows.hlsl 自身の
// 関数定義まで書き換えてしまいコンパイルエラーになります。そのため、影座標の書き換えは
// マクロ乗っ取りではなく、対象パスファイルそのものをプロジェクトへ複製し
// （HlslSidecarMaterializer）、呼び出し箇所を構造的に見つけて（HlslRewriteRules）
// この専用関数へ差し替える方式を取ります。
//
// ── include 位置（厳守）──────────────────────────────────────────────
// 必ず Shadows.hlsl が読み込まれた後に include すること（サイドカー生成時、
// 自身の Lighting.hlsl include の直後に自動で挿入されます）。
#ifndef OMNI_RADIAL_SHADOW_SPACE_INCLUDED
#define OMNI_RADIAL_SHADOW_SPACE_INCLUDED

#if !defined(UNIVERSAL_SHADOWS_INCLUDED)
    #error "RadialShadowSpace.hlsl was included before Shadows.hlsl. The shadow-space fix would be silently absent."
#endif

// URP 17.7 Shadows.hlsl defines USE_VERTEX_SHADOW_COORD_INTERPOLATOR (even when it is 0).
#if defined(USE_VERTEX_SHADOW_COORD_INTERPOLATOR)
float4 OmniGetShadowCoordTrue(VertexPositionInputs vertexInput, bool isSurfaceTypeTransparent)
{
    vertexInput.positionWS = _OmniRadialTrueWS;
    return GetShadowCoord(vertexInput, isSurfaceTypeTransparent);
}

float4 OmniGetFragmentShadowCoordTrue(
    float3 physicalWorldPosition, float4 fragmentPositionCS, bool isSurfaceTypeTransparent)
{
    if (_MAIN_LIGHT_SHADOWS_SCREEN && !isSurfaceTypeTransparent)
        return float4(GetNormalizedScreenSpaceUV(fragmentPositionCS), fragmentPositionCS.z, 1.0f);
    return TransformWorldToShadowCoord(physicalWorldPosition, isSurfaceTypeTransparent);
}
#else
/// GetShadowCoord(VertexPositionInputs) の置き換え先です。実座標
/// （RadialVertexHooks.hlsl の _OmniRadialTrueWS）から影座標を計算する点だけが
/// 本家と異なります。
/// <para>
/// スクリーンスペースシャドウ分岐（_MAIN_LIGHT_SHADOWS_SCREEN）はここでは
/// 実座標へ置き換えません——この分岐が返すのはカメラのスクリーン座標そのもの
/// （ComputeScreenPos(positionCS)）であり、実際にラスタライズされた画面上の位置
/// （＝ワープ後）と一致していなければならないため、対象外です。
/// </para>
float4 OmniGetShadowCoordTrue(VertexPositionInputs vertexInput)
{
#if defined(SHADOW_CASTER)
    // SpeedTreeは同じPass includeをForwardとShadowCasterで共有します。
    // ShadowCaster自身は非Radialの物理影を描くため、受け手専用のtrueWS staticへ
    // 到達させず、未使用関数の解析でもvariantを壊さない値へ縮退します。
    return ComputeScreenPos(vertexInput.positionCS);
#elif defined(_MAIN_LIGHT_SHADOWS_SCREEN) && !defined(_SURFACE_TYPE_TRANSPARENT)
    return ComputeScreenPos(vertexInput.positionCS);
#else
    return TransformWorldToShadowCoord(_OmniRadialTrueWS);
#endif
}

/// 非線形Radial変換後の大きな三角形では、頂点shadowCoordや頂点world位置の
/// 補間が元の面上の同じ地点を表しません。fragmentで復元した物理world位置から
/// 影座標を再計算します。スクリーンスペース影だけは実際のラスタ画素UVを使います。
float4 OmniGetFragmentShadowCoordTrue(
    float3 physicalWorldPosition,
    float4 fragmentPositionCS)
{
#if defined(_MAIN_LIGHT_SHADOWS_SCREEN) && !defined(_SURFACE_TYPE_TRANSPARENT)
    return float4(GetNormalizedScreenSpaceUV(fragmentPositionCS), 0.0f, 1.0f);
#else
    return TransformWorldToShadowCoord(physicalWorldPosition);
#endif
}

#endif // USE_VERTEX_SHADOW_COORD_INTERPOLATOR

#endif // OMNI_RADIAL_SHADOW_SPACE_INCLUDED
