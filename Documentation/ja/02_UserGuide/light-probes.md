---
id: guide.light-probes
status: draft
description: "原点の近くで焼いた Light Probe と APV を、表示用の Root を動かした場所でも正しく読むための部品(OmniLightProbeSpace、OmniAdaptiveProbeVolumeSpace ほか)の付け方と確かめ方。"
---
# Light Probe・APV・Lightmap

原点の近くで焼いた Light Probe と APV(Adaptive Probe Volume、自動で並ぶ Light Probe)の明るさを、表示用の Root を動かした場所でも正しく読むための部品を説明します。部品は 2 組あり、どちらも**表示の Root**(動かす物をまとめる親の GameObject)に付けます。

## 目的

Light Probe と APV は、空間に置いた明るさのメモです。メモは**焼いた場所**の位置で引かれます。ところが、対数レンダリングの Scene では、表示のために Root ごと物を動かすことがあります。動かしたまま引くと、物は焼いたのと違う場所のメモを読み、明るさが変わります。部品は、表示の位置を焼いた場所の位置へ戻してから引きます。

## 部屋を動かして光を読む

図の上段は光を焼いたときの部屋、下段は画面に表示する部屋です。スライダーを動かすと、下の部屋と中の球が一緒に移動します。たとえば部屋を8 m移すと球は10 mに見えます。矢印の先にあるProbeは、焼いた部屋の2 m地点に留まります。「表示Rootだけ回転」を選ぶと、平行移動だけでは対応する位置に戻せないことも確かめられます。

<iframe class="omni-interactive" src="../../Shared/Interactive/authoring-examples/index.html?case=probe" title="部屋を動かして光を読む" loading="lazy" height="570"></iframe>

## 使う場面

- 原点の近くで焼いた部屋を、別の場所へ動かして表示するとき(表示の Root を動かす Scene)。
- Light Probe で照らす物がある Scene を、Scene BRG(Forward+)で描くとき。
- APV を使う Scene で、表示の Root を動かすとき。

次の場合は部品が要りません。

- 表示の Root を動かさない(焼いた場所で表示する)とき。
- Lightmap だけを使うとき。Lightmap 用の部品はありません。Lightmap は物に結び付くので、Root を動かしても一緒に動くはずです。この点は、このページを書いたときには確かめていません(未検証)。

## 部品の一覧

| 部品 | 役割 | 付ける場所 |
| --- | --- | --- |
| `OmniLightProbeSpace` | 表示の位置を、Light Probe を焼いた空間の位置へ戻す | 表示の Root |
| `OmniLightProbeSpaceRequirement` | 「この Root には上の部品が要る」という約束を Scene に保存する。部品が消えたとき、ビルドが止まって気づける | `OmniLightProbeSpace` と同じ Root |
| `OmniAdaptiveProbeVolumeSpace` | 表示の Root の平行移動を、URP の APV の World Offset へ反映する | 同じ Root(Volume も付く) |
| `OmniAdaptiveProbeVolumeSpaceRequirement` | APV の部品が要るという約束を保存する | 同じ Root |
| `OmniLightingSpace` | Logical 座標と、焼き込み用の有限の空間を行き来する | 検証用の物。製品の描画は読みません |

API の詳細は [`OmniLightProbeSpace`](../APIReference/CSharp/Runtime/lighting/omni-light-probe-space.md)、[`OmniAdaptiveProbeVolumeSpace`](../APIReference/CSharp/Runtime/lighting/omni-adaptive-probe-volume-space.md) などを見てください。

## 操作

### 1. 表示の Root を決める

動かす部屋の物を、1 つの空の GameObject の下にまとめます。これが表示の Root です。部屋を動かすときは、この Root だけを動かします。

### 2. Light Probe の部品を付ける

1. Hierarchy で表示の Root を選びます。
2. Inspector の Add Component で `Omni Light Probe Space` を足します。
3. 同じ Root に `Omni Light Probe Space Requirement` も足します。
4. **Baked Space Root** を決めます。
   - 原点(0, 0, 0)を中心に焼いた場合は、空のままにします(Unity のワールド原点を表します)。
   - 焼いたときの部屋の親が別にある場合は、その GameObject を入れます。表示の Root と同じ Scene の物にします。

Inspector には、項目 **Baked Space Root** と、見出し「Light Probe空間の検証」と、**Validate** ボタンが出ます。`Omni Light Probe Space Requirement` の値は Inspector に出ません。次の手順 3 の修復か、スクリプトで書き込みます。

### 3. Validate で確かめる

1. Inspector の **Validate** を押します。押しても Scene は変わりません。
2. 結果に、`Scene:`、`状態:`、`対象Renderer数:`、`理由:`、`Probe範囲:`(焼いた Light Probe の範囲)、`現在のsample範囲:`(いま物が明るさを読む位置の範囲)が出ます。足せるときは `修復後のsample予測範囲:` も出ます。
3. 状態に応じて操作します。

| 状態 | すること |
| --- | --- |
| 正常、対象外 | 何もしない |
| 不足(安全に修復可能) | 「確認してLight Probe空間を追加…」を押し、確認の画面で「追加」を押す。部品と約束が足され、Baked Space Root は空(原点)になる |
| 不足候補(要手動確認) | 足す先が 1 つに決まらない。「候補Rootを選択」で候補を見て、手順 2 を自分で行う |
| 明示契約違反 | 約束と部品の設定が合わない。Baked Space Root を約束と同じにする。このままでは Player のビルドが止まる |

修復のあと、Scene は自動では保存されません。確かめてから保存してください(取り消しは Undo)。

スクリプトから付けるときは、Editor 用の入口があります([`OmniLightProbeSpaceAuthoring`](../APIReference/CSharp/Editor/lighting/omni-light-probe-space-authoring.md)、[`OmniAdaptiveProbeVolumeSpaceAuthoring`](../APIReference/CSharp/Editor/lighting/omni-adaptive-probe-volume-space-authoring.md))。

### 4. APV を使うときは APV の部品も付ける

1. 同じ Root に `Omni Adaptive Probe Volume Space` を足します。`Omni Light Probe Space` と `Volume` が無ければ一緒に付きます。
2. `Omni Adaptive Probe Volume Space Requirement` も足します。
3. 同じ Root の **Volume** を、次のとおりにします。

| 項目 | 値 |
| --- | --- |
| Mode | Global |
| Weight | 1 |
| Priority | 最大(`float.MaxValue`。ほかの Volume より後で効かせるため) |
| Blend Distance | 0 |
| Profile | 新しく作る(中身は空でよい。実行中に部品が World Offset を足す) |

この条件を満たさないと、部品は World Offset を外します。共有の Profile の資産は書き換えず、実行時の複製だけを変えます。

### 5. 動かして確かめる

1. 表示の Root の Position を大きく変えます(例: Z を −2000)。
2. Scene View か Game View で、物の明るさが変わらないことを確かめます。
3. Play して、Console にエラー `Omni APV space mapping is unavailable:` が出ないことを確かめます。出たときは、続く理由の文を読みます。

| 理由(英語のまま Console に出る) | 意味と直し方 |
| --- | --- |
| `An active APV space mapping is required.` | 有効な部品が無い |
| `APV worldOffset cannot represent multiple active mappings.` | 部品が 2 つ以上有効。1 つにする |
| `The APV worldOffset Volume must be active, global, full-weight, zero-blend, and at the reserved priority.` | Volume の設定が手順 4 の表と違う |
| `The APV baked-space root must belong to the display root scene.` | Baked Space Root が別の Scene の物 |
| `APV worldOffset requires matching display and baked-space basis.` | 表示の Root と焼いた場所の Root で、回転か拡大が違う。Root は動かすだけにする |
| `APV display or baked-space matrix is non-finite or singular.`、`APV worldOffset is non-finite.` | 位置や拡大に無限大・0 が入っている。Transform の値を直す |

## 設定項目

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| Baked Space Root(`OmniLightProbeSpace`) | Light Probe を焼いた空間の原点 | 空(Unity のワールド原点) | 表示の Root と同じ Scene の Transform、または空 |
| Volume の Mode、Weight、Priority、Blend Distance(APV) | World Offset を効かせる専用の Volume の条件 | 手順 4 の表のとおりに利用者が設定 | 表のとおり。ほかの値では外れる |

## 設定を変えたときの結果

- Baked Space Root を変えると、表示の位置を引き直す空間が変わります。焼いた空間と違う Root を指すと、物が焼いたのと違う場所の明るさを読みます。
- 表示の Root を平行移動すると、APV の World Offset が追従します。回転や拡大をすると、ずれを World Offset で表せず、部品は上書きを外します。
- 部品を足して Validate の状態が「正常」になれば、Light Probe の補間は焼いた空間の位置で行われます(Scene BRG で描く Mesh Renderer)。

## ほかの機能との関係

- Light Probe の補間を焼いた空間へ戻す処理は、Scene BRG で描く Mesh Renderer にだけ入っています。通常の描画(Legacy)は Unity 標準の補間のままです。Light Probe で照らす物がある Scene は、Scene BRG(Forward+)で描いてください([Scene BRG](scene-brg.md)、[Forward と Forward+](forward-and-forward-plus.md))。
- Reflection Probe を焼くときも、Omni の Scene BRG で焼いてください。
- Player のビルドの前に、約束(Requirement)のある Scene を点検します。部品が無い、または設定が約束と違うときは、ビルドが止まります([ビルド](build.md))。
- 照明の全体は [ライティング](lighting.md) を見てください。

## 注意

- Lightmap・Light Probe・Reflection Probe は、原点の近く(安全域 1 万 m の内側)に置いた配置で焼きます。焼いたあとに、表示の Root で遠い場所へ動かすのは問題ありません。
- `OmniAdaptiveProbeVolumeSpace` を有効にしてよいのは、読み込んでいる Scene 全体で 1 つだけです。
- Light Probe まわりの対応の拡張は、0.2 で行う予定です(計画であり、いまの機能ではありません)。
- 動画や Inspector の画像は、このページにまだありません。

## 関連

- [ライティング](lighting.md)
- [Scene BRG](scene-brg.md)
- [ビルド](build.md)
- [制限事項](limitations.md)
- [描画と照明の症状](../Support/Troubleshooting/rendering-and-lighting.md)
