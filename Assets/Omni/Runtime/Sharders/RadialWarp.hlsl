// ScaleSpace Radial ワープ math の唯一の真実源です。
//
// この関数は「カメラ相対ベクトルの半径だけを対数圧縮し、方向は保持する」純粋な
// world→world 後変換です。uniform（_RadialGlobal_*）を一切参照せず、全パラメータを
// 引数で受け取ります。これにより:
//   - CBUFFER のレイアウトや uniform 宣言箇所に依存しない（include 順の縛りが無い）
//   - 手書きシェーダー（RadialGlobal.shader 等）と ShaderGraph Custom Function
//     （RadialWarpNode.hlsl）と CPU 参照（RadialMeshWarper.cs）が同じ式を共有できる
//
// mode は ScaleSpace.RadialMode（C#）と一致させること:
//   0 = SmoothLinearLog    … S * log2(1 + d/S)      近距離も圧縮あり（倍率 1/ln2）
//   1 = PureLog            … S * log2(d/S)           距離2倍で +S、d<nearClip は nearClip で床
//   2 = ThresholdLinearLog … d<=R: d, d>R: R + S*log2(d/R)  近距離 1:1（既定）
//
// 圧縮式は Assets/ScaleSpace/Runtime/Shaders/ScaleSpaceMath.hlsl の
// ScaleSpaceCompressRadial 系（r' = S*log2(1 + r/S)）と整合させています。
#ifndef SCALESPACE_RADIAL_WARP_INCLUDED
#define SCALESPACE_RADIAL_WARP_INCLUDED

// C#: ScaleSpace.RadialMode と一致させること。
#define SCALESPACE_RADIAL_MODE_SMOOTHLINEARLOG    0.0
#define SCALESPACE_RADIAL_MODE_PURELOG            1.0
#define SCALESPACE_RADIAL_MODE_THRESHOLDLINEARLOG 2.0

// ── 恒等（ワープ一時停止）用のセンチネル ──────────────────────────
// RadialGlobalRenderSystem.WarpEnabled = false のとき、この値が配布されます。
//
// これは RadialMode 列挙には *入れません*。列挙値は RadialCamera.mode として
// シーンにシリアライズされるため、Identity が保存されると「原因不明でワープしない
// シーン」が生まれます。C# 側も RadialGlobalRenderSystem 内の定数に閉じ込め、
// 配布する WarpParameters.Mode にだけ入れています。
//
// なぜ「引き算して 1/V 倍に戻す」経路で代用しないか:
// 数式上は camPos + (worldPos - camPos) で恒等ですが、fp32 では桁落ちします。
// |camPos| = 1e6 のとき復元誤差は約 6cm あり、「元に戻したはずの表示」が
// ジッタを持ちます。本プロジェクトはその規模の座標を扱うため、
// 素通し用の分岐を明示的に持つ方が正しいです。
#define SCALESPACE_RADIAL_MODE_IDENTITY          -1.0

// worldPos を camPos 中心に放射対数圧縮した描画位置へ写します。
//
// viewScale（V）は「描画 1 単位が何論理メートルに相当するか」です。写像の先頭で
// x = dist / V と正規化するため、S / nearClip / linearR はすべて *描画単位* で解釈されます。
// V を小さくすると近傍が 1/V 倍に拡大されるので、ミクロな対象を Camera の Near Clip を
// 下げずに描けます。これは単なる利便ではなく深度精度に効きます:
//   near を下げて 100nm を見る場合   far/near ≒ 3.0e9（深度が破綻する）
//   V=1e-7 で拡大し near=0.1 のまま   far/near ≒ 2.8e3（健全）
// V=1 のときは正規化が恒等になるため、従来の挙動と完全に一致します。
//
// dist が極小（原点近傍）または S が実質ゼロのときは無変換（恒等）を返します。
//
// camPosLo は camPos（hi）が RadialGlobalRenderSystem.ResolveWarpCenterHiLo で
// double→float32キャストした際にこぼれた残差です。camPos が「描画中カメラ自身の位置」
// （Origin が追従している通常のケース）なら常に0で、以下の2段階減算はcamPos単独の場合と
// 完全に一致します。0でなくなるのは「基準カメラ」に別カメラを選ぶ・外部観察カメラ等、
// ワープ中心がOriginから離れたカメラになる場合だけです。そのケースでは worldPos と camPos が
// 大きさの違う値になり得て、素朴な worldPos - camPos は桁落ちしますが、camPos と worldPos が
// 近い大きさのときはSterbenzの補題により (worldPos - camPos) は丸め誤差なしで計算され、
// 続けてcamPosLoを引くことでcamPos自体が失っていた残差も補えます。
float3 RadialWarp(
    float3 worldPos,
    float3 camPos,
    float3 camPosLo,  // camPos の float32 残差（0なら単一float32のcamPosと同じ挙動）
    float S,          // RadialScale（描画単位）
    float mode,       // SCALESPACE_RADIAL_MODE_*
    float nearClip,   // PureLog の最小距離（描画単位）
    float linearR,    // ThresholdLinearLog の線形範囲 R（描画単位）
    float viewScale)  // V: 描画 1 単位あたりの論理メートル
{
    // 恒等センチネル。ワープ一時停止時はここで完全に素通しします。
    // 引き算も割り算も通さないので、大きな座標でも誤差が入りません。
    if (mode < -0.5f)
    {
        return worldPos;
    }

    float3 rel = (worldPos - camPos) - camPosLo;
    float dist = length(rel);

    // 描画単位へ正規化する。以降の R / S / nearClip はこの空間で解釈される。
    float V = max(viewScale, 1.0e-30f);
    float x = dist / V;

    if (x < 0.0001f || S <= 0.001f)
    {
        return worldPos;
    }

    float mappedDist;
    if (mode > 1.5f) // ThresholdLinearLog
    {
        float R = max(linearR, 0.001f);
        mappedDist = x <= R ? x : R + S * log2(x / R);
    }
    else if (mode > 0.5f) // PureLog
    {
        mappedDist = S * log2(max(x, nearClip) / S);
    }
    else // SmoothLinearLog
    {
        mappedDist = S * log2(1.0f + x / S);
    }

    // mappedDist は描画単位。方向は保持したまま距離だけ差し替える。
    return camPos + (rel / dist) * mappedDist;
}

#endif // SCALESPACE_RADIAL_WARP_INCLUDED
