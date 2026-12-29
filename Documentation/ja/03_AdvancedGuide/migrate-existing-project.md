---
id: advanced.migrate-existing-project
status: draft
description: "既存の URP プロジェクトへ Omni を入れて、対数レンダリングへ切り替える手順。作業の前に確かめること、Built-in RP の Material の扱い、つまずきやすい点(独自シェーダー、Deferred、Transform を書く他の部品、5 レイヤー以上の Terrain)を説明する。"
---
# 既存のプロジェクトを Omni に移す

実現できる範囲: **本体だけでできる(core)**。Omni 本体の機能だけで、このページの手順を試せます。

すでにある URP のプロジェクトへ Omni を入れ、対数レンダリングへ切り替えます。標準の URP のシェーダーの対数版は、Omni が同梱しています。自作のシェーダーなどは、お使いの環境で変換します。変換できないものは、似たものへ推測で置き換えず、診断表示になります。

## 完成イメージ

既存の Scene が、対数レンダリングで表示されます。Omni Manager の切替欄で、`切り替え先` の欄が `対数レンダリング` になり、変換できなかった Material が、あれば診断表示で見つかります。

先に元の Shader 名を控え、切替後に同じ Material の行を開きます。標準に戻したときにもこの行を照合すれば、参照が戻ったことを確認できます。

![切替後の Materials タブ](../../Shared/Images/materials-tab.png)

この画像は、以前の版の画面です。今の版では、列の数と配置が違います。

## 前提

- プロジェクトが、URP を使っています。Built-in Render Pipeline のプロジェクトは、先に URP へ移す必要があります(下の「Built-in RP の Material」)。
- Unity と URP の版が、Omni の対応の範囲です。最低の Unity は `6000.7.1f1` です。開発と検証の版は、Unity `6000.7.1f1` と URP `17.7.0` です。変換の規則は URP のシェーダーのソースを書き換えるので、検証した版(URP `17.7.0`)より新しい版では、書き換えの位置が合わず、変換が止まることがあります。対応は[プラットフォームの互換性](../02_UserGuide/platforms.md)で確かめます。
- URP の Renderer の Rendering Path は、**Forward か Forward+** です。Deferred と Deferred+ は、Omni 0.1 の対象外です。
- 対象のプラットフォームが、Windows(Direct3D 12)か Web(WebGPU)です。Android、iOS、WebGL 2、OpenGL ES 3.0、macOS の OpenGL を含む設定では、ビルドが止まります。
- バージョン管理かバックアップがあります。

## 手順

### 1. 作業の前に、バックアップを取る

1. プロジェクトを、バージョン管理へ入れるか、複製します。
2. Omni は、次の場所に生成物を作ります。バージョン管理の対象にします。
   - `Assets/Radial`: 対数版の Shader など、お使いの URP から生成した物
   - `ProjectSettings/Omni/RenderingMode.json`: 選んだ描画方式の記録

Omni を更新する前にも、`Assets/Radial` を、バージョン管理かバックアップに入れます。

### 2. Renderer と環境を確かめる

1. ビルド対象の品質レベルが使う URP の資産を開き、Renderer の Rendering Path を、Forward か Forward+ にします。使っていない品質レベルの Renderer が Deferred でも、ビルドは止まります。
2. Build Settings で、対象のプラットフォームを確かめます。
3. Scene に、SubScene や Entities Graphics の描画がないことを確かめます。あると、対数への切り替えが、理由を示して止まります。

### 3. Omni を入れる

1. Package Manager の `Add package from tarball...` で、`Omni-<版>.tgz` を選びます([インストール](../01_QuickStart/install.md))。URP、Input System、Visual Effect Graph は Core の依存です。高精度座標の Timeline トラックを使う場合は同じ版の Omni Timeline 拡張も追加します。
2. Console のエラーを確かめます。

### 4. 対数レンダリングへ切り替える

1. 切り替えたい Scene を開きます。Omni Manager を開きます。
2. `切り替え先` で `対数レンダリング` を選び、`適用` を押します。
3. `マテリアル N 件を切り替え` などの内容を読みます。共有している Material と、プロジェクト共通の描画設定は、同じものを使う、ほかの Scene にも反映されます。
4. `対数レンダリングを適用` を押して、完了を待ちます。最初の適用では、同梱の対数版の取り込みと、自作のシェーダーなどの変換があるので、時間がかかります。
5. 適用の後に、Console を確かめます。

詳しい操作は[対数レンダリングへ切り替える](../01_QuickStart/switch-to-radial.md)にあります。

### 5. 診断表示の Material を探す

1. Scene View と Game View で、黄色と黒の斜線に赤い X の物を探します。変換できなかった Material です(マゼンタではありません)。
2. Omni Manager の `マテリアル` と `シェーダー` のタブで、理由を読みます。
3. 直し方は、下の「つまずきやすい点」にあります。

### 6. 位置の置き方を決める

Omni の高い精度は、`Omni/Logical Transform` を付けた物に働きます。遠い場所や、とても大きな物、とても小さな物を置くなら、Logical Transform を付けて、Logical 座標で置きます([Logical Transform](../02_UserGuide/logical-transform.md)、[大規模なワールドを作る](large-world.md))。

Logical Transform の階層には、規則があります。Logical Transform の祖先に Logical Transform があるなら、それは直接の親でなければなりません。

## Built-in RP の Material

Built-in RP のプロジェクトは、先に URP へ移します。Unity 標準の、URP への変換の機能を使います。

Omni が自動で URP へ移すのは、次の Built-in の Particle の Shader を使う、Unity 組み込みの Material だけです。`Assets/` にある Material は、同じ Shader でも対象外なので、先に Unity の変換の機能で URP へ移してください。URP の Material Upgrader に任せて、元の Material は書き換えず、Omni の管理 Material の写しに適用します。

- `Particles/Standard Unlit`
- `Particles/Standard Surface`
- `Legacy Shaders/Particles/VertexLit Blended`

ほかの Built-in の Shader(Legacy Shaders など)は、未対応のまま、診断表示になります。厳密な対応が無い組み込みの Material は、Material 名、Shader、使用箇所、理由が Omni Manager に出ます。

## つまずきやすい点

| 症状 | 原因 | 直し方 |
| --- | --- | --- |
| ビルドが、Renderer を理由に止まる | Deferred か Deferred+ の Renderer がある。使っていない品質レベルのものも含む | ビルド対象の品質レベルの Renderer を、Forward か Forward+ にする |
| 一部の Material が、黄色と黒の斜線に赤い X で出る | 変換できない Shader。似た Shader へ推測で置き換えない | 自作の Shader は[独自のシェーダーを対応させる](../04_DeveloperGuide/custom-shaders.md)を見る。TextMesh Pro の既定の文字は、自動で替わる。Overlay などの特別な文字の Shader は、変換できない。TMP_SDF-URP Lit / Unlit の Shader Graph を使うか、代わりの Shader を `OmniRadialShaderSubstitutes` に登録する |
| 切り替えが止まる。理由が「埋め込みの Material」 | Scene に埋め込まれた Material(「(Instance)」)があり、元の資産が無い | Renderer に、`Assets/` の下の Material の資産を割り当てる |
| 切り替えが止まる。SubScene や Entities Graphics がある | Omni 0.1 は、DOTS / Entities Graphics を、対数の対象にしない | DOTS の物体を別の Scene に分けるか、対象外として扱う |
| Transform を書く部品の警告が出る | Logical Transform は、Unity の Transform の唯一の書き手。Cinemachine Brain、vcam、CharacterController、kinematic でない Rigidbody は、同じ Transform を書こうとして競合する | Rigidbody を kinematic にする。CharacterController は、別の GameObject へ移す。Cinemachine や物理との同居は、[ほかのアセットと連携する](../04_DeveloperGuide/third-party-assets.md)と[物理演算と連携する](../04_DeveloperGuide/physics.md)を見る |
| 5 レイヤー以上の Terrain が、Unity の Terrain のまま表示される | Omni の Terrain の描画用の面は、基本の Pass の 4 レイヤーだけを描く。5 レイヤー以上の Terrain は、面を作らず、Unity の Terrain をそのまま表示する | レイヤーを 4 つ以下にする |
| Forward のとき、点光源とスポットライトが、一括描画の物に当たらない | Forward は、一括描画(BatchRendererGroup)に、点光源の一覧を渡せない。標準の Unity でも同じ | Rendering Path を Forward+ にする。Forward のままなら、Omni は一括描画を止めて、通常の描画へ戻す |
| 2D(Sprite など)が対数にならない | 2D の Shader と Renderer2D は、Omni 0.1 の対象外 | 遠い位置の 2D は、RadialCamera の無い別のカメラで RenderTexture に描き、メインカメラで合成する |
| Scene を開き直すと標準に戻る | RadialCamera は Scene の変更で、保存しないと失われる | Omni Manager の `RadialCameraを自動で付ける` を入れておく。保存して残すときは、手で付けて保存する |
| Material を変えたのに、見た目が変わらない | 一括描画は、元の Material ごとに複製を作って描く。保存されていない変更は、複製に反映されない | Omni Manager の `一括描画(BRG)` タブで、`開いているシーンを確かめ、必要なら一括描画用の Material を作り直す` を押す |
| 変換が、版の違いで止まる | URP のシェーダーのソースを書き換える規則が、検証した版 `17.7.0` を前提にしている | 検証した版へ合わせる。新しい版では、変換が止まることがある |

## 設定の理由

| 設定 | 値 | そうする理由 |
| --- | --- | --- |
| 標準の URP のシェーダーの対数版 | Unity と URP の版の組ごとに同梱する | 版が合わない変換結果を使わせないため。合う組が無い環境では、切り替えを始めない |
| 変換できないものは、診断表示にする | 黄黒の斜線に赤い X | 誤った見た目を出さないため。自動で元へ戻さない |
| 生成物を `Assets/Radial` に分ける | 購入したパッケージの外 | パッケージを更新しても、上書きされない |
| Deferred を対象外にする | Forward / Forward+ だけ | Omni 0.1 は、Forward と Forward+ だけに対応するため。Deferred の Renderer が 1 つでもあると、使っていなくても、URP が全 Shader に GBuffer の Pass を入れてしまう |

## 結果

- Omni Manager の切替欄で、`切り替え先` の欄が `対数レンダリング` です。変換できない Material があるときは、`対数(警告 N件)` です。
- 変換できた Scene が、対数レンダリングで表示されます。
- 標準へ戻すには、`標準レンダリング` を選んで、同じ手順で適用します。

## 注意

- 切り替えは、共有している Material と、プロジェクト共通の描画設定を変えます。ほかの Scene にも反映されます。切り替える前に、バージョン管理へ入れます。
- Logical Transform を持たない物の見え方は、このページでは確かめていません。
- 実測の性能の数値は、このページには載せていません。切り替え前後の性能は、自分の Scene で測ります([パフォーマンス](../02_UserGuide/performance.md))。
- 確かめた環境の一覧は、[対応表](../Support/Compatibility/index.md)にあります。

## 関連

- [チュートリアルの一覧と実現できる範囲](index.md)
- [対数レンダリングへ切り替える](../01_QuickStart/switch-to-radial.md)
- [Material と Shader の切り替え](../02_UserGuide/materials.md)
- [Shader の変換](../02_UserGuide/shader-conversion.md)
- [Omni Manager](../02_UserGuide/omni-manager.md)
- [制限事項](../02_UserGuide/limitations.md)
- [トラブルシューティング](../Support/Troubleshooting/index.md)
