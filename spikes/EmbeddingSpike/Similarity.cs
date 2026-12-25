public static class Similarity
{
    public static double Cosine(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        // Vectors of different lengths can't come from the same embedding space
        if (a.Length != b.Length)
            throw new ArgumentException($"Vector lengths differ: {a.Length} and {b.Length}.");

        // Accumulate in double to limit rounding error over hundreds of terms
        double dot = 0, sumA = 0, sumB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += (double)a[i] * b[i];
            sumA += (double)a[i] * a[i];
            sumB += (double)b[i] * b[i];
        }

        // A zero vector has no direction, so the angle is undefined (would give NaN)
        if (sumA == 0 || sumB == 0)
            throw new ArgumentException("Cosine similarity is undefined for a zero vector.");

        return dot / (Math.Sqrt(sumA) * Math.Sqrt(sumB));
    }
}