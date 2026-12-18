using TransitX.Services;
using Xunit;

namespace TransitX.Tests;

public sealed class StopOrderingTests
{
    private static readonly GeoPoint Home = new(33.60, 72.90);
    private static readonly GeoPoint Campus = new(33.71, 73.03);

    [Fact]
    public void StopsAlongTheWayAreVisitedInOrder()
    {
        // Five stops on the straight line from home to campus, given shuffled.
        var line = Enumerable.Range(1, 5).Select(step => new GeoPoint(33.60 + 0.11 * step / 6, 72.90 + 0.13 * step / 6)).ToArray();
        GeoPoint[] shuffled = [line[3], line[0], line[4], line[2], line[1]];
        var order = StopOrdering.Shortest(Home, shuffled, Campus);
        Assert.Equal([1, 4, 3, 0, 2], order);
    }

    [Fact]
    public void WithoutAStartTheRunBeginsAtTheFarthestStopAlongTheWay()
    {
        var line = Enumerable.Range(1, 5).Select(step => new GeoPoint(33.60 + 0.11 * step / 6, 72.90 + 0.13 * step / 6)).ToArray();
        GeoPoint[] shuffled = [line[3], line[0], line[4], line[2], line[1]];
        Assert.Equal([1, 4, 3, 0, 2], StopOrdering.Shortest(null, shuffled, Campus));
    }

    [Theory]
    [InlineData(7, 42)]
    [InlineData(8, 9)]
    public void WithoutAStartSmallRoutesGetTheShortestPossibleOrder(int count, int seed)
    {
        var random = new Random(seed);
        var stops = Enumerable.Range(0, count)
            .Select(_ => new GeoPoint(33.55 + random.NextDouble() * 0.2, 72.85 + random.NextDouble() * 0.25)).ToArray();
        var best = Permutations(Enumerable.Range(0, stops.Length).ToArray()).Min(order => StopOrdering.Length(null, stops, Campus, order));
        Assert.Equal(best, StopOrdering.Length(null, stops, Campus, StopOrdering.Shortest(null, stops, Campus)), 3);
    }

    [Theory]
    [InlineData(20, 4)]
    [InlineData(25, 8)]
    public void WithoutAStartLargeRoutesVisitEveryStopOnce(int count, int seed)
    {
        var random = new Random(seed);
        var stops = Enumerable.Range(0, count)
            .Select(_ => new GeoPoint(33.55 + random.NextDouble() * 0.2, 72.85 + random.NextDouble() * 0.25)).ToArray();
        var order = StopOrdering.Shortest(null, stops, Campus);
        Assert.Equal(Enumerable.Range(0, count), order.Order());
        Assert.True(StopOrdering.Length(null, stops, Campus, order) <= StopOrdering.Length(null, stops, Campus, Enumerable.Range(0, count).ToArray()) + 0.01);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void FewStopsNeedNoSearch(int count)
    {
        var stops = Enumerable.Repeat(new GeoPoint(33.65, 72.95), count).ToArray();
        Assert.Equal(Enumerable.Range(0, count), StopOrdering.Shortest(Home, stops, Campus));
    }

    [Theory]
    [InlineData(8, 11)]
    [InlineData(12, 7)]
    [InlineData(20, 3)]
    [InlineData(25, 5)]
    public void TheOrderVisitsEveryStopOnceAndIsNoLongerThanTheGivenOne(int count, int seed)
    {
        var random = new Random(seed);
        var stops = Enumerable.Range(0, count)
            .Select(_ => new GeoPoint(33.55 + random.NextDouble() * 0.2, 72.85 + random.NextDouble() * 0.25)).ToArray();
        var order = StopOrdering.Shortest(Home, stops, Campus);
        Assert.Equal(Enumerable.Range(0, count), order.Order());
        var given = Enumerable.Range(0, count).ToArray();
        Assert.True(StopOrdering.Length(Home, stops, Campus, order) <= StopOrdering.Length(Home, stops, Campus, given) + 0.01);
    }

    [Fact]
    public void SmallRoutesGetTheShortestPossibleOrder()
    {
        var random = new Random(42);
        var stops = Enumerable.Range(0, 7)
            .Select(_ => new GeoPoint(33.55 + random.NextDouble() * 0.2, 72.85 + random.NextDouble() * 0.25)).ToArray();
        var best = Permutations(Enumerable.Range(0, stops.Length).ToArray())
            .Min(order => StopOrdering.Length(Home, stops, Campus, order));
        Assert.Equal(best, StopOrdering.Length(Home, stops, Campus, StopOrdering.Shortest(Home, stops, Campus)), 3);
    }

    private static IEnumerable<int[]> Permutations(int[] items)
    {
        if (items.Length <= 1)
        {
            yield return items;
            yield break;
        }

        for (var index = 0; index < items.Length; index++)
        {
            var rest = items.Where((_, position) => position != index).ToArray();
            foreach (var tail in Permutations(rest)) yield return [items[index], .. tail];
        }
    }
}
