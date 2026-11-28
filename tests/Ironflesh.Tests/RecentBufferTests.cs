using Xunit;

namespace Ironflesh.Tests;

/// <summary>The ring buffer behind the Veteran behaviour's test surface (messages, log lines, battle records).</summary>
public class RecentBufferTests
{
    [Fact]
    public void Keeps_the_last_items_and_counts_all()
    {
        var b = new RecentBuffer<int>(3);
        for (int i = 1; i <= 5; i++)
            b.Add(i);
        Assert.Equal(new[] { 3, 4, 5 }, b.Items);
        Assert.Equal(5, b.Total);
    }

    [Fact]
    public void Since_returns_only_newer_items()
    {
        var b = new RecentBuffer<string>(4);
        b.Add("a");
        long mark = b.Total;
        Assert.Empty(b.Since(mark));
        b.Add("b");
        b.Add("c");
        Assert.Equal(new[] { "b", "c" }, b.Since(mark));
        Assert.Equal(0, b.Lost(mark));
    }

    [Fact]
    public void Since_after_overflow_returns_the_kept_items_and_reports_the_lost_ones()
    {
        var b = new RecentBuffer<int>(2);
        long mark = b.Total;
        for (int i = 1; i <= 5; i++)
            b.Add(i);
        Assert.Equal(new[] { 4, 5 }, b.Since(mark));
        Assert.Equal(3, b.Lost(mark));
        Assert.Equal(new[] { 4, 5 }, b.Since(-7));   // a negative mark counts as 0
    }

    [Fact]
    public void Capacity_must_be_positive()
        => Assert.Throws<ArgumentOutOfRangeException>(() => new RecentBuffer<int>(0));
}
