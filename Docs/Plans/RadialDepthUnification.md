# Radial 深度処理の Core 統合

## 背景

SolarInvariantFragmentDepth と OmniConservativeFragmentDepth の統合、および他のシェーダーの同種重複の監査を行う。承認済み計画に基づく実装である。

## 現状の観察

変更前は5デモに Logical clip、native clip、同次 object 座標、fragment depth の同じ precise wrapper があった。Conservative は通常の深度計算に加えて頂点の z を中間値に保ち、fragment で真の near/far を検査する際に同じ投影を2回計算していた。RadialScaledPlane にも独立した中間 z 処理があった。実装後はCoreの単一計算へ統合し、旧wrapperは互換委譲になった。

## 過去設計から引き継ぐ仕様

SolarMeshConservativeRasterDepth.md と OmniUniversalInvariants.md の Logical 正本、物理透視補間、全 depth pass と Picking の一致、material/MPB の opt-in、既存 GUID と状態保持を引き継ぐ。Conservative の既定値は0。現在の3天体への適用を維持する。

## 目的

Core の単一の precise な投影・深度計算を、通常と conservative の両経路で使用する。Forward、DepthOnly、DepthNormals の一致を維持し、生成器と手書き shader を同じ契約へ接続する。

## 非目的

全 material の自動 opt-in、形状・Near・スカートの変更、POM や raymarch の hit 位置の置換、透明 pass の ZWrite/Blend/queue 変更は含めない。

## 提案設計

RadialInject.hlsl に共通の invariant clip/depth-position entry と OmniRadialResolveFragmentDepth の3引数 overload を置く。2引数は opt-in=0 へ委譲する。投影は1回計算し、同じ projected 値を true clip と depth 符号化に使う。Conservative の適用条件は維持し、無効 w と非有限値を明示拒否する。頂点の x/y/w を変えず z のみ保守化し、fragment の true clip と対にする。旧名の helper は薄い委譲として互換を保持する。

## 影響範囲

RadialScaledPlane は既存の保守的ラスタ化を明示的な既定1のmaterial属性と能力Tagで表す。通常色・デバッグ色の双方で同じfragment深度を通し、Picking/Selectionも同じ値で接続する。共通処理が候補保持を担うため、従来の `ZClip False` を撤去して opt-out/非適用モードの通常clipを維持する。

Core、SolarSystem/EarthToMoon/CosmicScale/Moon/Asteria の手書き shader、RadialScaledPlane、URP変換器、Shader Graph、Picking、BRG生成物。Assets 全 shader/HLSL/Graph/template を監査し、用途別の例外を記録する。第三者資産と Packages は読み取り対象とし直接変更しない。

## 移行手順

変更前の対象ソースとテスト証拠を TestResults/RadialDepthUnification の Run ID 配下に保存する。Core、内部呼出し、生成器、テストの順に一括編集し、正規生成器で必要な生成物を更新する。既存の未コミット変更を保護する。

## テスト計画

短時間の既存 LogDepthGpuTests を先行する。実Mimasの視点面横断と真near/far、通常と保守的経路、Forward/DepthOnly/DepthNormals/Equal、無効w/非有限値、除外モード、POM/alpha/透明、MPB、Renderer/BRG、生成器の冪等性と部分生成の拒否を確認する。Windows D3D12 と WebGPU の最小 Player を別々に受け入れ、Editorの結果で代替しない。実行された完全修飾テスト名と画像の対象被覆を確認する。

## リスクと対策

precise の伝搬と生成器の文字列 anchor を同時に確認する。生成済み shader を単独で修正しない。既存opt-inの範囲を増やさず fragment 負荷の拡大を抑える。背景だけの画像一致、コンパイル待機状態だけを合格にしない。

## 検証の範囲

2026-10-30 の Run ID `20261030-core` では、深度統合専用 EditMode Gate 274 件、SolarSystem の回帰 302 件、Mimas・Phobos・Deimos の BRG 描画と着陸、Windows／WebGPU の深度検査用最小 Player が成功した。 過去の Run ID `20261030-core` の実行記録はローカルの `TestResults/RadialDepthUnification/20261030-core/REPORT.md` と結果 XML／JSON に保管する。この記録の最小 Player は深度検査用であり、製品シーン全体や実 OS 入力の検証とは区別する。

## 合意状態

ユーザーの「プラン通り実装して」に基づく。Windows と WebGPU は双方を検証対象とする。現在設定・未保存シーン・既存プロセス・ユーザー入力を保護する。
