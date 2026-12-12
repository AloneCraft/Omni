---
spec_id: OMNI-SEP-73
parent_id: OMNI-SEP-07
content_status: 提案
implementation_status: 未着手
verification_status: 未実施
---

# Documentation を WebDocumentation に移す手順

[Omni 分離案](../README.md)　／　上位　[製品別の出力と利用者の移行](概要.md)

**実施時期は後日。今回は計画だけを保存する。** 現行の入口は [Documentation/README.md](../../../Documentation/README.md)。開発文書は `DevelopmentDocs/` に残す。

## W0　基準を固定する

- 並行して編集中の Web 文書・生成物・ワークフローを確認し、変更が統合された基準版と退避可能な状態を確保する。利用者の未コミット変更が残るコピーで一括移動しない。
- ルートの `Documentation/` と、配布対象の `Assets/Omni/Core/Documentation/UrpCompatibility.json`、パッケージ内 `Documentation~`、Unity の API 文書 URL を区別する。後者は変更しない。
- 旧ルートで `node Documentation/Tools/docs.mjs check` と build の結果、日英の公開 URL、ページ ID、リンク、サイトマップ、検索索引と成果物一覧を記録する。既存の失敗は先に分類する。

## W1　ルートと参照を一つの変更にまとめる

1. 移動先がないことを確認し、対象を限定して `git mv -- Documentation WebDocumentation` を行う。旧ディレクトリを複製して二つの正本を作らない。
2. [docs.yml](../../../.github/workflows/docs.yml) の paths、キャッシュキーの lock パス、npm ci、check、build、成果物の `WebDocumentation/Tools/Site/dist` をそろえる。外部の発行設定やフィルターも一覧化する。
3. `Tools/DocumentationValidator/impact.mjs` のルート除外・変更検出、`docs.manifest.yaml`、`Tools/docs.mjs`、`ApiGenerator/render.mjs` と fragments、Scaffold、`Site/stage.mjs` の相対ルート、案内、生成元表示を調べる。生成済みページと生成ブロックは手で直さない。
4. [作業規約](../../../AGENTS.md)、ルート README、[開発入口](../../../DevelopmentDocs/README.md)、PublishedSites、[利用者文書計画](../../../DevelopmentDocs/Plans/0.1.0/UserDocumentation.md)、[配布手順](../../../Packaging/README.md) とスクリプトの現役リンクを更新する。この案の移動前リンクと改名の状態も更新する。履歴に残す旧パスは当時のものと明記する。

## W2　新ルートの検査

```powershell
npm ci --prefix WebDocumentation/Tools
node WebDocumentation/Tools/docs.mjs impact --working
node WebDocumentation/Tools/docs.mjs api
node WebDocumentation/Tools/docs.mjs fragments
node WebDocumentation/Tools/docs.mjs check
node WebDocumentation/Tools/docs.mjs build
```

生成後の差を確認し、手書き本文に変更が必要なら日本語・英語をそろえて `docs.mjs stamp <id>` を実行し、再検査する。移動だけで翻訳済み扱いにしない。旧プレフィックスの混入、変更検出の見落とし、リンク切れ、新旧ツリーの二重公開を検出する。公開先 `/ja/omni/docs/` と `/en/omni/docs/`、検索と日英切替の導線は維持する。

**戻し方**　発行前に差が説明できなければ改名だけの変更とその参照更新を一緒に戻し、旧コマンドで再検査する。製品の移動と同じ変更に含めない。
