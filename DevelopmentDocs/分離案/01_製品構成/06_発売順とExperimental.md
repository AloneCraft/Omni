---
spec_id: OMNI-SEP-16
parent_id: OMNI-SEP-01
content_status: 提案
implementation_status: 未着手
verification_status: 未実施
---

# 初期の Omni Radial から兄弟製品 Omni Virtual へ

[Omni 分離案](../README.md)　／　上位　[製品の選び方と独立性](概要.md)

**決定**　ブランドは Omni。初回に販売する製品は **Omni Radial** 一つ。Logical と BRG を最初から同梱し、利用は任意とする。基本 Observer と切替も本体に含む。サンプルや対応旧資産が必要とする PcgWfc・Virtual Geometry・Virtual Object・仮想シャドウなどは **Experimental** として配布する。Omni Radial が成熟した段階で **Omni Virtual** を独立した兄弟製品として出す。

```mermaid
flowchart TB
  subgraph First["初回　販売製品は一つ"]
    A["Omni Radial"] --- B["対数描画・変換器・変換済み Shader"]
    A --- L["Logical　同梱・利用は任意"]
    A --- RX["Radial.Extensions　BRG・基本 Observer・切替"]
    CM["任意の Cinemachine 連携"] --> RX
    S["サンプルプロジェクト　別配布 .unitypackage"] -->|"利用する本体"| A
    S -->|"必要なサンプルだけ"| E["Experimental　PcgWfc・VG・VO・仮想シャドウ等"]
    Old["対応する旧資産の移行"] -->|"サンプル不要"| E
  end
  subgraph Later["Radial の安定後　兄弟製品"]
    Brand["Omni"] --- R["Omni Radial"]
    Brand --- V["Omni Virtual"]
    V --- Pack["製品間 Bridge を同梱"]
    Pack -->|"連携時だけ対応版を要求"| R
    V --- PCG["PcgWfc"]
    V --- G["Virtual Geometry"]
    V --- O["Virtual Object"]
    V --- VS["Virtual Shadows　独立候補"]
    V --- VT["Virtual Texture　新規候補"]
  end
  A -.->|"既存利用者とサンプルを維持"| R
  E -.->|"機能ごとに検証し Virtual へ移設"| V
```

横線は所属、実線の矢印は利用に必要な部品、点線は将来の移行を表す。Virtual の内訳・単品販売の可否は [Omni / Virtual の製品群とセット販売案](04_Virtual/概要.md) の候補。初回に Virtual という商品や購入条件を追加しない。

## 初回の利用者体験

| 利用者の操作 | 提供するもの | 利用者に求めないもの |
|---|---|---|
| Omni Radial を導入し既存のシーンを描画 | P1 の描画・変換・復元。Logical と必要な高精度部品もインストール済み | Logical の設定、既存 Transform の一括置換、Experimental の導入 |
| 後から高精度の親子を配置 | 同梱済みの L・N・LR・NR。対象を明示したときだけ高精度経路を使う | 追加購入、別エディションへの移行、追加インストール |
| 大量描画を使う | 同梱済みの BRG。[URP、外部描画、BRG の責務](../05_Radial/02_描画経路.md) で対応条件を確認し、必要な場合に使用する | 追加購入、Experimental、通常 Renderer からの一括移行 |
| 観察カメラを使う | 基本 Observer と切替は本体に同梱。Cinemachine 連携だけを Radial の任意拡張として追加できる | Experimental、専用デモ、基本操作への Cinemachine の導入 |
| 通常のサンプルを使う | 本体を導入後、Demos は別配布の `.unitypackage` から取り込む | 使わない実験機能やデモの導入 |
| 仮想化機能を使ったサンプルを選ぶ | 対応する Experimental と外部依存の一覧、導入手順、サンプル | Omni Virtual の購入、未提供の Virtual 用パッケージの取得 |

**同梱と参照を分ける。** 購入者の既定導入は P2。BRG は本体の専用 asmdef に含める。BRG を外す試験用の構成を初回の購入者に渡さない。P1 は描画の独立性を証明する内部構成。P1 と P2 を購入画面で選ばせない。技術上は R が L や N を直接参照しないため、標準入力の動作を高精度経路と切り離して検証できる。実際の接続は [Precision を必要な対象にだけ接続する](../03_境界設計/03_実行時契約/03_Precisionの任意接続.md)、収録の検査は [一つのソースから個別の UPM を出力する](../07_配布と移行/01_収録定義と製造.md)。

## Experimental の範囲

[現行の配布定義](../../../Packaging/packages.json)では `com.alonecraft.omni.experimental` が Exploration、Nature、PcgWfc、VirtualGeometry、VirtualObject と選択式のサンプルを扱う。[現行の製造処理](../../../Developer/CompanionPackageBuild.cs)は Experimental から同版の Core へ依存を張る。初回の目標では [デモ別の依存とサンプル共通資産の配布](../07_配布と移行/04_デモとSamplesの共通資産.md) の Exploration と Nature を Samples に移し、PcgWfc・VG・VO・VS を Experimental に収録する。Experimental から本体への向きを保ち、サンプル用と旧資産移行用を合わせた同版の別アーカイブとして提供する。正式サポート範囲と実験機能の範囲を README とサンプル選択画面で示す。

例えば [Void Megastructure の参照](../../../Assets/Omni/Experimental/Demos/VoidMegastructure/Runtime/Omni.PcgWfc.VirtualObject.asmdef)には Virtual Object、PcgWfc、Radial があり、[シーンの構築処理](../../../Assets/Omni/Experimental/Demos/VoidMegastructure/Runtime/VoidMegastructure.cs)は Logical も使う。この例では Logical は本体から、Virtual Object と PcgWfc は Experimental から解決する。すべてのサンプルに VG・VO を要求しない。[デモの構築処理](../../../Assets/Omni/Experimental/Demos/VoidMegastructure/Editor/VoidMegastructureAutomation.cs)は `OmniVirtualShadowsSceneSwitch` も追加している。初回は [VirtualShadows を通常 URP 向けに独立させる](04_Virtual/01_VirtualShadowsの独立.md) の仮想シャドウも Experimental から解決する。通常の影と対数深度の基本処理は本体で維持する。

**追加の操作**　サンプルの `.unitypackage` を取り込む前と旧資産の移行前に、必要な機能・Bridge・外部依存と本体に対応する版を表示する。同版がそろっていれば再導入しない。不足時は利用者の承認後に導入する。見送りや対応版の欠落では Project、manifest、lock、資産を変更しない。失敗時は [旧構成を復旧する](../07_配布と移行/02_既存資産と復旧.md)。移行だけならサンプルを入れない。

## PcgWfc の配置

**初回は `Assets/Omni/Experimental/Core/PcgWfc/`、製品化後は `Assets/Omni/Virtual/PcgWfc/` に置く。** 生成処理は複数のデモで再利用する。サンプルのシーン構築や試験を製品フォルダーに持ち込まない。

| 初回の配置案と現行の参照元 | 責務と参照先 |
|---|---|
| [PcgWfc/Core](../../../Assets/Omni/Experimental/Core/PcgWfc/Core/PcgWfc.Core.asmdef) | 生成の共通部分。Unity の Mathematics・Collections・Burst |
| [PcgWfc/Pcg](../../../Assets/Omni/Experimental/Core/PcgWfc/Pcg/PcgWfc.Pcg.asmdef) | 生成処理。PcgWfc.Core を参照 |
| [PcgWfc/Preview](../../../Assets/Omni/Experimental/Core/PcgWfc/Preview/PcgWfc.Preview.asmdef) | 表示確認。Core と Pcg を参照 |
| `Demos/VoidMegastructure/`、`Demos/VoidDebris/`（[現行の参照元](../../../Assets/Omni/Experimental/Demos/VoidDebris/Runtime/Omni.PcgWfc.Dots.asmdef)） | デモ固有の組み合わせ。生成側の三つの asmdef に Radial・Virtual Object・Entities の依存を持ち込まない |
| [Assets/Developer/Tests/Experimental/PcgWfc/](../../../Assets/Developer/Tests/Experimental/PcgWfc/PcgWfc.Tests.asmdef) | 開発用試験。配布から除外。現行の試験 asmdef には DOTS の参照もあり、生成部だけの独立性はデモを除いた導入試験で確かめる |

デモ固有の構築処理は Demos に置く。複数製品から再利用する接続を抽出するときは [アセンブリと変更するファイルの置き場](../03_境界設計/02_アセンブリ.md) の案Aに従う。PcgWfc を利用するだけで新しい Bridge は作らない。

## いつ兄弟製品を出せるか

以下は「成熟」の判定案。特定の販売日や版番号を仮定しない。

1. **Radial の安定**　同じ出荷候補で標準座標・Logical の切替、変換と復元、対応 Unity 版の更新、既存サンプルの導入と復旧が [購入者の構成で導入と出荷を判定する](../08_テスト/05_商品の受入.md) と [版別変換と差分の検証](../08_テスト/06_版別変換と影響範囲.md) を満たす。
2. **Virtual の自立**　製品化する各機能を Radial・Logical・Experimental なしの通常 Unity プロジェクトに入れ、[Virtual 製品群で共有するものと分けるもの](04_Virtual/03_共通化と組み合わせ試験.md) の単独・組み合わせ試験に合格する。Radial 連携は両方を使う場合だけ接続する。
3. **購入者の継続利用**　購入済みの本体・Experimental・サンプルを対応する同版で再取得できるようにし、旧環境を再現する。新しい Unity 版への追従は別途判断する。新製品の追加購入を移行条件にしない。旧版と新製品を同時導入する場合は [旧 Core、Experimental、Timeline を壊さない移行](../07_配布と移行/02_既存資産と復旧.md) の重複検査と移行試験を通す。
4. **公開の判断**　対象ごとに対応範囲、更新手順、復旧、サンプル、保守担当、配布条件を確認する。合格した機能から Omni Virtual に含める。未達の機能は Experimental に残し、VT の新規開発を発売条件にしない。
