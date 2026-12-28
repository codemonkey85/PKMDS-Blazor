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
    public IReadOnlyList<long> MissingIds { get; init; } = [];
    internal int PayloadBytes { get; init; }
    public int TotalCount => Entries.Count + UnreadableIds.Count;
}

public sealed record BankSummary(long Id, ushort Species, string Nickname, bool IsShiny, string Ext,
    string? Tag, string? SourceSave, string? AddedAt, bool NeedsRepair = false)
{
    [JsonIgnore]
    public string SpeciesName => Species < GameInfo.Strings.Species.Count ? GameInfo.Strings.Species[Species] : "Unknown";

    internal static BankSummary FromEntry(BankEntry entry) => new(entry.Id, entry.Pokemon.Species,
        entry.Pokemon.Nickname, entry.Pokemon.IsShiny, entry.Pokemon.Extension, entry.Tag, entry.SourceSave,
        entry.AddedAt.ToString("O", CultureInfo.InvariantCulture));
}

public sealed record BankIndex(IReadOnlyList<BankSummary> Entries, IReadOnlyList<long> UnreadableIds)
{
    internal int Rebuilt { get; init; }
    internal int SummaryBytes { get; init; }
    internal int TotalPayloadBytes { get; init; }
    internal double ReadMs { get; init; }
}
