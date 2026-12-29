---
id: guide.omni-manager-scene-brg
status: draft
description: "Omni Manager の「一括描画(BRG)」タブ。準備の状態の読み方、BRG 用 Material の再確認と全体生成の操作、失敗の読み方、Renderer を Scene BRG から外す方法。"
---
# 一括描画(BRG)のタブ

「一括描画(BRG)」のタブは、Scene BRG(Scene の MeshRenderer を、Unity の BatchRendererGroup でまとめて描く経路)の準備の状態を見て、必要なら準備をやり直すタブです。

## 目的

Scene BRG は、Renderer の元の Material ごとに、BRG 用の Material を作って描きます。この準備が整っているかを確かめ、失敗したときの原因を読めるようにします。

## 使う場面

- Scene BRG の準備が失敗したと通知が出たとき。
- Material や Shader を、保存する前にスクリプトで変えて、その値を BRG 用の Material へ反映したいとき。
- ビルドの前に、Build Settings の Scene 全体の BRG 用 Material を作っておきたいとき。

## 操作

通常は、何もしなくても準備されます。BRG 用の Material は、Omni Manager を開いていなくても、Scene の開閉、Asset の変更、Undo、Play の開始、標準と対数の切り替えの後、次の Editor の更新で、ロード済みの Scene(非アクティブな物を含む)について自動で作られます。

タブで状態を確かめるには、次のようにします。

1. Omni Manager のタブの並びで、「一括描画(BRG)」を選びます。
2. 一番上の「状態:」を読みます。
3. 準備をやり直したいときは、「操作」の欄のボタンを押します。

### 状態の読み方

| 状態 | 意味 |
| --- | --- |
| 準備完了 | ロード済みの Scene が必要とする BRG 用 Material と、その一覧(manifest)がそろっています。「追加の操作は不要です。」と出ます |
| 準備中… | 準備を予約した、または実行している |
| 失敗(Scene BRGの更新を停止中) | 準備が失敗した。理由が出る |
| 不要(Legacy backend) | 描画に BRG 用 Material を使わない |
| 未確認 | まだ確認していない |

「準備完了」は、BRG 用 Material がそろったという意味です。GPU がすべての描画を受け入れたことまでは示しません。Unity が「SRP Batcher に対応していない」などの理由で BRG の描画を断った場合は、Console にエラーが出ます。

### backend

「Backend:」には、今の描き方が出ます。

| 表示 | 意味 |
| --- | --- |
| BatchRendererGroup(製品) | Scene BRG で描く。BRG 用の Material が要る |
| Legacy(検証用) | 元の Renderer で描く。BRG 用の Material は描画に要らない |

URP の Forward(Forward+ ではない)の Renderer で描く Camera がある間は、Scene BRG を使わず、Legacy で描きます。Forward では、点光源とスポットライトが、BRG の物に当たらないためです。標準の URP も同じ制限です。これは失敗ではありません。Omni Manager の通知に、その旨が出ます。Scene BRG を使うときは、Forward+ の Renderer にします([Forward と Forward+](forward-and-forward-plus.md))。

### 直近の確認

| 行 | 意味 |
| --- | --- |
| 最終確認: #N 時刻 ・ きっかけ ・ 範囲 | 確認の通し番号、時刻、確認が始まったきっかけ(自動、Manager、Build Settings全体生成、Play開始、自動化コマンド)、範囲 |
| 対象Material、更新したBRG用Material | 数 |
| 確認時のbackend | 確認したときの描き方 |
| 対象Scene | 確認した Scene |

### 失敗の内容

失敗したときは、次が出ます。

| 行 | 意味 |
| --- | --- |
| 段階 | 失敗した段階。Material収集、manifest読込み、元Materialの解決、対数Materialの準備、BRG変換元Shaderの解決、BRG Shaderの変換、BRG ShaderのImport、BRG用Materialの書込み、manifestの確定、Render Objects互換性 |
| 元Material、元Shader、BRG変換元Shader | 失敗した対象。「表示」で、プロジェクトの中で場所を示せます |
| 理由 | 失敗の理由 |
| 影響するRenderer(N 件) | その Material を使っている Renderer。「ロード済みSceneにこのMaterialを使うRendererはありません。」と出ることもあります |

準備が成功するまで、Scene BRG は、Renderer の引き継ぎと更新を行いません(Fail Closed)。これは、Material の切り替えの成否とは別の結果です。

## 設定項目

### 操作の欄のボタン

| ボタン | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| 開いているシーンを確かめ、必要なら一括描画用の Material を作り直す | ロード済みの Scene の BRG 用 Material を確認し、足りない物と古い物を作り直し、すべての BRG 用 Material を元の Material から写し直す。保存する前にスクリプトで変えた Material の値を反映したいときにも使う | なし | なし |
| Build SettingsのSceneを含めて全体生成… | Build Settings の有効な Scene とロード済みの Scene の、BRG 用 Material をすべて作り、manifest をその集合で作り直す。ビルドの Scene を preview として開くので、時間がかかる。押すと確認が出る | なし | なし |

どちらも、次の安全な Editor の更新で実行します。Play 中とコンパイル中は押せません。実行待ちのときは、「次の安全なEditor更新で実行します。」と出ます。

## 設定を変えたときの結果

- 確かめて作り直した後、状態が「準備完了」になれば、Scene BRG が使えます。失敗のままなら、失敗の内容を読んで、元の Material と Shader を直します。
- 対数版を作れない Shader(プログラムを持たないステンシル専用の Shader など)の失敗は、Editor がスクリプトを読み直す(コンパイルなど)までの間、自動の準備では繰り返しません。Console にも同じエラーを繰り返しません。その Shader を直すか、代わりの Shader(`OmniRadialShaderSubstitutes`)を登録すると、次の自動の準備で試し直します。すぐに試すときは、「開いているシーンを確かめ、必要なら一括描画用の Material を作り直す」を押します。

## ほかの機能との関係

- BRG 用の Material は、元の Material の GUID ごとに `Assets/Radial/BRG` へ作られ、同じ Material を使う、すべての Scene で共有されます。標準レンダリングでも対数レンダリングでも、BRG で描く間は要ります。
- 対数版の Shader は、[シェーダーの変換](shader-conversion.md)で作ります。BRG 用の Material の Shader は、元の Material の Shader の対数版から作るので、標準レンダリングでも対数版の Shader を用意します。
- 標準描画の Windows x64 Player は、既定では Unity の MeshRenderer で描きます。Omni Manager の Scene BRG タブで「標準描画の Windows x64 Player に Scene BRG を組み込む」をオンにすると、ビルド対象の品質設定ごとに URP 資産を検査し、対象の Renderer に Scene BRG を使います。対数描画のビルドにはこの設定は影響しません。

### Scene BRG から Renderer を外す

次の Renderer は、Scene BRG に載せず、通常の Radial の MeshRenderer の経路で描きます。外れるのはその Renderer だけで、Scene 全体の Scene BRG は止まりません。`LODGroup` の Renderer なども含む全部の条件は、[Scene BRG](scene-brg.md) にあります。

| 条件 | 理由 |
| --- | --- |
| `RadialSceneBatchRendererExclusion` を付けた | 自分で外す |
| Omni 以外が設定した MaterialPropertyBlock を持つ(Animator が `material.*` を書く Renderer など) | BRG で表せない。MaterialPropertyBlock は保たれる |
| 永続的な Asset ではない Material を使う(`Renderer.material` が作る複製など) | BRG 用の Material を作れない |
| `RadialIdentityWarp` を付けた | Scene BRG には、物ごとに恒等の写像へ切り替える仕組みが無い |
| SpeedTree 7、SpeedTree 7 Billboard、SpeedTree 8 と、その対数版を使う | SRP Batcher に対応せず、BatchRendererGroup が描画を断る |
| Shader Graph が SpeedTree 8 または 9 の風の HLSL に依存する | 風の履歴と Scene BRG の座標変換が同じ DOTS 定数バッファーを使うため、通常の対数描画を使う |

外すときは、物の GameObject へ `RadialSceneBatchRendererExclusion`(Add Component)を付けます。設定の項目はありません。有効と無効を切り替えると、Scene BRG が作り直されます。

## 注意

- Editor または上記の Windows x64 Player の標準描画で Scene BRG を準備するとき、Render Objects の Override Material が変換可能な固定機能 Shader（全 Pass が `ColorMask 0`）なら、Omni は `Assets/Radial/BRG/StandardOverrides` に DOTS 対応 Shader を生成します。使用中だけ一時 Material を描画 Pass に割り当て、Scene BRG を切ると元に戻します。元の Material と Renderer Feature の設定は変更しません。
- 生成ファイルに手作業の変更がある場合は上書きせずに準備を止めます。Override Shader、対数描画 の互換性要件は従来どおりです。

- URP の Render Objects(Renderer Feature)が、別の Material や Shader で物を描き直す場合、その Pass は、Scene BRG の物も描きます。DOTS instancing に対応していて、対数レンダリングでは、Omni の Radial の投影も持っている必要があります。満たさない Render Objects があると、Scene BRG は止まり、直す対象と直し方が、理由に出ます。
- 実行中に Renderer の Material や Mesh などを替えると、その Renderer だけが通常の描画へ戻ります。元の Material の値を書き換えたときは、一括描画のまま反映されます。詳しくは[Scene BRG](scene-brg.md#実行中に-renderer-や-material-を変えたとき)を見てください。
- 画面に何も映らない、光や影が当たらない、などの症状から原因を探すときは、[サポート](../Support/index.md)を見てください。

## 関連

![Scene BRG のタブ。状態が準備完了、backend が BatchRendererGroup(製品)で、BRG 用 Material を再生成する 2 つのボタンと、最終確認の結果がある。](../../Shared/Images/scene-brg-tab.png)

- [Omni Manager の全体](omni-manager.md)
- [Scene BRG](scene-brg.md)
- [Forward と Forward+](forward-and-forward-plus.md)
- [シェーダーの変換](shader-conversion.md)
