# 署名済み候補 aa9af167 のサンプル組立と隔離導入

2026-11-09 の過去候補 Core `aa9af167`（SHA-256 `a9d20551a7604437ad35a1cb60ddb21a4dc9402ba6f76f949a543405e64ee51b`）を対象とする限定記録。現在の HEAD や正式公開の合格とは区別する。候補アーカイブは元 Run にローカル保管し、ここには含めない。

- Quick Start と Demo Samples の組立、Demo Samples 単体の静的検査は終了コード0。[組立結果](package-result.json)
- 3アーカイブ内部および相互の GUID 重複は0件。[GUID照合](guid-audit.json)
- 単体 Demo ZIP の生成と、部分 ZIP を含む全体の静的検査は終了コード1。ライセンス文書・ProjectSettings・Packages・アセンブリ参照などの指摘は[全体検査結果](release-validation.json)に残す。部分 ZIP を完全な配布物として判定しない。
- Unity `6000.6.8f1`（`237b6593792b`）／URP `17.6.0` の隔離プロジェクトへ導入し、Quick Start 1 Scene と Demo 7 Scene を開いた。記録上 C# エラー0、終了コード0。[導入結果](import-result.json) [3アーカイブの入力照合](import-inputs.json) [URP実体照合](urp-audit.json)

これらは Scene のロードと静的検査に限る。描画、Player、素材の再配布条件、後続候補と正式公開の受入は示さない。各原記録の元パスと SHA-256 は[source-hashes.json](source-hashes.json)に記録し、ログ・画像・アーカイブを元 Run に保持する。
