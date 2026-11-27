namespace BabyLogLite.Core;

public sealed record Feeding(Guid Id, int Milliliters, DateTimeOffset RecordedAt);

public interface IFeedingLog
{
    Feeding? Record(int milliliters);
    IReadOnlyList<Feeding> List();
}

public interface IFeedingStore
{
    void Add(Feeding feeding);
    IReadOnlyList<Feeding> List();
}

public sealed class FeedingLog(IFeedingStore store, TimeProvider clock) : IFeedingLog
{
    public Feeding? Record(int milliliters)
    {
        if (milliliters <= 0)
            return null;

        var feeding = new Feeding(Guid.NewGuid(), milliliters, clock.GetUtcNow());
        store.Add(feeding);
        return feeding;
    }

    public IReadOnlyList<Feeding> List() => store.List();
}
