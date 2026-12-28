namespace Pkmds.Rcl.Models;

public sealed record BankEntry
{
    public long Id { get; init; }
    public required PKM Pokemon { get; init; }
    public required string SpeciesName { get; init; }
    public string? Tag { get; init; }
    public string? SourceSave { get; init; }
    public DateTimeOffset AddedAt { get; init; }
}

/// <summary>Unreadable records stay in IndexedDB and are included in the full JSON backup.</summary>
public sealed record BankReadResult(IReadOnlyList<BankEntry> Entries, IReadOnlyList<long> UnreadableIds)
{
    public int TotalCount => Entries.Count + UnreadableIds.Count;
}
