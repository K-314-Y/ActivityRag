using Discord;
using Discord.WebSocket;
using ActivityRag.Services;

public sealed class DiscordBot
{
    private readonly string _token;
    private readonly RagService _ragService;
    private readonly ulong? _guildId;
    private readonly ulong? _channelId;
    private readonly DiscordSocketClient _client;
    private readonly SemaphoreSlim _requestSemaphore = new(1, 1);
    private bool _commandsRegistered;

    public DiscordBot(string token, RagService ragService, ulong? guildId, ulong? channelId)
    {
        _token = token;
        _ragService = ragService;
        _guildId = guildId;
        _channelId = channelId;
        _client = new DiscordSocketClient(new DiscordSocketConfig
        {
            GatewayIntents = GatewayIntents.Guilds,
            LogLevel = LogSeverity.Info
        });
        _client.Log += LogAsync;
        _client.Ready += RegisterCommandsAsync;
        _client.SlashCommandExecuted += HandleSlashCommandAsync;
    }

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        await _client.LoginAsync(TokenType.Bot, _token);
        await _client.StartAsync();
        Console.WriteLine("Discord Gatewayに接続しています。");
        try
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
        catch (TaskCanceledException) { }
        finally
        {
            await _client.StopAsync();
            await _client.LogoutAsync();
            _client.Dispose();
            _requestSemaphore.Dispose();
        }
    }

    private async Task RegisterCommandsAsync()
    {
        if (_commandsRegistered) return;

        SlashCommandProperties askCommand = new SlashCommandBuilder()
            .WithName("ask")
            .WithDescription("PDF資料に質問します")
            .AddOption("question", ApplicationCommandOptionType.String, "質問内容", isRequired: true)
            .Build();

        if (_guildId.HasValue)
        {
            SocketGuild? guild = _client.GetGuild(_guildId.Value);
            if (guild is null)
            {
                Console.WriteLine($"指定されたDiscordサーバー({_guildId.Value})が見つかりません。");
                return;
            }
            await guild.CreateApplicationCommandAsync(askCommand);
            Console.WriteLine($"サーバー「{guild.Name}」に /ask を登録しました。");
        }
        else
        {
            await _client.CreateGlobalApplicationCommandAsync(askCommand);
            Console.WriteLine("グローバルコマンド /ask を登録しました。反映に時間がかかる場合があります。");
        }
        _commandsRegistered = true;
    }

    private async Task HandleSlashCommandAsync(SocketSlashCommand command)
    {
        if (command.Data.Name != "ask") return;

        if (_channelId.HasValue && command.ChannelId != _channelId.Value)
        {
            await command.RespondAsync("このチャンネルでは利用できません。", ephemeral: true);
            return;
        }

        string question = command.Data.Options.FirstOrDefault(x => x.Name == "question")?.Value?.ToString() ?? "";
        if (string.IsNullOrWhiteSpace(question))
        {
            await command.RespondAsync("質問内容を入力してください。", ephemeral: true);
            return;
        }
        if (question.Length > 1000)
        {
            await command.RespondAsync("質問は1000文字以内で入力してください。", ephemeral: true);
            return;
        }
        if (!await _requestSemaphore.WaitAsync(0))
        {
            await command.RespondAsync("現在ほかの質問を処理しています。少し待ってから再度お試しください。", ephemeral: true);
            return;
        }

        bool deferred = false;
        try
        {
            await command.DeferAsync();
            deferred = true;
            string answer = SanitizeMentions(await _ragService.AskAsync(question));
            if (answer.Length > 2000)
                answer = answer[..1970] + "\n\n（回答が長いため一部を省略しました）";

            await command.ModifyOriginalResponseAsync(properties => properties.Content = answer);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Discordコマンド処理エラー: {ex}");
            try
            {
                if (deferred)
                    await command.ModifyOriginalResponseAsync(properties => properties.Content = "回答の生成中にエラーが発生しました。管理者はBotのログを確認してください。");
                else
                    await command.RespondAsync("回答の生成中にエラーが発生しました。", ephemeral: true);
            }
            catch (Exception responseException)
            {
                Console.WriteLine($"Discordへのエラー返信にも失敗しました: {responseException.Message}");
            }
        }
        finally
        {
            _requestSemaphore.Release();
        }
    }

    private static string SanitizeMentions(string text) =>
        text.Replace("@everyone", "@\u200Beveryone", StringComparison.OrdinalIgnoreCase)
            .Replace("@here", "@\u200Bhere", StringComparison.OrdinalIgnoreCase);

    private static Task LogAsync(LogMessage message)
    {
        Console.WriteLine($"[Discord] {message}");
        return Task.CompletedTask;
    }
}
