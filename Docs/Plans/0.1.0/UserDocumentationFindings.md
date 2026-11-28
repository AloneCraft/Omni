# 文書を書いていて見つけた問題と修正案

利用者向けドキュメント(`Documentation/`)を書く作業の中で見つけた、製品・既存の文書の問題と、その修正案を記録します。

- 文書を書く人(AI を含む)は、製品のコードや挙動を**勝手に直しません**。ここへ根拠と修正案を書き、利用者(製品の持ち主)へ報告します(2026-11-28 の指示)。
- 事実(コードや実行で確かめたこと)と、仮説(まだ確かめていない推測)を分けて書きます。
- 直した項目・採用しないと決めた項目は、ここから消します(経緯を残す必要があるものだけ `Docs/Plans/History/` へ移します)。
- 文書そのものの誤り(`Documentation/` の中)は、ここへ書かずにその場で直します。

## 書き方

| 項目 | 内容 |
| --- | --- |
| 種類 | 不具合 / 不具合の疑い(未再現) / 文書の食い違い / 名前・公開範囲の判断 |
| 重さ | 高(誤った絵・ビルド不能・データの破損) / 中 / 低 |
| 事実 | 確かめたこと。ファイルと関数の名前を書く |
| 仮説 | 確かめていない推測。確かめる最小の実験を書く |
| 修正案 | 何を、どう変えるか。影響する範囲と、確かめ方 |
| 状態 | 報告済み / 判断待ち / 修正中 |

## 一覧

### DOC-F-001 GPU の写像は、d·M が小さいときに精度が落ちる(C# と計算の形が違う)

- **種類**: 不具合の疑い(未再現)
- **重さ**: 低(通常の設定では起きない見込み)
- **見つけた場所**: 技術仕様「放射対数写像の定義」を書くために、GPU と C# の式を突き合わせたとき(2026-11-28、コミット f71de82f4)
- **事実**:
  - GPU(`Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl` の `RadialLog2OnePlusPowerOfTwo`)は `max(x, 0) + log2(1.0f + exp2(-abs(x)))` を計算する。
  - C#(`Assets/Omni/Core/Runtime/RadialSettings.cs` の `LogOnePlus`)は、足す数が 0.01 より小さいときに級数で計算し、`1f + x` という和を作らない。コメントに「先に `1f + x` を作ると、その差分が失われて逆写像が元の Logical 距離へ戻らなくなる」とある。
  - つまり、同じ写像を、GPU と C# が違う形で計算している。
- **仮説**:
  - `x = log2(d·M)` が負で大きい(d·M が小さい)とき、GPU では `1 + 2^x` の丸めで有効な桁が減る。d·M が約 6×10⁻⁸(単精度の最小の刻み)より小さいと、写像後の距離が 0 になる。
  - 見えている物体は、おおよそ d·M ≥ Camera の Near を満たす。Near が 0.1 以上なら、誤差は相対で 10⁻⁶ 程度で、問題にならない見込み。Near を 0.001 以下にすると、相対で 10⁻⁴ 程度の誤差になり得る。
  - 誤差は目からの向きには出ず、奥行きにだけ出る。そのため、起きるとすれば、近い面どうしの重なりのちらつきか、C# が求めた位置(選択の輪郭など)とのずれとして現れる見込み。
- **確かめる最小の実験**: Camera の Near を 0.001 にした Scene で、近くに重なる 2 枚の面(`Verification/Examples/Depth_PrimedOverlappingSurfaces` に近い構成)を置き、Near が 0.3 のときと比べる。あわせて、同じ d·M で GPU と C# の写像後の距離を数値で比べる。
- **修正案**: GPU の `RadialLog2OnePlusPowerOfTwo` を、C# と同じ考え方にする。`y = exp2(-abs(x))` が小さいとき(例: 10⁻³ 未満)は `(y − y²/2) / ln 2` を使い、それ以外は今の式を使う。深度を書くすべての Pass が同じ関数を通るので、Pass の間の深度の一致は保たれる見込み。変えるのは対数シェーダーの共通の式なので、AGENTS.md の手順(生成済みのシェーダーで効果を確かめてから、正規の経路へ反映し、同じ再現手順で確かめる)に従う。
- **状態**: 報告済み(2026-11-28)。判断待ち

### DOC-F-002 公開の include のフォルダ名が `Sharders` になっている

- **種類**: 名前の判断
- **重さ**: 中(最初の販売の後では、変えると利用者のシェーダーが壊れる)
- **事実**:
  - 公開の include は `Assets/Omni/Core/Runtime/Sharders` にある(`Shaders` ではない)。
  - この名前は、利用者が独自のシェーダーへ書く `#include` のパスと、生成されるシェーダーのパスに入る。C# では 36 個のファイルがこの名前を参照している。`Packaging/packages.json` の `requiredFiles` と、`Assets/Omni/Core/Documentation/ShaderApi.md` にも書かれている。
- **修正案**(どちらかを、最初の販売の前に決める):
  - A. `Shaders` へ直す。変換器のパスの定数、配布物の定義、文書、生成物の作り直しと受入が要る。GUID は `.meta` を一緒に移せば保てる。
  - B. このままにする。公開のパスとして固定し、文書にはこの綴りで書く。
- **文書の扱い**: 決まるまでは、実際のパス(`Sharders`)のとおりに書く。
- **状態**: 報告済み(2026-11-28)。判断待ち

### DOC-F-003 公開中の旧サイトに、今の実装と違う説明がある

- **種類**: 文書の食い違い
- **重さ**: 中(購入を検討している人が、誤った前提を持つ)
- **事実**:
  - 旧サイト(`alonecraft.com/ja/omni/docs/`、元は AloneCraft/AloneCraft.github.io)の「導入」と「Shader と Material」は、「標準の URP Shader は、Radial 版を製品に同梱しています。利用者の環境では再生成しません」と書いている。置き場所も `Assets/Omni/Radial/…` と書いている。
  - 今の配布物の説明(`Assets/Omni/Core/Documentation/README.md` の「生成物」)は、「標準 URP Shader の対数版はパッケージに同梱していません。利用者の環境で `Assets/Radial` へ生成します」と書いている。
  - 旧サイトの本文は 2026-10-07 の初版のままで、その後の変更が入っていない。
  - ほかにも、次が今の実装と違う(2026-11-28、担当の調査)。
    - 「Terrain」: 木と草は対数の対象外で隠す、と書いている。今は `RadialTerrainVegetationBackend` と `RadialTerrainVegetationBinding` が、木、Mesh の草、テクスチャの草を描く。
    - 「Fail Closed」: すべての Player Build で検査する、と書いている。今は対数を使うビルドだけを検査する(`OmniBuildRadialScope`)。
    - 「ショートカットとメニュー」: `GameObject > Omni > Radial Observer Camera` がある、と書いている。このメニューは 2026-11-17 に廃止され、今は Omni Manager の「観察カメラを置く」で置く。
- **修正案**: 新しい文書(`Documentation/`)が書き上がった章から、旧サイトの同じ内容のページを差し替えるか、取り下げる。公開の方法は `UserDocumentation.md` の「確認が要ること」にある。
- **状態**: 報告済み(2026-11-28)。判断待ち

### DOC-F-004 Web(WebGPU)の対応の書き方が、文書によって違う

- **種類**: 文書の食い違い
- **重さ**: 低
- **事実**:
  - `Assets/Omni/Core/Documentation/README.md` は、Web(WebGPU だけ)を「対応(デモで受入済み)」と書いている。
  - `Docs/Architecture.md` は、同じ行に「製品の描画統合回帰の WebGPU 受入は 6.6 移行後に未実施」と書き足している。
- **修正案**: いまの受入の状態を確かめ、利用者向けの対応表(`Documentation/ja/Support/Compatibility/index.md`)と README の書き方をそろえる。回帰が未実施のままなら、対応表の補足に「デモで受入済み。製品の描画の回帰試験は未実施」と書く。
- **文書の扱い**: いまの対応表は、README のとおり「対応(デモで受入済み)」と書いている。
- **状態**: 報告済み(2026-11-28)。確認待ち

### DOC-F-005 公開 API の説明コメントに、内部の経緯が入っている

- **種類**: 文書の食い違い(IDE に出る説明)
- **重さ**: 低
- **事実**:
  - 公開 API の型の `///` コメントは、利用者の IDE の説明(IntelliSense)にそのまま出る。
  - 例: `Assets/Omni/Core/Runtime/RadialCamera.cs` の型の説明に「(旧: 本コンポーネントが Shader.SetGlobal* でグローバル設定)」のような、実装の経緯が入っている。説明は日本語だけである。
- **修正案**: 正式な公開 API の型(`Documentation/Tools/ApiGenerator/public-api.yaml` の 77 個)に限って、`///` を「いまの仕様」だけにする。経緯はコードの中の通常のコメントか、`Docs/Plans/History/` へ移す。英語の説明を付けるかどうかは、製品の判断。
- **状態**: 報告済み(2026-11-28)。判断待ち

### DOC-F-006 Unlit などのシェーダーの Fog が、写像後の奥行きで計算される疑い

- **種類**: 不具合の疑い(未再現)
- **重さ**: 中(遠くの霧が標準より薄く見える見込み。見た目が標準と違う)
- **見つけた場所**: ユーザーガイド「Fog」を書くために、変換の規則を読んだとき(2026-11-28)
- **事実**:
  - 変換後の Lit、Terrain Lit、SpeedTree 8 の Fog は、物理(写像前)の位置から計算する(`Assets/Omni/Core/Converter` の `HlslRewriteRules.cs`)。
  - Unlit は視点空間の z、Baked Lit と SpeedTree 7 は頂点の clip z から Fog を計算し、変換の規則はこの部分を直していない(`HlslForwardFamilyRewrite.ApplyUnlit`)。
  - `RadialVertexHooks.hlsl` の `OmniGetVertexPositionInputs` が返す位置は、写像後の位置である。
- **仮説**: Unlit、Baked Lit、SpeedTree 7 では、Fog が写像後の(縮んだ)奥行きで計算され、遠くの霧が標準より薄くなる。
- **確かめる最小の実験**: Unlit の Material に Fog を掛けた物体を、近くと遠く(例: 100 m と 10 km)に置き、標準と対数で画素の色を比べる。Lit の物体を対照に置く。
- **修正案**: 変換の規則で、Unlit、Baked Lit、SpeedTree 7 の Fog の入力を、Lit と同じく物理の位置から求めた値へ差し替える。AGENTS.md の手順(生成済みのシェーダーで効果を確かめてから変換器へ反映)に従う。
- **文書の扱い**: Fog のページと既知の問題に「未検証」として書いた。
- **状態**: 報告済み(2026-11-28)。判断待ち

### DOC-F-007 Particle System の Soft Particle に、対数用の処理が見当たらない

- **種類**: 不具合の疑い(未再現)
- **重さ**: 低〜中
- **事実**: VFX Graph の Soft Particle は検証用 Scene(`Vfx_10_SoftParticle`)がある。Particle System のシェーダー(Particles Lit、Simple Lit、Unlit)の Soft Particle について、変換の規則(`Assets/Omni/Core/Editor/Manager`、`Converter`)に専用の処理が見当たらない。
- **仮説**: Particle System の Soft Particle は、写像後の深度どうしを比べるので、遠くでは柔らかさの幅が標準と違う。
- **確かめる最小の実験**: Particles Unlit で Soft Particles を有効にした粒子を、床と交わる位置に置き、標準と対数で境目の幅を比べる。
- **修正案**: 確かめた結果に合わせて、変換の規則に Scene の深度を物理の深度へ戻す処理を足すか、文書に制限として書く。
- **状態**: 報告済み(2026-11-28)。判断待ち

### DOC-F-008 Logical Transform の位置に単位を入力できない

- **種類**: 製品の判断(使い勝手)
- **重さ**: 低
- **事実**(`TransformEditor.cs`、`ScalarExpression.cs`、`OmniLengthFormat.TryParseOverlay`):
  - Logical Transform の位置と Scale は、10 進数と科学表記だけを受け付ける。式と単位は使えない。
  - RadialCamera の Near と Far は、式(`^`、`pi`、`sqrt` など)を受け付ける。単位は使えない。
  - 単位(`ly`、`au`、`pc`、`km`、SI 接頭辞)が使えるのは、Scene View の Omni の Overlay の座標欄だけ。
- **修正案**: 天体の規模を扱う利用者のために、Logical Transform の位置と Scale の欄でも、Overlay と同じ単位付きの入力を受け付ける。入力の解釈を 1 つの部品にまとめ、3 か所で同じにする。
- **文書の扱い**: 今の実装のとおりに書き、3 か所の違いを表にした(クイックスタート、ユーザーガイド)。
- **状態**: 報告済み(2026-11-28)。判断待ち

### DOC-F-009 配布物の文書と、実際の Scene・コメントの食い違い

- **種類**: 文書の食い違い
- **重さ**: 低
- **事実**:
  - Quick Start のサンプル(`QuickStart.unity`)の RadialCamera は、無効(`m_Enabled: 0`)で保存されている。配布物の「よくある疑問と既知の挙動」の 6 は「デモの Scene は RadialCamera が有効なまま保存」と書いている(デモについての記述で、Quick Start には当てはまらない。デモの Scene は未確認)。
  - `Assets/Omni/Core/Editor/Manager/OmniManagerTab.cs` の `IOmniManagerTab` の説明は「`OmniManagerWindow.s_Tabs` に追加する」と案内している。`s_Tabs` は無く、タブは `OnEnable` で固定の 4 つが作られる。`Editor/Manager/Extensions` は空。
  - 不具合の報告のウィンドウの題「Report Issue」は、`GetWindow` に文字列のまま渡していて、翻訳カタログ(`ja.po`)にも無い。日本語の Editor でも英語で出る。
  - CosmicScale の段の数が、配布物の README では 45、`Docs/Plans/0.1.0/CosmicScaleDesign.md` では 43。
- **修正案**: README の 6 に Quick Start の扱いを足す。`IOmniManagerTab` の説明を今の実装に合わせる(拡張点を作らないなら、作らないと書く)。ウィンドウの題を `OmniL10n.Tr` を通し、`ja.po` に足す。段の数を数え直して、どちらかを直す。
- **状態**: 報告済み(2026-11-28)。判断待ち

### DOC-F-010 公開 API の範囲を決める必要があるもの

- **種類**: 名前・公開範囲の判断
- **重さ**: 中(販売の後では、公開を取り消すと利用者のコードが壊れる)
- **事実**: 次は C# で public だが、正式な公開 API の定義(`Documentation/Tools/ApiGenerator/public-api.yaml`)に入っていない。文書はこれらを「一覧に載っておらず、変わり得る」と書いた。
  - 利用者向けの文書が使い方を案内しているもの: `RadialSceneBatchRendererService.RequestRebuild`(配布物の「よくある疑問と既知の挙動」が呼び出しを勧めている)。
  - 開発者ガイドで要るもの: `ILogicalPath`、`LogicalPathPlayer`(Sequencer)、`ExternalDrawSettings`、`ExternalDrawContext`、`ExternalDrawPaths.DrawsStandardComparison`、`ExternalDrawPaths.RegisterComparisonPoints`、`RenderPose.TryResolve`(Unity の Transform から姿勢を作る)(独自の描画とつなぐ)、`OmniExternalMaterialSources`(ほかのアセットの Material)。
  - 実験的機能: VirtualGeometry の `IPlanetHeightProvider` など(手続きの地形)。
  - HLSL: `RadialScreenSpace.hlsl`、`RadialScenePhysicalDepth.hlsl`、`RadialDepthEncoding.hlsl` は公開の include の一覧に無いが、独自の全画面の Pass が深度を読む規則はこれらに頼る。
  - `OMNI_RADIAL_HOOKS_DISABLED` は公開の define だが、利用者が自分で定義する使い方を書いた文書が無い。
- **修正案**: 1 つずつ、公開 API に入れる(`public-api.yaml` に足して説明を書く)か、internal にする。勧め: `RequestRebuild` と HLSL の 3 つは、利用者の文書が頼っているので公開に入れる。Sequencer と外部描画の型は、使い道の文書があるので公開に入れる。VirtualGeometry は実験的な API として載せる。
- **状態**: 報告済み(2026-11-28)。判断待ち

### DOC-F-011 開発用の文書の記述が古い

- **種類**: 文書の食い違い(開発用の文書。利用者には見えない)
- **重さ**: 低
- **事実**:
  - `Docs/CurrentWork.md` の RADIAL-LONG-TRIANGLE-DEPTH-001 は「未修正」のまま。交点方式は、Scene BRG の DX12 の経路では実装済み(配布物の「よくある疑問と既知の挙動」の 4)、通常の描画(生成した Lit)の経路では試作だけで未採用(`CurrentWork.md`)。`CurrentWork.md` の見出しだけを読むと、両方とも未修正に見える。
  - `Docs/RadialGenerator.md` は「変換済みのシェーダーは同梱しない」と書く。一方、`Assets/Omni/Core/VersionedUrp~` には、6000.6.8f1-URP17.6.0 の変換器と変換済みのシェーダーがある(URP の版ごとの変換の入れ物)。
  - `Docs/Plans/0.1.0/ShaderConversionGuarantee.md` は保証表の対象を 6000.6.4f1 と書く。今の表は 6000.6.8f1。
  - `Docs/Plans/0.1.0/VirtualShadowMaps.md` に、今のコードと合わない記述が残っている疑いがある(VG の影、Windows Player の受入)。
- **修正案**: 各文書の該当の節を、今のコードと結果に合わせて書き直す。長い三角形は、直った範囲と残る範囲を分けて書く。
- **状態**: 報告済み(2026-11-28)。判断待ち

### DOC-F-012 Samples とデモのサポートの範囲が決まっていない

- **種類**: 製品の判断
- **重さ**: 中(購入者が、何に対して問い合わせできるかが分からない)
- **事実**: 実験的機能は「正式にはサポートしない」と決まっている(`Packaging/packages.json`、配布物の README)。Quick Start(Samples)とデモのプロジェクトのサポートの範囲を決めた文書は見つからなかった。デモは非商用のライセンス(`Packaging/DEMO-LICENSE.md`)。
- **修正案**: Samples とデモを、本体と同じくサポートするか、実験的機能と同じく正式にはサポートしないかを決め、配布物の README と利用者向けの文書(製品紹介「配布物の構成」)に書く。
- **文書の扱い**: 「配布物の構成」には「この文書では定めていません」と書いた。
- **状態**: 判断待ち

### DOC-F-013 Quick Start の球の名前が、実際の大きさと合わない

- **種類**: 製品の判断(サンプルの分かりやすさ)
- **重さ**: 低
- **事実**: Quick Start の Scene(`QuickStart.unity`)の 4 つの球は、どれも直径が距離の 0.2 倍(`Moon-sized 1 million km` は直径 2×10⁸ m、`Star-sized 1 light year` は直径 約 1.89×10¹⁵ m)。どれもカメラから同じ大きさに見える。名前の「Moon-sized」「Star-sized」は、実際の月(直径 約 3,474 km)や恒星の大きさではない。
- **修正案**: 名前を、見え方に合わせたもの(例: `Sphere 1 million km`)にするか、本当の月と恒星の大きさにして名前を活かす。名前を変えると、Scene の GameObject の名前と Material の名前(`Moon_sized_1_million_km.mat` など)と文書を一緒に直す。
- **文書の扱い**: クイックスタート「サンプルの Scene を開く」に、名前が実際の大きさではないことを書いた。
- **状態**: 報告済み(2026-11-28)。判断待ち

### DOC-F-014 座標欄で `1m`(空白なし)が 1 ミリメートルになる

- **種類**: 製品の判断(使い勝手)
- **重さ**: 低〜中(1000 分の 1 の位置に置いてしまう)
- **事実**: Scene View の Omni の Overlay の座標欄(`OmniLengthFormat.TryParseOverlay`)は、空白のある `1 m` を 1 メートル、空白の無い `1m` を「1 ミリ」(SI 接頭辞の m)と解釈する(コードの注記のとおりの仕様)。
- **修正案**: 空白の無い `m` だけはメートルと解釈する(ミリは `mm` で書く)。または、入力の直後に解釈した値を「= 0.001 m」のように表示して気づけるようにする。
- **文書の扱い**: クイックスタート「物体を置く」に注意として書いた。
- **状態**: 報告済み(2026-11-28)。判断待ち

### DOC-F-015 公開 API の説明コメントとメッセージに残る内部の事情

- **種類**: 文書の食い違い(IDE と画面に出る文)
- **重さ**: 低
- **見つけた場所**: API リファレンスの説明文を書くためにソースを読んだとき(2026-11-28)
- **事実**:
  - `OmniIssueReport`(不具合の報告の Editor API)の失敗のメッセージが日本語で固定されていて、翻訳カタログ(`ja.po`)を通していない。英語の利用者にも日本語で出る。
  - `OmniNearPatch` の説明コメントに、内部の設計文書の名前と検証用 Scene の番号が入っている。
  - `ExternalDrawPaths.SuppressesComparisonTargets` と `RadialGlobalRenderSystem.WriteGpuFrameParameters` の説明コメントに、日付つきの経緯や「検証のアセンブリのため公開」という内部の事情が入っている。
  - `OmniMotionBlur.IsActive`、`OmniMotionBlurFeature.Create`、`AddRenderPasses` には説明コメントが無い。
  - `OmniMotionBlurFeature` の `DebugExaggerate`、`DebugReplacementShader` などは検証用のメンバーだが、公開のメンバーとして見える。
  - `ExternalDrawPaths.Register` には、公開 API の一覧に無い型(`ExternalDrawSettings` など)を引数に取る形もある。
- **修正案**: メッセージを `OmniL10n.Tr` を通して `ja.po` に足す。公開 API の型の説明コメントを今の仕様だけにする(DOC-F-005 と同じ作業)。検証用のメンバーは internal にするか、名前と説明で検証用と分かるようにする。`Register` の形の公開範囲は DOC-F-010 と一緒に決める。
- **文書の扱い**: API リファレンスの説明文(`_notes`)は、内部の事情を除いて書いた。
- **状態**: 報告済み(2026-11-28)。判断待ち
