# 同梱フォルダーを基準にした URP 配布更新

残す Unity／URP の組は変換器とシェーダーのフォルダーの対で決める。同じ Unity 系列と URP 版の中で最古の Unity を完全版とする。親が残っている基準変更では展開結果を保ち、親を取り除いた版は該当する Unity／URP 原本で再生成する。

更新は検証済みの新しい候補で置き換える。全再生成はインストール済み Editor で独立に候補を作り、配布ツリーへは自動で反映しない。Git は対象の意図しない変更の確認と復元に使う。

Omni Developer の「同梱用シェーダー」から対象 Unity を選んで生成し、ファイルの差分を確認してから反映する。端末では `dotnet run --project Developer/Omni.Developer.Cli.csproj -- urp generate --unity 6000.6.8f1` で生成し、同じ CLI の `urp plan` と `urp apply` で確認・反映する。`--package-root` は未解決の依存があるときに検索先を追加する。配布前のテストで選んだサンプル集が保存されていれば、そのパッケージも検索する。

Unity は隔離実行サービスから `OMNI_URP_TEMP` 配下の短い作業パスで起動する。この PC の既定値は `D:\CodexTemp`。Unity のパッケージ展開で長いパスのファイルが欠落するため、作業コピーと結果フォルダーを分ける。使用した作業パス、Unity のログ、候補とその状態は `TestResults/UrpDistribution/<Run>` で確認できる。
