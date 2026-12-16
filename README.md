# ActivityRag

C#で作成する活動検索RAGです。PDF資料を対象にEmbeddingによる類似検索を行い、OpenAI APIで回答を生成します。

## Discord Botとして起動する

1. Discord Developer PortalでApplicationとBotを作成し、Bot Tokenを取得します。
2. Botをテスト用サーバーに追加し、チャンネル閲覧・メッセージ送信を許可します。
3. `.env.example` を `.env` にコピーしてOpenAI APIキーとBot Tokenを設定します。
4. 任意で `DISCORD_GUILD_ID` にテストサーバーIDを設定します。テストサーバーへのコマンド登録が速く反映されます。
5. 任意で `DISCORD_CHANNEL_ID` を設定すると、そのチャンネル以外での利用を拒否します。
6. 検索対象PDFを `Data/pdfs/` に配置します。
7. 起動します。

```bash
docker compose up -d --build
docker compose logs -f activityrag
```

Discordで `/ask` を選び、questionに質問を入力します。

## 停止

```bash
docker compose down
```

## コンソールモード

`DISCORD_BOT_TOKEN` が未設定の場合はコンソール入力モードで起動します。

```bash
docker compose run --rm --build activityrag
```

## 実装範囲

- Discord Gateway (WebSocket) 方式。Webhook用の公開ポートは不要です。
- `/ask` スラッシュコマンドで質問を受け付けます。
- RAG処理は `Services/RagService.cs` に分離しています。
- 初回起動時にPDFをEmbedding化し、`Data/cache/pdf_embeddings.json` に保存します。
- PDFの内容が変わった場合はEmbeddingを再生成します。
- 同時のRAG処理は1件に制限します。
- APIキーとBot Tokenは環境変数から読み込みます。秘密情報はGitにコミットしないでください。
- 活動データJSONは読み込み確認のみで、現在の回答検索にはPDF資料を使用します。
