# 配布用の束 `VersionedUrp~` の作り直し(Codex 向けのプロンプト)

この文書は、Codex に渡す依頼文です。受入テストは Codex 側で行うので、作り直しもそちらで進めます。

## 依頼文(ここから渡す)

`G:\Unity\6.6\Omni`(ブランチ `0.1.0`)で、配布用の束 `Assets/Omni/Core/VersionedUrp~`(Unity 6000.6.8f1、URP 17.6.0)を、最新の変換器で作り直してください。作業の前に `G:\AI\Skills\AI_RULES.md` と、このリポジトリの `AGENTS.md` を読み、そこに書かれた規約(日本語で報告、段階別の検証、Console のエラーと警告の確認)に従ってください。

### 目的

コミット `0451b9563` で、開発用の変換器 `Assets/Omni/Core/Editor/Manager/Hlsl/HlslForwardFamilyRewrite.cs` を直しました。直した内容は、Unlit と Baked Lit の霧の奥行きを、画素ごとに復元した物理の位置から求める、というものです。標準の URP と同じ濃さになります。しかし、配布用の束には変換器の古い写しが入っていて、この直しが入っていません。束を作り直して、配布物へ直しを入れてください。

### 分かっていること(事実)

- 束は `de5047843`(2026-11-21)で 1 回だけ入りました。加工の手順を残した記録やスクリプトは、見つかっていません。
- 束の構成は、`Compatibility/6000.6.8f1-URP17.6.0.json`、`Converter/6000.6.8f1-URP17.6.0/`(変換器の `.cs` と `manifest.json`)、`Shaders/URP/6000.6.8f1-URP17.6.0/`(生成した Shader と `manifest.json`)です。全部で約 200 ファイルあります。
- `manifest.json` は、ファイルごとのハッシュと `resolvedHash` を持ちます。`Compatibility/*.json` は、その `resolvedHash` と、`injectionSha256`(`Runtime/Sharders` の内容のハッシュ)を持ちます。手で書き換えず、道具で作ってください。
- 作る道具は `Assets/Omni/Development/Tools/Editor/ShaderManufacturing/OmniUrpProfileCandidateBuilder.cs` の `Run()` です。コマンドライン引数 `-omniUrpCandidateOutput <存在しないフォルダ>` を取り、バッチ実行の入口です。有効なプロファイル(`Assets/OmniActiveShaderConverter`)が無いことが条件です(今は無い)。
- 今の束の `Shaders` は、`Packages/com.omni.rendering/Runtime/Sharders/...` を include しています。道具の出力は、開発用の置き場(`Assets/Omni/Core/...`)を指すはずです。
- 配布物を作る `OmniDistributionPackageBuilder.CollectVersionedUrp` は、次を要求します。
  1. 束の `.shader`・`.shadergraph`・`.hlsl` に `Assets/Omni/Core/` が含まれないこと。
  2. `Runtime/Sharders` の内容のハッシュが、各 `Compatibility` の `injectionSha256` と一致すること。
  3. `Converter` と `Shaders` の `resolvedHash` が、目録と一致すること。
- `DevelopmentDocs/refactoring-designs/20261119-urp-supply-and-apply.md` の 52 行付近に、「開発配置から UPM 配置へ Shader の参照を変えた場合は、Exporter に渡す前に manifest を更新」とあります。
- 今の `Compatibility` の `converterSettings` は、道具の出力そのままの文ではなく、手で書かれた文です(「Omni Runtime の include の参照を UPM のインストール先へ向けた」)。`sourceCommit` は空です。

### 仮説(確かめてから使うこと)

今の束は、道具の出力に、次の加工をしたものです。

- `Assets/Omni/Core` を `Packages/com.omni.rendering` へ読み替える。
- 読み替えたあとで、`manifest.json` と `resolvedHash`、`injectionSha256` を再計算する。

この仮説は、まだ確かめていません。今の束と、道具の出力を比べて確かめてください。読み替えと再計算の他に差があれば、置き換えずに止めて報告してください。

### 手順

1. 候補を出す入口を用意します。`Run()` は、コマンドライン引数を読むだけです。Editor を開いたまま使えるように、`Run()` の引数を読む部分の後ろを `public static void Build(string outputPath)` へ切り出してください。`Assets/Omni/Development/Tools/Editor/ProjectAutomation/OmniOpenEditorAutomation.cs`(`smallscale-live:` の直前)に命令 `build-urp-profile-candidate:<出力先>` を足し、`Tools/Invoke-OmniOpenEditorCommand.ps1` の `$prefixes` へ登録します。バッチで出す方法のほうが簡単なら、そちらでも構いません。ただし、バッチ実行では `UNITY_MCP_DISABLE_BATCH=1` を付けてください。
2. 候補を、存在しない新しいフォルダ(例: `D:\CodexTemp\UrpBundleCandidate`)へ出します。`Assets/Radial` が古い場合は、先に `generate-radial-shaders` で作り直してください。`generate-stale-radial-shaders` は、独自の Shader 3 つ(`EarthTerrainVG`、`RadialMoonGrid`、`RadialScaledPlane`)で、前から止まります。
3. 今の束と候補を比べます。ファイルの一覧、`HlslForwardFamilyRewrite.cs` の差、include のパス、`injectionSha256`、`converterSettings`、`sourceCommit` を見ます。上の仮説のとおりか、確かめてください。
4. 仮説のとおりなら、候補に加工をして、束を置き換えます。加工は、手で行わず、再現できるスクリプトにして `Tools/` へ残してください(次に作り直すときに使えるように)。
5. 置き換えた束で、次を確かめます。
   - 束の中の `HlslForwardFamilyRewrite.cs` が、`0451b9563` の版と一致している。
   - `UrpProfileTests` と `OmniDistributionPackageBuilderTests` が通る。
   - `CollectVersionedUrp` の 3 つの要求を満たす。
   - 霧の試験 `RadialFogParityTests`(16 件)と、`HlslSidecarMaterializerTests` が、引き続き通る。
6. `DevelopmentDocs/Plans/0.1.0/UserDocumentationFindings.md` の DOC-F-006 の「残っていること」から、束の作り直しを外し、今の状態に直します。
7. 触ったファイルだけを `git add` して、コミットします。他のチャットの未コミットの変更を混ぜないでください。コミットメッセージは、平易な日本語で、件名は何をしたか、本文は「困りごと」「変更」「確認」の順に書きます。一時フォルダは、役目が終わったら消してください。

### 守ること

- メモリの使用率が 80% 以上のときは、Unity の重い処理を始めません。動作中に 90% に達したら止めて、解放します。
- 他のチャットが使っている Unity は、止めません。同じプロジェクトを二重に開かないでください。
- Console のエラーと警告は、作業のあとで必ず `Logs/Editor.log` で確かめます。今回の変更が原因か、前からあるか、Unity・環境が原因かに分けて報告してください。
- 変換器そのものを、この作業の中で直さないでください。差が見つかったら、止めて報告します。
- 無関係な修正を混ぜないでください。

### 報告に含めること

- 今の束と候補の差(読み替えと再計算だけだったか)。
- 束を置き換えたか。置き換えたなら、そのコミット。
- 実行した試験と、件数、結果。
- 残っているエラー・警告の件数と分類。
- 決められずに止まったこと。
