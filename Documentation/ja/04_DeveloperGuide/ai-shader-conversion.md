---
id: developer.ai-shader-conversion
status: draft
description: "自作の Shader を対数描画に対応させるとき、Omni Manager から AI に変換を依頼する流れ、状態アイコンの意味、退避から戻す方法、結果を受け取ったときに確かめることを説明します。"
---
# AI にシェーダーの変換を依頼する

自作の Shader が対数描画に対応していないとき、Omni Manager から、AI(ChatGPT、Claude など)に書き換えを依頼できます。Omni が、依頼の文章を用意し、AI の返事を受け取り、**変換できるかを機械で判定します**。

**AI への依頼は、最後の手段です。** 先に、次の方法を考えてください。

- [自作 Shader の書き方の規則](custom-shaders.md)に、自分で合わせる。
- [Shader Graph](shader-graph.md) へ移す。
- 変換できない Shader の代わりに使う、URP の Shader を登録する(Create メニューの `Omni/Radial Shader Substitutes`)。

AI の出力は、Unity でコンパイルされていません。**「動く」という返事を信用せず、Omni の判定と、目で見る確認を行ってください。**

## 対象になる Shader

Omni Manager の「シェーダー」タブに、状態のアイコンが出る Shader です。

- `Assets/` の下にある、自分の `.shader` と `.shadergraph`。
- 自分で編集できるパッケージ(埋め込みパッケージ、ローカルパッケージ)の中の `.shader` と `.shadergraph`。

標準の URP の Shader、Omni が対応表で扱う Shader、`Assets/Radial` の生成物は、対象外です。

## 依頼から結果までの流れ

<iframe class="omni-interactive" src="../../Shared/Interactive/api-map/index.html?area=ai" title="AI に変換を頼む流れ" loading="lazy" height="360"></iframe>

図が表示されない場合は、[操作できる図を単独で開きます](../../Shared/Interactive/api-map/index.html?area=ai)。

1. **Shader を選ぶ。** Omni Manager の「シェーダー」タブで、対象の行を選びます。一覧上の「AI 変換依頼」または「詳細を表示」から依頼欄を開きます。「マテリアル」タブで Material を選んでいるときは、「ShadersタブでAI変換を依頼」を押すと、対象行へ移れます。
2. **状態を見る。** 欄の上に、状態の見出しと、最初に失敗した理由が出ます。
3. **プロンプトをコピーする。** 次の 2 つから選びます。

   | ボタン | 使う場面 |
   | --- | --- |
   | チャット用にコピー | AI のチャット画面へ貼る。Shader と、それが include するファイルの**全文**を、プロンプトに入れる |
   | エージェント用にコピー | ファイルを編集できる AI エージェントに任せる。ファイルは**パスだけ**を渡す。結果は `result.json` へ書かせる |

   押すと、確認の画面が出ます。プロンプトに含まれるファイル、含まれないファイル、警告が並びます。確かめて「コピー」を押すと、プロンプトがクリップボードに入ります。このとき、依頼が記録され、対象のファイルが**退避**されます(あとで戻せます)。
4. **AI に貼る。** チャット用は AI のチャットに貼ります。エージェント用は、対象の Unity プロジェクトをワークスペースとして開いた Codex などに貼ります。エージェントは許可された範囲で安全に修正できる場合にファイルを編集し、指定された `result.json` に結果を書きます。
5. **AI の返事を取り込む。**
   - チャットの場合: 「AI の返事を取り込む」を開き、返事の全文(または結果の JSON だけ)を貼って、「貼り付けた返事を取り込む」を押します。
   - エージェントの場合: エージェントが `result.json` を書くと、Omni が自動で読みます。「result.json を読む」で、今すぐ読むこともできます。
   - 取り込めなかったときは、対象の違いや試行番号の違いなどの理由が、選択した行の操作欄または開いている詳細欄に表示されます。
6. **手順書を受け取ったら開く。** 一覧に「修正手順を受信」と出た行を選び、「修正手順を見る」を押します。ポップアップで番号付きの手順を読み、「手順をコピー」でクリップボードに入れられます。受信済みの結果は Editor を開き直しても復元されます。
7. **修正を保存して判定を待つ。** 依頼で挙げたファイルの保存後、Omni が自動で判定します。手順を実施したら「再判定」も使えます。「問題」列の「視線の警告」は、再判定で視線の問題が解消するまで表示されます。判定は変換とすべての Pass のコンパイルを含みます。
8. **結果を確かめて、「確認済みにする」を押す。** 機械の判定が通ったら、見た目を確かめてから押してください。

Play 中と、コンパイル中は、依頼のボタンを押せません。機械判定を通った Shader でも、押せません。

## 状態のアイコン

「シェーダー」タブの一覧と、「AI 変換依頼」の欄の見出しに、次のアイコンが出ます。

| 状態 | アイコン | 意味 | すること |
| --- | --- | --- | --- |
| 未判定 | なし | まだ判定していない | タブを更新すると判定します |
| 変換不能 | 赤の × | 機械判定が失敗し、AI への依頼もない | 依頼するか、自分で直す |
| AI 依頼中 | 黄の回転 | AI の返事または元の編集後の再判定を待っている | 結果を待つ |
| 修正手順を受信 | 文書 | 現在の依頼の手順書を取り込んだ | 「修正手順を見る」で読み、必要な編集を行う |
| AI 判定: 対応不可 | 灰色のアイコン | AI が「書き換えない」と答え、修正手順はない | 理由を読み、別の方法を選ぶ |
| AI 修正後も変換不能(n 回目) | 赤の × と数字 | AI が直したあとの判定も失敗した | 理由を読み、もう一度依頼するか、自分で直す |
| 変換済み・未確認 | 青の丸 | 機械判定は通った。人がまだ確認していない | 見た目を確かめて、「確認済みにする」 |
| 確認済み | 緑の ✓ | 機械判定が通り、人が確認した内容と一致している | なし |

- アイコンの左下の「β」は、実験的な経路で依頼したことを示します。
- 確認したあとで、Shader や生成物が変わると、「変換済み・未確認」へ戻ります。
- 「確認を外す」で、確認済みを外せます。

確認の記録は、プロジェクトのアセット(`Assets/Settings/Omni`)に保存され、バージョン管理で共有されます([プロジェクトに作られるファイル](../APIReference/Configuration/project-files.md))。

## AI が答える振り分け

AI は、依頼の文章に従って、まず Shader を次の A〜H に振り分けます。**書き換えるのは A だけです。** そのほかは、書き換えずに、理由と選べる道を報告します。

| 振り分け | 対象 | AI の答え |
| --- | --- | --- |
| A | 通常の URP の HLSL | 規則に合わない箇所だけ、最小に直す。すでに合っていれば「変更なし」 |
| B | 色を書く固定機能、URP 用の SubShader が無い Built-in 形式 | 書き換えない(サポート外)。URP の HLSL へ書き直すか、Shader Graph へ移す |
| C | 照明を自分で計算する自作の Lit | 書き換えない。Shader Graph の Lit へ移すか、URP の Pass ファイルを使う形へ作り直す |
| D | 画素ごとの深度が要る、Scene の深度を読む | 書き換えない。Shader Graph の Fullscreen などを、人が選ぶ |
| E | 色を書かない固定機能(ステンシルだけなど) | 書き換えない。Omni が自動で変換するが、実際の描画は人が確かめる |
| F | 2D、Deferred 専用、HDRP 専用 | 書き換えない。理由を報告する |
| G | TextMesh Pro の Shader、URP のポスト用ヘッダを使う全画面 | 書き換えない。Shader Graph などの道を示す |
| H | Radial の変換を自分で実装した上級経路 | 書き換えない。Omni は変換も検証もしない |

`UsePass` や `Dependency` を使っているときは、どの振り分けでも、書き換えずに報告します。

### Shader Graph の場合

Shader Graph(`.shadergraph`)は、依頼の形が少し違います。

- **チャット用:** AI は Graph を直接直せないので、直し方の手順書を返します。人が Graph を直します。
- **エージェント用の 1 回目:** AI が Graph を直接編集します。
- **直接編集のあとの判定が失敗したとき:** 次の依頼からは、手順書の形になります。

## 機械判定

Omni は、AI の返事ではなく、Shader の実際の内容を判定します。判定には、次の確認が入ります。

- URP の Shader として、変換器が通せる形か。
- すべての Pass に、対数のワープが入るか。
- ワープが入らないまま描かれる書き方(検出)が無いか。
- 変換した Shader が、コンパイルできるか。

欄の「判定の詳細」に、Pass ごとの結果と、コンパイルのメッセージが出ます。

### ワープされないまま描かれる書き方の検出

機械判定は、書き方によっては、ワープが効かないまま描かれる箇所を見つけます。見つけると、欄に一覧が出ます。検査の誤りだと確かめたものは、「誤検出として承認」できます。承認は、プロジェクトのアセットに保存され、**そのコードそのものにだけ**効きます。「承認を取り消す」で、取り消せます。

## 退避から戻す

「退避から戻す…」は、最後の依頼をしたときの状態へ、ファイルを戻します。AI の編集が望みに合わなかったときに使います。

- 依頼の後に変わったファイルは、退避の内容で上書きされます。
- AI が新しく作ったファイルは、Unity のごみ箱へ移されます。
- 依頼の後に消されたファイルは、書き戻されます。
- AI のあとで、人が手で直したファイルがあるときは、確認の画面に警告が出ます。戻すと、その手直しも失われます。
- 戻したあと、AI への依頼は取り下げられます。

退避は、`UserSettings/Omni/AiConversion` に保存されています。

## 結果を受け取ったときに確かめること

AI の返事には、規則ごとの結果(PASS、FAIL、UNKNOWN、N/A)が付きます。**これは AI の自己申告です。**

- FAIL が付いた Shader は、使わないでください。
- UNKNOWN の項目は、自分の目で確かめてください。
- 元との差を、確かめてください: Properties の名前・型・既定値、keyword、Pass の順序、描画状態、Tags。
- 禁止された書き方が、URP 用の SubShader の中に残っていないか、検索で確かめてください。
- 判定が通ったあとで、近くと遠くの両方で、見た目を比べてください。Omni は、自作の Shader の見た目を採点しません。

詳しい確認の一覧は、パッケージに同梱の `Documentation/CustomShaderGuide.md` の「AIの出力を受け取ったとき」にあります。

## 気をつけること

- **AI に渡さないもの。** `Assets/Radial` の生成物、Omni の HLSL(`RadialInject.hlsl` など)、個人のパスやマシン固有の情報は、プロンプトに入れません。
- **AI が編集してよい範囲。** 対象の Shader と、それが直接 include する自作の `.hlsl` だけです。ほかの Material、Scene、パッケージの中のファイルは、編集しません。
- **Deferred 専用の Shader。** Omni 自体が Deferred に対応しないため、通常は書き換えない振り分け(F)になります。実験的な設定(「実験的: Deferred専用ShaderにForward Passを足す(β)」)をオンにすると、Forward の Pass を足す依頼ができますが、見た目が元と同じかは Omni には判定できません。使うときは、自分で確かめてください。
- **AI に任せる場合も、手で貼る場合も、同じプロンプトです。** 手で貼るときは、パッケージに同梱の `Documentation/CustomShaderAiPrompt.md` を使います。

## 根拠にしたソース

| 内容 | ファイル | 関数や定数 |
| --- | --- | --- |
| 状態の決め方と表示 | `Assets/Omni/Core/Editor/Manager/AiConversion/OmniAiConversionState.cs` | `OmniAiConversionStatus`、`OmniAiConversionState.Evaluate`、`OmniAiConversionStatusText` |
| 「AI 変換依頼」の欄 | `Assets/Omni/Core/Editor/Manager/AiConversion/OmniAiConversionPanel.cs` | `DrawRequestButtons`、`DrawPaste`、`DrawConfirmAndRestore`、`DescribeRestoreChange`、`RequestDisabledReason` |
| 依頼の記録と退避 | `Assets/Omni/Core/Editor/Manager/AiConversion/OmniAiConversionStore.cs` | `RelativeBaseDirectory`、`request.json`、`judge.json`、`result.json` |
| 保存を見張る | `Assets/Omni/Core/Editor/Manager/AiConversion/OmniAiConversionWatcher.cs` | `QuietSeconds`、`PollIntervalSeconds` |
| 機械判定 | `Assets/Omni/Core/Editor/Manager/AiConversion/OmniCustomShaderJudge.cs`、`OmniSilentWarpScanner.cs` | 判定の段(J1〜J6、G1〜G5)、`IsUserOwnedCustom` |
| プロンプト | `Assets/Omni/Core/Documentation/CustomShaderAiPrompt.md` | 振り分け A〜H、規則 1〜14 |
| 規則と確認の手順 | `Assets/Omni/Core/Documentation/CustomShaderGuide.md` | 「AIの出力を受け取ったとき」 |
| 画面の表記 | `Assets/Omni/Core/Localization~/ja.po` | 「AI 変換依頼」「退避から戻す」など |

## 関連

- [自作の Shader を対数描画に対応させる](custom-shaders.md)
- [Shader Graph を使う](shader-graph.md)
- [ユーザーガイド: シェーダーの管理](../02_UserGuide/omni-manager-shaders.md)
- [プロジェクトに作られるファイル](../APIReference/Configuration/project-files.md)
- [メニューとショートカット](../APIReference/Configuration/editor-menus-and-shortcuts.md)
