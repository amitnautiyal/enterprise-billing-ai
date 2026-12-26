using System.Numerics.Tensors;

namespace BillingAI.AI;

public static class Similarity
{
    public static float Cosine(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        // The library rejects empty spans and unequal lengths itself
        var score = TensorPrimitives.CosineSimilarity(a, b);

        // Fail loudly: a NaN score would otherwise slip into a ranking unnoticed
        if (float.IsNaN(score))
            throw new ArgumentException("Cosine similarity is undefined: zero vector or non-numeric value.");

        return score;
    }
}