# URPシェーダーの供給と描画適用

## 背景と目的

標準URP用のシェーダーを検証済みの配布資産から供給する。既存の確認画面、Materialの復元台帳、GUIDを引き継ぐ。版別Converterの依存境界は [VersionedConverterIsolation](../Plans/0.2.0/VersionedConverterIsolation.md) を参照する。版別データの名前と差分の継承には、今回決まった Unity完全版・URP版の組を使う。

## 現状の観察

Materialの準備済み計画が生成許可を保持するため、適用直前の再照合が生成器を再び呼べる。SSAOとScreen Space Shadowsの導入も、生成と設定への接続を同じ入口で行う。シーン切替にはVFXとTerrain植生の準備があり、Managerの再フォーカスやPlayerビルドにも別の生成経路がある。

## 移行

1. Phase 1で保全したGitの状態、`Assets/Radial`、GUID台帳、Material復元台帳を復旧の基準にする。
2. Materialの準備入口に生成を限定する。適用時は計画に記録した元Shaderと変換後Shaderの依存ハッシュを確認し、既存出力から参照と台帳を再照合する。依存が変わった場合は初回書込み前に中止する。準備時に行ったFullscreenのパッチ解析は繰り返さない。共有シェーダーの導入処理は出力の準備と既存出力への接続に分ける。Legacyの入口では従来どおり準備と接続を順に行う。
3. 版別データと供給方式が用意できた段階で、同梱方式のManager、ビルド準備、共有シェーダー、VFXとTerrain植生を既存出力だけを使う経路につなぐ。未準備の独自Shaderが残る場合は対象全体を保留し、シェーダータブに案内する。
4. 同じ入力でLegacyと同梱品のコンパイル・描画・GUID・復元を比較する。合格した候補で同梱方式を既定にする。

## 検証

Materialの準備と適用の間で生成済みシェーダーを失わせ、適用から生成器が呼ばれず、Shader参照と台帳が変わらないことを確認する。既存の往復・Undo・描画比較を同梱方式の切替時にも実行する。

## 配布データと候補判定

配布データのルートの下に `Converter/<profileId>/manifest.json`、`Shaders/URP/<profileId>/manifest.json`、`Compatibility/<profileId>.json` を置く。完全版のManifestは `mode: full` と `parent: null`、差分は `mode: delta` と親ID・親の完成版ハッシュを持つ。各層の `overrides` は相対パスとファイルSHA-256、`deletes` は削除する相対パスを記録する。

完成版の `resolvedHash` は、ファイルを相対パスの序数順に並べ、各項目の「UTF-8のパス、NUL、元バイト列のSHA-256の32バイト」を連結して算出する。配布元や環境の依存ハッシュには既存の `PackageContentDigest` を使い、仕様名を `package-tree-sha256-v1` とする。親ファイルが変わった場合、従来の親ハッシュを持つ子は解決を停止する。

CompatibilityはConverterとShaderのManifest参照と完成版ハッシュを固定する。自動選択は、Unity完全版とrevision、依存の版と内容、Runtime・注入HLSL・制御インターフェースが一致し、指定ケースの描画確認記録がある一件に限る。候補一覧は理由と依存内容の状態を別フィールドで返す。一覧に接続する際は、パッケージと配布データの観測結果をキャッシュし、適用前に採用候補の整合性を再確認する。

`UnityPackageObservation.TryObserveCached` は候補表示向け。Package Managerの登録からパッケージ名・版・配置元・解決済みパスを取得し、Unityの完全版とrevisionを添える。依存ハッシュはEditorセッション内で保持し、パッケージ登録の変更、Unityのインポート通知、監視中のファイルの変更通知、監視異常で再取得する。ファイル監視が使えない環境ではその都度算出する。`TryObserve` は適用直前と検証記録向け。ファイル通知の到着時刻や更新日時によらず実体を再読込し、依存が欠けている場合や読み取れない場合は理由を返す。

## 有効版の確定と復旧

有効化と復旧は `Omni.VersionedConversion` が担当する。有効なConverterのソースは開発原本と別に `Assets/OmniActiveShaderConverter/Editor` へ一組だけ置く。このアセンブリはEditor専用で、制御側へ既存インターフェースを提供する。変換済みShaderは既存の `Assets/Radial` の対応パスへ展開する。

先に非インポート領域 `ProjectSettings/Omni/UrpProfileActivation~` へ前後のファイルとSHA-256、保留状態を保存する。処理中に異なる内容が見つかったときは、利用者のファイルを保全し停止する。既存のShaderのGUIDを置き換える展開や、異なる資産が同一GUIDを持つ展開も拒否する。ShaderとConverterの両方を検査し、C#を変更した場合は成功したコンパイルとAssembly Reloadを待ってから有効版を記録する。

通常の再コンパイルで有効ConverterのMVIDが変わった場合は、記録済みConverter資産のハッシュとUnityが報告するコンパイル対象ソースの集合を照合し、両方が一致した場合にMVIDを更新する。

失敗またはEditor再起動で途中になった処理は、保存した内容から復旧する。有効版確定後の「前の版に戻す」とMaterialの復元は独立した操作とする。手動でLegacyへ復旧するときは、配布版が追加したRadial Shader、HLSL、メタデータをパスごと保持する。復旧台帳に保持を記録するため、途中の再起動でも削除対象に戻らない。ほかの版で使用中のShaderを削除する切替は保留する。既存生成物の採用は内容とGUIDの一致を確認する。

コンパイル不能で Editor 内の復旧を開始できなければ、対象の Editor を閉じ、開発リポジトリから `dotnet run --project Developer/Omni.Developer.Cli.csproj -- urp recover --project <プロジェクト>` を実行する。`--plan-only` を付けると、復元・削除するパスを確認できる。この操作で Converter のソースとメタデータを復元する。再起動後の制御アセンブリが Shader の参照を確認して残りを戻し、有効版を確定する。

## 実プロファイルのローカル試験

隔離Editorで `Omni.Development.ShaderManufacturing.OmniUrpProfileCandidateBuilder.Run` に `-omniUrpCandidateOutput <新規フォルダー>` を渡す。標準URPのShader、Shader Graph、Terrain閉包と共有リソースを既存の製造経路で生成し、生成済みShaderとそのRadial側の依存、既存の `.meta` を記録する。版別ConverterにはShaderLab/HLSLとShader Graphの変換ソースを含める。開発環境の候補フォルダーは `ProjectSettings/Omni/UrpProfileCandidates~` に置く。

シェーダータブの候補一覧は確認操作で読み込み、プルダウンに順位の理由を表示する。選択をプロジェクト別に記録し、環境か候補内容が変わった場合は再選択を求める。「選択したプロファイルを有効化」でのみ展開に進み、実描画未検証の候補には一度確認を出す。確認後、環境とハッシュを再照合する。同じ内容の有効化を繰り返した場合は、復旧先を上書きしない。現在の版から「前のプロファイルに戻す」で復旧できる。有効プロファイルが所有する標準Shaderは、生成器から既存の資産を返す。

ローカル候補は実描画の検証記録を持たず、正式配布物へ収録する前に、パッケージ配置でのinclude、クリーン導入、既存プロジェクト、実描画を確認する。Unity由来のShader・HLSLの配布時は、元パッケージの著作権、Unity Companion Licenseおよび該当する第三者通知を反映する。

配布用の候補を生成するときは `-omniUrpCandidateForDistribution` を追加する。生成器は Shader、Shader Graph、HLSL の Core 参照を UPM 配置に変えてから manifest のハッシュを計算する。展開先の変換器 asmdef は、生成時の Unity 完全版と URP 版が両方一致した場合にだけ Editor でコンパイルされる。候補には解決済み URP、Core RP、URP Config、Shader Graph の実体ハッシュが入る。実機での検証記録は、UPM 配置の候補を検証してから付ける。

Core Exporter は `Assets/Omni/Core/VersionedUrp~` を `package/VersionedUrp~` に収録する。ハッシュ照合のため、このフォルダの本文と展開用 `.meta` はバイト列を保持する。Exporterは解決済みのConverter・Shaderハッシュと現在のRuntimeハッシュが一致することを確認し、開発配置を参照するShaderの収録を拒否する。

配布用の再生成で同じ展開先を使う Shader には、既存配布プロファイルの GUID を適用してから manifest を確定する。今回のインポート設定は維持する。配布プロファイル間で GUID が食い違う場合や、変更前の GUID を別の生成ファイルが参照している場合は生成を停止する。

Virtual Shadows・Face Plane・Depth HistoryのCore内HLSL参照は、開発配置とUPM配置の両方で解決できる相対パスで記述する。Face Planeの最近点比較の6つの生成HLSL参照は、UPM用の書き出し時に `6000.6.8f1-URP17.6.0` の同梱データを指す。Exporterは参照先がベースラインのmanifestに含まれることを確認する。これによりプロファイルの有効化がCoreの初回取り込みの前提にならない。
