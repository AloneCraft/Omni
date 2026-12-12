---
spec_id: OMNI-SEP-141
parent_id: OMNI-SEP-14
content_status: 提案
implementation_status: 未着手
verification_status: 未実施
---

# VirtualShadows を通常 URP 向けに独立させる

[Omni 分離案](../../README.md)　／　上位　[Omni / Virtual の製品群とセット販売案](概要.md)

## 初回は Experimental で提供する

**決定**　初回の Omni Radial 本体から仮想シャドウを外し、必要なサンプルと同版の Experimental に含める。現行はまだ Core にある。以下は初回に向けた移設手順で、通常の URP の影と Radial 本体の深度復元は維持する。

1. 現行の Runtime、Shader、Editor のビルド補助、Renderer Data と Scene の参照、GUID・fileID を記録する。[Void Megastructure の構築処理](../../../../Assets/Omni/Experimental/Demos/VoidMegastructure/Editor/VoidMegastructureAutomation.cs) が使う SceneSwitch も対象とする。
2. 開発元を `Assets/Omni/Experimental/Core/VirtualShadows/{Runtime,Editor,Shaders}/` に分け、資産と `.meta` を対で移す。VS を使うサンプルと移行対象の旧資産でのみ該当 Renderer Feature を設定する。標準構成に参照切れの Renderer Feature や固定の include を残さない。
3. [アセンブリと変更するファイルの置き場](../../03_境界設計/02_アセンブリ.md) の案Aで対数深度の接続は `Bridges/RVS/`、VG 専用の受影が必要なら `Bridges/GVS/` に置く。初回はサンプルと対応する旧資産から両者の必要性を判定する。製品化後の RVS は Virtual に同梱する。初回から接続を分離する場合も Experimental から同版の本体への依存を許し、本体から Experimental への逆参照は許さない。
4. [一つのソースから個別の UPM を出力する](../../07_配布と移行/01_収録定義と製造.md) の収録表と [購入者の構成で導入と出荷を判定する](../../08_テスト/05_商品の受入.md) の本体・サンプル試験を更新する。旧 Renderer Data が VS に依存する場合は、移行前に対応する Experimental が必要なことを示し、準備できなければ旧資産を保持する。サンプルに必要な影を確認するまで自動的に標準の影へ差し替えない。

## 後発の独立製品に向けた分離

**決定 D20**　単独製品にも Contracts（K）を含め、VS が K の [深度規約と内容世代](../../03_境界設計/03_実行時契約/01_座標とビュー.md) を読む。対数深度の計算は RVS に限定する。初回 Experimental と P2 が同居するときも K の実体は一つ。VS → R・L・N・RVS の直接参照を作らない。

| 読み取った深度 | VS の処理 |
|---|---|
| 標準、投影一致 | 通常の URP 向け復元で仮想影を生成 |
| 対数、同じ内容世代・投影に対応する RVS あり | RVS が物理位置を復元。画面空間の影は一度だけ適用 |
| 対数で RVS なし・登録失敗・解除、または不明・不一致 | そのビューの復元不能な仮想影を止め、古い結果を使わない。対象・理由と必要な接続を示す。別の標準ビューと通常の影は維持 |

[既存の仮想シャドウマップ仕様](../../../../DevelopmentDocs/Plans/0.1.0/VirtualShadowMaps.md)では主光源の影をページ単位で管理し、画面空間の影へ出力する。一般の URP Lit が受け取れることは独立化を進める理由になる。現行の計算と Shader に残る結合は次の順に切る。

| 変更対象 | 現在の結合 | 移設と受入 |
|---|---|---|
| [Feature](../../../../Assets/Omni/Core/Runtime/Render/VirtualShadows/OmniVirtualShadowsFeature.cs)、[DynamicCaster](../../../../Assets/Omni/Core/Runtime/Render/VirtualShadows/OmniVirtualShadowDynamicCaster.cs) | Camera と動的キャスターが `Omni.Logical.RenderPose` を解決。範囲に Aabb を使用 | VS の標準供給は Camera、Transform と Renderer の物理 Bounds を使う。原点や座標系の変更を登録し、古いページを失効させる。大座標が必要なときだけ外部供給を追加 |
| [画面空間 Shader](../../../../Assets/Omni/Core/Runtime/Render/VirtualShadows/OmniVirtualShadows.shader) | `../../Sharders/RadialScreenSpaceShadows.hlsl` を直接 include。標準カメラでもコンパイル時に必要 | 標準 URP 用は通常の深度から視点相対の物理点を復元。対数投影の逆変換だけを RVS 用 Shader に移し、ビューごとに選択。式が分からない深度を通常深度とみなさない |
| [PageCache](../../../../Assets/Omni/Core/Runtime/Render/VirtualShadows/OmniVirtualShadowPageCache.cs)、[Clipmap](../../../../Assets/Omni/Core/Runtime/Render/VirtualShadows/OmniVirtualShadowClipmap.cs)、[Tiles](../../../../Assets/Omni/Core/Runtime/Render/VirtualShadows/OmniVirtualShadowTiles.cs) | 光源空間の格子、物理ページ、要求の処理 | VS の所有物。動的物体と光向きの変化で必要な領域だけを無効化する。他の Virtual 製品をロードしない |
| [受影関数](../../../../Assets/Omni/Core/Runtime/Render/VirtualShadows/OmniVirtualShadowSampling.hlsl) | 前段の深度に出ない地形は直接サンプリングする用途がある | 標準 Mesh は画面空間の影で完結。必要な VG 受影は GVS のシェーダーとして分離。G の単品に VS の include を残さない |
| [Player ビルド処理](../../../../Assets/Omni/Core/Editor/Build/OmniVirtualShadowVariantsBuildScope.cs) | 画面空間の影の Variant を残す仕組み、`Assets/Radial/VirtualShadows` の固定パス | VS の Editor に収録。通常の利用者ビルドで必要な Variant を確保し、一時変更を成功・中止・失敗の全てで復元。旧アセットの GUID と移行先を対応付ける |

## 後発製品の最小の購入者試験

1. P1、L、N、G、O、VT、開発用ビルダーがない URP プロジェクトで、床、標準 Lit の立方体、Directional Light、移動 Camera を置く。VS と付属の K だけを追加して Editor と Player で比較する。
2. 影を落とす物体を出し入れし、受け手の対象画素、影の境界、ページ要求・再利用、退避を観測する。通常のカスケード影だけで合格にしない。動的キャスターの更新、Camera 切替、解放後の残留キーワードも調べる。
3. 機能を使えない環境や主光源なしでは、非対応理由と現行の安全な挙動を確認する。RVS 未導入の対数 Camera で不正な影を生成しない。
4. P1 を後から追加しても通常の Camera は同じ影を保つ。RVS を有効にしたビューで物理位置と影が合い、GVS で地形の受影が成立することを個別に確認する。
5. [Z01〜Z06](../../実装仕様/02_最初の変更/04_M0c深度の共有.md) を実際の VS で確認する。接続解除後に古い影を再利用せず、再接続後の次の評価で正しい影が一度だけ戻る。
