# 版別変換器の独立化と選択境界

## 背景

Unity／URP の版ごとに変換器の実装をコピーし、検証済みの旧版を凍結できるようにする。未対応、依存パッケージ不足、内容不明、複数候補の環境では変換を停止し、共通 Editor で理由を表示する。手動指定も同じ検査を通す。

## 現状の観察

- `Assets/Omni/Core/Converter/Omni.Converter.asmdef` と `Editor/Manager/Omni.Manager.asmdef` は版制約を持たず、共通 HLSL rewrite の中に URP 17.6／17.7 の分岐がある。
- 現在の候補は `Assets/Omni/Core/Editor/Manager/Radial/6.6.8f1` に配置している。同系列の最新パッチだけを残す方針に従い、移行途中の `6.6.6f1` から、４ソース・４ `.meta` とフォルダー `.meta` の内容を保持して移した（[移動結果](../../../TestResults/SampleProjects/20261106-radial-668-layout-move-01/result.json)、`2a02c382eb0249e1a1358775d0178f44`）。移動後の Manager は保存済み Unity 6000.6.8 参照で単独コンパイルに成功（`b91ef7ae4d5a4eaaa11a6d21a6d6d352`）。フォルダー名は候補の配置を示すもので、6000.6.8f1 対応の認定ではない。Unity import、版別選択と実環境受入は未実施で、`Hlsl`・`ShaderLab` や `Core/Converter` への共有依存も残る。初回の移動実行（`e01a4a370ca04bdc87d70689799545c4`）はスクリプト実行ポリシーにより開始前に失敗した。
- `OmniShaderPatcher.Patch` は `IShaderFileSystem` と `RadialPipelineProfile` を受け、`ShaderLabParser`・`ShaderLabLexer`・`HlslIncludeGraph`・`HlslIncludeResolver`・`HlslDirectiveScanner`・`HlslSpatialMappingFamilyRewrite` を呼ぶ。逆に `OmniShaderGenerator`、`OmniMaterialScanner`、`OmniShaderPipelineValidator` は patcher の内部結果型を参照する。版別アセンブリへの単純移動では参照の循環または内部型の可視性が問題になるため、先に共通契約と版別の閉包を切り分ける。
- [文字列ベースの依存候補一覧](../../../TestResults/SampleProjects/20261106-radial-static-dependency-inventory-64.json)は深さ３で119ファイルを拾ったが、コメント・同名型・文字列を含む粗い候補であり、実際の依存数や必要な移動対象の確定には使わない。
- `Converter/Guarantees/OmniVersionSupport.cs` は版範囲の外を警告するが変換を止めず、取得できないパッケージも判定から外す。完全な Editor 版を選択条件にしていない。
- `Radial.Runtime.asmdef` と変換器は URP のアセンブリを参照する。URP 未導入時に入口だけがコンパイルできる保証はない。版依存 API は using、宣言、引数、戻り値、属性、静的初期化、生成物と asmdef の参照まで調べる必要がある。
- `Tools/NativeDrawAdapters/Grass` は版別のテンプレートと source fingerprint を持ち、Editor 側に完全版・URP 実体 hash で一意に選ぶ部品がある。一方 `PlanCommand.cs` の手動 profile 指定はこの選択部品を通らず、計画器も共有される。通常 Manager の入口への接続と旧版の完全凍結は未完である。
- Main の `ProjectVersion.txt` は `6000.6.6f1`、manifest は URP と VFX Graph `17.6.0`。ローカルに別 Editor があることと、その版・依存実体の組合せが受入済みであることは別である。

## 過去設計から引き継ぐ仕様

`GrassIndirectDrawConversion.md` の source fingerprint、原本・manifest・復元、Radial と物理影／深度の契約を維持する。`ShaderConversionGuarantee.md` の内容識別と Fail Closed を維持する。これらの文書にある過去の版や合格範囲は現環境の合格を意味しない。

## 目的

凍結済み版のロジック・テンプレート・参照データ・代表出力を独立させ、実環境に一意に適合する検証済み版だけを使う。版別にコードがコンパイル対象へ入る条件と実行時に選ばれる条件を、別々に検証する。

## 非目的

未知パッチ、プレリリース、別内容の embedded／local package を版表示だけで対応済みにしない。保守対象の全組合せは未確定。実験途中のコードを凍結済みと宣言しない。Terrain・SpeedTree の進行中修正、他チャットの変更、既存データと GUID を無関係に変更しない。

## 提案設計

1. Unity Editor 自体と安定した基本 API だけを参照する共通の Editor 入口と診断契約を独立させる。対応組合せが０／複数、版・実体を取得不能、明示指定の不一致の場合に環境と理由を示す。共通入口から版別アセンブリへの直接参照は避け、版別側が限定された契約へ登録する。
2. 版別実装は `Assets/Omni/Core/Editor/Manager/Radial/<Unity版>/` に置く。フォルダー名には `6.0.85f2`、`6.3.28f1` のようにパッチのリリース識別子まで含める。たとえば Editor 完全版 `6000.6.6f1` に対応するフォルダー表記は `6.6.6f1` とし、この表記と完全版の対応は台帳へ明示する。各 Unity 系列について最新のバグフィックス版のフォルダーを１つだけ残す。同じ系列で更新するときは旧パッチ用フォルダーと併存させず、名前を更新して新しい版へ対応させる。旧系列の凍結と、同系列の古いパッチの同時サポートは区別する。旧パッチを残さないことは未検証の新パッチを自動的に合格扱いにする根拠にはならない。
3. 各フォルダーに独立した実装の依存閉包と別アセンブリ・名前空間・GUID、版別のテンプレート・参照データを持たせる。フォルダー名だけで適合を判定せず、完全版・実体と選択台帳を検証する。Unity のバージョン条件と各版の asmdef 自身の Version Defines／Define Constraints 等で不適合ソースを除外する。Version Defines のシンボルを別アセンブリへ共有できると仮定しない。依存パッケージ未導入時の asmdef 参照解決も、実環境で検証して方式を確定する。
4. 実行時選択は `Application.unityVersion` の完全版と Editor revision、Package Manager が解決した対象パッケージの完全版・実体・内容 fingerprint、認定済みの版別登録の一意性を照合する。未確定なら生成前に停止する。再 import／Editor 切替／パッケージ入替後は結果を再評価し、古い選択を再利用しない。Unity／URP の必要十分な fingerprint 範囲は入力閉包を調べて定める。
5. 共有を許すのは、版別ロジックを参照しない安定したデータ契約、診断表示、検証済みの選択機構などに限定する。共有部の変更が出力や挙動に影響し得る場合、旧版を不変と主張せず、各版の代表入力・出力 hash と振る舞いを再検証する。必要なパーサや計画器は版ごとに固定する。
6. 凍結台帳には独立した実装／依存の hash、Editor 完全版、URP・Graph 等の実体 hash、代表入力、生成結果、復元、実コンパイル／描画の証跡を対応付ける。未検証の行は未検証とする。候補のラベルやディレクトリ名だけを選択根拠にしない。

コンパイル条件と変換の認定条件を分ける。Unity 組み込みの `UNITY_6000_6_8` は数値部の条件であり、`f1`、Editor revision、URP の実体は変換開始時に照合する。C# の `#if` は Shader／HLSL 資産のインポートやコンパイルには適用されない。配布する版別の変換入力と、Unity がインポートまたはコンパイルする Shader 資産を区別し、対象外の版の資産がエラーを起こさないことを実際のパッケージ導入で確認する。

## 影響範囲

`Omni.Converter`、`Omni.Manager`、`Radial.Runtime` のコンパイル依存、Shader Graph／VFX／HLSL 変換、Build・BRG・Material の各入口、Grass 計画／生成・復元、配布 packaging、GUID／Scene 参照、関連試験と説明。版固有 API が共通コードへ漏れないことを検査する。

## 移行手順

現在の未コミット内容と並行ジョブを保全し、既存の生成入力・出力・依存を固定する。依存一覧と最小安定契約を確定し、共通案内と版別の閉じたコピーを一度の論理変更で導入する。同一系列のパッチ更新では既存フォルダーとその `.meta` を整合して移動し、古いパッチの並存・GUID 破損を防ぐ。手動・自動を含む全入口を同じ選択門へ接続し、版別 assets と manifest を配布物へ含める。既存 Scene・GUID と元資産の復元を検証する。

Unity 6.7 用は 6.6 用の版別実装を土台に、変換結果に影響する HLSL 書換え・テンプレート・参照データも固定して別系列として複製する。6.7 側に独立したアセンブリ・名前空間・GUID を割り当て、6.6 側の元の参照を維持する。6.7 でインポートとコンパイルを確認し、代表シェーダーの生成・描画・復元で必要な差分を特定してから候補を固定する。フォルダー名は対象 Editor の完全版が確定した時点で決める。`6.7.1f1` は命名例である。

着手済み: `Core/Editor/VersionedConversion` に Unity／URP の型やアセンブリを参照しない Editor 専用の候補選択部品を追加した。完全な Editor 版からリリース識別子付きフォルダーを求め、候補の認定状態、必要パッケージの版・内容 hash、候補の一意性と手動指定の一致を検査する。同一 Unity 系列で複数パッチが候補に残る場合も停止する。`Tools/VersionedConversionTests` の[18ケース](../../../TestResults/SampleProjects/20261106-versioned-selector-unit-61/result.json)は .NET 単独で合格したが、Unity アセンブリとしての import は未確認。この部品は既存の変換入口や実環境の取得処理にまだ接続しておらず、現時点の変換器選択やコンパイル境界は変わっていない。正式な認定 profile はまだ登録していない。

解決済み Package Manager 情報の観測部品と、パッケージ内のファイルパス・内容から fingerprint を作る部品を追加した。パッケージ内容の安定した共有読み取りは呼出し元の責任であり、更新中の実体を安全に採用しない。合成 package を使う選択と digest の[24ケース](../../../TestResults/SampleProjects/20261106-versioned-selector-digest-62/result.json)が .NET 単独で合格し、独立した参照値および既存 Grass digest と一致した。Unity 6000.6.6f1 の Editor 参照を使い、package／project の参照を取り除いた Roslyn 単独コンパイルも成功した。ただし Unity による import・実パッケージの観測・URP 未導入プロジェクトでの共通案内は未実行である。観測部品はまだ入口へ接続していない。

版別実装の登録を保持する汎用 catalog を追加した。登録ハンドルの解除は自分の登録だけに作用し、選択のたびに環境を照合する。空・重複・解除・依存変更を含む[30ケース](../../../TestResults/SampleProjects/20261106-versioned-catalog-63/result.json)は単独で合格し、Unity Editor 参照による package 非参照の Roslyn コンパイルも成功した。ただし、取得後の変換器参照の寿命や package の共有 lease は catalog が保証しない。実際の入口は使用時に登録と環境の有効性を維持する必要があり、Domain Reload、実版別アセンブリからの登録、Unity import は未検証である。

版別 Shader patcher と共通入口の間に、入力読み取り、変換結果、Pass 診断、固定機能の判定、未到達参照と include sidecar を渡す契約を追加した。[単独コンパイルと静的照合70](../../../TestResults/SampleProjects/20261106-shader-conversion-contract-70/result.json)で URP のアセンブリなしの Editor 参照コンパイルと、既存 patcher の11判定名との一致を確認した。既存 patcher の結果を契約へ写す `6.6.6f1/VersionedShaderConverter` と、実 URP Lit・構文不正の２ケースで従来入口と結果を比較する EditMode 試験を追加し、明示フィルターも更新した。[Roslyn 単独コンパイル71](../../../TestResults/SampleProjects/20261106-versioned-shader-adapter-71/result.json)では共通契約、Manager、追加試験のコンパイルが成功した。追加試験そのもの、Unity import、生成物の実行時同値性は未検証。adapter はまだ登録・選択・従来入口への接続をしていない。HLSL sidecar など Shader 以外の版別境界と、旧版を独立して凍結できる構成も未実装である。

[非 Unity の直接比較73](../../../TestResults/SampleProjects/20261106-versioned-adapter-pure-73/result.json)は実際の patcher・adapter と Unity 6000.6.6f1／URP 17.6.0 の Lit ソースを使い、Lit、構文不正、固定機能の３入力で本文・診断・固定機能判定等が一致した。Lit は７ Pass に注入した。２つの環境依存 helper は試験用 stub、固定機能判定の validator 関数は現行ソースからそのまま取り出した。コンパイルは `HlslSyntax.cs` の CS0649 警告３件を出した。３入力とも include sidecar が０件なので、その内容の受け渡しは検証できていない。これは Unity EditMode の２件の実行、Unity Shader コンパイル、GPU 描画、版別の独立性の合格ではない。

[直接比較74](../../../TestResults/SampleProjects/20261106-versioned-adapter-sidecar-74/result.json)では上記３入力に入れ子 include の合成入力を加えた４ケースが成功し、実際に生成された sidecar １件のパス・内容も一致した。Unity 外で環境 helper を stub 化した限定試験であり、合成 Shader は注入対象ではない。同じ正の sidecar 対照を EditMode テストに加え、[試験コード単独コンパイル75](../../../TestResults/SampleProjects/20261106-versioned-sidecar-test-75/result.json)に成功した。Unity Test Framework の実行と結果 XML は未取得。

共通の `ShaderPassDiagnostic` に従来の診断表示と同じ文字列表現を追加し、版別境界へ呼出し側を移す際に診断文が型名表示へ変わらないようにした。実 URP Lit・不正構文・固定機能・入れ子 include の[４入力の直接比較](../../../TestResults/SampleProjects/20261106-versioned-diagnostic-text-01/result.json)で、診断文を含む既存の結果と一致した（`7106627f462d46fcb44c7536f6a67552`）。Unity 外で helper を代替しており、既存の HlslSyntax に由来する CS0649 警告３件が出る。Unity EditMode、実際の変換入口への接続、版別独立性は未検証・未実装。

固定機能 Shader の判定を `6.6.6f1` 側へ移し、従来 validator は同じ判定へ委譲する。これで版別 patcher から共通 validator への逆依存を１箇所除去した。[移動前後の比較77](../../../TestResults/SampleProjects/20261106-fixed-function-boundary-after-77/comparison.json)では Lit、構文不正、固定機能、入れ子 include の４入力で出力・診断などの hash が一致し、移動後は validator の代役なしで単独コンパイルできた。Unity 上のコンパイルや EditMode は未実行であり、共有 Hlsl／ShaderLab への依存も残るため、版別アセンブリの独立を証明するものではない。

Material Scanner の Fullscreen／Blit 分類を patcher の内部結果型から共通の `ShaderConversionResult` と `ShaderPassOutcome` に移した。現在は従来の実装を移した `6.6.8f1` 候補の adapter を直接使い、版別 catalog による選択はまだ行っていない。移動前の Unity 6000.6.8 保存済み参照による Manager 単独コンパイル（`8f958594e2404828b0eecc8b6e3b32f5`）は成功。実 URP Lit、不正構文、固定機能、入れ子 include、Fullscreen fixture の５入力では、旧 patcher と adapter の本文・診断・固定機能・sidecar が一致し、Fullscreen の判定も確認した（`244d7234193744cf911fdb5c99833591`）。Unity 外の比較であり、Scanner 自体の EditMode 実行、版別選択、Unity import、実描画は未検証。

自作 Shader の判定でも、Pass 診断の評価を共通結果型へ移した。旧 patcher の結果は adapter で同じ診断へ写し、再パッチは行わない。移動後候補による５入力の直接比較（`15ff9771dc9d47d0839593deaa36198a`）と、保存済み Unity 参照での Manager／既存 Judge テストの単独コンパイル（`72c2f665f5fc41c2a5be429358800773`、`bdb843e5c8c4444b8b7aa895907cc3f8`）は成功した。比較は patch 出力の同値性であり、Judge の EditMode 実行ではない。Shader 検証・生成入口と版別 catalog の接続は引き続き未完。

Shader 生成前の URP 互換性検証本体も共通結果型を受け取るようにした。既存入口は旧 patch 結果を adapter で変換し、同じ検証へ渡す。保存済み Unity 参照で Manager と関連テストの単独コンパイルは成功した（`093f542849b74cbeac47ada4ffb17748`、`97e7e0c6d4254fa7ad2c84398783d084`）。テストに固定機能 Shader の共通結果と null 結果の検査を追加したが、Unity Test Framework での実行は未実施。入力変換、固定機能の判定、旧型互換入口はまだ版別実装に依存し、catalog 選択にも未接続である。

Shader の通常生成、生成物の更新判定、Hidden Shader の判定を共通結果型へ移した。現時点では未認定の `6.6.8f1` 候補 adapter を直接呼ぶ。製品の生成入口から取り出したコードを使う５入力の旧結果比較は、本文・診断・固定機能・sidecar が一致した（`58f5f62e63474200b41e4ecde8a95423`）。ファイル解決と製品パスは代替である。保存済み Unity 参照による Manager／関連テストの単独コンパイルも成功（`d34bb6e2defe47179a2eed6019cdf494`、`d5ee24ea03944f15acbd1872305a2324`）。Unity import、実際の生成・書込み・コンパイル、catalog 選択と正式受入は未実施であり、旧結果型のテスト／一部の入口と共有 HLSL 処理は残る。

未選択時の診断を追加し、検出した Editor 版と不足した package、期待版と実版、または実体 hash の不一致を理由へ含める。[34ケース](../../../TestResults/SampleProjects/20261106-versioned-diagnostics-66/result.json)の単独制御試験と Unity Editor 参照の Roslyn 単独コンパイルは成功した。これは共通 Editor 画面での表示や、現行の変換入口が安全停止することの証拠ではない。

版別候補と実環境の選択契約に Editor revision を追加した。完全版表示から版番号と12桁の revision を読み取り、欠落・不正・不一致なら選択せず、手動指定でも同じ検査を通す。revision 一致・不一致、表示の版不一致、欠落、再選択と既存の package 検査を含む44件の制御が成功した（`f9c60aaa1dd5427e9838a6848e77d9d4`）。保存済み Unity 6000.6.6 Editor 参照で package 非参照の単独コンパイルも成功した（`95c75b1ec25b4d5a846cfa6982d53a2a`）。別の Grass 診断 Run 751 では同じ `InternalEditorUtility.GetFullUnityVersion()` により実 Editor の `6000.6.8f1 (237b6593792b)` を観測した（[結果](../../../TestResults/SampleProjects/20261108-grass-saved-asset-751/workflow-result.json)）。これは API の出力形式の観測であり、共通の版別選択処理を実 Editor で実行した証拠や変換器の認定ではない。認定候補の登録、通常変換入口への接続、Unity import と実際の 6000.6.8f1／URP 17.6.0 の選択は未実施。

Shader の通常事前検証、独自 Shader Judge、および Terrain Shader 閉包の生成を、共通の `ShaderConversionResult` を返す生成入口へ移した。これにより対象入口が旧 `PatchResult` を直接使う経路を減らしたが、この入口は依然として `6.6.8f1` 候補を直接生成し、catalog に接続されていない。変更した３ファイルの前後 hash は [適用記録](../../../TestResults/SampleProjects/20261106-versioned-boundary-entry-01/apply-result.json) に保存した。Unity 6000.6.8f1 の保存済み参照を使う Manager 単独コンパイルは成功し、標準出力・エラー出力はいずれも空だった （BGO `a25afe9d786c437c922ff42039ae8c40`）。既存の５入力比較は変更していない変換器の同値性の証拠としてのみ参照する。変更した呼出し元の Unity EditMode 実行、実環境での生成・描画、版別の一意選択は NotRun である。

現行の選択・catalog・ハッシュ実装と試験コードを固定した単独制御は44件成功した（[結果とソース SHA](../../../TestResults/SampleProjects/20261108-versioned-current-controls-781/result.json)）。版・revision・依存・合成パッケージ内容を対象とし、Unity import、実 URP の観測、通常変換入口との接続や製品受入を示さない。最初の実行780は、保存済み設定の .NET SDK と参照パックが既に存在せずコンパイル前に失敗し、インストール済みの9.0系を使う781で再実行した。

## テスト計画

厳密な版一致、未知 patch／pre、パッケージ不足・変更、候補０／複数、手動不一致、再評価を短い制御試験で確認する。版別参照と Player に Editor が漏れないこと、URP 欠落時の共通案内を実環境で確認する。各対象 Editor と解決済み依存の実体を固定し、代表入力の生成・全必要 Pass コンパイル・元参照の復元と、旧版の出力・挙動を比較する。対象環境が使えない場合は NotRun と記録する。全 Manager／全サンプルの再実行は行わない。

6.6 と 6.7 を同梱する配布候補は、同じ SHA-256 の UPM パッケージを各対象 Editor のクリーンプロジェクトへ導入し、コンパイルされた版別アセンブリと、選択された変換器 ID・依存実体を記録する。SSAO／GTAO は URP 17.6 と 17.7 の実入力を一対にし、17.6 に 17.7 用の共有 HLSL 書換えが適用されないこと、17.7 では適用されること、6.7 側の変更後も 6.6 の代表出力と復元結果が基準と一致することを確認する。未知の Editor 版や依存実体が不一致の環境では、対象外の変換器へ切り替えず、理由を表示して生成・書き換え前に停止することを確認する。

## リリース時の検証状況の公開

配布物のリリースノートに、対応を表明する環境と、案内対象に含める未認定の環境を表で記載する。行の単位は Unity Editor の完全版と解決済み URP の版の組み合わせとし、使用する変換器 ID または代表フォルダー、実施した試験範囲、判定、確認日、証跡を示す。証跡には配布候補の SHA-256、Run ID、Editor revision、依存パッケージの内容 fingerprint を対応付ける。

判定は「受入合格」「一部検証」「失敗」「未試験」を区別する。Editor だけを確認した場合は、Player など未実行の範囲も明記する。同じ変換器を複数の Editor パッチで使う場合も、環境ごとに判定を示す。対応表にないパッチは認定対象外と案内し、同じ Unity 系列、URP の表示バージョン、代表フォルダー名から合格範囲を広げない。

## リスクと対策

asmdef の不適合参照がコンパイル前に失敗する可能性を、欠落・版切替プロジェクトで先に確かめる。GUID 重複、共有データの変更、手動 profile の迂回、差し替え資産の誤認、同じ版名で違う実体、途中失敗の復元を個別に検査する。Unity 起動によるフォーカス干渉の問題は別途解決し、非干渉を確認できない起動で合格としない。

## 未決事項

- 保守する正式な Unity／URP／Shader Graph／VFX の完全版の一覧と、それぞれの実体 fingerprint・合格証跡。
- 共通入口までコンパイル可能にするための最小の package 分離範囲。Editor 未対応・URP 欠落の実試験で決定する。
- 凍結する代表入力・出力と、共有契約の変更時に各版を再認定する方法。

## 合意状態

ユーザーは版別コピー、厳密な選択、コンパイル境界、安全停止、旧系列の凍結と実環境別の検証に加え、リリース識別子を含む `Radial/<Unity版>/` の配置、および同系列では最新パッチのフォルダーだけを残す方針を指示済み。詳細な依存閉包と未確定の対応版は現行調査に基づく提案であり、実装・受入済みではない。
