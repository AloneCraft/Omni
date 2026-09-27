# Phase02 再開時レビュー

対象: D:\Unity\6.6\Omni。共有AI_RULES→実AGENTSを再読し、既存review-beforeを再利用した。Assets/production/Unityに操作・変更なし。この文書だけを担当workへ保存。

## baseline一致（Fact）

正式baseline: TestResults/SpatialRefactor/Phase02-20260927/baseline/workspace.json。

| production | baseline根拠 | 現在SHA256 | 照合 |
| --- | --- | --- | --- |
| Assets/Omni/Runtime/RadialProjectionContract.cs | workspace.json:2189-2190 | 631EDC73238759BE1666C8F74F2B709F317A7A60BF8CFFE3A2FE79F2DA2B3F3F | 一致 |
| Assets/Omni/Runtime/Render/RadialGlobalRenderSystem.cs | workspace.json:2309-2310 | A62C57D5E0F90853FE3ABD49A462CDD3D2B0E3851572FFEB97E43C7236EB779C | 一致 |

Docs/SpatialRefactor/History/20260927-Phase02/stop-state.jsonもproductionMoved=false、gpuBaselinePassed=false、1242対象changed=[]を記録している。上記2つの現在hashは実ファイルから改めて採取した。

他者差分はgit statusで`.gitignore`のworking変更と`TestResults/testlog.txt`のstaged削除を確認。stage/restore等は行っていない。移行開始直前にも2ファイルhashを再照合し、GPU基準成立後にだけ適用する。

## 最小パッチ案（未適用）

以下は編集担当向けの内容draftであり、productionへ適用していない。GlobalはCRLF+LF混在のため、全体再保存を避け、baseline hashと固有anchorの一致数を検査して対象byte区間だけを変更する。

### RadialProjectionContract

型直下へ唯一の数値定義を追加する。

```csharp
        /// <summary>
        /// float32の透視投影でfar/near比の退化を避けるための保守的な上限です。
        /// 2^24付近の退化域に対し、16倍の安全余裕を持たせます。
        /// </summary>
        internal const float MaxSafeCullingFarNearRatio = 1_048_576f;
```

既存IsWellConditionedの本体を以下にする。既存Global本体の演算順、float除算、比較をそのまま移す。

```csharp
        internal static bool IsWellConditioned(float near, float far)
        {
            if (!IsPositiveFinite(near) || !IsPositiveFinite(far) || far <= near)
            {
                return false;
            }

            float ratio = far / near;
            return IsPositiveFinite(ratio) && ratio <= MaxSafeCullingFarNearRatio;
        }
```

TryConditionのconst参照だけを変更する。

```diff
-            float clampedFar = near * RadialGlobalRenderSystem.MaxSafeCullingFarNearRatio;
+            float clampedFar = near * MaxSafeCullingFarNearRatio;
```

同型のprivate IsPositiveFiniteは既存TryConditionと新predicateの両方で利用するため維持する。Camera/設定/curveやmutable状態を持ち込まない。

### RadialGlobalRenderSystem

現在5917-5919の旧所有者コメントとconstを、互換入口のaliasへ変更する。

```csharp
        // 既存の内部利用者向けの互換名です。数値契約の正本はRadialProjectionContractです。
        internal const float MaxSafeCullingFarNearRatio =
            RadialProjectionContract.MaxSafeCullingFarNearRatio;
```

既存methodのsignatureを維持し、本体を委譲にする。

```csharp
        internal static bool IsCullingPerspectiveRatioSafe(float cullNear, float cullFar)
        {
            return RadialProjectionContract.IsWellConditioned(cullNear, cullFar);
        }
```

Global:5937-5940のprivate IsPositiveFiniteは今回predicateだけが使っているため削除する。実cullingの旧method呼出(Global:6073)、clipのTryCondition呼出(Global:6223)は保持してよい。両方が同じ新契約へ到達する。

これで実行依存はGlobal→ProjectionContractとなる。旧Global窓口は残るが、ProjectionContractからGlobalのstatic field初期化/描画調停への呼出は消える。

## productionコメントの更新箇所

- ProjectionContract:20のGlobal constへのcrefを自型のconstへ変更。
- 19-26の説明で「2^20を超えると必ずm22=-1」と読める記述を、保守的上限と退化域の区別へ直す。上限直上はまだ必ずしも退化しない。値の変更や追加epsilonは不要。
- Global:5917-5918の「こちらを唯一の正本」は新aliasの説明へ置換。
- 現Global:5905-5916の古い事例・管理側固有コメントを移す必然性はない。新constには必要最小の数値理由だけを記述する。predicateが行列計算の全overflowを保証する説明へ拡大しない。

## Docs検索結果

通常DocsとHistoryの役割を分ける。検索で見つかった現在所有者記述はSpatialRefactor/State.md、NextTask.mdへ集中し、RenderingRegression.mdの「逆依存」は別のVFX製品/Verification契約なので変更対象外。

### すでにcharacterization追加と矛盾する通常State

- State.md:31「必要なcharacterizationを追加」の予定表現。12ケースは追加・実行済みなので、未実装の所有移動とは別に記録する。
- State.md:109「TryCondition直接試験の利用者は全Assets検索で見つからない」は現在のRadialProjectionContractTestsと矛盾。追加した恒久fixtureとその保証範囲に更新。
- State.md:225「characterizationの追加もまだ行っておらず」は冒頭:13の12/12 PASSと矛盾。Phase01当時の話ならHistoryへ限定し、通常本文では現状へ更新。
- NextTask.md:40の「新規予定ファイル」は、初回調査時には存在しなかった事実と、現在追加済みである事実を分ける。

### 所有移動の適用/検証後に更新するもの

- State.md:3、:23、:31: production未着手/予定の状態表示。
- State.md:63-64 Mermaid: C→Gの数値逆依存辺を除き、G→Cだけを残す。
- State.md:109 契約表: pure所有先、旧Globalの委譲、直接契約fixtureを反映。
- State.md:129 逆依存一覧: 解消済みとして残すか現在表から整理。実行前に解消済みとしない。
- State.md:205,207 採用案と進捗、:230/235後続状態を結果に合わせる。
- NextTask.md:5 再開注記、:28 現在の双方向依存、:36-37移行予定を、フェーズ終了時の次タスクへ更新する。未検証のGPUを成功にしない。

History/20260927-Phase01、Phase02のExecutionTask/Resume/review-beforeは当時の記録であり、古い所有者を現在仕様に見せない限り書換不要。現在Stateから履歴と明示して参照する。

## 検証状態とscope

親報告: 移動前の既存Unity46件、恒久characterization12件PASS、Logical offline2241/GC0。今回この担当は再実行していない。GPU基準は未成立との再開依頼であり、基準前にproductionを変更していない。

適用後は同じ46+12件、Logical、限定GPU candidate比較を親の計画どおり実行し、変更前との対応をRun ID/応答/XML/hashで残す。既存review-beforeのCamera被覆・TryCondition false時の上位restore直接被覆の限界は引き続き有効。
