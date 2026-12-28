namespace Pkmds.Rcl.Services;

// The standalone legalization worker also compiles IAppState. Only UI hosts
// need to own display results.
public interface ISlotLegalityHost
{
    SlotLegalityCache? SlotLegality { get; }
}

/// <summary>Owned by the active save. Only display status and source bytes survive an analysis.</summary>
public sealed class SlotLegalityCache(SaveFile save, TimeProvider? clock = null)
{
    private const int PartySlots = 6;
    private readonly Dictionary<int, Entry> slots = [];
    private Context? context;

    // The isolated loopback harness runs the same display calls with reuse disabled.
    internal bool Enabled { get; set; } = true;
    internal int Analyses { get; private set; }
    internal int Count => slots.Count;
    internal int SnapshotBytes => slots.Values.Sum(entry => entry.Data.Length);

    // Benchmark only. Allocate an equivalent cache with the same capacity,
    // avoiding GC noise from analyses and discarded dictionary growth buffers.
    internal long MeasureCopyBytes()
    {
        var start = GC.GetTotalAllocatedBytes(true);
        var copy = new SlotLegalityCache(save) { context = context };
        copy.slots.EnsureCapacity(slots.EnsureCapacity(0));
        foreach (var (key, entry) in slots)
        {
            copy.slots.Add(key, new((byte[])entry.Data.Clone(), entry.Status));
        }
        var allocated = GC.GetTotalAllocatedBytes(true) - start;
        GC.KeepAlive(copy);
        return allocated;
    }

    // Let's Go mounts up to 1,000 slots at once. Share one yielding queue
    // per save instead of starting one timer per stale indicator.
    private readonly Queue<Action> pendingIndicators = [];
    internal Task IndicatorRefresh { get; private set; } = Task.CompletedTask;

    internal void QueueIndicator(Action refresh)
    {
        pendingIndicators.Enqueue(refresh);
        if (IndicatorRefresh.IsCompleted)
        {
            IndicatorRefresh = RefreshIndicatorsAsync();
        }
    }

    private async Task RefreshIndicatorsAsync()
    {
        while (pendingIndicators.Count > 0)
        {
            await Task.Delay(1);
            for (var i = 0; i < 8 && pendingIndicators.TryDequeue(out var refresh); i++)
            {
                refresh();
            }
        }
    }

    internal (DateOnly Local, DateOnly Go) CurrentDates => CaptureDates(clock ?? TimeProvider.System);

    internal static (DateOnly Local, DateOnly Go) CaptureDates(TimeProvider time)
    {
        // IPogoDateRange clamps open-ended encounters to the UTC+12 date.
        var utc = time.GetUtcNow().UtcDateTime;
        return (DateOnly.FromDateTime(utc.ToLocalTime()), DateOnly.FromDateTime(utc.AddHours(12)));
    }

    internal LegalityStatus Get(IAppService service, PKM pokemon, int? box, int slot, bool party)
    {
        // Let's Go has a single flat grid spanning PKHeX's logical boxes.
        if (!party && box is null && save is SAV7b && slot >= 0)
        {
            box = slot / save.BoxSlotCount;
            slot %= save.BoxSlotCount;
        }

        // Unknown formats can have extra state outside Data. Use the normal path
        // until the complete representation is known (including side games).
        if (!Enabled || pokemon.GetType() != save.PKMType || pokemon.Species == 0 ||
            pokemon is not (PK1 or PK2 or PK3 or PK4 or PK5 or PK6 or PK7 or PK8 or PK9 or PB7 or PA8 or PB8 or PA9) ||
            (party ? (uint)slot >= PartySlots :
                box is null || (uint)box.Value >= save.BoxCount || (uint)slot >= save.BoxSlotCount))
        {
            return Analyze(service, pokemon, party);
        }

        var current = Context.Capture(save, CurrentDates);
        if (context != current)
        {
            slots.Clear();
            context = current;
        }

        var key = party ? -1 - slot : box.GetValueOrDefault() * save.BoxSlotCount + slot;
        scoped Span<byte> bytes = pokemon.Data;
        // GB names live in the surrounding list. PK2 also stores egg state
        // outside Data. Avoid serialization methods that refresh checksums.
        if (pokemon is PK1 or PK2)
        {
            Span<byte> gb = stackalloc byte[bytes.Length + pokemon.OriginalTrainerTrash.Length + pokemon.NicknameTrash.Length + 1];
            bytes.CopyTo(gb);
            pokemon.OriginalTrainerTrash.CopyTo(gb[bytes.Length..]);
            pokemon.NicknameTrash.CopyTo(gb[(bytes.Length + pokemon.OriginalTrainerTrash.Length)..]);
            gb[^1] = pokemon.IsEgg ? (byte)1 : (byte)0;
            bytes = gb;
        }

        if (slots.TryGetValue(key, out var previous) && bytes.SequenceEqual(previous.Data))
        {
            return previous.Status;
        }

        var status = Analyze(service, pokemon, party);
        var snapshot = previous.Data?.Length == bytes.Length ? previous.Data : new byte[bytes.Length];
        bytes.CopyTo(snapshot);
        slots[key] = new(snapshot, status);
        return status;
    }

    private LegalityStatus Analyze(IAppService service, PKM pokemon, bool party)
    {
        Analyses++;
        return LegalityUi.GetStatus(service.GetLegalityAnalysis(pokemon, party));
    }

    private readonly record struct Entry(byte[] Data, LegalityStatus Status);

    // PKHeX settings are mutable, so reference identity alone is insufficient.
    // Keep this projection in step with PKHeX.Core's LegalitySettings.
    private readonly record struct Context(
        string Trainer, uint Id, GameVersion Version, byte Gender, int Language,
        (byte, byte, byte) Region, EntityImportFlags ImportFlags, (DateOnly Local, DateOnly Go) Dates,
        (bool, bool, bool) Era, (bool, bool) WordFilter, (PKHexSeverity, PKHexSeverity) Home,
        (PKHexSeverity, bool, bool, bool, bool, bool, bool, bool, bool, bool) Handler,
        (PKHexSeverity, PKHexSeverity, bool, bool) Frame,
        (bool, PKHexSeverity, PKHexSeverity) Game, PKHexSeverity Nickname,
        (Rules, Rules, Rules, Rules, Rules, Rules, Rules, Rules, Rules, Rules, Rules, Rules) Names)
    {
        public static Context Capture(SaveFile save, (DateOnly Local, DateOnly Go) dates)
        {
            var s = ParseSettings.Settings;
            var r = s.Handler.Restrictions;
            var n = s.Nickname;
            return new(save.OT, save.ID32, save.Version, save.Gender, save.Language,
                save is IRegionOrigin region ? (region.Country, region.Region, region.ConsoleRegion) : default,
                SaveFile.DefaultImportFlags, dates,
                (ParseSettings.AllowGBEraEvents, ParseSettings.IsExclusivelyNintendoSwitchGBA(), ParseSettings.AllowGen1Tradeback),
                (s.WordFilter.CheckWordFilter, s.WordFilter.DisableWordFilterPastGen),
                (s.HOMETransfer.HOMETransferTrackerNotPresent, s.HOMETransfer.ZeroHeightWeight),
                (s.Handler.CurrentHandlerMismatch, s.Handler.CheckActiveHandler, r.AllowHandleOTGen6, r.AllowHandleOTGen7,
                    r.AllowHandleOTGen7b, r.AllowHandleOTGen8, r.AllowHandleOTGen8a, r.AllowHandleOTGen8b, r.AllowHandleOTGen9, r.AllowHandleOTGen9a),
                (s.FramePattern.RNGFrameNotFound3, s.FramePattern.RNGFrameNotFound4, s.FramePattern.EggRandomAnyType3, s.FramePattern.EggRandomAnyType4),
                (s.Game.Gen3.AllowBattleTowerTeamSwap, s.Game.Gen7.Gen7TransferStarPID, s.Game.Gen8.Gen8MemoryMissingHT),
                n.NicknamedAnotherSpecies,
                (n.Nickname12, n.Nickname3, n.Nickname4, n.Nickname5, n.Nickname6, n.Nickname7,
                    n.Nickname7b, n.Nickname8, n.Nickname8a, n.Nickname8b, n.Nickname9, n.Nickname9a));
        }
    }

    private readonly record struct Rules(PKHexSeverity Trade, PKHexSeverity Gift)
    {
        public static implicit operator Rules(NicknameRestriction rule) => new(rule.NicknamedTrade, rule.NicknamedMysteryGift);
    }
}
