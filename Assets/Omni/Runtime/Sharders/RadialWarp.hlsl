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
//
// ── View Scale (M) ─────────────────────────────────────────────────
// 上の3曲線はいずれも「論理距離 d」から「描画距離 d'」への写像です。View Scale (M) は
// この d' の<b>外側</b>に掛かる、カメラレベルの一様倍率です（S/R/nearClipは常に
// 論理メートルのまま。Mを変えても線形→対数の切り替わる論理距離は変化しません）。
// 詳細は RadialWarp() 本体のコメントを参照してください。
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

// mappedBase（View Scale適用前の描画距離）に 2^log2Scale を、log-domainで安全に掛けます。
//
// View Scale M（= 2^log2Scale）は固定小数点の小数部ビット数Fが大きいほど巨大になり得ます
// （F=173なら M≈1.2e52）。float32の表現域（最大約3.4e38）を超えるため、Mそのものをfloatへ
// 直接格納すると Infinity になります。log2(M) は F=173でも単なる173という安全な値なので、
// 「乗算」ではなく「指数の加算」として合成することで、Mがどれだけ巨大でも中間値の
// オーバーフローを避けます。合成後の指数を float32 の正規化数の指数範囲（おおよそ ±126）へ
// クランプすることで、mappedBase・log2Scaleの片方または両方が極端な場合でも
// NaN/Infinityを吐かず、有限値へ飽和させます（EngineSafetyClampMagnitudeと同じ考え方の
// 防波堤。詳細は Docs/ナノサイズレンダリングでの制限を解消する仕様.md を参照）。
float ApplyRadialViewScaleLog2(float mappedBase, float log2Scale)
{
    if (mappedBase == 0.0f)
    {
        return 0.0f;
    }

    float sign = mappedBase < 0.0f ? -1.0f : 1.0f;
    float logAbs = log2(abs(mappedBase)) + log2Scale;
    logAbs = clamp(logAbs, -126.0f, 126.0f);
    return sign * exp2(logAbs);
}

// worldPos を camPos 中心に放射対数圧縮した描画位置へ写します。
//
// View Scale（M）は、上の3曲線（SmoothLinearLog/PureLog/ThresholdLinearLog）が返す
// 「描画距離」の<b>外側</b>に掛かる一様倍率です。d<=R:d, d>R:R+S*log2(d/R) のような
// 各曲線は常に<b>論理メートルそのもの</b>の d を受け取り、その結果へ最後にMを掛けます:
//   mappedDist = M × curve(d)
// Mを曲線の<b>内側</b>（d を M 倍または 1/V 倍してから曲線へ渡す）に適用しては
// いけません。内側に入れると「線形領域から対数領域へ移行する論理距離」自体が
// Mに応じてズレてしまい、Mを変えるたびに遠景の見え方まで変わってしまいます。
// 外側に掛ける限り、S/R/nearClipはMに関わらず常に同じ論理距離を指したままです。
//
// M=1 のとき、この関数は恒等的に旧実装（Vによる内側正規化）と同じ結果を返します
// （d を1倍してから曲線へ入れるのと、曲線の結果を1倍するのは同じため）。
//
// M=10なら論理サイズ0.1mの物体がM=1の論理サイズ1mと同じ大きさに見え、M=0.1なら
// 論理サイズ10mの物体がM=1の論理サイズ1mと同じ大きさに見えます。Mが大きいほど
// 近傍が拡大されるので、ミクロな対象を Camera の Near Clip を下げずに描けます。
// これは単なる利便ではなく深度精度に効きます:
//   near を下げて 100nm を見る場合   far/near ≒ 3.0e9（深度が破綻する）
//   M=1e7 で拡大し near=0.1 のまま   far/near ≒ 2.8e3（健全）
//
// dist が極小（原点近傍）または S が実質ゼロのときは、対数曲線を経由せず
// 「renderPosition = p * M」という原点極限を直接返します（ApplyRadialViewScaleLog2
// 経由。mappedBase=distをそのまま渡すのはSmoothLinearLog/ThresholdLinearLogの
// r→0極限の傾きが1であることに基づきます）。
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
    float3 camPosLo,     // camPos の float32 残差（0なら単一float32のcamPosと同じ挙動）
    float S,             // RadialScale（論理メートル）
    float mode,          // SCALESPACE_RADIAL_MODE_*
    float nearClip,      // PureLog の最小距離（論理メートル）
    float linearR,       // ThresholdLinearLog の線形範囲 R（論理メートル）
    float log2ViewScale) // log2(M)。Mそのものは受け取らない（オーバーフロー回避のため）。
{
    // 恒等センチネル。ワープ一時停止時はここで完全に素通しします。
    // 引き算も割り算も通さないので、大きな座標でも誤差が入りません。
    if (mode < -0.5f)
    {
        return worldPos;
    }

    float3 rel = (worldPos - camPos) - camPosLo;
    float dist = length(rel);

    if (dist < 0.0001f || S <= 0.001f)
    {
        // 原点極限。renderPosition = p * M（対数曲線を経由せず直接Mを掛ける）。
        return camPos + rel * ApplyRadialViewScaleLog2(1.0f, log2ViewScale);
    }

    float mappedBase;
    if (mode > 1.5f) // ThresholdLinearLog
    {
        float R = max(linearR, 0.001f);
        mappedBase = dist <= R ? dist : R + S * log2(dist / R);
    }
    else if (mode > 0.5f) // PureLog
    {
        mappedBase = S * log2(max(dist, nearClip) / S);
    }
    else // SmoothLinearLog
    {
        mappedBase = S * log2(1.0f + dist / S);
    }

    // Mは最後にだけ掛ける（M-outside）。mappedBaseは論理メートル基準の描画距離。
    float mappedDist = ApplyRadialViewScaleLog2(mappedBase, log2ViewScale);

    // mappedDist は描画単位。方向は保持したまま距離だけ差し替える。
    return camPos + (rel / dist) * mappedDist;
}

#endif // SCALESPACE_RADIAL_WARP_INCLUDED
