# Logical Near Clip 仕様

## 目的

Logical 座標の精度を保ちつつ、カメラ近傍で有限な Unity 投影と Culling を安定させる。座標変換の共通契約は [OmniUniversalInvariants](OmniUniversalInvariants.md) を参照する。

## 独立した値と責務

| 値 | 責務 |
| --- | --- |
| Logical Near | Logical カメラ空間で近傍を判定する論理条件。|
| Projection Near | Unity の Perspective／Orthographic projection に渡す近傍 clip plane。|
| Culling Near | 描画候補を除外する CPU／描画経路の近傍条件。|
| View Scale | Logical 差分をカメラ基準の有限表示値へ対応付ける倍率。|
| Log Reference Distance | Radial の距離写像で参照する正の距離。|

これらは相互に導出される場合があっても、同じ値として扱わない。Projection Near は視錐台の平面であり、カメラ中心からの放射球ではない。

## 変換順序

1. Logical の raw 座標から高精度のカメラ相対差分を求める。
2. カメラ姿勢と View Scale によってカメラ基準の表示座標へ正規化する。
3. 描画・Proxy・GPU 境界でのみ有限な Unity 値へ変換する。
4. 変換後の projection と culling が、同一 Camera の Logical Near 契約を破らないことを確認する。

近傍判定や深度再構成に必要な raw 値を、変換前に `float` の位置へ置き換えてはならない。

## Camera と復元

- Near、Projection、View Scale、Radial 参照距離は Camera／View ごとに所有する。
- View Scaleの入力はCameraに設定されたNearを使う。描画中だけ同期するhardware nearは写像の出力であり、`M = 設定Near / Logical Near` の分子へ戻さない。描画スコープ内ではCamera別の既存復元状態から設定Nearを参照し、解除後は現在の設定値を読む。
- 一時変更した Unity projection は、その Camera の元の projection へ復元する。別の Camera や別の Scene View の状態を共有しない。
- A→B→A の描画または比較表示で、A の Near と projection が B の処理で変化しないことを確認する。

## 経路上の制約

- Near の制約を満たすために `Renderer.forceRenderingOff` のような Renderer 全体の停止を近傍制御へ流用しない。描画所有者と可視性の責務を分ける。
- Shader Pass、BRG、Terrain、VFX など、同じ Near 条件を適用できることを個別に確認する。特定の経路に対する対応有無は、その経路のテストまたは validator で確認する。
- Radial／Standard、Scene View／Game View／Player の画像が似ているだけでは Near 契約の検証にならない。内部値、Culling、対象画素を分けて確認する。

## 検証

短時間の Logical projection 回帰は `Tools/Invoke-OmniOpenEditorCommand.ps1 run-logical-projection-regression-test` を使う。Scene 段階と証拠の扱いは [Verification](Verification.md) を参照する。
