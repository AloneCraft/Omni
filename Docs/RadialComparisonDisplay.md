# Radial 比較表示

## 目的と範囲

比較表示は Scene View において Standard と Radial の見え方を比較するための表示状態である。Game View と Player の描画状態、Scene の保存データ、Selection の有無を変更しない。

操作は [SceneViewRadialOverlay](../Assets/Omni/Documentation/SceneViewRadialOverlay.md)、入力と状態所有は [SceneViewNavigation](SceneViewNavigation.md) を参照する。

## 対象契約

- 比較対象集合は Legacy Renderer、BRG、Terrain を含む各対応描画経路から構成する。
- 表示、Picking、Hover、Outline、Shadow、カメラ単位の抑止は同じ対象集合と所有者情報を使う。見えている対象だけを別の規則で選択・非表示にしない。
- Standard と Radial の切替は Scene View ごとの状態であり、別の Scene View、Game View、Player へ波及しない。
- 比較中に選択対象が変わっても、比較状態は Selection に依存して再構成しない。

## None の表示契約

- Standard=None は変形前の比較対象を描画しない。
- Radial=None は変形後の比較対象を描画しない。
- Standard=None、Radial=None、対応点を結ぶ=OFF の組み合わせでは比較対象はゼロ件である。背景、グリッド、カメラ／ライト等のギズモは残る。
- 比較対象の抑止は beginCameraRendering から endCameraRendering までの camera packet に閉じる。Renderer.enabled、GameObject の active、Hierarchy の目アイコン、BRG backend mode を表示切替のために変更しない。
- 両方 None でも比較入力ルーターは Scene View の左クリックを所有する。比較対象は選択せず、表示契約に含まれない通常対象だけを既存フォールバックで選択できる。

## 確認

比較表示の変更では、Legacy／BRG／Terrain の描画対象、Picking／Hover／Outline／Shadow、camera packet slot 単位の抑止、Scene View 間の隔離をそれぞれ確認する。通常表示、両方 None、復帰の GPU 画像で対象ピクセルが存在する、消える、再び存在することを検査し、背景だけの一致を合格証拠にしない。実入力と選択結果も含める。共通手順は [Verification](Verification.md) を参照する。
