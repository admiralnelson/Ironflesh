using Xunit;

namespace Ironflesh.Tests;

/// <summary>BodyTerm grid (DESIGN §4.4.2) and the scaled wounded limit (DESIGN §5.2 row 2).</summary>
public class BodyAndWoundedTests
{
    [Theory]
    [InlineData(0.2f, 0.2f, -6.6)]
    [InlineData(0.2f, 0.5f, -3.6)]
    [InlineData(0.2f, 0.8f, -0.6)]
    [InlineData(0.5f, 0.2f, -3.0)]
    [InlineData(0.5f, 0.5f, 0.0)]
    [InlineData(0.5f, 0.8f, 3.0)]
    [InlineData(0.8f, 0.2f, 0.6)]
    [InlineData(0.8f, 0.5f, 3.6)]
    [InlineData(0.8f, 0.8f, 6.6)]
    [InlineData(0f, 0f, -11.0)]
    [InlineData(1f, 1f, 11.0)]
    public void BodyTerm_grid(float height, float build, double expected)
        => Assert.InRange(AsymHp.BodyTerm(height, build, 0.5f), expected - 1e-4, expected + 1e-4);

    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    public void Weight_is_off(float weight)
        => Assert.Equal(AsymHp.BodyTerm(0.8f, 0.2f, 0.5f), AsymHp.BodyTerm(0.8f, 0.2f, weight));

    [Theory]
    [InlineData(42, 8)]
    [InlineData(111, 22)]
    [InlineData(133, 27)]
    [InlineData(1, 1)]
    public void WoundedLimit_is_20_percent_at_least_1(int maxHp, int expected)
        => Assert.Equal(expected, AsymHp.WoundedLimit(maxHp));
}
