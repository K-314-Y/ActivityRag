using System.Diagnostics;
using System.Text;
using ActivityRag.Models;
using OpenAI.Chat;
using OpenAI.Embeddings;

internal static class RagBenchmark
{
    public static async Task RunAsync(
        ChatClient chatClient,
        EmbeddingClient embeddingClient,
        IReadOnlyList<PdfChunk> pdfChunks,
        IReadOnlyList<EmbeddedPdfChunk> embeddedPdfChunks)
    {
        Console.WriteLine();
        Console.WriteLine("=== RAG Benchmark ===");
        Console.WriteLine("同じ質問で『PDF全文投入』と『RAG Top-3』を比較します。");
        Console.Write("質問を入力してください: ");

        string? question = Console.ReadLine();
        if (string.IsNullOrWhiteSpace(question))
        {
            Console.WriteLine("質問が空なので終了します。");
            return;
        }

        string fullPdfContext = BuildContext(pdfChunks);
        string fullPdfPrompt = BuildPrompt(question, fullPdfContext);

        Stopwatch fullAnswerWatch = Stopwatch.StartNew();
        ChatCompletion fullCompletion = await chatClient.CompleteChatAsync(fullPdfPrompt);
        fullAnswerWatch.Stop();

        Stopwatch ragSearchWatch = Stopwatch.StartNew();

        OpenAIEmbedding questionEmbedding =
            await embeddingClient.GenerateEmbeddingAsync(question);
        float[] questionVector = questionEmbedding.ToFloats().ToArray();

        var topResults = embeddedPdfChunks
            .Select(item => new
            {
                item.Chunk,
                Similarity = CalculateCosineSimilarity(item.Embedding, questionVector)
            })
            .OrderByDescending(item => item.Similarity)
            .Take(3)
            .ToList();

        ragSearchWatch.Stop();

        string ragContext = BuildContext(topResults.Select(item => item.Chunk));
        string ragPrompt = BuildPrompt(question, ragContext);

        Stopwatch ragAnswerWatch = Stopwatch.StartNew();
        ChatCompletion ragCompletion = await chatClient.CompleteChatAsync(ragPrompt);
        ragAnswerWatch.Stop();

        long fullInputTokens = fullCompletion.Usage.InputTokenCount;
        long ragInputTokens = ragCompletion.Usage.InputTokenCount;
        double reductionRate = fullInputTokens > 0
            ? (fullInputTokens - ragInputTokens) / (double)fullInputTokens * 100.0
            : 0.0;

        long ragTotalMilliseconds =
            ragSearchWatch.ElapsedMilliseconds + ragAnswerWatch.ElapsedMilliseconds;

        Console.WriteLine();
        Console.WriteLine("=== PDF全文方式 ===");
        Console.WriteLine(fullCompletion.Content[0].Text);
        Console.WriteLine($"入力トークン数: {fullInputTokens}");
        Console.WriteLine($"出力トークン数: {fullCompletion.Usage.OutputTokenCount}");
        Console.WriteLine($"回答時間: {fullAnswerWatch.ElapsedMilliseconds} ms");

        Console.WriteLine();
        Console.WriteLine("=== RAG Top-3方式 ===");
        Console.WriteLine(ragCompletion.Content[0].Text);
        Console.WriteLine($"入力トークン数: {ragInputTokens}");
        Console.WriteLine($"出力トークン数: {ragCompletion.Usage.OutputTokenCount}");
        Console.WriteLine($"RAG検索時間: {ragSearchWatch.ElapsedMilliseconds} ms");
        Console.WriteLine($"AI回答時間: {ragAnswerWatch.ElapsedMilliseconds} ms");
        Console.WriteLine($"RAG総処理時間: {ragTotalMilliseconds} ms");

        Console.WriteLine();
        Console.WriteLine("=== RAGで選ばれたTop-3 ===");
        foreach (var result in topResults)
        {
            Console.WriteLine(
                $"{result.Chunk.FileName} / {result.Chunk.PageNumber}ページ " +
                $"類似度: {result.Similarity:F4}");
        }

        Console.WriteLine();
        Console.WriteLine("=== 比較 ===");
        Console.WriteLine($"入力トークン削減率: {reductionRate:F1}%");
        Console.WriteLine($"全文方式の回答時間: {fullAnswerWatch.ElapsedMilliseconds} ms");
        Console.WriteLine($"RAG方式の総処理時間: {ragTotalMilliseconds} ms");

        return;
    }

    private static string BuildContext(IEnumerable<PdfChunk> chunks)
    {
        StringBuilder builder = new();

        foreach (PdfChunk chunk in chunks)
        {
            builder.AppendLine("===参考資料===");
            builder.AppendLine($"SOURCE_ID:P{chunk.PageNumber}");
            builder.AppendLine($"ファイル名:{chunk.FileName}");
            builder.AppendLine();
            builder.AppendLine("本文:");
            builder.AppendLine(chunk.Content);
            builder.AppendLine();
        }

        return builder.ToString();
    }

    private static string BuildPrompt(string question, string context)
    {
        return $"""
あなたはPDF資料をもとに質問へ回答するアシスタントです。

次のルールを守ってください。
・参考資料に書かれている情報だけを使って回答してください。
・参考資料にない内容は推測しないでください。
・日本語で簡潔に回答してください。
・回答に使用した参考資料のSOURCE_IDを最後に示してください。
・SOURCE_IDは参考資料に書かれているものをそのまま使用してください。
・SOURCE_IDを新しく作ってはいけません。
・「第○条」などの条文番号をSOURCE_IDと混同しないでください。
・参考資料から答えが確認できない場合は
「PDF資料からは確認できませんでした」と回答してください。

質問:
{question}

参考資料:
{context}
""";
    }

    private static double CalculateCosineSimilarity(float[] vectorA, float[] vectorB)
    {
        if (vectorA.Length != vectorB.Length)
        {
            throw new ArgumentException("2つのベクトルの長さが違います。");
        }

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
