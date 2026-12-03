namespace AiSupport.Api.AI.Embeddings;

// The maths behind "semantic search", written out by hand for learning (production code could use
// System.Numerics.Tensors.TensorPrimitives.CosineSimilarity, which is SIMD-accelerated).
public static class VectorMath
{
    // COSINE SIMILARITY: the cosine of the angle between two vectors.
    //   1  = pointing the same way  (same meaning)
    //   0  = at right angles        (unrelated)
    //  -1  = opposite               (rare with text embeddings)
    // It ignores LENGTH and compares only DIRECTION, which is where embedding models put meaning.
    // Formula: (a · b) / (|a| × |b|), where a · b = Σ aᵢbᵢ (dot product) and |a| = √(Σ aᵢ²).
    // When both vectors are already normalised to length 1 (nomic-embed-text's are), it equals the dot product.
    public static float CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length != b.Length)
            throw new ArgumentException($"Vectors have different lengths ({a.Length} vs {b.Length}).");
        if (a.Length == 0)
            throw new ArgumentException("Vectors are empty.");

        double dot = 0, normA = 0, normB = 0;   // accumulate in double: 768 float additions lose precision
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }

        if (normA == 0 || normB == 0)
            return 0;   // a zero vector has no direction; treat as "unrelated" instead of dividing by zero
        return (float)(dot / (Math.Sqrt(normA) * Math.Sqrt(normB)));
    }
}
