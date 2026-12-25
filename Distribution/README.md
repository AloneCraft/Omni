# 配布ファイルの置き場所

受入に合格した Core（署名済み tgz）を、そのまま配るために置くフォルダーです。この README 以外は git に入れません（`.gitignore` で除外）。

版ごとにフォルダーを分け、次の3つを置きます。

```
Distribution/<version>/
  com.alonecraft.omni-<version>.tgz          署名済みの配布物（受入に使ったものと同じファイル）
  Omni-<version>.package-manifest.json      書き出し時の記録（署名の有無、署名前後の SHA-256）
  receipt.json                              Developer CLI の release receipt make で作る受取証（コミット、元ファイルが clean か）
```

置いたファイルは書き換えません。作り直した場合は別の候補として受入をやり直します。手順は [DevelopmentDocs/CoreAcceptance.md](../DevelopmentDocs/CoreAcceptance.md) の「候補の受取証とリリース判定」を参照してください。

Asset Store 向けには、同ストアの配布条件を満たす本体とサンプルを収録します。非商用素材を含むデモは本体に同梱せず、別ダウンロードのサンプルとして扱います。`Samples~` に置くだけでは、そのファイルがパッケージから分離されたことにはならないため、配布物自体を分けます。別配布の可否も各素材のライセンスと利用形態を確認し、出典・条件・変更点を添えます。

各バージョンで収録・別配布の範囲を見直します。現在の Demo 全体を非商用とするライセンスの変更や、第三者素材の再配布許可を得たことは、この方針だけでは意味しません。実際の切り分けと依存関係の検証は未完了です。

別配布サンプルは、Omni を導入済みの既存プロジェクトへ追加して動かせることを目標とします。Core を別の Unity プロジェクトとして重複導入する方式だけを、既存プロジェクトへの導入成功とみなしません。必要なコード・Unity パッケージ・資産・ライセンスを揃え、既存プロジェクトへの導入、Scene の読込、描画と Player を実際に確認します。現在の Demo ZIP はこの導入方法の実証ではありません。

## 別配布サンプルの生成と静的検査

受入候補の Core と同じ版・SHA-256 を指定し、空の出力先へ別パッケージを作ります。

    dotnet run --project Developer/Omni.Developer.Cli.csproj -- release build demo-samples --version <version> --out <output-dir> --core-tgz <core.tgz> --core-sha256 <core-sha256>
    dotnet run --project Developer/Omni.Developer.Cli.csproj -- release validate-demo-sample --core <core.tgz> --sample <output-dir>/Omni.DemoSamples-<version>.tgz --version <version>

検査は Core の名前・版・SHA-256、依存関係、GUID、アセンブリ参照、同梱ライセンス表記などを確認します。素材の再配布権、Scene や Player の実動作を判定するものではありません。現状の publish_accepted_release.py はこの別パッケージを自動的に組み立てません。配布範囲、権利と実動作を確認し、正式な組み立て・受入へ接続するまで公開しません。

Quick Start の収録先は別パッケージの Omni Samples です。署名済み Core `aa9af167`（SHA-256 `a9d20551a7604437ad35a1cb60ddb21a4dc9402ba6f76f949a543405e64ee51b`）を固定した組み立てで、Quick Start と別配布 Demo Samples を生成しました。Core、Quick Start、Demo Samples のアーカイブ内およびアーカイブ間で資産 GUID の重複は0件でした。Demo Samples（486,146,734バイト）は Core の版と SHA-256 を含む静的検査に合格しました。 [組み立て結果](../TestResults/AcceptanceIteration/release-package-aa9af167/result.json) [GUID 照合](../TestResults/AcceptanceIteration/release-package-aa9af167/guid-audit.json)

同じ3アーカイブを空の隔離プロジェクトに導入し、Unity 6000.6.8f1（237b6593792b）／URP 17.6.0 で Quick Start と Demo Samples を Package Manager のサンプル機能で取り込みました。C# コンパイルエラーは0件で、Quick Start 1件と Demo 7件の全 Scene を開き、欠落コンポーネントがないことを確認しました。解決済み URP の内容 SHA-256 は同じ Core の代表受入と一致し、Unity と共有 BGO は正常終了しました。Scene の描画、Player、素材の再配布条件、新しい署名済み候補での確認は残っています。 [導入結果](../TestResults/AcceptanceIteration/signed-aa9af167-clean-import-retry01/result.json) [URP の照合](../TestResults/AcceptanceIteration/signed-aa9af167-clean-import-retry01/urp-content-audit.json) [隔離実行結果](../TestResults/AcceptanceIteration/signed-aa9af167-clean-import-retry01/broker-result.json)

従来の単体 Demo ZIP は SolarSystem の開発用 HTTP プローブにあるローカルパスを検出して生成に失敗しました。診断時の部分 ZIP に対する公開検査には、プロジェクト設定・ライセンス文書の欠落とアセンブリ参照の指摘が含まれます。完全な ZIP の公開検査は未実施です。ZIP の生成処理は、失敗時に既存の完成済みファイルを保持するよう修正しました。 [ZIP 生成ログ](../TestResults/AcceptanceIteration/release-package-aa9af167/standalone-demo.log)

Quick Start の Scene と Material の直接 GUID 参照は、同梱 Material、Unity 組み込み資産、Omni Core の `RadialCamera` と Logical `Transform`、URP の `UniversalAdditionalLightData`・`AssetVersion`・`Lit` に解決しました。別配布デモのファイルはこの直接参照に含まれません。この照合はファイルと参照の確認で、素材の権利やインポート後の描画の確認とは別です。
