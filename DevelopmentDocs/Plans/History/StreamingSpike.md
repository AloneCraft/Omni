# StreamingSpike: WebGPU(WebGL) 上のネットワークストリーミング前提の実測

2026-10-19 実施。Omni.Streaming の Unity 接続層（`HttpByteSource` / `FileStore`）の設計根拠を得るためのスパイク。調査と試作のみで、製品コードは変えていない。

- **Fact** = 実測で観測した事実、**Hypothesis** = 推測（未検証）、**Decision** = この結果から採る設計判断。
- 環境: Unity `6000.6.6f1`、WebGL / **WebGPU 単独**、圧縮なし、IL2CPP（ビルド時間最適化）。ブラウザは Chrome 152（Claude アプリ内ペイン、WebGPU あり）と Chrome 155（単独起動）。
- サーバー: ローカルの Python（HTTP/1.1・Range 対応・遅延注入・要求ログ付き。`Tools/Serve-StreamingSpike.py`）と、GitHub Pages（`https://pages.github.com/images/dashboard@2x.png`、435,382 B、HTTP/2、Fastly NRT、読み取りのみ）。
- 限界: ローカルサーバーは HTTP/1.1 のみ。Pages の数値は回線・CDN の状態でぶれる（同一条件で 2〜3 回の差が大きい）。モバイルは対象外（0.1.x の方針）。

## 結論（設計への落とし込み）

| 項目 | 決定 | 根拠 |
|---|---|---|
| 本文の受け取り | `DownloadHandlerBuffer.nativeData`（`NativeArray<byte>.ReadOnly`）を使う。`.data` は使わない | (a4) WebGL で使えコピー無し。`.data` は毎回コピーし 1 リクエストごとに GC が走る |
| 取得の判定 | `responseCode==206` かつ本文長が要求長と一致、で検査する。`Content-Range` は当てにしない | (a3) Pages は 206 でも `Content-Range` を読めない。範囲外は 416 でなく 200＋全体を返す |
| 同時要求数の既定 | **4**（上限 6）。固定 URL への同時要求は直列になるので「レーン」を付ける（下記） | (b1) |
| ブラウザ HTTP キャッシュ | 206 のキャッシュに依存しない。Cell の永続は自前の `FileStore` | (b2) |
| `FileStore`（IDBFS） | 書込み後に **自分で `FS.syncfs(false, cb)`** を呼ぶ。1 ファイルごとにせず、まとめて（デバウンス）呼ぶ | (c) |

## (a) Range と 206、nativeData

### a1〜a3: Range 付き UnityWebRequest

`UnityWebRequest.Get(url)` に `SetRequestHeader("Range","bytes=0-16383")` を付けるだけで動く。

| ケース | 同一オリジン（ローカル） | クロスオリジン（ローカル別ポート） | GitHub Pages |
|---|---|---|---|
| `bytes=0-16383` ほか（先頭・中間・末尾・1 バイト） | 206、本文＝要求範囲のみ、中身一致 | 同左 | 206、本文長一致（中身は全体取得と一致） |
| `bytes=N-`（終端なし） | 206 | 206 | 206 |
| 範囲外 | 416（`ProtocolError`、`responseCode==416`） | 416 | **200 で全体（435 KB）を返す**（416 ではない） |
| `Content-Range` を読む | 読める | 読める（サーバーが Expose した場合） | **読めない（null）**: Pages は `Access-Control-Expose-Headers` を返さない |
| CORS ヘッダー無し | — | `ConnectionError`、`responseCode==500`、本文 0 | — |

- **Fact**: 単一範囲の `Range` は Chrome 152/155 でプリフライトを起こさない（クロスオリジンのローカル別ポートで OPTIONS が 0 件）。
- **Fact**: Pages はプリフライト（OPTIONS）に **405** を返す。ブラウザの素の `fetch` で `Range: bytes=0-16383, 20000-30000`（複数範囲）を付けると `Failed to fetch`。つまり **複数範囲は使えない**、単一範囲は使える。
- **Decision**: 1 リクエスト 1 範囲。Cell の大きさは配信側の manifest から既知にし、`206` と本文長の一致を検査する。範囲外の可能性があるリクエストは Pages 相手では 200 全体取得になりうるので、長さ不一致を失敗として扱い、本文を捨てる。

### a4: nativeData と byte[] のコスト

`DownloadHandler.nativeData` は WebGL（WebGPU ビルド）で使え、内容もパターンと一致した。

| 本文サイズ | `.data`（コピー） | `nativeData` 参照取得 | `nativeData.CopyTo(再利用 byte[])` |
|---|---|---|---|
| 64 KB | 0.025 ms | 0 ms | 0.005 ms |
| 1 MB | 0.39 ms | 0 ms | 0.035 ms |
| 8 MB | 3.3 ms | 0 ms | 0.31 ms |

- 端から端（1 MB × 32 本、逐次）: 合計時間は `data` 283〜336 ms、`nativeData` 308〜317 ms と**差は誤差**。違いは **GC**: `data` は gen0 が 32 回、`nativeData` は 1 回。
- `.data` の 1 回あたりの管理ヒープ増加は本文サイズぶん（1 MB で約 21 MB / 20 回）。細切れ Cell を大量に受けるとヒープが膨らむ（**Hypothesis**: WebGL はヒープが縮まないので、この確保がそのままメモリ上限に効く）。
- **Fact**: `nativeData` は `UnityWebRequest` を `Dispose` すると無効になる。受け取ったら Dispose 前に使うか、自前バッファへ `CopyTo` する。
- **Decision**: `HttpByteSource` は `nativeData` を `ReadOnly NativeArray` のまま呼び出し側へ渡し（または再利用バッファへ `CopyTo`）、`byte[]` 経由を作らない。

### a5: DownloadHandlerScript

`DownloadHandlerScript` の `ReceiveData` は 64 KB 単位で複数回呼ばれた（8 MB で 128 回）。`downloadedBytes` もフレーム間で進む。ただしローカルでは 8 MB が約 27 ms で終わるため、増分受信の利点は回線の遅い環境でしか出ない（**Hypothesis**）。Cell は小さいので既定では `DownloadHandlerBuffer` を使い、大きな単体資産を逐次処理したくなったときの選択肢として残す。

## (b) 同時要求数とキャッシュ

### b1: 同時要求数（48 本 × 64 KB、サーバー遅延 100 ms 注入、Chrome 155、画面 120 fps）

| URL の与え方 | 同時 1 | 4 | 8 | 16 |
|---|---|---|---|---|
| **同じ URL**（Range だけ違う） | 5,200 ms | **4,867 ms** | 4,867 ms | 4,867 ms |
| 要求ごとに違うクエリ（`&q=i`） | 5,200 ms | **1,300 ms** | 833 ms | 817 ms |
| レーン（`&q=L(i%N)`、N=同時数） | — | **1,300 ms** | 833 ms | 817 ms |

- **Fact（重要）**: 固定 URL に Range 違いの要求を同時に出しても**直列に処理される**（同時 4/8/16 でもサーバー側最大同時数は 1〜2、各要求の p50 が 100 ms × 同時数に伸びる）。コルーチン方式でも `completed` コールバック方式でも同じ。
- **Fact**: Unity を介さない素の `fetch` でも同じ現象が再現した（同じ URL に 24 本 → 同時 1/4/8 で 2,492 / 2,433 / 2,433 ms、`cache:'no-store'` を付けるか URL を変えると 626 / 421 ms）。`Cache-Control` を `no-store`・`max-age=3600`・ヘッダー無し・`immutable` と変えても固定 URL では直列。強い ETag＋`max-age` のときだけ少し並列化（1,931〜2,153 ms）。
- **Hypothesis**: ブラウザの HTTP キャッシュが同一 URL のキャッシュエントリを要求間でロックしているため（Chrome の cache lock）。UnityWebRequest はキャッシュ無効化（`cache:'no-store'` 相当）を指定できない。クロスオリジンで `Cache-Control` 要求ヘッダーを付ける方法は、プリフライトが必要になるため未検証・Pages では不可（OPTIONS が 405）。
- **Fact**: URL を変えれば 4 本で約 4 倍（5,200→1,300 ms）。8 本で 833 ms。16 本は 8 本と同じ（HTTP/1.1 のホストあたり 6 接続の上限で頭打ち。サーバー側最大 7〜10 は待機中の接続を含む）。
- **Fact**: 遅延 0 ではフレーム駆動が支配的。同時 1 は 113 req/s（=画面の 1 フレームに 1 本。約 8.3 ms/本）、4: 411、8: 960、16: 1,420 req/s（64 KB 本）。1 MB 本では 109 → 320 → 383 MB/s（同時 1/4/8）。完了の処理は毎フレーム単位で、同時 1 は 1 フレームに 1 本までしか進まない。
- **Fact（重要）**: ペインが非表示（バックグラウンド）だと `requestAnimationFrame` が約 1 fps に落ち、1 本あたり約 1 秒かかった（ローカルサーバー、遅延 0）。ストリーミングは**タブが前面にある間だけ前に進む**前提にする。
- **Pages（HTTP/2、遅延は実回線）**: 固定 URL で同時 1/4/8/16 → 1,058 / 625 / 583 / 608 ms（48 本 × 8 KB、約 22 ms/本）。固定 URL でもある程度並列化する（HTTP/2＋ETag の影響と思われる、**Hypothesis**）。一方、クエリを変える方式は**遅くなる**（レーン 4: 1,158 ms、8: 4,608 ms、ばらつき大。要求ごとに変える方式は同時 1 で 17,091 ms）。**Hypothesis**: クエリ違いは CDN（Fastly）のキャッシュ鍵が別になり、初回がオリジンまで行くため。
- **Decision**:
  - 既定の同時要求数は **4**、上限 **6**。
  - 自前のサーバー・CDN（クエリ違いでも CDN キャッシュ鍵を気にしない、または Cell を別オブジェクトとして置く）では、レーン方式（`?lane=0..N-1` を付ける）で並列化する。レーン数＝同時数。`HttpByteSource` に `LaneQuery` オプション（オン/オフ）を持たせる。
  - GitHub Pages のように Range 取得する URL を固定したい場合は `LaneQuery` を**オフ**にして同時 4（直列に近い挙動と、HTTP/2 での軽い並列化を許容）。Cell を個別ファイルに分けて配信できるなら、そのほうが並列化と CDN キャッシュの両立ができる。
  - 同時 1 は避ける（フレーム駆動でスループットが頭打ちになる）。

### b2: ブラウザの HTTP キャッシュは 206 を保持するか

ローカルサーバーで、同じ URL に 0-16383 を 2 回、別範囲、1 秒後に再要求、全体 GET、全体後の再要求、全体に含まれる小範囲、の順に要求し、サーバーのログで「通信に出たか」を数えた（Chrome 155）。

| 応答の `Cache-Control` | 同じ範囲の 2 回目 | 全体 GET のあとの範囲要求 |
|---|---|---|
| `no-store` / ヘッダー無し | サーバーへ出る | 出る |
| `max-age=3600`（ETag 無し） | **出る**（206 は保持されない） | **出ない**（全体 200 がキャッシュされ、そこから範囲を返す） |
| `max-age=3600` ＋ 強い ETag | **出ない**（206 が保持される）。別範囲は出る | 範囲による（実測は 0-16383 が出て、1000-2000 は出ない） |
| `public, max-age=31536000, immutable` | 出る | **出ない** |
| クロスオリジン（CORS あり、`max-age`/`immutable`） | 同じ | 同じ |

- **Fact**: 「範囲だけを繰り返し取る」用途で 206 がキャッシュされるのは、強い ETag を付けた場合に限られ、再現性は応答ヘッダーに依存する。
- **Fact**: GitHub Pages（ETag＋`max-age=600`）では、同じ範囲の 2 回目が速かった回（8 ms / 3 ms）と遅かった回（283 ms）があり、**一貫しない**。
- **Decision**: ブラウザの HTTP キャッシュに 206 の永続を期待しない。取得済み Cell は `FileStore`（下記）に自前で持ち、起動後は `FileStore` を先に引く。

## (c) persistentDataPath と FS.syncfs

`Application.persistentDataPath` は `/idbfs/<ハッシュ>`（今回 `/idbfs/868d72495b7d63175cfbaed4ef4dd9ea`。2 つのブラウザで同じ文字列）。IndexedDB のデータベース名は `/idbfs`。

| 手順 | 結果 |
|---|---|
| `File.WriteAllBytes`（1 MB）後、8 秒待ち、`FS.syncfs` を**呼ばず**にリロード | **ファイルは消えている**（IndexedDB 側にも無い。8 秒待っても自動では書かれない） |
| 別のファイルを書いて `FS.syncfs(false)` を呼び、リロード | **残る**（長さ・中身とも一致） |
| 1 / 16 / 64 MB を書いて 1 つずつ `syncfs` し、リロード | すべて残る（64 MB も中身一致） |

2 回の再現: Claude アプリ内ペイン（Chrome 152）と、永続プロファイルの単独 Chrome 155 で結果は同じ。

- **Fact**: `syncfs` 後の `FS` は `syncfs(false)`（メモリ → IndexedDB）。起動時の IndexedDB → メモリは Unity が自動で行う（リロード後に残っていた）。
- **`syncfs` の所要時間**（単独 Chrome 155 / アプリ内ペイン）: 1 MB: 131 / 16 ms、16 MB: 115 / 52 ms、64 MB: 482 / 151 ms。すでに約 81 MB を抱えた状態で 1 KB のファイルを足したときは **1.5〜3 ms**（変更分だけを書く）。
- **Fact**: 64 MB の読み戻し（`File.ReadAllBytes`）は 8〜21 ms（メモリ上のため）。
- **Fact**: `navigator.storage.estimate()` の `usage` は、約 81 MB を書いたあとでも約 10 MB しか示さなかった（見積りは当てにならない）。`quota` は単独 Chrome で約 10.7 GB、アプリ内ペインでは約 818 GB。`persisted=false`。
- **Hypothesis（未計測）**: IDBFS は起動時に全ファイルをメモリへ読むので、キャッシュが大きいほど起動が遅くなり、メモリ（WASM ヒープ）も食う。また、タブを閉じる直前の `pagehide` で `syncfs` が間に合うかは未検証。
- **Decision（`FileStore`）**:
  1. 書込みは `File.WriteAllBytes`（または一時ファイル→移動）で行い、直後に `FS.syncfs` を自動で期待しない。
  2. 書込みを溜め、**数秒のデバウンス**（例: 最後の書込みから 2 秒、または未同期が 16〜32 MB を超えたら）で 1 回だけ `FS.syncfs(false, cb)` を呼ぶ。差分だけなので、頻繁でも小さい差分は安い（1.5〜3 ms）。
  3. `syncfs` が失敗/未完了のあいだは「永続済み」とみなさない（`FileStore` の存在確認は、同期完了後に有効になる）。
  4. キャッシュ総量の上限を設け（既定は数百 MB 程度から調整）、メモリ・起動時間は別途計測してから確定する。
  5. `jslib` から `FS.syncfs` を呼ぶ（`Spike_SyncFsStart` と同じ方式。C# 側は状態をポーリング）。

## (d) 実 GitHub Pages に置いた 8 MB での通し取得（2026-10-19）

`https://alonecraft.github.io/omni-streaming-spike-test/`（公開リポジトリ `AloneCraft/omni-streaming-spike-test`、Pages は main のルート、Unity ビルド（Brotli＋展開フォールバック）と `pat8m.bin`（8 MiB の検証用パターン）だけを置いた検証用）。Unity ページも同じ Pages から配信し、同一オリジンで 64 KB の Range を 128 本、順に全部取って中身を検証した（単独 Chrome 155、各条件 2 回測定、`s1` 試験）。

| URL の与え方 | 同時 1 | 同時 4 | 同時 8 |
|---|---|---|---|
| 同じ URL | 3,026 / 6,744 ms | 1,999 / 2,171 ms | 2,166 / 1,804 ms |
| レーン（`&q=L(i%N)`） | 3,244 / 3,105 ms | **1,035 / 1,696 ms** | **747 / 972 ms** |

- **Fact**: 128 本すべて 206、本文は 8 MiB 全体で中身一致（不一致 0、エラー 0）。1 本の p50 は同時 1 で約 19 ms（実回線の RTT）、スループットは同時 1 で約 2.6 MB/s、レーン 8 で 8〜11 MB/s。
- **Fact**: ここでは (b1) の「Pages ではレーンが逆効果」は再現せず、レーンが有利だった（各レーンの初回だけ CDN ミスで、128 本中の 8 本に収まったため）。クエリを変える方式の損得は、「1 URL あたりの要求数」が多いほどレーン有利、少ないほど CDN ミスが効く、と読める（**Hypothesis**）。前節の Decision（既定 4、レーンはオプション）は変えないが、**Pages でも 64 KB 級の連続取得ならレーンを推奨**に改める。
- **Fact（重要）**: Pages は圧縮できる本文（パターンデータは 8 MiB → 94,697 B）に `Content-Encoding: gzip` を付ける。
  - Range だけを新しい URL に出す限り、圧縮なしの 206 が正しく返る（`Content-Range: bytes 65536-131071/8388608`、中身一致）。
  - **同じ URL に Range なしの GET を先に出すと**、以後その URL への Range 要求が壊れる（`Failed to fetch`、または 200 で全体を返す、`Content-Range` が圧縮後の長さ 94,697 になることもある）。curl で `Accept-Encoding: gzip` を付けて Range を出すと、範囲が**圧縮後の表現に対して**適用された（`bytes 65536-81919/94697`）。
  - **Decision**: Cell の URL には Range なしの GET を出さない（manifest は別 URL）。サイズが事前に分かる範囲だけを取る。配信側で圧縮が掛かりにくい形式（すでに圧縮済み、または拡張子/Content-Type を圧縮対象外にする）にしておく。
- **Fact**: `.unityweb`（Brotli）のビルドは Pages では Content-Encoding なしの octet-stream で配信され、Unity の展開フォールバックで動いた（ページは起動し、`s1` の試験が走った）。

再現: `node Tools/Invoke-StreamingSpikeBrowser.mjs "run=a3,s1&pages=https://alonecraft.github.io/omni-streaming-spike-test/pat8m.bin" out.json --base https://alonecraft.github.io/omni-streaming-spike-test/index.html`

## 再現手順

```text
# 1. ビルド（共有 Editor は使わず、最小の別プロジェクト G:\Unity\6.6\OmniStreamingSpike を使う。約 1.5〜3 分。メモリ 80% 以上なら待つ）
powershell -File Tools/Build-StreamingSpike.ps1
# 2. サーバー（8081 = ビルド配信＋データ、8082 = 別オリジン）
python -I Tools/Serve-StreamingSpike.py Build/StreamingSpike/WebGPU 8081 8082
# 3. ブラウザ（単独 Chrome を起動して window.__spike を JSON へ保存。前面で動くので rAF が止まらない）
node Tools/Invoke-StreamingSpikeBrowser.mjs "run=a1,a2,a2n,a3,a4,a5,b2,b2x,b2p&x=http://127.0.0.1:8082" Logs/StreamingSpike/results/a_b2.json
node Tools/Invoke-StreamingSpikeBrowser.mjs "run=b1,b1p&x=http://127.0.0.1:8082" Logs/StreamingSpike/results/b1.json
# (c) は同じ --profile でリロードをまたぐ
P=Temp/spike-chrome-c
node Tools/Invoke-StreamingSpikeBrowser.mjs "run=c0,c1" out1.json --profile $P
node Tools/Invoke-StreamingSpikeBrowser.mjs "run=c2"    out2.json --profile $P
node Tools/Invoke-StreamingSpikeBrowser.mjs "run=c3,c4" out3.json --profile $P
node Tools/Invoke-StreamingSpikeBrowser.mjs "run=c5"    out4.json --profile $P
```

- コード: `Assets/Developer/Prototypes/StreamingSpike/`（`Runtime/StreamingSpike.cs`、`Runtime/Plugins/WebGL/StreamingSpike.jslib`、`Editor/StreamingSpikeBuilder.cs`）。Scene は `StreamingSpikeBuilder` がビルド時に生成する（Camera と `StreamingSpike` のみ）。
- `Tools/` は追跡しないローカル専用のため、スクリプトは git に出ない（`Serve-StreamingSpike.py`、`Build-StreamingSpike.ps1`、`Invoke-StreamingSpikeBrowser.mjs`）。
- 試験の出力は `Logs/StreamingSpike/results/*.json`（追跡外）。
- 注意: Claude アプリ内のブラウザペインが非表示だとページの `requestAnimationFrame` が約 1 fps になり、Unity の UnityWebRequest 完了が 1 本約 1 秒に伸びる（上記）。レイテンシを測るときは単独 Chrome（`Invoke-StreamingSpikeBrowser.mjs`）を使う。

## 未検証

- `Cache-Control` 要求ヘッダーなどで固定 URL の直列化を避けられるか（同一オリジンのみ可能性あり）。
- HTTP/2 のローカルサーバーでの同時要求数（Pages だけで観測したため、CDN の影響と切り分けられていない）。
- IDBFS のキャッシュ総量と起動時間・WASM ヒープ使用量の関係、`pagehide` 時の `syncfs`。
- Firefox / Safari（WebGPU 単独の Unity 6.6 の対象は Chrome 系を想定）。
