# Asteria コンテンツ配信(Addressables)

状態: 第 1 段(声)が Windows の B・A と同条件で動作確認済み。キット・Scene・船のバンドル化は未実装(下の「次の段」)。
決定(2026-10-22、ユーザー): 公開は GitHub Pages のみ(Cloudflare R2 は使わない)。デモごとに別リポジトリ、1 リポジトリの公開物は合計 1 GB 未満・1 ファイルは 100 MB 未満。デモ共通の資産は共通リポジトリ(足りなければ別リポジトリ)。
Pages への公開手順は `DevelopmentDocs/Plans/0.1.0/AsteriaBlenderKit.md` の「GitHub Pages への公開」。この文書はその前段(バンドルの作り方と読み方)。

## 全体像

```
Editor/ビルド: AsteriaContent.Plan() → ContentDeliveryBuilder.Apply() → Addressables BuildPlayerContent
               → Build/Content/Asteria/<ビルド対象>/{*.bundle, catalog_asteria.bin, catalog_asteria.hash}
               → Player のビルド出力へ写す: <出力>/Content/<ビルド対象>/ 、共通は <出力>/shared/<ビルド対象>/
実行時:        ContentService.Initialize()  → InternalIdTransformFunc がトークンを基底へ置換 → Addressables 初期化(リモートカタログ)
               AsteriaContentLoader → ラベル asteria-voice の AudioClip を全部読む → AsteriaNarration.AddClips
```

- バンドルの読み込み先はビルド時に**トークン**(`omni-content://demo/[BuildTarget]`、共通は `omni-content://shared/...`)で焼き、実行時に基底へ置き換える。バンドル・カタログは A でも B でも同じファイルで、違うのは基底だけ。
- 取得元(`ContentDeliverySettings.Resolve`。純粋関数で EditMode のテストあり)。優先順位は、起動引数／URL の問い合わせ が ビルドの既定 より先。

| | Web(WebGPU) | Windows |
|---|---|---|
| 既定 | A=Remote。基底はページの URL からの相対 `Content`(同じ静的サイト) | B=Local。実行ファイルの隣の `Content` |
| 切替 | `?content=remote\|embedded`、`?content-url=<URL>` | `-content-mode remote\|local\|embedded`、`-content-url <URL>`、`-content-path <フォルダ>` |
| 共通の基底 | `?content-shared-url=`(既定: デモの基底の兄弟 `shared`) | `-content-shared-url`、`-content-shared-path` |

- Web で `content=local` は失敗にする(ブラウザはローカルのフォルダを読めない。黙って Remote に落とさない)。
- Embedded(既定。`-asteriaContent` を付けないビルド、Editor の Play)は従来どおり。声は Scene に埋めたまま。

## 設計判断

1. **バンドル化の単位は「Scene に直接参照されない／後から読んでよい資産」から**。Scene を丸ごとバンドルにすると、Omni のビルド前処理(BRG sidecar、`OmniBuildShaderScope`、`OmniForwardPlusOnlyBuildScope`、`AsteriaKitTierScope`)が Player の Scene を前提にしている点を全部作り直す必要がある。第 1 段は Scene を Player に残し、バンドルへ出す資産を増やしていく。Scene のバンドル化が可能かは別に実験する(未確認)。
2. **Scene に埋めた参照は、ビルド中の Scene のコピーから外す**(`IProcessSceneWithReport`、`AsteriaContentSceneProcessor`)。保存済みの Scene は変えない。外した結果、声 69 本が Player に入らないこと(`embeddedClips=0`)をスモークで確認する。
3. **配信の失敗を隠さない**。`AsteriaContentGate.Failed` とログのエラー、音声の無い台詞(`missingClips`)として残る。物語の開始は声が届くまで待つ(`AsteriaContentGate.Pending`。Web の入口とスモーク)。
4. **分割**: `ContentDeliveryPlan.Split`(名前順に詰める、決定的)。1 バンドルの目安は 64 MB(GitHub の 100 MB に対し見積りの誤差を見る)。1 つの資産が目安を超えるときは失敗にする(分けられない)。ビルド後に `VerifyPublishable`(合計 < 1 GB、最大 < 100 MB)。
5. **共通リポジトリへ移せる構成**: グループ名は `Asteria.*`(デモ専用)と `Shared.*`(共通)。別のプロファイル変数・別の出力(`Build/Content/Shared/...`)・別の基底。カタログは 1 つ(デモ側)で共通のバンドルも参照する。**共通へ移す資産はまだ無い**(Scene の資産は Asteria 固有で、共有のものはコードと Omni 基盤のシェーダーだけ)。2 つ目のデモで共有資産が出たとき、`ContentGroupPlan.Shared=true` のグループを足す。複数デモが共通のバンドルを参照するときの内容ハッシュ・版の合わせ方は未設計(下)。
6. **圧縮**: LZ4(チャンク)。WebGL は LZMA を使えない。バンドルは外部圧縮(Content-Encoding)なしでそのまま配る(Pages は .bundle に Content-Encoding を付けない)。
7. **キャッシュ**: `UseAssetBundleCache=true`(Windows は `LocalLow\Unity\<会社>_<製品>`、Web は IndexedDB)。カタログは `catalog_asteria.hash`(32 バイト)を毎回見て、変わったときだけカタログを取り直す。バンドルの名前に内容ハッシュが付くので、更新は別名のファイルになる(古いキャッシュは自動で使われなくなる)。

## 既存の StreamingAssets(Moon の .otp など)との関係

- `Assets/StreamingAssets/MoonPacks`(31 MB)、`StreamingInspector`(19 MB)は `Omni.Streaming`(Range 取得・自前のキャッシュ・内容 ID の照合)で読む別の仕組み。**Addressables の対象にしない**。役割: `.otp` は「1 つの大きなデータから必要な範囲だけを Range で取る」用、Addressables は「資産(AudioClip・Mesh・Texture 等)を単位ごとに取る」用。
- 共通点: どちらも `StreamingAssets` ではなく静的サイトの配信物として扱い、100 MB 未満の制約を受ける。
- 注意: Addressables を入れると、Player に `StreamingAssets/aa`(ローカルカタログ)が入る。Moon のビルドにも入るが、`-asteriaContent` でないビルドは Embedded で Addressables を初期化しない。
- Asteria の Web ビルドは、Moon 等の StreamingAssets を含めてしまう問題が別にある(`-ExcludeUnrelated`)。公開物の検査はその後の出力で行う。

## 使い方

```powershell
# バンドルだけ(Windows 向け)
Unity -batchmode -projectPath <複製> -buildTarget Win64 -executeMethod Omni.Asteria.Editor.AsteriaContent.BuildBundlesCommandLine
# Player(従来のビルダーに -AsteriaContent を足す。Tools/ は追跡しない)
powershell -File Tools/Build-AsteriaWindows.ps1 -AsteriaContent
powershell -File Tools/Build-AsteriaPlayer.ps1 -Tier 1gb -ExcludeUnrelated -AsteriaContent
# 実行
Asteria.exe                                  # B: 隣の Content を読む
Asteria.exe -content-mode remote -content-url http://127.0.0.1:8099/Content   # A
Asteria.exe -content-mode embedded           # (配信ありのビルドでも、声が無いので音声なしになる。診断用)
```

## 検証(2026-10-22)

複製プロジェクト `G:\Unity\6.6\OmniAsteriaWeb`(Addressables 2.9.1。Unity 6000.6.6f1)でビルドし、実行した。

- **EditMode**: `Omni.ContentDelivery.Tests` 13 件(取得元の決定・トークン置換・分割・公開条件)と `AsteriaContentDeliveryTests` 3 件(声 69 本が 1 回ずつ割り当たる・予算で分割される・予算超過は失敗)を含む、`Omni.ContentDelivery.Tests` + `Omni.Asteria.Tests` の 374 件で、合格 371・失敗 0・無視 3(既存)。
- **バンドル**: Windows 1.18 MB(声 69 本、LZ4)、WebGL 7.31 MB。ファイルはバンドル 1 + カタログ(`catalog_asteria.bin`、約 12 KB)+ ハッシュ(32 バイト)。ビルドごとに出力フォルダを作り直す(最初の実装は古いバンドルが残った。直した)。
- **B(Windows、ローカルのフォルダ)**: D3D12 の Development Player を `-asteria-smoke` で実行。`mode=Local`、声 69 本を 1.0 秒で読み、`voice: audioSeen=True contentClips=69 embeddedClips=0`、507.5 秒からの物語で `id=C4-1 audioPlaying=True missingClips=0`、字幕が出る。
- **A(Windows、HTTP)**: `Tools/Serve-MoonWeb.py --cache pages`(ETag と `Cache-Control: max-age=600`、`Content-Encoding` なし、Pages を模す)から `-content-mode remote -content-url http://127.0.0.1:8099/Content`。B と同じ結果(`mode=Remote`、69 本、`audioPlaying=True`、`missingClips=0`)。温まった 2 回目の要求は `catalog_asteria.hash`(200、32 バイト)だけで、バンドルは Unity のキャッシュ(`LocalLow\Unity\<会社>_<製品>`)から読まれた(読み込みは 0.69 秒→0.21〜0.30 秒)。
- **WebGPU(Chrome、実 GPU = NVIDIA Lovelace、新しい空のプロフィール、`Tools/Capture-AsteriaWeb.mjs`、`?autostart=1`)**: ページと同じ静的サイトの `Content/WebGL` から読む(要求はバンドル 7,669,011 バイトが 200、カタログ、ハッシュ、`StreamingAssets/aa` のローカルカタログ)。`[Asteria][Content] 声を 69 本読みました(mode=Remote ... 34.03s)。音声の無い台詞=0`。物語が進み(`voice=True id=A1-1`、`A2-5` ...)、p95 9〜13 ms。
- **公開物の検査**: `-asteriaTier 1gb` のビルドが Pages の検査(合計 < 1 GB・最大 < 100 MB)を通って成功。出力 35.7 MB(`.data.unityweb` 17 MB、`.wasm.unityweb` 11.1 MB、バンドル 7.3 MB が最大の 3 つ)、25 ファイル。複製側で他のデモの資産(Moon の StreamingAssets、VG の `.vgshader`、CosmicScale のガイド画像)を除いたビルド。`Tools/Publish-AsteriaPages.ps1` の dry run で、履歴のない 1 コミットを作るところまで確認した(push は実行していない。リポジトリも作っていない)。

### 検証の途中で見つけた問題(直したもの)

| 問題 | 原因 | 対応 |
|---|---|---|
| クラス `ContentDelivery` が名前空間 `Omni.ContentDelivery` と衝突(`Omni.Asteria` 内で解決できない) | 同名 | `ContentService` に改名 |
| 古いバンドルが出力に残る | 出力フォルダを消していなかった | ビルド前に作り直す |
| Web ビルドが `Kernel 'Reset' not found` で失敗 | 検証用の起動引数 `-nographics`(コンピュートが無い)。製品の不具合ではない | 引数を外した |
| Awake で「音声の無い台詞が 69 件」の警告が出る(配信ありのとき) | Awake の時点では `Pending` がまだ立っていない | 取得元の設定から判断する(`ExpectsDeliveredClips`)。修正後の Web で確認済み(配信ありは警告なし、`content=embedded` では警告が出る) |

## 未確認・次の段

- **キットのバンドル化**: 未実装。旧並行セッションは統合済みで、今回の統合作業では `Assets/Developer/Prototypes/Asteria/Kit` の配置・GUIDを維持し、バンドル化を開始しない。将来の手順: ① 置き場所・GUIDを確認後、`AsteriaContent.Plan()` へキットのテクスチャ・メッシュ・マテリアルのグループ(`Asteria.Kit.*`、ラベル `asteria-kit`)を足す。② Scene の `m_KitCatalog` を参照している 3 つの部品(ringDetail・landmarks・city)は、ビルド中の Scene のコピーから参照を外して、読み込み後に `Configure` し直す(各部品が遅れて渡されても動くかの確認が先。Awake／Start で使うなら配信待ちのゲートを使う)。③ ティア(`AsteriaKitTierScope`)の範囲とバンドルの範囲を一致させる。
- **船(Ship、36 MB)・BGM**: 同様に後続。
- **Scene 自体のバンドル化**: 上の設計判断 1。実験していない。
- **共通バンドルの版管理**: 複数デモが同じ共通バンドルを参照するときのカタログの組み方(共通を別カタログにして各デモが `LoadContentCatalogAsync` する案)。実装していない。
- **Content-Encoding(br/gzip)付きで配る場合**: 未検証。Pages では付かない前提。
- **実際の GitHub Pages 上での起動**: 未確認(公開していない)。特にバンドルの取得(Pages は Range の範囲外に 200 を返す、キャッシュは `max-age=600`)と、`Content/` の相対 URL の解決(サブパス `https://<user>.github.io/<repo>/` で動くか)。
- **Chrome でバンドルが温まった(2 回目以降)の動作**: 検証の Chrome は毎回新しいプロフィールのため、温まった状態は Windows でだけ確認した。
- **Web の起動の遅れ(確認済み、2026-10-22)**: 同じビルドを Chrome(実 GPU、新しいプロフィール)で `?content=remote` と `?content=embedded` で比べると、物語の開始はどちらも約 30 秒(`clock=4.5〜4.6s` が `t=33〜34s`)で同じ。起動の最初の数秒はフレームが 1〜2 秒かかる(都市の生成など、配信と無関係)ため、読み込みの完了(23 秒)はこの準備運転の間に済み、配信による遅れは見えない。
- **音が実際に出ること**: `AudioSource.isPlaying` と字幕・時計で確認した。耳での確認はしていない。
- **Web のコンソール**: 組み込みブラウザの確認で、`ScreenSpaceAmbientOcclusion` のリソースが見つからないというエラーが出ていた(Chrome の実行ではページのエラー 0 件)。配信とは無関係と思われるが、従来のビルドとの比較はしていない。
- **複数プラットフォームの同時公開**: `Content/<ビルド対象>/` で分けてあるので Windows 用と WebGL 用が同居できる(両方をビルドする手順は未整備)。
