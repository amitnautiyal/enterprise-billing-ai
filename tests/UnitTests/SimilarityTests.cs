using BillingAI.AI;

namespace BillingAI.UnitTests;

public class SimilarityTests
{
    // The library works in float, so compare with a tolerance
    private const float Tolerance = 1e-6f;

    [Fact]
    public void SameDirection_IsOne() =>
        Assert.Equal(1f, Similarity.Cosine([1f, 2f, 3f], [1f, 2f, 3f]), Tolerance);

    [Fact]
    public void LengthIsIgnored() =>
        Assert.Equal(1f, Similarity.Cosine([1f, 2f, 3f], [10f, 20f, 30f]), Tolerance);

    [Fact]
    public void RightAngle_IsZero() =>
        Assert.Equal(0f, Similarity.Cosine([1f, 0f], [0f, 1f]), Tolerance);

    [Fact]
    public void Opposite_IsMinusOne() =>
        Assert.Equal(-1f, Similarity.Cosine([1f, 2f], [-1f, -2f]), Tolerance);

    [Fact]
    public void DifferentLengths_Throw() =>
        Assert.Throws<ArgumentException>(() => Similarity.Cosine([1f, 2f], [1f]));

    [Fact]
    public void EmptyVectors_Throw() =>
        Assert.Throws<ArgumentException>(() => Similarity.Cosine([], []));

    [Fact]
    public void ZeroVector_Throws() =>
        Assert.Throws<ArgumentException>(() => Similarity.Cosine([0f, 0f], [1f, 2f]));
}