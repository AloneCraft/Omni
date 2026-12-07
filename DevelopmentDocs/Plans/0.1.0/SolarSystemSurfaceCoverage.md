# SolarSystemの固体27天体の地表接続

## 背景

承認済みの `SolarSystemScalableExploration.md` に従い、既存5天体を保ち、画像由来の推定14体、実形状3体、標高未確認の手続き5体を段階接続する。探索UI・連続移動・照明・配信の受入は分ける。共有EditorとGPUはこの統合チャットが直列使用する。

## 現状の観察

- `SolarSurfaceCatalog` の実行時定義は既存5体、画像推定14体、手続き推定5体の計24体。EarthとVenusおよび追加手続き5体はローカル供給元、残り17体は外部packを利用する。実形状3体は別のmesh接地経路へ接続する。
- 14体の画像推定高さと陰影除去済み色画像は実体・来歴を照合済み。高さの尺度は未校正、観測域マスクは不明であり、実測DEMではない。
- 元metadataの基準半径は全14体でdescriptorと一致する。IAUの三軸半径のaとは10体で異なる。Ceresは17,600 m、Iapetusは11,200 m小さい。これは基準球と三軸半径の比較結果であり、元データの誤りを実証したものではない。
- 既存Earth、Moon、Mercury、Marsも地形資料の基準球とIAU三軸半径を分ける。`SolarSurfaceStreaming` はpackとDefinitionの基準半径の一致を検査する。
- Phobos/Deimos/Mimasは実三角形メッシュを保持し、同じgeometryとLogical尺度の世代付きsessionで接地する。球地形用の `ApplyMesh` は適用しない。Editor D3D12で3体の各10段階と2m着陸・状態復元を確認済みで、Player/WebGPUの受入は別工程。
- 既存ビルドによるMoon/Mercury/Marsの別origin HTTP200配信、各10段階と2 m着陸は成功。これは現在の新ソース全体のPlayer受入ではない。

## 過去設計から引き継ぐ仕様

`SolarSystemScalableExploration.md`、`SolarSystemContinuousExploration.md`、`SolarSystemSurfaceData.md` と `OmniUniversalInvariants.md` を引き継ぐ。Logical座標を正本とし、描画と接地は同じ供給元を使う。現在の有効な描画cutと将来のLOD生成待ちを分ける。未取得時の保守上界はHitと同一視しない。巨大惑星・太陽には固体地表を与えない。

## 目的

固体27体について、由来・推定・未知を明示した地表探索を接続し、現在位置からの移動、同じ形状への接地、有限の失敗・取消・資源解放を確認する。

## 非目的

Moon2の汎用VGを他デモへ移植すること、archive v7 GPUやDirectStorageの未承認統合、標高の校正、未知の観測域の創作、公開・push、GPU／pool予算の拡大は含めない。Moon2の残作業はSolarSystem後の別工程とする。

## 提案設計

### 既存の5体

公開probe契約と現在の地形経路を維持する。Earthの海面0、Venusの説明付き手続き地形、実測3体のpack形式・GUID・材質を保持する。

### 画像推定14体

元のf32高さを変更せず、元metadataの基準半径をpackとDefinitionへ一致させる。IAUのaへ基準球を置換したり、半径差を高さへ足したり、振幅を再調整したりしない。生成時に仮定した半径・入射角60度・未校正・coverage Unknownを来歴へ残す。

既存のheight/albedo bakerと供給元を使う。source解像度から焼成上限を選び、量子化誤差と絶対高さの保守上界を検査する。既存Europa入力は現descriptorと高さhash・色のsource hashが一致するため再利用する。新定義は最初Pendingとし、Editor検証用の明示スコープで1体ずつ検証してから通常カタログへ加える。Readyは供給元を通常使用できる定義の印であり、画像推定の実測精度や実行時配信成功を保証しない。Player/WebGPUの受入は別に記録する。

### 手続き5体

Io/Titan/Miranda/Umbriel/Oberonは標高を実測としない。既存ローカル地形の方法を使い、IDに由来する安定seedと明示した上界を持たせる。色は既存全球画像を使い、描画と接地は同じ手続き供給元を使う。本文・UIの地形説明を手続き推定とする。

これらの5体はReadyの値にかかわらずpack焼成の対象にしない。Earth/Venusの既存焼成入口の互換性は維持する。実行時のReadyと焼成入力の有無を混同しない。

### 外部配信

streamed17体には各12pack、計204 OTPが必要。Player本体へpackを埋め込まず、明示したcontent manifestから最大4MiBのchunkとして読む。新しいmanifestを作る際は既存出力を上書きせず、全chunk・論理file・入力packのhashと必要パスの閉包を照合する。分割データのローカル照合、HTTP/CORS、Windows Player、WebGPUの描画・着陸は別の受入とする。

### 実形状3体

元のMeshFilterが参照する頂点・indexと、Logical直径尺度 `(2a,2c,2b)` を照合し、同じ三角形からメートル単位のsamplerを構築する。絶対位置をfloatへ足さない。mesh/scale/世代・所有者が変われば無効化する。地形用リグ・sphere pack・縮小処理へ混ぜない。

CPUのHit/Miss/Unavailable、保守上界、描画の進行・対象画素、着陸完了を分ける。Renderer.enabledだけからreadyを作らず、BRG抑止を考慮する。既存のprobe boolは安全上界を返す場合があり、精密Hitの証明に使わない。実高度の表示と着陸終端はactual Hitを必須とする。接地を確認できない着陸は現在の視点を維持してFreeへ有限に復帰し、現在の着陸動作の失敗だけを一覧へ日英で表示する。

静的な実形状の物理readyは、検証した同一geometry・pose・世代と実際のHitに基づく。毎フレームのGPU可視性を物理readyの条件にしない。視線を外しただけで物理移動を停止しないためである。描画との同一性と対象画素は別の受入で照合する。現在の3体の頂点は静的とし、形状の明示的な変更、mesh・尺度・Scene・所有世代の変更はsessionを無効化する。

### 球体と地形の表示切替

Nearへの切替で球体の `MeshRenderer.enabled` を変更した場合、Scene BRGの既存residentへも可視性更新を通知する。Coreの既存対象別更新を公開する薄い入口を使い、登録・解除、描画方式の強制変更や毎フレームの全再構築は行わない。Far復帰にも同じ通知を使う。

描画の検査は同一Camera・同一frameの対象表示あり／なしの画像差分を用いる。FarのBRG layerは登録時の値なので、検証用layerの変更前後に明示的な再登録更新を行い、その世代と復元を記録する。これは検証処理であり、通常の表示切替へ全再構築を持ち込まない。色の明るさだけを対象の有無の証拠にしない。

## 影響範囲

SolarSystemのSurface定義・Controller・Editor検証口・地表説明・関連テスト、データ準備／bakerのCLI。Coreの描画方式や公開probeの破壊的置換を前提にしない。新たな公開契約が必要と判明した場合は、この設計へ差分と互換性を追記してから適用する。

## 移行手順

1. 元データ・source・GUIDを保全し、descriptorと来歴を固定する。
2. CPUの変換・pack生成・全entry復号・量子化／上界を検査する。旧shadow DLLを製品source一致の証拠にせず、現Editor出力との対応を記録する。
3. Pending定義と既存検証口を最小変更で接続し、1体ずつEditorの描画・接地・取消・復元を確認する。
4. 実形状は独立のsessionで1体から確認し、球地形へ置換しない。
5. 検証を通過した定義を昇格し、コード変更をまとめてWindows/WebGPUをビルドする。100対象・再訪・全8惑星ツアー・配信を順番に受け入れる。
6. 検証と文書が揃った所有差分だけを個別file/hunkでcommitする。無関係差分は保つ。

## テスト計画

- データ: 元hash不変、来歴、半径datum一致、非有限・不正サイズ拒否、int16量子化、6面の全entry復号。
- 供給元: 描画と接地の同一高さ／三角形、未知値の安全上界、世代／破棄、正負軸・共有辺・非一様尺度。
- Editor: 現在sourceのcompileと短時間Gate、軌道〜2 mの自然描画、対象画素、連続開始・手動中断・再指定・解放。API／注入入力を実OS入力に数えない。
- Player: WindowsとWebGPUを分離し、同じ時刻・姿勢・材質・解像度の条件を記録する。古いビルドの合格を新ソース全体へ拡張しない。
- 失敗／未実行／Unavailableは合格へ数えない。追加テストは明示filterも更新し、XML名で実行を確認する。

## リスクと対策

画像推定の高さ尺度と観測域は不明。元f32を補正せず、元の仮定と限界を表示する。基準球と三軸半径の差を隠さない。実形状のradialな高度2 mと面法線方向2 mは別であり、現在のradial契約以上の物理接触を主張しない。メモリ90%未満、起動・処理の既存上限と所有childの停止receiptを維持する。Source適用、Editor、GPU、重CPUは直列化する。

## 未決事項

実形状の同一性はgeometry identity・世代・Logical尺度、実接地は同じsamplerのHit、可視性は同Camera・同frameの対象あり／なし画像差分で分離して検査する。Editor D3D12の27固体とWebGPU代表9体の10段階・2m着陸を確認済み。全体の供給元公開は現在の定義と入力データの検査で決め、将来のLOD生成を無期限に待たせない。画像推定の高さ尺度・観測域と外部公開先は引き続き未確定である。プラットフォーム別の最新結果は作業台帳を参照する。

## 合意状態

固体27体への接続、実測優先・画像推定／手続きの明示、SolarSystem優先、直列の共有資源利用、適切なcommitは利用者が既に指示している。本書はその範囲の具体化であり、本書自体の個別レビューを受けたとは主張しない。既存公開APIと保全境界を維持する小さな候補から実装する。公開・未承認GPU統合・VG横展開へ承認範囲を広げない。
