using ActivityRag.Services;

string apiKey = GetRequiredEnvironmentVariable("OPENAI_API_KEY");
string chatModel = GetRequiredEnvironmentVariable("OPENAI_CHAT_MODEL");
string embeddingModel = GetRequiredEnvironmentVariable("OPENAI_EMBEDDING_MODEL");

Console.WriteLine("ActivityRagを初期化しています...");

RagService ragService = await RagService.CreateAsync(apiKey, chatModel, embeddingModel);

string? discordToken = Environment.GetEnvironmentVariable("DISCORD_BOT_TOKEN");

if (string.IsNullOrWhiteSpace(discordToken))
{
    Console.WriteLine();
    Console.WriteLine("DISCORD_BOT_TOKENが未設定のため、コンソールモードで起動します。");
    Console.WriteLine("Discord Botとして起動する場合は.envにDISCORD_BOT_TOKENを設定してください。");

    while (true)
    {
        Console.WriteLine();
        Console.Write("質問を入力してください (終了: exit): ");
        string? question = Console.ReadLine();

        if (string.IsNullOrWhiteSpace(question))
            continue;

        if (question.Equals("exit", StringComparison.OrdinalIgnoreCase))
            break;

        try
        {
            string answer = await ragService.AskAsync(question);
            Console.WriteLine();
            Console.WriteLine("AIの回答:");
            Console.WriteLine(answer);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"回答生成に失敗しました: {ex.Message}");
        }
    }

    return;
}

ulong? guildId = ReadOptionalSnowflake("DISCORD_GUILD_ID");
ulong? channelId = ReadOptionalSnowflake("DISCORD_CHANNEL_ID");

using CancellationTokenSource cancellationTokenSource = new();

Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellationTokenSource.Cancel();
};

DiscordBot discordBot = new(discordToken, ragService, guildId, channelId);
await discordBot.RunAsync(cancellationTokenSource.Token);

static string GetRequiredEnvironmentVariable(string name)
{
    string? value = Environment.GetEnvironmentVariable(name);
    if (string.IsNullOrWhiteSpace(value))
        throw new InvalidOperationException($"環境変数 '{name}' が設定されていません。");

    return value;
}

static ulong? ReadOptionalSnowflake(string name)
{
    string? value = Environment.GetEnvironmentVariable(name);
    if (string.IsNullOrWhiteSpace(value))
        return null;

    if (!ulong.TryParse(value, out ulong id))
        throw new InvalidOperationException($"環境変数 '{name}' はDiscord IDとして正しくありません。");

    return id;
}
