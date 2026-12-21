using System.Net.Http.Headers;
using System.Net.Http.Json;

/// <summary>
/// Sends an already-generated answer to a Discord text channel.
/// This class does not receive messages or change the RAG workflow.
/// </summary>
public static class DiscordAnswerSender
{
    private const int DiscordMessageLimit = 2000;

    public static async Task SendAsync(string answer)
    {
        string? token = Environment.GetEnvironmentVariable("DISCORD_BOT_TOKEN");
        string? channelId = Environment.GetEnvironmentVariable("DISCORD_CHANNEL_ID");

        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(channelId))
        {
            Console.WriteLine("Discord送信設定がないため、送信をスキップしました。");
            return;
        }

        using HttpClient client = new();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bot", token);

        foreach (string message in SplitMessage(answer, DiscordMessageLimit))
        {
            using HttpResponseMessage response = await client.PostAsJsonAsync(
                $"https://discord.com/api/v10/channels/{channelId}/messages",
                new { content = message });

            if (!response.IsSuccessStatusCode)
            {
                string error = await response.Content.ReadAsStringAsync();
                throw new HttpRequestException(
                    $"Discordへの送信に失敗しました: {(int)response.StatusCode} {error}");
            }
        }

        Console.WriteLine("Discordへの回答送信が完了しました。");
    }

    private static IEnumerable<string> SplitMessage(string message, int maxLength)
    {
        for (int offset = 0; offset < message.Length; offset += maxLength)
        {
            yield return message.Substring(offset, Math.Min(maxLength, message.Length - offset));
        }
    }
}
