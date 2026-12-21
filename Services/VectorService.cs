namespace ActivityRag.Services;


public static class VectorService
{
    public static double CalculateCosineSimilarity(float[] vectorA, float[] vectorB)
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

        if (denominator == 0)
        {
            return 0;
        }

        return dotProduct / denominator;
    }

}
