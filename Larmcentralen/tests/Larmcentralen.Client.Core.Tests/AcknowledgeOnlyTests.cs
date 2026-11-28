using System.Globalization;
using System.Text.Json;
using Larmcentralen.Client.Core.Models;
using Larmcentralen.Client.Core.Search;
using Larmcentralen.Client.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Larmcentralen.Client.Core.Tests;

/// <summary>Kvitteringslarm in the offline copy, and what the search list says to do ("Gör så här").</summary>
public sealed class AcknowledgeOnlyTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"larm-ack-{Guid.NewGuid():N}.db");
    private static readonly DateTime Created = new(2026, 3, 20, 9, 0, 0, DateTimeKind.Utc);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in new[] { _dbPath, _dbPath + "-wal", _dbPath + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }

    /// <summary>One unit with four alarms: each of the four "Gör så här" cases.</summary>
    private static SyncSnapshot Snapshot() => new(
        Created,
        [new Area(1, "OCSS", null, null)],
        [new Equipment(10, "T101", null, 1, null)],
        [
            new Alarm(1, "Nödstopp", "M1", Severity.Critical, null, 10, Created, null, IsAcknowledgeOnly: true),
            new Alarm(2, "Fläkt", "M2", Severity.High, null, 10, Created, null, IsAcknowledgeOnly: true),
            new Alarm(3, "Temperatur", "M3", Severity.Medium, null, 10, Created, null),
            new Alarm(4, "Lampa", "M4", Severity.Low, null, 10, Created, null),
        ],
        [
            new Solution(20, "Starta om fläkten", "1. Stäng av", 10, null, 2, Created, null),
            new Solution(21, "Byt säkring", null, 20, null, 2, Created, null),
            new Solution(30, "Kontrollera givaren", null, 10, null, 3, Created, null),
        ],
        [new AlarmSolution(2, 20), new AlarmSolution(2, 21), new AlarmSolution(3, 30)]);

    [Fact]
    public void Gor_sa_har_covers_kvittering_alone_kvittering_with_atgarder_atgarder_alone_and_nothing()
    {
        var index = new AlarmIndex(Snapshot());
        GuidanceKind Kind(int id) => index.GuidanceFor(index.GetDetails(id)!.Alarm).Kind;

        Assert.Equal(GuidanceKind.Acknowledge, Kind(1));
        Assert.Equal(GuidanceKind.AcknowledgeThenSolutions, Kind(2));
        Assert.Equal(2, index.GuidanceFor(index.GetDetails(2)!.Alarm).SolutionCount);
        Assert.Equal(GuidanceKind.Solutions, Kind(3));
        Assert.Equal(GuidanceKind.None, Kind(4));
    }

    [Fact]
    public async Task The_flag_survives_the_local_copy()
    {
        var store = new LocalStore(_dbPath);
        await store.InitializeAsync(Ct);
        await store.ReplaceAllAsync(Snapshot(), DateTimeOffset.UtcNow, Ct);

        var loaded = await new LocalStore(_dbPath).LoadAllAsync(Ct);

        Assert.Equal([1, 2], loaded.Alarms.Where(a => a.IsAcknowledgeOnly).Select(a => a.Id).Order());
    }

    [Fact]
    public async Task A_file_from_before_kvitteringslarm_is_upgraded_and_its_alarms_are_ordinary()
    {
        var store = new LocalStore(_dbPath);
        await store.InitializeAsync(Ct);
        await store.ReplaceAllAsync(Snapshot(), DateTimeOffset.UtcNow, Ct);
        // Make it look like version 6 wrote it: no column, older version number.
        await using (var connection = new SqliteConnection($"Data Source={_dbPath}"))
        {
            await connection.OpenAsync(Ct);
            await using var command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE Alarms DROP COLUMN IsAcknowledgeOnly; UPDATE Settings SET Value = '6' WHERE Key = 'SchemaVersion';";
            await command.ExecuteNonQueryAsync(Ct);
        }
        SqliteConnection.ClearAllPools();

        var upgraded = new LocalStore(_dbPath);
        await upgraded.InitializeAsync(Ct);
        var loaded = await upgraded.LoadAllAsync(Ct);

        Assert.Equal(4, loaded.Alarms.Count);
        Assert.All(loaded.Alarms, a => Assert.False(a.IsAcknowledgeOnly));
        Assert.Equal(LocalStore.SchemaVersion.ToString(CultureInfo.InvariantCulture), await upgraded.GetSettingAsync("SchemaVersion", Ct));
    }

    [Fact]
    public void An_older_server_without_the_flag_gives_ordinary_alarms()
    {
        const string json = """{"id":5,"title":"Dörr","alarmCode":null,"severity":"Låg","description":null,"equipmentId":10,"createdAt":"2026-03-20T09:00:00Z","updatedAt":null}""";
        var alarm = JsonSerializer.Deserialize<Alarm>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.False(alarm.IsAcknowledgeOnly);
    }
}
