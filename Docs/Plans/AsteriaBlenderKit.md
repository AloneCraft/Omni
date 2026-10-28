# Asteria の Blender キット（基礎メッシュ + 基準テクスチャ）と容量ティア

Asteria の都市の近景を、**Blender で基準テクスチャと基礎メッシュを作り、間をプロシージャルで補完する**方式にする（2026-10-18 のユーザー判断。旧方針は「Blender のメッシュは取り込まない」。`AsteriaDesign.md` の「範囲」に反映済み）。
配置と建物の種類・寸法は従来どおり `AsteriaCityGrammar`（seed から決定論的）が決める。キットは「その建物をどんな形・質感で描くか」だけを持つ。移民船はユーザーのモデルを取り込む従来の扱いのまま（`AsteriaDesign.md`「移民船」）。

進め方は段階制で、各段階の後にユーザーが Blender のレンダー画像で確認する（Asteria の既存ルール）。

| 段階 | 内容 | 状態 |
|---|---|---|
| M1 | パイプライン、容量ティア、予算検査、建物 2 種（tower・slab）× 変種 4 + トリムシート 1 組 | 済み（2026-10-18 にレンダー画像をユーザーが確認） |
| M2 | 残り 8 種（court・stepcourt・block・terrace・civic・hall・campus・works）、リングの 1 区画、スパイア、副塔 | 済み（2026-10-18 にレンダー画像をユーザーが確認） |
| 統合 | 近景の表現として VirtualObject の詳細に載せる（`AsteriaVirtualObject.md`）。遠景は従来の箱のまま | **都市の建物（10 種）は済み**（2026-10-18、下の「統合」）。リング・スパイア・副塔（`instance`）は未着手 |

## 参照画像の読み取り

主参照は `G:\Blender\AI\Gemini_Generated_Image_8fw94o8fw94o8fw9.jpg`（軌道 300 km と深宇宙 10 万 km の 2 枚）。補助は `G:\Blender\AI\OpenAI\output\AsteriaProcedural\*.png` と `G:\Blender\AI\OpenAI\scripts\asteria_procedural_city.py`（既存の Blender 手続き都市）。

画像から読み取って採用した特徴（テクスチャ・材質・形に反映）:

- 灯りは橙が主、白が従で、面に対して点在する（面が明るくなりすぎない）。参照画像の「暗い金属質の地表」は、反射を持たない `AsteriaStructure` では黒く沈むので採らない（「材質の明るさの規約」）。
- 回路基板のように区画された地表（トリムシートの回路帯。屋根と地面に使う）。
- 縦に長い塔と、板状の低層棟が混在する。

M2 で形にした特徴: リング（トラスの 1 区画）、中央スパイアと副塔。まだ採用していない特徴: 軌道エレベーター（索）、区画ごとの大きな回路状の地割り（これは配置側の文法の仕事）。

### パレット

色は sRGB の値で持つ（`build_kit.py` の `C_*`）。値は見えている明るさ（拡散の反射率）そのもので、大きな面の金属度は 0.1〜0.2 に抑える。帯ごとの平均は `finish` が `BAND_TARGET` へ較正するので、表の値は帯の中の比を決める。

| 名前 | sRGB | 用途 |
|---|---|---|
| 外装 | (0.62, 0.65, 0.70) | 壁・パネルの地（塗装の金属・セラミック。金属度 0.1） |
| 明るい外装 | (0.76, 0.78, 0.81) | 窓台・リブ・フィン・見切り |
| 枠 | (0.50, 0.53, 0.58) | 窓枠・方立（金属度 0.2） |
| ガラス | (0.42, 0.50, 0.60) | 窓（金属度 0、粗さ 0.06。映り込みの無い経路でも窓と読める明るさ） |
| 凹み | (0.22, 0.24, 0.27) | 通気口の奥 |
| 擦れ | (0.88, 0.88, 0.88) | 縁の摩耗（素地の金属）・鋲 |
| 屋根 | (0.38, 0.39, 0.42) | 帯 5 の板。配線は銅 (0.62, 0.48, 0.32) |
| 警告 | (0.90, 0.48, 0.12) | 帯 7 の縞 |
| 橙の灯り | (1.00, 0.52, 0.14) | 窓・回路・扉のランプの発光（灯りの 70%） |
| 白の灯り | (0.82, 0.90, 1.00) | 窓・縦の灯りの発光（灯りの 30%）、帯 7 の灯りの線 |

灯りの密度（窓の点灯率）: 通常窓 15%、細い窓 10%、フィン 25%。灯った窓の色は、ガラスに灯りの色を 5% だけ混ぜる（昼の灯りは 0.03 倍に弱まるので、窓の色が灯りの色だと昼に橙の四角に見える）。発光テクスチャは 0〜1 で、HDR の強さは材質側で掛ける（Blender の look-dev は昼 0.12・夜 2.0）。

### 材質の明るさの規約（Blender と Unity で同じに読む）

- `AsteriaStructure` は環境の映り込みを持たず、金属度で拡散を 0.35 倍まで弱めるだけ（Blender の Principled は金属度 1 で拡散が 0）。暗い金属のシートは Blender では黒く、Unity では倍率（以前の `AlbedoGain` 140）で持ち上げた明るい灰に見え、同じ材質に読めなかった。
- そこで BaseColor は見えている明るさで描き、Unity の材質の倍率は 1（`AsteriaKitCatalogBuilder.AlbedoGain`）にする。帯ごとの平均（線形の輝度 × (1 − 0.65 × 金属度)、Kind 3 の式）は `kit.json` の `sheet.bandAlbedo` で、以前の Unity 上の見え方（基本の壁の明るさへ較正済み）の実測値: 窓の壁 A 0.367・B 0.315、パネル 0.353、フィン 0.399、基部 0.344、屋根 0.118、設備 0.380、縁 0.487。`AsteriaKitTests.TrimSheetIsAuthoredAtTheVisibleAlbedoAndTheMaterialReadsTheNormalMap` が PNG から確かめる（許容 3%）。
- AO（ORM の R）は Blender の Principled に入口が無いので、look-dev の材質（`kit_material`）は 0.7 の重みで色へ掛ける（Unity は直射に 0.54、空の光に 0.9 の重み）。

### 細部（高さから法線・AO・摩耗）

- 高さは面取りの断面（`Sheet.bevel`: 縁から 1〜5 cm で上がる）で描き、法線に面の幅を持たせる。目地は V 字の溝（`groove_x`・`groove_y`）、鋲・ボルトは半球（`dome`）。
- 帯ごとの細部: 窓の壁 A は枠の見込み 6 cm・十字の方立・窓台・腰壁の割り、B は面取りしたリブと奥まった細い窓、パネルは 2 m 角の板（厚み 1.5 cm）・鋲・羽根のある通気口・点検口、フィンは厚さ 6 cm の面取りしたフィンと継ぎ目、基部は半円のリブ・奥まった扉と枠、屋根は 2 m 角の板の目地と銅の配線、設備は継ぎ手のある配管と面取りした箱、縁は灯りの筐体と警告の縞。
- `finish` が足すもの: 塗装の肌（0.6 mm）、曲率による縁の擦れ（まだら）と凹みの汚れ、雨だれ（`streaks`: 窓台・帯の上端から下へ）、大きな尺度の色と粗さのむら。雑音はどれも水平に 32 m で巻く（帯を繰り返しても継ぎ目が出ない）。
- 法線は接空間・OpenGL の +Y（v の増える向き）。面取りの上の縁で G > 0.5、右の縁で R > 0.5 になることを確かめた。

## キットの規約

出力（`Blender~/build_kit.py` → `Assets/Omni/Development/Asteria/Kit/`）:

| ファイル | 内容 |
|---|---|
| `Textures/T_AsteriaTrim_{BaseColor,Normal,ORM,Emission}.png` | トリムシートのマスター（4096²）。ORM は R = AO、G = 粗さ、B = 金属度（`AsteriaStructure` の移民船の種別と同じ） |
| `Models/<Type>_V<n>.fbx` | 建物の型 × 変種。根（`<Type>_V<n>`）の子に `_LOD0`〜`_LOD2` を持つ（Unity が LODGroup にできる） |
| `kit.json` | 型ごとの公称寸法・適合範囲（fit）・LOD ごとの三角形数と境界、UV の規約、各ファイルの SHA-256（時刻を含まない） |
| `AsteriaKitTrim.mat`、`AsteriaKitCatalog.asset` | Unity 側で作る共通の材質（`AsteriaStructure` の種別 3）と、全変種・全 LOD を持つマスターのカタログ |

座標と単位: メートル。建物の原点は足元の中心。Blender の Z up から Unity の Y up へ変換して書く（Unity の取り込みで高さ・幅・奥行き・足元が `kit.json` と一致することをテストで確認）。

### トリムシート

- 8 帯 × 4096 px。1 m = 128 px、1 帯 = 4 m（= 1 階）、水平は 32 m で繰り返す（u だけが繰り返せる）。
- 帯: 0 窓の壁 A（2 m 間隔の窓）、1 窓の壁 B（0.5 m 間隔の細い窓）、2 金属パネル、3 縦のフィン（縦に伸ばしても破綻しない。LOD2 の壁に使う）、4 基部（リブ・扉）、5 回路（屋根・地面）、6 配管と設備、7 見切り（無地・白い灯りの線・警告の縞の 3 区画）。
- UV の規約: 壁は 1 階 1 枚の帯で、`u = (辺の長さ m + 2 m の倍数のずれ) / 32`、v は帯の区画。階ごとに u をずらして同じ灯りの並びが縦に揃わないようにする。屋根は奥行き 4 m ごとの帯に分けて同様に敷く（v を繰り返せないため）。帯の上下に 6/512 の余白を取る。
- 既知の制約: 帯が 1/8 の高さなので、低い mip（1024 px の web ティアで 1 帯 128 px）では隣の帯が mip で混ざりうる。M1 のプレビューでは目立たないが、実機（Player）での確認は未了。

### 形と LOD

建物の形は、grammar の `Parts`（建物の型を箱の集まりに展開する）と同じ展開から作る。幅は線の向き（along）、奥行きは直交（across）。キットの x = along、y = across。

| 型 | 公称の大きさ（幅 × 奥行き × 高さ） | 変種 | grammar との対応 |
|---|---|---|---|
| Tower | 80 × 80 × 200 m（基壇 5 階 + 塔身 48 × 48、総 50 階） | V0 単純な塔、V1 3 段のセットバック、V2 面取り + フィン、V3 双子の塔 + 連絡橋 | tower（基壇 + 塔身） |
| Slab | 96 × 36 × 60 m（15 階） | V0 窓の壁、V1 細い窓 + 機械パネルの妻壁、V2 縦フィンの短辺 + 出っ張り、V3 段状の屋根 | slab |
| Court | 96 × 96 × 40 m | V0 窓の壁、V1 細い窓、V2 南北と東西で壁を替える、V3 フィンの壁 + 太い棟（棟の幅比 0.22〜0.34） | court（4 棟が中庭を囲む） |
| StepCourt | 96 × 96 × 48 m | court と同じ 4 変種の壁。棟の高さが 1.0・0.7・0.85・0.85 倍 | stepcourt |
| Block | 64 × 64 × 60 m | 塊（0.8）+ 一回り小さい冠（0.7 倍、0.2）。壁と冠の帯を変種で替える | block |
| Terrace | 96 × 72 × 36 m | 奥行きを 3 分割し、高さが 1・2/3・1/3 | terrace |
| Campus | 96 × 96 × 29 m | 四隅の 4 棟（高さは 0.8〜1.2 倍で変種ごとに固定） | campus |
| Civic | 80 × 80 × 44 m | 本体（0.7 倍）+ 四隅の小塔 + マスト | civic |
| Hall | 96 × 64 × 18 m | 低く広い 1 棟 + 天窓（V2 は採光塔 2 本） | hall |
| Works | 80 × 60 × 34 m | 工場の 1 棟 + 屋上設備・煙突・配管 | works |
| RingBay | 40 × 240 × 23 m（X = 接線、Z = 幅、Y = 厚さ） | V0 トラスの 1 区画、V1 中央にハブ | rings の truss（実物 A: 4,000 × 24,000 × 2,000 m の 1/100。6 弦材、節、Warren 形の斜材、側面の柱、標識灯、回路の板） |
| Spire | 38 × 38 × 120 m | V0 4 段 + 冠 + 8 本の控え壁、V1 壁を替え 4 本 | centralSpire（実物 12,000 m の 1/100。段は `AsteriaWorld.json` の tiers） |
| SubSpire | 14 × 14 × 64 m | V0 64 m、V1 48 m（3 段 + 冠） | secondaryHeights（6,000〜3,200 m の 1/100 の範囲） |

| LOD | 内容 | 画面の高さの目安 |
|---|---|---|
| LOD0 | 全部（各階の縁の出っ張り、縦のフィン、屋上設備、マスト、リングの斜材と柱） | 0.30 以上 |
| LOD1 | 壁は 1 階 1 枚の帯、屋上設備とマストは残す。3D の細部は無し（リングは弦材と節と板） | 0.10 以上 |
| LOD2 | 壁は面ごとに 1 枚（帯 3 の縦の灯りを伸ばす）。屋根は帯のまま（リングは箱 1 つ） | 0.02 以上 |

`kit.json` の型には `placement` がある。`facade` の型（建物 10 種）は、実際の都市の建物に合わせて Unity が外装を実寸に敷くので（下の「統合」）、FBX は作者の確認用・Blender 側の検証用で、**ビルドに入れない**（カタログは外装の様式 `facade` だけを持つ）。`instance` の型（リング・スパイア・副塔）は FBX のメッシュを一様に拡大して置く（カタログがメッシュを持つ）。

三角形数（LOD0 / LOD1 / LOD2。`kit.json` の実値）:

| 型 | 変種ごとの三角形数 |
|---|---|
| Tower | V0 2,454 / 534 / 98、V1 2,346 / 546 / 144、V2 1,666 / 866 / 132、V3 4,176 / 856 / 130 |
| Slab | V0 738 / 178 / 34、V1 168 / 168 / 34、V2 448 / 168 / 34、V3 1,722 / 402 / 102 |
| Court | V0 1,872 / 432 / 136、V1 440 / 440 / 144、V2 1,912 / 472 / 136、V3 388 / 388 / 132 |
| StepCourt | V0 1,872 / 432 / 136、V1 1,916 / 476 / 140、V2 432 / 432 / 136、V3 1,916 / 476 / 140 |
| Block | V0 646 / 206 / 90、V1 646 / 206 / 90、V2 646 / 206 / 90、V3 206 / 206 / 90 |
| Terrace | V0 840 / 240 / 84、V1 210 / 210 / 84、V2 870 / 270 / 84、V3 240 / 240 / 84 |
| Campus | V0 968 / 288 / 144、V1 1,160 / 320 / 144、V2 920 / 280 / 144、V3 320 / 320 / 144 |
| Civic | V0 816 / 496 / 142、V1 826 / 506 / 142、V2 806 / 486 / 142、V3 816 / 496 / 142 |
| Hall | V0 244 / 124 / 48、V1 104 / 104 / 48、V2 104 / 104 / 48、V3 244 / 124 / 48 |
| Works | V0 134 / 134 / 56、V1 166 / 166 / 66、V2 154 / 154 / 76、V3 134 / 134 / 66 |
| RingBay | V0 496 / 312 / 10、V1 530 / 322 / 10 |
| Spire | V0 344 / 344 / 64、V1 296 / 296 / 64 |
| SubSpire | V0 130 / 130 / 42、V1 94 / 94 / 38 |

寸法の適合（`kit.json` の型ごとの `fit`）: 建物は水平 0.75〜1.35 倍、垂直 0.6〜1.6 倍までの拡縮を想定する（窓の縦横比が崩れすぎない範囲）。リング・スパイア・副塔は実物の 1/100 で作るので、50〜150 倍（一様）で使う。grammar の W・D・H との対応づけ（スケールの決め方、基壇の比）は統合の段階で決める（未定）。

キットの足元（幅・奥行き）は grammar の箱の展開の足元と、6% + 1 m の範囲で一致する（テストで確認。出っ張りは敷地の後退の内側に収める）。高さは設備・マスト・煙突・天窓ぶんが加わる（hall・works・campus は高さを比べない）。

## 統合（都市の建物の外装）

### 調査: 実際の建物はキットの公称寸法より大きい

実証都市（`city.plan.demo`、建物 12,363 棟）の建物の大きさを、grammar の `Parts` の基になる値（W・D・H）で調べた。公称寸法に対する比（中央値）:

| 型 | 棟数 | 幅（W） | 奥行き（D） | 高さ（H） | 公称の拡縮の範囲（0.75〜1.35 / 0.6〜1.6）に収まる割合 |
|---|---|---|---|---|---|
| court | 4,124 | 0.69 | 0.72 | **4.2** | 2% |
| stepcourt | 1,959 | 0.69 | 0.71 | **4.1** | 2% |
| slab | 1,646 | 0.84 | （0.45 倍して使う） | **3.3** | 0% |
| block | 1,056 | 0.89 | 0.92 | **4.2** | 2% |
| hall | 1,032 | 0.77 | 1.40 | **5.3** | 1% |
| campus | 730 | 1.48 | 1.51 | **4.7** | 4% |
| terrace | 702 | 0.77 | 1.22 | **4.2** | 3% |
| civic | 429 | 0.89 | 0.91 | **5.9** | 6% |
| tower | 405 | 1.47 | 1.53 | **2.4** | 3% |
| works | 280 | 2.01 | 2.68 | 1.4 | 0% |

高さは中央値で公称の約 4 倍（塔で 478 m、中庭型で 169 m など。寸法表の中央都市区の高さの中央値 350 m・最大 3,000 m）。メッシュをそのまま拡縮すると窓が縦に 4 倍へ伸びて潰れる。

### 決定: 壁と屋根は Unity が実寸に敷く

2026-10-18 の判断（技術的に妥当な選択肢の中から、窓を潰さず grammar の寸法を守るものを採った）。

- **壁と屋根**: Blender の規則（`build_kit.py` の `wall`・`roof`）を同じ数値で C# に置き（`AsteriaKitFacade`）、grammar の箱（`AsteriaCityGrammar.Parts`）へ寸法ちょうどに敷く。壁は 1 階 1 枚の帯（箱の高さ ÷ 4 m を丸めた階数で割るので、階の高さは 4 m に近い値で、箱の高さを変えない）、屋根は奥行き 4 m ごとの帯。u は階ごとに 2 m の倍数のずれ（建物の鍵と箱の番号から決まる）。v は帯の中だけ（余白 6/512）。地上階は基部の帯、最上部の数階は機械階の帯、残りは変種の壁の帯。
- **変種の違い**: 帯の選び方（`kit.json` の型ごとの `facade`: wall・top・topFloors・plinth・roof）。型の massing（段・双子・面取りなど）は grammar の箱が決めるので、Blender の変種の massing は使わない。
- **ティア**: マスター番号（建物の鍵だけで決まる）→ 採用した変種への写像だけが変わる。形・配置は変わらない（テストで確認）。ティアの変種の数は「使う帯の様式の数」になり、メッシュの容量には効かない。効くのはテクスチャの最大サイズ（1k / 2k / 4k）。
- **FBX（建物）**: 作者の確認用・Blender 側の検証用。ビルドに入れない。LOD0 の 3D の細部（各階の縁の出っ張り・縦のフィン）は、実寸の箱へ視点の近くだけ Unity が足す（下の「近景の細部」）。設備（屋上のマスト・煙突など）は基本の区画の詳細（`AsteriaCityDetailKit`）が受け持つので、キットでは足さない。

### 実装

- 表現: `AsteriaCityKitShell`（`IVirtualRepresentation`）。区画ごとに Prepare でメッシュを作り（`AsteriaCityModel.TileShellBuilder`: 建物の箱 1 つずつ、予算 3 ms）、Show で区画の集まり（`AsteriaTileSet`、キットの材質）へ渡す。**基本の区画の箱は残る**（外装は壁を `WallOutset` 0.4 m 外へ、屋根を `RoofLift` 0.15 m 上へ出して重ねる。外装が無い・失敗しても基本の区画が見える = Fail Closed）。
- 段: `AsteriaCity` が、基本の区画が作られている区画ごとに Virtual Object を持つ。段 0 = 描かない、段 1 = 外装。上がる大きさは区画の 1 辺が画面で `ShellEnterPixels`（4,000 画素。2 km の区画で約 470 m 以内。ヒステリシス 1.25 倍で、実際に上がるのは約 380 m 以内）。入口の手前（0.8 倍）から表現を持ち始め、離れたら手放す。
- 遠景は外装を持たない。面ごとに 1 枚へ縮めた LOD（帯 Fins の縦の灯りを伸ばす）も試したが、夜は灯りが細い線に潰れて基本の壁より暗くなったので持たない。基本の区画のシェーダーが描く窓の平均のほうが、遠くでは安定して明るい。
- チャンク: 区画 1 つは約 15 万三角形・約 46 万頂点・約 22 MB なので、建物の切れ目で頂点 4 万ごとのメッシュ（チャンク）に分けて作る。1 つのメッシュにすると、生成・転送だけで Editor で 1 フレームが約 345 ms 止まった。チャンクにして、1 回の Prepare の最長は約 20 ms（Editor、合計 約 160 ms、8 チャンク）。
- カタログの参照: `AsteriaCity` が Scene で参照するのはマスター（`AsteriaKitCatalog.asset`）。ビルドでは、ティアの採用結果が preloaded assets に入り、読み込まれると `AsteriaKitCatalog.Current` になってマスターより優先される。`AsteriaSceneBuilder` が配線する。マスターの `instance` の型（リング・スパイア・副塔）のメッシュはティアに関わらずビルドに入る（約 0.2 MB。テクスチャが容量の大半）。
- 材質: `AsteriaKitTrim.mat`（`AsteriaStructure` の種別 3、`_AsteriaStructure.y = 1` で UV をそのまま使う）。`_AsteriaStructureColor` は `AsteriaKitCatalogBuilder.AlbedoGain`（1。テクスチャが見えている明るさで描かれている。「材質の明るさの規約」）、法線マップは `_ShipNormalMap`（`T_AsteriaTrim_Normal`）。BRG の sidecar は材質の変更に追従しないので、変えたら Scene を再生成する（`build`）。
- シェーダー: `AsteriaStructurePass.hlsl` の種別 3（`y = 1`）で、灯りの消えた地区（頂点の Tag < 0）の窓の灯りを基本の壁と同じ `AsteriaAwakeActivity` に比例させる。移民船（`y` が 0・2、Tag が 0）には影響しない。
- 自動化: `Tools/Invoke-Asteria.ps1 -Command kitshell:on|off|status|diag`（`citydetail:<距離>:<方位>:<仰角>` で同じ区画へカメラを置く。`diag` は区画ごとの段・三角形・チャンク・描画の状態・Prepare の最長を返す）。

### 確認（2026-10-18、Windows D3D12 の Editor）

- 名所の塔に近い区画（建物 104 棟）で、300 m・仰角 15° から、外装あり・なしを昼と夜で撮った。外装あり: トリムシートの窓の列（橙・白の灯り）・地上階の入口・機械階が実寸で見え、基本の壁のブロック状の窓と置き換わる。同じ視点・同じ時刻で外装なしを撮って対象が実際に描かれていることを確認した（外装は 8 チャンク・153,302 三角形、描画の renderer 8 つ）。
- 昼は暗い金属の街だった（基本の壁より暗い。2026-10-22 に基本の壁と同じ明るさへ揃えた。「外装の明るさ」）。夜は灯りが基本の壁より控えめで細かい。
- 800 m（`ShellEnterPixels` の外）では外装は出ず、基本の区画のまま。

### 外装の明るさ（基本の壁に揃える。2026-10-22）

- 症状: 日陰の面で、外装が基本の壁より暗い（Player の撮影で外装あり 0.010、外装なし 0.097。画像の右の建物の日陰、線形の輝度の平均）。日向の面は逆に白く飽和していた。
- 原因（コードで確認）: 外装（Kind 3）は軌道のリングと同じ照明の経路（大気を通らない直射 + 定数の星明かりの環境光）で描かれ、基本の壁（Kind 2）は地表の照明（大気の透過率・空の光・照り返し）で描かれていた。さらに壁の帯の反射率は、金属度の補正後で線形 約 0.0033（基本の壁は約 0.47）と約 1/140 だった。倍率 12 の目視の較正は、この 2 つの差を一緒に補っていた。
- 修正（質感は残す。倍率だけの一様な調整）: ① 外装（頂点の Tag != 0 の Kind 3、y = 1）は地表の照明で求める（`AsteriaStructurePass.hlsl` の `kitFacade`。リングと副塔は Tag = 0 なので従来どおり軌道の経路）。② 外装の反射率に世代の素材の明るさ（|Tag| / 0.7。基本の壁と同じ式）を掛け、上限 0.9（`AsteriaKitFacadeAlbedoCap`）で縁の飽和を抑える。③ `AlbedoGain` を 140 にする（壁の帯の平均が基本の壁の平均に揃う倍率）。③ は同日の look-dev で、テクスチャ自体を見えている明るさで描き直して倍率 1 に置き換えた（帯ごとの平均は ③ の見え方の実測値で、明るさは変えていない。「材質の明るさの規約」）。
- 結果（Windows Player、同じ視点・同じ時刻 10b_city_near、キット on/off。外装 153,302 三角形、近景の細部 14,316 三角形が描かれていることを確認してから比較）: 日陰 0.010 → 0.080（外装なし 0.097。約 82%）、日向 0.568 → 0.408（外装なし 0.306）。日向の白飽和は無くなり、日陰は外装なしと同じ青紫の系統になった。
- WebGPU（Chrome、960×600、1gb ティア、`w02_city_near`、外装 153,302 三角形・細部 10,440 三角形が描かれていることを確認）: 同じ領域の日陰の輝度の平均は外装あり 0.030、外装なし 0.027（約 110%）。on/off とも同じ視点・同じ時刻。
- 日陰が外装なしよりまだ約 2 割暗く、日向は約 3 割明るい: 外装の縁の出っ張り（近景の細部）と金属の鏡面が日向を足し、帯の窓の区画（暗いガラス）が日陰を引く。倍率の追加調整は、見た目の差が小さいので行っていない。
- 照明の経路は頂点の Tag で選ぶ（`AsteriaStructurePass.hlsl` の `kitFacade` は |Tag| > 0.4）: 都市の外装（Tag = ±世代の素材の明るさ 0.55 以上）と地表の副塔（`AsteriaKitInstance.SurfaceTag` = 0.7）は地表の照明、リング（`OrbitTag` = 0.25）は軌道の照明（惑星の影）のまま。最初の修正は instance の Tag（0.5）がしきい値を超えていてリングまで地表の照明にしてしまうところだったので、Tag を分けた（`TheTagChoosesTheLightingPath`）。Windows Player のリング・スパイアの撮影は修正前後で同じ輝度で、副塔の日向の明るさの変化は画面の面積が小さく計測していない。
- 回帰の発見: Scene の 3 つの `m_KitCatalog`（都市・リング・名所）が、別の作業の scene 一括整形（fbdd4d21）で失われていた（Player のスモークで `cityShellAvailable=False`・外装 0 三角形になった）。戻し、`AsteriaAssetReferenceTests.TheSceneReferencesTheKitCatalogFromTheCityRingAndLandmarks` で 3 つの参照を検査する。

### look-dev と法線マップ（2026-10-22）

現行のEditor D3D12では、トリムシート1枚と移民船4枚の法線マップをForward描画で参照することを、各入力だけを平坦な法線へ置換する対照で確認した。描画用BRG材質も含めて切り替え、同条件の連続撮影と復元後の画像は一致した。原本材質だけの切替では実描画の対照にならない。Scene・設定・元の材質JSON/dirty状態・入力ファイルを復元しており、確認のために制作画像を再生成していない。証拠は `TestResults/SolarCompletion/20261028/AsteriaNormalVisual-20261029/summary.json`。これはForwardでの反映の確認で、法線の向き・継ぎ目・DepthNormals・各Playerの最新受入へは拡張しない。以下の2026-10-22の撮影・ビルド値は当時の資料である。

- Blender（`lookdev.py`、EEVEE・Standard）で、帯の見本の壁・建物 5 棟を昼と夜に描き、細部（面取り・目地・鋲・通気口・汚れ）を詰めてから `build_kit.py` へ戻した。`-Verify`: 51 ファイルがバイト一致、`-Reimport`: 138 LOD メッシュで problems=0。FBX は変わらず、PNG 4 枚と `kit.json` だけが変わった。
- Unity（Editor、Play、Radial 有効、14:43 の昼）: 都市の近景（120 m と 40 m・仰角 8〜15°）で外装 153,302 三角形・近景の細部 13,908〜14,316 三角形が描かれていることを確かめてから撮った（`Logs/Asteria/Shots/20261021-231640`・`-231712`）。窓枠の見込みと基部のリブに陰影が出て、昼の窓が橙の四角に見える現象は無くなった。移民船（120 m、段 2、93,960 三角形・3,143 画素、`-231549`）は板の面取り・点検口・鋲の列・氷の割れに陰影が出た。
- EditMode: `Omni.Asteria.Tests` 366 件合格（追加 3 件: トリムシートの明るさと材質の法線マップ、instance の接線、移民船のタイルの法線マップ）。
- Windows Player（D3D12）: ビルド成功（エラー 80 件は作業前と同じで、どれも別の作業の `VirtualGeometrySoftwareRaster`）。出力は 2,469,047,521 → 2,474,659,181 B（+5.6 MB。移民船の法線マップ 4 枚）。自動撮影（`Logs/Asteria/Player/lookdev-kit-on`）で移民船は段 2（93,960 三角形）、都市の近景は作業前（`after3-kit-on`）と同じ構図で、昼の橙の窓が消えた。
- WebGPU（web ティア、Chrome、960×600）: ビルド成功、出力の合計 135.3 MB（作業前の 133.2 MB から +2.1 MB）。`Capture-AsteriaWeb.mjs --probe` で 6 場面を撮り、コンソールのエラー 0 件（`Logs/Asteria/Web/lookdev-kit-on`）。外装・副塔は崩れずに描かれる。この解像度と距離（120 m）では法線の陰影は見分けられない。
- 途中で Windows のビルドが 2 回、Unity の割り当て失敗（0xC0000005、`ThreadsafeLinearAllocator::Allocate`）で落ちた。原因は別のプロジェクト（OmniRadialProbe）の Editor がコミット 132 GB を抱えて増え続けていたことで（コミットの上限 208.7 GB に対し空き 14.8 GB）、その Editor を終了してから成功した。
- 未確認: Scene View・Radial 無効での法線の向き、WebGPU での法線の陰影（近距離の撮影が無い）。

### 近景の細部（LOD0。各階の縁の出っ張りと縦のフィン）

Blender の LOD0 が持つ部材のうち、実寸の箱に合わせて作れるもの（各階の縁の出っ張りと、帯が Fins の型の縦のフィン）を、視点の近くだけに足す。外装（LOD1）と同じく Unity が実寸に敷く（建物のメッシュは拡縮できないため）。

- 部材（`AsteriaKitFacade.AddNearDetail`）: 床の境（階の高さの 4 m ごと。地面と屋上の境は作らない）ごとに、4 辺へ細い角柱（外面・上面・下面。張り出し `LedgeProtrusion` 0.25 m・高さ `LedgeHeight` 0.18 m。UV は帯 Trim の無地の区画）。壁の帯が Fins の型は、辺に 2 m ごと（`FinSpacing`）の縦の角柱（外面・両側面。幅 0.3 m・張り出し 0.4 m。UV は帯 Panels の小さな範囲）。位置は外装の壁の面（`AsteriaKitFacade.Outset`。外装と同じ式）の外で、外装の壁にめり込まない。作る高さは箱の足元からの範囲 zLow〜zHigh だけ（範囲の外の階は作らない）。
- 範囲（`AsteriaCityModel.BeginTileNear`）: 区画の局所座標で視点から水平 `NearRadius`（180 m）以内の建物（外接円と台座を含めて判定。範囲外の建物は箱の展開もしない）、高さは視点の上下 `NearHalfWindow`（60 m）の階だけ。区画の一部の建物だけなので、三角形は約 5,000〜14,000（実測 Editor 4,992〜9,240、Windows Player 14,316）。
- 管理（`AsteriaCity.UpdateNear`）: **外装を描いている区画だけ**が持つ（外装が無いと壁の外へ張り出す細部だけが宙に浮く。外装が片付いたら手放す）。視点が区画の外形から `NearRadius − NearRebuildDistance`（140 m）以内、かつ区画の地面から 1,500 m 以下のとき作る。視点が作った位置から `NearRebuildDistance`（40 m）動いたら**新しい世代**を作り、作り終えてから新旧を入れ替える（旧を手放すのは新を描いた後なので、動いている間も途切れない）。世代の鍵は `区画の鍵 × 2 + 世代 % 2` で、外装とは別の `AsteriaTileSet`（`CityNear_`）に持つ。1 回の Prepare は外装と同じ 3 ms の予算（箱 1 つかチャンク 1 つの生成が加わる）。
- 失敗しても基本の区画と外装が残る（Fail Closed）。`NearEnabled=false` で作らない（A/B）。
- 自動化: `Tools/Invoke-Asteria.ps1 -Command kitnear:on|off|status`（shown・triangles・rebuilds・maxCallMs）。Player の `-asteria-kit off` と Web の `?kit=off` は外装・近景の細部・リング・副塔をまとめて止める。
- 確認（Editor、`citydetail:120:30:15`）: 近景あり・なしで同じ視点を撮り、近景ありでは外装の壁に各階の縁の出っ張りの細い線と縦のフィンが重なる（外装のみでは壁が平ら）。再構築 3 回・最長 3.6 ms。

### 統合 II: instance の型（リングの区画・スパイアの副塔）

`instance`（Blender のメッシュを一様に拡大する型）を実際のシーンへ載せた。`AsteriaKitInstance.Scaled` が、読み込み可能（`isReadable`）なキットのメッシュを拡大率・向き・ずれ・曲率つきで複製する。辺の長さは Radial の頂点ごとの圧縮に合わせて `MaxEdge` 以下へ分割する。

- **リング（RingBay）**: `AsteriaRingDetail` の段を 3 つにした。段 0 基材だけ → 段 1 キットの区画（RingBay の LOD1 を、区画の（長さ × 厚さ × 幅）= 4,000 × 2,000 × 24,000 m へ `ScaleFor` で拡大。弦材・節・斜材・側面の柱・板の粗いトラス）→ 段 2 詳細（弦材・梁・斜材・標識灯。既存）。段 1 は区画の長さが画面で `KitEnterPixels`（8）以上、段 2 は `EnterPixels`（24）以上。段 1 と 2 は同じ区画の別の表現で同時には描かない。`KitMaxEdge` を 400 m にすると 1 区画 41,000 三角形だったので 1,000 m にし、**11,752 三角形/区画**（3 区画で 35,256）。RingBay の拡大率は 100 倍で、リング A の寸法と一致する（テストで確認）。
- **スパイアの副塔**: 中央の塔（主塔）は承認済みの設計のままで置き換えない。副塔 4 本（高さ 6,000・4,500・3,800・3,200 m、中心から 4 km）を、`SubSpire` の変種のうち拡大率が 100 に最も近いもの（`refSize.y` 64・48 m の変種で約 94 倍）の LOD0 を実際の高さへ拡大して置き換えた（`AsteriaLandmarks.BuildKitSecondaries`）。既存の形（錐台 + 金の角錐）と同時には描かない（`KitSecondaries`）。三角形 9,776（頂点 10,204）。
- Editor の A/B（昼、中央の塔の東約 33 km・高度 8 km から西）: キットの副塔は段・窓・ドームがあり、既存の副塔（無地の錐台）より情報量が多い。高さの関係は変わらない。
- 自動化: `kitinstances:on|off|status`。

## 容量ティア

マスターは 1 つだけで、ティアの違いは**取り込み設定とキットの採用範囲**で作る（Blender を再実行しない）。実装は `Runtime/Kit/AsteriaQualityBudget.cs`。

| ティア | 出力の上限 | 目標（警告） | テクスチャ最大 | LOD の採用 | 型ごとの変種 | トリムシート |
|---|---|---|---|---|---|---|
| `web`（既定） | 200 MiB | 100 MiB | 1024 px | LOD1〜2 | 2 | 1 組 |
| `1gb` | 1024 MiB | 512 MiB | 2048 px | LOD0〜2 | 3 | 1 組 |
| `2gb`（ローカル確認用。公開しない） | 2048 MiB | 1024 MiB | 4096 px | LOD0〜2 | 4 | 1 組 |
| 任意値（`350mb`・`1.5gb` など） | 指定値 | 上限の半分 | 上限が収まる最大の定義済みティアと同じ | 同左 | 同左 | 同左 |

- 上限は「未満」で判定する（従来の 200 MB 検査と同じ。`total >= limit` で失敗）。
- ビルド引数は `-asteriaTier web|1gb|2gb|<N>mb`（省略は web。読めない値は例外で、既定へ黙って落とさない）。ラッパーは `Tools/Build-AsteriaPlayer.ps1 -Tier <tier>`（web 以外は `Build/Asteria/WebGPU-<tier>` へ戻す）。
- ビルドの間だけ `AsteriaKitTierScope` がテクスチャの最大サイズを変えて再取り込みし、ティアの採用結果（採用した変種と LOD だけを参照するカタログの一時資産）を Player の preloaded assets へ足す。終了時に全部戻す（戻せなければ例外）。採用しなかったメッシュ・変種は参照されないのでビルドに入らない。
  preloaded は、Scene が参照するマスターより「ティアの採用結果」を優先させるためにも使う（読み込まれると `AsteriaKitCatalog.Current` になる）。
- 建物（`facade`）の変種の数は「使う帯の様式の数」で、メッシュの容量には効かない。容量に効くのはテクスチャの最大サイズ。`instance`（リング・スパイア・副塔）の LOD の採用は、ティアのカタログには反映されるが、Scene が参照するマスターのメッシュも入るため、実際の容量はティアで変わらない（約 0.2 MB）。
- **ティアは建物の配置に入力されない。** ティアが変えるのは、マスターの変種番号（建物の鍵だけで決まる `AsteriaQualityBudget.MasterVariant`）を採用した変種へ写す `SlotFor`（`master % 採用数`）だけ。同じ建物は、どのティアでも同じマスター番号になり、配置は変わらない（テストで確認）。
- Editor の選択: Editor の取り込みの既定はマスター（4096）。ティアの見え方を Editor で確かめるためのメニューは M1 では作っていない（ビルド引数だけ）。

### 予算の検査と build-report.json

`AsteriaWebGpuBuilder` は、固定の 200 MB を廃止し、ティアの上限で検査する。上限以上ならビルド失敗（例外）、目標以上なら警告。出力フォルダの `build-report.json`（合計に数えない）に次を出す（`AsteriaBuildReport.Describe`）:

- `tier`（識別子・上限・目標・テクスチャ最大・LOD・変種数）、`outputBytes`、`limitBytes`、`withinBudget`
- `categories`: 包んだ資産（圧縮前）の型による分類（texture・mesh・audio・shader・material・animation・other。0 の分類も出す）
- `kit`: キット（`Assets/Omni/Development/Asteria/Kit/` 以下）のバイトと分類別の内訳
- `outputFiles`: 出力フォルダの実ファイルの拡張子ごとの合計（圧縮後。予算の判定に使う値。`.wasm`・`.data` などの内訳が分かる）
- `types`、`assets`（上位 80）

## GitHub Pages への公開（案。実行はユーザーが指示したときだけ）

制限（2026-10-22 のユーザー判断）: Pages はデモごとに別リポジトリにし、1 リポジトリあたり**公開物の合計 1 GB 以内、1 ファイルは 100 MB 未満**。1 ファイルの上限は GitHub 側の 100 MB で、リポジトリを分けても変わらない（LFS は Pages で実体を配信できない）。R2・Cloudflare は使わない（クレジットカード登録を避けるため）。大きな資源は開発用リポジトリに今のまま置く（最大 63 MB で 100 MB 未満）。

### 容量の検査（実装済み）

- 公開するティアは `web` と `1gb`（上限が 1 GB 以下のティア。`AsteriaQualityBudget.Publishable`）。`2gb` はローカル確認用で公開しない。
- `AsteriaWebGpuBuilder` は、公開するティアが「出力の合計 < 1 GB かつ最大のファイル < 100 MB」を満たさなければビルドを失敗にする（`AsteriaBuildReport.EvaluatePages`）。最大のファイルが 80 MB 以上なら警告する（分割を検討）。
- `build-report.json` の `pages`: `applies`・`totalBytes`・`repositoryBudgetBytes`・`repositoryRatio`・`largestFile`・`largestFileBytes`・`fileLimitBytes`・`fileWarning`・`ok`。

### 100 MB 以上のファイルが出るときの対処

- 分かっていること: WebGL / WebGPU のビルドは、シーンの資産を 1 つの `WebGPU.data.unityweb` に包む。Unity にこのファイルを分割する設定は見つからなかった（ビルド設定は圧縮形式・データキャッシュ・メモリ上限だけ）。一方、`StreamingAssets` 以下は実ファイルとして出力に別に置かれる（今回のビルドで `StreamingAssets/MoonPacks/*.otp` を確認）。
- 対処の順: ① ティアの予算で抑える（テクスチャの最大サイズ・変種数。`1gb` ティアのキットは約 14 MB、`2gb` で約 54 MB なので、`.data` の大半はキット以外）。② 不要な資産をビルド範囲から外す（下の「ビルド範囲」）。③ それでも超える資源は、`StreamingAssets` へ置いて 100 MB 未満に分けたファイルとして配り、実行時に `UnityWebRequest` で読む（コードの変更が要る。未実装）。Addressables のリモートバンドルも分割の手段だが、リモートの配信先が要るので今回は使わない。

### ビルド範囲（他のデモの資産を Asteria の公開物へ入れない）

Asteria の WebGPU ビルドは Scene が参照する資産だけでなく、`Resources` と `StreamingAssets` 以下の全部を含む。他のデモの資産がそこにあると、Asteria の公開物が増える。プロジェクト複製でのビルド（`Tools/Build-AsteriaPlayer.ps1 -ExcludeUnrelated`）は、複製から次を消してからビルドする（元のプロジェクトは変えない）: `Assets/StreamingAssets/MoonPacks`、`Assets/StreamingAssets/StreamingInspector`、`Assets/Omni/Experimental/VirtualGeometry/Runtime/Resources/VirtualGeometryShaders`（Asteria の地形は自前の `AsteriaTerrain.vgshader` を使い、同梱の .vgshader は読まない）、`Assets/Omni/Development/DemoAuthoring/CosmicScale/Guides`。`Tools/` は追跡しないローカル専用なので、この一覧が正本。

### 公開の手順（履歴のない 1 コミットを上書き push する案）

デモごとの公開用リポジトリ（Pages を有効にする）へ、毎回「履歴のない 1 コミット」を作って上書きする。ビルド出力を開発用リポジトリへコミットし続けると履歴が膨らむが、この方式なら公開用リポジトリの履歴は常に 1 コミットで、公開物の 1 GB を超えない。GitHub Actions は使わない。

1. ローカルでビルドする: `powershell -ExecutionPolicy Bypass -File Tools/Build-AsteriaPlayer.ps1 -Tier 1gb -ExcludeUnrelated`（`web` でもよい。ビルドが Pages の検査で失敗したら公開しない。出力は `Build/Asteria/WebGPU-1gb`、`web` は `Build/Asteria/WebGPU`）。
2. 一時フォルダへ公開物だけを写す（`build-report.json` と `*_BackUpThisFolder_ButDontShipItWithYourGame` は入れない）、Jekyll を止める `.nojekyll` を置く。
3. 写した結果の合計が 1 GB 未満、最大のファイルが 100 MB 未満であることを確かめる（ビルドの検査と同じ条件。変えていれば手で確認）。
4. 一時フォルダで `git init -b main` → `git add -A` → 1 コミット → 公開用リポジトリを `origin` に設定。
5. **push は、ユーザーが指示したときだけ**実行する: `git push --force origin main`（公開用リポジトリの履歴を 1 コミットで置き換える）。

補助スクリプト案（`Tools/Publish-AsteriaPages.ps1`。`Tools/` は追跡しないので、置くかはユーザーの判断。push の行は実行しない）:

```powershell
param(
    [Parameter(Mandatory=$true)][string]$Source,   # 例: Build/Asteria/WebGPU-1gb
    [Parameter(Mandatory=$true)][string]$Remote,   # 例: https://github.com/<owner>/<asteria-pages>.git
    [string]$Work = (Join-Path $env:TEMP 'asteria-pages')
)
$ErrorActionPreference = 'Stop'
if (Test-Path $Work) { Remove-Item $Work -Recurse -Force }
New-Item -ItemType Directory -Path $Work | Out-Null
robocopy $Source $Work /MIR /XD '*_BackUpThisFolder_ButDontShipItWithYourGame' /XF build-report.json /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "robocopy failed ($LASTEXITCODE)" }
New-Item -ItemType File -Path (Join-Path $Work '.nojekyll') | Out-Null
$files = Get-ChildItem $Work -Recurse -File
$total = ($files | Measure-Object Length -Sum).Sum
$largest = $files | Sort-Object Length -Descending | Select-Object -First 1
if ($total -ge 1GB -or $largest.Length -ge 100MB) { throw "Pages limits exceeded: total=$total largest=$($largest.FullName) $($largest.Length)" }
git -C $Work init -b main | Out-Null
git -C $Work add -A
git -C $Work commit -m "Asteria WebGPU $(Get-Date -Format s)" | Out-Null
git -C $Work remote add origin $Remote
"ready: $Work ($([int]($total/1MB)) MB, largest $([int]($largest.Length/1MB)) MB). To publish (only when instructed): git -C `"$Work`" push --force origin main"
```

- Pages は `.unityweb` に `Content-Encoding` を付けられないので、ビルドは `decompressionFallback = true`（`AsteriaWebGpuBuilder` が設定済み。ブラウザ側 JS が Brotli を展開する）。Pages 上での起動は未確認（初回の公開で確かめる）。
- Pages の公開サイズ上限は 1 GB（ユーザーの確認）。ビルド出力は圧縮済みなので、実ファイルの合計をそのまま比べる。

## 使い方

```powershell
# Blender でキットを作る（決定論の検証 + FBX の再読込 + Unity へ取り込み）。Blender は CPU 半分・低優先度で動く。
powershell -ExecutionPolicy Bypass -File Assets/Omni/Development/Asteria/Blender~/Invoke-BuildKit.ps1 -Verify -Reimport -Install
# プレビュー画像（Cycles。出力は Blender~/out 以下で git の対象外）
powershell -ExecutionPolicy Bypass -File Assets/Omni/Development/Asteria/Blender~/Invoke-BuildKit.ps1 -Preview <dir> -Samples 64
# look-dev（EEVEE・Standard。Unity で表現できる材質だけの比較の舞台。建物 5 棟・帯の見本の壁・カメラ 4 つ、昼と夜）
blender --background --factory-startup --python Assets/Omni/Development/Asteria/Blender~/lookdev.py -- --out <dir> [--res 4096] [--render]
# ティア別の WebGPU ビルド（プロジェクトの複製で行う既存の手順）
powershell -ExecutionPolicy Bypass -File Tools/Build-AsteriaPlayer.ps1 -Tier web
# Windows Player（複製 OmniAsteriaWin）と、キットの on/off の自動撮影・フレーム時間（出力は smoke.txt と PNG）
powershell -ExecutionPolicy Bypass -File Tools/Build-AsteriaWindows.ps1
powershell -ExecutionPolicy Bypass -File Tools/Run-AsteriaSmoke.ps1 -Output <dir> -Kit on|off
# WebGPU の近景の確認（配信は Tools/Serve-UnityWebBuild.py <出力フォルダ> <ポート>。他のセッションの配信と衝突しないポートを使う）
node Tools/Capture-AsteriaWeb.mjs "http://127.0.0.1:<ポート>/index.html?probe=1[&kit=off]" <出力フォルダ> --probe
```

`Tools/` は追跡しないローカル専用のフォルダ（`Tools/Build-AsteriaPlayer.ps1`・`Invoke-Asteria.ps1` なども同じ）。複製プロジェクトのビルドは Editor の設定を変えない。

`Blender~` は末尾の `~` で Unity に読ませない。Blender は `G:\Application\Blender\stable` の最新を探す（検証した版: 5.2.2 LTS）。Blender の版を変えると FBX・PNG のバイトが変わりうるので、版を上げたら `-Verify` の後に `-Install` で入れ直し、`kit.json` の SHA-256 の変化を確認する。

## 検証（M1・M2）

| 項目 | 結果 |
|---|---|
| 決定論（同じ入力でバイト一致） | `-Verify`: 4096 で 2 回作り 51 ファイル（PNG 4・FBX 46・`kit.json`）がバイト一致。対策した非決定性: FBX ヘッダの日時、FBX の UUID（`str` の `hash()` がプロセスごとに変わる）。PNG は自前の書き出し |
| FBX の再読み込み（Blender） | `-Reimport`: 138 LOD メッシュで三角形数・境界（1 mm）・UV の v（0〜1）・材質名が `kit.json` と一致 |
| Unity の取り込み | `AsteriaKitAssetTests`（EditMode）: SHA-256 が `kit.json` と一致、FBX の LOD0〜2 と三角形数・境界・足元の高さが `kit.json` と一致、公称寸法の範囲、取り込み設定、マスターのカタログ、ティアの採用が広がるほど三角形が増える、ティアの適用と復元（最大サイズ・一時資産・preloaded が元に戻る）。grammar の 10 種の足元との一致、型ごとの fit、全ティア・全建物の型でのカタログ解決。外装（`AsteriaKitFacadeTests`）: 寸法ちょうど・外へ WallOutset、階の帯の選び方、v が帯の中、決定論、長い辺の分割、実際の区画（建物 104 棟）の外装・チャンク・基本の区画の範囲、型がカタログに無い建物は敷かない、ティアで形が変わらない。`Tools/Invoke-Asteria.ps1 -Command test`（Omni.Asteria.Tests 全体）で 360 件合格。近景の細部（`AsteriaKitFacadeTests`）: 出っ張りが外装の壁の外・床の境だけ・Trim 帯の中、高さの範囲（範囲の外は作らない）、フィンは Fins の型だけ・張り出しと v の範囲、決定論、実際の区画で範囲内の建物だけ・遠い視点では 0。instance（`AsteriaKitInstanceTests`）。資産の参照（`AsteriaAssetReferenceTests`） |
| ティア・予算の純関数 | `AsteriaQualityBudgetTests`、`AsteriaBuildReportTests` |
| ティア別ビルドの容量 | 下の「実測」 |
| 見た目 | Blender のレンダー画像（`preview_city`・`preview_types_1/2`・`preview_mega`・`preview_ring`・`preview_lod`・`preview_street`・`preview_trimsheet`）は M1・M2 とも確認済み。Unity の Editor 静止画（外装あり・なし、昼・夜）は「統合」の確認。Windows・WebGPU の Player は「実測（Player の見た目とフレーム時間）」 |

### 実測（WebGPU ビルドの容量）

`Tools/Build-AsteriaPlayer.ps1 -Tier <tier>`（プロジェクトの複製 `OmniAsteriaWeb`、WebGPU 単独、約 28 分/回）。近景の細部・instance（リング・副塔）の統合後（2026-10-18、`AsteriaWorld.json` の GUID 重複を直した後のビルド）。3 ティアとも予算内（`withinBudget=true`）。web は 1 回目（寸法表が空になった不具合のビルド）と 2 回目で同じ 28.0 MB。

| ティア | 出力の合計（圧縮後） | 上限 | うちキット（包んだ大きさ。圧縮前） | キットのテクスチャ / メッシュ |
|---|---|---|---|---|
| web | 28.0 MB | 200 MB | 3.7 MB | 3.33 / 0.36 MB |
| 1gb | 29.0 MB | 1024 MB | 13.7 MB | 13.33 / 0.36 MB |
| 2gb | 31.8 MB | 2048 MB | 53.7 MB | 53.33 / 0.36 MB |

- 経過: キット導入前の web は 27.4 MB（`AsteriaVirtualObject.md`「WebGPU 版」）。M1 の web は 27.9 MB、M2 の web は 28.0 MB（建物の FBX を preloaded に入れていた）。統合後は建物の FBX を入れないので、メッシュは instance の型だけ（約 0.2 MB）。
- 出力の合計は Brotli 圧縮後の実ファイル、キットの列は `packedAssets`（圧縮前）の合計。テクスチャは 2gb の 4096²×4 枚で約 53 MB（mip 込みのブロック圧縮後）。圧縮前の分類別の合計は `build-report.json` の `categories`（web: texture 16.7 / shader 14.1 / mesh 7.9 / audio 7.4 MB ほか）。
- 近景の細部・instance の統合で増えた資産は、カタログとメッシュの参照だけ（キットの列は統合前と同じ: web 3.70 / 1gb 13.70 / 2gb 53.70 MiB）。
- 外装のメッシュは実行時に作る（コミット済みの資産・ビルドに入らない）ので、容量には効かない。GPU に常駐する量は区画 1 つ約 22 MB（頂点 約 46 万）で、近い区画の数に比例する。
- 3 ティアとも上限に大きく余裕があるので、予算の失敗経路（超過で例外）は実ビルドでは通っていない。`AsteriaBuildReportTests` の純関数テストで、上限ちょうどが失敗になることだけ確認している。
- ビルドの後、作業ツリーに `ProjectSettings` などの差分が残らないことを確認した（ティアの適用と復元）。

**ビルド範囲の除外（2026-10-22。`Tools/Build-AsteriaPlayer.ps1 -ExcludeUnrelated`、web ティア）**: 他のデモの資産を複製から消してビルドした。出力の合計と最大のファイル（`WebGPU.data.unityweb`）:

| 構成 | 出力の合計 | 最大のファイル |
|---|---|---|
| 除外なし（そのまま） | 133.2 MB | 76.4 MB |
| Moon のパック（`StreamingAssets/MoonPacks`、51.5 MB）と VG の同梱 .vgshader（`Resources`、約 82 MB 分）を除外 | 66.6 MB | 38.8 MB |
| さらに `StreamingAssets/StreamingInspector`（19 MB）と CosmicScale の `Guides`（画像 7 枚、約 39 MB 分）を除外 | **30.3 MB** | 19.1 MB |

- 除外後の WebGPU（Chrome、web ティア、probe の 6 場面）は、外装 153,302 三角形・近景の細部 10,440 三角形・副塔 9,776 三角形・リング 35,256 三角形を描き、場面の見た目も除外なしと同じ（`w02_city_near`）。コンソールのエラーは既知の SSAO のメッセージ 6 件だけ。
- Asteria の地形は自前の `AsteriaTerrain.vgshader`（`Shaders/`）を材質が直接使い、`Resources` の同梱 .vgshader（`VirtualGeometryMaterials.TryResolve` のメッシュ版が使う汎用の URP 版）は読まないので、外しても描画は変わらない。
- 除外は複製にだけ効く（元のプロジェクトは変えない）。除外の一覧は `Tools/Build-AsteriaPlayer.ps1`（追跡しないローカル専用）にあり、正本は上の「ビルド範囲」。

**2026-10-22 の再計測（明るさの修正後、Scene の `m_KitCatalog` を戻した後）**: 3 ティアとも予算内（`withinBudget=true`）。ただし web の出力は **133.2 MB**（1gb 134.3 MB、2gb 136.9 MB）で、上の 28.0 MB から増え、web の目標 100 MB を超える警告が出る（上限 200 MB 未満）。キットは 3.9 MB（texture 3.5 / mesh 0.4）で変わらない。増えた分は別の作業の資産で、`build-report.json` の上位は `Assets/Omni/Experimental/VirtualGeometry/Runtime/Resources/VirtualGeometryShaders/*.vgshader`（約 82 MB。Resources 配下なので全ビルドに入る）と `DemoAuthoring/CosmicScale/Guides/*.png`（各 5.6 MB）。Asteria のキットとは無関係だが、Asteria の web ビルドの予算を使い切る方向なので、利用者の判断が要る。
- EditMode: `Omni.Asteria.Tests` 353 件合格（複製の Editor、バッチ実行）。この回の Windows ビルドの `result=Succeeded`、Player の外装は 153,302 三角形。

### 実測（Player の見た目とフレーム時間、2026-10-18）

キット（都市の外装・近景の細部・リングの中間の段・副塔）を on/off して同じ場面を撮り、フレーム時間を測った。どちらも Development ビルド、CPU は論理コアの半分・低優先度、GPU は NVIDIA RTX 4060 Ti。

**Windows Player（Direct3D12、1920×1080）**: `Tools/Build-AsteriaWindows.ps1`（複製 `OmniAsteriaWin`、約 14 分）→ `Tools/Run-AsteriaSmoke.ps1 -Kit on|off`（`AsteriaPlayerSmoke`。場面ごとに 6〜40 秒測る）。平均 / p99 / 最大（ms）:

| 場面 | キット on | キット off | 備考 |
|---|---|---|---|
| 広場の地面（02_ground） | 18.06 / 23.76 / 29.39 | 18.19 / 22.99 / 28.27 | 建物から遠く、外装なし（差は誤差） |
| 都市の詳細（1.2 km、10_city_detail） | 18.52 / 29.33 / 49.77 | 18.66 / 30.86 / 52.44 | 外装は入口の外（shown 0） |
| **都市の近景（120 m・仰角 15°、10b_city_near）** | **18.80 / 24.70 / 49.82** | **17.80 / 22.40 / 43.01** | 外装 153,302 三角形 + 近景 14,316 三角形、再構築 1 回（最長 2.2 ms）。**平均 +1.0 ms（+5.6%）** |
| 副塔（中央の塔の東 33 km、13_spire） | 6.84 / 15.82 / 37.17 | 7.09 / 16.47 / 36.00 | 副塔 9,776 三角形（差は誤差） |
| リングの詳細（12 km、09_ring_detail） | 8.11 / 11.90 / 27.26 | 8.33 / 10.27 / 25.79 | 段 2（既存の詳細）。キットの段は上がらない |
| リングのキットの段（350 km、09b_ring_kit） | 8.09 / 8.45 / 9.66 | 8.33 / 8.82 / 9.22 | kit 3 区画 35,256 三角形（約 10.8 画素） |

- 都市の近景だけ平均 +1.0 ms（外装 153,302 と細部 14,316 の三角形が増える。原因の切り分け（外装・細部のどちらか）はしていない）。最大は 49.8 と 43.0 ms で、外装のチャンクを GPU へ送る時間（8 チャンク）が出た。それ以外の場面は差が誤差の範囲（±0.3 ms）。
- 見た目: 近景の細部（各階の縁の出っ張り・縦のフィン・窓の枠）が外装の壁の上に出る（`Logs/Asteria/Player/kit-on/10b_city_near.png`）。副塔は主塔と並べて見られる大きさで段・窓がある。

**WebGPU（Chrome、960×600 の canvas、web ティア）**: `Build-AsteriaPlayer.ps1 -Tier web` → `Tools/Serve-UnityWebBuild.py` で配信 → `node Tools/Capture-AsteriaWeb.mjs "<url>/index.html?probe=1[&kit=off]" <出力> --probe`（`AsteriaWebProbe` が場面ごとに 10 秒測り、「SHOT」の行で撮影の合図を出す）。平均 / p95 / 最大（ms）:

| 場面 | キット on | キット off |
|---|---|---|
| 遠景 | 8.49 / 9.00 / 25.00 | 8.37 / 9.00 / 18.00 |
| 広場の地面 | 21.08 / 30.00 / 58.00 | 26.17 / 39.00 / 63.00 |
| 都市の近景（120 m） | 20.05 / 28.00 / 42.00 | 27.32 / 36.00 / 55.00 |
| 都市の詳細（1.2 km） | 18.03 / 23.00 / 35.00 | 18.23 / 27.00 / 43.00 |
| 副塔 | 11.02 / 15.00 / 28.00 | 11.67 / 14.00 / 31.00 |
| リング | 8.57 / 11.00 / 24.00 | 8.50 / 10.00 / 25.00 |

- 地面と都市の近景の最初の 10 秒は、区画の生成（基本の区画 0 → 49 枚）と WebGPU のパイプライン作成を含むので、on と off の順序・時刻で数 ms ずれる。**キットを入れて遅くなった様子は無い**（on のほうが速い場面は、その順序の差であって改善ではない）。近景の外装は 153,302 三角形、細部 10,440 三角形、再構築の最長 3.0 ms。
- この回のリングは、Web の画面（高さ 600 画素）で区画が約 6 画素（キットの段の入口 8 画素 × ヒステリシス 1.25 = 10 画素に届かない）だったので、キットの段は上がっていない。probe の距離を 180 km に直した（1gb・2gb のビルド以降）。Windows では 350 km で段が上がることを確認した（上の表）。

**見つけた問題（解決済み）**: web ティアの Player が起動時に `AsteriaShading に寸法表（AsteriaWorld.json）が設定されていません` を毎フレーム出し続けた。原因は `AsteriaWorld.json.meta` が `OmniConversionGuarantees.json.meta` と同じ GUID（`b9250e0f…`）だったこと（merge 630f8bc4）。メインの Editor はたまたま解決できたが、複製プロジェクトの Editor は参照が空になった。`AsteriaWorld.json.meta` を元の GUID（HEAD の Scene が指す `8acbe187…`）へ戻し、`Asteria.meta` と `Assets/Branding.meta` の重複も解消した（重複は 0 件）。回帰: `AsteriaAssetReferenceTests`（全 `.meta` の GUID 重複なし、Scene の `m_World` が寸法表を指す）、`AsteriaWebGpuBuilder.RequireWorldTable`（ビルド前に空参照で失敗）。

## 未確認・制約

- 外装・近景の細部・instance の Windows Player（D3D12）での見た目とフレーム時間は「実測（Player）」で確認した。WebGPU は同じ節。
- 全体への適用: 外装は基本の区画が作られている区画のうち、画面で入口の大きさに近づいた区画だけが持つ（同時に数区画）。近い区画の数の上限と、手放すときの解放（`AsteriaTileSet` が DeferredDestructionFrames 後に破棄）は、動く映像での確認が未了。
- 昼の明るさ（`bandAlbedo`）は基本の壁の反射率に数値で揃えたもので、参照画像（夜）の見た目に合わせたものではない。灯りの強さ（`_AsteriaStructure.w`）と夜の灯りの量も、Player での調整は未了。
- look-dev と Unity の差として残すもの: Unity の鏡面は Blinn-Phong（強さ 0.25〜1）で Blender の Principled（F0 0.04）より強い。GI・環境の映り込み・ブルームは合わせない。
- 低い mip（web ティアの 1024 px で 1 帯 128 px）で隣の帯が混ざるかは、近距離の静止画では目立たなかったが、Player の実機での確認は未了。
- 法線マップは `AsteriaStructure` の Kind 3（y = 0・1）が接空間で読む（接線の無い頂点は揺らさない。instance は FBX の Mikk の接線を拡大・分割・回転に通して持つ）。深度・法線のパス（DepthNormals）は頂点の法線のまま。
- 外装の明るさは基本の壁に揃えた（下の「外装の明るさ」）。残る差は、日向の外装のほうが少し明るいこと（下の数値）。昼でも窓が橙の四角に見えたのは、灯った窓の色（灯りの色 × 0.25）が倍率 140 で飽和していたため（コードと計算で確認）。灯った窓の色をガラスに寄せて直した。
- 近景の細部は出っ張りとフィンだけ。屋上の設備・看板などの 3D は基本の区画の詳細（`AsteriaCityDetailKit`）が受け持ち、キットの LOD0 の同種の部材は使っていない。
- `instance` のメッシュ（マスターのカタログのもの）は、ティアに関わらずすべてのビルドに入る（約 0.2〜0.4 MB）。拡大した後の模様（スパイアで約 94〜100 倍。窓が約 190 m）は近づくと粗いので、段は遠景〜中景の表現として使い、近景は既存の詳細が受け持つ。
- マスターの PNG は 4 枚で約 8 MB（FBX 46 本で約 3 MB）。GitHub の LFS 容量の予算（`omni-github-lfs-size-budget`）への影響は小さいが、再生成のたびに履歴が増えるので、Blender の版やパラメータを変えるときだけ入れ直す。
- Blender の既存の手続き都市（`asteria_procedural_city.py`）は参照のみで、コードは再利用していない。
