# Omni Render Cache Coherency

## 範囲

この文書は Logical の正本から、Proxy、Renderer、BRG resident data などの派生描画状態を同期するキャッシュ契約を定める。座標の正本性は [OmniUniversalInvariants](../../OmniUniversalInvariants.md) を参照する。

## 正本と識別子

- Logical entity ID と authoring source が位置・姿勢・描画属性の正本である。
- Proxy、Renderer、BRG packet、GPU buffer は派生状態であり、派生値を正本へ書き戻さない。
- 論理 entity、Renderer、Camera Component Entity ID は用途の異なる識別子として保持する。相互参照は所有者を明示し、短命な instance 状態だけを同一性の根拠にしない。

## 変更検出と所有権

- 派生状態には、正本の変更を識別できる version stamp を保持する。同期は必要な領域だけを無効化・更新する。
- 更新中の状態は所有者付き lease で保護し、lease を持たない経路が同じ resident data を破棄・再利用しない。
- resident slot は slot と generation の組で識別する。slot の再利用後に古い参照が新しい内容を有効として扱わない。
- dirty 属性、逆引き、部分 upload、commit scheduler は、現行の所有者と version が一致する範囲でのみ使用する。構造変更（mesh、material、layer、所有者の変更など）は、現在の再構築経路で扱う。

## ライフサイクル

- Scene／Domain lifecycle の開始、破棄、再生成をキャッシュの明示的な境界として扱う。
- backend generation と culling sequence の不一致は、前世代の packet を有効として描画しない。
- 同じ View／Camera の連続処理は局所更新で収束させるが、世代・所有者・正本を確定できない状態は Fail Closed とする。

## 確認

BRG resident cache の回帰は `Tools/Invoke-OmniOpenEditorCommand.ps1 run-brg-resident-regression-tests` を利用する。可視 packet、Renderer 抑止、GPU 画像は別々に確認し、実行証拠は [Verification](../../Verification.md) の規則に従う。
