# Experimental を別パッケージ(com.omni.rendering.experimental)として配る

## 背景

- 利用者に配るのは Core と Experimental である(2026-11-25 の指示)。Experimental は、対数レンダリングを効果的に見せるための仕組みと、それを使ったデモを指す。正式な製品には搭載せず、正式にはサポートしない。将来、一部だけを製品に取り込むことがある。
- `DevelopmentDocs/refactoring-designs/20261124-experimental-layout.md` で置き場所は決まった(`Experimental/Core`、`Experimental/Demos`、`Experimental/Development`)。配布の経路は「別作業」として残っていた。
- Asset Store は、1 つの商品に複数の UPM パッケージを入れられる。依存を持てるのも複数パッケージの商品だけである(Unity の公式文書、2026-11-25 に確認)。ただし UPM 形式の有料公開はベータ版で、有料で出せるかは出品者の管理画面でしか分からない。出せない場合は従来の `.unitypackage` になり、本設計の収録範囲は変わらない。

## 現状の観察

- `Packaging/packages.json` は、`core`(sourceRoot `Assets/Omni/Core`)、`samples`(Quick Start)、`demoSample`、`demo` を定義している。Experimental を収める定義はない。
- `demoSample.supportRoots` は `Assets/Omni/Experimental/Exploration/Core` を指す。移動前の古い場所で、今は `Experimental/Core/Exploration` である。
- 本体(`Assets/Omni/Core`)のアセンブリから Experimental への参照は 0 件。
- 公開デモ(`Assets/Omni/Demos`)は Experimental に依存する。VirtualGeometry は Moon、EarthToMoon、SolarSystem、CosmicScale、Earth の全部が使う。Streaming、VirtualObject、ProceduralTree、Exploration も一部が使う。
- `Experimental/Core` は約 4 MB。必要なパッケージは本体と同じ(URP、Burst、Collections、VFX Graph)。Entities と Unity Physics を要するのは `Demos/VoidDebris`、Entities と Entities Graphics を要するのは `Demos/Dots` だけ。
- 置き場所を決め打ちで書いたファイルが、`Experimental/Core/Nature`(5)、`Core/VirtualGeometry`(1)、`Demos/Dots`(2)、`Demos/VoidDebris`(1)、`Demos/VoidMegastructure`(1)、`Development/Tests`(1)にある。デモ側にも 5 ファイルある。
- VirtualGeometry は meshoptimizer の DLL(`Editor/Mesh/Plugins/VirtualGeometryMeshOptimizer.dll`)を含む。`Third-Party Notices` に記載がない(VG の README にだけある)。
- `build_packages.py` は、`core_target` で `Assets/Omni/Core` からの相対パスをパッケージ内のパスにし、`omni_pkg.rewrite_paths` で本文の `Assets/Omni/Core` と `Assets/Omni/Demos` を配布先のパスへ読み替える。`validate_packages.py` が GUID の重複、asmdef の参照、`#if OMNI_DEVELOPMENT` の外のメニューを検査する。

## 過去設計から引き継ぐ仕様

- `20261124-experimental-layout.md`: `Experimental/Core` は Package Manager から配る。デモは UPM パッケージまたは Samples として提供する。`Development` は配らない。製品化時は `Experimental/` を外した相対パスへ統合する(同名の資産は内容と GUID を確認してから)。PcgWfc の生成基盤は Omni に依存せず取り出せる構成を保つ。
- `20261124-core-asset-ownership.md`: シェーダー名と GUID は維持し、配布検査を新しいパスに合わせる。

## 目的

1. `com.omni.rendering.experimental` を作る。本体と同じ版で配る。署名は本体だけ(2026-11-29 決定。Experimental は署名しない)。
2. 本体の買い手が、本体だけで使える状態を保つ(本体は Experimental に依存しない)。
3. 公開デモが、本体と Experimental を入れた既存のプロジェクトで動く。
4. Asset Store には、本体・Experimental・Quick Start を 1 つの商品(複数パッケージ)として出せる形にする。
5. 一部を製品に取り込むとき、フォルダを本体へ移すだけで済む構造を保つ。

## 非目的

- Experimental の機能の変更、API の整理、正式サポートへの格上げ。
- デモの素材の再配布の確認(別の配布作業)。
- Asset Store への実際の登録と、出品者の管理画面での形式の確認。
- WFC など未実装の機能の追加。

## 提案設計

### パッケージの構成

| パッケージ | 名前 | 中身 | ライセンス |
| --- | --- | --- | --- |
| 本体 | `com.omni.rendering` | `Assets/Omni/Core`(今のまま) | 商用(本体と同じ) |
| Experimental | `com.omni.rendering.experimental` | `Assets/Omni/Experimental/Core` を直下へ。`Samples~` に VoidMegastructure、VoidDebris、Dots | 商用(本体と同じ)。「正式サポート外」を README と説明書に明記 |
| Quick Start | `com.omni.rendering.samples` | 今のまま | 商用 |
| デモ | `com.omni.rendering.demo-samples`、デモの zip | `Assets/Omni/Demos`。`com.omni.rendering` と `com.omni.rendering.experimental` に依存 | 非商用(今のまま) |

- Experimental は `com.omni.rendering`(同じ版)に依存し、Burst、Collections、VFX Graph などを依存に宣言する。Entities、Unity Physics、Entities Graphics は依存に入れない。
- `supportRoots`(Exploration の同梱)は廃止する。デモのパッケージと zip は Experimental に依存する。

### デモのうち DOTS を使うもの(VoidDebris、Dots)

- Samples の asmdef が Entities を参照するため、Entities が無いプロジェクトでは参照を解決できない。`versionDefines` と `defineConstraints` で、`com.unity.entities`(VoidDebris は `com.unity.physics` も)が入っているときだけコンパイルされるようにする。
- VoidDebris は VoidMegastructure の部品と Material に依存する。両方を同じ Samples に入れる。

### 書き出しの変更(`Packaging/`)

1. `packages.json`: `experimental` の項目を足す(名前、ルート `Assets/Omni/Experimental/Core`、サンプルの一覧、依存、ライセンス)。`demoSample.supportRoots` を消し、`demoSample` と `demo` の依存に追加する。
2. `omni_pkg.py`: `rewrite_paths` に、`Assets/Omni/Experimental/Core` → `Packages/com.omni.rendering.experimental`、`Assets/Omni/Experimental/Demos/<名前>` → サンプルの取り込み先、を足す。
3. `build_packages.py`: `build_experimental` を足す(`build_core` と `build_samples` を手本に、`all` に含める)。`build_installable_demo` の `supportRoots` の処理は消す。
4. `validate_packages.py`: Experimental の検査を足す。GUID が本体と重ならないこと、asmdef の参照が解決できること(本体と Unity 標準のほか、本体の asmdef を許す)、開発用メニューが `OMNI_DEVELOPMENT` の外に無いこと、`Development` が入っていないこと。
5. `publish_accepted_release.py`、`.github/workflows/release.yml`: 配布物の一覧に追加する。
6. `OmniDistributionPackageBuilder`(Unity Editor の書き出し・署名): 通常の配布で署名するのは本体だけ(2026-11-29 決定)。開発用には Experimental を個別に署名する明示コマンドもある。

### 決め打ちのパスの修正

- 決め打ちのファイルは、書き出し時の読み替えだけに頼らず、まず実際のパスを調べる。`Assets/Omni/Experimental/...` の文字列が C# の定数や `AssetDatabase.LoadAssetAtPath` に入っている所は、パッケージ内のパス(`Packages/com.omni.rendering.experimental/...`)でも動くように、Editor 側ではスクリプトの場所から引く形へ直す候補とする(個別に確認して合意する)。
- compute shader と HLSL の include は、パッケージ内では `Packages/...` から読む必要がある。VirtualGeometry の README に書かれた決め打ち(`Assets/Omni/Experimental/Core/VirtualGeometry/...`)が、読み替えで通るかを実測する。

### 文書

- `Core/Documentation/ExperimentalFeatures.md` と `README.md`: 取り込み方(本体の次に Experimental を入れる)と、Samples タブからの取り込みを足す。
- `Third-Party Notices` に meshoptimizer を足す。
- `Packaging/DEMO-LICENSE.md` は変えない。Experimental は本体の商用ライセンスのままだが、`LICENSE.md` の対象に `com.omni.rendering.experimental` を足す。

## 影響範囲

- `Packaging/*.py`、`packages.json`、`.github/workflows/release.yml`、`Distribution/README.md`、`DevelopmentDocs/CoreAcceptance.md`(受入の手順に Experimental を足す)。
- `Assets/Omni/Experimental` の asmdef(`versionDefines`、`defineConstraints`)、決め打ちパスのファイル約 15 件。
- 利用者側: 本体の後に Experimental を入れる 1 手順が増える。本体だけの利用者には影響しない。

## 移行手順

1. 設計への合意(この文書)。
2. `packages.json` と `build_packages.py` の変更。Experimental の tgz だけを作って、中身の一覧(GUID、asmdef、Samples~)を確かめる。
3. `validate_packages.py` の検査。ネガティブ(開発用メニュー、重複 GUID、解決できない asmdef)を試す。
4. 決め打ちのパスの修正と、include の読み替えの実測。
5. 空の隔離プロジェクトへ、本体、Experimental、Quick Start、デモを入れる。コンパイルエラー 0 件、各 Scene の読み込み、Entities が無い場合と有る場合の両方を確かめる。
6. 受入(`CoreAcceptance.md` の手順に従う)。
7. 文書とライセンス表記の更新。

## テスト計画

- 書き出し: 同じ入力で同じ tgz が出る(決定的)こと。GUID は本体、Quick Start、Experimental、デモの間で重ならない。
- 検査: 解決できない asmdef、開発用メニュー、`Development` の混入を、検査が止める。
- 導入: 空のプロジェクトで、本体のみ(コンパイル 0 エラー、Experimental の型は無い)、本体 + Experimental(VG、VO、PcgWfc、ProceduralTree、Exploration、Streaming のコンパイル)、+ Entities / Physics(VoidDebris、Dots のコンパイル)の 3 段階。
- 実行: VirtualGeometry の地形(Moon)、VoidMegastructure、VoidDebris を、導入したプロジェクトで開いて描く(描画の確認と Console のエラーと警告の確認)。
- 既存の配布テスト(`OmniDistributionPackageBuilderTests`、`validate_demo_sample.py`)が通ること。

## リスクと対策

- **パッケージ内のパスで compute shader や include が見つからない。** 決め打ちが 10 件以上ある。実測で洗い出し、通らないものは、スクリプトの場所から引くか、読み替えを足す。
- **Samples の asmdef が Entities の有無で壊れる。** `versionDefines` で守り、Entities 無しの導入を必ず試す。Unity 6 の Package Manager で Samples が 2 重に表示されたという利用者の報告がある(未確認、公式の情報ではない)。導入の実測で確かめる。
- **有料の UPM 形式が使えない。** その場合は `.unitypackage` に本体と Experimental の両方のフォルダを入れる。収録の範囲は変わらない。
- **署名は本体だけ。** Experimental は署名しない(2026-11-29 決定)。受入済みの署名済みの本体は変えない(本体の SHA-256 を変えない)。
- **meshoptimizer の再配布条件。** ライセンスを確認し、表記を足してから出す。確認できないうちは Experimental の配布を止める。

## 未決事項

- [ ] 決め打ちのパスは、書き出し時の読み替えで済ませるか、スクリプトの場所から引く形に直すか(実測のあとで決める)。
- [ ] Experimental の版は本体と同じ版にそろえるか(この設計では同じ版)。
- [ ] Asset Store の出品者の管理画面で、UPM 形式で有料の商品が出せるか(利用者が確かめる)。
- [ ] meshoptimizer のライセンスの確認。暫定として MIT の表記を `Experimental/Core/VirtualGeometry/Third-Party Notices.md` に置いた(本体の Third-Party Notices は、受入済みの本体の SHA-256 を変えないため触らない)。DLL の版と著作権の年は未確認。

## 合意状態

- 2026-11-25: 利用者が「別パッケージで進める」と回答。ライセンスは本体と同じ商用で合意。
- 2026-11-25: 利用者が「実装を始める」と回答(設計に合意)。
- 実装の進み(2026-11-25): `packages.json` の `experimental`、`omni_pkg.py`、`build_packages.py`(`build_experimental`)、`validate_packages.py` の検査、VoidDebris・Dots の asmdef の守り(`versionDefines` / `defineConstraints`)まで済み。Experimental の tgz は同じ入力で同じ内容になることを確認した。その後(同日): 本体の配置の追従(`Radial/Diagnostics`→`RadialDiagnostics`、空の `Resources` を除く、`SolarSystem/Editor/Development` を `excludeFolders` で除外)、`all` の書き出しと `validate_packages.py` の合格(Experimental 461 件、デモ zip 約 633 MB)、Python の試験 63 件の合格、`publish_accepted_release.py` / `release_notes.py` / `make_validation_project.py` への追加まで済み。その後(2026-11-29): 空のプロジェクトで3段階(本体のみ、本体+Experimental+Samples、+Entities/Physics/Entities Graphics)のコンパイルと4つのデモ Scene の読み込みを確認(エラー・警告 0、Play での描画は未確認)、取り込み手順の文書、meshoptimizer 表記(v1.1、2016-2026)まで済み。Unity 側の署名は本体だけのまま変えない(決定)。未了: LICENSE.md の対象に Experimental を足すか(本体の再受入が要るため保留)。
