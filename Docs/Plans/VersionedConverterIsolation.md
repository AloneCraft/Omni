# 版別変換器の独立化と選択境界

## 背景

Unity／URP の版ごとに変換器の実装をコピーし、検証済みの旧版を凍結できるようにする。未対応、依存パッケージ不足、内容不明、複数候補の環境では変換を停止し、共通 Editor で理由を表示する。手動指定も同じ検査を通す。

## 実装の境界と確認結果

共通の入力・結果・診断契約と選択部品は `Assets/Omni/Core/Editor/VersionedConversion` にあり、版別 adapter は `Assets/Omni/Core/Editor/Manager/Radial/6.6.8f1` にある。通常の Shader 生成は候補 adapter を直接使う。catalog による自動選択、版別アセンブリの独立、実環境での認定は検証計画に残る。

[選択・catalog・digest の制御結果](../VerificationArtifacts/VersionedConversion/20261108-versioned-current-controls-781/result.json)と[個別項目の原記録](../VerificationArtifacts/VersionedConversion/20261108-versioned-current-controls-781/test-output.txt)では、固定したソースと合成パッケージを用いた .NET 単独試験44件が成功した。記録には試験入力の SHA-256 を含む。Unity import、実 URP の観測、通常の変換入口と catalog の接続、正式受入はこの試験の対象外である。

単独制御はリポジトリのルートから .NET 9 を対象にできる SDK で実行する。引数にはまだ存在しないフィクスチャ用ディレクトリを渡す。

```powershell
$run = Join-Path (Get-Location).Path ("TestResults/VersionedConversion/local-" + [guid]::NewGuid().ToString("N"))
dotnet run --project Tools/VersionedConversionTests/VersionedConversionTests.csproj --artifacts-path "$run/artifacts" -- "$run/fixture"
```

adapter の回帰クラスは `Omni.Editor.Manager.Tests.VersionedShaderConverterTests`。対象だけを選ぶ場合は `run-editmode-tests:Omni.Editor.Manager.Tests.VersionedShaderConverterTests` を使う。 実 URP Lit と不正構文を入力に、旧入口と版別 adapter の変換本文・解析結果・照明と固定機能の判定・Pass 診断の表示を照合する。入れ子 include の合成入力では、変換本文に加え、空でない sidecar に必要な include が残ることを検査する。

## 提案設計

1. Unity Editor 自体と安定した基本 API だけを参照する共通の Editor 入口と診断契約を独立させる。対応組合せが０／複数、版・実体を取得不能、明示指定の不一致の場合に環境と理由を示す。共通入口から版別アセンブリへの直接参照は避け、版別側が限定された契約へ登録する。
2. 版別実装は `Assets/Omni/Core/Editor/Manager/Radial/<Unity版>/` に置く。フォルダー名には `6.0.85f2`、`6.3.28f1` のようにパッチのリリース識別子まで含める。たとえば Editor 完全版 `6000.6.6f1` に対応するフォルダー表記は `6.6.6f1` とし、この表記と完全版の対応は台帳へ明示する。各 Unity 系列について最新のバグフィックス版のフォルダーを１つだけ残す。同じ系列で更新するときは旧パッチ用フォルダーと併存させず、名前を更新して新しい版へ対応させる。旧系列の凍結と、同系列の古いパッチの同時サポートは区別する。旧パッチを残さないことは未検証の新パッチを自動的に合格扱いにする根拠にはならない。
3. 各フォルダーに独立した実装の依存閉包と別アセンブリ・名前空間・GUID、版別のテンプレート・参照データを持たせる。フォルダー名だけで適合を判定せず、完全版・実体と選択台帳を検証する。Unity のバージョン条件と各版の asmdef 自身の Version Defines／Define Constraints 等で不適合ソースを除外する。Version Defines のシンボルを別アセンブリへ共有できると仮定しない。依存パッケージ未導入時の asmdef 参照解決も、実環境で検証して方式を確定する。
4. 実行時選択は `Application.unityVersion` の完全版と Editor revision、Package Manager が解決した対象パッケージの完全版・実体・内容 fingerprint、認定済みの版別登録の一意性を照合する。未確定なら生成前に停止する。再 import／Editor 切替／パッケージ入替後は結果を再評価し、古い選択を再利用しない。Unity／URP の必要十分な fingerprint 範囲は入力閉包を調べて定める。
5. 共有を許すのは、版別ロジックを参照しない安定したデータ契約、診断表示、検証済みの選択機構などに限定する。共有部の変更が出力や挙動に影響し得る場合、旧版を不変と主張せず、各版の代表入力・出力 hash と振る舞いを再検証する。必要なパーサや計画器は版ごとに固定する。
6. 凍結台帳には独立した実装／依存の hash、Editor 完全版、URP・Graph 等の実体 hash、代表入力、生成結果、復元、実コンパイル／描画の証跡を対応付ける。未検証の行は未検証とする。候補のラベルやディレクトリ名だけを選択根拠にしない。

コンパイル条件と変換の認定条件を分ける。Unity 組み込みの `UNITY_6000_6_8` は数値部の条件であり、`f1`、Editor revision、URP の実体は変換開始時に照合する。C# の `#if` は Shader／HLSL 資産のインポートやコンパイルには適用されない。配布する版別の変換入力と、Unity がインポートまたはコンパイルする Shader 資産を区別し、対象外の版の資産がエラーを起こさないことを実際のパッケージ導入で確認する。

## 版別変換器と共通入口の契約

`IVersionedShaderConverter` は `IShaderSourceAccess` を介して論理パスの入力を読み、ファイルには書き込まない。共通入口へ返す `ShaderConversionResult` には変換本文、Pass ごとの判定と診断、固定機能の判定、未到達参照、入れ子 include の sidecar を含める。`ShaderPassDiagnostic` の文字列表現は既存の診断表示を維持する。

`VersionedConverterCatalog<T>` は候補と実装を対で登録し、解除ハンドルは対応する登録だけを取り除く。選択のたびに現環境と登録を照合し、適合する認定候補が一つのときだけ実装を返す。これは登録・選択部品の契約であり、製品の変換入口への接続や個々の候補の認定は別に確認する。

`PackageContentDigest` は、パッケージ内の全ファイルを一定の順序で走査し、相対パスと各ファイルの内容 SHA-256 を組み合わせて実体を識別する。再解析ポイントや、走査中に検出したファイルの変更・追加・削除は失敗とする。検査中にパッケージが変更されないようにする責任は呼出し元にある。

Editor revision は、指定の Editor 版と一致する完全版表示から 12 桁の16進数として読み取る。欠落、不正形式、候補との不一致では選択できない。変換器 ID を明示しても、この環境照合を通過した候補と一致する場合だけ選択できる。

## リリース時の検証状況の公開

配布物のリリースノートに、対応を表明する環境と、案内対象に含める未認定の環境を表で記載する。行の単位は Unity Editor の完全版と解決済み URP の版の組み合わせとし、使用する変換器 ID または代表フォルダー、実施した試験範囲、判定、確認日、証跡を示す。証跡には配布候補の SHA-256、Run ID、Editor revision、依存パッケージの内容 fingerprint を対応付ける。

判定は「受入合格」「一部検証」「失敗」「未試験」を区別する。Editor だけを確認した場合は、Player など未実行の範囲も明記する。同じ変換器を複数の Editor パッチで使う場合も、環境ごとに判定を示す。対応表にないパッチは認定対象外と案内し、同じ Unity 系列、URP の表示バージョン、代表フォルダー名から合格範囲を広げない。
