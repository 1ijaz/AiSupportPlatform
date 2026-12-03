using AiSupport.Api.AI.Embeddings;

namespace AiSupport.UnitTests.AI;

public sealed class VectorMathTests
{
    [Theory]
    [InlineData(new[] { 1f, 2f, 3f }, new[] { 1f, 2f, 3f }, 1f)]      // same direction
    [InlineData(new[] { 1f, 2f, 3f }, new[] { 2f, 4f, 6f }, 1f)]      // same direction, longer: length is ignored
    [InlineData(new[] { 1f, 0f }, new[] { 0f, 1f }, 0f)]              // at right angles: unrelated
    [InlineData(new[] { 1f, 2f }, new[] { -1f, -2f }, -1f)]           // opposite
    [InlineData(new[] { 1f, 1f }, new[] { 1f, 0f }, 0.70710677f)]     // 45°: cos 45° = √2/2
    public void Cosine_similarity_measures_the_angle(float[] a, float[] b, float expected) =>
        Assert.Equal(expected, VectorMath.CosineSimilarity(a, b), 5);

    [Fact]
    public void Similarity_is_symmetric()
    {
        float[] a = [0.3f, -0.2f, 0.9f], b = [0.1f, 0.5f, 0.4f];

        Assert.Equal(VectorMath.CosineSimilarity(a, b), VectorMath.CosineSimilarity(b, a));
    }

    [Fact]
    public void A_zero_vector_is_unrelated_to_everything() =>
        Assert.Equal(0f, VectorMath.CosineSimilarity([0f, 0f], [1f, 2f]));

    [Fact]
    public void Vectors_of_different_lengths_cannot_be_compared() =>
        Assert.Throws<ArgumentException>(() => VectorMath.CosineSimilarity([1f, 2f], [1f, 2f, 3f]));
}
