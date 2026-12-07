# 公開キャプチャの確認

2026年12月7日に、公開ドキュメントの Shared/Images に登録されていたキャプチャ22点を画像と参照先の本文から点検した。日本語版の参照は27ページにあり、対応する英語版の画像・説明も確認対象とした。Unity Editorの操作画像10点を更新し、Quick Startの初期Hierarchyに1点を追加した。残り12点はデモや検証の撮影例として掲載している画像で、掲載目的と画面の内容を確認した。これらのデモの再実行や再測定は行っていない。

Shared/InteractiveにあるD24・D32の描画結果12ファイルは、形式、深度の記録方法、描画順と対応するGPU検証の証跡である。UIの手順を説明する画像の差し替えとは独立しているため、計測時の条件と画像の組を保持した。

再撮影の条件はUnity 6000.6.8f1、URP 17.6.0、Windows、DX12、OmniのUI言語は日本語。作業プロジェクトから隔離したコピーで、QuickStartを標準描画の状態で開いて撮影した。Inspectorは手順に沿ってMy Starを選択し、Logical Transformの追加直後と、位置・Scaleを入力した後を撮影した。Inspector画像は対象ウィンドウの必要領域を切り出している。

撮影用コピーには、このUnityビルドでの描画の確認記録がない。Managerの通知とボタンの状態はそのまま撮影し、本文に撮影条件を明記した。コンパイル後の最新のTundraビルドは成功し、C#コンパイルエラーは0件。既存コードのCS0618が12件、UAC0005が2件、Unityのライセンスサービスの404ログが39件。撮影手順では、未保存の一時シーンを開き直そうとしてガードが1回働いた。撮影用コピーで一時変更を取り消してから再撮影した。カメラが仮置きのMy Starの内側にある警告は2件で、追加直後の状態に対応する。

[配信処理](https://github.com/AloneCraft/AloneCraft.github.io/actions/runs/47716836466)の終了後に本番の436ページと73素材を公開候補と照合し、不一致は0件。新しい操作画像11点の表示を日本語・英語の記事から確認した。ローカルの文書検査はエラー・警告とも0件、内部リンク101,269件で切れは0件。

| 画像 | 判断 | 確認した内容 |
| --- | --- | --- |
| moon-orbit.webp · [画像](../../../Documentation/Shared/Images/moon-orbit.webp) | 撮影例を維持 | 月の軌道視点を示すWebデモの撮影例。操作ボタンの位置を案内する図ではない。 |
| moon-ground.webp · [画像](../../../Documentation/Shared/Images/moon-ground.webp) | 撮影例を維持 | 着地点の地表と地平線を示すWebデモの撮影例。3ページの地形説明で共用。 |
| procedural-far.webp · [画像](../../../Documentation/Shared/Images/procedural-far.webp) | 撮影例を維持 | 距離10 kmの生成構造物の例。近距離画像と組で形の変化を説明。 |
| procedural-near.webp · [画像](../../../Documentation/Shared/Images/procedural-near.webp) | 撮影例を維持 | 距離50 mの近景。遠距離画像と組で引用する。 |
| saturn-orbit.webp · [画像](../../../Documentation/Shared/Images/saturn-orbit.webp) | 撮影例を維持 | 土星と環を見る視点の作例。画面内HUDのラベルを操作手順では引用していない。 |
| nanometres-metres.webp · [画像](../../../Documentation/Shared/Images/nanometres-metres.webp) | 撮影例を維持 | 検証用Sceneに並べた大小の球。どちらのページも検証の写真として掲載。 |
| terrain-near.webp · [画像](../../../Documentation/Shared/Images/terrain-near.webp) | 撮影例を維持 | Terrainと樹木が描画されている例。設定画面やInspectorの代用ではない。 |
| demo-earth-to-moon.png · [画像](../../../Documentation/Shared/Images/demo-earth-to-moon.png) | 撮影例を維持 | デモでの地球と視点の構図を示す。既存の操作説明と分離された紹介画像。 |
| demo-solar-system.png · [画像](../../../Documentation/Shared/Images/demo-solar-system.png) | 撮影例を維持 | 恒星・軌道と天体一覧の構成が分かる紹介画像。 |
| demo-cosmic-scale.png · [画像](../../../Documentation/Shared/Images/demo-cosmic-scale.png) | 撮影例を維持 | 鉄原子の距離スケールを表示した紹介画像。 |
| demo-cosmic-hierarchy.png · [画像](../../../Documentation/Shared/Images/demo-cosmic-hierarchy.png) | 撮影例を維持 | 地球を回る月と階層の表示例。作例の紹介に使う。 |
| demo-cosmic-events.png · [画像](../../../Documentation/Shared/Images/demo-cosmic-events.png) | 撮影例を維持 | パルサーの場面と時間軸の表示例。作例の紹介に使う。 |
| scene-view-omni-overlay.png · [画像](../../../Documentation/Shared/Images/scene-view-omni-overlay.png) | 更新 | QuickStartのScene Viewで左下の案内と右のOmni Overlayを同時撮影。 |
| omni-manager-first-open.png · [画像](../../../Documentation/Shared/Images/omni-manager-first-open.png) | 更新 | QuickStartの標準描画で、現行の切替・復元ボタン、通知、4つの標準Materialを撮影。 |
| omni-manager-annotated.png · [画像](../../../Documentation/Shared/Images/omni-manager-annotated.png) | 更新 | 新しいManagerの同じ画面に、上部・タブ行・タブ内の3箇所を表示。 |
| materials-tab.png · [画像](../../../Documentation/Shared/Images/materials-tab.png) | 更新 | QuickStartの標準描画の4つのMaterialが並ぶ現行のタブを共用。 |
| shaders-tab.png · [画像](../../../Documentation/Shared/Images/shaders-tab.png) | 更新 | 現行のシェーダータブを選び、シーン使用中のLitと描画効果を撮影。 |
| scene-brg-tab.png · [画像](../../../Documentation/Shared/Images/scene-brg-tab.png) | 更新 | 現行の一括描画（BRG）タブで、準備完了状態とMaterial生成の操作を撮影。 |
| bake-tab.png · [画像](../../../Documentation/Shared/Images/bake-tab.png) | 更新 | 現行の事前計算（ベイク）タブのQuickStart未ベイク状態を撮影。 |
| logical-transform-inspector.png · [画像](../../../Documentation/Shared/Images/logical-transform-inspector.png) | 更新 | Zに1光年、Scaleに1892146094516160を設定した状態。安全域外の表示と数値の全桁が見える。 |
| place-hierarchy-my-star.png · [画像](../../../Documentation/Shared/Images/place-hierarchy-my-star.png) | 更新 | Bodiesを展開し、作成したMy StarがBodiesの外で選択されている状態を撮影。 |
| place-inspector-added.png · [画像](../../../Documentation/Shared/Images/place-inspector-added.png) | 更新 | 追加直後。上の読み取り専用Transformと下のLogical Transformの位置・回転・Scaleを撮影。 |
| quickstart-hierarchy.png · [画像](../../../Documentation/Shared/Images/quickstart-hierarchy.png) | 追撮 | 追加のオブジェクトを作る前のQuickStartを撮影。Bodiesにサンプル4個が並ぶ。 |
