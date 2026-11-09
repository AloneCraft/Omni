# 自己中心の透視投影で標準のラスタ位置を維持する案

## 背景

標準対RadialのSpeedTree近距離画像に44画素（RGB差>16）の輪郭差が残る。巨大座標のLOD・Camera原点を修正した候補ではOmni近距離対巨大座標はRGBA全画素一致となったが、標準との残差は解消していない。

## 現状の観察

Fact: 同一プロセス・同一時刻で元Shaderの標準描画と変換Shaderの標準描画は完全一致した。Radial有効時だけ44画素の差が出て、標準からRadialへ戻した画像は元のRadial画像と完全一致する（20261104-tree-edge-15-native-control-result）。物理world位置の加算順序だけを変えた候補でも44画素のままだった（16）。いずれも霧・影・風の設定を保持する。

検証結果: 20261104-tree-edge-17-native-raster-resultで、この文書のGraph診断候補を実行した。PlayMode 2/2、入力復元とも成功したが、同一プロセスの標準対Radialは44画素・最大差53のまま、Radial往復と近距離対巨大座標はRGBA全画素一致だった。物理位置の加算順序、ラスタxy/w、追加の同次補間を変更しても症状は解消せず、この候補は製品へ採用しない。以下は検証した案の記録であり、現在の製品仕様を置き換えない。

## 過去設計から引き継ぐ仕様

RadialDepthUnification.md、SolarMeshConservativeRasterDepth.md、OmniUniversalInvariants.mdのLogical正本、物理surface補間、真near/far、Forward/Depth/DepthNormals/Pickingの一致、opt-in範囲、MPBと資産の保存規約を維持する。ShadowCasterは物理空間を使い、対数ラスタ座標へ置換しない。

## 目的

自己中心・透視・非rigidの適用条件で、理論上同じ画面上の向きを持つ標準射影を直接使い、不要な圧縮と逆補正による丸めを減らせるか確かめる。

## 非目的

霧・影・風の無効化、LOD固定、許容差の拡大、原画像の加工、別の視点や正投影の仕様変更は行わない。

## 提案設計

視点Eと写像中心Cが一致する放射写像は正の倍率sによる同一rayの移動であり、透視投影のxy/wを変えない。この条件に限り、有限物理frameのclip xy/wを使い、mapped clip zは1/sを掛けて同じclip wの表現へ揃える。surface属性とobject位置は通常の物理透視補間へ戻すため、追加の同次重みを1とする。SV_Depthは既存の共通fragment計算を維持する。

E≠C、orthographic、rigid anchor、camera-facing labelは従来経路を維持する。倍率の指数範囲・非有限値・視点面上の頂点を明示検証する。最初は生成済み資産を直接直さず、候補Coreの共通HLSLのsnapshotでGraph経路を診断する。製品採用ではGraph以外とPickingを同じ投影・補間契約へ揃え、中途半端な経路限定修正を残さない。

## 影響範囲

RadialInject、RadialVertexHooks、Graphの同次座標とsurface varying、生成Shader、Depth Priming、Picking。診断候補はMainへ反映せず専用コピーで測定する。

## 移行手順

候補snapshotで44画素の原因を区別する。改善しなければ採用せず仮説を更新する。改善した場合に全depth経路の整合を実装し、正規生成器と依存Hashから再生成する。正式Coreの置換や公開は別判断とする。

## テスト計画

霧・影・自動LODを維持した4条件と、同一プロセスの元Shader標準・変換Shader標準・Radial往復を比較する。新方式を製品へ採用する前に、LogDepthGpuTests等の近いGPU GateでGraphのForward/Depth/DepthNormals/Equal、alpha、視点面横断、真near/far、Picking、非対象モードを確認する。全体Manager再実行の代わりにはしない。

## リスクと対策

clipの倍率だけを変え、varying補間を旧方式のまま残すと誤りになるため対として扱う。object-eye差分を絶対巨大floatへ戻さず、既存の有限物理frameの範囲を確認する。範囲外・非有限値の扱いを黙って成功へしない。実描画の木・影の存在とraw値・設定の復元を別々に検査する。

## 未決事項

この候補による画素差改善は得られなかった。有限frameの一般化や全depth/Picking経路への展開は実装せず、追加の描画処理と影のsamplingを切り分ける。製品の共通深度・補間経路は既存仕様を維持する。

## 合意状態

ユーザーの原因特定・修正継続と製品としての完成の明示指示を具体化した調査設計であり、この文書への個別承認を得たとは主張しない。まず専用コピーの診断を進め、確認されていない大きな製品変更を採用済みとしない。
