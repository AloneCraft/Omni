# 配布ファイルの置き場所

受入に合格した Core（署名済み tgz）を、そのまま配るために置くフォルダーです。この README 以外は git に入れません（`.gitignore` で除外）。

版ごとにフォルダーを分け、次の3つを置きます。

```
Distribution/<version>/
  com.omni.rendering-<version>.tgz          署名済みの配布物（受入に使ったものと同じファイル）
  Omni-<version>.package-manifest.json      書き出し時の記録（署名の有無、署名前後の SHA-256）
  receipt.json                              provenance.py の受取証（コミット、元ファイルが clean か）
```

置いたファイルは書き換えません。作り直した場合は別の候補として受入をやり直します。手順は [Docs/CoreAcceptance.md](../Docs/CoreAcceptance.md) の「候補の受取証とリリース判定」を参照してください。

Asset Store 向けには、同ストアの配布条件を満たす本体とサンプルを収録します。非商用素材を含むデモは本体に同梱せず、別ダウンロードのサンプルとして扱います。`Samples~` に置くだけでは、そのファイルがパッケージから分離されたことにはならないため、配布物自体を分けます。別配布の可否も各素材のライセンスと利用形態を確認し、出典・条件・変更点を添えます。

各バージョンで収録・別配布の範囲を見直します。現在の Demo 全体を非商用とするライセンスの変更や、第三者素材の再配布許可を得たことは、この方針だけでは意味しません。実際の切り分けと依存関係の検証は未完了です。

別配布サンプルは、Omni を導入済みの既存プロジェクトへ追加して動かせることを目標とします。Core を別の Unity プロジェクトとして重複導入する方式だけを、既存プロジェクトへの導入成功とみなしません。必要なコード・Unity パッケージ・資産・ライセンスを揃え、既存プロジェクトへの導入、Scene の読込、描画と Player を実際に確認します。現在の Demo ZIP はこの導入方法の実証ではありません。

## 別配布サンプルの生成と静的検査

受入候補の Core と同じ版・SHA-256 を指定し、空の出力先へ別パッケージを作ります。

    python -B Packaging/build_packages.py demo-samples --version <version> --out <output-dir> --core-tgz <core.tgz> --core-sha256 <core-sha256>
    python -B Packaging/validate_demo_sample.py --core <core.tgz> --sample <output-dir>/Omni.DemoSamples-<version>.tgz --version <version>

検査は Core の名前・版・SHA-256、依存関係、GUID、アセンブリ参照、同梱ライセンス表記などを確認します。素材の再配布権、Scene や Player の実動作を判定するものではありません。現状の publish_accepted_release.py はこの別パッケージを自動的に組み立てません。配布範囲、権利と実動作を確認し、正式な組み立て・受入へ接続するまで公開しません。

静的検査済みの試験用 Demo Samples は 486,146,729 バイト、2,742 ファイルでした。照合先は当時の未署名 Core です。署名済みの先行 Core に入っている Quick Start は、Scene、4つの Material、README とそれらのメタファイルの計13ファイル（展開後42,559バイト）です。従来の単独 Samples は同じ Quick Start の入力を使い、7個の資産 GUID が重複するため、両方を導入する配布構成は公開検査で拒否されます。Unity の Core 書き出しから Quick Start の収集とサンプル登録を外し、Quick Start の収録先を別パッケージの Omni Samples に揃えました。次の正式候補では署名後の Core と Samples の内容・GUID を照合し、別配布 Demo Samples を新しい Core の版・SHA-256 に結び付けて検証します。 [Demo Samples の静的検査結果](../TestResults/AcceptanceIteration/demo-sample-config-build-796/result.json) [署名済み先行 Core の照合](../Docs/Plans/OmniUrp668ReleaseAcceptance.md#リリース判断)

署名済みの過去候補 `aa9af167` では、Core・Quick Start・Demo Samples の3アーカイブ内および相互の資産 GUID 重複は0件でした。Unity `6000.6.8f1`／URP `17.6.0` の隔離プロジェクトで Quick Start 1シーンと Demo 7シーンを開き、C# エラーは0件でした。静的検査、隔離導入、単体 ZIP の生成失敗は[限定記録](../Docs/VerificationArtifacts/ReleaseScope/20261109-signed-package-aa9af167/README.md)に記載しています。これらの結果は当時の候補と確認条件に限ります。

この旧候補では、SolarSystem の開発用 HTTP プローブに含まれていたローカルパスを配布物検査が検出し、単体 Demo ZIP の生成が停止しました。後続の静的検査には部分 ZIP が含まれていました。ライセンス文書や ProjectSettings の指摘はその部分 ZIP に対する記録で、完成した ZIP の公開検査は未実施です。 現行の生成処理は一時ディレクトリで ZIP を組み立て、正常に閉じた後で出力先を置き換えます。生成途中で失敗した場合は既存の完成済み ZIP を保持します。

Quick Start の Scene と Material の直接 GUID 参照は、同梱 Material、Unity 組み込み資産、Omni Core の `RadialCamera` と Logical `Transform`、URP の `UniversalAdditionalLightData`・`AssetVersion`・`Lit` に解決しました。別配布デモのファイルはこの直接参照に含まれません。この照合はファイルと参照の確認で、素材の権利やインポート後の描画の確認とは別です。
