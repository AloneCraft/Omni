# よくある疑問と既知の挙動

「不具合かもしれない」と感じやすい挙動を、見え方から引けるようにまとめました。各項目は次の順に書いています。

- **症状**: 画面や Console で何が起きるか。
- **原因**: なぜそうなるか。
- **標準の Unity では**: Omni を使わない URP でも同じか、Omni 固有か。
- **Omni の対応**: Omni が何をしているか。
- **あなたがすること**: 直す、避ける、または気にしなくてよい理由。

標準の Unity でも同じ挙動のものは、Omni 側では直しません。そのため、回避の方法を書いています。

## 目次

描画・照明
1. [Forward のとき、点光源・スポットライトとその影が当たらない](#1-forward-のとき点光源スポットライトとその影が当たらない)
2. [Deferred／Deferred+ の Renderer を使うとビルドが止まる](#2-deferreddeferred-の-renderer-を使うとビルドが止まる)
3. [表示の Root を移すと、Light Probe の照明が標準と違う](#3-表示の-root-を移すとlight-probe-の照明が標準と違う)
4. [とても大きな 1 枚の面が、近くの物体を覆う](#4-とても大きな-1-枚の面が近くの物体を覆う)
5. [木星・土星級の巨大な球が、角ばって見える](#5-木星土星級の巨大な球が角ばって見える)

表示されない・変わらない
6. [デモを開いたのに、何も映らない](#6-デモを開いたのに何も映らない)
7. [変換できない Material が、黄色と黒の斜線に赤い X で出る](#7-変換できない-material-が黄色と黒の斜線に赤い-x-で出る)
8. [SpeedTree が一括描画（Scene BRG）に載らない](#8-speedtree-が一括描画scene-brgに載らない)
9. [Material を変えたのに、見た目が変わらない](#9-material-を変えたのに見た目が変わらない)

操作・状態
10. [「対数」を選んだのに、保存したら標準に戻る／Camera の設定が消える](#10-対数を選んだのに保存したら標準に戻るcamera-の設定が消える)
11. [切り替えた直後の最初の Play が止まる](#11-切り替えた直後の最初の-play-が止まる)
12. [Play せずにデモを開くと、キーが効かない](#12-play-せずにデモを開くとキーが効かない)
13. [検証 Hub で「Unsupported」が多い](#13-検証-hub-でunsupportedが多い)

環境・対象外
14. [対応していないプラットフォームでビルドが止まる](#14-対応していないプラットフォームでビルドが止まる)
15. [2D（Sprite など）が対数にならない](#15-2dsprite-などが対数にならない)
16. [DOTS／Entities Graphics を使うと切替が止まる](#16-dotsentities-graphics-を使うと切替が止まる)

---

## 描画・照明

### 1. Forward のとき、点光源・スポットライトとその影が当たらない

- **症状**: Renderer を URP の Forward にすると、点光源とスポットライト、およびその影が、一括描画（BatchRendererGroup）の物体に当たりません。メインの平行光（とその影）だけ当たります。デモでは、Omni が一括描画を止めて通常の描画へ戻すため、HUD や Omni Manager に説明が出ます。
- **原因**: Forward は、点光源やスポットライトを「物体ごとのライト一覧」でシェーダーへ渡します。BatchRendererGroup で描く物体には、この一覧がありません（Unity の DOTS instancing は一覧の数を常に 0 にします）。Forward+ は、画面を区切って光を割り当てる方式なので、一覧が要りません。
- **標準の Unity では**: **同じです。Omni 固有ではありません。** Omni を通さない素の BatchRendererGroup で標準の URP/Lit を描いて、確かめました（検証 Scene `Verification/Fixtures/Lighting/ForwardLightingPaths.unity`、Unity 6000.6.4f1、URP 17.6）。通常の Renderer を 1 とした光の寄与の比は、次のとおりです。

  | Renderer | メインライト | 点光源 | スポットライト |
  | --- | --- | --- | --- |
  | Forward | 0.95（当たる） | 0.00（当たらない） | 0.00（当たらない） |
  | Forward+ | 0.95（当たる） | 0.97（当たる） | 0.93（当たる） |

  影も同じで、Forward では点光源とスポットライトの影が出ず、Forward+ では出ます。Unity 自身も、GPU Resident Drawer（同じ BatchRendererGroup を使う機能）は、Forward+（と Deferred+）の Renderer でだけ動くとしています。
- **Omni の対応**: Forward のカメラがあるあいだは、Scene BRG を止めて、通常の Renderer（Legacy）で描きます。通常の描画では点光源・スポットライトとその影が当たるので、間違った照明は出しません。ただし、通常の描画は反射と Light Probe の選び方が標準とずれることがあります。
- **あなたがすること**: 一括描画の速さと全部の光が欲しいときは、URP の Renderer の Rendering Path を **Forward+** にしてください。Forward のままでよいときは、何もしなくて構いません。

### 2. Deferred／Deferred+ の Renderer を使うとビルドが止まる

- **症状**: RadialCamera を含む Scene の Player Build が、Deferred または Deferred+ の Renderer を理由に止まります。使っていない品質レベルの Renderer が原因でも止まります。
- **原因**: URP は、Deferred の Renderer が 1 つでもあると、使っていなくても全 Shader に GBuffer の Pass を入れ、variant を増やします。Omni の 0.1 は、Forward と Forward+ だけに対応します。
- **標準の Unity では**: Deferred 自体は標準でも使えます。使えないのは、Omni の対数描画との組み合わせです。
- **Omni の対応**: 理由を示してビルドを止めます（Fail Closed）。
- **あなたがすること**: ビルド対象の品質レベルが参照する URP 資産の Renderer を、Forward か Forward+ にしてください。

### 3. 表示の Root を移すと、Light Probe の照明が標準と違う

- **症状**: 表示用の Root を、Light Probe を焼いた位置から移動した Scene で、Light Probe で照らす物体の明るさが、標準と変わります。
- **原因**: Light Probe の補間を、焼成した空間の位置へ戻す処理は、Scene BRG で描く MeshRenderer にだけ入っています。通常の描画（Legacy）は、Unity 標準の補間のままです。
- **標準の Unity では**: 標準では、そもそも Root を動かす使い方をしないため、起きません。Omni 固有です。
- **Omni の対応**: Scene BRG の経路では、焼成した空間の位置で補間します。表示 Root を移動する Scene では、Player Build の前に、Root と焼成空間の対応を検査して、合わなければ止めます。Light Probe まわりの対応の拡張は、ver0.2 で行う予定です。
- **あなたがすること**: Light Probe で照らす物体がある Scene では、Scene BRG（Forward+）で描いてください。Reflection Probe を焼くときも、Omni の Scene BRG で焼いてください。
- **ベイクする場所**: Lightmap・Light Probe・Reflection Probe は、原点の近く（安全域 1 万 m の内側）に置いた配置で焼いてください。Unity のベイクは Unity の Transform（float）の位置で計算するので、原点から遠い場所で焼くと位置が丸まり、光の位置や影がずれます。焼いた後に表示用の Root で遠い場所へ動かすのは問題ありません（上の焼成空間の対応で補間します）。

### 4. とても大きな 1 枚の面が、近くの物体を覆う

- **症状**: Unity 標準の Plane を 50 倍にした床のような、とても大きな面が、近くの物体や台を覆います。何も映らなくなることもあります。
- **原因**: 三角形 1 つが、写像が大きく曲がる範囲（論理距離で約 1/M より先）にまたがると、頂点ごとの写像では、被覆と深度が崩れます。
- **標準の Unity では**: 標準では起きません。Omni（Radial）固有です。
- **Omni の対応**: 検証 Scene `Fixtures/Depth/D04_HugeFloorLimit` で、分割数による違いを調べられます。既知の制約として扱っています。
- **あなたがすること**: 大きな面は、細かく分割して作ってください（ある Scene の床で、200×200 に分けると、標準と同じ絵になりました）。
- **とても長い物の限界**: DX12 の Scene BRG では、奥行きを面と視線の交点から作り、面までの距離を Mesh の座標で測ります。小さな Mesh を Logical の倍率で伸ばした柱は、長さ 10²¹ m まで正しく描けます。次の物は崩れます（検証 Scene `Fixtures/Depth/D06_FacePlanePrecisionLimit`、2026-11-13 に Edit Mode で確認）。
  - 長さ 10²⁴ m 以上の柱（細い線になる、または描かれない）。
  - 頂点を Mesh の原点から 10⁸ m 以上ずらした Mesh（float の刻みで太さが潰れる）。原点から遠い位置は Mesh に焼き込まず、Logical の位置で置いてください。
  - 長さ 10⁹ m 以上の柱を傾けたもの（近づくと被覆が壊れ、画面の広い範囲を覆う）。頂点の位置が float なので、遠い頂点を結ぶ辺の位置が「長さ × 約 6×10⁻⁸」だけずれます。長く傾いた物は分割してください。

### 5. 木星・土星級の巨大な球が、角ばって見える

- **症状**: 木星や土星級の巨大な球に近づくと、球が箱のように角ばって見えます。
- **原因**: 圧縮の、遠近方向と横方向の倍率の比が、距離で大きく変わります。頂点ごとにワープする方式では、これを数学的に避けられません。
- **標準の Unity では**: 標準では起きません。Omni 固有です。
- **Omni の対応**: 修正していません。形を保つ別の方式は、独立した球どうしの間隔がずれるため、間隔の正確さを優先して採用していません。
- **あなたがすること**: 確立した回避策はありません。既知の限界として受け入れてください。

---

## 表示されない・変わらない

### 6. デモを開いたのに、何も映らない

- **症状**: デモの Scene を開くと、Game View や Play で、何も映りません。
- **原因**: デモは標準レンダリングの状態で配布しています。Scene には RadialCamera が有効なまま保存してあり、Material が標準のままだと、Logical Transform の下の物体は Radial の画面に表示されません（安全のため、非対応の Material を持つ物体を隠します）。
- **標準の Unity では**: 標準にはない、Omni 固有の挙動です。
- **Omni の対応**: Scene を開くと、Scene View に案内を出します。
- **あなたがすること**: Scene View の Omni Overlay から Omni Manager を開きます。「対数レンダリング」を選び、「変更内容を確認」から「対数レンダリングを適用」を押すと、マテリアルが対数版に切り替わります。「標準レンダリング」も同じ手順で適用できます。

### 7. 変換できない Material が、黄色と黒の斜線に赤い X で出る

- **症状**: Manager に「変換エラー・診断表示中」と出て、一部の Material が黄色と黒の斜線に赤い X で描かれます。マゼンタではありません。
- **原因**: 変換の対応表にない Shader は、似た Shader へ推測で置き換えません。誤った見た目を出さないためです。
- **標準の Unity では**: マゼンタは、Unity が Shader を見つけられないときの表示で、別のものです。斜線の表示は、Omni の診断用です。
- **Omni の対応**: 専用の診断 Material に置き換えて、どの Material がなぜ変換できないかを Manager に出します。自動では巻き戻しません。
- **あなたがすること**: 「標準レンダリング」で戻せます。直すときは、[ShaderとMaterialの運用](ShaderAndMaterialWorkflow.md)と[自作Shaderを対数描画に対応させるガイド](CustomShaderGuide.md)を見てください。TextMesh Pro の特別な Shader（Overlay、Bitmap など。既定の 3D の文字は自動で替わります）や、`SetTexture` などで色を作る固定機能の Shader は変換できません。TMP_SDF-URP Lit／Unlit の Shader Graph を使うか、代わりの Shader を登録してください。

### 8. SpeedTree が一括描画（Scene BRG）に載らない

- **症状**: SpeedTree の見た目は正常ですが、一括描画ではなく、通常の描画になります。
- **原因**: URP の SpeedTree の Shader は、Material の値の置き場が SRP Batcher の規則から外れており、BatchRendererGroup が描画を拒否します。
- **標準の Unity では**: SRP Batcher に対応しないことは、標準でも同じです。
- **Omni の対応**: Shader 名で判定して、SpeedTree は Scene BRG から外し、通常の Radial の描画で描きます。
- **あなたがすること**: 何もしなくて構いません。大量に置いたときの負荷だけ、気にしてください。

### 9. Material を変えたのに、見た目が変わらない

- **症状**: Material の値を書き換えたのに、画面が変わりません。スクリプトで `sharedMaterial` を差し替えても、反映されません。
- **原因**: Scene BRG は、元の Material ごとに複製（BRG用Material）を作って描きます。保存されていない変更は、複製に反映されません。Renderer の Material をスクリプトで差し替えたことも、検知しません。
- **標準の Unity では**: 標準の Renderer では起きません。Scene BRG の仕組みによる、Omni 固有の挙動です。
- **Omni の対応**: Omni Manager の「Scene BRG」タブに、「ロード済みSceneのBRG用Materialを再確認・再生成」のボタンがあります。
- **あなたがすること**: 値を変えたら、そのボタンを押してください。スクリプトで差し替えたときは、`RadialSceneBatchRendererService.RequestRebuild()` を呼んでください。Material のプロパティを書き換えるだけなら、不要です。

---

## 操作・状態

### 10. 「対数」を選んだのに、保存したら標準に戻る／Camera の設定が消える

- **症状**: 切り替えたのに、Scene を開き直すと標準に戻る、または Play を終えると RadialCamera の設定が消えます。
- **原因**: Camera に付けた RadialCamera は、Scene の変更です。保存しないで開き直す、別の Scene を開く、Player Build する、のいずれでも失われます。Material は資産なので、保存されます。
- **標準の Unity では**: Scene の未保存の変更が、開き直しで失われることは標準と同じです。
- **Omni の対応**: 切替が完了すると、選んだ方式を記録し、Scene を開いたとき・Play・Player Build で、RadialCamera を自動で付けます。自動で付けた分は、Scene を保存しても書き出しません。
- **あなたがすること**: Manager 上部の「RadialCameraを自動で付ける」が入っていれば、そのままで構いません。保存して残したいときは、RadialCamera を手で付けて保存してください。

### 11. 切り替えた直後の最初の Play が止まる

- **症状**: 変換や Shader の変更の直後の最初の Play だけ、「BRG sidecar is stale」または「BRG sidecar is incomplete」で止まることがあります。
- **原因**: 変換直後は、複製（BRG用Material）の保存や取り込みが、Play の検証に間に合わないことがあるためです。
- **標準の Unity では**: 標準にはない、Omni 固有の仕組みです。
- **Omni の対応**: Play の開始時に、編集中のうちに同じ検証を行い、通らなければ作り直します（最大 2 回）。それでも通らなければ、理由（保存済みの Hash、現在の Hash など）を出して止まります。
- **あなたがすること**: もう一度 Play してください。繰り返し止まるときは、Omni Manager の「Scene BRG」タブで再生成してください。

### 12. Play せずにデモを開くと、キーが効かない

- **症状**: Play せずにデモを Game View で開いても、Space や ←→、L、M、F3 などのキーが効きません。Editor が背面にあると、動きが止まります。
- **原因**: Unity の Game View は、Play していないとき、キー入力をゲームへ渡しません。マウスだけが届きます。Editor が背面のときは、ゲームの更新が回りません。
- **標準の Unity では**: 同じです。標準の Unity の挙動です。
- **Omni の対応**: 特別な対処はありません。
- **あなたがすること**: Play してから操作してください。Editor は前面のままにしてください。

### 13. 検証 Hub で「Unsupported」が多い

- **症状**: 検証 Hub を開くと、Passed より「Unsupported」が多く並びます。
- **原因**: 「Unsupported」は、選んだ Renderer や実行経路を、今の環境では確認できない状態です。不具合ではありません。Entities、VFX Graph、Cinemachine など、任意の依存が入っていないと増えます。
- **標準の Unity では**: Hub は Omni の検証の道具で、標準にはありません。
- **Omni の対応**: 確認できない理由を、Case ごとに表示します。
- **あなたがすること**: 使う機能の依存だけ入れてください。使わない機能の Unsupported は、無視して構いません。詳しくは[Verification README](../../../Developer/Verification/Core/README.md)を見てください。

---

## 環境・対象外

### 14. 対応していないプラットフォームでビルドが止まる

- **症状**: Android、iOS、WebGL 2、OpenGL ES 3.0、macOS の OpenGL を含む設定で、RadialCamera を含む Scene のビルドが止まります。
- **原因**: Radial の Shader は、Shader Model 4.5（OpenGL ES 3.1 相当）を必要とします。
- **標準の Unity では**: 標準の URP は、これらの環境でも動きます。Omni の対数描画の制約です。
- **Omni の対応**: ビルドの開始時に、理由を示して止めます。
- **あなたがすること**: 対応の一覧は、[README](README.md)の「ビルド対象（0.1）」を見てください。Web は WebGPU だけを使い、Auto Graphics API を外して、WebGL 2 を一覧から外してください。

### 15. 2D（Sprite など）が対数にならない

- **症状**: Sprite や Mesh2D などの 2D 描画に、対数のワープが掛かりません。RadialCamera が有効な間、`Omni.Logical.Transform` の下にある 2D の Renderer は、そのカメラだけ非表示になります。
- **原因**: 0.1 では、2D の Shader と Renderer2D は、対数への変換の対象外です。
- **標準の Unity では**: 標準の 2D は、普通に動きます。
- **Omni の対応**: 2D の Material は変換も診断表示もせず、標準のまま残します（Omni Manager では「変換不要・対象外」）。
- **あなたがすること**: 遠い位置の 2D は、RadialCamera の無い別のカメラで RenderTexture に描き、メインカメラで合成してください。手順は[ShaderとMaterialの運用](ShaderAndMaterialWorkflow.md)の 2D の節にあります。

### 16. DOTS／Entities Graphics を使うと切替が止まる

- **症状**: SubScene や Entities Graphics の描画があると、対数への切替が、理由を示して止まります。
- **原因**: Omni 0.1 は、DOTS／Entities Graphics の描画を、対数の対象にしません。
- **標準の Unity では**: 標準の DOTS／Entities Graphics は、普通に使えます。
- **Omni の対応**: Camera・Material・VFX に触れる前に止めます。
- **あなたがすること**: DOTS の物体は、別の Scene に分けるか、0.1 の対象外として扱ってください。
