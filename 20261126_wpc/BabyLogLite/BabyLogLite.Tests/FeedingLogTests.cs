using BabyLogLite.Core;
using Xunit;

namespace BabyLogLite.Tests;

public sealed class FeedingLogTests
{
    private readonly MemoryStore store = new();
    private static readonly DateTimeOffset RecordedAt = new(2026, 11, 26, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RecordsAndListsFeeding()
    {
        var log = new FeedingLog(store, new FixedClock());

        var feeding = Assert.IsType<Feeding>(log.Record(120));

        Assert.NotEqual(Guid.Empty, feeding.Id);
        Assert.Equal(120, feeding.Milliliters);
        Assert.Equal(RecordedAt, feeding.RecordedAt);
        Assert.Equal(feeding, Assert.Single(log.List()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void RejectsNonPositiveAmounts(int milliliters)
    {
        var log = new FeedingLog(store, new FixedClock());

        Assert.Null(log.Record(milliliters));
        Assert.Empty(store.List());
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => RecordedAt;
    }

    private sealed class MemoryStore : IFeedingStore
    {
        private readonly List<Feeding> feedings = [];

        public void Add(Feeding feeding) => feedings.Add(feeding);

        public IReadOnlyList<Feeding> List() => feedings;
    }
}
