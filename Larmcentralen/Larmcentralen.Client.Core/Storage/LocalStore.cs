using System.Globalization;
using Larmcentralen.Client.Core.Models;
using Microsoft.Data.Sqlite;

namespace Larmcentralen.Client.Core.Storage;

/// <summary>
/// The client's offline copy: areas, equipment, alarms and solutions in a local SQLite file,
/// plus small key/value settings (last sync time, recently viewed alarms).
/// Text is stored as SQLite TEXT, which is always UTF-8, so Swedish characters and HTML
/// round-trip unchanged.
/// </summary>
public class LocalStore(string databasePath)
{
    // 1: first version. 2: AlarmSolutions link table (shared solutions) and Equipment.EquipmentType.
    // 3: alarm definitions (an approach that was replaced). 4: AlarmCodes list and Alarms.AlarmCodeId.
    // 5: EquipmentTypes (unit types with their prefix rules). 6: AlarmEvents (the latest incoming alarms, for Aviseringar).
    // 7: Alarms.IsAcknowledgeOnly (kvitteringslarm). 8: Contacts and ContactOrders (who to call, offline).
    // 9: Outbox (votes, synpunkter and förslag written offline, sent on the next sync).
    /// <summary>The version this app writes. Files from older apps are upgraded in place.</summary>
    public const int SchemaVersion = 9;
    private const string HasContactsSetting = "HasContacts";
    private const string AlarmEventsFetchedAtSetting = "AlarmEventsFetchedAt";
    private const string HasAlarmLinksSetting = "HasAlarmLinks";
    private const string HasAlarmCodesSetting = "HasAlarmCodes";
    private const string HasEquipmentTypesSetting = "HasEquipmentTypes";
    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = databasePath,
        Mode = SqliteOpenMode.ReadWriteCreate
    }.ToString();

    public string DatabasePath { get; } = databasePath;

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(DatabasePath));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        await using var connection = await OpenAsync(ct);
        await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct);

        // Read the version this file was written with before anything overwrites it.
        await ExecuteAsync(connection, tx, "CREATE TABLE IF NOT EXISTS Settings (Key TEXT PRIMARY KEY, Value TEXT NOT NULL);", ct);
        var stored = int.TryParse(await ScalarAsync(connection, tx, "SELECT Value FROM Settings WHERE Key = 'SchemaVersion'", ct),
            NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

        await ExecuteAsync(connection, tx, """
            CREATE TABLE IF NOT EXISTS Areas (
                Id INTEGER PRIMARY KEY, Title TEXT NOT NULL, DisplayName TEXT, UpdatedAt TEXT);
            CREATE TABLE IF NOT EXISTS Equipment (
                Id INTEGER PRIMARY KEY, Title TEXT NOT NULL, DisplayName TEXT, AreaId INTEGER NOT NULL, UpdatedAt TEXT,
                EquipmentType TEXT);
            CREATE TABLE IF NOT EXISTS Alarms (
                Id INTEGER PRIMARY KEY, Title TEXT NOT NULL, AlarmCode TEXT, Severity TEXT NOT NULL,
                Description TEXT, EquipmentId INTEGER NOT NULL, CreatedAt TEXT NOT NULL, UpdatedAt TEXT,
                AlarmCodeId INTEGER, IsAcknowledgeOnly INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS Solutions (
                Id INTEGER PRIMARY KEY, Title TEXT NOT NULL, Content TEXT, SortOrder INTEGER NOT NULL,
                EstimatedTime TEXT, AlarmId INTEGER NOT NULL, CreatedAt TEXT NOT NULL, UpdatedAt TEXT);
            CREATE INDEX IF NOT EXISTS IX_Solutions_AlarmId ON Solutions (AlarmId);
            CREATE TABLE IF NOT EXISTS AlarmSolutions (
                AlarmId INTEGER NOT NULL, SolutionId INTEGER NOT NULL, PRIMARY KEY (AlarmId, SolutionId));
            CREATE INDEX IF NOT EXISTS IX_AlarmSolutions_SolutionId ON AlarmSolutions (SolutionId);
            CREATE TABLE IF NOT EXISTS AlarmCodes (Id INTEGER PRIMARY KEY, Code TEXT NOT NULL, Description TEXT);
            CREATE TABLE IF NOT EXISTS EquipmentTypes (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, PluralName TEXT, Prefix TEXT);
            CREATE TABLE IF NOT EXISTS Contacts (
                Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Phone TEXT NOT NULL, RoleId INTEGER NOT NULL, RoleName TEXT NOT NULL, Note TEXT);
            CREATE TABLE IF NOT EXISTS ContactOrders (
                ContactId INTEGER NOT NULL, AreaId INTEGER, EquipmentId INTEGER, AlarmId INTEGER, Position INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS Outbox (
                Id INTEGER PRIMARY KEY AUTOINCREMENT, Path TEXT NOT NULL, Body TEXT NOT NULL, CreatedAt TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS AlarmEvents (
                Id INTEGER PRIMARY KEY, AlarmId INTEGER NOT NULL, ReceivedAt TEXT NOT NULL, Severity TEXT NOT NULL,
                EquipmentTitle TEXT NOT NULL, AlarmCode TEXT NOT NULL, Title TEXT NOT NULL, Description TEXT);
            -- Left by version 3 (alarm definitions); the server no longer sends them.
            DROP TABLE IF EXISTS DefinitionSolutions;
            DROP TABLE IF EXISTS AlarmDefinitions;
            DELETE FROM Settings WHERE Key = 'HasDefinitions';
            """, ct);

        // Version 1 files: Equipment has no EquipmentType yet, and each solution's alarm is only in Solutions.AlarmId.
        var equipmentColumns = await QueryAsync(connection, tx, "SELECT name FROM pragma_table_info('Equipment')", r => r.GetString(0), ct);
        if (!equipmentColumns.Contains("EquipmentType", StringComparer.OrdinalIgnoreCase))
            await ExecuteAsync(connection, tx, "ALTER TABLE Equipment ADD COLUMN EquipmentType TEXT;", ct);
        if (stored < 2)
            await ExecuteAsync(connection, tx, "INSERT OR IGNORE INTO AlarmSolutions (AlarmId, SolutionId) SELECT AlarmId, Id FROM Solutions;", ct);
        var alarmColumns = await QueryAsync(connection, tx, "SELECT name FROM pragma_table_info('Alarms')", r => r.GetString(0), ct);
        if (!alarmColumns.Contains("AlarmCodeId", StringComparer.OrdinalIgnoreCase))
            await ExecuteAsync(connection, tx, "ALTER TABLE Alarms ADD COLUMN AlarmCodeId INTEGER;", ct);
        if (!alarmColumns.Contains("IsAcknowledgeOnly", StringComparer.OrdinalIgnoreCase))
            await ExecuteAsync(connection, tx, "ALTER TABLE Alarms ADD COLUMN IsAcknowledgeOnly INTEGER NOT NULL DEFAULT 0;", ct);

        // Never lower the version: a newer app may have written this file.
        await SetSettingAsync(connection, tx, "SchemaVersion",
            Math.Max(stored, SchemaVersion).ToString(CultureInfo.InvariantCulture), ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Replaces the whole local copy with a snapshot from the API, in one transaction.</summary>
    public async Task ReplaceAllAsync(SyncSnapshot snapshot, DateTimeOffset syncedAt, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct);

        await ExecuteAsync(connection, tx, "DELETE FROM ContactOrders; DELETE FROM Contacts; DELETE FROM EquipmentTypes; DELETE FROM AlarmCodes; DELETE FROM AlarmSolutions; DELETE FROM Solutions; DELETE FROM Alarms; DELETE FROM Equipment; DELETE FROM Areas;", ct);

        foreach (var a in snapshot.Areas)
            await ExecuteAsync(connection, tx,
                "INSERT INTO Areas (Id, Title, DisplayName, UpdatedAt) VALUES ($id, $title, $display, $updated)", ct,
                ("$id", a.Id), ("$title", a.Title), ("$display", a.DisplayName), ("$updated", ToText(a.UpdatedAt)));

        foreach (var e in snapshot.Equipment)
            await ExecuteAsync(connection, tx,
                "INSERT INTO Equipment (Id, Title, DisplayName, AreaId, UpdatedAt, EquipmentType) VALUES ($id, $title, $display, $area, $updated, $type)", ct,
                ("$id", e.Id), ("$title", e.Title), ("$display", e.DisplayName), ("$area", e.AreaId), ("$updated", ToText(e.UpdatedAt)),
                ("$type", e.EquipmentType));

        foreach (var a in snapshot.Alarms)
            await ExecuteAsync(connection, tx,
                """
                INSERT INTO Alarms (Id, Title, AlarmCode, Severity, Description, EquipmentId, CreatedAt, UpdatedAt, AlarmCodeId, IsAcknowledgeOnly)
                VALUES ($id, $title, $code, $severity, $description, $equipment, $created, $updated, $codeId, $ackOnly)
                """, ct,
                ("$id", a.Id), ("$title", a.Title), ("$code", a.AlarmCode), ("$severity", a.Severity),
                ("$description", a.Description), ("$equipment", a.EquipmentId),
                ("$created", ToText(a.CreatedAt)), ("$updated", ToText(a.UpdatedAt)), ("$codeId", a.AlarmCodeId), ("$ackOnly", a.IsAcknowledgeOnly ? 1 : 0));

        foreach (var s in snapshot.Solutions)
            await ExecuteAsync(connection, tx,
                """
                INSERT INTO Solutions (Id, Title, Content, SortOrder, EstimatedTime, AlarmId, CreatedAt, UpdatedAt)
                VALUES ($id, $title, $content, $sort, $time, $alarm, $created, $updated)
                """, ct,
                ("$id", s.Id), ("$title", s.Title), ("$content", s.Content), ("$sort", s.SortOrder),
                ("$time", s.EstimatedTime), ("$alarm", s.AlarmId),
                ("$created", ToText(s.CreatedAt)), ("$updated", ToText(s.UpdatedAt)));

        // A server that predates shared solutions sends no links: each solution then belongs to its AlarmId.
        var links = snapshot.AlarmSolutions ?? snapshot.Solutions.Select(s => new AlarmSolution(s.AlarmId, s.Id)).ToList();
        foreach (var l in links)
            await ExecuteAsync(connection, tx,
                "INSERT OR IGNORE INTO AlarmSolutions (AlarmId, SolutionId) VALUES ($alarm, $solution)", ct,
                ("$alarm", l.AlarmId), ("$solution", l.SolutionId));
        await SetSettingAsync(connection, tx, HasAlarmLinksSetting, snapshot.AlarmSolutions is null ? "false" : "true", ct);

        foreach (var c in snapshot.AlarmCodes ?? [])
            await ExecuteAsync(connection, tx, "INSERT INTO AlarmCodes (Id, Code, Description) VALUES ($id, $code, $description)", ct,
                ("$id", c.Id), ("$code", c.Code), ("$description", c.Description));
        await SetSettingAsync(connection, tx, HasAlarmCodesSetting, snapshot.AlarmCodes is null ? "false" : "true", ct);

        foreach (var t in snapshot.EquipmentTypes ?? [])
            await ExecuteAsync(connection, tx, "INSERT INTO EquipmentTypes (Id, Name, PluralName, Prefix) VALUES ($id, $name, $plural, $prefix)", ct,
                ("$id", t.Id), ("$name", t.Name), ("$plural", t.PluralName), ("$prefix", t.Prefix));
        await SetSettingAsync(connection, tx, HasEquipmentTypesSetting, snapshot.EquipmentTypes is null ? "false" : "true", ct);

        foreach (var c in snapshot.Contacts ?? [])
            await ExecuteAsync(connection, tx,
                "INSERT INTO Contacts (Id, Name, Phone, RoleId, RoleName, Note) VALUES ($id, $name, $phone, $role, $roleName, $note)", ct,
                ("$id", c.Id), ("$name", c.Name), ("$phone", c.Phone), ("$role", c.RoleId), ("$roleName", c.RoleName), ("$note", c.Note));
        foreach (var e in snapshot.ContactOrders ?? [])
            await ExecuteAsync(connection, tx,
                "INSERT INTO ContactOrders (ContactId, AreaId, EquipmentId, AlarmId, Position) VALUES ($contact, $area, $unit, $alarm, $position)", ct,
                ("$contact", e.ContactId), ("$area", e.AreaId), ("$unit", e.EquipmentId), ("$alarm", e.AlarmId), ("$position", e.Position));
        await SetSettingAsync(connection, tx, HasContactsSetting, snapshot.Contacts is null ? "false" : "true", ct);

        await SetSettingAsync(connection, tx, "LastSyncedAt", syncedAt.ToString("O", CultureInfo.InvariantCulture), ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Reads the whole local copy. Used at start-up to build the in-memory search index.</summary>
    public async Task<SyncSnapshot> LoadAllAsync(CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);

        var areas = await QueryAsync(connection, "SELECT Id, Title, DisplayName, UpdatedAt FROM Areas", r =>
            new Area(r.GetInt32(0), r.GetString(1), NullableString(r, 2), NullableDate(r, 3)), ct);

        var equipment = await QueryAsync(connection, "SELECT Id, Title, DisplayName, AreaId, UpdatedAt, EquipmentType FROM Equipment", r =>
            new Equipment(r.GetInt32(0), r.GetString(1), NullableString(r, 2), r.GetInt32(3), NullableDate(r, 4), NullableString(r, 5)), ct);

        var alarms = await QueryAsync(connection,
            "SELECT Id, Title, AlarmCode, Severity, Description, EquipmentId, CreatedAt, UpdatedAt, AlarmCodeId, IsAcknowledgeOnly FROM Alarms", r =>
            new Alarm(r.GetInt32(0), r.GetString(1), NullableString(r, 2), r.GetString(3), NullableString(r, 4),
                r.GetInt32(5), ParseDate(r.GetString(6)), NullableDate(r, 7), r.IsDBNull(8) ? null : r.GetInt32(8), r.GetInt64(9) != 0), ct);

        var solutions = await QueryAsync(connection,
            "SELECT Id, Title, Content, SortOrder, EstimatedTime, AlarmId, CreatedAt, UpdatedAt FROM Solutions", r =>
            new Solution(r.GetInt32(0), r.GetString(1), NullableString(r, 2), r.GetInt32(3), NullableString(r, 4),
                r.GetInt32(5), ParseDate(r.GetString(6)), NullableDate(r, 7)), ct);

        // Null when the copy came from a server without shared solutions, so the app hides sharing.
        List<AlarmSolution>? links = null;
        if (await ScalarAsync(connection, null, $"SELECT Value FROM Settings WHERE Key = '{HasAlarmLinksSetting}'", ct) == "true")
            links = await QueryAsync(connection, "SELECT AlarmId, SolutionId FROM AlarmSolutions", r =>
                new AlarmSolution(r.GetInt32(0), r.GetInt32(1)), ct);

        // Null when the copy came from a server without the code list.
        List<AlarmCode>? codes = null;
        if (await ScalarAsync(connection, null, $"SELECT Value FROM Settings WHERE Key = '{HasAlarmCodesSetting}'", ct) == "true")
            codes = await QueryAsync(connection, "SELECT Id, Code, Description FROM AlarmCodes", r =>
                new AlarmCode(r.GetInt32(0), r.GetString(1), NullableString(r, 2)), ct);

        // Null when the copy came from a server without unit types.
        List<EquipmentType>? types = null;
        if (await ScalarAsync(connection, null, $"SELECT Value FROM Settings WHERE Key = '{HasEquipmentTypesSetting}'", ct) == "true")
            types = await QueryAsync(connection, "SELECT Id, Name, PluralName, Prefix FROM EquipmentTypes", r =>
                new EquipmentType(r.GetInt32(0), r.GetString(1), NullableString(r, 2), NullableString(r, 3)), ct);

        // Null when the copy came from a server that doesn't sync contacts.
        List<Contact>? contacts = null;
        List<ContactOrderEntry>? orders = null;
        if (await ScalarAsync(connection, null, $"SELECT Value FROM Settings WHERE Key = '{HasContactsSetting}'", ct) == "true")
        {
            contacts = await QueryAsync(connection, "SELECT Id, Name, Phone, RoleId, RoleName, Note FROM Contacts", r =>
                new Contact(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetString(4), NullableString(r, 5)), ct);
            orders = await QueryAsync(connection, "SELECT ContactId, AreaId, EquipmentId, AlarmId, Position FROM ContactOrders", r =>
                new ContactOrderEntry(r.GetInt32(0), NullableInt(r, 1), NullableInt(r, 2), NullableInt(r, 3), r.GetInt32(4)), ct);
        }

        return new SyncSnapshot(DateTime.MinValue, areas, equipment, alarms, solutions, links, codes, types, contacts, orders);
    }

    /// <summary>
    /// Replaces the kept incoming alarms (Aviseringar) with the latest from the API, so the page works offline.
    /// Not part of the knowledge base snapshot: <see cref="ReplaceAllAsync"/> leaves them alone.
    /// </summary>
    public async Task ReplaceAlarmEventsAsync(IReadOnlyList<AlarmEvent> events, DateTimeOffset fetchedAt, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct);
        await ExecuteAsync(connection, tx, "DELETE FROM AlarmEvents;", ct);
        foreach (var e in events)
            await ExecuteAsync(connection, tx,
                """
                INSERT OR REPLACE INTO AlarmEvents (Id, AlarmId, ReceivedAt, Severity, EquipmentTitle, AlarmCode, Title, Description)
                VALUES ($id, $alarm, $received, $severity, $unit, $code, $title, $description)
                """, ct,
                ("$id", e.Id), ("$alarm", e.AlarmId), ("$received", ToText(e.ReceivedAt)), ("$severity", e.Severity),
                ("$unit", e.EquipmentTitle), ("$code", e.AlarmCode), ("$title", e.Title), ("$description", e.Description));
        await SetSettingAsync(connection, tx, AlarmEventsFetchedAtSetting, fetchedAt.ToString("O", CultureInfo.InvariantCulture), ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>The kept incoming alarms, newest first, and when they were fetched (null: never).</summary>
    public async Task<(List<AlarmEvent> Events, DateTimeOffset? FetchedAt)> LoadAlarmEventsAsync(CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        var events = await QueryAsync(connection,
            "SELECT Id, AlarmId, ReceivedAt, Severity, EquipmentTitle, AlarmCode, Title, Description FROM AlarmEvents ORDER BY Id DESC", r =>
            new AlarmEvent(r.GetInt32(0), r.GetInt32(1), ParseDate(r.GetString(2)), r.GetString(3), r.GetString(4), r.GetString(5),
                r.GetString(6), NullableString(r, 7)), ct);
        var fetched = await ScalarAsync(connection, null, $"SELECT Value FROM Settings WHERE Key = '{AlarmEventsFetchedAtSetting}'", ct);
        return (events, DateTimeOffset.TryParse(fetched, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at : null);
    }

    /// <summary>
    /// Keeps something an operator sent while the server couldn't be reached (a vote, a synpunkt or a förslag): the API
    /// path and the JSON body, sent in order by <see cref="Sync.OperatorFeedback"/>. Not touched by <see cref="ReplaceAllAsync"/>.
    /// </summary>
    public async Task AddToOutboxAsync(string path, string body, DateTimeOffset at, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await ExecuteAsync(connection, null, "INSERT INTO Outbox (Path, Body, CreatedAt) VALUES ($path, $body, $at)", ct,
            ("$path", path), ("$body", body), ("$at", at.ToString("O", CultureInfo.InvariantCulture)));
    }

    /// <summary>What is waiting to be sent, oldest first.</summary>
    public async Task<List<OutboxItem>> LoadOutboxAsync(CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        return await QueryAsync(connection, "SELECT Id, Path, Body FROM Outbox ORDER BY Id", r =>
            new OutboxItem(r.GetInt64(0), r.GetString(1), r.GetString(2)), ct);
    }

    public async Task RemoveFromOutboxAsync(long id, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await ExecuteAsync(connection, null, "DELETE FROM Outbox WHERE Id = $id", ct, ("$id", id));
    }

    public async Task RemoveSettingAsync(string key, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await ExecuteAsync(connection, null, "DELETE FROM Settings WHERE Key = $key", ct, ("$key", key));
    }

    public async Task<DateTimeOffset?> GetLastSyncedAtAsync(CancellationToken ct = default)
    {
        var value = await GetSettingAsync("LastSyncedAt", ct);
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
            ? parsed
            : null;
    }

    public async Task<string?> GetSettingAsync(string key, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Value FROM Settings WHERE Key = $key";
        command.Parameters.AddWithValue("$key", key);
        return await command.ExecuteScalarAsync(ct) as string;
    }

    public async Task SetSettingAsync(string key, string value, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await SetSettingAsync(connection, null, key, value, ct);
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);
        return connection;
    }

    private static Task SetSettingAsync(SqliteConnection connection, SqliteTransaction? tx, string key, string value, CancellationToken ct)
        => ExecuteAsync(connection, tx,
            "INSERT INTO Settings (Key, Value) VALUES ($key, $value) ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value", ct,
            ("$key", key), ("$value", value));

    private static async Task ExecuteAsync(SqliteConnection connection, SqliteTransaction? tx, string sql, CancellationToken ct,
        params (string Name, object? Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static Task<List<T>> QueryAsync<T>(SqliteConnection connection, string sql, Func<SqliteDataReader, T> map, CancellationToken ct)
        => QueryAsync(connection, null, sql, map, ct);

    private static async Task<string?> ScalarAsync(SqliteConnection connection, SqliteTransaction? tx, string sql, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(ct) as string;
    }

    private static async Task<List<T>> QueryAsync<T>(SqliteConnection connection, SqliteTransaction? tx, string sql, Func<SqliteDataReader, T> map, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(ct);
        var result = new List<T>();
        while (await reader.ReadAsync(ct)) result.Add(map(reader));
        return result;
    }

    private static string? NullableString(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static int? NullableInt(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt32(i);
    private static DateTime? NullableDate(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : ParseDate(r.GetString(i));
    private static DateTime ParseDate(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    private static string? ToText(DateTime? d) => d?.ToString("O", CultureInfo.InvariantCulture);
}

/// <summary>A vote, synpunkt or förslag waiting to be sent: the API path and its JSON body.</summary>
public record OutboxItem(long Id, string Path, string Body);
