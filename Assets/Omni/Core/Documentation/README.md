# Omni

Omniは、非常に小さい尺度から天体規模までの位置・姿勢をLogical座標で保持し、UnityのScene View、Game View、Player、GPUへ有限精度の表示座標として投影するためのUnityアセットです。

## 導入

描画の不具合を撮影して提出する手順は [描画の不具合を報告する](IssueReporting.md) にあります。

### Unity Asset Store 向け

1. Unity の URP プロジェクトに Omni 本体（`com.omni.rendering`）を導入します。URP、Input System、Timeline、VFX Graph、Cinemachine、uGUI はパッケージの依存として入ります。
2. Package Manager で `Omni` を選び、`Samples` タブから `Quick Start` を取り込みます。標準描画と対数描画を比較できる小さなシーンで、`Assets/Samples/Omni/<version>/Quick Start` に入ります。
3. 大型デモを試す場合は、同じ版の Experimental UPM パッケージ（`com.omni.rendering.experimental`）を Package Manager から先に導入します。Unity の `Assets > Import Package > Custom Package...` で別配布の `Omni-Demos-<version>.unitypackage` を読み込み、`Assets/Samples/Omni/<version>/Demos` からデモを開きます。

### GitHub Releases 向け

GitHub Releases から取得した本体の `.tgz` は、`Window > Package Manager` の `+` から `Add package from tarball...` で導入します。別パッケージ形式の Quick Start が配布されている版では、同じ版の `com.omni.rendering.samples` を入れ、Package Manager の `Omni Samples` から取り込みます。大型デモの形式と依存関係は、対象バージョンの配布案内を確認してください。

## 対応環境

[Unity 公式の対応系列](UrpCompatibility.json)で Unity と URP の組み合わせを確認できます。Omni が同梱する対数シェーダーと変換器は `VersionedUrp~/Compatibility` の JSON に記載しています。配布候補ごとの認定結果は、受入テストが生成する `report.json` と公開時のリリースノートを参照してください。

- Unity `6000.6.0f1` はパッケージメタデータの最低版です。開発と検証に使用している Editor は `6000.6.8f1`（`237b6593792b`）です。
- Universal Render Pipeline `17.6.0`
- Input System `1.20.1`（開発と検証に使っている版。パッケージの依存は`1.20.0`以上）
- Timeline `6.6.0`（`Omni.Sequencer.Runtime`とEarthToMoonデモが参照します）
- Visual Effect Graph `17.6.0`（`Converter`が参照します）
- Cinemachine `6.6.0`（パッケージの依存として自動で入ります。`RadialObserverRig`のCinemachine連携で使います）
- Entities／Entities Graphicsは任意です（あるときだけDOTSの検査を有効にします）。
- Burst（パッケージの依存として自動で入ります。[実験的機能](#実験的機能)の`VirtualGeometry`の地形の生成などで使います）
- Windows EditorおよびWindows Playerを主な検証環境としています。

URPなどのパッケージの版は、このパッケージを作成・検証した環境の版です。別バージョンへ導入する場合は、まず`Verification/Hub.unity`で描画経路を確認してください。

Omniの変換規約はURPのシェーダーのソースを文字列として書き換えるので、規約を検証した版（URP `17.6.x`、Shader Graph `17.6.x`、VFX Graph `17.6.x`、Unity 6000.6系）より新しい版では、書き換え位置が合わずに変換が止まることがあります。Unity 7.0（URP `17.7.0`）は未対応です。URP Package Samplesを切り替えると、LitとParticles Unlitの材質が変換不能になり、診断表示になります（確認した環境では、診断表示になった39件のうち38件）。この状態を早く知らせるため、対応範囲の外の版にOmniを入れると、Editorの起動時に`[Omni]`の警告をConsoleへ1回出し、Omni Managerの通知パネルにも警告を出し続けます。対数への切替の直前にも同じ警告を出します。警告は変換を止めません。

UPM 導入後、現在の Unity の完全版・リビジョンと URP 関連パッケージの版・内容に一致する正式受入記録がなければ、Console と Omni Manager に「正式受入未確認」の警告が出ます。警告が出ても操作は続けられます。

### ビルド対象（0.1）

RadialのShaderはShader Model 4.5（OpenGL ES 3.1相当）を必要とします。RadialCameraを含むSceneのPlayer buildは、対応外の対象や、Shader Model 4.5未満のGraphics APIを含む設定のときにビルドの開始時に止まります。

| ビルド対象とGraphics API | 扱い |
| --- | --- |
| Windows（Direct3D 12） | ビルド対象。現行候補は新規導入と代表描画を確認済み。全サンプルの正式受入は未合格で、正式手順の Player 検証は未実行 |
| Web（WebGPUだけ） | ビルド対象。開発ソースの WebGPU Smoke は Chrome で 20 ケースを確認済み。現行候補そのものの Web Player は未確認。Auto Graphics APIを外し、WebGL 2を一覧から外してください |
| Windows（Direct3D 11）、macOS（Metal）、Linux（Vulkan、OpenGL Core）、コンソール | 未検証（ビルドは止めません） |
| Android、iOS、tvOS、visionOS | 非対応（ビルドが止まります） |
| WebGL 2、OpenGL ES 3.0、macOSのOpenGL | 非対応（Shader Model 4.5未満のため、ビルドが止まります） |

### 描画品質の調整

Omniは独自の品質プロファイルや品質設定を持ちません。品質はプロジェクトのURP資産とQuality Settingsで調整します。Radialの写像と深度は品質レベルによって変わりません。

品質レベルを複数使う場合は、段ごとの差を次の設定で作ると、Shader variantが増えません: Render Scale、影の解像度・距離・Cascade数、Soft Shadowsの品質、MSAA、HDRの精度。Soft Shadowsの有無、追加ライトの影、Light Layers、Terrain Holes、LOD Cross Fade、RendererのRendering PathとRenderer Feature（SSAO、Decalなど）は、同じビルド対象の品質レベルの間でそろえることを勧めます。URPはビルド対象のすべての品質レベルのURP資産の和でvariantを残すため、そろえないとvariantが増え、Omniのvariant上限（1つのPass・stageあたり8,192）に当たることがあります。

## フォルダ

パッケージ（`Packages/com.omni.rendering`）の内容です。

| フォルダ | 内容 |
| --- | --- |
| `Runtime` | Logical座標、Radial投影、描画、Pickingなどの実行時コード |
| `Editor` | Scene View統合、設定UI、変換・Bakeツール |
| `Converter` | Shader、Material、VFXの変換と生成物GUID管理 |
| `Localization` | Editor UIの翻訳カタログ |
| `Verification` | 購入者が導入環境を確認できるHubと機能別fixture |
| `RadialDiagnostics` | 変換できないMaterialの使用箇所を示す診断Shader（`Omni/Radial/Diagnostics/UnsupportedConversion`） |

[実験的機能](#実験的機能)は`Assets/Omni/Experimental`に置きます（`Core`に仕組み、`Demos`にデモ）。

Unity Asset Store 向けの本体には、最初の操作を試す Quick Start が入っています。大型デモの読み込みには Experimental UPM と別配布の `.unitypackage` が必要です。手順は[導入](#導入)を参照してください。

## チュートリアル

1. **Quick Start で標準と対数を比較する。** [導入手順](#導入)の Quick Start を取り込み、`QuickStart.unity` を開きます。Scene View の案内で「Omni Overlay の場所を示す」を押し、枠で示された Omni Manager を開きます。「対数レンダリング」を選び、近くの物体と遠くの天体を見比べてから「標準レンダリング」に戻します。
2. **SolarSystem で離れた天体を見に行く。** [デモ](#デモ)の SolarSystem を編集モードで開きます。対数表示を準備したら、Scene View の案内から「天体カタログを開く」を押し、土星を検索して行をクリックします。Scene View の Overlays メニューから `Solar System` を表示しても、同じ操作を試せます。
3. **Verification Hub で導入先の描画を確認する。** 導入後に期待した表示が得られない場合は、[Verification Hub](#verification-hub-で描画を確認する) で描画経路を比較できます。

Overlay 全体が見えない場合は、Scene View の Overlays メニューで `Show Overlays` をオンにします。案内を閉じた後は、同じメニューから `Omni` や `Solar System` を表示できます。

## Verification Hub で描画を確認する

1. プロジェクトのRender Pipeline AssetをURPへ設定します。
2. `Assets/Omni/Core/Verification/Hub.unity`を開きます（パッケージのSceneは読み取り専用なので、確認のダイアログが出ます。そのまま開いて構いません）。
3. Play Modeへ入り、画面左上のCase、Preset、Execution Path、Renderer Requestを切り替えます。
4. `A`と`B`で診断対象機能の有効・無効を同じ時刻で比較します。
5. `Capture`で現在のフレームと結果JSONを保存します。

Hubの詳しい操作と機能別Sceneは[Verification README](../Verification/README.md)を参照してください。

## 不具合かと思ったとき

画面に何も映らない、光や影が当たらない、ビルドが止まる、などの「不具合かもしれない」挙動は、[よくある疑問と既知の挙動](KnownBehaviours.md)に、症状、原因、標準のUnityとの比較、Omniの対応、あなたがすることの順でまとめています。Omni ManagerやShader診断ウィンドウの「Open Known Behaviours」からも開けます。

## デモ

デモは標準レンダリングの状態で配布しています。標準から対数へ切り替える手順を、デモで試せるようにするためです。デモのSceneはRadialCameraが有効なまま保存してあり、Materialが標準のままだとLogical Transformの下の物体はRadialの画面に表示されません。Sceneを開くとScene Viewに案内が出るので、次の手順で切り替えます。

1. Scene ViewのOmniのOverlayからOmni Managerを開きます。
2. 上部の「使いたい描画方式」で「対数レンダリング」を選び、「変更内容を確認」を押します。対象を確認して「対数レンダリングを適用」を押すと、必要な対数版の Shader が作られ、対象マテリアルが切り替わります。
3. 元に戻すときは「標準レンダリング」を選び、同じ確認画面から「標準レンダリングを適用」を押します。

- `Assets/Omni/Demos/EarthToMoon/EarthToMoon.unity`は、巨大座標、天体間移動、月面詳細をまとめて確認するデモです。
- `Assets/Omni/Demos/SolarSystem/SolarSystem.unity`は、太陽、8惑星、月と19衛星、ケレス、冥王星、カロンの計32天体を実寸・実距離・実時刻（1900〜2050年）で見て回るデモです。クリックで天体を選び、ドラッグで周回、ホイールでズームできます。日食・月食・土星の環の影を含む照明、情報パネル、日本語／英語の表示を備えます。操作は画面下の説明にあります。
  - SolarSystemは地球の画像と星空、木星・海王星の画像をデモ共通の`Assets/Omni/Demos/Shared`から読みます。デモを別のプロジェクトへ写すときは、`SolarSystem`と`Assets/Omni/Demos/Shared`を一緒に写してください（`SolarSystem`だけでは地球の画像と星空が欠けます）。
  - 実行にはRadial（対数）描画への切替が必要です。Webで動かすときはWebGPU対応のブラウザー（Chrome、Edge）を使い、Build SettingsでAuto Graphics APIを外してWebGPUだけにしてください。
  - 日本語の表示は、デスクトップではOSの日本語フォントを使います（無い環境では英語になります）。WebGLには日本語フォントの部分集合を同梱しています。
- `Assets/Omni/Demos/CosmicScale/CosmicScale.unity`は、陽子から観測可能な宇宙まで、カメラがほぼ真後ろへ後退し続けて天体の大きさの違いを見せるデモです。Omniが何を可能にするか（cmの細部から10の27乗mまでを、ひとつのLogical空間と1台のRadialカメラで途切れずに描く）を一目で示します。
  - 陽子、原子、細胞、身近な球、中性子星、月、地球、海王星、木星、土星、太陽、巨星、ブラックホール、星雲、星団、銀河、超銀河団、グレートウォール、観測可能な宇宙の45段を、見た目の直径の小さい順に並べています（隣の段との比は一定ではありません）。大きさは実寸です。銀河までは比較のために横に並べ、超銀河団から先は天の川銀河を中心にした実際の位置で表示します。
  - 木星から先の天体は画像を使わず、シェーダーの手続き生成で表面・大気・円盤・ガスが動きます（木星の帯ごとの流れと渦、恒星の対流と黒点とフレア、ブラックホールの重力レンズと降着円盤など）。地球と月だけ既存の画像を使います。
  - 自動で再生し、最後まで行くと最初に戻ります。Spaceで一時停止、←→で前後の天体へ、ホイールで前後、Homeで最初から、Lで言語、Mで音楽、Oで下半分の俯瞰（Radial で圧縮した世界を、主カメラの上から見下ろす RadialObserverRig と Cinemachine のカメラ。主カメラの位置にカメラの模型を置き、俯瞰の中の黄色の定規で主カメラから注視点までの Unity 距離（圧縮後の描画空間の m）を測ります。主画面の下端の対数の物差し（論理の距離）と見比べられます。隠すと主カメラが画面全体になります）、Hで UI非表示、F3で技術情報（float32なら生じる位置の誤差など）です。
  - 地球と月の画像、月の標高、木星・海王星の画像、星のカタログ、天体の表面の値を、デモ共通の`Assets/Omni/Demos/Shared`から使います。デモを別のプロジェクトへ写すときは、`CosmicScale`と`Assets/Omni/Demos/Shared`を一緒に写してください。
  - 日本語の表示は、デスクトップではOSの日本語フォントを使います（無い環境では英語）。Web（WebGPU）版は英語だけで、フォントは同梱しません。
- `Assets/Omni/Demos/CosmicScale/CosmicHierarchy.unity`は、同じデモの2つ目のSceneです。月は地球を、地球は太陽を、太陽は天の川銀河の中心のブラックホール（いて座A*）を回り、天の川銀河は局所銀河群に、局所銀河群はおとめ座超銀河団に、それはラニアケア超銀河団に、ラニアケアはうお座・くじら座超銀河団複合体（フィラメント）に、それは観測可能な宇宙に属します。この入れ子を、実際の配置の3D空間で、視点の向きを変えながら見せます。
  - 位置と座標系は公表された値（IAUの座標系の定義、JPLの軌道要素、査読論文の距離）を使い、分からない部分は推定で補って画面に明示します。月の満ち欠けは実行した日時のとおりです。
  - 時間は段ごとに速めます（1秒 = 1時間 → 1日 → 12日 → 800万年）。局所銀河群より上は観測された配置のまま置き、運動は描きません。
  - いて座A*の場面では、ブラックホールの向こう側から太陽の方向を見て、2万7,000光年先の太陽の光が重力で曲がってアインシュタインリングになる様子を、視点を動かしながら見せます。
  - 銀河より大きい段は、その中から外へ出ます。中では実際のカタログ（恒星はエール輝星カタログ、銀河は2MASS赤方偏移サーベイ）の星や銀河に囲まれ、外へ出ると一つの構造に見えます。
  - 観測可能な宇宙からは逆に近づき、最後はいて座A*へ自由落下して事象の地平面を越えます。落下するカメラから見た光をシュバルツシルト時空で追跡して描きます（NASA SVS 14576の演出を参考に、映像は使わず独自に計算）。
  - 操作はCosmicScaleと同じで、ドラッグで注視点のまわりを回せます（Homeで戻ります）。
- `Assets/Omni/Demos/CosmicScale/CosmicEvents.unity`は、同じデモの3つ目のSceneです。宇宙で起きる突発的な現象を、時間の短いもの（ミリ秒のパルサー）から長いもの（億年の銀河衝突）へ続けて再生します。場面ごとに時間の速さを示し、画面下のシークバーで任意の場面へ移れます。
- 公開デモSceneは`EarthToMoon.unity`、`SolarSystem.unity`、`CosmicScale.unity`、`CosmicHierarchy.unity`、`CosmicEvents.unity`です。Shaderと月面の確認Sceneは`Assets/Omni/Core/Verification`配下にあります。

## 実験的機能

実験的機能は、対数レンダリングを効果的に見せるための仕組みと、それを使ったデモです。仕組みは同じ版の Experimental UPM として別配布し、**正式なサポートの対象外**です。将来、一部をOmni本体へ取り込むことがあります。**APIと挙動（名前空間・型名・置き場所を含む）は変わることがあります。**

| 機能 | 何ができるか |
| --- | --- |
| VirtualGeometry | 天体規模の地形と高ポリゴンのモデルを、画面に必要な細かさだけGPUで選んで描きます。Moon、EarthToMoon、SolarSystem、CosmicScaleなどのデモが使います |
| Streaming | 実測の標高などのデータを、必要な分だけ取り寄せます（Windowsはファイル、WebはHTTP） |
| VirtualObject | 物体が画面で何画素に見えるかで、描き方の段（点、地表、岩など）を切り替えます |
| PcgWfc | 規則から物を置く手続き生成の基盤です。同じ版と種なら、いつも同じ結果になります |
| VoidMegastructure（デモ） | 10 kmの遠景から0.5 mの欠けまでつながる、虚空の巨大構造物です |
| VoidDebris（デモ） | 巨大構造物の一部を切り出し、数万個のブロックをDOTSで目の前で飛ばします |
| ProceduralTree | 数値の資産から木と草を作り、ベイクしてPrefabにします |
| Exploration | 天体の検索・選択・移動の指示を扱います（SolarSystemの天体カタログ） |
| DOTS Radial（研究用のデモ） | DOTSで描いた物体を対数レンダリングで描く道筋を試します。Omni 0.1はDOTSの対数レンダリングを止めます |

それぞれの動かし方、設定、中の仕組み、自分で試すときの手がかり、制限は[実験的機能](ExperimentalFeatures.md)にあります。

## 生成物

標準URP Shaderの対数版はパッケージに同梱していません。利用者の環境で、標準から対数への切替のときと、対数を使うPlayer Buildの前に、プロジェクトのURPのShaderから`Assets/Radial`へ生成します。通常のビルド（Build Settings、Build And Run）では自動で生成します。`BuildPipeline.BuildPlayer`を直接呼ぶスクリプトでは、その前に`Omni.Editor.Build.OmniRadialBuildPreparation.Prepare()`を呼んでください（引数はビルドするSceneのパスで、省略するとBuild Settingsで有効なSceneを使います）。対数版が揃わないときは、理由を示してビルドを止めます。

Material切替、独自Shader、Graph、VFXの詳しい運用は[ShaderとMaterialの運用](ShaderAndMaterialWorkflow.md)を参照してください。変換の保証の段階（保証済み、検査のみ合格、変換不能）も[ShaderとMaterialの運用](ShaderAndMaterialWorkflow.md)で説明しています。公開includeの空間・Pass契約は[Shader／HLSL API契約](ShaderApi.md)に記載しています。自分で書いたShaderやShader Graphを対数描画に対応させる方法（書き方の規則、変換できないときの対処、対応したかの確かめ方）は[自作Shaderを対数描画に対応させるガイド](CustomShaderGuide.md)に、最後の手段としてAIに書き換えさせるときのプロンプトは[CustomShaderAiPrompt.md](CustomShaderAiPrompt.md)にあります。

Omniが独自Shader／Graphを変換すると、プロジェクト固有の成果物を`Assets/Radial/User`へ、変換が必要な独自includeを`Assets/Radial/Hlsl`へ保存します。Bake、BRG、復元台帳など既存の管理資産は用途別に`Assets/Radial`配下へ保存します。これらは購入したパッケージ本体と分離されているため、パッケージを更新しても利用者の生成物を上書きしません。MaterialのShader切替を戻すための台帳は`Assets/Radial/Mappings`へ保存します。

`ProjectSettings/Omni/Generated.manifest.json`は生成物のGUIDと元Assetの逆引きを記録する、Unity Assetではないプロジェクト設定データです。Sceneが生成Materialなどを参照しているプロジェクトでは、このマニフェストをバージョン管理とバックアップへ含めてください。生成フォルダを消した場合も、マニフェストが残っていれば再生成時に同じGUIDを復元できます。旧`Assets/Radial/Generated.manifest.json`は初回移行の読取元として残りますが、Omniは以後この旧ファイルを書き換えたり自動削除したりしません。

## ライセンスと出典

標準URP Shaderから生成する対数版の扱い、同梱するUnity由来の資産、NASAデータなどの出典は[Third-Party Notices](Third-Party%20Notices.md)と配布ルートの`Third-Party Notices.txt`に記載しています。
