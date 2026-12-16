using System.Text;
using System.Text.Json;
using ActivityRag.Models;
using OpenAI.Chat;
using OpenAI.Embeddings;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace ActivityRag.Services;

/// <summary>
/// PDFの読み込み、Embedding、類似検索、回答生成を担当する。
/// Discordなどの入力元には依存しない。
/// </summary>
public sealed class RagService
{
    private readonly ChatClient _chatClient;
    private readonly EmbeddingClient _embeddingClient;
    private readonly List<EmbeddedPdfChunk> _embeddedPdfChunks;

    private RagService(ChatClient chatClient, EmbeddingClient embeddingClient, List<EmbeddedPdfChunk> embeddedPdfChunks)
    {
        _chatClient = chatClient;
        _embeddingClient = embeddingClient;
        _embeddedPdfChunks = embeddedPdfChunks;
    }

    public static async Task<RagService> CreateAsync(string apiKey, string chatModel, string embeddingModel)
    {
        ChatClient chatClient = new(model: chatModel, apiKey: apiKey);
        EmbeddingClient embeddingClient = new(model: embeddingModel, apiKey: apiKey);

        string activitiesPath = Path.Combine("Data", "activities.json");
        if (File.Exists(activitiesPath))
        {
            try
            {
                string activitiesJson = await File.ReadAllTextAsync(activitiesPath);
                List<ActivityRecord>? activities = JsonSerializer.Deserialize<List<ActivityRecord>>(
                    activitiesJson,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                Console.WriteLine($"活動データを{activities?.Count ?? 0}件確認しました。");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"活動データの読み込みをスキップしました: {ex.Message}");
            }
        }

        string pdfDirectory = Path.Combine("Data", "pdfs");
        Directory.CreateDirectory(pdfDirectory);

        string[] pdfFiles = Directory.GetFiles(pdfDirectory, "*.pdf", SearchOption.TopDirectoryOnly);
        if (pdfFiles.Length == 0)
        {
            Console.WriteLine("PDFファイルがありません。Data/pdfs にPDFを配置すると検索できます。");
            return new RagService(chatClient, embeddingClient, []);
        }

        Console.WriteLine($"PDFファイルを{pdfFiles.Length}件読み込みます。");
        List<PdfChunk> pdfChunks = [];

        foreach (string pdfFile in pdfFiles.OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"PDF読み込み: {Path.GetFileName(pdfFile)}");
            using PdfDocument document = PdfDocument.Open(pdfFile);

            foreach (var page in document.GetPages())
            {
                string pageText = ContentOrderTextExtractor.GetText(page).Normalize(NormalizationForm.FormKC);
                if (string.IsNullOrWhiteSpace(pageText))
                    continue;

                pdfChunks.Add(new PdfChunk
                {
                    FileName = Path.GetFileName(pdfFile),
                    PageNumber = page.Number,
                    Content = pageText
                });
            }
        }

        Console.WriteLine($"PDFチャンクを{pdfChunks.Count}件作成しました。");

        string cacheDirectory = Path.Combine("Data", "cache");
        string cacheFilePath = Path.Combine(cacheDirectory, "pdf_embeddings.json");
        Directory.CreateDirectory(cacheDirectory);

        List<EmbeddedPdfChunk> embeddedPdfChunks = [];
        bool loadedFromCache = false;

        if (File.Exists(cacheFilePath))
        {
            try
            {
                string cacheJson = await File.ReadAllTextAsync(cacheFilePath);
                List<EmbeddedPdfChunk>? cachedChunks = JsonSerializer.Deserialize<List<EmbeddedPdfChunk>>(cacheJson);

                if (cachedChunks is { Count: > 0 } &&
                    cachedChunks.Count == pdfChunks.Count &&
                    pdfChunks.All(chunk => cachedChunks.Any(cached =>
                        cached.Chunk.FileName == chunk.FileName &&
                        cached.Chunk.PageNumber == chunk.PageNumber &&
                        cached.Chunk.Content == chunk.Content)))
                {
                    embeddedPdfChunks = cachedChunks;
                    loadedFromCache = true;
                    Console.WriteLine($"保存済みEmbeddingを{embeddedPdfChunks.Count}件読み込みました。");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Embeddingキャッシュを読み込めませんでした。再生成します: {ex.Message}");
            }
        }

        if (!loadedFromCache && pdfChunks.Count > 0)
        {
            Console.WriteLine("PDFのEmbeddingを生成しています...");

            foreach (PdfChunk chunk in pdfChunks)
            {
                OpenAIEmbedding embedding = await embeddingClient.GenerateEmbeddingAsync(chunk.Content);
                embeddedPdfChunks.Add(new EmbeddedPdfChunk
                {
                    Chunk = chunk,
                    Embedding = embedding.ToFloats().ToArray()
                });
                Console.WriteLine($"Embedding作成: {chunk.FileName} / {chunk.PageNumber}ページ");
            }

            string cacheJson = JsonSerializer.Serialize(embeddedPdfChunks);
            await File.WriteAllTextAsync(cacheFilePath, cacheJson);
            Console.WriteLine($"Embeddingを保存しました: {cacheFilePath}");
        }

        Console.WriteLine($"利用可能なPDF Embedding: {embeddedPdfChunks.Count}件");
        return new RagService(chatClient, embeddingClient, embeddedPdfChunks);
    }

    public async Task<string> AskAsync(string question)
    {
        if (string.IsNullOrWhiteSpace(question))
            return "質問を入力してください。";

        if (_embeddedPdfChunks.Count == 0)
            return "検索できるPDF資料がありません。管理者に Data/pdfs へのPDF追加を依頼してください。";

        Console.WriteLine($"質問を受信しました: {question}");

        OpenAIEmbedding questionEmbedding = await _embeddingClient.GenerateEmbeddingAsync(question);
        float[] questionVector = questionEmbedding.ToFloats().ToArray();

        List<(EmbeddedPdfChunk PdfChunk, double Similarity)> results = [];
        foreach (EmbeddedPdfChunk embeddedPdfChunk in _embeddedPdfChunks)
        {
            double similarity = CalculateCosineSimilarity(embeddedPdfChunk.Embedding, questionVector);
            results.Add((embeddedPdfChunk, similarity));
        }

        List<(EmbeddedPdfChunk PdfChunk, double Similarity)> topResults =
            results.OrderByDescending(result => result.Similarity).Take(3).ToList();

        StringBuilder pdfContext = new();
        foreach (var result in topResults)
        {
            pdfContext.AppendLine("===参考資料===");
            pdfContext.AppendLine($"SOURCE_ID:{result.PdfChunk.Chunk.FileName}:P{result.PdfChunk.Chunk.PageNumber}");
            pdfContext.AppendLine($"ファイル名:{result.PdfChunk.Chunk.FileName}");
            pdfContext.AppendLine();
            pdfContext.AppendLine("本文:");
            pdfContext.AppendLine(result.PdfChunk.Chunk.Content);
            pdfContext.AppendLine();
        }

        string prompt = $"""
            あなたはPDF資料をもとに質問へ回答するアシスタントです。

            次のルールを守ってください。
            ・参考資料に書かれている情報だけを使って回答してください。
            ・参考資料にない内容は推測しないでください。
            ・日本語で簡潔に回答してください。
            ・回答に使用した参考資料のSOURCE_IDを最後に示してください。
            ・SOURCE_IDは参考資料に書かれているものをそのまま使用してください。
            ・SOURCE_IDを新しく作ってはいけません。
            ・「第○条」などの条文番号をSOURCE_IDと混同しないでください。
            ・書き込みは禁止です。
            ・参考資料から答えが確認できない場合は
              「PDF資料からは確認できませんでした」と回答してください。

            質問:
            {question}

            参考資料:
            {pdfContext}
            """;

        ChatCompletion completion = await _chatClient.CompleteChatAsync([new UserChatMessage(prompt)]);
        string? answer = completion.Content.FirstOrDefault()?.Text;

        return string.IsNullOrWhiteSpace(answer) ? "回答を生成できませんでした。" : answer;
    }

    private static double CalculateCosineSimilarity(float[] vectorA, float[] vectorB)
    {
        if (vectorA.Length != vectorB.Length)
            throw new ArgumentException("2つのベクトルの長さが違います。");

        double dotProduct = 0;
        double magnitudeA = 0;
        double magnitudeB = 0;

        for (int i = 0; i < vectorA.Length; i++)
        {
            dotProduct += vectorA[i] * vectorB[i];
            magnitudeA += vectorA[i] * vectorA[i];
            magnitudeB += vectorB[i] * vectorB[i];
        }

        double denominator = Math.Sqrt(magnitudeA) * Math.Sqrt(magnitudeB);
        return denominator == 0 ? 0 : dotProduct / denominator;
    }
}
