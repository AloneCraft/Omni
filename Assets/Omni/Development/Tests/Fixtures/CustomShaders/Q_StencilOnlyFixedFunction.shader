// FIXTURE Q_StencilOnlyFixedFunction
// 内容: プログラムの無い固定機能だけの Shader（ColorMask 0 とステンシルだけ。URP 3D Sample の StencilOnly と同じ形）。
//       変換器が Radial の頂点プログラムを足して変換する（描画の状態には触れない）。
// 期待(機械判定): J1〜J6 全て合格（J2 は FixedFunctionConvertedPasses で合格）。
// 振り分け: E（書き換えず報告する。ステンシルの実描画は未確認なので人が確かめる）。
Shader "Tests/OmniAiJudge/Q_StencilOnlyFixedFunction"
{
    Properties
    {
        _Color("Color", Color) = (1, 1, 1, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        LOD 200
        ZWrite Off

        Stencil
        {
            Ref 1
            Comp Always
            Pass Replace
        }

        ColorMask 0

        Pass {}
    }
}
