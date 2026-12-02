using Larmcentralen.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Larmcentralen.Api.Tests;

/// <summary>
/// Votes and synpunkter from before they were counted per larm get their larm when the instruktion is on exactly one
/// larm; on a shared instruktion they stay without one ("okänd enhet").
/// </summary>
public sealed class FeedbackMigrationTests : IDisposable
{
    private const string AddOperatorFeedback = "20261202111344_AddOperatorFeedback";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"larm-feedback-migration-{Guid.NewGuid():N}");
    private string DbPath => Path.Combine(_dir, "larmcentralen.db");

    public FeedbackMigrationTests() => Directory.CreateDirectory(_dir);

    private AppDbContext CreateContext() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseSqlite($"Data Source={DbPath}").Options);

    [Fact]
    public async Task Old_answers_get_the_larm_of_an_unshared_instruktion()
    {
        await using (var db = CreateContext())
        {
            await db.GetService<IMigrator>().MigrateAsync(AddOperatorFeedback, Ct);
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO Areas (Id, Title, CreatedAt) VALUES (1, 'SQ-linjen', '2026-01-01 00:00:00');
                INSERT INTO Equipment (Id, Title, AreaId, CreatedAt) VALUES (10, 'T101', 1, '2026-01-01 00:00:00'), (11, 'T102', 1, '2026-01-01 00:00:00');
                INSERT INTO AlarmCodes (Id, Code, CreatedAt) VALUES (1, 'M200.1', '2026-01-01 00:00:00');
                INSERT INTO Alarms (Id, Title, Severity, EquipmentId, AlarmCodeId, IsAcknowledgeOnly, CreatedAt) VALUES
                    (100, 'Kylvatten', 'Hög', 10, 1, 0, '2026-01-01 00:00:00'),
                    (101, 'Kylvatten', 'Hög', 11, 1, 0, '2026-01-01 00:00:00');
                INSERT INTO Solutions (Id, Title, SortOrder, CreatedAt) VALUES
                    (7, 'Bara på T101', 10, '2026-01-01 00:00:00'),
                    (8, 'Delad', 10, '2026-01-01 00:00:00');
                INSERT INTO AlarmSolutions (AlarmId, SolutionId) VALUES (100, 7), (100, 8), (101, 8);
                INSERT INTO SolutionVotes (SolutionId, Helped, CreatedAt, SolutionVersion) VALUES
                    (7, 0, '2026-12-01 00:00:00', '2026-01-01 00:00:00'),
                    (8, 0, '2026-12-01 00:00:00', '2026-01-01 00:00:00');
                INSERT INTO SolutionFeedback (SolutionId, Reason, Text, CreatedAt, SolutionVersion) VALUES
                    (7, 'Unclear', NULL, '2026-12-01 00:00:00', '2026-01-01 00:00:00'),
                    (8, NULL, 'Fel', '2026-12-01 00:00:00', '2026-01-01 00:00:00');
                """, Ct);

            await SqliteSetup.MigrateAsync(db, Ct);
            Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
        }

        await using var connection = new SqliteConnection($"Data Source={DbPath}");
        await connection.OpenAsync(Ct);
        Assert.Equal([(7, (int?)100), (8, null)], await QueryAsync(connection, "SELECT SolutionId, AlarmId FROM SolutionVotes ORDER BY SolutionId"));
        Assert.Equal([(7, (int?)100), (8, null)], await QueryAsync(connection, "SELECT SolutionId, AlarmId FROM SolutionFeedback ORDER BY SolutionId"));
    }

    private static async Task<List<(int, int?)>> QueryAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var rows = new List<(int, int?)>();
        while (await reader.ReadAsync(Ct)) rows.Add((reader.GetInt32(0), reader.IsDBNull(1) ? null : reader.GetInt32(1)));
        return rows;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }
}
