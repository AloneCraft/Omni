---
id: support.troubleshooting-operation
status: draft
description: "保存したら標準に戻る、切替直後の最初の Play が止まる、Play せずにキーが効かない、検証 Hub で Unsupported が多い、の原因と直し方。"
---
# 操作と状態の症状

操作のあとの状態が思ったとおりにならない症状を扱います。

## 切替の選択と適用を区別する

変更した Scene と現在の描画方式を確かめてから、下の症状を選びます。Play 中の試し切替と、Editor で保存する設定を混ぜずに調べられます。

![切替の選択と適用を区別する](../../../Shared/Images/omni-manager-first-open.png)

## 「対数」を選んだのに、保存したら標準に戻る／Camera の設定が消える

- **症状**: 切り替えたのに、Scene を開き直すと標準に戻ります。または Play を終えると RadialCamera の設定が消えます。
- **原因**: Camera に付けた RadialCamera は Scene の変更です。保存しないで開き直す、別の Scene を開く、Player Build する、のいずれでも失われます。Material は資産なので保存されます。
- **確かめ方**: Omni Manager 上部の「RadialCameraを自動で付ける(開いたScene・Play・Build)」が入っているか見ます。
- **直し方**: 入っていれば、そのままで構いません。切替が完了すると選んだ方式を記録し、Scene を開いたとき・Play・Player Build で RadialCamera を自動で付けます。自動で付けた分は、Scene を保存しても書き出しません。保存して残したいときは、RadialCamera を手で付けて保存します。
- **標準の Unity では**: Scene の未保存の変更が開き直しで失われることは、標準と同じです。

## 切り替えた直後の最初の Play が止まる

- **症状**: 変換や Shader の変更の直後の最初の Play だけ、「BRG sidecar is stale」または「BRG sidecar is incomplete」で止まることがあります。
- **原因**: 変換直後は、複製(BRG 用 Material)の保存や取り込みが、Play の検証に間に合わないことがあります。
- **確かめ方**: Console に上の 2 つのメッセージが出ます。繰り返し止まるときは、保存済みの Hash と現在の Hash などの理由が出ます。
- **直し方**: もう一度 Play します。繰り返し止まるときは、Omni Manager の「一括描画(BRG)」タブで再生成します。Play の開始時に、Omni は編集中のうちに同じ検証を行い、通らなければ作り直します(最大 2 回)。
- **標準の Unity では**: 標準にはない、Omni 固有の仕組みです。

## Play せずにデモを開くと、キーが効かない

- **症状**: Play せずにデモを Game View で開いても、Space や ←→、L、M、F3 などのキーが効きません。Editor が背面にあると動きが止まります。
- **原因**: Unity の Game View は、Play していないとき、キー入力をゲームへ渡しません。マウスだけが届きます。Editor が背面のときは、ゲームの更新が回りません。
- **確かめ方**: Play すると効くかを試します。
- **直し方**: Play してから操作します。Editor は前面のままにします。Omni 側に特別な対処はありません。
- **標準の Unity では**: 同じです。標準の Unity の挙動です。

## 検証 Hub で「Unsupported」が多い

- **症状**: Omni の開発プロジェクトで検証 Hub を開くと、Passed より「Unsupported」が多く並びます。
- **原因**: 「Unsupported」は、選んだ Renderer や実行経路を、今の環境では確認できない状態です。不具合ではありません。Entities、Cinemachine など、任意の依存が入っていないと増えます。
- **確かめ方**: Case ごとに、確認できない理由が表示されます。
- **直し方**: 使う機能の依存だけ入れます。使わない機能の Unsupported は無視して構いません。
- **標準の Unity では**: 検証 Hub は Omni の開発プロジェクトの道具で、標準の Unity にも、配布するパッケージにもありません。

## 関連

- [トラブルシューティング](index.md)
- [Omni Manager](../../02_UserGuide/omni-manager.md)
- [一括描画のタブ](../../02_UserGuide/omni-manager-scene-brg.md)
- [検証 Hub](../../02_UserGuide/verification-hub.md)
- [不具合を報告する](report-an-issue.md)
