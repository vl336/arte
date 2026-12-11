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
    public void Select_WhenPrimaryReturnsEnoughUniqueItems_DoesNotInvokeFallback()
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
    public void Select_WhenPrimaryHasDuplicatesDespiteMeetingCount_DeduplicatesAndFillsFromFallback()
    {
        var primary = new StubSelector<string>(["Alpha", "alpha", "Beta"]);
        var fallback = new StubSelector<string>(["BETA", "Gamma", "Delta"]);

        var sut = primary.WithFallback(fallback, StringComparer.OrdinalIgnoreCase);
        var result = sut.Select(SampleItem, count: 3, seed: 42);

        Assert.Equal(["Alpha", "Beta", "Gamma"], result);
        Assert.Equal(1, primary.CallCount);
        Assert.Equal(1, fallback.CallCount);
    }

    [Fact]
    public void Select_WhenCombinedUniqueItemsAreFewerThanCount_ReturnsAllAvailableUniqueItems()
    {
        var primary = new StubSelector<string>(["Alpha"]);
        var fallback = new StubSelector<string>(["alpha", "Beta"]);

        var sut = primary.WithFallback(fallback, StringComparer.OrdinalIgnoreCase);
        var result = sut.Select(SampleItem, count: 4, seed: 42);

        Assert.Equal(["Alpha", "Beta"], result);
    }

    [Fact]
    public void Select_MultiLevelChain_PreservesComparerAndDerivesDeterministicSeeds()
    {
        var first = new StubSelector<string>(["One"]);
        var second = new StubSelector<string>(["one", "Two"]);
        var third = new StubSelector<string>(["TWO", "Three", "Four"]);

        var sut = first
            .WithFallback(second, StringComparer.OrdinalIgnoreCase)
            .WithFallback(third);

        var result = sut.Select(SampleItem, count: 3, seed: 7);

        Assert.Equal(["One", "Two", "Three"], result);
        Assert.Equal([7], first.SeenSeeds);
        Assert.Equal([HashCode.Combine(7, 1)], second.SeenSeeds);
        Assert.Equal([HashCode.Combine(7, 2)], third.SeenSeeds);
    }

    [Fact]
    public void Select_SupportsNonStringGenericTypes()
    {
        var first = new StubSelector<int>([10]);
        var second = new StubSelector<int>([10, 20, 30]);

        var sut = first.WithFallback(second);
        var result = sut.Select(SampleItem, count: 3, seed: 1);

        Assert.Equal([10, 20, 30], result);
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
    public void ConstructorsExtensionsAndSelect_ValidateArguments()
    {
        var stub = new StubSelector<string>([]);

        Assert.Throws<ArgumentNullException>(() => new FallbackSelector<string>(null!, stub));
        Assert.Throws<ArgumentNullException>(() => new FallbackSelector<string>(stub, null!));
        Assert.Throws<ArgumentNullException>(() => new FallbackSelector<string>((IEnumerable<ISelector<string>>)null!));
        Assert.Throws<ArgumentException>(() => new FallbackSelector<string>([]));
        Assert.Throws<ArgumentNullException>(() => new FallbackSelector<string>([stub, null!]));
        Assert.Throws<ArgumentNullException>(() => ((ISelector<string>)null!).WithFallback(stub));
        Assert.Throws<ArgumentNullException>(() => stub.WithFallback(null!));

        var sut = stub.WithFallback(stub);
        Assert.Throws<ArgumentNullException>(() => sut.Select(null!, 3, 1));
    }

    private sealed class StubSelector<T>(IReadOnlyList<T> items) : ISelector<T>
    {
        public int CallCount { get; private set; }
        public List<int> SeenSeeds { get; } = [];

        public IReadOnlyList<T> Select(DatasetItem targetItem, int count, int seed)
        {
            CallCount++;
            SeenSeeds.Add(seed);
            return items.Take(Math.Max(0, count)).ToArray();
        }
    }
}
