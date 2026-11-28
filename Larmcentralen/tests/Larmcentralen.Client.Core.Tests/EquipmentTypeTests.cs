using Larmcentralen.Client.Core.Models;
using Larmcentralen.Client.Core.Search;
using Larmcentralen.Client.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Larmcentralen.Client.Core.Tests;

/// <summary>Unit types in the app: the letter rule (the same as the server's), plurals, counts and the offline copy.</summary>
public sealed class EquipmentTypeTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"larm-types-{Guid.NewGuid():N}.db");

    private static readonly List<EquipmentType> Types =
    [
        new(1, "Härdugn", "härdugnar", "T"),
        new(2, "Anlöpningsugn", "anlöpningsugnar", "A"),
        new(3, "Tvätt", "tvättar", "W"),
        new(4, "Övrigt", null, null),
        new(5, "Pump", null, null),
        new(6, "Tornugn", null, "TA"),
    ];

    private static SyncSnapshot Snapshot() => TestData.Snapshot() with
    {
        Equipment =
        [
            new Equipment(10, "T101", null, 1, null, "Härdugn"),
            new Equipment(11, "T102", null, 1, null, "härdugn"),
            new Equipment(12, "W2", null, 1, null, "Tvätt"),
            new Equipment(13, "MAIN", null, 1, null, null),
            new Equipment(14, "P1", null, 1, null, "Pump"),
            new Equipment(15, "X1", null, 1, null, "Försvunnen typ"),
        ],
        EquipmentTypes = Types
    };

    [Theory]
    [InlineData("T105", "Härdugn")]
    [InlineData("t105", "Härdugn")]
    [InlineData(" A11 ", "Anlöpningsugn")]
    [InlineData("W4", "Tvätt")]
    [InlineData("TA12", "Tornugn")]
    [InlineData("TELEALARM", null)]
    [InlineData("MAIN", null)]
    [InlineData("Unilader", null)]
    [InlineData("N1", null)]
    [InlineData("12T", null)]
    [InlineData("", null)]
    public void The_letters_before_the_first_digit_must_equal_a_rule(string title, string? expected)
        => Assert.Equal(expected, EquipmentTypeRule.Resolve(title, Types)?.Name);

    [Fact]
    public void A_rule_for_N_makes_N1_match_and_Övrigt_never_matches()
    {
        Assert.Equal("Nod", EquipmentTypeRule.Resolve("N1", [.. Types, new(7, "Nod", null, "n")])?.Name);
        Assert.Null(EquipmentTypeRule.Resolve("Ö1", [new(4, "Övrigt", null, "Ö")]));
        Assert.Equal("Ånga", EquipmentTypeRule.Resolve("ÅG3", [new(8, "Ånga", null, "åg")])?.Name);
    }

    [Theory]
    [InlineData("T", true)]
    [InlineData("ÅÄÖ", true)]
    [InlineData("T1", false)]
    [InlineData("T A", false)]
    [InlineData("T-", false)]
    public void Prefixes_are_letters_only(string prefix, bool valid) => Assert.Equal(valid, EquipmentTypeRule.IsValidPrefix(prefix));

    [Fact]
    public void The_index_gives_the_type_plural_and_counts_unknown_or_missing_types_as_Övrigt()
    {
        var index = new AlarmIndex(Snapshot());

        Assert.True(index.SupportsEquipmentTypes);
        Assert.Equal("Övrigt", index.Types[^1].Name);
        Assert.Equal("Härdugn", index.TypeForTitle("T110")?.Name);
        Assert.Equal("härdugnar", index.PluralOf(index.Equipment.Single(e => e.Title == "T102")));
        Assert.Equal("enheter av typen Pump", index.PluralOf(index.Equipment.Single(e => e.Title == "P1")));
        Assert.Equal("enheter", index.PluralOf(index.Equipment.Single(e => e.Title == "MAIN")));

        Assert.Equal(2, index.UnitCountForType(Types[0]));
        Assert.Equal(1, index.UnitCountForType(Types[4]));
        // MAIN (no type) and X1 (a type not in the list).
        Assert.Equal(2, index.UnitCountForType(Types[3]));
    }

    [Fact]
    public void Without_a_list_from_the_server_no_types_are_known()
    {
        var index = new AlarmIndex(TestData.Snapshot());
        Assert.False(index.SupportsEquipmentTypes);
        Assert.Empty(index.Types);
        Assert.Null(index.TypeForTitle("T101"));
    }

    [Fact]
    public async Task The_offline_copy_keeps_the_types_and_an_old_copy_has_none()
    {
        var store = new LocalStore(_dbPath);
        await store.InitializeAsync(Ct);
        Assert.Null((await store.LoadAllAsync(Ct)).EquipmentTypes);

        await store.ReplaceAllAsync(Snapshot(), DateTimeOffset.UtcNow, Ct);
        var loaded = await new LocalStore(_dbPath).LoadAllAsync(Ct);
        Assert.Equal(Types.OrderBy(t => t.Id), loaded.EquipmentTypes!.OrderBy(t => t.Id));

        // A server without types: the copy says so again.
        await store.ReplaceAllAsync(TestData.Snapshot(), DateTimeOffset.UtcNow, Ct);
        Assert.Null((await store.LoadAllAsync(Ct)).EquipmentTypes);
    }

    [Fact]
    public async Task A_copy_from_an_older_app_gets_the_types_table()
    {
        await using (var connection = new SqliteConnection($"Data Source={_dbPath}"))
        {
            await connection.OpenAsync(Ct);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE Settings (Key TEXT PRIMARY KEY, Value TEXT NOT NULL);
                INSERT INTO Settings VALUES ('SchemaVersion', '4');
                """;
            await command.ExecuteNonQueryAsync(Ct);
        }

        var store = new LocalStore(_dbPath);
        await store.InitializeAsync(Ct);
        await store.ReplaceAllAsync(Snapshot(), DateTimeOffset.UtcNow, Ct);
        Assert.Equal(Types.Count, (await store.LoadAllAsync(Ct)).EquipmentTypes!.Count);
        Assert.Equal(LocalStore.SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), await store.GetSettingAsync("SchemaVersion", Ct));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _dbPath, _dbPath + "-wal", _dbPath + "-shm" })
            if (File.Exists(file)) File.Delete(file);
    }
}
