# Omni — ChatGPT Projects 検討用スタートガイド

更新日: 2026-08-29  
対象スナップショット: `G:\Unity\6.5\Omni` / ブランチ `Galaxy最適化中`

## この資料の目的

このフォルダは、Unityプロジェクト全体をそのままアップロードせずに、ChatGPT Projects上でOmniの製品方針、技術設計、優先順位、品質課題を継続検討するための最小コンテキストです。

OpenAIの公式説明では、ChatGPT Projectsは参照ファイル、Project Instructions、プロジェクト内の会話を共通コンテキストとして利用します。

- 公式説明: https://help.openai.com/en/articles/10169521-projects-in-chatgpt
- 本セットは共有プロジェクトの最小ファイル上限も考慮し、5ファイルに集約しています。

## 一文で表すOmni

Omniは、Unityの通常の`float`ワールドでは安定して扱いにくい極端な距離・大きさの差を、独自のLogical座標、Radial投影、カメラ相対描画、カリング、マテリアル変換、Editor支援によって扱うためのUnity基盤です。

GalaxyとSaturnは、この基盤を使って天体規模から局所的な構造までを連続的に見せ、正しさと性能を検証するデモ兼ベンチマークです。

## このセットで検討できること

- OmniをUnity Editor拡張、ランタイムSDK、デモ製品のどれとして優先するか
- Logical座標、Radial描画、カリング、BatchRendererGroupの責務境界
- 既存URPマテリアル、Shader、Shader Graph、VFX Graphの変換戦略
- Galaxyを保護しながらSaturnへ拡張する方法
- 現在のテスト失敗、Scene View回帰、性能課題の優先順位
- 製品として必要な操作性、診断性、復旧性、配布形態

このセットだけでは、個々のC#メソッドやScene内GameObjectの完全なレビューはできません。詳細レビュー時は`03_SOURCE_AND_UPLOAD_GUIDE.md`に従い、該当するソースだけを追加してください。

## ChatGPT Projectへの設定手順

1. ChatGPTで新しいProjectを作り、可能ならMemoryを`Project-only`にします。
2. `04_PROJECT_INSTRUCTIONS.md`のコードブロック内をProject Instructionsへ貼り付けます。
3. このフォルダの5ファイルを、ファイル名順にアップロードします。
4. 最初の会話では、以下の開始プロンプトを使います。

```text
アップロードしたOmni資料を読み、まずプロジェクトの目的、現在の開発段階、
最重要の技術リスクを「確定事項・推測・未確認」に分けて要約してください。
まだ解決策は実装せず、次に決めるべき論点を優先順位順に3件提示してください。
```

## 検討時の前提

- 現在の作業ツリーには未コミット変更があります。資料は2026-08-29時点の観測であり、リリース済み仕様ではありません。
- `Docs/session-handoff-prompt.md`には重要な履歴がありますが、古い課題も残る追記型ログです。最新コードやテストより優先しません。
- 実装上の事実、設計意図、改善案を混ぜないでください。本セットではそれぞれを明示的に分離しています。
- Unity SceneやPrefabを大量にアップロードするより、論点に関係するコード、テスト、ログだけを追加する方が有効です。

## ファイル構成

| ファイル | 役割 |
| --- | --- |
| `00_START_HERE.md` | 目的、使い方、プロジェクト要約 |
| `01_ARCHITECTURE_AND_WORKFLOWS.md` | 技術構成、主要モジュール、データフロー |
| `02_CURRENT_STATUS_AND_DECISIONS.md` | 現在地、作業中変更、テスト、リスク、論点 |
| `03_SOURCE_AND_UPLOAD_GUIDE.md` | 情報源の優先順位、追加アップロード、除外対象 |
| `04_PROJECT_INSTRUCTIONS.md` | ChatGPTのProject Instructionsへ貼る指示 |

