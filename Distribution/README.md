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
