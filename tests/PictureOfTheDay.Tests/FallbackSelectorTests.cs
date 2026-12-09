using PictureOfTheDay.Core.Content;
using PictureOfTheDay.Core.Models;

namespace PictureOfTheDay.Tests;

public sealed class FallbackSelectorTests
{
    private static readonly DatasetItem SampleItem = new()
    {
        Id = 1,
        Title = "Target",
        Author = "Author"
    };

    [Fact]
    public void Select_WhenPrimaryReturnsEnoughItems_DoesNotInvokeFallback()
    {
        var primary = new StubSelector<string>(["A", "B", "C"]);
        var fallback = new StubSelector<string>(["X", "Y", "Z"]);

        var sut = primary.WithFallback(fallback);
        var result = sut.Select(SampleItem, count: 3, seed: 42);

        Assert.Equal(["A", "B", "C"], result);
        Assert.Equal(1, primary.CallCount);
        Assert.Equal(0, fallback.CallCount);
    }

    [Fact]
    public void Select_WhenPrimaryReturnsFewerThanCount_FillsAndDeduplicatesFromFallback()
    {
        var primary = new StubSelector<string>(["Alpha", "Beta"]);
        var fallback = new StubSelector<string>(["alpha", "BETA", "Gamma", "Delta"]);

        var sut = primary.WithFallback(fallback, StringComparer.OrdinalIgnoreCase);
        var result = sut.Select(SampleItem, count: 3, seed: 42);

        Assert.Equal(["Alpha", "Beta", "Gamma"], result);
        Assert.Equal(1, primary.CallCount);
        Assert.Equal(1, fallback.CallCount);
    }

    [Fact]
    public void Select_SupportsMultiLevelFallbackChainAndNonStringTypes()
    {
        var first = new StubSelector<int>([1]);
        var second = new StubSelector<int>([1, 2]);
        var third = new StubSelector<int>([2, 3, 4]);

        var sut = first
            .WithFallback(second)
            .WithFallback(third);

        var result = sut.Select(SampleItem, count: 3, seed: 7);

        Assert.Equal([1, 2, 3], result);
    }

    [Fact]
    public void Select_WhenCountIsZeroOrNegative_ReturnsEmptyWithoutCallingSelectors()
    {
        var primary = new StubSelector<string>(["A"]);
        var fallback = new StubSelector<string>(["B"]);

        var sut = primary.WithFallback(fallback);

        Assert.Empty(sut.Select(SampleItem, count: 0, seed: 1));
        Assert.Empty(sut.Select(SampleItem, count: -2, seed: 1));
        Assert.Equal(0, primary.CallCount);
        Assert.Equal(0, fallback.CallCount);
    }

    [Fact]
    public void ConstructorAndSelect_ThrowOnNullArguments()
    {
        var stub = new StubSelector<string>([]);

        Assert.Throws<ArgumentNullException>(() => new FallbackSelector<string>(null!, stub));
        Assert.Throws<ArgumentNullException>(() => new FallbackSelector<string>(stub, null!));

        var sut = stub.WithFallback(stub);
        Assert.Throws<ArgumentNullException>(() => sut.Select(null!, 3, 1));
    }

    private sealed class StubSelector<T>(IReadOnlyList<T> items) : ISelector<T>
    {
        public int CallCount { get; private set; }

        public IReadOnlyList<T> Select(DatasetItem targetItem, int count, int seed)
        {
            CallCount++;
            return items.Take(Math.Max(0, count)).ToArray();
        }
    }
}
