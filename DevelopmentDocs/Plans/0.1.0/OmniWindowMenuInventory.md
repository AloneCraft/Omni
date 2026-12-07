# Omni の Window メニュー棚卸しと統合

## 背景

Unity の Window メニューから Omni の開発ツールを探せるようにし、役割の重なる入口を整理する。パッケージ出力など開発者が使うツールは、引き続き実行できるようにする。

## 開発ツールの集約とシーン初期化

- `Window > Omni Development` に配布の書き出し２項目と `Menu Inventory` を残す。開発用の生成・ベイク・比較などは棚卸しへ移し、日本語の操作名と短い説明、検索用の旧パスを表示する。自動化と生成器の呼び出し口は引き継ぐ。
- 保存先を列挙できる単一シーンの初期化は棚卸しの「シーン初期化」に置く。対象 `.unity` と生成・更新対象のファイルを確認画面に出す。複数シーンの再生成、ベイク、素材更新はそれぞれの用途で表示する。
- ディスクを変更する操作やシーンを切り替える操作は、ロード済みシーンに未保存の編集や保存先のないシーンがある場合、実行を拒否する。単にプレビューを開く操作は Play Mode からも使える。
- 検証では、旧メニューの不在、書き出し２項目、全移行先の実行入口の解決、初期化の対象ファイル、未保存シーンでの拒否を確認する。既存アセットを上書きする実行の確認は専用の検証コピーで行う。

## 変更前の観察

- `Window > Omni Development` にはパッケージ書き出し、検証、生成、メンテナンス、実験用の項目がある。書き出しの2項目は正式な配布手順で使う。[配布と検証の手順](../../Verification.md)
- `Window > Omni` には、編集中の SolarSystem で Overlay を表示する `Show`、Console に診断を出す `Status`、火星の粉塵素材生成、粉塵スケール比較の撮影がある。`Status` には自動化コマンドがあり、素材生成と撮影には独立した呼び出し口がある。[Solar Catalog の編集時操作](SolarSystemScalableExploration.md) [火星の粉塵ツール](../../SolarMarsDust.md)
- 公開デモで標準から対数レンダリングに切り替える入口は、Scene View の Omni Overlay から開く Omni Manager。[公開デモの手順](../../../Assets/Omni/Core/Documentation/README.md#デモ)

## 過去設計から引き継ぐ仕様

- 開発用の Window メニューは `OMNI_DEVELOPMENT` で制限する。生成器・自動化コマンドとメニューの登録を分離する。検証 Scene 固有の操作には既存の Overlay と Inspector を使う。[開発メニューの規約](../../Verification.md)
- Solar Catalog の表示操作と天体への移動はそれぞれ独立し、移動先は Scene View のセッションで管理する。[Solar Catalog の設計](SolarSystemScalableExploration.md)

## 目的

- 開発者が Omni の Window 項目を検索し、用途、整理区分、現在の入口と移動先を確認できるようにする。
- 初回は用途が確認できる SolarSystem の診断・素材生成・比較撮影の3項目を集約する。パッケージ書き出しと既存の開発ツールの実行経路を保つ。

## 非目的

- ツール本体、検証 Scene、デモの機能の廃止や、署名処理の変更は対象外とする。利用頻度の収集と、画面からの分類変更やソース変更も対象外とする。

## 提案設計

| 対象 | 初回の扱い |
| --- | --- |
| `Export Omni Package (UPM + Demos)`、`Export Omni Core (Signed UPM)` | 現行のメニュー名と実行経路を維持。棚卸し画面では入口を案内する |
| 検証、生成、メンテナンス、実験など既存の開発項目 | 棚卸しから日本語の操作名で実行できるようにする。旧パスも検索できる |
| `Solar Catalog > Show` | SolarSystem の Scene View チュートリアルに移す。Scene View の `Solar System` Overlay と `sceneview-catalog-show` は維持する |
| `Solar Catalog > Status` | 棚卸し画面の SolarSystem 診断に集約し、既存の `Status()` の結果を Console に出す。`sceneview-catalog-status` も維持する |
| `SolarSystem > Author Mars Dust`、`SolarSystem > Capture Dust Scale Comparison` | 棚卸し画面の SolarSystem 開発ツールに集約する。既存の `AuthorMenu()`、`CaptureMenu()` を呼ぶ |

開発プロジェクトの `Window > Omni Development > Menu Inventory` から UI Toolkit の EditorWindow を開く。実装は `Assets/Omni/Development/Tools/Editor/MenuInventory` の Editor 専用アセンブリに置き、`OMNI_DEVELOPMENT` を定義条件にする。SolarSystem の3操作は既存の `Omni.SolarSystem.Editor` を参照して明示的に接続する。Core やデモから棚卸し画面への参照は追加しない。

現行項目の一覧は、コンパイル済みの `MenuItem` 属性を対象の2接頭辞で抽出する。同じパスの実行と有効判定は1行にまとめ、有効判定のみの項目は実行項目に数えない。移動した4項目は旧パス、用途、現行の入口を持つ明示的な項目として加える。パス、用途、移動先で検索し、「現行メニュー」「統合済み」で絞り込む。統合した開発ツールは既存処理に接続する。単一シーンの初期化は確認画面に保存先を列挙する。

生成・撮影は Edit Mode で、コンパイル中、インポート中、Play 遷移中、未保存 Scene がある間は起動を抑止し、理由を表示する。実行前の確認には、素材生成が Graph・テクスチャ・Scene 参照を更新すること、撮影が一時的に Play に入って `TestResults` へ出力することをそれぞれ表示する。キャンセル時は呼び出さない。実行後のログと復元は既存の処理を使う。

Quick Start と SolarSystem の編集時は、Scene View に日本語・英語の案内を表示する。「Omni Overlay の場所を示す」を押した View だけで、既存の Overlay を展開し、Omni Manager の操作箇所を一時的に囲む。Overlay が一括で非表示なら Unity の再表示手順を示す。Quick Start は標準／対数の比較と標準への復帰を案内する。SolarSystem は対数の準備後に既存のカタログを表示し、土星の検索と移動を案内する。閉じた案内は同じ Editor セッション中は再表示しない。

## 影響範囲

開発用 EditorWindow、配布向け Scene View チュートリアル、SolarSystem の旧メニュー登録、メニューと対象 Scene の契約テスト、公開 README と開発手順。既存の公開 API や保存データの移行は不要。

## 移行手順

棚卸し画面の3操作と Scene View の案内を接続し、旧4メニューの登録を同じ変更で外す。移行後の手順を文書に記載し、変更対象のメニューを文字列で呼ぶ箇所がないことを再検索する。メニューに依存しない CLI と自動化の呼び出し口を維持する。

## テスト計画

1. `OmniDevelopmentMenuTests` と `OmniEditorPolicyTests` の絞り込み実行で、開発構成の新規入口、書き出し2項目の維持、移行した旧4パスの不在、対象 Scene の識別を確認する。一覧の検索、検証属性の重複排除、キャンセル時と未保存 Scene での起動拒否を確認する。
2. 配布のメニュー静的検査と `OMNI_DEVELOPMENT` がない構成の代表確認で、棚卸し画面が出ず、SolarSystem の3つの開発操作が配布メニューに出ないことを確認する。
3. 実 Editor で `Menu Inventory` を開き、検索と `Status` の実行を確認する。生成・撮影は専用の検証コピーで、確認ダイアログ、出力、撮影後の Scene 復元を確認する。配布構成では複数 Scene View と Overlay 非表示状態を含め、案内から対象 View の Omni Manager を開き、SolarSystem で実入力により土星へ移動する。

## リスクと対策

- 文書や自動化が旧パスに依存していると移行後に操作できなくなる。参照を検索し、対象の操作手順とテストを同じ変更で更新する。
- 登録された項目が現在の環境で使えることと、機能の利用頻度は別に扱う。旧パスを外す対象は、同じ実行処理へ到達できる入口を用意した項目に絞る。

## 未決事項

- 確認ダイアログの対象ファイル一覧が Unity の表示上限で途中から切れる。Quick Start では Moon・Star のマテリアルと README、「保存済みの手編集は置き換わります」の注意が画面に出ない（全文は Editor ログにある）。表示を短くするか、全件を見せる方法が要る。
- 「Quick Start を初期状態に戻す」が生成するファイルは、コミット済みの Quick Start と一致しない。`OmniPackageSampleBuilder` が旧文面の README と色の無いマテリアルを出すため、実行すると README の Scene View 案内とマテリアルの設定が失われる。ビルダーとコミット済みの内容のどちらを正とするかの判断が要る。

起動直後のメモリ増加の原因（MCP ブリッジの一斉接続）と対策は [開発EditorのMCP接続先](../../Verification.md#開発editorのmcp接続先) に、対策後も使う量の内訳は [開発Editorが使うメモリの目安](../../Verification.md#開発editorが使うメモリの目安) に記載した。

## 合意状態

2026-11-10 承認。パッケージ出力と既存の開発ツールを維持し、Solar Catalog の公開導線を Scene View チュートリアルへ移す。

## 実装・検証結果

- Unity 6000.6.8f1 で修正後の `OmniDevelopmentMenuTests` は5件合格。Quick Start の2つの Scene View で左右それぞれの案内をマウスで押し、押した側だけに強調枠が表示されることを確認した。[EditMode 結果](../../../TestResults/MenuInventory/startup-fixed-worker4-20261110-082228/EditMode-results.xml) [実入力の観測](../../../TestResults/MenuInventory/startup-worker4-20261110-075629/scene-view-visual-verification.json)
- 初期版は、対数表示を準備済みの配布版でも切り替え履歴が未設定だと「天体カタログを開く」が無効だった。既存案内の読み取り結果を再利用し、有効な RadialCamera と描画対象から対数表示の準備を判定するように修正した。
- 修正版の署名なし Core と Demo Samples を別の URP プロジェクトに導入し、Scene View の案内で閉じていたカタログを開いた。「土星」を検索してクリックすると論理視点が移動し、土星本体と環が描画された。既存 Game View は同じ視点を維持した。[配布候補の実入力結果](../../../TestResults/MenuInventory/startup-hub-20261110-1619/distribution-fixed-run/visual-verification.json)
- 起動前の物理メモリ使用率が約40%の状態で、Unity 6000.6.8f1 を `-job-worker-count 4` で起動し、開発プロジェクトでの検証を完了した。この時点では起動後に大きなメモリ使用があり（後に MCP ブリッジの一斉接続が原因と確認）、開発と配布検証の Editor は一つずつ実行した。[起動時のメモリ観測](../../../TestResults/MenuInventory/startup-fixed-worker4-20261110-082228/memory.jsonl)
