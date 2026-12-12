# Omni の報告受付

Unity Editor からの HTTPS 送信は `reports.alonecraft.com/v1/reports` の Worker が受け付けます。確認済みの受信先への配信は Cloudflare Email Sending が行います。Unity を使えない利用者からのメールは `support@alonecraft.com` で同じ受信先に転送します。

## Cloudflare で設定する

1. Email Service の **Destination Addresses** に受信先を登録します。受信箱で Cloudflare の確認リンクを開き、Dashboard で宛先が確認済みになったことを確かめます。 [Cloudflare の宛先設定](https://developers.cloudflare.com/email-service/configuration/destination-addresses/)
2. **Email Sending** で `reports.alonecraft.com` を送信ドメインとして追加し、DNS 設定の完了を待ちます。この送信ドメインの **Email preview** をオフにします。 [送信サブドメインの設定](https://developers.cloudflare.com/email-service/configuration/subdomains/) [Email preview の設定](https://developers.cloudflare.com/email-service/configuration/domains/#email-preview)
3. `wrangler.jsonc` のローカルコピーをこのフォルダーの `wrangler.local.json` に作り、`send_email` に `{"name":"EMAIL","destination_address":"<確認済みの受信先>"}` を追加します。Worker のシークレット `REPORT_TO` に同じ受信先を設定します。Worker の差出人は `omni-reports@reports.alonecraft.com` です。 [送信先を限定するバインディング](https://developers.cloudflare.com/email-service/configuration/send-bindings/)
4. `wrangler deploy --config wrangler.local.json --secrets-file <ローカルのシークレットファイル>` で配置します。シークレットファイルには `REPORT_TO` を入れます。既に設定済みなら `--secrets-file` を省略できます。接続先は Wrangler の Custom Domain 設定が作成します。 [Worker の独自ドメイン](https://developers.cloudflare.com/workers/configuration/routing/custom-domains/)
5. `alonecraft.com` の現在の MX を確認します。メールサービスが運用中なら、そのサービスで `support@alonecraft.com` を受信先に転送する別名を作ります。既存サービスがない場合は Cloudflare Email Routing で同アドレスの転送ルールを作ります。 [Cloudflare の転送設定](https://developers.cloudflare.com/email-service/get-started/route-emails/)

## 検証と運用

- `node --test Tools/OmniIssueRelay/relay.test.mjs` で受付と配信への引き渡しを検証できます。テスト内のメール送信はスタブです。
- 配布前に、Unity の報告画面から日本語の本文と PNG を含むテスト報告を送り、受信箱で内容を確認します。続けて外部のメールアプリから公開用別名に送って転送を確かめます。送信側の結果は Cloudflare Email Sending の Activity log で確認できます。 [Activity log](https://developers.cloudflare.com/email-service/observability/logs/)
- 受付は送信元あたり毎分 5 回、全体では UTC 日ごとに 30 件を上限とします。重複を防ぐため、受付番号・予約時刻・メール配信サービスへの引き渡し状態を 7 日間保持します。受付時に期限切れの行を削除します。本文と添付を Worker のログやストレージへ記録しません。
- 配信の引き渡しが不明な場合は、受付番号をメール件名または本文で照合します。同じ受付番号を自動で再送しないため、着信が見つからない場合は公開窓口から元の受付番号とともに連絡を受けます。
