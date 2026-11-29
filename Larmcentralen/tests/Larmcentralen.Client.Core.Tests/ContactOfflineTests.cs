using System.Globalization;
using Larmcentralen.Client.Core.Models;
using Larmcentralen.Client.Core.Search;
using Larmcentralen.Client.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Larmcentralen.Client.Core.Tests;

/// <summary>"Ring" offline: contacts and orders in the local copy, and who to call for an alarm. Names are invented.</summary>
public sealed class ContactOfflineTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"larm-contacts-{Guid.NewGuid():N}.db");
    private static readonly DateTime Created = new(2026, 3, 20, 9, 0, 0, DateTimeKind.Utc);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in new[] { _dbPath, _dbPath + "-wal", _dbPath + "-shm" })
            if (File.Exists(f)) File.Delete(f);
    }

    /// <summary>
    /// Avdelning 1 with T101 (own order) and T102 (inherits); alarm 100 on T101 has its own order, 101 inherits T101's,
    /// 102 on T102 inherits the avdelning's. Avdelning 2 has no order at all.
    /// </summary>
    private static SyncSnapshot Snapshot(bool withContacts = true) => new(
        Created,
        [new Area(1, "OCSS", null, null), new Area(2, "RU1", null, null)],
        [new Equipment(10, "T101", null, 1, null), new Equipment(11, "T102", null, 1, null), new Equipment(20, "MAIN", null, 2, null)],
        [
            new Alarm(100, "Temperatur", "M1", Severity.High, null, 10, Created, null),
            new Alarm(101, "Fläkt", "M2", Severity.Medium, null, 10, Created, null),
            new Alarm(102, "Dörr", "M3", Severity.Low, null, 11, Created, null),
            new Alarm(200, "Nödstopp", "M4", Severity.Critical, null, 20, Created, null),
        ],
        [],
        [],
        Contacts: withContacts
            ?
            [
                new Contact(1, "Anna Exempel", "+46700001111", 1, "Teamledare", "vardagar 07–16"),
                new Contact(2, "Erik Prov", "+46700002222", 2, "Underhåll el", null),
                new Contact(3, "Sara Test", "+46700003333", 2, "Underhåll el", null),
            ]
            : null,
        ContactOrders: withContacts
            ?
            [
                new ContactOrderEntry(1, 1, null, null, 0), new ContactOrderEntry(2, 1, null, null, 1),
                new ContactOrderEntry(3, null, 10, null, 1), new ContactOrderEntry(2, null, 10, null, 0),
                new ContactOrderEntry(3, null, null, 100, 0),
            ]
            : null);

    private static int[] Ids(IEnumerable<Contact> people) => people.Select(p => p.Id).ToArray();

    [Fact]
    public void Each_alarm_gets_the_most_specific_order_with_people()
    {
        var index = new AlarmIndex(Snapshot());
        Assert.Equal([3], Ids(index.ContactsFor(100)));         // its own
        Assert.Equal([2, 3], Ids(index.ContactsFor(101)));      // T101's, by position
        Assert.Equal([1, 2], Ids(index.ContactsFor(102)));      // the avdelning's
        Assert.Empty(index.ContactsFor(200));                   // nobody anywhere: no Ring card
        Assert.Empty(index.ContactsFor(999));
    }

    [Fact]
    public void An_avdelning_order_is_its_own_people_by_position_and_empty_without_one()
    {
        var index = new AlarmIndex(Snapshot());
        Assert.Equal([1, 2], Ids(index.AreaOrder(1)));
        Assert.Empty(index.AreaOrder(2));
        Assert.True(index.SupportsContacts);
        Assert.False(new AlarmIndex(Snapshot(withContacts: false)).SupportsContacts);
    }

    [Fact]
    public void A_unit_order_is_its_own_people_by_position_and_empty_when_it_inherits()
    {
        var index = new AlarmIndex(Snapshot());
        Assert.Equal([2, 3], Ids(index.UnitOrder(10)));
        Assert.Empty(index.UnitOrder(11));
        Assert.Equal(3, index.ContactCount);
    }

    [Fact]
    public async Task Contacts_and_orders_survive_the_local_copy_and_work_offline()
    {
        var store = new LocalStore(_dbPath);
        await store.InitializeAsync(Ct);
        await store.ReplaceAllAsync(Snapshot(), DateTimeOffset.UtcNow, Ct);

        var loaded = await new LocalStore(_dbPath).LoadAllAsync(Ct);
        Assert.Equal("vardagar 07–16", loaded.Contacts!.Single(c => c.Id == 1).Note);
        Assert.Equal(5, loaded.ContactOrders!.Count);
        var index = new AlarmIndex(loaded);
        Assert.Equal([2, 3], Ids(index.ContactsFor(101)));
    }

    [Fact]
    public async Task A_server_without_contacts_gives_no_ring_card_and_a_version_7_file_is_upgraded()
    {
        var store = new LocalStore(_dbPath);
        await store.InitializeAsync(Ct);
        await store.ReplaceAllAsync(Snapshot(withContacts: false), DateTimeOffset.UtcNow, Ct);
        await using (var connection = new SqliteConnection($"Data Source={_dbPath}"))
        {
            await connection.OpenAsync(Ct);
            await using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE Contacts; DROP TABLE ContactOrders; UPDATE Settings SET Value = '7' WHERE Key = 'SchemaVersion';";
            await command.ExecuteNonQueryAsync(Ct);
        }
        SqliteConnection.ClearAllPools();

        var upgraded = new LocalStore(_dbPath);
        await upgraded.InitializeAsync(Ct);
        var loaded = await upgraded.LoadAllAsync(Ct);

        Assert.Null(loaded.Contacts);
        Assert.Empty(new AlarmIndex(loaded).ContactsFor(100));
        Assert.Equal(LocalStore.SchemaVersion.ToString(CultureInfo.InvariantCulture), await upgraded.GetSettingAsync("SchemaVersion", Ct));

        // The next sync from a newer server fills it in.
        await upgraded.ReplaceAllAsync(Snapshot(), DateTimeOffset.UtcNow, Ct);
        var synced = new AlarmIndex(await upgraded.LoadAllAsync(Ct));
        Assert.Equal([3], Ids(synced.ContactsFor(100)));
    }

    [Fact]
    public void A_contact_missing_from_the_list_is_skipped_and_an_order_of_only_missing_people_falls_through()
    {
        var contacts = new Dictionary<int, Contact> { [1] = new(1, "Anna Exempel", "+46700001111", 1, "Teamledare", null) };
        var entries = new[] { new ContactOrderEntry(9, null, null, 100, 0), new ContactOrderEntry(1, 1, null, null, 0) };
        Assert.Equal([1], Ids(ContactResolver.Resolve(100, 10, 1, entries, contacts)));
    }
}
