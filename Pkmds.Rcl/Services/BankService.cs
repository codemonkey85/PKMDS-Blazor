namespace Pkmds.Rcl.Services;

public partial class BankService(IJSRuntime js) : IBankService, IAsyncDisposable
{
    private static readonly HashSet<string> SupportedFormats = new(EntityFileExtension.GetExtensionsAll(), StringComparer.OrdinalIgnoreCase);

    private IJSObjectReference? module;

    public async ValueTask DisposeAsync()
    {
        if (module is not null)
        {
            await module.DisposeAsync();
        }
    }

    public async Task AddAsync(PKM pkm, string? tag = null, string? sourceSave = null)
    {
        await GetModuleAsync();
        var storedData = new byte[pkm.SIZE_STORED];
        pkm.WriteDecryptedDataStored(storedData);
        var b64 = Convert.ToBase64String(storedData);
        var meta = new BankMeta(
            pkm.Species,
            pkm.IsShiny,
            pkm.Nickname,
            pkm.Extension,
            tag,
            sourceSave);
        // Serialize via source-gen on our side, then hand IJS a JsonDocument.RootElement
        // (a trim-safe framework primitive). Blazor's marshaler writes the element's
        // underlying JSON structure across the boundary, so JS receives a real object —
        // not a string. That matters because if a service-worker rollout briefly leaves
        // a user with a stale cached bank.js (no parseMeta), an opaque string payload
        // would land in IndexedDB as the meta field, breaking the species/isShiny/tag
        // indexes and all subsequent reads.
        if (module is null)
        {
            return;
        }

        using var metaDoc = JsonSerializer.SerializeToDocument(meta, BankJsonContext.Default.BankMeta);
        await module.InvokeVoidAsync("addPokemon", b64, metaDoc.RootElement);
    }

    public async Task AddRangeAsync(IEnumerable<PKM> pokemon, string? tag = null, string? sourceSave = null)
    {
        await GetModuleAsync();
        // Collect all entries first and send in one JS call / one IDB transaction
        // rather than one round-trip per Pokémon.
        var entries = pokemon.Select(pkm =>
        {
            var storedData = new byte[pkm.SIZE_STORED];
            pkm.WriteDecryptedDataStored(storedData);
            return new BankAddEntry(
                Convert.ToBase64String(storedData),
                new BankMeta(
                    pkm.Species,
                    pkm.IsShiny,
                    pkm.Nickname,
                    pkm.Extension,
                    tag,
                    sourceSave));
        }).ToArray();

        if (entries.Length > 0)
        {
            if (module is null)
            {
                return;
            }

            // JsonDocument.RootElement over the array — see AddAsync for why we avoid
            // sending an opaque string payload across IJS during a SW rollout window.
            using var entriesDoc = JsonSerializer.SerializeToDocument(entries, BankJsonContext.Default.BankAddEntryArray);
            await module.InvokeVoidAsync("addRange", entriesDoc.RootElement);
        }
    }

    public async Task<BankReadResult> GetAllAsync()
    {
        await GetModuleAsync();
        if (module is null)
        {
            return new([], []);
        }

        byte[] rawUtf8;
        try
        {
            // Use the raw UTF-8 export to avoid an extra UTF-16 copy across JS interop.
            rawUtf8 = await module.InvokeAsync<byte[]>("exportAll");
        }
        catch (JSException ex) when (ex.Message.Contains("is not a function", StringComparison.OrdinalIgnoreCase))
        {
            rawUtf8 = await ReadLegacyEntriesAsync(module);
        }

        return DecodeEntries(DeserializeEntries(rawUtf8));
    }

    private static BankReadResult DecodeEntries(RawEntry?[] raw, long[]? requested = null)
    {
        var results = new List<BankEntry>(raw.Length);
        var unreadableIds = new List<long>();
        var missingIds = new List<long>();
        foreach (var (index, row) in raw.Index())
        {
            if (row is null && requested is not null)
            {
                missingIds.Add(requested[index]);
                continue;
            }

            if (row is null)
            {
                throw new JsonException("Bank record missing its ID.");
            }

            if (ReadPokemon(row) is not { } pkm)
            {
                unreadableIds.Add(row.Id);
                continue;
            }

            var speciesName = GameInfo.Strings.Species.Count > pkm.Species
                ? GameInfo.Strings.Species[pkm.Species]
                : string.Empty;

            if (!DateTimeOffset.TryParse(row.AddedAt, CultureInfo.InvariantCulture, out var addedAt))
            {
                addedAt = DateTimeOffset.UtcNow;
            }

            results.Add(new BankEntry
            {
                Id = row.Id,
                Pokemon = pkm,
                SpeciesName = string.IsNullOrEmpty(speciesName) ? "Unknown" : speciesName,
                Tag = row.Meta.Tag,
                SourceSave = row.Meta.SourceSave,
                AddedAt = addedAt
            });
        }

        return new(results, unreadableIds) { MissingIds = missingIds };
    }

    private static PKM? ReadPokemon(RawEntry row)
    {
        // Missing or unknown format hints can make PKHeX guess between same-sized formats.
        if (string.IsNullOrWhiteSpace(row.Meta?.Ext) || !SupportedFormats.Contains(row.Meta.Ext.TrimStart('.')) ||
            string.IsNullOrWhiteSpace(row.BytesBase64))
        {
            return null;
        }

        try
        {
            var bytes = Convert.FromBase64String(row.BytesBase64);
            return FileUtil.TryGetPKM(bytes, out var pkm, row.Meta.Ext) ? pkm : null;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            // Isolate decoding and parser failures to this row. A newer parser may recover it.
            return null;
        }
    }

    private static RawEntry?[] DeserializeEntries(byte[] utf8)
    {
        if (utf8.Length == 0)
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize(utf8, BankJsonContext.Default.RawEntryArray) ?? [];
        }
        catch (JsonException)
        {
            // Only pay for a DOM when an individual field has an incompatible JSON type.
            // Malformed documents and failures without a recoverable ID still propagate.
            using var document = JsonDocument.Parse(utf8);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw;
            }

            var entries = new List<RawEntry?>();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                try
                {
                    entries.Add(item.Deserialize(BankJsonContext.Default.RawEntry));
                }
                catch (JsonException) when (item.ValueKind == JsonValueKind.Object &&
                                            item.TryGetProperty("id", out var key) &&
                                            key.ValueKind == JsonValueKind.Number && key.TryGetInt64(out var id))
                {
                    entries.Add(new RawEntry { Id = id });
                }
            }

            return [.. entries];
        }
    }

    private static async Task<byte[]> ReadLegacyEntriesAsync(IJSObjectReference bankModule)
    {
        // Preserve both older read contracts during service-worker rollouts.
        // Only missing exports trigger fallback. Storage and JSON failures propagate.
        try
        {
            var json = await bankModule.InvokeAsync<string>("getAllPokemonJson");
            return string.IsNullOrEmpty(json) ? [] : Encoding.UTF8.GetBytes(json);
        }
        catch (JSException ex) when (ex.Message.Contains("is not a function", StringComparison.OrdinalIgnoreCase))
        {
            var element = await bankModule.InvokeAsync<JsonElement>("getAllPokemon");
            return element.ValueKind == JsonValueKind.Array ? Encoding.UTF8.GetBytes(element.GetRawText()) : [];
        }
    }

    public async Task DeleteAsync(long id)
    {
        await GetModuleAsync();
        if (module is null)
        {
            return;
        }

        await module.InvokeVoidAsync("deletePokemon", id);
    }

    public async Task ClearAsync()
    {
        await GetModuleAsync();
        if (module is null)
        {
            return;
        }

        await module.InvokeVoidAsync("clearAll");
    }

    public async Task<byte[]> ExportAsync()
    {
        await GetModuleAsync();
        // JS exportAll() returns a Uint8Array; Blazor marshals it directly to byte[].
        if (module is null)
        {
            return [];
        }

        return await module.InvokeAsync<byte[]>("exportAll");
    }

    public async Task ImportAsync(byte[] data)
    {
        await GetModuleAsync();
        if (module is null)
        {
            return;
        }

        await module.InvokeVoidAsync("importAll", data);
    }

    public async Task<bool> IsDuplicateAsync(PKM pkm)
    {
        var all = (await GetAllAsync()).Entries;
        var candidateBytes = new byte[pkm.SIZE_STORED];
        pkm.WriteDecryptedDataStored(candidateBytes);
        return all.Any(entry =>
        {
            var entryBytes = new byte[entry.Pokemon.SIZE_STORED];
            entry.Pokemon.WriteDecryptedDataStored(entryBytes);
            return entryBytes.AsSpan().SequenceEqual(candidateBytes);
        });
    }

    public async Task<(IReadOnlyList<PKM> Unique, IReadOnlyList<PKM> Duplicates)> PartitionDuplicatesAsync(
        IEnumerable<PKM> candidates)
    {
        var all = (await GetAllAsync()).Entries;

        // Build a hash set of existing entries' stored data (base64) for O(1) lookup.
        var existingHashes = all
            .Select(e =>
            {
                var data = new byte[e.Pokemon.SIZE_STORED];
                e.Pokemon.WriteDecryptedDataStored(data);
                return Convert.ToBase64String(data);
            })
            .ToHashSet();

        var unique = new List<PKM>();
        var duplicates = new List<PKM>();

        foreach (var pkm in candidates)
        {
            var storedBytes = new byte[pkm.SIZE_STORED];
            pkm.WriteDecryptedDataStored(storedBytes);
            if (existingHashes.Contains(Convert.ToBase64String(storedBytes)))
            {
                duplicates.Add(pkm);
            }
            else
            {
                unique.Add(pkm);
            }
        }

        return (unique, duplicates);
    }

    private async Task GetModuleAsync() =>
        module ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/bank.js");

    // ── DTOs for JS interop ──────────────────────────────────────────────
    // internal so that Pkmds.Tests can reference these types when setting up
    // JS interop mocks (via InternalsVisibleTo in Pkmds.Rcl.csproj).

    // Write-side payloads (replace anonymous types so source-gen can describe them).

    internal sealed record BankMeta(
        [property: JsonPropertyName("species")] ushort Species,
        [property: JsonPropertyName("isShiny")] bool IsShiny,
        [property: JsonPropertyName("nickname")] string Nickname,
        [property: JsonPropertyName("ext")] string Ext,
        [property: JsonPropertyName("tag")] string? Tag,
        [property: JsonPropertyName("sourceSave")] string? SourceSave);

    internal sealed record BankAddEntry(
        [property: JsonPropertyName("bytesBase64")] string BytesBase64,
        [property: JsonPropertyName("meta")] BankMeta Meta);

    // Read-side payloads. Mutable POCOs because the source-gen deserializer needs a
    // public parameterless constructor + settable properties to round-trip through
    // System.Text.Json on a JSON object with these property names.

    internal sealed class RawEntry
    {
        [JsonPropertyName("id")]
        public long Id { get; set; }

        [JsonPropertyName("bytesBase64")]
        public string BytesBase64 { get; set; } = string.Empty;

        [JsonPropertyName("meta")]
        public RawMeta Meta { get; set; } = new();

        [JsonPropertyName("addedAt")]
        public string AddedAt { get; set; } = string.Empty;
    }

    internal sealed class RawMeta
    {
        [JsonPropertyName("species")]
        public ushort Species { get; set; }

        [JsonPropertyName("isShiny")]
        public bool IsShiny { get; set; }

        [JsonPropertyName("nickname")]
        public string Nickname { get; set; } = string.Empty;

        [JsonPropertyName("ext")]
        public string Ext { get; set; } = string.Empty;

        [JsonPropertyName("tag")]
        public string? Tag { get; set; }

        [JsonPropertyName("sourceSave")]
        public string? SourceSave { get; set; }
    }

    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
    [JsonSerializable(typeof(IndexResponse))]
    [JsonSerializable(typeof(BankMeta))]
    [JsonSerializable(typeof(BankAddEntry[]))]
    [JsonSerializable(typeof(RawEntry[]))]
    internal sealed partial class BankJsonContext : JsonSerializerContext;
}
