using MudBlazor.Extensions;

namespace Pkmds.Tests;

/// <summary>
/// Unit tests for <see cref="BankService" /> using bUnit's JS-interop mocks.
/// <see cref="BankService.RawEntry" /> and <see cref="BankService.RawMeta" /> are
/// <c>internal</c> and accessible here via <c>InternalsVisibleTo</c> in Pkmds.Rcl.csproj.
/// The bank JS contract passes UTF-8 bytes across the IJS boundary (trim-safe);
/// these tests mirror that by serializing entries with the service's own source-gen
/// context before handing them to the mock.
/// </summary>
public class BankServiceTests
{
    private const string TestFilesPath = "../../../TestFiles";

    private static byte[] GetStoredData(PKM pkm)
    {
        var data = new byte[pkm.SIZE_STORED];
        pkm.WriteDecryptedDataStored(data);
        return data;
    }

    /// <summary>
    /// Creates a <see cref="BankService" /> backed by bUnit's JS-interop mock with
    /// <paramref name="bankEntries" /> pre-loaded as the <c>exportAll</c>
    /// result. Legacy levels simulate a missing byte export, then missing JSON export.
    /// </summary>
    private static (BankService Service, BunitContext Ctx) CreateService(
        BankService.RawEntry[]? bankEntries = null, int legacyLevel = 0)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var json = JsonSerializer.Serialize(
            bankEntries ?? [],
            BankService.BankJsonContext.Default.RawEntryArray);

        var module = ctx.JSInterop.SetupModule("./js/bank.js");
        if (legacyLevel == 0)
        {
            module.Setup<byte[]>("exportAll").SetResult(System.Text.Encoding.UTF8.GetBytes(json));
        }
        else
        {
            module.Setup<byte[]>("exportAll").SetException(new JSException("exportAll is not a function"));
            if (legacyLevel == 1)
            {
                module.Setup<string>("getAllPokemonJson").SetResult(json);
            }
            else
            {
                module.Setup<string>("getAllPokemonJson").SetException(new JSException("getAllPokemonJson is not a function"));
                using var document = JsonDocument.Parse(json);
                module.Setup<JsonElement>("getAllPokemon").SetResult(document.RootElement.Clone());
            }
        }

        var jsRuntime = ctx.Services.GetRequiredService<IJSRuntime>();
        var service = new BankService(jsRuntime);
        return (service, ctx);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task GetAllAsync_ReadPaths_PreservePokemonBytesAndMetadata(int legacyLevel)
    {
        PKM[] pokemon = [new PK1 { Species = 25 }, new PK5 { Species = 133, Version = GameVersion.B }, new PK9 { Species = 6, Version = GameVersion.SL }];
        var stored = pokemon.Select(GetStoredData).ToArray();
        var addedAt = new DateTimeOffset(2020, 2, 3, 4, 5, 6, TimeSpan.FromHours(-5));
        var raw = pokemon.Select((pk, i) => new BankService.RawEntry
        {
            Id = 10 + i,
            BytesBase64 = Convert.ToBase64String(stored[i]),
            AddedAt = addedAt.ToString("O"),
            Meta = new() { Ext = pk.Extension, Tag = "évent 🎮", SourceSave = "Trainer's save" }
        }).ToArray();
        var (service, context) = CreateService(raw, legacyLevel);
        using var _ = context;
        await using var disposable = service;

        var (entries, unreadable) = await service.GetAllAsync();
        unreadable.Should().BeEmpty();

        entries.Select(entry => entry.Id).Should().Equal(10, 11, 12);
        for (var i = 0; i < entries.Count; i++)
        {
            GetStoredData(entries[i].Pokemon).Should().Equal(stored[i]);
            entries[i].Pokemon.GetType().Should().Be(pokemon[i].GetType());
            entries[i].Tag.Should().Be(raw[i].Meta.Tag);
            entries[i].SourceSave.Should().Be(raw[i].Meta.SourceSave);
            entries[i].AddedAt.Should().Be(addedAt);
            entries[i].AddedAt.Offset.Should().Be(addedAt.Offset);
            raw[i].BytesBase64.Should().Be(Convert.ToBase64String(stored[i]));
        }
    }

    [Fact]
    public async Task MixedRecords_ReadAndDuplicateChecksNeverDeleteAndBackupIncludesEveryRow()
    {
        await using var context = new BunitContext();
        var module = context.JSInterop.SetupModule("./js/bank.js");
        var pokemon = new PK9 { Species = 25, Version = GameVersion.SL };
        var encoded = Convert.ToBase64String(GetStoredData(pokemon));
        var backup = System.Text.Encoding.UTF8.GetBytes($$$"""
            [
              {"id":10,"bytesBase64":"invalid!","meta":{"ext":"pk9","tag":"keep me"}},
              {"id":11,"bytesBase64":"{{{encoded}}}","meta":{"ext":"pk9","tag":"évent"}},
              {"id":12,"bytesBase64":"AQID","meta":{"ext":"pk9"}},
              {"id":13,"bytesBase64":"{{{encoded}}}"},
              {"id":14,"bytesBase64":"{{{encoded}}}","meta":null},
              {"id":15,"bytesBase64":"{{{encoded}}}","meta":{"ext":"future"}}
            ]
            """);
        module.Setup<byte[]>("exportAll").SetResult(backup);
        await using var service = new BankService(context.Services.GetRequiredService<IJSRuntime>());

        var result = await service.GetAllAsync();
        result.TotalCount.Should().Be(6);
        result.UnreadableIds.Should().Equal(10, 12, 13, 14, 15);
        var entry = result.Entries.Should().ContainSingle().Which;
        entry.Id.Should().Be(11);
        entry.Tag.Should().Be("évent");
        GetStoredData(entry.Pokemon).Should().Equal(GetStoredData(pokemon));

        (await service.IsDuplicateAsync(pokemon)).Should().BeTrue();
        var (unique, duplicates) = await service.PartitionDuplicatesAsync([pokemon]);
        unique.Should().BeEmpty();
        duplicates.Should().ContainSingle().Which.Should().BeSameAs(pokemon);
        (await service.ExportAsync()).Should().Equal(backup);
        module.Invocations.Should().OnlyContain(call => call.Identifier == "exportAll");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task UnreadableRecords_AreReportedOnEveryReadPath(int legacyLevel)
    {
        var (service, context) = CreateService(
            [new() { Id = 42, BytesBase64 = "!", Meta = new() { Ext = "pk5" } }], legacyLevel);
        await using var ctx = context;
        await using var disposable = service;

        var result = await service.GetAllAsync();

        result.Entries.Should().BeEmpty();
        result.UnreadableIds.Should().Equal(42);
        context.JSInterop.Invocations.Should().NotContain(call => call.Identifier == "deletePokemon");
    }

    [Fact]
    public async Task BankReads_SeparateConcurrentRemovalsFromUnreadableRecords()
    {
        await using var context = new BunitContext();
        var module = context.JSInterop.SetupModule("./js/bank.js");
        module.Setup<byte[]>("readSummaries").SetResult("""
            {"readMs":1,"rows":[{"id":5,"needsRepair":true},{"id":6,"needsRepair":true}]}
            """u8.ToArray());
        module.Setup<byte[]>("readByIds", _ => true).SetResult("""[null,{"id":6,"meta":{"ext":42}}]"""u8.ToArray());
        await using var service = new BankService(context.Services.GetRequiredService<IJSRuntime>());

        var index = await service.GetIndexAsync();
        var page = await service.GetByIdsAsync([5, 6]);

        index.Entries.Should().BeEmpty();
        index.UnreadableIds.Should().Equal(6);
        page.MissingIds.Should().Equal(5);
        page.UnreadableIds.Should().Equal(6);
        page.TotalCount.Should().Be(1);
    }

    [Fact]
    public async Task Index_RepairsOnlyStaleRowsAndKeepsMatchingOrderAndRawBackup()
    {
        await using var context = new BunitContext();
        var module = context.JSInterop.SetupModule("./js/bank.js");
        var pokemon = new PK9 { Species = 25, Version = GameVersion.SL, Nickname = "Eevee" };
        var encoded = Convert.ToBase64String(GetStoredData(pokemon));
        var repair = System.Text.Encoding.UTF8.GetBytes($$$"""
            [{"id":2,"bytesBase64":"{{{encoded}}}","meta":{"species":133,"ext":"pk9","tag":"évent"}},
             {"id":4,"bytesBase64":"invalid!","meta":{"ext":"pk5"}}]
            """);
        module.Setup<byte[]>("readSummaries").SetResult("""
            {"readMs":1,"rows":[{"id":1,"species":133,"nickname":"Eevee","ext":"pk5","isShiny":true},
            {"id":2,"needsRepair":true},{"id":3,"species":25,"nickname":"ピカチュウ","ext":"pk9"},
            {"id":4,"needsRepair":true}]}
            """u8.ToArray());
        module.Setup<byte[]>("readByIds", _ => true).SetResult(repair);
        module.SetupVoid("cacheSummaries", _ => true).SetVoidResult();
        await using var service = new BankService(context.Services.GetRequiredService<IJSRuntime>());

        var index = await service.GetIndexAsync();

        index.Entries.Select(row => row.Id).Should().Equal(1, 2, 3);
        index.UnreadableIds.Should().Equal(4);
        index.Entries[0].IsShiny.Should().BeTrue();
        index.Entries[1].Species.Should().Be(25);
        index.Entries[1].Tag.Should().Be("évent");
        index.Entries[2].Nickname.Should().Be("ピカチュウ");
        var ids = module.Invocations.Single(call => call.Identifier == "readByIds").Arguments[0];
        ids.Should().BeOfType<long[]>().Which.Should().Equal(2, 4);
        var update = module.Invocations.Single(call => call.Identifier == "cacheSummaries").Arguments[0];
        var rows = JsonSerializer.Deserialize((byte[])update!, BankService.BankJsonContext.Default.RawEntryArray)!;
        rows.Should().ContainSingle().Which.BytesBase64.Should().Be(encoded);
        rows[0].Id.Should().Be(2);
        rows[0].Meta.Species.Should().Be(25);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BankTab_IncompatibleMetadataKeepsBackupAvailableAndReadableCardsVisible(bool includeReadable)
    {
        var state = new TestAppState();
        var refresh = new TestRefreshService();
        var app = new AppService(state, refresh, new LegalizationService(state));
        await using var context = BunitTestHelpers.CreateBunitContext(state, refresh, app);
        context.Services.AddScoped<IBankService, BankService>();
        var module = context.JSInterop.SetupModule("./js/bank.js");
        module.Setup<byte[]>("readSummaries").SetException(new JSException("readSummaries is not a function"));
        module.Setup<byte[]>("readByIds", _ => true).SetException(new JSException("readByIds is not a function"));
        var encoded = Convert.ToBase64String(GetStoredData(new PK9 { Species = 25, Version = GameVersion.SL }));
        var healthy = includeReadable ? $$$""",{"id":8,"bytesBase64":"{{{encoded}}}","meta":{"ext":"pk9"}}""" : "";
        var backup = System.Text.Encoding.UTF8.GetBytes($$$"""
            [{"id":7,"bytesBase64":"AQID","meta":{"ext":42}}{{{healthy}}}]
            """);
        module.Setup<byte[]>("exportAll").SetResult(backup);
        context.Render<MudPopoverProvider>();

        var cut = context.Render<PokemonBankTab>();

        cut.WaitForAssertion(() => cut.Find("details").TextContent.Should().Contain("7"));
        cut.Markup.Should().NotContain("The Pokémon Bank is empty");
        cut.FindAll(".bank-card").Count.Should().Be(includeReadable ? 1 : 0);
        var export = cut.FindAll("button").Single(button => button.TextContent.Trim() == "Export All");
        export.HasAttribute("disabled").Should().BeFalse();
        await export.ClickAsync(new());
        context.JSInterop.Invocations.Single(call => call.Identifier == "showFilePickerAndWrite")
            .Arguments[1].Should().BeEquivalentTo(backup);
        module.Invocations.Should().NotContain(call => call.Identifier == "deletePokemon");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BankTab_DeletingLastKnownRowRechecksTheIndexBeforeDisablingBackup(bool duringRepair)
    {
        var state = new TestAppState();
        var refresh = new TestRefreshService();
        var app = new AppService(state, refresh, new LegalizationService(state));
        await using var context = BunitTestHelpers.CreateBunitContext(state, refresh, app);
        context.Services.AddScoped<IBankService, BankService>();
        context.Render<MudPopoverProvider>();
        var module = context.JSInterop.SetupModule("./js/bank.js");
        var rows = ApplicationBenchmarkFixtures.CreatePokemon(2);
        var replaced = false;
        for (var i = 0; i < 2; i++)
        {
            var index = i;
            var pokemon = rows[i];
            var summary = new BankSummary(i + 1, pokemon.Species, pokemon.Nickname, pokemon.IsShiny,
                pokemon.Extension, null, null, null, NeedsRepair: duringRepair && i == 0);
            module.Setup<byte[]>("readSummaries", _ => replaced == (index == 1)).SetResult(
                JsonSerializer.SerializeToUtf8Bytes(new BankService.IndexResponse(1, [summary]),
                    BankService.BankJsonContext.Default.IndexResponse));
            var record = new BankService.RawEntry
            {
                Id = i + 1,
                Meta = new() { Ext = pokemon.Extension },
                BytesBase64 = Convert.ToBase64String(GetStoredData(pokemon))
            };
            module.Setup<byte[]>("readByIds", call => ((long[])call.Arguments[0]!)[0] == record.Id &&
                call.Arguments[1] is true && (!duringRepair || index == 1) && replaced == (index == 1)).SetResult(
                JsonSerializer.SerializeToUtf8Bytes([record], BankService.BankJsonContext.Default.RawEntryArray));
        }

        var deleted = module.Setup<byte[]>("readByIds", call => (duringRepair || replaced) &&
            ((long[])call.Arguments[0]!)[0] == 1 && call.Arguments[1] is true);
        var cut = context.Render<PokemonBankTab>();
        if (!duringRepair)
        {
            cut.Find(".bank-card-nickname").TextContent.Should().Contain("BENCH0000");
        }

        replaced = true;
        deleted.SetResult("[null]"u8.ToArray());
        if (!duringRepair)
        {
            await cut.FindAll("button").Single(b => b.TextContent.Trim() == "Export .pk* Files").ClickAsync(new());
        }

        cut.WaitForAssertion(() => cut.Find(".bank-card-nickname").TextContent.Should().Contain("BENCH0001"));
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Export All").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public async Task BankTab_SlowerFirstPageCannotReplaceNewerFilter()
    {
        var state = new TestAppState();
        var refresh = new TestRefreshService();
        var app = new AppService(state, refresh, new LegalizationService(state));
        await using var context = BunitTestHelpers.CreateBunitContext(state, refresh, app);
        context.Services.AddScoped<IBankService, BankService>();
        context.Render<MudPopoverProvider>();
        var module = context.JSInterop.SetupModule("./js/bank.js");
        var rows = ApplicationBenchmarkFixtures.CreatePokemon(21);
        var summaries = rows.Select((p, i) => new BankSummary(i + 1, p.Species, p.Nickname, p.IsShiny,
            p.Extension, null, null, null)).ToArray();
        module.Setup<byte[]>("readSummaries").SetResult(JsonSerializer.SerializeToUtf8Bytes(
            new BankService.IndexResponse(1, summaries), BankService.BankJsonContext.Default.IndexResponse));
        var pending = module.Setup<byte[]>("readByIds", call => ((long[])call.Arguments[0]!).Length == 20);
        var hit = ApplicationBenchmarkFixtures.CreateBankImport([rows[20]], [GetStoredData(rows[20])]);
        var record = JsonSerializer.Deserialize(hit, BankService.BankJsonContext.Default.RawEntryArray)!;
        record[0].Id = 21;
        module.Setup<byte[]>("readByIds", call => ((long[])call.Arguments[0]!).SequenceEqual(new long[] { 21 }))
            .SetResult(JsonSerializer.SerializeToUtf8Bytes(record, BankService.BankJsonContext.Default.RawEntryArray));

        var cut = context.Render<PokemonBankTab>();
        var search = cut.FindComponent<MudTextField<string>>();
        await cut.InvokeAsync(() => search.Instance.ValueChanged.InvokeAsync("bench0020"));
        cut.WaitForAssertion(() => cut.Find(".bank-card-nickname").TextContent.Should().Contain("BENCH0020"));
        var first = rows.Take(20).ToArray();
        await cut.InvokeAsync(() => pending.SetResult(ApplicationBenchmarkFixtures.CreateBankImport(first,
            ApplicationBenchmarkFixtures.GetStoredBytes(first))));
        cut.FindAll(".bank-card").Should().ContainSingle();
        cut.Find(".bank-card-nickname").TextContent.Should().Contain("BENCH0020");
    }

    [Theory]
    [InlineData(21, 1, 20, false)]
    [InlineData(22, 2, 1, false)]
    [InlineData(21, 1, 20, true)]
    [InlineData(22, 2, 1, true)]
    public async Task BankTab_UnavailableRowRefillsCurrentPageOrClampsLastPage(int count, int expectedPage, int expectedCards, bool deleted)
    {
        var state = new TestAppState();
        var refresh = new TestRefreshService();
        var app = new AppService(state, refresh, new LegalizationService(state));
        await using var context = BunitTestHelpers.CreateBunitContext(state, refresh, app);
        context.Services.AddScoped<IBankService, BankService>();
        context.Render<MudPopoverProvider>();
        var module = context.JSInterop.SetupModule("./js/bank.js");
        var pokemon = ApplicationBenchmarkFixtures.CreatePokemon(count);
        var summaries = pokemon.Select((p, i) => new BankSummary(i + 1, p.Species, p.Nickname, p.IsShiny,
            p.Extension, null, null, null)).ToArray();
        module.Setup<byte[]>("readSummaries").SetResult(JsonSerializer.SerializeToUtf8Bytes(
            new BankService.IndexResponse(1, summaries), BankService.BankJsonContext.Default.IndexResponse));
        var rows = pokemon.Select((p, i) => new BankService.RawEntry
        {
            Id = i + 1,
            Meta = new() { Ext = p.Extension },
            BytesBase64 = i == 20 ? "" : Convert.ToBase64String(GetStoredData(p))
        }).ToArray();
        void StubPage(int id, BankService.RawEntry[] records) =>
            module.Setup<byte[]>("readByIds", call => ((long[])call.Arguments[0]!)[0] == id)
                .SetResult(JsonSerializer.SerializeToUtf8Bytes(records, BankService.BankJsonContext.Default.RawEntryArray));
        StubPage(1, rows[..20]);
        if (deleted)
        {
            rows[20] = null!;
        }

        StubPage(21, rows[20..]);
        StubPage(22, rows[21..]);

        var cut = context.Render<PokemonBankTab>();
        var pages = cut.FindComponent<MudPagination>();
        await cut.InvokeAsync(() => pages.Instance.SelectedChanged.InvokeAsync(2));

        if (deleted)
        {
            cut.FindAll("details").Should().BeEmpty();
        }
        else
        {
            cut.Find("details").TextContent.Should().Contain("21");
        }

        cut.FindAll(".bank-card").Count.Should().Be(expectedCards);
        cut.FindComponent<MudPagination>().Instance.GetState(x => x.Selected).Should().Be(expectedPage);
    }

    [Theory]
    [InlineData("removed")]
    [InlineData("unreadable")]
    [InlineData("unchanged")]
    public async Task BankTab_ReloadKeepsReadableSelectionsAndWarnsOnlyWhenSelectionShrinks(string change)
    {
        var state = new TestAppState();
        var refresh = new TestRefreshService();
        var app = new AppService(state, refresh, new LegalizationService(state));
        await using var context = BunitTestHelpers.CreateBunitContext(state, refresh, app);
        context.Services.AddScoped<IBankService, BankService>();
        var module = context.JSInterop.SetupModule("./js/bank.js");
        module.Setup<byte[]>("readSummaries").SetException(new JSException("readSummaries is not a function"));
        module.Setup<byte[]>("readByIds", _ => true).SetException(new JSException("readByIds is not a function"));
        var encoded = Convert.ToBase64String(GetStoredData(new PK9 { Species = 25, Version = GameVersion.SL }));
        var rows = Enumerable.Range(1, 4).Select(id => new BankService.RawEntry
        {
            Id = id,
            BytesBase64 = encoded,
            Meta = new() { Ext = "pk9" }
        }).ToList();
        var reloading = false;
        module.Setup<byte[]>("exportAll", _ => !reloading)
            .SetResult(JsonSerializer.SerializeToUtf8Bytes(rows.ToArray(), BankService.BankJsonContext.Default.RawEntryArray));

        // Removing unselected ID 4 triggers a real reload. Simulate a concurrent change to selected ID 1.
        rows.RemoveAt(3);
        if (change == "removed")
        {
            rows.RemoveAt(0);
        }
        else if (change == "unreadable")
        {
            rows[0].BytesBase64 = "invalid!";
        }
        module.Setup<byte[]>("exportAll", _ => reloading)
            .SetResult(JsonSerializer.SerializeToUtf8Bytes(rows.ToArray(), BankService.BankJsonContext.Default.RawEntryArray));
        context.Render<MudPopoverProvider>();
        var dialogs = context.Render<MudDialogProvider>();
        var cut = context.Render<PokemonBankTab>();
        var boxes = cut.FindComponents<MudCheckBox<bool>>();
        await cut.InvokeAsync(() => boxes[0].Instance.ValueChanged.InvokeAsync(true));
        await cut.InvokeAsync(() => boxes[2].Instance.ValueChanged.InvokeAsync(true));
        cut.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Export .pk* (2)");

        reloading = true;
        var remove = cut.FindAll("button[title='Remove from bank']").Last().ClickAsync(new());
        dialogs.WaitForAssertion(() => dialogs.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Remove"));
        await dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "Remove").ClickAsync(new());
        await remove;

        var selected = cut.FindComponents<MudCheckBox<bool>>().Select(box => box.Instance.GetState(x => x.Value));
        var warnings = context.Services.GetRequiredService<ISnackbar>().ShownSnackbars
            .Where(snackbar => snackbar.Severity == MudBlazor.Severity.Warning);
        if (change == "unchanged")
        {
            selected.Should().Equal(true, false, true);
            cut.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Export .pk* (2)");
            warnings.Should().BeEmpty();
        }
        else
        {
            selected.Should().Equal(false, true);
            cut.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Export .pk* (1)");
            warnings.Should().ContainSingle().Which.Message.Should().Contain("Some selected entries are no longer available");
        }
    }

    [Fact]
    public async Task GetAllAsync_StorageFailure_PropagatesWithoutLegacyReadOrDelete()
    {
        using var context = new BunitContext();
        var module = context.JSInterop.SetupModule("./js/bank.js");
        module.Setup<byte[]>("exportAll").SetException(new JSException("IndexedDB transaction failed."));
        await using var service = new BankService(context.Services.GetRequiredService<IJSRuntime>());

        var read = () => service.GetAllAsync();

        await read.Should().ThrowAsync<JSException>().WithMessage("IndexedDB transaction failed.");
        module.Invocations.Should().NotContain(invocation => invocation.Identifier == "getAllPokemonJson" || invocation.Identifier == "deletePokemon");
    }

    [Fact]
    public async Task GetAllAsync_MalformedJson_PropagatesWithoutDeletingRecords()
    {
        using var context = new BunitContext();
        var module = context.JSInterop.SetupModule("./js/bank.js");
        module.Setup<byte[]>("exportAll").SetResult("not-json"u8.ToArray());
        await using var service = new BankService(context.Services.GetRequiredService<IJSRuntime>());

        var read = () => service.GetAllAsync();

        await read.Should().ThrowAsync<JsonException>();
        module.Invocations.Should().NotContain(invocation => invocation.Identifier == "getAllPokemonJson" || invocation.Identifier == "deletePokemon");
    }

    [Fact]
    public async Task GetAllAsync_EmptyBank_ReturnsZeroRecords()
    {
        var (service, ctx) = CreateService();

        var result = await service.GetAllAsync();

        result.TotalCount.Should().Be(0);

        await service.DisposeAsync();
        ctx.Dispose();
    }

    [Fact]
    public async Task IsDuplicateAsync_EmptyBank_ReturnsFalse()
    {
        var (service, ctx) = CreateService();

        var data = File.ReadAllBytes(Path.Combine(TestFilesPath, "Lucario_B06DDFAD.pk5"));
        FileUtil.TryGetPKM(data, out var pkm, ".pk5").Should().BeTrue();

        var result = await service.IsDuplicateAsync(pkm!);

        result.Should().BeFalse();

        await service.DisposeAsync();
        ctx.Dispose();
    }

    [Fact]
    public async Task PartitionDuplicatesAsync_EmptyBank_AllReturnedAsUnique()
    {
        var (service, ctx) = CreateService();

        var data = File.ReadAllBytes(Path.Combine(TestFilesPath, "Lucario_B06DDFAD.pk5"));
        FileUtil.TryGetPKM(data, out var pkm, ".pk5").Should().BeTrue();

        var (unique, duplicates) = await service.PartitionDuplicatesAsync([pkm!]);

        unique.Should().ContainSingle();
        duplicates.Should().BeEmpty();

        await service.DisposeAsync();
        ctx.Dispose();
    }

    [Fact]
    public async Task PartitionDuplicatesAsync_BankContainsPkm_DetectedAsDuplicate()
    {
        var data = File.ReadAllBytes(Path.Combine(TestFilesPath, "Lucario_B06DDFAD.pk5"));
        FileUtil.TryGetPKM(data, out var pkm, ".pk5").Should().BeTrue();
        pkm.Should().NotBeNull();

        // Seed the bank with a RawEntry whose bytesBase64 matches the test PKM.
        var rawEntry = new BankService.RawEntry
        {
            Id = 1,
            BytesBase64 = Convert.ToBase64String(GetStoredData(pkm)),
            Meta = new BankService.RawMeta
            {
                Species = pkm.Species,
                IsShiny = pkm.IsShiny,
                Nickname = pkm.Nickname,
                Ext = pkm.Extension,
                Tag = null
            },
            AddedAt = DateTimeOffset.UtcNow.ToString("O")
        };

        var (service, ctx) = CreateService([rawEntry]);

        var (unique, duplicates) = await service.PartitionDuplicatesAsync([pkm]);

        unique.Should().BeEmpty();
        duplicates.Should().ContainSingle();

        await service.DisposeAsync();
        ctx.Dispose();
    }

    [Fact]
    public async Task ExportAsync_ReturnsExpectedBytes()
    {
        var expectedBytes = "test json"u8.ToArray();

        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.JSInterop
            .SetupModule("./js/bank.js")
            .Setup<byte[]>("exportAll")
            .SetResult(expectedBytes);

        var service = new BankService(ctx.Services.GetRequiredService<IJSRuntime>());

        var result = await service.ExportAsync();

        result.Should().BeEquivalentTo(expectedBytes);

        await service.DisposeAsync();
        ctx.Dispose();
    }
}
