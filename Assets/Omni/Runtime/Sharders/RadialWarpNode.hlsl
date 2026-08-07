// ShaderGraph 経路の入口です。OmniShaderGraphInjector が、複製した .shadergraph へ
// このファイルを指す Custom Function ノード（File モード、関数名 "RadialWarpToObject"）と
// _RadialGlobal_* プロパティ 6 個を差し込みます。
//
// RadialWarpToObject_float/_half の NearClip 引数は、PureLogモード削除後は本体で一切
// 使いません（関数の中身自体、位置を変えないダミー実装のため元から不使用）。それでも
// シグネチャからは削除できません。既に注入済みの .shadergraph アセットは、この関数の
// 旧シグネチャ（8スロット）がノードのポート定義としてJSONへ焼き込まれており、
// OmniShaderGraphInjectorは「注入済みなら再注入しない」ため、Regenerate Allを実行しても
// 更新されません。シグネチャを変えると、既存の全アセットでポート数不一致のコンパイル
// エラーになります（実際に発生した既知の事故）。将来的に一括で直すなら、注入済み
// アセット全件を「未注入」に戻してから再注入する移行処理が別途必要です。
//
// ── なぜ「頂点を動かす」のをやめたか ────────────────────────────────
// 以前はここでオブジェクト空間の頂点位置そのものをワープ後の位置へ書き換えていました。
// するとその後 URP が「動かした位置」で GetVertexPositionInputs を呼ぶため、
// positionWS までワープ後になり、反射プローブのボックス投影・追加ライトの距離減衰・
// Forward+ の z スライス選択が「実在しない位置」で評価されていました。
// 手書き .shader 経路（RadialVertexInject.hlsl）は同じ問題をマクロ乗っ取りで解決済みで、
// ShaderGraph 側だけが取り残されていたことになります。
//
// 現在は<b>頂点位置を一切動かしません</b>。ワープは RadialVertexHooks.hlsl の
// マクロ乗っ取りが positionCS / positionVS だけに効かせます。両経路で実装は同一です。
//
// ── include 位置が正しいことの根拠 ──────────────────────────────────
// Custom Function（File モード）の include は URP の ShaderPass.template の
// $splice(GraphIncludes) へ出ます。テンプレート上の順序は
//     $splice(PreGraphIncludes)   ← ここに Core.hlsl（ガードが立つ）
//     $splice(GraphProperties)    ← ここに _RadialGlobal_* が宣言される
//     $splice(GraphIncludes)      ← ★このファイル
//     $splice(PostGraphIncludes)  ← ここに Varyings.hlsl（乗っ取り対象を呼ぶ）
// なので「Core.hlsl の後・プロパティ宣言の後・呼び出しの前」という要件を満たします。
#ifndef SCALESPACE_RADIAL_WARP_NODE_INCLUDED
#define SCALESPACE_RADIAL_WARP_NODE_INCLUDED

#include "Assets/Omni/Runtime/Sharders/RadialWarp.hlsl"

// ShadowCaster / Meta はカメラ相対ワープを適用してはいけないパスです。
// ShaderGraph は Custom Function の include を全パスへ一律に吐くため、
// 生成側では位置を選べません。ここで自分から降ります。
#if defined(SHADERPASS) && (SHADERPASS == SHADERPASS_SHADOWCASTER || SHADERPASS == SHADERPASS_META)
    #define SCALESPACE_RADIAL_SKIP_WARP 1
    #define OMNI_RADIAL_HOOKS_DISABLED
#else
    #define SCALESPACE_RADIAL_SKIP_WARP 0
#endif

// ── ノード関数 ──────────────────────────────────────────────────────
// VertexDescription.Position へ繋がりますが、<b>位置は変えません</b>。
// 入力は AbsoluteWorld 空間の Position なので、オブジェクト空間へ戻すだけです
// （そのまま返すと世界座標が物体座標として解釈され、形が壊れます）。
// パラメータは互換のために残しています（グラフ側の配線とプロパティ宣言を維持するため。
// プロパティが「未使用」になると ShaderGraph が宣言を落とし、下の乗っ取りが参照できなくなります）。
void RadialWarpToObject_float(
    float3 PositionWS, float3 CamPos, float S, float Mode, float NearClip, float LinearR,
    float Log2ViewScale, out float3 Out)
{
    Out = TransformWorldToObject(PositionWS);
}

void RadialWarpToObject_half(
    half3 PositionWS, half3 CamPos, half S, half Mode, half NearClip, half LinearR,
    half Log2ViewScale, out half3 Out)
{
    Out = (half3)TransformWorldToObject((float3)PositionWS);
}

// ── 手書きグラフ用（world → world）────────────────────────────────
// 「地形の起伏だけ別途ワープしたい」のような独自用途向けに残してあります。
// 自動注入では使いません。これを使うグラフでは、下の乗っ取りと合わせて
// 二重にワープしないよう気をつけてください。
// CamPosLoは受け取りません（手書きグラフ用の互換シグネチャを保つため）。
// このエントリ経由では常にcamPosLo=0として呼ぶため、hi/lo分割によるOrigin遠方
// カメラ向けの精度改善（RadialWarp.hlslのdoc参照）は適用されません。
void RadialWarp_float(
    float3 PositionWS, float3 CamPos, float S, float Mode, float LinearR,
    float Log2ViewScale, out float3 Out)
{
#if SCALESPACE_RADIAL_SKIP_WARP
    Out = PositionWS;
#else
    Out = RadialWarp(PositionWS, CamPos, float3(0, 0, 0), S, Mode, LinearR, Log2ViewScale);
#endif
}

void RadialWarp_half(
    half3 PositionWS, half3 CamPos, half S, half Mode, half LinearR,
    half Log2ViewScale, out half3 Out)
{
#if SCALESPACE_RADIAL_SKIP_WARP
    Out = PositionWS;
#else
    Out = (half3)RadialWarp((float3)PositionWS, (float3)CamPos, float3(0, 0, 0), (float)S, (float)Mode,
        (float)LinearR, (float)Log2ViewScale);
#endif
}

// ── 後方互換（旧名）──
void RadialWarpVertex_float(
    float3 worldPos, float3 camPos, float  S, float  mode,
    float  linearR, float  log2ViewScale, out float3 warpedPos)
{
    RadialWarp_float(worldPos, camPos, S, mode, linearR, log2ViewScale, warpedPos);
}

// ── マクロ乗っ取り ──────────────────────────────────────────────────
// ワープのパラメータは ShaderGraph が宣言した Blackboard プロパティから取ります。
// 手書き経路のように RadialInject.hlsl で plain global を宣言してはいけません
// （ShaderGraph 側が同名を UnityPerMaterial に宣言済みなので二重定義になります）。
//
// 既知の制約: _RadialGlobal_CameraPosLo（RadialWarp.hlsl参照）は OmniShaderGraphInjector が
// Blackboard プロパティとして注入していないため、ここでは常に camPosLo=0 で呼びます。
// 「基準カメラ」に別カメラを選ぶ等でワープ中心が Origin から離れたカメラになる場合の
// 精度改善は、手書き/パッチ済みシェーダー経路（RadialInject.hlsl）にのみ適用されます。
#define OMNI_RADIAL_WARP_WORLD(worldPos) \
    RadialWarp((worldPos), _RadialGlobal_CameraPos.xyz, float3(0, 0, 0), _RadialGlobal_RadialScale, \
        _RadialGlobal_Mode, _RadialGlobal_LinearRadius, \
        _RadialGlobal_Log2ViewScale)

#include "Assets/Omni/Runtime/Sharders/RadialVertexHooks.hlsl"

#endif // SCALESPACE_RADIAL_WARP_NODE_INCLUDED
