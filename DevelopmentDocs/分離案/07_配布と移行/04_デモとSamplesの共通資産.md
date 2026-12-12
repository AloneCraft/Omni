---
spec_id: OMNI-SEP-74
parent_id: OMNI-SEP-07
content_status: 提案
implementation_status: 未着手
verification_status: 未実施
---

# デモ別の依存とサンプル共通資産の配布

[Omni 分離案](../README.md)　／　上位　[製品別の出力と利用者の移行](概要.md)

**配布形式**　`Assets/Omni/Demos/` はサンプルプロジェクトの開発元。配布は独立した `.unitypackage` とし、UPM へ収録しない。`Demos/Shared/` の共通資産も同じ区分に置く。サンプル側が既に導入済みの製品を参照する。実行に必要な製品・外部パッケージを確認してから取り込む。

**決定**　探索操作と地球デモ用の植物生成は使うサンプルに含める。PcgWfc・VG・VO は Experimental に残し、初回に VS を Experimental へ加える。Unity 標準の Terrain・植生・SpeedTree に対する変換機能、版別変換器、同梱する変換済み Shader は [変換器と変換済みシェーダーの版別管理](../05_Radial/04_変換器とシェーダーの版別管理.md) の Radial が引き続き提供する。

```mermaid
flowchart TB
  subgraph Samples["Demos 直下の各デモと Shared　別配布 .unitypackage"]
    Surface["SolarSystem.Surface"] --> Solar["SolarSystem.Runtime"]
    Solar --> Search["Exploration.Core"]
    Surface --> Earth["Shared / Earth"]
    EarthDemo["Earth2"] --> Earth
    Earth --> Nature["Nature / Runtime"]
    Bake["Nature / Editor"] --> Nature
    Earth --> Plants["Nature / 樹木 Shader 2 種"]
    MoonGroup["CosmicScale・EarthToMoon・Moon"] --> SharedMoon["Shared / Moon"]
    Debris["VoidDebris"] --> Mega["VoidMegastructure の Runtime"]
    VoidDemo["Void 系デモの Editor"] --> Fly["Exploration / DemoCamera"]
  end
  Solar --> Timeline["Omni.Sequencer と Unity Timeline"]
  Solar --> BRG["BRG"]
  Solar --> Input["Unity Input System"]
  Solar --> VG["VG"]
  Surface --> VG
  Surface --> Stream["VG Streaming"]
  Stream --> VG
  Earth --> VG
  Earth --> VO["VO"]
  VG -->|"初回の収録先"| Exp["Experimental"]
  VO -->|"初回の収録先"| Exp
  SharedMoon --> VG
  Mega --> VO
  Mega --> PCG["PcgWfc"]
  PCG -->|"初回の収録先"| Exp
  Debris --> PCG
  Surface --> BRG
  Earth --> BRG
  BRG --> R["Omni Radial"]
  Fly --> R
  Fly --> Input
  Plants -->|"include"| Lib["RadialInject.hlsl　Radial 側"]
  Exp --> R
```

矢印は利用する側から必要な側。移設後に確認する主な参照を示す。デモの Editor はサンプルの一部。`experimental.roots` の常時読み込む部品と区別し、本体とその部品の双方から Samples への参照を 0 件にする。

## デモ別に表示する依存と開発元

開発元は [配置図](../03_境界設計/02_アセンブリ.md) の `Assets/Omni/Demos/<デモ名>/` に統一する。下表は現行の asmdef、シーン、Prefab から確認できる主な依存。初回は全デモが Omni Radial 本体を利用する。配布前に実際の収録対象から依存を再計算する。

| デモ名 | 現行の参照根拠 | 本体に加えて案内するもの |
|---|---|---|
| QuickStart | [シーン](../../../Assets/Omni/Samples/QuickStart/QuickStart.unity) は RadialCamera と Logical.Transform を使用 | 本体同梱の Logical を利用。Experimental 不要 |
| CinemachineObserver | [RadialObserverRig.prefab](../../../Assets/Omni/Core/Runtime/Observer/Prefabs/RadialObserverRig.prefab) | 本体付属の基本 Observer に加えて Cinemachine 連携と Unity Cinemachine |
| CosmicScale | [Runtime](../../../Assets/Omni/Demos/CosmicScale/Runtime/Omni.CosmicScale.Runtime.asmdef) は VG と Shared/Moon を参照 | Experimental の VG、Timeline、Cinemachine など |
| Earth2 | [Runtime](../../../Assets/Omni/Demos/Earth2/Runtime/Omni.Earth2.Runtime.asmdef) は VG と Shared/Earth を参照 | Experimental の VG・VO、VFX Graph、デモ共通の Nature など |
| EarthToMoon、Moon | [EarthToMoon](../../../Assets/Omni/Demos/EarthToMoon/Runtime/Omni.EarthToMoon.Runtime.asmdef) と [Moon](../../../Assets/Omni/Demos/Moon/Runtime/Omni.Moon.Runtime.asmdef) は VG・Streaming を参照 | Experimental の VG、Streaming、Timeline など |
| SolarSystem | 下表の Runtime、Surface、Shared/Earth | Experimental の VG、Surface 経由の VO、Streaming、Timeline など |
| VoidMegastructure | [Runtime](../../../Assets/Omni/Experimental/Demos/VoidMegastructure/Runtime/Omni.PcgWfc.VirtualObject.asmdef) は VO と PcgWfc を参照 | Experimental の VO・PcgWfc、構築時に使う仮想シャドウと接続、DemoCamera |
| VoidDebris | [Runtime](../../../Assets/Omni/Experimental/Demos/VoidDebris/Runtime/Omni.PcgWfc.Dots.asmdef) は VoidMegastructure の Runtime も使用 | PcgWfc、間接参照の VO、Entities、Physics、DemoCamera など。もう一方のシーンを強制しない |
| Dots | [Runtime](../../../Assets/Omni/Experimental/Demos/Dots/Runtime/Omni.DotsRadial.Sample.asmdef) と [Editor](../../../Assets/Omni/Experimental/Demos/Dots/Editor/Omni.DotsRadial.Sample.Editor.asmdef) に VG・VO・PcgWfc の直接参照なし | Entities・Entities Graphics など。旧配置を理由に Experimental を要求しない。非導入での実機確認を行う |

各デモの取込前に、対応する本体の版、使う同梱機能、追加する Experimental の機能・Bridge、外部パッケージ、共通資産、導入済みと不足の差分を表示する。Runtime・Editor 両方の asmdef、シーンや Prefab の GUID、Shader include、構築時に追加する型をたどる。表示と実際の依存が違う場合は出荷を止める。利用者が見送った場合はプロジェクトを変更しない。

### 移設時の対応

- 大型デモ 5 系統は現在の位置を維持する。`Experimental/Demos/` の VoidMegastructure・VoidDebris・Dots は各フォルダーを `Demos/` 直下に移す。共有する実装だけを抽出する場合は asmdef の参照と GUID を維持し、同一ファイルの二重収録を防ぐ。
- `Samples/QuickStart/` は Material と説明を含めて `Demos/QuickStart/` に移す。生成処理の保存先も変更する。`Core/Runtime/Observer/Prefabs/RadialObserverRig.prefab` は `Demos/CinemachineObserver/` に移し、Observer の実装は製品側に残す。ここでの各パスは `Assets/Omni/` 起点。
- 既存の `Demos/Materials/` などは GUID とパスで利用元を調べ、共有なら `Demos/Shared/`、専用なら該当デモに置く。利用元不明の資産は自動削除しない。旧版から取り込んだサンプルと同じ GUID の資産があれば、パス・内容・利用者の編集を照合してから移行する。競合時は上書きせず、復旧可能な状態で止める。

## Exploration と Nature の現行の根拠と移設先案

現行の [配布定義](../../../Packaging/packages.json)は両方を `Assets/Omni/Experimental/Core/` から収録する。以下の移設先は `Assets/Omni/Demos/Shared/` からの相対パス。

| 移設先 | 移す内容と検査対象 |
|---|---|
| `Exploration/Core/` | [Omni.Exploration.Core](../../../Assets/Omni/Experimental/Core/Exploration/Core/Omni.Exploration.Core.asmdef) は Engine 参照なし。天体カタログ、検索、選択履歴、移動指示、推定地表を含む。[SolarSystem Runtime](../../../Assets/Omni/Demos/SolarSystem/Runtime/Omni.SolarSystem.Runtime.asmdef) と Editor の参照を維持 |
| `Exploration/DemoCamera/` | [DemoCamera](../../../Assets/Omni/Experimental/Core/Exploration/DemoCamera/Omni.Experimental.DemoCamera.asmdef) は別 asmdef。現在は Radial.Runtime と Unity.InputSystem を参照。[Void Megastructure](../../../Assets/Omni/Experimental/Demos/VoidMegastructure/Editor/Omni.PcgWfc.VirtualObject.Editor.asmdef) と [Void Debris](../../../Assets/Omni/Experimental/Demos/VoidDebris/Editor/Omni.PcgWfc.Dots.Editor.asmdef) の Editor から到達する。分割後の参照先は実体に合わせる |
| `Nature/Runtime/` と `Nature/Editor/` | 地球デモ用の樹木・草花生成、風、遠景表示と Prefab ベイク。[Runtime](../../../Assets/Omni/Experimental/Core/Nature/Runtime/Omni.ProceduralTree.Runtime.asmdef) に他の Omni asmdef への直接参照はない。[Editor](../../../Assets/Omni/Experimental/Core/Nature/Editor/Omni.ProceduralTree.Editor.asmdef) と [Shared/Earth](../../../Assets/Omni/Demos/Shared/Earth/Runtime/Omni.Earth.Runtime.asmdef) の参照を確認 |
| `Nature/Shaders/` | [ProceduralTree](../../../Assets/Omni/Experimental/Core/Nature/Shaders/ProceduralTree.shader) と [Instanced 版](../../../Assets/Omni/Experimental/Core/Nature/Shaders/ProceduralTreeInstanced.shader) は [RadialInject.hlsl](../../../Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl) を参照。配布後の実在するパスへ解決することを全対象 Pass で確かめる |

## 移設と収録の順番

1. 対象ファイルと `.meta`、GUID・fileID、asmdef、Scene・Prefab・Material、固定パスと Shader include の対応を保存する。サンプル別に必要な共通資産を列挙する。探索データだけを使うサンプルに DemoCamera の依存を付けない。
2. 同じ変更で移設、パス更新、`experimental.roots` から両項目の削除、各サンプルへの収録を行う。旧フォルダーの複製は残さない。Void 系は `Demos/` 直下に移し、利用する DemoCamera を共通資産から収録する。デモ側が必要とする部品を Experimental 本体へ戻さない。
3. [製造 CLI](../../../Developer/CompanionPackageBuild.cs) と [Editor ビルダー](../../../Assets/Developer/Editor/ShaderManufacturing/OmniDistributionPackageBuilder.cs) で同じ収録表を使う。単独導入なら必要な共通資産をそろえる。複数導入では共通の導入先を一つにし、GUID・版・内容を照合する。不一致なら上書き前に停止する。サンプル削除時に他の利用元が参照する資産を消さない。

### SolarSystem の収録表

| 入口 | 実際にたどる参照 | 配布時の扱い |
|---|---|---|
| [SolarSystem.Runtime](../../../Assets/Omni/Demos/SolarSystem/Runtime/Omni.SolarSystem.Runtime.asmdef) | Exploration.Core、VG、Omni.Sequencer、Unity Timeline、BRG、Input System | 探索部だけとデモ全体を区別する。Timeline の実体と必要な外部パッケージも確認 |
| [SolarSystem.Surface](../../../Assets/Omni/Demos/SolarSystem/Runtime/Surface/Omni.SolarSystem.Surface.asmdef) | Runtime、Shared/Earth、VG・Streaming、BRG | Surface を含む単独導入でも地球デモ本体の導入操作は不要。Streaming の共通部も照合 |
| [Earth.Runtime](../../../Assets/Omni/Demos/Shared/Earth/Runtime/Omni.Earth.Runtime.asmdef) | VG、VO、BRG、Nature の Runtime | SolarSystem と地球デモの共通利用元を記録。必要な植物資産と Shader を解決し、ベイク用 Editor の要否を別に判定 |

図の「初回の収録先」は配布上の所属を示す。上表は取りこぼしやすい経路。収録時は asmdef・シーン・GUID・include・外部パッケージを末端までたどり、各デモの一覧と突き合わせる。

### 移設後の検証

[購入者の構成で導入と出荷を判定する](../08_テスト/05_商品の受入.md) の試験を実施する。配布後の Shader は開発元の `Assets/Omni/Core/` がない環境で調べる。失敗時は元の配置と収録表を一組で復旧し、旧版と新版を同時に読み込ませない。

## 完了条件

- 本体のみ、本体＋Experimental のどちらも Samples なしで動く。両方から Samples への asmdef、GUID、Resources、Shader include の参照は 0。全 UPM でサンプル由来のファイル、`Samples~`、`package.json` の `samples` を 0 件にする。`.unitypackage` の取込後はサンプル側からの参照を検査する。
- SolarSystem で検索・選択履歴・移動、Void 系でカメラ操作、地球デモで生成・ベイク・近景の風と遠景表示を確認する。両方の樹木 Shader で対象が実際に描画されることを Editor と Player で検証する。
- 各サンプルを単独、組み合わせ、逆順、再取り込み、片方の解除で試す。共有資産の欠落・重複・意図しない上書き・参照切れがなく、PcgWfc・VG・VO・VS を共通デモ資産へ混入させない。
- Surface 込みの SolarSystem だけを空環境に導入してコンパイルし、地表を表示する。地球デモ追加後に地球デモだけを解除し、再起動して同じ操作を行う。Earth・Nature の共有 GUID と描画が維持され、最後の利用元を外すまで共有物を削除しない。
