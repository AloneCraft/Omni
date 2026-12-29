# 文書を書いていて見つけた問題と修正案

利用者向けドキュメント(`Documentation/`)を書く作業の中で見つけた、製品・既存の文書の問題と、その修正案を記録します。

- 文書を書く人(AI を含む)は、製品のコードや挙動を**勝手に直しません**。ここへ根拠と修正案を書き、利用者(製品の持ち主)へ報告します(2026-11-28 の指示)。
- 事実(コードや実行で確かめたこと)と、仮説(まだ確かめていない推測)を分けて書きます。
- 直した項目・採用しないと決めた項目は、ここから消します(経緯を残す必要があるものだけ `DevelopmentDocs/Plans/History/` へ移します)。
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
  - `DevelopmentDocs/Architecture.md` は、同じ行に「製品の描画統合回帰の WebGPU 受入は 6.6 移行後に未実施」と書き足している。
- **修正案**: いまの受入の状態を確かめ、利用者向けの対応表(`Documentation/ja/Support/Compatibility/index.md`)と README の書き方をそろえる。回帰が未実施のままなら、対応表の補足に「デモで受入済み。製品の描画の回帰試験は未実施」と書く。
- **文書の扱い**: いまの対応表は、README のとおり「対応(デモで受入済み)」と書いている。
- **状態**: 報告済み(2026-11-28)。確認待ち

### DOC-F-005 公開 API の説明コメントに、内部の経緯が入っている

- **種類**: 文書の食い違い(IDE に出る説明)
- **重さ**: 低
- **事実**:
  - 公開 API の型の `///` コメントは、利用者の IDE の説明(IntelliSense)にそのまま出る。
  - 例: `Assets/Omni/Core/Runtime/RadialCamera.cs` の型の説明に「(旧: 本コンポーネントが Shader.SetGlobal* でグローバル設定)」のような、実装の経緯が入っている。説明は日本語だけである。
- **修正案**: 正式な公開 API の型(`Documentation/Tools/ApiGenerator/public-api.yaml` の 77 個)に限って、`///` を「いまの仕様」だけにする。経緯はコードの中の通常のコメントか、`DevelopmentDocs/Plans/History/` へ移す。英語の説明を付けるかどうかは、製品の判断。
- **状態**: 報告済み(2026-11-28)。判断待ち

### DOC-F-006 Unlit と Baked Lit の Fog が、写像後の奥行きで計算されていた(開発の変換器では修正済み)

- **種類**: 不具合(画面で再現し、開発の変換器で修正した)
- **重さ**: 中〜高(遠くの霧がかからない。「差し替えただけで標準とほぼ同じ絵」という利用者の期待を満たさず、設定では直せない)
- **見つけた場所**: ユーザーガイド「Fog」を書くために、変換の規則を読んだとき(2026-11-28)
- **原因**(2026-11-29 に確認、URP 17.6): URP の Unlit と Baked Lit は、霧の奥行きに頂点の `positionVS.z` を使う。Omni の `OmniGetVertexPositionInputs` は、ここへ写像後の位置を入れる。写像後の奥行きは、50 km 先でも 16 程度(View Scale 1)なので、霧がほとんどかからない。変換は、この部分を直していなかった。
- **再現**(`RadialFogParityTests`、GPU 画像): 300 m 先の板を、正面と横 40 度、Linear と Exponential Squared で、標準と対数で撮って比べた。修正の前は、Unlit と Baked Lit の対数の側に霧がまったくかからなかった(例: Unlit の正面・Linear で、標準の赤 0.525 に対して対数 0.133 = 霧なし)。Simple Lit と Lit は一致した。
- **修正**(開発の変換器): `HlslForwardFamilyRewrite` で、霧の奥行きを、画素ごとに復元した物理の位置から求めるようにした(Lit と同じ方法)。近傍切り出し(FacePlane)の版では、変換器が交点の物理の位置へ置き換える。修正の後は、16 件すべてが標準と同じ色になった。
- **残っていること**:
  - 配布用の束(`Assets/Omni/Core/VersionedUrp~` の Converter と Shaders、6000.6.8f1-URP17.6.0)は、まだ修正の前の内容である。この束はハッシュの目録で照合されるので、手で書き換えず、正規の作り方(`OmniUrpProfileCandidateBuilder`)で作り直して、目録と対応記録を更新する必要がある。いつ作り直すかは、製品の判断。
  - SpeedTree 7 と Particles(Lit、Simple Lit、Unlit)は、コードを読んだ限り、物理の位置で霧を計算する(`HlslSpeedTreeFamilyRewrite`、Particles は頂点の物理の位置 `_OmniRadialTrueWS`)。画像では確かめていない。
  - URP 17.7 の Unlit(`DistanceFog.hlsl` がある版)は、今回の修正の対象外。17.7 に対応するときに同じ試験で確かめる。
- **状態**: 開発の変換器で修正済み(2026-11-29、未コミット)。配布用の束の作り直しは判断待ち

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
  - CosmicScale の段の数が、配布物の README では 45、`DevelopmentDocs/Plans/0.1.0/CosmicScaleDesign.md` では 43。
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
  - `DevelopmentDocs/CurrentWork.md` の RADIAL-LONG-TRIANGLE-DEPTH-001 は「未修正」のまま。交点方式は、Scene BRG の DX12 の経路では実装済み(配布物の「よくある疑問と既知の挙動」の 4)、通常の描画(生成した Lit)の経路では試作だけで未採用(`CurrentWork.md`)。`CurrentWork.md` の見出しだけを読むと、両方とも未修正に見える。
  - `DevelopmentDocs/RadialGenerator.md` は「変換済みのシェーダーは同梱しない」と書く。一方、`Assets/Omni/Core/VersionedUrp~` には、6000.6.8f1-URP17.6.0 の変換器と変換済みのシェーダーがある(URP の版ごとの変換の入れ物)。
  - `DevelopmentDocs/Plans/0.1.0/ShaderConversionGuarantee.md` は保証表の対象を 6000.6.4f1 と書く。今の表は 6000.6.8f1。
  - `DevelopmentDocs/Plans/0.1.0/VirtualShadowMaps.md` に、今のコードと合わない記述が残っている疑いがある(VG の影、Windows Player の受入)。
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

### DOC-F-016 Omni Manager を初めて開くと、ふだんの状態なのに警告が出る

- **種類**: 製品の判断(使い勝手)
- **重さ**: 中(最初の画面で不安にさせる)
- **見つけた場所**: クイックスタートの画面を撮ったとき(2026-11-28、Unity 6000.6.8f1、QuickStart を開いた直後)
- **事実**: Omni Manager の通知の欄に、黄色の警告として「検査のみ合格: URP ShaderLab 1。この Unity(6000.6.8f1)の変換の契約か出力が、検証済みの記録と違うため、保証は適用されません。表示は使えます。…」が出る。切り替えもしていない、ふだんの状態で出る。文に「変換の契約」「変換の入力」「変換の再現」など、利用者が知らない言葉が多い。
- **修正案**: 
  1. 表示に影響しない状態は、警告ではなく情報(灰色)にする。
  2. 文を「この Unity の版では、シェーダーの変換を検証済みの記録と照合できませんでした。表示は使えます。詳しくは…」のように短く平易にし、詳しい説明は「詳細」へ移す。
  3. 開発版の Unity で検証の記録を作り直せば消える性質のものなら、配布の前に記録を作り直す。
- **文書の扱い**: Omni Manager のページに、この画面をそのまま載せた。警告の意味は[シェーダーの管理](../../../Documentation/ja/02_UserGuide/shaders.md)の「変換の保証の 3 段階」で説明している。
- **状態**: 報告済み(2026-11-28)。判断待ち

### DOC-F-017 Omni Manager の画面の言葉に、未翻訳・専門用語・切れた文がある

- **種類**: 製品の判断(使い勝手)
- **重さ**: 低〜中
- **見つけた場所**: Omni Manager の 4 つのタブを、横 900 × 縦 640 の窓で撮ったとき(2026-11-28、日本語の表示)
- **事実**:
  - タブの並びの右のボタン「Report Issue」が英語のまま(隣の「観察カメラを置く」は日本語)。
  - シェーダーのタブの「シーン概要」に、英語の「Generated」が混ざる(ほかの項目は日本語)。
  - Scene BRG のタブの説明の枠(「BRG用Materialは元MaterialのGUIDごとに生成され…」)が、窓の幅で文の途中で切れて、続きが読めない。
  - Scene BRG のタブに「backend」「manifest」「preview」など、説明の無い英語の言葉が出る。
  - マテリアルのタブの右端の「Radial Camera」と、シェーダーのタブの「相対パス」の列が、窓の端で切れる。
- **修正案**: 「Report Issue」と「Generated」を翻訳カタログ(`ja.po`)へ足す。説明の枠は折り返して全文を見せる。「backend」は「描画の方式」、「manifest」は「一覧の記録」のように言い換え、必要なら説明を添える。列の幅を、窓の幅に合わせて詰める。
- **文書の扱い**: 文書は、画面に出る言葉のとおりに書いた。
- **状態**: 報告済み(2026-11-28)。判断待ち

### DOC-F-018 利用者の物体に、内部の部品「Radial Scene Batch Visibility Relay」が見える

- **種類**: 製品の判断(使い勝手)
- **重さ**: 低
- **見つけた場所**: Logical Transform を付けた球の Inspector を撮ったとき(2026-11-28)
- **事実**: QuickStart の球と、新しく作って Logical Transform を付けた球の Inspector に、`Radial Scene Batch Visibility Relay (Script)` の部品が出る。利用者が付けた物ではなく、Scene BRG の内部の部品(`RadialSceneBatchVisibilityRelay`)。説明が無いので、消してよいのか分からない。
- **修正案**: 内部の部品は `HideFlags.HideInInspector` で隠す。隠せない理由があるなら、部品の Inspector に「Omni が自動で付ける部品です。外さないでください。」と出す。
- **文書の扱い**: 文書には書いていない(載せた画面には写っている)。
- **状態**: 報告済み(2026-11-28)。判断待ち

### DOC-F-019 Logical Transform の数値の欄が狭く、巨大な値の桁が切れる

- **種類**: 製品の判断(使い勝手)
- **重さ**: 中(入れた値を確かめられない)
- **見つけた場所**: クイックスタート「物体を置く」の手順(位置の Z に 1 光年)を、Editor で再現して撮ったとき(2026-11-28、Inspector の幅 440)
- **事実**:
  - 位置の Z の欄に `9460730472580800` を入れると、`946073047` までしか見えない。Scale の `1892146094516160` も同じ。正しく入ったかを、画面で確かめられない。
  - 同じ画面に、Unity 自身の警告(「Due to floating-point precision limitations…」)、Omni の Transform の欄の説明(「この対象は実座標圏(物体)外のため…」)、Logical Transform の欄の説明(「Transform: 実座標圏(物体)外のため…」)が重なって出る。言っていることはほぼ同じ。
  - 「近傍切り出し(カメラの近くの長い…」の欄の名前が切れる。
- **修正案**:
  1. 欄が狭いときは、`9.4607e15` のような科学表記で見せ、欄を選んだときに全桁を見せる。または、欄の下に「= 1.00 光年」のような読みやすい値を添える。
  2. 安全域の外の説明は、1 か所にまとめる。Unity の警告は消せないなら、Omni の説明の中で「Unity の警告は、この場合は気にしなくてよい」と書く。
  3. 長い欄の名前は短くし、説明はツールチップへ移す。
- **文書の扱い**: クイックスタートと Logical Transform のページに、この画面をそのまま載せた。
- **状態**: 報告済み(2026-11-28)。判断待ち

### DOC-F-020 Omni Manager を、メニューから開けない

- **種類**: 製品の判断(使い勝手)
- **重さ**: 中(最初に迷う)
- **事実**: Omni Manager は、Scene View の Omni の Overlay にあるチェックボックスからしか開けない(`OmniManagerWindow.Open` を呼ぶメニュー項目が無い)。Overlay を閉じていると、開く方法が分からない。クイックスタートでも、Overlay の出し方を別に説明する必要がある。
- **修正案**: `Window > Omni > Omni Manager` のメニュー項目を足す。Overlay のチェックボックスと、窓の表示は今のまま連動させる。
- **文書の扱い**: 文書は今の実装のとおり、Overlay から開く手順を書いた。
- **状態**: 報告済み(2026-11-28)。判断待ち

### DOC-F-021 Logical Transform の無い遠くの物体に、注意が出ない

- **種類**: 製品の判断(仕組み)
- **重さ**: 中(気づかずに位置が粗くなる)
- **見つけた場所**: 「Logical Transform が無い物体の位置の計算」を書くために、頂点の処理(`RadialInject.hlsl` の `OmniRadialObjectToLogicalCameraRelativeExponent`)を読んだとき(2026-11-28)
- **事実**: Logical Transform の無い物体も、対数の Material なら対数で描かれる。ただし位置は、Unity の Transform の `float` を GPU で Logical の空間へ置き直したもので、細かさは `float` のまま。安全域(10,000 m)の外へ置くと、位置が粗くなり、震える。この場合に、Inspector にも Console にも注意が出ない(Logical Transform を付けた物には、安全域の外である旨の表示が出る)。
- **修正案**: Logical Transform の無い Renderer の Unity の位置が、安全域の外に出たとき、Inspector に「この物体は Logical Transform が無いため、位置の細かさは float です。遠くに置くなら Logical Transform を付けてください。」と出す。Omni Manager の一覧にも、件数を出す。
- **文書の扱い**: Logical Transform のページに、計算の仕組みと、安全域の外では Logical Transform を付けることを書いた。
- **状態**: 報告済み(2026-11-28)。判断待ち

### DOC-F-022 一括描画は、Submesh より多い Material を描かない

- **種類**: 製品の不具合
- **重さ**: 中(枠線などを重ねるための Material が消える)
- **見つけた場所**: 実行中の変更を Scene BRG へ反映する直しを、Player で確かめたとき(2026-12-26)
- **事実**: Submesh が 1 つの Mesh に Material を 2 つ割り当てると、通常の描画では 2 つ目も最後の Submesh に重ねて描く。Scene BRG では 1 つ目だけを描く。`RadialSceneBatchBackend.Build.cs` が、静的バッチでない Renderer を Submesh の数だけ描くため。実行中に Material を足すと通常の描画へ戻るので出るが、次に Scene BRG を作り直すと消える(6000.7.1f1、D3D12 の Player で確認)。
- **範囲**: 始めから 2 つ割り当ててある Renderer でも、同じく 2 つ目が出なかった(試験で確認)。直した後は、Player でも通常の描画と同じ絵になった。静的バッチの Renderer と、明示登録の Renderer は対象外。
- **直し方**: Material の数が Submesh の数より多い Renderer(静的バッチを除く)を、通常の描画へ残す。
- **文書の扱い**: Scene BRG のページの「載らない Renderer」の表に足した。
- **状態**: 修正済み(2026-12-26)

### DOC-F-023 Logical Transform を持つ Renderer の通常の描画が、元の Material 資産の変更に追従しない

- **種類**: 製品の不具合
- **重さ**: 中(Material 資産の参照から色などを変えるスクリプトが効かない)
- **見つけた場所**: DOC-F-022 と同じ確かめ(2026-12-26)
- **事実**: Play 中と Player では、`RadialGlobalRenderSystem.EnsureRuntimeMaterialInstances` が、Material をメモリの中の複製(`(Omni Runtime)`)へ替える。複製を作った後は、元の値を写さない。元の Material 資産の色、画像、Render Queue を変えても表示が変わらない(Player で確認)。`Renderer.sharedMaterial` から取り出した Material を変えると出る。Scene BRG で描く Renderer では、元の資産の変更も出る。
- **直し方**: 元の Material の値が変わったら、変わった値だけを複製へ写す(`RadialRuntimeMaterialCopies`)。複製へ直接書いた値と、Omni が毎回書く値は残す。
- **残る制限**: Shader の `Properties` に無い値(`SetMatrix` など)だけの変更は、Unity の CRC に出ないので見つけられない。Scene BRG も同じ。
- **文書の扱い**: Scene BRG のページに、今の動きと残る制限を書いた。
- **状態**: 修正済み(2026-12-26)

### DOC-F-024 一括描画は、Material より多い Submesh も描く

- **種類**: 製品の不具合
- **重さ**: 低(Material の割り当て漏れがある Renderer だけ。余分に描く側の違い)
- **見つけた場所**: DOC-F-022 の直しを Player で確かめたとき(2026-12-26)
- **事実**: Submesh が 2 つの Mesh に Material を 1 つだけ割り当てると、通常の描画は 2 つ目の Submesh を描かない。Scene BRG は、最後の Material で 2 つ目も描く(6000.7.1f1、D3D12 の Player で確認)。`RadialSceneBatchBackend.Build.cs` が、足りない分に最後の Material を使うため。
- **直し方**: 描く Submesh の数を、Material の数までにした。明示登録の Renderer も同じ。
- **文書の扱い**: Unity と同じ動きになったので、利用者向けの説明は足さない。
- **状態**: 修正済み(2026-12-26)

### DOC-F-025 手で編集した対数版が、知らせなしに上書きされる

- **種類**: 製品の不具合か、判断待ちの動き
- **重さ**: 中(利用者の編集が消える)
- **見つけた場所**: 文書全体の矛盾の調査(2026-12-29)
- **事実**: 状態 `RadialVersionState.ManualConflict`(手編集あり・確認が必要)は、表示と判定の分岐があるだけで、設定する所が無い。生成物を書く処理は、手編集を調べずに上書きする。同梱の標準 URP の分だけは、中身の照合が合わず使用が止まる。
- **修正案**: 照合で手編集を見つけて止めるか、使わない状態と分岐を消す。どちらにするかは製品の判断。
- **文書の扱い**: 「次の更新で上書きされる」と、今の動きのとおりに書いた。
- **状態**: 対応済み(2026-12-29)。製品の判断は「手編集は守らない」。設定する所の無かった状態 `ManualConflict` と、その表示・分岐・訳を消した。上書きの動きは変えていない。

### DOC-F-026 自作の Shader Graph を直しても、対数版が古いまま残る

- **種類**: 製品の不具合
- **重さ**: 中(直した見た目が対数に出ない)
- **見つけた場所**: 文書全体の矛盾の調査(2026-12-29)
- **事実**: `IsGeneratedShaderStale` は `.shader` 以外を「古くない」とする。切り替えの準備は、すでにある有効な写しをそのまま使う。このため `.shadergraph` を直して切り替え直しても、写しが作り直されない(コードと試験で確認)。
- **修正案**: 元の Graph の指紋を写しと一緒に残し、違えば作り直す。
- **文書の扱い**: 写しを消す手順をやめ、`.shader` と同じ「対数版を更新」か切り替え直しにそろえた。
- **状態**: 対応済み(2026-12-29)。指紋は記録せず、元の Graph を今の変換器で変換した結果と、今ある写しを比べる(`.shader` と同じ方式)。写しを手で編集していた場合は、次の更新で上書きされる(DOC-F-025)。

### DOC-F-027 画面に無いボタン名と、古い説明コメントが残る

- **種類**: 表示とコメントの誤り
- **重さ**: 低
- **見つけた場所**: 文書全体の矛盾の調査(2026-12-29)
- **事実**: `RadialBrgSceneManifestBuildProcessor.cs` のエラー文は「Generate Scene BRG sidecars」を押すよう案内するが、今のボタンは「Generate for Build Settings Scenes…」。`OmniRadialBuildPreparation.cs` などの説明コメントは、標準 URP の対数版をビルドの前に作り直すと書くが、今は同梱の物を確かめて使う。
- **修正案**: エラー文のボタン名と、コメントを今の動きに合わせる。
- **文書の扱い**: ビルドのページの手がかりを、新しいエラー文に合わせた。
- **状態**: 対応済み(2026-12-29)

### DOC-F-028 `OMNI_RADIAL_HOOKS_DISABLED` の扱いが、2 つのページで違う

- **種類**: 文書の食い違い(製品の判断が必要)
- **重さ**: 低
- **見つけた場所**: 文書全体の矛盾の調査(2026-12-29)
- **事実**: `APIReference/ShaderInjection/index.md` と `APIReference/ShaderKeywords/defines.md` で、利用者が使ってよい定義かどうかの説明が違う。
- **修正案**: 公開の対象にするかを決め、両方をそろえる。
- **文書の扱い**: 決まるまで、どちらも変えていない。
- **状態**: 対応済み(2026-12-29)。製品の判断は「Omni の内部用」。公開の define の一覧から外し、自分のシェーダーでは定義しないと書いた。

### DOC-F-029 デモのプロジェクトに Earth2 の Scene が入っている

- **種類**: 範囲の判断待ち
- **重さ**: 低
- **見つけた場所**: 文書全体の矛盾の調査(2026-12-29)
- **事実**: `Assets/Omni/Demos/Earth2/Earth2.unity` があり、配布から外す設定は無い。公開しているデモの一覧には無い。
- **修正案**: 配布に含めるか、外すかを決める。
- **文書の扱い**: Moon と Earth2 が入っていて、公開のデモには数えない、と事実だけを書いた。
- **状態**: 対応済み(2026-12-29)。Earth2 を、2 つの配布の経路(`Packaging/packages.json` の `excludeFolders`、`OmniDistributionPackageBuilder`)の両方から外した。Moon は「軌道から地表まで」のページの教材なので残した。

### DOC-F-030 Omni Manager の画像 2 枚が、以前の版の画面のまま

- **種類**: 文書の画像の撮り直し
- **重さ**: 低
- **見つけた場所**: 文書全体の矛盾の調査(2026-12-29)
- **事実**: `omni-manager-first-open.png` は以前のボタン(6000.6.8f1)、`materials-tab.png` は以前の列の構成。
- **修正案**: 6000.7.1f1 の今の画面で撮り直し、画像の下の注記を消す。
- **文書の扱い**: 画像の下に「以前の版の画面」と書いた。
- **状態**: 未対応
