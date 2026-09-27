# Phase02 適用後・独立最終レビュー

確認日時: 2026-09-27T05:32–05:34Z。対象: D:\Unity\6.6\Omni。
担当は production / Assets / Unity / Docs を変更せず、実ファイル・正式基準・結果 XML の読み取りと、この work 文書の作成のみ実施した。

## 判定

今回の数値契約所有移動について、修正を要する production の事実誤り・数値回帰・変更範囲逸脱は見つからなかった。式、評価順、float 型、上限、false 時の ref 保持を維持し、旧 Global 内部 API を残したまま実行依存を Global → ProjectionContract に揃えている。

これは限定変更のレビュー結果であり、全 Camera / 全 Shader / Player / Scene View 入力の総合受入を意味しない。GPU 比較・コンパイルの最終判定と証跡整理は親担当の実行結果に従う。

## 適用実体と既存資産のハッシュ

正式基準: TestResults/SpatialRefactor/Phase02-20260927/baseline/workspace.json。

| ファイル | 基準 SHA256 | 現在 SHA256 |
| --- | --- | --- |
| Assets/Omni/Runtime/RadialProjectionContract.cs | 631EDC73238759BE1666C8F74F2B709F317A7A60BF8CFFE3A2FE79F2DA2B3F3F | 5D87C6054F6C78656C07E3ED3D49492949D3FC53FA4E5FBFFB8E26C6F5630C00 |
| Assets/Omni/Runtime/Render/RadialGlobalRenderSystem.cs | A62C57D5E0F90853FE3ABD49A462CDD3D2B0E3851572FFEB97E43C7236EB779C | 96EB986B88544D7F31F3734A1763D5EC0DFC78C736AA981E9E8E41803AAA7794 |

現在ハッシュは dry-run で事前レビューした候補と一致した。

2026-09-27T05:32:11Z に基準の 1,242 エントリーを実ファイルから再 SHA256 採取した結果、変更は上記 2 ファイル、欠損 0、残り 1,240 は基準と一致した。基準集合内の既存 .meta 624、.mat 47、.prefab 15、.hlsl 13、.shader 4、.shadergraph 17、.shadersubgraph 9、.unity 1、.lighting 1 を含め、今回変更なし。この確認は保存済み基準集合に対する照合であり、全リポジトリ資産の網羅監査ではない。

恒久 characterization 本体 Assets/Development/Tests/EditMode/OmniManager/RadialProjectionContractTests.cs は draft と同じ SHA256 B92A0DF77BE2F6A4D0E7E662D118C76082E5E3B6EEC3A0F9C711B0D4D5082D05。テスト期待値を移動後に書換えて通した変更はない。

## 数値契約・副作用

- ProjectionContract:36 が唯一の数値定義 internal const float MaxSafeCullingFarNearRatio = 1_048_576f。2^20 は float で厳密に表現できる。
- Global:5918–5919 は同じ internal const 名を ProjectionContract の const に結び付けた compile-time alias。runtime static field や getter を追加していない。
- ProjectionContract:41–50 の判定は元 Global 本体と同順序。near/far の positive finite と far > near を先に検査し、float ratio = far / near を計算し、ratio の positive finite と ratio <= 上限を確認する。double 化、除算から乗算比較への変形、epsilon、Clamp、近似式の導入なし。
- ProjectionContract:57–76 の TryCondition は const の参照先以外の実行コードが基準と同じ。成功時の far 保存／near * 2^20 への縮小、失敗時の ref far 非書換えを維持している。helper IsPositiveFinite:79–82 も既存と同じ。
- Global:5924–5927 の旧 predicate は引数をそのまま渡すだけ。旧 private helper は全利用がこの predicate 内だったため削除後に残存呼出しはない。公開範囲・型・引数・戻り値は変えていない。
- 新契約は const と純粋な static method のみで、Camera、設定、イベント、キャッシュ、mutable static state、Unity API 呼出し、allocation を追加していない。XML の Unity cref / 互換警告名は実行依存ではない。
- 元の ProjectionContract → Global predicate 呼出しがなくなり、純粋契約利用時に Global の Shader.PropertyToID 等の static 初期化へ依存する構造を解消した。実際の初期化時点は runtime に依存するため「旧初期化が必ず発生していた」とは断定しない。旧 Global API 自体の利用は既存どおり Global 型を経由する。
- IsWellConditioned の保証は far/near の保守的比率であり、任意の巨大 finite near/far に対する Matrix4x4.Perspective 全中間演算の有限性ではない。更新 XML はこの保証範囲を正しく限定している。

## 呼出し側・復元経路

Global の baseline コピーとの差分は :5917 付近の 1 hunk だけであり、以下の処理は byte 内容を維持している（行番号だけ -13）。

- Global:6060 の BuildRadialCullingMatrix は旧 predicate を呼び続ける。不安全時に診断用 cullNear/cullFar を保持し、unmapFailed=true として RadialObserverCulling.BuildFailOpenCullingMatrix へ進む経路は変更なし。
- Global:6210 の UpdateClipPlaneOverride は driverActive のときだけ TryCondition を呼び、false なら RestoreClipPlaneOverride(camera) して return する。near/far の取得、Camera 状態保存・復元、projectionOverrideRequired 判定は変更なし。
- 透視/正投影、Observer/self-centered、複数 Camera、render history の新しい条件分岐や状態共有は追加されていない。
- 旧 API の既存テスト利用は NearClipCullingTests:303,309,315,321,327,330,386,444 と RadialFarClipTests:101。いずれも名を維持している。新 fixture:24 の旧 API 同値確認も維持。

既存の透視/正投影・Observer・2 Camera・復元 fixture のソース被覆と限界は review-before.md の表に記録済み。TryCondition false → 上位 RestoreClipPlaneOverride 分岐を direct fault injection で通したとする追加主張はしない。

## コメントと改行の最小性

Projection は基準差分 3 hunks、Global は 1 hunk。Projection XML の「2^20直上で必ず退化」と読める説明は、保守的上限と float 投影の極端な比率退化の区別へ修正された。TryCondition の false 説明は near/far の非正・非有限、逆順、候補不正と ref 保持に整合する。Global の「こちらが唯一の正本」は互換名と新所有者へ置換済み。

| 対象 | 基準 CRLF / lone LF / lone CR | 適用後 CRLF / lone LF / lone CR | UTF-8 BOM |
| --- | --- | --- | --- |
| Projection | 73 / 0 / 0 | 84 / 0 / 0 | 前後なし |
| Global | 6142 / 525 / 0 | 6129 / 525 / 0 | 前後なし |

対象外の LF 525 行を正規化していない。基準コピーとの byte を反映する git -c core.autocrlf=false diff --no-index でも予定 hunk 以外の差分なし。Global の数式説明など既存管理側固有コメントの移動は行っていない。

## Characterization と現在の XML

新 fixture は 5 method / 12 case。閾値期待値を production const から取らず、2^20 raw 0x49800000 と直上 raw 0x49800001（+0.125）を独立に固定している。

- 閾値は true、直上は false。旧 Global 入口にも同じ期待値。
- 安全値の bit 同一保持、閾値保持、直上／最大 finite far の縮小。
- 最小 subnormal near=2^-149 と最大 far による float 除算 overflow を拒否し、条件付け後 far=2^-129（raw 0x00100000）を確認。
- near=maxfinite/2、far=maxfinite の比2をそのまま保持し、far+near 等へ式を置換する回帰を検出。
- +0/-0/-1/quiet NaN payload/±Infinity の不正 near と far、同値／逆順で false と ref far bit 同一保持。
- 128 回 warmup 後 4,096 回反復し managed allocation 0。計測区間に NUnit、列挙、文字列生成を入れていない。

次はこの担当が結果 XML を実読した値。基準・candidate は TestResults/SpatialRefactor/Phase02-20260927 の同名サブディレクトリ。

| fixture | 基準 | candidate |
| --- | --- | --- |
| projection-contract | 12/12 Passed | 12/12 Passed |
| near-clip-culling | 8/8 Passed | 8/8 Passed |
| radial-far-clip | 9/9 Passed | 9/9 Passed |
| logical-projection | 29/29 Passed | 29/29 Passed |

双方合計58件、failed=0、skipped=0。この担当は Unity を操作・再実行していない。

## GPU 証跡の取り違え防止

成功した GPU 基準 XML/summary は baseline/projection-gpu-lit-emission（開始 2026-09-27T05:28:52Z、1 Passed）。baseline/projection-gpu は旧 Unlit 試行の Failed(Child) が残っており、成功証跡として使わない。

candidate/projection-gpu は開始 05:30:21Z、1 Passed を実読。baseline/gpu/report.json と candidate/gpu/report.json は双方 Direct3D12、320×180、capturesCompleted=true、Standard/Radial とも near-red 2916/2916・far-blue 2970/2970 陽性。保存された authored/rendered near=1、far=500 も一致している。画像・深度の比較判定自体は fixture と親担当の最終証跡が正本であり、この担当による追加 GPU 実行ではない。