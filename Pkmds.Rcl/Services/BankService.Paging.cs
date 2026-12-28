namespace Pkmds.Rcl.Services;

public partial class BankService
{
    private const int BatchSize = 200;

    public Task<BankIndex> GetIndexAsync() => ReadIndexAsync(retryIfEmptied: true);

    private async Task<BankIndex> ReadIndexAsync(bool retryIfEmptied)
    {
        await GetModuleAsync();
        byte[] bytes;
        try
        {
            bytes = await module!.InvokeAsync<byte[]>("readSummaries");
        }
        catch (JSException ex) when (ex.Message.Contains("is not a function", StringComparison.OrdinalIgnoreCase))
        {
            // A previous service worker may still have the old module.
            var all = await GetAllAsync();
            return new(all.Entries.Select(BankSummary.FromEntry).ToArray(), all.UnreadableIds);
        }

        var index = JsonSerializer.Deserialize(bytes, BankJsonContext.Default.IndexResponse)
                    ?? throw new JsonException("Missing Bank summaries.");
        var unreadable = new List<long>();
        var rows = index.Rows;
        var rebuild = rows.Index().Where(pair => pair.Item.NeedsRepair).Select(pair => pair.Index).ToArray();
        var transferred = bytes.Length;
        var cacheWritable = true;
        foreach (var batch in rebuild.Chunk(BatchSize))
        {
            var ids = batch.Select(i => rows[i].Id).ToArray();
            var raw = await ReadBatchAsync(ids);
            transferred += raw.Length;
            var records = DecodeBatch(raw, ids);
            var updates = new List<RawEntry>(batch.Length);
            for (var i = 0; i < batch.Length; i++)
            {
                var row = records[i];
                // Another tab can remove a record between the summary and batch reads.
                if (row is null)
                {
                    continue;
                }

                if (ReadPokemon(row) is not { } pokemon)
                {
                    unreadable.Add(row.Id);
                    continue;
                }

                var meta = row.Meta;
                meta.Species = pokemon.Species;
                meta.Nickname = pokemon.Nickname;
                meta.IsShiny = pokemon.IsShiny;
                rows[batch[i]] = new(row.Id, meta.Species, meta.Nickname, meta.IsShiny, meta.Ext,
                    meta.Tag, meta.SourceSave, row.AddedAt);
                updates.Add(row);
            }

            if (!cacheWritable || updates.Count == 0)
            {
                continue;
            }

            try
            {
                var payload = JsonSerializer.SerializeToUtf8Bytes(updates.ToArray(), BankJsonContext.Default.RawEntryArray);
                transferred += payload.Length;
                await module!.InvokeVoidAsync("cacheSummaries", payload);
            }
            catch (JSException)
            {
                // Storage pressure must not prevent reading. Retry on the next open.
                cacheWritable = false;
            }
        }

        var readable = rebuild.Length == 0 ? rows : rows.Where(x => !x.NeedsRepair).ToArray();
        if (rows.Length > 0 && readable.Length == 0 && unreadable.Count == 0)
        {
            // Every row disappeared during repair. Only a fresh index can
            // confirm an empty Bank. Repeated churn leaves raw backup enabled.
            if (!retryIfEmptied)
            {
                throw new JsonException("Bank changed during both index reads.");
            }

            return await ReadIndexAsync(retryIfEmptied: false);
        }

        return new(readable, unreadable)
        {
            Rebuilt = rebuild.Length,
            SummaryBytes = bytes.Length,
            TotalPayloadBytes = transferred,
            ReadMs = index.ReadMs
        };
    }

    public async Task<BankReadResult> GetByIdsAsync(long[] ids)
    {
        if (ids.Length == 0)
        {
            return new([], []);
        }

        await GetModuleAsync();
        var entries = new List<BankEntry>(ids.Length);
        var unreadable = new List<long>();
        var missing = new List<long>();
        var transferred = 0;
        try
        {
            foreach (var batch in ids.Chunk(BatchSize))
            {
                var bytes = await ReadBatchAsync(batch);
                transferred += bytes.Length;
                var result = DecodeEntries(DecodeBatch(bytes, batch), batch);
                missing.AddRange(result.MissingIds);
                entries.AddRange(result.Entries);
                unreadable.AddRange(result.UnreadableIds);
            }
        }
        catch (JSException ex) when (ex.Message.Contains("is not a function", StringComparison.OrdinalIgnoreCase))
        {
            var backup = await GetAllAsync();
            var all = backup.Entries.ToDictionary(e => e.Id);
            var damaged = backup.UnreadableIds.ToHashSet();
            return new(ids.Where(all.ContainsKey).Select(id => all[id]).ToArray(), ids.Where(damaged.Contains).ToArray())
            {
                MissingIds = ids.Where(id => !all.ContainsKey(id) && !damaged.Contains(id)).ToArray()
            };
        }

        return new(entries, unreadable) { PayloadBytes = transferred, MissingIds = missing };
    }

    private static RawEntry?[] DecodeBatch(byte[] bytes, long[] ids)
    {
        var rows = DeserializeEntries(bytes);
        if (rows.Length != ids.Length || rows.Where((row, i) => row is not null && row.Id != ids[i]).Any())
        {
            throw new JsonException("Unexpected Bank record count or order.");
        }

        return rows;
    }

    private ValueTask<byte[]> ReadBatchAsync(long[] ids) => module!.InvokeAsync<byte[]>("readByIds", ids, true);

    internal sealed record IndexResponse(double ReadMs, BankSummary[] Rows);
}
