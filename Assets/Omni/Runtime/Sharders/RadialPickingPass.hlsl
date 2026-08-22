// シーンビューのクリック選択(ScenePickingPass)と選択アウトライン(SceneSelectionPass)専用の
// 最小頂点・フラグメント関数です。
//
// ── なぜ必要か ──────────────────────────────────────────────────────
// Unity エディタのシーンビュー・クリック選択は、シェーダーに LightMode=Picking /
// LightMode=SceneSelectionPass のパスがあればそれを使い、無ければ「実座標ベース」の
// フォールバック描画に頼る。対数(Radial)ワープは頂点シェーダーだけが知っている情報で
// GameObject の実座標は変えないため、フォールバックは「見えている位置」と一致しない
// 座標で当たり判定を行ってしまい、ワープされたオブジェクトはクリックしても選択できない。
//
// ── 実装方針 ────────────────────────────────────────────────────────
// このファイルは既存パスの Attributes/Varyings やマクロ乗っ取り（RadialVertexInject.hlsl の
// GetVertexPositionInputs フック）には依存せず、SCALESPACE_RADIAL_WARP_WORLD を直接呼んで
// 「見えている位置」と数式的に同一のクリップ座標を計算する（RadialVertexHooks.hlsl の
// OmniGetVertexPositionInputs と同じ式: TransformWorldToHClip(WARP(TransformObjectToWorld(positionOS)))）。
// POSITION セマンティクスしか使わないため、どのメッシュ/どのシェーダーの SubShader へ
// 挿しても動く。構造体・関数名は既存パスとの衝突を避けるため Omni 接頭辞で独立させている。
//
// include 位置: パイプラインの Core.hlsl と RadialInject.hlsl(SCALESPACE_RADIAL_WARP_WORLD の
// 定義元)を include した後に置くこと。
#ifndef OMNI_RADIAL_PICKING_PASS_INCLUDED
#define OMNI_RADIAL_PICKING_PASS_INCLUDED

// Unity エディタがピッキング/選択描画時に自動設定するプロパティ。
float _ObjectId;
float _PassValue;
float4 _SelectionID;

struct OmniPickingAttributes
{
    float4 positionOS : POSITION;
};

struct OmniPickingVaryings
{
    float4 positionCS : SV_POSITION;
};

OmniPickingVaryings OmniPickingVert(OmniPickingAttributes input)
{
    OmniPickingVaryings output = (OmniPickingVaryings)0;
    float3 positionWS = ScaleSpaceRadialObjectToWarpedWorld(input.positionOS.xyz);
    output.positionCS = TransformWorldToHClip(positionWS);
    return output;
}

half4 OmniPickingSelectionFrag(OmniPickingVaryings input) : SV_Target
{
#ifdef SCALESPACE_RADIAL_TMP_LABEL_VISIBILITY
    clip(_RadialGlobal_LabelVisible - 0.5);
#endif
    return float4(_ObjectId, _PassValue, 1, 1);
}

half4 OmniPickingPickFrag(OmniPickingVaryings input) : SV_Target
{
#ifdef SCALESPACE_RADIAL_TMP_LABEL_VISIBILITY
    clip(_RadialGlobal_LabelVisible - 0.5);
#endif
    return _SelectionID;
}

#endif // OMNI_RADIAL_PICKING_PASS_INCLUDED
