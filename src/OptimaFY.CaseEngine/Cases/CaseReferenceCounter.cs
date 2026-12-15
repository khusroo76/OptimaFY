namespace OptimaFY.CaseEngine.Cases;

/// <summary>
/// One row per calendar year: the counter behind <c>MMYYYY-{SHORT}-{000001}</c>. The counter resets on
/// 1 January, and the customer tag lives in the prefix while the sequence stays global for the year, so
/// two clients sharing a month never collide on a reference. Concurrency is guarded by the row-version
/// token; <c>CaseService</c> retries a lost race.
/// </summary>
public sealed class CaseReferenceCounter
{
    public int Year { get; private set; }

    public int LastNumber { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static CaseReferenceCounter Open(int year, DateTimeOffset now) => new()
    {
        Year = year,
        LastNumber = 0,
        UpdatedAt = now,
    };

    public int Advance(DateTimeOffset now)
    {
        LastNumber++;
        UpdatedAt = now;

        return LastNumber;
    }
}
